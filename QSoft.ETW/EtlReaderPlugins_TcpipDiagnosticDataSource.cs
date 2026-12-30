namespace QSoft.ETW;

/// <summary>已複製的 TCPIP 診斷事件；header PID 不一定是受影響程序。</summary>
public sealed record TcpipDiagnosticRecord(
    DateTime Timestamp, long RawTimestamp, uint HeaderProcessId, uint HeaderThreadId,
    ushort EventId, byte Version, byte Opcode, byte Level, ushort Task, ulong Keyword,
    TcpipDiagnosticKind Kind, bool IsFullyDecoded, uint? PayloadProcessId, uint? InterfaceIndex,
    uint? Status, uint? DropReason, uint? PacketCount);

/// <summary>Microsoft-Windows-TCPIP 診斷事件及依種類分組的事件數。</summary>
/// <remarks>
/// Events 保留 Drop、逾時與連線相關失敗的詳細紀錄；其他種類只計數。
/// 一個 Drop 事件不一定代表一個丟失封包；原始 ref struct 和 payload 不會被保留。
/// </remarks>
public interface ITcpipDiagnosticDataSource
{
    TimeGrid Grid { get; }
    IReadOnlyList<TcpipDiagnosticRecord> Events { get; }
    IReadOnlyDictionary<TcpipDiagnosticKind, long[]> CountsByKind { get; }
    long EventCount { get; }
    long DecodeIncompleteCount { get; }
}

public static class TcpipDiagnosticDataSourceExtensions
{
    /// <summary>需 WithTcpipDiagnosticMonitoring() 或等效 provider 設定。</summary>
    public static IPendingResult<ITcpipDiagnosticDataSource> UseTcpipDiagnosticData(this EtlFileReader reader, TimeSpan? bucket = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TimeSpan width = bucket ?? TimeSpan.FromSeconds(1);
        if (width <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(bucket));
        var collector = new TcpipDiagnosticDataSourceCollector(width);
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class TcpipDiagnosticDataSourceCollector(TimeSpan bucket) : IEtlReaderPlugin, IPendingResult<ITcpipDiagnosticDataSource>
{
    private DeferredTimeGrid? _grid;
    private EtlFileReader? _reader;
    private TcpipDiagnosticAccumulator? _accumulator;
    private bool _completed;

    public ITcpipDiagnosticDataSource Result => _completed && _accumulator is not null
        ? _accumulator : throw new InvalidOperationException("尚未完成 ProcessFile()，無法取得 TCPIP 診斷資料。");

    public void Attach(EtlFileReader reader)
    {
        _grid = new DeferredTimeGrid(bucket);
        _reader = reader;
        _accumulator = null;
        _completed = false;
        reader.TcpipDiagnostic += OnDiagnostic;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.TcpipDiagnostic -= OnDiagnostic;
        _reader = null;
    }

    public void Complete(EtlReadResult result)
    {
        _accumulator ??= new TcpipDiagnosticAccumulator(_grid!.Require(result));
        _completed = true;
    }

    private void OnDiagnostic(in TcpipDiagnosticEventInfo data)
    {
        if (_accumulator is null && _grid!.TryGet(_reader!.Result) is { } grid)
            _accumulator = new TcpipDiagnosticAccumulator(grid);
        _accumulator?.Add(in data);
    }
}

internal sealed class TcpipDiagnosticAccumulator(TimeGrid grid) : ITcpipDiagnosticDataSource
{
    private readonly List<TcpipDiagnosticRecord> _events = [];
    private readonly Dictionary<TcpipDiagnosticKind, long[]> _counts = [];
    public TimeGrid Grid { get; } = grid;
    public IReadOnlyList<TcpipDiagnosticRecord> Events => _events;
    public IReadOnlyDictionary<TcpipDiagnosticKind, long[]> CountsByKind => _counts;
    public long EventCount { get; private set; }
    public long DecodeIncompleteCount { get; private set; }

    public static TcpipDiagnosticRecord Copy(in TcpipDiagnosticEventInfo data) =>
        new(data.Timestamp, data.RawTimestamp, data.ProcessId, data.ThreadId, data.EventId,
            data.Version, data.Opcode, data.Level, data.Task, data.Keyword, data.Kind, data.IsFullyDecoded,
            data.Fields.PayloadProcessId, data.Fields.InterfaceIndex, data.Fields.Status, data.Fields.DropReason, data.Fields.PacketCount);

    public void Add(in TcpipDiagnosticEventInfo data)
    {
        EventCount++;
        if (data.Kind is TcpipDiagnosticKind.Drop or TcpipDiagnosticKind.RetransmitTimeout or
            TcpipDiagnosticKind.ConnectFailure or TcpipDiagnosticKind.AcceptFailure or
            TcpipDiagnosticKind.BindFailure or TcpipDiagnosticKind.EndpointCreateFailure)
            _events.Add(Copy(in data));
        if (!data.IsFullyDecoded) DecodeIncompleteCount++;
        int index = Grid.IndexOf(data.Timestamp);
        if (index < 0) return;
        if (!_counts.TryGetValue(data.Kind, out var counts))
            _counts.Add(data.Kind, counts = new long[Grid.Count]);
        counts[index]++;
    }
}
