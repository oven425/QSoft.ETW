namespace QSoft.ETW;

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
