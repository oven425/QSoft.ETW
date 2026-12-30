namespace QSoft.ETW;

/// <summary>依時間格線彙整的單一 GPU Node 執行時間。</summary>
/// <remarks>此時間來自已重建的 DMA 執行區間；缺少事件或未啟用 provider 時不能視為完整使用率。</remarks>
public sealed class GpuEngineSeries
{
    internal GpuEngineSeries(GpuEngineUtilization engine, TimeGrid grid)
    {
        AdapterId = engine.AdapterId;
        NodeOrdinal = engine.NodeOrdinal;
        EngineType = engine.EngineType;
        DisplayName = engine.DisplayName;
        BusySeconds = new TimeSeries(grid);
    }

    public int AdapterId { get; }
    public uint NodeOrdinal { get; }
    public GpuEngineType EngineType { get; }
    public string DisplayName { get; }
    public TimeSeries BusySeconds { get; }
}

/// <summary>已完成且可歸屬 Context 的 DMA 區間，依程序與時間格線彙整。</summary>
public sealed record GpuProcessExecutionSeries(
    IReadOnlyDictionary<uint, IReadOnlyList<double>> EngineSeconds,
    int MissingProcessCount, int IncompleteCount, int InvalidIntervalCount);

public static class GpuEngineSeriesExtensions
{
    /// <summary>
    /// 同一程序及 Node 的重疊區間只計一次，不同 Node 相加。
    /// 送出至完成中斷不一定全為 GPU 實際執行時間；無完成事件者不估算。
    /// </summary>
    public static GpuProcessExecutionSeries GetGpuProcessExecutionSeries(this IGpuDataSource source, TimeGrid grid)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(grid);
        var groups = new Dictionary<(uint Process, int Adapter, uint Node), List<(long Start, long End)>>();
        int missingProcess = 0, incomplete = 0, invalid = 0;
        long Ticks(DateTime time)
        {
            if (time.Kind != grid.Start.Kind)
                throw new InvalidDataException("GPU 區間與時間格線的時間種類不同。");
            return time.Kind == DateTimeKind.Local ? time.ToUniversalTime().Ticks : time.Ticks;
        }
        DateTime Time(long ticks) => grid.Start.Kind == DateTimeKind.Local
            ? new DateTime(ticks, DateTimeKind.Utc).ToLocalTime()
            : new DateTime(ticks, grid.Start.Kind);

        foreach (GpuEngineExecution item in source.EngineExecutions)
        {
            if (item.ProcessId is null or 0) missingProcess++;
            if (item.CompleteTime is null) { incomplete++; continue; }
            long start = Ticks(item.SubmitTime), end = Ticks(item.CompleteTime.Value);
            if (end < start) { invalid++; continue; }
            if (item.ProcessId is not uint pid || pid == 0 || end == start) continue;
            var key = (pid, item.AdapterId, item.NodeOrdinal);
            if (!groups.TryGetValue(key, out var intervals)) groups.Add(key, intervals = []);
            intervals.Add((start, end));
        }

        var values = new Dictionary<uint, double[]>();
        foreach (var group in groups)
        {
            if (!values.TryGetValue(group.Key.Process, out double[]? buckets))
                values.Add(group.Key.Process, buckets = new double[grid.Count]);
            group.Value.Sort(static (a, b) => a.Start.CompareTo(b.Start));
            long start = group.Value[0].Start, end = group.Value[0].End;
            void AddInterval() => grid.SpreadInterval(Time(start), Time(end),
                (index, duration) => buckets[index] += duration.TotalSeconds);
            foreach (var interval in group.Value.Skip(1))
            {
                if (interval.Start <= end) end = Math.Max(end, interval.End);
                else { AddInterval(); start = interval.Start; end = interval.End; }
            }
            AddInterval();
        }
        return new(values.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<double>)pair.Value),
            missingProcess, incomplete, invalid);
    }

    /// <summary>
    /// 使用 <see cref="IGpuDataSource.GetEngineUtilization"/> 將重疊的 Node 區間合併後分格。
    /// 同一 Node 的忙碌秒數可以跨格加總；最後一格可能短於格線寬度。
    /// </summary>
    public static IReadOnlyList<GpuEngineSeries> GetGpuEngineSeries(this IGpuDataSource source, TimeGrid grid)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(grid);
        var series = new Dictionary<(int Adapter, uint Node), GpuEngineSeries>();
        for (int i = 0; i < grid.Count; i++)
        {
            DateTime start = grid.BucketStart(i);
            DateTime end = i + 1 < grid.Count ? grid.BucketStart(i + 1) : grid.End;
            foreach (GpuEngineUtilization engine in source.GetEngineUtilization(start, end))
            {
                var key = (engine.AdapterId, engine.NodeOrdinal);
                if (!series.TryGetValue(key, out GpuEngineSeries? item))
                    series.Add(key, item = new GpuEngineSeries(engine, grid));
                item.BusySeconds.Add(i, engine.BusyTime.TotalSeconds);
            }
        }
        return [.. series.Values];
    }
}
