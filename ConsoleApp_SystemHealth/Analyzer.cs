using QSoft.ETW;

namespace ConsoleApp_SystemHealth;

internal static class Stats
{
    public static double Percentile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 0) return double.NaN;
        double rank = p / 100.0 * (sorted.Count - 1);
        int lo = (int)Math.Floor(rank), hi = (int)Math.Ceiling(rank);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }

    public static double[] Sorted(IEnumerable<double> values)
    {
        double[] a = [.. values];
        Array.Sort(a);
        return a;
    }

    public static string Ms(double ms) => double.IsNaN(ms) ? "—" : ms >= 100 ? $"{ms:F0} ms" : ms >= 1 ? $"{ms:F1} ms" : $"{ms * 1000:F0} µs";
    public static string Pct(double v) => double.IsNaN(v) ? "—" : $"{v * 100:F1}%";
    public static double TicksToMs(long ticks) => ticks / (double)TimeSpan.TicksPerMillisecond;
}

/// <summary>週期性即時執行緒(音訊引擎、MMCSS 工作等)的一次逾時。</summary>
internal sealed record DeadlineMiss(long Start, long End, double GapMs, double LatencyMs, string Cause, string Culprit, string CulpritKind, string Detail)
{
    /// <summary>是否找到直接原因(DPC/ISR、CPU 競爭、分頁、CPU 飽和);間接/未知為 false。</summary>
    public bool Direct { get; init; } = true;
}

internal sealed class PeriodicThread
{
    public required uint Tid { get; init; }
    public required uint Pid { get; init; }
    public required ProcessIdentity Process { get; init; }
    public required string Label { get; init; }
    public required double PeriodMs { get; init; }
    public required int Activations { get; init; }
    public required int Priority { get; init; }
    public required bool AudioLike { get; init; }
    public double LatencyP99Ms { get; init; } = double.NaN;
    public List<long> ActivationTimes { get; } = [];
    public List<DeadlineMiss> Misses { get; } = [];
}

internal sealed class FrameStream
{
    public required ProcessIdentity Process { get; init; }
    public required string Label { get; init; }
    public required double MedianMs { get; init; }
    public required double P99Ms { get; init; }
    public required int Frames { get; init; }
    public required long FirstFrameTicks { get; init; }
    public required long LastFrameTicks { get; init; }
    public List<(long Start, long End, double Ms)> Hitches { get; } = [];
}

internal sealed record ProfileProcessStats(int Samples, double EstimatedCpuPercent, string? GraphId);
internal sealed record ProfileBuildResult(int SampleCount, int MatchedStackCount, int ResolvedSymbolCount,
    ProfileFlamegraph? Machine, List<ProfileFlamegraph> Processes,
    Dictionary<ProcessIdentity, ProfileProcessStats> ProcessStats);
internal sealed record ApplicationStartupBuildResult(ApplicationStartupSummary Summary, List<ApplicationStartupRow> Rows);
internal sealed record ProfileFrameSource(string FallbackName, DbgHelpAddressSymbolRequest? SymbolRequest);
internal sealed record ProfileSamplePath(ProcessIdentity Process, string ProcessName, uint Pid, long Time,
    List<ProfileFrameSource> Frames, bool HasStack);

/// <summary>分析流程:先算各資源的 USE 與各路徑的 RED,再由 <see cref="Rules"/> 轉成依影響排序的發現。</summary>
internal sealed partial class Analyzer
{
    private readonly TraceData _t;
    private readonly Identity _id;
    private readonly SchedModel _m;
    private readonly ModuleResolver _mods;
    private readonly double _dur;
    private readonly Dictionary<ulong, string> _routineCache = [];

    // 衍生指標(供規則與報表共用)
    private double[] _cpuUtil = [];
    private double[] _diskBusy = [];
    private double[] _diskLatency = [];
    private double[] _gpuBusy = [];
    private double[] _freqBin = [];
    private double[] _diskLatSorted = [];
    private double[] _diskWorstLatSorted = [];
    private uint _diskWorstDevice = uint.MaxValue;
    private int _diskObservedCount;
    private double[] _wakeLatSorted = [];
    private double[] _hiPriWakeLatSorted = [];
    private readonly List<PeriodicThread> _periodic = [];
    private Dictionary<ThreadIdentity, List<WaitSpan>>? _pagingByTid;
    private Dictionary<ThreadIdentity, List<RunSlice>>? _runSlicesByThread;
    private List<ProcRec>? _starts;
    private readonly List<FrameStream> _frames = [];
    private readonly List<DriverRow> _drivers = [];
    private readonly Dictionary<ProcessIdentity, double> _diskBytesByPid = [];
    private readonly Dictionary<ProcessIdentity, long> _diskCountByPid = [];
    private double _gpuQueueP95Ms = double.NaN;
    private string _gpuTopEngine = "";
    private double _gpuOverall = double.NaN;

    public Analyzer(TraceData trace)
    {
        _t = trace;
        _id = new Identity(trace);
        _m = SchedModel.Build(trace, _id);
        _mods = new ModuleResolver(trace.Images);
        _dur = Math.Max(1e-6, trace.DurationSeconds);
    }

    internal SchedModel Model => _m;

    internal static double CalculatePenalty(IEnumerable<Finding> findings) =>
        findings.Sum(f => f.Severity switch
        {
            Severity.Critical => 25, Severity.High => 15, Severity.Medium => 7, Severity.Low => 2, _ => 0,
        });

    public HealthReport Run(string path)
    {
        ComputeCpu();
        ComputeInterrupts();
        ComputeDisk();
        ComputeGpu();
        ComputeFrequency();
        ComputePeriodic();
        ComputeFrames();
        ProfileBuildResult profiles = BuildProfileReport();
        ApplicationStartupBuildResult startups = BuildApplicationStartups();

        List<Finding> findings = [];
        List<Check> healthy = [];
        Rules(findings, healthy);
        bool degraded = _t.Metadata.EventsLost > 0 || _t.Metadata.BuffersLost > 0;
        if (degraded)
            foreach (Finding f in findings.Where(f => f.Confidence > Confidence.Low))
            {
                f.Confidence--;
                f.ConfidenceReason += "(追蹤有遺失事件,信心降一級)";
            }
        foreach (Finding f in findings) f.Score += (int)f.Severity * 1000;
        findings.Sort((a, b) => a.Severity != b.Severity ? b.Severity.CompareTo(a.Severity) : b.Score.CompareTo(a.Score));

        double penalty = CalculatePenalty(findings);
        bool scorable = _t.Switches.Count > 0 && !degraded;
        List<OffCpuWaitRow> offCpuWaitRows = BuildOffCpuWaitReport(out long offCpuWaitingTicks, out int offCpuMatchedStackCount);
        HealthReport report = new()
        {
            TracePath = path,
            TraceStart = new DateTime(_t.Start),
            DurationSeconds = _dur,
            Cores = _m.Cores,
            MemoryGb = _t.Metadata.UsableMemorySizeBytes / 1024.0 / 1024 / 1024,
            ProcessCount = _t.Processes.Where(p => p.Start).Select(p => _id.Process(p.Pid, p.Time)).Distinct().Count(),
            EventsLost = _t.Metadata.EventsLost,
            BuffersLost = _t.Metadata.BuffersLost,
            HealthScore = scorable ? Math.Max(0, 100 - penalty) : null,
            ScoreNote = _t.Switches.Count == 0 ? "缺少 CSwitch 事件,無法評分"
                : degraded ? "追蹤有遺失事件,分數不可靠且已停用"
                : "100 減去各發現的嚴重度權重(嚴重 25/高 15/中 7/低 2);已合併因果鏈只計最高嚴重度",
            BinSeconds = _m.BinTicks / (double)TimeSpan.TicksPerSecond,
            Findings = findings,
            Healthy = healthy,
            Use = BuildUse(findings),
            Red = BuildRed(startups),
            Processes = BuildProcesses(profiles.ProcessStats),
            Drivers = _drivers,
            Heat = BuildHeat(),
            PowerSegments = BuildPowerSegments(),
            CStateExits = BuildCStateExits(),
            ProcessorIdleParkingMonitoringEnabled = _t.ProcessorIdleParkingMonitoringEnabled,
            CoreParkEvents = _t.DeviceEvents.Count(e => e.Source == DeviceSource.ProcessorPower &&
                (e.EventId == 14 || e.EventId == 138 && bool.TryParse(e.Get("SoftParked"), out bool parked) && parked)),
            CoreUnparkEvents = _t.DeviceEvents.Count(e => e.Source == DeviceSource.ProcessorPower &&
                (e.EventId == 15 || e.EventId == 138 && bool.TryParse(e.Get("SoftParked"), out bool parked) && !parked)),
            OffCpuWaitingCount = _m.OffCpuWaits.Count,
            OffCpuWaitingMs = Stats.TicksToMs(offCpuWaitingTicks),
            OffCpuMatchedStackCount = offCpuMatchedStackCount,
            OffCpuWaits = offCpuWaitRows,
            ProfileSampleCount = profiles.SampleCount,
            ProfileMatchedStackCount = profiles.MatchedStackCount,
            ProfileResolvedSymbolCount = profiles.ResolvedSymbolCount,
            MachineProfile = profiles.Machine,
            ProfileProcesses = profiles.Processes,
            ApplicationStarts = startups.Rows,
            ApplicationStartup = startups.Summary,
            Markers = BuildMarkers(findings, startups.Rows),
            Gaps = BuildGaps(offCpuMatchedStackCount, profiles, startups),
            ProviderValidation = BuildProviderValidation(profiles),
        };
        report.Kpi["CPU 平均使用率"] = Stats.Pct(_cpuUtil.Average());
        report.Kpi["CPU 壓力 (some)"] = Stats.Pct(_m.CpuSome.Average());
        int rollingBins = (int)Math.Min(_m.Bins, Math.Max(1, TimeSpan.FromSeconds(10).Ticks / _m.BinTicks));
        report.Kpi["CPU some 滾動 10s"] = Stats.Pct(_m.CpuSome.Skip(Math.Max(0, _m.Bins - rollingBins)).Average());
        report.Kpi["CPU stall 總秒數"] = $"{_m.CpuSome.Average() * _dur:F1} s";
        report.Kpi["Memory stall 總秒數"] = $"{_m.PagingSome.Average() * _dur:F1} s";
        report.Kpi["Disk stall 總秒數"] = $"{_m.DiskSome.Average() * _dur:F1} s";
        report.Kpi["DPC/ISR 佔 CPU"] = Stats.Pct(_m.CoreInterruptTicks.Sum() / (double)(_m.End - _m.Start) / _m.Cores);
        report.Kpi["即時工作逾時"] = _periodic.Count == 0 ? "—"
            : !_m.HasReady && !_periodic.Any(p => p.AudioLike) ? "?(需 DISPATCHER)"
            : _periodic.Sum(p => p.Misses.Count).ToString();
        report.Kpi["畫面卡頓"] = _frames.Count == 0 ? "—" : _frames.Sum(f => f.Hitches.Count).ToString();
        report.Kpi["磁碟最差裝置延遲 P95"] = _diskWorstLatSorted.Length == 0 ? "—" : Stats.Ms(Stats.Percentile(_diskWorstLatSorted, 95));
        return report;
    }

    // ───────────────────────────── 指標計算 ─────────────────────────────

    private void ComputeCpu()
    {
        _cpuUtil = [.. _m.CpuBusy.Select(b => b / (_m.BinTicks * (double)_m.Cores))];
        _wakeLatSorted = Stats.Sorted(_m.Runnable.Where(r => r.AfterWake).Select(r => Stats.TicksToMs(r.End - r.Start)));
        _hiPriWakeLatSorted = Stats.Sorted(_m.Runnable
            .Where(r => r.AfterWake && _m.ThreadAt(r.Tid, r.Start) is { } s && s.PriorityForActivation(r.Start) >= 13)
            .Select(r => Stats.TicksToMs(r.End - r.Start)));
    }

    private string Routine(ulong routine)
    {
        if (_routineCache.TryGetValue(routine, out var name)) return name;
        name = routine == 0 ? "(未知)" : _mods.Resolve(routine) ?? $"0x{routine:X}";
        _routineCache[routine] = name;
        return name;
    }

    private void ComputeInterrupts()
    {
        long span = _m.End - _m.Start;
        var byModule = _t.Interrupts.GroupBy(i => Routine(i.Routine));
        foreach (var g in byModule)
        {
            double dpc = 0, isr = 0, max = 0;
            long count = 0, over = 0;
            long[] perCore = new long[_m.Cores];
            foreach (InterruptRec i in g.Where(i => i.End > _m.Start && i.Start < _m.End))
            {
                long d = Math.Min(i.End, _m.End) - Math.Max(i.Start, _m.Start);
                if (i.IsDpc) dpc += d; else isr += d;
                count++;
                max = Math.Max(max, d);
                if (d >= TimeSpan.TicksPerMillisecond) over++;
                if (i.Core < perCore.Length) perCore[i.Core] += d;
            }
            _drivers.Add(new DriverRow(g.Key, dpc / TimeSpan.TicksPerMillisecond, isr / TimeSpan.TicksPerMillisecond, count,
                max / 10.0, over, perCore.Max() * 100.0 / span));
        }
        _drivers.Sort((a, b) => (b.DpcMs + b.IsrMs).CompareTo(a.DpcMs + a.IsrMs));
    }

    internal static double[] WorstDeviceBusy(IEnumerable<(uint Disk, long Start, long End)> disks, long start, long binTicks, int bins)
    {
        double[] worst = new double[bins];
        foreach (var device in disks.GroupBy(d => d.Disk))
        {
            double[] deviceBusy = SchedModel.UnionPerBin(device.Select(d => (d.Start, d.End)), start, binTicks, bins);
            for (int b = 0; b < bins; b++) worst[b] = Math.Max(worst[b], deviceBusy[b]);
        }
        return worst;
    }

    internal static (uint Disk, double[] Latencies) WorstDeviceLatencies(IEnumerable<(uint Disk, long Start, long End)> disks)
    {
        var candidates = disks.GroupBy(d => d.Disk)
            .Select(g => (Disk: g.Key, Latencies: Stats.Sorted(g.Select(d => Stats.TicksToMs(d.End - d.Start)))))
            .Where(x => x.Latencies.Length > 0)
            .ToList();
        if (candidates.Count == 0) return (uint.MaxValue, []);
        return candidates.MaxBy(x => Stats.Percentile(x.Latencies, 95));
    }

    internal static bool[] SingleCoreSaturationBins(double[][] coreBusyPerBin, double[] cpuSome)
    {
        bool[] result = new bool[cpuSome.Length];
        for (int b = 0; b < result.Length; b++)
            result[b] = cpuSome[b] >= 0.2 && coreBusyPerBin.Any(core => b < core.Length && core[b] >= 0.85);
        return result;
    }

    private void ComputeDisk()
    {
        var observed = _t.Disk.Where(d => d.End >= _m.Start && d.End <= _m.End).ToList();
        _diskObservedCount = observed.Count;
        _diskBusy = WorstDeviceBusy(observed.Select(d => (d.Disk, d.Start, d.End)), _m.Start, _m.BinTicks, _m.Bins);
        (_diskWorstDevice, _diskWorstLatSorted) = WorstDeviceLatencies(observed.Select(d => (d.Disk, d.Start, d.End)));
        double[] sum = new double[_m.Bins], count = new double[_m.Bins];
        foreach (DiskRec d in observed)
        {
            int b = _m.Bin(d.End);
            sum[b] += Stats.TicksToMs(d.End - d.Start);
            count[b]++;
            uint pid = d.IssuingTid == 0 ? uint.MaxValue : _id.Pid(d.IssuingTid, d.Start);
            ProcessIdentity process = pid == uint.MaxValue ? new(pid, long.MinValue) : _id.Process(pid, d.Start);
            _diskBytesByPid[process] = _diskBytesByPid.GetValueOrDefault(process) + d.Size;
            _diskCountByPid[process] = _diskCountByPid.GetValueOrDefault(process) + 1;
        }
        _diskLatency = [.. sum.Select((s, i) => count[i] == 0 ? 0 : s / count[i])];
        _diskLatSorted = Stats.Sorted(observed.Select(d => Stats.TicksToMs(d.End - d.Start)));
    }

    private void ComputeGpu()
    {
        _gpuBusy = new double[_m.Bins];
        if (_t.Gpu is not { } gpu || gpu.EngineExecutions.Count == 0) return;
        double best = -1;
        foreach (var node in gpu.EngineExecutions.GroupBy(e => (e.AdapterId, e.NodeOrdinal)))
        {
            var merged = SchedModel.MergeNested(node.Select(e => (e.SubmitTime.Ticks, (e.CompleteTime ?? new DateTime(_m.End)).Ticks)));
            double[] busy = new double[_m.Bins];
            long total = 0;
            foreach (var (s, e) in merged) { SchedModel.Distribute(busy, _m.Start, _m.BinTicks, s, e); total += Math.Min(e, _m.End) - Math.Max(s, _m.Start); }
            for (int i = 0; i < busy.Length; i++) _gpuBusy[i] = Math.Max(_gpuBusy[i], busy[i] / _m.BinTicks);
            double share = total / (double)(_m.End - _m.Start);
            if (share > best)
            {
                best = share;
                var meta = gpu.Nodes.FirstOrDefault(n => n.AdapterId == node.Key.AdapterId && n.NodeOrdinal == node.Key.NodeOrdinal);
                _gpuTopEngine = meta?.DisplayName is { Length: > 0 } dn ? dn : $"Node {node.Key.NodeOrdinal}";
            }
        }
        _gpuOverall = best;
        var queue = Stats.Sorted(gpu.DmaPackets.Select(p => (p.ExecutionStartTime - p.SoftwareSubmitTime).TotalMilliseconds));
        _gpuQueueP95Ms = Stats.Percentile(queue, 95);
    }

    private void ComputeFrequency()
    {
        if (_t.Frequency.Count == 0) return;
        double[] sum = new double[_m.Bins], n = new double[_m.Bins];
        foreach (FreqRec f in _t.Frequency.Where(f => f.Time >= _m.Start && f.Time <= _m.End))
        {
            int b = _m.Bin(f.Time);
            sum[b] += f.FreqPercent;
            n[b]++;
        }
        _freqBin = [.. sum.Select((s, i) => n[i] == 0 ? double.NaN : s / n[i])];
    }

    private void ComputePeriodic()
    {
        HashSet<ProcessIdentity> audioProcesses = [.. _t.Processes
            .Where(p => p.Name.Equals("audiodg.exe", StringComparison.OrdinalIgnoreCase))
            .Select(p => _id.Process(p.Pid, p.Time))];
        Dictionary<ThreadIdentity, List<RunnableSpan>>? runnableByTid = null;
        foreach (ThreadStats st in _m.Threads.Values)
        {
            long nameTime = st.EndTicks == long.MaxValue ? _m.End : Math.Max(st.StartTicks, st.EndTicks - 1);
            string? tname = _id.ThreadName(st.Tid, st.Pid, nameTime);
            bool named = tname?.Contains("audio", StringComparison.OrdinalIgnoreCase) ?? false;
            bool media = named || (tname is { } n0 && (n0.Contains("mmcss", StringComparison.OrdinalIgnoreCase) || n0.Contains("media", StringComparison.OrdinalIgnoreCase)));
            bool audio = audioProcesses.Contains(st.ProcessIdentity) || (named && st.MaxPriority >= 16);
            // 優先權 16-23 常見於一般程式的計時器/UI 執行緒,只有名稱表明是媒體工作或 ≥ 24(MMCSS Pro Audio 等)才視為即時工作。
            bool realtime = audio || (media && st.MaxPriority >= 16) || st.MaxPriority >= 24;
            if (st.Activations.Count < 50 || st.Pid is 0 or 4 || !realtime || IsSelf(st.Pid)) continue;
            int n = st.Activations.Count;
            double[] gaps = new double[n - 1];
            for (int i = 1; i < n; i++) gaps[i - 1] = Stats.TicksToMs(st.Activations[i] - st.Activations[i - 1]);
            double[] sorted = [.. gaps];
            Array.Sort(sorted);
            double median = Stats.Percentile(sorted, 50);
            if (median < 0.5 || median > 100) continue;
            double regular = gaps.Count(g => Math.Abs(g - median) <= median * 0.5) / (double)gaps.Length;
            if (regular < 0.6) continue;

            double[] lat = [.. st.ActivationLatency.Where(l => l >= 0).Select(l => Stats.TicksToMs(l))];
            Array.Sort(lat);
            PeriodicThread pt = new()
            {
                Tid = st.Tid, Pid = st.Pid, Process = st.ProcessIdentity, PeriodMs = median, Activations = n, Priority = st.MaxPriority, AudioLike = audio,
                Label = $"{_id.ProcessName(st.Pid, st.ProcessStartTicks == long.MinValue ? nameTime : st.ProcessStartTicks)} ({st.Pid}) / TID {st.Tid}" + (_id.ThreadName(st.Tid, st.Pid, nameTime) is { Length: > 0 } tn ? $" \"{tn}\"" : ""),
                LatencyP99Ms = lat.Length > 0 ? Stats.Percentile(lat, 99) : double.NaN,
            };
            pt.ActivationTimes.AddRange(st.Activations);
            double missGap = Math.Max(median * 1.8, median + 3);
            for (int i = 1; i < n; i++)
            {
                double gap = gaps[i - 1];
                long prev = st.Activations[i - 1], cur = st.Activations[i];
                long latency = st.ActivationLatency[i];
                double latMs = latency >= 0 ? Stats.TicksToMs(latency) : double.NaN;
                // 間隔法只適用於嚴格週期的音訊執行緒;其他執行緒(如 dwm)閒置時節奏本來就會變慢,只用喚醒延遲判斷。
                bool gapMiss = audio && gap > missGap && gap < 1000;
                bool latMiss = !double.IsNaN(latMs) && latMs > Math.Max(median * 0.5, 2);
                if (!gapMiss && !latMiss) continue;
                runnableByTid ??= _m.Runnable.GroupBy(r => r.Identity).ToDictionary(g => g.Key, g => g.ToList());
                long w0 = gapMiss ? prev + (long)(median * TimeSpan.TicksPerMillisecond) : cur;
                long w1 = gapMiss ? cur : cur + Math.Max(0, latency);
                DeadlineMiss miss = Diagnose(st, w0, w1, gapMiss ? gap : median, latMs, runnableByTid);
                // 間隔逾時若找不到直接原因,多半是串流暫停/停止,不算逾時。
                if (!latMiss && !miss.Direct) continue;
                pt.Misses.Add(miss);
            }
            _periodic.Add(pt);
        }
        _periodic.Sort((a, b) => b.Misses.Count.CompareTo(a.Misses.Count));
    }

    /// <summary>單次逾時的因果拆解(TSA + 同時段 DPC/ISR + 系統壓力 + 程式啟動)。</summary>
    private DeadlineMiss Diagnose(ThreadStats st, long w0, long w1, double gapMs, double latMs,
        Dictionary<ThreadIdentity, List<RunnableSpan>> runnableByTid)
    {
        List<string> notes = [];
        // 1) 同時段最長的 DPC/ISR(音訊週期通常由驅動程式 DPC 觸發,長 DPC 會延後它)
        InterruptRec? longest = null;
        int lo = LowerBound(_t.Interrupts, w0 - TimeSpan.TicksPerMillisecond * 50);

        // 2) 執行緒在窗內的 TSA 狀態
        long runnableTicks = 0;
        uint occupant = uint.MaxValue;
        long occupantTicks = 0;
        List<RunnableSpan> activeRunnable = [];
        if (runnableByTid.TryGetValue(st.Identity, out var spans))
            foreach (RunnableSpan r in spans)
            {
                if (r.End <= w0 || r.Start >= w1) continue;
                long o = Math.Min(r.End, w1) - Math.Max(r.Start, w0);
                runnableTicks += o;
                if (o > occupantTicks) { occupantTicks = o; occupant = r.OccupantTid; }
                if (o > 0) activeRunnable.Add(r);
            }
        HashSet<byte> affectedCores = [.. activeRunnable.Select(r => r.Core)];
        if (affectedCores.Count == 0)
        {
            _runSlicesByThread ??= _m.Slices.Where(s => s.Tid != 0).GroupBy(s => s.Identity).ToDictionary(g => g.Key, g => g.ToList());
            if (_runSlicesByThread.TryGetValue(st.Identity, out var threadSlices))
            {
                RunSlice? previous = null, next = null;
                foreach (RunSlice slice in threadSlices)
                {
                    if (slice.Start < w1 && slice.End > w0) affectedCores.Add(slice.Core);
                    else if (slice.End <= w0) previous = slice;
                    else if (slice.Start >= w1 && next is null) next = slice;
                }
                if (affectedCores.Count == 0)
                {
                    if (previous is { } p) affectedCores.Add(p.Core);
                    if (next is { } n) affectedCores.Add(n.Core);
                }
            }
        }
        longest = null;
        for (int i = lo; i < _t.Interrupts.Count && _t.Interrupts[i].Start < w1; i++)
        {
            InterruptRec r = _t.Interrupts[i];
            if (r.End <= w0 || !affectedCores.Contains(r.Core)) continue;
            if (longest is null || r.End - r.Start > longest.Value.End - longest.Value.Start) longest = r;
        }
        double longestMs = longest is { } li ? Stats.TicksToMs(li.End - li.Start) : 0;
        long paging = 0;
        _pagingByTid ??= _m.ResourceWaits.Where(w => w.State == TState.Paging).GroupBy(w => w.Identity).ToDictionary(g => g.Key, g => g.ToList());
        if (_pagingByTid.TryGetValue(st.Identity, out var pws))
            foreach (WaitSpan w in pws)
                if (w.End > w0 && w.Start < w1) paging += Math.Min(w.End, w1) - Math.Max(w.Start, w0);
        long window = Math.Max(1, w1 - w0);
        int b0 = _m.Bin(w0), b1 = _m.Bin(w1);
        double cpuSome = 0;
        for (int b = b0; b <= b1; b++) cpuSome = Math.Max(cpuSome, _m.CpuSome[b]);
        _starts ??= [.. _t.Processes.Where(p => p.Start && !p.Rundown).OrderBy(p => p.Time)];
        List<string> starts = [];
        for (int i = LowerBound(_starts, w0 - TimeSpan.TicksPerSecond * 3); i < _starts.Count && _starts[i].Time <= w1; i++)
            if (!starts.Contains(_starts[i].Name)) starts.Add(_starts[i].Name);
        if (starts.Count > 0) notes.Add("前 3 秒內啟動:" + string.Join("、", starts.Take(4)));
        if (longest is { } l) notes.Add($"同時段最長 {(l.IsDpc ? "DPC" : "ISR")} {Stats.Ms(longestMs)}({Routine(l.Routine)},CPU {l.Core})");
        if (runnableTicks > 0) notes.Add($"可執行但等 CPU {Stats.Ms(Stats.TicksToMs(runnableTicks))}");
        if (cpuSome > 0) notes.Add($"CPU 壓力 {Stats.Pct(cpuSome)}");

        bool direct = true;
        string cause, culprit, kind;
        if (longest is { } lr && longestMs >= Math.Min(1, gapMs * 0.25))
        { cause = "DPC/ISR 過長"; culprit = Routine(lr.Routine); kind = "驅動程式"; }
        else if (runnableTicks > window * 0.3)
        {
            cause = "CPU 競爭(排程延遲)";
            culprit = occupant == 0 ? "(核心閒置:C-state/核心停駐)" : occupant == uint.MaxValue ? "(未知)" : _id.Label(_id.Pid(occupant, w0), w0);
            kind = occupant == 0 ? "電源管理" : "行程";
        }
        else if (paging > window * 0.3) { cause = "分頁(記憶體)"; culprit = _id.ProcessName(st.Pid, w0); kind = "記憶體"; }
        else if (cpuSome >= 0.5) { cause = "CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)"; culprit = TopCpu(b0, b1); kind = "行程"; direct = !double.IsNaN(latMs); }
        else if (starts.Count > 0) { cause = "程式啟動期間(間接)"; culprit = starts[0]; kind = "行程"; direct = false; }
        else { cause = "未觸發(上游未送資料或計時器延遲)"; culprit = "(未知)"; kind = "未知"; direct = false; }
        return new DeadlineMiss(w0, w1, gapMs, latMs, cause, culprit, kind, string.Join(";", notes)) { Direct = direct };
    }

    private string TopCpu(int b0, int b1)
    {
        ProcessIdentity best = new(uint.MaxValue, long.MinValue);
        double max = 0;
        foreach (var (process, arr) in _m.ProcessCpuPerBin)
        {
            double s = 0;
            for (int b = b0; b <= b1; b++) s += arr[b];
            if (s > max) { max = s; best = process; }
        }
        return best.Pid == uint.MaxValue ? "(未知)" : _id.Label(best.Pid, best.StartTicks == long.MinValue ? _m.BinStart(b0) : best.StartTicks);
    }

    private static int LowerBound(List<InterruptRec> list, long time)
    {
        int lo = 0, hi = list.Count;
        while (lo < hi) { int mid = (lo + hi) >>> 1; if (list[mid].Start < time) lo = mid + 1; else hi = mid; }
        return lo;
    }

    private static int LowerBound(List<ProcRec> list, long time)
    {
        int lo = 0, hi = list.Count;
        while (lo < hi) { int mid = (lo + hi) >>> 1; if (list[mid].Time < time) lo = mid + 1; else hi = mid; }
        return lo;
    }

    private void ComputeFrames()
    {
        if (_t.Gpu is not { } gpu) return;
        foreach (var g in gpu.DmaPackets.Where(p => p.IsPresent && p.SubmittingProcessId is not null)
                     .GroupBy(p => _id.Process(p.SubmittingProcessId!.Value, p.SoftwareSubmitTime.Ticks)))
        {
            long[] times = [.. g.Select(p => p.SoftwareSubmitTime.Ticks).Distinct().Order()];
            if (times.Length < 60) continue;
            double[] gaps = new double[times.Length - 1];
            for (int i = 1; i < times.Length; i++) gaps[i - 1] = Stats.TicksToMs(times[i] - times[i - 1]);
            double[] sorted = [.. gaps];
            Array.Sort(sorted);
            double median = Stats.Percentile(sorted, 50);
            if (median > 50) continue; // < 20 fps 的串流不視為連續動畫
            long processTime = g.Key.StartTicks == long.MinValue ? times[0] : g.Key.StartTicks;
            FrameStream fs = new()
            {
                Process = g.Key, Label = _id.Label(g.Key.Pid, processTime), MedianMs = median, P99Ms = Stats.Percentile(sorted, 99), Frames = times.Length,
                FirstFrameTicks = times[0], LastFrameTicks = times[^1],
            };
            double limit = Math.Max(median * 2, median + 8);
            for (int i = 0; i < gaps.Length; i++)
                if (gaps[i] > limit && gaps[i] < 1000) fs.Hitches.Add((times[i], times[i + 1], gaps[i]));
            _frames.Add(fs);
        }
        _frames.Sort((a, b) => b.Hitches.Count.CompareTo(a.Hitches.Count));
    }

    // ───────────────────────────── 報表表格 ─────────────────────────────

    private List<UseRow> BuildUse(List<Finding> findings)
    {
        List<UseRow> rows = [];
        double util = _cpuUtil.Average(), some = _m.CpuSome.Average(), someP95 = Stats.Percentile(Stats.Sorted(_m.CpuSome), 95);
        bool cpuMeasured = _t.Switches.Count > 0;
        rows.Add(new("CPU", cpuMeasured ? $"{Stats.Pct(util)}(峰值 {Stats.Pct(_cpuUtil.Max())})" : "?",
            !cpuMeasured ? "?" : _m.HasReady ? $"some {Stats.Pct(some)},P95 {Stats.Pct(someP95)};喚醒延遲 P99 {Stats.Ms(Stats.Percentile(_wakeLatSorted, 99))}"
                        : $"some {Stats.Pct(some)}(僅搶佔,未開 DISPATCHER)",
            "?(WHEA 未收集)", cpuMeasured
                ? Consistent(Grade(someP95, 0.3, 0.6), findings.Any(f => f.Id is "cpu-saturation" or "cpu-spike"))
                : Status.Unknown,
            "some = 至少一個執行緒可執行卻等不到 CPU 的時間比例(Windows 定義,非 Linux PSI)"));
        long span = _m.End - _m.Start;
        double intr = _m.CoreInterruptTicks.Sum() / (double)span / _m.Cores;
        double maxCore = _m.CoreInterruptTicks.Max() / (double)span;
        double peakCore = _m.InterruptMaxCore.Max();
        rows.Add(new("CPU 子指標:DPC/ISR", $"{Stats.Pct(intr)}(單核最高 {Stats.Pct(maxCore)})",
            $"單核 bin 峰值 {Stats.Pct(peakCore)};≥1 ms 的 DPC/ISR {_drivers.Sum(d => d.Over1ms)} 次",
            "—", Consistent(Grade(peakCore, 0.1, 0.25), findings.Any(f => f.Id == "dpc-isr")),
            _t.Interrupts.Count == 0 ? "CPU 子指標,非獨立資源;需 DPC + INTERRUPT 旗標" : $"CPU 子指標,非獨立資源;最長單次 {Stats.Ms(_drivers.Select(d => d.MaxUs).DefaultIfEmpty(0).Max() / 1000)}"));
        string memUtil = "?";
        if (_t.Memory.Count > 0 && _t.Metadata.UsableMemorySizeBytes > 0)
        {
            double totalPages = _t.Metadata.UsableMemorySizeBytes / 4096.0;
            memUtil = $"可用最低 {Stats.Pct(_t.Memory.Min(m => m.AvailablePages) / totalPages)}";
        }
        double pagingSome = _m.PagingSome.Average();
        rows.Add(new("記憶體", memUtil,
            $"分頁停頓 some {Stats.Pct(pagingSome)};hard fault {_t.HardFaults.Count / _dur:F1}/s",
            "?(commit 失敗未收集)", Consistent(_t.HardFaults.Count == 0 && _t.Memory.Count == 0 ? Status.Unknown : Grade(Stats.Percentile(Stats.Sorted(_m.PagingSome), 95), 0.05, 0.2), findings.Any(f => f.Id == "memory")),
            "Windows hard-fault/paging wait 代理;不是 Linux memory PSI;full 未實作"));
        if (_diskObservedCount > 0)
        {
            double diskP95 = Stats.Percentile(_diskWorstLatSorted, 95);
            rows.Add(new("磁碟", $"最忙裝置 #{_diskWorstDevice} busy {Stats.Pct(_diskBusy.Average())}(峰值 {Stats.Pct(_diskBusy.Max())})",
                    $"Disk IO some {Stats.Pct(_m.DiskSome.Average())};平均並行度 {(_t.Disk.Where(d => d.End >= _m.Start && d.End <= _m.End).Sum(d => (double)(d.End - d.Start)) / (_m.End - _m.Start)):F2};最差裝置延遲 P95 {Stats.Ms(diskP95)}",
                "?(I/O 錯誤未收集)", Consistent(diskP95 >= 100 || Stats.Percentile(_diskWorstLatSorted, 99) >= 200 ? Status.Bad : Grade(diskP95, 50, 100), findings.Any(f => f.Id == "disk")),
                $"{_diskObservedCount / _dur:F1} IOPS;Disk IO some 只計同步 IRP 等待"));
        }
        else rows.Add(new("磁碟", "?", "?", "?", Status.Unknown, "需 DISK_IO 旗標"));
        rows.Add(_t.Net.Count > 0 || _t.NetControl.Count > 0
            ? new("網路", _t.Net.Count > 0 ? $"{_t.Net.Sum(n => (double)n.Size) / _dur / 1024 / 1024 * 8:F2} Mbps" : "?",
                NetSaturation(), NetErrors(), NetStatus(), "Mbps 是吞吐量,不是鏈路利用率;重傳列為錯誤代理,無鏈路分母")
            : new("網路", "?", "?", "?", Status.Unknown, "需 NETWORK_TCPIP 旗標"));
        rows.Add(_t.Gpu is { EngineExecutions.Count: > 0 }
            ? new("GPU", $"{_gpuTopEngine} {Stats.Pct(_gpuOverall)}(峰值 {Stats.Pct(_gpuBusy.Max())})", $"排隊 P95 {Stats.Ms(_gpuQueueP95Ms)}",
                TdrErrors(), Dev(DeviceSource.Gpu).Any() ? Status.Bad : Grade(_gpuBusy.Max(), 0.9, 0.98), "")
            : new("GPU", "?", "?", "?", Status.Unknown, "需 WithGpuMonitoring()"));
        AddDeviceUse(rows);
        double lockMs = _m.Threads.Values.Sum(s => Stats.TicksToMs(s.Time[(int)TState.Lock]));
        rows.Add(new("鎖(Windows 擴充)", "—", $"鎖等待 {lockMs / _dur:F0} ms/s;some {Stats.Pct(_m.LockSome.Average())}", "—",
            _t.Switches.Count == 0 ? Status.Unknown : Grade(lockMs / _dur, 200, 1000), "Windows TSA wait-reason 擴充,不是 Linux PSI;核心鎖:KeyedEvent/Resource/PushLock/Mutex"));
        double throttled = _m.Threads.Values.Sum(s => Stats.TicksToMs(s.Time[(int)TState.Throttled]));
        rows.Add(new("CPU 配額", "—", $"WrCpuRateControl {Stats.Ms(throttled)}", "—", throttled > 200 ? Status.Warn : Status.Ok, "Job 物件 CPU 速率限制"));
        if (_t.Frequency.Count > 0)
        {
            var valid = _freqBin.Where(f => !double.IsNaN(f)).ToArray();
            List<PowerRec> correlatedThermal = ThermalEventsOverlappingSymptoms(findings);
            int lowFrequencyBins = LowFreqBusyBins();
            rows.Add(new("CPU 頻率", $"平均 {valid.Average():F0}% 基頻", $"忙碌時 < 60% 的 bin:{LowFreqBusyBins()} 個",
                $"散熱事件 {ThermalEvents().Count} 筆;與症狀重疊 {correlatedThermal.Count} 筆",
                correlatedThermal.Count > 0 || lowFrequencyBins > 0 ? Status.Warn : Status.Ok, ""));
        }
        if (_t.PowerMonitoringEnabled || _t.Frequency.Count > 0 || _t.Power.Count > 0)
        {
            double[] busyFrequencies = [.. _freqBin.Where((frequency, bin) =>
                bin < _cpuUtil.Length && !double.IsNaN(frequency) && _cpuUtil[bin] >= 0.5)];
            List<PowerRec> thermal = ThermalEvents();
            List<PowerRec> correlatedThermal = ThermalEventsOverlappingSymptoms(findings);
            rows.Add(new("電源/熱(Windows 擴充)",
                busyFrequencies.Length > 0 ? $"忙碌時 Delivered Frequency 平均 {busyFrequencies.Average():F0}% 基頻" : "?",
                "? (C-state 喚醒延遲與 Core Parking 未量測)",
                $"熱事件 {thermal.Count} 筆;症狀時間窗重疊 {correlatedThermal.Count} 筆",
                correlatedThermal.Count > 0 ? Status.Warn : Status.Unknown,
                "證據列;熱事件不是直接的 CPU 封裝溫度,未以此列單獨扣分"));
        }
        return rows;
    }

    private int LowFreqBusyBins()
    {
        int n = 0;
        for (int b = 0; b < _freqBin.Length; b++)
            if (!double.IsNaN(_freqBin[b]) && _freqBin[b] < 60 && _cpuUtil[b] >= 0.5) n++;
        return n;
    }

    private List<PowerRec> ThermalEvents() => [.. _t.Power.Where(p => p.Kind is SystemPowerEventKind.ThermalPassiveCooling
        or SystemPowerEventKind.ExternalProcessorThrottle or SystemPowerEventKind.FirmwareFrequencyCap
        or SystemPowerEventKind.AcpiDevicePassiveCooling or SystemPowerEventKind.ProcessorPerfStatesDegraded)];

    private static Status Grade(double v, double warn, double bad) =>
        double.IsNaN(v) ? Status.Unknown : v >= bad ? Status.Bad : v >= warn ? Status.Warn : Status.Ok;

    private static Status Consistent(Status measured, bool hasFinding) =>
        hasFinding && measured is Status.Ok or Status.Unknown ? Status.Warn : measured;

    private List<RedRow> BuildRed(ApplicationStartupBuildResult startups)
    {
        List<RedRow> rows = [];
        foreach (PeriodicThread p in _periodic.Take(8))
        {
            double activeSeconds = Math.Max(1, ActiveSeconds([p.ActivationTimes], _m.Start, _m.End));
            double rate = p.Activations / activeSeconds;
            bool measurable = p.AudioLike || _m.HasReady;
            rows.Add(new($"即時週期:{p.Label}", $"{rate:F0}/s(週期 {p.PeriodMs:F1} ms,優先權 {p.Priority})",
                measurable ? $"{p.Misses.Count} 次逾時({p.Misses.Count / (activeSeconds / 60):F1}/活躍分)" : "?(需 DISPATCHER)",
                double.IsNaN(p.LatencyP99Ms) ? "喚醒延遲 ?(需 DISPATCHER)" : $"喚醒延遲 P99 {Stats.Ms(p.LatencyP99Ms)}",
                !measurable ? Status.Unknown : p.Misses.Count == 0 ? Status.Ok : p.Misses.Count >= 5 ? Status.Bad : Status.Warn,
                p.AudioLike ? "音訊引擎/音訊執行緒" : "MMCSS/即時優先權"));
        }
        foreach (FrameStream f in _frames.Take(5))
            rows.Add(new($"畫面 Present:{f.Label}", $"{1000 / f.MedianMs:F0} fps({f.Frames} 張)",
                $"{f.Hitches.Count} 次卡頓(>{Math.Max(f.MedianMs * 2, f.MedianMs + 8):F0} ms)",
                $"P50 {Stats.Ms(f.MedianMs)} / P99 {Stats.Ms(f.P99Ms)}", f.Hitches.Count == 0 ? Status.Ok : f.Hitches.Count >= 10 ? Status.Bad : Status.Warn, ""));
        if (_m.HasReady && _wakeLatSorted.Length > 0)
        {
            int slow = _hiPriWakeLatSorted.Count(l => l > 10);
            rows.Add(new("執行緒喚醒(優先權 ≥ 13)", $"{_hiPriWakeLatSorted.Length / _dur:F0}/s", $"{slow} 次 > 10 ms",
                $"P50 {Stats.Ms(Stats.Percentile(_hiPriWakeLatSorted, 50))} / P99 {Stats.Ms(Stats.Percentile(_hiPriWakeLatSorted, 99))}",
                Grade(Stats.Percentile(_hiPriWakeLatSorted, 99), 5, 20), "Ready → Running"));
        }
        if (_diskObservedCount > 0)
            rows.Add(new($"磁碟 I/O(裝置 #{_diskWorstDevice})", $"{_diskObservedCount / _dur:F1} IOPS", "?",
                $"P50 {Stats.Ms(Stats.Percentile(_diskWorstLatSorted, 50))} / P95 {Stats.Ms(Stats.Percentile(_diskWorstLatSorted, 95))} / P99 {Stats.Ms(Stats.Percentile(_diskWorstLatSorted, 99))}",
                Grade(Stats.Percentile(_diskWorstLatSorted, 95), 50, 200), ""));
        if (startups.Summary.Starts > 0)
        {
            string duration = startups.Summary.MedianMs is { } p50 && startups.Summary.P95Ms is { } p95
                ? $"P50 {Stats.Ms(p50)} / P95 {Stats.Ms(p95)}"
                : "首幀延遲未量得";
            rows.Add(new("應用啟動到首幀(DxgKrnl Present)", $"{startups.Summary.Starts / _dur:F1}/s ({startups.Summary.Starts} 次)",
                $"{startups.Summary.NoFirstPresentCount} 次未觀測首幀(不直接判為失敗)", duration,
                Status.Unknown, "僅適用於有畫面 Present 的應用；未觀測首幀可能是非 GUI 程式或追蹤未涵蓋，逾時門檻尚未校準"));
        }
        if (_t.Wmi.Count > 0)
            rows.Add(new("WMI 查詢", $"{_t.Wmi.Count / _dur:F1}/s", "?", "?", _t.Wmi.Count / _dur > 20 ? Status.Warn : Status.Ok, "WMI-Activity 11(只有起點)"));
        AddDeviceRed(rows);
        return rows;
    }

    private List<ProcessRow> BuildProcesses(Dictionary<ProcessIdentity, ProfileProcessStats> profileStats)
    {
        Dictionary<ProcessIdentity, double> imposed = [];
        foreach (var ((victim, culprit), ticks) in _m.OccupantBlame.Concat(_m.LockBlame))
            if (culprit.Pid != 0 && culprit != victim) imposed[culprit] = imposed.GetValueOrDefault(culprit) + Stats.TicksToMs(ticks);
        long span = _m.End - _m.Start;
        List<ProcessRow> rows = [];
        foreach (var g in _m.Threads.Values.Where(t => t.Pid != 0 && t.Pid != uint.MaxValue).GroupBy(t => t.ProcessIdentity))
        {
            double Sum(TState s) => g.Sum(t => Stats.TicksToMs(t.Time[(int)s]));
            double cpu = g.Sum(t => (double)t.OnCpu) / span / _m.Cores;
            double runnable = Sum(TState.Runnable) + Sum(TState.Preempted), paging = Sum(TState.Paging), disk = Sum(TState.DiskIO),
                lck = Sum(TState.Lock), intr = Sum(TState.Interrupted), thr = Sum(TState.Throttled);
            double suffered = runnable + paging + disk + lck + intr + thr;
            double imp = imposed.GetValueOrDefault(g.Key);
            string role = imp > suffered * 1.5 && imp > 100 ? "加害者" : suffered > imp * 1.5 && suffered > 100 ? "受害者" : imp + suffered > 100 ? "兩者" : "";
            long processTime = g.Key.StartTicks == long.MinValue ? _m.Start : g.Key.StartTicks;
            ProfileProcessStats? profile = profileStats.GetValueOrDefault(g.Key);
            rows.Add(new(_id.ProcessName(g.Key.Pid, processTime), g.Key.Pid,
                cpu * 100, imp, suffered, runnable, paging, disk, lck, intr, thr, role,
                Sum(TState.Running) / (_dur * 1000 * _m.Cores) * 100,
                profile?.Samples ?? 0, profile?.EstimatedCpuPercent ?? double.NaN, profile?.GraphId));
        }
        return [.. rows.OrderByDescending(r => Math.Max(r.ImposedMs, r.SufferedMs) + r.CpuPercent * _dur * 10).Take(30)];
    }

    private ProfileBuildResult BuildProfileReport()
    {
        List<ProfileEventInfo> profileEvents = [.. _t.Profiles
            .Where(p => p.InstructionPointer is > 0)
            .OrderBy(p => p.Timestamp)];
        if (profileEvents.Count == 0)
            return new(0, 0, 0, null, [], []);

        Dictionary<(long Time, uint Tid), StackRec> stacks = _t.Stacks
            .Where(s => s.Addresses.Length > 0)
            .GroupBy(s => (s.EventTime, s.Tid))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.Addresses.Length).First());
        Dictionary<(long Time, byte Processor), StackRec> stacksByProcessor = _t.Stacks
            .Where(s => s.Addresses.Length > 0)
            .GroupBy(s => (s.EventTime, s.Processor))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.Addresses.Length).First());
        Dictionary<(uint Pid, ulong Base, ulong Size, string Path), ModuleInfo> modules = [];
        Dictionary<string, string> normalizedImagePaths = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, bool> imageFileExists = new(StringComparer.OrdinalIgnoreCase);
        List<DbgHelpAddressSymbolRequest> symbolRequests = [];
        List<ProfileSamplePath> paths = [];
        int matchedStackCount = 0;

        foreach (ProfileEventInfo sample in profileEvents)
        {
            long time = sample.Timestamp.Ticks;
            StackRec? matchedStack = null;
            if (sample.ThreadId != uint.MaxValue && stacks.TryGetValue((time, sample.ThreadId), out StackRec exactStack))
                matchedStack = exactStack;
            else if (sample.ThreadId == uint.MaxValue &&
                     stacksByProcessor.TryGetValue((time, sample.ProcessorNumber), out StackRec processorStack))
                matchedStack = processorStack;

            uint tid = sample.ThreadId != uint.MaxValue ? sample.ThreadId : matchedStack?.Tid ?? uint.MaxValue;
            uint pid = sample.ProcessId != uint.MaxValue ? sample.ProcessId
                : tid != uint.MaxValue ? _id.Pid(tid, time)
                : matchedStack?.Pid ?? uint.MaxValue;
            if (pid == uint.MaxValue && matchedStack is { } stackProcess && stackProcess.Pid != uint.MaxValue)
                pid = stackProcess.Pid;
            ProcessIdentity process = _id.Process(pid, time);
            bool hasStack = matchedStack is { Addresses.Length: > 0 };
            if (hasStack) matchedStackCount++;
            List<ulong> addresses = hasStack ? [.. matchedStack!.Value.Addresses.Where(a => a != 0)] : [];
            ulong instructionPointer = sample.InstructionPointer!.Value;
            if (!addresses.Contains(instructionPointer)) addresses.Insert(0, instructionPointer);

            List<ProfileFrameSource> frames = [];
            foreach (ulong address in addresses.AsEnumerable().Reverse())
            {
                ImageRec? image = _mods.ResolveImage(address, pid);
                if (image is not { } moduleImage)
                {
                    frames.Add(new($"0x{address:X}", null));
                    continue;
                }

                string moduleName = Path.GetFileName(moduleImage.Name);
                string fallback = $"{moduleName}+0x{address - moduleImage.Base:X}";
                if (!normalizedImagePaths.TryGetValue(moduleImage.FullPath, out string? fullPath))
                    normalizedImagePaths[moduleImage.FullPath] = fullPath = NormalizeImagePath(moduleImage.FullPath);
                if (fullPath.Length == 0 || moduleImage.Size > uint.MaxValue)
                {
                    frames.Add(new(fallback, null));
                    continue;
                }
                if (!imageFileExists.TryGetValue(fullPath, out bool imageExists))
                    imageFileExists[fullPath] = imageExists = File.Exists(fullPath);
                if (!imageExists)
                {
                    frames.Add(new(fallback, null));
                    continue;
                }

                var moduleKey = (moduleImage.Pid, moduleImage.Base, moduleImage.Size, fullPath);
                if (!modules.TryGetValue(moduleKey, out ModuleInfo? module))
                {
                    module = new ModuleInfo
                    {
                        ProcessId = moduleImage.Pid,
                        LoadTime = new DateTime(moduleImage.Time),
                        FileName = fullPath,
                        ImageBase = moduleImage.Base,
                        ImageSize = moduleImage.Size,
                        ImageCheckSum = moduleImage.CheckSum,
                        TimeDateStamp = moduleImage.TimeDateStamp,
                    };
                    modules.Add(moduleKey, module);
                }

                DbgHelpAddressSymbolRequest request = new(module, address);
                symbolRequests.Add(request);
                frames.Add(new(fallback, request));
            }
            paths.Add(new(process, _id.ProcessName(pid, time), pid, time, frames, hasStack));
        }

        Dictionary<(ModuleInfo Module, ulong Address), DbgHelpAddressSymbolResult> resolvedSymbols = [];
        if (symbolRequests.Count > 0)
        {
            string[] symbolDirectories = [.. symbolRequests
                .Select(r => Path.GetDirectoryName(r.Module.FileName))
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => path!)
                .Distinct(StringComparer.OrdinalIgnoreCase)];
            string symbolPath = string.Join(Path.PathSeparator, symbolDirectories);
            DbgHelpSymbolResolutionOptions options = DbgHelpSymbolResolutionOptions.CreateLocalOnly(
                symbolPath, symbolDirectories);
            foreach (DbgHelpAddressSymbolResult result in DbgHelpAddressSymbolResolver.Resolve(symbolRequests, options))
                resolvedSymbols[(result.Module, result.Address)] = result;
        }

        int resolvedSymbolCount = resolvedSymbols.Values.Count(r => r.Status == HandlerSymbolResolutionStatus.Resolved);
        Dictionary<ProcessIdentity, Dictionary<string, int>> processStacks = [];
        Dictionary<ProcessIdentity, int> processSamples = [];
        Dictionary<ProcessIdentity, int> processMatchedStacks = [];
        Dictionary<string, int> machineStacks = [];
        foreach (ProfileSamplePath path in paths)
        {
            string[] frames = [.. path.Frames.Select(frame =>
            {
                if (frame.SymbolRequest is not { } request ||
                    !resolvedSymbols.TryGetValue((request.Module, request.Address), out DbgHelpAddressSymbolResult result) ||
                    result.Status != HandlerSymbolResolutionStatus.Resolved ||
                    string.IsNullOrWhiteSpace(result.SymbolName))
                    return frame.FallbackName;
                string symbol = $"{Path.GetFileName(request.Module.FileName)}!{result.SymbolName}";
                return result.SymbolDisplacement is > 0 ? $"{symbol}+0x{result.SymbolDisplacement:X}" : symbol;
            })];
            string folded = string.Join(';', frames.Select(SanitizeFoldedFrame));
            if (folded.Length == 0) folded = "(unknown)";
            if (!processStacks.TryGetValue(path.Process, out Dictionary<string, int>? stackCounts))
                processStacks[path.Process] = stackCounts = [];
            stackCounts[folded] = stackCounts.GetValueOrDefault(folded) + 1;
            processSamples[path.Process] = processSamples.GetValueOrDefault(path.Process) + 1;
            if (path.HasStack) processMatchedStacks[path.Process] = processMatchedStacks.GetValueOrDefault(path.Process) + 1;

            string processFrame = SanitizeFoldedFrame($"{path.ProcessName} ({path.Pid})");
            string machineFolded = $"{processFrame};{folded}";
            machineStacks[machineFolded] = machineStacks.GetValueOrDefault(machineFolded) + 1;
        }

        const int maxGraphs = 15;
        const int maxFoldedStacks = 400;
        List<ProfileFlamegraph> processGraphs = [];
        Dictionary<ProcessIdentity, ProfileProcessStats> processStats = [];
        foreach (var (process, count) in processSamples.OrderByDescending(p => p.Value).ThenBy(p => p.Key.Pid))
        {
            long processTime = process.StartTicks == long.MinValue ? _m.Start : process.StartTicks;
            string name = _id.ProcessName(process.Pid, processTime);
            double cpuPercent = count / (_dur * _m.Cores * 1000.0) * 100;
            string? graphId = null;
            if (processGraphs.Count < maxGraphs)
            {
                graphId = $"profile-p{process.Pid}-{process.StartTicks}";
                processGraphs.Add(new(graphId, name, process.Pid, count, 100.0 * count / paths.Count, cpuPercent,
                    processMatchedStacks.GetValueOrDefault(process), LimitFoldedStacks(processStacks[process], maxFoldedStacks)));
            }
            processStats[process] = new(count, cpuPercent, graphId);
        }

        ProfileFlamegraph machine = new("profile-machine", "全機", uint.MaxValue, paths.Count, 100,
            paths.Count / (_dur * _m.Cores * 1000.0) * 100, matchedStackCount,
            LimitFoldedStacks(machineStacks, maxFoldedStacks));
        return new(paths.Count, matchedStackCount, resolvedSymbolCount, machine, processGraphs, processStats);
    }

    private static List<FoldedProfileStack> LimitFoldedStacks(Dictionary<string, int> stacks, int limit)
    {
        var top = stacks.OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal).Take(limit).ToList();
        int other = stacks.Values.Sum() - top.Sum(s => s.Value);
        List<FoldedProfileStack> result = [.. top.Select(s => new FoldedProfileStack(s.Key, s.Value))];
        if (other > 0) result.Add(new("(other stacks)", other));
        return result;
    }

    private static string SanitizeFoldedFrame(string frame) =>
        frame.Replace(';', '_').Replace('\r', ' ').Replace('\n', ' ');

    private static string NormalizeImagePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        string normalized = Environment.ExpandEnvironmentVariables(path);
        if (normalized.StartsWith(@"\??\", StringComparison.Ordinal)) normalized = normalized[4..];
        const string systemRoot = @"\SystemRoot\";
        if (normalized.StartsWith(systemRoot, StringComparison.OrdinalIgnoreCase))
            normalized = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), normalized[systemRoot.Length..]);
        else if (normalized.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase))
            normalized = DevicePath.ToDosPath(normalized) ?? normalized;
        return normalized;
    }

    private static class DevicePath
    {
        [System.Runtime.InteropServices.DllImport(
            "kernel32.dll",
            EntryPoint = "QueryDosDeviceW",
            CharSet = System.Runtime.InteropServices.CharSet.Unicode,
            SetLastError = true)]
        private static extern uint QueryDosDevice(string deviceName, [System.Runtime.InteropServices.Out] char[] targetPath, uint max);

        public static string? ToDosPath(string path)
        {
            foreach (string drive in Environment.GetLogicalDrives())
            {
                char[] targetPath = new char[32768];
                if (QueryDosDevice(drive[..2], targetPath, (uint)targetPath.Length) == 0)
                    continue;
                int terminator = Array.IndexOf(targetPath, '\0');
                string device = new(targetPath, 0, terminator < 0 ? targetPath.Length : terminator);
                if (path.Equals(device, StringComparison.OrdinalIgnoreCase))
                    return drive;
                if (path.StartsWith(device + @"\", StringComparison.OrdinalIgnoreCase))
                    return drive[..2] + path[device.Length..];
            }
            return null;
        }
    }

    private ApplicationStartupBuildResult BuildApplicationStartups()
    {
        List<ApplicationStartupRow> rows = [];
        foreach (ProcRec start in _t.Processes.Where(p => p.Start && !p.Rundown && p.Time >= _m.Start && p.Time < _m.End)
                     .OrderBy(p => p.Time))
        {
            ProcessIdentity process = _id.Process(start.Pid, start.Time);
            long? firstPresent = _t.Presents
                .Where(p => p.Pid == start.Pid && p.Time >= start.Time && _id.Process(p.Pid, p.Time) == process)
                .Select(p => (long?)p.Time)
                .Min();
            long[] imageTimes = [.. _t.Images
                .Where(i => i.Pid == start.Pid && !i.Rundown && !i.Unload && i.Time >= start.Time &&
                            _id.Process(i.Pid, i.Time) == process && (firstPresent is null || i.Time <= firstPresent))
                .Select(i => i.Time)
                .Order()];
            long? firstImage = imageTimes.Length > 0 ? imageTimes[0] : null;
            long? lastImage = imageTimes.Length > 0 ? imageTimes[^1] : null;
            rows.Add(new(start.Name, start.Pid, (start.Time - _m.Start) / (double)TimeSpan.TicksPerSecond,
                firstImage is { } first ? Stats.TicksToMs(first - start.Time) : null,
                firstImage is { } firstLoad && lastImage is { } lastLoad ? Stats.TicksToMs(lastLoad - firstLoad) : null,
                firstPresent is { } present && lastImage is { } finalImage ? Stats.TicksToMs(present - finalImage) : null,
                firstPresent is { } frame ? Stats.TicksToMs(frame - start.Time) : null,
                firstPresent.HasValue));
        }

        double[] durations = [.. rows.Where(r => r.StartupMs.HasValue).Select(r => r.StartupMs!.Value).Order()];
        return new(new(rows.Count, durations.Length, rows.Count - durations.Length,
            durations.Length > 0 ? Stats.Percentile(durations, 50) : null,
            durations.Length > 0 ? Stats.Percentile(durations, 95) : null), rows);
    }

    private List<ProviderValidationRow> BuildProviderValidation(ProfileBuildResult profiles)
    {
            List<ProviderValidationRow> rows = [];

            void Add(string name, bool configuredEnabled, int events, int payloads, string detail)
            {
                bool? enabled = _t.MonitoringSelectionKnown ? configuredEnabled : null;
                string status = events > 0
                    ? payloads > 0 ? "有 payload 樣本" : "有事件、未解出 payload"
                    : enabled switch
                    {
                        true => "已啟用、期間未觸發",
                        false => "未啟用",
                        null => "啟用狀態未知、未觀察到事件",
                    };
                rows.Add(new(name, status, events, payloads, detail));
            }

            Add("Kernel CSwitch/ReadyThread", _t.KernelCpuMonitoringEnabled, _t.Switches.Count + _t.Readies.Count,
                _t.Switches.Count(s => s.OldTid != 0 || s.NewTid != 0) + _t.Readies.Count(r => r.Tid != 0),
                $"CSwitch {_t.Switches.Count}; ReadyThread {_t.Readies.Count}");
            Add("Kernel DPC/ISR", _t.KernelCpuMonitoringEnabled, _t.Interrupts.Count, _t.Interrupts.Count(i => i.Routine != 0),
                $"valid interval {_t.Interrupts.Count(i => i.End >= i.Start)}; invalid {_t.InvalidInterrupts}");
            Add("Kernel DiskIO", _t.DiskMonitoringEnabled, _t.Disk.Count, _t.Disk.Count(d => d.Size > 0 || d.IssuingTid != 0),
                $"synchronous IRP {_t.Disk.Count(d => d.IsSynchronous)}");
            Add("Kernel TcpIp", _t.NetworkMonitoringEnabled, _t.Net.Count + _t.NetControl.Count,
                _t.Net.Count(n => n.Size > 0) + _t.NetControl.Count,
                $"transfer {_t.Net.Count}; control {_t.NetControl.Count}");
            Add("Kernel Memory / HardFault", _t.MemoryMonitoringEnabled, _t.Memory.Count + _t.HardFaults.Count,
                _t.Memory.Count(m => m.AvailablePages > 0) + _t.HardFaults.Count(f => f.End >= f.Start),
                $"MemInfo {_t.Memory.Count}; HardFault {_t.HardFaults.Count}");
            Add("Kernel FileIO", _t.FileIoMonitoringEnabled, _t.FileIo.Count,
                _t.FileIo.Count(e => e.Fields.Count > 0 || e.FileName.Length > 0 || e.FileObject != 0 || e.Irp != 0),
                $"FileName {_t.FileIo.Count(e => e.FileName.Length > 0)}; FileObject {_t.FileIo.Count(e => e.FileObject != 0)}; IRP {_t.FileIo.Count(e => e.Irp != 0)}; opcodes {string.Join(",", _t.FileIo.Select(e => e.Opcode).Distinct().Order())}");

            List<KernelClassicEventInfo> alpc = [.. _t.KernelEvents.Where(e => e.ProviderId == TraceSessionBuilder.AlpcProviderGuid)];
            List<KernelClassicEventInfo> systemCalls = [.. _t.KernelEvents.Where(e => e.ProviderId != TraceSessionBuilder.AlpcProviderGuid)];
            Add("Kernel ALPC", _t.AlpcMonitoringEnabled, alpc.Count, alpc.Count(e => e.Fields.Count > 0),
                $"opcodes {string.Join(",", alpc.Select(e => e.Opcode).Distinct().Order())}; decoded fields {alpc.Sum(e => e.Fields.Count)}");
            Add("Kernel SystemCall", _t.SystemCallMonitoringEnabled, systemCalls.Count, systemCalls.Count(e => e.Fields.Count > 0),
                $"opcodes {string.Join(",", systemCalls.Select(e => e.Opcode).Distinct().Order())}; decoded fields {systemCalls.Sum(e => e.Fields.Count)}");
            HashSet<(long, uint)> switchOuts = _t.Switches.Where(s => s.OldTid != 0).Select(s => (s.Time, s.OldTid)).ToHashSet();
            HashSet<(long, uint)> switchIns = _t.Switches.Where(s => s.NewTid != 0).Select(s => (s.Time, s.NewTid)).ToHashSet();
            HashSet<(long, uint)> readyThreads = _t.Readies.Select(r => (r.Time, r.Tid)).ToHashSet();
            Add("Kernel Profile/Stack", _t.ProfileMonitoringEnabled || _t.StackMonitoringEnabled, _t.Profiles.Count + _t.Stacks.Count,
                _t.Profiles.Count(p => p.InstructionPointer is > 0) + _t.Stacks.Count(s => s.Addresses.Length > 0),
                    $"Profile {_t.Profiles.Count}; Profile stack match {profiles.MatchedStackCount}/{profiles.SampleCount}; " +
                    $"resolved symbols {profiles.ResolvedSymbolCount}; Stack {_t.Stacks.Count}; exact stack keys: switch-out {_t.Stacks.Count(s => switchOuts.Contains((s.EventTime, s.Tid)))}, " +
                    $"switch-in {_t.Stacks.Count(s => switchIns.Contains((s.EventTime, s.Tid)))}, ReadyThread {_t.Stacks.Count(s => readyThreads.Contains((s.EventTime, s.Tid)))}");
            Add("DxgKrnl GPU", _t.GpuMonitoringEnabled,
                (_t.Gpu?.DmaPackets.Count ?? 0) + (_t.Gpu?.EngineExecutions.Count ?? 0) + _t.DeviceEvents.Count(e => e.Source == DeviceSource.Gpu),
                (_t.Gpu?.DmaPackets.Count ?? 0) + (_t.Gpu?.EngineExecutions.Count ?? 0) + _t.DeviceEvents.Count(e => e.Source == DeviceSource.Gpu && e.Fields.Count > 0),
                $"DMA {_t.Gpu?.DmaPackets.Count ?? 0}; engine {_t.Gpu?.EngineExecutions.Count ?? 0}; TDR events {_t.DeviceEvents.Count(e => e.Source == DeviceSource.Gpu)}");
            Add("USB stack", _t.UsbMonitoringEnabled,
                _t.Usb is { } usb ? usb.Transfers.Count + usb.Errors.Count + usb.Devices.Count : 0,
                _t.Usb is { } u ? u.Transfers.Count + u.Errors.Count + u.Devices.Count(d => d.HardwareId.Length > 0) : 0,
                _t.Usb is { } data ? $"devices {data.Devices.Count}; transfers {data.Transfers.Count}; errors {data.Errors.Count}" : "USB parser returned no data source");
            Add("Kernel-PnP", _t.PnPMonitoringEnabled,
                _t.DeviceEvents.Count(e => e.Source == DeviceSource.PnP),
                _t.DeviceEvents.Count(e => e.Source == DeviceSource.PnP && e.Fields.Count > 0),
                $"event IDs {string.Join(",", _t.DeviceEvents.Where(e => e.Source == DeviceSource.PnP).Select(e => e.EventId).Distinct().Order())}");
            Add("WLAN-AutoConfig", _t.WlanMonitoringEnabled,
                _t.DeviceEvents.Count(e => e.Source == DeviceSource.Wlan),
                _t.DeviceEvents.Count(e => e.Source == DeviceSource.Wlan && e.Fields.Count > 0),
                $"event IDs {string.Join(",", _t.DeviceEvents.Where(e => e.Source == DeviceSource.Wlan).Select(e => e.EventId).Distinct().Order())}");
            Add("Microsoft-Windows-Audio", _t.AudioMonitoringEnabled,
                _t.DeviceEvents.Count(e => e.Source == DeviceSource.Audio),
                _t.DeviceEvents.Count(e => e.Source == DeviceSource.Audio && e.Fields.Count > 0),
                $"event IDs {string.Join(",", _t.DeviceEvents.Where(e => e.Source == DeviceSource.Audio).Select(e => e.EventId).Distinct().Order())}");
            Add("Win32k UI", _t.Win32kMonitoringEnabled,
                _t.DeviceEvents.Count(e => e.Source == DeviceSource.Win32k),
                _t.DeviceEvents.Count(e => e.Source == DeviceSource.Win32k && e.Fields.ContainsKey("DelayTimeMs")),
                $"DelayTimeMs {_t.DeviceEvents.Count(e => e.Source == DeviceSource.Win32k && e.Fields.ContainsKey("DelayTimeMs"))}");
            Add("WMI Activity", _t.WmiMonitoringEnabled, _t.Wmi.Count, _t.Wmi.Count(w => w.Operation.Length > 0),
                $"operations {_t.Wmi.Select(w => w.Operation).Distinct().Count()}");
            Add("CPU Power/Frequency/Thermal", _t.PowerMonitoringEnabled, _t.Frequency.Count + _t.Power.Count,
                _t.Frequency.Count(f => f.FreqPercent > 0) + _t.Power.Count(p => p.Text.Length > 0),
                $"frequency {_t.Frequency.Count}; power/thermal {_t.Power.Count}");
            List<DeviceEventRec> processorPower = [.. _t.DeviceEvents.Where(e => e.Source == DeviceSource.ProcessorPower)];
            Add("Processor-Power idle/core parking", _t.ProcessorIdleParkingMonitoringEnabled,
                processorPower.Count, processorPower.Count(e => e.Fields.Count > 0),
                $"ParkCore/SoftParked {_t.DeviceEvents.Count(e => e.Source == DeviceSource.ProcessorPower && (e.EventId == 14 || e.EventId == 138 && bool.TryParse(e.Get("SoftParked"), out bool parked) && parked))}; " +
                $"UnparkCore/SoftUnparked {_t.DeviceEvents.Count(e => e.Source == DeviceSource.ProcessorPower && (e.EventId == 15 || e.EventId == 138 && bool.TryParse(e.Get("SoftParked"), out bool parked) && !parked))}; " +
                $"event IDs {string.Join(",", processorPower.Select(e => e.EventId).Distinct().Order())}");

        return rows;
    }

    private List<HeatRow> BuildHeat()
    {
        List<HeatRow> rows =
        [
            new("CPU 使用率", "%", _cpuUtil, 0.8, 0.95),
            new("CPU 壓力 (some)", "%", _m.CpuSome, 0.3, 0.6),
        ];
        if (_t.Interrupts.Count > 0) rows.Add(new("DPC/ISR 單核最高", "%", _m.InterruptMaxCore, 0.1, 0.25));
        if (_t.HardFaults.Count > 0 || _m.PagingSome.Any(v => v > 0)) rows.Add(new("記憶體分頁停頓", "%", _m.PagingSome, 0.05, 0.2));
        if (_t.Disk.Count > 0) rows.Add(new("磁碟忙碌", "%", _diskBusy, 0.7, 0.95));
        if (_t.Gpu is { EngineExecutions.Count: > 0 }) rows.Add(new("GPU 最忙引擎", "%", _gpuBusy, 0.85, 0.97));
        rows.Add(new("鎖等待 (some)", "%", _m.LockSome, 0.5, 0.9));
        return rows;
    }

    private List<PowerSegmentRow> BuildPowerSegments()
    {
        List<PowerRec> changes = [.. _t.Power
            .Where(p => p.Kind == SystemPowerEventKind.PowerSourceChange && p.AcOnline.HasValue &&
                        p.Time >= _m.Start && p.Time <= _m.End)
            .OrderBy(p => p.Time)];

        List<PowerSegmentRow> segments = [];
        if (changes.Count == 0)
        {
            if (_t.PowerMonitoringEnabled) AddSegment(_m.Start, _m.End, null);
            return segments;
        }

        bool? sourceIsAc = null;
        long segmentStart = _m.Start;
        foreach (PowerRec change in changes)
        {
            long transition = Math.Clamp(change.Time, _m.Start, _m.End);
            AddSegment(segmentStart, transition, sourceIsAc);
            sourceIsAc = change.AcOnline;
            segmentStart = transition;
        }
        AddSegment(segmentStart, _m.End, sourceIsAc);
        return segments;

        void AddSegment(long start, long end, bool? isAc)
        {
            if (end <= start) return;
            double cpuWeighted = 0, cpuTicks = 0, frequencyWeighted = 0, frequencyTicks = 0;
            int cpuBins = 0;
            for (int bin = 0; bin < _m.Bins; bin++)
            {
                long binStart = _m.Start + bin * _m.BinTicks;
                long binEnd = Math.Min(_m.End, binStart + _m.BinTicks);
                long overlap = Math.Min(end, binEnd) - Math.Max(start, binStart);
                if (overlap <= 0) continue;
                if (bin < _cpuUtil.Length)
                {
                    cpuBins++;
                    cpuWeighted += _cpuUtil[bin] * overlap;
                    cpuTicks += overlap;
                }
                if (bin < _freqBin.Length && !double.IsNaN(_freqBin[bin]))
                {
                    frequencyWeighted += _freqBin[bin] * overlap;
                    frequencyTicks += overlap;
                }
            }

            List<PowerRec> thermal = ThermalEvents().Where(p => p.Time >= start && p.Time < end).ToList();
            double? maxTemperature = thermal.Where(p => p.TemperatureC.HasValue)
                .Select(p => p.TemperatureC!.Value).DefaultIfEmpty().Max();
            if (thermal.All(p => !p.TemperatureC.HasValue)) maxTemperature = null;
            segments.Add(new(
                isAc switch { true => "AC", false => "DC/電池", null => "未知" },
                (start - _m.Start) / (double)TimeSpan.TicksPerSecond,
                (end - _m.Start) / (double)TimeSpan.TicksPerSecond,
                cpuBins,
                cpuTicks > 0 ? cpuWeighted / cpuTicks * 100 : null,
                frequencyTicks > 0 ? frequencyWeighted / frequencyTicks : null,
                thermal.Count,
                maxTemperature));
        }
    }

    private List<CStateExitRow> BuildCStateExits()
    {
        int total = _t.Switches.Count(s => s.OldTid == 0 && s.NewTid != 0 && s.PreviousCState.HasValue);
        if (total == 0) return [];
        return [.. _t.Switches
            .Where(s => s.OldTid == 0 && s.NewTid != 0 && s.PreviousCState.HasValue)
            .GroupBy(s => (int)s.PreviousCState!.Value)
            .OrderBy(g => g.Key)
            .Select(g => new CStateExitRow(g.Key, g.Count(), 100.0 * g.Count() / total))];
    }

    private List<Marker> BuildMarkers(List<Finding> findings, List<ApplicationStartupRow> startups)
    {
        List<Marker> markers = [];
        double Sec(long t) => (t - _m.Start) / (double)TimeSpan.TicksPerSecond;
        foreach (PeriodicThread p in _periodic)
            foreach (DeadlineMiss miss in p.Misses)
                markers.Add(new(Sec(miss.Start), "即時逾時", $"{p.Label}:{miss.Cause}"));
        foreach (FrameStream f in _frames)
            foreach (var h in f.Hitches)
                markers.Add(new(Sec(h.Start), "畫面卡頓", $"{f.Label}:{h.Ms:F0} ms"));
        foreach (ProcRec p in _t.Processes.Where(p => p.Start && !p.Rundown && p.Time >= _m.Start && p.Time <= _m.End))
            markers.Add(new(Sec(p.Time), "程式啟動", p.Name));
        foreach (ApplicationStartupRow startup in startups.Where(s => s.StartupMs.HasValue))
            markers.Add(new(startup.StartSec + startup.StartupMs!.Value / 1000, "首幀 Present", $"{startup.Name} ({startup.Pid})"));
        foreach (PowerRec p in _t.Power.Where(p => p.Kind == SystemPowerEventKind.PowerSourceChange))
            markers.Add(new(Sec(p.Time), "AC/DC 供電", p.Text));
        foreach (PowerRec p in ThermalEvents()) markers.Add(new(Sec(p.Time), "散熱/降頻", p.Text));
        foreach (AudioPump p in Pumps())
            foreach (long t in p.LateTimes) markers.Add(new(Sec(t), "音訊 Pump 逾時", $"Pump {p.Instance}"));
        foreach (DeviceEventRec e in Dev(DeviceSource.Win32k))
            markers.Add(new(Sec(e.Time), "UI 延遲", $"{UiTarget(e)} {e.GetLong("DelayTimeMs")} ms ({e.Task})"));
        foreach (DeviceEventRec e in _t.DeviceEvents.Where(e => e.Source != DeviceSource.Audio &&
                     (e.Source == DeviceSource.ProcessorPower ? e.EventId is 14 or 15 or 138
                         : e.Source != DeviceSource.PnP || PnPFailureIds.Contains(e.EventId)
                             || PnPSurpriseRemovalIds.Contains(e.EventId) || PnPWatchdogIds.Contains(e.EventId))))
            markers.Add(new(Sec(e.Time), e.Source switch
            {
                DeviceSource.Gpu => "GPU TDR",
                DeviceSource.Wlan => "Wi-Fi",
                DeviceSource.ProcessorPower => e.EventId == 14 || e.EventId == 138 && bool.TryParse(e.Get("SoftParked"), out bool parked) && parked
                    ? "CPU 核心停放" : "CPU 核心解除停放",
                _ => "PnP",
            }, $"{e.EventId} {e.Task}"));
        foreach (NetCtlRec r in _t.NetControl.Where(r => r.Kind == TcpIpControlKind.Retransmit).Take(300))
            markers.Add(new(Sec(r.Time), "TCP 重傳", $"{P(r.Pid)} → {r.RemotePort}"));
        return markers;
    }

    private List<OffCpuWaitRow> BuildOffCpuWaitReport(out long totalWaitingTicks, out int matchedStackCount)
    {
        string[] categories = ["網路", "GPU", "輸入/UI", "檔案", "未知"];
        Dictionary<string, int> counts = categories.ToDictionary(c => c, _ => 0);
        Dictionary<string, long> ticks = categories.ToDictionary(c => c, _ => 0L);
        Dictionary<string, int> matched = categories.ToDictionary(c => c, _ => 0);
        Dictionary<string, Dictionary<string, int>> modules = categories.ToDictionary(c => c, _ => new Dictionary<string, int>());
        long waitingTicksTotal = _m.OffCpuWaits.Sum(w => w.WaitingTicks);
        totalWaitingTicks = waitingTicksTotal;
        matchedStackCount = 0;

        HashSet<(long Time, uint Tid)> switchIns = _t.Switches
            .Where(s => s.NewTid != 0)
            .Select(s => (s.Time, s.NewTid))
            .ToHashSet();
        Dictionary<uint, List<long>> switchInTimesByTid = _t.Switches
            .Where(s => s.NewTid != 0)
            .GroupBy(s => s.NewTid)
            .ToDictionary(g => g.Key, g => g.Select(s => s.Time).Order().ToList());
        Dictionary<(long Time, uint Tid), List<StackRec>> stacks = [];
        foreach (StackRec stack in _t.Stacks)
        {
            var key = (stack.EventTime, stack.Tid);
            if (stack.Addresses.Length == 0 || !switchIns.Contains(key)) continue;
            if (!stacks.TryGetValue(key, out List<StackRec>? list)) stacks[key] = list = [];
            list.Add(stack);
        }

        foreach (OffCpuWaitSpan wait in _m.OffCpuWaits)
        {
            string category = "未知";
            List<StackRec>? candidates = null;
            if (switchInTimesByTid.TryGetValue(wait.Tid, out List<long>? switchInTimes))
            {
                int index = switchInTimes.BinarySearch(wait.End);
                if (index < 0) index = ~index;
                if (index < switchInTimes.Count)
                {
                    long resumeTime = switchInTimes[index];
                    if (_m.ThreadAt(wait.Tid, resumeTime)?.Identity == wait.Identity)
                        stacks.TryGetValue((resumeTime, wait.Tid), out candidates);
                }
            }
            if (candidates is not null)
            {
                matchedStackCount++;
                List<(string Category, string Module)> matches = [];
                foreach (StackRec stack in candidates)
                    foreach (ulong address in stack.Addresses)
                    {
                        string? module = _mods.Resolve(address, stack.Pid);
                        if (module is null) continue;
                        if (ClassifyOffCpuModule(module) is { } kind)
                        {
                            matches.Add((kind, Path.GetFileName(module)));
                            break;
                        }
                    }

                string[] distinct = matches.Select(m => m.Category).Distinct(StringComparer.Ordinal).ToArray();
                if (distinct.Length == 1)
                {
                    category = distinct[0];
                    string moduleName = matches.First(m => m.Category == category).Module;
                    matched[category]++;
                    Dictionary<string, int> countsByModule = modules[category];
                    countsByModule[moduleName] = countsByModule.GetValueOrDefault(moduleName) + 1;
                }
                else matched[category]++;
            }
            counts[category]++;
            ticks[category] += wait.WaitingTicks;
        }

        return [.. categories
            .Select(c => new OffCpuWaitRow(c, counts[c], Stats.TicksToMs(ticks[c]),
                waitingTicksTotal > 0 ? 100.0 * ticks[c] / waitingTicksTotal : 0,
                matched[c],
                string.Join(", ", modules[c].OrderByDescending(kv => kv.Value).Take(3).Select(kv => $"{kv.Key}×{kv.Value}"))))
            .OrderByDescending(row => row.WaitMs)];
    }

    private static string? ClassifyOffCpuModule(string module)
    {
        string name = Path.GetFileName(module);
        if (name.Equals("afd.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("tcpip.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("netio.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("ndis.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("fwpkclnt.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("ws2_32.dll", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("mswsock.dll", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("winhttp.dll", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("wininet.dll", StringComparison.OrdinalIgnoreCase))
            return "網路";
        if (name.Equals("dxgkrnl.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("dxgmms2.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("dxgi.dll", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("d3d10.dll", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("d3d11.dll", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("d3d12.dll", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("nvlddmkm.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("amdkmdag.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("igdkmd64.sys", StringComparison.OrdinalIgnoreCase))
            return "GPU";
        if (name.Equals("win32k.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("win32kbase.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("win32kfull.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("win32u.dll", StringComparison.OrdinalIgnoreCase))
            return "輸入/UI";
        if (name.Equals("ntfs.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("refs.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("fltmgr.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("fastfat.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("volmgr.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("classpnp.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("storport.sys", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("stornvme.sys", StringComparison.OrdinalIgnoreCase))
            return "檔案";
        return null;
    }

    private List<Gap> BuildGaps(int offCpuMatchedStackCount, ProfileBuildResult profiles,
        ApplicationStartupBuildResult startups)
    {
        List<Gap> gaps = [];
        if (_t.Switches.Count == 0) gaps.Add(new("CPU/TSA", "CSwitch", "EVENT_TRACE_FLAG_CSWITCH"));
        if (_t.Readies.Count == 0) gaps.Add(new("喚醒延遲、喚醒鏈、鎖持有者回推", "ReadyThread", "EVENT_TRACE_FLAG_DISPATCHER"));
        if (_t.Interrupts.Count == 0) gaps.Add(new("DPC/ISR", "DPC/ISR 事件", "EVENT_TRACE_FLAG_DPC + EVENT_TRACE_FLAG_INTERRUPT"));
        else if (!_mods.HasKernelImages) gaps.Add(new("DPC/ISR 驅動程式名稱", "核心映像載入/rundown", "EVENT_TRACE_FLAG_IMAGE_LOAD"));
        if (!_t.MemoryMonitoringEnabled && _t.HardFaults.Count == 0) gaps.Add(new("記憶體飽和(hard fault)", "PageFault HardFault", "EVENT_TRACE_FLAG_MEMORY_HARD_FAULTS"));
        if (!_t.MemoryMonitoringEnabled && _t.Memory.Count == 0) gaps.Add(new("記憶體使用率", "Kernel-Memory MemInfo", "WithProvider(KernelMemoryProviderGuid, KernelMemoryMemInfoKeyword)"));
        if (_t.Disk.Count == 0) gaps.Add(new("磁碟 USE/RED", "DiskIo", "EVENT_TRACE_FLAG_DISK_IO"));
        if (_t.Net.Count == 0) gaps.Add(new("網路", "TcpIp/UdpIp", "EVENT_TRACE_FLAG_NETWORK_TCPIP"));
        if (_t.Gpu is not { EngineExecutions.Count: > 0 }) gaps.Add(new("GPU 與畫面 Present", "DxgKrnl", "WithGpuMonitoring()"));
        if (_t.Frequency.Count == 0) gaps.Add(new("CPU 實際頻率", "Processor-Power 111", "WithSystemPowerMonitoring(includeProcessorDeliveredFrequency: true)"));
        if (!_t.Power.Any(p => p.Kind == SystemPowerEventKind.PowerSourceChange))
            gaps.Add(new("AC/DC 電源來源", "未觀察到 Kernel-Power 105;目前來源未知", "WithSystemPowerMonitoring()"));
        gaps.Add(new("C-state 停留與深 C-state 喚醒",
            "已列出 CSwitch idle-exit PreviousCState 原始值分布；尚無各 C-state residency 或按 state 分組的 Ready-to-Running 延遲",
            "Kernel-Processor-Power idle accounting/rundown 欄位需另行驗證；PreviousCState 只表示 idle loop 中最後進入的狀態"));
        if (!_t.ProcessorIdleParkingMonitoringEnabled && !Dev(DeviceSource.ProcessorPower).Any())
            gaps.Add(new("CPU Core Parking", "本次擷取未啟用 ParkCore/UnparkCore 事件", "WithSystemPowerMonitoring(includeProcessorIdleAndParking: true)"));
        else if (!_t.DeviceEvents.Any(e => e.Source == DeviceSource.ProcessorPower &&
                     (e.EventId is 14 or 15 || e.EventId == 138 && bool.TryParse(e.Get("SoftParked"), out _))))
            gaps.Add(new("CPU Core Parking", "已啟用事件來源，但本次 trace 未觀察到 ParkCore/UnparkCore 轉換", "延長追蹤並在低負載/電池狀態觀察"));
        if (_t.Stacks.Count == 0) gaps.Add(new("呼叫堆疊(鎖/喚醒位置)", "StackWalk", "WithKernelStackTracing(ContextSwitch/ReadyThread),--stacks"));
        if (!_t.Win32kMonitoringEnabled && !Dev(DeviceSource.Win32k).Any())
            gaps.Add(new("UI 延遲", "Win32k UIUnresponsiveness 事件", "WithWin32kUiMonitoring()"));
        if (_t.Usb is not { Transfers.Count: > 0 }) gaps.Add(new("USB", "UCX/USBHUB3", "WithUsbMonitoring()"));
        if (_t.NetControl.Count == 0) gaps.Add(new("網路重傳/連線失敗", "TcpIp 控制事件", "EVENT_TRACE_FLAG_NETWORK_TCPIP"));
        if (!_t.PnPMonitoringEnabled && !Dev(DeviceSource.PnP).Any()) gaps.Add(new("PnP 裝置事件", "Kernel-PnP", "WithPnPMonitoring()"));
        if (!_t.WlanMonitoringEnabled && !Dev(DeviceSource.Wlan).Any()) gaps.Add(new("Wi-Fi 連線事件", "WLAN-AutoConfig", "WithWlanMonitoring()"));
        if (!_t.AudioMonitoringEnabled && !Dev(DeviceSource.Audio).Any()) gaps.Add(new("音訊引擎 Pump/glitch", "Microsoft-Windows-Audio", "WithAudioGlitchMonitoring()(需有播放音訊)"));
        if (profiles.SampleCount == 0)
            gaps.Add(new("On-CPU 火焰圖", "PerfInfo SampledProfile 與 Profile StackWalk", "--profile"));
        else if (profiles.MatchedStackCount == 0)
            gaps.Add(new("On-CPU 火焰圖", "Profile 樣本沒有精確匹配的呼叫堆疊;僅能顯示指令位址", "WithKernelStackTracing(Profile)"));
        else if (profiles.ResolvedSymbolCount == 0)
            gaps.Add(new("On-CPU 火焰圖符號", "本機映像/PDB 沒有解析出函式名稱;圖表使用模組+位移", "將與 ETL 相符的映像及 PDB 放在本機符號路徑"));
        if (_t.Presents.Count == 0)
            gaps.Add(new("應用啟動到首幀", "DxgKrnl Present 事件", "WithGpuMonitoring();首幀只適用於圖形應用"));
        else if (startups.Summary.Starts == 0)
            gaps.Add(new("應用啟動到首幀", "追蹤期間沒有 ProcessStart 事件", "在擷取期間啟動目標應用"));
        else if (startups.Summary.FirstPresentCount == 0)
            gaps.Add(new("應用啟動到首幀", $"{startups.Summary.Starts} 次啟動均沒有可配對的首幀 Present;不等同啟動失敗",
                "確認目標是圖形應用且 GPU Present 擷取涵蓋啟動"));
        else if (startups.Summary.NoFirstPresentCount > 0)
            gaps.Add(new("應用啟動到首幀", $"{startups.Summary.NoFirstPresentCount} 次啟動沒有可配對的首幀 Present;可能是非 GUI 程式或資料被截斷",
                "只對有畫面 Present 的目標判定啟動完成"));
        gaps.Add(new("Memory/Disk full PSI", "全執行緒同時停頓定義", "尚未實作;目前只提供 some 與 stall 總秒數"));
        gaps.Add(new("網路 loopback 分離", "TcpIp 位址資訊", "尚未實作位址分層,loopback 不應納入對外 Mbps"));
        string offCpuGap = _t.Stacks.Count == 0 ? "沒有 StackWalk 樣本"
            : _m.OffCpuWaits.Count > 0 && offCpuMatchedStackCount == 0 ? "沒有對應到兜底 Waiting 的 switch-in 堆疊"
            : "目前只依模組名稱啟發式分類";
        gaps.Add(new("Off-CPU Stack 分類", offCpuGap + "；未解析函式符號，分類須以 Unknown 及模組證據解讀",
            _t.Stacks.Count == 0 ? "使用 --stacks 擷取 CSwitch/ReadyThread 堆疊" : "報告端 PDB 符號解析與更多已知場景驗證尚未完成"));
        gaps.Add(new("IOCP/ALPC/FileIO 深度事件", "IOQueue/ALPC/FileIO", "尚未支援專屬配對與佇列等待"));
        gaps.Add(new("Baseline diff", "兩份 report.json", "尚未支援 --baseline"));
        gaps.Add(new("門檻校準場景", "已知負載 ETL", "尚未完成實機校準場景"));
        gaps.Add(new("面向子分數", "畫面/記憶體/處理器公式", "尚未定案,目前只顯示整體分數"));
        gaps.Add(new("儲存/網卡硬體錯誤", "WHEA、Storport 重設、NDIS", "尚未支援"));
        return gaps;
    }
}
