using QSoft.ETW;

namespace ConsoleApp_SystemHealth;

/// <summary>以合成事件驗證 TSA 狀態機、歸咎與端到端規則(不需 ETL 或系統管理員權限)。</summary>
internal static class SelfTests
{
    private static readonly long T0 = new DateTime(2025, 1, 1).Ticks;
    private static long Ms(double ms) => T0 + (long)(ms * TimeSpan.TicksPerMillisecond);
    private static long Dur(double ms) => (long)(ms * TimeSpan.TicksPerMillisecond);

    public static int Run()
    {
        int failed = 0;
        foreach (var (name, test) in new (string, Action)[]
        {
            ("TSA 拆解:執行/等待/排程延遲與歸咎", WaitReadyRun),
            ("鎖等待歸咎給釋放者", LockBlame),
            ("排程延遲按各核心佔用比例分攤", OccupantBlameShare),
            ("DPC 從執行時間扣除", InterruptDeduction),
            ("TID/PID 重用分離生命週期", ThreadReuse),
            ("PID 重用分離 Process CPU 統計", ProcessReuse),
            ("活躍期間分母不被全程稀釋", ActiveDenominator),
            ("舊 ETL 的 Provider 啟用狀態保持未知", UnknownProviderSelection),
            ("DiskIO 只按同步 IRP 重疊歸類", DiskSyncFlag),
            ("雙磁碟忙碌逐裝置取最差", DiskDeviceBusy),
            ("磁碟 busy 高但延遲正常不誤報", DiskBusyWithoutLatency),
            ("單核飽和只標記同核心同時間窗", SingleCoreSaturationWindow),
            ("高優先權喚醒依當次優先權統計", WakePriorityAtActivation),
            ("AC/DC 分段與無症狀散熱事件", PowerSourceSegmentsAndThermalCorrelation),
            ("C-state idle-exit 分布與 Core Parking provider", ProcessorIdleAndParking),
            ("Off-CPU Waiting 堆疊模組分類與 Unknown 兜底", OffCpuWaitingStackClassification),
            ("On-CPU Profile folded stack 聚合與 TID/PID 關聯", ProfileFlamegraphAggregation),
            ("應用啟動到首個 Present 的分段與未知結果", ApplicationStartupPresent),
            ("同一因果鏈只扣最高嚴重度", CausalChainPenalty),
            ("TCP 重傳代理分母不誇大", TcpProxyDenominator),
            ("高 hard fault 無停頓不報記憶體問題", MemoryHardFaultOnly),
            ("遺失事件時分數停用", LostEventScore),
            ("音訊週期逾時 → 長 DPC 驅動程式 + 程式啟動關聯", AudioMissFromDpc),
            ("健康追蹤不產生發現", HealthyTrace),
            ("音訊 Pump 逾時與 TCP 重傳", DeviceRules),
            ("Win32k UI 延遲與 TSA 執行緒歸因", UiResponsiveness),
            ("Counter 快篩建議依飽和資源選焦點", CounterTriageDecision),
            ("Focused capture 僅包含指定來源", FocusedCaptureSelection),
        })
        {
            try { test(); Console.WriteLine($"PASS {name}"); }
            catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
        }
        Console.WriteLine(failed == 0 ? "All self-tests passed." : $"{failed} self-test(s) failed.");
        return failed == 0 ? 0 : 1;
    }

    private static TraceData Trace(double lengthMs, List<SwitchRec> switches, List<ReadyRec>? readies = null,
        List<InterruptRec>? interrupts = null, List<ProcRec>? processes = null, List<ThreadRec>? threads = null,
        List<ImageRec>? images = null, List<DiskRec>? disk = null, List<HardFaultRec>? faults = null,
        bool captureSelectionKnown = true, bool pnpMonitoringEnabled = false, List<StackRec>? stacks = null,
        List<FreqRec>? frequencies = null, List<PowerRec>? power = null, bool powerMonitoringEnabled = false,
        List<ProfileEventInfo>? profiles = null, List<PresentRec>? presents = null) => new()
    {
        Metadata = new EtlReadResult(),
        Start = T0, End = Ms(lengthMs), Cores = 2,
        MonitoringSelectionKnown = captureSelectionKnown, PnPMonitoringEnabled = pnpMonitoringEnabled,
        Switches = [.. switches.OrderBy(s => s.Time)],
        Readies = [.. (readies ?? []).OrderBy(r => r.Time)],
        Interrupts = [.. (interrupts ?? []).OrderBy(i => i.Start)],
        Disk = [.. (disk ?? [])],
        HardFaults = [.. (faults ?? [])],
        Stacks = stacks ?? [],
        Profiles = profiles ?? [],
        Presents = presents ?? [],
        Frequency = frequencies ?? [],
        Power = power ?? [],
        PowerMonitoringEnabled = powerMonitoringEnabled,
        Processes = processes ?? [], Threads = threads ?? [], Images = images ?? [],
    };

    private static ThreadRec Th(uint tid, uint pid) => new(T0, tid, pid, true, true);
    private static ProcRec Pr(uint pid, string name) => new(T0, pid, 0, name, "", true, true);

    private static void Equal(double expected, double actual, string what, double tolerance = 0.01)
    {
        if (Math.Abs(expected - actual) > tolerance) throw new Exception($"{what}: expected {expected}, got {actual}");
    }

    private static void CounterTriageDecision()
    {
        IReadOnlyList<string> focus = WindowsTriage.RecommendFocus(90, 8, 92, 60);
        if (!focus.SequenceEqual(["CPU", "Memory", "Disk"]))
            throw new Exception($"unexpected saturated-resource focus: {string.Join(",", focus)}");
        IReadOnlyList<string> normal = WindowsTriage.RecommendFocus(20, 45, 10, 2);
        if (normal.Count != 1 || !normal[0].StartsWith("No dominant", StringComparison.Ordinal))
            throw new Exception("healthy counters should not imply a resource bottleneck");
    }

    private static void FocusedCaptureSelection()
    {
        CaptureSelection focus = new(new(["memory", "disk"], StringComparer.OrdinalIgnoreCase));
        if (!focus.Includes("memory") || !focus.Includes("disk") || focus.Includes("network") || focus.IsFull)
            throw new Exception("focused selection should include only requested resource groups");
        if (!new CaptureSelection(null).Includes("deep"))
            throw new Exception("default full capture should retain every source");
    }

    private static void WaitReadyRun()
    {
        // TID 100(PID 10) 在 core 0 執行到 10 ms 後等待(UserRequest);TID 300(PID 30)接手。
        // 30 ms 時被 TID 200(PID 20)喚醒,35 ms 才取得 CPU → 等待 20 ms、排程延遲 5 ms(佔用者 PID 30)。
        var trace = Trace(50,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(10), 0, 100, 300, 5, 6, 8, 8), new(Ms(35), 0, 300, 100, 1, 32, 8, 8)],
            [new(Ms(30), 1, 100, 200, 20, false)],
            threads: [Th(100, 10), Th(200, 20), Th(300, 30)]);
        var m = SchedModel.Build(trace, new Identity(trace));
        ThreadStats t = m.Threads[100];
        Equal(10 + 15, Stats.TicksToMs(t.Time[(int)TState.Running]), "running");
        Equal(20, Stats.TicksToMs(t.Time[(int)TState.Waiting]), "waiting");
        Equal(5, Stats.TicksToMs(t.Time[(int)TState.Runnable]), "runnable");
        Equal(5, Stats.TicksToMs(m.OccupantBlame[(PI(10), PI(30))]), "occupant blame");
        Equal(20, Stats.TicksToMs(m.WaitDependency[(PI(10), PI(20))]), "wait dependency");
        // TID 300 於 35 ms 被搶占後到追蹤結束(50 ms)都沒有再執行。
        Equal(15, Stats.TicksToMs(m.Threads[300].Time[(int)TState.Preempted]), "preempted occupant");
    }

    private static void LockBlame()
    {
        var trace = Trace(40,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(5), 0, 100, 0, 5, 28, 0, 8), new(Ms(25), 0, 0, 100, 0, 0, 8, 0)],
            [new(Ms(25), 1, 100, 200, 20, false)],
            threads: [Th(100, 10), Th(200, 20)]);
        var m = SchedModel.Build(trace, new Identity(trace));
        Equal(20, Stats.TicksToMs(m.Threads[100].Time[(int)TState.Lock]), "lock time");
        Equal(20, Stats.TicksToMs(m.LockBlame[(PI(10), PI(20))]), "lock blame");
    }

    private static void OccupantBlameShare()
    {
        var trace = Trace(40,
            [
                new(Ms(0), 0, 0, 200, 0, 0, 8, 0),
                new(Ms(10), 0, 200, 300, 1, 32, 8, 8),
                new(Ms(20), 0, 300, 400, 1, 32, 8, 8),
                new(Ms(30), 0, 400, 100, 1, 32, 8, 8),
            ],
            [new(Ms(10), 0, 100, 200, 20, false)],
            threads: [Th(100, 10), Th(200, 20), Th(300, 30), Th(400, 40)]);
        SchedModel model = SchedModel.Build(trace, new Identity(trace));
        Equal(10, Stats.TicksToMs(model.OccupantBlame[(PI(10), PI(30))]), "first occupant");
        Equal(10, Stats.TicksToMs(model.OccupantBlame[(PI(10), PI(40))]), "second occupant");
    }

    private static void InterruptDeduction()
    {
        var trace = Trace(10, [new(Ms(0), 0, 0, 100, 0, 0, 8, 0)],
            interrupts: [new(Ms(2), Ms(3), 0, 0, true), new(Ms(2.5), Ms(2.8), 0, 0, false)],
            threads: [Th(100, 10)]);
        var m = SchedModel.Build(trace, new Identity(trace));
        Equal(1, Stats.TicksToMs(m.Threads[100].Time[(int)TState.Interrupted]), "interrupted (nested merged)");
        Equal(9, Stats.TicksToMs(m.Threads[100].Time[(int)TState.Running]), "running");
    }

    private static void LostEventScore()
    {
        var trace = Trace(1000,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(1), 0, 100, 0, 5, 6, 0, 8)]);
        trace.Metadata.EventsLost = 1;
        HealthReport report = new Analyzer(trace).Run("lost.etl");
        if (report.HealthScore is not null) throw new Exception("lost-event score should be unavailable");
    }

    private static void MemoryHardFaultOnly()
    {
        var faults = Enumerable.Range(0, 100).Select(i => new HardFaultRec(Ms(i * 10), Ms(i * 10 + 1), 100, 4096)).ToList();
        var trace = Trace(1000,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(1), 0, 100, 0, 5, 6, 0, 8)],
            threads: [Th(100, 10)], faults: faults);
        HealthReport report = new Analyzer(trace).Run("fault-only.etl");
        if (report.Findings.Any(f => f.Id == "memory"))
            throw new Exception("high hard-fault without stall was reported as memory pressure: " +
                $"some={report.Kpi.GetValueOrDefault("記憶體")} findings={string.Join(",", report.Findings.Select(f => f.Id))}");
    }

    private static void TcpProxyDenominator()
    {
        Equal(0.05, Analyzer.RetransmitPerSendEvent(30, 600) ?? double.NaN, "TCP retransmit proxy ratio");
        if (Analyzer.RetransmitPerSendEvent(30, 0) is not null)
            throw new Exception("TCP ratio should be unknown when there are no send events");
    }

    private static void DiskDeviceBusy()
    {
        long bin = Dur(10);
        var disks = new[]
        {
            (Disk: 0u, Start: T0, End: T0 + bin),
            (Disk: 1u, Start: T0 + bin, End: T0 + 2 * bin),
        };
        double[] worst = Analyzer.WorstDeviceBusy(disks, T0, bin, 2);
        Equal(1, worst[0], "device 0 busy");
        Equal(1, worst[1], "device 1 busy");
    }

    private static void DiskBusyWithoutLatency()
    {
        long interval = Dur(15);
        List<DiskRec> disk = Enumerable.Range(0, 20)
            .Select(i => new DiskRec(T0 + i * interval, T0 + (i + 1) * interval, 100, 0, 4096, DiskIoKind.Read, 4))
            .ToList();
        HealthReport report = new Analyzer(Trace(1000, [], disk: disk)).Run("busy-low-latency.etl");
        if (report.Findings.Any(f => f.Id == "disk"))
            throw new Exception("high busy alone should not create a disk latency finding");
    }

    private static void SingleCoreSaturationWindow()
    {
        bool[] bins = Analyzer.SingleCoreSaturationBins([[0.9, 0.2], [0.1, 0.2]], [0.3, 0.3]);
        if (!bins.SequenceEqual([true, false]))
            throw new Exception("a queued bin without a busy core must not be marked as single-core saturation");
    }

    private static void WakePriorityAtActivation()
    {
        var trace = Trace(40,
            [
                new(Ms(0), 0, 0, 100, 0, 0, 8, 0),
                new(Ms(5), 0, 100, 200, 5, 6, 8, 8),
                new(Ms(15), 0, 200, 100, 1, 32, 8, 8),
                new(Ms(20), 0, 100, 200, 5, 6, 8, 8),
                new(Ms(25), 0, 200, 100, 1, 32, 15, 8),
            ],
            [
                new(Ms(10), 0, 100, 200, 20, false),
                new(Ms(22), 0, 100, 200, 20, false),
            ],
            threads: [Th(100, 10), Th(200, 20)]);
        SchedModel model = SchedModel.Build(trace, new Identity(trace));
        ThreadStats thread = model.ThreadInstances.Values.Single(t => t.Tid == 100);
        if (thread.PriorityForActivation(Ms(10)) != 8 || thread.PriorityForActivation(Ms(22)) != 15)
            throw new Exception("wake priority should come from the corresponding switch-in, not thread maximum");
    }

    private static void PowerSourceSegmentsAndThermalCorrelation()
    {
        List<PowerRec> power =
        [
            new(Ms(500), SystemPowerEventKind.ThermalPassiveCooling, "thermal", TemperatureC: 82, ThermalZone: "TZ0"),
            new(Ms(1000), SystemPowerEventKind.PowerSourceChange, "AC", AcOnline: true),
            new(Ms(3000), SystemPowerEventKind.PowerSourceChange, "DC", AcOnline: false),
        ];
        List<FreqRec> frequencies = [new(Ms(1500), 0, 110), new(Ms(3500), 0, 80)];
        HealthReport report = new Analyzer(Trace(5000, [], frequencies: frequencies, power: power, powerMonitoringEnabled: true))
            .Run("power-source.etl");

        PowerSegmentRow ac = report.PowerSegments.Single(p => p.Source == "AC");
        PowerSegmentRow dc = report.PowerSegments.Single(p => p.Source == "DC/電池");
        Equal(2, ac.EndSec - ac.StartSec, "AC segment duration");
        Equal(2, dc.EndSec - dc.StartSec, "DC segment duration");
        Equal(110, ac.AverageDeliveredFrequencyPercent ?? double.NaN, "AC delivered frequency");
        Equal(80, dc.AverageDeliveredFrequencyPercent ?? double.NaN, "DC delivered frequency");
        if (report.Markers.Count(m => m.Kind == "AC/DC 供電") != 2)
            throw new Exception("AC/DC transitions were not added to the timeline");
        UseRow powerUse = report.Use.Single(r => r.Resource == "電源/熱(Windows 擴充)");
        if (powerUse.Status != Status.Unknown || !powerUse.Saturation.Contains("未量測", StringComparison.Ordinal))
            throw new Exception("unmeasured C-state and core parking must remain unknown");
        if (report.Findings.Any(f => f.Id == "thermal"))
            throw new Exception("thermal event without CPU load and symptom overlap should not create a finding");
        if (!report.PowerSegments.Any(p => p.Source == "未知" && p.ThermalEvents == 1 && p.MaxObservedTemperatureC == 82))
            throw new Exception("unknown initial source and observed thermal-zone sample should be preserved");

        HealthReport noTransition = new Analyzer(Trace(5000, [], frequencies: frequencies, powerMonitoringEnabled: true))
            .Run("power-source-unknown.etl");
        if (noTransition.PowerSegments is not [{ Source: "未知" }])
            throw new Exception("enabled power monitoring without a source event should report one unknown interval");
    }

    private static void ProcessorIdleAndParking()
    {
        List<SwitchRec> switches =
        [
            new(Ms(0), 0, 100, 0, 5, 6, 8, 8),
            new(Ms(10), 0, 0, 101, 0, 0, 8, 0, PreviousCState: 2),
            new(Ms(20), 0, 101, 0, 5, 6, 8, 8),
            new(Ms(30), 0, 0, 102, 0, 0, 8, 0, PreviousCState: 3),
        ];
        List<DeviceEventRec> events =
        [
            new(Ms(5), DeviceSource.ProcessorPower, 14, 4, 0, 0, "ParkCore", new Dictionary<string, string>()),
            new(Ms(25), DeviceSource.ProcessorPower, 15, 4, 0, 0, "UnparkCore", new Dictionary<string, string>()),
            new(Ms(27), DeviceSource.ProcessorPower, 138, 4, 0, 0, "SoftParkStateChange",
                new Dictionary<string, string> { ["SoftParked"] = "true" }),
            new(Ms(28), DeviceSource.ProcessorPower, 138, 4, 0, 0, "SoftParkStateChange",
                new Dictionary<string, string> { ["SoftParked"] = "false" }),
        ];
        TraceData trace = Trace(40, switches);
        trace = new TraceData
        {
            Metadata = trace.Metadata, Start = trace.Start, End = trace.End, Cores = trace.Cores,
            Switches = trace.Switches, Readies = trace.Readies, Processes = trace.Processes, Threads = trace.Threads,
            ProcessorIdleParkingMonitoringEnabled = true, DeviceEvents = events,
        };
        HealthReport report = new Analyzer(trace).Run("processor-idle-parking.etl");
        if (report.CStateExits.Count != 2 || report.CStateExits.Sum(r => r.ExitCount) != 2 ||
            report.CStateExits.Single(r => r.PreviousCState == 2).PercentOfObservedExits != 50)
            throw new Exception("idle-exit PreviousCState values were not summarized as a distribution");
        if (report.CoreParkEvents != 2 || report.CoreUnparkEvents != 2 || !report.ProcessorIdleParkingMonitoringEnabled)
            throw new Exception("ParkCore/UnparkCore events or capture state were not retained");
        if (!report.Gaps.Any(g => g.Area.Contains("C-state", StringComparison.Ordinal) &&
                                  g.Missing.Contains("residency", StringComparison.Ordinal)))
            throw new Exception("PreviousCState exits must not be presented as C-state residency");
    }

    private static void OffCpuWaitingStackClassification()
    {
        string?[] modules = ["afd.sys", "dxgkrnl.sys", "win32kfull.sys", "ntfs.sys", "ntoskrnl.exe", null];
        List<SwitchRec> switches = [];
        List<ReadyRec> readies = [];
        List<StackRec> stacks = [];
        List<ImageRec> images = [];
        long currentMs = 0;
        ulong baseAddress = 0xFFFF_F800_1000_0000;
        for (int i = 0; i < modules.Length; i++)
        {
            long waitStart = currentMs + 1;
            long wakeTime = waitStart + 10;
            if (i == 0) switches.Add(new(Ms(currentMs), 0, 0, 100, 0, 0, 8, 0));
            switches.Add(new(Ms(waitStart), 0, 100, 0, 5, 0, 8, 8));
            readies.Add(new(Ms(wakeTime), 0, 100, uint.MaxValue, uint.MaxValue, true));
            switches.Add(new(Ms(wakeTime + 1), 0, 0, 100, 0, 0, 8, 0));
            if (modules[i] is { } module)
            {
                ulong address = baseAddress + (ulong)i * 0x1000 + 0x10;
                images.Add(new(T0, 0, address - 0x10, 0x100, $@"C:\Windows\System32\drivers\{module}", false));
                stacks.Add(new(Ms(wakeTime + 1), 0, 10, 100, [address]));
            }
            if (i == 0)
            {
                ulong switchOutAddress = baseAddress + 0x8000;
                images.Add(new(T0, 0, switchOutAddress - 0x10, 0x100, @"C:\Windows\System32\drivers\ntfs.sys", false));
                stacks.Add(new(Ms(waitStart), 0, 10, 100, [switchOutAddress]));
            }
            currentMs = wakeTime + 2;
        }

        HealthReport report = new Analyzer(Trace(200, switches, readies: readies,
            processes: [Pr(10, "waiter.exe")], threads: [Th(100, 10)], images: images, stacks: stacks))
            .Run("offcpu-stacks.etl");
        OffCpuWaitRow Row(string category) => report.OffCpuWaits.Single(r => r.Category == category);
        if (report.OffCpuWaitingCount != modules.Length || report.OffCpuMatchedStackCount != modules.Count(m => m is not null))
            throw new Exception("fallback waiting spans or their switch-in stacks were not matched");
        foreach (string category in new[] { "網路", "GPU", "輸入/UI", "檔案" })
            if (Row(category).WaitCount != 1 || Row(category).MatchedStackCount != 1)
                throw new Exception($"unexpected classification for {category}");
        if (Row("未知").WaitCount != 2 || Row("未知").MatchedStackCount != 1 ||
            Math.Abs(report.OffCpuWaits.Sum(r => r.PercentOfWaitingMs) - 100) > 0.01)
            throw new Exception("unrecognized and missing stacks must remain Unknown without losing waiting time");
    }

    private static void ProfileFlamegraphAggregation()
    {
        ProfileEventInfo Sample(double ms) => new()
        {
            Timestamp = new DateTime(Ms(ms)), ProcessorNumber = 0, ProcessId = uint.MaxValue,
            ThreadId = ms <= 20 ? uint.MaxValue : 200,
            EventId = 46, Version = 2, Opcode = 46, InstructionPointer = 0x1010,
        };
        List<ProfileEventInfo> profiles = [Sample(10), Sample(20), Sample(30)];
        List<StackRec> stacks = [new(Ms(10), 0, 20, 200, [0x1010, 0x1020]),
            new(Ms(20), 0, 20, 200, [0x1010, 0x1020])];
        List<ImageRec> images = [new ImageRec(T0, 20, 0x1000, 0x1000, "profileprobe.exe", false)];
        List<SwitchRec> switches = [new(Ms(0), 0, 0, 200, 0, 0, 8, 0), new(Ms(100), 0, 200, 0, 5, 0, 8, 8)];
        HealthReport report = new Analyzer(Trace(100, switches, processes: [Pr(20, "profileprobe.exe")],
            threads: [Th(200, 20)], images: images, stacks: stacks, profiles: profiles)).Run("profile.etl");
        ProfileFlamegraph graph = report.ProfileProcesses.Single();
        if (report.ProfileSampleCount != 3 || report.ProfileMatchedStackCount != 2 || graph.Samples != 3)
            throw new Exception("Profile events should retain unmatched samples and count exact stack matches");
        if (!graph.FoldedStacks.Any(s => s.Stack == "profileprobe.exe+0x20;profileprobe.exe+0x10" && s.Samples == 2))
            throw new Exception("folded stacks must aggregate repeated samples in outer-to-inner order");
        if (report.Processes.Single(p => p.Pid == 20).ProfileSamples != 3 ||
            report.MachineProfile?.Samples != 3)
            throw new Exception("profile samples should be associated to the process via TID and included in machine/process graphs");
        string html = HtmlReport.Build(report);
        if (!html.Contains("<svg role=\"img\" aria-label=\"profileprobe.exe On-CPU 火焰圖\"", StringComparison.Ordinal) ||
            !html.Contains("id=\"profile-machine\"", StringComparison.Ordinal) ||
            html.Contains("<script", StringComparison.OrdinalIgnoreCase))
            throw new Exception("flamegraphs should render as self-contained inline SVG without scripts");
    }

    private static void ApplicationStartupPresent()
    {
        List<SwitchRec> switches = [new(Ms(10), 0, 0, 200, 0, 0, 8, 0), new(Ms(200), 0, 200, 0, 5, 0, 8, 8)];
        List<ProcRec> processes =
        [
            new(Ms(10), 20, 0, "app.exe", "", true, false),
            new(Ms(40), 30, 0, "background.exe", "", true, false),
        ];
        List<ImageRec> images =
        [
            new(Ms(12), 20, 0x1000, 0x100, "app.exe", false),
            new(Ms(30), 20, 0x2000, 0x100, "appui.dll", false),
        ];
        HealthReport report = new Analyzer(Trace(200, switches, processes: processes,
            threads: [new(Ms(10), 200, 20, true, false)], images: images,
            presents: [new(Ms(80), 20, 200)])).Run("startup.etl");
        ApplicationStartupRow measured = report.ApplicationStarts.Single(s => s.Pid == 20);
        ApplicationStartupRow unobserved = report.ApplicationStarts.Single(s => s.Pid == 30);
        if (measured.StartupMs != 70 || measured.CreationToFirstImageMs != 2 ||
            measured.ImageLoadWindowMs != 18 || measured.LastImageToFirstPresentMs != 50)
            throw new Exception("startup phases should use process start, image-load window, and first Present timestamps");
        if (!measured.FirstPresentObserved || unobserved.FirstPresentObserved ||
            report.ApplicationStartup.FirstPresentCount != 1 || report.ApplicationStartup.NoFirstPresentCount != 1)
            throw new Exception("no observed Present must be reported as unmeasured, not a launch failure");
        if (!report.Red.Any(r => r.Path.StartsWith("應用啟動到首幀", StringComparison.Ordinal)) ||
            !report.Markers.Any(m => m.Kind == "首幀 Present"))
            throw new Exception("startup duration should appear in RED and the trace timeline");
    }

    private static void CausalChainPenalty()
    {
        Finding root = new()
        {
            Id = "dpc-isr", Severity = Severity.High, Score = 1, Title = "DPC root", Symptom = "audio",
            Resource = "CPU", Mechanism = "driver", Confidence = Confidence.High, Summary = "root", Method = "TSA",
            Windows = [new(1, 2, "DPC")],
        };
        Finding symptom = new()
        {
            Id = "rt-10", Severity = Severity.Critical, Score = 2, Title = "audio miss", Symptom = "audio",
            Resource = "DPC/ISR", Mechanism = "deadline", Confidence = Confidence.Medium, Summary = "symptom", Method = "RED",
            Windows = [new(1.1, 1.9, "miss")],
        };
        List<Finding> findings = [root, symptom];
        Analyzer.MergeCausalChains(findings);
        if (findings.Count != 1 || findings[0].Severity != Severity.Critical)
            throw new Exception("causal chain should merge to one finding with its highest severity");
        Equal(25, Analyzer.CalculatePenalty(findings), "causal-chain penalty");
    }

    private static void DiskSyncFlag()
    {
        var asyncTrace = Trace(40,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(5), 0, 100, 0, 5, 6, 0, 8), new(Ms(25), 0, 0, 100, 0, 0, 8, 0)],
            threads: [Th(100, 10)],
            disk: [new(Ms(5), Ms(25), 100, 0, 4096, DiskIoKind.Read, 0)]);
        var asyncModel = SchedModel.Build(asyncTrace, new Identity(asyncTrace));
        Equal(20, Stats.TicksToMs(asyncModel.ThreadInstances.Values.Single(t => t.Pid == 10).Time[(int)TState.Waiting]), "async IRP waiting");
        Equal(0, Stats.TicksToMs(asyncModel.ThreadInstances.Values.Single(t => t.Pid == 10).Time[(int)TState.DiskIO]), "async IRP not disk");

        var syncTrace = Trace(40,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(5), 0, 100, 0, 5, 6, 0, 8), new(Ms(25), 0, 0, 100, 0, 0, 8, 0)],
            threads: [Th(100, 10)],
            disk: [new(Ms(5), Ms(25), 100, 0, 4096, DiskIoKind.Read, 4)]);
        var syncModel = SchedModel.Build(syncTrace, new Identity(syncTrace));
        Equal(20, Stats.TicksToMs(syncModel.ThreadInstances.Values.Single(t => t.Pid == 10).Time[(int)TState.DiskIO]), "sync IRP disk");
        Equal(0.2, syncModel.DiskSome.Average(), "DiskIO some");
    }

    private static void ActiveDenominator()
    {
        long[] activations = [Ms(0), Ms(100), Ms(200), Ms(300), Ms(400), Ms(500), Ms(600), Ms(700), Ms(800), Ms(900), Ms(1000)];
        double active10 = Analyzer.ActiveSeconds([activations], T0, Ms(10_000));
        double activeFull = Analyzer.ActiveSeconds([activations], T0, Ms(60_000));
        Equal(1, active10, "active denominator test");
        if (activeFull > 2) throw new Exception($"activation span unexpectedly >2s: {activeFull}");
        double perMin = 3 / activeFull * 60;
        if (perMin <= 0) throw new Exception("active per-minute denominator is zero");
    }

    private static void ThreadReuse()
    {
        var trace = Trace(40,
            [
                new(Ms(0), 0, 0, 100, 0, 0, 8, 0),
                new(Ms(10), 0, 100, 0, 5, 6, 0, 8),
                new(Ms(10), 0, 0, 100, 0, 0, 8, 0),
                new(Ms(40), 0, 100, 0, 5, 6, 0, 8),
            ],
            threads:
            [
                new(Ms(0), 100, 10, true, false),
                new(Ms(10), 100, 10, false, false),
                new(Ms(10), 100, 20, true, false),
            ]);
        trace.ThreadNames.Add(new(Ms(1), 100, 10, "old-thread"));
        trace.ThreadNames.Add(new(Ms(11), 100, 20, "new-thread"));
        var identity = new Identity(trace);
        if (identity.ThreadName(100, 10, Ms(5)) != "old-thread" || identity.ThreadName(100, 20, Ms(15)) != "new-thread")
            throw new Exception("thread names should be isolated by process and lifetime");
        var m = SchedModel.Build(trace, identity);
        var instances = m.ThreadInstances.Values.Where(t => t.Tid == 100).ToList();
        if (instances.Count != 2) throw new Exception($"TID 100 reused instances: {instances.Count}");
        ThreadStats oldLife = instances.Single(t => t.Pid == 10);
        ThreadStats newLife = instances.Single(t => t.Pid == 20);
        Equal(10, Stats.TicksToMs(oldLife.Time[(int)TState.Running]), "old PID running");
        Equal(30, Stats.TicksToMs(newLife.Time[(int)TState.Running]), "new PID running");
        Equal(10, Stats.TicksToMs(oldLife.OnCpu), "old PID on-cpu");
        Equal(30, Stats.TicksToMs(newLife.OnCpu), "new PID on-cpu");
    }

    private static void ProcessReuse()
    {
        var trace = Trace(40,
            [
                new(Ms(0), 0, 0, 100, 0, 0, 8, 0),
                new(Ms(10), 0, 100, 0, 5, 6, 0, 8),
                new(Ms(10), 0, 0, 200, 0, 0, 8, 0),
                new(Ms(40), 0, 200, 0, 5, 6, 0, 8),
            ],
            processes:
            [
                new(Ms(0), 10, 0, "old.exe", "", true, false),
                new(Ms(10), 10, 0, "old.exe", "", false, false),
                new(Ms(10), 10, 0, "new.exe", "", true, false),
            ],
            threads:
            [
                new(Ms(0), 100, 10, true, false),
                new(Ms(10), 100, 10, false, false),
                new(Ms(10), 200, 10, true, false),
            ]);
        Analyzer analyzer = new(trace);
        ProcessIdentity[] instances = analyzer.Model.ProcessCpuPerBin.Keys.OrderBy(p => p.StartTicks).ToArray();
        if (instances.Length != 2 || instances[0].Pid != 10 || instances[1].Pid != 10)
            throw new Exception($"same-PID process instances merged: {instances.Length}");
        Equal(Ms(0), instances[0].StartTicks, "old process start");
        Equal(Ms(10), instances[1].StartTicks, "new process start");
        var report = analyzer.Run("self-test.etl");
        if (report.Processes.Count(p => p.Pid == 10) != 2)
            throw new Exception("process rows should preserve both PID lifetimes");
        if (report.Processes.Single(p => p.Name == "old.exe").CpuPercent <= 0
            || report.Processes.Single(p => p.Name == "new.exe").CpuPercent <= 0)
            throw new Exception("CPU should be attributed to each process lifetime by its own name");
        if (report.ProcessCount != 2)
            throw new Exception($"process count should preserve PID reuse, got {report.ProcessCount}");
    }

    private static ProcessIdentity PI(uint pid) => new(pid, long.MinValue);

    private static void AudioMissFromDpc()
    {
        // audiodg 的音訊執行緒每 10 ms 由 DPC 喚醒;第 100、101 次沒出現(間隔 30 ms),期間 badnet.sys 的 DPC 執行 6 ms。
        List<SwitchRec> sw = [];
        List<ReadyRec> rd = [];
        for (int k = 0; k < 200; k++)
        {
            if (k is 100 or 101) continue;
            double t = k * 10;
            rd.Add(new(Ms(t), 1, 500, uint.MaxValue, uint.MaxValue, true));
            sw.Add(new(Ms(t + 0.1), 1, 0, 500, 0, 0, 24, 0));
            sw.Add(new(Ms(t + 1), 1, 500, 0, 5, 6, 0, 24));
        }
        // chrome 啟動後在核心 0 執行 80 ms(實際負載);conhost 同時啟動但沒用 CPU,不應被列為加害者。
        sw.Add(new(Ms(905), 0, 0, 700, 0, 0, 8, 0));
        sw.Add(new(Ms(985), 0, 700, 0, 5, 6, 0, 8));
        const ulong badBase = 0xFFFF_F800_0010_0000;
        var trace = Trace(2000, sw, rd,
            interrupts: [new(Ms(1001), Ms(1007), 1, badBase + 0x100, true)],
            processes: [Pr(50, "audiodg.exe"), new ProcRec(Ms(900), 77, 1, "chrome.exe", "", true, false), new ProcRec(Ms(950), 78, 1, "conhost.exe", "", true, false)],
            threads: [Th(500, 50), Th(700, 77)],
            images: [new(T0, 0, badBase, 0x10000, "badnet.sys", true)]);
        HealthReport report = new Analyzer(trace).Run("synthetic.etl");
        if (report.Findings.Any(f => f.Id == "rt-50"))
            throw new Exception("DPC-connected realtime finding was not merged into causal chain");
        Finding dpcChain = report.Findings.FirstOrDefault(f => f.Id == "dpc-isr") ?? throw new Exception("no DPC causal root");
        if (dpcChain.Severity < Severity.Critical) throw new Exception($"DPC chain severity {dpcChain.Severity}");
        if (!dpcChain.Evidence.Any(e => e.Contains("斷音") || e.Contains("即時週期"))) throw new Exception("DPC chain did not retain realtime evidence");
        Finding start = report.Findings.FirstOrDefault(f => f.Id == "process-start") ?? throw new Exception("no process-start finding");
        if (!start.Culprits.Any(c => c.Name.StartsWith("chrome.exe"))) throw new Exception("chrome start not correlated");
        if (start.Culprits.Any(c => c.Name.StartsWith("conhost.exe"))) throw new Exception("idle conhost start blamed");
        if (report.Findings.FirstOrDefault(f => f.Id == "dpc-isr") is not { } dpc || dpc.Culprits[0].Name != "badnet.sys")
            throw new Exception("dpc finding missing");
        if (report.Findings[0].Id != "dpc-isr") throw new Exception($"ranking: first is {report.Findings[0].Id}");
        string html = HtmlReport.Build(report);
        if (!html.Contains("badnet.sys") || html.Contains("<script")) throw new Exception("html content");
    }

    private static void HealthyTrace()
    {
        List<SwitchRec> sw = [];
        for (int k = 0; k < 100; k++)
        {
            sw.Add(new(Ms(k * 10), 0, 0, 100, 0, 0, 8, 0));
            sw.Add(new(Ms(k * 10 + 1), 0, 100, 0, 5, 6, 0, 8));
        }
        var trace = Trace(1000, sw, threads: [Th(100, 10)], processes: [Pr(10, "app.exe")]);
        HealthReport report = new Analyzer(trace).Run("healthy.etl");
        if (report.Findings.Count != 0) throw new Exception("unexpected: " + string.Join(", ", report.Findings.Select(f => f.Id)));
        if (report.HealthScore != 100) throw new Exception($"score {report.HealthScore}");
        if (report.Healthy.Any(c => c.Name is "裝置(PnP)" or "Wi-Fi" or "記憶體"))
            throw new Exception("missing provider data was reported healthy");
        if (!report.Use.Any(r => (r.Resource.StartsWith("裝置(PnP)", StringComparison.Ordinal) || r.Resource.StartsWith("Wi-Fi", StringComparison.Ordinal))
                                 && r.Status == Status.Unknown))
            throw new Exception("missing PnP/Wi-Fi provider data was not reported unknown");
        ProviderValidationRow cpu = report.ProviderValidation.Single(p => p.Provider == "Kernel CSwitch/ReadyThread");
        if (cpu.EventCount == 0 || cpu.PayloadSamples == 0 || cpu.Status != "有 payload 樣本")
            throw new Exception("provider validation should report decoded scheduling payloads");
        if (report.ProviderValidation.Single(p => p.Provider == "Kernel-PnP").Status != "未啟用")
            throw new Exception("provider validation should distinguish unenabled sources from empty event streams");
    }

    private static void UnknownProviderSelection()
    {
        List<SwitchRec> switches = [new(Ms(0), 0, 0, 100, 0, 0, 8, 0)];
        HealthReport unknown = new Analyzer(Trace(100, switches, captureSelectionKnown: false)).Run("old.etl");
        ProviderValidationRow unknownPnp = unknown.ProviderValidation.Single(p => p.Provider == "Kernel-PnP");
        if (unknownPnp.Status != "啟用狀態未知、未觀察到事件")
            throw new Exception($"old ETL provider status: {unknownPnp.Status}");
        UseRow unknownWifi = unknown.Use.Single(r => r.Resource.StartsWith("Wi-Fi", StringComparison.Ordinal));
        if (unknownWifi.Status != Status.Unknown || unknownWifi.Errors != "?")
            throw new Exception("unknown Wi-Fi source must not display a zero error count");

        HealthReport enabled = new Analyzer(Trace(100, switches, pnpMonitoringEnabled: true)).Run("enabled-empty.etl");
        if (enabled.ProviderValidation.Single(p => p.Provider == "Kernel-PnP").Status != "已啟用、期間未觸發")
            throw new Exception("enabled provider with no events should be distinct from unknown or disabled");
        if (enabled.Gaps.Any(g => g.Area == "PnP 裝置事件"))
            throw new Exception("enabled provider with no events should not be listed as a missing source");
    }

    private static void DeviceRules()
    {
        // 音訊 Pump 每 10 ms 一次;3 次間隔 30 ms(逾時),1 次間隔 1 秒(串流重新開始,不算)。
        // app.exe 送出 600 個封包、重傳 30 次(5%)。
        List<SwitchRec> sw = [];
        for (int k = 0; k < 300; k++)
        {
            sw.Add(new(Ms(k * 10), 0, 0, 100, 0, 0, 8, 0));
            sw.Add(new(Ms(k * 10 + 1), 0, 100, 0, 5, 6, 0, 8));
        }
        List<DeviceEventRec> dev = [];
        for (int k = 0; k < 300; k++)
        {
            long delta = k is 50 or 120 or 200 ? 300000 : k == 250 ? 10_000_000 : 100000;
            dev.Add(new(Ms(k * 10), DeviceSource.Audio, 135, 5, 0, 0, "Pump: Correct Position",
                new Dictionary<string, string> { ["PumpInstance"] = "0x1", ["TimeDelta"] = delta.ToString(), ["DevicePeriod"] = "100000" }));
            dev.Add(new(Ms(k * 10), DeviceSource.Audio, 140, 5, 0, 0, "Pump: ProcPassDuration",
                new Dictionary<string, string> { ["PumpInstance"] = "0x1", ["WorkDuration"] = "9000", ["MaxWorkDuration"] = "40000" }));
        }
        TraceData trace = new()
        {
            Metadata = new EtlReadResult(),
            Start = T0, End = Ms(3000), Cores = 2,
            Switches = [.. sw.OrderBy(s => s.Time)],
            Threads = [Th(100, 10)], Processes = [Pr(10, "app.exe")],
            DeviceEvents = dev,
            Net = [.. Enumerable.Range(0, 600).Select(i => new NetRec(Ms(i * 5), 10, 1400, true))],
            NetControl = [.. Enumerable.Range(0, 30).Select(i => new NetCtlRec(Ms(i * 100), TcpIpControlKind.Retransmit, 10, 443, 0))],
        };
        HealthReport report = new Analyzer(trace).Run("devices.etl");
        Finding audio = report.Findings.FirstOrDefault(f => f.Id == "audio-engine") ?? throw new Exception("no audio-engine finding");
        if (!audio.Title.Contains("3 次")) throw new Exception($"audio title: {audio.Title}");
        Finding net = report.Findings.FirstOrDefault(f => f.Id == "net-retransmit") ?? throw new Exception("no net-retransmit finding");
        if (net.Severity != Severity.High || !net.Culprits[0].Name.StartsWith("app.exe")) throw new Exception($"net {net.Severity} {net.Culprits.FirstOrDefault()?.Name}");
    }

    private static void UiResponsiveness()
    {
        List<SwitchRec> sw = [];
        for (int k = 0; k < 100; k++)
        {
            sw.Add(new(Ms(k * 10), 0, 0, 100, 0, 0, 8, 0));
            sw.Add(new(Ms(k * 10 + 1), 0, 100, 0, 5, 6, 0, 8));
        }
        TraceData trace = new()
        {
            Metadata = new EtlReadResult(),
            Start = T0,
            End = Ms(1000),
            Cores = 2,
            Switches = [.. sw],
            Processes = [Pr(10, "ui-test.exe")],
            Threads = [Th(100, 10)],
            Win32kMonitoringEnabled = true,
            DeviceEvents =
            [
                new(Ms(900), DeviceSource.Win32k, 38, 4, 0, 10, "MessageCheckDelay",
                    new Dictionary<string, string>
                    {
                        ["DelayTimeMs"] = "219",
                        ["ImagePath"] = @"C:\test\ui-test.exe",
                        ["TimeSinceOldestInputMs"] = "16",
                    }, 100),
            ],
        };
        HealthReport report = new Analyzer(trace).Run("ui.etl");
        Finding ui = report.Findings.FirstOrDefault(f => f.Id == "ui-responsiveness") ?? throw new Exception("no UI delay finding");
        if (ui.Severity != Severity.Low || !ui.Title.Contains("219 ms")) throw new Exception($"UI severity/title: {ui.Severity} {ui.Title}");
        if (!ui.Victims.Any(v => v.Name == "ui-test.exe (10)")) throw new Exception("UI process not identified");
        if (!ui.Evidence.Any(e => e.Contains("TSA("))) throw new Exception("no TSA context");
        if (report.Gaps.Any(g => g.Area.Contains("UI"))) throw new Exception("UI coverage still listed as missing");
    }
}
