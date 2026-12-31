namespace QSoft.ETW;

public interface IProcessDiskIoDataSource
{
    IReadOnlyDictionary<uint, ProcessDiskIoSeries> Processes { get; }
    long ReadWriteCompletionCount { get; }
    long ResolvedIssuingThreadCount { get; }
    long MissingIssuingThreadIdCount { get; }
    long UnresolvedIssuingThreadCount { get; }
    long MissingTransferSizeCount { get; }
}

public sealed class ProcessDiskIoSeries(TimeGrid grid)
{
    private readonly double[] _readBytes = new double[grid.Count];
    private readonly double[] _writeBytes = new double[grid.Count];

    public TimeGrid Grid { get; } = grid;
    public IReadOnlyList<double> ReadBytes => _readBytes;
    public IReadOnlyList<double> WriteBytes => _writeBytes;

    internal void Add(int bucket, DiskIoKind kind, uint bytes) =>
        (kind == DiskIoKind.Read ? _readBytes : _writeBytes)[bucket] += bytes;
}

public sealed record ProcessDiskIoQuality(
    long ReadWriteCompletionCount,
    long ResolvedIssuingThreadCount,
    long MissingIssuingThreadIdCount,
    long UnresolvedIssuingThreadCount,
    long MissingTransferSizeCount);

public static class ProcessDiskIoDataSourceExtensions
{
    public static IPendingResult<IProcessDiskIoDataSource> UseProcessDiskIoData(this EtlFileReader reader,
        TimeSpan? bucket = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TimeSpan width = bucket ?? TimeSpan.FromSeconds(1);
        if (width <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(bucket));
        var collector = new ProcessDiskIoDataSourceCollector(width);
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class ProcessDiskIoDataSourceCollector(TimeSpan bucket)
    : IEtlReaderPlugin, IProcessDiskIoDataSource, IPendingResult<IProcessDiskIoDataSource>
{
    private readonly ThreadProcessTimeline _threadProcesses = new();
    private DeferredTimeGrid? _deferredGrid;
    private EtlFileReader? _reader;
    private ProcessDiskIoAccumulator? _accumulator;
    private bool _completed;

    public IReadOnlyDictionary<uint, ProcessDiskIoSeries> Processes =>
        _accumulator?.Processes ?? new Dictionary<uint, ProcessDiskIoSeries>();
    public long ReadWriteCompletionCount => _accumulator?.ReadWriteCompletionCount ?? 0;
    public long ResolvedIssuingThreadCount => _accumulator?.ResolvedIssuingThreadCount ?? 0;
    public long MissingIssuingThreadIdCount => _accumulator?.MissingIssuingThreadIdCount ?? 0;
    public long UnresolvedIssuingThreadCount => _accumulator?.UnresolvedIssuingThreadCount ?? 0;
    public long MissingTransferSizeCount => _accumulator?.MissingTransferSizeCount ?? 0;

    public IProcessDiskIoDataSource Result => _completed
        ? this : throw new InvalidOperationException("尚未完成 ProcessFile()，無法取得磁碟程序 I/O 資料。");

    public void Attach(EtlFileReader reader)
    {
        _deferredGrid = new DeferredTimeGrid(bucket);
        _reader = reader;
        _accumulator = null;
        _threadProcesses.Clear();
        _completed = false;
        reader.ThreadStart += OnThreadStart;
        reader.ThreadDCStart += OnThreadDCStart;
        reader.ThreadStop += OnThreadStop;
        reader.DiskIoOperation += OnOperation;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.ThreadStart -= OnThreadStart;
        reader.ThreadDCStart -= OnThreadDCStart;
        reader.ThreadStop -= OnThreadStop;
        reader.DiskIoOperation -= OnOperation;
        _reader = null;
    }

    public void Complete(EtlReadResult result)
    {
        _accumulator ??= new ProcessDiskIoAccumulator(_deferredGrid!.Require(result));
        _completed = true;
    }

    private void OnThreadStart(in ThreadStartStopEventInfo info) => StartThread(info.ThreadId, info.ProcessId, info.Timestamp);

    private void OnThreadDCStart(in ThreadStartStopEventInfo info) =>
        StartThread(info.ThreadId, info.ProcessId, timestamp: null);

    private void StartThread(uint threadId, uint processId, DateTime? timestamp) =>
        _threadProcesses.Start(threadId, processId, timestamp);

    private void OnThreadStop(in ThreadStartStopEventInfo info)
    {
        _threadProcesses.Stop(info.ThreadId, info.Timestamp);
    }

    private void OnOperation(in DiskIoMatchedOperation operation)
    {
        if (_accumulator is null && _deferredGrid!.TryGet(_reader!.Result) is { } grid)
            _accumulator = new ProcessDiskIoAccumulator(grid);
        if (_accumulator is null) return;

        DiskIoCompleteEventInfo completion = operation.Completion;
        if (completion.Kind is not (DiskIoKind.Read or DiskIoKind.Write)) return;
        uint? processId = completion.IssuingThreadId is uint threadId
            ? _threadProcesses.FindProcessAt(threadId, completion.Timestamp)
            : null;
        _accumulator.Add(completion, processId);
    }
}

internal sealed class ThreadProcessTimeline
{
    private readonly Dictionary<uint, List<ThreadProcessLifetime>> _lifetimes = [];

    public void Clear() => _lifetimes.Clear();

    public void Start(uint threadId, uint processId, DateTime? timestamp)
    {
        if (!_lifetimes.TryGetValue(threadId, out List<ThreadProcessLifetime>? lifetimes))
            _lifetimes.Add(threadId, lifetimes = []);
        lifetimes.Add(new(processId, timestamp));
    }

    public void Stop(uint threadId, DateTime timestamp)
    {
        if (!_lifetimes.TryGetValue(threadId, out List<ThreadProcessLifetime>? lifetimes))
            return;
        for (int i = lifetimes.Count - 1; i >= 0; i--)
        {
            if (lifetimes[i].EndTime is null &&
                (lifetimes[i].StartTime is null || lifetimes[i].StartTime <= timestamp))
            {
                lifetimes[i].EndTime = timestamp;
                return;
            }
        }
    }

    public uint? FindProcessAt(uint threadId, DateTime timestamp)
    {
        if (!_lifetimes.TryGetValue(threadId, out List<ThreadProcessLifetime>? lifetimes))
            return null;
        for (int i = lifetimes.Count - 1; i >= 0; i--)
        {
            ThreadProcessLifetime lifetime = lifetimes[i];
            if ((lifetime.StartTime is null || lifetime.StartTime <= timestamp) &&
                (lifetime.EndTime is null || timestamp < lifetime.EndTime))
                return lifetime.ProcessId;
        }
        return null;
    }

    private sealed class ThreadProcessLifetime(uint processId, DateTime? startTime)
    {
        public uint ProcessId { get; } = processId;
        public DateTime? StartTime { get; } = startTime;
        public DateTime? EndTime { get; set; }
    }
}

internal sealed class ProcessDiskIoAccumulator(TimeGrid grid) : IProcessDiskIoDataSource
{
    private readonly Dictionary<uint, ProcessDiskIoSeries> _processes = [];

    public IReadOnlyDictionary<uint, ProcessDiskIoSeries> Processes => _processes;
    public long ReadWriteCompletionCount { get; private set; }
    public long ResolvedIssuingThreadCount { get; private set; }
    public long MissingIssuingThreadIdCount { get; private set; }
    public long UnresolvedIssuingThreadCount { get; private set; }
    public long MissingTransferSizeCount { get; private set; }

    public void Add(in DiskIoCompleteEventInfo completion, uint? processId)
    {
        ReadWriteCompletionCount++;
        if (completion.IssuingThreadId is null)
        {
            MissingIssuingThreadIdCount++;
            return;
        }
        if (processId is not uint pid)
        {
            UnresolvedIssuingThreadCount++;
            return;
        }
        ResolvedIssuingThreadCount++;
        if (completion.TransferSizeValue is not uint bytes)
        {
            MissingTransferSizeCount++;
            return;
        }

        int index = grid.IndexOf(completion.Timestamp);
        if (index < 0) return;
        if (!_processes.TryGetValue(pid, out ProcessDiskIoSeries? series))
            _processes.Add(pid, series = new ProcessDiskIoSeries(grid));
        series.Add(index, completion.Kind, bytes);
    }
}
