namespace QSoft.ETW;

public interface IProcessHardFaultDataSource
{
    IReadOnlyDictionary<uint, ProcessHardFaultSeries> Processes { get; }
    long EventCount { get; }
    long ResolvedThreadCount { get; }
    long UnresolvedThreadCount { get; }
}

public sealed class ProcessHardFaultSeries(TimeGrid grid)
{
    private readonly long[] _counts = new long[grid.Count];
    private readonly double[] _bytes = new double[grid.Count];

    public TimeGrid Grid { get; } = grid;
    public IReadOnlyList<long> Counts => _counts;
    public IReadOnlyList<double> Bytes => _bytes;

    internal void Add(int bucket, uint bytes)
    {
        _counts[bucket]++;
        _bytes[bucket] += bytes;
    }
}

public sealed record ProcessHardFaultQuality(long EventCount, long ResolvedThreadCount, long UnresolvedThreadCount);

public static class ProcessHardFaultDataSourceExtensions
{
    public static IPendingResult<IProcessHardFaultDataSource> UseProcessHardFaultData(this EtlFileReader reader,
        TimeSpan? bucket = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TimeSpan width = bucket ?? TimeSpan.FromSeconds(1);
        if (width <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(bucket));
        var collector = new ProcessHardFaultDataSourceCollector(width);
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class ProcessHardFaultDataSourceCollector(TimeSpan bucket)
    : IEtlReaderPlugin, IProcessHardFaultDataSource, IPendingResult<IProcessHardFaultDataSource>
{
    private readonly ThreadProcessTimeline _threadProcesses = new();
    private DeferredTimeGrid? _deferredGrid;
    private EtlFileReader? _reader;
    private ProcessHardFaultAccumulator? _accumulator;
    private bool _completed;

    public IReadOnlyDictionary<uint, ProcessHardFaultSeries> Processes =>
        _accumulator?.Processes ?? new Dictionary<uint, ProcessHardFaultSeries>();
    public long EventCount => _accumulator?.EventCount ?? 0;
    public long ResolvedThreadCount => _accumulator?.ResolvedThreadCount ?? 0;
    public long UnresolvedThreadCount => _accumulator?.UnresolvedThreadCount ?? 0;

    public IProcessHardFaultDataSource Result => _completed
        ? this : throw new InvalidOperationException("尚未完成 ProcessFile()，無法取得程序 hard fault 資料。");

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
        reader.HardFault += OnHardFault;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.ThreadStart -= OnThreadStart;
        reader.ThreadDCStart -= OnThreadDCStart;
        reader.ThreadStop -= OnThreadStop;
        reader.HardFault -= OnHardFault;
        _reader = null;
    }

    public void Complete(EtlReadResult result)
    {
        _accumulator ??= new ProcessHardFaultAccumulator(_deferredGrid!.Require(result));
        _completed = true;
    }

    private void OnThreadStart(in ThreadStartStopEventInfo info) =>
        _threadProcesses.Start(info.ThreadId, info.ProcessId, info.Timestamp);

    private void OnThreadDCStart(in ThreadStartStopEventInfo info) =>
        _threadProcesses.Start(info.ThreadId, info.ProcessId, timestamp: null);

    private void OnThreadStop(in ThreadStartStopEventInfo info) =>
        _threadProcesses.Stop(info.ThreadId, info.Timestamp);

    private void OnHardFault(in HardFaultEventInfo data)
    {
        if (_accumulator is null && _deferredGrid!.TryGet(_reader!.Result) is { } grid)
            _accumulator = new ProcessHardFaultAccumulator(grid);
        if (_accumulator is null) return;
        uint? processId = _threadProcesses.FindProcessAt(data.ThreadId, data.Timestamp);
        _accumulator.Add(in data, processId);
    }
}

internal sealed class ProcessHardFaultAccumulator(TimeGrid grid) : IProcessHardFaultDataSource
{
    private readonly Dictionary<uint, ProcessHardFaultSeries> _processes = [];

    public IReadOnlyDictionary<uint, ProcessHardFaultSeries> Processes => _processes;
    public long EventCount { get; private set; }
    public long ResolvedThreadCount { get; private set; }
    public long UnresolvedThreadCount { get; private set; }

    public void Add(in HardFaultEventInfo data, uint? processId)
    {
        EventCount++;
        if (processId is not uint pid)
        {
            UnresolvedThreadCount++;
            return;
        }
        ResolvedThreadCount++;
        int index = grid.IndexOf(data.Timestamp);
        if (index < 0) return;
        if (!_processes.TryGetValue(pid, out ProcessHardFaultSeries? series))
            _processes.Add(pid, series = new ProcessHardFaultSeries(grid));
        series.Add(index, data.ByteCount);
    }
}
