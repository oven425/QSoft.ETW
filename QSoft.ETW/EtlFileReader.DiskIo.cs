namespace QSoft.ETW;

public sealed partial class EtlFileReader
{
    private const byte DiskReadOpcode = 10;
    private const byte DiskWriteOpcode = 11;
    private const byte DiskFlushOpcode = 14;
    private DiskIoCorrelation? _diskIoCorrelation;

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

    partial void ResetDiskIo() => _diskIoCorrelation = null;

    partial void StartDiskIo()
    {
        if (DiskIoOperationCompleted is not null || DiskIoOperation is not null)
            _diskIoCorrelation = new DiskIoCorrelation();
    }

    partial void CompleteDiskIo()
    {
        if (_diskIoCorrelation is { } correlation)
        {
            _readResult!.UnmatchedDiskIoInitializations = correlation.UnmatchedInitializations + correlation.RemainingInitializations;
            _readResult.UnmatchedDiskIoCompletions = correlation.UnmatchedCompletions;
        }
    }

    unsafe partial void DispatchDiskIoRedirected(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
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
    }

    unsafe partial void DispatchDiskIo(DateTime timestamp, byte opcode, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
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
}

public sealed partial class EtlReadResult
{
    public List<DiskIoEventInfo> DiskIoEvents { get; } = [];
    public List<DiskIoEventInfo> DiskIoInitEvents { get; } = [];
    /// <summary>僅在訂閱配對回呼時統計。</summary>
    public int UnmatchedDiskIoInitializations { get; internal set; }
    /// <summary>僅在訂閱配對回呼時統計。</summary>
    public int UnmatchedDiskIoCompletions { get; internal set; }
}

/// <summary>Documented DiskIo event types, not I/O success or failure status codes.</summary>
public enum DiskIoOpcode : byte
{
    Read = 10,
    Write = 11,
    ReadInit = 12,
    WriteInit = 13,
    Flush = 14,
    FlushInit = 15,
    RedirectedInit = 16,
    DriverMajorFunctionCall = 34,
    DriverMajorFunctionReturn = 35,
    DriverCompletionRoutine = 37,
    DriverCompleteRequest = 52,
    DriverCompleteRequestReturn = 53,
}

/// <summary>IRP flags; some bits have different meanings depending on the operation.</summary>
[Flags]
public enum DiskIrpFlags : uint
{
    NoCache = 0x00000001,
    PagingIo = 0x00000002,
    MountCompletion = 0x00000002,
    SynchronousApi = 0x00000004,
    AssociatedIrp = 0x00000008,
    BufferedIo = 0x00000010,
    DeallocateBuffer = 0x00000020,
    InputOperation = 0x00000040,
    SynchronousPagingIo = 0x00000040,
    CreateOperation = 0x00000080,
    ReadOperation = 0x00000100,
    WriteOperation = 0x00000200,
    CloseOperation = 0x00000400,
    DeferIoCompletion = 0x00000800,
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

/// <summary>Kernel DiskIo initialization events, recorded when a request starts.</summary>
public readonly record struct DiskIoInitEventInfo
{
    public DateTime Timestamp { get; init; }
    public byte Version { get; init; }
    public byte Opcode { get; init; }
    public DiskIoOpcode EventType => (DiskIoOpcode)Opcode;
    public DiskIoKind Kind { get; init; }
    public uint HeaderProcessId { get; init; }
    public uint HeaderThreadId { get; init; }
    public ulong? Irp { get; init; }
    public uint? IssuingThreadId { get; init; }
}

/// <summary>Documented DiskIo driver event fields; fields absent from an event schema are null.</summary>
public readonly record struct DiskIoDriverEventInfo
{
    public DateTime Timestamp { get; init; }
    public byte Version { get; init; }
    public byte Opcode { get; init; }
    public DiskIoOpcode EventType => (DiskIoOpcode)Opcode;
    public uint HeaderProcessId { get; init; }
    public uint HeaderThreadId { get; init; }
    public uint? MajorFunction { get; init; }
    public uint? MinorFunction { get; init; }
    public ulong? Routine { get; init; }
    public ulong? FileObject { get; init; }
    public ulong? Irp { get; init; }
    public uint? UniqMatchId { get; init; }
}

/// <summary>A completed operation and, when unambiguous, its matching initialization event.</summary>
public readonly record struct DiskIoMatchedOperation
{
    public DiskIoCompleteEventInfo Completion { get; init; }
    public DiskIoInitEventInfo? Initialization { get; init; }
    public TimeSpan? ObservedDuration => Initialization is { } start ? Completion.Timestamp - start.Timestamp : null;
}

/// <summary>RedirectedInit 原始酬載；Payload 僅在回呼期間有效。</summary>
public readonly ref struct DiskIoRedirectedEventInfo
{
    public DateTime Timestamp { get; init; }
    public byte Version { get; init; }
    public uint HeaderProcessId { get; init; }
    public uint HeaderThreadId { get; init; }
    public ReadOnlySpan<byte> Payload { get; init; }
}

/// <summary>Matches chronologically ordered initialization and completion events by nonzero IRP and operation kind.</summary>
public sealed class DiskIoCorrelation
{
    private readonly Dictionary<ulong, DiskIoInitEventInfo?> _pending = [];

    public int UnmatchedInitializations { get; private set; }
    public int UnmatchedCompletions { get; private set; }

    public void Add(in DiskIoInitEventInfo initialization)
    {
        if (initialization.Irp is not ulong irp || irp == 0)
        {
            UnmatchedInitializations++;
            return;
        }
        if (_pending.TryGetValue(irp, out _))
        {
            UnmatchedInitializations++;
            _pending[irp] = null;
        }
        else
        {
            _pending.Add(irp, initialization);
        }
    }

    public DiskIoMatchedOperation Complete(in DiskIoCompleteEventInfo completion)
    {
        DiskIoInitEventInfo? match = null;
        if (completion.Irp != 0 && _pending.TryGetValue(completion.Irp, out DiskIoInitEventInfo? candidate))
        {
            if (candidate is { } start && start.Kind == completion.Kind && start.Timestamp <= completion.Timestamp)
            {
                match = start;
                _pending.Remove(completion.Irp);
            }
            else if (candidate is null)
            {
                _pending.Remove(completion.Irp);
                UnmatchedInitializations++;
            }
        }
        if (match is null) UnmatchedCompletions++;
        return new DiskIoMatchedOperation { Completion = completion, Initialization = match };
    }

    public int RemainingInitializations => _pending.Count;
}
