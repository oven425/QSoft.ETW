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

public static class GpuEngineSeriesExtensions
{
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
