using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class HardFaultDataSourceTests
{
    [Fact]
    public void GroupsByCompletionAndThreadWithoutInventingLatency()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var source = new HardFaultAccumulator(new TimeGrid(start, start.AddSeconds(2), TimeSpan.FromSeconds(1)));
        source.Add(Fault(start.AddMilliseconds(10), 123, 4096, 2));
        source.Add(Fault(start.AddMilliseconds(20), 123, 8192, null));
        source.Add(Fault(start.AddSeconds(1.5), 456, 1024, -1));
        Assert.Equal(2, source.Counts[0]);
        Assert.Equal(12288, source.Bytes[0]);
        Assert.Equal(2, source.Threads[123].Counts[0]);
        Assert.Equal(1, source.MissingLatencyCount);
        Assert.Equal(1, source.InvalidLatencyCount);
        Assert.InRange(source.Latency.Percentile(0, 0.95)!.Value, 2000, 2200);
        Assert.Null(source.Latency.Percentile(1, 0.95));
    }

    private static HardFaultEventInfo Fault(DateTime time, uint tid, uint bytes, double? latency) =>
        new() { Timestamp = time, ThreadId = tid, ByteCount = bytes, ElapsedTimeMSec = latency,
            ProcessorNumber = 0, ReadOffset = 0, VirtualAddress = 0, FileObject = 0 };
}
