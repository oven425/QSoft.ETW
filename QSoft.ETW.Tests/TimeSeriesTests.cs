using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class TimeSeriesTests
{
    [Fact]
    public void HistogramRangeCombinesSamplesInsteadOfAveragingPercentiles()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(3), TimeSpan.FromSeconds(1));
        var series = new HistogramSeries(grid);
        for (int i = 0; i < 99; i++)
            series.Add(0, 10);
        series.Add(1, 1000);

        LogHistogram merged = series.MergeRange(0, 2);

        Assert.Equal(100, merged.Count);
        Assert.Equal(series.Percentile(0, .95), merged.Percentile(.95));
        Assert.Equal(100, series.GetBins(0).Sum(bin => bin.Count) + series.GetBins(1).Sum(bin => bin.Count));
        Assert.Empty(series.GetBins(2));
        Assert.Null(series.MergeRange(2, 3).Percentile(.95));
        Assert.Throws<ArgumentOutOfRangeException>(() => series.MergeRange(2, 1));
    }

    private static TimeGrid Grid() =>
        new(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 1, 1, 0, 0, 5, 500, DateTimeKind.Utc), TimeSpan.FromSeconds(1));

    [Fact]
    public void CoarseningPreservesCountsAndWeightedSampleMean()
    {
        var series = new TimeSeries(Grid());
        series.Add(0, 0);
        series.Add(0, 2);
        series.Add(1, 7);
        series.Add(4, -4);
        var coarse = series.Coarsen(2);
        Assert.Equal(3, coarse.Grid.Count);
        Assert.Equal(3, coarse.Count(0));
        Assert.Equal(9, coarse.Sum(0));
        Assert.Equal(3, coarse.Mean(0));
        Assert.Equal(0, coarse.Minimum(0));
        Assert.Equal(7, coarse.Maximum(0));
        Assert.Null(coarse.Sum(1));
        Assert.Null(coarse.Mean(1));
        Assert.Equal(-4, coarse.Sum(2));
    }

    [Fact]
    public void InvalidSamplesAndOverflowDoNotModifyExistingValues()
    {
        var series = new TimeSeries(Grid());
        series.Add(0, double.MaxValue);
        Assert.Throws<OverflowException>(() => series.Add(0, double.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => series.Add(0, double.NaN));
        Assert.Equal(1, series.Count(0));
        Assert.Equal(double.MaxValue, series.Sum(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => series.Coarsen(0));
    }

    [Fact]
    public void HistogramCoarseningMergesSamplesInsteadOfPercentiles()
    {
        var series = new HistogramSeries(Grid());
        for (int i = 0; i < 100; i++)
            series.Add(0, 1);
        series.Add(1, 1000);
        var coarse = series.Coarsen(2);
        Assert.Equal(101, coarse.Count(0));
        Assert.Equal(1, coarse.Percentile(0, 0.95));
        Assert.Null(coarse.Percentile(1, 0.95));
        Assert.Throws<ArgumentOutOfRangeException>(() => coarse.Percentile(1, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => series.Add(1, double.PositiveInfinity));
    }
}
