namespace QSoft.ETW;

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
