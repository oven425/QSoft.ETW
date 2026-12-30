using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class InterruptHandlingSeriesTests
{
    [Fact]
    public void SplitsIntervalsAndCountsLongDpcInCompletionBucket()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(3), TimeSpan.FromSeconds(1));
        IInterruptHandlingDataSource source = new FakeInterruptSource(
            [new InterruptServiceRoutineInterval
                { Processor = 1, StartTime = start.AddSeconds(.5), StopTime = start.AddSeconds(1.5) }],
            [new DeferredProcedureCallInterval
                { Processor = 1, StartTime = start.AddSeconds(.9), StopTime = start.AddSeconds(1.1),
                    CallType = EtlDeferredProcedureCallType.Normal },
             new DeferredProcedureCallInterval
                { Processor = 2, StartTime = start, StopTime = start.AddTicks(1000),
                    CallType = EtlDeferredProcedureCallType.ThreadedDpc }]);

        var result = source.GetInterruptSeries(grid);

        Assert.Equal(.5, result[1].IsrSeconds.Sum(0));
        Assert.Equal(.5, result[1].IsrSeconds.Sum(1));
        Assert.Equal(.1, result[1].DpcSeconds[EtlDeferredProcedureCallType.Normal].Sum(0));
        Assert.Equal(.1, result[1].DpcSeconds[EtlDeferredProcedureCallType.Normal].Sum(1));
        Assert.Equal(1, result[1].LongDpcCompletions[1]);
        Assert.Equal(0, result[2].LongDpcCompletions[0]);
        Assert.Null(result[1].IsrSeconds.Sum(2));
    }

    private sealed record FakeInterruptSource(
        IReadOnlyList<InterruptServiceRoutineInterval> InterruptServiceRoutines,
        IReadOnlyList<DeferredProcedureCallInterval> DeferredProcedureCalls) : IInterruptHandlingDataSource;
}
