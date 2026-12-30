namespace QSoft.ETW;

/// <summary>已複製的 MMCSS 排程事件；Duration 保持來源原始單位。</summary>
public sealed record MmcssRecord(
    DateTime Timestamp, long RawTimestamp, uint HeaderProcessId, uint HeaderThreadId, ushort EventId,
    byte Version, MmcssEventKind Kind, bool IsFullyDecoded, uint? PayloadProcessId, uint? PayloadThreadId,
    byte? Priority, uint? TaskIndex, string? TaskName, uint? Reason, uint? DurationRaw);

/// <summary>MMCSS 各種類事件計數及排程相關詳細事件。</summary>
public interface IMmcssDataSource
{
    TimeGrid Grid { get; }
    IReadOnlyList<MmcssRecord> Events { get; }
    IReadOnlyDictionary<MmcssEventKind, long[]> CountsByKind { get; }
    long EventCount { get; }
    long DecodeIncompleteCount { get; }
}

public static class MmcssDataSourceExtensions
{
    /// <summary>需 WithMmcssMonitoring() 或等效 provider 設定。</summary>
    public static IPendingResult<IMmcssDataSource> UseMmcssData(this EtlFileReader reader, TimeSpan? bucket = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TimeSpan width = bucket ?? TimeSpan.FromSeconds(1);
        if (width <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(bucket));
        var collector = new MmcssDataSourceCollector(width);
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class MmcssDataSourceCollector(TimeSpan bucket) : IEtlReaderPlugin, IPendingResult<IMmcssDataSource>
{
    private DeferredTimeGrid? _grid;
    private EtlFileReader? _reader;
    private MmcssAccumulator? _accumulator;
    private bool _completed;
    public IMmcssDataSource Result => _completed && _accumulator is not null
        ? _accumulator : throw new InvalidOperationException("尚未完成 ProcessFile()，無法取得 MMCSS 資料。");

    public void Attach(EtlFileReader reader)
    {
        _grid = new(bucket); _reader = reader; _accumulator = null; _completed = false;
        reader.Mmcss += OnEvent;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.Mmcss -= OnEvent;
        _reader = null;
    }

    public void Complete(EtlReadResult result)
    {
        _accumulator ??= new MmcssAccumulator(_grid!.Require(result));
        _completed = true;
    }

    private void OnEvent(in MmcssEventInfo data)
    {
        if (_accumulator is null && _grid!.TryGet(_reader!.Result) is { } grid)
            _accumulator = new MmcssAccumulator(grid);
        _accumulator?.Add(in data);
    }
}

internal sealed class MmcssAccumulator(TimeGrid grid) : IMmcssDataSource
{
    private readonly List<MmcssRecord> _events = [];
    private readonly Dictionary<MmcssEventKind, long[]> _counts = [];
    public TimeGrid Grid { get; } = grid;
    public IReadOnlyList<MmcssRecord> Events => _events;
    public IReadOnlyDictionary<MmcssEventKind, long[]> CountsByKind => _counts;
    public long EventCount { get; private set; }
    public long DecodeIncompleteCount { get; private set; }

    public void Add(in MmcssEventInfo data)
    {
        EventCount++;
        if (!data.IsFullyDecoded) DecodeIncompleteCount++;
        if (data.Kind is MmcssEventKind.PriorityChange or MmcssEventKind.ThreadJoin or MmcssEventKind.ThreadLeave or
            MmcssEventKind.ThreadSetCharacteristics or MmcssEventKind.DeadlineExpired or MmcssEventKind.PreDeadlineExpired or
            MmcssEventKind.ThreadBufferingStart or MmcssEventKind.ThreadBufferingStop)
        {
            _events.Add(new(data.Timestamp, data.RawTimestamp, data.ProcessId, data.ThreadId, data.EventId,
                data.Version, data.Kind, data.IsFullyDecoded, data.Fields.PayloadProcessId, data.Fields.PayloadThreadId,
                data.Fields.Priority, data.Fields.TaskIndex, data.Fields.TaskName, data.Fields.Reason, data.Fields.Duration));
        }
        int index = Grid.IndexOf(data.Timestamp);
        if (index < 0) return;
        if (!_counts.TryGetValue(data.Kind, out var counts))
            _counts.Add(data.Kind, counts = new long[Grid.Count]);
        counts[index]++;
    }
}
