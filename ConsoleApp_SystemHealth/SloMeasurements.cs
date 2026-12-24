namespace ConsoleApp_SystemHealth;

internal sealed partial class Analyzer
{
    private bool? IsForegroundAt(uint pid, long time)
    {
        CaptureMeta? metadata = _t.CaptureMetadata;
        if (metadata is null) return null;
        uint? foregroundPid = metadata.ForegroundPidAt(Sec(time));
        return foregroundPid is { } foreground ? foreground == pid : null;
    }

    // [分類] SLO-Score | 資料: frame、UI、audio、wake 的 SLI 與量測前提 | 分母: 各維度定義的有效樣本 | 判讀: 未量測與樣本不足明確標記,不以零值代替
    private List<SloMeasurement> BuildSloMeasurements() =>
    [
        BuildFrameMeasurement(),
        BuildUiMeasurement(),
        BuildAudioMeasurement(),
        BuildWakeMeasurement(),
    ];

    // [分類] RED-Duration | 資料: 前景活躍 Present 間隔 | 分母: 前景活躍 frame interval 數 | 判讀: >1 秒切為非活躍,缺少前景時間軸不推論
    private SloMeasurement BuildFrameMeasurement()
    {
        int gpuEvents = (_t.Gpu?.DmaPackets.Count ?? 0) + (_t.Gpu?.EngineExecutions.Count ?? 0) + Dev(DeviceSource.Gpu).Count();
        int gpuPayloads = (_t.Gpu?.DmaPackets.Count ?? 0) + (_t.Gpu?.EngineExecutions.Count ?? 0) +
            Dev(DeviceSource.Gpu).Count(e => e.Fields.Count > 0);
        MeasurementAssessment provider = MeasurementAssessment.Provider(
            _t.MonitoringSelectionKnown, _t.GpuMonitoringEnabled, gpuEvents, gpuPayloads);
        if (provider.State != MeasurementState.Ok)
            return Missing(SloDimension.Frame, provider.State, provider.Reason);

        CaptureMeta? metadata = _t.CaptureMetadata;
        List<double> allActiveIntervals = [];
        List<double> foregroundIntervals = [];
        List<(double GapMs, double? RefreshHz)> foregroundIntervalsByDisplay = [];
        int activeFrames = 0, activeSegments = 0, backgroundIntervals = 0, unknownIntervals = 0, idleIntervals = 0;
        foreach (var stream in _t.Presents.GroupBy(p => _id.Process(p.Pid, p.Time)))
        {
            long[] times = [.. stream.Select(p => p.Time).Distinct().Order()];
            bool inForegroundSegment = false;
            for (int i = 1; i < times.Length; i++)
            {
                double gapMs = Stats.TicksToMs(times[i] - times[i - 1]);
                if (gapMs > 1000)
                {
                    inForegroundSegment = false;
                    continue;
                }
                allActiveIntervals.Add(gapMs);
                double midpointSec = Sec(times[i - 1] + (times[i] - times[i - 1]) / 2);
                uint? foregroundPid = metadata?.ForegroundPidAt(midpointSec);
                if (foregroundPid is null)
                {
                    unknownIntervals++;
                    inForegroundSegment = false;
                    continue;
                }
                if (foregroundPid.Value != stream.Key.Pid)
                {
                    backgroundIntervals++;
                    inForegroundSegment = false;
                    continue;
                }
                if (!inForegroundSegment)
                {
                    activeSegments++;
                    activeFrames++;
                }
                activeFrames++;
                foregroundIntervals.Add(gapMs);
                double? refreshHz = metadata?.DisplayHzAt(midpointSec);
                foregroundIntervalsByDisplay.Add((gapMs, refreshHz is > 0 and <= 1000 ? refreshHz : null));
                if (metadata?.IsUserIdleAt(midpointSec) == true) idleIntervals++;
                inForegroundSegment = true;
            }
        }

        double? inferredIntervalMs = foregroundIntervals.Count > 0
            ? Stats.Percentile(Stats.Sorted(foregroundIntervals), 50)
            : allActiveIntervals.Count > 0 ? Stats.Percentile(Stats.Sorted(allActiveIntervals), 50) : null;
        double[] knownRefreshIntervals = [.. foregroundIntervalsByDisplay
            .Where(i => i.RefreshHz is > 0)
            .Select(i => 1000 / i.RefreshHz!.Value)];
        double? knownRefreshIntervalMs = knownRefreshIntervals.Length > 0
            ? Stats.Percentile(Stats.Sorted(knownRefreshIntervals), 50)
            : null;
        double? refreshIntervalMs = knownRefreshIntervalMs ?? inferredIntervalMs;
        double[] intervalThresholds = [.. foregroundIntervalsByDisplay.Select(i =>
            i.RefreshHz is > 0 ? 2000 / i.RefreshHz.Value : inferredIntervalMs is { } inferred ? 2 * inferred : double.NaN)
            .Where(double.IsFinite)];
        string refreshNote = metadata?.Displays is { Count: > 0 }
            ? $"逐螢幕更新率已知 {foregroundIntervalsByDisplay.Count(i => i.RefreshHz is > 0)}/{foregroundIntervalsByDisplay.Count} 段"
            : metadata?.DisplayHz is > 0 and <= 1000
                ? $"顯示器 {metadata.DisplayHz:F1}Hz（舊版單螢幕 metadata）"
                : inferredIntervalMs is { } inferred
                    ? $"更新間隔由前景 frame 中位數推估 {inferred:F1}ms"
                    : "更新間隔無法推估";
        string note = $"{refreshNote};背景排除 {backgroundIntervals} 段;使用者閒置段 {idleIntervals} 段";

        if (metadata is null || metadata.Foreground.Count == 0)
            return Missing(SloDimension.Frame, MeasurementState.Unmeasured,
                $"{note};前景 PID 未知，未推論前景/背景");
        if (unknownIntervals > 0)
            return Missing(SloDimension.Frame, MeasurementState.Insufficient,
                $"{note};有 {unknownIntervals} 段無法判定前景 PID");
        if (activeFrames < 60 || foregroundIntervals.Count == 0 || refreshIntervalMs is not { } refreshMs ||
            refreshMs <= 0 || intervalThresholds.Length != foregroundIntervalsByDisplay.Count)
            return Missing(SloDimension.Frame, MeasurementState.Insufficient,
                $"{note};前景活躍 frame {activeFrames} 個，至少需要 60 個");

        double thresholdMs = Stats.Percentile(Stats.Sorted(intervalThresholds), 50);
        int violations = foregroundIntervalsByDisplay.Count(i => i.GapMs >
            (i.RefreshHz is > 0 ? 2000 / i.RefreshHz.Value : 2 * inferredIntervalMs!.Value));
        double violationRate = violations / (double)foregroundIntervalsByDisplay.Count;
        return new(SloDimension.Frame, MeasurementState.Ok, violationRate, foregroundIntervals.Max(),
            thresholdMs, activeFrames, $"{note};前景活躍間隔 {foregroundIntervalsByDisplay.Count} 段，>逐段 2x 更新間隔 {violations} 段");
    }

    // [分類] RED-Rate | 資料: 前景 Win32k 延遲事件 >200ms | 分母: 擷取秒數 | 判讀: 轉成每分鐘事件數,背景與未知前景不混入
    private SloMeasurement BuildUiMeasurement()
    {
        List<DeviceEventRec> events = [.. Dev(DeviceSource.Win32k)
            .Where(e => Win32kUiEventIds.Contains(e.EventId) && e.GetLong("DelayTimeMs") > 200)];
        MeasurementAssessment provider = MeasurementAssessment.Provider(
            _t.MonitoringSelectionKnown, _t.Win32kMonitoringEnabled,
            Dev(DeviceSource.Win32k).Count(), Dev(DeviceSource.Win32k).Count(e => e.Fields.ContainsKey("DelayTimeMs")));
        if (provider.State != MeasurementState.Ok)
            return Missing(SloDimension.Ui, provider.State, provider.Reason);
        if (events.Count == 0)
            return new(SloDimension.Ui, MeasurementState.Ok, 0, 0, 200, 0, "沒有觀察到 >200ms UI 延遲事件");

        CaptureMeta? metadata = _t.CaptureMetadata;
        if (metadata is null || metadata.Foreground.Count == 0)
            return Missing(SloDimension.Ui, MeasurementState.Unmeasured,
                "前景 PID 未知，無法區分前景 UI 延遲與背景程式延遲");

        List<double> foregroundDelays = [];
        int background = 0, unknown = 0, idle = 0;
        foreach (DeviceEventRec e in events)
        {
            double eventSec = Sec(e.Time);
            uint? foregroundPid = metadata.ForegroundPidAt(eventSec);
            if (foregroundPid is null || e.Pid == 0)
            {
                unknown++;
                continue;
            }
            if (foregroundPid.Value != e.Pid)
            {
                background++;
                continue;
            }
            foregroundDelays.Add(e.GetLong("DelayTimeMs"));
            if (metadata.IsUserIdleAt(eventSec) == true) idle++;
        }
        if (unknown > 0)
            return Missing(SloDimension.Ui, MeasurementState.Insufficient,
                $"有 {unknown} 個 >200ms UI 事件無法判定前景 PID；背景排除 {background} 個");

        double perMinute = foregroundDelays.Count / _dur * 60;
        return new(SloDimension.Ui, MeasurementState.Ok, perMinute,
            foregroundDelays.Count > 0 ? foregroundDelays.Max() : 0, 200, foregroundDelays.Count,
            $">200ms 前景事件 {foregroundDelays.Count} 次/{_dur:F1}s（{perMinute:F2}/分）；背景排除 {background} 個；使用者閒置事件 {idle} 個");
    }

    // [分類] RED-Errors | 資料: Audio Pump pass 與 late 次數 | 分母: Pump pass 數 | 判讀: 無 Pump 為未量測,樣本不足不計分
    private SloMeasurement BuildAudioMeasurement()
    {
        List<AudioPump> pumps = Pumps();
        MeasurementAssessment provider = MeasurementAssessment.Provider(
            _t.MonitoringSelectionKnown, _t.AudioMonitoringEnabled,
            Dev(DeviceSource.Audio).Count(), Dev(DeviceSource.Audio).Count(e => e.Fields.Count > 0),
            zeroEventsAreNormal: false);
        int starts = pumps.Sum(p => p.Passes);
        if (provider.State != MeasurementState.Ok)
            return Missing(SloDimension.Audio, provider.State, provider.Reason);
        if (starts == 0)
            return Missing(SloDimension.Audio, MeasurementState.Unmeasured,
                "擷取期間沒有音訊 Pump 活動");
        if (starts < 100)
            return Missing(SloDimension.Audio, MeasurementState.Insufficient,
                $"音訊 Pump 樣本 {starts} 次，至少需要 100 次");

        int timeouts = pumps.Sum(p => p.Late);
        double maxGapPeriods = pumps.Max(p => p.PeriodMs > 0 ? p.MaxGapMs / p.PeriodMs : 0);
        return new(SloDimension.Audio, MeasurementState.Ok, timeouts / (double)starts,
            maxGapPeriods, 1, starts,
            $"逾時 {timeouts}/{starts} 次 Pump；最長間隔 {maxGapPeriods:F2} 個週期");
    }

    // [分類] RED-Duration | 資料: 高優先權 ReadyThread 到 switch-in 延遲 | 分母: 有效 wake 樣本數 | 判讀: 少於 100 樣本不計分
    private SloMeasurement BuildWakeMeasurement()
    {
        int samples = _hiPriWakeLatSorted.Length;
        if (_t.MonitoringSelectionKnown && !_t.KernelCpuMonitoringEnabled)
            return Missing(SloDimension.Wake, MeasurementState.Unmeasured, "CPU/Dispatcher 來源未啟用");
        if (!_t.MonitoringSelectionKnown && _t.Readies.Count == 0)
            return Missing(SloDimension.Wake, MeasurementState.Unmeasured, "舊 ETL 無 ReadyThread，啟用狀態未知");
        if (samples < 100)
            return Missing(SloDimension.Wake, MeasurementState.Insufficient,
                $"高優先權 wake 樣本 {samples} 次，至少需要 100 次");

        int overThreshold = _hiPriWakeLatSorted.Count(ms => ms > 10);
        return new(SloDimension.Wake, MeasurementState.Ok, overThreshold / (double)samples,
            Stats.Percentile(_hiPriWakeLatSorted, 99), 10, samples,
            $"高優先權 wake 樣本 {samples} 次；>10ms {overThreshold} 次；P99 {Stats.Ms(Stats.Percentile(_hiPriWakeLatSorted, 99))}");
    }

    private static SloMeasurement Missing(SloDimension dimension, MeasurementState state, string note) =>
        new(dimension, state, null, null, null, 0, note);
}
