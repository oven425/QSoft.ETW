using System.Text.Json.Serialization;

namespace ConsoleApp_SystemHealth;

internal enum Severity { Info = 0, Low = 1, Medium = 2, High = 3, Critical = 4 }
internal enum Confidence { Low = 0, Medium = 1, High = 2 }
internal enum Status { Ok, Warn, Bad, Unknown }
internal enum SloDimension { Frame, Ui, Audio, Wake }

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
    /// <summary>規則內部的量級(單位依規則而異:ms、比率×1000、次數…),只在同一 <see cref="Id"/> 的 finding 間比較,不可跨規則相加或排序。</summary>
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
    [JsonIgnore]
    public List<SloDimension> SloDimensions { get; } = [];
    public bool IsSymptom { get; set; }
    public double? SloDeduction { get; set; }
}

internal sealed record UseRow(string Resource, string Utilization, string Saturation, string Errors, Status Status, string Note)
{
    public MeasurementState State => Status switch
    {
        Status.Ok => MeasurementState.Ok,
        Status.Warn or Status.Bad => MeasurementState.Abnormal,
        _ => MeasurementState.Unmeasured,
    };

    public string Reason => Note;
}
internal sealed record RedRow(string Path, string Rate, string Errors, string Duration, Status Status, string Note);
internal sealed record ProcessRow(string Name, uint Pid, double CpuPercent, double ImposedMs, double SufferedMs,
    double RunnableMs, double PagingMs, double DiskMs, double LockMs, double InterruptedMs, double ThrottledMs, string Role,
    double RunningPercent, int ProfileSamples, double ProfileCpuPercent, string? ProfileGraphId);
internal sealed record DriverRow(string Module, double DpcMs, double IsrMs, long Count, double MaxUs, long Over1ms, double MaxCorePercent);
internal sealed record HeatRow(string Label, string Unit, double[] Values, double WarnAt, double BadAt);
internal sealed record PowerSegmentRow(string Source, double StartSec, double EndSec, int CpuBins,
    double? AverageCpuPercent, double? AverageDeliveredFrequencyPercent, int ThermalEvents, double? MaxObservedTemperatureC);
internal sealed record CStateExitRow(int PreviousCState, int ExitCount, double PercentOfObservedExits);
internal sealed record CStateResidencyRow(int IdleStateIndex, double ResidencyMs, double PercentOfObservedIdleMs, int CoreCount);
internal sealed record CoreParkingIntervalRow(int Group, int Core, string Mode, double StartSec, double EndSec,
    double DurationMs, bool EndObserved);
internal sealed record CoreParkingSpan(long Start, long End, int Group, int Core, string Mode, bool EndObserved);
internal sealed record OffCpuWaitRow(string Category, int WaitCount, double WaitMs, double PercentOfWaitingMs,
    int MatchedStackCount, string TopModules);
internal sealed record KernelQueueWaitRow(string Process, uint Pid, int ThreadCount, int WaitCount,
    double TotalMs, double P95Ms, double MaxMs);
internal sealed record UsbEndpointActivityRow(string Device, string HardwareId, string PortPath, string DeviceClass,
    string Endpoint, string TransferType, string Direction, int TransferCount, ulong BytesTransferred,
    double BytesPerSecond, int FailedTransferCount, double? P95TransferMs);
internal sealed record CameraStreamActivityRow(string Device, string HardwareId, string SymbolicLink, uint? StreamId,
    int Samples, double AverageFramesPerSecond, ulong? Requests, ulong? Input, ulong? Output, ulong? Dropped);
internal sealed record FileIoActivityRow(string Process, uint Pid, string Path, ushort EventId, byte Opcode,
    int EventCount, ulong RawByteCount, int CameraWindowEventCount, ulong CameraWindowRawByteCount);
internal sealed record CameraDiskIoRow(string Process, uint Pid, uint Disk, string FilePath, string MatchType,
    int Operations, ulong Bytes, double TotalLatencyMs, double P95LatencyMs);
internal sealed record FileIoDiskLinkRow(string Process, uint Pid, string FilePath, uint Disk, string MatchType,
    int DiskOperations, ulong Bytes, double TotalLatencyMs, double P95LatencyMs, double FileIoTimeDeltaP95Ms);
internal sealed record FileIoDiskCorrelationSummary(int DiskIoOperations, int DiskIoWithIrp,
    int DiskIoWithFileObject, int FileIoEventsWithIrp, int FileIoEventsWithFileObject,
    int MatchedByIrp, int MatchedByFileObject, int UnmatchedDiskIoWithIdentity,
    List<FileIoDiskLinkRow> Links);
internal sealed record DisplayMonitorRow(string Source, string? MonitorName, string OutputTechnology,
    uint Width, uint Height, double? RefreshHz, int PositionX, int PositionY, bool Primary,
    string AdapterLuid, string? AdapterName, string? DevicePath);
internal sealed record NetworkInterfaceUsageRow(string Id, string Name, string Description, int InterfaceIndex,
    string InterfaceType, string OperationalStatus, bool IsLoopback, int ValidIntervals, int SkippedIntervals,
    double DurationSeconds, double? ReceiveBytesPerSecond, double? TransmitBytesPerSecond,
    double? AverageReceiveUtilizationPercent, double? PeakReceiveUtilizationPercent,
    double? AverageTransmitUtilizationPercent, double? PeakTransmitUtilizationPercent,
    ulong? LinkSpeedBitsPerSecond, string Note);
internal sealed record GpuEngineActivityRow(int AdapterId, string AdapterName, string AdapterLuid,
    uint NodeOrdinal, string Engine, double UtilizationPercent, double BusyMs, int Executions, int IncompleteExecutions);
internal sealed record GpuProcessActivityRow(string Process, uint Pid, int AdapterId, string AdapterName,
    uint NodeId, string Engine, int DmaPackets, int PresentPackets, double ExecutionMs,
    double SoftwareQueueP95Ms, double HardwareQueueP95Ms);
internal sealed record GpuProcessMemoryRow(string Process, uint Pid, int AdapterId, string AdapterName,
    uint PhysicalAdapterIndex, string SegmentGroup, ulong LastReportedBytes, int ChangeEvents);
internal sealed record DwmFrameSampleRow(double TimeSec, uint Pid, ulong? FrameId, uint? RefreshesPerFrame,
    bool? Rendered, bool? Presented, bool? Confirmed, ulong? VBlankLatencyRaw, ulong? BudgetRaw, ulong? GlitchRaw);
internal sealed record DwmOutputActivityRow(string Output, string AdapterLuid, uint TargetId, ushort EventId,
    string Task, int Events, int DistinctWindows, ulong? MinPresentCount, ulong? MaxPresentCount);
internal sealed record DwmProviderEventRow(ushort EventId, byte Opcode, string Task, int Count, int PayloadSamples,
    string Fields);
internal sealed record DwmFrameCounterRow(string Process, uint Pid, int Samples, ulong FirstFrameId,
    ulong LastFrameId, ulong FrameIdAdvances, int FrameIdJumps, double MedianIntervalMs,
    double P95IntervalMs, double EstimatedCadenceHz);
internal sealed record DwmFrameSummary(int DetailedFrameSamples, int RenderedFrames, int PresentedFrames,
    int ConfirmedFrames, int FrameInconsistencyEvents, uint MaxReportedMonitorCount,
    uint? LatestReportedFramesPerSecond, ulong? LatestCpuTimePerFrameRaw,
    List<DwmFrameSampleRow> Samples, List<DwmOutputActivityRow> Outputs, List<DwmProviderEventRow> EventCounts,
    List<DwmFrameCounterRow> FrameCounters);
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
internal sealed record ProviderValidationRow(string Provider, string Status, int EventCount, int PayloadSamples, string Detail,
    MeasurementState State, string Reason);
internal sealed record SloMeasurement(SloDimension Dimension, MeasurementState State, double? Rate,
    double? MaxValue, double? Threshold, int Samples, string Note);
internal sealed record SloRow(
    [property: JsonPropertyName("dimension")] string Dimension,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("sli")] double? Sli,
    [property: JsonPropertyName("target")] string Target,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("deduction")] double? Deduction,
    [property: JsonPropertyName("note")] string Note);
internal sealed record SloDimensionResult(SloRow Row, double? Deduction, double? ViolationLevel, Severity Severity);
internal sealed record ScoreCoverage(
    [property: JsonPropertyName("scoredDimensions")] int ScoredDimensions,
    [property: JsonPropertyName("totalDimensions")] int TotalDimensions)
{
    [JsonPropertyName("percent")]
    public double Percent => TotalDimensions > 0 ? 100.0 * ScoredDimensions / TotalDimensions : 0;
}
internal sealed record SloScoreResult(double? Score, List<SloDimensionResult> Dimensions, ScoreCoverage Coverage);

internal sealed record CaptureSelection(HashSet<string>? Focus)
{
    private static readonly string[] ScopeNames = ["cpu", "memory", "disk", "network", "gpu", "audio", "ui", "devices", "fileio", "deep"];

    public bool IsFull => Focus is null;
    public bool Includes(string focus) => Focus is null || Focus.Contains(focus) || focus switch
    {
        "disk" => Focus.Contains("memory"),
        "audio" => Focus.Contains("devices"),
        "cpu" => Focus.Contains("audio") || Focus.Contains("devices"),
        "gpu" => Focus.Contains("ui"),
        "wmi" => Focus.Contains("cpu") || Focus.Contains("audio") || Focus.Contains("devices") || Focus.Contains("network"),
        "wlan" => Focus.Contains("network"),
        "fileio" => Focus.Contains("deep"),
        _ => false,
    };

    public string[] IncludedScopes => Focus is null ? [] : [.. ScopeNames.Where(Includes)];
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
    [JsonPropertyName("scoreCoverage")]
    public ScoreCoverage? ScoreCoverage { get; init; }
    public required string CaptureScope { get; init; }
    public List<string> UncapturedFocus { get; init; } = [];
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
    public List<CStateResidencyRow> CStateResidency { get; init; } = [];
    public double? CStateResidencyWindowSeconds { get; init; }
    public int CStateResidencyCoreCount { get; init; }
    public List<CoreParkingIntervalRow> CoreParkingIntervals { get; init; } = [];
    public bool ProcessorIdleParkingMonitoringEnabled { get; init; }
    public int CoreParkEvents { get; init; }
    public int CoreUnparkEvents { get; init; }
    public int OffCpuWaitingCount { get; init; }
    public double OffCpuWaitingMs { get; init; }
    public int OffCpuMatchedStackCount { get; init; }
    public List<OffCpuWaitRow> OffCpuWaits { get; init; } = [];
    public List<KernelQueueWaitRow> KernelQueueWaits { get; init; } = [];
    public List<UsbEndpointActivityRow> UsbEndpointActivities { get; init; } = [];
    public List<DriverRow> DeviceStackDrivers { get; init; } = [];
    public List<CameraStreamActivityRow> CameraStreams { get; init; } = [];
    public int CameraVideoFrameCount { get; init; }
    public ulong CameraVideoBytesCopied { get; init; }
    public List<DisplayMonitorRow> Displays { get; init; } = [];
    public string? DisplayTopologyError { get; init; }
    public List<NetworkInterfaceUsageRow> NetworkInterfaces { get; init; } = [];
    public string? NetworkTopologyError { get; init; }
    public List<StorageDiskSnapshot> StorageTopology { get; init; } = [];
    public string? StorageTopologyError { get; init; }
    public List<GpuEngineActivityRow> GpuEngines { get; init; } = [];
    public List<GpuProcessActivityRow> GpuProcessActivities { get; init; } = [];
    public List<GpuProcessMemoryRow> GpuProcessMemory { get; init; } = [];
    public bool DwmMonitoringEnabled { get; init; }
    public DwmFrameSummary DwmFrames { get; init; } = new(0, 0, 0, 0, 0, 0, null, null, [], [], [], []);
    public List<FileIoActivityRow> FileIoActivities { get; init; } = [];
    public FileIoDiskCorrelationSummary FileIoDiskCorrelation { get; init; } = new(0, 0, 0, 0, 0, 0, 0, 0, []);
    public List<CameraDiskIoRow> CameraDiskIoActivities { get; init; } = [];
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
    public bool CameraMonitoringEnabled { get; init; }
    [JsonPropertyName("slo")]
    public List<SloRow> Slo { get; init; } = [];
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
