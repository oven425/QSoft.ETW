using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Dynamic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;


namespace QSoft.ETW;

internal static class EtwNativeConstants
{
    internal const uint PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000u;
    internal const uint PROCESS_TRACE_MODE_RAW_TIMESTAMP = 0x00001000u;
    internal const ulong InvalidProcessTraceHandle = ulong.MaxValue;
    internal const uint ERROR_SUCCESS = 0;
    internal const uint ERROR_INSUFFICIENT_BUFFER = 122;
    internal const ushort EVENT_HEADER_FLAG_32_BIT_HEADER = 0x0020;
    internal const uint EVENT_TRACE_CLOCK_PERFCOUNTER = 1;
    internal const uint EVENT_TRACE_CLOCK_SYSTEMTIME = 2;
    internal const uint EVENT_TRACE_CLOCK_CPUCYCLE = 3;
}

[InlineArray(32)]
internal struct WCharBuffer32
{
    private ushort _element0;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SYSTEMTIME
{
    public ushort wYear;
    public ushort wMonth;
    public ushort wDayOfWeek;
    public ushort wDay;
    public ushort wHour;
    public ushort wMinute;
    public ushort wSecond;
    public ushort wMilliseconds;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TIME_ZONE_INFORMATION
{
    public int Bias;
    public WCharBuffer32 StandardName;
    public SYSTEMTIME StandardDate;
    public int StandardBias;
    public WCharBuffer32 DaylightName;
    public SYSTEMTIME DaylightDate;
    public int DaylightBias;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ETW_BUFFER_CONTEXT
{
    public byte ProcessorNumber;
    public byte Alignment;
    public ushort LoggerId;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_TRACE_HEADER
{
    public ushort Size;
    public ushort FieldTypeFlags;
    public byte Type;
    public byte Level;
    public ushort Version;
    public int ThreadId;
    public int ProcessId;
    public long TimeStamp;
    public Guid Guid;
    public int KernelTime;
    public int UserTime;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_TRACE
{
    public EVENT_TRACE_HEADER Header;
    public uint InstanceId;
    public uint ParentInstanceId;
    public Guid ParentGuid;
    public nint MofData;
    public uint MofLength;
    public uint ClientContext;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TRACE_LOGFILE_HEADER
{
    public uint BufferSize;
    public uint Version;
    public uint ProviderVersion;
    public uint NumberOfProcessors;
    public long EndTime;
    public uint TimerResolution;
    public uint MaximumFileSize;
    public uint LogFileMode;
    public uint BuffersWritten;
    public TRACE_LOGFILE_HEADER_UNION LogInstance;
    public nint LoggerName;
    public nint LogFileName;
    public TIME_ZONE_INFORMATION TimeZone;
    public long BootTime;
    public long PerfFreq;
    public long StartTime;
    public uint ReservedFlags;
    public uint BuffersLost;
}

[StructLayout(LayoutKind.Explicit)]
internal struct TRACE_LOGFILE_HEADER_UNION
{
    [FieldOffset(0)]
    public Guid LogInstanceGuid;

    [FieldOffset(0)]
    public uint StartBuffers;

    [FieldOffset(4)]
    public uint PointerSize;

    [FieldOffset(8)]
    public uint EventsLost;

    [FieldOffset(12)]
    public uint CpuSpeedInMHz;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct EVENT_TRACE_LOGFILEW
{
    public nint LogFileName;
    public nint LoggerName;
    public long CurrentTime;
    public uint BuffersRead;
    public uint ProcessTraceMode;
    public EVENT_TRACE CurrentEvent;
    public TRACE_LOGFILE_HEADER LogfileHeader;
    public nint BufferCallback;
    public uint BufferSize;
    public uint Filled;
    public uint EventsLost;
    public delegate* unmanaged[Stdcall]<EVENT_RECORD*, void> EventRecordCallback;
    public uint IsKernelTrace;
    public nint Context;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_DESCRIPTOR
{
    public ushort Id;
    public byte Version;
    public byte Channel;
    public byte Level;
    public byte Opcode;
    public ushort Task;
    public ulong Keyword;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_HEADER
{
    public ushort Size;
    public ushort HeaderType;
    public ushort Flags;
    public ushort EventProperty;
    public uint ThreadId;
    public uint ProcessId;
    public long TimeStamp;
    public Guid ProviderId;
    public EVENT_DESCRIPTOR EventDescriptor;
    public ulong ProcessorTime;
    public Guid ActivityId;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_RECORD
{
    public EVENT_HEADER EventHeader;
    public ETW_BUFFER_CONTEXT BufferContext;
    public ushort ExtendedDataCount;
    public ushort UserDataLength;
    public nint ExtendedData;
    public nint UserData;
    public nint UserContext;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_HEADER_EXTENDED_DATA_ITEM
{
    public ushort Reserved1;
    public ushort ExtType;
    public ushort LinkageAndReserved2;
    public ushort DataSize;
    public ulong DataPtr;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PROPERTY_DATA_DESCRIPTOR
{
    public ulong PropertyName;
    public uint ArrayIndex;
    public uint Reserved;
}

[Flags]
internal enum PROPERTY_FLAGS : int
{
    PropertyStruct = 0x1,
    PropertyParamLength = 0x2,
    PropertyParamCount = 0x4,
    PropertyWBEMXmlFragment = 0x8,
    PropertyParamFixedLength = 0x10,
    PropertyParamFixedCount = 0x20,
    PropertyHasTags = 0x40,
    PropertyHasCustomSchema = 0x80,
}

[StructLayout(LayoutKind.Sequential)]
internal struct TRACE_EVENT_INFO
{
    public Guid ProviderGuid;
    public Guid EventGuid;
    public EVENT_DESCRIPTOR EventDescriptor;
    public int DecodingSource;
    public int ProviderNameOffset;
    public int LevelNameOffset;
    public int ChannelNameOffset;
    public int KeywordsNameOffset;
    public int TaskNameOffset;
    public int OpcodeNameOffset;
    public int EventMessageOffset;
    public int ProviderMessageOffset;
    public int BinaryXMLOffset;
    public int BinaryXMLSize;
    public int ActivityIDNameOffset;
    public int RelatedActivityIDNameOffset;
    public int PropertyCount;
    public int TopLevelPropertyCount;
    public int Flags;
}


[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_PROPERTY_INFO
{
    public PROPERTY_FLAGS Flags;
    public int NameOffset;
    public ushort InType;
    public ushort OutType;
    public int MapNameOffsetOrPadding;
    public ushort Count;
    public ushort Length;
    public int Reserved;
}

internal readonly record struct SchemaKey(Guid ProviderId, ushort Id, byte Version, byte Opcode);

public enum FileIoOpcode : byte
{
    Name = 0,
    NameCreate = 32,
    NameDelete = 35,
    NameRundown = 36,
    Create = 64,
    Cleanup = 65,
    Close = 66,
    Read = 67,
    Write = 68,
    SetInfo = 69,
    Delete = 70,
    Rename = 71,
    DirectoryEnumeration = 72,
    Flush = 73,
    QueryInfo = 74,
    FileSystemControl = 75,
    OperationEnd = 76,
    DirectoryNotification = 77,
}

/// <summary>
/// 對應 TDH (Trace Data Helper) 的 TDH_IN_TYPE,描述屬性原始資料的二進位格式/大小。
/// </summary>
internal enum TdhInType : ushort
{
    Null = 0,
    UnicodeString = 1,
    AnsiString = 2,
    Int8 = 3,
    UInt8 = 4,
    Int16 = 5,
    UInt16 = 6,
    Int32 = 7,
    UInt32 = 8,
    Int64 = 9,
    UInt64 = 10,
    Float = 11,
    Double = 12,
    Boolean = 13,
    Binary = 14,
    Guid = 15,
    Pointer = 16,
    FileTime = 17,
    SystemTime = 18,
    Sid = 19,
    HexInt32 = 20,
    HexInt64 = 21,
    /// <summary>MOF 固定長度 WCHAR 陣列(例如 SystemConfig 的 ComputerName/ProcessorName)。</summary>
    UnicodeChar = 306,
    AnsiChar = 307,
    WBEMSID = 310,
}

/// <summary>
/// 對應 TDH (Trace Data Helper) 的 TDH_OUT_TYPE,描述屬性的顯示/語意呈現方式。
/// </summary>
internal enum TdhOutType : ushort
{
    Null = 0,
    String = 1,
    DateTime = 2,
    Byte = 3,
    UnsignedByte = 4,
    Int = 6,
    UnsignedInt = 7,
    HexInt32 = 10,
    Pid = 12,
    Tid = 13,
    Port = 14,
    Ipv4 = 15,
    Guid = 21,
    HResult = 25,
    ErrorCode = 30,
}

internal readonly record struct CachedProperty(
    string Name,
    PROPERTY_FLAGS Flags,
    TdhInType InType,
    TdhOutType OutType,
    ushort Length);

internal sealed class CachedSchema
{
    public required nint NativeInfoPtr { get; init; }
    public required Dictionary<string, CachedProperty> Properties { get; init; }

    
}

public sealed class EtlReadResult
{
    public string SourceFilePath { get; internal set; } = string.Empty;
    public DateTime? TraceStartTime { get; set; }
    public DateTime? TraceEndTime { get; set; }
    public uint ProcessorCount { get; set; }
    /// <summary>
    /// 作業系統可用的實體記憶體總位元組數，取自 NT Kernel Logger 自動產生的
    /// SystemConfig CPU 事件；未包含該事件時為 0。
    /// </summary>
    public ulong UsableMemorySizeBytes { get; set; }
    /// <summary>SystemConfig CPU 事件記錄的系統分頁大小；未包含該事件時為 0。</summary>
    public uint MemoryPageSizeBytes { get; set; }
    public uint BuffersLost { get; set; }
    public uint EventsLost { get; set; }
    /// <summary>QueryPerformanceCounter 頻率(ticks/秒),取自 ETL 檔頭(TRACE_LOGFILE_HEADER.PerfFreq),
    /// 供外部自行換算 DPC/ISR 等事件內嵌的原始 QPC 時間戳記使用。未知時為 0。</summary>
    public long PerfFreq { get; set; }
    /// <summary>系統開機時間,取自 ETL 檔頭(TRACE_LOGFILE_HEADER.BootTime);未知時為 null。</summary>
    public DateTime? BootTime { get; set; }
    /// <summary>處理器基本頻率(MHz),取自 ETL 檔頭;未知時為 0。</summary>
    public uint CpuSpeedInMHz { get; set; }
    public EtlAnalysisResult? Analysis { get; set; }
    public List<ThreadInfo> Threads { get; } = [];
    public List<CSwitchEventInfo> CSwitchEvents { get; } = [];
    public List<ProfileEventInfo> ProfileEvents { get; } = [];
    public List<DpcEventInfo> DpcEvents { get; } = [];
    public List<DiskIoEventInfo> DiskIoEvents { get; } = [];
    public List<DiskIoEventInfo> DiskIoInitEvents { get; } = [];
    /// <summary>僅在訂閱配對回呼時統計。</summary>
    public int UnmatchedDiskIoInitializations { get; internal set; }
    /// <summary>僅在訂閱配對回呼時統計。</summary>
    public int UnmatchedDiskIoCompletions { get; internal set; }
    /// <summary>有訂閱 FileIO、FileIoOperation 或強型別 FileIO 回呼時統計，包括結束時仍未配對的開始事件。</summary>
    public int UnmatchedFileIoInitializations { get; internal set; }
    /// <summary>有訂閱 FileIO、FileIoOperation 或強型別 FileIO 回呼時統計。</summary>
    public int UnmatchedFileIoCompletions { get; internal set; }
}

public sealed class EtlAnalysisResult
{
    public List<string> DataQualityWarnings { get; } = [];
    public List<EtlProcessCpuSummary> ProcessCpuSummaries { get; } = [];
    public List<EtlProcessIoSummary> ProcessIoSummaries { get; } = [];
    public List<EtlProcessEnergySummary> ProcessEnergySummaries { get; } = [];
    public List<PowerMeterMetricSummary> PowerMeterMetricSummaries { get; } = [];
    public List<AddressSampleSummary> ProfileHotspots { get; } = [];
    public List<RoutineEventSummary> DpcHotspots { get; } = [];
    public List<RoutineEventSummary> InterruptHotspots { get; } = [];
    public int UnmatchedCpuIntervals { get; set; }
    public int UnmatchedDiskIoEvents { get; set; }
    public int UnattributedEnergyEventCount { get; set; }
    public int EnergyEventsWithoutRecognizedMetrics { get; set; }
    public int PowerMeterEventsWithoutRecognizedMetrics { get; set; }
}

/// <summary>單一數值樣本（時間點 + 數值），供圖表繪製使用。命名加上 Etl 前綴以避免與 WpfApp1.Models 的同名 UI 用型別混淆。</summary>
public readonly record struct EtlTimedSample(DateTime Timestamp, double Value);

public sealed class EtlProcessCpuSummary
{
    public required uint ProcessId { get; init; }
    public string ImageFileName { get; init; } = "<未關聯程序>";
    public TimeSpan EstimatedExecutionTime { get; set; }
    public int ScheduledCount { get; set; }
    public int DescheduledCount { get; set; }
    public Dictionary<byte, TimeSpan> ExecutionTimeByProcessor { get; } = [];
    public Dictionary<int, int> WaitReasonCounts { get; } = [];
    /// <summary>每個 CPU 執行區間的時間戳與耗時（毫秒），供時間序列圖表使用。</summary>
    public List<EtlTimedSample> Samples { get; } = [];
}

public sealed class EtlProcessIoSummary
{
    public required uint ProcessId { get; init; }
    public string ImageFileName { get; init; } = "<未關聯程序>";
    public int OperationCount { get; set; }
    public long? TotalBytes { get; set; }
    /// <summary>依 Opcode 判定為讀取的位元組數（Opcode 10）。</summary>
    public long? TotalReadBytes { get; set; }
    /// <summary>依 Opcode 判定為寫入的位元組數（Opcode 11）。</summary>
    public long? TotalWriteBytes { get; set; }
    public List<TimeSpan> Latencies { get; } = [];
    public Dictionary<string, int> OperationCounts { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int SlowOperationCount { get; set; }
    public int UnmatchedOperationCount { get; set; }
}

public enum PowerMetricKind
{
    Energy,
    Power,
    Charge,
    Rate,
    Capacity,
    Voltage,
    Current,
    Other,
}

public sealed class NumericMetricSummary
{
    public required string FieldName { get; init; }
    public required PowerMetricKind Kind { get; init; }
    public int SampleCount { get; private set; }
    public double Minimum { get; private set; } = double.PositiveInfinity;
    public double Maximum { get; private set; } = double.NegativeInfinity;
    public double Sum { get; private set; }
    public double FirstValue { get; private set; }
    public double LastValue { get; private set; }
    public DateTime FirstTimestamp { get; private set; }
    public DateTime LastTimestamp { get; private set; }

    public double Average => SampleCount == 0 ? 0 : Sum / SampleCount;

    public void Add(double value, DateTime timestamp)
    {
        if (SampleCount == 0)
        {
            FirstValue = value;
            FirstTimestamp = timestamp;
        }

        SampleCount++;
        Minimum = Math.Min(Minimum, value);
        Maximum = Math.Max(Maximum, value);
        Sum += value;
        LastValue = value;
        LastTimestamp = timestamp;
    }
}

public sealed class EtlProcessEnergySummary
{
    public uint? ProcessId { get; init; }
    public string ImageFileName { get; init; } = "<系統或未關聯>";
    public int EventCount { get; set; }
    public Dictionary<string, NumericMetricSummary> Metrics { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class PowerMeterMetricSummary
{
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required NumericMetricSummary Metric { get; init; }
}

public sealed class AddressSampleSummary
{
    public required ulong Address { get; init; }
    public int SampleCount { get; set; }
    public Dictionary<byte, int> SamplesByProcessor { get; } = [];
    public string ModuleName { get; set; } = "<未映射>";
    public ulong? ModuleRelativeAddress { get; set; }
}

public sealed class RoutineEventSummary
{
    public required ulong? Routine { get; init; }
    public int EventCount { get; set; }
    public Dictionary<byte, int> EventsByProcessor { get; } = [];
    public string ModuleName { get; set; } = "<未映射>";
    public ulong? ModuleRelativeAddress { get; set; }
    public List<EtlTimedSample> Samples { get; } = [];
}

public sealed class ProcessRecord
{
    public required uint ProcessId { get; init; }
    public uint ParentProcessId { get; init; }
    public uint SessionId { get; init; }
    public ulong ObjectAddress { get; init; }
    public ulong DirectoryTableBase { get; init; }
    public uint Flags { get; init; }
    public int? ExitCode { get; set; }
    public string UserSid { get; init; } = string.Empty;
    public string PackageFullName { get; init; } = string.Empty;
    public string ApplicationId { get; init; } = string.Empty;
    public ProcessRecord? Parent { get; internal set; }

    /// <summary>
    /// 程序建立時間。僅在追蹤期間內觀察到真正的 Start(而非 DCStart/rundown)時才會有值；
    /// 若此程序是透過 DCStart(追蹤開始前就已存在，只是被 rundown 掃描到)才第一次被觀察到，則維持 null。
    /// 對應 TraceProcessor 的 IProcess.CreateTime 語意，比照 <see cref="ThreadRecord.CreateTime"/> 已驗證過的作法
    /// (原本是 non-nullable DateTime、且未區分 DCStart，一律填入觀察到的時間戳記，與 TraceProcessor 不符，已修正)。
    /// </summary>
    public DateTime? StartTime { get; init; }

    /// <summary>
    /// 程序結束時間(僅真正的 Stop，opcode 2)。追蹤結束時仍未收到 Stop 者(程序仍存活)維持 null——
    /// 比照 <see cref="ThreadRecord.ExitTime"/> 已實測驗證的作法：ProcessDCStop(opcode 4)是追蹤結束當下的
    /// rundown，語意為「仍存活」而非「已終止」，不可比照真正的 Stop 設定此欄位(原本兩者混用、且會於收尾時
    /// 強制對所有仍存活的程序補上追蹤結束時間戳記，導致與 TraceProcessor 的 IProcess.ExitTime 不符，已修正)。
    /// </summary>
    public DateTime? EndTime { get; set; }
    public TimeSpan? Duration =>
        StartTime is DateTime startTime && EndTime is DateTime endTime
            ? endTime - startTime
            : null;
    public string ImageFileName { get; init; } = string.Empty;
    public string CommandLine { get; init; } = string.Empty;
    public List<ModuleInfo> Modules { get; } = [];
}

/// <summary>
/// 對應 TraceProcessor 的 ServiceState。Microsoft-Windows-Services EventId=105 與
/// SystemConfig/Services 事件使用 SERVICE_STATUS 的原始值 1~7，解析時會轉成此處的 0~6。
/// </summary>
public enum ServiceState : uint
{
    Stopped = 0,
    StartPending = 1,
    StopPending = 2,
    Running = 3,
    ContinuePending = 4,
    PausePending = 5,
    Paused = 6,
}

/// <summary>
/// 對應 TraceProcessor 的 ServiceStartType。EventId=105 的原始 SCM StartType 只有
/// Auto(2)/Demand(3)會直接參與映射；Auto 再依第一次 start transition 的 ExecutionPhase
/// 區分 Auto 與 DelayedAuto，其餘原始值對應 Unknown。
/// </summary>
public enum ServiceStartType : uint
{
    Unknown = 0,
    Auto = 1,
    DelayedAuto = 2,
    Demand = 3,
}

public enum ServiceTransitionType
{
    Start,
    Stop,
}

/// <summary>對應 TraceProcessor 的 IServiceGroup。</summary>
public sealed class ServiceGroupRecord
{
    public required string Name { get; init; }
    public required uint ThreadId { get; init; }
    public DateTime? StartTime { get; init; }
    public DateTime? StopTime { get; internal set; }
    public TimeSpan? Duration =>
        StartTime is DateTime start && StopTime is DateTime stop ? stop - start : null;
}

/// <summary>單一次服務狀態變化紀錄，對應 TraceProcessor 的 IServiceStateChange。</summary>
public sealed class ServiceStateChangeRecord
{
    public required DateTime Timestamp { get; init; }
    public required ServiceState State { get; init; }
    public required uint ProcessId { get; init; }
    public required string ImageName { get; init; }
    public required uint ServiceManagementThreadId { get; init; }
    public ProcessRecord? Process { get; internal set; }
    public ThreadRecord? ServiceManagementThread { get; internal set; }
    public ProcessRecord? ServiceManagementProcess { get; internal set; }

    /// <summary>EventId=105 的原始 ExecutionPhase；TraceProcessor 僅間接使用它判斷 DelayedAuto。</summary>
    public required uint ExecutionPhase { get; init; }

    /// <summary>EventId=105 的原始 SCM StartType；TraceProcessor 的 IServiceStateChange 不直接公開此欄位。</summary>
    public required uint RawStartType { get; init; }
}

/// <summary>對應 TraceProcessor 的 IServiceTransition.ServiceMainCallTimeRange。</summary>
public sealed class ServiceMainCallTimeRange
{
    public required DateTime StartTime { get; init; }
    public required DateTime EndTime { get; init; }
    public TimeSpan Duration => EndTime - StartTime;
}

/// <summary>對應 TraceProcessor 的 IServiceTransition。</summary>
public sealed class ServiceTransitionRecord
{
    public required ServiceTransitionType TransitionType { get; init; }
    public required ServiceStateChangeRecord StartEvent { get; init; }
    public ServiceStateChangeRecord? EndEvent { get; internal set; }
    public List<ServiceStateChangeRecord> Checkpoints { get; } = [];
    public ServiceMainCallTimeRange? ServiceMainCallTimeRange { get; internal set; }
}

/// <summary>單一服務的存續期間彙總資訊,對應 TraceProcessor 的 IService,由內建關聯引擎於解析過程中依 ServiceName 建立與更新。</summary>
public sealed class ServiceRecord
{
    public required string ServiceName { get; init; }
    public string Name => ServiceName;
    public ServiceGroupRecord? Group { get; internal set; }
    public string ImageFileName { get; set; } = string.Empty;
    /// <summary>
    /// 最近一次狀態變化回報的所在 ProcessId(服務可能因 svchost 共用行程而在不同啟動間換過 PID)。
    /// 原始事件回報 0 時(例如服務尚未指派/已停止)會如實保留為 0,不轉換成 null,
    /// 對應 TraceProcessor 的 IServiceStateChange.ProcessId(非 nullable,同樣保留原始 0 值)。
    /// 此欄位為 nullable 純粹是因為型別語意上允許「尚未收到任何狀態變化」，並非代表 0 的特殊處理。
    /// </summary>
    public uint? ProcessId { get; set; }
    public ServiceState? CurrentState { get; set; }
    public ServiceStartType? StartType { get; set; }
    public List<ServiceStateChangeRecord> StateChanges { get; } = [];
    public List<ServiceTransitionRecord> Transitions { get; } = [];
}

/// <summary>對應 TraceProcessor 的 IServiceSnapshot，來源為 SystemConfig/Services rundown。</summary>
public sealed class ServiceSnapshotRecord
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required string DisplayName { get; init; }
    public required string GroupName { get; init; }
    public required int ProcessId { get; init; }
    public required string ProcessName { get; init; }
    public required ServiceState State { get; init; }
}

/// <summary>
/// 對應 Windows MEMORY_PRIORITY_* 常數(winnt.h),文件記載的有效範圍為 1(VeryLow)~5(Normal)。
/// 已用 .NET 反射直接讀取 TraceProcessor 組件確認 IThread.PagePriority 底層列舉數值：
/// TraceProcessor 的 MemoryPriority 列舉數值範圍同樣是 1(VeryLow)~5(Normal)，與原始位元組完全相同，
/// 可直接轉換、不需位移(先前僅憑印出的列舉「名稱」比對誤判成需要 -1，已修正)。
/// 實測另外發現：少數執行緒(約 0.3%)的原始位元組實際為 0(非文件記載的 1-5 範圍)，
/// TraceProcessor 對此不做任何驗證、直接轉型成列舉(印出時因無對應名稱而顯示底層數值 0)；
/// 為與其逐筆比對一致，EtlFileReader 端也改為直接轉型、不篩選範圍(見 ThreadRecord.PagePriority 文件註解)，
/// 此列舉因此可能出現未定義的 0 這個值，呼叫端不應假設一定落在上述 5 個具名成員內。
/// </summary>
public enum ThreadMemoryPriority
{
    VeryLow = 1,
    Low = 2,
    Medium = 3,
    BelowNormal = 4,
    Normal = 5,
}

/// <summary>
/// 對應 Windows IO_PRIORITY_HINT 列舉(winnt.h),數值範圍 0(VeryLow)~4(Critical)。
/// 已實測擷取同一份 ETL 並與 TraceProcessor 的 IThread.IoPriority 實際輸出比對確認：
/// 數值定義與原始事件位元組完全相同，可直接轉換，不需位移。
/// </summary>
public enum ThreadIoPriority
{
    VeryLow = 0,
    Low = 1,
    Normal = 2,
    High = 3,
    Critical = 4,
}

/// <summary>
/// 單一執行緒存續期間的彙總資訊，對應 TraceProcessor 的 IThread，由 <see cref="EtlReaderPlugins"/> 內的
/// UseThreads() 內建關聯引擎依 ThreadId 建立與收尾(用法與呼叫順序同 <see cref="ProcessRecord"/>)。
/// 兩者的完整比對(型別欄位、優先權數值轉換公式、Name 語意)已於 2026-09 評估並實測驗證，詳見各屬性註解。
/// </summary>
public sealed class ThreadRecord
{
    public required uint ThreadId { get; init; }
    public required uint ProcessId { get; init; }

    /// <summary>
    /// 執行緒建立時間。僅在追蹤期間內觀察到真正的 Start(而非 DCStart/rundown)時才會有值；
    /// 若此執行緒是透過 DCStart(追蹤開始前就已存在，只是被 rundown 掃描到)才第一次被觀察到，則維持 null。
    /// 對應 TraceProcessor 的 IThread.CreateTime 語意——已實測驗證：同一份 ETL 中，透過 DCStart 觀察到的
    /// 既存執行緒(例如當下仍在執行的瀏覽器分頁執行緒)，TraceProcessor 回傳的 CreateTime 一律是 null。
    /// </summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>
    /// 執行緒結束時間(Stop 或 DCStop)。追蹤結束時仍未收到 Stop/DCStop 者(執行緒仍存活)維持 null，
    /// 刻意不像 <see cref="ProcessRecord.EndTime"/> 那樣在收尾時補上追蹤結束時間戳記——
    /// 已實測驗證：TraceProcessor 對於追蹤結束時仍存活的執行緒，IThread.ExitTime 就是 null，並不會補值。
    /// </summary>
    public DateTime? ExitTime { get; set; }

    /// <summary>CreateTime 與 ExitTime 皆有值時的存續時間，否則為 null(語意同 TraceProcessor 的 IThread.Duration)。</summary>
    public TimeSpan? Duration => CreateTime is DateTime start && ExitTime is DateTime end ? end - start : null;

    /// <summary>執行緒核心層堆疊基底位址(對應 TraceProcessor IThread.KernelStackRange.BaseAddress)。</summary>
    public ulong? StackBase { get; init; }

    /// <summary>執行緒核心層堆疊邊界位址(對應 TraceProcessor IThread.KernelStackRange.LimitAddress)。</summary>
    public ulong? StackLimit { get; init; }

    /// <summary>
    /// 執行緒使用者層堆疊基底位址(對應 TraceProcessor IThread.UserStackRange?.BaseAddress)。
    /// 純核心模式執行緒(例如 Idle Thread、System 行程內的核心工作執行緒)沒有使用者層堆疊，
    /// 原始事件對此一律回傳位元組 0，但 TraceProcessor 的 UserStackRange 型別是 Nullable&lt;AddressRange&gt;，
    /// 對這類執行緒回傳 null 而非位址 0；經比對確認語意相同、僅表示方式不同，故此處已將 0 正規化成 null。
    /// (核心層堆疊 StackBase/StackLimit 則每個執行緒都一定存在，故不做此正規化。)
    /// </summary>
    public ulong? UserStackBase { get; init; }

    /// <summary>執行緒使用者層堆疊邊界位址(對應 TraceProcessor IThread.UserStackRange?.LimitAddress)，0 正規化成 null 的理由同 <see cref="UserStackBase"/>。</summary>
    public ulong? UserStackLimit { get; init; }

    /// <summary>可執行處理器集合遮罩(對應 TraceProcessor IThread.ProcessorAffinity)。</summary>
    public ulong? ProcessorAffinity { get; init; }

    /// <summary>執行緒起始函式位址(對應 TraceProcessor IThread.StartAddress)。</summary>
    public ulong? StartAddress { get; init; }

    /// <summary>
    /// StartAddress 反查得到的模組檔名，查無對應模組時為 "&lt;未映射&gt;"。
    /// 對應 TraceProcessor IThread.StartFrame.Image.FileName 的「模組層級」部分——本專案未做 PDB 符號解析，
    /// 無法像 TraceProcessor 一樣進一步給出函式層級的 Symbol，屬「陽春版」StartFrame。
    /// </summary>
    public string StartAddressModuleName { get; set; } = "<未映射>";

    /// <summary>StartAddress 相對於所屬模組 ImageBase 的位移(RVA)，查無對應模組時為 null。</summary>
    public ulong? StartAddressModuleOffset { get; set; }

    /// <summary>執行緒環境區塊(TEB)位址(對應 TraceProcessor IThread.ThreadEnviromentBlockAddress)。</summary>
    public ulong? TebBase { get; init; }

    /// <summary>
    /// 服務索引標籤，取自原始事件的 SubProcessTag，僅在此執行緒隸屬於 svchost.exe 等共用服務行程時才有值
    /// (對應 TraceProcessor IThread.ServiceId)。原始 SubProcessTag 以 0 代表「無服務標籤」，
    /// 但 TraceProcessor 的 ServiceId(Nullable&lt;Int32&gt;)對此一律回傳 null 而非 0，
    /// 經反射確認兩者語意相同、僅表示方式不同，故此處已將 0 正規化成 null，與 TraceProcessor 一致。
    /// </summary>
    public uint? ServiceId { get; init; }

    /// <summary>排程優先權(對應 TraceProcessor IThread.BasePriority)，數值與原始事件相同，無需轉換。</summary>
    public int? BasePriority { get; init; }

    /// <summary>
    /// 記憶體分頁優先權(對應 TraceProcessor IThread.PagePriority)，由 <see cref="ThreadStartStopEventInfo.PagePriority"/>
    /// 直接轉型而來，換算公式與驗證方式見 <see cref="ThreadMemoryPriority"/> 文件註解。
    /// 僅在 Start/DCStart payload 為截斷版本(<see cref="ThreadStartStopEventInfo.PagePriority"/> 本身為 null)時才是 null，
    /// 其餘情況(含原始位元組為文件未記載的 0)一律直接轉型、不篩選範圍，比照 TraceProcessor 的作法。
    /// </summary>
    public ThreadMemoryPriority? PagePriority { get; init; }

    /// <summary>
    /// IO 優先權提示(對應 TraceProcessor IThread.IoPriority)，由 <see cref="ThreadStartStopEventInfo.IoPriority"/>
    /// 直接轉換而來(數值定義相同，無需位移)，驗證方式見 <see cref="ThreadIoPriority"/> 文件註解。
    /// </summary>
    public ThreadIoPriority? IoPriority { get; init; }

    /// <summary>
    /// 執行緒名稱(對應 TraceProcessor IThread.Name)。沒有名稱時為 null，語意與驗證方式見
    /// <see cref="ThreadStartStopEventInfo.Name"/> 文件註解。
    /// </summary>
    public string? Name { get; set; }
}
/// <summary>
/// 對應 TraceProcessor 的 PowerSourceType:解碼自 Event 37 的 RecordFlags 位 0x1,標示本次估算週期當下的供電來源。
/// </summary>
public enum PowerSourceType
{
    /// <summary>使用市電/外接電源(RecordFlags 位 0x1 未設定)。</summary>
    AC,

    /// <summary>使用電池供電(RecordFlags 位 0x1 已設定)。</summary>
    DC,
}

public sealed class EnergyEstimationInterval
{
    /// <summary>
    /// 回報此筆能耗的 ProcessId(來自 Event 37 的 EventHeader.ProcessId,即「呼叫 EventWrite 寫入此事件的行程」)。
    /// 注意:這通常是 Energy Estimation Engine 服務本身的宿主行程 PID,並非 <see cref="ImageName"/> 所指應用程式的 PID
    /// ──實測同一次擷取中所有記錄的 ProcessId 皆相同,可見其不具備「區分不同應用程式」的作用。
    /// TraceProcessor 的 IEnergyEstimationInterval 也沒有對應的數值型 PID 欄位,佐證此設計:
    /// 它完全以字串(ConsumerId,即 AppName 原文)分辨消耗者身分,不依賴 PID。
    /// </summary>
    public required uint ProcessId { get; init; }

    /// <summary>
    /// 對應 TraceProcessor 的 ImageName;來源事件的 AppName 欄位原文(未經任何加工),可能為空字串。
    /// 注意與 TraceProcessor 的差異(反組譯 EnergyEstimationIntervalFlyweight 證實):TraceProcessor 的
    /// ImageName 是取 AppName 第一個空白字元前的子字串(例如 AppName="svchost.exe [NetworkService] [Dnscache]"
    /// 時,TraceProcessor.ImageName 只會是 "svchost.exe";本欄位則原封不動保留整段字串)。TraceProcessor 另有
    /// 本類別未提供的對應欄位:ServiceGroup/ServiceName(當 AppName 以 "svchost.exe" 開頭且含中括號時,解析出
    /// 所屬服務群組/服務名稱)、OtherConsumerName(當該筆記錄無法對應到真實行程/路徑時使用,即虛擬耗能項目,
    /// 如上方類別註解提到的 RAPL/EMI 匯總項)。
    /// </summary>
    public string ImageName { get; init; } = string.Empty;

    /// <summary>本次估算週期結束時間,即 Event 37 的 Timestamp。</summary>
    public required DateTime StartTime { get; init; }

    /// <summary>本次估算週期結束時間(即 Event 37 的 Timestamp);StartTime 則是從此時間往前推 TimeInMSec 毫秒推算而來。</summary>
    public required DateTime StopTime { get; init; }

    public ulong CpuEnergy { get; init; }
    public ulong DisplayEnergy { get; init; }
    public ulong DiskEnergy { get; init; }
    public ulong NetworkEnergy { get; init; }
    public ulong MobileBroadbandEnergy { get; init; }

    public ulong LossEnergy { get; init; }
    public ulong OtherEnergy { get; init; }

    public ulong SystemOnChipEnergy { get; init; }

    public ulong TotalEnergy { get; init; }

    /// <summary>依 TotalEnergy 除以本次週期時長換算的平均功率(毫瓦,mW);週期時長為 0 時回傳 0。</summary>
    public double TotalPowerMilliwatts { get; init; }

    /// <summary>解碼自 RecordFlags 位 0x2:本次週期是否使用電池(螢幕開啟)。</summary>
    public bool IsScreenOn { get; init; }

    /// <summary>解碼自 RecordFlags 位 0x4:本次週期省電模式是否啟用。</summary>
    public bool IsBatterySaverActive { get; init; }

    public bool IsApplicationInForeground { get; init; }

    public PowerSourceType SourceType { get; init; }

    public ushort UserId { get; init; }
}

public sealed class EnergyMeasurementInterval
{
    /// <summary>能源計量通道的穩定識別碼,來自 Event 2/4 共用的 MeterId 欄位,可作為兩者的 join key。</summary>
    public required ulong MeterId { get; init; }

    /// <summary>
    /// 對應 TraceProcessor 的 ChannelName;取自 <see cref="PowerMeterPollingEventInfo_2"/> 的 ChannelName
    /// (例如 SYSTEM_PVBAT、CPU_VCCSA_1)。若尚未收到對應 MeterId 的 Rundown 事件,以 "0x{MeterId:X}" 代替。
    /// </summary>
    public required string ChannelName { get; init; }

    /// <summary>本區間起始時間,即前一筆讀數的 Timestamp。</summary>
    public required DateTime StartTime { get; init; }

    /// <summary>本區間結束時間,即本筆讀數的 Timestamp。</summary>
    public required DateTime StopTime { get; init; }

    /// <summary>
    /// 本區間耗能(單位:毫焦耳 mJ),由硬體回報的 AbsoluteEnergy(單位為 picowatt-hours,任意零點)前後兩筆差值換算而來:
    /// 1 picowatt-hour = 3600 picojoule = 3.6×10⁻⁶ mJ。AbsoluteEnergy 為遞增累加值,理論上不會倒退;
    /// 若因硬體重置等原因偵測到負差值,此處以 0 計。
    /// </summary>
    public required double TotalEnergy { get; init; }

    /// <summary>依 TotalEnergy 除以區間時長換算的平均功率(毫瓦,mW);區間時長為 0 時回傳 0。</summary>
    public required double TotalPowerMilliwatts { get; init; }
}

/// <summary>
/// DPC(Deferred Procedure Call)執行型態,對應 TraceProcessor 的 DeferredProcedureCallType,
/// 但 TraceProcessor 只有 Normal/Timer 兩種值。EtlFileReader 額外保留 <see cref="ThreadedDpc"/>,
/// 反映 PerfInfoThreadedDPC(Opcode 66)與 PerfInfoDPC(Opcode 68)實際上是不同 Opcode 的原始事實。
/// 與 TraceProcessor 比對時,<see cref="ThreadedDpc"/> 應併入 <see cref="Normal"/> 才是對等比較
/// (見 ConsoleApp_Test 示範程式的比對邏輯)。
/// </summary>
public enum EtlDeferredProcedureCallType
{
    Normal,
    Timer,
    ThreadedDpc,
}

/// <summary>
/// 單一次 ISR(Interrupt Service Routine)執行區間,對應 TraceProcessor 的 IInterruptServiceRoutineInterval。
/// 由 <see cref="EtlReaderPlugins.InterruptHandlingDataSourceExtensions.UseInterruptHandlingData"/> 建立;
/// 原始資料來自 <see cref="EtlFileReader.PerfInfoISR"/>(<see cref="InterruptEventInfo"/>)。
/// </summary>
public sealed class InterruptServiceRoutineInterval
{
    /// <summary>ISR 開始執行時間；由事件 payload 的 InitialTime 依 ETL clock type 直接換算。</summary>
    public required DateTime StartTime { get; init; }

    /// <summary>ISR 執行完成時間,即原始事件的 Timestamp(傳統 PerfInfo ISR 事件於執行完成當下才會記錄)。</summary>
    public required DateTime StopTime { get; init; }

    public required byte Processor { get; init; }
    public ulong? HandlerRoutineAddress { get; init; }

    /// <summary>依 <see cref="HandlerRoutineAddress"/> 反查得到的模組(驅動程式)檔名;查無對應模組時為 "&lt;未映射&gt;"。</summary>
    public string HandlerModuleName { get; init; } = "<未映射>";

    /// <summary>
    /// 由 <see cref="HandlerRoutineAddress"/>、映像範圍與選用的 DbgHelp 符號解析結果合成的單一 frame。
    /// 這不是完整 ISR 呼叫堆疊；Routine 不存在時為 null。
    /// </summary>
    public HandlerStackFrameInfo? HandlerStackFrame { get; init; }

    public byte? Vector { get; init; }
    public byte? ReturnValue { get; init; }

    /// <summary>
    /// 對應 TraceProcessor 以 StopTime-StartTime 換算的耗時(毫秒)。
    /// 由原始完成時間與 payload InitialTime 的差值直接換算，語意對應 TraceProcessor。
    /// </summary>
    public double DurationMSec => (StopTime - StartTime).TotalMilliseconds;
}

/// <summary>
/// 單一次 DPC(Deferred Procedure Call)執行區間,對應 TraceProcessor 的 IDeferredProcedureCallInterval。
/// 由 <see cref="EtlReaderPlugins.InterruptHandlingDataSourceExtensions.UseInterruptHandlingData"/> 建立;
/// 原始資料來自 <see cref="EtlFileReader.PerfInfoDPC"/>/<see cref="EtlFileReader.PerfInfoThreadedDPC"/>/
/// <see cref="EtlFileReader.PerfInfoTimerDPC"/>(<see cref="DpcEventInfo"/>)。
/// </summary>
public sealed class DeferredProcedureCallInterval
{
    /// <summary>DPC 開始執行時間；由事件 payload 的 InitialTime 依 ETL clock type 直接換算。</summary>
    public required DateTime StartTime { get; init; }

    /// <summary>DPC 執行完成時間,即原始事件的 Timestamp。</summary>
    public required DateTime StopTime { get; init; }

    public required byte Processor { get; init; }
    public ulong? HandlerRoutineAddress { get; init; }
    public string HandlerModuleName { get; init; } = "<未映射>";
    /// <summary>
    /// 由 <see cref="HandlerRoutineAddress"/>、映像範圍與選用的 DbgHelp 符號解析結果合成的單一 frame。
    /// 這不是完整 DPC 呼叫堆疊；Routine 不存在時為 null。
    /// </summary>
    public HandlerStackFrameInfo? HandlerStackFrame { get; init; }
    public required EtlDeferredProcedureCallType CallType { get; init; }

    /// <summary>
    /// 對應 TraceProcessor 以 StopTime-StartTime 換算的耗時(毫秒)。
    /// 由原始完成時間與 payload InitialTime 的差值直接換算，語意對應 TraceProcessor。
    /// </summary>
    public double DurationMSec => (StopTime - StartTime).TotalMilliseconds;
}

/// <summary>
/// 單一次系統記憶體用量快照,對應 TraceProcessor 的 IMemoryUtilizationSnapshot。由
/// <see cref="EtlReaderPlugins.MemoryUtilizationDataSourceExtensions.UseMemoryUtilizationData"/> 建立。
/// 來源為 Microsoft-Windows-Kernel-Memory 提供者(<see cref="TraceSessionBuilder.KernelMemoryProviderGuid"/>)
/// Event Id=1 Version=1(MemInfo),須以該 GUID 搭配 <see cref="TraceSessionBuilder.KernelMemoryMemInfoKeyword"/>
/// 關鍵字擷取才會有此事件——與 <see cref="TraceSessionBuilder.SystemMemoryProviderGuid"/>(System Memory
/// Provider,僅是啟用用的控制平面 GUID,依官方文件其輸出事件不會標示為該 GUID)是兩個不同的提供者,
/// 已透過實際擷取驗證(啟用 SystemMemoryProviderGuid 並不會產生本事件)。
///
/// 所有 XxxPageCount 皆為「4KB 分頁數」,乘上 <see cref="PageSizeBytes"/> 即為位元組數,對應 TraceProcessor
/// DataSize 型別欄位的位元組語意。欄位名稱、型別、陣列長度(PriorityLevels)均已用本機實際擷取
/// (TdhGetPropertySize/TdhGetProperty)驗證,UserDataLength 209 bytes = 1(PriorityLevels)+5×8(單一分頁數
/// 欄位)+8×8(StandbyPriorityPageCounts)+8×8(RepurposedPriorityPageCounts)+5×8(其餘單一分頁數欄位)。
///
/// <see cref="RepurposedPriorityPageCounts"/> 是 MemInfo 事件中的單調累計計數器；
/// <see cref="RepurposedSubListPageCounts"/> 則是相鄰快照的逐優先權差值，第一筆為 0，
/// 對應 TraceProcessor 的 RepurposedSubListSizes。<see cref="InUsePageCount"/> 由 ETL 的
/// SystemConfig CPU 事件 MemSize 總頁數扣除 Zero/Free/Modified/ModifiedNoWrite/Bad/Standby 清單計算。
/// </summary>
public sealed class MemoryUtilizationEventInfo
{
    public const long PageSizeBytes = 4096;

    public required DateTime Timestamp { get; init; }

    public required byte PriorityLevels { get; init; }

    public long ZeroPageCount { get; init; }
    public long FreePageCount { get; init; }
    public long ModifiedPageCount { get; init; }
    public long ModifiedNoWritePageCount { get; init; }
    public long BadPageCount { get; init; }

    public IReadOnlyList<long> StandbyPriorityPageCounts { get; init; } = [];

    public IReadOnlyList<long> RepurposedPriorityPageCounts { get; init; } = [];

    public long ModifiedPageFilePageCount { get; init; }
    public long PagedPoolPageCount { get; init; }
    public long NonPagedPoolPageCount { get; init; }
    public long MdlPageCount { get; init; }
    public long CommitPageCount { get; init; }

    /// <summary>對應 TraceProcessor InUseListSize 的分頁數。</summary>
    public long InUsePageCount { get; internal set; }

    public long StandbyTotalPageCount => Sum(StandbyPriorityPageCounts);

    /// <summary>優先權 0 到 5 的 standby 分頁總數，對應 NonSuperfetchStandbyListSize。</summary>
    public long NonSuperfetchStandbyPageCount => Sum(StandbyPriorityPageCounts.Take(6));

    /// <summary>各優先權自上一筆快照後增加的 repurposed 分頁數，第一筆全部為 0。</summary>
    public IReadOnlyList<long> RepurposedSubListPageCounts { get; internal set; } = [];

    /// <summary>所有 <see cref="RepurposedSubListPageCounts"/> 的總和。</summary>
    public long RepurposedTotalPageCount => Sum(RepurposedSubListPageCounts);

    private static long Sum(IEnumerable<long> values)
    {
        long total = 0;
        foreach (long value in values)
        {
            total += value;
        }

        return total;
    }
}

public readonly record struct ProcessInfo
{
    public UIntPtr UniqueProcessKey { get; init; }
    public uint ProcessId { get; init; }
    public uint ParentId { get; init; }
    public uint SessionId { get; init; }
    public int ExitStatus { get; init; }
    public UIntPtr DirectoryTableBase { get; init; }
    public uint Flags { get; init; }
    /// <summary>使用者 SID 字串(例如 "S-1-5-21-..."),無法解析時為空字串。</summary>
    public string UserSID { get; init; }
    public string ImageFileName { get; init; }
    public string CommandLine { get; init; }
    public string PackageFullName { get; init;  }
    public string ApplicationId { get; init; }    
    public DateTime TimeStamp { get; init; }
}

public readonly record struct ProcessTerminateInfo
{
    public uint ProcessId { get; init; }
    public DateTime TimeStamp { get; init; }
}


public readonly record struct ProcessCounterEventInfo
{
    public DateTime Timestamp { get; init; }
    public ushort EventId { get; init; }
    public byte Version { get; init; }
    public byte Opcode { get; init; }
    public uint ProcessId { get; init; }
    public uint PageFaultCount { get; init; }
    public uint HandleCount { get; init; }
    public ulong PeakVirtualSize { get; init; }
    public ulong PeakWorkingSetSize { get; init; }
    public ulong PeakPagefileUsage { get; init; }
    public ulong QuotaPeakPagedPoolUsage { get; init; }
    public ulong QuotaPeakNonPagedPoolUsage { get; init; }
    public ulong VirtualSize { get; init; }
    public ulong WorkingSetSize { get; init; }
    public ulong PagefileUsage { get; init; }
    public ulong QuotaPagedPoolUsage { get; init; }
    public ulong QuotaNonPagedPoolUsage { get; init; }
    public ulong PrivatePageCount { get; init; }
}

public readonly record struct ServiceStatusChangeEventInfo
{
    public DateTime Timestamp { get; init; }
    public uint ExecutionPhase { get; init; }
    public uint CurrentState { get; init; }
    public uint StartType { get; init; }
    public uint ProcessId { get; init; }
    public string ServiceName { get; init; }
    public string ImageName { get; init; }
    public uint ServiceManagementThreadId { get; init; }
}

public readonly record struct ServiceGroupEventInfo
{
    public DateTime Timestamp { get; init; }
    public bool IsStart { get; init; }
    public uint ThreadId { get; init; }
    public string GroupName { get; init; }
}

public readonly record struct ServiceMainEventInfo
{
    public DateTime Timestamp { get; init; }
    public bool IsStart { get; init; }
    public string ServiceName { get; init; }
}

public readonly record struct ServiceSnapshotEventInfo
{
    public uint ProcessId { get; init; }
    public uint CurrentState { get; init; }
    public uint SubProcessTag { get; init; }
    public string ServiceName { get; init; }
    public string DisplayName { get; init; }
    public string ProcessName { get; init; }
    public string LoadOrderGroup { get; init; }
}

public sealed class ModuleInfo
{
    public required uint ProcessId { get; init; }
    public required DateTime LoadTime { get; init; }
    public DateTime? UnloadTime { get; set; }
    public string FileName { get; init; } = string.Empty;
    public required ulong ImageBase { get; init; }
    public required ulong ImageSize { get; init; }
    public ulong? DefaultBase { get; init; }
    public uint? ImageCheckSum { get; init; }
    public uint? TimeDateStamp { get; init; }
    /// <summary>由合併 ETL 的 DbgID_RSDS 事件提供；可用於無原始映像檔時從符號伺服器精確搜尋 PDB。</summary>
    public Guid? PdbGuid { get; set; }
    public uint? PdbAge { get; set; }
    public string? PdbFileName { get; set; }
    public uint? LoadingThreadId { get; init; }
    public uint? UnloadingThreadId { get; set; }
    public bool IsRundown { get; set; }
}

public sealed class DiskIoEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public IReadOnlyDictionary<string, string> Properties { get; init; } = new Dictionary<string, string>();
}

public sealed class DiskIoOperation
{
    public required DateTime Timestamp { get; init; }
    public DateTime? StartedAt { get; init; }
    public DateTime? CompletedAt { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string? CorrelationId { get; init; }
    public ulong? TransferSize { get; init; }
    public string? Operation { get; init; }
    public double? LatencyMilliseconds { get; init; }
    public required string MatchStatus { get; init; }
}

public enum DiskIoKind : byte
{
    Read,
    Write,
    Flush,
}

/// <summary>MemInfoWS 快照中單一行程的記憶體用量(單位:4KB 分頁)。</summary>
public readonly record struct ProcessWorkingSetEntry
{
    public uint ProcessId { get; init; }
    public long WorkingSetPageCount { get; init; }
    public long CommitPageCount { get; init; }
    public long VirtualSizePageCount { get; init; }
    /// <summary>私用工作集,即工作管理員「記憶體(作用中的私用工作集)」欄位。</summary>
    public long PrivateWorkingSetPageCount { get; init; }
}

/// <summary>Kernel-Memory MemInfoWS(Event Id=2)的一次全行程快照。<see cref="Processes"/> 為新配置陣列,可在回呼後保留。</summary>
public readonly record struct MemoryWorkingSetSnapshotEventInfo
{
    public DateTime Timestamp { get; init; }
    public byte Version { get; init; }
    public IReadOnlyList<ProcessWorkingSetEntry> Processes { get; init; }
}

/// <summary>
/// Kernel DiskIo 完成事件(EVENT_TRACE_FLAG_DISK_IO;opcode 10 Read / 11 Write / 14 FlushBuffers)。
/// 完成事件常在 DPC/ISR 情境觸發,事件標頭的 ProcessId/ThreadId 通常不是發出 I/O 的行程;
/// 應以 <see cref="IssuingThreadId"/>(Version 3 起提供)對應執行緒→行程,與 TraceProcessor/TraceEvent 作法一致。
/// </summary>
public readonly record struct DiskIoCompleteEventInfo
{
    public DateTime Timestamp { get; init; }
    public DiskIoKind Kind { get; init; }
    public byte Opcode { get; init; }
    public DiskIoOpcode EventType => (DiskIoOpcode)Opcode;
    public byte Version { get; init; }
    public ushort Processor { get; init; }
    public uint HeaderProcessId { get; init; }
    public uint HeaderThreadId { get; init; }
    public uint DiskNumber { get; init; }
    public uint IrpFlags { get; init; }
    public uint TransferSize { get; init; }
    public long ByteOffset { get; init; }
    public ulong FileObject { get; init; }
    public ulong Irp { get; init; }
    /// <summary>以下可選欄位區分真實的零與 schema 缺欄／讀取失敗。</summary>
    public uint? DiskNumberValue { get; init; }
    public uint? IrpFlagsValue { get; init; }
    public uint? TransferSizeValue { get; init; }
    public long? ByteOffsetValue { get; init; }
    public ulong? FileObjectValue { get; init; }
    public ulong? IrpValue { get; init; }
    public DiskIrpFlags? Flags => IrpFlagsValue is uint flags ? (DiskIrpFlags)flags : null;
    /// <summary>I/O 從送出到完成的時間(QPC 單位原始值)。</summary>
    public ulong HighResResponseTimeRaw { get; init; }
    /// <summary>HighResResponseTime 欄位存在且成功讀取。</summary>
    public bool HasHighResResponseTime { get; init; }
    /// <summary>以 ETL 檔頭 PerfFreq 換算的 I/O 回應時間(毫秒);無法換算時為 null。</summary>
    public double? ResponseTimeMSec { get; init; }
    /// <summary>發出 I/O 的執行緒(DiskIo Version 3 起);舊版本為 null。</summary>
    public uint? IssuingThreadId { get; init; }
    /// <summary>Flush 事件沒有讀寫大小、位移或 FileObject 欄位。</summary>
    public bool HasReadWriteFields { get; init; }
    public ushort EventId { get; init; }
}

public enum NetworkProtocol : byte
{
    Tcp,
    Udp,
}

public enum NetworkDirection : byte
{
    Send,
    Receive,
}

/// <summary>
/// Kernel TcpIp/UdpIp 傳送/接收事件(EVENT_TRACE_FLAG_NETWORK_TCPIP;opcode 10 Send / 11 Recv,
/// IPv6 為 26 / 27)。<see cref="ProcessId"/> 取自 payload 的 PID 欄位(標頭 PID 不可靠);
/// 連接埠已由網路位元組順序轉為主機順序。
/// </summary>
public readonly record struct TcpIpTransferEventInfo
{
    public DateTime Timestamp { get; init; }
    public NetworkProtocol Protocol { get; init; }
    public NetworkDirection Direction { get; init; }
    public bool IsIPv6 { get; init; }
    public byte Opcode { get; init; }
    public uint ProcessId { get; init; }
    public uint Size { get; init; }
    public ushort SourcePort { get; init; }
    public ushort DestinationPort { get; init; }
    /// <summary>daddr 是否為 loopback(127.0.0.0/8、::1、::ffff:127.x);payload 缺 daddr 或為全零時為 null。</summary>
    public bool? IsLoopback { get; init; }
}

/// <summary>Kernel TcpIp payload 位址(網路位元組序)的 loopback 判定。</summary>
public static class TcpIpAddress
{
    /// <summary>raw 為 payload 中 IPv4 daddr 的原始 UInt32(記憶體順序即網路順序);0 表示未知。</summary>
    public static bool? IsLoopbackIPv4(uint raw) => raw == 0 ? null : (raw & 0xFF) == 127;

    public static bool? IsLoopbackIPv6(ReadOnlySpan<byte> address)
    {
        if (address.Length != 16 || !address.ContainsAnyExcept((byte)0)) return null;
        if (!address[..15].ContainsAnyExcept((byte)0) && address[15] == 1) return true;
        bool mapped = !address[..10].ContainsAnyExcept((byte)0) && address[10] == 0xFF && address[11] == 0xFF;
        return mapped && address[12] == 127;
    }
}

public enum TcpIpControlKind : byte
{
    Connect,
    Disconnect,
    Retransmit,
    Accept,
    Reconnect,

    /// <summary>opcode 17 TcpIp/Fail;只有 <see cref="TcpIpControlEventInfo.FailureCode"/>,沒有 PID 與連接埠。</summary>
    Fail,
}

/// <summary>
/// Kernel TcpIp 連線控制事件(EVENT_TRACE_FLAG_NETWORK_TCPIP):opcode 12/28 Connect、13/29 Disconnect、
/// 14/30 Retransmit、15/31 Accept、16/32 Reconnect、17 Fail(IPv6 為後者)。連接埠已轉為主機順序。
/// </summary>
public readonly record struct TcpIpControlEventInfo
{
    public DateTime Timestamp { get; init; }
    public TcpIpControlKind Kind { get; init; }
    public bool IsIPv6 { get; init; }
    public byte Opcode { get; init; }
    public uint ProcessId { get; init; }
    public ushort SourcePort { get; init; }
    public ushort DestinationPort { get; init; }
    public uint FailureCode { get; init; }
    /// <summary>daddr 是否為 loopback;Fail 事件或缺 daddr 時為 null。</summary>
    public bool? IsLoopback { get; init; }
}

/// <summary>
/// NT Kernel Logger 自動產生的 SystemConfig rundown 事件(CPU、Processors、PhyDisk、LogDisk、NIC、Video、
/// Platform、Virtualization 等)。<see cref="Properties"/> 為 TDH 解出的純量欄位(字串或十進位數字字串)。
/// </summary>
public readonly record struct SystemConfigEventInfo
{
    public DateTime Timestamp { get; init; }
    public byte Opcode { get; init; }
    public byte Version { get; init; }
    public IReadOnlyDictionary<string, string> Properties { get; init; }
}

/// <summary>
/// Microsoft-Windows-Kernel-Processor-Power Event 111 (DeliveredPerfChange,keyword 0x80 PerfDiag)。
/// 每個 PPM 檢查週期(約 30 ms)每顆邏輯處理器一筆;<see cref="DeliveredFrequency"/> 為相對於基本頻率的百分比,
/// 涵蓋事件時間往前 <see cref="DurationInUs"/> 微秒的區間。
/// </summary>
public readonly record struct ProcessorDeliveredPerformanceEventInfo
{
    public DateTime Timestamp { get; init; }
    public ushort Group { get; init; }
    public uint Number { get; init; }
    public uint DeliveredPerformance { get; init; }
    public uint DeliveredFrequency { get; init; }
    public uint DurationInUs { get; init; }
}

/// <summary>系統電源/散熱狀態變化的種類(<see cref="SystemPowerEventInfo.Kind"/>)。</summary>
public enum SystemPowerEventKind
{
    /// <summary>Kernel-Power 42 PreSleepNotification:即將進入 S3/S4。</summary>
    SleepEnter,
    /// <summary>Kernel-Power 107 PostSleepNotification:已從睡眠恢復。</summary>
    SleepResume,
    /// <summary>Kernel-Power 59:進入離開模式(Away Mode)。</summary>
    AwayModeEnter,
    /// <summary>Kernel-Power 506 CsEnterReason:進入新式待命。</summary>
    ModernStandbyEnter,
    /// <summary>Kernel-Power 507 CsExitReason:結束新式待命(含 DurationInUs、DripsResidencyInUs、EnergyDrain)。</summary>
    ModernStandbyExit,
    /// <summary>Kernel-Power 187:使用者模式呼叫 SetSuspendState/SetSystemPowerState。</summary>
    PowerActionRequested,
    /// <summary>Kernel-Power 566 SystemSessionSwitch:系統工作階段(螢幕開/關、待命)切換。</summary>
    SystemSessionSwitch,
    /// <summary>Kernel-Power 172:待命中網路連線能力狀態。</summary>
    StandbyConnectivityChange,
    /// <summary>Kernel-Power 105 AcDcStateChange:AC/電池切換(AcOnline、RemainingCapacity、FullChargeCapacity)。</summary>
    PowerSourceChange,
    /// <summary>UMPO 12 PowerSchemeChanged:某行程變更電源計畫(ProcessPath、OldSchemeGuid、NewSchemeGuid)。</summary>
    PowerSchemeChanged,
    /// <summary>UMPO 51 OverlayPowerSchemeChanged:電源模式(最佳效能/平衡/省電)變更。</summary>
    PowerModeOverlayChanged,
    /// <summary>UMPO 22:重新套用電源設定。</summary>
    PowerSettingsReapplied,
    /// <summary>Kernel-Power 80 CoolingModeChange:熱區主動/被動散熱模式切換。</summary>
    ThermalCoolingModeChange,
    /// <summary>Kernel-Power 82/114(Operational)、81/113(Diagnostic):熱區被動散熱(CPU 降頻,含 _PSV、_TMP 單位 0.1K)。</summary>
    ThermalPassiveCooling,
    /// <summary>Kernel-Power 84/116(Operational)、83/115(Diagnostic):熱區主動散熱(風扇)。</summary>
    ThermalActiveCooling,
    /// <summary>Kernel-ACPI 4:熱區警戒點(_PSV/_ACx/_HOT/_CRT)變更。</summary>
    AcpiThermalTripPointChange,
    /// <summary>Kernel-ACPI 5/6/8:主動散熱裝置(風扇)開關。</summary>
    AcpiCoolingDevicePower,
    /// <summary>Kernel-ACPI 9:被動散熱裝置節流百分比(Throttle)。</summary>
    AcpiDevicePassiveCooling,
    /// <summary>Kernel-ACPI 10:散熱裝置狀態 rundown。</summary>
    AcpiDeviceCoolingRundown,
    /// <summary>Kernel-ACPI 20:ACPI 裝置重設。</summary>
    AcpiDeviceReset,
    /// <summary>Kernel-Power 91(Operational)/90(Diagnostic):處理器被核心電源管理員以外的機制節流(ThrottleMSR)。</summary>
    ExternalProcessorThrottle,
    /// <summary>Kernel-Processor-Power 7/8/37/38:處理器速度受系統韌體限制(CapDurationInSeconds、PpcChanges…)。</summary>
    FirmwareFrequencyCap,
    /// <summary>Kernel-Processor-Power 136:處理器效能狀態控制在降級狀態運作。</summary>
    ProcessorPerfStatesDegraded,
    /// <summary>Kernel-Power 95:系統計時器解析度已變更(NewResolution,100 ns)。</summary>
    TimerResolutionChanged,
    /// <summary>Kernel-Power 96:計時器解析度 rundown(CurrentPeriod/MinimumPeriod/MaximumPeriod)。</summary>
    TimerResolutionRundown,
    /// <summary>Kernel-Power 97:目前有效的計時器解析度要求(RequestedPeriod、Pid、AppName)。</summary>
    TimerResolutionRequestRundown,
    /// <summary>Kernel-Power 557:核心內部要求變更計時器解析度。</summary>
    KernelTimerResolutionRequest,
    /// <summary>Kernel-Power 118:Idle resiliency 開始。</summary>
    IdleResiliencyStart,
    /// <summary>Kernel-Power 119:Idle resiliency 結束。</summary>
    IdleResiliencyEnd,
}

/// <summary><see cref="SystemPowerEventKind"/> 的分類。</summary>
public enum SystemPowerEventCategory
{
    SleepAndStandby,
    PowerSource,
    PowerPolicy,
    Thermal,
    ProcessorThrottle,
    TimerResolution,
    IdleResiliency,
}

/// <summary>
/// 系統層級的電源/散熱/計時器狀態變化(Kernel-Power、Kernel-Processor-Power、UserModePowerService、Kernel-ACPI)。
/// 這些事件會改變整機的效能基準(睡眠中斷時間序列、AC/DC 與電源模式改變頻率上限、散熱/韌體降頻),
/// 分析 app 影響時應先以它們切分時間區段。<see cref="Properties"/> 為 TDH 解出的純量欄位;
/// 有號整數以十進位(可能為負)、GUID 以 "D" 格式、FILETIME 以 ISO 8601 表示。
/// 擷取設定見 <see cref="TraceSessionBuilder.WithSystemPowerMonitoring"/>。
/// </summary>
public readonly record struct SystemPowerEventInfo
{
    public DateTime Timestamp { get; init; }
    public Guid ProviderId { get; init; }
    public ushort EventId { get; init; }
    public byte Version { get; init; }
    public SystemPowerEventKind Kind { get; init; }
    public uint ProcessId { get; init; }
    public uint ThreadId { get; init; }
    public IReadOnlyDictionary<string, string> Properties { get; init; }

    public SystemPowerEventCategory Category => SystemPowerEvents.GetCategory(Kind);

    public string GetString(string name) =>
        Properties is not null && Properties.TryGetValue(name, out string? value) ? value : string.Empty;

    public long? GetInt64(string name) =>
        Properties is not null && Properties.TryGetValue(name, out string? value) &&
        long.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long result)
            ? result
            : null;
}

/// <summary>系統電源事件的 (Provider, EventId) → <see cref="SystemPowerEventKind"/> 對照表。</summary>
public static class SystemPowerEvents
{
    private static readonly Dictionary<(Guid Provider, ushort EventId), SystemPowerEventKind> s_kinds = Build();

    private static Dictionary<(Guid, ushort), SystemPowerEventKind> Build()
    {
        Guid kp = TraceSessionBuilder.KernelPowerProviderGuid;
        Guid ppm = TraceSessionBuilder.KernelProcessorPowerProviderGuid;
        Guid umpo = TraceSessionBuilder.UserModePowerServiceProviderGuid;
        Guid acpi = TraceSessionBuilder.KernelAcpiProviderGuid;
        return new()
        {
            [(kp, 42)] = SystemPowerEventKind.SleepEnter,
            [(kp, 107)] = SystemPowerEventKind.SleepResume,
            [(kp, 59)] = SystemPowerEventKind.AwayModeEnter,
            [(kp, 506)] = SystemPowerEventKind.ModernStandbyEnter,
            [(kp, 507)] = SystemPowerEventKind.ModernStandbyExit,
            [(kp, 187)] = SystemPowerEventKind.PowerActionRequested,
            [(kp, 566)] = SystemPowerEventKind.SystemSessionSwitch,
            [(kp, 172)] = SystemPowerEventKind.StandbyConnectivityChange,
            [(kp, 105)] = SystemPowerEventKind.PowerSourceChange,
            [(kp, 80)] = SystemPowerEventKind.ThermalCoolingModeChange,
            [(kp, 81)] = SystemPowerEventKind.ThermalPassiveCooling,
            [(kp, 82)] = SystemPowerEventKind.ThermalPassiveCooling,
            [(kp, 113)] = SystemPowerEventKind.ThermalPassiveCooling,
            [(kp, 114)] = SystemPowerEventKind.ThermalPassiveCooling,
            [(kp, 83)] = SystemPowerEventKind.ThermalActiveCooling,
            [(kp, 84)] = SystemPowerEventKind.ThermalActiveCooling,
            [(kp, 115)] = SystemPowerEventKind.ThermalActiveCooling,
            [(kp, 116)] = SystemPowerEventKind.ThermalActiveCooling,
            [(kp, 90)] = SystemPowerEventKind.ExternalProcessorThrottle,
            [(kp, 91)] = SystemPowerEventKind.ExternalProcessorThrottle,
            [(kp, 95)] = SystemPowerEventKind.TimerResolutionChanged,
            [(kp, 96)] = SystemPowerEventKind.TimerResolutionRundown,
            [(kp, 97)] = SystemPowerEventKind.TimerResolutionRequestRundown,
            [(kp, 557)] = SystemPowerEventKind.KernelTimerResolutionRequest,
            [(kp, 118)] = SystemPowerEventKind.IdleResiliencyStart,
            [(kp, 119)] = SystemPowerEventKind.IdleResiliencyEnd,
            [(ppm, 7)] = SystemPowerEventKind.FirmwareFrequencyCap,
            [(ppm, 8)] = SystemPowerEventKind.FirmwareFrequencyCap,
            [(ppm, 37)] = SystemPowerEventKind.FirmwareFrequencyCap,
            [(ppm, 38)] = SystemPowerEventKind.FirmwareFrequencyCap,
            [(ppm, 136)] = SystemPowerEventKind.ProcessorPerfStatesDegraded,
            [(umpo, 12)] = SystemPowerEventKind.PowerSchemeChanged,
            [(umpo, 51)] = SystemPowerEventKind.PowerModeOverlayChanged,
            [(umpo, 22)] = SystemPowerEventKind.PowerSettingsReapplied,
            [(acpi, 4)] = SystemPowerEventKind.AcpiThermalTripPointChange,
            [(acpi, 5)] = SystemPowerEventKind.AcpiCoolingDevicePower,
            [(acpi, 6)] = SystemPowerEventKind.AcpiCoolingDevicePower,
            [(acpi, 8)] = SystemPowerEventKind.AcpiCoolingDevicePower,
            [(acpi, 9)] = SystemPowerEventKind.AcpiDevicePassiveCooling,
            [(acpi, 10)] = SystemPowerEventKind.AcpiDeviceCoolingRundown,
            [(acpi, 20)] = SystemPowerEventKind.AcpiDeviceReset,
        };
    }

    /// <summary>所有對應到 <see cref="SystemPowerEventKind"/> 的 (Provider, EventId)。</summary>
    public static IReadOnlyCollection<(Guid Provider, ushort EventId)> Mapped => s_kinds.Keys;

    public static bool TryGetKind(Guid providerId, ushort eventId, out SystemPowerEventKind kind) =>
        s_kinds.TryGetValue((providerId, eventId), out kind);

    internal static bool IsPowerProvider(in Guid providerId) =>
        providerId == TraceSessionBuilder.KernelPowerProviderGuid ||
        providerId == TraceSessionBuilder.KernelProcessorPowerProviderGuid ||
        providerId == TraceSessionBuilder.UserModePowerServiceProviderGuid ||
        providerId == TraceSessionBuilder.KernelAcpiProviderGuid;

    public static SystemPowerEventCategory GetCategory(SystemPowerEventKind kind) => kind switch
    {
        SystemPowerEventKind.SleepEnter or SystemPowerEventKind.SleepResume or SystemPowerEventKind.AwayModeEnter or
        SystemPowerEventKind.ModernStandbyEnter or SystemPowerEventKind.ModernStandbyExit or
        SystemPowerEventKind.PowerActionRequested or SystemPowerEventKind.SystemSessionSwitch or
        SystemPowerEventKind.StandbyConnectivityChange => SystemPowerEventCategory.SleepAndStandby,
        SystemPowerEventKind.PowerSourceChange => SystemPowerEventCategory.PowerSource,
        SystemPowerEventKind.PowerSchemeChanged or SystemPowerEventKind.PowerModeOverlayChanged or
        SystemPowerEventKind.PowerSettingsReapplied => SystemPowerEventCategory.PowerPolicy,
        SystemPowerEventKind.ExternalProcessorThrottle or SystemPowerEventKind.FirmwareFrequencyCap or
        SystemPowerEventKind.ProcessorPerfStatesDegraded => SystemPowerEventCategory.ProcessorThrottle,
        SystemPowerEventKind.TimerResolutionChanged or SystemPowerEventKind.TimerResolutionRundown or
        SystemPowerEventKind.TimerResolutionRequestRundown or
        SystemPowerEventKind.KernelTimerResolutionRequest => SystemPowerEventCategory.TimerResolution,
        SystemPowerEventKind.IdleResiliencyStart or SystemPowerEventKind.IdleResiliencyEnd => SystemPowerEventCategory.IdleResiliency,
        _ => SystemPowerEventCategory.Thermal,
    };

    private static readonly Dictionary<Guid, string> s_schemeNames = new()
    {
        [new("381b4222-f694-41f0-9685-ff5bb260df2e")] = "平衡",
        [new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c")] = "高效能",
        [new("a1841308-3541-4fab-bc81-f71556f20b4a")] = "省電",
        [new("e9a42b02-d5df-448d-aa00-03f14749eb61")] = "極致效能",
        [new("961cc777-2547-4f9d-8174-7d86181b8a7a")] = "最佳電源效率",
        [new("3af9b8d9-7c97-431d-ad78-34a8bfea439f")] = "較佳效能",
        [new("ded574b5-45a0-4f42-8737-46345c09c238")] = "最佳效能",
        [Guid.Empty] = "平衡(預設)",
    };

    /// <summary>電源計畫/電源模式 GUID 的中文名稱;不認得時回傳 GUID 本身。</summary>
    public static string SchemeName(string guidText) =>
        Guid.TryParse(guidText, out Guid guid) && s_schemeNames.TryGetValue(guid, out string? name) ? name : guidText;

    /// <summary>以中文描述事件內容(供報告/時間軸顯示)。</summary>
    public static string Describe(in SystemPowerEventInfo e)
    {
        static string Ms(long? hundredNs) => hundredNs is { } v ? $"{v / 10000.0:0.###} ms" : "?";
        static string Celsius(long? deciKelvin) => deciKelvin is { } v and > 0 ? $"{v / 10.0 - 273.15:F1}°C" : "?";
        string zone = e.GetString("ThermalZoneDeviceInstance");
        return e.Kind switch
        {
            SystemPowerEventKind.SleepEnter => $"系統進入睡眠(S{e.GetInt64("TargetState")})",
            SystemPowerEventKind.SleepResume => $"系統從睡眠(S{e.GetInt64("WakeFromState") ?? e.GetInt64("EffectiveState")})恢復",
            SystemPowerEventKind.AwayModeEnter => "系統進入離開模式",
            SystemPowerEventKind.ModernStandbyEnter => $"進入新式待命(Reason={e.GetInt64("Reason")})",
            SystemPowerEventKind.ModernStandbyExit => e.GetInt64("DurationInUs") is { } dur and > 0
                ? $"結束新式待命:持續 {dur / 1e6:F1} 秒,DRIPS {100.0 * (e.GetInt64("DripsResidencyInUs") ?? 0) / dur:F0}%"
                : "結束新式待命",
            SystemPowerEventKind.PowerActionRequested => $"{e.GetString("ApiCallerName")} 呼叫 API 要求變更系統電源狀態",
            SystemPowerEventKind.SystemSessionSwitch => $"系統工作階段切換(Reason={e.GetInt64("Reason")})",
            SystemPowerEventKind.StandbyConnectivityChange => $"待命連線狀態={e.GetInt64("State")}(Reason={e.GetInt64("Reason")})",
            SystemPowerEventKind.PowerSourceChange =>
                (e.GetInt64("AcOnline") == 1 ? "切換到 AC 電源" : "切換到電池") +
                (e.GetInt64("FullChargeCapacity") is { } full and > 0
                    ? $"(電量 {100.0 * (e.GetInt64("RemainingCapacity") ?? 0) / full:F0}%)"
                    : string.Empty),
            SystemPowerEventKind.PowerSchemeChanged =>
                $"{Path.GetFileName(e.GetString("ProcessPath"))}(PID {e.GetInt64("ProcessPid")})將電源計畫「{SchemeName(e.GetString("OldSchemeGuid"))}」→「{SchemeName(e.GetString("NewSchemeGuid"))}」",
            SystemPowerEventKind.PowerModeOverlayChanged =>
                $"{Path.GetFileName(e.GetString("ProcessPath"))}(PID {e.GetInt64("ProcessPid")})將電源模式「{SchemeName(e.GetString("OldSchemeGuid"))}」→「{SchemeName(e.GetString("NewSchemeGuid"))}」",
            SystemPowerEventKind.PowerSettingsReapplied => "重新套用電源設定",
            SystemPowerEventKind.ThermalCoolingModeChange => $"熱區 {zone} 散熱模式改為 {e.GetString("CoolingMode")}",
            SystemPowerEventKind.ThermalPassiveCooling =>
                $"熱區 {zone} 被動散熱(CPU 降頻)狀態={e.GetString("PassiveCoolingState")},溫度 {Celsius(e.GetInt64("_TMP"))} / 被動門檻 {Celsius(e.GetInt64("_PSV"))}",
            SystemPowerEventKind.ThermalActiveCooling =>
                $"熱區 {zone} 主動散熱(風扇)狀態={e.GetString("ActiveCoolingState")},溫度 {Celsius(e.GetInt64("_TMP"))}",
            SystemPowerEventKind.AcpiThermalTripPointChange =>
                $"熱區 {zone} 警戒點變更:溫度 {Celsius(e.GetInt64("_TMP"))},被動 {Celsius(e.GetInt64("_PSV"))},臨界 {Celsius(e.GetInt64("_CRT"))}",
            SystemPowerEventKind.AcpiCoolingDevicePower =>
                $"散熱裝置 {FirstNonEmpty(e.GetString("FanDeviceInstance"), e.GetString("DeviceInstance"))} 電源={e.GetString("PowerState")}",
            SystemPowerEventKind.AcpiDevicePassiveCooling => $"裝置 {e.GetString("DeviceInstance")} 被動散熱節流 {e.GetInt64("Throttle")}%",
            SystemPowerEventKind.AcpiDeviceCoolingRundown =>
                $"散熱裝置 {e.GetString("DeviceInstance")} 電源={e.GetInt64("PowerState")},節流 {e.GetInt64("Throttle")}%",
            SystemPowerEventKind.AcpiDeviceReset => $"ACPI 裝置 {e.GetString("DeviceBiosName")} 重設(Status=0x{e.GetInt64("Status") ?? 0:X})",
            SystemPowerEventKind.ExternalProcessorThrottle =>
                $"CPU {e.GetInt64("ProcessorId")} 被核心電源管理員以外的機制節流(ThrottleMSR=0x{e.GetInt64("ThrottleMSR") ?? 0:X},{e.GetInt64("ElapsedTime")})",
            SystemPowerEventKind.FirmwareFrequencyCap =>
                $"CPU {(e.GetInt64("Number") ?? e.GetInt64("Processor"))} 速度受韌體限制 {e.GetInt64("CapDurationInSeconds")} 秒(PPC 變更 {e.GetInt64("PpcChanges")}、TPC 變更 {e.GetInt64("TpcChanges")})",
            SystemPowerEventKind.ProcessorPerfStatesDegraded => "處理器效能狀態控制在降級狀態運作",
            SystemPowerEventKind.TimerResolutionChanged => $"系統計時器解析度變為 {Ms(e.GetInt64("NewResolution"))}",
            SystemPowerEventKind.TimerResolutionRundown =>
                $"目前計時器解析度 {Ms(e.GetInt64("CurrentPeriod"))}(可用 {Ms(e.GetInt64("MinimumPeriod"))}–{Ms(e.GetInt64("MaximumPeriod"))})",
            SystemPowerEventKind.TimerResolutionRequestRundown =>
                $"{FirstNonEmpty(e.GetString("AppName"), "?")}(PID {e.GetInt64("Pid")})要求計時器解析度 {Ms(e.GetInt64("RequestedPeriod"))}" +
                (e.GetInt64("RequestIgnored") == 1 ? "(已忽略)" : string.Empty),
            SystemPowerEventKind.KernelTimerResolutionRequest => $"核心要求計時器解析度 {Ms(e.GetInt64("RequestedResolution"))}",
            SystemPowerEventKind.IdleResiliencyStart => $"Idle resiliency 開始(時脈週期 {Ms(e.GetInt64("RequestedResolution"))})",
            SystemPowerEventKind.IdleResiliencyEnd => "Idle resiliency 結束",
            _ => e.Kind.ToString(),
        };

        static string FirstNonEmpty(string a, string b) => string.IsNullOrEmpty(a) ? b : a;
    }
}

internal sealed class FileIoEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
}

public sealed class ThreadInfo
{
    public required uint ThreadId { get; init; }
    public required uint ProcessId { get; init; }
    public required DateTime StartTime { get; init; }
    public DateTime? EndTime { get; set; }
    public IReadOnlyDictionary<string, string> Properties { get; init; } = new Dictionary<string, string>();
}

public readonly record struct FileIOEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public ulong FileObject { get; init; }
    public ulong Irp { get; init; }
    public ulong ByteOffset { get; init; }
    public uint ByteCount { get; init; }
    public string FileName { get; init; }
    public required IReadOnlyDictionary<string, string> Fields { get; init; }

    public FileIoOpcode EventType => (FileIoOpcode)Opcode;
    public ulong? FileObjectValue { get; init; }
    public ulong? IrpValue { get; init; }
    public ulong? FileKey { get; init; }
    public uint? OperationThreadId { get; init; }
    public ulong? Offset { get; init; }
    public uint? IoSize { get; init; }
    public uint? IoFlags { get; init; }
    public uint? CreateOptions { get; init; }
    public uint? FileAttributes { get; init; }
    public uint? ShareAccess { get; init; }
    public ulong? ExtraInfo { get; init; }
    public uint? NtStatus { get; init; }
    public uint? InfoClass { get; init; }
    public uint? DirectoryLength { get; init; }
    public uint? FileIndex { get; init; }
    public string? OpenPath { get; init; }
    public string? DirectoryPattern { get; init; }
    public string? ResolvedFileName { get; init; }
}

public readonly record struct KernelClassicEventInfo
{
    public required Guid ProviderId { get; init; }
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required IReadOnlyDictionary<string, string> Fields { get; init; }
}

/// <summary>包含 ETW Activity correlation metadata 的事件索引；只發送至少有一個非空 Activity ID 的事件。</summary>
public readonly record struct CorrelationEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required long RawTimestamp { get; init; }
    public required Guid ProviderId { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required Guid ActivityId { get; init; }
    public Guid? RelatedActivityId { get; init; }
}


/// <summary>
/// 對應 Power Meter Polling 提供者 Event ID 2(EnergyMeterRundown):能源計量通道(rail)的中繼資料,
/// 包含穩定的 MeterId(可作為與 Event ID 4 <see cref="PowerMeterPollingEventInfo_4"/> 對應的 join key)、
/// 預設輪詢週期,以及通道名稱(例如 SYSTEM_PVBAT、CPU_VCCSA_1)。
/// </summary>
public readonly record struct PowerMeterPollingEventInfo_2
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public ulong MeterId { get; init; }
    public ulong DefaultSamplingPeriodInMs { get; init; }
    /// <summary>UTF-16 字元數,含 NUL 結尾字元。</summary>
    public uint ChannelNameLength { get; init; }
    public string ChannelName { get; init; }
}

public readonly record struct PowerMeterPollingEventInfo_4
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public ulong MeterId { get; init; }
    public ulong AbsoluteEnergy { get; init; }
    public ulong AbsoluteTime { get; init; }
}

public readonly record struct PowerMeterPollingEventInfo_3
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public ulong MeterId { get; init; }
    public ulong Value { get; init; }
}

public readonly record struct WmiActivityEventInfo_11
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string CorrelationId { get; init; }
    public uint GroupOperationId { get; init; }
    public uint OperationId { get; init; }
    public string Operation { get; init; }
    public string ClientMachine { get; init; }
    public string ClientMachineFQDN { get; init; }
    public string User { get; init; }
    public uint ClientProcessId { get; init; }
    public ulong ClientProcessCreationTime { get; init; }
    public string NamespaceName { get; init; }
    public bool IsLocal { get; init; }
}

public readonly record struct WmiActivityEventInfo_12
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public uint GroupOperationId { get; init; }
    public string Operation { get; init; }
    public uint HostId { get; init; }
    public string ProviderName { get; init; }
    public string ProviderGuid { get; init; }
    public string Path { get; init; }
}

public readonly record struct WmiActivityEventInfo_17
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ThreadId { get; init; }
    public string CorrelationId { get; init; }
    public uint ProcessId { get; init; }
    public string Protocol { get; init; }
    public string Operation { get; init; }
    public string User { get; init; }
    public string Namespace { get; init; }
}

public readonly record struct WmiActivityEventInfo_20
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public uint OperationID { get; init; }
    public string Operation { get; init; }
    public uint Flags { get; init; }
    public uint ClientProcessId { get; init; }
    public string ClientMachineFQDN { get; init; }
    public ulong ClientProcessCreationTime { get; init; }
    public bool IsLocal { get; init; }
}

public readonly record struct WmiActivityEventInfo_22
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string CorrelationId { get; init; }
    public uint GroupOperationId { get; init; }
    public uint OperationId { get; init; }
    public string ClassName { get; init; }
    public string MethodName { get; init; }
    public string ImplementationClass { get; init; }
    public string ClientMachine { get; init; }
    public string ClientMachineFQDN { get; init; }
    public string User { get; init; }
    public uint ClientProcessId { get; init; }
    public ulong ClientProcessCreationTime { get; init; }
    public string NamespaceName { get; init; }
    public bool IsLocal { get; init; }
}


public readonly record struct WmiActivityEventInfo_24
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string NamespaceName { get; init; }
    public uint ClientProcessId { get; init;  }
    public uint IntervalMs { get; init; }
    public string Query { get; init; }
    public uint GroupOperationId { get; init; }
}

public readonly record struct WmiActivityEventInfo_5857
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string ProviderName { get; init; }
    public uint Code { get; init; }
    public string HostProcess { get; init; }
    public uint ProcessID { get; init; }
    public string ProviderPath { get; init; }
}

public readonly record struct WmiActivityEventInfo_5858
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string Id { get; init; }
    public string ClientMachine { get; init; }
    public string User { get; init; }
    public uint ClientProcessId { get; init; }
    public string Component { get; init; }
    public string Operation { get; init; }
    public int ResultCode { get; init; }
    public string PossibleCause { get; init; }
}

public readonly record struct WmiActivityEventInfo_100
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string ComponentName { get; init; }
    public string MessageDetail { get; init; }
    public string FileName { get; init; }
}

public readonly record struct WmiActivityEventInfo_101
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string ComponentName { get; init; }
    public uint ErrorId { get; init; }
    public string ErrorDetail { get; init; }
    public string FileName { get; init; }
}

public readonly record struct WmiActivityEventInfo_13
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public uint OperationId { get; init; }
    public uint ResultCode { get; init; }
}

public readonly record struct WmiActivityEventInfo_16
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public uint OperationId { get; init; }
    public string Operation { get; init; }
    public uint ErrorId { get; init; }
    public string Message { get; init; }
}
public enum KernelAcpiEventId : ushort
{
    TemperatureNotification = 3,
    AmlMethodTrace = 7,
    TemperatureChange = 11,
    FrequentAmlMethod = 23,
}

public readonly record struct KernelAcpiEventInfo_FrequentAmlMethod
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public ushort AmlMethodNameLength { get; init; }
    public string AmlMethodName { get; init; }
    public UInt64 Frequency { get; init; }
}

public readonly record struct KernelAcpiEventInfo_AmlMethodTrace
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public ushort AmlMethodNameLength { get; init; }
    public string AmlMethodName { get; init; }
    public ushort AmlMethodState { get; init; }
    public UInt64 AmlElapsedTime { get; init; }
}

public readonly record struct KernelAcpiEventInfo_TemperatureNotification
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public ushort ThermalZoneDeviceInstanceLength { get; init; }
    public string ThermalZoneDeviceInstance { get; init; }
    public uint _TMP { get; init; }
    public uint _PSV { get; init; }
    public uint _AC0 { get; init; }
    public uint _AC1 { get; init; }
    public uint _AC2 { get; init; }
    public uint _AC3 { get; init; }
    public uint _AC4 { get; init; }
    public uint _AC5 { get; init; }
    public uint _AC6 { get; init; }
    public uint _AC7 { get; init; }
    public uint _AC8 { get; init; }
    public uint _AC9 { get; init; }
    public uint _HOT { get; init; }
    public uint _CRT { get; init; }
}

public readonly record struct KernelAcpiEventInfo_TemperatureChange
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public ushort ThermalZoneDeviceInstanceLength { get; init; }
    public string ThermalZoneDeviceInstance { get; init; }
    public uint Temperature { get; init; }
}

public sealed class KernelPowerEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
}

public readonly record struct KernelPowerEventInfo_63
{
    public DateTime Timestamp { get; init; }
    public ushort EventId { get; init; }
    public byte Version { get; init; }
    public byte Opcode { get; init; }
    public uint ProcessId { get; init; }
    public uint ThreadId { get; init; }
    public uint RequestedResolution { get; init; }
    public uint Pid { get; init; }
    public ushort AppNameLength { get; init; }
    public string AppName { get; init; }
    public uint SubProcessTag { get; init; }
    public bool RequestIgnored { get; init; }
}
public readonly record struct ThreadStartStopEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public ulong? StackBase { get; init; }
    public ulong? StackLimit { get; init; }
    public ulong? UserStackBase { get; init; }
    public ulong? UserStackLimit { get; init; }
    public ulong? Affinity { get; init; }
    public ulong? Win32StartAddr { get; init; }
    public ulong? TebBase { get; init; }
    public uint? SubProcessTag { get; init; }
    public int? BasePriority { get; init; }
    public int? PagePriority { get; init; }
    public int? IoPriority { get; init; }
    public int? ThreadFlags { get; init; }

    /// <summary>
    /// 執行緒名稱。實測 dump 原始 payload bytes 後發現：Start/DCStart 事件的固定欄位(至 ThreadFlags 為止)之後，
    /// 其實還帶有一段「Null 結尾的 UTF-16 執行緒名稱字串」，未命名的執行緒也會有僅含 Null 結尾字元的 2 bytes；
    /// 已用同一份 ETL 交叉比對 TraceProcessor 的 IThread.Name 輸出，兩者語意完全一致(如 "Idle Thread"、
    /// ".NET TP Worker"、"CrRendererMain" 等均相符)。
    /// 注意：這裡只反映「執行緒建立當下」的名稱——若執行緒是先建立、之後才呼叫 Win32 SetThreadDescription()
    /// API 命名/改名(常見於 .NET ThreadPool 工作執行緒，建立時未命名、首次執行任務時才設名稱)，
    /// 此欄位仍會是空字串，需另外訂閱 <see cref="EtlFileReader.ThreadSetName"/> 事件才能補上，
    /// 兩者合併後才能完全對應 TraceProcessor 的 IThread.Name(已實測驗證：同時使用兩者，
    /// 與 TraceProcessor 的 Name 不同筆數從 226/7175 降至 0/6386，完全一致)。
    /// </summary>
    public string Name { get; init; }
}

/// <summary>
/// ThreadSetName 事件(對應 SetThreadDescription() API，opcode=72)，用於補上 Start/DCStart 當下尚未設定、
/// 而是事後才透過 SetThreadDescription() 命名的執行緒名稱(詳見 <see cref="EtlFileReader"/> 內
/// ThreadSetNameOpcode 常數的文件註解)。
/// </summary>
public readonly record struct ThreadSetNameEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required string Name { get; init; }
}

public readonly record struct CSwitchEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required byte ProcessorNumber { get; init; }
    public required uint NewThreadId { get; init; }
    public required uint OldThreadId { get; init; }
    public uint? NewProcessId { get; init; }
    public uint? OldProcessId { get; init; }
    public required int NewThreadPriority { get; init; }
    public required int OldThreadPriority { get; init; }
    public required int PreviousCState { get; init; }
    public required int OldThreadWaitReason { get; init; }
    public required int OldThreadWaitMode { get; init; }
    public required int OldThreadState { get; init; }
    public required int OldThreadWaitIdealProcessor { get; init; }
    public required int NewThreadWaitTime { get; init; }

    /// <summary>
    /// BAM QoS(Bandwidth Allocation Manager Quality of Service)3-bit 原始值(0-7),解碼自
    /// WMI_CONTEXTSWAP.Flags(offset 0x0D),對應舊執行緒(Old Thread)。僅在 CSwitch 事件 Version 4 以上
    /// (Windows 10 1709+)才有值;Version &lt; 4 一律為 null,因為該版本不含此欄位,offset 0x0D 整個位元組
    /// 就是 <see cref="OldThreadWaitMode"/>。
    /// </summary>
    public int? OldThreadBamQosLevel { get; init; }

    /// <summary>
    /// 同 <see cref="OldThreadBamQosLevel"/>,但對應新排程執行緒(New Thread),對應 WPA「CPU Usage (Precise)」/
    /// 「Process Activity Summary」報表中依 New Thread BamQoSLevel 分組的欄位。
    /// </summary>
    public int? NewThreadBamQosLevel { get; init; }
}

/// <summary>ReadyThread 旗標(Thread provider opcode 50 的 Flag 欄位)。</summary>
[Flags]
public enum ReadyThreadFlags : byte
{
    None = 0,
    /// <summary>由 DPC/ISR 喚醒;此時事件標頭的執行緒只是被中斷的執行緒,不是真正的喚醒者。</summary>
    ReadiedFromDpc = 0x1,
    KernelStackSwappedOut = 0x2,
    ProcessSwappedOut = 0x4,
}

/// <summary>
/// Thread provider opcode 50(ReadyThread,需 EVENT_TRACE_FLAG_DISPATCHER):某執行緒從等待轉為可執行(Ready)。
/// 搭配 CSwitch 可拆出「等待事件」與「等待 CPU(排程延遲)」兩段時間,並得知是誰喚醒了它。
/// </summary>
public readonly record struct ReadyThreadEventInfo
{
    public required DateTime Timestamp { get; init; }
    /// <summary>執行喚醒動作的處理器。</summary>
    public required byte ProcessorNumber { get; init; }
    /// <summary>被喚醒(轉為 Ready)的執行緒。</summary>
    public required uint ReadiedThreadId { get; init; }
    /// <summary>喚醒者執行緒(事件標頭);未記錄時為 null。<see cref="ReadyThreadFlags.ReadiedFromDpc"/> 時是被中斷的執行緒。</summary>
    public uint? ReadyingThreadId { get; init; }
    /// <summary>喚醒者行程(事件標頭);未記錄時為 null。</summary>
    public uint? ReadyingProcessId { get; init; }
    public required sbyte AdjustReason { get; init; }
    public required sbyte AdjustIncrement { get; init; }
    public required ReadyThreadFlags Flags { get; init; }
}

/// <summary>
/// StackWalk provider opcode 32:附屬於另一個核心事件(CSwitch、SampledProfile、ReadyThread…)的呼叫堆疊,
/// 以 <see cref="EventTimestamp"/> 與 <see cref="ThreadId"/> 對應原事件。位址順序為由內(最新的框架)到外。
/// </summary>
public sealed class StackWalkEventInfo
{
    public required DateTime Timestamp { get; init; }
    /// <summary>所屬事件的時間戳(原始時鐘值換算而來),與該事件的 Timestamp 相同。</summary>
    public required DateTime EventTimestamp { get; init; }
    public required ulong RawEventTimestamp { get; init; }
    public required byte ProcessorNumber { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required ulong[] Addresses { get; init; }
}

/// <summary>
/// PageFault provider opcode 32(HardFault,需 EVENT_TRACE_FLAG_MEMORY_HARD_FAULTS):
/// 必須從磁碟讀回分頁的缺頁。<see cref="Timestamp"/> 為完成時間,<see cref="InitialTimestamp"/> 為開始時間。
/// </summary>
public readonly record struct HardFaultEventInfo
{
    public required DateTime Timestamp { get; init; }
    public DateTime? InitialTimestamp { get; init; }
    public required byte ProcessorNumber { get; init; }
    /// <summary>發生缺頁(被阻塞)的執行緒。</summary>
    public required uint ThreadId { get; init; }
    public required ulong ReadOffset { get; init; }
    public required ulong VirtualAddress { get; init; }
    public required ulong FileObject { get; init; }
    public required uint ByteCount { get; init; }
    public double? ElapsedTimeMSec { get; init; }
}

public sealed class InterruptEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public ulong? InitialTime { get; init; }
    /// <summary>由 <see cref="InitialTime"/> 依 ETL clock type 換算得到的 ISR 進入時間。</summary>
    public DateTime? InitialTimestamp { get; init; }
    public ulong? Routine { get; init; }
    public byte? ReturnValue { get; init; }
    public byte? Vector { get; init; }

    /// <summary>
    /// ISR 執行耗時(毫秒),由事件完成時的原始時間戳減去 <see cref="InitialTime"/> 後，
    /// 依 ETL clock type 直接換算而得；語意對應 TraceEvent ISRTraceData 的 ElapsedTimeMSec 欄位。
    /// </summary>
    public double? ElapsedTimeMSec { get; init; }
}

public sealed class ProfileEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required byte ProcessorNumber { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public ulong? InstructionPointer { get; init; }
}

public sealed class DpcEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public ulong? InitialTime { get; init; }
    /// <summary>由 <see cref="InitialTime"/> 依 ETL clock type 換算得到的 DPC 進入時間。</summary>
    public DateTime? InitialTimestamp { get; init; }
    public ulong? Routine { get; init; }

    /// <summary>
    /// DPC 執行耗時(毫秒),由事件完成時的原始時間戳減去 <see cref="InitialTime"/> 後，
    /// 依 ETL clock type 直接換算而得；語意對應 TraceEvent DPCTraceData 的 ElapsedTimeMSec 欄位。
    /// </summary>
    public double? ElapsedTimeMSec { get; init; }
}

public readonly record struct ImageLoadEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public uint ThreadId { get; init; }
    public ulong? ImageBase { get; init; }
    public ulong? ImageSize { get; init; }
    public uint? ImageCheckSum { get; init; }
    public uint? TimeDateStamp { get; init; }
    public ulong? DefaultBase { get; init; }
    public string FileName { get; init; }
}

/// <summary>KernelTraceControl merge 注入的 DbgID_RSDS image-to-PDB 身分資料。</summary>
public readonly record struct ImagePdbIdentityEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required ulong ImageBase { get; init; }
    public required Guid PdbGuid { get; init; }
    public required uint PdbAge { get; init; }
    public string PdbFileName { get; init; }
}

public readonly ref struct ImageLoadEventInfoRef
{
    public required DateTime Timestamp { get; init; }
    public required byte Opcode { get; init; }
    public uint ProcessId { get; init; }
    public uint ThreadId { get; init; }
    public ulong ImageBase { get; init; }
    public ulong ImageSize { get; init; }
    public uint ImageCheckSum { get; init; }
    public uint TimeDateStamp { get; init; }
    public ulong DefaultBase { get; init; }
    public ReadOnlySpan<char> FileName { get; init; }

}

public readonly record struct EnergyEstimationEngineEventInfo_37
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string AppName { get; init; }
    public ushort UserId { get; init; }
    public ulong CpuEnergy { get; init; }
    public ulong GpuEnergy { get; init; }
    public ulong DisplayEnergy { get; init; }
    public ulong DiskEnergy { get; init; }
    public ulong NetworkEnergy { get; init; }
    public ulong MbbEnergy { get; init; }

    public ulong LossEnergy { get; init; }
    public ulong OtherEnergy { get; init; }
    public ulong EmiEnergy { get; init; }
    public uint TimeInMSec { get; init; }
    public ulong NpuEnergy { get; init; }

    /// <summary>保留供系統內部使用的能耗欄位,目前無公開定義,分析時建議忽略。</summary>
    public ulong ForInternalUse { get; init; }

    /// <summary>
    /// 位元旗標(map=mapDeviceState,已用本機 TdhGetEventMapInformation 對 eeprov.dll manifest 驗證無誤):
    /// 0x1=DC(使用電池)、0x2=MonitorOn(螢幕開啟)、
    /// 0x4=EnergySaver(省電模式)、0x8=LPE(深度低電力狀態)、0x10=Foreground(前景)、0x80=Container。
    /// </summary>
    public uint RecordFlags { get; init; }

    /// <summary>
    /// 位元旗標(map=mapRecordMeasured),標示本筆記錄中哪些能耗分量是「硬體實測」而非估算。
    /// 已用本機 TdhGetEventMapInformation 對 eeprov.dll manifest 驗證,mapRecordMeasured 實際共 12 個位元:
    /// 0x1=Metadata、0x2=MetadataExt、0x4=Loss、0x8=CPU、0x10=SOC、0x20=Display、
    /// 0x40=Disk、0x80=Network、0x100=MBB、0x200=Other、0x400=Internal、0x800=EMI。
    /// </summary>
    public uint RecordMeasured { get; init; }

    /// <summary>
    /// 應用程式互動狀態(map=mapAppInteractivityState,已用本機 TdhGetEventMapInformation 驗證無誤):
    /// 0=NotUnique、1=Minimized、2=Visible、3=Focus。
    /// </summary>
    public uint InteractivityState { get; init; }

    /// <summary>本次能耗記錄是否已提交/認可(非 0 表示已提交)。</summary>
    public uint Committed { get; init; }

    /// <summary>本行程「代表其他行程執行工作」(Work-On-Behalf-Of)所產生的 CPU 能耗(單位:mJ)。</summary>
    public ulong WorkOnBehalfCPUEnergy { get; init; }

    /// <summary>由其他行程轉嫁歸屬到本行程的 CPU 能耗(單位:mJ)。</summary>
    public ulong AttributedCPUEnergy { get; init; }
}

/// <summary>
/// 對應 Event ID 33 (QueryStats):記錄本次能源估算查詢週期的觸發原因與裝置狀態快照(AC/DC、螢幕開關、省電模式等),
/// 是解讀 Event 37 能耗數值不可或缺的情境資料。
/// </summary>
public readonly record struct EnergyEstimationEngineEventInfo_33
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public uint SruWorkItemType { get; init; }
    public uint ProviderState { get; init; }
    public uint DeviceState { get; init; }
}

/// <summary>
/// 對應 Event ID 14 (QueryStatsCpuPowerInfo):每顆邏輯 CPU 在本次查詢間隔的原始能耗量測值(估算前的硬體輸入資料)。
/// </summary>
public readonly record struct EnergyEstimationEngineEventInfo_14
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public uint CpuId { get; init; }
    public byte CurrentFrequency { get; init; }
    public byte LastBusyFrequency { get; init; }
    public ulong Energy { get; init; }
}


public readonly record struct EnergyEstimationEngineEventInfo_18
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public uint Component { get; init; }
    public ulong EnergyDelta { get; init; }
}

/// <summary>
/// 對應 Event ID 35 (StandbyDripsTime):每次 Modern Standby(連線待機)週期結束時回報的待機品質計數器,
/// 單位為 100ns tick(QPC 時間刻度)。Last/Curr 為上次與本次的累計總量,Delta 為本次週期的差值,
/// 可用來計算「DRIPS 深度閒置佔比」與「待機期間被喚醒(Activation)佔比」,是診斷待機耗電的關鍵資料。
/// </summary>
public readonly record struct EnergyEstimationEngineEventInfo_35
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }

    /// <summary>上次回報時的 Modern Standby 累計總時間。</summary>
    public ulong LastStandbyTotal { get; init; }
    /// <summary>本次回報時的 Modern Standby 累計總時間。</summary>
    public ulong CurrStandbyTotal { get; init; }
    /// <summary>本次待機週期的 Standby 總時間差值(Curr - Last)。</summary>
    public ulong DeltaStandbyTotal { get; init; }

    /// <summary>上次回報時進入 DRIPS(SoC 最深層閒置狀態)的累計總時間。</summary>
    public ulong LastDripsTotal { get; init; }
    /// <summary>本次回報時進入 DRIPS 的累計總時間。</summary>
    public ulong CurrDripsTotal { get; init; }
    /// <summary>本次待機週期的 DRIPS 總時間差值,DeltaDripsTotal / DeltaStandbyTotal 即為深度閒置佔比。</summary>
    public ulong DeltaDripsTotal { get; init; }

    /// <summary>上次回報時待機期間被喚醒(Activation)的累計總時間。</summary>
    public ulong LastActivationTotal { get; init; }
    /// <summary>本次回報時待機期間被喚醒的累計總時間。</summary>
    public ulong CurrActivationTotal { get; init; }
    /// <summary>本次待機週期被喚醒的總時間差值,數值越高代表待機時越常被喚醒、越耗電。</summary>
    public ulong DeltaActivationTotal { get; init; }
}


internal static partial class NativeMethods
{
    [LibraryImport("advapi32.dll", EntryPoint = "OpenTraceW", SetLastError = true)]
    internal static partial ulong OpenTrace(ref EVENT_TRACE_LOGFILEW logfile);

    [LibraryImport("advapi32.dll", EntryPoint = "ProcessTrace", SetLastError = true)]
    internal static partial uint ProcessTrace(ref ulong handleArray, uint handleCount, nint startTime, nint endTime);

    [LibraryImport("advapi32.dll", EntryPoint = "CloseTrace")]
    internal static partial uint CloseTrace(ulong traceHandle);

    [LibraryImport("tdh.dll", EntryPoint = "TdhGetEventInformation")]
    internal static unsafe partial uint TdhGetEventInformation(EVENT_RECORD* pEvent, uint tdhContextCount, nint pTdhContext, nint pBuffer, ref uint pBufferSize);

    [LibraryImport("tdh.dll", EntryPoint = "TdhGetEventInformation")]
    internal static partial uint TdhGetEventInformation(nint pEvent, uint tdhContextCount, nint pTdhContext, nint pBuffer, ref uint pBufferSize);

    [LibraryImport("tdh.dll", EntryPoint = "TdhFormatProperty")]
    internal static partial uint TdhFormatProperty(
        nint pEventInfo,
        nint pMapInfo,
        uint pointerSize,
        ushort propertyInType,
        ushort propertyOutType,
        ushort propertyLength,
        ushort userDataLength,
        nint userData,
        ref uint bufferSize,
        nint buffer,
        out ushort userDataConsumed);


    [LibraryImport("tdh.dll", EntryPoint = "TdhGetPropertySize")]
    internal static unsafe partial uint TdhGetPropertySize(
    EVENT_RECORD* pEvent,
    uint tdhContextCount,
    nint pTdhContext,
    uint propertyDataCount,
    PROPERTY_DATA_DESCRIPTOR* pPropertyData,
    out uint propertySize);

    [LibraryImport("tdh.dll", EntryPoint = "TdhGetProperty")]
    internal static unsafe partial uint TdhGetProperty(
        EVENT_RECORD* pEvent,
        uint tdhContextCount,
        nint pTdhContext,
        uint propertyDataCount,
        PROPERTY_DATA_DESCRIPTOR* pPropertyData,
        uint bufferSize,
        byte* buffer);

    [LibraryImport("advapi32.dll", EntryPoint = "ConvertSidToStringSidW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ConvertSidToStringSid(nint sid, out nint stringSid);

    [LibraryImport("kernel32.dll", EntryPoint = "LocalFree")]
    internal static partial nint LocalFree(nint hMem);

}

public sealed class EtlFileReader
{
    private readonly Guid s_processProviderId = new("3d6fa8d0-fe05-11d0-9dda-00c04fd7ba7c");
    private readonly Guid s_imageLoadProviderId = new("2cb15d1d-5fc1-11d2-abe1-00a0c911f518");
    private readonly Guid s_kernelTraceControlTaskGuid = new("b3e675d7-2554-4f18-830b-2762732560de");
    private readonly Guid s_threadProviderId = new("3d6fa8d1-fe05-11d0-9dda-00c04fd7ba7c");
    private readonly Guid s_diskIoProviderId = new("3d6fa8d4-fe05-11d0-9dda-00c04fd7ba7c");
    private readonly Guid s_fileIoProviderId = new("90cbdc39-4a3e-11d1-84f4-0000f80464e3");
    private readonly Guid s_tcpIpProviderId = new("9a280ac0-c8e0-11d1-84e2-00c04fb998a2");
    private readonly Guid s_udpIpProviderId = new("bf3a50c5-a9c9-4988-a005-2df0b7c80f80");
    private readonly Guid s_processorPowerProviderId = new("0f67e49f-fe51-4e9f-b490-6f2948cc6027");
    private readonly Guid s_alpcProviderId = new("45d8cccd-539f-4b72-a8b7-5c683142609a");
    private const ushort ProcessorDeliveredPerfEventId = 111;
    private const byte DiskReadOpcode = 10;
    private const byte DiskWriteOpcode = 11;
    private const byte DiskFlushOpcode = 14;
    private const byte NetSendOpcode = 10;
    private const byte NetRecvOpcode = 11;
    private const byte NetSendIPv6Opcode = 26;
    private const byte NetRecvIPv6Opcode = 27;
    private long _perfFrequency;
    private readonly Guid s_perfInfoProviderId = new("ce1dbfb4-137e-4da6-87b0-3f59aa102cbc");
    private readonly Guid s_kernelMemoryProviderId = new("d1d93ef7-e1f2-4f45-9943-03d245fe6c00");
    private readonly Guid s_systemConfigProviderId = new("01853a65-418f-4f36-aefc-dc0f1d2fd235");
    private readonly Guid s_stackWalkProviderId = new("def2fe46-7bd6-4b80-bd94-f57fe20d0ce3");
    private const byte StackWalkOpcode = 32;
    private readonly Guid s_pageFaultProviderId = new("3d6fa8d3-fe05-11d0-9dda-00c04fd7ba7c");
    private const byte HardFaultOpcode = 32;
    private const byte CSwitchOpcode = 36;
    private const byte ReadyThreadOpcode = 50;
    private const byte ThreadStartOpcode = 1;
    private const byte ThreadEndOpcode = 2;
    private const byte ThreadDCStartOpcode = 3;
    private const byte ThreadDCEndOpcode = 4;
    private const byte SampledProfileOpcode = 46;
    private const byte ThreadDpcOpcode = 66;
    private const byte ThreadSetNameOpcode = 72;
    private const byte InterruptOpcode = 67;
    private const byte InterruptOpcodeAlt = 50;
    private const byte DpcOpcode = 68;
    private const byte TimerDpcOpcode = 69;
    private const byte ImageUnloadOpcode = 2;
    private const byte ImageDCStartOpcode = 3;
    private const byte ImageDCStopOpcode = 4;
    private const byte ImageLoadOpcode = 10;
    private const byte ImageIdDbgIdRsdsOpcode = 36;
    private const byte SystemConfigCpuOpcode = 10;
    private const byte SystemConfigServicesOpcode = 15;
    private const byte SystemConfigPnPOpcode = 22;
    private long s_eventCount;

    private uint _timestampClockType;
    private long _timestampScaleNumerator;
    private long _timestampScaleDenominator;
    private long _timestampReferenceRaw;
    private long _timestampReferenceFileTime;
    private bool _timestampReferenceInitialized;

    // DateTime.MaxValue 對應的 FILETIME(3155378975999999999 - 504911232000000000);快取視窗只涵蓋離上限至少 2 天以外的值。
    private const long MaxFileTimeTicks = 2650467743999999999L;
    private const long MaxCacheableFileTime = MaxFileTimeTicks - 2 * TimeSpan.TicksPerDay;

    // 以下欄位只服務每筆事件都會經過的「原始時間戳 → Local DateTime」熱路徑(ConvertRawTimestamp)。
    private bool _timestampScaleIsIdentity;
    private long _timestampScaleFastLimit;
    private long _timestampWindowStart;
    private long _timestampWindowSpan;
    private DateTime _timestampWindowStartLocal;


    private EtlReadResult? _readResult;
    private DiskIoCorrelation? _diskIoCorrelation;
    private FileIoCorrelation? _fileIoCorrelation;

    private readonly Dictionary<SchemaKey, nint> s_schemaCache = [];
    private readonly Dictionary<SchemaKey, CachedSchema?> s_cachedSchemaCache = [];
    private readonly Dictionary<SchemaKey, UsbEventSchema?> _usbSchemaCache = [];
    private readonly UsbEventFields _usbFields = new();

    public IList<IEtlReaderPlugin> Plugins { get; } = [];

    public long TotalEventCount => s_eventCount;

    public EtlReadResult Result => _readResult ?? throw new InvalidOperationException("尚未呼叫 ProcessFile()，無法取得解析結果。");

    public unsafe void ProcessFile(string etlFilePath)
    {
        if (!File.Exists(etlFilePath))
        {
            Console.Error.WriteLine($"找不到 ETL 檔案: {etlFilePath}");
            throw new InvalidOperationException("ETL 解析失敗。");
        }

        s_eventCount = 0;
        _diskIoCorrelation = null;
        _fileIoCorrelation = null;
        s_schemaCache.Clear();
        s_cachedSchemaCache.Clear();
        _usbSchemaCache.Clear();
        _readResult = new EtlReadResult
        {
            SourceFilePath = Path.GetFullPath(etlFilePath),
        };
        _timestampClockType = 0;
        _timestampScaleNumerator = 0;
        _timestampScaleDenominator = 0;
        _timestampReferenceRaw = 0;
        _timestampReferenceFileTime = 0;
        _timestampReferenceInitialized = false;
        _timestampScaleIsIdentity = false;
        _timestampScaleFastLimit = 0;
        _timestampWindowStart = 0;
        _timestampWindowSpan = 0;
        _timestampWindowStartLocal = default;

        nint logFileNamePtr = 0;
        ulong traceHandle = EtwNativeConstants.InvalidProcessTraceHandle;
        GCHandle readerHandle = default;

        try
        {
            foreach (IEtlReaderPlugin plugin in Plugins)
            {
                plugin.Attach(this);
            }

            logFileNamePtr = Marshal.StringToHGlobalUni(etlFilePath);
            readerHandle = GCHandle.Alloc(this);

            EVENT_TRACE_LOGFILEW logfile = new()
            {
                LogFileName = logFileNamePtr,
                ProcessTraceMode =
                    EtwNativeConstants.PROCESS_TRACE_MODE_EVENT_RECORD |
                    EtwNativeConstants.PROCESS_TRACE_MODE_RAW_TIMESTAMP,
                EventRecordCallback = &OnEventRecordCallback,
                Context = GCHandle.ToIntPtr(readerHandle),
            };

            traceHandle = NativeMethods.OpenTrace(ref logfile);
            if (traceHandle == EtwNativeConstants.InvalidProcessTraceHandle)
            {
                int openError = Marshal.GetLastPInvokeError();
                Console.Error.WriteLine($"OpenTrace 失敗,Win32 錯誤碼: {openError}");
                throw new InvalidOperationException("ETL 解析失敗。");
            }

            _readResult!.ProcessorCount = logfile.LogfileHeader.NumberOfProcessors;
            _readResult.BuffersLost = logfile.LogfileHeader.BuffersLost;
            _readResult.TraceStartTime = logfile.LogfileHeader.StartTime == 0
                ? null
                : DateTime.FromFileTime(logfile.LogfileHeader.StartTime);
            _readResult.TraceEndTime = logfile.LogfileHeader.EndTime == 0
                ? null
                : DateTime.FromFileTime(logfile.LogfileHeader.EndTime);
            _readResult.PerfFreq = logfile.LogfileHeader.PerfFreq;
            _readResult.BootTime = logfile.LogfileHeader.BootTime <= 0
                ? null
                : DateTime.FromFileTime(logfile.LogfileHeader.BootTime);
            _readResult.CpuSpeedInMHz = logfile.LogfileHeader.LogInstance.CpuSpeedInMHz;
            ConfigureTimestampConversion(in logfile.LogfileHeader);
            if (DiskIoOperationCompleted is not null || DiskIoOperation is not null)
                _diskIoCorrelation = new DiskIoCorrelation();
            if (FileIO is not null || FileIoOperation is not null || FileIoName is not null || FileIoCreate is not null ||
                FileIoSimpleOp is not null || FileIoReadWrite is not null || FileIoInfo is not null ||
                FileIoDirectory is not null || FileIoOperationEnd is not null)
                _fileIoCorrelation = new FileIoCorrelation();

            Console.WriteLine("=== ETL 檔頭資訊 ===");
            Console.WriteLine($"處理器數量: {logfile.LogfileHeader.NumberOfProcessors}");
            Console.WriteLine($"緩衝區大小: {logfile.LogfileHeader.BufferSize} KB");
            Console.WriteLine($"已寫入緩衝區數: {logfile.LogfileHeader.BuffersWritten}");
            Console.WriteLine($"遺失緩衝區數: {logfile.LogfileHeader.BuffersLost}");
            Console.WriteLine("====================");

            uint processResult = NativeMethods.ProcessTrace(ref traceHandle, 1, 0, 0);

            if (processResult != 0)
            {
                Console.Error.WriteLine($"ProcessTrace 失敗,Win32 錯誤碼: {processResult}");
                throw new InvalidOperationException("ETL 解析失敗。");
            }

            _readResult.EventsLost = logfile.EventsLost;
            if (_diskIoCorrelation is { } correlation)
            {
                _readResult.UnmatchedDiskIoInitializations = correlation.UnmatchedInitializations + correlation.RemainingInitializations;
                _readResult.UnmatchedDiskIoCompletions = correlation.UnmatchedCompletions;
            }
            if (_fileIoCorrelation is { } fileCorrelation)
            {
                _readResult.UnmatchedFileIoInitializations = fileCorrelation.UnmatchedInitializations + fileCorrelation.RemainingInitializations;
                _readResult.UnmatchedFileIoCompletions = fileCorrelation.UnmatchedCompletions;
            }

            foreach (IEtlReaderPlugin plugin in Plugins)
            {
                plugin.Complete(_readResult);
            }
        }
        finally
        {
            _diskIoCorrelation = null;
            _fileIoCorrelation = null;
            foreach (IEtlReaderPlugin plugin in Plugins)
            {
                plugin.Detach(this);
            }

            if (traceHandle != EtwNativeConstants.InvalidProcessTraceHandle)
            {
                NativeMethods.CloseTrace(traceHandle);
            }

            if (logFileNamePtr != 0)
            {
                Marshal.FreeHGlobal(logFileNamePtr);
            }

            if (readerHandle.IsAllocated)
            {
                readerHandle.Free();
            }

            // 釋放 GetOrAddSchema 透過 Marshal.AllocHGlobal 配置的所有 schema 緩衝區,避免原生記憶體洩漏。
            foreach (nint schemaPtr in s_schemaCache.Values)
            {
                if (schemaPtr != 0)
                {
                    Marshal.FreeHGlobal(schemaPtr);
                }
            }

            s_schemaCache.Clear();
            s_cachedSchemaCache.Clear();
            _usbSchemaCache.Clear();
            _usbFields.Clear();
        }
    }

    private nint GetOrAddSchema(nint eventRecordPtr, in EVENT_HEADER header)
    {
        var key = new SchemaKey(header.ProviderId, header.EventDescriptor.Id, header.EventDescriptor.Version, header.EventDescriptor.Opcode);
        if (s_schemaCache.TryGetValue(key, out nint cachedInfoPtr))
        {
            return cachedInfoPtr;
        }

        uint bufferSize = 0;
        uint status = NativeMethods.TdhGetEventInformation(eventRecordPtr, 0, 0, 0, ref bufferSize);

        nint infoPtr = 0;
        if (status == EtwNativeConstants.ERROR_INSUFFICIENT_BUFFER && bufferSize > 0)
        {
            infoPtr = Marshal.AllocHGlobal((int)bufferSize);
            status = NativeMethods.TdhGetEventInformation(eventRecordPtr, 0, 0, infoPtr, ref bufferSize);

            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                Marshal.FreeHGlobal(infoPtr);
                infoPtr = 0;
            }
        }
        else if (status != EtwNativeConstants.ERROR_SUCCESS)
        {
            //Console.Error.WriteLine($"[Schema] TdhGetEventInformation 探測失敗: Provider={key.ProviderId} Id={key.Id} Version={key.Version} Opcode={key.Opcode} 錯誤碼={status}");
        }

        s_schemaCache[key] = infoPtr;
        return infoPtr;
    }

    private unsafe nint GetOrAddSchema_1(EVENT_RECORD* eventRecordPtr)
    {
        var key = new SchemaKey(eventRecordPtr->EventHeader.ProviderId, eventRecordPtr->EventHeader.EventDescriptor.Id, eventRecordPtr->EventHeader.EventDescriptor.Version, eventRecordPtr->EventHeader.EventDescriptor.Opcode);
        if (s_schemaCache.TryGetValue(key, out nint cachedInfoPtr))
        {
            return cachedInfoPtr;
        }

        uint bufferSize = 0;
        uint status = NativeMethods.TdhGetEventInformation(eventRecordPtr, 0, 0, 0, ref bufferSize);

        nint infoPtr = 0;
        if (status == EtwNativeConstants.ERROR_INSUFFICIENT_BUFFER && bufferSize > 0)
        {
            infoPtr = Marshal.AllocHGlobal((int)bufferSize);
            status = NativeMethods.TdhGetEventInformation(eventRecordPtr, 0, 0, infoPtr, ref bufferSize);

            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                Marshal.FreeHGlobal(infoPtr);
                infoPtr = 0;
            }
        }
        else if (status != EtwNativeConstants.ERROR_SUCCESS)
        {
            //Console.Error.WriteLine($"[Schema] TdhGetEventInformation 探測失敗: Provider={key.ProviderId} Id={key.Id} Version={key.Version} Opcode={key.Opcode} 錯誤碼={status}");
        }

        s_schemaCache[key] = infoPtr;
        return infoPtr;
    }

    private unsafe CachedSchema? GetOrAddCachedSchema(EVENT_RECORD* eventRecordPtr)
    {
        var key = new SchemaKey(eventRecordPtr->EventHeader.ProviderId, eventRecordPtr->EventHeader.EventDescriptor.Id, eventRecordPtr->EventHeader.EventDescriptor.Version, eventRecordPtr->EventHeader.EventDescriptor.Opcode);
        if (s_cachedSchemaCache.TryGetValue(key, out CachedSchema? cachedSchema))
        {
            return cachedSchema;
        }

        nint infoPtr = GetOrAddSchema_1(eventRecordPtr);
        if (infoPtr == 0)
        {
            s_cachedSchemaCache[key] = null;
            return null;
        }

        ref readonly TRACE_EVENT_INFO info = ref Unsafe.AsRef<TRACE_EVENT_INFO>((void*)infoPtr);
        int propertyInfoBase = Marshal.SizeOf<TRACE_EVENT_INFO>();
        int propertyInfoSize = Marshal.SizeOf<EVENT_PROPERTY_INFO>();
        var properties = new List<CachedProperty>(info.TopLevelPropertyCount);

        for (int i = 0; i < info.TopLevelPropertyCount; i++)
        {
            nint propertyInfoPtr = infoPtr + propertyInfoBase + (i * propertyInfoSize);
            ref readonly EVENT_PROPERTY_INFO property = ref Unsafe.AsRef<EVENT_PROPERTY_INFO>((void*)propertyInfoPtr);

            if ((property.Flags & PROPERTY_FLAGS.PropertyStruct) != 0)
            {
                continue;
            }

            string propertyName = Marshal.PtrToStringUni(infoPtr + property.NameOffset) ?? string.Empty;
            properties.Add(new CachedProperty(
                propertyName,
                property.Flags,
                (TdhInType)property.InType,
                (TdhOutType)property.OutType,
                property.Length));
        }

        cachedSchema = new CachedSchema
        {
            NativeInfoPtr = infoPtr,
            Properties = properties.ToDictionary(x=>x.Name)
        };
        s_cachedSchemaCache[key] = cachedSchema;
        return cachedSchema;
    }

    private unsafe CachedSchema? GetOrAddCachedSchema(nint eventRecordPtr, in EVENT_HEADER header)
    {
        var key = new SchemaKey(header.ProviderId, header.EventDescriptor.Id, header.EventDescriptor.Version, header.EventDescriptor.Opcode);
        if (s_cachedSchemaCache.TryGetValue(key, out CachedSchema? cachedSchema))
        {
            return cachedSchema;
        }

        nint infoPtr = GetOrAddSchema(eventRecordPtr, in header);
        if (infoPtr == 0)
        {
            s_cachedSchemaCache[key] = null;
            return null;
        }

        ref readonly TRACE_EVENT_INFO info = ref Unsafe.AsRef<TRACE_EVENT_INFO>((void*)infoPtr);
        int propertyInfoBase = Marshal.SizeOf<TRACE_EVENT_INFO>();
        int propertyInfoSize = Marshal.SizeOf<EVENT_PROPERTY_INFO>();
        var properties = new List<CachedProperty>(info.TopLevelPropertyCount);

        for (int i = 0; i < info.TopLevelPropertyCount; i++)
        {
            nint propertyInfoPtr = infoPtr + propertyInfoBase + (i * propertyInfoSize);
            ref readonly EVENT_PROPERTY_INFO property = ref Unsafe.AsRef<EVENT_PROPERTY_INFO>((void*)propertyInfoPtr);

            if ((property.Flags & PROPERTY_FLAGS.PropertyStruct) != 0)
            {
                continue;
            }

            string propertyName = Marshal.PtrToStringUni(infoPtr + property.NameOffset) ?? string.Empty;
            properties.Add(new CachedProperty(
                propertyName,
                property.Flags,
                (TdhInType)property.InType,
                (TdhOutType)property.OutType,
                property.Length));
        }

        cachedSchema = new CachedSchema
        {
            NativeInfoPtr = infoPtr,
            Properties = properties.ToDictionary(x=>x.Name)
        };
        s_cachedSchemaCache[key] = cachedSchema;
        return cachedSchema;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe void OnEventRecordCallback(EVENT_RECORD* eventRecordPtr)
    {
        ((EtlFileReader)GCHandle.FromIntPtr(eventRecordPtr->UserContext).Target!).OnEventRecord(eventRecordPtr);
    }

    public delegate void ThreadCSwitchEventHandler(in CSwitchEventInfo data);
    public event ThreadCSwitchEventHandler? ThreadCSwitch;

    public delegate void ThreadReadyEventHandler(in ReadyThreadEventInfo data);
    /// <summary>ReadyThread(opcode 50):執行緒被喚醒轉為 Ready。擷取需 EVENT_TRACE_FLAG_DISPATCHER。</summary>
    public event ThreadReadyEventHandler? ThreadReady;

    public delegate void StackWalkEventHandler(StackWalkEventInfo data);
    /// <summary>核心事件附帶的呼叫堆疊;擷取需 <see cref="TraceSessionBuilder.WithKernelStackTracing"/>。</summary>
    public event StackWalkEventHandler? StackWalk;

    public delegate void FileIOEventHandler(in FileIOEventInfo data);
    /// <summary>Kernel FileIO 事件;擷取需 <see cref="KernelTraceFlags.EVENT_TRACE_FLAG_FILE_IO"/> 與可選的
    /// <see cref="KernelTraceFlags.EVENT_TRACE_FLAG_FILE_IO_INIT"/>。</summary>
    public event FileIOEventHandler? FileIO;

    public delegate void FileIoOperationHandler(in FileIoMatchedOperation data);
    /// <summary>依 IRP 配對到開始事件的 FileIO 結束事件；遺失或歧義不會派發配對。</summary>
    public event FileIoOperationHandler? FileIoOperation;

    public event Action<FileIoNameEventInfo>? FileIoName;
    public event Action<FileIoCreateEventInfo>? FileIoCreate;
    public delegate void FileIoSimpleOpHandler(in FileIoSimpleOpEventInfo data);
    public event FileIoSimpleOpHandler? FileIoSimpleOp;
    public delegate void FileIoReadWriteHandler(in FileIoReadWriteEventInfo data);
    public event FileIoReadWriteHandler? FileIoReadWrite;
    public delegate void FileIoInfoHandler(in FileIoInfoEventInfo data);
    public event FileIoInfoHandler? FileIoInfo;
    public event Action<FileIoDirectoryEventInfo>? FileIoDirectory;
    public delegate void FileIoOperationEndHandler(in FileIoOperationEndEventInfo data);
    public event FileIoOperationEndHandler? FileIoOperationEnd;

    public delegate void KernelClassicEventHandler(in KernelClassicEventInfo data);
    /// <summary>未另有強型別解析器的 NT Kernel Logger 事件，透過 TDH 字串欄位公開，供 SystemCall/ALPC 等深挖使用。</summary>
    public event KernelClassicEventHandler? KernelClassicEvent;

    public delegate void CorrelationEventHandler(in CorrelationEventInfo data);
    /// <summary>ETW ActivityId/RelatedActivityId 可用的原始事件索引。</summary>
    public event CorrelationEventHandler? CorrelationEvent;

    public delegate void HardFaultEventHandler(in HardFaultEventInfo data);
    /// <summary>需從磁碟讀回分頁的缺頁;擷取需 EVENT_TRACE_FLAG_MEMORY_HARD_FAULTS。</summary>
    public event HardFaultEventHandler? HardFault;

    public delegate void ThreadStartStopEventHandler(in ThreadStartStopEventInfo data);
    public event ThreadStartStopEventHandler? ThreadStart;
    public event ThreadStartStopEventHandler? ThreadStop;
    public event ThreadStartStopEventHandler? ThreadDCStart;
    public event ThreadStartStopEventHandler? ThreadDCStop;

    public delegate void ThreadSetNameEventHandler(in ThreadSetNameEventInfo data);
    /// <summary>執行緒事後透過 SetThreadDescription() 命名/改名時觸發(對應 opcode=72，詳見型別文件註解)。</summary>
    public event ThreadSetNameEventHandler? ThreadSetName;

    public delegate void ProcessEventHandler(in ProcessInfo process);
    /// <summary>對應 Process provider 的 Opcode 1(Start):追蹤期間內真正建立的新程序。</summary>
    public event ProcessEventHandler? ProcessStart;
    /// <summary>對應 Process provider 的 Opcode 2(Stop):追蹤期間內真正終止的程序。</summary>
    public event ProcessEventHandler? ProcessStop;
    /// <summary>
    /// 對應 Process provider 的 Opcode 3(DCStart):追蹤「開始」當下的 rundown,列出當時已在執行的既存程序,
    /// 語意上與 ProcessStart(這段追蹤期間內真正建立的新程序)不同,故獨立成事件,不與 ProcessStart 混用
    /// (比照既有的 ThreadDCStart 與 ThreadStart 區分方式)。
    /// </summary>
    public event ProcessEventHandler? ProcessDCStart;
    /// <summary>
    /// 對應 Process provider 的 Opcode 4(DCStop):追蹤「結束」當下的 rundown,列出當時仍在執行的程序,
    /// 語意是「這個程序在追蹤結束當下仍存活」,並非終止事件,故獨立成事件,不可比照 ProcessStop 處理
    /// (比照既有的 ThreadDCStop 與 ThreadStop 區分方式;此區分先前缺漏,已修正,詳見
    /// <see cref="ProcessDataSourceCollector"/> 文件註解)。
    /// </summary>
    public event ProcessEventHandler? ProcessDCStop;

    /// <summary>
    /// 對應 Process provider 的 Opcode 11(Terminate)。此事件的 TDH schema 只定義 ProcessId 一個欄位,
    /// 不含 ImageFileName/UserSID 等完整資訊,因此獨立為輕量事件,避免與 ProcessStart/ProcessStop
    /// (opcode 1/2/3/4,擁有完整 ProcessInfo)混用造成接收端誤判欄位缺漏原因。
    /// </summary>
    public delegate void ProcessTerminateEventHandler(in ProcessTerminateInfo data);
    public event ProcessTerminateEventHandler? ProcessTerminate;

    public delegate void ProcessCounterEventHandler(in ProcessCounterEventInfo data);
    public event ProcessCounterEventHandler? ProcessCounter;

    /// <summary>對應 Microsoft-Windows-Services 的 EventId=105(StatusChange):服務狀態變化(含目前所在的 ProcessId)。</summary>
    public delegate void ServiceStatusChangeEventHandler(in ServiceStatusChangeEventInfo data);
    public event ServiceStatusChangeEventHandler? ServiceStatusChange;
    public delegate void ServiceGroupEventHandler(in ServiceGroupEventInfo data);
    public event ServiceGroupEventHandler? ServiceGroup;
    public delegate void ServiceMainEventHandler(in ServiceMainEventInfo data);
    public event ServiceMainEventHandler? ServiceMain;
    public delegate void ServiceSnapshotEventHandler(in ServiceSnapshotEventInfo data);
    public event ServiceSnapshotEventHandler? ServiceSnapshot;

    public delegate void PerfInfoDpcEventHandler(in DpcEventInfo data);
    public event PerfInfoDpcEventHandler? PerfInfoThreadedDPC;
    public event PerfInfoDpcEventHandler? PerfInfoDPC;
    public event PerfInfoDpcEventHandler? PerfInfoTimerDPC;

    public delegate void PerfInfoIsrEventHandler(in InterruptEventInfo data);
    public event PerfInfoIsrEventHandler? PerfInfoISR;

    /// <summary>
    /// 對應 TraceProcessor 的 trace.UseMemoryUtilizationData():Microsoft-Windows-Kernel-Memory 提供者
    /// Event Id=1 Version=1(MemInfo)系統記憶體用量快照,須以 <see cref="TraceSessionBuilder.KernelMemoryProviderGuid"/>
    /// 搭配 <see cref="TraceSessionBuilder.KernelMemoryMemInfoKeyword"/> 關鍵字擷取才會觸發。
    /// </summary>
    public delegate void MemoryUtilizationEventHandler(in MemoryUtilizationEventInfo data);
    public event MemoryUtilizationEventHandler? MemoryUtilization;

    /// <summary>
    /// Microsoft-Windows-Kernel-Memory Event Id=2(MemInfoWS):所有行程的工作集/認可大小快照,
    /// 需以 <see cref="TraceSessionBuilder.KernelMemoryProviderGuid"/> 搭配 MEMINFO_EX 關鍵字(0x40)擷取。
    /// </summary>
    public delegate void MemoryWorkingSetSnapshotEventHandler(in MemoryWorkingSetSnapshotEventInfo data);
    public event MemoryWorkingSetSnapshotEventHandler? MemoryWorkingSetSnapshot;

    public delegate void PerfInfoProfileEventHandler(ProfileEventInfo data);
    public event PerfInfoProfileEventHandler? PerfInfoProfile;

    public delegate void ImageLoadEventHandler(in ImageLoadEventInfo data);
    public event ImageLoadEventHandler? ImageLoad;
    public event ImageLoadEventHandler? ImageUnload;
    public event ImageLoadEventHandler? ImageDCStart;
    public event ImageLoadEventHandler? ImageDCStop;
    public delegate void ImagePdbIdentityEventHandler(in ImagePdbIdentityEventInfo data);
    /// <summary>讀取 KernelTraceControl merge 注入的 PDB GUID/Age，供跨機器符號解析使用。</summary>
    public event ImagePdbIdentityEventHandler? ImagePdbIdentity;

    public delegate void ImageLoadEventHandlerRef(in ImageLoadEventInfoRef data);
    public event ImageLoadEventHandlerRef? ImageLoadRef;
    public delegate void KernelAcpiTemperatureNotificationEventHandler(in KernelAcpiEventInfo_TemperatureNotification data);
    public event KernelAcpiTemperatureNotificationEventHandler? KernelAcpiTemperatureNotification;

    public delegate void KernelAcpiAmlMethodTraceEventHandler(in KernelAcpiEventInfo_AmlMethodTrace data);
    public event KernelAcpiAmlMethodTraceEventHandler? KernelAcpiAmlMethodTrace;

    public delegate void KernelAcpiTemperatureChangeEventHandler(in KernelAcpiEventInfo_TemperatureChange data);
    public event KernelAcpiTemperatureChangeEventHandler? KernelAcpiTemperatureChange;

    public delegate void KernelAcpiFrequentAmlMethodEventHandler(in KernelAcpiEventInfo_FrequentAmlMethod data);
    public event KernelAcpiFrequentAmlMethodEventHandler? KernelAcpiFrequentAmlMethod;

    public delegate void KernelPowerEventHandler(KernelPowerEventInfo data);
    public event KernelPowerEventHandler? KernelPower;

    public delegate void WmiActivityEventHandler_24(in WmiActivityEventInfo_24 data);
    public event WmiActivityEventHandler_24? WmiActivity_24;
    public delegate void WmiActivityEventHandler_11(in WmiActivityEventInfo_11 data);
    public event WmiActivityEventHandler_11? WmiActivity_11;
    public delegate void WmiActivityEventHandler_17(in WmiActivityEventInfo_17 data);
    public event WmiActivityEventHandler_17? WmiActivity_17;
    public delegate void WmiActivityEventHandler_12(in WmiActivityEventInfo_12 data);
    public event WmiActivityEventHandler_12? WmiActivity_12;
    public delegate void WmiActivityEventHandler_13(in WmiActivityEventInfo_13 data);
    public event WmiActivityEventHandler_13? WmiActivity_13;
    public delegate void WmiActivityEventHandler_16(in WmiActivityEventInfo_16 data);
    public event WmiActivityEventHandler_16? WmiActivity_16;
    public delegate void WmiActivityEventHandler_20(in WmiActivityEventInfo_20 data);
    public event WmiActivityEventHandler_20? WmiActivity_20;
    public delegate void WmiActivityEventHandler_22(in WmiActivityEventInfo_22 data);
    public event WmiActivityEventHandler_22? WmiActivity_22;
    public delegate void WmiActivityEventHandler_100(in WmiActivityEventInfo_100 data);
    public event WmiActivityEventHandler_100? WmiActivity_100;
    public delegate void WmiActivityEventHandler_101(in WmiActivityEventInfo_101 data);
    public event WmiActivityEventHandler_101? WmiActivity_101;
    public delegate void WmiActivityEventHandler_5857(in WmiActivityEventInfo_5857 data);
    public event WmiActivityEventHandler_5857? WmiActivity_5857;
    public delegate void WmiActivityEventHandler_5858(in WmiActivityEventInfo_5858 data);
    public event WmiActivityEventHandler_5858? WmiActivity_5858;

    public delegate void EnergyEstimationEngine_37Handler(in EnergyEstimationEngineEventInfo_37 data);
    public event EnergyEstimationEngine_37Handler? EnergyEstimationEngine_37;

    public delegate void EnergyEstimationEngine_33Handler(in EnergyEstimationEngineEventInfo_33 data);
    public event EnergyEstimationEngine_33Handler? EnergyEstimationEngine_33;

    public delegate void EnergyEstimationEngine_14Handler(in EnergyEstimationEngineEventInfo_14 data);
    public event EnergyEstimationEngine_14Handler? EnergyEstimationEngine_14;

    public delegate void EnergyEstimationEngine_18Handler(in EnergyEstimationEngineEventInfo_18 data);
    public event EnergyEstimationEngine_18Handler? EnergyEstimationEngine_18;

    public delegate void EnergyEstimationEngine_35Handler(in EnergyEstimationEngineEventInfo_35 data);
    public event EnergyEstimationEngine_35Handler? EnergyEstimationEngine_35;

    public delegate void PowerMeterPollingEventInfo_4Handler(in PowerMeterPollingEventInfo_4 data);
    public event PowerMeterPollingEventInfo_4Handler? PowerMeterPollingEventInfo_4;

    /// <summary>PMP Event ID 2(EnergyMeterRundown,通道名稱中繼)。</summary>
    public delegate void PowerMeterPollingEventInfo_2Handler(in PowerMeterPollingEventInfo_2 data);
    public event PowerMeterPollingEventInfo_2Handler? PowerMeterPollingEventInfo_2;

    /// <summary>PMP Event ID 3(單一計量瞬時值回報)。</summary>
    public delegate void PowerMeterPollingEventInfo_3Handler(in PowerMeterPollingEventInfo_3 data);
    public event PowerMeterPollingEventInfo_3Handler? PowerMeterPollingEventInfo_3;

    public delegate void DiskIoOperationHandler(DiskIoOperation operation);
    public event DiskIoOperationHandler? DiskIoOperationCompleted;

    /// <summary>Kernel DiskIo 讀/寫/Flush 完成事件,需以 EVENT_TRACE_FLAG_DISK_IO 擷取。</summary>
    public delegate void DiskIoCompleteEventHandler(in DiskIoCompleteEventInfo data);
    public event DiskIoCompleteEventHandler? DiskIoComplete;

    /// <summary>ReadInit/WriteInit/FlushInit；需啟用 EVENT_TRACE_FLAG_DISK_IO_INIT。</summary>
    public delegate void DiskIoInitEventHandler(in DiskIoInitEventInfo data);
    public event DiskIoInitEventHandler? DiskIoInit;

    /// <summary>Driver 事件；需啟用 EVENT_TRACE_FLAG_DRIVER。</summary>
    public delegate void DiskIoDriverEventHandler(in DiskIoDriverEventInfo data);
    public event DiskIoDriverEventHandler? DiskIoDriver;

    /// <summary>RedirectedInit 的原始酬載；只在回呼期間有效。</summary>
    public delegate void DiskIoRedirectedEventHandler(in DiskIoRedirectedEventInfo data);
    public event DiskIoRedirectedEventHandler? DiskIoRedirected;

    /// <summary>每筆完成事件與可明確配對的起始事件。</summary>
    public delegate void DiskIoMatchedOperationHandler(in DiskIoMatchedOperation data);
    public event DiskIoMatchedOperationHandler? DiskIoOperation;

    /// <summary>Kernel TcpIp/UdpIp 傳送/接收事件(IPv4 與 IPv6),需以 EVENT_TRACE_FLAG_NETWORK_TCPIP 擷取。</summary>
    public delegate void TcpIpTransferEventHandler(in TcpIpTransferEventInfo data);
    public event TcpIpTransferEventHandler? TcpIpTransfer;

    /// <summary>Kernel TcpIp 連線/重傳事件,需以 EVENT_TRACE_FLAG_NETWORK_TCPIP 擷取。</summary>
    public delegate void TcpIpControlEventHandler(in TcpIpControlEventInfo data);
    public event TcpIpControlEventHandler? TcpIpControl;

    /// <summary>所有 SystemConfig rundown 事件(不論 opcode),欄位以名稱→字串提供。</summary>
    public delegate void SystemConfigRecordEventHandler(in SystemConfigEventInfo data);
    public event SystemConfigRecordEventHandler? SystemConfigRecord;

    /// <summary>Kernel-Processor-Power Event 111 (每顆處理器的實際交付頻率),需啟用該 provider 的 keyword 0x80。</summary>
    public delegate void ProcessorDeliveredPerformanceEventHandler(in ProcessorDeliveredPerformanceEventInfo data);
    public event ProcessorDeliveredPerformanceEventHandler? ProcessorDeliveredPerformance;

    /// <summary>Kernel Power Event ID 63(電源請求解析度變更/是否忽略請求)。</summary>
    public delegate void KernelPowerEventHandler_63(in KernelPowerEventInfo_63 data);
    public event KernelPowerEventHandler_63? KernelPower_63;

    /// <summary>
    /// 系統電源/散熱/計時器狀態變化(對照表見 <see cref="SystemPowerEvents"/>):睡眠/喚醒、新式待命、AC/DC、
    /// 電源計畫/模式、熱區被動/主動散熱、外部/韌體降頻、計時器解析度、Idle resiliency。
    /// 擷取需 <see cref="TraceSessionBuilder.WithSystemPowerMonitoring"/>。
    /// </summary>
    public delegate void SystemPowerStateChangeEventHandler(in SystemPowerEventInfo data);
    public event SystemPowerStateChangeEventHandler? SystemPowerStateChange;

    /// <summary>
    /// Microsoft-Windows-DxgKrnl(GPU / WDDM)的原始事件：DMA packet、Queue packet、Adapter / Node / Segment、
    /// Device / Context、GPU 記憶體用量、GPU 效能資料…。<see cref="DxgKrnlEventInfo.Payload"/> 只在回呼期間有效。
    /// 沒有訂閱者時，DxgKrnl 事件會在建立 TDH schema 之前就被略過，不增加額外成本。
    /// </summary>
    public delegate void DxgKrnlEventHandler(in DxgKrnlEventInfo data);
    public event DxgKrnlEventHandler? DxgKrnl;

    /// <summary>
    /// USB（USBXHCI / UCX / USBHUB3 / USBPORT / USBHUB）與相機（USBVideo / MF-FrameServer）provider 的事件，
    /// 欄位依 manifest 解碼（含 struct 成員）。沒有訂閱時這些事件不會被解碼。
    /// </summary>
    public delegate void UsbEventHandler(in UsbEventInfo data);
    public event UsbEventHandler? Usb;

    /// <summary>Kernel SystemConfig 的 PnP 裝置清單(opcode 22)，用來把 GPU Adapter 對應到裝置名稱與 Device Instance Id。</summary>
    public delegate void SystemConfigPnPEventHandler(in SystemConfigPnPEventInfo data);
    public event SystemConfigPnPEventHandler? SystemConfigPnP;

    /// <summary>
    /// 以 <see cref="SubscribeManifestEvents"/> 訂閱的 manifest-based provider 事件，欄位以 TDH manifest 解碼（含 struct 成員）。
    /// 不影響同一事件原本的分派（例如 DxgKrnl 事件仍會送到 <see cref="DxgKrnl"/>）。
    /// </summary>
    public delegate void ManifestEventHandler(in ManifestEventInfo data);
    public event ManifestEventHandler? ManifestEvent;

    private readonly Dictionary<Guid, HashSet<ushort>?> _manifestSubscriptions = [];

    /// <summary>
    /// 讓 <see cref="ManifestEvent"/> 收到 <paramref name="providerId"/> 的事件；<paramref name="eventIds"/> 為空代表全部事件。
    /// 只解碼訂閱的事件，因此 DxgKrnl 這類大量 provider 請指定 event ID。
    /// </summary>
    public void SubscribeManifestEvents(Guid providerId, params ushort[] eventIds)
    {
        if (eventIds.Length == 0)
        {
            _manifestSubscriptions[providerId] = null;
            return;
        }

        if (!_manifestSubscriptions.TryGetValue(providerId, out HashSet<ushort>? ids))
        {
            _manifestSubscriptions[providerId] = ids = [];
        }

        ids?.UnionWith(eventIds);
    }

    private static unsafe Guid? ReadRelatedActivityId(EVENT_RECORD* eventRecordPtr)
    {
        const ushort RelatedActivityIdExtType = 0x0001;
        if (eventRecordPtr is null || eventRecordPtr->ExtendedDataCount == 0 || eventRecordPtr->ExtendedData == 0)
            return null;

        int itemSize = sizeof(EVENT_HEADER_EXTENDED_DATA_ITEM);
        for (int i = 0; i < eventRecordPtr->ExtendedDataCount; i++)
        {
            var item = (EVENT_HEADER_EXTENDED_DATA_ITEM*)
                (eventRecordPtr->ExtendedData + i * (nint)itemSize);
            if (item->ExtType != RelatedActivityIdExtType || item->DataSize < 16 || item->DataPtr == 0)
                continue;
            return *(Guid*)item->DataPtr;
        }
        return null;
    }

    private unsafe void OnEventRecord(EVENT_RECORD* eventRecordPtr)
    {
        s_eventCount++;

        long rawTimestamp = eventRecordPtr->EventHeader.TimeStamp;
        DateTime timestamp = ConvertRawTimestamp(rawTimestamp);
        if (CorrelationEvent is not null)
        {
            ref readonly EVENT_HEADER header = ref eventRecordPtr->EventHeader;
            Guid? relatedActivityId = ReadRelatedActivityId(eventRecordPtr);
            if (header.ActivityId != Guid.Empty || relatedActivityId is not null)
            {
                CorrelationEventInfo info = new()
                {
                    Timestamp = timestamp,
                    RawTimestamp = rawTimestamp,
                    ProviderId = header.ProviderId,
                    EventId = header.EventDescriptor.Id,
                    Version = header.EventDescriptor.Version,
                    Opcode = header.EventDescriptor.Opcode,
                    ProcessId = header.ProcessId,
                    ThreadId = header.ThreadId,
                    ActivityId = header.ActivityId,
                    RelatedActivityId = relatedActivityId,
                };
                CorrelationEvent(in info);
            }
        }

        if (ManifestEvent is not null && _manifestSubscriptions.Count > 0 &&
            _manifestSubscriptions.TryGetValue(eventRecordPtr->EventHeader.ProviderId, out HashSet<ushort>? manifestIds) &&
            (manifestIds is null || manifestIds.Contains(eventRecordPtr->EventHeader.EventDescriptor.Id)))
        {
            DispatchManifestEvent(timestamp, rawTimestamp, eventRecordPtr);
        }

        //Console.WriteLine(
        //    $"[{s_eventCount}] ProviderId={record.EventHeader.ProviderId} " +
        //    $"EventId={record.EventHeader.EventDescriptor.Id} Opcode={record.EventHeader.EventDescriptor.Opcode} " +
        //    $"時間={timestamp:yyyy-MM-dd HH:mm:ss.fff} " +
        //    $"PID={record.EventHeader.ProcessId} TID={record.EventHeader.ThreadId}");

        if (eventRecordPtr->EventHeader.ProviderId == s_systemConfigProviderId)
        {
            byte systemConfigOpcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode;
            CachedSchema? systemConfigSchema = GetOrAddCachedSchema(eventRecordPtr);
            if (systemConfigSchema is not null && SystemConfigRecord is not null)
            {
                SystemConfigEventInfo record = new()
                {
                    Timestamp = timestamp,
                    Opcode = systemConfigOpcode,
                    Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
                    Properties = ReadScalarProperties(eventRecordPtr, systemConfigSchema),
                };
                SystemConfigRecord(in record);
            }
            if (systemConfigSchema is not null && systemConfigOpcode == SystemConfigCpuOpcode)
            {
                uint memorySizeMegabytes =
                    GetRawProperty<uint>(eventRecordPtr, "MemSize", systemConfigSchema);
                uint pageSizeBytes =
                    GetRawProperty<uint>(eventRecordPtr, "PageSize", systemConfigSchema);
                if (memorySizeMegabytes > 0 && pageSizeBytes > 0)
                {
                    _readResult!.UsableMemorySizeBytes =
                        checked((ulong)memorySizeMegabytes * 1024UL * 1024UL);
                    _readResult.MemoryPageSizeBytes = pageSizeBytes;
                }
            }

            else if (systemConfigSchema is not null &&
                     systemConfigOpcode == SystemConfigServicesOpcode &&
                     ServiceSnapshot is not null)
            {
                ServiceSnapshotEventInfo snapshot = ParseServiceSnapshotPayload(eventRecordPtr, systemConfigSchema);
                ServiceSnapshot(in snapshot);
            }
            else if (systemConfigSchema is not null &&
                     systemConfigOpcode == SystemConfigPnPOpcode &&
                     SystemConfigPnP is not null)
            {
                SystemConfigPnPEventInfo pnpEvent = ParseSystemConfigPnPPayload(timestamp, eventRecordPtr, systemConfigSchema);
                SystemConfigPnP(in pnpEvent);
            }
            return;
        }

        if (SystemPowerStateChange is not null &&
            SystemPowerEvents.IsPowerProvider(in eventRecordPtr->EventHeader.ProviderId) &&
            SystemPowerEvents.TryGetKind(eventRecordPtr->EventHeader.ProviderId, eventRecordPtr->EventHeader.EventDescriptor.Id, out SystemPowerEventKind powerKind))
        {
            CachedSchema? powerEventSchema = GetOrAddCachedSchema(eventRecordPtr);
            SystemPowerEventInfo powerEvent = new()
            {
                Timestamp = timestamp,
                ProviderId = eventRecordPtr->EventHeader.ProviderId,
                EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
                Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
                Kind = powerKind,
                ProcessId = eventRecordPtr->EventHeader.ProcessId,
                ThreadId = eventRecordPtr->EventHeader.ThreadId,
                Properties = powerEventSchema is null
                    ? new Dictionary<string, string>(StringComparer.Ordinal)
                    : ReadScalarProperties(eventRecordPtr, powerEventSchema),
            };
            SystemPowerStateChange(in powerEvent);
            // Mapped IDs are not handled by any other branch below.
            return;
        }

        if (eventRecordPtr->EventHeader.ProviderId == s_processorPowerProviderId)
        {
            if (ProcessorDeliveredPerformance is not null &&
                eventRecordPtr->EventHeader.EventDescriptor.Id == ProcessorDeliveredPerfEventId)
            {
                CachedSchema? powerSchema = GetOrAddCachedSchema(eventRecordPtr);
                if (powerSchema is not null)
                {
                    ProcessorDeliveredPerformanceEventInfo perf = new()
                    {
                        Timestamp = timestamp,
                        Group = (ushort)GetRawPropertyUInt64(eventRecordPtr, "Group", powerSchema),
                        Number = (uint)GetRawPropertyUInt64(eventRecordPtr, "Number", powerSchema),
                        DeliveredPerformance = (uint)GetRawPropertyUInt64(eventRecordPtr, "DeliveredPerformance", powerSchema),
                        DeliveredFrequency = (uint)GetRawPropertyUInt64(eventRecordPtr, "DeliveredFrequency", powerSchema),
                        DurationInUs = (uint)GetRawPropertyUInt64(eventRecordPtr, "DurationInUs", powerSchema),
                    };
                    ProcessorDeliveredPerformance(in perf);
                }
            }
            return;
        }

        if (eventRecordPtr->EventHeader.ProviderId == s_kernelMemoryProviderId)
        {
            if (MemoryUtilization is not null &&
                eventRecordPtr->EventHeader.EventDescriptor.Id == 1 &&
                eventRecordPtr->EventHeader.EventDescriptor.Version == 1)
            {
                CachedSchema? memorySchema = GetOrAddCachedSchema(eventRecordPtr);
                if (memorySchema is not null)
                {
                    MemoryUtilizationEventInfo memoryEvent = ParseMemoryUtilizationPayload(timestamp, eventRecordPtr, memorySchema);
                    MemoryUtilization(in memoryEvent);
                }
            }
            else if (MemoryWorkingSetSnapshot is not null &&
                     eventRecordPtr->EventHeader.EventDescriptor.Id == 2)
            {
                MemoryWorkingSetSnapshotEventInfo? wsEvent = ParseMemInfoWsPayload(timestamp, eventRecordPtr);
                if (wsEvent is { } wsEventValue)
                {
                    MemoryWorkingSetSnapshot(in wsEventValue);
                }
            }

            return;
        }

        if (eventRecordPtr->EventHeader.ProviderId == s_stackWalkProviderId)
        {
            if (StackWalk is not null &&
                eventRecordPtr->EventHeader.EventDescriptor.Opcode == StackWalkOpcode &&
                ParseStackWalkPayload(timestamp, eventRecordPtr->BufferContext.ProcessorNumber, in eventRecordPtr->EventHeader,
                    eventRecordPtr->UserData, eventRecordPtr->UserDataLength) is { } stackEvent)
            {
                StackWalk(stackEvent);
            }
            return;
        }

        if (eventRecordPtr->EventHeader.ProviderId == s_pageFaultProviderId)
        {
            if (HardFault is not null &&
                eventRecordPtr->EventHeader.EventDescriptor.Opcode == HardFaultOpcode &&
                ParseHardFaultPayload(timestamp, eventRecordPtr->BufferContext.ProcessorNumber, in eventRecordPtr->EventHeader,
                    eventRecordPtr->UserData, eventRecordPtr->UserDataLength) is { } hardFault)
            {
                HardFault(in hardFault);
            }
            return;
        }

        if (eventRecordPtr->EventHeader.ProviderId == s_threadProviderId)
        {
            byte threadOpcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode;
            if (threadOpcode == ThreadSetNameOpcode)
            {
                if (ThreadSetName is not null)
                {
                    var setNameEvent = ParseThreadSetNamePayload(timestamp, eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
                    if (setNameEvent is { } setNameEventValue)
                    {
                        ThreadSetName(in setNameEventValue);
                    }
                }
                return;
            }
            if (threadOpcode == CSwitchOpcode)
            {
                if (ThreadCSwitch is not null)
                {
                    CSwitchEventInfo? cswitchEvent = ParseCSwitchPayload(
                    timestamp,
                    eventRecordPtr->BufferContext.ProcessorNumber,
                    eventRecordPtr->EventHeader.EventDescriptor.Version,
                    eventRecordPtr->UserData,
                    eventRecordPtr->UserDataLength);
                    if (cswitchEvent is { } cswitchEventValue)
                    {
                        ThreadCSwitch(in cswitchEventValue);
                    }
                }
                return;
            }

            if (threadOpcode == ReadyThreadOpcode)
            {
                if (ThreadReady is not null &&
                    ParseReadyThreadPayload(timestamp, eventRecordPtr->BufferContext.ProcessorNumber, in eventRecordPtr->EventHeader,
                        eventRecordPtr->UserData, eventRecordPtr->UserDataLength) is { } readyEvent)
                {
                    ThreadReady(in readyEvent);
                }
                return;
            }

            if (threadOpcode is ThreadStartOpcode or ThreadEndOpcode or ThreadDCStartOpcode or ThreadDCEndOpcode)
            {
                var threadEvent = ParseThreadStartStopPayload(timestamp, threadOpcode, in eventRecordPtr->EventHeader, eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
                if (threadEvent is { } threadEventValue)
                {
                    ThreadStartStopEventHandler? handler = threadOpcode switch
                    {
                        ThreadStartOpcode => ThreadStart,
                        ThreadEndOpcode => ThreadStop,
                        ThreadDCStartOpcode => ThreadDCStart,
                        ThreadDCEndOpcode => ThreadDCStop,
                        _ => null,
                    };

                    handler?.Invoke(in threadEventValue);
                }
            }

            return;
        }
        if (eventRecordPtr->EventHeader.ProviderId == s_perfInfoProviderId)
        {
            byte perfInfoOpcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode;
            if (perfInfoOpcode == SampledProfileOpcode)
            {
                var profilehr = ProcessProfileEvent(timestamp, eventRecordPtr->BufferContext.ProcessorNumber, in eventRecordPtr->EventHeader, eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
                if (profilehr != null)
                {
                    PerfInfoProfile?.Invoke(profilehr);
                }
                return;
            }

            if (perfInfoOpcode is ThreadDpcOpcode or DpcOpcode or TimerDpcOpcode)
            {
                var dpchr = ProcessDpcEvent(timestamp, eventRecordPtr->BufferContext.ProcessorNumber, in eventRecordPtr->EventHeader, eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
                if (dpchr is { } dpcEventValue)
                {
                    PerfInfoDpcEventHandler? handler = perfInfoOpcode switch
                    {
                        ThreadDpcOpcode => PerfInfoThreadedDPC,
                        DpcOpcode => PerfInfoDPC,
                        TimerDpcOpcode => PerfInfoTimerDPC,
                        _ => null,
                    };

                    handler?.Invoke(in dpcEventValue);
                }
                return;
            }

            if (perfInfoOpcode is InterruptOpcode or InterruptOpcodeAlt)
            {
                var interrupt = ProcessInterruptEvent(timestamp, eventRecordPtr->BufferContext.ProcessorNumber, in eventRecordPtr->EventHeader, eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
                if (interrupt is { } interruptEventValue)
                {
                    PerfInfoISR?.Invoke(in interruptEventValue);
                }
                return;
            }
        }

        if (eventRecordPtr->EventHeader.ProviderId == s_kernelTraceControlTaskGuid &&
            eventRecordPtr->EventHeader.EventDescriptor.Opcode == ImageIdDbgIdRsdsOpcode)
        {
            ImagePdbIdentityEventInfo? identity = ParseImagePdbIdentity(
                timestamp,
                in eventRecordPtr->EventHeader,
                eventRecordPtr->UserData,
                eventRecordPtr->UserDataLength);
            if (identity is { } identityValue)
            {
                ImagePdbIdentity?.Invoke(in identityValue);
            }
            return;
        }

        if (eventRecordPtr->EventHeader.ProviderId == s_imageLoadProviderId)
        {
            byte imageOpcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode;
            if (imageOpcode is ImageLoadOpcode or ImageUnloadOpcode or ImageDCStartOpcode or ImageDCStopOpcode)
            {
                var imageEvent = ParseImageLoadPayload(timestamp, imageOpcode, in eventRecordPtr->EventHeader, eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
                if (imageEvent is { } imageEventValue)
                {
                    switch (imageOpcode)
                    {
                        case ImageLoadOpcode:
                            ImageLoad?.Invoke(in imageEventValue);
                            break;
                        case ImageUnloadOpcode:
                            ImageUnload?.Invoke(in imageEventValue);
                            break;
                        case ImageDCStartOpcode:
                            ImageDCStart?.Invoke(in imageEventValue);
                            break;
                        case ImageDCStopOpcode:
                            ImageDCStop?.Invoke(in imageEventValue);
                            break;
                    }
                }
            }
            return;
        }

        if (TryGetUsbEventProvider(in eventRecordPtr->EventHeader.ProviderId, out UsbEventProvider usbProvider))
        {
            if (Usb is not null)
            {
                DispatchUsbEvent(timestamp, rawTimestamp, usbProvider, eventRecordPtr);
            }

            return;
        }

        if (eventRecordPtr->EventHeader.ProviderId == TraceSessionBuilder.DxgKrnlProviderGuid)
        {
            if (DxgKrnl is not null)
            {
                DispatchDxgKrnlEvent(timestamp, rawTimestamp, eventRecordPtr);
            }

            return;
        }

        if (eventRecordPtr->EventHeader.ProviderId == s_diskIoProviderId &&
            eventRecordPtr->EventHeader.EventDescriptor.Opcode == 16)
        {
            if (DiskIoRedirected is not null)
            {
                DiskIoRedirectedEventInfo redirected = new()
                {
                    Timestamp = timestamp,
                    Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
                    HeaderProcessId = eventRecordPtr->EventHeader.ProcessId,
                    HeaderThreadId = eventRecordPtr->EventHeader.ThreadId,
                    Payload = eventRecordPtr->UserData == 0 ? default :
                        new ReadOnlySpan<byte>((void*)eventRecordPtr->UserData, eventRecordPtr->UserDataLength),
                };
                DiskIoRedirected(in redirected);
            }
            return;
        }

        CachedSchema? cache = GetOrAddCachedSchema(eventRecordPtr);
        if (cache is null)
        {
            return;
        }

        if (eventRecordPtr->EventHeader.ProviderId == s_fileIoProviderId && _fileIoCorrelation is not null)
        {
            Dictionary<string, string>? fields = ReadProperties(eventRecordPtr, in eventRecordPtr->EventHeader);
            if (fields is not null)
            {
                FileIOEventInfo fileEvent = ParseFileIoPayload(timestamp, eventRecordPtr, cache, fields);
                var correlated = _fileIoCorrelation.Add(in fileEvent);
                FileIOEventInfo enriched = correlated.Event;
                FileIO?.Invoke(in enriched);
                DispatchTypedFileIo(in enriched);
                if (correlated.Operation is { } operation)
                    FileIoOperation?.Invoke(in operation);
            }
        }

        if (KernelClassicEvent is not null)
        {
            byte classicOpcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode;
            bool isAlpc = eventRecordPtr->EventHeader.ProviderId == s_alpcProviderId;
            bool isSystemCall = eventRecordPtr->EventHeader.ProviderId == s_perfInfoProviderId && classicOpcode is 51 or 52;
            if (isAlpc || isSystemCall)
            {
                Dictionary<string, string>? fields = ReadProperties(eventRecordPtr, in eventRecordPtr->EventHeader);
                if (fields is not null)
                {
                    KernelClassicEventInfo kernelEvent = new()
                    {
                        ProviderId = eventRecordPtr->EventHeader.ProviderId,
                        Timestamp = timestamp,
                        EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
                        Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
                        Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
                        ProcessId = eventRecordPtr->EventHeader.ProcessId,
                        ThreadId = eventRecordPtr->EventHeader.ThreadId,
                        Fields = new Dictionary<string, string>(fields, StringComparer.OrdinalIgnoreCase),
                    };
                    KernelClassicEvent(in kernelEvent);
                }
            }
        }


        byte opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode;
        if (eventRecordPtr->EventHeader.ProviderId == s_processProviderId)
        {
            ProcessProcessEvent(opcode, timestamp, eventRecordPtr, cache);
        }
        else if (eventRecordPtr->EventHeader.ProviderId == s_threadProviderId)
        {
            

            //ProcessThreadEvent(opcode, timestamp, properties);
        }
        else if (eventRecordPtr->EventHeader.ProviderId == s_diskIoProviderId)
        {
            if (opcode is DiskReadOpcode or DiskWriteOpcode or DiskFlushOpcode)
            {
                if (DiskIoComplete is not null || _diskIoCorrelation is not null)
                {
                    DiskIoCompleteEventInfo diskEvent = ParseDiskIoCompletePayload(timestamp, opcode, eventRecordPtr, cache);
                    DiskIoComplete?.Invoke(in diskEvent);
                    if (_diskIoCorrelation is { } correlation)
                    {
                        DiskIoMatchedOperation operation = correlation.Complete(in diskEvent);
                        DiskIoOperation?.Invoke(in operation);
                        if (DiskIoOperationCompleted is not null)
                        {
                            DiskIoOperationCompleted(new DiskIoOperation
                            {
                                Timestamp = timestamp, StartedAt = operation.Initialization?.Timestamp, CompletedAt = timestamp,
                                EventId = diskEvent.EventId, Version = diskEvent.Version, Opcode = opcode,
                                ProcessId = diskEvent.HeaderProcessId, ThreadId = diskEvent.HeaderThreadId,
                                CorrelationId = diskEvent.Irp == 0 ? null : $"0x{diskEvent.Irp:X}",
                                TransferSize = diskEvent.TransferSizeValue,
                                Operation = diskEvent.Kind.ToString(), LatencyMilliseconds = operation.ObservedDuration?.TotalMilliseconds,
                                MatchStatus = operation.Initialization is null ? "Unmatched" : "Matched",
                            });
                        }
                    }
                }
            }
            else if (opcode is 12 or 13 or 15)
            {
                if (DiskIoInit is not null || _diskIoCorrelation is not null)
                {
                    DiskIoInitEventInfo init = ParseDiskIoInitPayload(timestamp, opcode, eventRecordPtr, cache);
                    DiskIoInit?.Invoke(in init);
                    _diskIoCorrelation?.Add(in init);
                }
            }
            else if (opcode is 34 or 35 or 37 or 52 or 53 && DiskIoDriver is not null)
            {
                DiskIoDriverEventInfo driver = ParseDiskIoDriverPayload(timestamp, opcode, eventRecordPtr, cache);
                DiskIoDriver(in driver);
            }
        }
        else if (eventRecordPtr->EventHeader.ProviderId == s_tcpIpProviderId ||
                 eventRecordPtr->EventHeader.ProviderId == s_udpIpProviderId)
        {
            if (TcpIpTransfer is not null &&
                opcode is NetSendOpcode or NetRecvOpcode or NetSendIPv6Opcode or NetRecvIPv6Opcode)
            {
                TcpIpTransferEventInfo netEvent = ParseTcpIpTransferPayload(timestamp, opcode, eventRecordPtr, cache);
                TcpIpTransfer(in netEvent);
            }
            else if (TcpIpControl is not null && eventRecordPtr->EventHeader.ProviderId == s_tcpIpProviderId &&
                     TryGetTcpIpControlKind(opcode, out TcpIpControlKind controlKind))
            {
                TcpIpControlEventInfo controlEvent = controlKind == TcpIpControlKind.Fail
                    ? new TcpIpControlEventInfo
                    {
                        Timestamp = timestamp,
                        Kind = controlKind,
                        Opcode = opcode,
                        FailureCode = GetRawProperty<uint>(eventRecordPtr, "FailureCode", cache),
                    }
                    : new TcpIpControlEventInfo
                    {
                        Timestamp = timestamp,
                        Kind = controlKind,
                        IsIPv6 = opcode >= 28,
                        Opcode = opcode,
                        ProcessId = GetRawProperty<uint>(eventRecordPtr, "PID", cache),
                        SourcePort = BinaryPrimitives.ReverseEndianness(GetRawProperty<ushort>(eventRecordPtr, "sport", cache)),
                        DestinationPort = BinaryPrimitives.ReverseEndianness(GetRawProperty<ushort>(eventRecordPtr, "dport", cache)),
                        IsLoopback = ReadTcpIpLoopback(eventRecordPtr, cache, opcode >= 28),
                    };
                TcpIpControl(in controlEvent);
            }
        }
        else if (eventRecordPtr->EventHeader.ProviderId == TraceSessionBuilder.WmiActivityProviderGuid)
        {
            var wmiEventId = eventRecordPtr->EventHeader.EventDescriptor.Id;
            
            switch (wmiEventId)
            {
                case 24:
                    if (WmiActivity_24 is not null)
                    {
                        var wmiActivityEvent_24 = ParseWmiActivityPayload_24(timestamp, eventRecordPtr, cache);
                        if (wmiActivityEvent_24 is { } wmiActivityEventValue)
                        {
                            WmiActivity_24(in wmiActivityEventValue);
                        }
                    }
                    break;
                case 11:
                    if (WmiActivity_11 is not null)
                    {
                        var wmiActivityEvent_11 = ParseWmiActivityPayload_11(timestamp, eventRecordPtr, cache);
                        if (wmiActivityEvent_11 is { } wmiActivityEventValue)
                        {
                            WmiActivity_11(in wmiActivityEventValue);
                        }
                    }
                    break;
                case 17:
                    if (WmiActivity_17 is not null)
                    {
                        var wmiActivityEvent_17 = ParseWmiActivityPayload_17(timestamp, eventRecordPtr, cache);
                        if (wmiActivityEvent_17 is { } wmiActivityEventValue)
                        {
                            WmiActivity_17(in wmiActivityEventValue);
                        }
                    }
                    break;
                case 12:
                    if (WmiActivity_12 is not null)
                    {
                        var wmiActivityEvent = ParseWmiActivityPayload_12(timestamp, eventRecordPtr, cache);
                        if (wmiActivityEvent is { } wmiActivityEventValue)
                        {
                            WmiActivity_12(in wmiActivityEventValue);
                        }
                    }
                    break;
                case 5857:
                    if (WmiActivity_5857 is not null)
                    {
                        var wmiActivityEvent = ParseWmiActivityPayload_5857(timestamp, eventRecordPtr, cache);
                        if (wmiActivityEvent is { } wmiActivityEventValue)
                        {
                            WmiActivity_5857(in wmiActivityEventValue);
                        }
                    }
                    break;
                case 5858:
                    if (WmiActivity_5858 is not null)
                    {
                        var wmiActivityEvent = ParseWmiActivityPayload_5858(timestamp, eventRecordPtr, cache);
                        if (wmiActivityEvent is { } wmiActivityEventValue)
                        {
                            WmiActivity_5858(in wmiActivityEventValue);
                        }
                    }
                    break;
                case 16:
                    if (WmiActivity_16 is not null)
                    {
                        var wmiActivityEvent = ParseWmiActivityPayload_16(timestamp, eventRecordPtr, cache);
                        if (wmiActivityEvent is { } wmiActivityEventValue)
                        {
                            WmiActivity_16(in wmiActivityEventValue);
                        }
                    }
                    break;
                case 13:
                    if (WmiActivity_13 is not null)
                    {
                        var wmiActivityEvent = ParseWmiActivityPayload_13(timestamp, eventRecordPtr, cache);
                        if (wmiActivityEvent is { } wmiActivityEventValue)
                        {
                            WmiActivity_13(in wmiActivityEventValue);
                        }
                    }
                    break;
                case 100:
                    if (WmiActivity_100 is not null)
                    {
                        var wmiActivityEvent = ParseWmiActivityPayload_100(timestamp, eventRecordPtr, cache);
                        if (wmiActivityEvent is { } wmiActivityEventValue)
                        {
                            WmiActivity_100(in wmiActivityEventValue);
                        }
                    }
                    break;
                case 101:
                    if (WmiActivity_101 is not null)
                    {
                        var wmiActivityEvent_101 = ParseWmiActivityPayload_101(timestamp, eventRecordPtr, cache);
                        if (wmiActivityEvent_101 is { } wmiActivityEventValue)
                        {
                            WmiActivity_101(in wmiActivityEventValue);
                        }
                    }
                    break;
                case 20:
                    if (WmiActivity_20 is not null)
                    {
                        var wmiActivityEvent_20 = ParseWmiActivityPayload_20(timestamp, eventRecordPtr, cache);
                        if (wmiActivityEvent_20 is { } wmiActivityEventValue)
                        {
                            WmiActivity_20(in wmiActivityEventValue);
                        }
                    }
                    break;
                case 22:
                    if (WmiActivity_22 is not null)
                    {
                        var wmiActivityEvent_22 = ParseWmiActivityPayload_22(timestamp, eventRecordPtr, cache);
                        if (wmiActivityEvent_22 is { } wmiActivityEventValue)
                        {
                            WmiActivity_22(in wmiActivityEventValue);
                        }
                    }
                    break;
                case 50:
                    break;
                default:
                    {
                        var strb = new StringBuilder();
                        strb.Append($"wmi {eventRecordPtr->EventHeader.EventDescriptor.Id} ");
                        foreach (var oo in cache.Properties)
                        {
                            strb.Append($"{oo.Key}:{oo.Value.InType} ");
                        }
                        strb.AppendLine();
                        System.Diagnostics.Trace.WriteLine(strb.ToString());
                    }
                    break;
            }
        }
        else if (eventRecordPtr->EventHeader.ProviderId == TraceSessionBuilder.ServicesProviderGuid)
        {
            switch (eventRecordPtr->EventHeader.EventDescriptor.Id)
            {
                case 103 or 104 when ServiceGroup is not null:
                    ServiceGroupEventInfo groupEvent = ParseServiceGroupPayload(
                        timestamp,
                        eventRecordPtr,
                        cache,
                        isStart: eventRecordPtr->EventHeader.EventDescriptor.Id == 103);
                    ServiceGroup(in groupEvent);
                    break;
                case 105 when ServiceStatusChange is not null:
                    ServiceStatusChangeEventInfo serviceEvent =
                        ParseServiceStatusChangePayload(timestamp, eventRecordPtr, cache);
                    ServiceStatusChange(in serviceEvent);
                    break;
            }
        }
        else if (eventRecordPtr->EventHeader.ProviderId == TraceSessionBuilder.ServicesSvchostProviderGuid)
        {
            ushort eventId = eventRecordPtr->EventHeader.EventDescriptor.Id;
            if (eventId is 101 or 102 && ServiceMain is not null)
            {
                ServiceMainEventInfo serviceMainEvent = ParseServiceMainPayload(
                    timestamp,
                    eventRecordPtr,
                    cache,
                    isStart: eventId == 101);
                ServiceMain(in serviceMainEvent);
            }
        }
        else if (eventRecordPtr->EventHeader.ProviderId == TraceSessionBuilder.EnergyEstimationEngineProviderGuid)
        {
            ushort evtid = eventRecordPtr->EventHeader.EventDescriptor.Id;
            switch(evtid)
            {
                case 14:
                    if (this.EnergyEstimationEngine_14 is not null)
                    {
                        var ed = ParseEnergyEstimationEnginePayload_14(timestamp, eventRecordPtr, cache);
                        if (ed is { } ed_value)
                        {
                            this.EnergyEstimationEngine_14.Invoke(in ed_value);
                        }
                    }
                    break;
                case 18:
                    if (this.EnergyEstimationEngine_18 is not null)
                    {
                        var ed = ParseEnergyEstimationEnginePayload_18(timestamp, eventRecordPtr, cache);
                        if (ed is { } ed_value)
                        {
                            this.EnergyEstimationEngine_18.Invoke(in ed_value);
                        }
                    }
                    break;
                case 33:
                    if (this.EnergyEstimationEngine_33 is not null)
                    {
                        var ed = ParseEnergyEstimationEnginePayload_33(timestamp, eventRecordPtr, cache);
                        if (ed is { } ed_value)
                        {
                            this.EnergyEstimationEngine_33.Invoke(in ed_value);
                        }
                    }
                    break;
                case 35:
                    if (this.EnergyEstimationEngine_35 is not null)
                    {
                        var ed = ParseEnergyEstimationEnginePayload_35(timestamp, eventRecordPtr, cache);
                        if (ed is { } ed_value)
                        {
                            this.EnergyEstimationEngine_35.Invoke(in ed_value);
                        }
                    }
                    break;
                case 37:
                    if (this.EnergyEstimationEngine_37 is not null)
                    {
                        var ed = ParseEnergyEstimationEnginePayload_37(timestamp, eventRecordPtr, cache);
                        if (ed is { } ed_value)
                        {
                            this.EnergyEstimationEngine_37.Invoke(in ed_value);
                        }
                    }
                    break;
                default:
                    break;
            }
        }
        else if (eventRecordPtr->EventHeader.ProviderId == TraceSessionBuilder.KernelAcpiProviderGuid)
        {
            switch ((KernelAcpiEventId)eventRecordPtr->EventHeader.EventDescriptor.Id)
            {
                case KernelAcpiEventId.TemperatureNotification:
                    if(KernelAcpiTemperatureNotification is not null)
                    {
                        var temperatureNotification = ProcessKernelAcpiTemperatureNotificationEvent(timestamp, eventRecordPtr, cache);
                        if (temperatureNotification is { } temperatureNotificationValue)
                            KernelAcpiTemperatureNotification(in temperatureNotificationValue);
                    }
                    break;
                case KernelAcpiEventId.AmlMethodTrace:
                    if(KernelAcpiAmlMethodTrace is not null)
                    {
                        var amlMethodTrace = ProcessKernelAcpiAmlMethodTraceEvent(timestamp, eventRecordPtr, cache);
                        if (amlMethodTrace is { } amlMethodTraceValue)
                            KernelAcpiAmlMethodTrace(in amlMethodTraceValue);
                    }
                    break;
                case KernelAcpiEventId.TemperatureChange:
                    if(KernelAcpiTemperatureChange is not null)
                    {
                        var temperatureChange = ProcessKernelAcpiTemperatureChangeEvent(timestamp, eventRecordPtr, cache);
                        if (temperatureChange is { } temperatureChangeValue)
                            KernelAcpiTemperatureChange(in temperatureChangeValue);
                    }
                    break;
                case KernelAcpiEventId.FrequentAmlMethod:
                    if(KernelAcpiFrequentAmlMethod is not null)
                    {
                        var frequentAmlMethod = ProcessKernelAcpiFrequentAmlMethodEvent(timestamp, eventRecordPtr, cache);
                        if (frequentAmlMethod is { } frequentAmlMethodValue)
                            KernelAcpiFrequentAmlMethod(in frequentAmlMethodValue);
                    }
                    break;
                default:
                    var strb = new StringBuilder();
                    strb.Append($"acpi {eventRecordPtr->EventHeader.EventDescriptor.Id} ");
                    foreach (var oo in cache.Properties)
                    {
                        strb.Append($"{oo.Key}:{oo.Value.InType} ");
                    }
                    strb.AppendLine();
                    System.Diagnostics.Trace.WriteLine(strb.ToString());
                    break;
            }
        }
        else if (eventRecordPtr->EventHeader.ProviderId == TraceSessionBuilder.KernelPowerProviderGuid)
        {
            var evtid = eventRecordPtr->EventHeader.EventDescriptor.Id;
            switch(evtid)
            {
                case 63:
                    if (KernelPower_63 is not null)
                    {
                        var kernelPower63 = ProcessKernelPowerEvent_63(timestamp, eventRecordPtr, cache);
                        if (kernelPower63 is { } kernelPower63Value)
                        {
                            KernelPower_63(in kernelPower63Value);
                        }
                    }
                    break;
                default:
                    //var strb = new StringBuilder();
                    //strb.Append($"kernel power {eventRecordPtr->EventHeader.EventDescriptor.Id} {eventRecordPtr->EventHeader.EventDescriptor.Opcode}");
                    //foreach (var oo in cache.Properties)
                    //{
                    //    strb.Append($"{oo.Key}:{oo.Value.InType} ");
                    //}
                    //strb.AppendLine();
                    //System.Diagnostics.Trace.WriteLine(strb.ToString());
                    break;
            }


        }
        else if (eventRecordPtr->EventHeader.ProviderId == TraceSessionBuilder.PowerMeterPollingProviderGuid)
        {
            var evtid = eventRecordPtr->EventHeader.EventDescriptor.Id;
            switch(evtid)
            {
                case 2:
                    if (PowerMeterPollingEventInfo_2 is not null)
                    {
                        var powermeter_2 = ProcessPowerMeterPollingEvent_2(timestamp, eventRecordPtr, cache);
                        if (powermeter_2 is { } powermeter_2Value)
                        {
                            PowerMeterPollingEventInfo_2(in powermeter_2Value);
                        }
                    }
                    break;
                case 3:
                    if (PowerMeterPollingEventInfo_3 is not null)
                    {
                        var powermeter_3 = ProcessPowerMeterPollingEvent_3(timestamp, eventRecordPtr, cache);
                        if (powermeter_3 is { } powermeter_3Value)
                        {
                            PowerMeterPollingEventInfo_3(in powermeter_3Value);
                        }
                    }
                    break;
                case 4:
                    if (PowerMeterPollingEventInfo_4 is not null)
                    {
                        var powerneter_4 = ProcessPowerMeterPollingEvent_4(timestamp, eventRecordPtr, cache);
                        if (powerneter_4 is { } powerneter_4Value)
                        {
                            PowerMeterPollingEventInfo_4(in powerneter_4Value);
                        }
                    }
                    break;
                default:
                    var strb = new StringBuilder();
                    strb.Append($"pmt {eventRecordPtr->EventHeader.EventDescriptor.Id} ");
                    foreach (var oo in cache.Properties)
                    {
                        strb.Append($"{oo.Key}:{oo.Value.InType} ");
                    }
                    strb.AppendLine();
                    System.Diagnostics.Trace.WriteLine(strb.ToString());
                    break;
            }
        }
    }

    Dictionary<string, string> m_Properties = new(StringComparer.OrdinalIgnoreCase);
    private unsafe Dictionary<string, string>? ReadProperties(EVENT_RECORD* eventRecordPtr, in EVENT_HEADER header)
    {
        nint infoPtr = GetOrAddSchema((nint)eventRecordPtr, in eventRecordPtr->EventHeader);
        if (infoPtr == 0)
        {
            return null;
        }

        m_Properties.Clear();
        ref readonly TRACE_EVENT_INFO info = ref Unsafe.AsRef<TRACE_EVENT_INFO>((void*)infoPtr);
        uint pointerSize = (header.Flags & EtwNativeConstants.EVENT_HEADER_FLAG_32_BIT_HEADER) != 0 ? 4u : 8u;
        int propertyInfoBase = Marshal.SizeOf<TRACE_EVENT_INFO>();
        int propertyInfoSize = Marshal.SizeOf<EVENT_PROPERTY_INFO>();

        for (int i = 0; i < info.TopLevelPropertyCount; i++)
        {
            nint propertyInfoPtr = infoPtr + propertyInfoBase + (i * propertyInfoSize);
            ref readonly EVENT_PROPERTY_INFO property = ref Unsafe.AsRef<EVENT_PROPERTY_INFO>((void*)propertyInfoPtr);
            string propertyName = Marshal.PtrToStringUni(infoPtr + property.NameOffset) ?? string.Empty;

            fixed (char* propertyNamePtr = propertyName)
            {
                PROPERTY_DATA_DESCRIPTOR descriptor = new()
                {
                    PropertyName = (ulong)propertyNamePtr,
                    ArrayIndex = uint.MaxValue,
                };

                uint status = NativeMethods.TdhGetPropertySize(eventRecordPtr, 0, 0, 1, &descriptor, out uint propertySize);
                if (status != EtwNativeConstants.ERROR_SUCCESS || propertySize > ushort.MaxValue)
                {
                    continue;
                }

                nint propertyDataPtr = Marshal.AllocHGlobal((int)propertySize);
                try
                {
                    status = NativeMethods.TdhGetProperty(eventRecordPtr, 0, 0, 1, &descriptor, propertySize, (byte*)propertyDataPtr);
                    if (status != EtwNativeConstants.ERROR_SUCCESS)
                    {
                        continue;
                    }

                    if (property.InType == (ushort)TdhInType.UnicodeString)
                    {
                        int characterCount = checked((int)propertySize / sizeof(char));
                        char* characters = (char*)propertyDataPtr;
                        if (characterCount > 0 && characters[characterCount - 1] == '\0')
                        {
                            characterCount--;
                        }

                        m_Properties[propertyName] = new string(characters, 0, characterCount);
                        continue;
                    }

                    if (property.InType == (ushort)TdhInType.AnsiString)
                    {
                        int byteCount = checked((int)propertySize);
                        byte* bytes = (byte*)propertyDataPtr;
                        if (byteCount > 0 && bytes[byteCount - 1] == 0)
                        {
                            byteCount--;
                        }

                        m_Properties[propertyName] = Encoding.Default.GetString(new ReadOnlySpan<byte>(bytes, byteCount));
                        continue;
                    }

                    uint formatBufferSize = 0;
                    ushort formattedPropertySize = (ushort)propertySize;
                    status = NativeMethods.TdhFormatProperty(
                        infoPtr, 0, pointerSize, property.InType, property.OutType,
                        formattedPropertySize, formattedPropertySize, propertyDataPtr, ref formatBufferSize, 0, out _);
                    if (status != EtwNativeConstants.ERROR_INSUFFICIENT_BUFFER || formatBufferSize == 0)
                    {
                        continue;
                    }

                    nint formatBufferPtr = Marshal.AllocHGlobal((int)formatBufferSize);
                    try
                    {
                        status = NativeMethods.TdhFormatProperty(
                            infoPtr, 0, pointerSize, property.InType, property.OutType,
                            formattedPropertySize, formattedPropertySize, propertyDataPtr, ref formatBufferSize, formatBufferPtr, out _);
                        if (status == EtwNativeConstants.ERROR_SUCCESS)
                        {
                            m_Properties[propertyName] = Marshal.PtrToStringUni(formatBufferPtr) ?? string.Empty;
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(formatBufferPtr);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(propertyDataPtr);
                }
            }
        }

        return m_Properties;
    }

    private unsafe WmiActivityEventInfo_17? ParseWmiActivityPayload_17(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_17
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            CorrelationId = GetRawPropertyString(eventRecordPtr, "CorrelationId", schema),
            ProcessId = GetRawProperty<uint>(eventRecordPtr, "ProcessId", schema),
            Protocol = GetRawPropertyString(eventRecordPtr, "Protocol", schema),
            Operation = GetRawPropertyString(eventRecordPtr, "Operation", schema),
            User = GetRawPropertyString(eventRecordPtr, "User", schema),
            Namespace = GetRawPropertyString(eventRecordPtr, "Namespace", schema),
        };
    }

    private unsafe WmiActivityEventInfo_20? ParseWmiActivityPayload_20(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_20
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            OperationID = GetRawProperty<uint>(eventRecordPtr, "OperationID", schema),
            Operation = GetRawPropertyString(eventRecordPtr, "Operation", schema),
            Flags = GetRawProperty<uint>(eventRecordPtr, "Flags", schema),
            ClientProcessId = GetRawProperty<uint>(eventRecordPtr, "ClientProcessId", schema),
            ClientMachineFQDN = GetRawPropertyString(eventRecordPtr, "ClientMachineFQDN", schema),
            ClientProcessCreationTime = GetRawProperty<ulong>(eventRecordPtr, "ClientProcessCreationTime", schema),
            IsLocal = GetRawProperty<bool>(eventRecordPtr, "IsLocal", schema),
        };
    }

    private unsafe WmiActivityEventInfo_22? ParseWmiActivityPayload_22(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_22
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            CorrelationId = GetRawPropertyString(eventRecordPtr, "CorrelationId", schema),
            GroupOperationId = GetRawProperty<uint>(eventRecordPtr, "GroupOperationId", schema),
            OperationId = GetRawProperty<uint>(eventRecordPtr, "OperationId", schema),
            ClassName = GetRawPropertyString(eventRecordPtr, "ClassName", schema),
            MethodName = GetRawPropertyString(eventRecordPtr, "MethodName", schema),
            ImplementationClass = GetRawPropertyString(eventRecordPtr, "ImplementationClass", schema),
            ClientMachine = GetRawPropertyString(eventRecordPtr, "ClientMachine", schema),
            ClientMachineFQDN = GetRawPropertyString(eventRecordPtr, "ClientMachineFQDN", schema),
            User = GetRawPropertyString(eventRecordPtr, "User", schema),
            ClientProcessId = GetRawProperty<uint>(eventRecordPtr, "ClientProcessId", schema),
            ClientProcessCreationTime = GetRawProperty<ulong>(eventRecordPtr, "ClientProcessCreationTime", schema),
            NamespaceName = GetRawPropertyString(eventRecordPtr, "NamespaceName", schema),
            IsLocal = GetRawProperty<bool>(eventRecordPtr, "IsLocal", schema),
        };
    }

    private unsafe WmiActivityEventInfo_24? ParseWmiActivityPayload_24(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_24
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            ClientProcessId = GetRawProperty<uint>(eventRecordPtr, "ClientProcessId", schema),
            IntervalMs = GetRawProperty<uint>(eventRecordPtr, "IntervalMs", schema),
            Query = GetRawPropertyString(eventRecordPtr, "Query", schema),
            NamespaceName = GetRawPropertyString(eventRecordPtr, "NamespaceName", schema),
            GroupOperationId = GetRawProperty<uint>(eventRecordPtr, "GroupOperationId", schema),
        };
    }

    private unsafe WmiActivityEventInfo_5857? ParseWmiActivityPayload_5857(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_5857
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            ProviderName = GetRawPropertyString(eventRecordPtr, "ProviderName", schema),
            Code = GetRawProperty<uint>(eventRecordPtr, "Code", schema),
            HostProcess = GetRawPropertyString(eventRecordPtr, "HostProcess", schema),
            ProviderPath = GetRawPropertyString(eventRecordPtr, "ProviderPath", schema),
            ProcessID = GetRawProperty<uint>(eventRecordPtr, "ProcessID", schema),
        };
    }

    private unsafe WmiActivityEventInfo_16? ParseWmiActivityPayload_16(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;
        return new WmiActivityEventInfo_16
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            OperationId = GetRawProperty<uint>(eventRecordPtr, "OperationId", schema),
            Operation = GetRawPropertyString(eventRecordPtr, "Operation", schema),
            ErrorId = GetRawProperty<uint>(eventRecordPtr, "ErrorId", schema),
            Message = GetRawPropertyString(eventRecordPtr, "Message", schema),
        };
    }

    private unsafe WmiActivityEventInfo_100? ParseWmiActivityPayload_100(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_100
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            ComponentName = GetRawPropertyString(eventRecordPtr, "ComponentName", schema),
            MessageDetail = GetRawPropertyString(eventRecordPtr, "MessageDetail", schema),
            FileName = GetRawPropertyString(eventRecordPtr, "FileName", schema),
        };
    }

    private unsafe WmiActivityEventInfo_101? ParseWmiActivityPayload_101(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_101
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            ComponentName = GetRawPropertyString(eventRecordPtr, "ComponentName", schema),
            ErrorId = GetRawProperty<uint>(eventRecordPtr, "ErrorId", schema),
            ErrorDetail = GetRawPropertyString(eventRecordPtr, "ErrorDetail", schema),
            FileName = GetRawPropertyString(eventRecordPtr, "FileName", schema),
        };
    }

    private unsafe WmiActivityEventInfo_13? ParseWmiActivityPayload_13(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_13
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            OperationId = GetRawProperty<uint>(eventRecordPtr, "OperationId", schema),
            ResultCode = GetRawProperty<uint>(eventRecordPtr, "ResultCode", schema),
        };
    }

    private unsafe WmiActivityEventInfo_11? ParseWmiActivityPayload_11(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_11
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            CorrelationId = GetRawPropertyString(eventRecordPtr, "CorrelationId", schema),
            GroupOperationId = GetRawProperty<uint>(eventRecordPtr, "GroupOperationId", schema),
            OperationId = GetRawProperty<uint>(eventRecordPtr, "OperationId", schema),
            Operation = GetRawPropertyString(eventRecordPtr, "Operation", schema),
            ClientMachine = GetRawPropertyString(eventRecordPtr, "ClientMachine", schema),
            ClientMachineFQDN = GetRawPropertyString(eventRecordPtr, "ClientMachineFQDN", schema),
            User = GetRawPropertyString(eventRecordPtr, "User", schema),
            ClientProcessId = GetRawProperty<uint>(eventRecordPtr, "ClientProcessId", schema),
            ClientProcessCreationTime = GetRawProperty<UInt64>(eventRecordPtr, "ClientProcessCreationTime", schema),
            NamespaceName = GetRawPropertyString(eventRecordPtr, "NamespaceName", schema),
            IsLocal = GetRawProperty<bool>(eventRecordPtr, "IsLocal", schema),
        };
    }

    private unsafe WmiActivityEventInfo_12? ParseWmiActivityPayload_12(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;
        return new WmiActivityEventInfo_12
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            GroupOperationId = GetRawProperty<uint>(eventRecordPtr, "GroupOperationId", schema),
            Operation = GetRawPropertyString(eventRecordPtr, "Operation", schema),
            HostId = GetRawProperty<uint>(eventRecordPtr, "HostId", schema),
            ProviderName = GetRawPropertyString(eventRecordPtr, "ProviderName", schema),
            ProviderGuid = GetRawPropertyString(eventRecordPtr, "ProviderGuid", schema),
            Path = GetRawPropertyString(eventRecordPtr, "Path", schema),
        };
    }

    private unsafe WmiActivityEventInfo_5858? ParseWmiActivityPayload_5858(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_5858
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            Id = GetRawPropertyString(eventRecordPtr, "Id", schema),
            ClientMachine = GetRawPropertyString(eventRecordPtr, "ClientMachine", schema),
            User = GetRawPropertyString(eventRecordPtr, "User", schema),
            ClientProcessId = GetRawProperty<uint>(eventRecordPtr, "ClientProcessId", schema),
            Component = GetRawPropertyString(eventRecordPtr, "Component", schema),
            Operation = GetRawPropertyString(eventRecordPtr, "Operation", schema),
            ResultCode = GetRawProperty<int>(eventRecordPtr, "ResultCode", schema),
            PossibleCause = GetRawPropertyString(eventRecordPtr, "PossibleCause", schema),
        };
    }

    private static unsafe T GetRawProperty<T>(EVENT_RECORD* eventRecordPtr, string propertyName, CachedSchema cache, T defaultvalue = default) where T : unmanaged
        => TryGetRawProperty(eventRecordPtr, propertyName, cache, out T value) ? value : defaultvalue;

    private static unsafe bool TryGetRawProperty<T>(EVENT_RECORD* eventRecordPtr, string propertyName, CachedSchema cache, out T value) where T : unmanaged
    {
        value = default;
        if (!cache.Properties.TryGetValue(propertyName, out CachedProperty property))
        {
            return false;
        }

        TdhInType expectedInType = GetExpectedInType<T>();
        if (expectedInType != TdhInType.Null && !IsCompatibleInType(property.InType, expectedInType))
        {
            return false;
        }

        fixed (char* propertyNamePtr = propertyName)
        {
            PROPERTY_DATA_DESCRIPTOR descriptor = new()
            {
                PropertyName = (ulong)propertyNamePtr,
                ArrayIndex = uint.MaxValue,
            };

            uint status = NativeMethods.TdhGetPropertySize(eventRecordPtr, 0, 0, 1, &descriptor, out uint propertySize);
            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                return false;
            }

            if (typeof(T) == typeof(bool))
            {
                if (propertySize != sizeof(uint))
                {
                    return false;
                }

                uint rawBoolean = 0;
                status = NativeMethods.TdhGetProperty(eventRecordPtr, 0, 0, 1, &descriptor, propertySize, (byte*)&rawBoolean);
                if (status != EtwNativeConstants.ERROR_SUCCESS)
                {
                    return false;
                }

                bool booleanValue = rawBoolean != 0;
                value = Unsafe.As<bool, T>(ref booleanValue);
                return true;
            }

            if (propertySize != sizeof(T))
            {
                return false;
            }

            T rawValue = default;
            status = NativeMethods.TdhGetProperty(eventRecordPtr, 0, 0, 1, &descriptor, propertySize, (byte*)&rawValue);
            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                return false;
            }

            value = rawValue;
            return true;
        }
    }

    /// <summary>
    /// 依序嘗試多個候選欄位名稱,回傳第一個「目前事件 schema 中實際存在」的欄位值。
    /// 用途:同一個資料槽位在不同 Event 版本間改過名稱時(例如 Event 37 的 SoC/GPU 能耗欄位,
    /// Version 0/1 稱為 SocEnergy,Version 2 改名為 GpuEnergy,已用本機 TDH manifest 驗證),
    /// 避免因為寫死單一名稱查詢,導致舊版本事件的數值被靜默讀成預設值。
    /// </summary>
    private static unsafe T GetRawPropertyAny<T>(EVENT_RECORD* eventRecordPtr, CachedSchema cache, T defaultvalue, params string[] propertyNames) where T : unmanaged
    {
        foreach (string propertyName in propertyNames)
        {
            if (cache.Properties.ContainsKey(propertyName))
            {
                return GetRawProperty(eventRecordPtr, propertyName, cache, defaultvalue);
            }
        }

        return defaultvalue;
    }

    private static unsafe ulong GetRawPointerProperty(EVENT_RECORD* eventRecordPtr, string propertyName, CachedSchema cache, ulong defaultvalue = default)
        => TryGetRawPointerProperty(eventRecordPtr, propertyName, cache, out ulong value) ? value : defaultvalue;

    private static unsafe bool TryGetRawPointerProperty(EVENT_RECORD* eventRecordPtr, string propertyName, CachedSchema cache, out ulong value, uint arrayIndex = uint.MaxValue)
    {
        value = default;
        if (!cache.Properties.ContainsKey(propertyName))
        {
            return false;
        }

        fixed (char* propertyNamePtr = propertyName)
        {
            PROPERTY_DATA_DESCRIPTOR descriptor = new()
            {
                PropertyName = (ulong)propertyNamePtr,
                ArrayIndex = arrayIndex,
            };

            uint status = NativeMethods.TdhGetPropertySize(eventRecordPtr, 0, 0, 1, &descriptor, out uint propertySize);
            if (status != EtwNativeConstants.ERROR_SUCCESS || propertySize is not sizeof(uint) and not sizeof(ulong))
            {
                return false;
            }

            ulong rawValue = 0;
            status = NativeMethods.TdhGetProperty(eventRecordPtr, 0, 0, 1, &descriptor, propertySize, (byte*)&rawValue);
            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                return false;
            }

            value = rawValue;
            return true;
        }
    }

    /// <summary>
    /// 同 <see cref="GetRawPointerProperty"/>,但用於陣列型欄位的單一元素(例如 MemInfo 事件的
    /// StandbyPageCounts/RepurposedPageCounts,長度依 PriorityLevels 而定)。透過 TDH 的
    /// PROPERTY_DATA_DESCRIPTOR.ArrayIndex 指定索引,由 TDH 自行處理陣列元素定址,不需自行計算 byte offset。
    /// </summary>
    private static unsafe ulong GetRawPointerPropertyElement(EVENT_RECORD* eventRecordPtr, string propertyName, uint arrayIndex, CachedSchema cache, ulong defaultvalue = default)
        => TryGetRawPointerProperty(eventRecordPtr, propertyName, cache, out ulong value, arrayIndex) ? value : defaultvalue;

    /// <summary>
    /// 解析 Microsoft-Windows-Kernel-Memory Event Id=1 Version=1(MemInfo)負載,詳見
    /// <see cref="MemoryUtilizationEventInfo"/> 上的欄位對應與驗證方式說明。
    /// </summary>
    private static unsafe MemoryUtilizationEventInfo ParseMemoryUtilizationPayload(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        byte priorityLevels = GetRawProperty<byte>(eventRecordPtr, "PriorityLevels", schema);
        uint levelCount = priorityLevels > 0 ? priorityLevels : 8u;

        long[] standby = new long[levelCount];
        long[] repurposed = new long[levelCount];
        for (uint i = 0; i < levelCount; i++)
        {
            standby[i] = unchecked((long)GetRawPointerPropertyElement(eventRecordPtr, "StandbyPageCounts", i, schema));
            repurposed[i] = unchecked((long)GetRawPointerPropertyElement(eventRecordPtr, "RepurposedPageCounts", i, schema));
        }

        return new MemoryUtilizationEventInfo
        {
            Timestamp = timestamp,
            PriorityLevels = priorityLevels,
            ZeroPageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "ZeroPageCount", schema)),
            FreePageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "FreePageCount", schema)),
            ModifiedPageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "ModifiedPageCount", schema)),
            ModifiedNoWritePageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "ModifiedNoWritePageCount", schema)),
            BadPageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "BadPageCount", schema)),
            StandbyPriorityPageCounts = standby,
            RepurposedPriorityPageCounts = repurposed,
            ModifiedPageFilePageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "ModifiedPageCountPageFile", schema)),
            PagedPoolPageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "PagedPoolPageCount", schema)),
            NonPagedPoolPageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "NonPagedPoolPageCount", schema)),
            MdlPageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "MdlPageCount", schema)),
            CommitPageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "CommitPageCount", schema)),
        };
    }

    private static TdhInType GetExpectedInType<T>() where T : unmanaged
    {
        if (typeof(T) == typeof(int)) return TdhInType.Int32;
        if (typeof(T) == typeof(uint)) return TdhInType.UInt32;
        if (typeof(T) == typeof(long)) return TdhInType.Int64;
        if (typeof(T) == typeof(ulong)) return TdhInType.UInt64;
        if (typeof(T) == typeof(short)) return TdhInType.Int16;
        if (typeof(T) == typeof(ushort)) return TdhInType.UInt16;
        if (typeof(T) == typeof(sbyte)) return TdhInType.Int8;
        if (typeof(T) == typeof(byte)) return TdhInType.UInt8;
        if (typeof(T) == typeof(float)) return TdhInType.Float;
        if (typeof(T) == typeof(bool)) return TdhInType.Boolean;
        return TdhInType.Null;
    }

    private static bool IsCompatibleInType(TdhInType actual, TdhInType expected)
    {
        return actual switch
        {
            _ when actual == expected => true,
            TdhInType.HexInt32 => expected is TdhInType.Int32 or TdhInType.UInt32,
            TdhInType.HexInt64 => expected is TdhInType.Int64 or TdhInType.UInt64,
            _ => false,
        };
    }

    /// <summary>以欄位實際的 TDH 整數型別讀取並轉成 ulong;非整數欄位回傳 defaultvalue。</summary>
    private static unsafe ulong GetRawPropertyUInt64(EVENT_RECORD* eventRecordPtr, string propertyName, CachedSchema cache, ulong defaultvalue = 0)
    {
        if (!cache.Properties.TryGetValue(propertyName, out CachedProperty property))
        {
            return defaultvalue;
        }

        return property.InType switch
        {
            TdhInType.UInt8 => GetRawProperty<byte>(eventRecordPtr, propertyName, cache),
            TdhInType.Int8 => (ulong)GetRawProperty<sbyte>(eventRecordPtr, propertyName, cache),
            TdhInType.UInt16 => GetRawProperty<ushort>(eventRecordPtr, propertyName, cache),
            TdhInType.Int16 => (ulong)GetRawProperty<short>(eventRecordPtr, propertyName, cache),
            TdhInType.UInt32 or TdhInType.HexInt32 => GetRawProperty<uint>(eventRecordPtr, propertyName, cache),
            TdhInType.Int32 => (ulong)GetRawProperty<int>(eventRecordPtr, propertyName, cache),
            TdhInType.UInt64 or TdhInType.HexInt64 => GetRawProperty<ulong>(eventRecordPtr, propertyName, cache),
            TdhInType.Int64 => (ulong)GetRawProperty<long>(eventRecordPtr, propertyName, cache),
            TdhInType.Boolean => GetRawProperty<bool>(eventRecordPtr, propertyName, cache) ? 1UL : 0UL,
            TdhInType.Pointer => GetRawPointerProperty(eventRecordPtr, propertyName, cache),
            _ => defaultvalue,
        };
    }

    private struct RawFileTime
    {
#pragma warning disable CS0649 // Filled by TdhGetProperty through a pointer.
        public long Value;
#pragma warning restore CS0649
    }

    /// <summary>讀出 schema 中所有字串、整數、GUID 與 FILETIME 欄位(陣列/結構/二進位欄位略過)。</summary>
    private static unsafe Dictionary<string, string> ReadScalarProperties(EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        foreach ((string name, CachedProperty property) in cache.Properties)
        {
            switch (property.InType)
            {
                case TdhInType.UnicodeString or TdhInType.AnsiString:
                    result[name] = GetRawPropertyString(eventRecordPtr, name, cache);
                    break;
                case TdhInType.UInt8 or TdhInType.UInt16 or
                     TdhInType.UInt32 or TdhInType.HexInt32 or
                     TdhInType.UInt64 or TdhInType.HexInt64 or
                     TdhInType.Boolean or TdhInType.Pointer:
                    result[name] = GetRawPropertyUInt64(eventRecordPtr, name, cache)
                        .ToString(System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case TdhInType.Int8 or TdhInType.Int16 or TdhInType.Int32 or TdhInType.Int64:
                    long signedValue = property.InType switch
                    {
                        TdhInType.Int8 => GetRawProperty<sbyte>(eventRecordPtr, name, cache),
                        TdhInType.Int16 => GetRawProperty<short>(eventRecordPtr, name, cache),
                        TdhInType.Int32 => GetRawProperty<int>(eventRecordPtr, name, cache),
                        _ => GetRawProperty<long>(eventRecordPtr, name, cache),
                    };
                    result[name] = signedValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case TdhInType.Guid:
                    result[name] = GetRawProperty<Guid>(eventRecordPtr, name, cache).ToString("D");
                    break;
                case TdhInType.FileTime:
                    long fileTime = GetRawProperty<RawFileTime>(eventRecordPtr, name, cache).Value;
                    result[name] = fileTime > 0 && fileTime < DateTime.MaxValue.ToFileTimeUtc()
                        ? DateTime.FromFileTimeUtc(fileTime).ToString("O", System.Globalization.CultureInfo.InvariantCulture)
                        : fileTime.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case TdhInType.UnicodeChar or TdhInType.AnsiChar:
                    result[name] = GetRawPropertyCharArray(eventRecordPtr, name, property.InType);
                    break;
            }
        }

        return result;
    }

    /// <summary>讀取固定長度字元陣列,截到第一個 NUL。</summary>
    private static unsafe string GetRawPropertyCharArray(EVENT_RECORD* eventRecordPtr, string propertyName, TdhInType inType)
    {
        fixed (char* propertyNamePtr = propertyName)
        {
            PROPERTY_DATA_DESCRIPTOR descriptor = new()
            {
                PropertyName = (ulong)propertyNamePtr,
                ArrayIndex = uint.MaxValue,
            };
            if (NativeMethods.TdhGetPropertySize(eventRecordPtr, 0, 0, 1, &descriptor, out uint size) != EtwNativeConstants.ERROR_SUCCESS || size == 0 || size > 65536)
            {
                return string.Empty;
            }

            byte* raw = stackalloc byte[(int)size];
            if (NativeMethods.TdhGetProperty(eventRecordPtr, 0, 0, 1, &descriptor, size, raw) != EtwNativeConstants.ERROR_SUCCESS)
            {
                return string.Empty;
            }

            if (inType == TdhInType.UnicodeChar)
            {
                ReadOnlySpan<char> chars = new(raw, (int)size / sizeof(char));
                int end = chars.IndexOf('\0');
                return new string(end >= 0 ? chars[..end] : chars);
            }

            ReadOnlySpan<byte> bytes = new(raw, (int)size);
            int nul = bytes.IndexOf((byte)0);
            return Encoding.Default.GetString(nul >= 0 ? bytes[..nul] : bytes);
        }
    }

    private static unsafe string GetRawPropertyString(EVENT_RECORD* eventRecordPtr, string propertyName, CachedSchema cache, string defaultvalue = "")
    {
        if (!cache.Properties.TryGetValue(propertyName, out CachedProperty property))
        {
            return defaultvalue;
        }
        if(property.InType != TdhInType.AnsiString && property.InType != TdhInType.UnicodeString)
        {
            return defaultvalue;
        }
        fixed (char* propertyNamePtr = propertyName)
        {
            PROPERTY_DATA_DESCRIPTOR descriptor = new()
            {
                PropertyName = (ulong)propertyNamePtr,
                ArrayIndex = uint.MaxValue,
            };

            uint status = NativeMethods.TdhGetPropertySize(eventRecordPtr, 0, 0, 1, &descriptor, out uint propertySize);

            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                return defaultvalue;
            }

            byte* rawValue = stackalloc byte[checked((int)propertySize)];
            status = NativeMethods.TdhGetProperty(eventRecordPtr, 0, 0, 1, &descriptor, propertySize, rawValue);
            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                return defaultvalue;
            }

            int byteCount = checked((int)propertySize);
            switch (property.InType)
            {
                case TdhInType.UnicodeString:
                    if ((byteCount & 1) != 0)
                    {
                        return defaultvalue;
                    }

                    int charCount = byteCount / sizeof(char);
                    char* chars = (char*)rawValue;
                    if (charCount > 0 && chars[charCount - 1] == '\0')
                    {
                        charCount--;
                    }

                    return new string(chars, 0, charCount);

                case TdhInType.AnsiString:
                    if (byteCount > 0 && rawValue[byteCount - 1] == 0)
                    {
                        byteCount--;
                    }

                    return Encoding.Default.GetString(new ReadOnlySpan<byte>(rawValue, byteCount));

                default:
                    return defaultvalue;
            }
        }
    }
    private static unsafe string GetRawPropertySidString(EVENT_RECORD* eventRecordPtr, string propertyName, CachedSchema cache, uint pointerSize, string defaultvalue = "")
    {
        if (!cache.Properties.TryGetValue(propertyName, out CachedProperty property))
        {
            return defaultvalue;
        }
        if (property.InType != TdhInType.Sid && property.InType != TdhInType.WBEMSID)
        {
            return defaultvalue;
        }

        fixed (char* propertyNamePtr = propertyName)
        {
            PROPERTY_DATA_DESCRIPTOR descriptor = new()
            {
                PropertyName = (ulong)propertyNamePtr,
                ArrayIndex = uint.MaxValue,
            };

            uint status = NativeMethods.TdhGetPropertySize(eventRecordPtr, 0, 0, 1, &descriptor, out uint propertySize);
            if (status != EtwNativeConstants.ERROR_SUCCESS || propertySize == 0)
            {
                return defaultvalue;
            }

            byte* rawValue = stackalloc byte[checked((int)propertySize)];
            status = NativeMethods.TdhGetProperty(eventRecordPtr, 0, 0, 1, &descriptor, propertySize, rawValue);
            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                return defaultvalue;
            }

            byte* sidPtr = rawValue;
            uint sidByteCount = propertySize;

            if (property.InType == TdhInType.WBEMSID)
            {
                if (propertySize < sizeof(int))
                {
                    return defaultvalue;
                }

                // 前 4 bytes 是 SID 指標欄位;0 表示沒有附帶 SID。
                if (*(int*)rawValue == 0)
                {
                    return defaultvalue;
                }

                // TOKEN_USER(SID_AND_ATTRIBUTES)在 32 位元為 8 bytes,64 位元為 16 bytes。
                uint tokenSize = pointerSize == 4 ? 8u : 16u;
                if (propertySize < tokenSize + 8)
                {
                    return defaultvalue;
                }

                sidPtr = rawValue + tokenSize;
                sidByteCount = propertySize - tokenSize;
            }

            if (sidByteCount < 8)
            {
                return defaultvalue;
            }

            if (!NativeMethods.ConvertSidToStringSid((nint)sidPtr, out nint stringSidPtr))
            {
                return defaultvalue;
            }

            try
            {
                return Marshal.PtrToStringUni(stringSidPtr) ?? defaultvalue;
            }
            finally
            {
                NativeMethods.LocalFree(stringSidPtr);
            }
        }
    }

    private unsafe EnergyEstimationEngineEventInfo_37? ParseEnergyEstimationEnginePayload_37(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr == null) return null;
        uint processId = eventRecordPtr->EventHeader.ProcessId;

        var e3 = new EnergyEstimationEngineEventInfo_37
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = processId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            AppName = GetRawPropertyString(eventRecordPtr, "AppName", cache, ""),
            CpuEnergy = GetRawProperty<ulong>(eventRecordPtr, "CpuEnergy", cache),
            GpuEnergy = GetRawPropertyAny<ulong>(eventRecordPtr, cache, 0, "GpuEnergy", "SocEnergy"),
            DiskEnergy = GetRawProperty<ulong>(eventRecordPtr, "DiskEnergy", cache),
            DisplayEnergy = GetRawProperty<ulong>(eventRecordPtr, "DisplayEnergy", cache),
            NetworkEnergy = GetRawProperty<ulong>(eventRecordPtr, "NetworkEnergy", cache),
            MbbEnergy = GetRawProperty<ulong>(eventRecordPtr, "MbbEnergy", cache),
            LossEnergy = GetRawProperty<ulong>(eventRecordPtr, "LossEnergy", cache),
            NpuEnergy = GetRawProperty<ulong>(eventRecordPtr, "NpuEnergy", cache),
            EmiEnergy = GetRawProperty<ulong>(eventRecordPtr, "EmiEnergy", cache),
            OtherEnergy = GetRawProperty<ulong>(eventRecordPtr, "OtherEnergy", cache),
            TimeInMSec = GetRawProperty<uint>(eventRecordPtr, "TimeInMSec", cache),
            UserId = GetRawProperty<ushort>(eventRecordPtr, "UserId", cache),
            ForInternalUse = GetRawProperty<ulong>(eventRecordPtr, "ForInternalUse", cache),
            RecordFlags = GetRawProperty<uint>(eventRecordPtr, "RecordFlags", cache),
            RecordMeasured = GetRawProperty<uint>(eventRecordPtr, "RecordMeasured", cache),
            InteractivityState = GetRawProperty<uint>(eventRecordPtr, "InteractivityState", cache),
            Committed = GetRawProperty<uint>(eventRecordPtr, "Committed", cache),
            WorkOnBehalfCPUEnergy = GetRawProperty<ulong>(eventRecordPtr, "WorkOnBehalfCPUEnergy", cache),
            AttributedCPUEnergy = GetRawProperty<ulong>(eventRecordPtr, "AttributedCPUEnergy", cache),
        };

        return e3;
    }

    private unsafe EnergyEstimationEngineEventInfo_33? ParseEnergyEstimationEnginePayload_33(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr == null) return null;
        return new EnergyEstimationEngineEventInfo_33
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            SruWorkItemType = GetRawProperty<uint>(eventRecordPtr, "SruWorkItemType", cache),
            ProviderState = GetRawProperty<uint>(eventRecordPtr, "ProviderState", cache),
            DeviceState = GetRawProperty<uint>(eventRecordPtr, "DeviceState", cache),
        };
    }

    private unsafe EnergyEstimationEngineEventInfo_14? ParseEnergyEstimationEnginePayload_14(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr == null) return null;
        return new EnergyEstimationEngineEventInfo_14
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            CpuId = GetRawProperty<uint>(eventRecordPtr, "CpuId", cache),
            CurrentFrequency = GetRawProperty<byte>(eventRecordPtr, "CurrentFrequency", cache),
            LastBusyFrequency = GetRawProperty<byte>(eventRecordPtr, "LastBusyFrequency", cache),
            Energy = GetRawProperty<ulong>(eventRecordPtr, "Energy", cache),
        };
    }

    private unsafe EnergyEstimationEngineEventInfo_18? ParseEnergyEstimationEnginePayload_18(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr == null) return null;
        return new EnergyEstimationEngineEventInfo_18
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            Component = GetRawProperty<uint>(eventRecordPtr, "Component", cache),
            EnergyDelta = GetRawProperty<ulong>(eventRecordPtr, "EnergyDelta", cache),
        };
    }

    private unsafe EnergyEstimationEngineEventInfo_35? ParseEnergyEstimationEnginePayload_35(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr == null) return null;
        return new EnergyEstimationEngineEventInfo_35
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            LastStandbyTotal = GetRawProperty<ulong>(eventRecordPtr, "LastStandbyTotal", cache),
            CurrStandbyTotal = GetRawProperty<ulong>(eventRecordPtr, "CurrStandbyTotal", cache),
            DeltaStandbyTotal = GetRawProperty<ulong>(eventRecordPtr, "DeltaStandbyTotal", cache),
            LastDripsTotal = GetRawProperty<ulong>(eventRecordPtr, "LastDripsTotal", cache),
            CurrDripsTotal = GetRawProperty<ulong>(eventRecordPtr, "CurrDripsTotal", cache),
            DeltaDripsTotal = GetRawProperty<ulong>(eventRecordPtr, "DeltaDripsTotal", cache),
            LastActivationTotal = GetRawProperty<ulong>(eventRecordPtr, "LastActivationTotal", cache),
            CurrActivationTotal = GetRawProperty<ulong>(eventRecordPtr, "CurrActivationTotal", cache),
            DeltaActivationTotal = GetRawProperty<ulong>(eventRecordPtr, "DeltaActivationTotal", cache),
        };
    }

    private unsafe ProcessCounterEventInfo ParseProcessCounterEvent(
        DateTime timestamp,
        EVENT_RECORD* eventRecordPtr,
        CachedSchema cache)
    {
        return new ProcessCounterEventInfo
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = GetRawProperty<uint>(eventRecordPtr, "ProcessId", cache),
            PageFaultCount = GetRawProperty<uint>(eventRecordPtr, "PageFaultCount", cache),
            HandleCount = GetRawProperty<uint>(eventRecordPtr, "HandleCount", cache),
            PeakVirtualSize = GetRawPointerProperty(eventRecordPtr, "PeakVirtualSize", cache),
            PeakWorkingSetSize = GetRawPointerProperty(eventRecordPtr, "PeakWorkingSetSize", cache),
            PeakPagefileUsage = GetRawPointerProperty(eventRecordPtr, "PeakPagefileUsage", cache),
            QuotaPeakPagedPoolUsage = GetRawPointerProperty(eventRecordPtr, "QuotaPeakPagedPoolUsage", cache),
            QuotaPeakNonPagedPoolUsage = GetRawPointerProperty(eventRecordPtr, "QuotaPeakNonPagedPoolUsage", cache),
            VirtualSize = GetRawPointerProperty(eventRecordPtr, "VirtualSize", cache),
            WorkingSetSize = GetRawPointerProperty(eventRecordPtr, "WorkingSetSize", cache),
            PagefileUsage = GetRawPointerProperty(eventRecordPtr, "PagefileUsage", cache),
            QuotaPagedPoolUsage = GetRawPointerProperty(eventRecordPtr, "QuotaPagedPoolUsage", cache),
            QuotaNonPagedPoolUsage = GetRawPointerProperty(eventRecordPtr, "QuotaNonPagedPoolUsage", cache),
            PrivatePageCount = GetRawPointerProperty(eventRecordPtr, "PrivatePageCount", cache),
        };
    }

    private unsafe void ProcessProcessEvent(byte opcode, DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (opcode is 32 or 33)
        {
            ProcessCounterEventInfo counter = ParseProcessCounterEvent(timestamp, eventRecordPtr, cache);
            ProcessCounter?.Invoke(in counter);
            return;
        }

        if (opcode == 11)
        {
            var terminateInfo = new ProcessTerminateInfo
            {
                ProcessId = GetRawProperty<uint>(eventRecordPtr, "ProcessId", cache, 0),
                TimeStamp = timestamp
            };
            ProcessTerminate?.Invoke(in terminateInfo);
            return;
        }

        if (opcode is 1 or 3 or 2 or 4)
        {
            var process = new ProcessInfo
            {
                UniqueProcessKey = GetRawProperty<UIntPtr>(eventRecordPtr, "UniqueProcessKey", cache, 0),
                ProcessId = GetRawProperty<uint>(eventRecordPtr, "ProcessId", cache, 0),
                ParentId = GetRawProperty<uint>(eventRecordPtr, "ParentId", cache, 0),
                SessionId = GetRawProperty<uint>(eventRecordPtr, "SessionId", cache, 0),
                ExitStatus = GetRawProperty<int>(eventRecordPtr, "ExitStatus", cache, 0),
                DirectoryTableBase = GetRawProperty<UIntPtr>(eventRecordPtr, "DirectoryTableBase", cache, 0),
                Flags = GetRawProperty<uint>(eventRecordPtr, "Flags", cache, 0),
                UserSID = GetRawPropertySidString(eventRecordPtr, "UserSID", cache, GetPointerSize(in eventRecordPtr->EventHeader)),
                ImageFileName = GetRawPropertyString(eventRecordPtr, "ImageFileName", cache),
                CommandLine = GetRawPropertyString(eventRecordPtr, "CommandLine", cache),
                PackageFullName = GetRawPropertyString(eventRecordPtr, "PackageFullName", cache),
                ApplicationId = GetRawPropertyString(eventRecordPtr, "ApplicationId", cache),
                TimeStamp = timestamp
            };
            switch (opcode)
            {
                case 1:
                    ProcessStart?.Invoke(process);
                    break;
                case 3:
                    ProcessDCStart?.Invoke(process);
                    break;
                case 2:
                    ProcessStop?.Invoke(process);
                    break;
                case 4:
                    ProcessDCStop?.Invoke(process);
                    break;
            }
        }
    }

    private static unsafe ServiceStatusChangeEventInfo ParseServiceStatusChangePayload(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        return new ServiceStatusChangeEventInfo
        {
            Timestamp = timestamp,
            ExecutionPhase = GetRawProperty<uint>(eventRecordPtr, "ExecutionPhase", schema),
            CurrentState = GetRawProperty<uint>(eventRecordPtr, "CurrentState", schema),
            StartType = GetRawProperty<uint>(eventRecordPtr, "StartType", schema),
            ProcessId = GetRawProperty<uint>(eventRecordPtr, "PID", schema),
            ServiceName = GetRawPropertyString(eventRecordPtr, "ServiceName", schema),
            ImageName = GetRawPropertyString(eventRecordPtr, "ImageName", schema),
            ServiceManagementThreadId = eventRecordPtr->EventHeader.ThreadId,
        };
    }

    private static unsafe ServiceGroupEventInfo ParseServiceGroupPayload(
        DateTime timestamp,
        EVENT_RECORD* eventRecordPtr,
        CachedSchema schema,
        bool isStart)
    {
        return new ServiceGroupEventInfo
        {
            Timestamp = timestamp,
            IsStart = isStart,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            GroupName = GetRawPropertyString(eventRecordPtr, "GroupName", schema),
        };
    }

    private static unsafe ServiceMainEventInfo ParseServiceMainPayload(
        DateTime timestamp,
        EVENT_RECORD* eventRecordPtr,
        CachedSchema schema,
        bool isStart)
    {
        return new ServiceMainEventInfo
        {
            Timestamp = timestamp,
            IsStart = isStart,
            ServiceName = GetRawPropertyString(eventRecordPtr, "ServiceName", schema),
        };
    }

    private static unsafe ServiceSnapshotEventInfo ParseServiceSnapshotPayload(
        EVENT_RECORD* eventRecordPtr,
        CachedSchema schema)
    {
        return new ServiceSnapshotEventInfo
        {
            ProcessId = GetRawPropertyAny<uint>(eventRecordPtr, schema, 0, "ProcessId", "PID"),
            CurrentState = GetRawPropertyAny<uint>(eventRecordPtr, schema, 0, "ServiceState", "State", "CurrentState"),
            SubProcessTag = GetRawProperty<uint>(eventRecordPtr, "SubProcessTag", schema),
            ServiceName = GetRawPropertyString(eventRecordPtr, "ServiceName", schema),
            DisplayName = GetRawPropertyString(eventRecordPtr, "DisplayName", schema),
            ProcessName = GetRawPropertyString(eventRecordPtr, "ProcessName", schema),
            LoadOrderGroup = GetRawPropertyString(eventRecordPtr, "LoadOrderGroup", schema),
        };
    }

    private static unsafe SystemConfigPnPEventInfo ParseSystemConfigPnPPayload(
        DateTime timestamp,
        EVENT_RECORD* eventRecordPtr,
        CachedSchema schema)
    {
        return new SystemConfigPnPEventInfo
        {
            Timestamp = timestamp,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            DeviceId = GetRawPropertyString(eventRecordPtr, "DeviceID", schema),
            DeviceDescription = GetRawPropertyString(eventRecordPtr, "DeviceDescription", schema),
            FriendlyName = GetRawPropertyString(eventRecordPtr, "FriendlyName", schema),
            PdoName = GetRawPropertyString(eventRecordPtr, "PdoName", schema),
            ServiceName = GetRawPropertyString(eventRecordPtr, "ServiceName", schema),
        };
    }

    private static bool TryGetUsbEventProvider(in Guid providerId, out UsbEventProvider provider)
    {
        if (providerId == TraceSessionBuilder.UsbUcxProviderGuid) { provider = UsbEventProvider.UsbUcx; return true; }
        if (providerId == TraceSessionBuilder.UsbXhciProviderGuid) { provider = UsbEventProvider.UsbXhci; return true; }
        if (providerId == TraceSessionBuilder.UsbHub3ProviderGuid) { provider = UsbEventProvider.UsbHub3; return true; }
        if (providerId == TraceSessionBuilder.UsbVideoProviderGuid) { provider = UsbEventProvider.UsbVideo; return true; }
        if (providerId == TraceSessionBuilder.CameraFrameServerProviderGuid) { provider = UsbEventProvider.CameraFrameServer; return true; }
        if (providerId == TraceSessionBuilder.UsbPortProviderGuid) { provider = UsbEventProvider.UsbPort; return true; }
        if (providerId == TraceSessionBuilder.UsbHubProviderGuid) { provider = UsbEventProvider.UsbHub; return true; }
        provider = default;
        return false;
    }

    private unsafe void DispatchUsbEvent(DateTime timestamp, long rawTimestamp, UsbEventProvider provider, EVENT_RECORD* eventRecordPtr)
    {
        ref readonly EVENT_HEADER header = ref eventRecordPtr->EventHeader;
        var key = new SchemaKey(header.ProviderId, header.EventDescriptor.Id, header.EventDescriptor.Version, header.EventDescriptor.Opcode);
        if (!_usbSchemaCache.TryGetValue(key, out UsbEventSchema? schema))
        {
            nint infoPtr = GetOrAddSchema((nint)eventRecordPtr, in header);
            schema = infoPtr == 0 ? null : UsbEventSchema.Create(infoPtr);
            _usbSchemaCache[key] = schema;
        }

        int pointerSize = (int)GetPointerSize(in header);
        ReadOnlySpan<byte> payload = eventRecordPtr->UserData == 0
            ? default
            : new ReadOnlySpan<byte>((void*)eventRecordPtr->UserData, eventRecordPtr->UserDataLength);

        _usbFields.Clear();
        bool decoded = schema is not null && schema.Decode(payload, pointerSize, _usbFields);

        UsbEventInfo info = new()
        {
            Timestamp = timestamp,
            RawTimestamp = rawTimestamp,
            Provider = provider,
            ProviderId = header.ProviderId,
            ProcessId = header.ProcessId,
            ThreadId = header.ThreadId,
            EventId = header.EventDescriptor.Id,
            Version = header.EventDescriptor.Version,
            Opcode = header.EventDescriptor.Opcode,
            Level = header.EventDescriptor.Level,
            Task = header.EventDescriptor.Task,
            Keyword = header.EventDescriptor.Keyword,
            TaskName = schema?.TaskName ?? string.Empty,
            OpcodeName = schema?.OpcodeName ?? string.Empty,
            PointerSize = pointerSize,
            IsFullyDecoded = decoded,
            Fields = _usbFields,
            Payload = payload,
        };

        Usb!(in info);
    }

    private unsafe void DispatchManifestEvent(DateTime timestamp, long rawTimestamp, EVENT_RECORD* eventRecordPtr)
    {
        ref readonly EVENT_HEADER header = ref eventRecordPtr->EventHeader;
        var key = new SchemaKey(header.ProviderId, header.EventDescriptor.Id, header.EventDescriptor.Version, header.EventDescriptor.Opcode);
        if (!_usbSchemaCache.TryGetValue(key, out UsbEventSchema? schema))
        {
            nint infoPtr = GetOrAddSchema((nint)eventRecordPtr, in header);
            schema = infoPtr == 0 ? null : UsbEventSchema.Create(infoPtr);
            _usbSchemaCache[key] = schema;
        }

        int pointerSize = (int)GetPointerSize(in header);
        ReadOnlySpan<byte> payload = eventRecordPtr->UserData == 0
            ? default
            : new ReadOnlySpan<byte>((void*)eventRecordPtr->UserData, eventRecordPtr->UserDataLength);

        _usbFields.Clear();
        bool decoded = schema is not null && schema.Decode(payload, pointerSize, _usbFields);

        ManifestEventInfo info = new()
        {
            Timestamp = timestamp,
            RawTimestamp = rawTimestamp,
            ProviderId = header.ProviderId,
            ProcessId = header.ProcessId,
            ThreadId = header.ThreadId,
            EventId = header.EventDescriptor.Id,
            Version = header.EventDescriptor.Version,
            Opcode = header.EventDescriptor.Opcode,
            Level = header.EventDescriptor.Level,
            Task = header.EventDescriptor.Task,
            Keyword = header.EventDescriptor.Keyword,
            TaskName = schema?.TaskName ?? string.Empty,
            OpcodeName = schema?.OpcodeName ?? string.Empty,
            IsFullyDecoded = decoded,
            Fields = _usbFields,
            Payload = payload,
        };

        ManifestEvent!(in info);
        _usbFields.Clear();
    }

    private unsafe void DispatchDxgKrnlEvent(DateTime timestamp, long rawTimestamp, EVENT_RECORD* eventRecordPtr)
    {
        ref readonly EVENT_HEADER header = ref eventRecordPtr->EventHeader;
        DxgKrnlEventInfo info = new()
        {
            Timestamp = timestamp,
            RawTimestamp = rawTimestamp,
            ProcessId = header.ProcessId,
            ThreadId = header.ThreadId,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = header.EventDescriptor.Id,
            Version = header.EventDescriptor.Version,
            Opcode = header.EventDescriptor.Opcode,
            Level = header.EventDescriptor.Level,
            Task = header.EventDescriptor.Task,
            Keyword = header.EventDescriptor.Keyword,
            PointerSize = (int)GetPointerSize(in header),
            Payload = eventRecordPtr->UserData == 0
                ? default
                : new ReadOnlySpan<byte>((void*)eventRecordPtr->UserData, eventRecordPtr->UserDataLength),
        };

        DxgKrnl!(in info);
    }

    private void ProcessDiskIoEvent(DateTime timestamp, in EVENT_HEADER header, IReadOnlyDictionary<string, string> properties)
    {
        var diskIoEvent = new DiskIoEventInfo
        {
            Timestamp = timestamp,
            EventId = header.EventDescriptor.Id,
            Version = header.EventDescriptor.Version,
            Opcode = header.EventDescriptor.Opcode,
            ProcessId = header.ProcessId,
            ThreadId = header.ThreadId,
            Properties = new Dictionary<string, string>(properties, StringComparer.OrdinalIgnoreCase),
        };

        if (header.EventDescriptor.Opcode is 12 or 13 or 15 or 16)
        {
            _readResult!.DiskIoInitEvents.Add(diskIoEvent);
        }
        else
        {
            _readResult!.DiskIoEvents.Add(diskIoEvent);
        }
    }

    unsafe private FileIoEventInfo? ProcessFileIoEvent(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;
        return new FileIoEventInfo
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,

        };
    }

    private unsafe KernelAcpiEventInfo_TemperatureNotification? ProcessKernelAcpiTemperatureNotificationEvent(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr is null) return null;
        return new KernelAcpiEventInfo_TemperatureNotification
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            ThermalZoneDeviceInstanceLength = GetRawProperty<ushort>(eventRecordPtr, "ThermalZoneDeviceInstanceLength", schema),
            ThermalZoneDeviceInstance = GetRawPropertyString(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification.ThermalZoneDeviceInstance), schema),
            _TMP = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._TMP), schema),
            _PSV = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._PSV), schema),
            _AC0 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC0), schema),
            _AC1 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC1), schema),
            _AC2 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC2), schema),
            _AC3 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC3), schema),
            _AC4 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC4), schema),
            _AC5 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC5), schema),
            _AC6 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC6), schema),
            _AC7 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC7), schema),
            _AC8 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC8), schema),
            _AC9 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC9), schema),
            _HOT = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._HOT), schema),
            _CRT = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._CRT), schema),
        };
    }

    private unsafe KernelAcpiEventInfo_AmlMethodTrace? ProcessKernelAcpiAmlMethodTraceEvent(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr is null) return null;
        return new KernelAcpiEventInfo_AmlMethodTrace
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            AmlMethodNameLength = GetRawProperty<ushort>(eventRecordPtr, "AmlMethodNameLength", schema),
            AmlMethodName = GetRawPropertyString(eventRecordPtr, "AmlMethodName", schema),
            AmlMethodState = GetRawProperty<ushort>(eventRecordPtr, "AmlMethodState", schema),
            AmlElapsedTime = GetRawProperty<ulong>(eventRecordPtr, "AmlElapsedTime", schema),
        };
    }

    private unsafe KernelAcpiEventInfo_TemperatureChange? ProcessKernelAcpiTemperatureChangeEvent(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;
        return new KernelAcpiEventInfo_TemperatureChange
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            ThermalZoneDeviceInstanceLength = GetRawProperty<ushort>(eventRecordPtr, "ThermalZoneDeviceInstanceLength", schema),
            ThermalZoneDeviceInstance = GetRawPropertyString(eventRecordPtr, "ThermalZoneDeviceInstance", schema),
            Temperature = GetRawProperty<uint>(eventRecordPtr, "Temperature", schema),

        };
    }

    private unsafe KernelAcpiEventInfo_FrequentAmlMethod? ProcessKernelAcpiFrequentAmlMethodEvent(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;
        return new KernelAcpiEventInfo_FrequentAmlMethod
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            AmlMethodNameLength = GetRawProperty<ushort>(eventRecordPtr, "AmlMethodNameLength", schema),
            AmlMethodName = GetRawPropertyString(eventRecordPtr, "AmlMethodName", schema),
            Frequency = GetRawProperty<ulong>(eventRecordPtr, "Frequency", schema),
        };
    }

    private unsafe KernelPowerEventInfo_63? ProcessKernelPowerEvent_63(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr is null) return null;
        return new KernelPowerEventInfo_63
        {
            Timestamp = timestamp,
            RequestedResolution = GetRawProperty<uint>(eventRecordPtr, "RequestedResolution", cache),
            Pid = GetRawProperty<uint>(eventRecordPtr, "Pid", cache),
            AppNameLength = GetRawProperty<ushort>(eventRecordPtr, "AppNameLength", cache),
            AppName = GetRawPropertyString(eventRecordPtr, "AppName", cache),
            SubProcessTag = GetRawProperty<uint>(eventRecordPtr, "SubProcessTag", cache),
            RequestIgnored = GetRawProperty<bool>(eventRecordPtr, "RequestIgnored", cache),
        };
    }

    private unsafe PowerMeterPollingEventInfo_2? ProcessPowerMeterPollingEvent_2(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr is null) return null;
        return new PowerMeterPollingEventInfo_2
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            MeterId = GetRawPointerProperty(eventRecordPtr, "MeterId", cache),
            DefaultSamplingPeriodInMs = GetRawProperty<ulong>(eventRecordPtr, "DefaultSamplingPeriodInMs", cache),
            ChannelNameLength = GetRawProperty<uint>(eventRecordPtr, "ChannelNameLength", cache),
            ChannelName = GetRawPropertyString(eventRecordPtr, "ChannelName", cache),
        };
    }

    private unsafe PowerMeterPollingEventInfo_4? ProcessPowerMeterPollingEvent_4(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr is null) return null;
        return new PowerMeterPollingEventInfo_4
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            MeterId = GetRawPointerProperty(eventRecordPtr, "MeterId", cache),
            AbsoluteEnergy = GetRawProperty<ulong>(eventRecordPtr, "AbsoluteEnergy", cache),
            AbsoluteTime = GetRawProperty<ulong>(eventRecordPtr, "AbsoluteTime", cache),
        };
    }

    private unsafe PowerMeterPollingEventInfo_3? ProcessPowerMeterPollingEvent_3(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr is null) return null;
        return new PowerMeterPollingEventInfo_3
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            MeterId = GetRawPointerProperty(eventRecordPtr, "MeterId", cache),
            Value = GetRawProperty<uint>(eventRecordPtr, "Value", cache),
        };
    }

    private ProfileEventInfo? ProcessProfileEvent(DateTime timestamp, byte processorNumber, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        var pointerSize = GetPointerSize(in header);
        if (userData == 0 || userDataLength < pointerSize)
        {
            return null;
        }

        ulong instructionPointer = ReadPointer(userData, 0, pointerSize);
        return new ProfileEventInfo
        {
            Timestamp = timestamp,
            ProcessorNumber = processorNumber,
            ProcessId = header.ProcessId,
            ThreadId = header.ThreadId,
            EventId = header.EventDescriptor.Id,
            Version = header.EventDescriptor.Version,
            Opcode = header.EventDescriptor.Opcode,
            InstructionPointer = instructionPointer
        };

    }

    private DpcEventInfo? ProcessDpcEvent(DateTime timestamp, byte processorNumber, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        var pointerSize = GetPointerSize(in header);
        const int InitialTimeSize = sizeof(ulong);
        int requiredLength = InitialTimeSize + (int)pointerSize;
        if (userData == 0 || userDataLength < requiredLength)
        {
            return null;
        }

        long initialTimeRaw = Marshal.ReadInt64(userData, 0);
        ulong initialTime = unchecked((ulong)initialTimeRaw);
        ulong routine = ReadPointer(userData, InitialTimeSize, pointerSize);

        return new DpcEventInfo
        {
            Timestamp = timestamp,
            ProcessorNumber = processorNumber,
            EventId = header.EventDescriptor.Id,
            Version = header.EventDescriptor.Version,
            Opcode = header.EventDescriptor.Opcode,
            InitialTime = initialTime,
            InitialTimestamp = ConvertRawTimestamp(initialTimeRaw),
            Routine = routine,
            ElapsedTimeMSec = ComputeElapsedTimeMSec(initialTimeRaw, header.TimeStamp),
        };
    }

    private ThreadStartStopEventInfo? ParseThreadStartStopPayload(DateTime timestamp, byte opcode, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        const int FixedHeaderSize = sizeof(uint) + sizeof(uint);
        if (userData == 0 || userDataLength < FixedHeaderSize)
        {
            return null;
        }

        uint processId = unchecked((uint)Marshal.ReadInt32(userData, 0));
        uint threadId = unchecked((uint)Marshal.ReadInt32(userData, 4));

        var pointerSize = GetPointerSize(in header);
        int pointersOffset = FixedHeaderSize;
        int pointersLength = 7 * (int)pointerSize;
        int tailOffset = pointersOffset + pointersLength;
        const int TailSize = sizeof(uint) + 4; // SubProcessTag + 4 個優先權位元組
        bool hasFullPayload = userDataLength >= tailOffset + TailSize;

        ulong? ReadOptionalPointer(int index) =>
            hasFullPayload ? ReadPointer(userData, pointersOffset + index * (int)pointerSize, pointerSize) : null;

        string threadName = string.Empty;
        if (hasFullPayload)
        {
            int nameOffset = tailOffset + TailSize;
            int nameBytes = userDataLength - nameOffset;
            if (nameBytes >= 2)
            {
                string raw = Marshal.PtrToStringUni(userData + nameOffset, nameBytes / 2);
                int nulIndex = raw.IndexOf('\0');
                threadName = nulIndex >= 0 ? raw[..nulIndex] : raw;
            }
        }

        return new ThreadStartStopEventInfo
        {
            Timestamp = timestamp,
            Opcode = opcode,
            ProcessId = processId,
            ThreadId = threadId,
            StackBase = ReadOptionalPointer(0),
            StackLimit = ReadOptionalPointer(1),
            UserStackBase = ReadOptionalPointer(2),
            UserStackLimit = ReadOptionalPointer(3),
            Affinity = ReadOptionalPointer(4),
            Win32StartAddr = ReadOptionalPointer(5),
            TebBase = ReadOptionalPointer(6),
            SubProcessTag = hasFullPayload ? unchecked((uint)Marshal.ReadInt32(userData, tailOffset)) : null,
            BasePriority = hasFullPayload ? Marshal.ReadByte(userData, tailOffset + 4) : null,
            PagePriority = hasFullPayload ? Marshal.ReadByte(userData, tailOffset + 5) : null,
            IoPriority = hasFullPayload ? Marshal.ReadByte(userData, tailOffset + 6) : null,
            ThreadFlags = hasFullPayload ? Marshal.ReadByte(userData, tailOffset + 7) : null,
            Name = threadName,
        };
    }

    private ThreadSetNameEventInfo? ParseThreadSetNamePayload(DateTime timestamp, nint userData, int userDataLength)
    {
        const int FixedHeaderSize = sizeof(uint) + sizeof(uint);
        if (userData == 0 || userDataLength < FixedHeaderSize)
        {
            return null;
        }

        uint processId = unchecked((uint)Marshal.ReadInt32(userData, 0));
        uint threadId = unchecked((uint)Marshal.ReadInt32(userData, 4));

        string name = string.Empty;
        int nameBytes = userDataLength - FixedHeaderSize;
        if (nameBytes >= 2)
        {
            string raw = Marshal.PtrToStringUni(userData + FixedHeaderSize, nameBytes / 2);
            int nulIndex = raw.IndexOf('\0');
            name = nulIndex >= 0 ? raw[..nulIndex] : raw;
        }

        return new ThreadSetNameEventInfo
        {
            Timestamp = timestamp,
            ProcessId = processId,
            ThreadId = threadId,
            Name = name,
        };
    }

    private InterruptEventInfo? ProcessInterruptEvent(DateTime timestamp, byte processorNumber, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        var pointerSize = GetPointerSize(in header);
        const int InitialTimeSize = sizeof(ulong);
        const int ReturnValueSize = sizeof(byte);
        const int VectorSize = sizeof(byte);
        int routineOffset = InitialTimeSize;
        int returnValueOffset = routineOffset + (int)pointerSize;
        int vectorOffset = returnValueOffset + ReturnValueSize;
        int requiredLength = vectorOffset + VectorSize;
        if (userData == 0 || userDataLength < requiredLength)
        {
            return null;
        }

        long initialTimeRaw = Marshal.ReadInt64(userData, 0);
        ulong initialTime = unchecked((ulong)initialTimeRaw);
        ulong routine = ReadPointer(userData, routineOffset, pointerSize);
        byte returnValue = Marshal.ReadByte(userData, returnValueOffset);
        byte vector = Marshal.ReadByte(userData, vectorOffset);

        return new InterruptEventInfo
        {
            Timestamp = timestamp,
            ProcessorNumber = processorNumber,
            EventId = header.EventDescriptor.Id,
            Version = header.EventDescriptor.Version,
            Opcode = header.EventDescriptor.Opcode,
            InitialTime = initialTime,
            InitialTimestamp = ConvertRawTimestamp(initialTimeRaw),
            Routine = routine,
            ReturnValue = returnValue,
            Vector = vector,
            ElapsedTimeMSec = ComputeElapsedTimeMSec(initialTimeRaw, header.TimeStamp),
        };
    }

    private unsafe MemoryWorkingSetSnapshotEventInfo? ParseMemInfoWsPayload(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
    {
        // 依 manifest 的 WSCommitInfo 結構(緊密排列):UInt32 ProcessID + N 個 Pointer;
        // Version 0 = 4 個(WS/Commit/VirtualSize/PrivateWS),Version 1 = 7 個,Version 2 = 8 個。
        byte version = eventRecordPtr->EventHeader.EventDescriptor.Version;
        int pointerCount = version switch { 0 => 4, 1 => 7, _ => 8 };
        int pointerSize = (int)GetPointerSize(in eventRecordPtr->EventHeader);
        int entrySize = 4 + pointerCount * pointerSize;
        var data = new ReadOnlySpan<byte>((void*)eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
        if (data.Length < 4)
        {
            return null;
        }

        uint count = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (count > (uint)((data.Length - 4) / entrySize))
        {
            return null;
        }

        var entries = new ProcessWorkingSetEntry[count];
        int offset = 4;
        for (int i = 0; i < entries.Length; i++, offset += entrySize)
        {
            ReadOnlySpan<byte> e = data.Slice(offset, entrySize);
            entries[i] = new ProcessWorkingSetEntry
            {
                ProcessId = BinaryPrimitives.ReadUInt32LittleEndian(e),
                WorkingSetPageCount = ReadPointer(e, 0),
                CommitPageCount = ReadPointer(e, 1),
                VirtualSizePageCount = ReadPointer(e, 2),
                PrivateWorkingSetPageCount = ReadPointer(e, 3),
            };
        }

        return new MemoryWorkingSetSnapshotEventInfo { Timestamp = timestamp, Version = version, Processes = entries };

        long ReadPointer(ReadOnlySpan<byte> entry, int index)
        {
            ReadOnlySpan<byte> slice = entry.Slice(4 + index * pointerSize, pointerSize);
            return pointerSize == 8
                ? unchecked((long)BinaryPrimitives.ReadUInt64LittleEndian(slice))
                : BinaryPrimitives.ReadUInt32LittleEndian(slice);
        }
    }

    private void DispatchTypedFileIo(in FileIOEventInfo e)
    {
        switch (e.Opcode)
        {
            case 0 or 32 or 35 or 36 when FileIoName is not null:
                if (FileIoNameEventInfo.TryCreate(in e, out var name) && name is not null) FileIoName(name);
                break;
            case 64 when FileIoCreate is not null:
                if (FileIoCreateEventInfo.TryCreate(in e, out var create) && create is not null) FileIoCreate(create);
                break;
            case 65 or 66 or 73 when FileIoSimpleOp is not null:
                if (FileIoSimpleOpEventInfo.TryCreate(in e, out var simple)) FileIoSimpleOp(in simple);
                break;
            case 67 or 68 when FileIoReadWrite is not null:
                if (FileIoReadWriteEventInfo.TryCreate(in e, out var readWrite)) FileIoReadWrite(in readWrite);
                break;
            case 69 or 70 or 71 or 74 or 75 when FileIoInfo is not null:
                if (FileIoInfoEventInfo.TryCreate(in e, out var info)) FileIoInfo(in info);
                break;
            case 72 or 77 when FileIoDirectory is not null:
                if (FileIoDirectoryEventInfo.TryCreate(in e, out var directory) && directory is not null) FileIoDirectory(directory);
                break;
            case 76 when FileIoOperationEnd is not null:
                if (FileIoOperationEndEventInfo.TryCreate(in e, out var end)) FileIoOperationEnd(in end);
                break;
        }
    }

    private static unsafe FileIOEventInfo ParseFileIoPayload(DateTime timestamp, EVENT_RECORD* record, CachedSchema cache, Dictionary<string, string> fields)
    {
        byte opcode = record->EventHeader.EventDescriptor.Opcode;
        bool readWrite = opcode is 67 or 68;
        bool create = opcode == 64;
        bool directory = opcode is 72 or 77;
        bool end = opcode == 76;
        ulong? Pointer(string name) => TryGetRawPointerProperty(record, name, cache, out ulong value) ? value : null;
        uint? UInt32(string name) => TryGetRawProperty(record, name, cache, out uint value) ? value : null;
        uint? UInt32OrPointer(string name)
        {
            uint? value = UInt32(name);
            if (value.HasValue) return value;
            ulong? pointer = Pointer(name);
            return pointer is <= uint.MaxValue ? (uint)pointer.Value : null;
        }
        ulong? UInt64(string name)
        {
            if (TryGetRawProperty(record, name, cache, out ulong value)) return value;
            return TryGetRawProperty(record, name, cache, out long signed) ? unchecked((ulong)signed) : null;
        }
        string? Text(string name) => fields.TryGetValue(name, out string? value) ? value : null;

        ulong? fileObject = Pointer("FileObject");
        ulong? irp = Pointer("Irp") ?? Pointer("IrpPtr");
        ulong? rawThread = Pointer("TTID");
        ulong? offset = readWrite ? UInt64("Offset") ?? UInt64("ByteOffset") : null;
        uint? size = readWrite ? UInt32("IoSize") ?? UInt32("ByteCount") : null;
        string? fileName = Text("FileName");
        return new FileIOEventInfo
        {
            Timestamp = timestamp,
            EventId = record->EventHeader.EventDescriptor.Id,
            Version = record->EventHeader.EventDescriptor.Version,
            Opcode = opcode,
            ProcessId = record->EventHeader.ProcessId,
            ThreadId = record->EventHeader.ThreadId,
            FileObject = fileObject ?? 0,
            Irp = irp ?? 0,
            ByteOffset = offset ?? 0,
            ByteCount = size ?? 0,
            FileName = fileName ?? "",
            Fields = new Dictionary<string, string>(fields, StringComparer.OrdinalIgnoreCase),
            FileObjectValue = fileObject,
            IrpValue = irp,
            FileKey = Pointer("FileKey"),
            OperationThreadId = rawThread is <= uint.MaxValue ? (uint)rawThread.Value : null,
            Offset = offset,
            IoSize = size,
            IoFlags = readWrite ? UInt32("IoFlags") : null,
            CreateOptions = create ? UInt32("CreateOptions") : null,
            FileAttributes = create ? UInt32("FileAttributes") : null,
            ShareAccess = create ? UInt32("ShareAccess") : null,
            ExtraInfo = Pointer("ExtraInfo"),
            NtStatus = end ? UInt32("NtStatus") : null,
            InfoClass = UInt32OrPointer("InfoClass"),
            DirectoryLength = directory ? UInt32("Length") : null,
            FileIndex = directory ? UInt32("FileIndex") : null,
            OpenPath = create ? Text("OpenPath") : null,
            DirectoryPattern = directory ? fileName : null,
        };
    }

    private static unsafe T? GetOptionalDiskProperty<T>(EVENT_RECORD* record, string name, CachedSchema cache) where T : unmanaged
        => TryGetRawProperty(record, name, cache, out T value) ? value : null;

    private static unsafe ulong? GetOptionalDiskPointer(EVENT_RECORD* record, string name, CachedSchema cache)
        => TryGetRawPointerProperty(record, name, cache, out ulong value) ? value : null;

    private static unsafe DiskIoInitEventInfo ParseDiskIoInitPayload(DateTime timestamp, byte opcode, EVENT_RECORD* record, CachedSchema cache)
        => new()
        {
            Timestamp = timestamp, Opcode = opcode, Version = record->EventHeader.EventDescriptor.Version,
            HeaderProcessId = record->EventHeader.ProcessId, HeaderThreadId = record->EventHeader.ThreadId,
            Kind = opcode == 12 ? DiskIoKind.Read : opcode == 13 ? DiskIoKind.Write : DiskIoKind.Flush,
            Irp = GetOptionalDiskPointer(record, "Irp", cache) ?? GetOptionalDiskPointer(record, "IrpPtr", cache),
            IssuingThreadId = GetOptionalDiskProperty<uint>(record, "IssuingThreadId", cache) is uint tid && tid != uint.MaxValue ? tid : null,
        };

    private static unsafe DiskIoDriverEventInfo ParseDiskIoDriverPayload(DateTime timestamp, byte opcode, EVENT_RECORD* record, CachedSchema cache)
        => new()
        {
            Timestamp = timestamp, Opcode = opcode, Version = record->EventHeader.EventDescriptor.Version,
            HeaderProcessId = record->EventHeader.ProcessId, HeaderThreadId = record->EventHeader.ThreadId,
            MajorFunction = GetOptionalDiskProperty<uint>(record, "MajorFunction", cache),
            MinorFunction = GetOptionalDiskProperty<uint>(record, "MinorFunction", cache),
            Routine = GetOptionalDiskPointer(record, opcode == 37 ? "Routine" : "RoutineAddr", cache),
            FileObject = GetOptionalDiskPointer(record, "FileObject", cache),
            Irp = GetOptionalDiskPointer(record, "Irp", cache) ?? GetOptionalDiskPointer(record, "IrpPtr", cache),
            UniqMatchId = GetOptionalDiskProperty<uint>(record, "UniqMatchId", cache),
        };

    private unsafe DiskIoCompleteEventInfo ParseDiskIoCompletePayload(DateTime timestamp, byte opcode, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        ulong? responseRaw = GetOptionalDiskProperty<ulong>(eventRecordPtr, "HighResResponseTime", cache);
        uint? issuingThreadId = GetOptionalDiskProperty<uint>(eventRecordPtr, "IssuingThreadId", cache);
        uint? diskNumber = GetOptionalDiskProperty<uint>(eventRecordPtr, "DiskNumber", cache);
        uint? flags = GetOptionalDiskProperty<uint>(eventRecordPtr, "IrpFlags", cache);
        uint? size = opcode == DiskFlushOpcode ? null : GetOptionalDiskProperty<uint>(eventRecordPtr, "TransferSize", cache);
        long? offset = opcode == DiskFlushOpcode ? null : GetOptionalDiskProperty<long>(eventRecordPtr, "ByteOffset", cache);
        if (opcode != DiskFlushOpcode && offset is null && GetOptionalDiskProperty<ulong>(eventRecordPtr, "ByteOffset", cache) is ulong unsignedOffset)
            offset = unchecked((long)unsignedOffset);
        ulong? file = opcode == DiskFlushOpcode ? null : GetOptionalDiskPointer(eventRecordPtr, "FileObject", cache);
        ulong? irp = GetOptionalDiskPointer(eventRecordPtr, "Irp", cache) ?? GetOptionalDiskPointer(eventRecordPtr, "IrpPtr", cache);
        return new DiskIoCompleteEventInfo
        {
            Timestamp = timestamp,
            Kind = opcode switch
            {
                DiskReadOpcode => DiskIoKind.Read,
                DiskWriteOpcode => DiskIoKind.Write,
                _ => DiskIoKind.Flush,
            },
            Opcode = opcode,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Processor = eventRecordPtr->BufferContext.ProcessorNumber,
            HeaderProcessId = eventRecordPtr->EventHeader.ProcessId,
            HeaderThreadId = eventRecordPtr->EventHeader.ThreadId,
            DiskNumber = diskNumber ?? 0, DiskNumberValue = diskNumber,
            IrpFlags = flags ?? 0, IrpFlagsValue = flags,
            TransferSize = size ?? 0, TransferSizeValue = size,
            ByteOffset = offset ?? 0, ByteOffsetValue = offset,
            FileObject = file ?? 0, FileObjectValue = file,
            Irp = irp ?? 0, IrpValue = irp,
            HighResResponseTimeRaw = responseRaw ?? 0,
            HasHighResResponseTime = responseRaw.HasValue,
            ResponseTimeMSec = responseRaw is ulong raw && _perfFrequency > 0 ? raw * 1000.0 / _perfFrequency : null,
            IssuingThreadId = issuingThreadId == uint.MaxValue ? null : issuingThreadId,
            HasReadWriteFields = size.HasValue && offset.HasValue && file.HasValue,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
        };
    }

    private static bool TryGetTcpIpControlKind(byte opcode, out TcpIpControlKind kind)
    {
        switch (opcode)
        {
            case 12 or 28: kind = TcpIpControlKind.Connect; return true;
            case 13 or 29: kind = TcpIpControlKind.Disconnect; return true;
            case 14 or 30: kind = TcpIpControlKind.Retransmit; return true;
            case 15 or 31: kind = TcpIpControlKind.Accept; return true;
            case 16 or 32: kind = TcpIpControlKind.Reconnect; return true;
            case 17: kind = TcpIpControlKind.Fail; return true;
            default: kind = default; return false;
        }
    }

    private unsafe TcpIpTransferEventInfo ParseTcpIpTransferPayload(DateTime timestamp, byte opcode, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        return new TcpIpTransferEventInfo
        {
            Timestamp = timestamp,
            Protocol = eventRecordPtr->EventHeader.ProviderId == s_udpIpProviderId ? NetworkProtocol.Udp : NetworkProtocol.Tcp,
            Direction = opcode is NetSendOpcode or NetSendIPv6Opcode ? NetworkDirection.Send : NetworkDirection.Receive,
            IsIPv6 = opcode is NetSendIPv6Opcode or NetRecvIPv6Opcode,
            Opcode = opcode,
            ProcessId = GetRawProperty<uint>(eventRecordPtr, "PID", cache),
            Size = GetRawProperty<uint>(eventRecordPtr, "size", cache),
            SourcePort = BinaryPrimitives.ReverseEndianness(GetRawProperty<ushort>(eventRecordPtr, "sport", cache)),
            DestinationPort = BinaryPrimitives.ReverseEndianness(GetRawProperty<ushort>(eventRecordPtr, "dport", cache)),
            IsLoopback = ReadTcpIpLoopback(eventRecordPtr, cache, opcode is NetSendIPv6Opcode or NetRecvIPv6Opcode),
        };
    }

    private static unsafe bool? ReadTcpIpLoopback(EVENT_RECORD* eventRecordPtr, CachedSchema cache, bool ipv6)
    {
        if (!ipv6) return TcpIpAddress.IsLoopbackIPv4(GetRawProperty<uint>(eventRecordPtr, "daddr", cache));
        UInt128 raw = GetRawProperty<UInt128>(eventRecordPtr, "daddr", cache);
        return TcpIpAddress.IsLoopbackIPv6(new ReadOnlySpan<byte>(&raw, 16));
    }

    private void ConfigureTimestampConversion(in TRACE_LOGFILE_HEADER header)
    {
        _timestampClockType = header.ReservedFlags;
        _timestampReferenceFileTime = header.StartTime;
        _perfFrequency = header.PerfFreq;

        switch (_timestampClockType)
        {
            case EtwNativeConstants.EVENT_TRACE_CLOCK_PERFCOUNTER when header.PerfFreq > 0:
                _timestampScaleNumerator = TimeSpan.TicksPerSecond;
                _timestampScaleDenominator = header.PerfFreq;
                break;
            case EtwNativeConstants.EVENT_TRACE_CLOCK_SYSTEMTIME:
                _timestampScaleNumerator = 1;
                _timestampScaleDenominator = 1;
                break;
            case EtwNativeConstants.EVENT_TRACE_CLOCK_CPUCYCLE when header.LogInstance.CpuSpeedInMHz > 0:
                _timestampScaleNumerator = 10;
                _timestampScaleDenominator = header.LogInstance.CpuSpeedInMHz;
                break;
            default:
                throw new InvalidDataException(
                    $"ETL 使用不支援或缺少換算資訊的 clock type：ReservedFlags={header.ReservedFlags}, " +
                    $"PerfFreq={header.PerfFreq}, CpuSpeedInMHz={header.LogInstance.CpuSpeedInMHz}。");
        }

        if (_timestampClockType != EtwNativeConstants.EVENT_TRACE_CLOCK_SYSTEMTIME &&
            _timestampReferenceFileTime <= 0)
        {
            throw new InvalidDataException("ETL 檔頭缺少 StartTime，無法將原始事件時間戳換算為 FILETIME。");
        }

        _timestampScaleIsIdentity = _timestampScaleNumerator == _timestampScaleDenominator;
        _timestampScaleFastLimit = long.MaxValue / _timestampScaleNumerator;
    }

    private DateTime ConvertRawTimestamp(long rawTimestamp)
    {
        if (_timestampClockType == EtwNativeConstants.EVENT_TRACE_CLOCK_SYSTEMTIME)
        {
            return FileTimeToLocalDateTime(rawTimestamp);
        }

        if (!_timestampReferenceInitialized)
        {
            _timestampReferenceRaw = rawTimestamp;
            _timestampReferenceInitialized = true;
        }

        long fileTime = checked(
            _timestampReferenceFileTime +
            ScaleRawTimestampDelta(rawTimestamp, _timestampReferenceRaw));
        return FileTimeToLocalDateTime(fileTime);
    }

    /// <summary>
    /// 結果與 <c>DateTime.FromFileTime(fileTime)</c> 逐位元相同,但同一秒內的事件不再每筆都呼叫 BCL。
    /// BCL 版每次約 50 ns(Windows 上需 P/Invoke FileTimeToSystemTime 處理閏秒,再查時區規則),
    /// 而一份 ETL 有數千萬筆事件,同一秒內就有數十萬筆。
    /// 做法:快取「對齊整秒」的 1 秒視窗起點之 Local DateTime,視窗內只做 AddTicks;視窗重建時以 BCL 驗證
    /// 起訖兩端相差剛好 1 秒(視窗內沒有 DST 轉換或閏秒)且都不在 DST 重複時段,驗證不過就不快取、直接走 BCL。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private DateTime FileTimeToLocalDateTime(long fileTime)
    {
        long offset = fileTime - _timestampWindowStart;
        return (ulong)offset < (ulong)_timestampWindowSpan
            ? _timestampWindowStartLocal.AddTicks(offset)
            : FileTimeToLocalDateTimeSlow(fileTime);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private DateTime FileTimeToLocalDateTimeSlow(long fileTime)
    {
        // 負值與接近 DateTime.MaxValue 的 FILETIME 不快取,交給 BCL 以維持原本的例外與邊界行為。
        if ((ulong)fileTime > MaxCacheableFileTime)
        {
            return DateTime.FromFileTime(fileTime);
        }

        long windowStart = fileTime - (fileTime % TimeSpan.TicksPerSecond);
        DateTime startLocal = DateTime.FromFileTime(windowStart);
        DateTime lastLocal = DateTime.FromFileTime(windowStart + TimeSpan.TicksPerSecond - 1);

        TimeZoneInfo localZone = TimeZoneInfo.Local;
        if (lastLocal.Ticks - startLocal.Ticks == TimeSpan.TicksPerSecond - 1 &&
            !localZone.IsAmbiguousTime(startLocal) &&
            !localZone.IsAmbiguousTime(lastLocal))
        {
            _timestampWindowStart = windowStart;
            _timestampWindowSpan = TimeSpan.TicksPerSecond;
            _timestampWindowStartLocal = startLocal;
            return startLocal.AddTicks(fileTime - windowStart);
        }

        _timestampWindowSpan = 0;
        return DateTime.FromFileTime(fileTime);
    }

    private double? ComputeElapsedTimeMSec(long initialTimeRaw, long stopTimeRaw)
    {
        if (stopTimeRaw < initialTimeRaw)
        {
            return null;
        }

        long elapsedFileTimeTicks = ScaleRawTimestampDelta(stopTimeRaw, initialTimeRaw);
        return elapsedFileTimeTicks / (double)TimeSpan.TicksPerMillisecond;
    }

    /// <summary>
    /// 計算 <c>(later - earlier)</c> 換算後的 FILETIME ticks。差值與乘法都放得進 long 時只用 long 運算
    /// (比例為 1 的常見情形直接回傳差值),否則退回 Int128,結果與例外行為與純 Int128 版本相同。
    /// </summary>
    private long ScaleRawTimestampDelta(long later, long earlier)
    {
        long delta = unchecked(later - earlier);

        // 兩數異號且差值符號與 later 不同代表 long 減法溢位,必須走 Int128。
        if (((later ^ earlier) & (later ^ delta)) >= 0)
        {
            if (_timestampScaleIsIdentity)
            {
                return delta;
            }

            long limit = _timestampScaleFastLimit;
            if (delta >= -limit && delta <= limit)
            {
                return delta * _timestampScaleNumerator / _timestampScaleDenominator;
            }
        }

        return ScaleRawTimestampDelta((Int128)later - earlier);
    }

    private long ScaleRawTimestampDelta(Int128 rawDelta) =>
        checked((long)((rawDelta * _timestampScaleNumerator) / _timestampScaleDenominator));


    private uint GetPointerSize(in EVENT_HEADER header)
    {
        return (header.Flags & EtwNativeConstants.EVENT_HEADER_FLAG_32_BIT_HEADER) != 0 ? 4u : 8u;
    }

    /// <summary>
    /// Thread CSwitch 事件 payload 的原生版面(MOF CSwitch / WMI_CONTEXTSWAP),固定 24 位元組,
    /// 欄位順序即位元組 offset(NewThreadId=0、OldThreadId=4、…、OldThreadWaitReason=12、WaitModeOrFlags=13、NewThreadWaitTime=16),不可任意調整。
    /// <see cref="WaitModeOrFlags"/> 在 Version &lt; 4 為 OldThreadWaitMode,Version &gt;= 4 為 BAM QoS 位元旗標。
    /// <see cref="SpareByte"/>、<see cref="Reserved"/> 不使用,僅為讓結構大小與 offset 與原生版面一致。
    /// Pack = 1:payload 起始位址不保證對齊,不容許任何隱含填充。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly struct CSwitchPayloadRaw
    {
        public readonly uint NewThreadId;
        public readonly uint OldThreadId;
        public readonly sbyte NewThreadPriority;
        public readonly sbyte OldThreadPriority;
        public readonly byte PreviousCState;
        public readonly byte SpareByte;
        public readonly sbyte OldThreadWaitReason;
        public readonly byte WaitModeOrFlags;
        public readonly sbyte OldThreadState;
        public readonly sbyte OldThreadWaitIdealProcessor;
        public readonly uint NewThreadWaitTime;
        public readonly uint Reserved;
    }

    private unsafe CSwitchEventInfo? ParseCSwitchPayload(DateTime timestamp, byte processorNumber, byte version, nint userData, int userDataLength)
    {
        if (userData == 0 || userDataLength < sizeof(CSwitchPayloadRaw))
        {
            return null;
        }

        // 一次讀出整個 24 位元組結構;ReadUnaligned 保留舊 Marshal.ReadXxx 對「未對齊位址」的支援。
        CSwitchPayloadRaw raw = Unsafe.ReadUnaligned<CSwitchPayloadRaw>((void*)userData);

        int oldThreadWaitMode;
        int? oldThreadBamQosLevel = null;
        int? newThreadBamQosLevel = null;
        if (version >= 4)
        {
            oldThreadWaitMode = raw.WaitModeOrFlags & 0x1;
            oldThreadBamQosLevel = (raw.WaitModeOrFlags >> 1) & 0x7;
            newThreadBamQosLevel = (raw.WaitModeOrFlags >> 4) & 0x7;
        }
        else
        {
            oldThreadWaitMode = unchecked((sbyte)raw.WaitModeOrFlags);
        }

        return new CSwitchEventInfo
        {
            Timestamp = timestamp,
            ProcessorNumber = processorNumber,
            NewThreadId = raw.NewThreadId,
            OldThreadId = raw.OldThreadId,
            NewThreadPriority = raw.NewThreadPriority,
            OldThreadPriority = raw.OldThreadPriority,
            PreviousCState = raw.PreviousCState,
            OldThreadWaitReason = raw.OldThreadWaitReason,
            OldThreadWaitMode = oldThreadWaitMode,
            OldThreadState = raw.OldThreadState,
            OldThreadWaitIdealProcessor = raw.OldThreadWaitIdealProcessor,
            NewThreadWaitTime = unchecked((int)raw.NewThreadWaitTime),
            OldThreadBamQosLevel = oldThreadBamQosLevel,
            NewThreadBamQosLevel = newThreadBamQosLevel,
        };
    }

    private ReadyThreadEventInfo? ParseReadyThreadPayload(DateTime timestamp, byte processorNumber, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        // TThreadId(uint32), AdjustReason(sint8), AdjustIncrement(sint8), Flag(sint8), Reserved(sint8)
        if (userData == 0 || userDataLength < sizeof(uint) + 3)
        {
            return null;
        }

        return new ReadyThreadEventInfo
        {
            Timestamp = timestamp,
            ProcessorNumber = processorNumber,
            ReadiedThreadId = unchecked((uint)Marshal.ReadInt32(userData, 0)),
            AdjustReason = unchecked((sbyte)Marshal.ReadByte(userData, 4)),
            AdjustIncrement = unchecked((sbyte)Marshal.ReadByte(userData, 5)),
            Flags = (ReadyThreadFlags)Marshal.ReadByte(userData, 6),
            ReadyingThreadId = header.ThreadId == uint.MaxValue ? null : header.ThreadId,
            ReadyingProcessId = header.ProcessId == uint.MaxValue ? null : header.ProcessId,
        };
    }

    private HardFaultEventInfo? ParseHardFaultPayload(DateTime timestamp, byte processorNumber, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        // InitialTime(uint64), ReadOffset(uint64), VirtualAddress(ptr), FileObject(ptr), TThreadId(uint32), ByteCount(uint32)
        uint pointerSize = GetPointerSize(in header);
        int pointersOffset = sizeof(ulong) * 2;
        int threadOffset = pointersOffset + (int)pointerSize * 2;
        if (userData == 0 || userDataLength < threadOffset + sizeof(uint) * 2)
        {
            return null;
        }

        long initialTimeRaw = Marshal.ReadInt64(userData, 0);
        return new HardFaultEventInfo
        {
            Timestamp = timestamp,
            InitialTimestamp = ConvertRawTimestamp(initialTimeRaw),
            ProcessorNumber = processorNumber,
            ReadOffset = unchecked((ulong)Marshal.ReadInt64(userData, sizeof(ulong))),
            VirtualAddress = ReadPointer(userData, pointersOffset, pointerSize),
            FileObject = ReadPointer(userData, pointersOffset + (int)pointerSize, pointerSize),
            ThreadId = unchecked((uint)Marshal.ReadInt32(userData, threadOffset)),
            ByteCount = unchecked((uint)Marshal.ReadInt32(userData, threadOffset + sizeof(uint))),
            ElapsedTimeMSec = ComputeElapsedTimeMSec(initialTimeRaw, header.TimeStamp),
        };
    }

    private StackWalkEventInfo? ParseStackWalkPayload(DateTime timestamp, byte processorNumber, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        // EventTimeStamp(uint64), StackProcess(uint32), StackThread(uint32), Stack1..N(pointer)
        const int FixedSize = sizeof(ulong) + sizeof(uint) + sizeof(uint);
        uint pointerSize = GetPointerSize(in header);
        if (userData == 0 || userDataLength < FixedSize)
        {
            return null;
        }

        long rawEventTimestamp = Marshal.ReadInt64(userData, 0);
        int frameCount = (userDataLength - FixedSize) / (int)pointerSize;
        ulong[] addresses = new ulong[frameCount];
        for (int i = 0; i < frameCount; i++)
        {
            addresses[i] = ReadPointer(userData, FixedSize + i * (int)pointerSize, pointerSize);
        }

        return new StackWalkEventInfo
        {
            Timestamp = timestamp,
            EventTimestamp = ConvertRawTimestamp(rawEventTimestamp),
            RawEventTimestamp = unchecked((ulong)rawEventTimestamp),
            ProcessorNumber = processorNumber,
            ProcessId = unchecked((uint)Marshal.ReadInt32(userData, sizeof(ulong))),
            ThreadId = unchecked((uint)Marshal.ReadInt32(userData, sizeof(ulong) + sizeof(uint))),
            Addresses = addresses,
        };
    }

    private readonly record struct DpcPayloadInfo(ulong InitialTime, ulong Routine);

    private ulong ReadPointer(nint address, int offset, uint pointerSize)
    {
        return pointerSize == 4
            ? unchecked((uint)Marshal.ReadInt32(address, offset))
            : unchecked((ulong)Marshal.ReadInt64(address, offset));
    }

    private ImageLoadEventInfo? ParseImageLoadPayload(DateTime timestamp, byte opcode, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        var pointerSize = GetPointerSize(in header);

        int imageBaseOffset = 0;
        int imageSizeOffset = imageBaseOffset + (int)pointerSize;
        int processIdOffset = imageSizeOffset + (int)pointerSize;
        int imageCheckSumOffset = processIdOffset + sizeof(uint);
        int timeDateStampOffset = imageCheckSumOffset + sizeof(uint);
        int reserved0Offset = timeDateStampOffset + sizeof(uint);
        int defaultBaseOffset = reserved0Offset + sizeof(uint);
        int reservedTailOffset = defaultBaseOffset + (int)pointerSize;
        int fileNameOffset = reservedTailOffset + 4 * sizeof(uint);

        if (userData == 0 || userDataLength < processIdOffset + sizeof(uint))
        {
            return null;
        }

        uint processId = unchecked((uint)Marshal.ReadInt32(userData, processIdOffset));
        bool hasFullFixedPayload = userDataLength >= fileNameOffset;

        return new ImageLoadEventInfo
        {
            Timestamp = timestamp,
            Opcode = opcode,
            ProcessId = processId,
            ThreadId = header.ThreadId,
            ImageBase = hasFullFixedPayload ? ReadPointer(userData, imageBaseOffset, pointerSize) : null,
            ImageSize = hasFullFixedPayload ? ReadPointer(userData, imageSizeOffset, pointerSize) : null,
            ImageCheckSum = hasFullFixedPayload ? unchecked((uint)Marshal.ReadInt32(userData, imageCheckSumOffset)) : null,
            TimeDateStamp = hasFullFixedPayload ? unchecked((uint)Marshal.ReadInt32(userData, timeDateStampOffset)) : null,
            DefaultBase = hasFullFixedPayload ? ReadPointer(userData, defaultBaseOffset, pointerSize) : null,
            FileName = hasFullFixedPayload && fileNameOffset < userDataLength
                ? Marshal.PtrToStringUni(userData + fileNameOffset) ?? string.Empty
                : string.Empty,
        };
    }

    private unsafe ImagePdbIdentityEventInfo? ParseImagePdbIdentity(
        DateTime timestamp,
        in EVENT_HEADER header,
        nint userData,
        int userDataLength)
    {
        int pointerSize = (int)GetPointerSize(in header);
        int guidOffset = pointerSize + sizeof(uint);
        int ageOffset = guidOffset + 16;
        int fileNameOffset = ageOffset + sizeof(uint);
        if (userData == 0 || userDataLength < fileNameOffset)
        {
            return null;
        }

        ulong imageBase = ReadPointer(userData, 0, (uint)pointerSize);
        Guid pdbGuid = Marshal.PtrToStructure<Guid>(userData + guidOffset);
        uint age = unchecked((uint)Marshal.ReadInt32(userData, ageOffset));
        int fileNameByteLength = userDataLength - fileNameOffset;
        ReadOnlySpan<byte> fileNameData = new((void*)(userData + fileNameOffset), fileNameByteLength);
        int terminatorIndex = fileNameData.IndexOf((byte)0);
        ReadOnlySpan<byte> fileName = terminatorIndex >= 0
            ? fileNameData[..terminatorIndex]
            : fileNameData;

        return new ImagePdbIdentityEventInfo
        {
            Timestamp = timestamp,
            ImageBase = imageBase,
            PdbGuid = pdbGuid,
            PdbAge = age,
            PdbFileName = Encoding.UTF8.GetString(fileName),
        };
    }

    private unsafe bool TryParseImageLoadPayloadRef(
        DateTime timestamp,
        byte opcode,
        in EVENT_HEADER header,
        nint userData,
        int userDataLength,
        out ImageLoadEventInfoRef result)
    {
        result = default;

        var pointerSize = GetPointerSize(in header);

        int imageBaseOffset = 0;
        int imageSizeOffset = imageBaseOffset + (int)pointerSize;
        int processIdOffset = imageSizeOffset + (int)pointerSize;
        int imageCheckSumOffset = processIdOffset + sizeof(uint);
        int timeDateStampOffset = imageCheckSumOffset + sizeof(uint);
        int reserved0Offset = timeDateStampOffset + sizeof(uint);
        int defaultBaseOffset = reserved0Offset + sizeof(uint);
        int reservedTailOffset = defaultBaseOffset + (int)pointerSize;
        int fileNameOffset = reservedTailOffset + 4 * sizeof(uint);

        if (userData == 0 || userDataLength < processIdOffset + sizeof(uint))
        {
            return false;
        }

        uint processId = unchecked((uint)Marshal.ReadInt32(userData, processIdOffset));
        bool hasFullFixedPayload = userDataLength >= fileNameOffset;
        ReadOnlySpan<char> fileName = ReadOnlySpan<char>.Empty;

        if (hasFullFixedPayload && fileNameOffset < userDataLength)
        {
            int fileNameCharLength = (userDataLength - fileNameOffset) / sizeof(char);
            ReadOnlySpan<char> fileNameData = new(
                (void*)(userData + fileNameOffset),
                fileNameCharLength);
            int terminatorIndex = fileNameData.IndexOf('\0');
            fileName = terminatorIndex >= 0
                ? fileNameData[..terminatorIndex]
                : fileNameData;
        }

        result = new ImageLoadEventInfoRef
        {
            Timestamp = timestamp,
            Opcode = opcode,
            ProcessId = processId,
            ThreadId = header.ThreadId,
            ImageBase = hasFullFixedPayload ? ReadPointer(userData, imageBaseOffset, pointerSize) : 0,
            ImageSize = hasFullFixedPayload ? ReadPointer(userData, imageSizeOffset, pointerSize) : 0,
            ImageCheckSum = hasFullFixedPayload ? unchecked((uint)Marshal.ReadInt32(userData, imageCheckSumOffset)) : 0,
            TimeDateStamp = hasFullFixedPayload ? unchecked((uint)Marshal.ReadInt32(userData, timeDateStampOffset)) : 0,
            DefaultBase = hasFullFixedPayload ? ReadPointer(userData, defaultBaseOffset, pointerSize) : 0,
            FileName = fileName,
        };

        return true;
    }

}
