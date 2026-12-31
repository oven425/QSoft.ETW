namespace QSoft.ETW;

/// <summary>依已觀察的 ISR/DPC 事件串流彙整的處理器時間格線。</summary>
public interface IInterruptSeriesDataSource
{
    TimeGrid Grid { get; }
    IReadOnlyDictionary<byte, InterruptProcessorSeries> Processors { get; }
    long IsrEvents { get; }
    long DpcEvents { get; }
}

public static class InterruptSeriesDataSourceExtensions
{
    /// <summary>不保留個別區間，直接彙整 ISR/DPC 事件；需在讀檔前註冊。</summary>
    public static IPendingResult<IInterruptSeriesDataSource> UseInterruptSeriesData(
        this EtlFileReader reader, TimeSpan? bucket = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TimeSpan width = bucket ?? TimeSpan.FromSeconds(1);
        if (width <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(bucket));
        var collector = new InterruptSeriesDataSourceCollector(width);
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class InterruptSeriesDataSourceCollector(TimeSpan bucket) : IEtlReaderPlugin, IPendingResult<IInterruptSeriesDataSource>
{
    private EtlFileReader? _reader;
    private StreamingInterruptSeriesAccumulator? _accumulator;
    private string? _error;
    private bool _completed;

    public IInterruptSeriesDataSource Result => _completed && _accumulator is not null
        ? _accumulator
        : throw new InvalidOperationException("尚未完成 ProcessFile()，無法取得中斷時間格線資料。");

    public void Attach(EtlFileReader reader)
    {
        _reader = reader;
        _accumulator = null;
        _error = null;
        _completed = false;
        reader.PerfInfoISR += OnIsr;
        reader.PerfInfoDPC += OnDpc;
        reader.PerfInfoThreadedDPC += OnThreadedDpc;
        reader.PerfInfoTimerDPC += OnTimerDpc;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.PerfInfoISR -= OnIsr;
        reader.PerfInfoDPC -= OnDpc;
        reader.PerfInfoThreadedDPC -= OnThreadedDpc;
        reader.PerfInfoTimerDPC -= OnTimerDpc;
        _reader = null;
    }

    public void Complete(EtlReadResult result)
    {
        EnsureAccumulator(result);
        if (_error is not null)
            throw new InvalidOperationException(_error);
        _completed = true;
    }

    private void EnsureAccumulator(EtlReadResult result)
    {
        if (_accumulator is not null || _error is not null)
            return;
        try
        {
            _accumulator = new StreamingInterruptSeriesAccumulator(TimeGrid.FromResult(result, bucket));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _error = $"無法建立中斷時間格線：{ex.Message}";
        }
    }

    private StreamingInterruptSeriesAccumulator? GetAccumulator()
    {
        EnsureAccumulator(_reader!.Result);
        return _accumulator;
    }

    private void OnIsr(in InterruptEventInfo data) => GetAccumulator()?.AddIsr(data);
    private void OnDpc(in DpcEventInfo data) => GetAccumulator()?.AddDpc(data, EtlDeferredProcedureCallType.Normal);
    private void OnThreadedDpc(in DpcEventInfo data) => GetAccumulator()?.AddDpc(data, EtlDeferredProcedureCallType.ThreadedDpc);
    private void OnTimerDpc(in DpcEventInfo data) => GetAccumulator()?.AddDpc(data, EtlDeferredProcedureCallType.Timer);
}

internal sealed class StreamingInterruptSeriesAccumulator(TimeGrid grid) : IInterruptSeriesDataSource
{
    private readonly InterruptSeriesAccumulator _series = new(grid);

    public TimeGrid Grid => grid;
    public IReadOnlyDictionary<byte, InterruptProcessorSeries> Processors => _series.Processors;
    public long IsrEvents { get; private set; }
    public long DpcEvents { get; private set; }

    public void AddIsr(InterruptEventInfo data)
    {
        DateTime start = InterruptIntervalTiming.GetStartTime(data.ElapsedTimeMSec, data.InitialTimestamp, data.Timestamp);
        _series.AddIsr(data.ProcessorNumber, start, data.Timestamp);
        IsrEvents = checked(IsrEvents + 1);
    }

    public void AddDpc(DpcEventInfo data, EtlDeferredProcedureCallType type)
    {
        DateTime start = InterruptIntervalTiming.GetStartTime(data.ElapsedTimeMSec, data.InitialTimestamp, data.Timestamp);
        _series.AddDpc(data.ProcessorNumber, start, data.Timestamp, type);
        DpcEvents = checked(DpcEvents + 1);
    }
}
