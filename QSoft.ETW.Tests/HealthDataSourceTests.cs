using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class HealthDataSourceTests
{
    [Fact]
    public void StoragePreservesHealthEventsWithoutAssumingResetIsAnError()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var source = new StorageHealthAccumulator(new TimeGrid(start, start.AddSeconds(2), TimeSpan.FromSeconds(1)));
        var data = new StorageEventInfo
        {
            Provider = StorageEventProvider.StorPort, Timestamp = start, RawTimestamp = 42, ProcessId = 1, ThreadId = 2,
            EventId = 1, Version = 1, Opcode = 0, Level = 0, Task = 0, Keyword = 0, Kind = StorageEventKind.Reset,
            IsFullyDecoded = false, Fields = new StorageEventFields(new UsbEventFields(), null), Payload = [1]
        };
        source.Add(in data);
        Assert.Equal(1, source.CountsByKind[StorageEventKind.Reset][0]);
        Assert.Equal(StorageEventKind.Reset, source.Events[0].Kind);
        Assert.Null(source.Events[0].SrbStatus);
        Assert.Equal(1, source.DecodeIncompleteCount);
    }

    [Fact]
    public void WheaRetainsDispositionAndUnknownFields()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var source = new WheaAccumulator(new TimeGrid(start, start.AddSeconds(2), TimeSpan.FromSeconds(1)));
        var data = new WheaEventInfo
        {
            Timestamp = start, RawTimestamp = 42, ProcessId = 1, ThreadId = 2, EventId = 19, Version = 0,
            Opcode = 0, Level = 0, Task = 0, Keyword = 0, Kind = WheaEventKind.Processor,
            Disposition = WheaErrorDisposition.Corrected, IsFullyDecoded = false,
            Fields = new WheaEventFields(new UsbEventFields(), null), Payload = [1]
        };
        source.Add(in data);
        Assert.Equal(1, source.CountsByDisposition[WheaErrorDisposition.Corrected][0]);
        Assert.Equal(WheaEventKind.Processor, source.Events[0].Kind);
        Assert.Null(source.Events[0].ValidBits);
        Assert.Equal(1, source.DecodeIncompleteCount);
    }
}
