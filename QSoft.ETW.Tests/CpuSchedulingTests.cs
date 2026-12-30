using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class CpuSchedulingTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void BuildsRunningWaitAndReadyIntervalsAcrossBuckets()
    {
        var cpu = new CpuSchedulingAccumulator(new TimeGrid(Start, Start.AddSeconds(4), TimeSpan.FromSeconds(1)));
        cpu.StartThread(Thread(0, 10, 100));
        cpu.StartThread(Thread(0, 20, 200));
        cpu.Switch(Switch(0.25, 0, 10, 0));
        cpu.Switch(Switch(0.75, 10, 20, 5));
        cpu.Ready(Ready(1.25, 10));
        cpu.Switch(Switch(1.75, 20, 10, 1));
        cpu.Complete(0, 0);

        Assert.Equal(0.75, cpu.Processors[0].ObservedSeconds[0], 5);
        Assert.Equal(0.75, cpu.Processors[0].BusySeconds[0], 5);
        Assert.Equal(0.5, cpu.Processes[100].RunningSeconds[0], 5);
        Assert.Equal(0.25, cpu.Processes[100].WaitingSeconds[0], 5);
        Assert.Equal(0.25, cpu.Processes[100].WaitingSeconds[1], 5);
        Assert.Equal(0.5, cpu.Processes[100].ReadySeconds[1], 5);
        Assert.Equal(0.25, cpu.Processes[200].ReadySeconds[1], 5);
        Assert.Equal(1, cpu.CompletedReadyLatency.Count(1));
        Assert.InRange(cpu.CompletedReadyLatency.Percentile(1, 0.95)!.Value, 500_000, 550_000);
        Assert.Equal(1, cpu.IncompleteReadyIntervals);
    }

    [Fact]
    public void MismatchesAndMissingTransitionsAreNotFabricated()
    {
        var cpu = new CpuSchedulingAccumulator(new TimeGrid(Start, Start.AddSeconds(3), TimeSpan.FromSeconds(1)));
        cpu.StartThread(Thread(0, 10, 100));
        cpu.Switch(Switch(0.1, 0, 10, 0));
        cpu.Switch(Switch(0.5, 99, 10, 5));
        cpu.Switch(Switch(0.6, 10, 0, 5));
        cpu.Switch(Switch(1, 0, 10, 0));
        cpu.Switch(Switch(0.9, 10, 0, 5));
        cpu.Complete(2, 1);
        Assert.Equal(1, cpu.MismatchedSwitches);
        Assert.Equal(1, cpu.MissingReadyTransitions);
        Assert.Equal(1, cpu.OutOfOrderEvents);
        Assert.Equal(2u, cpu.EventsLost);
        Assert.Equal(1u, cpu.BuffersLost);
        Assert.Equal(0.1, cpu.Processes[100].RunningSeconds[0], 5);
    }

    [Fact]
    public void StandbyAndDuplicateReadyDoNotLoseEarliestObservedReadyTime()
    {
        var cpu = new CpuSchedulingAccumulator(new TimeGrid(Start, Start.AddSeconds(3), TimeSpan.FromSeconds(1)));
        cpu.StartThread(Thread(0, 10, 100));
        cpu.Switch(Switch(0.1, 0, 10, 0));
        cpu.Switch(Switch(0.5, 10, 0, 3));
        cpu.Ready(Ready(0.6, 10));
        cpu.Switch(Switch(1, 0, 10, 0));
        cpu.Complete(0, 0);
        Assert.Equal(1, cpu.DuplicateReadyEvents);
        Assert.Equal(0.5, cpu.Processes[100].ReadySeconds[0], 5);
        Assert.Equal(1, cpu.CompletedReadyLatency.Count(1));
    }

    private static ThreadStartStopEventInfo Thread(double seconds, uint tid, uint pid) =>
        new() { Timestamp = Start.AddSeconds(seconds), ThreadId = tid, ProcessId = pid, Opcode = 1, Name = "" };

    private static ReadyThreadEventInfo Ready(double seconds, uint tid) =>
        new() { Timestamp = Start.AddSeconds(seconds), ProcessorNumber = 0, ReadiedThreadId = tid,
            AdjustReason = 0, AdjustIncrement = 0, Flags = ReadyThreadFlags.None };

    private static CSwitchEventInfo Switch(double seconds, uint oldTid, uint newTid, int oldState) =>
        new() { Timestamp = Start.AddSeconds(seconds), ProcessorNumber = 0, OldThreadId = oldTid, NewThreadId = newTid,
            OldThreadState = oldState, NewThreadPriority = 0, OldThreadPriority = 0, PreviousCState = 0,
            OldThreadWaitReason = 0, OldThreadWaitMode = 0, OldThreadWaitIdealProcessor = 0, NewThreadWaitTime = 0 };
}
