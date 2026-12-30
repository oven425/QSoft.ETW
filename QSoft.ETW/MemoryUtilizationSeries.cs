namespace QSoft.ETW;

/// <summary>依快照時間分組的系統記憶體用量，單位皆為 MiB。</summary>
/// <remarks>只有快照發生的格線才有值；不插值或推定缺少快照的時段。</remarks>
public sealed class MemoryUtilizationSeries
{
    internal MemoryUtilizationSeries(TimeGrid grid)
    {
        AvailableMiB = new TimeSeries(grid);
        CommitMiB = new TimeSeries(grid);
        StandbyMiB = new TimeSeries(grid);
    }

    public TimeSeries AvailableMiB { get; }
    public TimeSeries CommitMiB { get; }
    public TimeSeries StandbyMiB { get; }
}

public static class MemoryUtilizationSeriesExtensions
{
    /// <summary>
    /// 依實際記憶體分頁大小，將快照分組至時間格線。
    /// 可用記憶體為 zero + free + standby；各格線保留樣本的最小值、最大值及平均值。
    /// </summary>
    public static MemoryUtilizationSeries GetMemorySeries(
        this IMemoryUtilizationDataSource source, TimeGrid grid, uint memoryPageSizeBytes)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentOutOfRangeException.ThrowIfZero(memoryPageSizeBytes);
        var result = new MemoryUtilizationSeries(grid);
        double pageToMiB = memoryPageSizeBytes / 1048576d;
        foreach (MemoryUtilizationEventInfo snapshot in source.Snapshots)
        {
            int index = grid.IndexOf(snapshot.Timestamp);
            if (index < 0)
                continue;
            if (snapshot.ZeroPageCount < 0 || snapshot.FreePageCount < 0 ||
                snapshot.CommitPageCount < 0 || snapshot.StandbyPriorityPageCounts.Any(x => x < 0))
                throw new InvalidDataException("記憶體快照包含負數分頁數。");

            double standby = snapshot.StandbyPriorityPageCounts.Sum(x => (double)x);
            result.AvailableMiB.Add(index, (snapshot.ZeroPageCount + (double)snapshot.FreePageCount + standby) * pageToMiB);
            result.CommitMiB.Add(index, snapshot.CommitPageCount * pageToMiB);
            result.StandbyMiB.Add(index, standby * pageToMiB);
        }
        return result;
    }
}
