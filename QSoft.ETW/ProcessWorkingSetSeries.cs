namespace QSoft.ETW;

/// <summary>單一程序在時間格線各格的工作集樣本，單位為 MiB。</summary>
public sealed class ProcessWorkingSetSeries
{
    internal ProcessWorkingSetSeries(TimeGrid grid)
    {
        WorkingSetMiB = new TimeSeries(grid);
        PrivateWorkingSetMiB = new TimeSeries(grid);
    }

    public TimeSeries WorkingSetMiB { get; }
    public TimeSeries PrivateWorkingSetMiB { get; }
}

public static class ProcessWorkingSetSeriesExtensions
{
    /// <summary>依 ETL 實際分頁大小，將 MemInfoWS 行程快照彙整至時間格線。</summary>
    public static IReadOnlyDictionary<uint, ProcessWorkingSetSeries> GetProcessWorkingSetSeries(
        this IProcessWorkingSetDataSource source, TimeGrid grid, uint memoryPageSizeBytes)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentOutOfRangeException.ThrowIfZero(memoryPageSizeBytes);
        double pageToMiB = memoryPageSizeBytes / 1048576d;
        var result = new Dictionary<uint, ProcessWorkingSetSeries>();
        var entries = new List<ProcessWorkingSetEntry>();
        DateTime snapshotTime = default;
        long snapshotTicks = 0;
        long TimelineTicks(DateTime time) => time.Kind == DateTimeKind.Local ? time.ToUniversalTime().Ticks : time.Ticks;
        void AddSnapshot()
        {
            int bucket = grid.IndexOf(snapshotTime);
            if (bucket < 0) return;
            foreach (ProcessWorkingSetEntry entry in entries)
            {
                if (entry.ProcessId == 0) continue;
                if (entry.WorkingSetPageCount < 0 || entry.PrivateWorkingSetPageCount < 0)
                    throw new InvalidDataException("行程工作集快照包含負數分頁數。");
                if (!result.TryGetValue(entry.ProcessId, out ProcessWorkingSetSeries? series))
                    result.Add(entry.ProcessId, series = new ProcessWorkingSetSeries(grid));
                series.WorkingSetMiB.Add(bucket, entry.WorkingSetPageCount * pageToMiB);
                series.PrivateWorkingSetMiB.Add(bucket, entry.PrivateWorkingSetPageCount * pageToMiB);
            }
        }
        foreach (ProcessWorkingSetSnapshot snapshot in source.Snapshots.OrderBy(item => TimelineTicks(item.Timestamp)))
        {
            long ticks = TimelineTicks(snapshot.Timestamp);
            if (entries.Count > 0 && ticks - snapshotTicks > TimeSpan.TicksPerSecond / 20)
            {
                AddSnapshot();
                entries.Clear();
            }
            if (entries.Count == 0)
            {
                snapshotTime = snapshot.Timestamp;
                snapshotTicks = ticks;
            }
            entries.AddRange(snapshot.Processes);
        }
        if (entries.Count > 0) AddSnapshot();
        return result;
    }
}
