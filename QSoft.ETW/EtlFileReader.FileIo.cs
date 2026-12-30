namespace QSoft.ETW;

public sealed partial class EtlFileReader
{
    private FileIoCorrelation? _fileIoCorrelation;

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

    partial void ResetFileIo() => _fileIoCorrelation = null;

    partial void StartFileIo()
    {
        if (FileIO is not null || FileIoOperation is not null || FileIoName is not null || FileIoCreate is not null ||
            FileIoSimpleOp is not null || FileIoReadWrite is not null || FileIoInfo is not null ||
            FileIoDirectory is not null || FileIoOperationEnd is not null)
            _fileIoCorrelation = new FileIoCorrelation();
    }

    partial void CompleteFileIo()
    {
        if (_fileIoCorrelation is { } fileCorrelation)
        {
            _readResult!.UnmatchedFileIoInitializations = fileCorrelation.UnmatchedInitializations + fileCorrelation.RemainingInitializations;
            _readResult.UnmatchedFileIoCompletions = fileCorrelation.UnmatchedCompletions;
        }
    }

    unsafe partial void DispatchFileIo(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (_fileIoCorrelation is null)
            return;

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
}

public sealed partial class EtlReadResult
{
    /// <summary>有訂閱 FileIO、FileIoOperation 或強型別 FileIO 回呼時統計，包括結束時仍未配對的開始事件。</summary>
    public int UnmatchedFileIoInitializations { get; internal set; }
    /// <summary>有訂閱 FileIO、FileIoOperation 或強型別 FileIO 回呼時統計。</summary>
    public int UnmatchedFileIoCompletions { get; internal set; }
}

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

internal sealed class FileIoEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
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

/// <summary>A completed FileIO operation with its observed duration.</summary>
public readonly record struct FileIoMatchedOperation(FileIOEventInfo Start, FileIOEventInfo End)
{
    public TimeSpan Duration => End.Timestamp - Start.Timestamp;
}

/// <summary>The enriched event and, for an unambiguous end, its completed operation.</summary>
public readonly record struct FileIoCorrelationResult(FileIOEventInfo Event, FileIoMatchedOperation? Operation);

/// <summary>
/// Correlates FileIO events in timestamp order. Missing, ambiguous, or out-of-order evidence
/// is not inferred; this stateful instance is intended for one trace and one caller.
/// </summary>
public sealed class FileIoCorrelation
{
    private sealed class Pending(FileIOEventInfo start, long? objectGeneration, long nameVersion)
    {
        public FileIOEventInfo Start { get; } = start;
        public long? ObjectGeneration { get; } = objectGeneration;
        public long NameVersion { get; } = nameVersion;
        public int Count { get; set; } = 1;
        public bool Ambiguous { get; set; }
    }

    private sealed class Creating(bool hadObject)
    {
        public bool HadObject { get; } = hadObject;
        public bool PossiblySucceeded { get; set; }
        public int Count { get; set; }
    }

    private readonly record struct ObjectName(string? Name, long Generation);
    private readonly Dictionary<ulong, Pending> _pending = [];
    // Null values represent a conflicting name, rather than an absent entry.
    private readonly Dictionary<ulong, string?> _keys = [];
    private readonly Dictionary<ulong, ObjectName> _objects = [];
    private readonly Dictionary<ulong, Creating> _creating = [];
    private DateTime? _lastTimestamp;
    private long _generation;
    private long _nameVersion;

    /// <summary>Starts conclusively unmatched, including all starts with ambiguous IRPs.</summary>
    public int UnmatchedInitializations { get; private set; }
    /// <summary>Ends that did not produce a match.</summary>
    public int UnmatchedCompletions { get; private set; }
    /// <summary>Pending unambiguous starts; excludes starts already counted as unmatched.</summary>
    public int RemainingInitializations => _pending.Values.Count(p => !p.Ambiguous);

    public FileIoCorrelationResult Add(in FileIOEventInfo data)
    {
        // A late record could invalidate any subsequent identity or lifecycle decision.
        if (_lastTimestamp is { } last && data.Timestamp < last)
        {
            UnmatchedInitializations += _pending.Values.Count(p => !p.Ambiguous);
            if (IsStart(data.Opcode)) UnmatchedInitializations++;
            if (data.Opcode == 76) UnmatchedCompletions++;
            _pending.Clear();
            _keys.Clear();
            _objects.Clear();
            _creating.Clear();
            return new(data with { ResolvedFileName = null }, null);
        }
        _lastTimestamp = data.Timestamp;

        byte opcode = data.Opcode;
        if (opcode is 0 or 32 or 36)
        {
            if (Nonzero(data.FileObjectValue) is { } key && !string.IsNullOrEmpty(data.FileName))
            {
                if (_keys.TryGetValue(key, out string? previous) && previous != data.FileName)
                    _keys[key] = null;
                else if (!_keys.ContainsKey(key))
                    _keys.Add(key, data.FileName);
            }
            string? name = Nonzero(data.FileObjectValue) is { } nameKey && _keys.TryGetValue(nameKey, out string? mapped)
                ? mapped : null;
            return new(data with { ResolvedFileName = name }, null);
        }
        if (opcode == 35)
        {
            string? name = null;
            if (Nonzero(data.FileObjectValue) is { } key)
            {
                _keys.Remove(key, out name);
            }
            return new(data with { ResolvedFileName = name }, null);
        }
        if (opcode != 76 && !IsStart(opcode))
            return new(data with { ResolvedFileName = null }, null);

        if (opcode == 64 && Nonzero(data.FileObjectValue) is { } createObject)
        {
            if (!_creating.TryGetValue(createObject, out Creating? creating))
                _creating.Add(createObject, creating = new Creating(_objects.ContainsKey(createObject)));
            if (creating.Count > 0 || creating.HadObject)
                _objects[createObject] = new(null, ++_generation);
            if (creating.Count < int.MaxValue) creating.Count++;
        }
        FileIOEventInfo enriched = data with { ResolvedFileName = opcode == 64 ? null : Resolve(data) };
        if (IsStart(opcode))
        {
            if (Nonzero(data.IrpValue) is { } irp)
            {
                if (_pending.TryGetValue(irp, out Pending? existing))
                {
                    UnmatchedInitializations += existing.Ambiguous ? 1 : 2;
                    if (!existing.Ambiguous && existing.Start.Opcode == 71) InvalidateRename(existing.Start);
                    if (opcode == 71) InvalidateRename(data);
                    existing.Ambiguous = true;
                    if (existing.Count < int.MaxValue) existing.Count++;
                }
                else
                {
                    long? generation = Nonzero(data.FileObjectValue) is { } obj && _objects.TryGetValue(obj, out ObjectName entry)
                        ? entry.Generation : null;
                    _pending.Add(irp, new Pending(enriched, generation, _nameVersion));
                }
            }
            else
            {
                UnmatchedInitializations++;
                if (opcode == 71) InvalidateRename(data);
            }
            return new(enriched, null);
        }

        if (Nonzero(data.IrpValue) is not { } endIrp || !_pending.TryGetValue(endIrp, out Pending? pending))
        {
            UnmatchedCompletions++;
            return new(enriched, null);
        }
        if (pending.Ambiguous)
        {
            // int.MaxValue is a permanent ambiguity rather than a potentially unsafe wraparound.
            if (pending.Count != int.MaxValue && --pending.Count == 0) _pending.Remove(endIrp);
            UnmatchedCompletions++;
            return new(enriched, null);
        }
        _pending.Remove(endIrp);
        FileIOEventInfo start = pending.Start;
        bool succeeded = data.NtStatus is { } status && (status & 0x80000000u) == 0;
        if (start.Opcode == 64 && Nonzero(start.FileObjectValue) is { } created && _creating.TryGetValue(created, out Creating? completedCreate))
        {
            completedCreate.PossiblySucceeded |= succeeded || data.NtStatus is null;
            if (data.NtStatus is null && !_objects.ContainsKey(created))
                _objects[created] = new(null, ++_generation);
            if (completedCreate.Count != int.MaxValue && --completedCreate.Count == 0)
            {
                _creating.Remove(created);
                if (!completedCreate.HadObject && !completedCreate.PossiblySucceeded) _objects.Remove(created);
            }
        }
        if (start.Opcode == 71 && (succeeded || data.NtStatus is null))
        {
            InvalidateRename(start);
            enriched = enriched with { ResolvedFileName = null };
        }
        if (succeeded && Nonzero(start.FileObjectValue) is { } fileObject)
        {
            if (start.Opcode == 64)
            {
                string? path = pending.NameVersion == _nameVersion && !string.IsNullOrEmpty(start.OpenPath)
                    ? start.OpenPath : null;
                if (_objects.TryGetValue(fileObject, out ObjectName old) && old.Name != path)
                    path = null;
                _objects[fileObject] = new(path, ++_generation);
            }
            else if (start.Opcode == 66 && pending.ObjectGeneration is { } generation &&
                     !_creating.ContainsKey(fileObject) && _objects.TryGetValue(fileObject, out ObjectName current) &&
                     current.Generation == generation)
            {
                _objects.Remove(fileObject);
            }
        }
        return new(enriched, new FileIoMatchedOperation(start, enriched));
    }

    private void InvalidateRename(in FileIOEventInfo start)
    {
        _nameVersion++;
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Nonzero(start.FileKey) is { } key && _keys.TryGetValue(key, out string? keyName) && keyName is not null)
            paths.Add(keyName);
        if (Nonzero(start.FileObjectValue) is { } obj && _objects.TryGetValue(obj, out ObjectName objectName) && objectName.Name is not null)
            paths.Add(objectName.Name);

        // Without any known old path, aliases cannot be identified safely.
        foreach (ulong keyId in _keys.Where(pair => paths.Count == 0 || pair.Value is not null && paths.Contains(pair.Value))
                     .Select(pair => pair.Key).ToArray())
            _keys.Remove(keyId);
        foreach (ulong objectId in _objects.Where(pair => paths.Count == 0 || pair.Value.Name is not null && paths.Contains(pair.Value.Name))
                     .Select(pair => pair.Key).ToArray())
            _objects[objectId] = new(null, ++_generation);
        if (Nonzero(start.FileKey) is { } renamedKey) _keys.Remove(renamedKey);
        if (Nonzero(start.FileObjectValue) is { } renamedObject && _objects.ContainsKey(renamedObject))
            _objects[renamedObject] = new(null, ++_generation);
    }

    private string? Resolve(in FileIOEventInfo data)
    {
        bool hasKey = Nonzero(data.FileKey) is { } key && _keys.TryGetValue(key, out _);
        bool hasObject = Nonzero(data.FileObjectValue) is { } obj && _objects.TryGetValue(obj, out _);
        string? keyName = hasKey ? _keys[data.FileKey!.Value] : null;
        string? objectName = hasObject ? _objects[data.FileObjectValue!.Value].Name : null;
        if ((hasKey && keyName is null) || (hasObject && objectName is null)) return null;
        if (hasKey && hasObject && keyName != objectName) return null;
        return keyName ?? objectName;
    }

    private static ulong? Nonzero(ulong? value) => value is > 0 ? value : null;
    private static bool IsStart(byte opcode) => opcode is >= 64 and <= 75 or 77;
}
