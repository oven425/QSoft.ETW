namespace QSoft.ETW;

/// <summary>已複製的 Audio 事件。PayloadProcessId、TargetProcessId 與 header PID 語意不同。</summary>
public sealed record AudioRecord(
    DateTime Timestamp, long RawTimestamp, uint HeaderProcessId, uint HeaderThreadId, ushort EventId,
    byte Version, AudioEventKind Kind, byte Level, bool IsFullyDecoded, uint? PayloadProcessId,
    uint? TargetProcessId, string? AppId, string? DeviceId, uint? GlitchCount,
    uint? GlitchDurationRaw, ulong? GlitchFrameCount, ulong? PinHandle);

/// <summary>Audio 事件依種類的計數，以及音訊問題與串流相關事件。</summary>
/// <remarks>事件數、累計 GlitchCount 與可聽見的故障次數不能直接畫上等號。</remarks>
public interface IAudioDataSource
{
    TimeGrid Grid { get; }
    IReadOnlyList<AudioRecord> Events { get; }
    IReadOnlyDictionary<AudioEventKind, long[]> CountsByKind { get; }
    long EventCount { get; }
    long DecodeIncompleteCount { get; }
}

public static class AudioDataSourceExtensions
{
    /// <summary>需 WithAudioGlitchMonitoring()；串流事件需啟用 includeStreamEvents。</summary>
    public static IPendingResult<IAudioDataSource> UseAudioData(this EtlFileReader reader, TimeSpan? bucket = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TimeSpan width = bucket ?? TimeSpan.FromSeconds(1);
        if (width <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(bucket));
        var collector = new AudioDataSourceCollector(width);
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class AudioDataSourceCollector(TimeSpan bucket) : IEtlReaderPlugin, IPendingResult<IAudioDataSource>
{
    private DeferredTimeGrid? _grid;
    private EtlFileReader? _reader;
    private AudioAccumulator? _accumulator;
    private bool _completed;
    public IAudioDataSource Result => _completed && _accumulator is not null
        ? _accumulator : throw new InvalidOperationException("尚未完成 ProcessFile()，無法取得音訊資料。");

    public void Attach(EtlFileReader reader)
    {
        _grid = new(bucket); _reader = reader; _accumulator = null; _completed = false;
        reader.Audio += OnEvent;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.Audio -= OnEvent;
        _reader = null;
    }

    public void Complete(EtlReadResult result)
    {
        _accumulator ??= new AudioAccumulator(_grid!.Require(result));
        _completed = true;
    }

    private void OnEvent(in AudioEventInfo data)
    {
        if (_accumulator is null && _grid!.TryGet(_reader!.Result) is { } grid)
            _accumulator = new AudioAccumulator(grid);
        _accumulator?.Add(in data);
    }
}

internal sealed class AudioAccumulator(TimeGrid grid) : IAudioDataSource
{
    private readonly List<AudioRecord> _events = [];
    private readonly Dictionary<AudioEventKind, long[]> _counts = [];
    public TimeGrid Grid { get; } = grid;
    public IReadOnlyList<AudioRecord> Events => _events;
    public IReadOnlyDictionary<AudioEventKind, long[]> CountsByKind => _counts;
    public long EventCount { get; private set; }
    public long DecodeIncompleteCount { get; private set; }

    public void Add(in AudioEventInfo data)
    {
        EventCount++;
        if (!data.IsFullyDecoded) DecodeIncompleteCount++;
        if (data.Kind is AudioEventKind.Glitch or AudioEventKind.EngineGlitch or AudioEventKind.GlitchCount or
            AudioEventKind.GlitchThreshold or AudioEventKind.StreamStart or AudioEventKind.StreamStop or AudioEventKind.Device)
        {
            _events.Add(new(data.Timestamp, data.RawTimestamp, data.ProcessId, data.ThreadId, data.EventId,
                data.Version, data.Kind, data.Level, data.IsFullyDecoded, data.Fields.PayloadProcessId,
                data.Fields.TargetProcessId, data.Fields.AppId, data.Fields.DeviceId, data.Fields.GlitchCount,
                data.Fields.GlitchDuration, data.Fields.GlitchFrameCount, data.Fields.PinHandle));
        }
        int index = Grid.IndexOf(data.Timestamp);
        if (index < 0) return;
        if (!_counts.TryGetValue(data.Kind, out var counts))
            _counts.Add(data.Kind, counts = new long[Grid.Count]);
        counts[index]++;
    }
}
