using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class LogHistogramTests
{
    [Fact]
    public void ExportsOrderedNonemptyBinsIncludingOverflow()
    {
        var histogram = new LogHistogram();
        histogram.Add(0);
        histogram.Add(1);
        histogram.Add(2);
        histogram.Add(1_000_000_000);
        IReadOnlyList<HistogramBin> bins = histogram.GetBins();
        Assert.Equal(3, bins.Count);
        Assert.Equal(new HistogramBin(1, 2), bins[0]);
        Assert.Equal(new HistogramBin(2, 1), bins[1]);
        Assert.Null(bins[2].UpperBoundMicroseconds);
        Assert.Equal(1, bins[2].Count);
        Assert.Equal(histogram.Count, bins.Sum(bin => bin.Count));
    }

    [Fact]
    public void PercentileApproximatesNearestRankAndMergedHistograms()
    {
        var all = new LogHistogram();
        var first = new LogHistogram();
        var second = new LogHistogram();
        for (int i = 1; i <= 1000; i++)
        {
            all.Add(i);
            (i <= 500 ? first : second).Add(i);
        }
        first.Merge(second);
        Assert.Equal(1000, first.Count);
        Assert.Equal(all.Percentile(0.95), first.Percentile(0.95));
        Assert.InRange(first.Percentile(0.95)!.Value, 950, 1045);
    }

    [Fact]
    public void HandlesEmptyZeroOverflowAndInvalidInputs()
    {
        var histogram = new LogHistogram();
        Assert.Null(histogram.Percentile(0.95));
        histogram.Add(0);
        histogram.Add(1_000_000_000);
        Assert.Equal(1, histogram.Percentile(0));
        Assert.Equal(double.PositiveInfinity, histogram.Percentile(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => histogram.Add(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => histogram.Add(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => histogram.Percentile(1.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => histogram.Percentile(double.NaN));
    }
}
