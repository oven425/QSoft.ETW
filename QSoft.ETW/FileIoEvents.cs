namespace QSoft.ETW;

/// <summary>FileIO 事件標頭；PID/TID 是標頭值，不一定是操作的發起者。</summary>
public readonly record struct FileIoEventHeader(DateTime Timestamp, ushort EventId, byte Version, byte Opcode, uint ProcessId, uint ThreadId)
{
    public FileIoOpcode EventType => (FileIoOpcode)Opcode;

    internal static FileIoEventHeader From(in FileIOEventInfo e) =>
        new(e.Timestamp, e.EventId, e.Version, e.Opcode, e.ProcessId, e.ThreadId);
}

/// <summary>Name、FileCreate、FileDelete、FileRundown；FileName 可能缺失。</summary>
public sealed record FileIoNameEventInfo(FileIoEventHeader Header, ulong? FileObject, string? FileName)
{
    public static bool TryCreate(in FileIOEventInfo e, out FileIoNameEventInfo? result)
    {
        if (e.Opcode is not (0 or 32 or 35 or 36) || e.Fields is null) { result = null; return false; }
        e.Fields.TryGetValue("FileName", out string? name);
        result = new(FileIoEventHeader.From(in e), e.FileObjectValue, name);
        return true;
    }
}

/// <summary>Create/Open 請求；OpenPath 是請求中的路徑，不代表操作成功。</summary>
public sealed record FileIoCreateEventInfo(FileIoEventHeader Header, ulong? Irp, uint? OperationThreadId,
    ulong? FileObject, uint? CreateOptions, uint? FileAttributes, uint? ShareAccess, string? OpenPath)
{
    public static bool TryCreate(in FileIOEventInfo e, out FileIoCreateEventInfo? result)
    {
        if (e.Opcode != 64) { result = null; return false; }
        result = new(FileIoEventHeader.From(in e), e.IrpValue, e.OperationThreadId, e.FileObjectValue,
            e.CreateOptions, e.FileAttributes, e.ShareAccess, e.OpenPath);
        return true;
    }
}

/// <summary>Cleanup、Close、Flush 請求。</summary>
public readonly record struct FileIoSimpleOpEventInfo(FileIoEventHeader Header, ulong? Irp, uint? OperationThreadId,
    ulong? FileObject, ulong? FileKey)
{
    public static bool TryCreate(in FileIOEventInfo e, out FileIoSimpleOpEventInfo result)
    {
        if (e.Opcode is not (65 or 66 or 73)) { result = default; return false; }
        result = new(FileIoEventHeader.From(in e), e.IrpValue, e.OperationThreadId, e.FileObjectValue, e.FileKey);
        return true;
    }
}

/// <summary>Read/Write 請求；IoSize 是要求量，不一定是實際完成量。</summary>
public readonly record struct FileIoReadWriteEventInfo(FileIoEventHeader Header, ulong? Offset, ulong? Irp,
    uint? OperationThreadId, ulong? FileObject, ulong? FileKey, uint? IoSize, uint? IoFlags)
{
    public static bool TryCreate(in FileIOEventInfo e, out FileIoReadWriteEventInfo result)
    {
        if (e.Opcode is not (67 or 68)) { result = default; return false; }
        result = new(FileIoEventHeader.From(in e), e.Offset, e.IrpValue, e.OperationThreadId,
            e.FileObjectValue, e.FileKey, e.IoSize, e.IoFlags);
        return true;
    }
}

/// <summary>SetInfo、Delete、Rename、QueryInfo、FSControl 請求。</summary>
public readonly record struct FileIoInfoEventInfo(FileIoEventHeader Header, ulong? Irp, uint? OperationThreadId,
    ulong? FileObject, ulong? FileKey, ulong? ExtraInfo, uint? InfoClass)
{
    public static bool TryCreate(in FileIOEventInfo e, out FileIoInfoEventInfo result)
    {
        if (e.Opcode is not (69 or 70 or 71 or 74 or 75)) { result = default; return false; }
        result = new(FileIoEventHeader.From(in e), e.IrpValue, e.OperationThreadId,
            e.FileObjectValue, e.FileKey, e.ExtraInfo, e.InfoClass);
        return true;
    }
}

/// <summary>目錄列舉或通知；Pattern 是搜尋樣式，不是完整路徑。</summary>
public sealed record FileIoDirectoryEventInfo(FileIoEventHeader Header, ulong? Irp, uint? OperationThreadId,
    ulong? FileObject, ulong? FileKey, uint? Length, uint? InfoClass, uint? FileIndex, string? Pattern)
{
    public static bool TryCreate(in FileIOEventInfo e, out FileIoDirectoryEventInfo? result)
    {
        if (e.Opcode is not (72 or 77)) { result = null; return false; }
        result = new(FileIoEventHeader.From(in e), e.IrpValue, e.OperationThreadId,
            e.FileObjectValue, e.FileKey, e.DirectoryLength, e.InfoClass, e.FileIndex, e.DirectoryPattern);
        return true;
    }
}

/// <summary>OperationEnd；ExtraInfo 的意義取決於原始操作。</summary>
public readonly record struct FileIoOperationEndEventInfo(FileIoEventHeader Header, ulong? Irp, ulong? ExtraInfo, uint? NtStatus)
{
    public static bool TryCreate(in FileIOEventInfo e, out FileIoOperationEndEventInfo result)
    {
        if (e.Opcode != 76) { result = default; return false; }
        result = new(FileIoEventHeader.From(in e), e.IrpValue, e.ExtraInfo, e.NtStatus);
        return true;
    }
}
