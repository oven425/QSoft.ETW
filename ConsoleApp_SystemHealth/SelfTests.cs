using QSoft.ETW;

using System.Buffers.Binary;
using System.Text.Json;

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
            ("未知身分不造假執行緒或借用舊行程名稱", UnknownIdentityStability),
            ("未知 TID 穩定維持等待及喚醒區間", UnknownTidWaitContinuity),
            ("缺少 Process 事件時推導穩定 PID epoch 並分離 reuse", UnknownProcessReuse),
            ("活躍期間分母不被全程稀釋", ActiveDenominator),
            ("排程狀態機首筆/重新同步/尾端截斷", SchedulerBoundaries),
            ("舊 ETL 的 Provider 啟用狀態保持未知", UnknownProviderSelection),
            ("DiskIO 只按同執行緒 I/O 重疊子區間歸類", DiskWaitOverlap),
            ("雙磁碟忙碌逐裝置取最差", DiskDeviceBusy),
            ("磁碟 busy 高但延遲正常不誤報", DiskBusyWithoutLatency),
            ("單核飽和只標記同核心同時間窗", SingleCoreSaturationWindow),
            ("CPU some-only 壓力不誤稱 CPU 飽和", CpuPressureWithoutSaturation),
            ("高優先權喚醒依當次優先權統計", WakePriorityAtActivation),
            ("喚醒健康判定要求足夠樣本", WakeHealthSampleGate),
            ("AC/DC 分段與無症狀散熱事件", PowerSourceSegmentsAndThermalCorrelation),
            ("C-state idle-exit 分布與 Core Parking provider", ProcessorIdleAndParking),
            ("Idle-wake 按 idle-exit state 與 parked interval 對時", IdleWakeParkingCorrelation),
            ("WrQueue 等待獨立統計且不誤稱 IOCP backlog", KernelQueueWait),
            ("Off-CPU Waiting 堆疊模組分類與 Unknown 兜底", OffCpuWaitingStackClassification),
            ("On-CPU Profile folded stack 聚合與 TID/PID 關聯", ProfileFlamegraphAggregation),
            ("應用啟動到首個 Present 的分段與未知結果", ApplicationStartupPresent),
            ("AFD/ThreadPoolIO/逐行程工作集資料已進入分析平面", EvidenceInputReadiness),
            ("因果圖只合併共同主因與重疊時間窗", CausalGraphGrouping),
            ("TCP 重傳代理分母不誇大", TcpProxyDenominator),
            ("Error 欄位:WMI/TCP 配對、失敗率分母與未量測來源", ErrorDenominatorsAndSources),
            ("高 hard fault 無停頓不報記憶體問題", MemoryHardFaultOnly),
            ("遺失事件時分數停用", LostEventScore),
            ("音訊週期逾時 → 長 DPC 驅動程式 + 程式啟動關聯", AudioMissFromDpc),
            ("健康追蹤不產生發現", HealthyTrace),
            ("音訊 Pump 逾時與 TCP 重傳", DeviceRules),
            ("Win32k UI 延遲與 TSA 執行緒歸因", UiResponsiveness),
            ("Counter 快篩建議依飽和資源選焦點", CounterTriageDecision),
            ("Focused capture 僅包含指定來源", FocusedCaptureSelection),
            ("GPU 未啟用與零事件分開判定", GpuCoverageStates),
            ("Focused capture 即使 SLO 全量也不給總分且 HTML 揭露範圍", FocusedCaptureScoreGate),
            ("完整量測來源才提供總分", FullCaptureScoreGate),
            ("SLO provider payload 與啟用狀態前提", SloProviderPrerequisites),
            ("SLO known-answer vectors 與高刷新率深度正規化", SloKnownAnswers),
            ("SLO finding 分層排序與 JSON schema", SloFindingClassificationAndJson),
            ("SLO 未量測、樣本不足與事件遺失不給總分", SloCoverageStates),
            ("FileIO 與 DiskIO 以 IRP/FileObject 對應且保留未配對量", FileIoDiskCorrelation),
            ("FileIO 操作與名稱生命週期關聯", FileIoLifecycleCorrelation),
            ("FileIO opcode 強型別事件與欄位", FileIoTypedEvents),
            ("Disk number 對應 Windows 裝置與 volume extent", StorageTopologySnapshot),
            ("DWM FrameId 間隔及跳號 cadence", DwmFrameCounterCadence),
            ("擷取 metadata 時間軸", CaptureMetadataTimeline),
            ("網卡 counter delta 與分方向鏈路利用率", NetworkCounterUtilization),
            ("網卡 counter reset/index 變動與未知 link speed", NetworkCounterDiscontinuities),
            ("Windows 網路介面 counter API smoke test", NetworkTopologySnapshot),
            ("網卡 utilization metadata 到 Markdown 報告", NetworkInterfaceReport),
            ("Live capture 網卡 metadata sampler round-trip", NetworkMetadataSampler),
        })
        {
            try { test(); Console.WriteLine($"PASS {name}"); }
            catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
        }

        Console.WriteLine(failed == 0 ? "All self-tests passed." : $"{failed} self-test(s) failed.");
        return failed == 0 ? 0 : 1;
    }

    private static void SloProviderPrerequisites()
    {
        DeviceEventRec[] payloadless =
        [
            new(Ms(1), DeviceSource.Gpu, 1, 10, 0, 0, "GPU event without payload",
                new Dictionary<string, string>()),
            new(Ms(1), DeviceSource.Win32k, 37, 10, 0, 0, "UI event without DelayTimeMs",
                new Dictionary<string, string>()),
            new(Ms(1), DeviceSource.Audio, 135, 10, 0, 0, "Audio event without Pump fields",
                new Dictionary<string, string>()),
        ];
        TraceData invalidPayloadTrace = Trace(10000,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0)],
            gpuMonitoringEnabled: true, win32kMonitoringEnabled: true, audioMonitoringEnabled: true,
            deviceEvents: [.. payloadless]);
        HealthReport invalidPayload = new Analyzer(invalidPayloadTrace).Run("invalid-slo-payload.etl");
        SloRow[] affectedPayloadRows = [.. invalidPayload.Slo.Where(s =>
            s.Dimension is "frame" or "ui_response" or "audio")];
        if (affectedPayloadRows.Length != 3 ||
            affectedPayloadRows.Any(s => s.State != "insufficient" || s.Deduction is not null) ||
            invalidPayload.HealthScore is not null)
            throw new Exception("payloadless frame, UI, and audio provider events must be insufficient, not scored as healthy");

        Dictionary<string, string> pumpFields = new()
        {
            ["PumpInstance"] = "0x1",
            ["TimeDelta"] = "100000",
            ["DevicePeriod"] = "100000",
        };
        DeviceEventRec[] eventsDespiteDisabledProviders =
        [
            new(Ms(1), DeviceSource.Gpu, 1, 10, 0, 0, "unexpected GPU",
                new Dictionary<string, string> { ["payload"] = "1" }),
            new(Ms(1), DeviceSource.Win32k, 37, 10, 0, 0, "unexpected UI",
                new Dictionary<string, string> { ["DelayTimeMs"] = "250" }),
            new(Ms(1), DeviceSource.Audio, 135, 10, 0, 0, "unexpected Audio", pumpFields),
        ];
        HealthReport disabledProviders = new Analyzer(Trace(10000,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0)],
            deviceEvents: [.. eventsDespiteDisabledProviders],
            captureMetadata: new CaptureMeta([new(0, 10)], [new(0, 0)], 60)))
            .Run("inconsistent-slo-providers.etl");
        SloRow[] inconsistentRows = [.. disabledProviders.Slo.Where(s =>
            s.Dimension is "frame" or "ui_response" or "audio")];
        if (inconsistentRows.Length != 3 ||
            inconsistentRows.Any(s => s.State != "unmeasured" || s.Deduction is not null) ||
            disabledProviders.HealthScore is not null)
            throw new Exception("events from providers marked disabled are invalid SLO evidence and must not be scored");
    }

    private static TraceData Trace(double lengthMs, List<SwitchRec> switches, List<ReadyRec>? readies = null,
        List<InterruptRec>? interrupts = null, List<ProcRec>? processes = null, List<ThreadRec>? threads = null,
        List<ImageRec>? images = null, List<DiskRec>? disk = null, List<HardFaultRec>? faults = null,
        bool captureSelectionKnown = true, bool pnpMonitoringEnabled = false, List<StackRec>? stacks = null,
        List<FreqRec>? frequencies = null, List<PowerRec>? power = null, bool powerMonitoringEnabled = false,
        List<ProfileEventInfo>? profiles = null, List<PresentRec>? presents = null,
        bool kernelCpuMonitoringEnabled = false, bool gpuMonitoringEnabled = false,
        bool win32kMonitoringEnabled = false, bool audioMonitoringEnabled = false,
        bool fullCapture = true, string[]? captureFocus = null, List<DeviceEventRec>? deviceEvents = null,
        bool dwmMonitoringEnabled = false, List<FileIOEventInfo>? fileIo = null,
        CaptureMeta? captureMetadata = null, bool networkMonitoringEnabled = false,
        List<MemoryWorkingSetSnapshotEventInfo>? workingSetSnapshots = null) => new()
    {
        Metadata = new EtlReadResult(),
        Start = T0, End = Ms(lengthMs), Cores = 2,
        MonitoringSelectionKnown = captureSelectionKnown, PnPMonitoringEnabled = pnpMonitoringEnabled,
        KernelCpuMonitoringEnabled = kernelCpuMonitoringEnabled || switches.Count > 0 || (interrupts?.Count ?? 0) > 0,
        GpuMonitoringEnabled = gpuMonitoringEnabled,
        DwmMonitoringEnabled = dwmMonitoringEnabled,
        Win32kMonitoringEnabled = win32kMonitoringEnabled,
        AudioMonitoringEnabled = audioMonitoringEnabled,
        MemoryMonitoringEnabled = (faults?.Count ?? 0) > 0,
        NetworkMonitoringEnabled = networkMonitoringEnabled,
        NetworkIoMonitoringEnabled = networkMonitoringEnabled,
        WorkingSetSnapshots = workingSetSnapshots ?? [],
        DiskMonitoringEnabled = (disk?.Count ?? 0) > 0,
        FullCapture = captureSelectionKnown && fullCapture,
        CaptureFocus = [.. (captureFocus ?? [])],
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
        FileIo = fileIo ?? [],
        DeviceEvents = deviceEvents ?? [],
        CaptureMetadata = captureMetadata,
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
        IReadOnlyList<string> focus = WindowsTriage.RecommendFocus(90, 8, 92, 60,
            maxCoreCpuP95: 90, processorQueueP95: 2);
        if (!focus.SequenceEqual(["CPU", "Memory", "Disk"]))
            throw new Exception($"unexpected saturated-resource focus: {string.Join(",", focus)}");
        IReadOnlyList<string> normal = WindowsTriage.RecommendFocus(20, 45, 10, 2);
        if (normal.Count != 1 || !normal[0].StartsWith("No dominant", StringComparison.Ordinal))
            throw new Exception("healthy counters should not imply a resource bottleneck");
        IReadOnlyList<string> singleCore = WindowsTriage.RecommendFocus(30, 45, 5, 2,
            maxCoreCpuP95: 98, processorQueueP95: 0.1, maxCoreCpuAbove80Seconds: 4);
        if (!singleCore.Contains("CPU"))
            throw new Exception("sustained single-core saturation should recommend CPU tracing even without total CPU or queue pressure");
        IReadOnlyList<string> transientCore = WindowsTriage.RecommendFocus(20, 45, 5, 2,
            maxCoreCpuP95: 25, maxCoreCpuMax: 99);
        if (!transientCore.Contains("CPU"))
            throw new Exception("a short near-saturated per-core sample must not disappear behind P95");
        IReadOnlyList<string> diskBusyOnly = WindowsTriage.RecommendFocus(20, 45, 95, 2);
        if (diskBusyOnly.Contains("Disk"))
            throw new Exception("disk busy alone must not trigger a disk focus");
        IReadOnlyList<string> tooShort = WindowsTriage.RecommendFocus(99, 5, 5, 200,
            maxCoreCpuP95: 99, maxCoreCpuMax: 99, observedSeconds: 1);
        if (!tooShort.SequenceEqual([WindowsTriage.InsufficientWindowMessage]))
            throw new Exception("a counter window shorter than the minimum must not produce a focus recommendation");
        // 門檻邊界:剛好達門檻觸發,略低不觸發;總 CPU 需同時有 queue。
        (string Name, IReadOnlyList<string> AtThreshold, IReadOnlyList<string> BelowThreshold, string Focus)[] boundaries =
        [
            ("total CPU + queue", WindowsTriage.RecommendFocus(80, 50, 0, 0, processorQueueP95: 1),
                WindowsTriage.RecommendFocus(79.9, 50, 0, 0, processorQueueP95: 1), "CPU"),
            ("total CPU needs queue", WindowsTriage.RecommendFocus(80, 50, 0, 0, processorQueueP95: 1),
                WindowsTriage.RecommendFocus(99, 50, 0, 0, processorQueueP95: 0.9), "CPU"),
            ("core P95", WindowsTriage.RecommendFocus(0, 50, 0, 0, maxCoreCpuP95: 80),
                WindowsTriage.RecommendFocus(0, 50, 0, 0, maxCoreCpuP95: 79.9), "CPU"),
            ("core above 80 seconds", WindowsTriage.RecommendFocus(0, 50, 0, 0, maxCoreCpuAbove80Seconds: 3),
                WindowsTriage.RecommendFocus(0, 50, 0, 0, maxCoreCpuAbove80Seconds: 2.75), "CPU"),
            ("core max", WindowsTriage.RecommendFocus(0, 50, 0, 0, maxCoreCpuMax: 95),
                WindowsTriage.RecommendFocus(0, 50, 0, 0, maxCoreCpuMax: 94.9), "CPU"),
            ("DPC", WindowsTriage.RecommendFocus(0, 50, 0, 0, dpcP95: 10),
                WindowsTriage.RecommendFocus(0, 50, 0, 0, dpcP95: 9.9), "CPU"),
            ("interrupt", WindowsTriage.RecommendFocus(0, 50, 0, 0, interruptP95: 10),
                WindowsTriage.RecommendFocus(0, 50, 0, 0, interruptP95: 9.9), "CPU"),
            ("memory", WindowsTriage.RecommendFocus(0, 10, 0, 0), WindowsTriage.RecommendFocus(0, 10.1, 0, 0), "Memory"),
            ("disk latency", WindowsTriage.RecommendFocus(0, 50, 0, 50), WindowsTriage.RecommendFocus(0, 50, 0, 49.9), "Disk"),
            ("minimum window", WindowsTriage.RecommendFocus(0, 50, 0, 50, observedSeconds: 10),
                WindowsTriage.RecommendFocus(0, 50, 0, 50, observedSeconds: 9.75), "Disk"),
        ];
        foreach (var boundary in boundaries)
            if (!boundary.AtThreshold.Contains(boundary.Focus) || boundary.BelowThreshold.Contains(boundary.Focus))
                throw new Exception($"triage threshold boundary failed: {boundary.Name}");
        Equal(0.75, WindowsTriage.SecondsAboveThreshold([90, 85, 79, 99], 80),
            "250ms per-core threshold duration");
        if (!WindowsTriage.IsAggregateProcessorCounterPath(@"\Processor(_Total)\% Processor Time") ||
            WindowsTriage.IsAggregateProcessorCounterPath(@"\Processor(0,1)\% Processor Time"))
            throw new Exception("per-core counter expansion must exclude the aggregate _Total instance only");
    }

    private static void FocusedCaptureSelection()
    {
        CaptureSelection memory = new(new(["memory"], StringComparer.OrdinalIgnoreCase));
        if (!memory.Includes("memory") || !memory.Includes("disk") ||
            !memory.IncludedScopes.SequenceEqual(["memory", "disk"]) || memory.Includes("network") || memory.IsFull)
            throw new Exception("memory focus should include DiskIO evidence while retaining a focused scope");
        CaptureSelection audio = new(new(["audio"], StringComparer.OrdinalIgnoreCase));
        CaptureSelection devices = new(new(["devices"], StringComparer.OrdinalIgnoreCase));
        CaptureSelection fileio = new(new(["fileio"], StringComparer.OrdinalIgnoreCase));
        CaptureSelection deep = new(new(["deep"], StringComparer.OrdinalIgnoreCase));
        CaptureSelection ui = new(new(["ui"], StringComparer.OrdinalIgnoreCase));
        CaptureSelection network = new(new(["network"], StringComparer.OrdinalIgnoreCase));
        if (!audio.Includes("cpu") || !audio.Includes("wmi") ||
            !ui.Includes("gpu") || !network.Includes("wlan") || !network.Includes("wmi") || network.Includes("devices") ||
            !audio.IncludedScopes.SequenceEqual(["cpu", "audio"]))
            throw new Exception("focus dependencies should close over only the required providers and report scopes");
        if (!devices.Includes("audio") || !devices.Includes("cpu") ||
            !devices.IncludedScopes.SequenceEqual(["cpu", "audio", "devices"]))
            throw new Exception("device focus should include audio engine and CPU/power telemetry for USB and built-in speaker analysis");
        if (!fileio.Includes("fileio") || fileio.Includes("deep") || !deep.Includes("fileio"))
            throw new Exception("fileio focus should collect file events without enabling ALPC/SystemCall deep tracing");
        if (!new CaptureSelection(null).Includes("deep"))
            throw new Exception("default full capture should retain every source");
        // 完整映射表:每個 focus 展開後的報告範圍,以及會一併啟用的內部來源(wmi/wlan)。
        (string Focus, string[] Scopes, string[] Internal)[] mapping =
        [
            ("cpu", ["cpu"], ["wmi"]),
            ("memory", ["memory", "disk"], []),
            ("disk", ["disk"], []),
            ("network", ["network"], ["wmi", "wlan"]),
            ("gpu", ["gpu"], []),
            ("audio", ["cpu", "audio"], ["wmi"]),
            ("ui", ["gpu", "ui"], []),
            ("devices", ["cpu", "audio", "devices"], ["wmi"]),
            ("fileio", ["fileio"], []),
            ("deep", ["fileio", "deep"], []),
        ];
        foreach (var entry in mapping)
        {
            CaptureSelection selection = new(new([entry.Focus], StringComparer.OrdinalIgnoreCase));
            string[] internalSources = [.. new[] { "wmi", "wlan" }.Where(selection.Includes)];
            if (!selection.IncludedScopes.SequenceEqual(entry.Scopes) || !internalSources.SequenceEqual(entry.Internal))
                throw new Exception($"focus mapping changed for {entry.Focus}: {string.Join(",", selection.IncludedScopes)} / {string.Join(",", internalSources)}");
        }
    }

    private static void GpuCoverageStates()
    {
        HealthReport disabled = new Analyzer(Trace(100, [], gpuMonitoringEnabled: false)).Run("gpu-disabled.etl");
        if (disabled.Healthy.Any(c => c.Name == "GPU 穩定性") ||
            disabled.ProviderValidation.Single(p => p.Provider == "DxgKrnl GPU").State != MeasurementState.Unmeasured ||
            disabled.Use.Single(r => r.Resource == "GPU").Status != Status.Unknown)
            throw new Exception("disabled GPU monitoring was presented as a healthy no-TDR result");
        if (!disabled.Gaps.Any(g => g.Area == "GPU 與畫面 Present" && g.Missing == "未啟用"))
            throw new Exception("disabled GPU monitoring should be identified as unmeasured");
        string disabledHtml = HtmlReport.Build(disabled);
        if (disabledHtml.Contains("沒有 TDR", StringComparison.Ordinal) ||
            !disabledHtml.Contains("GPU 與畫面 Present", StringComparison.Ordinal) ||
            !disabledHtml.Contains("未量測", StringComparison.Ordinal))
            throw new Exception("GPU-disabled HTML must show coverage as unmeasured without asserting no TDR");

        HealthReport enabled = new Analyzer(Trace(100, [], gpuMonitoringEnabled: true)).Run("gpu-enabled-empty.etl");
        if (enabled.ProviderValidation.Single(p => p.Provider == "DxgKrnl GPU").State != MeasurementState.Ok ||
            !enabled.Healthy.Any(c => c.Name == "GPU 穩定性" && c.Result.Contains("沒有 TDR")) ||
            enabled.Use.Single(r => r.Resource == "GPU").Status != Status.Ok)
            throw new Exception("enabled GPU monitoring with no events should be normal, not unmeasured");

        HealthReport uiAndAudio = new Analyzer(Trace(100, [], win32kMonitoringEnabled: true, audioMonitoringEnabled: true))
            .Run("ui-audio-empty.etl");
        if (uiAndAudio.ProviderValidation.Single(p => p.Provider == "Win32k UI").State != MeasurementState.Ok ||
            uiAndAudio.ProviderValidation.Single(p => p.Provider == "Microsoft-Windows-Audio").State != MeasurementState.Unmeasured ||
            uiAndAudio.Red.Single(r => r.Path == "UI 訊息/輸入處理").Status != Status.Ok ||
            uiAndAudio.Use.Single(r => r.Resource.StartsWith("音訊引擎", StringComparison.Ordinal)).Status != Status.Unknown ||
            uiAndAudio.Gaps.Any(g => g.Area == "UI 延遲"))
            throw new Exception("zero UI events should be normal while an unstarted audio pump is unmeasured");

        HealthReport noData = new Analyzer(Trace(100, [])).Run("no-data.etl");
        if (noData.Kpi["CPU 平均使用率"] != "?" || noData.Kpi["Memory stall 總秒數"] != "?" ||
            noData.Kpi["Disk stall 總秒數"] != "?")
            throw new Exception("KPIs without source samples must not display zero values");
    }

    private static void FocusedCaptureScoreGate()
    {
        TraceData trace = Trace(100,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0)],
            fullCapture: false, captureFocus: ["cpu"]);
        HealthReport report = new Analyzer(trace).Run("focused.etl");
        if (report.HealthScore is not null || !report.ScoreNote.Contains("僅擷取 cpu"))
            throw new Exception("focused capture must not produce an overall score");
        if (report.CaptureScope != "焦點擷取：cpu" || !report.UncapturedFocus.Contains("gpu"))
            throw new Exception("focused capture scope and omitted dimensions should be reported");

        HealthReport completeFocused = new Analyzer(FullyMeasuredSloTrace(fullCapture: false)).Run("focused-complete.etl");
        if (completeFocused.HealthScore is not null ||
            completeFocused.Slo.Count != 4 ||
            completeFocused.Slo.Any(slo => slo.Deduction is null))
            throw new Exception("focused capture must withhold the total even when every SLO dimension is measurable, while preserving dimension sub-scores");
        string html = HtmlReport.Build(completeFocused);
        if (!html.Contains("擷取範圍：焦點擷取：cpu、gpu、ui、audio", StringComparison.Ordinal) ||
            !html.Contains("未擷取範圍：", StringComparison.Ordinal) ||
            !html.Contains("健康分數</span><b class=\"score\">N/A", StringComparison.Ordinal))
            throw new Exception("HTML should show focus scope, omitted areas, and no total score");
    }

    private static void FullCaptureScoreGate()
    {
        TraceData trace = Trace(100,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0)],
            kernelCpuMonitoringEnabled: true, gpuMonitoringEnabled: true,
            win32kMonitoringEnabled: true, audioMonitoringEnabled: true);
        HealthReport report = new Analyzer(trace).Run("full-capture.etl");
        if (report.HealthScore is not null || report.CaptureScope != "完整擷取" ||
            !report.Slo.Any(s => s.Dimension == "audio" && s.State == "unmeasured") ||
            !report.Slo.Any(s => s.Dimension == "wake" && s.State == "insufficient") ||
            report.Slo.Single(s => s.Dimension == "ui_response").Deduction is null)
            throw new Exception("full capture must still withhold the total when a symptom dimension is unmeasured or insufficient");
        ScoreCoverage? incompleteCoverage = report.ScoreCoverage;
        if (incompleteCoverage is null || incompleteCoverage.TotalDimensions != 4 ||
            incompleteCoverage.ScoredDimensions != report.Slo.Count(s => s.Deduction.HasValue) ||
            incompleteCoverage.Percent != incompleteCoverage.ScoredDimensions * 25)
            throw new Exception("report coverage should disclose the scored-dimension numerator, denominator, and normalized percentage");
        string incompleteHtml = HtmlReport.Build(report);
        if (!incompleteHtml.Contains("未量測", StringComparison.Ordinal) ||
            !incompleteHtml.Contains("樣本不足", StringComparison.Ordinal) ||
            incompleteHtml.Contains("<td>frame</td><td>正常</td>", StringComparison.Ordinal) ||
            !incompleteHtml.Contains("僅提供可量測維度子分數", StringComparison.Ordinal))
            throw new Exception("HTML should preserve measured sub-scores but not present missing SLO dimensions as normal");

        HealthReport complete = new Analyzer(FullyMeasuredSloTrace(fullCapture: true)).Run("full-complete.etl");
        if (complete.HealthScore is null || complete.CaptureScope != "完整擷取" ||
            complete.ScoreCoverage is not { ScoredDimensions: 4, TotalDimensions: 4, Percent: 100 } ||
            !complete.ScoreNote.Contains("SLO coverage：4/4 個維度納入子分數（100%）", StringComparison.Ordinal) ||
            !complete.ScoreNote.Contains("未校準，不可跨擷取設定比較", StringComparison.Ordinal))
            throw new Exception("complete, known-scope full capture should retain the overall score and disclose coverage and comparability");
        string comparableHtml = HtmlReport.Build(complete);
        RunRecord completeRun = new()
        {
            Mode = "analyze", CommandLine = "", RunAt = DateTime.UnixEpoch, Machine = "",
            OsVersion = "", ToolVersion = "", Report = complete,
        };
        string comparableMarkdown = MarkdownReport.Build(completeRun);
        if (!comparableHtml.Contains("未校準，不可跨擷取設定比較", StringComparison.Ordinal) ||
            !comparableMarkdown.Contains("未校準，不可跨擷取設定比較", StringComparison.Ordinal))
            throw new Exception("HTML and Markdown must warn that uncalibrated scores cannot be compared across capture settings");
        HealthReport shortCapture = new Analyzer(Trace(1000, [new(Ms(0), 0, 0, 100, 0, 0, 8, 0)],
            kernelCpuMonitoringEnabled: true)).Run("short.etl");
        if (shortCapture.HealthScore is not null || !shortCapture.ScoreNote.Contains("短於 10 秒", StringComparison.Ordinal))
            throw new Exception("captures shorter than the minimum must not produce a total score");

        HealthReport unknownScope = new Analyzer(FullyMeasuredSloTrace(fullCapture: true, selectionKnown: false))
            .Run("unknown-scope.etl");
        if (unknownScope.HealthScore is not null || unknownScope.CaptureScope != "擷取範圍未知（既有 ETL）")
            throw new Exception("unknown capture scope must withhold the overall score even when all SLO rows are measurable");
    }

    private static TraceData FullyMeasuredSloTrace(bool fullCapture, bool selectionKnown = true)
    {
        List<SwitchRec> switches = [new(Ms(0), 0, 0, 100, 0, 0, 16, 0)];
        List<ReadyRec> readies = [];
        for (int i = 0; i < 100; i++)
        {
            double cycleMs = i * 10;
            switches.Add(new(Ms(cycleMs + 1), 0, 100, 0, 5, 13, 0, 16));
            readies.Add(new(Ms(cycleMs + 2), 0, 100, 200, 20, false));
            switches.Add(new(Ms(cycleMs + 3), 0, 0, 100, 0, 0, 16, 0));
        }

        Dictionary<string, string> pumpFields = new()
        {
            ["PumpInstance"] = "0x1",
            ["TimeDelta"] = "100000",
            ["DevicePeriod"] = "100000",
        };
        List<DeviceEventRec> events =
        [
            new(Ms(1), DeviceSource.Gpu, 1, 5, 0, 0, "Test GPU payload",
                new Dictionary<string, string> { ["payload"] = "1" }),
            new(Ms(5), DeviceSource.Win32k, 37, 5, 0, 10, "MessageCheckDelay",
                new Dictionary<string, string> { ["DelayTimeMs"] = "250" }),
        ];
        events.AddRange(Enumerable.Range(0, 100).Select(i =>
            new DeviceEventRec(Ms(i * 10), DeviceSource.Audio, 135, 5, 0, 0, "Pump: Correct Position", pumpFields)));
        return Trace(10000, switches, readies,
            processes: [Pr(10, "foreground.exe"), Pr(20, "waker.exe")],
            threads: [Th(100, 10), Th(200, 20)],
            captureSelectionKnown: selectionKnown,
            kernelCpuMonitoringEnabled: true,
            gpuMonitoringEnabled: true,
            win32kMonitoringEnabled: true,
            audioMonitoringEnabled: true,
            fullCapture: fullCapture,
            captureFocus: fullCapture ? null : ["cpu", "gpu", "ui", "audio"],
            deviceEvents: events,
            captureMetadata: new CaptureMeta([new(0, 10)], [new(0, 0)], 100),
            presents: [.. Enumerable.Range(0, 61).Select(i => new PresentRec(Ms(i * 10), 10, 100))]);
    }

    private static void SloKnownAnswers()
    {
        SloScoreResult healthy = SloScorer.Score(SloMeasurements(), false);
        Equal(100, healthy.Score!.Value, "all dimensions healthy");
        if (healthy.Coverage is not { ScoredDimensions: 4, TotalDimensions: 4, Percent: 100 })
            throw new Exception("complete score coverage should be 4/4 (100%)");

        SloScoreResult uiLowRate = SloScorer.Score(SloMeasurements(uiRate: 0.1, uiMax: 200), false);
        SloScoreResult uiHigherRate = SloScorer.Score(SloMeasurements(uiRate: 0.2, uiMax: 200), false);
        Equal(0.25, uiLowRate.Dimensions.Single(d => d.Row.Dimension == "ui_response").Deduction!.Value,
            "continuous UI rate deduction");
        Equal(0.5, uiHigherRate.Dimensions.Single(d => d.Row.Dimension == "ui_response").Deduction!.Value,
            "continuous UI rate increase");

        SloScoreResult oneDimensionMax = SloScorer.Score(SloMeasurements(frameRate: 0.5, frameMax: 700), false);
        Equal(40, oneDimensionMax.Dimensions.Single(d => d.Row.Dimension == "frame").Deduction!.Value,
            "single-dimension penalty cap");
        Equal(60, oneDimensionMax.Score!.Value, "single dimension cannot reduce score to zero");

        SloScoreResult allDimensionsMax = SloScorer.Score(SloMeasurements(
            frameRate: 0.5, frameMax: 700,
            uiRate: 12, uiMax: 3000,
            audioRate: 0.01, audioMaxPeriods: 10,
            wakeRate: 0.5, wakeP99: 100), false);
        Equal(0, allDimensionsMax.Score!.Value, "score floor after multiple severe dimensions");
        if (allDimensionsMax.Dimensions.Any(d => d.Deduction is null))
            throw new Exception("all severe dimensions should be scored before applying the zero floor");

        SloScoreResult frameActual = SloScorer.Score(SloMeasurements(frameRate: 113 / 310.0, frameMax: 552), false);
        Equal(0.7235, frameActual.Dimensions.Single(d => d.Row.Dimension == "frame").ViolationLevel!.Value,
            "frame violation level", 0.0001);
        Equal(28.9401, frameActual.Dimensions.Single(d => d.Row.Dimension == "frame").Deduction!.Value,
            "frame deduction", 0.0001);

        SloScoreResult frozen = SloScorer.Score(SloMeasurements(frameRate: 0.005, frameMax: 700), false);
        Equal(20, frozen.Dimensions.Single(d => d.Row.Dimension == "frame").Deduction!.Value, "single frozen frame");

        SloScoreResult ui = SloScorer.Score(SloMeasurements(uiRate: 1, uiMax: 282), false);
        Equal(2.5, ui.Dimensions.Single(d => d.Row.Dimension == "ui_response").Deduction!.Value, "UI delay");

        SloScoreResult audio = SloScorer.Score(SloMeasurements(audioRate: 0.001, audioMaxPeriods: 2), false);
        Equal(4.5154, audio.Dimensions.Single(d => d.Row.Dimension == "audio").Deduction!.Value,
            "single missed audio period", 0.0001);

        SloScoreResult wake = SloScorer.Score(SloMeasurements(wakeRate: 0.1, wakeP99: 30), false);
        Equal(4.7712, wake.Dimensions.Single(d => d.Row.Dimension == "wake").Deduction!.Value, "wake latency", 0.0001);

        SloScoreResult realReport = SloScorer.Score(SloMeasurements(frameRate: 113 / 310.0, frameMax: 552,
            uiRate: 1, uiMax: 282), false);
        Equal(68.5599, realReport.Score!.Value, "known report total", 0.0001);

        SloScoreResult highRefresh = SloScorer.Score(
            SloMeasurements(frameRate: 0, frameMax: 20, frameThreshold: 2 * 1000 / 120.0), false);
        if (highRefresh.Dimensions.Single(d => d.Row.Dimension == "frame").Deduction is not > 0)
            throw new Exception("120Hz frame depth should use the dynamic 16.7ms threshold");
    }

    private static void SloCoverageStates()
    {
        SloScoreResult unmeasured = SloScorer.Score(
            SloMeasurements(frameState: MeasurementState.Unmeasured), false);
        if (unmeasured.Score is not null ||
            unmeasured.Dimensions.Single(d => d.Row.Dimension == "frame").Row.Sli is not null ||
            unmeasured.Dimensions.Single(d => d.Row.Dimension == "ui_response").Deduction is null ||
            unmeasured.Coverage is not { ScoredDimensions: 3, TotalDimensions: 4, Percent: 75 })
            throw new Exception("unmeasured dimensions must not contribute, while measured sub-scores remain");

        SloScoreResult insufficient = SloScorer.Score(
            SloMeasurements(wakeState: MeasurementState.Insufficient), false);
        if (insufficient.Score is not null ||
            insufficient.Dimensions.Single(d => d.Row.Dimension == "wake").Row.State != "insufficient" ||
            insufficient.Coverage is not { ScoredDimensions: 3, TotalDimensions: 4, Percent: 75 })
            throw new Exception("insufficient sample dimensions must withhold the total");

        SloScoreResult lost = SloScorer.Score(SloMeasurements(), true);
        if (lost.Score is not null || lost.Dimensions.Any(d => d.Deduction is not null || d.Row.State != "insufficient") ||
            lost.Coverage is not { ScoredDimensions: 0, TotalDimensions: 4, Percent: 0 })
            throw new Exception("event loss must disable all SLO deductions and the total score");
    }

    private static SloMeasurement[] SloMeasurements(double frameRate = 0, double frameMax = 33,
        double frameThreshold = 33, MeasurementState frameState = MeasurementState.Ok,
        double uiRate = 0, double uiMax = 0, MeasurementState uiState = MeasurementState.Ok,
        double audioRate = 0, double audioMaxPeriods = 1, MeasurementState audioState = MeasurementState.Ok,
        double wakeRate = 0, double wakeP99 = 10, MeasurementState wakeState = MeasurementState.Ok) =>
    [
        new(SloDimension.Frame, frameState, frameRate, frameMax, frameThreshold, 100, "test"),
        new(SloDimension.Ui, uiState, uiRate, uiMax, 200, 100, "test"),
        new(SloDimension.Audio, audioState, audioRate, audioMaxPeriods, 1, 100, "test"),
        new(SloDimension.Wake, wakeState, wakeRate, wakeP99, 10, 100, "test"),
    ];

    private static void StorageTopologySnapshot()
    {
        StorageTopologyResult topology = StorageTopologyReader.Read();
        if (topology.Disks.Count == 0)
            throw new Exception($"no disk interfaces or volume extents found: {topology.Error ?? "no details"}");
        if (topology.Disks.Select(d => d.DiskNumber).Distinct().Count() != topology.Disks.Count)
            throw new Exception("disk topology contains duplicate disk numbers");
        if (topology.Disks.Any(d => string.IsNullOrWhiteSpace(d.DevicePath) ||
            !d.DevicePath.StartsWith(@"\\.\PhysicalDrive", StringComparison.Ordinal)))
            throw new Exception("disk topology has an invalid PhysicalDrive path");
        if (!topology.Disks.Any(d => !string.IsNullOrWhiteSpace(d.DeviceManagerName)))
            throw new Exception($"no Device Manager friendly name was resolved: {topology.Error ?? "no details"}");
        if (!topology.Disks.Any(d => d.Volumes.Count > 0))
            throw new Exception($"no volume extent was mapped to a disk number: {topology.Error ?? "no details"}");

        StorageDiskSnapshot source = topology.Disks[0];
        CaptureMeta metadata = new([], [], null, StorageDisks: [source]);
        CaptureMeta roundTrip = JsonSerializer.Deserialize<CaptureMeta>(JsonSerializer.Serialize(metadata),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new Exception("storage capture metadata did not deserialize");
        if (roundTrip.StorageDisks?.Single().DiskNumber != source.DiskNumber)
            throw new Exception("storage capture metadata did not round-trip");
        CaptureMeta oldMetadata = JsonSerializer.Deserialize<CaptureMeta>(
            """{"foreground":[],"lastInput":[],"displayHz":null}""",
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new Exception("legacy capture metadata did not deserialize");
        if (oldMetadata.StorageDisks is not null)
            throw new Exception("legacy capture metadata should leave storage topology unknown");

        HealthReport report = new Analyzer(Trace(100, [], captureMetadata: roundTrip)).Run("storage-topology.etl");
        if (report.StorageTopology.Count != 1 || report.StorageTopology[0].DiskNumber != source.DiskNumber)
            throw new Exception("captured storage topology was not retained in the report");
    }

    private static void FileIoTypedEvents()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
        Check(!typeof(FileIoNameEventInfo).IsValueType && !typeof(FileIoCreateEventInfo).IsValueType &&
              !typeof(FileIoDirectoryEventInfo).IsValueType, "string events must be record classes");
        Check(!System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<FileIoEventHeader>() &&
              !System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<FileIoSimpleOpEventInfo>() &&
              !System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<FileIoReadWriteEventInfo>() &&
              !System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<FileIoInfoEventInfo>() &&
              !System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<FileIoOperationEndEventInfo>(),
              "numeric events must contain no references");

        FileIOEventInfo e = new()
        {
            Timestamp = new DateTime(Ms(1)), EventId = 7, Version = 3, Opcode = 0, ProcessId = 100, ThreadId = 101,
            Fields = new Dictionary<string, string> { ["FileName"] = "name" },
            FileObjectValue = 1, IrpValue = 2, FileKey = 3, OperationThreadId = 4, Offset = 0, IoSize = 5,
            IoFlags = 6, CreateOptions = 7, FileAttributes = 8, ShareAccess = 9, ExtraInfo = 10,
            NtStatus = 11, InfoClass = 12, DirectoryLength = 13, FileIndex = 14, OpenPath = "open", DirectoryPattern = "*.txt",
        };
        byte[] all = [0, 32, 35, 36, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 79, 80, 255];
        foreach (byte opcode in all)
        {
            e = e with { Opcode = opcode };
            int matches = 0;
            if (FileIoNameEventInfo.TryCreate(in e, out var name))
            {
                matches++; Check(name is { FileName: "name", FileObject: 1 } && name.Header.Opcode == opcode, "name payload");
            }
            if (FileIoCreateEventInfo.TryCreate(in e, out var create))
            {
                matches++; Check(create is { Irp: 2, OperationThreadId: 4, FileObject: 1, CreateOptions: 7,
                    FileAttributes: 8, ShareAccess: 9, OpenPath: "open" }, "create payload");
            }
            if (FileIoSimpleOpEventInfo.TryCreate(in e, out var simple))
            {
                matches++; Check(simple is { Irp: 2, OperationThreadId: 4, FileObject: 1, FileKey: 3 }, "simple payload");
            }
            if (FileIoReadWriteEventInfo.TryCreate(in e, out var rw))
            {
                matches++; Check(rw is { Offset: 0, Irp: 2, OperationThreadId: 4, FileObject: 1, FileKey: 3,
                    IoSize: 5, IoFlags: 6 } && rw.Header is { EventId: 7, Version: 3, ProcessId: 100, ThreadId: 101 }, "read/write payload");
            }
            if (FileIoInfoEventInfo.TryCreate(in e, out var info))
            {
                matches++; Check(info is { Irp: 2, OperationThreadId: 4, FileObject: 1, FileKey: 3,
                    ExtraInfo: 10, InfoClass: 12 }, "info payload");
            }
            if (FileIoDirectoryEventInfo.TryCreate(in e, out var dir))
            {
                matches++; Check(dir is { Irp: 2, OperationThreadId: 4, FileObject: 1, FileKey: 3,
                    Length: 13, InfoClass: 12, FileIndex: 14, Pattern: "*.txt" }, "directory payload");
            }
            if (FileIoOperationEndEventInfo.TryCreate(in e, out var end))
            {
                matches++; Check(end is { Irp: 2, ExtraInfo: 10, NtStatus: 11 }, "operation end payload");
            }
            Check(matches == (opcode is 79 or 80 or 255 ? 0 : 1), $"opcode {opcode} matched {matches} types");
        }
        e = e with { Opcode = 67, Offset = null, IoSize = null };
        Check(FileIoReadWriteEventInfo.TryCreate(in e, out var missing) && missing.Offset is null && missing.IoSize is null,
            "missing fields must remain null");
        e = e with { Opcode = 0, Fields = new Dictionary<string, string>() };
        Check(FileIoNameEventInfo.TryCreate(in e, out var noName) && noName is { FileName: null }, "missing name must remain null");
        FileIOEventInfo uninitialized = default;
        Check(!FileIoNameEventInfo.TryCreate(in uninitialized, out _), "uninitialized legacy event must be rejected");
    }

    private static void FileIoLifecycleCorrelation()
    {
        static FileIOEventInfo E(byte opcode, int time, ulong? irp = null, ulong? obj = null,
            ulong? key = null, string? name = null, string? open = null, uint? status = null,
            string? pattern = null) => new()
        {
            Timestamp = new DateTime(Ms(time)), EventId = 0, Version = 3, Opcode = opcode,
            ProcessId = 100, ThreadId = 7, Fields = new Dictionary<string, string>(),
            IrpValue = irp, FileObjectValue = obj, FileKey = key, FileName = name ?? "",
            OpenPath = open, NtStatus = status, DirectoryPattern = pattern,
        };
        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
        static string? Name(FileIoCorrelation c, int time, ulong? obj = null, ulong? key = null) =>
            c.Add(E(70, time, obj: obj, key: key)).Event.ResolvedFileName;

        var pairs = new FileIoCorrelation();
        int t = 0;
        foreach (byte opcode in new byte[] { 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 77 })
        {
            FileIOEventInfo start = E(opcode, ++t, irp: 9);
            Check(pairs.Add(start).Operation is null, "start must not match itself");
            FileIoMatchedOperation? op = pairs.Add(E(76, ++t, irp: 9)).Operation;
            Check(op is { } matched && matched.Start.Opcode == opcode && matched.End.Opcode == 76 &&
                matched.Duration == TimeSpan.FromMilliseconds(1), $"pair or duration for {opcode}");
        }
        Check(pairs.Add(E(78, ++t, irp: 9)).Operation is null && pairs.RemainingInitializations == 0,
            "unknown opcode tracked as a start");
        Check(pairs.Add(E(76, ++t, irp: 9)).Operation is null, "old completion reused a start");
        Check(pairs.Add(E(70, ++t, irp: 0)).Operation is null, "zero start");
        Check(pairs.Add(E(70, ++t) with { Irp = 22 }).Operation is null, "missing IRP start");
        Check(pairs.Add(E(76, ++t, irp: 0)).Operation is null, "zero completion");
        Check(pairs.Add(E(76, ++t) with { Irp = 22 }).Operation is null, "missing IRP completion");
        Check(pairs.UnmatchedInitializations == 2 && pairs.UnmatchedCompletions == 3 &&
            pairs.RemainingInitializations == 0, "missing identity counters");

        var duplicate = new FileIoCorrelation();
        duplicate.Add(E(70, 1, irp: 10));
        duplicate.Add(E(71, 2, irp: 10));
        Check(duplicate.RemainingInitializations == 0 && duplicate.UnmatchedInitializations == 2 &&
              duplicate.UnmatchedInitializations + duplicate.RemainingInitializations == 2,
            "ambiguous starts must be counted once at trace end");
        Check(duplicate.Add(E(76, 3, irp: 10)).Operation is null &&
              duplicate.Add(E(76, 4, irp: 10)).Operation is null && duplicate.UnmatchedCompletions == 2 &&
              duplicate.RemainingInitializations == 0, "all overlapping completions must be rejected");
        duplicate.Add(E(70, 5, irp: 10));
        Check(duplicate.Add(E(76, 6, irp: 10)).Operation is not null, "IRP reuse after drain");
        duplicate.Add(E(70, 8, irp: 11));
        Check(duplicate.Add(E(76, 7, irp: 11)).Operation is null && duplicate.RemainingInitializations == 0,
            "out-of-order completion cannot match");
        Check(duplicate.Add(E(76, 9, irp: 11)).Operation is null, "late event must invalidate pending start");
        duplicate.Add(E(76, 12, irp: 12));
        duplicate.Add(E(70, 11, irp: 12));
        Check(duplicate.Add(E(76, 13, irp: 12)).Operation is null, "late start must not match future end");

        var names = new FileIoCorrelation();
        t = 0;
        names.Add(E(0, ++t, obj: 0x10, name: "key-A"));
        names.Add(E(32, ++t, obj: 0x20, name: "key-B"));
        names.Add(E(36, ++t, obj: 0x30, name: "key-C"));
        Check(Name(names, ++t, key: 0x10) == "key-A" && Name(names, ++t, key: 0x20) == "key-B" &&
              Name(names, ++t, key: 0x30) == "key-C", "Name events must map their FileObject to FileKey");
        Check(Name(names, ++t, obj: 0x10) is null && Name(names, ++t, key: 0) is null,
            "key and object namespaces must be isolated");
        names.Add(E(35, ++t, obj: 0x10));
        Check(Name(names, ++t, key: 0x10) is null && Name(names, ++t, key: 0x20) == "key-B",
            "name delete must remove only its key");
        names.Add(E(32, ++t, obj: 0x10, name: "new"));
        Check(Name(names, ++t, key: 0x10) == "new", "key reuse after delete");
        names.Add(E(36, ++t, obj: 0x10, name: "conflict"));
        Check(Name(names, ++t, key: 0x10) is null, "conflicting key names must be unknown");
        names.Add(E(35, ++t, obj: 0x10));
        names.Add(E(0, ++t, obj: 0x10, name: "after-delete"));
        Check(Name(names, ++t, key: 0x10) == "after-delete", "delete clears key conflict");
        Check(names.Add(E(77, ++t, pattern: "*.txt")).Event.ResolvedFileName is null,
            "directory pattern is not a path");

        var objects = new FileIoCorrelation();
        t = 0;
        objects.Add(E(64, ++t, irp: 1, obj: 0x10, open: "path-A"));
        Check(Name(objects, ++t, obj: 0x10) is null, "open request registered too early");
        objects.Add(E(76, ++t, irp: 1, status: 0xC0000001));
        Check(Name(objects, ++t, obj: 0x10) is null, "failed open registered");
        objects.Add(E(64, ++t, irp: 2, obj: 0x11, open: "path-A"));
        objects.Add(E(76, ++t, irp: 2));
        Check(Name(objects, ++t, obj: 0x11) is null, "unknown status registered open");
        objects.Add(E(64, ++t, irp: 3, obj: 0x10, open: "path-A"));
        objects.Add(E(76, ++t, irp: 3, status: 0x40000000));
        Check(Name(objects, ++t, obj: 0x10) == "path-A", "successful informational open");
        Check(Name(objects, ++t, key: 0x10) is null, "object leaked into FileKey table");
        objects.Add(E(32, ++t, obj: 0x20, name: "path-B"));
        Check(Name(objects, ++t, obj: 0x10, key: 0x20) is null, "conflicting identities");
        objects.Add(E(66, ++t, irp: 4, obj: 0x10));
        objects.Add(E(76, ++t, irp: 4, status: 0xC0000001));
        Check(Name(objects, ++t, obj: 0x10) == "path-A", "failed close removed object");
        objects.Add(E(66, ++t, irp: 5, obj: 0x10));
        objects.Add(E(76, ++t, irp: 5));
        Check(Name(objects, ++t, obj: 0x10) == "path-A", "unknown close status removed object");
        objects.Add(E(66, ++t, irp: 6, obj: 0x10));
        objects.Add(E(76, ++t, irp: 6, status: 0));
        Check(Name(objects, ++t, obj: 0x10) is null && Name(objects, ++t, key: 0x20) == "path-B",
            "successful close must remove object only");
        objects.Add(E(64, ++t, irp: 7, obj: 0x10, open: "path-C"));
        objects.Add(E(76, ++t, irp: 7, status: 0));
        Check(Name(objects, ++t, obj: 0x10) == "path-C", "object reuse after close");
        objects.Add(E(66, ++t, irp: 8, obj: 0x10));
        objects.Add(E(64, ++t, irp: 9, obj: 0x10, open: "path-D"));
        objects.Add(E(76, ++t, irp: 9, status: 0));
        objects.Add(E(76, ++t, irp: 8, status: 0));
        Check(Name(objects, ++t, obj: 0x10) is null, "overlapping reuse and old close must remain ambiguous");

        var overlapping = new FileIoCorrelation();
        overlapping.Add(E(64, 1, irp: 1, obj: 7, open: "one"));
        overlapping.Add(E(64, 2, irp: 2, obj: 7, open: "two"));
        overlapping.Add(E(76, 3, irp: 1, status: 0));
        Check(Name(overlapping, 4, obj: 7) is null, "overlapping opens must not invent a name");
        overlapping.Add(E(76, 5, irp: 2, status: 0));
        Check(Name(overlapping, 6, obj: 7) is null, "overlapping open conflict must persist");
        Check(Name(new FileIoCorrelation(), 1, obj: 0x10, key: 0x20) is null,
            "separate traces must not share identity state");

        var counts = new FileIoCorrelation();
        counts.Add(E(70, 1, irp: 1));
        counts.Add(E(70, 2, irp: 1));
        counts.Add(E(70, 3, irp: 2));
        counts.Add(E(70, 4));
        Check(counts.UnmatchedInitializations == 3 && counts.RemainingInitializations == 1 &&
            counts.UnmatchedInitializations + counts.RemainingInitializations == 4, "trace-end starts double counted");
        counts.Add(E(76, 5, irp: 1));
        Check(counts.UnmatchedInitializations == 3 && counts.RemainingInitializations == 1 &&
            counts.UnmatchedCompletions == 1, "partially drained ambiguity changed start totals");
        counts.Add(E(70, 4, irp: 3));
        Check(counts.UnmatchedInitializations == 5 && counts.RemainingInitializations == 0 &&
            counts.UnmatchedCompletions == 1, "late start must count itself and invalidate only pending unambiguous starts");
        counts.Add(E(70, 6, irp: 4));
        counts.Add(E(76, 5, irp: 4));
        Check(counts.UnmatchedInitializations == 6 && counts.RemainingInitializations == 0 &&
            counts.UnmatchedCompletions == 2, "late end accounting");
        counts.Add(E(76, 7, irp: 4));
        Check(counts.UnmatchedInitializations == 6 && counts.UnmatchedCompletions == 3,
            "completion after reset must not recount start");

        var cleanup = new FileIoCorrelation();
        cleanup.Add(E(64, 1, irp: 1, obj: 7, open: "first"));
        cleanup.Add(E(64, 2, irp: 2, obj: 7, open: "second"));
        cleanup.Add(E(76, 3, irp: 1, status: 0xC0000001));
        cleanup.Add(E(76, 4, irp: 2, status: 0xC0000001));
        cleanup.Add(E(64, 5, irp: 3, obj: 7, open: "later"));
        cleanup.Add(E(76, 6, irp: 3, status: 0));
        Check(Name(cleanup, 7, obj: 7) == "later", "all failed overlapping creates must release reservation and conflict");
        var unknownCreate = new FileIoCorrelation();
        unknownCreate.Add(E(64, 1, irp: 1, obj: 7, open: "first"));
        unknownCreate.Add(E(64, 2, irp: 2, obj: 7, open: "second"));
        unknownCreate.Add(E(76, 3, irp: 1));
        unknownCreate.Add(E(76, 4, irp: 2, status: 0xC0000001));
        unknownCreate.Add(E(64, 5, irp: 3, obj: 7, open: "later"));
        unknownCreate.Add(E(76, 6, irp: 3, status: 0));
        Check(Name(unknownCreate, 7, obj: 7) is null, "unknown create status must retain conflict");
        var singleUnknown = new FileIoCorrelation();
        singleUnknown.Add(E(64, 1, irp: 1, obj: 7, open: "first"));
        singleUnknown.Add(E(76, 2, irp: 1));
        singleUnknown.Add(E(64, 3, irp: 2, obj: 7, open: "later"));
        singleUnknown.Add(E(76, 4, irp: 2, status: 0));
        Check(Name(singleUnknown, 5, obj: 7) is null, "single unknown create must not be assumed to have failed");
        var mixedCreate = new FileIoCorrelation();
        mixedCreate.Add(E(64, 1, irp: 1, obj: 7, open: "first"));
        mixedCreate.Add(E(64, 2, irp: 2, obj: 7, open: "second"));
        mixedCreate.Add(E(76, 3, irp: 1, status: 0xC0000001));
        mixedCreate.Add(E(76, 4, irp: 2, status: 0));
        Check(Name(mixedCreate, 5, obj: 7) is null, "mixed overlapping creates must remain conservative");
        mixedCreate.Add(E(66, 6, irp: 3, obj: 7));
        mixedCreate.Add(E(76, 7, irp: 3, status: 0));
        mixedCreate.Add(E(64, 8, irp: 4, obj: 7, open: "after-close"));
        mixedCreate.Add(E(76, 9, irp: 4, status: 0));
        Check(Name(mixedCreate, 10, obj: 7) == "after-close", "completed creates must release reservation for close");

        var rename = new FileIoCorrelation();
        rename.Add(E(32, 1, obj: 10, name: "old"));
        rename.Add(E(32, 2, obj: 11, name: "OLD"));
        rename.Add(E(32, 3, obj: 12, name: "unrelated"));
        rename.Add(E(64, 4, irp: 1, obj: 20, open: "old"));
        rename.Add(E(76, 5, irp: 1, status: 0));
        rename.Add(E(71, 6, irp: 2, obj: 20, key: 10));
        rename.Add(E(76, 7, irp: 2, status: 0xC0000001));
        Check(Name(rename, 8, obj: 20, key: 10) == "old", "failed rename must not invalidate");
        rename.Add(E(71, 9, irp: 3, obj: 20, key: 10));
        var renameEnd = rename.Add(E(76, 10, irp: 3, obj: 20, key: 10, status: 0));
        Check(renameEnd.Operation is not null && renameEnd.Event.ResolvedFileName is null &&
            Name(rename, 11, obj: 20) is null && Name(rename, 12, key: 10) is null &&
            Name(rename, 13, key: 11) is null && Name(rename, 14, key: 12) == "unrelated",
            "successful rename must invalidate object, key and aliases only");
        rename.Add(E(32, 15, obj: 10, name: "new"));
        Check(Name(rename, 16, key: 10) == "new", "fresh Name event restores key mapping");
        rename.Add(E(71, 17, irp: 4, key: 10));
        rename.Add(E(76, 18, irp: 4));
        Check(Name(rename, 19, key: 10) is null, "unknown rename status must invalidate");
        rename.Add(E(32, 20, obj: 10, name: "new"));
        rename.Add(E(71, 21, irp: 5));
        rename.Add(E(76, 22, irp: 5, status: 0));
        Check(Name(rename, 23, key: 10) is null && Name(rename, 24, key: 12) is null,
            "rename without identity must invalidate all cached names");
        var inflightRename = new FileIoCorrelation();
        inflightRename.Add(E(64, 1, irp: 1, obj: 20, open: "old"));
        inflightRename.Add(E(71, 2, irp: 2));
        inflightRename.Add(E(76, 3, irp: 2, status: 0));
        inflightRename.Add(E(76, 4, irp: 1, status: 0));
        Check(Name(inflightRename, 5, obj: 20) is null, "pending create must not restore a pre-rename path");
        var ambiguousRename = new FileIoCorrelation();
        ambiguousRename.Add(E(32, 1, obj: 10, name: "old"));
        ambiguousRename.Add(E(71, 2, irp: 1, key: 10));
        ambiguousRename.Add(E(70, 3, irp: 1));
        Check(Name(ambiguousRename, 4, key: 10) is null, "ambiguous rename invalidation");
    }

    private static void FileIoDiskCorrelation()
    {
        static FileIOEventInfo FileIo(ulong irp, ulong fileObject, string path) => new()
        {
            Timestamp = new DateTime(Ms(12)),
            EventId = 0,
            Version = 3,
            Opcode = 67,
            ProcessId = 100,
            ThreadId = 7,
            FileObject = fileObject,
            FileObjectValue = fileObject,
            Irp = irp,
            IrpValue = irp,
            FileKey = 0xABC,
            ByteOffset = 4096,
            Offset = 4096,
            ByteCount = 512,
            IoSize = 512,
            FileName = path,
            Fields = new Dictionary<string, string>(),
        };
        List<DiskRec> disk =
        [
            new(Ms(10), Ms(20), 7, 2, 512, DiskIoKind.Read, 0, 0x44, 0x99, 8192),
            new(Ms(10), Ms(20), 7, 2, 512, DiskIoKind.Write, 0, 0x44, 0xAA, 4096),
            new(Ms(10), Ms(20), 7, 2, 512, DiskIoKind.Read, 0, 0x55, 0x99, 4096),
            new(Ms(10), Ms(20), 7, 2, 1024, DiskIoKind.Write, 0, 0x44, 0xCC, 8192),
        ];
        FileIOEventInfo operationStart = FileIo(0x99, 0x44, @"\Device\HarddiskVolume2\capture.mp4");
        List<FileIOEventInfo> fileIo =
        [
            operationStart with { Timestamp = new DateTime(Ms(1)), Opcode = 32, FileObject = 0xABC,
                FileObjectValue = 0xABC, Irp = 0, IrpValue = null, FileKey = null },
            operationStart,
            operationStart with { Timestamp = new DateTime(Ms(21)), Opcode = 76, FileObject = 0,
                FileObjectValue = null, FileKey = null, FileName = "" },
        ];

        HealthReport report = new Analyzer(Trace(100, [], disk: disk, fileIo: fileIo))
            .Run("fileio-disk-correlation.etl");
        FileIoDiskCorrelationSummary result = report.FileIoDiskCorrelation;
        if (result.DiskIoOperations != 4 || result.DiskIoWithIrp != 4 ||
            result.FileIoEventsWithIrp != 2 || result.MatchedByIrp != 1 ||
            result.MatchedByFileObject != 2 || result.UnmatchedDiskIoWithIdentity != 1 ||
            result.Links.Count != 2)
            throw new Exception($"unexpected IRP correlation summary: {result}");
        FileIoDiskLinkRow link = result.Links.Single(row => row.MatchType == "IRP");
        if (link.FilePath != @"\Device\HarddiskVolume2\capture.mp4" || link.Disk != 2 ||
            link.DiskOperations != 1 || link.Bytes != 512)
            throw new Exception($"unexpected linked I/O: {link}");
        FileIoDiskLinkRow objectCandidate = result.Links.Single(row => row.MatchType == "FileObject");
        Equal(8, objectCandidate.FileIoTimeDeltaP95Ms, "FileObject candidate timestamp delta");
        if (objectCandidate.DiskOperations != 2 || objectCandidate.Bytes != 1536)
            throw new Exception("FileObject-only candidates must remain explicitly identified as such");

        List<FileIOEventInfo> ambiguousFileIo =
        [
            FileIo(0xBB, 0x66, @"\Device\HarddiskVolume2\first.bin"),
            FileIo(0xBB, 0x77, @"\Device\HarddiskVolume2\second.bin"),
        ];
        HealthReport ambiguous = new Analyzer(Trace(100, [],
            disk: [new(Ms(10), Ms(20), 7, 2, 512, DiskIoKind.Read, 0, 0, 0xBB, 4096)],
            fileIo: ambiguousFileIo)).Run("fileio-disk-ambiguous.etl");
        if (ambiguous.FileIoDiskCorrelation.MatchedByIrp != 0 ||
            ambiguous.FileIoDiskCorrelation.MatchedByFileObject != 0 ||
            ambiguous.FileIoDiskCorrelation.UnmatchedDiskIoWithIdentity != 1)
            throw new Exception("ambiguous IRP candidates must remain unmatched");

        FileIOEventInfo template = operationStart with { FileKey = null, FileName = "", Offset = 1,
            ByteOffset = 1, FileObject = 0x44, FileObjectValue = 0x44 };
        FileIOEventInfo At(int time, byte opcode, ulong irp) => template with
        {
            Timestamp = new DateTime(Ms(time)), Opcode = opcode, Irp = irp, IrpValue = irp,
        };
        FileIOEventInfo End(int time, ulong irp) => At(time, 76, irp) with
        {
            FileObject = 0, FileObjectValue = null, NtStatus = 0,
        };
        List<FileIOEventInfo> reused =
        [
            At(1, 64, 1) with { OpenPath = "old" }, End(2, 1),
            At(3, 67, 10), End(5, 10),
            At(6, 66, 2), End(7, 2),
            At(8, 64, 3) with { OpenPath = "new" }, End(9, 3),
            At(10, 67, 10), End(12, 10),
            At(13, 72, 4) with { FileObject = 0x55, FileObjectValue = 0x55,
                FileName = "*.txt", DirectoryPattern = "*.txt" }, End(14, 4),
        ];
        List<DiskRec> reusedDisk =
        [
            new(Ms(3), Ms(4), 7, 2, 512, DiskIoKind.Read, 0, 0x44, 10, 8192),
            new(Ms(10), Ms(11), 7, 2, 512, DiskIoKind.Read, 0, 0x44, 10, 8192),
            new(Ms(8), Ms(9), 7, 2, 512, DiskIoKind.Read, 0, 0x44, 99, 8192),
            new(Ms(10), Ms(11), 7, 2, 512, DiskIoKind.Read, 0, 0x44, 99, 8192),
            new(Ms(20), Ms(21), 7, 2, 512, DiskIoKind.Read, 0, 0, 10, 8192),
            new(Ms(13), Ms(14), 7, 2, 512, DiskIoKind.Read, 0, 0x55, 99, 8192),
        ];
        List<FileIoDiskMatch> reuseMatches = FileIoDiskCorrelator.Match(reusedDisk, reused);
        if (reuseMatches.Count != 3 ||
            !reuseMatches.Any(m => m.DiskIndex == 0 && m.MatchType == "IRP" && m.FileIo.ResolvedFileName == "old") ||
            !reuseMatches.Any(m => m.DiskIndex == 1 && m.MatchType == "IRP" && m.FileIo.ResolvedFileName == "new") ||
            !reuseMatches.Any(m => m.DiskIndex == 3 && m.MatchType == "FileObject" && m.FileIo.ResolvedFileName == "new"))
            throw new Exception("IRP/object reuse, timing, differing offsets, or directory pattern matched incorrectly");

        List<FileIOEventInfo> incomplete = [At(1, 67, 10)];
        if (FileIoDiskCorrelator.Match([new(Ms(1), Ms(2), 7, 2, 512, DiskIoKind.Read, 0, 0, 10, 8192)],
                incomplete).Count != 0)
            throw new Exception("IRP without an end must not match");
    }

    private static void DwmFrameCounterCadence()
    {
        static DeviceEventRec Frame(long timeMs, uint pid, string? frameId) => new(
            Ms(timeMs), DeviceSource.Dwm, 451, 0, 0, pid, "CurrentFrameId",
            frameId is null ? new Dictionary<string, string>() :
                new Dictionary<string, string> { ["FrameId"] = frameId });
        List<DeviceEventRec> events =
        [
            Frame(0, 100, "100"),
            Frame(10, 100, "101"),
            Frame(30, 100, "103"),
            Frame(40, 100, "104"),
            Frame(50, 200, null),
        ];

        HealthReport report = new Analyzer(Trace(100, [], deviceEvents: events,
            dwmMonitoringEnabled: true)).Run("dwm-frame-counter.etl");
        if (report.DwmFrames.FrameCounters.Count != 1)
            throw new Exception($"expected one counter sequence, got {report.DwmFrames.FrameCounters.Count}");
        DwmFrameCounterRow counter = report.DwmFrames.FrameCounters[0];
        if (counter.Pid != 100 || counter.Samples != 4 || counter.FirstFrameId != 100 ||
            counter.LastFrameId != 104 || counter.FrameIdAdvances != 4 || counter.FrameIdJumps != 1)
            throw new Exception($"unexpected frame counter summary: {counter}");
        Equal(10, counter.MedianIntervalMs, "median per-frame interval");
        Equal(10, counter.P95IntervalMs, "P95 per-frame interval");
        Equal(100, counter.EstimatedCadenceHz, "estimated compositor cadence");
    }

    private static void CaptureMetadataTimeline()
    {
        CaptureMeta metadata = new(
            [new(0, 10, @"\\.\DISPLAY1"), new(1, 20, @"\\.\DISPLAY2"), new(2, 30, @"\\.\DISPLAY3")],
            [new(0, 0), new(1, 61)],
            120,
            [
                new(@"\\.\DISPLAY1", "Monitor A", null, "HDMI", 100, 0, 0, 1920, 1080, 60, 32, 0, 0, true),
                new(@"\\.\DISPLAY2", "Monitor B", null, "DisplayPort (external)", 200, 1, 1, 2560, 1440, 144, 32, 1920, 0, false),
            ]);
        if (metadata.ForegroundPidAt(0.5) != 10 || metadata.ForegroundPidAt(1.5) != 20 ||
            metadata.ForegroundPidAt(-1) is not null || metadata.IsUserIdleAt(1.5) != true ||
            metadata.IsUserIdleAt(0.5) != false ||
            metadata.ForegroundDisplayDeviceAt(0.5) != @"\\.\DISPLAY1" ||
            metadata.DisplayHzAt(0.5) != 60 || metadata.DisplayHzAt(1.5) != 144 ||
            metadata.DisplayHzAt(2.5) is not null || metadata.DisplayHzAt(-1) is not null)
            throw new Exception("capture metadata should resolve foreground process, display, refresh rate, and idle state by timestamp");

        CaptureMeta legacy = JsonSerializer.Deserialize<CaptureMeta>(
            """{"foreground":[{"tSec":0,"pid":10}],"lastInput":[{"tSec":0,"idleSec":0}],"displayHz":120}""")
            ?? throw new Exception("legacy capture metadata should deserialize");
        if (legacy.DisplayHzAt(0.5) != 120)
            throw new Exception("legacy capture metadata should retain the single-display refresh fallback");
    }

    private static void NetworkCounterUtilization()
    {
        NetworkInterfaceSnapshot ethernet0 = new(
            "adapter-1", "Ethernet", "Test Ethernet", 7, "Ethernet", "Up", false,
            100_000_000, 0, 0);
        NetworkInterfaceSnapshot ethernet1 = ethernet0 with
        {
            ReceiveOctets = 12_500_000,
            TransmitOctets = 1_250_000,
        };
        NetworkInterfaceSnapshot loopback0 = new(
            "loopback", "Loopback Pseudo-Interface 1", "Loopback", 1, "Loopback", "Up", true,
            null, 100, 200);
        NetworkInterfaceSnapshot loopback1 = loopback0 with
        {
            ReceiveOctets = 5_000_100,
            TransmitOctets = 2_500_200,
        };

        List<NetworkInterfaceUsageRow> rows = NetworkUsageAnalyzer.Analyze(
        [
            new(0, [ethernet0, loopback0]),
            new(1, [ethernet1, loopback1]),
        ]);
        NetworkInterfaceUsageRow ethernet = rows.Single(row => row.Id == "adapter-1");
        NetworkInterfaceUsageRow loopback = rows.Single(row => row.IsLoopback);
        Equal(12_500_000, ethernet.ReceiveBytesPerSecond ?? -1, "Ethernet receive throughput");
        Equal(1_250_000, ethernet.TransmitBytesPerSecond ?? -1, "Ethernet transmit throughput");
        Equal(100, ethernet.AverageReceiveUtilizationPercent ?? -1, "RX link utilization");
        Equal(10, ethernet.AverageTransmitUtilizationPercent ?? -1, "TX link utilization");
        Equal(5_000_000, loopback.ReceiveBytesPerSecond ?? -1, "loopback receive throughput");
        if (loopback.AverageReceiveUtilizationPercent is not null ||
            loopback.AverageTransmitUtilizationPercent is not null)
            throw new Exception("loopback traffic must be reported separately without an external-link utilization ratio");
    }

    private static void NetworkCounterDiscontinuities()
    {
        NetworkInterfaceSnapshot initial = new(
            "adapter-reset", "Ethernet", "Test Ethernet", 8, "Ethernet", "Up", false,
            1_000_000_000, 1_000, 1_000);
        NetworkInterfaceSnapshot reset = initial with { ReceiveOctets = 100, TransmitOctets = 2_000 };
        NetworkInterfaceSnapshot changedIndex = reset with
        {
            InterfaceIndex = 9,
            ReceiveOctets = 200,
            TransmitOctets = 3_000,
        };
        NetworkInterfaceUsageRow row = NetworkUsageAnalyzer.Analyze(
        [
            new(0, [initial]),
            new(1, [reset]),
            new(2, [changedIndex]),
        ]).Single();
        if (row.ValidIntervals != 1 || row.SkippedIntervals != 2 ||
            row.ReceiveBytesPerSecond is not null || row.AverageReceiveUtilizationPercent is not null)
            throw new Exception($"counter reset/index change must not create receive utilization: {row}");
        Equal(1_000, row.TransmitBytesPerSecond ?? -1, "transmit remains measurable across RX reset interval");

        NetworkInterfaceSnapshot unknownSpeed = initial with
        {
            Id = "adapter-unknown-speed",
            LinkSpeedBitsPerSecond = null,
            ReceiveOctets = 0,
            TransmitOctets = 0,
        };
        NetworkInterfaceUsageRow unknown = NetworkUsageAnalyzer.Analyze(
        [
            new(0, [unknownSpeed]),
            new(1, [unknownSpeed with { ReceiveOctets = 100, TransmitOctets = 50 }]),
        ]).Single();
        Equal(100, unknown.ReceiveBytesPerSecond ?? -1, "unknown-speed receive throughput");
        if (unknown.AverageReceiveUtilizationPercent is not null ||
            unknown.AverageTransmitUtilizationPercent is not null)
            throw new Exception("unknown link speed must produce throughput but no fabricated utilization");
    }

    private static void NetworkTopologySnapshot()
    {
        NetworkTopologyResult result = NetworkTopologyReader.Read();
        if (result.Interfaces.Count == 0 ||
            !result.Interfaces.Any(networkInterface => networkInterface.IsLoopback) ||
            result.Interfaces.Any(networkInterface => string.IsNullOrWhiteSpace(networkInterface.Id) ||
                string.IsNullOrWhiteSpace(networkInterface.Name)))
            throw new Exception($"Windows network interface API returned incomplete data: {result.Error ?? "no details"}");
    }

    private static void NetworkInterfaceReport()
    {
        NetworkInterfaceSnapshot physical0 = new(
            "report-ethernet", "Ethernet", "Test Ethernet", 12, "Ethernet", "Up", false,
            1_000_000_000, 0, 0);
        NetworkInterfaceSnapshot physical1 = physical0 with
        {
            ReceiveOctets = 125_000_000,
            TransmitOctets = 50_000_000,
        };
        NetworkInterfaceSnapshot loopback0 = new(
            "report-loopback", "Loopback", "Loopback", 1, "Loopback", "Up", true,
            null, 0, 0);
        NetworkInterfaceSnapshot loopback1 = loopback0 with
        {
            ReceiveOctets = 300,
            TransmitOctets = 400,
        };
        CaptureMeta metadata = new([], [], null, NetworkInterfaces:
        [
            new(0, [physical0, loopback0]),
            new(1, [physical1, loopback1]),
        ]);

        HealthReport report = new Analyzer(Trace(1000, [], captureMetadata: metadata)).Run("network.etl");
        if (report.NetworkInterfaces.Count != 2 ||
            report.Use.Single(row => row.Resource == "網路").Status != Status.Unknown)
            throw new Exception("network adapter report should preserve the measured counters while keeping disabled ETW provider status unknown");
        RunRecord run = new()
        {
            Mode = "self-test",
            CommandLine = "--self-test",
            RunAt = new DateTime(T0),
            Machine = "test",
            OsVersion = "test",
            ToolVersion = "test",
            Report = report,
        };
        string markdown = MarkdownReport.Build(run);
        if (!markdown.Contains("網卡鏈路利用率與 Loopback", StringComparison.Ordinal) ||
            !markdown.Contains("Loopback (Loopback)", StringComparison.Ordinal) ||
            !markdown.Contains("100.0%", StringComparison.Ordinal))
            throw new Exception("Markdown should show adapter utilization and a separate loopback row");
    }

    private static void NetworkMetadataSampler()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"systemhealth-network-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string tracePath = Path.Combine(directory, "trace.etl");
        string metadataPath = Path.Combine(directory, "capture-meta.json");
        try
        {
            using (CaptureMetadataSampler sampler = new(tracePath))
            {
                sampler.Start();
                Thread.Sleep(1200);
                sampler.Stop();
            }

            CaptureMeta metadata = JsonSerializer.Deserialize<CaptureMeta>(File.ReadAllText(metadataPath))
                ?? throw new Exception("live capture metadata should deserialize");
            if (metadata.NetworkInterfaces is not { Count: >= 2 } samples ||
                !samples.Any(sample => sample.Interfaces.Any(networkInterface => networkInterface.IsLoopback)))
                throw new Exception("live metadata should contain multiple counter samples and a distinct loopback interface");
            if (!NetworkUsageAnalyzer.Analyze(samples).Any(row => row.ValidIntervals > 0))
                throw new Exception($"live adapter counters did not produce any usable interval: {metadata.NetworkTopologyError ?? "no API error reported"}");
        }
        finally
        {
            if (File.Exists(metadataPath)) File.Delete(metadataPath);
            Directory.Delete(directory);
        }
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
        if (TcpIpAddress.IsLoopbackIPv4(0x0100007F) != true || TcpIpAddress.IsLoopbackIPv4(0x0101A8C0) != false ||
            TcpIpAddress.IsLoopbackIPv4(0) is not null)
            throw new Exception("IPv4 loopback detection (network byte order) is wrong");
        byte[] v6Loopback = new byte[16]; v6Loopback[15] = 1;
        byte[] v4Mapped = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xFF, 0xFF, 127, 0, 0, 1];
        byte[] v6Public = [0x20, 0x01, 0x0d, 0xb8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1];
        if (TcpIpAddress.IsLoopbackIPv6(v6Loopback) != true || TcpIpAddress.IsLoopbackIPv6(v4Mapped) != true ||
            TcpIpAddress.IsLoopbackIPv6(v6Public) != false || TcpIpAddress.IsLoopbackIPv6(new byte[16]) is not null)
            throw new Exception("IPv6 loopback detection is wrong");

        // 只有 loopback 送出事件時沒有外部分母:重傳不可算進 healthy,也不可給 High 信心。
        TraceData trace = new()
        {
            Metadata = new EtlReadResult(),
            Start = T0, End = Ms(3000), Cores = 2,
            Processes = [Pr(10, "app.exe")],
            Net = [.. Enumerable.Range(0, 600).Select(i => new NetRec(Ms(i * 5), 10, 1400, true, Loopback: true))],
            NetControl = [.. Enumerable.Range(0, 30).Select(i => new NetCtlRec(Ms(i * 100), TcpIpControlKind.Retransmit, 10, 443, 0, Loopback: false))],
        };
        HealthReport report = new Analyzer(trace).Run("tcp-no-denominator.etl");
        Finding net = report.Findings.SingleOrDefault(f => f.Id == "net-retransmit")
            ?? throw new Exception("retransmits without a send denominator must not be treated as healthy");
        if (net.Confidence != Confidence.Low || report.Healthy.Any(h => h.Name == "網路連線"))
            throw new Exception($"no-denominator TCP retransmits: confidence={net.Confidence}");

        TraceData loopbackOnly = new()
        {
            Metadata = new EtlReadResult(),
            Start = T0, End = Ms(3000), Cores = 2,
            Processes = [Pr(10, "app.exe")],
            Net = [.. trace.Net.Select(n => n with { Loopback = false })],
            NetControl = [.. trace.NetControl.Select(n => n with { Loopback = true })],
        };
        HealthReport loopbackReport = new Analyzer(loopbackOnly).Run("tcp-loopback.etl");
        if (loopbackReport.Findings.Any(f => f.Id == "net-retransmit"))
            throw new Exception("loopback retransmits must not count as external network errors");
    }

    private static void ErrorDenominatorsAndSources()
    {
        static DeviceEventRec Ev(double ms, DeviceSource source, ushort id, byte level = 4, params (string Key, string Value)[] fields) =>
            new(Ms(ms), source, id, level, 0, 10, "", fields.ToDictionary(f => f.Key, f => f.Value));
        const string external = "02000050A5E166940000000000000000", loopback = "020000507F0000010000000000000000";

        // WMI:11→13 以 OperationId 配對;op 3 失敗並同時產生 5858,不可算兩次;op 4 沒有結束事件。
        List<DeviceEventRec> wmi =
        [
            Ev(0, DeviceSource.Wmi, 11, 4, ("OperationId", "1")), Ev(10, DeviceSource.Wmi, 13, 4, ("OperationId", "1"), ("ResultCode", "0x0")),
            Ev(20, DeviceSource.Wmi, 11, 4, ("OperationId", "2")), Ev(220, DeviceSource.Wmi, 13, 4, ("OperationId", "2"), ("ResultCode", "0x0")),
            Ev(300, DeviceSource.Wmi, 11, 4, ("OperationId", "3")), Ev(330, DeviceSource.Wmi, 13, 4, ("OperationId", "3"), ("ResultCode", "0x80041010")),
            Ev(331, DeviceSource.Wmi, 5858, 2, ("ResultCode", "0x80041010")),
            Ev(400, DeviceSource.Wmi, 11, 4, ("OperationId", "4")),
        ];
        Analyzer.WmiErrorStats w = Analyzer.ComputeWmiStats(wmi, typedStartCount: 4);
        if (w.Operations != 4 || w.Completed != 3 || w.Failures != 1 || w.DurationsMs.Length != 3)
            throw new Exception($"WMI stats: ops={w.Operations} completed={w.Completed} failures={w.Failures} pairs={w.DurationsMs.Length}");
        Equal(200, w.DurationsMs[^1], "WMI longest paired duration");

        // TCP:Tcb A 成功(握手 50 ms)後被重用為失敗連線;B 用戶端取消;C 是 loopback;D 只有 1186(擷取前開始),不算嘗試。
        List<DeviceEventRec> tcp =
        [
            Ev(0, DeviceSource.Tcpip, 1002, 4, ("Tcb", "A"), ("RemoteAddress", external)),
            Ev(50, DeviceSource.Tcpip, 1033, 4, ("Tcb", "A"), ("RemoteAddress", external), ("Status", "0x0")),
            Ev(100, DeviceSource.Tcpip, 1002, 4, ("Tcb", "A"), ("RemoteAddress", external)),
            Ev(200, DeviceSource.Tcpip, 1186, 4, ("Tcb", "A"), ("RemoteAddress", external)),
            Ev(300, DeviceSource.Tcpip, 1034, 2, ("Tcb", "A"), ("RemoteAddress", external), ("Status", "0xC000023C")),
            Ev(10, DeviceSource.Tcpip, 1002, 4, ("Tcb", "B"), ("RemoteAddress", external)),
            Ev(400, DeviceSource.Tcpip, 1034, 2, ("Tcb", "B"), ("RemoteAddress", external), ("Status", "0xC0000120")),
            Ev(20, DeviceSource.Tcpip, 1002, 4, ("Tcb", "C"), ("RemoteAddress", loopback)),
            Ev(25, DeviceSource.Tcpip, 1034, 2, ("Tcb", "C"), ("RemoteAddress", loopback), ("Status", "0xC000023C")),
            Ev(30, DeviceSource.Tcpip, 1186, 4, ("Tcb", "D"), ("RemoteAddress", external)),
        ];
        Analyzer.TcpConnectStats t = Analyzer.ComputeTcpConnectStats(tcp) ?? throw new Exception("TCP stats missing");
        if (t.Attempts != 3 || t.Succeeded != 1 || t.Failed != 1 || t.Cancelled != 1 || t.SynRetransmits != 2 || t.HandshakeMs.Length != 1)
            throw new Exception($"TCP stats: attempts={t.Attempts} ok={t.Succeeded} failed={t.Failed} cancelled={t.Cancelled} syn={t.SynRetransmits} handshakes={t.HandshakeMs.Length}");
        Equal(50, t.HandshakeMs[0], "TCP handshake duration");

        List<DiskRec> disk = [.. Enumerable.Range(0, 100).Select(i => new DiskRec(Ms(i * 10), Ms(i * 10 + 1), 100, 0, 4096, DiskIoKind.Read, 0))];
        List<DeviceEventRec> errors =
        [
            .. wmi, .. tcp,
            Ev(100, DeviceSource.Whea, 19, 3), Ev(200, DeviceSource.Whea, 47, 2),
            Ev(300, DeviceSource.StorPort, 500, 3), Ev(310, DeviceSource.StorPort, 1438, 3), Ev(320, DeviceSource.StorPort, 501, 2),
            Ev(400, DeviceSource.ResourceExhaustion, 1003, 3),
            Ev(10, DeviceSource.Wlan, 8000), Ev(20, DeviceSource.Wlan, 8000), Ev(30, DeviceSource.Wlan, 8001), Ev(40, DeviceSource.Wlan, 8002),
        ];
        TraceData measured = new()
        {
            Metadata = new EtlReadResult(),
            Start = T0, End = Ms(1000), Cores = 2,
            Processes = [Pr(10, "app.exe")], Disk = disk, DeviceEvents = errors,
            MonitoringSelectionKnown = true, DiskMonitoringEnabled = true, WlanMonitoringEnabled = true, WmiMonitoringEnabled = true,
            WheaMonitoringEnabled = true, StorPortMonitoringEnabled = true, ResourceExhaustionMonitoringEnabled = true,
            TcpipConnectMonitoringEnabled = true,
            CaptureMetadata = new([], [], null, Commit: [new(0, 9000, 10000, 9500)]),
        };
        HealthReport report = new Analyzer(measured).Run("errors.etl");
        UseRow cpu = report.Use.Single(r => r.Resource == "CPU");
        UseRow memory = report.Use.Single(r => r.Resource == "記憶體");
        UseRow diskRow = report.Use.Single(r => r.Resource == "磁碟");
        UseRow wifi = report.Use.Single(r => r.Resource.StartsWith("Wi-Fi", StringComparison.Ordinal));
        RedRow wmiRow = report.Red.Single(r => r.Path == "WMI 查詢");
        RedRow tcpRow = report.Red.Single(r => r.Path == "TCP 連線建立");
        if (!cpu.Errors.Contains("已修正 1、致命 0") || cpu.Status != Status.Warn)
            throw new Exception($"CPU WHEA errors: {cpu.Errors} [{cpu.Status}]");
        if (!memory.Errors.Contains("已修正 0、致命 1") || !memory.Errors.Contains("低虛擬記憶體通知 1 次") ||
            !memory.Errors.Contains("90.0% of limit") || memory.Status != Status.Bad)
            throw new Exception($"memory errors: {memory.Errors} [{memory.Status}]");
        if (!diskRow.Errors.Contains("StorPort 錯誤 2/100 個 I/O(2.0%)") || !diskRow.Errors.Contains("逾時 1、重設 1;慢 I/O 警告 1") ||
            diskRow.Status != Status.Bad)
            throw new Exception($"disk errors: {diskRow.Errors} [{diskRow.Status}]");
        if (!wifi.Errors.Contains("連線失敗 1/2 次嘗試(50.0%)"))
            throw new Exception($"Wi-Fi denominator: {wifi.Errors}");
        if (!wmiRow.Errors.StartsWith("1/4 失敗(25.0%)", StringComparison.Ordinal) || !wmiRow.Duration.Contains("3 筆配對"))
            throw new Exception($"WMI RED: {wmiRow.Errors} / {wmiRow.Duration}");
        if (!tcpRow.Errors.Contains("失敗 1/3 次連線嘗試(33.3%)") || !tcpRow.Errors.Contains("用戶端取消 1") ||
            !tcpRow.Duration.Contains("握手 P50 50.0 ms"))
            throw new Exception($"TCP RED: {tcpRow.Errors} / {tcpRow.Duration}");

        // 未啟用來源:明示未量測,不顯示 0。
        TraceData unmeasured = new()
        {
            Metadata = new EtlReadResult(),
            Start = T0, End = Ms(1000), Cores = 2,
            Processes = [Pr(10, "app.exe")], Disk = disk, MonitoringSelectionKnown = true, DiskMonitoringEnabled = true,
        };
        HealthReport none = new Analyzer(unmeasured).Run("errors-unmeasured.etl");
        string noneCpu = none.Use.Single(r => r.Resource == "CPU").Errors;
        string noneMemory = none.Use.Single(r => r.Resource == "記憶體").Errors;
        string noneDisk = none.Use.Single(r => r.Resource == "磁碟").Errors;
        if (noneCpu != "?(WHEA 未量測)" || !noneMemory.Contains("低虛擬記憶體未量測") || !noneMemory.Contains("commit/limit 未量測") ||
            noneDisk != "?(StorPort 未量測)" || none.Red.Any(r => r.Path is "WMI 查詢" or "TCP 連線建立"))
            throw new Exception($"unmeasured error sources: cpu={noneCpu} memory={noneMemory} disk={noneDisk}");
        if (!none.Gaps.Any(g => g.Area == "TCP 握手時間") || report.Gaps.Any(g => g.Area is "TCP 握手時間" or "WHEA 硬體錯誤" or "儲存 I/O 錯誤"))
            throw new Exception("error-source gaps should appear only when the provider was not captured");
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

        // 同一 bin:同裝置重疊 I/O 取 union(不可加總超過 1);不同裝置取 max,不相加。
        var sameBin = new[]
        {
            (Disk: 0u, Start: T0, End: T0 + bin / 2),
            (Disk: 0u, Start: T0 + bin / 4, End: T0 + bin * 3 / 4),
            (Disk: 1u, Start: T0, End: T0 + bin / 2),
        };
        double[] sameBinWorst = Analyzer.WorstDeviceBusy(sameBin, T0, bin, 1);
        Equal(0.75, sameBinWorst[0], "same-bin overlapping I/O on one device uses the busy-time union; devices use max");

        // 裝置 0:10 筆快速 I/O;裝置 1:2 筆慢 I/O。RED 列標裝置 #1 時,IOPS 只能算裝置 #1。
        List<DiskRec> mixed = [.. Enumerable.Range(0, 10).Select(i => new DiskRec(Ms(i * 10), Ms(i * 10 + 1), 100, 0, 4096, DiskIoKind.Read, 0)),
            new DiskRec(Ms(100), Ms(400), 100, 1, 4096, DiskIoKind.Read, 0),
            new DiskRec(Ms(500), Ms(800), 100, 1, 4096, DiskIoKind.Read, 0)];
        HealthReport report = new Analyzer(Trace(1000, [], disk: mixed)).Run("disk-per-device.etl");
        RedRow red = report.Red.Single(r => r.Path.StartsWith("磁碟 I/O", StringComparison.Ordinal));
        if (!red.Path.Contains("#1", StringComparison.Ordinal) || !red.Rate.StartsWith("2.0 IOPS", StringComparison.Ordinal) ||
            !red.Rate.Contains("全裝置 12.0", StringComparison.Ordinal))
            throw new Exception($"RED disk row must use the labelled device's IOPS: {red.Path} {red.Rate}");
        UseRow use = report.Use.Single(r => r.Resource == "磁碟");
        if (!use.Utilization.StartsWith("逐 bin 最忙裝置", StringComparison.Ordinal))
            throw new Exception($"USE disk busy must not be labelled with the latency-worst device: {use.Utilization}");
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

        List<SwitchRec> switches =
        [
            new(Ms(0), 0, 0, 100, 0, 0, 8, 0),
            new(Ms(0), 1, 0, 200, 0, 0, 8, 0),
            new(Ms(5000), 1, 200, 0, 5, 6, 0, 8),
        ];
        HealthReport report = new Analyzer(Trace(10000, switches,
            [new(Ms(0), 0, 300, 400, 10, false)],
            processes: [Pr(10, "core0.exe"), Pr(20, "core1.exe"), Pr(30, "queued.exe")],
            threads: [Th(100, 10), Th(200, 20), Th(300, 30), Th(400, 40)]))
            .Run("mixed-core-saturation.etl");
        Finding finding = report.Findings.Single(f => f.Id == "cpu-saturation");
        if (!finding.Title.Contains("全核", StringComparison.Ordinal) ||
            !finding.Title.Contains("單核瓶頸另有", StringComparison.Ordinal) ||
            !finding.Summary.Contains("全核飽和", StringComparison.Ordinal) ||
            !finding.Summary.Contains("單核飽和", StringComparison.Ordinal) ||
            finding.Windows.Count(w => w.Note.StartsWith("單核;", StringComparison.Ordinal)) == 0 ||
            finding.Windows.Count(w => w.Note.StartsWith("全核;", StringComparison.Ordinal)) == 0)
            throw new Exception("mixed all-core and single-core saturation must retain both durations, windows, and titles");
    }

    private static void CpuPressureWithoutSaturation()
    {
        List<SwitchRec> switches = [];
        for (int i = 0; i < 9; i++)
        {
            switches.Add(new(Ms(i * 100), 0, 0, 300, 0, 0, 8, 0));
            switches.Add(new(Ms(i * 100 + 50), 0, 300, 0, 5, 6, 0, 8));
        }
        switches.Add(new(Ms(900), 0, 0, 100, 0, 0, 8, 0));
        switches.Add(new(Ms(950), 0, 100, 0, 5, 6, 0, 8));
        var trace = Trace(1000, switches,
            [new(Ms(0), 1, 100, 200, 20, false)],
            threads: [Th(100, 10), Th(300, 30)]);
        Analyzer analyzer = new(trace);
        HealthReport report = analyzer.Run("cpu-pressure-only.etl");
        Finding pressure = report.Findings.SingleOrDefault(f => f.Id == "cpu-pressure") ??
            throw new Exception($"no pressure finding; some={analyzer.Model.CpuSome.Average():F2}, findings={string.Join(", ", report.Findings.Select(f => f.Id + ":" + f.Title))}");
        if (!pressure.Title.StartsWith("CPU 壓力:", StringComparison.Ordinal) ||
            pressure.Title.StartsWith("CPU 飽和:", StringComparison.Ordinal))
            throw new Exception($"some-only queue should not be labelled saturation: {pressure.Title}");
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

    private static void WakeHealthSampleGate()
    {
        if (Analyzer.HasMeasuredHealthyWakeLatency(99, 0, 0) ||
            Analyzer.HasMeasuredHealthyWakeLatency(0, double.NaN, 0) ||
            !Analyzer.HasMeasuredHealthyWakeLatency(100, 4.9, 0) ||
            Analyzer.HasMeasuredHealthyWakeLatency(100, 4.9, 20))
            throw new Exception("wake latency must have at least 100 samples and no idle-delay evidence to be healthy");
    }

    private static void SloFindingClassificationAndJson()
    {
        SloScoreResult score = SloScorer.Score(
            SloMeasurements(frameRate: 113 / 310.0, frameMax: 552, uiRate: 1, uiMax: 282), false);
        Finding frame = TestFinding("frame", Severity.Low, 1, SloDimension.Frame);
        Finding ui = TestFinding("ui", Severity.High, 100, SloDimension.Ui);
        Finding evidence = TestFinding("resource-evidence", Severity.Critical, 100_000);
        Finding unviolated = TestFinding("unviolated", Severity.Medium, 10, SloDimension.Wake);
        List<Finding> findings = [evidence, ui, unviolated, frame];

        Analyzer.ClassifyAndSortFindings(findings, score);
        if (!frame.IsSymptom || frame.Severity != Severity.Critical || frame.SloDeduction is not > 0 ||
            !ui.IsSymptom || ui.Severity != Severity.Low || findings[0] != frame || findings[1] != ui ||
            evidence.IsSymptom || unviolated.IsSymptom || findings.IndexOf(evidence) < findings.IndexOf(ui))
            throw new Exception("SLO violations should determine symptom classification, severity, and ranking over evidence");

        // 不同規則的 Score 單位不同:大數值的低信心 finding 不可排在同嚴重度的高信心 finding 前面。
        Finding hugeLowConfidence = TestFinding("b-ms-rule", Severity.Medium, 100_000);
        hugeLowConfidence.Confidence = Confidence.Low;
        Finding smallHighConfidence = TestFinding("a-ratio-rule", Severity.Medium, 1);
        Finding sameRuleLarger = TestFinding("a-ratio-rule", Severity.Medium, 5);
        List<Finding> evidenceOnly = [hugeLowConfidence, smallHighConfidence, sameRuleLarger];
        Analyzer.ClassifyAndSortFindings(evidenceOnly, score);
        if (!evidenceOnly.SequenceEqual([sameRuleLarger, smallHighConfidence, hugeLowConfidence]) ||
            smallHighConfidence.Score != 1)
            throw new Exception("cross-rule ordering must not compare mixed Score units, and Score must not be mutated by severity");

        SloRow row = score.Dimensions[0].Row;
        HealthReport report = new()
        {
            TracePath = "schema.etl", TraceStart = DateTime.UnixEpoch, DurationSeconds = 1, Cores = 1,
            MemoryGb = 1, ProcessCount = 0, EventsLost = 0, BuffersLost = 0, HealthScore = score.Score,
            ScoreNote = "", ScoreCoverage = score.Coverage, CaptureScope = "", BinSeconds = 1,
            Slo = [row], Findings = findings,
        };
        using System.Text.Json.JsonDocument json = System.Text.Json.JsonDocument.Parse(
            System.Text.Json.JsonSerializer.Serialize(report));
        if (!json.RootElement.TryGetProperty("slo", out System.Text.Json.JsonElement slo) ||
            !slo[0].TryGetProperty("dimension", out _) ||
            !slo[0].TryGetProperty("state", out _) ||
            !slo[0].TryGetProperty("sli", out _))
            throw new Exception("report JSON must serialize the SLO block and row fields with the lowercase schema");
        if (!json.RootElement.TryGetProperty("scoreCoverage", out System.Text.Json.JsonElement coverage) ||
            coverage.GetProperty("scoredDimensions").GetInt32() != 4 ||
            coverage.GetProperty("totalDimensions").GetInt32() != 4 ||
            coverage.GetProperty("percent").GetDouble() != 100)
            throw new Exception("report JSON must expose normalized SLO score coverage");
        RunRecord run = new()
        {
            Mode = "analyze", CommandLine = "", RunAt = DateTime.UnixEpoch, Machine = "",
            OsVersion = "", ToolVersion = "", Report = report,
        };
        if (!HtmlReport.Build(report).Contains("<h3>症狀（SLO 違反）", StringComparison.Ordinal) ||
            !HtmlReport.Build(report).Contains("<h3>證據層（資源與原因）", StringComparison.Ordinal) ||
            !MarkdownReport.Build(run).Contains("### 症狀（SLO 違反）", StringComparison.Ordinal) ||
            !MarkdownReport.Build(run).Contains("### 證據層（資源與原因）", StringComparison.Ordinal))
            throw new Exception("HTML and Markdown findings must be split into symptom and evidence sections");

        static Finding TestFinding(string id, Severity severity, double score, params SloDimension[] dimensions)
        {
            Finding finding = new()
            {
                Id = id, Severity = severity, Score = score, Title = id, Symptom = id, Resource = id,
                Mechanism = id, Confidence = Confidence.High, Summary = id, Method = id,
            };
            finding.SloDimensions.AddRange(dimensions);
            return finding;
        }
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

        // 900 ms 的 50% 樣本與 100 ms 的 100% 樣本:時間加權為 55%,算術平均才會是 75%。
        List<FreqRec> weighted = [new(Ms(900), 0, 50, 900_000), new(Ms(1000), 0, 100, 100_000)];
        HealthReport weightedReport = new Analyzer(Trace(2000, [], frequencies: weighted, powerMonitoringEnabled: true))
            .Run("power-weighted.etl");
        Equal(55, weightedReport.PowerSegments.Single().AverageDeliveredFrequencyPercent ?? double.NaN,
            "time-weighted delivered frequency", 0.5);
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
            new(Ms(5), DeviceSource.ProcessorPower, 14, 4, 0, 0, "ParkCore",
                new Dictionary<string, string> { ["Group"] = "0", ["Number"] = "0" }),
            new(Ms(25), DeviceSource.ProcessorPower, 15, 4, 0, 0, "UnparkCore",
                new Dictionary<string, string> { ["Group"] = "0", ["Number"] = "0" }),
            new(Ms(27), DeviceSource.ProcessorPower, 14, 4, 0, 0, "ParkCore",
                new Dictionary<string, string> { ["Group"] = "0", ["Number"] = "0", ["SoftParked"] = "true" }),
            new(Ms(27), DeviceSource.ProcessorPower, 138, 4, 0, 0, "SoftParkStateChange",
                new Dictionary<string, string> { ["Group"] = "0", ["Number"] = "0", ["SoftParked"] = "true" }),
            new(Ms(28), DeviceSource.ProcessorPower, 15, 4, 0, 0, "UnparkCore",
                new Dictionary<string, string> { ["Group"] = "0", ["Number"] = "0" }),
            new(Ms(28), DeviceSource.ProcessorPower, 138, 4, 0, 0, "SoftParkStateChange",
                new Dictionary<string, string> { ["Group"] = "0", ["Number"] = "0", ["SoftParked"] = "false" }),
        ];
        byte[] payload = [];
        for (byte version = 0; version <= 2; version++)
        {
            int tailSize = version == 0 ? 3 : version == 1 ? 11 : 15;
            payload = new byte[24 + 416 + tailSize];
            BinaryPrimitives.WriteUInt32LittleEndian(payload, 1);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8), 3);
            BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(16), 1234);
            BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(24), 4567);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(440), 2);
            payload[442] = 7;
            if (version >= 1) BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(443), 4567);
            if (version == 2) BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(451), 0);
            if (!ProcessorIdleAccountingEventInfo.TryParse(new DateTime(Ms(0)), version, payload, out var parsed) ||
                parsed.Group != 2 || parsed.Number != 7 || parsed.ResetCount != 3 || parsed.StartTime != 1234 ||
                parsed.Version != version || parsed.StateTimes is not [4567])
                throw new Exception($"event 19 v{version} idle accounting payload was not decoded");
        }
        if (ProcessorIdleAccountingEventInfo.TryParse(new DateTime(Ms(0)), 2, payload.AsSpan(0, payload.Length - 1), out _) ||
            ProcessorIdleAccountingEventInfo.TryParse(new DateTime(Ms(0)), 3, payload, out _))
            throw new Exception("truncated or unsupported event 19 payload was accepted");

        byte[] withSelection = new byte[payload.Length + 80];
        payload.CopyTo(withSelection, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(withSelection.AsSpan(451), 1);
        if (!ProcessorIdleAccountingEventInfo.TryParse(new DateTime(Ms(0)), 2, withSelection, out var selected) ||
            selected.StateTimes is not [4567])
            throw new Exception("event 19 v2 selection accounting was not decoded");
        BinaryPrimitives.WriteUInt32LittleEndian(withSelection.AsSpan(451), 1025);
        if (ProcessorIdleAccountingEventInfo.TryParse(new DateTime(Ms(0)), 2, withSelection, out _))
            throw new Exception("event 19 invalid selection count was accepted");
        BinaryPrimitives.WriteUInt32LittleEndian(payload, 0);
        if (ProcessorIdleAccountingEventInfo.TryParse(new DateTime(Ms(0)), 2, payload, out _))
            throw new Exception("event 19 zero state count was accepted");

        ProcessorIdleSnapshot[] snapshots =
        [
            new(Ms(0), 2, 0, 0, 1, 1234, [100_000, 200_000]),
            new(Ms(40), 2, 0, 0, 1, 1234, [210_000, 350_000]),
        ];
        TraceData trace = Trace(40, switches);
        trace = new TraceData
        {
            Metadata = trace.Metadata, Start = trace.Start, End = trace.End, Cores = trace.Cores,
            Switches = trace.Switches, Readies = trace.Readies, Processes = trace.Processes, Threads = trace.Threads,
            ProcessorIdleParkingMonitoringEnabled = true, DeviceEvents = events, ProcessorIdleSnapshots = [.. snapshots],
        };
        HealthReport report = new Analyzer(trace).Run("processor-idle-parking.etl");
        if (report.CStateExits.Count != 2 || report.CStateExits.Sum(r => r.ExitCount) != 2 ||
            report.CStateExits.Single(r => r.PreviousCState == 2).PercentOfObservedExits != 50)
            throw new Exception("idle-exit PreviousCState values were not summarized as a distribution");
        if (report.CoreParkEvents != 2 || report.CoreUnparkEvents != 2 || !report.ProcessorIdleParkingMonitoringEnabled)
            throw new Exception("ParkCore/UnparkCore events or capture state were not retained");
        if (report.CStateResidency.Count != 2 || report.CStateResidencyCoreCount != 1 ||
            Math.Abs(report.CStateResidency.Sum(r => r.ResidencyMs) - 26) > 0.01)
            throw new Exception("start/stop accounting snapshots did not produce bounded idle-state residency deltas");
        if (report.CoreParkingIntervals.Count != 2 ||
            report.CoreParkingIntervals.Single(r => r.Mode == "hard").DurationMs != 20 ||
            report.CoreParkingIntervals.Single(r => r.Mode == "soft").DurationMs != 1)
            throw new Exception("hard and soft per-core parked intervals were not reconstructed separately");
        if (!report.Gaps.Any(g => g.Area.Contains("C-state 名稱", StringComparison.Ordinal)))
            throw new Exception("raw idle-state residency must not be presented as a named C-state");
    }

    private static void IdleWakeParkingCorrelation()
    {
        List<SwitchRec> switches = [new(T0, 0, 0, 0, 5, 6, 8, 8)];
        List<ReadyRec> readies = [];
        for (uint i = 0; i < 20; i++)
        {
            long startMs = 10 + i * 10;
            uint tid = 200 + i;
            readies.Add(new(Ms(startMs + 1), 0, tid, uint.MaxValue, uint.MaxValue, false));
            switches.Add(new(Ms(startMs + 4), 0, 0, tid, 0, 0, 8, 0, PreviousCState: 2));
            switches.Add(new(Ms(startMs + 5), 0, tid, 0, 5, 6, 8, 8));
        }

        static Dictionary<string, string> CoreFields(bool? softParked = null)
        {
            Dictionary<string, string> fields = new() { ["Group"] = "0", ["Number"] = "0" };
            if (softParked.HasValue) fields["SoftParked"] = softParked.Value ? "true" : "false";
            return fields;
        }

        List<DeviceEventRec> events =
        [
            new(Ms(10), DeviceSource.ProcessorPower, 14, 4, 0, 0, "ParkCore", CoreFields()),
            new(Ms(13), DeviceSource.ProcessorPower, 15, 4, 0, 0, "UnparkCore", CoreFields()),
            new(Ms(20), DeviceSource.ProcessorPower, 138, 4, 0, 0, "SoftParkStateChange", CoreFields(true)),
            new(Ms(23), DeviceSource.ProcessorPower, 138, 4, 0, 0, "SoftParkStateChange", CoreFields(false)),
        ];
        TraceData basis = Trace(220, switches, readies: readies);
        TraceData trace = new()
        {
            Metadata = basis.Metadata, Start = basis.Start, End = basis.End, Cores = basis.Cores,
            Switches = basis.Switches, Readies = basis.Readies, Processes = basis.Processes, Threads = basis.Threads,
            ProcessorIdleParkingMonitoringEnabled = true, DeviceEvents = events,
        };
        HealthReport report = new Analyzer(trace).Run("idle-wake-parking.etl");
        Finding finding = report.Findings.Single(f => f.Id == "idle-wake-latency");
        if (!finding.Evidence.Any(e => e.Contains("PreviousCState raw", StringComparison.Ordinal)) ||
            !finding.Evidence.Any(e => e.Contains("1 hard", StringComparison.Ordinal) && e.Contains("1 soft", StringComparison.Ordinal)))
            throw new Exception("idle-wake evidence did not match PreviousCState and per-core parked intervals");
    }

    private static void OffCpuWaitingStackClassification()
    {
        string?[] modules = ["afd.sys", "dxgkrnl.sys", "win32kfull.sys", "ntfs.sys", "ntoskrnl.exe", null, "afd.sys|ntfs.sys"];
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
                List<ulong> addresses = [];
                string[] frameModules = module.Split('|');
                for (int f = 0; f < frameModules.Length; f++)
                {
                    ulong address = baseAddress + (ulong)i * 0x1000 + (ulong)f * 0x200 + 0x10;
                    images.Add(new(T0, 0, address - 0x10, 0x100, $@"C:\Windows\System32\drivers\{frameModules[f]}", false));
                    addresses.Add(address);
                }
                stacks.Add(new(Ms(wakeTime + 1), 0, 10, 100, [.. addresses]));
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
        if (Row("未知").WaitCount != 3 || Row("未知").MatchedStackCount != 0 ||
            Math.Abs(report.OffCpuWaits.Sum(r => r.PercentOfWaitingMs) - 100) > 0.01)
            throw new Exception("unrecognized, conflicting and missing stacks must remain Unknown, not counted as classified, without losing waiting time");
    }

    private static void KernelQueueWait()
    {
        List<SwitchRec> switches =
        [
            new(Ms(0), 0, 0, 100, 0, 0, 8, 0),
            new(Ms(10), 0, 100, 0, 5, 15, 8, 8),
            new(Ms(25), 0, 0, 100, 0, 0, 8, 0),
        ];
        List<ReadyRec> readies = [new(Ms(20), 0, 100, 200, 20, false)];
        HealthReport report = new Analyzer(Trace(40, switches, readies: readies,
            processes: [Pr(20, "queueworker.exe")], threads: [Th(100, 20)]))
            .Run("kernel-queue-wait.etl");
        KernelQueueWaitRow wait = report.KernelQueueWaits.Single();
        if (wait.Process != "queueworker.exe (20)" || wait.Pid != 20 || wait.ThreadCount != 1 ||
            wait.WaitCount != 1 || Math.Abs(wait.TotalMs - 10) > 0.001 ||
            Math.Abs(wait.P95Ms - 10) > 0.001 || Math.Abs(wait.MaxMs - 10) > 0.001)
            throw new Exception($"unexpected queue wait row: {wait.Process}/{wait.Pid}, threads={wait.ThreadCount}, " +
                $"waits={wait.WaitCount}, total={wait.TotalMs}, p95={wait.P95Ms}, max={wait.MaxMs}");
        if (report.OffCpuWaitingCount != 0 ||
            !report.Gaps.Any(g => g.Area == "IOCP/ALPC 深度事件" && g.Missing.Contains("IOCP 封包佇列深度")))
            throw new Exception("WrQueue should not remain in generic waiting or imply IOCP packet queue depth");
        RunRecord run = new()
        {
            Mode = "analyze", CommandLine = "", RunAt = DateTime.UnixEpoch,
            Machine = "", OsVersion = "", ToolVersion = "", Report = report,
        };
        string markdown = MarkdownReport.Build(run);
        if (!markdown.Contains("## Kernel Queue 等待（WrQueue）", StringComparison.Ordinal) ||
            !markdown.Contains("queueworker.exe (20)", StringComparison.Ordinal) ||
            !markdown.Contains("不代表封包佇列深度或 backlog", StringComparison.Ordinal))
            throw new Exception("Markdown should show queue wait rows and explicitly disclaim IOCP backlog");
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

    private static void CausalGraphGrouping()
    {
        static Finding MakeFinding(string id, double start, double end, string culprit) => new()
        {
            Id = id, Severity = Severity.High, Score = 1, Title = id, Symptom = "audio",
            Resource = "CPU", Mechanism = "driver", Confidence = Confidence.High, Summary = id, Method = "TSA",
            Culprits = [new(culprit, "driver", 1, "ms")],
            Windows = end > start ? [new(start, end, id)] : [],
        };

        Finding root = MakeFinding("dpc-isr", 1, 5, "driver-a.sys");
        Finding symptom = MakeFinding("rt-audio", 2, 6, "driver-a.sys");
        symptom.Severity = Severity.Critical;
        symptom.Confidence = Confidence.Medium;
        symptom.SloDimensions.Add(SloDimension.Audio);
        List<Finding> findings = [root, symptom];
        Analyzer.MergeCausalGraph(findings);
        if (findings.Count != 1 || findings[0] != symptom || symptom.Severity != Severity.Critical ||
            symptom.Confidence != Confidence.Medium ||
            !symptom.SloDimensions.Contains(SloDimension.Audio) ||
            !symptom.Evidence.Any(e => e.Contains("時間窗重疊 75%", StringComparison.Ordinal)))
            throw new Exception("causal merge must retain a symptom root and absorb the resource evidence");

        Finding firstSymptom = MakeFinding("frame-symptom", 10, 14, "driver-c.sys");
        Finding secondSymptom = MakeFinding("audio-symptom", 11, 15, "driver-c.sys");
        firstSymptom.SloDimensions.Add(SloDimension.Frame);
        secondSymptom.SloDimensions.Add(SloDimension.Audio);
        secondSymptom.Severity = Severity.Critical;
        findings = [firstSymptom, secondSymptom];
        Analyzer.MergeCausalGraph(findings);
        if (findings.Count != 1 || findings[0] != secondSymptom ||
            secondSymptom.SloDimensions.Count != 2 ||
            !secondSymptom.Evidence.Any(e => e.Contains("frame-symptom", StringComparison.Ordinal)))
            throw new Exception("overlapping symptom findings with the same primary culprit must merge under a symptom root");

        Finding left = MakeFinding("left", 0, 4, "driver-a.sys");
        Finding middle = MakeFinding("middle", 2, 6, "driver-a.sys");
        Finding right = MakeFinding("right", 4, 8, "driver-a.sys");
        findings = [left, middle, right];
        Analyzer.MergeCausalGraph(findings);
        if (findings.Count != 2 || !findings.Contains(left) || !findings.Contains(right))
            throw new Exception("a shared middle finding must not transitively merge two non-overlapping findings");

        Finding secondRoot = MakeFinding("second-root", 20, 24, "driver-b.sys");
        Finding secondChild = MakeFinding("second-child", 21, 25, "driver-b.sys");
        findings =
        [
            MakeFinding("first-root", 1, 5, "driver-a.sys"),
            MakeFinding("first-child", 2, 6, "driver-a.sys"),
            secondRoot,
            secondChild,
        ];
        Analyzer.MergeCausalGraph(findings);
        if (findings.Count != 2 || !findings.Contains(secondRoot) || findings.Contains(secondChild))
            throw new Exception("independent causal components should each merge without index shifts");

        Finding sameTimeDifferentCause = MakeFinding("different-cause", 1, 5, "driver-b.sys");
        findings = [MakeFinding("same-time", 1, 5, "driver-a.sys"), sameTimeDifferentCause];
        Analyzer.MergeCausalGraph(findings);
        if (findings.Count != 2)
            throw new Exception("time overlap alone must not merge findings without a shared primary culprit");

        findings = [MakeFinding("no-window-a", 1, 1, "driver-a.sys"), MakeFinding("no-window-b", 1, 1, "driver-a.sys")];
        Analyzer.MergeCausalGraph(findings);
        if (findings.Count != 2)
            throw new Exception("findings without measurable windows must remain separate");
    }

    private static void DiskWaitOverlap()
    {
        var differentThreadTrace = Trace(40,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(5), 0, 100, 0, 5, 6, 0, 8), new(Ms(25), 0, 0, 100, 0, 0, 8, 0)],
            threads: [Th(100, 10)],
            disk: [new(Ms(5), Ms(25), 200, 0, 4096, DiskIoKind.Read, 0)]);
        var differentThreadModel = SchedModel.Build(differentThreadTrace, new Identity(differentThreadTrace));
        Equal(20, Stats.TicksToMs(differentThreadModel.ThreadInstances.Values.Single(t => t.Pid == 10).Time[(int)TState.Waiting]),
            "I/O from another thread does not explain this wait");
        Equal(0, Stats.TicksToMs(differentThreadModel.ThreadInstances.Values.Single(t => t.Pid == 10).Time[(int)TState.DiskIO]),
            "different issuing TID not disk");

        var matchingThreadTrace = Trace(40,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(5), 0, 100, 0, 5, 6, 0, 8), new(Ms(25), 0, 0, 100, 0, 0, 8, 0)],
            threads: [Th(100, 10)],
            disk: [new(Ms(5), Ms(25), 100, 0, 4096, DiskIoKind.Read, 0)]);
        var matchingThreadModel = SchedModel.Build(matchingThreadTrace, new Identity(matchingThreadTrace));
        Equal(20, Stats.TicksToMs(matchingThreadModel.ThreadInstances.Values.Single(t => t.Pid == 10).Time[(int)TState.DiskIO]),
            "same-thread overlapping I/O is disk wait regardless of IrpFlags");
        Equal(0.2, matchingThreadModel.DiskSome.Average(), "DiskIO some");

        var partialTrace = Trace(1000,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(1), 0, 100, 0, 5, 6, 0, 8),
                new(Ms(1000), 0, 0, 100, 0, 0, 8, 0)],
            threads: [Th(100, 10)],
            disk: [new(Ms(100), Ms(101), 100, 0, 4096, DiskIoKind.Read, 4)]);
        SchedModel partialModel = SchedModel.Build(partialTrace, new Identity(partialTrace));
        Equal(1, Stats.TicksToMs(partialModel.ThreadInstances.Values.Single(t => t.Pid == 10).Time[(int)TState.DiskIO]),
            "partial same-thread I/O duration");
        Equal(0.001, partialModel.DiskSome.Average(), "partial DiskIO some union", 0.0001);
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
        // 中間 20 秒暫停不可算成活躍時間。
        long[] paused = [Ms(0), Ms(100), Ms(200), Ms(20_200), Ms(20_300), Ms(20_400)];
        Equal(0.4, Analyzer.ActiveSeconds([paused], T0, Ms(30_000)), "long pause excluded from active denominator");
    }

    private static void SchedulerBoundaries()
    {
        List<SwitchRec> switches =
        [
            new(Ms(50), 0, 100, 200, 5, 6, 8, 8),
            // OldTid 300 與上一筆 NewTid 200 不符:中間的 CSwitch 遺失。
            new(Ms(70), 0, 300, 100, 5, 6, 8, 8),
        ];
        List<ReadyRec> readies = [new(Ms(90), 1, 400, 100, 20, false)];
        SchedModel m = new Analyzer(Trace(100, switches, readies,
            processes: [Pr(10, "app.exe")], threads: [Th(100, 10), Th(200, 10), Th(300, 10), Th(400, 10)])).Model;
        double running100 = m.ThreadsByTid[100].Sum(t => Stats.TicksToMs(t.Time[(int)TState.Running]));
        if (running100 > 35)
            throw new Exception($"first CSwitch must not backfill Running from trace start: {running100} ms");
        if (m.SwitchResyncs != 1 || m.UnobservedLeadInTicks < Dur(50))
            throw new Exception($"resync/lead-in not recorded: resyncs={m.SwitchResyncs} leadIn={m.UnobservedLeadInTicks}");
        if (!m.Runnable.Any(r => r.Tid == 400 && r.Truncated))
            throw new Exception("runnable still waiting at trace end must be marked truncated");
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

    private static void UnknownIdentityStability()
    {
        var trace = Trace(40, [],
            processes:
            [
                new(Ms(0), 10, 0, "old.exe", "", true, false),
                new(Ms(10), 10, 0, "old.exe", "", false, false),
                new(Ms(20), 10, 0, "new.exe", "", true, false),
                new(Ms(30), 10, 0, "new.exe", "", false, false),
            ],
            threads: [new(Ms(0), 100, 10, true, false)]);
        Identity identity = new(trace);
        ThreadIdentity unknownFirst = identity.Thread(999, Ms(5));
        ThreadIdentity unknownAgain = identity.Thread(999, Ms(15));
        if (unknownFirst != unknownAgain)
            throw new Exception("unknown TID should keep a stable unknown identity instead of creating fake instances");
        if (identity.Process(10, Ms(5)) == identity.Process(10, Ms(25)))
            throw new Exception("an unresolved PID lifetime must not merge across a possible PID reuse");
        if (identity.ProcessName(10, Ms(15)) != "(unknown)" ||
            identity.ProcessName(10, Ms(25)) != "new.exe")
            throw new Exception("process names must not be borrowed outside their known lifetime");
        if (identity.Thread(100, Ms(5)) != identity.Thread(100, Ms(15)))
            throw new Exception("a known thread lifetime should remain stable when its process metadata is missing");
    }

    private static void UnknownTidWaitContinuity()
    {
        TraceData trace = Trace(40,
        [
            new(Ms(0), 0, 0, 100, 0, 0, 8, 0),
            new(Ms(10), 0, 100, 0, 5, 13, 0, 8),
            new(Ms(25), 0, 0, 100, 0, 0, 8, 0),
            new(Ms(40), 0, 100, 0, 4, 0, 0, 8),
        ],
        [new(Ms(20), 0, 100, 200, 20, false)]);
        SchedModel model = SchedModel.Build(trace, new Identity(trace));
        ThreadStats[] instances = [.. model.ThreadInstances.Values.Where(thread => thread.Tid == 100)];
        if (instances.Length != 1 || instances[0].Pid != uint.MaxValue ||
            model.OffCpuWaits.Count(wait => wait.Tid == 100) != 1)
            throw new Exception("unknown TID should keep one stable thread identity and retain its wait interval");
        Equal(10, Stats.TicksToMs(instances[0].Time[(int)TState.Waiting]), "unknown TID waiting duration");
        Equal(5, Stats.TicksToMs(instances[0].Time[(int)TState.Runnable]), "unknown TID runnable duration");
    }

    private static void UnknownProcessReuse()
    {
        TraceData trace = Trace(40,
            [
                new(Ms(0), 0, 0, 100, 0, 0, 8, 0),
                new(Ms(10), 0, 100, 0, 4, 0, 0, 8),
                new(Ms(25), 0, 0, 200, 0, 0, 8, 0),
                new(Ms(35), 0, 200, 0, 4, 0, 0, 8),
            ],
            threads:
            [
                new(Ms(0), 100, 10, true, false),
                new(Ms(10), 100, 10, false, false),
                new(Ms(5), 101, 10, true, false),
                new(Ms(20), 101, 10, false, false),
                new(Ms(25), 200, 10, true, false),
                new(Ms(35), 200, 10, false, false),
            ]);
        Identity identity = new(trace);
        ProcessIdentity first = identity.Process(10, Ms(6));
        ProcessIdentity stillFirst = identity.Process(10, Ms(15));
        ProcessIdentity reused = identity.Process(10, Ms(26));
        if (first.StartTicks != Ms(0) || stillFirst != first || reused.StartTicks != Ms(25) || reused == first)
            throw new Exception($"thread-derived process epochs should remain stable and split PID reuse: {first}, {stillFirst}, {reused}");

        SchedModel model = SchedModel.Build(trace, identity);
        ProcessIdentity[] cpuInstances = [.. model.ProcessCpuPerBin.Keys.Where(process => process.Pid == 10)];
        if (cpuInstances.Length != 2 || cpuInstances[0] == cpuInstances[1])
            throw new Exception($"CPU aggregation merged unknown PID reuse instances: {string.Join(", ", cpuInstances)}");
    }

    private static ProcessIdentity PI(uint pid) => new(pid, T0);

    private static void EvidenceInputReadiness()
    {
        TraceData trace = Trace(100, [],
            networkMonitoringEnabled: true,
            deviceEvents:
            [
                new(Ms(10), DeviceSource.WinsockAfd, 1001, 4, 0, 42, "AfdSend",
                    new Dictionary<string, string>
                    {
                        ["Endpoint"] = "0x1234",
                        ["Buffer"] = "0x5678",
                        ["Length"] = "4096",
                    }, 420),
                new(Ms(30), DeviceSource.WinsockAfd, 1002, 4, 0, 42, "AfdReceive",
                    new Dictionary<string, string>
                    {
                        ["Endpoint"] = "0x1234",
                        ["Buffer"] = "0x9ABC",
                        ["Length"] = "2048",
                    }, 420),
                new(Ms(40), DeviceSource.DotNetThreadPool, 84, 4, 0, 42, "ThreadPoolIOEnqueue",
                    new Dictionary<string, string>
                    {
                        ["NativeOverlapped"] = "0x7777",
                    }, 420),
                new(Ms(60), DeviceSource.DotNetThreadPool, 85, 4, 0, 42, "ThreadPoolIODequeue",
                    new Dictionary<string, string>
                    {
                        ["NativeOverlapped"] = "0x7777",
                    }, 421),
            ],
            workingSetSnapshots:
            [
                new()
                {
                    Timestamp = new DateTime(Ms(20)),
                    Version = 2,
                    Processes =
                    [
                        new()
                        {
                            ProcessId = 42,
                            WorkingSetPageCount = 1000,
                            PrivateWorkingSetPageCount = 800,
                            CommitPageCount = 1200,
                            VirtualSizePageCount = 2000,
                        },
                    ],
                },
            ]);

        HealthReport report = new Analyzer(trace).Run("evidence-inputs.etl");
        ProviderValidationRow afd = report.ProviderValidation.Single(p => p.Provider == "Winsock AFD");
        ProviderValidationRow threadPool = report.ProviderValidation.Single(p => p.Provider == ".NET ThreadPoolIO");
        ProviderValidationRow workingSet = report.ProviderValidation.Single(p => p.Provider == "Kernel Memory WorkingSet");
        if (afd.EventCount != 2 || afd.PayloadSamples != 2 ||
            threadPool.EventCount != 2 || threadPool.PayloadSamples != 2 ||
            workingSet.EventCount != 1 || workingSet.PayloadSamples != 1)
            throw new Exception("AFD, ThreadPoolIO, or working-set evidence did not reach provider validation");
    }

    private static void AudioMissFromDpc()
    {
        // audiodg 的音訊執行緒每 10 ms 由 DPC 喚醒;第 100、101 次沒出現(間隔 30 ms),期間 badnet.sys 多次執行 6 ms DPC。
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
            interrupts:
            [
                new(Ms(1001), Ms(1007), 1, badBase + 0x100, true),
                new(Ms(1011), Ms(1017), 1, badBase + 0x100, true),
                new(Ms(1021), Ms(1027), 1, badBase + 0x100, true),
                new(Ms(1031), Ms(1037), 1, badBase + 0x100, true),
                new(Ms(1041), Ms(1047), 1, badBase + 0x100, true),
            ],
            processes: [Pr(50, "audiodg.exe"), new ProcRec(Ms(900), 77, 1, "chrome.exe", "", true, false), new ProcRec(Ms(950), 78, 1, "conhost.exe", "", true, false)],
            threads: [Th(500, 50), Th(700, 77)],
            images: [new(T0, 0, badBase, 0x10000, "badnet.sys", true)]);
        HealthReport report = new Analyzer(trace).Run("synthetic.etl");
        if (report.Findings.Any(f => f.Id == "dpc-isr"))
            throw new Exception("resource DPC finding should be absorbed into the realtime symptom root");
        Finding dpcChain = report.Findings.FirstOrDefault(f => f.Id.StartsWith("rt-50-", StringComparison.Ordinal)) ??
            throw new Exception("no realtime symptom causal root: " + string.Join(", ", report.Findings.Select(f => f.Id)));
        if (dpcChain.Severity < Severity.Critical) throw new Exception($"DPC chain severity {dpcChain.Severity}");
        if (!dpcChain.Evidence.Any(e => e.Contains("DPC") || e.Contains("badnet"))) throw new Exception("realtime symptom did not retain DPC evidence");
        Finding start = report.Findings.FirstOrDefault(f => f.Id == "process-start") ??
            throw new Exception("no process-start finding: " + string.Join(", ", report.Findings.Select(f => f.Id)));
        if (!start.Culprits.Any(c => c.Name.StartsWith("chrome.exe"))) throw new Exception("chrome start not correlated");
        if (start.Culprits.Any(c => c.Name.StartsWith("conhost.exe"))) throw new Exception("idle conhost start blamed");
        if (dpcChain.Culprits.FirstOrDefault(c => c.Name == "badnet.sys") is null)
            throw new Exception("dpc finding missing");
        if (report.Findings[0] != dpcChain) throw new Exception($"ranking: first is {report.Findings[0].Id}");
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
        var trace = Trace(1000, sw, threads: [Th(100, 10)], processes: [Pr(10, "app.exe")],
            kernelCpuMonitoringEnabled: true);
        HealthReport report = new Analyzer(trace).Run("healthy.etl");
        if (report.Findings.Count != 0) throw new Exception("unexpected: " + string.Join(", ", report.Findings.Select(f => f.Id)));
        if (report.HealthScore is not null)
            throw new Exception("a trace without the required symptom providers must not receive a full score");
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
