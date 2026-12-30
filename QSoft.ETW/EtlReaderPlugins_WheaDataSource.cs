namespace QSoft.ETW;

/// <summary>已複製的 WHEA-Logger 事件；ValidBits 等原始欄位需依事件種類判斷。</summary>
public sealed record WheaRecord(
    DateTime Timestamp, long RawTimestamp, ushort EventId, byte Version, byte Level,
    WheaEventKind Kind, WheaErrorDisposition Disposition, bool IsFullyDecoded,
    uint? ErrorSource, uint? ErrorType, ulong? ValidBits, uint? ApicId, uint? VendorId, uint? DeviceId);

/// <summary>追蹤期間記錄的 WHEA-Logger 事件；不包含既有 Windows 事件記錄檔。</summary>
public interface IWheaDataSource
{
    TimeGrid Grid { get; }
    IReadOnlyList<WheaRecord> Events { get; }
    IReadOnlyDictionary<WheaErrorDisposition, long[]> CountsByDisposition { get; }
    long DecodeIncompleteCount { get; }
}

public static class WheaDataSourceExtensions
{
    /// <summary>需 WithWheaMonitoring() 或等效 provider 設定。</summary>
    public static IPendingResult<IWheaDataSource> UseWheaData(this EtlFileReader reader, TimeSpan? bucket = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TimeSpan width = bucket ?? TimeSpan.FromSeconds(1);
        if (width <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(bucket));
        var collector = new WheaDataSourceCollector(width);
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class WheaDataSourceCollector(TimeSpan bucket) : IEtlReaderPlugin, IPendingResult<IWheaDataSource>
{
    private DeferredTimeGrid? _grid;
    private EtlFileReader? _reader;
    private WheaAccumulator? _accumulator;
    private bool _completed;
    public IWheaDataSource Result => _completed && _accumulator is not null
        ? _accumulator : throw new InvalidOperationException("尚未完成 ProcessFile()，無法取得 WHEA 資料。");

    public void Attach(EtlFileReader reader)
    {
        _grid = new(bucket); _reader = reader; _accumulator = null; _completed = false;
        reader.Whea += OnEvent;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.Whea -= OnEvent;
        _reader = null;
    }

    public void Complete(EtlReadResult result)
    {
        _accumulator ??= new WheaAccumulator(_grid!.Require(result));
        _completed = true;
    }

    private void OnEvent(in WheaEventInfo data)
    {
        if (_accumulator is null && _grid!.TryGet(_reader!.Result) is { } grid)
            _accumulator = new WheaAccumulator(grid);
        _accumulator?.Add(in data);
    }
}

internal sealed class WheaAccumulator(TimeGrid grid) : IWheaDataSource
{
    private readonly List<WheaRecord> _events = [];
    private readonly Dictionary<WheaErrorDisposition, long[]> _counts = [];
    public TimeGrid Grid { get; } = grid;
    public IReadOnlyList<WheaRecord> Events => _events;
    public IReadOnlyDictionary<WheaErrorDisposition, long[]> CountsByDisposition => _counts;
    public long DecodeIncompleteCount { get; private set; }

    public void Add(in WheaEventInfo data)
    {
        _events.Add(new(data.Timestamp, data.RawTimestamp, data.EventId, data.Version, data.Level,
            data.Kind, data.Disposition, data.IsFullyDecoded, data.Fields.ErrorSource, data.Fields.ErrorType,
            data.Fields.ValidBits, data.Fields.ApicId, data.Fields.VendorId, data.Fields.DeviceId));
        if (!data.IsFullyDecoded) DecodeIncompleteCount++;
        int index = Grid.IndexOf(data.Timestamp);
        if (index < 0) return;
        if (!_counts.TryGetValue(data.Disposition, out var counts))
            _counts.Add(data.Disposition, counts = new long[Grid.Count]);
        counts[index]++;
    }
}
