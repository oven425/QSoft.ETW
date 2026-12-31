using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class ProcessHardFaultDataSourceTests
{
    [Fact]
    public void AggregatesPerProcessFaultsAndPreservesUnresolvedThreadCount()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(1), TimeSpan.FromSeconds(1));
        var source = new ProcessHardFaultAccumulator(grid);
        var attributed = Fault(start, 11, 4096);
        var unresolved = Fault(start.AddMilliseconds(500), 99, 8192);

        source.Add(in attributed, 42);
        source.Add(in unresolved, null);

        Assert.Equal(1, source.Processes[42].Counts[0]);
        Assert.Equal(4096, source.Processes[42].Bytes[0]);
        Assert.Equal(2, source.EventCount);
        Assert.Equal(1, source.ResolvedThreadCount);
        Assert.Equal(1, source.UnresolvedThreadCount);
    }

    private static HardFaultEventInfo Fault(DateTime timestamp, uint threadId, uint bytes) => new()
    {
        Timestamp = timestamp,
        ThreadId = threadId,
        ByteCount = bytes,
        ProcessorNumber = 0,
        ReadOffset = 0,
        VirtualAddress = 0,
        FileObject = 0
    };
}
