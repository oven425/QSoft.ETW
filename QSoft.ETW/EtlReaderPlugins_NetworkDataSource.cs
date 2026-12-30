namespace QSoft.ETW;

/// <summary>Kernel TCP/UDP 傳輸、TCP 重傳與失敗事件的時間序列。</summary>
/// <remarks>傳輸事件可能包含 loopback，事件數不一定等於實際網路封包數；不直接計算重傳百分比。</remarks>
public interface INetworkDataSource
{
    TimeGrid Grid { get; }
    NetworkTransferSeries System { get; }
    IReadOnlyDictionary<uint, NetworkTransferSeries> Processes { get; }
    IReadOnlyList<long> TcpRetransmitEvents { get; }
    IReadOnlyList<long> TcpFailureEvents { get; }
    IReadOnlyList<long> UdpFailureEvents { get; }
    long TransferEvents { get; }
    long MissingSizeEvents { get; }
    long MissingProcessEvents { get; }
}

public sealed class NetworkTransferSeries
{
    internal NetworkTransferSeries(int count)
    {
        Send = new double[count];
        Receive = new double[count];
        SendCount = new long[count];
        ReceiveCount = new long[count];
    }

    internal double[] Send { get; }
    internal double[] Receive { get; }
    internal long[] SendCount { get; }
    internal long[] ReceiveCount { get; }
    public IReadOnlyList<double> SendBytes => Send;
    public IReadOnlyList<double> ReceiveBytes => Receive;
    public IReadOnlyList<long> SendEvents => SendCount;
    public IReadOnlyList<long> ReceiveEvents => ReceiveCount;
}

public static class NetworkDataSourceExtensions
{
    /// <summary>需 EVENT_TRACE_FLAG_NETWORK_TCPIP；Result 在讀檔完成後可用。</summary>
    public static IPendingResult<INetworkDataSource> UseNetworkData(this EtlFileReader reader, TimeSpan? bucket = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TimeSpan width = bucket ?? TimeSpan.FromSeconds(1);
        if (width <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(bucket));
        var collector = new NetworkDataSourceCollector(width);
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class NetworkDataSourceCollector(TimeSpan bucket) : IEtlReaderPlugin, IPendingResult<INetworkDataSource>
{
    private DeferredTimeGrid? _grid;
    private EtlFileReader? _reader;
    private NetworkAccumulator? _accumulator;
    private bool _completed;

    public INetworkDataSource Result => _completed && _accumulator is not null
        ? _accumulator : throw new InvalidOperationException("尚未完成 ProcessFile()，無法取得網路資料。");

    public void Attach(EtlFileReader reader)
    {
        _grid = new DeferredTimeGrid(bucket);
        _reader = reader;
        _accumulator = null;
        _completed = false;
        reader.TcpIpPacket += OnTransfer;
        reader.UdpIpTransfer += OnTransfer;
        reader.TcpIpRetransmit += OnRetransmit;
        reader.TcpIpFail += OnFailure;
        reader.UdpIpFail += OnFailure;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.TcpIpPacket -= OnTransfer;
        reader.UdpIpTransfer -= OnTransfer;
        reader.TcpIpRetransmit -= OnRetransmit;
        reader.TcpIpFail -= OnFailure;
        reader.UdpIpFail -= OnFailure;
        _reader = null;
    }

    public void Complete(EtlReadResult result)
    {
        _accumulator ??= new NetworkAccumulator(_grid!.Require(result));
        _completed = true;
    }

    private NetworkAccumulator? GetAccumulator()
    {
        if (_accumulator is null && _grid!.TryGet(_reader!.Result) is { } grid)
            _accumulator = new NetworkAccumulator(grid);
        return _accumulator;
    }

    private void OnTransfer(NetworkPacketEventInfo data) => GetAccumulator()?.AddTransfer(data);
    private void OnRetransmit(NetworkPacketEventInfo data) => GetAccumulator()?.AddRetransmit(data.Timestamp);
    private void OnFailure(in NetworkFailEventInfo data) => GetAccumulator()?.AddFailure(data.Timestamp, data.Protocol);
}

internal sealed class NetworkAccumulator : INetworkDataSource
{
    private readonly Dictionary<uint, NetworkTransferSeries> _processes = [];
    private readonly long[] _retransmit;
    private readonly long[] _tcpFailure;
    private readonly long[] _udpFailure;

    public NetworkAccumulator(TimeGrid grid)
    {
        Grid = grid;
        System = new NetworkTransferSeries(grid.Count);
        _retransmit = new long[grid.Count];
        _tcpFailure = new long[grid.Count];
        _udpFailure = new long[grid.Count];
    }

    public TimeGrid Grid { get; }
    public NetworkTransferSeries System { get; }
    public IReadOnlyDictionary<uint, NetworkTransferSeries> Processes => _processes;
    public IReadOnlyList<long> TcpRetransmitEvents => _retransmit;
    public IReadOnlyList<long> TcpFailureEvents => _tcpFailure;
    public IReadOnlyList<long> UdpFailureEvents => _udpFailure;
    public long TransferEvents { get; private set; }
    public long MissingSizeEvents { get; private set; }
    public long MissingProcessEvents { get; private set; }

    public void AddTransfer(NetworkPacketEventInfo data)
    {
        TransferEvents++;
        int index = Grid.IndexOf(data.Timestamp);
        if (index < 0) return;
        bool send = data.Kind == NetworkPacketKind.Send;
        Add(System, index, send, data.Size);
        if (data.Size is null) MissingSizeEvents++;
        if (data.ProcessId is not uint pid)
        {
            MissingProcessEvents++;
            return;
        }
        if (!_processes.TryGetValue(pid, out var process))
            _processes.Add(pid, process = new NetworkTransferSeries(Grid.Count));
        Add(process, index, send, data.Size);
    }

    public void AddRetransmit(DateTime timestamp)
    {
        int index = Grid.IndexOf(timestamp);
        if (index >= 0) _retransmit[index]++;
    }

    public void AddFailure(DateTime timestamp, NetworkProtocol protocol)
    {
        int index = Grid.IndexOf(timestamp);
        if (index >= 0) (protocol == NetworkProtocol.Tcp ? _tcpFailure : _udpFailure)[index]++;
    }

    private static void Add(NetworkTransferSeries series, int index, bool send, uint? size)
    {
        (send ? series.SendCount : series.ReceiveCount)[index]++;
        if (size is uint bytes) (send ? series.Send : series.Receive)[index] += bytes;
    }
}
