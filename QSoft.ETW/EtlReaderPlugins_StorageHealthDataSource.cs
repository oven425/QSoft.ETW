namespace QSoft.ETW;

/// <summary>已複製的儲存裝置健康相關事件；未提供的欄位為 null。</summary>
public sealed record StorageHealthRecord(
    DateTime Timestamp, long RawTimestamp, StorageEventProvider Provider, ushort EventId, byte Version,
    StorageEventKind Kind, byte Level, bool IsFullyDecoded, uint? DeviceNumber, uint? PortNumber,
    uint? NtStatus, uint? SrbStatus, uint? ScsiStatus, uint? TotalErrors, uint? CurrentRetryCount);

/// <summary>Disk/StorPort 事件依種類的計數與健康相關事件。</summary>
/// <remarks>摘要事件中的 TotalErrors 可能是累計值；Reset 或 Retry 也不必然表示失敗。</remarks>
public interface IStorageHealthDataSource
{
    TimeGrid Grid { get; }
    IReadOnlyList<StorageHealthRecord> Events { get; }
    IReadOnlyDictionary<StorageEventKind, long[]> CountsByKind { get; }
    long EventCount { get; }
    long DecodeIncompleteCount { get; }
}

public static class StorageHealthDataSourceExtensions
{
    /// <summary>需 WithStorPortMonitoring() 與 WithDiskMonitoring() 或等效 provider 設定。</summary>
    public static IPendingResult<IStorageHealthDataSource> UseStorageHealthData(this EtlFileReader reader, TimeSpan? bucket = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TimeSpan width = bucket ?? TimeSpan.FromSeconds(1);
        if (width <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(bucket));
        var collector = new StorageHealthDataSourceCollector(width);
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class StorageHealthDataSourceCollector(TimeSpan bucket) : IEtlReaderPlugin, IPendingResult<IStorageHealthDataSource>
{
    private DeferredTimeGrid? _grid;
    private EtlFileReader? _reader;
    private StorageHealthAccumulator? _accumulator;
    private bool _completed;
    public IStorageHealthDataSource Result => _completed && _accumulator is not null
        ? _accumulator : throw new InvalidOperationException("尚未完成 ProcessFile()，無法取得儲存裝置健康資料。");

    public void Attach(EtlFileReader reader)
    {
        _grid = new(bucket); _reader = reader; _accumulator = null; _completed = false;
        reader.Disk += OnEvent;
        reader.StorPort += OnEvent;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.Disk -= OnEvent;
        reader.StorPort -= OnEvent;
        _reader = null;
    }

    public void Complete(EtlReadResult result)
    {
        _accumulator ??= new StorageHealthAccumulator(_grid!.Require(result));
        _completed = true;
    }

    private void OnEvent(in StorageEventInfo data)
    {
        if (_accumulator is null && _grid!.TryGet(_reader!.Result) is { } grid)
            _accumulator = new StorageHealthAccumulator(grid);
        _accumulator?.Add(in data);
    }
}

internal sealed class StorageHealthAccumulator(TimeGrid grid) : IStorageHealthDataSource
{
    private readonly List<StorageHealthRecord> _events = [];
    private readonly Dictionary<StorageEventKind, long[]> _counts = [];
    public TimeGrid Grid { get; } = grid;
    public IReadOnlyList<StorageHealthRecord> Events => _events;
    public IReadOnlyDictionary<StorageEventKind, long[]> CountsByKind => _counts;
    public long EventCount { get; private set; }
    public long DecodeIncompleteCount { get; private set; }

    public void Add(in StorageEventInfo data)
    {
        EventCount++;
        if (!data.IsFullyDecoded) DecodeIncompleteCount++;
        if (data.Kind is StorageEventKind.Reset or StorageEventKind.LinkDown or StorageEventKind.LinkUp or
            StorageEventKind.Retry or StorageEventKind.Timeout or StorageEventKind.ErrorSummary or
            StorageEventKind.Error or StorageEventKind.DeviceWarning or StorageEventKind.DeviceFailed)
        {
            _events.Add(new(data.Timestamp, data.RawTimestamp, data.Provider, data.EventId, data.Version,
                data.Kind, data.Level, data.IsFullyDecoded, data.Fields.DeviceNumber, data.Fields.PortNumber,
                data.Fields.NtStatus, data.Fields.SrbStatus, data.Fields.ScsiStatus, data.Fields.TotalErrors, data.Fields.CurrentRetryCount));
        }
        int index = Grid.IndexOf(data.Timestamp);
        if (index < 0) return;
        if (!_counts.TryGetValue(data.Kind, out var counts))
            _counts.Add(data.Kind, counts = new long[Grid.Count]);
        counts[index]++;
    }
}
