namespace QSoft.ETW;

/// <summary>單一處理器觀察到的 ISR 與各類 DPC 區間。</summary>
/// <remarks>這些是區間時間總和，重疊區間可能重複計算，不可直接相加當作 CPU 使用率。</remarks>
public sealed class InterruptProcessorSeries
{
    internal InterruptProcessorSeries(byte processor, TimeGrid grid)
    {
        Processor = processor;
        IsrSeconds = new TimeSeries(grid);
        DpcSeconds = Enum.GetValues<EtlDeferredProcedureCallType>()
            .ToDictionary(type => type, _ => new TimeSeries(grid));
        LongDpcCompletions = new long[grid.Count];
    }

    public byte Processor { get; }
    public TimeSeries IsrSeconds { get; }
    public IReadOnlyDictionary<EtlDeferredProcedureCallType, TimeSeries> DpcSeconds { get; }
    /// <summary>依完成時間統計超過 100 微秒的 DPC；不是每格中持續超過門檻的區間數。</summary>
    public long[] LongDpcCompletions { get; }
}

public static class InterruptHandlingSeriesExtensions
{
    /// <summary>將已重建的 ISR/DPC 區間裁切並分配到時間格線。</summary>
    /// <remarks>Processor 沒有 group 資訊；來源缺少開始時間時可能得到零長度區間。</remarks>
    public static IReadOnlyDictionary<byte, InterruptProcessorSeries> GetInterruptSeries(
        this IInterruptHandlingDataSource source, TimeGrid grid)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(grid);
        var result = new Dictionary<byte, InterruptProcessorSeries>();

        InterruptProcessorSeries GetProcessor(byte processor)
        {
            if (!result.TryGetValue(processor, out InterruptProcessorSeries? series))
                result.Add(processor, series = new InterruptProcessorSeries(processor, grid));
            return series;
        }

        foreach (InterruptServiceRoutineInterval interval in source.InterruptServiceRoutines)
        {
            TimeSeries series = GetProcessor(interval.Processor).IsrSeconds;
            grid.SpreadInterval(interval.StartTime, interval.StopTime,
                (index, duration) => series.Add(index, duration.TotalSeconds));
        }

        foreach (DeferredProcedureCallInterval interval in source.DeferredProcedureCalls)
        {
            InterruptProcessorSeries processor = GetProcessor(interval.Processor);
            TimeSeries series = processor.DpcSeconds[interval.CallType];
            grid.SpreadInterval(interval.StartTime, interval.StopTime,
                (index, duration) => series.Add(index, duration.TotalSeconds));
            int index = grid.IndexOf(interval.StopTime);
            if (index >= 0 && interval.DurationMSec > 0.1)
                checked { processor.LongDpcCompletions[index]++; }
        }
        return result;
    }
}
