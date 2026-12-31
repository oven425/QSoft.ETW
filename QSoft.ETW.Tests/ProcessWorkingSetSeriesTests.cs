using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class ProcessWorkingSetSeriesTests
{
    [Fact]
    public void GroupsWorkingSetSnapshotsAndPreservesMissingBuckets()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(3), TimeSpan.FromSeconds(1));
        IProcessWorkingSetDataSource source = new FakeSource([
            new(start.AddMilliseconds(100), [
                new() { ProcessId = 42, WorkingSetPageCount = 256, PrivateWorkingSetPageCount = 128 },
                new() { ProcessId = 0, WorkingSetPageCount = 512, PrivateWorkingSetPageCount = 256 }]),
            new(start.AddMilliseconds(500), [
                new() { ProcessId = 42, WorkingSetPageCount = 512, PrivateWorkingSetPageCount = 256 }]),
            new(start.AddSeconds(2), [new() { ProcessId = 42, WorkingSetPageCount = 1024, PrivateWorkingSetPageCount = 512 }]),
            new(start.AddSeconds(3), [new() { ProcessId = 42, WorkingSetPageCount = 4096, PrivateWorkingSetPageCount = 2048 }])
        ]);

        var series = source.GetProcessWorkingSetSeries(grid, 4096);
        Assert.Equal(2, series[42].WorkingSetMiB.Count(0));
        Assert.Equal(2, series[42].WorkingSetMiB.Maximum(0));
        Assert.Equal(1, series[42].PrivateWorkingSetMiB.Maximum(0));
        Assert.Null(series[42].WorkingSetMiB.Maximum(1));
        Assert.Equal(4, series[42].WorkingSetMiB.Maximum(2));
        Assert.Single(series);
    }

    [Fact]
    public void RejectsUnknownPageSizeAndNegativeWorkingSet()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(1), TimeSpan.FromSeconds(1));
        IProcessWorkingSetDataSource source = new FakeSource([
            new(start, [new() { ProcessId = 42, WorkingSetPageCount = -1 }])
        ]);
        Assert.Throws<ArgumentOutOfRangeException>(() => source.GetProcessWorkingSetSeries(grid, 0));
        Assert.Throws<InvalidDataException>(() => source.GetProcessWorkingSetSeries(grid, 4096));
    }

    [Fact]
    public void MergesSplitSnapshotChunksBeforeBucketingAcrossBoundary()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(2), TimeSpan.FromSeconds(1));
        IProcessWorkingSetDataSource source = new FakeSource([
            new(start.AddMilliseconds(1010), [new() { ProcessId = 42, WorkingSetPageCount = 256,
                PrivateWorkingSetPageCount = 128 }]),
            new(start.AddMilliseconds(990), [new() { ProcessId = 43, WorkingSetPageCount = 512,
                PrivateWorkingSetPageCount = 256 }])
        ]);
        var series = source.GetProcessWorkingSetSeries(grid, 4096);
        Assert.Equal(1, series[42].WorkingSetMiB.Count(0));
        Assert.Equal(0, series[42].WorkingSetMiB.Count(1));
        Assert.Equal(1, series[43].WorkingSetMiB.Count(0));
        Assert.Equal(0, series[43].WorkingSetMiB.Count(1));
    }

    private sealed record FakeSource(IReadOnlyList<ProcessWorkingSetSnapshot> Snapshots) : IProcessWorkingSetDataSource;
}
