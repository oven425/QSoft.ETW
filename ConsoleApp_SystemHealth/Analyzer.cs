using QSoft.ETW;
using System.Globalization;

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
    /// <summary>間隔 &lt; 1 秒的 Present 間隔數(卡頓率分母);≥1 秒的間隔視為非活躍。</summary>
    public required int ActiveIntervals { get; init; }
    /// <summary>扣除 ≥1 秒暫停後的活躍秒數。</summary>
    public required double ActiveSeconds { get; init; }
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
    private List<CoreParkingSpan>? _coreParkingSpans;

    public Analyzer(TraceData trace)
    {
        _t = trace;
        _id = new Identity(trace);
        _m = SchedModel.Build(trace, _id);
        _mods = new ModuleResolver(trace.Images);
        _dur = Math.Max(1e-6, trace.DurationSeconds);
    }

    internal SchedModel Model => _m;

    internal const double MinScoreSeconds = 10;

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
        bool scopeKnown = _t.MonitoringSelectionKnown;
        bool focused = scopeKnown && !_t.FullCapture;
        SloScoreResult sloScore = SloScorer.Score(BuildSloMeasurements(), degraded);
        ScoreCoverage scoreCoverage = sloScore.Coverage;
        bool tooShort = _dur < MinScoreSeconds;
        double? healthScore = scopeKnown && _t.FullCapture && !tooShort ? sloScore.Score : null;
        ClassifyAndSortFindings(findings, sloScore);
        string[] focusNames = ["cpu", "memory", "disk", "network", "gpu", "audio", "ui", "devices", "fileio", "deep"];
        List<string> uncapturedFocus = focused
            ? [.. focusNames.Except(_t.CaptureFocus, StringComparer.OrdinalIgnoreCase)]
            : [];
        string captureScope = !scopeKnown ? "擷取範圍未知（既有 ETL）"
            : _t.FullCapture ? "完整擷取"
            : $"焦點擷取：{string.Join("、", _t.CaptureFocus)}";
        List<OffCpuWaitRow> offCpuWaitRows = BuildOffCpuWaitReport(out long offCpuWaitingTicks, out int offCpuMatchedStackCount);
        List<KernelQueueWaitRow> kernelQueueWaitRows = BuildKernelQueueWaitReport();
        List<UsbEndpointActivityRow> usbEndpointActivities = BuildUsbEndpointActivityReport();
        List<CameraStreamActivityRow> cameraStreams = BuildCameraStreamActivityReport();
        List<DisplayMonitorRow> displays = BuildDisplayMonitorReport();
        List<GpuEngineActivityRow> gpuEngines = BuildGpuEngineActivityReport();
        List<GpuProcessActivityRow> gpuProcessActivities = BuildGpuProcessActivityReport();
        List<GpuProcessMemoryRow> gpuProcessMemory = BuildGpuProcessMemoryReport();
        DwmFrameSummary dwmFrames = BuildDwmFrameSummary();
        (List<FileIoActivityRow> fileIoActivities, List<CameraDiskIoRow> cameraDiskIoActivities) = BuildCameraIoActivityReport();
        FileIoDiskCorrelationSummary fileIoDiskCorrelation = BuildFileIoDiskCorrelationReport();
        List<NetworkInterfaceUsageRow> networkInterfaces =
            NetworkUsageAnalyzer.Analyze(_t.CaptureMetadata?.NetworkInterfaces);
        var (cStateResidency, cStateResidencyWindowSeconds, cStateResidencyCoreCount) = BuildCStateResidency();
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
            HealthScore = healthScore is { } score ? Math.Round(score, 1, MidpointRounding.AwayFromZero) : null,
            ScoreCoverage = scoreCoverage,
            ScoreNote = (degraded ? "追蹤有遺失事件,分數不可靠且已停用"
                : !scopeKnown ? "擷取範圍未知，無法確認症狀維度完整性"
                : focused ? $"僅擷取 {string.Join("、", _t.CaptureFocus)} 範圍，不提供總分；僅列可量測維度子分數"
                : tooShort ? $"擷取僅 {_dur:F1} 秒，短於 {MinScoreSeconds} 秒，不提供總分；僅提供可量測維度子分數"
                : sloScore.Score is null ? "至少一個 SLO 維度未量測或樣本不足；僅提供可量測維度子分數"
                : "100 減去畫面、UI 回應、音訊與喚醒 SLO 維度扣分；資源 finding 不直接扣分") +
                $"（SLO coverage：{scoreCoverage.ScoredDimensions}/{scoreCoverage.TotalDimensions} 個維度納入子分數（{scoreCoverage.Percent:F0}%）；擷取 {_dur:F1} 秒；分數只反映此期間，不代表長期狀態；未校準，不可跨擷取設定比較）",
            CaptureScope = captureScope,
            UncapturedFocus = uncapturedFocus,
            BinSeconds = _m.BinTicks / (double)TimeSpan.TicksPerSecond,
            Findings = findings,
            Healthy = healthy,
            Use = BuildUse(findings, networkInterfaces),
            Red = BuildRed(startups),
            Processes = BuildProcesses(profiles.ProcessStats),
            Drivers = _drivers,
            Heat = BuildHeat(),
            PowerSegments = BuildPowerSegments(),
            CStateExits = BuildCStateExits(),
            CStateResidency = cStateResidency,
            CStateResidencyWindowSeconds = cStateResidencyWindowSeconds,
            CStateResidencyCoreCount = cStateResidencyCoreCount,
            CoreParkingIntervals = BuildCoreParkingIntervalRows(),
            ProcessorIdleParkingMonitoringEnabled = _t.ProcessorIdleParkingMonitoringEnabled,
            CoreParkEvents = CountCoreParkingTransitions(parked: true),
            CoreUnparkEvents = CountCoreParkingTransitions(parked: false),
            OffCpuWaitingCount = _m.OffCpuWaits.Count,
            OffCpuWaitingMs = Stats.TicksToMs(offCpuWaitingTicks),
            OffCpuMatchedStackCount = offCpuMatchedStackCount,
            OffCpuWaits = offCpuWaitRows,
            KernelQueueWaits = kernelQueueWaitRows,
            UsbEndpointActivities = usbEndpointActivities,
            DeviceStackDrivers = BuildDeviceStackDriverReport(),
            CameraStreams = cameraStreams,
            CameraVideoFrameCount = _t.Usb?.VideoFrames.Count ?? 0,
            CameraVideoBytesCopied = _t.Usb?.VideoFrames.Aggregate(0UL, (sum, frame) => sum + frame.BytesCopied) ?? 0,
            Displays = displays,
            DisplayTopologyError = _t.CaptureMetadata?.DisplayTopologyError,
            NetworkInterfaces = networkInterfaces,
            NetworkTopologyError = _t.CaptureMetadata?.NetworkTopologyError,
            StorageTopology = _t.CaptureMetadata?.StorageDisks ?? [],
            StorageTopologyError = _t.CaptureMetadata?.StorageTopologyError,
            GpuEngines = gpuEngines,
            GpuProcessActivities = gpuProcessActivities,
            GpuProcessMemory = gpuProcessMemory,
            DwmMonitoringEnabled = _t.DwmMonitoringEnabled,
            DwmFrames = dwmFrames,
            FileIoActivities = fileIoActivities,
            FileIoDiskCorrelation = fileIoDiskCorrelation,
            CameraDiskIoActivities = cameraDiskIoActivities,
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
            CameraMonitoringEnabled = _t.CameraMonitoringEnabled,
            Slo = [.. sloScore.Dimensions.Select(d => d.Row)],
        };
        bool cpuMeasured = _t.Switches.Count > 0;
        report.Kpi["CPU 平均使用率"] = cpuMeasured ? Stats.Pct(_cpuUtil.Average()) : "?";
        report.Kpi["CPU 壓力 (some)"] = cpuMeasured ? Stats.Pct(_m.CpuSome.Average()) : "?";
        int rollingBins = (int)Math.Min(_m.Bins, Math.Max(1, TimeSpan.FromSeconds(10).Ticks / _m.BinTicks));
        report.Kpi["CPU some 滾動 10s"] = cpuMeasured ? Stats.Pct(_m.CpuSome.Skip(Math.Max(0, _m.Bins - rollingBins)).Average()) : "?";
        report.Kpi["CPU stall 總秒數"] = cpuMeasured ? $"{_m.CpuSome.Average() * _dur:F1} s" : "?";
        report.Kpi["Memory stall 總秒數"] = cpuMeasured && (_t.MemoryMonitoringEnabled || _t.HardFaults.Count > 0)
            ? $"{_m.PagingSome.Average() * _dur:F1} s" : "?";
        report.Kpi["Disk stall 總秒數"] = cpuMeasured && (_t.DiskMonitoringEnabled || _t.Disk.Count > 0)
            ? $"{_m.DiskSome.Average() * _dur:F1} s" : "?";
        report.Kpi["DPC/ISR 佔 CPU"] = _t.KernelCpuMonitoringEnabled || _t.Interrupts.Count > 0
            ? Stats.Pct(_m.CoreInterruptTicks.Sum() / (double)(_m.End - _m.Start) / _m.Cores) : "?";
        report.Kpi["即時工作逾時"] = _periodic.Count == 0 ? "?"
            : !_m.HasReady && !_periodic.Any(p => p.AudioLike) ? "?(需 DISPATCHER)"
            : _periodic.Sum(p => p.Misses.Count).ToString();
        report.Kpi["畫面卡頓"] = _frames.Count == 0 ? "?" : _frames.Sum(f => f.Hitches.Count).ToString();
        report.Kpi["磁碟最差裝置延遲 P95"] = _diskWorstLatSorted.Length == 0 ? "?" : Stats.Ms(Stats.Percentile(_diskWorstLatSorted, 95));
        return report;
    }

    internal static void ClassifyAndSortFindings(List<Finding> findings, SloScoreResult sloScore)
    {
        // [分類] SLO-Score | 資料: 各症狀維度違反程度與扣分 | 分母: 維度扣分上限 | 判讀: 症狀依扣分排序,資源證據不扣分
        Dictionary<SloDimension, SloDimensionResult> sloByDimension = sloScore.Dimensions.ToDictionary(
            d => d.Row.Dimension switch
            {
                "frame" => SloDimension.Frame,
                "ui_response" => SloDimension.Ui,
                "audio" => SloDimension.Audio,
                "wake" => SloDimension.Wake,
                _ => throw new InvalidOperationException($"Unknown SLO dimension {d.Row.Dimension}."),
            });
        foreach (Finding finding in findings)
        {
            SloDimensionResult? violated = finding.SloDimensions.Select(d => sloByDimension[d])
                .Where(d => d.ViolationLevel is > 0)
                .OrderByDescending(d => d.Deduction)
                .FirstOrDefault();
            if (violated is not null)
            {
                finding.IsSymptom = true;
                finding.SloDeduction = violated.Deduction;
                finding.Severity = violated.Severity;
            }
        }
        findings.Sort(CompareFindings);
    }

    // Finding.Score 是各規則自訂量級(ms、比率×1000、次數…),單位不同,只能在同一規則 Id 內比較;
    // 跨規則以 SLO 扣分、嚴重度、信心排序,最後用 Id 讓順序穩定。
    internal static int CompareFindings(Finding a, Finding b)
    {
        if (a.IsSymptom != b.IsSymptom) return a.IsSymptom ? -1 : 1;
        if (a.IsSymptom)
        {
            int deduction = (b.SloDeduction ?? 0).CompareTo(a.SloDeduction ?? 0);
            if (deduction != 0) return deduction;
        }
        if (a.Severity != b.Severity) return b.Severity.CompareTo(a.Severity);
        if (a.Confidence != b.Confidence) return b.Confidence.CompareTo(a.Confidence);
        int id = string.CompareOrdinal(a.Id, b.Id);
        return id != 0 ? id : b.Score.CompareTo(a.Score);
    }

    // ───────────────────────────── 指標計算 ─────────────────────────────

    // [分類] USE-Utilization / USE-Saturation | 資料: CSwitch 執行與 Runnable 區間 | 分母: 核心容量 / 追蹤時間 | 判讀: some 是至少一條 runnable 等待的時間 union
    private void ComputeCpu()
    {
        _cpuUtil = [.. _m.CpuBusy.Select(b => b / (_m.BinTicks * (double)_m.Cores))];
        _wakeLatSorted = Stats.Sorted(_m.Runnable.Where(r => r.AfterWake && !r.Truncated).Select(r => Stats.TicksToMs(r.End - r.Start)));
        _hiPriWakeLatSorted = Stats.Sorted(_m.Runnable
            .Where(r => r.AfterWake && !r.Truncated && _m.ThreadAt(r.Tid, r.Start) is { } s && s.PriorityForActivation(r.Start) >= 13)
            .Select(r => Stats.TicksToMs(r.End - r.Start)));
    }

    private string Routine(ulong routine)
    {
        if (_routineCache.TryGetValue(routine, out var name)) return name;
        name = routine == 0 ? "(未知)" : _mods.Resolve(routine) ?? $"0x{routine:X}";
        _routineCache[routine] = name;
        return name;
    }

    // [分類] USE-Utilization | 資料: DPC/ISR 執行區間 | 分母: 核心時間 | 判讀: 巢狀中斷先合併,再從執行緒 Running 扣除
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

    // [分類] USE-Saturation | 資料: DiskIo completion 延遲與區間 | 分母: bin 時間 / 樣本數 | 判讀: 裝置忙碌量測與執行緒等待歸因分開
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

    // [分類] USE-Utilization | 資料: GPU engine execution / DMA packet 區間 | 分母: 追蹤時間 | 判讀: 是觀測到的引擎忙碌代理,不等同 GPU 硬體全域利用率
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

    // [分類] Evidence | 資料: CPU frequency 與 power/thermal 事件 | 分母: 樣本涵蓋時間(DurationInUs) | 判讀: 用於解釋症狀,不直接計入 SLO 分數
    private void ComputeFrequency()
    {
        if (_t.Frequency.Count == 0) return;
        double[] sum = new double[_m.Bins], weight = new double[_m.Bins];
        foreach (FreqRec f in _t.Frequency.Where(f => f.Time >= _m.Start && f.Time <= _m.End))
            AddFrequencySample(sum, weight, f);
        _freqBin = [.. sum.Select((s, i) => weight[i] == 0 ? double.NaN : s / weight[i])];
    }

    // Event 111 回報的是「到 Timestamp 為止 DurationInUs 期間」的平均頻率;依該區間與各 bin 的重疊時間加權。
    // 沒有 duration 的舊資料退化為 1 tick 權重(等同算術平均)。
    private void AddFrequencySample(double[] sum, double[] weight, FreqRec f)
    {
        long durationTicks = f.DurationUs * 10L;
        if (durationTicks <= 0)
        {
            int b = _m.Bin(f.Time);
            sum[b] += f.FreqPercent;
            weight[b] += 1;
            return;
        }
        long start = Math.Max(_m.Start, f.Time - durationTicks);
        for (int b = _m.Bin(start); b <= _m.Bin(f.Time) && b < sum.Length; b++)
        {
            long binStart = _m.Start + b * _m.BinTicks;
            long overlap = Math.Min(f.Time, binStart + _m.BinTicks) - Math.Max(start, binStart);
            if (overlap <= 0) continue;
            sum[b] += f.FreqPercent * (double)overlap;
            weight[b] += overlap;
        }
    }

    // [分類] RED-Errors | 資料: 即時執行緒啟動與 deadline miss | 分母: 活躍期間秒數 | 判讀: 間隔超時須同時有直接原因證據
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

    // [分類] RED-Duration | 資料: 同一行程 Present 間隔 | 分母: 前景活躍 frame 間隔數 | 判讀: 間隔 >1 秒切為非活躍,不計入 frame SLO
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
                ActiveIntervals = gaps.Count(g => g < 1000),
                ActiveSeconds = gaps.Where(g => g < 1000).Sum() / 1000,
            };
            double limit = Math.Max(median * 2, median + 8);
            for (int i = 0; i < gaps.Length; i++)
                if (gaps[i] > limit && gaps[i] < 1000) fs.Hitches.Add((times[i], times[i + 1], gaps[i]));
            _frames.Add(fs);
        }
        _frames.Sort((a, b) => b.Hitches.Count.CompareTo(a.Hitches.Count));
    }

    // ───────────────────────────── 報表表格 ─────────────────────────────

    private static string NetworkInterfaceUtilizationSummary(IEnumerable<NetworkInterfaceUsageRow> rows)
    {
        NetworkInterfaceUsageRow[] measured = [.. rows.Where(row => !row.IsLoopback && row.ValidIntervals > 0)];
        NetworkInterfaceUsageRow[] loopback = [.. rows.Where(row => row.IsLoopback && row.ValidIntervals > 0)];
        if (measured.Length == 0)
        {
            return loopback.Length > 0
                ? $"外部介面利用率未量測;{LoopbackSummary(loopback)}"
                : "? (缺少至少兩筆 live adapter counter 樣本)";
        }

        static string Peak(IEnumerable<NetworkInterfaceUsageRow> source, Func<NetworkInterfaceUsageRow, double?> select)
        {
            var peak = source
                .Select(row => (Row: row, Value: select(row)))
                .Where(item => item.Value is not null)
                .OrderByDescending(item => item.Value)
                .FirstOrDefault();
            return peak.Value is { } value ? $"{value:F1}% ({peak.Row.Name})" : "? (link speed 未知)";
        }

        string result = $"最高 RX {Peak(measured, row => row.PeakReceiveUtilizationPercent)}; " +
            $"最高 TX {Peak(measured, row => row.PeakTransmitUtilizationPercent)}";
        if (loopback.Length > 0)
            result += $";{LoopbackSummary(loopback)}";
        return result;

        static string Rate(double? bytesPerSecond) =>
            bytesPerSecond is { } value ? value.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) : "?";
        static string LoopbackSummary(IEnumerable<NetworkInterfaceUsageRow> interfaces) =>
            "Loopback 分開計 " + string.Join(", ", interfaces.Select(row =>
                $"{row.Name} RX {Rate(row.ReceiveBytesPerSecond)} / TX {Rate(row.TransmitBytesPerSecond)} B/s"));
    }

    // [分類] USE-Saturation | 資料: 使用率、排隊、錯誤代理與 provider 狀態 | 分母: 各資源容量或觀測時間 | 判讀: 缺資料顯示未知,不以零事件猜正常
    private List<UseRow> BuildUse(List<Finding> findings, List<NetworkInterfaceUsageRow> networkInterfaces)
    {
        List<UseRow> rows = [];
        double util = _cpuUtil.Average(), some = _m.CpuSome.Average(), someP95 = Stats.Percentile(Stats.Sorted(_m.CpuSome), 95);
        bool cpuMeasured = _t.Switches.Count > 0;
        MeasurementAssessment cpuMeasurement = MeasurementAssessment.Provider(
            _t.MonitoringSelectionKnown, _t.KernelCpuMonitoringEnabled, _t.Switches.Count,
            _t.Switches.Count(s => s.OldTid != 0 || s.NewTid != 0), zeroEventsAreNormal: false);
        Status cpuStatus = cpuMeasurement.State switch
        {
            MeasurementState.Ok => Consistent(Grade(someP95, 0.3, 0.6),
                findings.Any(f => f.Id is "cpu-saturation" or "cpu-spike" or "cpu-pressure")),
            _ => cpuMeasurement.ToStatus(),
        };
        rows.Add(new("CPU", cpuMeasured ? $"{Stats.Pct(util)}(峰值 {Stats.Pct(_cpuUtil.Max())})" : "?",
            !cpuMeasured ? "?" : _m.HasReady ? $"some {Stats.Pct(some)},P95 {Stats.Pct(someP95)};喚醒延遲 P99 {Stats.Ms(Stats.Percentile(_wakeLatSorted, 99))}"
                        : $"some {Stats.Pct(some)}(僅搶佔,未開 DISPATCHER)",
            CpuErrors(), Worst(cpuStatus, WheaStatus(WheaProcessorIds)),
            $"{cpuMeasurement.Reason}; some = 至少一個執行緒可執行卻等不到 CPU 的時間比例(Windows 定義,非 Linux PSI)"));
        long span = _m.End - _m.Start;
        MeasurementAssessment interruptMeasurement = MeasurementAssessment.Provider(
            _t.MonitoringSelectionKnown, _t.KernelCpuMonitoringEnabled, _t.Interrupts.Count,
            _t.Interrupts.Count(i => i.End >= i.Start), zeroEventsAreNormal: true);
        bool interruptMeasured = interruptMeasurement.State is MeasurementState.Ok or MeasurementState.Abnormal;
        double intr = _m.CoreInterruptTicks.Sum() / (double)span / _m.Cores;
        double maxCore = _m.CoreInterruptTicks.Max() / (double)span;
        double peakCore = _m.InterruptMaxCore.Max();
        rows.Add(new("CPU 子指標:DPC/ISR", interruptMeasured ? $"{Stats.Pct(intr)}(單核最高 {Stats.Pct(maxCore)})" : "?",
            interruptMeasured ? $"單核 bin 峰值 {Stats.Pct(peakCore)};≥1 ms 的 DPC/ISR {_drivers.Sum(d => d.Over1ms)} 次" : "?",
            "—", interruptMeasurement.State == MeasurementState.Ok
                ? Consistent(Grade(peakCore, 0.1, 0.25), findings.Any(f => f.Id == "dpc-isr"))
                : interruptMeasurement.ToStatus(),
            $"{interruptMeasurement.Reason}; CPU 子指標,非獨立資源"));
        string memUtil = "?";
        if (_t.Memory.Count > 0 && _t.Metadata.UsableMemorySizeBytes > 0)
        {
            double totalPages = _t.Metadata.UsableMemorySizeBytes / 4096.0;
            memUtil = $"可用最低 {Stats.Pct(_t.Memory.Min(m => m.AvailablePages) / totalPages)}";
        }
        MeasurementAssessment memoryMeasurement = MeasurementAssessment.Provider(
            _t.MonitoringSelectionKnown, _t.MemoryMonitoringEnabled, _t.Memory.Count + _t.HardFaults.Count,
            _t.Memory.Count(m => m.AvailablePages > 0) + _t.HardFaults.Count(f => f.End >= f.Start),
            zeroEventsAreNormal: false);
        double pagingSome = _m.PagingSome.Average();
        Status memoryStatus = memoryMeasurement.State == MeasurementState.Ok
            ? Consistent(Grade(Stats.Percentile(Stats.Sorted(_m.PagingSome), 95), 0.05, 0.2), findings.Any(f => f.Id == "memory"))
            : memoryMeasurement.ToStatus();
        rows.Add(new("記憶體", memoryMeasurement.State == MeasurementState.Ok ? memUtil : "?",
            memoryMeasurement.State == MeasurementState.Ok
                ? $"分頁停頓 some {Stats.Pct(pagingSome)};hard fault {_t.HardFaults.Count / _dur:F1}/s" : "?",
            MemoryErrors(), Worst(memoryStatus, MemoryErrorStatus()),
            $"{memoryMeasurement.Reason}; Windows hard-fault/paging wait 代理;不是 Linux memory PSI;full 未實作"));
        MeasurementAssessment diskMeasurement = MeasurementAssessment.Provider(
            _t.MonitoringSelectionKnown, _t.DiskMonitoringEnabled, _t.Disk.Count,
            _t.Disk.Count(d => d.Size > 0 || d.IssuingTid != 0), zeroEventsAreNormal: true);
        if (_diskObservedCount > 0 && diskMeasurement.State is MeasurementState.Ok or MeasurementState.Abnormal)
        {
            double diskP95 = Stats.Percentile(_diskWorstLatSorted, 95);
            rows.Add(new("磁碟", $"逐 bin 最忙裝置 busy {Stats.Pct(_diskBusy.Average())}(峰值 {Stats.Pct(_diskBusy.Max())})",
                    $"Disk IO some {Stats.Pct(_m.DiskSome.Average())};全裝置平均並行度 {(_t.Disk.Where(d => d.End >= _m.Start && d.End <= _m.End).Sum(d => (double)(d.End - d.Start)) / (_m.End - _m.Start)):F2};延遲最差裝置 #{_diskWorstDevice} P95 {Stats.Ms(diskP95)}",
                DiskErrors(), diskMeasurement.State == MeasurementState.Abnormal ? Status.Bad :
                    Worst(Consistent(diskP95 >= 100 || Stats.Percentile(_diskWorstLatSorted, 99) >= 200 ? Status.Bad : Grade(diskP95, 50, 100), findings.Any(f => f.Id == "disk")), DiskErrorStatus()),
                $"{diskMeasurement.Reason}; busy 每個 bin 取當時最忙的裝置(可能不同裝置),延遲取 P95 最差裝置;全裝置 {_diskObservedCount / _dur:F1} IOPS、裝置 #{_diskWorstDevice} {_diskWorstLatSorted.Length / _dur:F1} IOPS;Disk IO some 只計同 issuing TID 的等待重疊"));
        }
        else if (diskMeasurement.State == MeasurementState.Ok)
            rows.Add(new("磁碟", "未觀察到磁碟 I/O", "0", DiskErrors(), Worst(Status.Ok, DiskErrorStatus()), diskMeasurement.Reason));
        else
            rows.Add(new("磁碟", "?", "?", "?", diskMeasurement.ToStatus(), diskMeasurement.Reason));
        int networkEvents = _t.Net.Count + _t.NetControl.Count;
        MeasurementAssessment networkMeasurement = MeasurementAssessment.Provider(
            _t.MonitoringSelectionKnown, _t.NetworkMonitoringEnabled, networkEvents,
            _t.Net.Count(n => n.Size > 0) + _t.NetControl.Count, zeroEventsAreNormal: true);
        bool networkCountersMeasured = networkInterfaces.Any(row => row.ValidIntervals > 0);
        if (networkEvents > 0 && networkMeasurement.State is MeasurementState.Ok or MeasurementState.Abnormal)
            rows.Add(new("網路", _t.Net.Count > 0
                    ? $"{_t.Net.Where(n => n.Loopback != true).Sum(n => (double)n.Size) / _dur / 1024 / 1024 * 8:F2} Mbps (TCP/IP ETW,不含 loopback {_t.Net.Where(n => n.Loopback == true).Sum(n => (double)n.Size) / _dur / 1024 / 1024 * 8:F2} Mbps)"
                    : "? (沒有 TCP/UDP transfer)",
                NetworkInterfaceUtilizationSummary(networkInterfaces), NetErrors(), NetStatus(),
                $"{networkMeasurement.Reason}; ETW Mbps 是全機 TCP/IP payload throughput,依 daddr 分出 loopback(位址未知者算外部)；逐介面鏈路利用率使用 live capture adapter counters；ETW 行程流量未按實體介面分配"));
        else if (networkCountersMeasured)
            rows.Add(new("網路", networkMeasurement.State == MeasurementState.Ok
                    ? "TCP/IP ETW 未觀察到 transfer"
                    : "TCP/IP ETW 未量測",
                NetworkInterfaceUtilizationSummary(networkInterfaces), networkMeasurement.State == MeasurementState.Ok ? "0" : "?",
                networkMeasurement.State == MeasurementState.Ok ? Status.Ok : networkMeasurement.ToStatus(),
                $"{networkMeasurement.Reason};逐介面吞吐量與利用率來自 live capture adapter counters；loopback 獨立列出"));
        else if (networkMeasurement.State == MeasurementState.Ok)
            rows.Add(new("網路", "未觀察到網路流量", "?", "0", Status.Ok,
                $"{networkMeasurement.Reason};無足夠網卡 counter 樣本計算鏈路利用率"));
        else
            rows.Add(new("網路", "?", "?", "?", networkMeasurement.ToStatus(), networkMeasurement.Reason));
        MeasurementAssessment gpuMeasurement = MeasurementAssessment.Provider(
            _t.MonitoringSelectionKnown, _t.GpuMonitoringEnabled,
            (_t.Gpu?.DmaPackets.Count ?? 0) + (_t.Gpu?.EngineExecutions.Count ?? 0) + Dev(DeviceSource.Gpu).Count(),
            (_t.Gpu?.DmaPackets.Count ?? 0) + (_t.Gpu?.EngineExecutions.Count ?? 0) +
            Dev(DeviceSource.Gpu).Count(e => e.Fields.Count > 0));
        if (_t.Gpu is { EngineExecutions.Count: > 0 })
            rows.Add(new("GPU", $"{_gpuTopEngine} {Stats.Pct(_gpuOverall)}(峰值 {Stats.Pct(_gpuBusy.Max())})",
                $"排隊 P95 {Stats.Ms(_gpuQueueP95Ms)}", TdrErrors(),
                Dev(DeviceSource.Gpu).Any() ? Status.Bad : Grade(_gpuBusy.Max(), 0.9, 0.98), ""));
        else if (gpuMeasurement.State == MeasurementState.Ok)
            rows.Add(new("GPU", "未觀察到 GPU 引擎活動", "?", TdrErrors(),
                Dev(DeviceSource.Gpu).Any() ? Status.Bad : Status.Ok, gpuMeasurement.Reason));
        else
            rows.Add(new("GPU", "?", "?", "?", Status.Unknown, gpuMeasurement.Reason));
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

    // [分類] RED-Rate / RED-Errors / RED-Duration | 資料: 週期工作、frame、UI、audio 與 startup | 分母: 活躍時間或請求樣本 | 判讀: 只列可觀察路徑與明確樣本限制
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
                $"{f.Hitches.Count}/{f.ActiveIntervals} 間隔卡頓(>{Math.Max(f.MedianMs * 2, f.MedianMs + 8):F0} ms)",
                $"P50 {Stats.Ms(f.MedianMs)} / P99 {Stats.Ms(f.P99Ms)}", f.Hitches.Count == 0 ? Status.Ok : f.Hitches.Count >= 10 ? Status.Bad : Status.Warn, ""));
        if (_m.HasReady && _wakeLatSorted.Length > 0)
        {
            int slow = _hiPriWakeLatSorted.Count(l => l > 10);
            rows.Add(new("執行緒喚醒(優先權 ≥ 13)", $"{_hiPriWakeLatSorted.Length / _dur:F0}/s", $"{slow} 次 > 10 ms",
                $"P50 {Stats.Ms(Stats.Percentile(_hiPriWakeLatSorted, 50))} / P99 {Stats.Ms(Stats.Percentile(_hiPriWakeLatSorted, 99))}",
                Grade(Stats.Percentile(_hiPriWakeLatSorted, 99), 5, 20), "Ready → Running"));
        }
        if (_diskObservedCount > 0)
            rows.Add(new($"磁碟 I/O(延遲最差裝置 #{_diskWorstDevice})", $"{_diskWorstLatSorted.Length / _dur:F1} IOPS(全裝置 {_diskObservedCount / _dur:F1})", "?",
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
        AddWmiRed(rows);
        AddDeviceRed(rows);
        return rows;
    }

    private List<ProcessRow> BuildProcesses(Dictionary<ProcessIdentity, ProfileProcessStats> profileStats)
    {
        // Occupant blame 是同核心佔用比例的近似值,跨受害者加總可能超過 culprit 實際 CPU 時間,因此上限為其 on-CPU ms。
        Dictionary<ProcessIdentity, double> occupantMs = [];
        Dictionary<ProcessIdentity, double> lockMs = [];
        foreach (var ((victim, culprit), ticks) in _m.OccupantBlame)
            if (culprit.Pid != 0 && culprit != victim) occupantMs[culprit] = occupantMs.GetValueOrDefault(culprit) + Stats.TicksToMs(ticks);
        foreach (var ((victim, culprit), ticks) in _m.LockBlame)
            if (culprit.Pid != 0 && culprit != victim) lockMs[culprit] = lockMs.GetValueOrDefault(culprit) + Stats.TicksToMs(ticks);
        long span = _m.End - _m.Start;
        List<ProcessRow> rows = [];
        foreach (var g in _m.Threads.Values.Where(t => t.Pid != 0 && t.Pid != uint.MaxValue).GroupBy(t => t.ProcessIdentity))
        {
            double Sum(TState s) => g.Sum(t => Stats.TicksToMs(t.Time[(int)s]));
            double cpu = g.Sum(t => (double)t.OnCpu) / span / _m.Cores;
            double onCpuMs = g.Sum(t => Stats.TicksToMs(t.OnCpu));
            double runnable = Sum(TState.Runnable) + Sum(TState.Preempted), paging = Sum(TState.Paging), disk = Sum(TState.DiskIO),
                lck = Sum(TState.Lock), intr = Sum(TState.Interrupted), thr = Sum(TState.Throttled);
            double suffered = runnable + paging + disk + lck + intr + thr;
            double imp = Math.Min(occupantMs.GetValueOrDefault(g.Key), onCpuMs) + lockMs.GetValueOrDefault(g.Key);
            string role = imp > suffered * 1.5 && imp > 100 ? "疑似延誤他人" : suffered > imp * 1.5 && suffered > 100 ? "受延誤" : imp + suffered > 100 ? "兩者" : "";
            long processTime = g.Key.StartTicks == long.MinValue ? _m.Start : g.Key.StartTicks;
            ProfileProcessStats? profile = profileStats.GetValueOrDefault(g.Key);
            rows.Add(new(_id.ProcessName(g.Key.Pid, processTime), g.Key.Pid,
                cpu * 100, imp, suffered, runnable, paging, disk, lck, intr, thr, role,
                Sum(TState.Running) / (_dur * 1000 * _m.Cores) * 100,
                profile?.Samples ?? 0, profile?.EstimatedCpuPercent ?? double.NaN, profile?.GraphId));
        }
        return [.. rows.OrderByDescending(r => Math.Max(r.ImposedMs, r.SufferedMs) + r.CpuPercent * _dur * 10).Take(30)];
    }

    // [分類] Evidence | 資料: Profile 樣本及其 stack-walk | 分母: profile 樣本數 | 判讀: 樣本比例是 CPU 熱點線索,不是完整 call count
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

    // [分類] RED-Duration | 資料: ProcessStart、ImageLoad 與首個 Present | 分母: 有首個 Present 的行程啟動數 | 判讀: Present 是首幀代理,缺少時標未觀測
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

    // [分類] Unknown | 資料: provider 啟用狀態、事件數與 payload 樣本 | 分母: 此次擷取 | 判讀: 零事件不代表未啟用
    private List<ProviderValidationRow> BuildProviderValidation(ProfileBuildResult profiles)
    {
            List<ProviderValidationRow> rows = [];

            void Add(string name, bool configuredEnabled, int events, int payloads, string detail,
                bool zeroEventsAreNormal = true)
            {
                MeasurementAssessment assessment = MeasurementAssessment.Provider(
                    _t.MonitoringSelectionKnown, configuredEnabled, events, payloads, zeroEventsAreNormal);
                string status = assessment.State switch
                {
                    MeasurementState.Ok when events > 0 => "有 payload 樣本",
                    MeasurementState.Ok => "已啟用、期間未觸發",
                    MeasurementState.Insufficient => "有事件、未解出 payload",
                    MeasurementState.Abnormal => "擷取設定不一致",
                    _ => assessment.Reason,
                };
                rows.Add(new(name, status, events, payloads, detail, assessment.State, assessment.Reason));
            }

            Add("Kernel CSwitch/ReadyThread", _t.KernelCpuMonitoringEnabled, _t.Switches.Count + _t.Readies.Count,
                _t.Switches.Count(s => s.OldTid != 0 || s.NewTid != 0) + _t.Readies.Count(r => r.Tid != 0),
                $"CSwitch {_t.Switches.Count}; ReadyThread {_t.Readies.Count}");
            Add("Kernel DPC/ISR", _t.KernelCpuMonitoringEnabled, _t.Interrupts.Count, _t.Interrupts.Count(i => i.Routine != 0),
                $"valid interval {_t.Interrupts.Count(i => i.End >= i.Start)}; invalid {_t.InvalidInterrupts}");
            Add("Kernel DiskIO", _t.DiskMonitoringEnabled, _t.Disk.Count, _t.Disk.Count(d => d.Size > 0 || d.IssuingTid != 0),
                $"issuing TID {_t.Disk.Count(d => d.IssuingTid != 0)}; raw IRP flag 0x4 set {_t.Disk.Count(d => (d.IrpFlags & 4) != 0)}");
            Add("Kernel TcpIp", _t.NetworkMonitoringEnabled, _t.Net.Count + _t.NetControl.Count,
                _t.Net.Count(n => n.Size > 0) + _t.NetControl.Count,
                $"transfer {_t.Net.Count}; control {_t.NetControl.Count}");
            Add("Winsock AFD", _t.NetworkIoMonitoringEnabled,
                Dev(DeviceSource.WinsockAfd).Count(),
                Dev(DeviceSource.WinsockAfd).Count(e => e.Fields.Count > 0),
                $"event IDs {string.Join(",", Dev(DeviceSource.WinsockAfd).Select(e => e.EventId).Distinct().Order())}; " +
                $"tasks {string.Join(",", Dev(DeviceSource.WinsockAfd).Select(e => e.Task).Distinct().Order())}");
            Add(".NET ThreadPoolIO", _t.NetworkIoMonitoringEnabled,
                Dev(DeviceSource.DotNetThreadPool).Count(),
                Dev(DeviceSource.DotNetThreadPool).Count(e => e.Fields.Count > 0),
                $"event IDs {string.Join(",", Dev(DeviceSource.DotNetThreadPool).Select(e => e.EventId).Distinct().Order())}; " +
                $"tasks {string.Join(",", Dev(DeviceSource.DotNetThreadPool).Select(e => e.Task).Distinct().Order())}");
            Add("Kernel Memory / HardFault", _t.MemoryMonitoringEnabled, _t.Memory.Count + _t.HardFaults.Count,
                _t.Memory.Count(m => m.AvailablePages > 0) + _t.HardFaults.Count(f => f.End >= f.Start),
                $"MemInfo {_t.Memory.Count}; HardFault {_t.HardFaults.Count}");
            Add("Kernel Memory WorkingSet", _t.MemoryMonitoringEnabled,
                _t.WorkingSetSnapshots.Count,
                _t.WorkingSetSnapshots.Sum(snapshot => snapshot.Processes.Count),
                $"snapshots {_t.WorkingSetSnapshots.Count}; process samples {_t.WorkingSetSnapshots.Sum(snapshot => snapshot.Processes.Count)}");
            int processMemorySnapshots = _t.CaptureMetadata?.ProcessMemory?.Count ?? 0;
            Add("Live ProcessMemory snapshot (OS API)", processMemorySnapshots > 0,
                processMemorySnapshots,
                _t.CaptureMetadata?.ProcessMemory?.Sum(snapshot => snapshot.Processes.Count) ?? 0,
                $"snapshots {processMemorySnapshots}; skipped processes {_t.CaptureMetadata?.ProcessMemory?.Sum(snapshot => snapshot.SkippedProcesses) ?? 0}",
                zeroEventsAreNormal: false);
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
                (_t.Gpu?.DmaPackets.Count ?? 0) + (_t.Gpu?.EngineExecutions.Count ?? 0) +
                    (_t.Gpu?.PerformanceSamples.Count ?? 0) + _t.DeviceEvents.Count(e => e.Source == DeviceSource.Gpu),
                (_t.Gpu?.DmaPackets.Count ?? 0) + (_t.Gpu?.EngineExecutions.Count ?? 0) +
                    (_t.Gpu?.PerformanceSamples.Count ?? 0) + _t.DeviceEvents.Count(e => e.Source == DeviceSource.Gpu && e.Fields.Count > 0),
                $"DMA {_t.Gpu?.DmaPackets.Count ?? 0}; engine {_t.Gpu?.EngineExecutions.Count ?? 0}; " +
                $"performance {_t.Gpu?.PerformanceSamples.Count ?? 0}; TDR events {_t.DeviceEvents.Count(e => e.Source == DeviceSource.Gpu)}");
            Add("DWM frame/composition", _t.DwmMonitoringEnabled,
                _t.DeviceEvents.Count(e => e.Source == DeviceSource.Dwm),
                _t.DeviceEvents.Count(e => e.Source == DeviceSource.Dwm && e.Fields.Count > 0),
                $"event IDs {string.Join(",", _t.DeviceEvents.Where(e => e.Source == DeviceSource.Dwm).Select(e => e.EventId).Distinct().Order())}; frame {_t.DeviceEvents.Count(e => e.Source == DeviceSource.Dwm && e.EventId == 1)}; inconsistency {_t.DeviceEvents.Count(e => e.Source == DeviceSource.Dwm && e.EventId == 24)}; output flips {_t.DeviceEvents.Count(e => e.Source == DeviceSource.Dwm && e.EventId is 467 or 468 or 476)}");
            Add("USB stack", _t.UsbMonitoringEnabled,
                _t.Usb is { } usb ? usb.Transfers.Count + usb.Errors.Count + usb.Devices.Count : 0,
                _t.Usb is { } u ? u.Transfers.Count + u.Errors.Count + u.Devices.Count(d => d.HardwareId.Length > 0) : 0,
                _t.Usb is { } data ? $"devices {data.Devices.Count}; transfers {data.Transfers.Count}; errors {data.Errors.Count}" : "USB parser returned no data source");
            int cameraEvents = _t.Usb is { } cameraData
                ? cameraData.VideoFrames.Count + cameraData.VideoDeviceEvents.Count + cameraData.CameraDevices.Count +
                  cameraData.CameraStreams.Count + cameraData.CaptureStatistics.Count + cameraData.MediaTypeChanges.Count
                : 0;
            Add("USBVideo + MF-FrameServer", _t.CameraMonitoringEnabled, cameraEvents, cameraEvents,
                _t.Usb is { } camera ? $"devices {camera.CameraDevices.Count}; streams {camera.CameraStreams.Count}; frames {camera.VideoFrames.Count}; statistics {camera.CaptureStatistics.Count}" : "camera parser returned no data source",
                zeroEventsAreNormal: false);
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
                $"event IDs {string.Join(",", _t.DeviceEvents.Where(e => e.Source == DeviceSource.Audio).Select(e => e.EventId).Distinct().Order())}",
                zeroEventsAreNormal: false);
            Add("Win32k UI", _t.Win32kMonitoringEnabled,
                _t.DeviceEvents.Count(e => e.Source == DeviceSource.Win32k),
                _t.DeviceEvents.Count(e => e.Source == DeviceSource.Win32k && e.Fields.ContainsKey("DelayTimeMs")),
                $"DelayTimeMs {_t.DeviceEvents.Count(e => e.Source == DeviceSource.Win32k && e.Fields.ContainsKey("DelayTimeMs"))}");
            Add("WMI Activity", _t.WmiMonitoringEnabled, _t.Wmi.Count, _t.Wmi.Count(w => w.Operation.Length > 0),
                $"operations {_t.Wmi.Select(w => w.Operation).Distinct().Count()}; 11/13/5858 {Dev(DeviceSource.Wmi).Count(e => e.EventId == ErrorProviders.WmiStart)}/{Dev(DeviceSource.Wmi).Count(e => e.EventId == ErrorProviders.WmiStop)}/{Dev(DeviceSource.Wmi).Count(e => e.EventId == ErrorProviders.WmiClientError)}");
            void AddManifest(string name, bool enabled, DeviceSource source, string key)
            {
                List<DeviceEventRec> events = [.. Dev(source)];
                Add(name, enabled, events.Count, events.Count(e => key.Length == 0 ? e.Fields.Count > 0 : e.Get(key).Length > 0),
                    $"event IDs {string.Join(",", events.Select(e => e.EventId).Distinct().Order())}");
            }
            AddManifest("WHEA-Logger", _t.WheaMonitoringEnabled, DeviceSource.Whea, "");
            AddManifest("StorPort(Warning 以上)", _t.StorPortMonitoringEnabled, DeviceSource.StorPort, "");
            AddManifest("Resource-Exhaustion-Detector", _t.ResourceExhaustionMonitoringEnabled, DeviceSource.ResourceExhaustion, "");
            AddManifest("TCPIP ConnectPath", _t.TcpipConnectMonitoringEnabled, DeviceSource.Tcpip, "Tcb");
            Add("CPU Power/Frequency/Thermal", _t.PowerMonitoringEnabled, _t.Frequency.Count + _t.Power.Count,
                _t.Frequency.Count(f => f.FreqPercent > 0) + _t.Power.Count(p => p.Text.Length > 0),
                $"frequency {_t.Frequency.Count}; power/thermal {_t.Power.Count}");
            List<DeviceEventRec> processorPower = [.. _t.DeviceEvents.Where(e => e.Source == DeviceSource.ProcessorPower)];
            Add("Processor-Power idle/core parking", _t.ProcessorIdleParkingMonitoringEnabled,
                processorPower.Count, processorPower.Count(e => e.Fields.Count > 0),
                $"ParkCore/SoftParked {CountCoreParkingTransitions(parked: true)}; " +
                $"UnparkCore/SoftUnparked {CountCoreParkingTransitions(parked: false)}; " +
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

    private (List<CStateResidencyRow> Rows, double? WindowSeconds, int CoreCount) BuildCStateResidency()
    {
        if (_t.Metadata.EventsLost > 0 || _t.Metadata.BuffersLost > 0 || _t.ProcessorIdleAccountingDecodeFailures > 0)
            return ([], null, 0);

        Dictionary<int, decimal> stateTicks = [];
        List<double> windows = [];
        int coreCount = 0;
        foreach (var core in _t.ProcessorIdleSnapshots.GroupBy(s => (s.Group, s.Number)))
        {
            ProcessorIdleSnapshot[] snapshots = [.. core.OrderBy(s => s.Time)];
            if (snapshots.Length < 2) continue;
            ProcessorIdleSnapshot first = snapshots[0], last = snapshots[^1];
            long elapsed = last.Time - first.Time;
            if (elapsed <= 0 || first.ResetCount != last.ResetCount || first.StartTime != last.StartTime ||
                first.Version != last.Version || first.StateTimes.Length != last.StateTimes.Length)
                continue;

            ulong[] deltas = new ulong[first.StateTimes.Length];
            decimal total = 0;
            bool valid = true;
            for (int i = 0; i < deltas.Length; i++)
            {
                if (last.StateTimes[i] < first.StateTimes[i])
                {
                    valid = false;
                    break;
                }
                deltas[i] = last.StateTimes[i] - first.StateTimes[i];
                total += deltas[i];
            }

            long tolerance = Math.Max(TimeSpan.TicksPerMillisecond * 50, elapsed / 20);
            if (!valid || total > (decimal)elapsed + tolerance) continue;

            for (int i = 0; i < deltas.Length; i++)
                stateTicks[i] = stateTicks.GetValueOrDefault(i) + deltas[i];
            windows.Add(elapsed / (double)TimeSpan.TicksPerSecond);
            coreCount++;
        }

        decimal totalTicks = stateTicks.Values.Sum();
        if (coreCount == 0 || totalTicks <= 0)
            return ([], windows.Count > 0 ? windows.Average() : null, coreCount);

        List<CStateResidencyRow> rows = [.. stateTicks
            .Where(s => s.Value > 0)
            .OrderBy(s => s.Key)
            .Select(s => new CStateResidencyRow(s.Key, (double)s.Value / TimeSpan.TicksPerMillisecond,
                (double)((decimal)s.Value * 100 / totalTicks), coreCount))];
        return (rows, windows.Average(), coreCount);
    }

    private List<CoreParkingSpan> CoreParkingSpans => _coreParkingSpans ??= BuildCoreParkingSpans();

    private List<CoreParkingSpan> BuildCoreParkingSpans()
    {
        DeviceEventRec[] events = [.. _t.DeviceEvents
            .Where(e => e.Source == DeviceSource.ProcessorPower && e.EventId is 14 or 15 or 138)
            .OrderBy(e => e.Time)];
        // Event 14 v1 can duplicate event 138's soft-state transition for the same core and timestamp.
        HashSet<(long Time, int Group, int Core)> softParks = [];
        HashSet<(long Time, int Group, int Core)> softUnparks = [];
        foreach (DeviceEventRec e in events.Where(e => e.EventId == 138 &&
                     bool.TryParse(e.Get("SoftParked"), out bool parked)))
            if (TryProcessorPowerCore(e, out int group, out int core))
            {
                if (bool.TryParse(e.Get("SoftParked"), out bool parked) && parked)
                    softParks.Add((e.Time, group, core));
                else
                    softUnparks.Add((e.Time, group, core));
            }

        Dictionary<(int Group, int Core, string Mode), (bool Parked, long Since)> states = [];
        List<CoreParkingSpan> spans = [];
        void Transition(int group, int core, string mode, bool parked, long time)
        {
            var key = (group, core, mode);
            if (!states.TryGetValue(key, out var state))
            {
                states[key] = (parked, time);
                return;
            }
            if (state.Parked == parked) return;
            if (state.Parked && time > state.Since)
                spans.Add(new(state.Since, time, group, core, mode, true));
            states[key] = (parked, time);
        }

        foreach (DeviceEventRec e in events)
        {
            if (!TryProcessorPowerCore(e, out int group, out int core)) continue;
            if (e.EventId == 138)
            {
                if (bool.TryParse(e.Get("SoftParked"), out bool softParked))
                    Transition(group, core, "soft", softParked, e.Time);
            }
            else if (e.EventId == 14)
            {
                if (bool.TryParse(e.Get("SoftParked"), out bool softParked) && softParked)
                {
                    if (!softParks.Contains((e.Time, group, core)))
                        Transition(group, core, "soft", true, e.Time);
                }
                else
                    Transition(group, core, "hard", true, e.Time);
            }
            else if (!softUnparks.Contains((e.Time, group, core)))
            {
                string mode = states.TryGetValue((group, core, "soft"), out var softState) && softState.Parked
                    ? "soft" : "hard";
                Transition(group, core, mode, false, e.Time);
            }
        }

        foreach (var (key, state) in states)
            if (state.Parked && _t.End > state.Since)
                spans.Add(new(state.Since, _t.End, key.Group, key.Core, key.Mode, false));
        return [.. spans.OrderBy(s => s.Start).ThenBy(s => s.Group).ThenBy(s => s.Core).ThenBy(s => s.Mode)];
    }

    private List<CoreParkingIntervalRow> BuildCoreParkingIntervalRows() =>
        [.. CoreParkingSpans.Select(s => new CoreParkingIntervalRow(s.Group, s.Core, s.Mode,
            Sec(s.Start), Sec(s.End), Stats.TicksToMs(s.End - s.Start), s.EndObserved))];

    private int CountCoreParkingTransitions(bool parked)
    {
        DeviceEventRec[] events = [.. _t.DeviceEvents.Where(e =>
            e.Source == DeviceSource.ProcessorPower && e.EventId is 14 or 15 or 138)];
        HashSet<(long Time, int Group, int Core)> softParks = [];
        HashSet<(long Time, int Group, int Core)> softUnparks = [];
        foreach (DeviceEventRec e in events.Where(e => e.EventId == 138 &&
                     bool.TryParse(e.Get("SoftParked"), out _)))
            if (TryProcessorPowerCore(e, out int group, out int core))
            {
                if (bool.TryParse(e.Get("SoftParked"), out bool state) && state)
                    softParks.Add((e.Time, group, core));
                else
                    softUnparks.Add((e.Time, group, core));
            }

        return events.Count(e =>
        {
            if (e.EventId == 138)
                return bool.TryParse(e.Get("SoftParked"), out bool state) && state == parked;
            if (e.EventId == 14)
            {
                if (!parked) return false;
                if (!bool.TryParse(e.Get("SoftParked"), out bool soft) || !soft) return true;
                return !TryProcessorPowerCore(e, out int softGroup, out int softCore) ||
                    !softParks.Contains((e.Time, softGroup, softCore));
            }
            return !parked && (!TryProcessorPowerCore(e, out int unparkGroup, out int unparkCore) ||
                !softUnparks.Contains((e.Time, unparkGroup, unparkCore)));
        });
    }

    private static bool TryProcessorPowerCore(DeviceEventRec e, out int group, out int core)
    {
        group = core = 0;
        if (!TryUInt(e.Get("Group"), out uint parsedGroup) || parsedGroup > ushort.MaxValue ||
            !TryUInt(e.Get("Number"), out uint parsedCore) || parsedCore > byte.MaxValue)
            return false;
        group = (int)parsedGroup;
        core = (int)parsedCore;
        return true;
    }

    private static bool TryUInt(string text, out uint value)
    {
        if (uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return true;
        return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            uint.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }

    private bool IsDuplicateProcessorPowerParkingEvent(DeviceEventRec e)
    {
        if (e.Source != DeviceSource.ProcessorPower || e.EventId is not (14 or 15) ||
            !TryProcessorPowerCore(e, out int group, out int core))
            return false;
        bool expectedSoftParked;
        if (e.EventId == 14)
        {
            if (!bool.TryParse(e.Get("SoftParked"), out bool softParked) || !softParked) return false;
            expectedSoftParked = true;
        }
        else
        {
            expectedSoftParked = false;
        }
        return _t.DeviceEvents.Any(other => other.Source == DeviceSource.ProcessorPower &&
            other.EventId == 138 && other.Time == e.Time &&
            bool.TryParse(other.Get("SoftParked"), out bool softParked) && softParked == expectedSoftParked &&
            TryProcessorPowerCore(other, out int otherGroup, out int otherCore) &&
            otherGroup == group && otherCore == core);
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
        foreach (DeviceEventRec e in _t.DeviceEvents.Where(e => e.Source is not
                     (DeviceSource.Audio or DeviceSource.Wmi or DeviceSource.WinsockAfd or DeviceSource.DotNetThreadPool) &&
                     (e.Source != DeviceSource.Tcpip || ErrorProviders.TcpConnectFailureIds.Contains(e.EventId)) &&
                     !IsDuplicateProcessorPowerParkingEvent(e) &&
                     (e.Source == DeviceSource.ProcessorPower ? e.EventId is 14 or 15 or 138
                         : e.Source != DeviceSource.PnP || PnPFailureIds.Contains(e.EventId)
                             || PnPSurpriseRemovalIds.Contains(e.EventId) || PnPWatchdogIds.Contains(e.EventId))))
            markers.Add(new(Sec(e.Time), e.Source switch
            {
                DeviceSource.Gpu => "GPU TDR",
                DeviceSource.Wlan => "Wi-Fi",
                DeviceSource.ProcessorPower => e.EventId == 14 || e.EventId == 138 && bool.TryParse(e.Get("SoftParked"), out bool parked) && parked
                    ? "CPU 核心停放" : "CPU 核心解除停放",
                DeviceSource.Whea => "WHEA 硬體錯誤",
                DeviceSource.StorPort => "儲存錯誤",
                DeviceSource.ResourceExhaustion => "虛擬記憶體不足",
                DeviceSource.Tcpip => "TCP 連線失敗",
                _ => "PnP",
            }, $"{e.EventId} {e.Task}"));
        foreach (NetCtlRec r in _t.NetControl.Where(r => r.Kind == TcpIpControlKind.Retransmit).Take(300))
            markers.Add(new(Sec(r.Time), "TCP 重傳", $"{P(r.Pid)} → {r.RemotePort}"));
        return markers;
    }

    // [分類] TSA-State / Evidence | 資料: Waiting 與 switch-in 堆疊模組 | 分母: Waiting 區間 ticks | 判讀: 模組分類是等待類別啟發式,不是因果證明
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
                // 收集整條 resume stack 上所有可分類模組;多類別互相衝突時不硬選第一個命中,歸為未知。
                List<(string Category, string Module)> matches = [];
                foreach (StackRec stack in candidates)
                    foreach (ulong address in stack.Addresses)
                    {
                        string? module = _mods.Resolve(address, stack.Pid);
                        if (module is null) continue;
                        if (ClassifyOffCpuModule(module) is { } kind)
                            matches.Add((kind, Path.GetFileName(module)));
                    }

                string[] distinct = matches.Select(m => m.Category).Distinct(StringComparer.Ordinal).ToArray();
                if (distinct.Length == 1)
                {
                    category = distinct[0];
                    matched[category]++;
                    Dictionary<string, int> countsByModule = modules[category];
                    foreach (string moduleName in matches.Select(m => m.Module).Distinct(StringComparer.OrdinalIgnoreCase))
                        countsByModule[moduleName] = countsByModule.GetValueOrDefault(moduleName) + 1;
                }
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

    // [分類] Evidence | 資料: KWAIT_REASON WrQueue 的執行緒等待區間 | 分母: 無(逐段累積) | 判讀: 可能包含 IOCP,不是 IOCP 專屬佇列深度或 backlog
    private List<KernelQueueWaitRow> BuildKernelQueueWaitReport()
    {
        return [.. _m.KernelQueueWaits
            .GroupBy(wait => new ProcessIdentity(wait.Identity.Pid, wait.Identity.ProcessStartTicks))
            .Select(group =>
            {
                double[] durations = Stats.Sorted(group.Select(wait => Stats.TicksToMs(wait.End - wait.Start)));
                return new KernelQueueWaitRow(
                    P(group.Key), group.Key.Pid, group.Select(wait => wait.Tid).Distinct().Count(),
                    durations.Length, durations.Sum(),
                    Stats.Percentile(durations, 95), durations.Length > 0 ? durations[^1] : 0);
            })
            .OrderByDescending(row => row.TotalMs)];
    }

    // [分類] Evidence | 資料: USB URB endpoint 傳輸標頭 | 分母: ETL 擷取秒數 | 判讀: 裝置流量代理，不解碼 HID 動作/音訊內容或宣稱 bus utilization
    private List<UsbEndpointActivityRow> BuildUsbEndpointActivityReport()
    {
        if (_t.Usb is not { } usb) return [];
        Dictionary<ulong, UsbDeviceRecord> devices = usb.Devices.ToDictionary(d => d.Handle);
        Dictionary<(ulong Device, ulong Pipe), List<UsbTransferRecord>> transfers = usb.Transfers
            .GroupBy(t => (t.DeviceHandle, t.PipeHandle))
            .ToDictionary(g => g.Key, g => g.ToList());
        List<UsbEndpointActivityRow> rows = [];

        foreach (UsbDeviceRecord device in usb.Devices.Where(d => !d.IsRootHub))
        {
            UsbEndpointTransferSummary[] endpoints = [.. usb.EndpointSummaries.Where(s => s.DeviceHandle == device.Handle)];
            if (endpoints.Length == 0)
            {
                rows.Add(new(UsbDeviceName(device), device.HardwareId, device.PortPath, UsbDeviceClass(device.DeviceClass),
                    "—", "—", "—", 0, 0, 0, 0, null));
                continue;
            }

            foreach (UsbEndpointTransferSummary endpoint in endpoints)
            {
                transfers.TryGetValue((device.Handle, endpoint.PipeHandle), out List<UsbTransferRecord>? samples);
                double[] durations = Stats.Sorted((samples ?? []).Where(t => t.Duration is not null &&
                        t.TransferType != UsbTransferType.Interrupt)
                    .Select(t => t.Duration!.Value.TotalMilliseconds));
                rows.Add(new(
                    UsbDeviceName(device), device.HardwareId, device.PortPath, UsbDeviceClass(device.DeviceClass),
                    endpoint.EndpointAddress is { } address ? $"0x{address:X2}" : "—",
                    endpoint.TransferType.ToString(), endpoint.Direction.ToString(), endpoint.TransferCount,
                    endpoint.TotalBytes, endpoint.TotalBytes / _dur, endpoint.FailedTransferCount,
                    durations.Length == 0 ? null : Stats.Percentile(durations, 95)));
            }
        }

        foreach (UsbEndpointTransferSummary endpoint in usb.EndpointSummaries.Where(s => !devices.ContainsKey(s.DeviceHandle)))
        {
            double[] durations = Stats.Sorted(usb.Transfers.Where(t =>
                    t.DeviceHandle == endpoint.DeviceHandle && t.PipeHandle == endpoint.PipeHandle &&
                    t.Duration is not null && t.TransferType != UsbTransferType.Interrupt)
                .Select(t => t.Duration!.Value.TotalMilliseconds));
            rows.Add(new($"USB 0x{endpoint.DeviceHandle:X}", "", "", "未知",
                endpoint.EndpointAddress is { } address ? $"0x{address:X2}" : "—",
                endpoint.TransferType.ToString(), endpoint.Direction.ToString(), endpoint.TransferCount,
                endpoint.TotalBytes, endpoint.TotalBytes / _dur, endpoint.FailedTransferCount,
                durations.Length == 0 ? null : Stats.Percentile(durations, 95)));
        }

        return [.. rows.OrderByDescending(row => row.BytesTransferred).ThenBy(row => row.Device, StringComparer.OrdinalIgnoreCase)];
    }

    // [分類] Evidence | 資料: USBVideo UVC frame + MF-FrameServer stream/capture statistics | 分母: stream sample 與觀測時間 | 判讀: 活動相關，不代表影像內容或掉幀成因
    private List<CameraStreamActivityRow> BuildCameraStreamActivityReport()
    {
        if (_t.Usb is not { } usb) return [];
        List<CameraStreamActivityRow> rows = [];
        HashSet<(string Link, uint Stream)> matched = [];

        foreach (CameraDeviceRecord camera in usb.CameraDevices)
        {
            UsbDeviceRecord? usbDevice = camera.UsbDeviceHandle is { } handle
                ? usb.Devices.FirstOrDefault(d => d.Handle == handle)
                : null;
            var snapshots = usb.CaptureStatistics
                .Where(s => string.Equals(s.SymbolicLink, camera.SymbolicLink, StringComparison.OrdinalIgnoreCase))
                .GroupBy(s => s.StreamId)
                .Select(g => g.MaxBy(s => s.Timestamp)!)
                .ToList();
            if (snapshots.Count == 0)
            {
                rows.Add(new(UsbDeviceName(usbDevice, camera.VendorId, camera.ProductId), CameraHardwareId(camera),
                    camera.SymbolicLink, null, 0, 0, null, null, null, null));
                continue;
            }

            foreach (CameraCaptureStatisticsRecord snapshot in snapshots)
            {
                matched.Add((camera.SymbolicLink, snapshot.StreamId));
                CameraStreamRecord? stream = usb.CameraStreams.FirstOrDefault(s => s.StreamId == snapshot.StreamId);
                rows.Add(new(
                    UsbDeviceName(usbDevice, camera.VendorId, camera.ProductId), CameraHardwareId(camera),
                    camera.SymbolicLink, snapshot.StreamId, stream?.SampleCount ?? 0,
                    stream?.AverageFramesPerSecond ?? 0, snapshot.Requests, snapshot.Input, snapshot.Output, snapshot.Dropped));
            }
        }

        foreach (CameraStreamRecord stream in usb.CameraStreams.Where(s =>
                     !matched.Any(m => m.Stream == s.StreamId)))
            rows.Add(new("未配對相機串流", "", "", stream.StreamId, stream.SampleCount,
                stream.AverageFramesPerSecond, null, null, null, null));
        return [.. rows.OrderByDescending(row => row.Samples)];
    }

    private List<DisplayMonitorRow> BuildDisplayMonitorReport()
    {
        if (_t.CaptureMetadata?.Displays is not { Count: > 0 } displays) return [];
        return [.. displays.Select(display =>
        {
            GpuAdapterRecord? adapter = _t.Gpu?.Adapters.FirstOrDefault(a => a.Luid == display.AdapterLuid);
            return new DisplayMonitorRow(display.Source, display.FriendlyName, display.OutputTechnology,
                display.Width, display.Height, display.RefreshHz, display.PositionX, display.PositionY,
                display.Primary, unchecked((ulong)display.AdapterLuid).ToString("X16", CultureInfo.InvariantCulture),
                adapter?.Name, display.DevicePath);
        })];
    }

    private List<GpuEngineActivityRow> BuildGpuEngineActivityReport()
    {
        if (_t.Gpu is not { } gpu || gpu.EngineExecutions.Count == 0) return [];
        Dictionary<(int Adapter, uint Node), GpuEngineUtilization> utilization = gpu
            .GetEngineUtilization(new DateTime(_t.Start), new DateTime(_t.End))
            .ToDictionary(item => (item.AdapterId, item.NodeOrdinal));
        return [.. gpu.EngineExecutions.GroupBy(execution => (execution.AdapterId, execution.NodeOrdinal))
            .Select(group =>
            {
                GpuAdapterRecord? adapter = gpu.Adapters.FirstOrDefault(a => a.AdapterId == group.Key.AdapterId);
                GpuNodeRecord? node = gpu.Nodes.FirstOrDefault(n =>
                    n.AdapterId == group.Key.AdapterId && n.NodeOrdinal == group.Key.NodeOrdinal);
                GpuEngineUtilization? usage = utilization.GetValueOrDefault(group.Key);
                return new GpuEngineActivityRow(group.Key.AdapterId, adapter?.Name ?? $"Adapter {group.Key.AdapterId}",
                    adapter is null ? "—" : unchecked((ulong)adapter.Luid).ToString("X16", CultureInfo.InvariantCulture),
                    group.Key.NodeOrdinal, node?.DisplayName ?? $"Node {group.Key.NodeOrdinal}",
                    usage?.Utilization * 100 ?? 0, usage?.BusyTime.TotalMilliseconds ?? 0,
                    group.Count(), group.Count(execution => execution.CompleteTime is null));
            })
            .OrderByDescending(row => row.BusyMs)];
    }

    private List<GpuProcessActivityRow> BuildGpuProcessActivityReport()
    {
        if (_t.Gpu is not { } gpu) return [];
        var submissions = gpu.DmaPackets.Where(packet => packet.SubmittingProcessId is not null)
            .GroupBy(packet =>
            {
                uint pid = packet.SubmittingProcessId!.Value;
                long time = packet.SoftwareSubmitTime.Ticks;
                string processName = _id.ProcessName(pid, time);
                ProcessIdentity process = processName == "(unknown)"
                    ? new(pid, long.MinValue)
                    : _id.Process(pid, time);
                return (Process: process, ProcessName: processName, Pid: pid, packet.AdapterId, packet.NodeId);
            });
        return [.. submissions.Select(group =>
        {
            GpuAdapterRecord? adapter = gpu.Adapters.FirstOrDefault(a => a.AdapterId == group.Key.AdapterId);
            GpuNodeRecord? node = gpu.Nodes.FirstOrDefault(n =>
                n.AdapterId == group.Key.AdapterId && n.NodeId == group.Key.NodeId);
            long processTime = group.Key.Process.StartTicks == long.MinValue
                ? group.Min(packet => packet.SoftwareSubmitTime.Ticks)
                : group.Key.Process.StartTicks;
            double[] softwareQueue = Stats.Sorted(group.Select(packet => packet.SoftwareQueueDuration.TotalMilliseconds));
            double[] hardwareQueue = Stats.Sorted(group.Select(packet => packet.HardwareQueueDuration.TotalMilliseconds));
            return new GpuProcessActivityRow(
                group.Key.ProcessName == "(unknown)" ? $"(unknown) ({group.Key.Pid})" : _id.Label(group.Key.Pid, processTime),
                group.Key.Pid, group.Key.AdapterId,
                adapter?.Name ?? $"Adapter {group.Key.AdapterId}", (uint)group.Key.NodeId,
                node?.DisplayName ?? $"Node {group.Key.NodeId}", group.Count(), group.Count(packet => packet.IsPresent),
                group.Sum(packet => packet.ExecutionDuration.TotalMilliseconds),
                Stats.Percentile(softwareQueue, 95), Stats.Percentile(hardwareQueue, 95));
        }).OrderByDescending(row => row.ExecutionMs)];
    }

    private List<GpuProcessMemoryRow> BuildGpuProcessMemoryReport()
    {
        if (_t.Gpu is not { } gpu || gpu.ProcessMemoryUsageChanges.Count == 0) return [];
        return [.. gpu.ProcessMemoryUsageChanges
            .GroupBy(change => (change.AdapterId, change.ProcessId, change.PhysicalAdapterIndex, change.SegmentGroup))
            .Select(group =>
            {
                GpuProcessMemoryUsageChange latest = group.MaxBy(change => change.Timestamp)!;
                GpuAdapterRecord? adapter = gpu.Adapters.FirstOrDefault(a => a.AdapterId == group.Key.AdapterId);
                ProcessIdentity process = _id.Process(latest.ProcessId, latest.Timestamp.Ticks);
                return new GpuProcessMemoryRow(
                    _id.Label(process.Pid, process.StartTicks == long.MinValue ? latest.Timestamp.Ticks : process.StartTicks),
                    process.Pid, group.Key.AdapterId, adapter?.Name ?? $"Adapter {group.Key.AdapterId}",
                    group.Key.PhysicalAdapterIndex, group.Key.SegmentGroup.ToString(),
                    latest.NewUsageBytes, group.Count());
            })
            .OrderByDescending(row => row.LastReportedBytes)];
    }

    private DwmFrameSummary BuildDwmFrameSummary()
    {
        DeviceEventRec[] events = [.. _t.DeviceEvents.Where(e => e.Source == DeviceSource.Dwm)];
        DeviceEventRec[] frames = [.. events.Where(e => e.EventId == 1)];
        List<DwmFrameSampleRow> samples = [.. frames.Select(e => new DwmFrameSampleRow(
            (e.Time - _m.Start) / (double)TimeSpan.TicksPerSecond,
            e.Pid,
            GetUnsignedField(e, "cFrame"),
            ToUInt32(GetUnsignedField(e, "cRefreshesPerFrame")),
            GetBooleanField(e, "fRendered"),
            GetBooleanField(e, "fPresented"),
            GetBooleanField(e, "fConfirmed"),
            GetUnsignedField(e, "tVBlankLatency"),
            GetUnsignedField(e, "tBudget"),
            GetUnsignedField(e, "tGlitch")))];
        DeviceEventRec[] fpsEvents = [.. events.Where(e => e.EventId == 246)
            .OrderBy(e => e.Time)];
        DeviceEventRec? latestFps = fpsEvents.LastOrDefault();
        uint maxMonitors = events.Where(e => e.EventId == 24)
            .Select(e => ToUInt32(GetUnsignedField(e, "cMonitors")))
            .Where(value => value is not null)
            .Select(value => value!.Value)
            .DefaultIfEmpty(0u)
            .Max();
        List<DwmOutputActivityRow> outputs = BuildDwmOutputActivity(events);
        List<DwmProviderEventRow> eventCounts = [.. events
            .GroupBy(e => (e.EventId, e.Opcode, e.Task))
            .Select(group => new DwmProviderEventRow(group.Key.EventId, group.Key.Opcode, group.Key.Task,
                group.Count(), group.Count(e => e.Fields.Count > 0),
                string.Join(", ", group.First().Fields.Keys.Order(StringComparer.Ordinal))))
            .OrderByDescending(row => row.Count)];
        List<DwmFrameCounterRow> frameCounters = BuildDwmFrameCounters(events);

        return new(
            samples.Count,
            samples.Count(sample => sample.Rendered == true),
            samples.Count(sample => sample.Presented == true),
            samples.Count(sample => sample.Confirmed == true),
            events.Count(e => e.EventId == 24),
            maxMonitors,
            latestFps is null ? null : ToUInt32(GetUnsignedField(latestFps, "FramePerSecond")),
            latestFps is null ? null : GetUnsignedField(latestFps, "CPUTimePerFrame"),
            samples,
            outputs,
            eventCounts,
            frameCounters);
    }

    private List<DwmFrameCounterRow> BuildDwmFrameCounters(IEnumerable<DeviceEventRec> events)
    {
        return [.. events.Where(e => e.EventId == 451)
            .Select(e => (Event: e, FrameId: GetUnsignedField(e, "FrameId")))
            .Where(item => item.FrameId is not null)
            .GroupBy(item => item.Event.Pid)
            .Select(group =>
            {
                var sequence = group.OrderBy(item => item.Event.Time).ToArray();
                List<double> perFrameIntervals = [];
                ulong frameAdvances = 0;
                int frameIdJumps = 0;
                for (int i = 1; i < sequence.Length; i++)
                {
                    ulong previous = sequence[i - 1].FrameId!.Value;
                    ulong current = sequence[i].FrameId!.Value;
                    if (current <= previous) continue;
                    ulong advance = current - previous;
                    frameAdvances += advance;
                    if (advance > 1) frameIdJumps++;
                    long elapsedTicks = sequence[i].Event.Time - sequence[i - 1].Event.Time;
                    if (elapsedTicks > 0)
                        perFrameIntervals.Add(Stats.TicksToMs(elapsedTicks) / advance);
                }
                double[] sortedIntervals = Stats.Sorted(perFrameIntervals);
                if (sortedIntervals.Length == 0) return null;
                long firstTime = sequence[0].Event.Time;
                long lastTime = sequence[^1].Event.Time;
                return new DwmFrameCounterRow(
                    _id.Label(group.Key, firstTime), group.Key, sequence.Length,
                    sequence[0].FrameId!.Value, sequence[^1].FrameId!.Value, frameAdvances, frameIdJumps,
                    Stats.Percentile(sortedIntervals, 50), Stats.Percentile(sortedIntervals, 95),
                    Stats.Percentile(sortedIntervals, 50) > 0 ? 1000 / Stats.Percentile(sortedIntervals, 50) : 0);
            })
            .Where(row => row is not null)
            .Select(row => row!)
            .OrderByDescending(row => row.Samples)];
    }

    private List<DwmOutputActivityRow> BuildDwmOutputActivity(IEnumerable<DeviceEventRec> events)
    {
        List<(DeviceEventRec Event, ulong Luid, uint Target, string Output)> mapped = [];
        foreach (DeviceEventRec e in events.Where(e => e.EventId is 467 or 468 or 476))
        {
            ulong? luid = GetUnsignedField(e, "displayAdapterLuid");
            uint? targetId = ToUInt32(GetUnsignedField(e, "vidPnTargetId"));
            if (luid is null || targetId is null) continue;
            DisplaySnapshot? display = _t.CaptureMetadata?.Displays?.FirstOrDefault(d =>
                unchecked((ulong)d.AdapterLuid) == luid.Value && d.TargetId == targetId.Value);
            mapped.Add((e, luid.Value, targetId.Value,
                display is null ? "未配對活動顯示器" : display.FriendlyName ?? display.Source));
        }

        return [.. mapped.GroupBy(item => (item.Output, item.Luid, item.Target, item.Event.EventId, item.Event.Task))
            .Select(group =>
            {
                ulong[] presentCounts = [.. group.Select(item => GetUnsignedField(item.Event, "presentCount"))
                    .Where(value => value is not null).Select(value => value!.Value)];
                int windows = group.Select(item => GetUnsignedField(item.Event, "hWnd"))
                    .Where(value => value is not null).Distinct().Count();
                return new DwmOutputActivityRow(
                    group.Key.Output,
                    group.Key.Luid.ToString("X16", CultureInfo.InvariantCulture),
                    group.Key.Target,
                    group.Key.EventId,
                    group.Key.Task,
                    group.Count(),
                    windows,
                    presentCounts.Length == 0 ? null : presentCounts.Min(),
                    presentCounts.Length == 0 ? null : presentCounts.Max());
            })
            .OrderByDescending(row => row.Events)];
    }

    private static ulong? GetUnsignedField(DeviceEventRec e, string field)
    {
        if (!e.Fields.TryGetValue(field, out string? raw) || string.IsNullOrWhiteSpace(raw)) return null;
        raw = raw.Trim();
        ulong hex;
        if (raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ulong.TryParse(raw.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hex)
                ? hex : null;
        if (ulong.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong number)) return number;
        return ulong.TryParse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hex) ? hex : null;
    }

    private static uint? ToUInt32(ulong? value) => value is <= uint.MaxValue ? (uint)value.Value : null;

    private static bool? GetBooleanField(DeviceEventRec e, string field)
    {
        if (!e.Fields.TryGetValue(field, out string? raw)) return null;
        if (bool.TryParse(raw, out bool value)) return value;
        return GetUnsignedField(e, field) is { } number ? number != 0 : null;
    }

    private List<DriverRow> BuildDeviceStackDriverReport()
    {
        static bool IsDeviceModule(string module)
        {
            string name = Path.GetFileName(module);
            return name.Equals("USBXHCI.SYS", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("UCX01000.SYS", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("USBHUB3.SYS", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("USBPORT.SYS", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("USBHUB.SYS", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("USBCCGP.SYS", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("USBVIDEO.SYS", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("USBAUDIO.SYS", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("USBAUDIO2.SYS", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("HIDUSB.SYS", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("HIDCLASS.SYS", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("MOUHID.SYS", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("MOUCLASS.SYS", StringComparison.OrdinalIgnoreCase);
        }

        return [.. _drivers.Where(d => IsDeviceModule(d.Module)).OrderByDescending(d => d.DpcMs + d.IsrMs)];
    }

    private static string UsbDeviceName(UsbDeviceRecord? device, ushort? vendorId = null, ushort? productId = null)
    {
        if (device is not null)
        {
            if (device.Description.Length > 0) return device.Description;
            if (device.HardwareId.Length > 0) return device.HardwareId;
        }
        return vendorId is { } vid && productId is { } pid
            ? $"VID_{vid:X4}&PID_{pid:X4}"
            : device is null ? "未知 USB 裝置" : $"USB 0x{device.Handle:X}";
    }

    private static string CameraHardwareId(CameraDeviceRecord camera) =>
        camera.VendorId is { } vid && camera.ProductId is { } pid ? $"VID_{vid:X4}&PID_{pid:X4}" : "";

    private static string UsbDeviceClass(byte? deviceClass) => deviceClass switch
    {
        0 => "依介面定義",
        1 => "Audio",
        3 => "HID",
        14 => "Video",
        { } value => $"Class 0x{value:X2}",
        null => "未知",
    };

    private ProcessIdentity FileIoProcess(in FileIOEventInfo e)
    {
        uint pid = e.OperationThreadId is > 0 and < uint.MaxValue and uint tid
            ? _id.Pid(tid, e.Timestamp.Ticks) : uint.MaxValue;
        return pid == uint.MaxValue ? new(pid, long.MinValue) : _id.Process(pid, e.Timestamp.Ticks);
    }

    private static string? FileIoPath(in FileIOEventInfo e) =>
        e.ResolvedFileName ?? (e.Opcode is 0 or 32 or 35 or 36 ? e.FileName : null);

    // [分類] Evidence | 資料: FileIO 原始事件 + DiskIO issuing TID | 分母: ETL event 數與裝置 I/O 完成數 | 判讀: 只標記相機 stream 活躍時間重疊，不等同 camera-caused I/O
    private (List<FileIoActivityRow> FileIo, List<CameraDiskIoRow> DiskIo) BuildCameraIoActivityReport()
    {
        List<FileIoDiskMatch> diskFileMatches = FileIoDiskCorrelator.Match(_t.Disk, _t.FileIo);
        Dictionary<int, FileIoDiskMatch> matchesByDiskIndex = diskFileMatches.ToDictionary(match => match.DiskIndex);
        List<(long Start, long End)> cameraWindows = _t.Usb is { } usb
            ? SchedModel.MergeNested(usb.CameraStreams
                .Where(stream => stream.SampleCount > 1 && stream.LastSampleTime > stream.FirstSampleTime)
                .Select(stream => (Math.Max(stream.FirstSampleTime.Ticks, _m.Start), Math.Min(stream.LastSampleTime.Ticks, _m.End)))
                .Where(window => window.Item2 > window.Item1))
            : [];
        bool InCameraWindow(long time) => cameraWindows.Any(window => time >= window.Start && time <= window.End);

        List<FileIoActivityRow> fileIoRows = [.. _t.FileIo
            .Where(e => !string.IsNullOrWhiteSpace(FileIoPath(in e)) || e.IoSize.HasValue)
            .GroupBy(e => (
                Process: FileIoProcess(in e),
                Path: FileIoPath(in e) is { Length: > 0 } path ? path : "(FileName unavailable)",
                e.EventId, e.Opcode))
            .Select(group =>
            {
                FileIOEventInfo[] cameraEvents = [.. group.Where(e => InCameraWindow(e.Timestamp.Ticks))];
                return new FileIoActivityRow(
                    P(group.Key.Process), group.Key.Process.Pid, group.Key.Path, group.Key.EventId, group.Key.Opcode,
                    group.Count(), group.Aggregate(0UL, (sum, e) => sum + e.ByteCount),
                    cameraEvents.Length, cameraEvents.Aggregate(0UL, (sum, e) => sum + e.ByteCount));
            })
            .OrderByDescending(row => row.CameraWindowRawByteCount)
            .ThenByDescending(row => row.CameraWindowEventCount)
            .Take(500)];

        List<CameraDiskIoRow> diskRows = [.. _t.Disk
            .Select((disk, index) => (Disk: disk, Index: index))
            .Where(item => item.Disk.End > item.Disk.Start &&
                cameraWindows.Any(window => item.Disk.Start < window.End && item.Disk.End > window.Start))
            .GroupBy(item =>
            {
                DiskRec d = item.Disk;
                uint pid = d.IssuingTid == 0 ? uint.MaxValue : _id.Pid(d.IssuingTid, d.Start);
                ProcessIdentity process = pid == uint.MaxValue ? new(pid, long.MinValue) : _id.Process(pid, d.Start);
                bool hasMatch = matchesByDiskIndex.TryGetValue(item.Index, out FileIoDiskMatch? match);
                string? resolvedPath = hasMatch ? FileIoPath(match!.FileIo) : null;
                string path = !string.IsNullOrWhiteSpace(resolvedPath)
                    ? resolvedPath : hasMatch ? "(FileName unavailable)" : "(unmatched)";
                string matchType = hasMatch
                    ? match!.MatchType == "IRP" ? "IRP" : "FileObject candidate"
                    : "unmatched";
                return (Process: process, d.Disk, Path: path, MatchType: matchType);
            })
            .Select(group =>
            {
                double[] durations = Stats.Sorted(group.Select(item => Stats.TicksToMs(item.Disk.End - item.Disk.Start)));
                return new CameraDiskIoRow(P(group.Key.Process), group.Key.Process.Pid, group.Key.Disk,
                    group.Key.Path, group.Key.MatchType, group.Count(),
                    group.Aggregate(0UL, (sum, item) => sum + item.Disk.Size),
                    durations.Sum(), Stats.Percentile(durations, 95));
            })
            .OrderByDescending(row => row.Bytes)];
        return (fileIoRows, diskRows);
    }

    private FileIoDiskCorrelationSummary BuildFileIoDiskCorrelationReport()
    {
        List<FileIoDiskMatch> matches = FileIoDiskCorrelator.Match(_t.Disk, _t.FileIo);
        List<FileIoDiskLinkRow> links = [.. matches
            .GroupBy(match => (
                Process: FileIoProcess(match.FileIo),
                Path: FileIoPath(match.FileIo) is { Length: > 0 } path ? path : "(FileName unavailable)",
                Disk: _t.Disk[match.DiskIndex].Disk,
                match.MatchType))
            .Select(group =>
            {
                FileIoDiskMatch[] linked = [.. group];
                DiskRec[] operations = [.. linked.Select(match => _t.Disk[match.DiskIndex])];
                double[] durations = Stats.Sorted(operations.Select(d => Stats.TicksToMs(d.End - d.Start)));
                double[] fileIoDeltas = Stats.Sorted(linked.Select(match => match.TimeDeltaMs));
                return new FileIoDiskLinkRow(P(group.Key.Process), group.Key.Process.Pid,
                    group.Key.Path, group.Key.Disk, group.Key.MatchType, operations.Length,
                    operations.Aggregate(0UL, (sum, d) => sum + d.Size),
                    durations.Sum(), Stats.Percentile(durations, 95), Stats.Percentile(fileIoDeltas, 95));
            })
            .OrderByDescending(row => row.Bytes)];
        int diskIoWithIrp = _t.Disk.Count(d => d.Irp != 0);
        int diskIoWithFileObject = _t.Disk.Count(d => d.FileObject != 0);
        int matchedByIrp = matches.Count(match => match.MatchType == "IRP");
        int matchedByFileObject = matches.Count(match => match.MatchType == "FileObject");
        int diskIoWithIdentity = _t.Disk.Count(d => d.Irp != 0 || d.FileObject != 0);
        return new(_t.Disk.Count, diskIoWithIrp, diskIoWithFileObject,
            _t.FileIo.Count(e => e.Irp != 0), _t.FileIo.Count(e => e.FileObject != 0),
            matchedByIrp, matchedByFileObject, Math.Max(0, diskIoWithIdentity - matches.Count), links);
    }

    // [分類] Unknown | 資料: 擷取 provider 狀態與有效 payload | 分母: 對應分析來源 | 判讀: 依量測前提說明缺資料原因與開啟方式
    private List<Gap> BuildGaps(int offCpuMatchedStackCount, ProfileBuildResult profiles,
        ApplicationStartupBuildResult startups)
    {
        List<Gap> gaps = [];
        void RequireObserved(string area, bool enabled, int events, int payloads, string how,
            bool zeroEventsAreNormal = false)
        {
            MeasurementAssessment assessment = MeasurementAssessment.Provider(
                _t.MonitoringSelectionKnown, enabled, events, payloads, zeroEventsAreNormal);
            if (assessment.State is MeasurementState.Unmeasured or MeasurementState.Insufficient or MeasurementState.Abnormal)
                gaps.Add(new(area, assessment.Reason, how));
        }

        RequireObserved("CPU/TSA", _t.KernelCpuMonitoringEnabled, _t.Switches.Count,
            _t.Switches.Count, "EVENT_TRACE_FLAG_CSWITCH");
        RequireObserved("喚醒延遲、喚醒鏈、鎖持有者回推", _t.KernelCpuMonitoringEnabled,
            _t.Readies.Count, _t.Readies.Count, "EVENT_TRACE_FLAG_DISPATCHER");
        RequireObserved("DPC/ISR", _t.KernelCpuMonitoringEnabled,
            _t.Interrupts.Count, _t.Interrupts.Count(i => i.End >= i.Start),
            "EVENT_TRACE_FLAG_DPC + EVENT_TRACE_FLAG_INTERRUPT", zeroEventsAreNormal: true);
        if (_t.Interrupts.Count > 0 && !_mods.HasKernelImages)
            gaps.Add(new("DPC/ISR 驅動程式名稱", "核心映像載入/rundown", "EVENT_TRACE_FLAG_IMAGE_LOAD"));
        RequireObserved("記憶體使用率", _t.MemoryMonitoringEnabled,
            _t.Memory.Count, _t.Memory.Count(m => m.AvailablePages > 0),
            "WithProvider(KernelMemoryProviderGuid, KernelMemoryMemInfoKeyword)");
        RequireObserved("逐行程工作集時序", _t.MemoryMonitoringEnabled,
            _t.WorkingSetSnapshots.Count, _t.WorkingSetSnapshots.Sum(s => s.Processes.Count),
            "WithProvider(KernelMemoryProviderGuid, KernelMemoryMemInfoKeyword | SystemMemoryWorkingSetKeyword)",
            zeroEventsAreNormal: true);
        int processMemorySnapshots = _t.CaptureMetadata?.ProcessMemory?.Count ?? 0;
        RequireObserved("逐行程工作集補充時序(OS API)", processMemorySnapshots > 0,
            processMemorySnapshots,
            _t.CaptureMetadata?.ProcessMemory?.Sum(s => s.Processes.Count) ?? 0,
            "重新 live capture；capture-meta.json 每秒記錄 PID、WorkingSet 與 PrivateMemory");
        RequireObserved("磁碟 USE/RED", _t.DiskMonitoringEnabled,
            _t.Disk.Count, _t.Disk.Count(d => d.Size > 0 || d.IssuingTid != 0),
            "EVENT_TRACE_FLAG_DISK_IO", zeroEventsAreNormal: true);
        RequireObserved("Kernel FileIO", _t.FileIoMonitoringEnabled, _t.FileIo.Count,
            _t.FileIo.Count(e => e.FileName.Length > 0 || e.ByteCount > 0 || e.FileObject != 0 || e.Irp != 0),
            "WithFileIoMonitoring(includeInit: true);可用 --focus fileio 單獨收集", zeroEventsAreNormal: true);
        RequireObserved("網路", _t.NetworkMonitoringEnabled,
            _t.Net.Count + _t.NetControl.Count, _t.Net.Count(n => n.Size > 0) + _t.NetControl.Count,
            "EVENT_TRACE_FLAG_NETWORK_TCPIP", zeroEventsAreNormal: true);
        RequireObserved("Winsock AFD request/completion", _t.NetworkIoMonitoringEnabled,
            Dev(DeviceSource.WinsockAfd).Count(), Dev(DeviceSource.WinsockAfd).Count(e => e.Fields.Count > 0),
            "WithNetworkIoMonitoring()", zeroEventsAreNormal: true);
        RequireObserved(".NET ThreadPoolIO enqueue/dequeue", _t.NetworkIoMonitoringEnabled,
            Dev(DeviceSource.DotNetThreadPool).Count(), Dev(DeviceSource.DotNetThreadPool).Count(e => e.Fields.Count > 0),
            "WithNetworkIoMonitoring()", zeroEventsAreNormal: true);
        List<NetworkInterfaceUsageRow> networkInterfaces =
            NetworkUsageAnalyzer.Analyze(_t.CaptureMetadata?.NetworkInterfaces);
        if (!networkInterfaces.Any(row => !row.IsLoopback && row.ValidIntervals > 0))
        {
            string missingNetworkSamples = _t.CaptureMetadata?.NetworkTopologyError is { Length: > 0 } error
                ? $"網卡 counter 樣本不足；{error}"
                : "缺少至少兩筆有效的 live capture 網卡 counter 樣本；舊 ETL 不含介面速率快照";
            gaps.Add(new("網卡鏈路利用率 / Loopback", missingNetworkSamples,
                "進行 live capture；capture-meta.json 會每秒記錄介面 counters、回報 link speed，並將 Loopback 獨立列出"));
        }
        gaps.Add(new("TCP/IP 行程到網卡歸因",
            "目前 ETW transfer event 沒有保留經驗證的 IP 位址/介面索引；逐介面 counters 不可分配給行程或連線",
            "使用網卡表檢視 adapter-level throughput/utilization；不可把 ETW 行程 bytes 當成 per-NIC 利用率"));
        int gpuEvents = (_t.Gpu?.DmaPackets.Count ?? 0) + (_t.Gpu?.EngineExecutions.Count ?? 0) + Dev(DeviceSource.Gpu).Count();
        int gpuPayloads = (_t.Gpu?.DmaPackets.Count ?? 0) + (_t.Gpu?.EngineExecutions.Count ?? 0) +
            Dev(DeviceSource.Gpu).Count(e => e.Fields.Count > 0);
        RequireObserved("GPU 與畫面 Present", _t.GpuMonitoringEnabled,
            gpuEvents, gpuPayloads, "WithGpuMonitoring()", zeroEventsAreNormal: true);
        RequireObserved("CPU 實際頻率", _t.PowerMonitoringEnabled, _t.Frequency.Count,
            _t.Frequency.Count(f => f.FreqPercent > 0),
            "WithSystemPowerMonitoring(includeProcessorDeliveredFrequency: true)");
        if (!_t.Power.Any(p => p.Kind == SystemPowerEventKind.PowerSourceChange))
            gaps.Add(new("AC/DC 電源來源", _t.PowerMonitoringEnabled || !_t.MonitoringSelectionKnown
                    ? "未觀察到 Kernel-Power 105(只在擷取期間切換電源時發生);目前來源未知"
                    : "本次擷取未啟用電源事件;來源未量測", "WithSystemPowerMonitoring()"));
        var (residency, _, _) = BuildCStateResidency();
        if (residency.Count == 0)
        {
            string missing = !_t.ProcessorIdleParkingMonitoringEnabled
                ? "未啟用 Processor-Power idle accounting"
                : _t.Metadata.EventsLost > 0 || _t.Metadata.BuffersLost > 0
                    ? "ETW 有遺失事件或緩衝區，無法保證 start/stop accounting snapshots 完整"
                    : _t.ProcessorIdleAccountingDecodeFailures > 0
                        ? "有 event 19 payload 無法按已知版本完整解碼"
                        : "缺少可配對的 start/stop snapshots，或 counters 在期間內重設";
            gaps.Add(new("C-state residency", $"residency unavailable: {missing}",
                "CPU 焦點擷取需在開始與停止各取得 Processor-Power event 19 snapshot"));
        }
        else
        {
            gaps.Add(new("C-state 名稱映射",
                "已量測逐核心 idle-state raw index residency 並按 PreviousCState raw 值分類喚醒；平台 state index 尚未映射為 C1/C2 等名稱",
                "需驗證 Processor-Power event 44/67 state metadata 與 idle accounting index 的對應"));
        }
        if (_t.ProcessorIdleSnapshots.Any(s => s.Group != 0) || CoreParkingSpans.Any(s => s.Group != 0))
            gaps.Add(new("CPU processor-group 對時",
                "CSwitch 核心索引未攜帶 processor group；idle-wake 與 parking 對時僅使用 Group 0",
                "補齊 CSwitch processor-group 識別後再跨 group 關聯"));
        if (!_t.ProcessorIdleParkingMonitoringEnabled)
            gaps.Add(new("CPU Core Parking", "本次擷取未啟用 ParkCore/UnparkCore 事件", "WithSystemPowerMonitoring(includeProcessorIdleAndParking: true)"));
        else if (_t.Metadata.EventsLost > 0 || _t.Metadata.BuffersLost > 0)
            gaps.Add(new("CPU Core Parking", "ETW 有遺失事件，所列 parked intervals 可能不完整", "重跑擷取並確認 EventsLost 與 BuffersLost 為 0"));
        else if (!_t.DeviceEvents.Any(e => e.Source == DeviceSource.ProcessorPower &&
                     (e.EventId is 14 or 15 || e.EventId == 138 && bool.TryParse(e.Get("SoftParked"), out _))))
            gaps.Add(new("CPU Core Parking", "已啟用事件來源，但本次 trace 未觀察到 ParkCore/UnparkCore 轉換", "延長追蹤並在低負載/電池狀態觀察"));
        else if (CoreParkingSpans.Count == 0)
            gaps.Add(new("CPU Core Parking", "觀察到轉換事件，但沒有可配對的每核心 parked interval", "確認 Group/Number 欄位完整並延長擷取以涵蓋 park/unpark 成對轉換"));
        RequireObserved("呼叫堆疊(鎖/喚醒位置)", _t.StackMonitoringEnabled, _t.Stacks.Count, _t.Stacks.Count,
            "WithKernelStackTracing(ContextSwitch/ReadyThread),--stacks");
        if (_m.SwitchResyncs > 0 || _m.UnobservedLeadInTicks > 0)
            gaps.Add(new("CPU 狀態機邊界",
                $"各核心首個 CSwitch 前 {_m.UnobservedLeadInTicks / (double)TimeSpan.TicksPerMillisecond:F0} ms 未知不歸屬任何執行緒;" +
                $"{_m.SwitchResyncs} 次 OldTid 與上一筆 NewTid 不符(疑似事件遺失)已重新同步,前段改列未知",
                "重跑擷取並確認 EventsLost/BuffersLost 為 0;trace 結尾仍在等 CPU 的 runnable 不計入喚醒延遲"));
        int uiEvents = Dev(DeviceSource.Win32k).Count();
        RequireObserved("UI 延遲", _t.Win32kMonitoringEnabled,
            uiEvents, Dev(DeviceSource.Win32k).Count(e => e.Fields.ContainsKey("DelayTimeMs")),
            "WithWin32kUiMonitoring()", zeroEventsAreNormal: true);
        int usbEvents = _t.Usb is { } usbData ? usbData.Transfers.Count + usbData.Errors.Count + usbData.Devices.Count : 0;
        RequireObserved("USB", _t.UsbMonitoringEnabled, usbEvents, usbEvents,
            "WithUsbMonitoring()", zeroEventsAreNormal: true);
        int cameraEvents = _t.Usb is { } cameraData
            ? cameraData.VideoFrames.Count + cameraData.VideoDeviceEvents.Count + cameraData.CameraDevices.Count +
              cameraData.CameraStreams.Count + cameraData.CaptureStatistics.Count + cameraData.MediaTypeChanges.Count
            : 0;
        RequireObserved("Webcam UVC/Frame Server", _t.CameraMonitoringEnabled, cameraEvents, cameraEvents,
            "WithCameraMonitoring();擷取期間保持相機預覽或錄影活動", zeroEventsAreNormal: false);
        gaps.Add(new("音訊輸出端點歸因",
            "Audio Pump/glitch 事件未提供已驗證的實體播放端點對應；內建喇叭只能看到系統音訊引擎層級",
            "USB 喇叭可由 USB Audio class/端點傳輸作活動代理；精確區分 USB 與內建播放端點需補齊並驗證 Windows Audio endpoint/stream ID 對應"));
        int pnpEvents = Dev(DeviceSource.PnP).Count();
        RequireObserved("PnP 裝置事件", _t.PnPMonitoringEnabled, pnpEvents,
            Dev(DeviceSource.PnP).Count(e => e.Fields.Count > 0), "WithPnPMonitoring()", zeroEventsAreNormal: true);
        int wlanEvents = Dev(DeviceSource.Wlan).Count();
        RequireObserved("Wi-Fi 連線事件", _t.WlanMonitoringEnabled, wlanEvents,
            Dev(DeviceSource.Wlan).Count(e => e.Fields.Count > 0), "WithWlanMonitoring()", zeroEventsAreNormal: true);
        int audioEvents = Dev(DeviceSource.Audio).Count();
        RequireObserved("音訊引擎 Pump/glitch", _t.AudioMonitoringEnabled,
            audioEvents, Dev(DeviceSource.Audio).Count(e => e.Fields.Count > 0),
            "WithAudioGlitchMonitoring()(需有播放音訊)", zeroEventsAreNormal: false);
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
        string offCpuGap = _t.Stacks.Count == 0 ? "沒有 StackWalk 樣本"
            : _m.OffCpuWaits.Count > 0 && offCpuMatchedStackCount == 0 ? "沒有對應到兜底 Waiting 的 switch-in 堆疊"
            : "目前只依模組名稱啟發式分類";
        gaps.Add(new("Off-CPU Stack 分類", offCpuGap + "；未解析函式符號，分類須以 Unknown 及模組證據解讀",
            _t.Stacks.Count == 0 ? "使用 --stacks 擷取 CSwitch/ReadyThread 堆疊" : "報告端 PDB 符號解析與更多已知場景驗證尚未完成"));
        gaps.Add(new("IOCP/ALPC 深度事件", "IOCP 封包佇列深度/封包延遲與 ALPC 專屬配對",
            "WrQueue 可能包含非 IOCP queue；IOCP enqueue/dequeue 需應用程式層 instrumentation"));
        gaps.Add(new("相機錄影 I/O 因果歸因", "將相機 stream、實際輸出檔與 IRP 配對後的 DiskIO 建立端到端因果鏈",
            "報告分開列出 IRP request match、FileObject 路徑候選與未配對量；相機 stream 時間窗重疊仍不能證明由相機造成"));
        if (_t.CaptureMetadata?.StorageDisks is not { Count: > 0 })
            gaps.Add(new("Disk number 裝置拓樸", "capture-meta.json 中的 Device Manager disk interface 與 volume extent 快照",
                "舊 ETL 未包含此快照；新 live capture 會讀取 SetupAPI/Storage IOCTL"));
        gaps.Add(new("Baseline diff", "兩份 report.json", "尚未支援 --baseline"));
        gaps.Add(new("門檻校準場景", "已知負載 ETL", "尚未完成實機校準場景"));
        gaps.Add(new("面向子分數", "畫面/記憶體/處理器公式", "尚未定案,目前只顯示整體分數"));
        if (!_t.WheaMonitoringEnabled && !Dev(DeviceSource.Whea).Any())
            gaps.Add(new("WHEA 硬體錯誤", "WHEA-Logger(處理器/記憶體/PCIe)", "--focus cpu 或 memory 時啟用"));
        if (!_t.StorPortMonitoringEnabled && !Dev(DeviceSource.StorPort).Any())
            gaps.Add(new("儲存 I/O 錯誤", "StorPort Warning 以上(逾時/重設/命令失敗)", "--focus disk 或 memory 時啟用"));
        if (!_t.TcpipConnectMonitoringEnabled && !Dev(DeviceSource.Tcpip).Any())
            gaps.Add(new("TCP 握手時間", "Microsoft-Windows-TCPIP ConnectPath 1002/1033", "--focus network 時啟用"));
        if (_t.CaptureMetadata?.Commit is not { Count: > 0 })
            gaps.Add(new("Commit charge/limit", "capture-meta.json commit 取樣", "只有新的 live capture 會每秒以 GetPerformanceInfo 取樣"));
        gaps.Add(new("網卡硬體錯誤", "NDIS miniport 錯誤", "尚未支援"));
        return gaps;
    }
}
