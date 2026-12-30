using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class EnergyMeterSeriesTests
{
    [Fact]
    public void WeightsPowerByObservedDurationAndKeepsMissingBucketsUnknown()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(3), TimeSpan.FromSeconds(1));
        IEnergyMeterDataSource source = new FakeMeterSource(
            [Measurement(1, start.AddSeconds(.5), start.AddSeconds(1.5), 100),
             Measurement(1, start.AddSeconds(1.5), start.AddSeconds(2), 100),
             Measurement(2, start, start, 0)]);

        var meters = source.GetEnergyMeterSeries(grid);

        Assert.Equal(100, meters[1].MeanMilliwatts(0));
        Assert.Equal(150, meters[1].MeanMilliwatts(1));
        Assert.Equal(150, meters[1].EnergyMillijoules[1]);
        Assert.Null(meters[1].MeanMilliwatts(2));
        Assert.Null(meters[2].MeanMilliwatts(0));
    }

    [Fact]
    public void RejectsInvalidEnergyInsteadOfProducingAPowerValue()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(1), TimeSpan.FromSeconds(1));
        IEnergyMeterDataSource source = new FakeMeterSource([Measurement(1, start, start.AddSeconds(1), -1)]);
        Assert.Throws<InvalidDataException>(() => source.GetEnergyMeterSeries(grid));
    }

    private static EnergyMeasurementInterval Measurement(ulong id, DateTime start, DateTime end, double energy) =>
        new() { MeterId = id, ChannelName = "meter", StartTime = start, StopTime = end,
            TotalEnergy = energy, TotalPowerMilliwatts = 0 };

    private sealed record FakeMeterSource(IReadOnlyList<EnergyMeasurementInterval> Intervals) : IEnergyMeterDataSource;
}
