namespace QSoft.ETW;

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
