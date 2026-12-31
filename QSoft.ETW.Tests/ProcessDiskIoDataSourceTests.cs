using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class ProcessDiskIoDataSourceTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void MapsIssuingThreadToProcessAtCompletionTime()
    {
        var threads = new ThreadProcessTimeline();
        threads.Start(12, 42, Start);
        threads.Stop(12, Start.AddSeconds(1));
        threads.Start(12, 99, Start.AddSeconds(2));
        threads.Stop(12, Start.AddSeconds(3));

        Assert.Equal(42u, threads.FindProcessAt(12, Start.AddMilliseconds(500)));
        Assert.Null(threads.FindProcessAt(12, Start.AddSeconds(1)));
        Assert.Equal(99u, threads.FindProcessAt(12, Start.AddSeconds(2)));
        Assert.Null(threads.FindProcessAt(12, Start.AddSeconds(3)));
    }

    [Fact]
    public void DoesNotUseHeaderPidWhenIssuingThreadIsMissingOrUnresolved()
    {
        var grid = new TimeGrid(Start, Start.AddSeconds(1), TimeSpan.FromSeconds(1));
        var source = new ProcessDiskIoAccumulator(grid);
        source.Add(new DiskIoCompleteEventInfo { Timestamp = Start, Kind = DiskIoKind.Read,
            HeaderProcessId = 42, TransferSizeValue = 100 }, null);
        source.Add(new DiskIoCompleteEventInfo { Timestamp = Start, Kind = DiskIoKind.Write,
            HeaderProcessId = 99, IssuingThreadId = 7, TransferSizeValue = 200 }, null);

        Assert.Empty(source.Processes);
        Assert.Equal(2, source.ReadWriteCompletionCount);
        Assert.Equal(1, source.MissingIssuingThreadIdCount);
        Assert.Equal(1, source.UnresolvedIssuingThreadCount);
        Assert.Equal(0, source.ResolvedIssuingThreadCount);
    }

    [Fact]
    public void AggregatesBytesForResolvedIssuingProcessOnly()
    {
        var grid = new TimeGrid(Start, Start.AddSeconds(1), TimeSpan.FromSeconds(1));
        var source = new ProcessDiskIoAccumulator(grid);
        source.Add(new DiskIoCompleteEventInfo { Timestamp = Start, Kind = DiskIoKind.Read,
            IssuingThreadId = 12, TransferSizeValue = 4096 }, 42);
        source.Add(new DiskIoCompleteEventInfo { Timestamp = Start.AddMilliseconds(500), Kind = DiskIoKind.Write,
            IssuingThreadId = 12, TransferSizeValue = 512 }, 42);
        source.Add(new DiskIoCompleteEventInfo { Timestamp = Start, Kind = DiskIoKind.Read,
            IssuingThreadId = 12, TransferSizeValue = null }, 42);

        Assert.Equal(4096, source.Processes[42].ReadBytes[0]);
        Assert.Equal(512, source.Processes[42].WriteBytes[0]);
        Assert.Equal(3, source.ResolvedIssuingThreadCount);
        Assert.Equal(1, source.MissingTransferSizeCount);
    }
}
