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

    [Fact]
    public void StreamingEventsMatchIntervalSeriesAcrossBoundariesAndMissingTimes()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(3), TimeSpan.FromSeconds(1));
        var streaming = new StreamingInterruptSeriesAccumulator(grid);
        streaming.AddIsr(Isr(1, start.AddSeconds(.5), start.AddSeconds(1.5), 1000));
        streaming.AddIsr(Isr(2, start.AddSeconds(.5), start.AddSeconds(1), null));
        streaming.AddIsr(Isr(4, null, start.AddSeconds(2), 1));
        streaming.AddDpc(Dpc(1, start.AddSeconds(.9), start.AddSeconds(1.1), 200), EtlDeferredProcedureCallType.Normal);
        streaming.AddDpc(Dpc(2, start, start.AddTicks(1000), .1), EtlDeferredProcedureCallType.ThreadedDpc);
        streaming.AddDpc(Dpc(2, start.AddSeconds(2.5), start.AddSeconds(3), 500), EtlDeferredProcedureCallType.Timer);
        streaming.AddDpc(Dpc(3, start, start.AddSeconds(1), -1), EtlDeferredProcedureCallType.Normal);

        IInterruptHandlingDataSource legacy = new FakeInterruptSource(
            [new InterruptServiceRoutineInterval { Processor = 1, StartTime = start.AddSeconds(.5), StopTime = start.AddSeconds(1.5) },
             new InterruptServiceRoutineInterval { Processor = 2, StartTime = start.AddSeconds(1), StopTime = start.AddSeconds(1) },
             new InterruptServiceRoutineInterval { Processor = 4, StartTime = start.AddSeconds(2), StopTime = start.AddSeconds(2) }],
            [new DeferredProcedureCallInterval { Processor = 1, StartTime = start.AddSeconds(.9), StopTime = start.AddSeconds(1.1), CallType = EtlDeferredProcedureCallType.Normal },
             new DeferredProcedureCallInterval { Processor = 2, StartTime = start, StopTime = start.AddTicks(1000), CallType = EtlDeferredProcedureCallType.ThreadedDpc },
             new DeferredProcedureCallInterval { Processor = 2, StartTime = start.AddSeconds(2.5), StopTime = start.AddSeconds(3), CallType = EtlDeferredProcedureCallType.Timer },
             new DeferredProcedureCallInterval { Processor = 3, StartTime = start.AddSeconds(1), StopTime = start.AddSeconds(1), CallType = EtlDeferredProcedureCallType.Normal }]);
        var expected = legacy.GetInterruptSeries(grid);

        Assert.Equal(3, streaming.IsrEvents);
        Assert.Equal(4, streaming.DpcEvents);
        Assert.Equal(expected.Keys.Order(), streaming.Processors.Keys.Order());
        foreach (byte processor in expected.Keys)
        {
            InterruptProcessorSeries actual = streaming.Processors[processor];
            InterruptProcessorSeries reference = expected[processor];
            for (int i = 0; i < grid.Count; i++)
            {
                AssertSeries(reference.IsrSeconds, actual.IsrSeconds, i);
                foreach (EtlDeferredProcedureCallType type in Enum.GetValues<EtlDeferredProcedureCallType>())
                    AssertSeries(reference.DpcSeconds[type], actual.DpcSeconds[type], i);
                Assert.Equal(reference.LongDpcCompletions[i], actual.LongDpcCompletions[i]);
            }
        }

        static InterruptEventInfo Isr(byte processor, DateTime? initial, DateTime stop, double? elapsed) =>
            new() { Timestamp = stop, ProcessorNumber = processor, EventId = 0, Version = 0, Opcode = 0,
                InitialTimestamp = initial, ElapsedTimeMSec = elapsed };
        static DpcEventInfo Dpc(byte processor, DateTime initial, DateTime stop, double? elapsed) =>
            new() { Timestamp = stop, ProcessorNumber = processor, EventId = 0, Version = 0, Opcode = 0,
                InitialTimestamp = initial, ElapsedTimeMSec = elapsed };
        static void AssertSeries(TimeSeries expected, TimeSeries actual, int index)
        {
            Assert.Equal(expected.Count(index), actual.Count(index));
            Assert.Equal(expected.Sum(index), actual.Sum(index));
            Assert.Equal(expected.Minimum(index), actual.Minimum(index));
            Assert.Equal(expected.Maximum(index), actual.Maximum(index));
        }
    }

    private sealed record FakeInterruptSource(
        IReadOnlyList<InterruptServiceRoutineInterval> InterruptServiceRoutines,
        IReadOnlyList<DeferredProcedureCallInterval> DeferredProcedureCalls) : IInterruptHandlingDataSource;
}
