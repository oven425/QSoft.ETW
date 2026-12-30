using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class TimeGridTests
{
    private static readonly DateTime Start = new(2026, 12, 30, 14, 0, 0, DateTimeKind.Local);

    [Fact]
    public void IndexingUsesHalfOpenTraceInterval()
    {
        var grid = new TimeGrid(Start, Start.AddSeconds(10), TimeSpan.FromSeconds(1));
        Assert.Equal(10, grid.Count);
        Assert.Equal(0, grid.IndexOf(Start));
        Assert.Equal(9, grid.IndexOf(Start.AddSeconds(10).AddTicks(-1)));
        Assert.Equal(-1, grid.IndexOf(Start.AddSeconds(10)));
        Assert.Equal(-1, grid.IndexOf(Start.AddTicks(-1)));
        Assert.Equal(Start.AddSeconds(9), grid.BucketStart(9));
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.BucketStart(10));
    }

    [Fact]
    public void SpreadIntervalClipsAndSplitsAtBucketBoundaries()
    {
        var grid = new TimeGrid(Start, Start.AddSeconds(2.5), TimeSpan.FromSeconds(1));
        var overlaps = new TimeSpan[grid.Count];
        grid.SpreadInterval(Start.AddSeconds(0.5), Start.AddSeconds(3), (i, duration) => overlaps[i] += duration);
        Assert.Equal(new[] { TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(0.5) }, overlaps);

        grid.SpreadInterval(Start.AddSeconds(-1), Start.AddSeconds(0.25), (i, duration) => overlaps[i] += duration);
        Assert.Equal(TimeSpan.FromSeconds(0.75), overlaps[0]);
        grid.SpreadInterval(Start.AddSeconds(3), Start.AddSeconds(4), (_, _) => Assert.Fail("Unexpected overlap"));
    }

    [Fact]
    public void CoarseningPreservesBoundsAndPartialLastBucket()
    {
        var grid = new TimeGrid(Start, Start.AddSeconds(10.5), TimeSpan.FromSeconds(1));
        var coarse = grid.Coarsen(10);
        Assert.Equal(11, grid.Count);
        Assert.Equal(2, coarse.Count);
        Assert.Equal(grid.Start, coarse.Start);
        Assert.Equal(grid.End, coarse.End);
        Assert.Equal(Start.AddSeconds(10), coarse.BucketStart(1));
    }

    [Fact]
    public void RejectsInvalidBoundsWidthsAndKinds()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TimeGrid(Start, Start, TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TimeGrid(Start, Start.AddSeconds(1), TimeSpan.Zero));
        Assert.Throws<ArgumentException>(() => new TimeGrid(Start, DateTime.SpecifyKind(Start.AddSeconds(1), DateTimeKind.Utc), TimeSpan.FromSeconds(1)));
        var grid = new TimeGrid(Start, Start.AddSeconds(1), TimeSpan.FromMilliseconds(1));
        Assert.Throws<ArgumentException>(() => grid.IndexOf(DateTime.SpecifyKind(Start, DateTimeKind.Utc)));
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.SpreadInterval(Start.AddTicks(1), Start, (_, _) => { }));
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.Coarsen(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TimeGrid(Start, Start.AddDays(1), TimeSpan.FromTicks(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TimeGrid(Start, Start.AddSeconds(1), TimeSpan.MaxValue).Coarsen(2));
    }

    [Fact]
    public void FromResultRequiresTraceBounds()
    {
        Assert.Throws<InvalidOperationException>(() => TimeGrid.FromResult(new EtlReadResult(), TimeSpan.FromSeconds(1)));
        var grid = TimeGrid.FromResult(new EtlReadResult { TraceStartTime = Start, TraceEndTime = Start.AddSeconds(2) }, TimeSpan.FromSeconds(1));
        Assert.Equal(2, grid.Count);
    }

    [Fact]
    public void LocalGridUsesElapsedTimeOnTheUtcTimeline()
    {
        DateTime utcStart = new(2026, 11, 1, 5, 30, 0, DateTimeKind.Utc);
        DateTime localStart = utcStart.ToLocalTime();
        DateTime localEnd = utcStart.AddHours(2).ToLocalTime();
        var grid = new TimeGrid(localStart, localEnd, TimeSpan.FromMinutes(30));
        Assert.Equal(4, grid.Count);
        Assert.Equal(2, grid.IndexOf(utcStart.AddHours(1).ToLocalTime()));
        Assert.Equal(utcStart.AddHours(1), grid.BucketStart(2).ToUniversalTime());
    }
}
