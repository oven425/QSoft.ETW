namespace QSoft.ETW;

/// <summary>依處理器與時間格線彙整的 DeliveredFrequency 原始百分比。</summary>
/// <remarks>低頻率不必然表示節流；重疊的來源區間可能重複計入時間。</remarks>
public sealed class ProcessorPerformanceSeries
{
    internal ProcessorPerformanceSeries(TimeGrid grid)
    {
        FrequencyPercentSeconds = new double[grid.Count];
        ObservedSeconds = new double[grid.Count];
    }

    public double[] FrequencyPercentSeconds { get; }
    public double[] ObservedSeconds { get; }
    public double? MeanFrequencyPercent(int index) =>
        ObservedSeconds[index] > 0 ? FrequencyPercentSeconds[index] / ObservedSeconds[index] : null;
}

public interface IProcessorPerformanceDataSource
{
    TimeGrid Grid { get; }
    IReadOnlyDictionary<(ushort Group, uint Number), ProcessorPerformanceSeries> Processors { get; }
    long EventCount { get; }
    long InvalidDurationCount { get; }
}

public static class ProcessorPerformanceDataSourceExtensions
{
    /// <summary>需 WithSystemPowerMonitoring(includeProcessorDeliveredFrequency: true)。</summary>
    public static IPendingResult<IProcessorPerformanceDataSource> UseProcessorPerformanceData(
        this EtlFileReader reader, TimeSpan? bucket = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TimeSpan width = bucket ?? TimeSpan.FromSeconds(1);
        if (width <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(bucket));
        var collector = new ProcessorPerformanceDataSourceCollector(width);
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class ProcessorPerformanceDataSourceCollector(TimeSpan bucket)
    : IEtlReaderPlugin, IPendingResult<IProcessorPerformanceDataSource>
{
    private DeferredTimeGrid? _grid;
    private EtlFileReader? _reader;
    private ProcessorPerformanceAccumulator? _accumulator;
    private bool _completed;
    public IProcessorPerformanceDataSource Result => _completed && _accumulator is not null
        ? _accumulator : throw new InvalidOperationException("尚未完成 ProcessFile()，無法取得處理器效能資料。");

    public void Attach(EtlFileReader reader)
    {
        _grid = new(bucket); _reader = reader; _accumulator = null; _completed = false;
        reader.ProcessorDeliveredPerformance += OnEvent;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.ProcessorDeliveredPerformance -= OnEvent;
        _reader = null;
    }

    public void Complete(EtlReadResult result)
    {
        _accumulator ??= new ProcessorPerformanceAccumulator(_grid!.Require(result));
        _completed = true;
    }

    private void OnEvent(in ProcessorDeliveredPerformanceEventInfo data)
    {
        if (_accumulator is null && _grid!.TryGet(_reader!.Result) is { } grid)
            _accumulator = new ProcessorPerformanceAccumulator(grid);
        _accumulator?.Add(in data);
    }
}

internal sealed class ProcessorPerformanceAccumulator(TimeGrid grid) : IProcessorPerformanceDataSource
{
    private readonly Dictionary<(ushort Group, uint Number), ProcessorPerformanceSeries> _processors = [];
    public TimeGrid Grid { get; } = grid;
    public IReadOnlyDictionary<(ushort Group, uint Number), ProcessorPerformanceSeries> Processors => _processors;
    public long EventCount { get; private set; }
    public long InvalidDurationCount { get; private set; }

    public void Add(in ProcessorDeliveredPerformanceEventInfo data)
    {
        EventCount++;
        DateTime end = data.Timestamp.Kind == DateTimeKind.Local ? data.Timestamp.ToUniversalTime() : data.Timestamp;
        long ticks = (long)data.DurationInUs * 10;
        if (ticks == 0 || ticks > end.Ticks)
        {
            InvalidDurationCount++;
            return;
        }
        DateTime start = end.AddTicks(-ticks);
        if (data.Timestamp.Kind == DateTimeKind.Local)
            start = start.ToLocalTime();
        var key = (data.Group, data.Number);
        if (!_processors.TryGetValue(key, out ProcessorPerformanceSeries? series))
            _processors.Add(key, series = new ProcessorPerformanceSeries(Grid));
        double frequency = data.DeliveredFrequency;
        Grid.SpreadInterval(start, data.Timestamp, (index, overlap) =>
        {
            double seconds = overlap.TotalSeconds;
            series.ObservedSeconds[index] += seconds;
            series.FrequencyPercentSeconds[index] += frequency * seconds;
        });
    }
}
