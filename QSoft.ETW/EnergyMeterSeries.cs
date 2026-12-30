namespace QSoft.ETW;

/// <summary>單一計量通道在各格觀察到的耗能與時間。</summary>
/// <remarks>原始讀數重置在既有 DataSource 中會被轉為零耗能；通道間不可任意相加。</remarks>
public sealed class EnergyMeterSeries
{
    internal EnergyMeterSeries(ulong meterId, TimeGrid grid)
    {
        MeterId = meterId;
        Grid = grid;
        EnergyMillijoules = new double[grid.Count];
        ObservedSeconds = new double[grid.Count];
    }

    public ulong MeterId { get; }
    public TimeGrid Grid { get; }
    public double[] EnergyMillijoules { get; }
    public double[] ObservedSeconds { get; }
    /// <summary>依已觀察的時間加權；未觀察到區間時為 null。</summary>
    public double? MeanMilliwatts(int index) =>
        ObservedSeconds[index] > 0 ? EnergyMillijoules[index] / ObservedSeconds[index] : null;
}

public static class EnergyMeterSeriesExtensions
{
    /// <summary>假設區間內功率均勻，按重疊時間分配計量耗能。</summary>
    public static IReadOnlyDictionary<ulong, EnergyMeterSeries> GetEnergyMeterSeries(
        this IEnergyMeterDataSource source, TimeGrid grid)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(grid);
        var result = new Dictionary<ulong, EnergyMeterSeries>();
        foreach (EnergyMeasurementInterval interval in source.Intervals)
        {
            if (!double.IsFinite(interval.TotalEnergy) || interval.TotalEnergy < 0)
                throw new InvalidDataException("計量區間的耗能必須是非負有限數值。");

            DateTime start = interval.StartTime.Kind == DateTimeKind.Local
                ? interval.StartTime.ToUniversalTime() : interval.StartTime;
            DateTime end = interval.StopTime.Kind == DateTimeKind.Local
                ? interval.StopTime.ToUniversalTime() : interval.StopTime;
            double durationSeconds = (end - start).TotalSeconds;
            if (durationSeconds < 0)
                throw new InvalidDataException("計量區間終點早於起點。");

            if (!result.TryGetValue(interval.MeterId, out EnergyMeterSeries? series))
                result.Add(interval.MeterId, series = new EnergyMeterSeries(interval.MeterId, grid));
            grid.SpreadInterval(interval.StartTime, interval.StopTime, (index, overlap) =>
            {
                double seconds = overlap.TotalSeconds;
                series.ObservedSeconds[index] += seconds;
                series.EnergyMillijoules[index] += interval.TotalEnergy * (seconds / durationSeconds);
            });
        }
        return result;
    }
}
