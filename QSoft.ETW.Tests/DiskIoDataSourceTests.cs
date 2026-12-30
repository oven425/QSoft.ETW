using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class DiskIoDataSourceTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void CountsBytesAndSeparatesResponseFromMatchedLatency()
    {
        var source = new DiskIoAccumulator(new TimeGrid(Start, Start.AddSeconds(3), TimeSpan.FromSeconds(1)));
        source.Add(new DiskIoMatchedOperation
        {
            Initialization = new() { Timestamp = Start.AddSeconds(0.5), Kind = DiskIoKind.Read },
            Completion = new() { Timestamp = Start.AddSeconds(1.5), Kind = DiskIoKind.Read, DiskNumberValue = 2,
                TransferSizeValue = 4096, ResponseTimeMSec = 5 }
        });
        source.Add(new DiskIoMatchedOperation
        {
            Completion = new() { Timestamp = Start.AddSeconds(1.75), Kind = DiskIoKind.Write,
                TransferSizeValue = null }
        });
        source.Complete(3, 1);
        var disk = source.Disks[2];
        Assert.Equal(4096, disk.ReadBytes[1]);
        Assert.Equal(1, disk.CompletedOperations[1]);
        Assert.Equal(0.5, disk.MatchedOutstandingSeconds[0], 5);
        Assert.Equal(0.5, disk.MatchedOutstandingSeconds[1], 5);
        Assert.InRange(disk.ResponseLatency.Percentile(1, 0.95)!.Value, 5000, 5500);
        Assert.InRange(disk.MatchedLatency.Percentile(1, 0.95)!.Value, 1_000_000, 1_100_000);
        Assert.Equal(1, source.MissingDiskNumberCount);
        Assert.Equal(1, source.MissingTransferSizeCount);
        Assert.Equal(3, source.UnmatchedInitializations);
        Assert.Equal(1, source.UnmatchedCompletions);
    }

    [Fact]
    public void InvalidOrMissingDurationsAreNotReportedAsZero()
    {
        var source = new DiskIoAccumulator(new TimeGrid(Start, Start.AddSeconds(2), TimeSpan.FromSeconds(1)));
        source.Add(new DiskIoMatchedOperation
        {
            Initialization = new() { Timestamp = Start.AddSeconds(1.5) },
            Completion = new() { Timestamp = Start.AddSeconds(0.5), DiskNumberValue = 1, ResponseTimeMSec = -1 }
        });
        Assert.Equal(2, source.InvalidDurationCount);
        Assert.Null(source.Disks[1].ResponseLatency.Percentile(0, 0.95));
        Assert.Null(source.Disks[1].MatchedLatency.Percentile(0, 0.95));
    }
}
