using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class MemoryUtilizationSeriesTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void GroupsSnapshotsWithoutFillingMissingBuckets()
    {
        var grid = new TimeGrid(Start, Start.AddSeconds(3), TimeSpan.FromSeconds(1));
        IMemoryUtilizationDataSource source = new FakeMemorySource(
        [
            Snapshot(Start.AddMilliseconds(100), 1, 2, 4, [3, 2]),
            Snapshot(Start.AddMilliseconds(500), 2, 3, 8, [1]),
            Snapshot(Start.AddSeconds(3), 100, 100, 100, [100])
        ]);
        var series = source.GetMemorySeries(grid, 1_048_576);
        Assert.Equal(6, series.AvailableMiB.Minimum(0));
        Assert.Equal(8, series.AvailableMiB.Maximum(0));
        Assert.Equal(8, series.CommitMiB.Maximum(0));
        Assert.Equal(3, series.StandbyMiB.Mean(0));
        Assert.Null(series.AvailableMiB.Mean(1));
        Assert.Equal(2, series.AvailableMiB.Count(0));
    }

    [Fact]
    public void RejectsUnknownPageSizeAndInvalidSnapshot()
    {
        var grid = new TimeGrid(Start, Start.AddSeconds(1), TimeSpan.FromSeconds(1));
        IMemoryUtilizationDataSource source = new FakeMemorySource([Snapshot(Start, -1, 0, 0, [])]);
        Assert.Throws<ArgumentOutOfRangeException>(() => source.GetMemorySeries(grid, 0));
        Assert.Throws<InvalidDataException>(() => source.GetMemorySeries(grid, 4096));
    }

    private static MemoryUtilizationEventInfo Snapshot(DateTime time, long zero, long free, long commit, long[] standby) =>
        new() { Timestamp = time, PriorityLevels = 0, ZeroPageCount = zero, FreePageCount = free,
            CommitPageCount = commit, StandbyPriorityPageCounts = standby };

    private sealed record FakeMemorySource(IReadOnlyList<MemoryUtilizationEventInfo> Snapshots) : IMemoryUtilizationDataSource;
}
