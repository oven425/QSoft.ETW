using QSoft.ETW;

namespace ConsoleApp_SystemHealth;

// USE/RED 的 Errors 欄位:WHEA、StorPort、低虛擬記憶體、commit、WMI 完成碼與 TCP 握手。
// 每個錯誤數都要附自己的分母;provider 未啟用時顯示「未量測」,不能顯示 0。
internal sealed partial class Analyzer
{
    private static readonly HashSet<ushort> WheaProcessorIds = [18, 19, 20, 21, 28, 29];
    private static readonly HashSet<ushort> WheaMemoryIds = [22, 23, 46, 47, 48, 49];
    private static readonly HashSet<ushort> StorPortTimeoutIds = [500, 502, 509];
    private static readonly HashSet<ushort> StorPortResetIds = [1, 2, 501, 550, 561];
    // 這些是「慢 I/O / 佇列過長」的延遲警告,不是 I/O 失敗。
    private static readonly HashSet<ushort> StorPortSlowIoIds = [554, 557, 1438];
    private const ushort LowVirtualMemoryNotification = 1003;
    private static readonly HashSet<ushort> LowVirtualMemoryDiagnosisIds = [1008, 2004];
    private const long NtStatusCancelledValue = 0xC0000120;

    internal sealed record WmiErrorStats(int Operations, int Completed, int FailedCompletions, int ClientErrors, double[] DurationsMs)
    {
        public int Failures => Math.Max(FailedCompletions, ClientErrors);
    }

    internal sealed record TcpConnectStats(int Attempts, int Succeeded, int Failed, int Cancelled, int SynRetransmits,
        double[] HandshakeMs, bool FromManifest);

    private static bool IsErrorLevel(DeviceEventRec e) => e.Level is >= 1 and <= 3;

    private static bool IsFatalWhea(DeviceEventRec e) => e.Level is 1 or 2;

    private string WheaErrors(HashSet<ushort> ids, string label)
    {
        List<DeviceEventRec> events = [.. Dev(DeviceSource.Whea).Where(e => ids.Contains(e.EventId))];
        if (!_t.WheaMonitoringEnabled && events.Count == 0) return $"?(WHEA 未量測)";
        int fatal = events.Count(IsFatalWhea);
        return $"WHEA {label}:已修正 {events.Count - fatal}、致命 {fatal}(擷取 {_dur:F0}s)";
    }

    private Status WheaStatus(HashSet<ushort> ids)
    {
        List<DeviceEventRec> events = [.. Dev(DeviceSource.Whea).Where(e => ids.Contains(e.EventId))];
        return events.Any(IsFatalWhea) ? Status.Bad : events.Count > 0 ? Status.Warn : Status.Ok;
    }

    private string CpuErrors() => WheaErrors(WheaProcessorIds, "處理器");

    private string MemoryErrors()
    {
        List<string> parts = [];
        if (_t.WheaMonitoringEnabled || Dev(DeviceSource.Whea).Any(e => WheaMemoryIds.Contains(e.EventId)))
            parts.Add(WheaErrors(WheaMemoryIds, "記憶體"));
        List<DeviceEventRec> resource = [.. Dev(DeviceSource.ResourceExhaustion)];
        if (_t.ResourceExhaustionMonitoringEnabled || resource.Count > 0)
            parts.Add($"低虛擬記憶體通知 {LowVirtualMemoryEpisodes(resource)} 次");
        else
            parts.Add("低虛擬記憶體未量測");
        parts.Add(_t.CaptureMetadata?.Commit is { Count: > 0 } commit
            ? CommitSummary(commit)
            : "commit/limit 未量測");
        return string.Join(";", parts);
    }

    private static int LowVirtualMemoryEpisodes(IEnumerable<DeviceEventRec> events)
    {
        List<DeviceEventRec> list = [.. events];
        return Math.Max(list.Count(e => e.EventId == LowVirtualMemoryNotification),
            list.Count(e => LowVirtualMemoryDiagnosisIds.Contains(e.EventId)));
    }

    private static string CommitSummary(List<CommitSample> commit)
    {
        CommitSample peak = commit.MaxBy(c => c.CommitLimitMb > 0 ? c.CommitTotalMb / c.CommitLimitMb : 0)!;
        double ratio = peak.CommitLimitMb > 0 ? peak.CommitTotalMb / peak.CommitLimitMb : double.NaN;
        return $"commit 峰值 {peak.CommitTotalMb / 1024:F1}/{peak.CommitLimitMb / 1024:F1} GB({Stats.Pct(ratio)} of limit)";
    }

    private Status MemoryErrorStatus()
    {
        Status status = WheaStatus(WheaMemoryIds);
        if (LowVirtualMemoryEpisodes(Dev(DeviceSource.ResourceExhaustion)) > 0) status = Status.Bad;
        if (_t.CaptureMetadata?.Commit is { Count: > 0 } commit &&
            commit.Max(c => c.CommitLimitMb > 0 ? c.CommitTotalMb / c.CommitLimitMb : 0) >= 0.9 && status == Status.Ok)
            status = Status.Warn;
        return status;
    }

    private string DiskErrors()
    {
        List<DeviceEventRec> storPort = [.. Dev(DeviceSource.StorPort).Where(IsErrorLevel)];
        if (!_t.StorPortMonitoringEnabled && storPort.Count == 0) return "?(StorPort 未量測)";
        int slow = storPort.Count(e => StorPortSlowIoIds.Contains(e.EventId));
        int errors = storPort.Count - slow;
        string denominator = _diskObservedCount > 0
            ? $"/{_diskObservedCount} 個 I/O({Stats.Pct(errors / (double)_diskObservedCount)})"
            : "(I/O 分母未量測)";
        return $"StorPort 錯誤 {errors}{denominator}:逾時 {storPort.Count(e => StorPortTimeoutIds.Contains(e.EventId))}、" +
               $"重設 {storPort.Count(e => StorPortResetIds.Contains(e.EventId))};慢 I/O 警告 {slow}";
    }

    private Status DiskErrorStatus()
    {
        List<DeviceEventRec> storPort = [.. Dev(DeviceSource.StorPort).Where(e => IsErrorLevel(e) && !StorPortSlowIoIds.Contains(e.EventId))];
        return storPort.Any(e => e.Level <= 2) ? Status.Bad : storPort.Count > 0 ? Status.Warn : Status.Ok;
    }

    private static Status Worst(Status a, Status b) =>
        a == Status.Bad || b == Status.Bad ? Status.Bad : a == Status.Warn || b == Status.Warn ? Status.Warn : a;

    // [分類] RED-Errors / RED-Duration | 資料: WMI-Activity 11(start)、13(stop+ResultCode)、5858(client error) | 分母: 11 的操作數 | 判讀: 以 OperationId 配對;5858 無 OperationId,與失敗完成碼取最大值避免重複計
    internal static WmiErrorStats ComputeWmiStats(IEnumerable<DeviceEventRec> wmiEvents, int typedStartCount)
    {
        Dictionary<string, long> starts = [];
        List<double> durations = [];
        int starts11 = 0, completed = 0, failed = 0, clientErrors = 0;
        foreach (DeviceEventRec e in wmiEvents.OrderBy(e => e.Time))
        {
            switch (e.EventId)
            {
                case ErrorProviders.WmiStart:
                    starts11++;
                    if (e.Get("OperationId") is { Length: > 0 } id) starts[id] = e.Time;
                    break;
                case ErrorProviders.WmiStop:
                    completed++;
                    if (e.GetLong("ResultCode") != 0) failed++;
                    if (e.Get("OperationId") is { Length: > 0 } stopId && starts.Remove(stopId, out long start) && e.Time >= start)
                        durations.Add(Stats.TicksToMs(e.Time - start));
                    break;
                case ErrorProviders.WmiClientError:
                    clientErrors++;
                    break;
            }
        }
        return new(Math.Max(starts11, typedStartCount), completed, failed, clientErrors, Stats.Sorted(durations));
    }

    private void AddWmiRed(List<RedRow> rows)
    {
        WmiErrorStats wmi = ComputeWmiStats(Dev(DeviceSource.Wmi), _t.Wmi.Count);
        if (wmi.Operations == 0 && wmi.Completed == 0 && wmi.ClientErrors == 0) return;
        string errors = wmi.Completed == 0 && wmi.ClientErrors == 0
            ? "?(未擷取 13/5858 完成事件)"
            : $"{wmi.Failures}/{Math.Max(wmi.Operations, wmi.Completed)} 失敗({Stats.Pct(wmi.Failures / (double)Math.Max(1, Math.Max(wmi.Operations, wmi.Completed)))});ResultCode≠0 {wmi.FailedCompletions}、5858 {wmi.ClientErrors}";
        string duration = wmi.DurationsMs.Length == 0
            ? "?(無 11/13 OperationId 配對)"
            : $"P50 {Stats.Ms(Stats.Percentile(wmi.DurationsMs, 50))} / P95 {Stats.Ms(Stats.Percentile(wmi.DurationsMs, 95))} / P99 {Stats.Ms(Stats.Percentile(wmi.DurationsMs, 99))}({wmi.DurationsMs.Length} 筆配對)";
        double failureRate = wmi.Failures / (double)Math.Max(1, Math.Max(wmi.Operations, wmi.Completed));
        double p95 = wmi.DurationsMs.Length == 0 ? 0 : Stats.Percentile(wmi.DurationsMs, 95);
        Status status = wmi.Operations / _dur > 20 || failureRate >= 0.05 || p95 >= 1000 ? Status.Warn : Status.Ok;
        rows.Add(new("WMI 查詢", $"{wmi.Operations / _dur:F1}/s", errors, duration, status,
            "WMI-Activity 11→13 以 OperationId 配對;ResultCode≠0 為失敗;5858 沒有 OperationId,與失敗完成碼取最大值,避免同一失敗計兩次"));
    }

    private static bool? SockaddrLoopback(string hex)
    {
        if (hex.Length < 16) return null;
        byte[] bytes;
        try { bytes = Convert.FromHexString(hex); }
        catch (FormatException) { return null; }
        ushort family = BitConverter.ToUInt16(bytes, 0);
        if (family == 2 && bytes.Length >= 8) return TcpIpAddress.IsLoopbackIPv4(BitConverter.ToUInt32(bytes, 4));
        if (family == 23 && bytes.Length >= 24) return TcpIpAddress.IsLoopbackIPv6(bytes.AsSpan(8, 16));
        return null;
    }

    private sealed class TcpConnection
    {
        public long? Requested;
        public bool Loopback, Succeeded, Failed, Cancelled;
        public int SynRetransmits;
        public double? HandshakeMs;
        public bool Terminal => Succeeded || Failed || Cancelled;
    }

    // [分類] RED-Rate / RED-Errors / RED-Duration | 資料: Microsoft-Windows-TCPIP ConnectPath 1002/1033/失敗事件/1186 | 分母: 以 Tcb+世代去重的連線嘗試 | 判讀: Tcb 是 kernel 指標會被重用,已結束的 Tcb 再收到 1002 視為新連線;STATUS_CANCELLED 與 1029 是用戶端取消,另計不算失敗;排除 loopback
    internal static TcpConnectStats? ComputeTcpConnectStats(IEnumerable<DeviceEventRec> tcpipEvents)
    {
        List<DeviceEventRec> events = [.. tcpipEvents.OrderBy(e => e.Time)];
        if (events.Count == 0) return null;
        Dictionary<string, TcpConnection> current = [];
        List<TcpConnection> connections = [];
        foreach (DeviceEventRec e in events)
        {
            string tcb = e.Get("Tcb");
            bool requestedEvent = e.EventId == ErrorProviders.TcpConnectRequested;
            if (tcb.Length == 0 || !current.TryGetValue(tcb, out TcpConnection? c) ||
                requestedEvent && (c.Terminal || c.Requested is not null))
            {
                c = new TcpConnection();
                connections.Add(c);
                if (tcb.Length > 0) current[tcb] = c;
            }
            if (SockaddrLoopback(e.Get("RemoteAddress")) == true) c.Loopback = true;
            long status = e.GetLong("Status");
            switch (e.EventId)
            {
                case ErrorProviders.TcpConnectRequested:
                    c.Requested = e.Time;
                    break;
                case ErrorProviders.TcpConnectCompleted when IsNtError(status):
                    c.Failed = true;
                    break;
                case ErrorProviders.TcpConnectCompleted:
                    c.Succeeded = true;
                    if (c.Requested is { } start && e.Time >= start) c.HandshakeMs ??= Stats.TicksToMs(e.Time - start);
                    break;
                case ErrorProviders.TcpConnectCancelled:
                    c.Cancelled = true;
                    break;
                case ErrorProviders.TcpSynRetransmit:
                    c.SynRetransmits++;
                    break;
                default:
                    if (status == NtStatusCancelledValue) c.Cancelled = true;
                    else c.Failed = true;
                    break;
            }
        }
        // 只有 1186(連線在擷取前開始且未結束)不構成可判定的嘗試。
        List<TcpConnection> external = [.. connections.Where(c => !c.Loopback)];
        List<TcpConnection> attempts = [.. external.Where(c => c.Requested is not null || c.Terminal)];
        int succeeded = attempts.Count(c => c.Succeeded);
        int failed = attempts.Count(c => !c.Succeeded && c.Failed);
        int cancelled = attempts.Count(c => !c.Succeeded && !c.Failed && c.Cancelled);
        return new(attempts.Count, succeeded, failed, cancelled, external.Sum(c => c.SynRetransmits),
            Stats.Sorted(attempts.Where(c => c.HandshakeMs is not null).Select(c => c.HandshakeMs!.Value)), true);
    }

    private TcpConnectStats? TcpConnect()
    {
        if (ComputeTcpConnectStats(Dev(DeviceSource.Tcpip)) is { } manifest) return manifest;
        if (_t.NetControl.Count == 0) return null;
        int connects = _t.NetControl.Count(n => n.Kind == TcpIpControlKind.Connect && n.Loopback != true);
        int fails = _t.NetControl.Count(n => n.Kind == TcpIpControlKind.Fail && n.Loopback != true);
        return new(connects + fails, connects, fails, 0, 0, [], false);
    }

    private static string TcpFailureText(TcpConnectStats s) => s.Attempts == 0
        ? $"失敗 {s.Failed}(分母未量測)"
        : $"失敗 {s.Failed}/{s.Attempts} 次連線嘗試({Stats.Pct(s.Failed / (double)s.Attempts)})";
}
