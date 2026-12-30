using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class NetworkDataSourceTests
{
    [Fact]
    public void GroupsTransferEventsOnceAndRetainsMissingFields()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var source = new NetworkAccumulator(new TimeGrid(start, start.AddSeconds(2), TimeSpan.FromSeconds(1)));
        source.AddTransfer(new() { Timestamp = start, Protocol = NetworkProtocol.Tcp, Kind = NetworkPacketKind.Send, ProcessId = 123, Size = 100 });
        source.AddTransfer(new() { Timestamp = start, Protocol = NetworkProtocol.Udp, Kind = NetworkPacketKind.Receive, ProcessId = 123, Size = 200 });
        source.AddTransfer(new() { Timestamp = start, Kind = NetworkPacketKind.Send, ProcessId = null, Size = null });
        source.AddRetransmit(start);
        source.AddFailure(start, NetworkProtocol.Tcp);
        source.AddFailure(start, NetworkProtocol.Udp);
        Assert.Equal(3, source.TransferEvents);
        Assert.Equal(100, source.System.SendBytes[0]);
        Assert.Equal(200, source.System.ReceiveBytes[0]);
        Assert.Equal(2, source.System.SendEvents[0]);
        Assert.Equal(1, source.Processes[123].SendEvents[0]);
        Assert.Equal(1, source.MissingSizeEvents);
        Assert.Equal(1, source.MissingProcessEvents);
        Assert.Equal(1, source.TcpRetransmitEvents[0]);
        Assert.Equal(1, source.TcpFailureEvents[0]);
        Assert.Equal(1, source.UdpFailureEvents[0]);
    }
}
