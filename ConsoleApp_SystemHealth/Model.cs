namespace ConsoleApp_SystemHealth;

internal enum Severity { Info = 0, Low = 1, Medium = 2, High = 3, Critical = 4 }
internal enum Confidence { Low = 0, Medium = 1, High = 2 }
internal enum Status { Ok, Warn, Bad, Unknown }

/// <summary>一個參與者(加害者/受害者):行程、驅動程式或執行緒。</summary>
internal sealed record Party(string Name, string Kind, double Value, string Unit, string? Note = null);

internal sealed record TimeWindow(double StartSec, double EndSec, string Note);

/// <summary>
/// 一項發現:以「症狀 × 資源 × 機制」三軸分類,並標示信心等級。
/// 高 = TSA/單一事件因果拆解;中 = 時間窗統計關聯;低 = 排除法或資料不足的推論。
/// </summary>
internal sealed class Finding
{
    public required string Id { get; set; }
    public required Severity Severity { get; set; }
    public double Score { get; set; }
    public required string Title { get; set; }
    public required string Symptom { get; set; }
    public required string Resource { get; init; }
    public required string Mechanism { get; init; }
    public required Confidence Confidence { get; set; }
    public string ConfidenceReason { get; set; } = "";
    public required string Summary { get; set; }
    public List<string> Evidence { get; init; } = [];
    public List<Party> Culprits { get; init; } = [];
    public List<Party> Victims { get; init; } = [];
    public List<TimeWindow> Windows { get; init; } = [];
    public string Recommendation { get; init; } = "";
    public required string Method { get; init; }
}

internal sealed record UseRow(string Resource, string Utilization, string Saturation, string Errors, Status Status, string Note);
internal sealed record RedRow(string Path, string Rate, string Errors, string Duration, Status Status, string Note);
internal sealed record ProcessRow(string Name, uint Pid, double CpuPercent, double ImposedMs, double SufferedMs,
    double RunnableMs, double PagingMs, double DiskMs, double LockMs, double InterruptedMs, double ThrottledMs, string Role,
    double RunningPercent, int ProfileSamples, double ProfileCpuPercent, string? ProfileGraphId);
internal sealed record DriverRow(string Module, double DpcMs, double IsrMs, long Count, double MaxUs, long Over1ms, double MaxCorePercent);
internal sealed record HeatRow(string Label, string Unit, double[] Values, double WarnAt, double BadAt);
internal sealed record PowerSegmentRow(string Source, double StartSec, double EndSec, int CpuBins,
    double? AverageCpuPercent, double? AverageDeliveredFrequencyPercent, int ThermalEvents, double? MaxObservedTemperatureC);
internal sealed record CStateExitRow(int PreviousCState, int ExitCount, double PercentOfObservedExits);
internal sealed record OffCpuWaitRow(string Category, int WaitCount, double WaitMs, double PercentOfWaitingMs,
    int MatchedStackCount, string TopModules);
internal sealed record FoldedProfileStack(string Stack, int Samples);
internal sealed record ProfileFlamegraph(string Id, string ProcessName, uint Pid, int Samples,
    double SampleSharePercent, double EstimatedCpuPercent, int MatchedStacks, List<FoldedProfileStack> FoldedStacks);
internal sealed record ApplicationStartupRow(string Name, uint Pid, double StartSec, double? CreationToFirstImageMs,
    double? ImageLoadWindowMs, double? LastImageToFirstPresentMs, double? StartupMs, bool FirstPresentObserved);
internal sealed record ApplicationStartupSummary(int Starts, int FirstPresentCount, int NoFirstPresentCount,
    double? MedianMs, double? P95Ms);
internal sealed record Marker(double Sec, string Kind, string Label);
internal sealed record Gap(string Area, string Missing, string HowToEnable);
internal sealed record Check(string Name, string Result);
internal sealed record ProviderValidationRow(string Provider, string Status, int EventCount, int PayloadSamples, string Detail);

internal sealed record CaptureSelection(HashSet<string>? Focus)
{
    public bool IsFull => Focus is null;
    public bool Includes(string focus) => Focus is null || Focus.Contains(focus);
}

internal sealed class HealthReport
{
    public required string TracePath { get; init; }
    public required DateTime TraceStart { get; init; }
    public required double DurationSeconds { get; init; }
    public required int Cores { get; init; }
    public required double MemoryGb { get; init; }
    public required int ProcessCount { get; init; }
    public required long EventsLost { get; init; }
    public required long BuffersLost { get; init; }
    public required double? HealthScore { get; init; }
    public required string ScoreNote { get; init; }
    public required double BinSeconds { get; init; }
    public List<Finding> Findings { get; init; } = [];
    public List<Check> Healthy { get; init; } = [];
    public List<UseRow> Use { get; init; } = [];
    public List<RedRow> Red { get; init; } = [];
    public List<ProcessRow> Processes { get; init; } = [];
    public List<DriverRow> Drivers { get; init; } = [];
    public List<HeatRow> Heat { get; init; } = [];
    public List<PowerSegmentRow> PowerSegments { get; init; } = [];
    public List<CStateExitRow> CStateExits { get; init; } = [];
    public bool ProcessorIdleParkingMonitoringEnabled { get; init; }
    public int CoreParkEvents { get; init; }
    public int CoreUnparkEvents { get; init; }
    public int OffCpuWaitingCount { get; init; }
    public double OffCpuWaitingMs { get; init; }
    public int OffCpuMatchedStackCount { get; init; }
    public List<OffCpuWaitRow> OffCpuWaits { get; init; } = [];
    public int ProfileSampleCount { get; init; }
    public int ProfileMatchedStackCount { get; init; }
    public int ProfileResolvedSymbolCount { get; init; }
    public ProfileFlamegraph? MachineProfile { get; init; }
    public List<ProfileFlamegraph> ProfileProcesses { get; init; } = [];
    public List<ApplicationStartupRow> ApplicationStarts { get; init; } = [];
    public ApplicationStartupSummary ApplicationStartup { get; init; } = new(0, 0, 0, null, null);
    public List<Marker> Markers { get; init; } = [];
    public List<Gap> Gaps { get; init; } = [];
    public List<ProviderValidationRow> ProviderValidation { get; init; } = [];
    public Dictionary<string, string> Kpi { get; init; } = [];
}

/// <summary>一次執行(擷取或分析)的完整紀錄:執行環境、資料量、耗時與健檢結果,用於存檔與前後比對。</summary>
internal sealed class RunRecord
{
    public required string Mode { get; init; }
    public required string CommandLine { get; init; }
    public required DateTime RunAt { get; init; }
    public required string Machine { get; init; }
    public required string OsVersion { get; init; }
    public required string ToolVersion { get; init; }
    public int? CaptureSeconds { get; init; }
    public bool StacksEnabled { get; init; }
    public List<string> CaptureSources { get; init; } = [];
    public long TraceFileBytes { get; init; }
    public Dictionary<string, long> EventCounts { get; init; } = [];
    public double ReadSeconds { get; init; }
    public double AnalyzeSeconds { get; init; }
    public required HealthReport Report { get; init; }
}
