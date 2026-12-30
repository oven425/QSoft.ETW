namespace QSoft.ETW;

/// <summary>已觀察的 DxgKrnl TDR 相關事件。</summary>
/// <remarks>一個 TDR 過程可能包含多個事件；事件標頭 PID 不一定是造成逾時的程序。</remarks>
public interface IGpuTdrDataSource
{
    TimeGrid Grid { get; }
    IReadOnlyList<IGpuEvent> Events { get; }
    IReadOnlyDictionary<ushort, long[]> CountsByEventId { get; }
    long DecodeIncompleteCount { get; }
}

public static class GpuTdrDataSourceExtensions
{
    /// <summary>需啟用 DxgKrnl Base keyword；不支援版本或截斷的事件保留標頭。</summary>
    public static IPendingResult<IGpuTdrDataSource> UseGpuTdrData(this EtlFileReader reader, TimeSpan? bucket = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TimeSpan width = bucket ?? TimeSpan.FromSeconds(1);
        if (width <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(bucket));
        var collector = new GpuTdrDataSourceCollector(width);
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class GpuTdrDataSourceCollector(TimeSpan bucket) : IEtlReaderPlugin, IPendingResult<IGpuTdrDataSource>
{
    private static readonly HashSet<ushort> EventIds = [.. TraceSessionBuilder.DxgKrnlTdrEventIds];
    private DeferredTimeGrid? _grid;
    private EtlFileReader? _reader;
    private GpuTdrAccumulator? _accumulator;
    private bool _completed;
    public IGpuTdrDataSource Result => _completed && _accumulator is not null
        ? _accumulator : throw new InvalidOperationException("尚未完成 ProcessFile()，無法取得 GPU TDR 資料。");

    public void Attach(EtlFileReader reader)
    {
        _grid = new(bucket); _reader = reader; _accumulator = null; _completed = false;
        reader.DxgKrnl += OnEvent;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.DxgKrnl -= OnEvent;
        _reader = null;
    }

    public void Complete(EtlReadResult result)
    {
        _accumulator ??= new GpuTdrAccumulator(_grid!.Require(result));
        _completed = true;
    }

    private void OnEvent(in DxgKrnlEventInfo data)
    {
        if (!EventIds.Contains(data.EventId)) return;
        if (_accumulator is null && _grid!.TryGet(_reader!.Result) is { } grid)
            _accumulator = new GpuTdrAccumulator(grid);
        _accumulator?.Add(EtlFileReader.DecodeGpuEvent(in data));
    }
}

internal sealed class GpuTdrAccumulator(TimeGrid grid) : IGpuTdrDataSource
{
    private readonly List<IGpuEvent> _events = [];
    private readonly Dictionary<ushort, long[]> _counts = [];
    public TimeGrid Grid { get; } = grid;
    public IReadOnlyList<IGpuEvent> Events => _events;
    public IReadOnlyDictionary<ushort, long[]> CountsByEventId => _counts;
    public long DecodeIncompleteCount { get; private set; }

    public void Add(IGpuEvent data)
    {
        _events.Add(data);
        if (data is GpuUnparsedEvent) DecodeIncompleteCount++;
        int index = Grid.IndexOf(data.Header.Timestamp);
        if (index < 0) return;
        if (!_counts.TryGetValue(data.Header.EventId, out long[]? counts))
            _counts.Add(data.Header.EventId, counts = new long[Grid.Count]);
        counts[index]++;
    }
}
