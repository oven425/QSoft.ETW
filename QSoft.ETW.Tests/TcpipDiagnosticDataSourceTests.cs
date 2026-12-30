using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class TcpipDiagnosticDataSourceTests
{
    [Fact]
    public void CopiesCallbackMetadataAndCountsDiagnosticsWithoutAssumingPackets()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var source = new TcpipDiagnosticAccumulator(new TimeGrid(start, start.AddSeconds(2), TimeSpan.FromSeconds(1)));
        var info = new TcpipDiagnosticEventInfo
        {
            Timestamp = start, RawTimestamp = 42, ProcessId = 100, ThreadId = 200, EventId = 1214,
            Version = 0, Opcode = 0, Level = 0, Task = 0, Keyword = 0, Kind = TcpipDiagnosticKind.Drop,
            IsFullyDecoded = false, Fields = new TcpipDiagnosticFields(new UsbEventFields(), null), Payload = [1, 2]
        };
        source.Add(in info);
        Assert.Equal(1214, source.Events[0].EventId);
        Assert.Equal(100u, source.Events[0].HeaderProcessId);
        Assert.Null(source.Events[0].PayloadProcessId);
        Assert.Null(source.Events[0].PacketCount);
        Assert.Equal(1, source.CountsByKind[TcpipDiagnosticKind.Drop][0]);
        Assert.Equal(1, source.DecodeIncompleteCount);
        var other = new TcpipDiagnosticEventInfo
        {
            Timestamp = start, RawTimestamp = 43, ProcessId = 100, ThreadId = 200, EventId = 9999,
            Version = 0, Opcode = 0, Level = 0, Task = 0, Keyword = 0, Kind = TcpipDiagnosticKind.Other,
            IsFullyDecoded = true, Fields = new TcpipDiagnosticFields(new UsbEventFields(), null), Payload = []
        };
        source.Add(in other);
        Assert.Single(source.Events);
        Assert.Equal(2, source.EventCount);
        Assert.Equal(1, source.CountsByKind[TcpipDiagnosticKind.Other][0]);
    }
}
