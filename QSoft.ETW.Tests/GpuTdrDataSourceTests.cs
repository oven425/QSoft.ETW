using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class GpuTdrDataSourceTests
{
    [Fact]
    public void PreservesDistinctTdrEventsAndUnsupportedPayload()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var source = new GpuTdrAccumulator(new TimeGrid(start, start.AddSeconds(2), TimeSpan.FromSeconds(1)));
        var header = new GpuEventHeader(start, 1, 12, 13, 0, 540, 0, 0, 0, 0, 0, 8);
        source.Add(new GpuTdrEngineTimeoutEvent(header, 1, 2, 3, 4, 5, 6, 7));
        source.Add(new GpuUnparsedEvent(header with { EventId = 548, Timestamp = start.AddSeconds(1), Version = 1 }));

        Assert.Equal(2, source.Events.Count);
        Assert.Equal(1, source.CountsByEventId[540][0]);
        Assert.Equal(1, source.CountsByEventId[548][1]);
        Assert.Equal(1, source.DecodeIncompleteCount);
        Assert.IsType<GpuUnparsedEvent>(source.Events[1]);
    }

    [Fact]
    public void DecoderDoesNotTreatTruncatedTimeoutAsComplete()
    {
        var data = new DxgKrnlEventInfo
        {
            Timestamp = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            RawTimestamp = 1, ProcessId = 1, ThreadId = 1, ProcessorNumber = 0, EventId = 540,
            Version = 0, Opcode = 0, Level = 0, Task = 0, Keyword = 0, PointerSize = 8, Payload = [1]
        };
        Assert.IsType<GpuUnparsedEvent>(EtlFileReader.DecodeGpuEvent(in data));
    }
}
