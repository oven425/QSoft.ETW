using QSoft.ETW;

namespace ConsoleApp_SystemHealth;

// 裝置層:USB、網路連線品質、Wi-Fi、PnP、GPU TDR、音訊引擎(Pump/glitch)。
internal sealed partial class Analyzer
{
    // USBD_STATUS_CANCELED / STATUS_CANCELLED:裝置進入選擇性暫停或關閉時取消 pending URB,屬正常行為。
    private const uint UsbdStatusCanceled = 0xC0010000;
    private const uint NtStatusCancelled = 0xC0000120;

    private static readonly HashSet<ushort> PnPFailureIds = [219, 401, 411, 860];
    private static readonly HashSet<ushort> PnPSurpriseRemovalIds = [1010, 1011];
    private static readonly HashSet<ushort> PnPWatchdogIds = [902, 904];

    private IEnumerable<DeviceEventRec> Dev(DeviceSource s) => _t.DeviceEvents.Where(e => e.Source == s);

    private static bool UsbRealFailure(UsbTransferRecord t) =>
        !t.IsSuccess && t.UsbdStatus != UsbdStatusCanceled && t.NtStatus != NtStatusCancelled;

    // NTSTATUS 錯誤(0xC0000000 以上);欄位可能以有號或無號整數輸出。
    private static bool IsNtError(long status) => status < 0 ? (uint)(int)status >= 0xC0000000 : status >= 0xC0000000;

    private string UsbName(ulong handle)
    {
        UsbDeviceRecord? d = _t.Usb?.Devices.FirstOrDefault(d => d.Handle == handle);
        if (d is null) return $"USB 0x{handle:X}";
        string id = d.HardwareId.Length > 0 ? d.HardwareId : d.IsRootHub ? "Root hub" : $"0x{handle:X}";
        return d.Description.Length > 0 ? $"{d.Description} ({id})" : id;
    }

    private static string PnPDevice(DeviceEventRec e)
    {
        foreach (string k in (string[])["DeviceInstanceId", "InstanceId", "Device", "DriverName", "DeviceId", "ServiceName"])
            if (e.Get(k) is { Length: > 0 } v) return v;
        return e.Fields.Values.FirstOrDefault(v => v.Contains('\\')) ?? "(未知裝置)";
    }

    private static string Fields(DeviceEventRec e, int max = 200)
    {
        string s = string.Join(";", e.Fields.Where(f => !f.Key.EndsWith("Length", StringComparison.Ordinal)).Select(f => $"{f.Key}={f.Value}"));
        return s.Length > max ? s[..max] + "…" : s;
    }

    private static string PortName(ushort port) => port switch
    {
        443 => "443 HTTPS", 80 => "80 HTTP", 53 => "53 DNS", 3389 => "3389 RDP", 445 => "445 SMB", 8080 => "8080", 5228 => "5228 Google",
        _ => port.ToString(),
    };

    private static readonly HashSet<ushort> Win32kUiEventIds = [.. TraceSessionBuilder.Win32kUiDelayEventIds];

    private string UiTarget(DeviceEventRec e)
    {
        string path = e.Get("ImagePath");
        string name = path.Length > 0 ? Path.GetFileName(path) : e.Pid != 0 ? _id.Label(e.Pid, e.Time) : "(未知行程)";
        string pidSuffix = $" ({e.Pid})";
        if (e.Pid != 0 && name.EndsWith(pidSuffix, StringComparison.OrdinalIgnoreCase))
            name = name[..^pidSuffix.Length];
        return e.Pid != 0 ? $"{name} ({e.Pid})" : name;
    }

    private static long SpanOverlap(long start, long end, long from, long to) =>
        Math.Max(0, Math.Min(end, to) - Math.Max(start, from));

    private string UiTsaContext(DeviceEventRec e, double delayMs)
    {
        if (e.Tid == 0 || _m.ThreadAt(e.Tid, e.Time) is not { } thread || (e.Pid != 0 && thread.Pid != e.Pid))
            return "Win32k 事件未對應到核心排程執行緒;只有 UI 延遲量測,無法做 TSA 歸因";

        long to = e.Time;
        long from = Math.Max(_m.Start, to - (long)(delayMs * TimeSpan.TicksPerMillisecond));
        if (to <= from) return "事件延遲區間超出追蹤範圍";

        ThreadIdentity identity = thread.Identity;
        long running = _m.Slices.Where(s => s.Identity == identity).Sum(s => SpanOverlap(s.Start, s.End, from, to));
        var runnable = _m.Runnable.Where(s => s.Identity == identity)
            .Select(s => (Span: s, Ticks: SpanOverlap(s.Start, s.End, from, to))).Where(x => x.Ticks > 0).ToList();
        var waits = _m.ResourceWaits.Where(w => w.Identity == identity)
            .Select(w => (Span: w, Ticks: SpanOverlap(w.Start, w.End, from, to))).Where(x => x.Ticks > 0).ToList();

        List<string> states = [];
        if (running > 0) states.Add($"執行 {Stats.TicksToMs(running):F0} ms");
        long queue = runnable.Sum(x => x.Ticks);
        if (queue > 0) states.Add($"可執行但等 CPU {Stats.TicksToMs(queue):F0} ms");
        foreach (var g in waits.GroupBy(x => x.Span.State).OrderByDescending(g => g.Sum(x => x.Ticks)).Take(3))
            states.Add($"{g.Key} {Stats.TicksToMs(g.Sum(x => x.Ticks)):F0} ms");
        if (states.Count == 0) return $"TID {e.Tid} 有核心追蹤,但此延遲窗內未找到對應狀態";

        var top = runnable.Where(x => x.Span.OccupantTid is not (0 or uint.MaxValue))
            .GroupBy(x => _id.Process(_id.Pid(x.Span.OccupantTid, x.Span.Start), x.Span.Start))
            .Select(g => (Process: g.Key, Ticks: g.Sum(x => x.Ticks)))
            .OrderByDescending(x => x.Ticks).FirstOrDefault();
        string blame = top.Ticks > 0 ? $";主要 CPU 佔用者 {P(top.Process)} ({Stats.TicksToMs(top.Ticks):F0} ms overlap)" : "";
        return $"TID {e.Tid} TSA({string.Join("、", states)}){blame};為時間窗重疊,不單獨證明因果";
    }

    // 21. RED:UI 輸入/訊息處理延遲(Win32k MessageCheckDelay/InputProcessDelay)
    // [分類] RED-Duration | 資料: Win32k UIUnresponsiveness DelayTimeMs | 分母: UI 延遲事件數/追蹤秒數 | 判讀: 事件延遲窗的 TSA 是相關性,背景 UI 不進前景 SLO
    private void RuleUiResponsiveness(List<Finding> findings, List<Check> healthy)
    {
        var events = Dev(DeviceSource.Win32k).Where(e => Win32kUiEventIds.Contains(e.EventId))
            .Select(e => (Event: e, Ms: e.GetLong("DelayTimeMs")))
            .Where(x => x.Ms > 0)
            .OrderBy(x => x.Event.Time)
            .ToList();
        if (events.Count == 0)
        {
            if (_t.Win32kMonitoringEnabled)
                healthy.Add(new("UI 訊息/輸入延遲", "擷取期間沒有 Win32k 延遲事件"));
            return;
        }

        double[] durations = Stats.Sorted(events.Select(e => (double)e.Ms));
        double max = durations[^1];
        int significant = events.Count(e => e.Ms >= 100);
        Severity severity = max >= 2000 || significant >= 10 ? Severity.High
            : max >= 500 || significant >= 3 ? Severity.Medium
            : Severity.Low;
        Finding f = new()
        {
            Id = "ui-responsiveness",
            Severity = severity,
            Score = max + significant * 100,
            Title = $"UI 輸入/訊息處理延遲:{events.Count} 次(最長 {max:F0} ms)",
            Symptom = "視窗操作遲鈍、程式短暫顯示「沒有回應」",
            Resource = "應用程式 UI 執行緒",
            Mechanism = "Win32k 偵測到輸入或訊息檢查處理延遲",
            Confidence = Confidence.High,
            ConfidenceReason = "Microsoft-Windows-Win32k UIUnresponsiveness 事件直接提供 DelayTimeMs;延遲窗內的 TSA 是相關性分析",
            Method = "RED(Errors=延遲事件、Duration=DelayTimeMs) + TSA",
            Summary = $"Win32k 記錄 {events.Count} 次 UI 延遲({events.Count / _dur * 60:F2} 次/分,分母為擷取 {_dur:F1} 秒;Win32k 只在延遲時發事件,無總訊息數可作分母),P50 {Stats.Ms(Stats.Percentile(durations, 50))},P95 {Stats.Ms(Stats.Percentile(durations, 95))},最長 {Stats.Ms(max)}。此欄位是事件所量到的延遲,不等同視窗整段無回應的總時間。",
            Recommendation = "先檢查證據中的目標程式;若 TSA 顯示 CPU 排隊、磁碟/分頁或鎖等待,再處理對應資源。若主要為執行時間,檢查該程式 UI 執行緒是否執行耗時工作。",
        };
        if (events.Any(e => e.Ms > 200 && IsForegroundAt(e.Event.Pid, e.Event.Time) == true))
            f.SloDimensions.Add(SloDimension.Ui);
        var selectedEvents = events.OrderByDescending(e => e.Ms).Take(10)
            .Concat(events.Take(10))
            .DistinctBy(e => (e.Event.Time, e.Event.EventId))
            .OrderBy(e => e.Event.Time);
        foreach (var x in selectedEvents)
        {
            DeviceEventRec e = x.Event;
            string task = e.Task.Length > 0 ? e.Task : e.EventId switch
            {
                37 => "InputProcessDelay", 38 => "MessageCheckDelay",
                172 => "ImmersiveInputProcessDelay", 173 => "ImmersiveMessageCheckDelay", _ => "UI delay",
            };
            string age = e.Get("TimeSinceOldestInputMs") is { Length: > 0 } a ? $";最舊輸入等待 {a} ms" : "";
            f.Evidence.Add($"{Sec(e.Time):F2}s {task} {UiTarget(e)}:{x.Ms} ms{age};{UiTsaContext(e, x.Ms)}");
            f.Windows.Add(new(Sec(e.Time) - x.Ms / 1000.0, Sec(e.Time), $"{UiTarget(e)} {x.Ms} ms"));
            if (e.Pid != 0)
            {
                string target = UiTarget(e);
                int existing = f.Victims.FindIndex(v => v.Name == target);
                if (existing < 0) f.Victims.Add(new(target, "行程", 1, "次 UI 延遲"));
                else f.Victims[existing] = f.Victims[existing] with { Value = f.Victims[existing].Value + 1 };
            }
        }
        findings.Add(f);
    }

    // ── 音訊引擎 Pump(Audio 135/140):每次處理間隔與工作時間 ──
    private sealed record AudioPump(string Instance, int Passes, double PeriodMs, int Late, double MaxGapMs, int Overruns, double WorkP99Ms, double BudgetMs,
        List<long> LateTimes);

    private List<AudioPump>? _pumps;

    // [分類] RED-Errors | 資料: Audio Pump pass、TimeDelta 與 WorkDuration | 分母: Pump pass 數 | 判讀: 間隔超過 1.5 個裝置週期算 late,>50 週期視為重啟
    private List<AudioPump> Pumps()
    {
        if (_pumps is not null) return _pumps;
        _pumps = [];
        var audio = Dev(DeviceSource.Audio).ToList();
        foreach (var g in audio.Where(e => e.EventId is 135 or 140).GroupBy(e => e.Get("PumpInstance")))
        {
            var pos = g.Where(e => e.EventId == 135).ToList();
            var work = g.Where(e => e.EventId == 140).ToList();
            double period = pos.Select(e => e.GetLong("DevicePeriod")).Where(v => v > 0).DefaultIfEmpty(100000).First();
            List<long> late = [];
            double maxGap = 0;
            foreach (DeviceEventRec e in pos)
            {
                double delta = e.GetLong("TimeDelta");
                // 超過 50 個週期視為串流停止後重新開始,不算延遲。
                if (delta <= period * 1.5 || delta > period * 50) continue;
                late.Add(e.Time);
                maxGap = Math.Max(maxGap, delta);
            }
            double budget = work.Select(e => e.GetLong("MaxWorkDuration")).Where(v => v > 0).DefaultIfEmpty((long)period).First();
            double[] durations = Stats.Sorted(work.Select(e => e.GetLong("WorkDuration") / 10000.0));
            _pumps.Add(new(g.Key, pos.Count, period / 10000, late.Count, maxGap / 10000,
                work.Count(e => e.GetLong("WorkDuration") > budget), Stats.Percentile(durations, 99), budget / 10000, late));
        }
        _pumps.Sort((a, b) => b.Passes.CompareTo(a.Passes));
        return _pumps;
    }

    // 15. RED:音訊引擎(Pump 延遲、glitch 事件)
    // [分類] RED-Errors | 資料: Audio Pump late、overrun 與 glitch events | 分母: Pump pass 或明確事件數 | 判讀: Pump 未啟動標未量測,不宣稱音訊正常
    private void RuleAudioEngine(List<Finding> findings, List<Check> healthy)
    {
        var glitches = Dev(DeviceSource.Audio).Where(e => e.EventId is not (135 or 140)).ToList();
        var pumps = Pumps();
        if (pumps.Count == 0 && glitches.Count == 0) return;
        int late = pumps.Sum(p => p.Late), over = pumps.Sum(p => p.Overruns);
        if (glitches.Count == 0 && late == 0 && over == 0)
        {
            int passes = pumps.Sum(p => p.Passes);
            if (passes >= 100)
                healthy.Add(new("音訊引擎", $"{pumps.Count} 個串流、{passes} 次處理,無延遲或 glitch;工作時間 P99 {Stats.Ms(pumps.Max(p => p.WorkP99Ms))}"));
            return;
        }
        Finding f = new()
        {
            Id = "audio-engine",
            Severity = glitches.Count >= 3 || late >= 10 ? Severity.High : Severity.Medium,
            Score = glitches.Count * 50 + late * 20 + over * 5,
            Title = $"音訊引擎延遲:{late} 次處理逾時" + (glitches.Count > 0 ? $"、{glitches.Count} 個 glitch 事件" : "") + (over > 0 ? $"、{over} 次工作超時" : ""),
            Symptom = "聲音斷續、爆音",
            Resource = "音訊引擎(audiodg)",
            Mechanism = "音訊 Pump 未在裝置週期內完成處理,硬體緩衝區可能欠載",
            Confidence = Confidence.High,
            ConfidenceReason = "Microsoft-Windows-Audio 引擎自身的 Pump 計時/glitch 事件(直接量測,不是推論)",
            Method = "RED(Rate=處理次數、Errors=逾時/glitch、Duration=間隔與工作時間)",
            Summary = $"音訊 Pump 正常每 {pumps.FirstOrDefault()?.PeriodMs ?? 10:F0} ms 處理一次;間隔超過 1.5 個週期 {late} 次(最長 {Stats.Ms(pumps.Select(p => p.MaxGapMs).DefaultIfEmpty(0).Max())})," +
                      $"單次處理超過預算 {over} 次。",
            Recommendation = "對照同時間的「即時逾時」與 DPC/ISR 發現;音訊 Pump 延遲多由 DPC 過長或 CPU 飽和造成。",
        };
        f.SloDimensions.Add(SloDimension.Audio);
        foreach (AudioPump p in pumps)
            f.Evidence.Add($"Pump {p.Instance}:{p.Passes} 次、週期 {p.PeriodMs:F1} ms,逾時 {p.Late} 次,工作 P99 {Stats.Ms(p.WorkP99Ms)}/預算 {Stats.Ms(p.BudgetMs)}");
        foreach (var g in glitches.GroupBy(e => (e.EventId, e.Task)).OrderByDescending(g => g.Count()).Take(5))
            f.Evidence.Add($"glitch 事件 {g.Key.EventId}「{g.Key.Task}」× {g.Count()}:{Fields(g.First(), 160)}");
        foreach (long t in pumps.SelectMany(p => p.LateTimes).Concat(glitches.Select(g => g.Time)).Order().Take(20))
        {
            int b = _m.Bin(t);
            f.Windows.Add(new(Sec(t) - 0.05, Sec(t) + 0.05, $"CPU 壓力 {Stats.Pct(_m.CpuSome[b])}、DPC 單核 {Stats.Pct(_m.InterruptMaxCore[b])}"));
        }
        findings.Add(f);
    }

    // 16. USE:USB(錯誤、反覆斷線、喚醒過慢)
    // [分類] RED-Errors | 資料: USB URB status、port 與 power transition | 分母: USB transfer/事件數 | 判讀: 正常取消與真實傳輸錯誤分開
    private void RuleUsb(List<Finding> findings, List<Check> healthy)
    {
        if (_t.Usb is not { } usb || (usb.Transfers.Count == 0 && usb.Devices.Count == 0)) return;
        var failed = usb.Transfers.Where(UsbRealFailure).ToList();
        double failRatio = usb.Transfers.Count == 0 ? 0 : failed.Count / (double)usb.Transfers.Count;
        var disconnects = usb.PortStatusChanges.GroupBy(p => (p.HubHandle, p.PortNumber))
            .Select(g => (Port: g.Key, Drops: g.OrderBy(p => p.Timestamp).Zip(g.OrderBy(p => p.Timestamp).Skip(1)).Count(x => x.First.IsConnected && !x.Second.IsConnected),
                Times: g.Where(p => !p.IsConnected).Select(p => p.Timestamp.Ticks).ToList()))
            .Where(x => x.Drops > 0).ToList();
        var slowResume = usb.PowerTransitions.Where(p => p.Kind == UsbPowerTransitionKind.D0Entry && p.Duration?.TotalMilliseconds >= 500).ToList();
        bool errors = usb.Errors.Count > 0 || (failed.Count >= 5 && failRatio >= 0.01);
        if (!errors && disconnects.Count == 0 && slowResume.Count == 0)
        {
            healthy.Add(new("USB", $"{usb.Devices.Count(d => !d.IsRootHub)} 個裝置,{usb.Transfers.Count / _dur:F0} URB/s,失敗 {failed.Count} 筆,無斷線"));
            return;
        }
        if (errors)
        {
            Finding f = new()
            {
                Id = "usb-errors",
                Severity = usb.Errors.Count >= 10 || failRatio >= 0.05 ? Severity.Medium : Severity.Low,
                Score = usb.Errors.Count * 5 + failed.Count,
                Title = $"USB 傳輸錯誤:{failed.Count} 筆失敗({Stats.Pct(failRatio)})" + (usb.Errors.Count > 0 ? $"、{usb.Errors.Count} 個錯誤事件" : ""),
                Symptom = "USB 裝置(滑鼠、耳機、攝影機)延遲、斷續或失效",
                Resource = "USB",
                Mechanism = "URB 傳輸失敗(STALL、逾時、CRC 等;已排除正常的取消)",
                Confidence = Confidence.High,
                ConfidenceReason = "USB 堆疊(UCX/USBHUB3)URB 完成狀態",
                Method = "USE(Errors)",
                Summary = "非取消類的 URB 失敗或 USB 錯誤事件;偶發的控制端點 STALL 常見,持續大量失敗才代表線材/供電/驅動問題。",
                Recommendation = "更換連接埠或線材、避免無供電的 Hub;更新晶片組/USB 控制器驅動程式。",
            };
            foreach (var g in failed.GroupBy(t => t.DeviceHandle).OrderByDescending(g => g.Count()).Take(5))
                f.Culprits.Add(new(UsbName(g.Key), "USB 裝置", g.Count(), "筆失敗",
                    $"USBD 0x{g.GroupBy(t => t.UsbdStatus).OrderByDescending(x => x.Count()).First().Key:X8},{g.First().TransferType}"));
            foreach (UsbErrorRecord e in usb.Errors.Take(6))
                f.Evidence.Add($"{Sec(e.Timestamp.Ticks):F2}s {e.Provider} {e.EventId} {e.TaskName}:{(e.Details.Length > 150 ? e.Details[..150] + "…" : e.Details)}");
            findings.Add(f);
        }
        if (disconnects.Count > 0)
        {
            int drops = disconnects.Sum(d => d.Drops);
            Finding f = new()
            {
                Id = "usb-disconnect",
                Severity = disconnects.Any(d => d.Drops >= 2) ? Severity.High : Severity.Low,
                Score = drops * 10,
                Title = $"USB 裝置斷線:{drops} 次" + (disconnects.Any(d => d.Drops >= 2) ? "(同一連接埠反覆斷線)" : ""),
                Symptom = "USB 裝置突然失效後重新出現、音訊裝置切換",
                Resource = "USB 連接埠",
                Mechanism = "Hub 連接埠回報連線中斷(拔除、供電不足、線材接觸不良)",
                Confidence = Confidence.Medium,
                ConfidenceReason = "USBHUB3 連接埠狀態;無法分辨是使用者拔除還是異常斷線",
                Method = "USE(Errors)",
                Summary = "若期間沒有手動拔插,代表連接埠或線材不穩定。",
                Recommendation = "檢查線材與連接埠;若為外接 Hub 改用有供電的 Hub。",
            };
            foreach (var d in disconnects)
            {
                UsbDeviceRecord? hub = usb.Devices.FirstOrDefault(x => x.Handle == d.Port.HubHandle);
                f.Culprits.Add(new($"{(hub is null ? "Hub" : UsbName(hub.Handle))} 連接埠 {d.Port.PortNumber}", "USB 連接埠", d.Drops, "次斷線"));
                foreach (long t in d.Times.Take(5)) f.Windows.Add(new(Sec(t), Sec(t) + 0.1, $"連接埠 {d.Port.PortNumber} 斷線"));
            }
            findings.Add(f);
        }
        if (slowResume.Count > 0)
        {
            Finding f = new()
            {
                Id = "usb-resume",
                Severity = Severity.Low,
                Score = slowResume.Max(p => p.Duration!.Value.TotalMilliseconds) / 100,
                Title = $"USB 裝置喚醒過慢:{slowResume.Count} 次 ≥ 500 ms(最長 {slowResume.Max(p => p.Duration!.Value.TotalMilliseconds):F0} ms)",
                Symptom = "滑鼠/鍵盤閒置後第一下沒反應",
                Resource = "USB 電源管理",
                Mechanism = "選擇性暫停(selective suspend)後恢復 D0 耗時過長",
                Confidence = Confidence.High,
                ConfidenceReason = "USB D0Entry 開始/完成事件",
                Method = "RED(Duration)",
                Summary = "裝置從低功耗恢復到可用狀態的時間過長。",
                Recommendation = "在電源選項停用 USB 選擇性暫停,或在裝置管理員取消「允許電腦關閉這個裝置以節省電源」。",
            };
            foreach (var g in slowResume.GroupBy(p => p.Handle).OrderByDescending(g => g.Count()).Take(5))
                f.Culprits.Add(new(UsbName(g.Key), "USB 裝置", g.Max(p => p.Duration!.Value.TotalMilliseconds), "ms 最長", $"{g.Count()} 次"));
            findings.Add(f);
        }
    }

    // 17. USE:網路連線品質(TCP 重傳、連線失敗)
    // [分類] RED-Errors | 資料: TCP retransmit/connect failure events | 分母: send/connect 代理數 | 判讀: 無鏈路分母時明示為錯誤代理,不稱網路利用率
    private void RuleNetwork(List<Finding> findings, List<Check> healthy)
    {
        if (_t.Net.Count == 0 && _t.NetControl.Count == 0) return;
        // Loopback 不經實體鏈路,其重傳與送出都不納入外部網路錯誤率;位址未知(舊 ETL/缺 daddr)保守視為外部並揭露。
        var retransAll = _t.NetControl.Where(n => n.Kind == TcpIpControlKind.Retransmit).ToList();
        var retrans = retransAll.Where(n => n.Loopback != true).ToList();
        int loopbackRetrans = retransAll.Count - retrans.Count;
        int sends = _t.Net.Count(n => n.Send && n.Loopback != true);
        int loopbackSends = _t.Net.Count(n => n.Send && n.Loopback == true);
        int unknownAddress = retrans.Count(n => n.Loopback is null) + _t.Net.Count(n => n.Send && n.Loopback is null);
        double? ratioValue = Analyzer.RetransmitPerSendEvent(retrans.Count, sends);
        double ratio = ratioValue ?? 0;
        int connects = _t.NetControl.Count(n => n.Kind == TcpIpControlKind.Connect);
        var retry = _t.NetControl.Where(n => n.Kind == TcpIpControlKind.Reconnect && n.Loopback != true).ToList();
        var fails = _t.NetControl.Where(n => n.Kind == TcpIpControlKind.Fail).ToList();
        bool badRetrans = retrans.Count >= 20 && (ratioValue is null || ratio >= 0.02);
        bool badConnect = (retry.Count >= 30 && retry.Count >= connects * 0.3) || fails.Count >= 30;
        string loopbackNote = $"loopback 排除:重傳 {loopbackRetrans}、送出 {loopbackSends};位址未知 {unknownAddress} 筆(視為外部)";
        if (!badRetrans && !badConnect)
        {
            // 沒有送出事件就沒有分母,不能宣稱網路健康。
            if (sends > 0)
                healthy.Add(new("網路連線", $"TCP 重傳 {retrans.Count} 次({Stats.Pct(ratio)} 每送出事件,代理門檻未校準),連線 {connects} 次、重試 {retry.Count} 次;{loopbackNote}"));
            return;
        }
        if (badRetrans)
        {
            var bins = new double[_m.Bins];
            foreach (NetCtlRec r in retrans) bins[_m.Bin(r.Time)]++;
            Finding f = new()
            {
                Id = "net-retransmit",
                Severity = ratioValue is null ? Severity.Medium : ratio >= 0.05 ? Severity.High : Severity.Medium,
                Score = ratio * 1000 + retrans.Count / 10.0,
                Title = ratioValue is null
                    ? $"TCP 重傳 {retrans.Count} 次(沒有送出事件可作分母)"
                    : $"TCP 重傳(代理比率) {Stats.Pct(ratio)}:{retrans.Count} 次/{sends} 送出事件",
                Symptom = "網頁/串流卡頓、視訊會議斷續、下載變慢",
                Resource = "網路",
                Mechanism = "封包遺失或延遲(Wi-Fi 訊號、壅塞、遠端伺服器)",
                Confidence = ratioValue is null ? Confidence.Low : Confidence.Medium,
                ConfidenceReason = ratioValue is null
                    ? "只有重傳次數,沒有送出事件分母,無法判斷比例"
                    : "Kernel TcpIp 重傳事件 ÷ 送出事件是代理比率(非 segment 遺失率),2%/5% 門檻尚未經實機校準",
                Method = "USE(Errors=重傳)",
                Summary = ratioValue is null
                    ? $"沒有送出事件可作分母,不計算重傳代理比率;{loopbackNote}。"
                    : $"目前分母是送出事件數,不是 segment/封包總數;>2% 為自訂代理門檻,不宣稱精確遺失率;{loopbackNote}。",
                Recommendation = "比較有線與 Wi-Fi;檢查 Wi-Fi 訊號與頻段;若集中在單一遠端連接埠則可能是對方伺服器問題。",
            };
            foreach (var g in retrans.GroupBy(r => _id.Process(r.Pid, r.Time)).OrderByDescending(g => g.Count()).Take(5))
                f.Culprits.Add(new(P(g.Key), "行程", g.Count(), "次重傳",
                    "遠端連接埠:" + string.Join("、", g.GroupBy(r => r.RemotePort).OrderByDescending(x => x.Count()).Take(3).Select(x => $"{PortName(x.Key)}×{x.Count()}"))));
            foreach (var w in Windows(b => bins[b] >= 5).Take(10)) f.Windows.Add(Window(w, $"重傳 {Range(bins, w.From, w.To).Sum():F0} 次"));
            findings.Add(f);
        }
        if (badConnect)
        {
            Finding f = new()
            {
                Id = "net-connect",
                Severity = Severity.Low,
                Score = retry.Count + fails.Count,
                Title = $"TCP 連線重試/失敗偏多:重試 {retry.Count} 次、失敗 {fails.Count} 次(成功連線 {connects} 次)",
                Symptom = "程式連線逾時、開啟緩慢",
                Resource = "網路",
                Mechanism = "SYN 未回應(目標無法連線、防火牆、DNS 指向錯誤)",
                Confidence = Confidence.Medium,
                ConfidenceReason = "Kernel TcpIp 連線事件;背景程式連不上已關閉的服務也會產生",
                Method = "RED(Errors)",
                Summary = "大量連線重試多為背景程式持續連線到無法到達的位址,通常不影響前景,但會延遲該程式的功能。",
                Recommendation = "找出下列行程與目標連接埠,確認其伺服器/Proxy 設定。",
            };
            foreach (var g in retry.GroupBy(r => _id.Process(r.Pid, r.Time)).OrderByDescending(g => g.Count()).Take(5))
                f.Culprits.Add(new(P(g.Key), "行程", g.Count(), "次重試",
                    "遠端連接埠:" + string.Join("、", g.GroupBy(r => r.RemotePort).OrderByDescending(x => x.Count()).Take(3).Select(x => $"{PortName(x.Key)}×{x.Count()}"))));
            findings.Add(f);
        }
    }

    // 18. Wi-Fi 中斷/連線失敗
    // [分類] RED-Errors | 資料: WLAN connect/disconnect/block events | 分母: WLAN 事件數 | 判讀: 事件是連線品質證據,不進症狀 SLO 扣分
    private void RuleWlan(List<Finding> findings, List<Check> healthy)
    {
        var wlan = Dev(DeviceSource.Wlan).ToList();
        var drops = wlan.Where(e => e.EventId is 8002 or 8003 or 8004).ToList();
        if (drops.Count == 0)
        {
            if (_t.WlanMonitoringEnabled && wlan.Count > 0) healthy.Add(new("Wi-Fi", $"{wlan.Count} 個連線事件,無中斷/失敗"));
            else if (_t.WlanMonitoringEnabled && wlan.Count == 0) healthy.Add(new("Wi-Fi", "provider 已啟用且期間沒有連線變化"));
            return;
        }
        Finding f = new()
        {
            Id = "wlan",
            Severity = drops.Count >= 2 ? Severity.High : Severity.Medium,
            Score = drops.Count * 30,
            Title = $"Wi-Fi 中斷/連線失敗:{drops.Count} 次",
            Symptom = "網路突然斷線、視訊/串流中斷",
            Resource = "Wi-Fi",
            Mechanism = "無線連線中斷(訊號、漫遊、驅動程式、電源管理)",
            Confidence = Confidence.High,
            ConfidenceReason = "WLAN-AutoConfig 事件 8002/8003/8004",
            Method = "USE(Errors)",
            Summary = "期間 Wi-Fi 連線被中斷或無法建立;原因代碼見證據欄。",
            Recommendation = "檢查訊號強度與 AP;更新 Wi-Fi 驅動程式;在網卡進階設定停用省電模式。",
        };
        foreach (DeviceEventRec e in drops.Take(8))
        {
            string kind = e.EventId switch { 8002 => "連線失敗", 8003 => "已中斷", _ => "被封鎖" };
            f.Evidence.Add($"{Sec(e.Time):F2}s {kind}:{Fields(e)}");
            f.Windows.Add(new(Sec(e.Time), Sec(e.Time) + 1, $"Wi-Fi {kind}"));
        }
        findings.Add(f);
    }

    // 19. PnP:裝置啟動失敗、意外移除、Watchdog、反覆列舉、啟動緩慢
    // [分類] RED-Errors | 資料: Kernel-PnP start/failure/removal events | 分母: 裝置事件數 | 判讀: 依事件 ID 與時間間隔判斷裝置錯誤
    private void RulePnP(List<Finding> findings, List<Check> healthy)
    {
        var pnp = Dev(DeviceSource.PnP).ToList();
        var failures = pnp.Where(e => PnPFailureIds.Contains(e.EventId) || (e.EventId == 218 && IsNtError(e.GetLong("Status")))).ToList();
        var removals = pnp.Where(e => PnPSurpriseRemovalIds.Contains(e.EventId)).ToList();
        var watchdog = pnp.Where(e => PnPWatchdogIds.Contains(e.EventId)).ToList();
        int reenum = pnp.Count(e => e.EventId == 810);
        List<(string Device, double Ms, long Time)> slow = [];
        Dictionary<string, long> begins = [];
        foreach (DeviceEventRec e in pnp.Where(e => e.EventId is 216 or 218).OrderBy(e => e.Time))
        {
            string key = PnPDevice(e);
            if (e.EventId == 216) begins[key] = e.Time;
            else if (begins.Remove(key, out long t0) && e.Time - t0 >= TimeSpan.TicksPerSecond * 2)
                slow.Add((key, Stats.TicksToMs(e.Time - t0), t0));
        }
        bool storm = reenum >= Math.Max(10, _dur / 30);
        if (failures.Count == 0 && removals.Count == 0 && watchdog.Count == 0 && slow.Count == 0 && !storm)
        {
            if (_t.PnPMonitoringEnabled)
                healthy.Add(new("裝置(PnP)", pnp.Count == 0 ? "provider 已啟用且期間沒有裝置變化" : $"{pnp.Count} 個 PnP 事件,無啟動失敗/意外移除"));
            return;
        }
        if (failures.Count > 0 || watchdog.Count > 0 || removals.Count > 0)
        {
            Finding f = new()
            {
                Id = "pnp",
                Severity = watchdog.Count > 0 ? Severity.High : removals.Count >= 2 || failures.Count >= 3 ? Severity.Medium : Severity.Low,
                Score = watchdog.Count * 50 + removals.Count * 20 + failures.Count * 10,
                Title = "裝置異常:" + string.Join("、", new[]
                {
                    failures.Count > 0 ? $"{failures.Count} 次啟動/設定失敗" : "",
                    removals.Count > 0 ? $"{removals.Count} 次意外移除" : "",
                    watchdog.Count > 0 ? $"{watchdog.Count} 次 PnP Watchdog(驅動程式卡住)" : "",
                }.Where(s => s.Length > 0)),
                Symptom = "裝置消失/無法使用、插拔後無反應、系統短暫凍結",
                Resource = "裝置驅動程式(PnP)",
                Mechanism = "驅動程式啟動失敗、硬體意外中斷連線,或驅動程式處理 PnP 要求過久",
                Confidence = Confidence.High,
                ConfidenceReason = "Kernel-PnP 事件(219/401/411/860 失敗、1010/1011 意外移除、902/904 Watchdog)",
                Method = "USE(Errors)",
                Summary = "以下裝置在擷取期間發生 PnP 錯誤;問題碼可在裝置管理員的裝置狀態中對照。",
                Recommendation = "更新或重新安裝列出裝置的驅動程式;意外移除多為線材/連接埠/供電問題。",
            };
            foreach (var g in failures.Concat(removals).Concat(watchdog).GroupBy(PnPDevice).OrderByDescending(g => g.Count()).Take(6))
                f.Culprits.Add(new(g.Key, "裝置", g.Count(), "次", string.Join("、", g.Select(e => $"{e.EventId} {e.Task}").Distinct().Take(3))));
            foreach (DeviceEventRec e in failures.Concat(removals).Concat(watchdog).OrderBy(e => e.Time).Take(8))
            {
                f.Evidence.Add($"{Sec(e.Time):F2}s {e.EventId}「{e.Task}」:{Fields(e)}");
                f.Windows.Add(new(Sec(e.Time), Sec(e.Time) + 0.5, $"PnP {e.EventId}"));
            }
            findings.Add(f);
        }
        if (slow.Count > 0)
        {
            Finding f = new()
            {
                Id = "pnp-slow-start",
                Severity = slow.Max(s => s.Ms) >= 10000 ? Severity.Medium : Severity.Low,
                Score = slow.Max(s => s.Ms) / 100,
                Title = $"裝置啟動緩慢:{slow.Count} 個裝置 ≥ 2 秒(最長 {Stats.Ms(slow.Max(s => s.Ms))})",
                Symptom = "插入裝置或喚醒後裝置很久才可用",
                Resource = "裝置驅動程式(PnP)",
                Mechanism = "驅動程式 StartDevice 處理過久",
                Confidence = Confidence.High,
                ConfidenceReason = "Kernel-PnP 216→218 開始/結束時間",
                Method = "RED(Duration)",
                Summary = "裝置從開始啟動到完成的時間過長。",
                Recommendation = "更新該裝置驅動程式。",
            };
            foreach (var s in slow.OrderByDescending(s => s.Ms).Take(6)) f.Culprits.Add(new(s.Device, "裝置", s.Ms, "ms"));
            findings.Add(f);
        }
        if (storm)
        {
            findings.Add(new Finding
            {
                Id = "pnp-reenum",
                Severity = Severity.Low,
                Score = reenum,
                Title = $"裝置樹反覆重新列舉:{reenum} 次",
                Symptom = "間歇卡頓、裝置管理員閃爍",
                Resource = "PnP 管理員",
                Mechanism = "驅動程式或軟體反覆要求重新掃描裝置",
                Confidence = Confidence.Medium,
                ConfidenceReason = "Kernel-PnP 810 ReenumerateDeviceTree 次數",
                Method = "Workload Characterization",
                Summary = "正常情況下只有插拔裝置時才會重新列舉。",
                Recommendation = "檢查是否有裝置反覆連線,或有管理工具持續掃描硬體。",
            });
        }
    }

    // 20. GPU TDR
    // [分類] RED-Errors | 資料: DxgKrnl TDR 事件 | 分母: 啟用期間觀察到的 TDR 數 | 判讀: provider 未啟用時維持未量測,零事件只代表未觀察到
    private void RuleTdr(List<Finding> findings, List<Check> healthy)
    {
        var tdr = Dev(DeviceSource.Gpu).ToList();
        if (!_t.GpuMonitoringEnabled && tdr.Count == 0) return;
        if (tdr.Count == 0) { healthy.Add(new("GPU 穩定性", "沒有 TDR(GPU 逾時重設)")); return; }
        var timeouts = tdr.Where(e => e.EventId is 540 or 541).ToList();
        Finding f = new()
        {
            Id = "gpu-tdr",
            Severity = timeouts.Count > 0 ? Severity.Critical : Severity.High,
            Score = tdr.Count * 100,
            Title = $"GPU 逾時重設(TDR):{Math.Max(timeouts.Count, tdr.Count(e => e.EventId == 547))} 次",
            Symptom = "畫面黑屏/凍結數秒後恢復、「顯示驅動程式已停止回應並已復原」",
            Resource = "GPU",
            Mechanism = "GPU 引擎超過 TDR 逾時(預設 2 秒)未回應,系統重設顯示驅動程式",
            Confidence = Confidence.High,
            ConfidenceReason = "DxgKrnl 540/541 TDR 事件",
            Method = "USE(Errors)",
            Summary = "TDR 代表顯示驅動程式或 GPU 硬體異常,所有使用 GPU 的程式都會受影響。",
            Recommendation = "更新顯示驅動程式;檢查 GPU 溫度與超頻設定;若反覆發生請檢查硬體。",
        };
        foreach (DeviceEventRec e in tdr.Take(8))
        {
            f.Evidence.Add($"{Sec(e.Time):F2}s {e.EventId}「{e.Task}」:{Fields(e)}");
            f.Windows.Add(new(Sec(e.Time), Sec(e.Time) + 2, "TDR"));
        }
        findings.Add(f);
    }

    // ── USE/RED 表格補充 ──
    // [分類] USE-Errors | 資料: USB、網路、Wi-Fi、PnP、GPU 與 audio errors | 分母: 對應 transfer/request/event 數 | 判讀: 各資源使用自己的分母,不可混成單一錯誤率
    private void AddDeviceUse(List<UseRow> rows)
    {
        if (_t.Usb is { } usb && (usb.Transfers.Count > 0 || usb.Devices.Count > 0))
        {
            int failed = usb.Transfers.Count(UsbRealFailure);
            int drops = usb.PortStatusChanges.Count(p => !p.IsConnected);
            rows.Add(new("USB [Windows 診斷]", $"{usb.Devices.Count(d => !d.IsRootHub)} 個裝置,{usb.Transfers.Count / _dur:F0} URB/s",
                $"D0 喚醒最長 {usb.PowerTransitions.Where(p => p.Kind == UsbPowerTransitionKind.D0Entry).Select(p => p.Duration?.TotalMilliseconds ?? 0).DefaultIfEmpty(0).Max():F0} ms",
                $"URB 失敗 {failed}/{usb.Transfers.Count}({(usb.Transfers.Count == 0 ? "分母未量測" : Stats.Pct(failed / (double)usb.Transfers.Count))})、錯誤事件 {usb.Errors.Count}、斷線 {drops}",
                usb.Errors.Count >= 10 || drops >= 2 ? Status.Bad : usb.Errors.Count > 0 || failed >= 5 || drops > 0 ? Status.Warn : Status.Ok,
                "Windows 診斷擴充,不是 USE 資源;已排除正常的 URB 取消"));
        }
        var pnp = Dev(DeviceSource.PnP).ToList();
        int pnpErr = pnp.Count(e => PnPFailureIds.Contains(e.EventId) || PnPSurpriseRemovalIds.Contains(e.EventId) || PnPWatchdogIds.Contains(e.EventId));
        rows.Add(new("裝置(PnP) [Windows 診斷]", _t.PnPMonitoringEnabled || pnp.Count > 0 ? $"{pnp.Count} 個事件" : "?",
            _t.PnPMonitoringEnabled || pnp.Count > 0 ? $"Watchdog {pnp.Count(e => PnPWatchdogIds.Contains(e.EventId))}、重新列舉 {pnp.Count(e => e.EventId == 810)}" : "?",
            _t.PnPMonitoringEnabled || pnp.Count > 0 ? $"失敗/意外移除 {pnpErr}" : "?",
            !_t.PnPMonitoringEnabled && pnp.Count == 0 ? Status.Unknown : pnp.Any(e => PnPWatchdogIds.Contains(e.EventId)) ? Status.Bad : pnpErr > 0 ? Status.Warn : Status.Ok, "Windows 診斷擴充,不是 USE 資源;Kernel-PnP"));
        var wlan = Dev(DeviceSource.Wlan).ToList();
        int wdrop = wlan.Count(e => e.EventId is 8002 or 8003 or 8004);
        int wifiFailed = wlan.Count(e => e.EventId == 8002);
        int wifiAttempts = Math.Max(wlan.Count(e => e.EventId == 8000), wlan.Count(e => e.EventId is 8001 or 8002));
        string wifiErrors = !_t.WlanMonitoringEnabled && wlan.Count == 0 ? "?" :
            $"連線失敗 {wifiFailed}/{wifiAttempts} 次嘗試({(wifiAttempts == 0 ? "分母未量測" : Stats.Pct(wifiFailed / (double)wifiAttempts))})、" +
            $"中斷 {wlan.Count(e => e.EventId == 8003)}、封鎖 {wlan.Count(e => e.EventId == 8004)}";
        rows.Add(new("Wi-Fi [Windows 診斷]", "?", "?", wifiErrors,
            !_t.WlanMonitoringEnabled && wlan.Count == 0 ? Status.Unknown : wdrop >= 2 ? Status.Bad : wdrop > 0 ? Status.Warn : Status.Ok, "Windows 診斷擴充,不是 USE 資源;WLAN-AutoConfig"));
        var pumps = Pumps();
        int glitch = Dev(DeviceSource.Audio).Count(e => e.EventId is not (135 or 140));
        if (pumps.Count > 0 || glitch > 0 || _t.AudioMonitoringEnabled)
        {
            bool noAudioActivity = pumps.Count == 0 && glitch == 0;
            bool insufficient = !noAudioActivity && pumps.Sum(p => p.Passes) < 100 && glitch == 0 &&
                pumps.Sum(p => p.Late) == 0 && pumps.Sum(p => p.Overruns) == 0;
            rows.Add(new("音訊引擎 [Windows 診斷]",
                noAudioActivity || insufficient ? "?" : $"工作 P99 {Stats.Ms(pumps.Max(p => p.WorkP99Ms))} / 預算 {Stats.Ms(pumps.Max(p => p.BudgetMs))}",
                noAudioActivity || insufficient ? "?" : $"Pump 逾時 {pumps.Sum(p => p.Late)} 次",
                noAudioActivity || insufficient ? "?" : $"glitch {glitch}",
                noAudioActivity || insufficient ? Status.Unknown :
                    glitch >= 3 || pumps.Sum(p => p.Late) >= 10 ? Status.Bad :
                    glitch > 0 || pumps.Sum(p => p.Late) > 0 ? Status.Warn : Status.Ok,
                noAudioActivity ? "已啟用音訊追蹤，但未觀察到音訊活動；未量測" :
                    insufficient ? $"樣本不足：{pumps.Sum(p => p.Passes)} 次 Pump，至少需要 100 次" :
                    "Windows 診斷擴充,不是 USE 資源;Microsoft-Windows-Audio"));
        }
    }

    private string NetSaturation()
    {
        return $"? (TCP backlog/drop 未收集)";
    }

    private string NetErrors()
    {
        int retransmits = _t.NetControl.Count(n => n.Kind == TcpIpControlKind.Retransmit && n.Loopback != true);
        int sends = _t.Net.Count(n => n.Send && n.Loopback != true);
        string retransmitRate = Analyzer.RetransmitPerSendEvent(retransmits, sends) is { } ratio
            ? $"{Stats.Pct(ratio)} 每送出事件"
            : "分母未量測";
        string connect = TcpConnect() is { } tcp ? $"連線{TcpFailureText(tcp)}" : "連線失敗分母未量測";
        return $"重傳 {retransmits} 次({retransmitRate},不含 loopback)、連線重試 {_t.NetControl.Count(n => n.Kind == TcpIpControlKind.Reconnect && n.Loopback != true)}、{connect}";
    }

    private Status NetStatus()
    {
        int retrans = _t.NetControl.Count(n => n.Kind == TcpIpControlKind.Retransmit && n.Loopback != true);
        int sends = _t.Net.Count(n => n.Send && n.Loopback != true);
        double? ratioValue = Analyzer.RetransmitPerSendEvent(retrans, sends);
        if (ratioValue is null) return Status.Unknown;
        double ratio = ratioValue.Value;
        return retrans >= 20 && ratio >= 0.05 ? Status.Bad : retrans >= 20 && ratio >= 0.02 ? Status.Warn : Status.Ok;
    }

    private string TdrErrors() => $"TDR {Dev(DeviceSource.Gpu).Count(e => e.EventId is 540 or 541)}";

    // [分類] RED-Rate / RED-Errors | 資料: 裝置連線、傳輸與 audio 事件 | 分母: 活躍時間或可取得的 request 數 | 判讀: 不可取得分母時明示代理或未知
    private void AddDeviceRed(List<RedRow> rows)
    {
        var uiEvents = Dev(DeviceSource.Win32k).Where(e => Win32kUiEventIds.Contains(e.EventId))
            .Select(e => e.GetLong("DelayTimeMs")).Where(ms => ms > 0).ToArray();
        if (_t.Win32kMonitoringEnabled || uiEvents.Length > 0)
        {
            double[] uiDurations = Stats.Sorted(uiEvents.Select(ms => (double)ms));
            int slow = uiEvents.Count(ms => ms >= 100);
            Status status = uiDurations.Length == 0 ? Status.Ok
                : uiDurations[^1] >= 2000 || slow >= 10 ? Status.Bad
                : uiDurations[^1] >= 500 || slow >= 3 ? Status.Warn
                : Status.Ok;
            rows.Add(new("UI 訊息/輸入處理", $"{uiEvents.Length / _dur:F2}/s({uiEvents.Length / (_dur / 60):F1}/分)",
                $"{uiEvents.Length} 次延遲事件",
                uiDurations.Length == 0 ? "無延遲樣本" : $"P50 {Stats.Ms(Stats.Percentile(uiDurations, 50))} / P95 {Stats.Ms(Stats.Percentile(uiDurations, 95))} / 最長 {Stats.Ms(uiDurations[^1])}",
                status, "Win32k UIUnresponsiveness;未收集總輸入/訊息數,Rate 為擷取秒數內的延遲事件數"));
        }
        foreach (AudioPump p in Pumps().Take(3))
            rows.Add(new($"音訊引擎 Pump {p.Instance}", $"{p.Passes / _dur:F0}/s(週期 {p.PeriodMs:F1} ms)", $"{p.Late} 次逾時、{p.Overruns} 次超時",
                $"工作 P99 {Stats.Ms(p.WorkP99Ms)} / 預算 {Stats.Ms(p.BudgetMs)};最長間隔 {(p.MaxGapMs > 0 ? Stats.Ms(p.MaxGapMs) : "正常")}",
                p.Passes < 100 && p.Late == 0 && p.Overruns == 0 ? Status.Unknown
                    : p.Late >= 10 ? Status.Bad : p.Late > 0 || p.Overruns > 0 ? Status.Warn : Status.Ok,
                p.Passes < 100 ? $"樣本不足：{p.Passes} 次 Pump，至少需要 100 次" : "audiodg 的實際處理節拍"));
        if (_t.Usb is { Transfers.Count: > 0 } usb)
        {
            double[] dur = Stats.Sorted(usb.Transfers.Where(t => t.Duration is not null && t.TransferType != UsbTransferType.Interrupt)
                .Select(t => t.Duration!.Value.TotalMilliseconds));
            int failed = usb.Transfers.Count(UsbRealFailure);
            rows.Add(new("USB URB", $"{usb.Transfers.Count / _dur:F0}/s", $"{failed} 筆失敗({Stats.Pct(failed / (double)usb.Transfers.Count)})",
                dur.Length == 0 ? "—" : $"P50 {Stats.Ms(Stats.Percentile(dur, 50))} / P99 {Stats.Ms(Stats.Percentile(dur, 99))}",
                failed >= 5 && failed / (double)usb.Transfers.Count >= 0.01 ? Status.Warn : Status.Ok, "延遲不含 Interrupt 端點(其等待時間取決於裝置何時有資料)"));
        }
        if (TcpConnect() is { } tcp)
        {
            int retry = _t.NetControl.Count(n => n.Kind == TcpIpControlKind.Reconnect && n.Loopback != true);
            double failureRate = tcp.Attempts == 0 ? 0 : tcp.Failed / (double)tcp.Attempts;
            double handshakeP95 = tcp.HandshakeMs.Length == 0 ? 0 : Stats.Percentile(tcp.HandshakeMs, 95);
            string errors = tcp.FromManifest
                ? $"{TcpFailureText(tcp)};用戶端取消 {tcp.Cancelled}、SYN 重送 {tcp.SynRetransmits}"
                : $"{TcpFailureText(tcp)};重試 {retry}";
            string duration = tcp.HandshakeMs.Length > 0
                ? $"握手 P50 {Stats.Ms(Stats.Percentile(tcp.HandshakeMs, 50))} / P95 {Stats.Ms(handshakeP95)} / 最長 {Stats.Ms(tcp.HandshakeMs[^1])}({tcp.HandshakeMs.Length} 筆)"
                : tcp.FromManifest ? "?(無 1002→1033 配對)" : "?(需 TCPIP ConnectPath 才能量測握手時間)";
            Status status = tcp.Attempts >= 5 && failureRate >= 0.2 || handshakeP95 >= 3000 ? Status.Bad
                : tcp.Attempts >= 5 && failureRate >= 0.05 || handshakeP95 >= 1000 || !tcp.FromManifest && retry >= 30 && retry >= tcp.Attempts * 0.3 ? Status.Warn
                : Status.Ok;
            rows.Add(new("TCP 連線建立", $"{tcp.Attempts / _dur * 60:F1}/分(不含 loopback)", errors, duration, status,
                tcp.FromManifest
                    ? "Microsoft-Windows-TCPIP 1002→1033 以 Tcb 配對;失敗以 Tcb 去重(1034 等);STATUS_CANCELLED/1029 為用戶端取消,不算失敗"
                    : "Kernel TcpIp Connect/Fail;分母 = Connect + Fail"));
        }
    }
}
