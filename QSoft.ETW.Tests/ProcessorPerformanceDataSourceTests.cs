using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class ProcessorPerformanceDataSourceTests
{
    [Fact]
    public void SplitsDurationAndWeightsFrequencyWithoutInferringThrottle()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(3), TimeSpan.FromSeconds(1));
        var source = new ProcessorPerformanceAccumulator(grid);
        source.Add(new() { Timestamp = start.AddSeconds(1.5), Group = 1, Number = 2,
            DurationInUs = 1_000_000, DeliveredFrequency = 50 });
        source.Add(new() { Timestamp = start.AddSeconds(2), Group = 1, Number = 2,
            DurationInUs = 500_000, DeliveredFrequency = 100 });
        source.Add(new() { Timestamp = start, Group = 1, Number = 2, DurationInUs = 0 });

        ProcessorPerformanceSeries series = source.Processors[(1, 2)];
        Assert.Equal(50, series.MeanFrequencyPercent(0));
        Assert.Equal(75, series.MeanFrequencyPercent(1));
        Assert.Null(series.MeanFrequencyPercent(2));
        Assert.Equal(1, source.InvalidDurationCount);
    }
}
