namespace QSoft.ETW;

/// <summary>依 hard fault 完成時間分組的資料；執行緒識別碼不等於程序識別碼。</summary>
public interface IHardFaultDataSource
{
    TimeGrid Grid { get; }
    IReadOnlyList<long> Counts { get; }
    IReadOnlyList<double> Bytes { get; }
    IReadOnlyDictionary<uint, HardFaultThreadSeries> Threads { get; }
    HistogramSeries Latency { get; }
    long EventCount { get; }
    long MissingLatencyCount { get; }
    long InvalidLatencyCount { get; }
}

public sealed class HardFaultThreadSeries
{
    internal HardFaultThreadSeries(int count)
    {
        CountValues = new long[count];
        ByteValues = new double[count];
    }

    internal long[] CountValues { get; }
    internal double[] ByteValues { get; }
    public IReadOnlyList<long> Counts => CountValues;
    public IReadOnlyList<double> Bytes => ByteValues;
}

public static class HardFaultDataSourceExtensions
{
    /// <summary>擷取需 MEMORY_HARD_FAULTS；Result 在讀檔完成後可用。</summary>
    public static IPendingResult<IHardFaultDataSource> UseHardFaultData(this EtlFileReader reader, TimeSpan? bucket = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TimeSpan width = bucket ?? TimeSpan.FromSeconds(1);
        if (width <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(bucket));
        var collector = new HardFaultDataSourceCollector(width);
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class HardFaultDataSourceCollector(TimeSpan bucket) : IEtlReaderPlugin, IPendingResult<IHardFaultDataSource>
{
    private DeferredTimeGrid? _grid;
    private EtlFileReader? _reader;
    private HardFaultAccumulator? _accumulator;
    private bool _completed;

    public IHardFaultDataSource Result => _completed && _accumulator is not null
        ? _accumulator : throw new InvalidOperationException("尚未完成 ProcessFile()，無法取得 hard fault 資料。");

    public void Attach(EtlFileReader reader)
    {
        _grid = new DeferredTimeGrid(bucket);
        _reader = reader;
        _accumulator = null;
        _completed = false;
        reader.HardFault += OnHardFault;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.HardFault -= OnHardFault;
        _reader = null;
    }

    public void Complete(EtlReadResult result)
    {
        _accumulator ??= new HardFaultAccumulator(_grid!.Require(result));
        _completed = true;
    }

    private void OnHardFault(in HardFaultEventInfo data)
    {
        if (_accumulator is null && _grid!.TryGet(_reader!.Result) is { } grid)
            _accumulator = new HardFaultAccumulator(grid);
        _accumulator?.Add(in data);
    }
}

internal sealed class HardFaultAccumulator : IHardFaultDataSource
{
    private readonly long[] _counts;
    private readonly double[] _bytes;
    private readonly Dictionary<uint, HardFaultThreadSeries> _threads = [];

    public HardFaultAccumulator(TimeGrid grid)
    {
        Grid = grid;
        _counts = new long[grid.Count];
        _bytes = new double[grid.Count];
        Latency = new HistogramSeries(grid);
    }

    public TimeGrid Grid { get; }
    public IReadOnlyList<long> Counts => _counts;
    public IReadOnlyList<double> Bytes => _bytes;
    public IReadOnlyDictionary<uint, HardFaultThreadSeries> Threads => _threads;
    public HistogramSeries Latency { get; }
    public long EventCount { get; private set; }
    public long MissingLatencyCount { get; private set; }
    public long InvalidLatencyCount { get; private set; }

    public void Add(in HardFaultEventInfo data)
    {
        EventCount++;
        int index = Grid.IndexOf(data.Timestamp);
        if (index < 0) return;
        _counts[index]++;
        _bytes[index] += data.ByteCount;
        if (!_threads.TryGetValue(data.ThreadId, out var thread))
            _threads.Add(data.ThreadId, thread = new HardFaultThreadSeries(Grid.Count));
        thread.CountValues[index]++;
        thread.ByteValues[index] += data.ByteCount;
        if (data.ElapsedTimeMSec is not double latency)
            MissingLatencyCount++;
        else if (!double.IsFinite(latency) || latency < 0 || latency > double.MaxValue / 1000)
            InvalidLatencyCount++;
        else
            Latency.Add(index, latency * 1000);
    }
}
