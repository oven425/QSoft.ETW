using QSoft.ETW;
using QSoft.ETW.UseAnalyzer.Analysis;

namespace QSoft.ETW.Tests;

public class ProcessCpuRankingTests
{
    [Fact]
    public void DoesNotAssignCpuToANameWhenPidWasReusedWithinWindow()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(2), TimeSpan.FromSeconds(1));
        var cpu = new CpuSchedulingAccumulator(grid);
        cpu.StartThread(new() { Timestamp = start, ThreadId = 10, ProcessId = 42, Opcode = 1, Name = "" });
        cpu.Switch(Switch(start, 0, 10));
        cpu.Switch(Switch(start.AddSeconds(1), 10, 0));
        cpu.Complete(0, 0);
        IProcessDataSource processes = new FakeProcesses(
            [new ProcessRecord { ProcessId = 42, ImageFileName = "first.exe", EndTime = start.AddSeconds(.5) },
             new ProcessRecord { ProcessId = 42, ImageFileName = "second.exe", StartTime = start.AddSeconds(.5) }]);

        ProcessCpuObservation row = Assert.Single(new ProcessCpuRanking(cpu, processes).Rank(0, 1));

        Assert.Equal(1, row.RunningSeconds);
        Assert.True(row.AmbiguousLifetime);
        Assert.Null(row.ImageName);
    }

    [Fact]
    public void UsesUniqueObservedLifetimeAndDoesNotInventMissingNames()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(2), TimeSpan.FromSeconds(1));
        var cpu = new CpuSchedulingAccumulator(grid);
        cpu.StartThread(new() { Timestamp = start, ThreadId = 10, ProcessId = 42, Opcode = 1, Name = "" });
        cpu.Switch(Switch(start, 0, 10));
        cpu.Switch(Switch(start.AddSeconds(1), 10, 0));
        cpu.Complete(0, 0);
        ProcessCpuObservation row = Assert.Single(new ProcessCpuRanking(cpu,
            new FakeProcesses([new ProcessRecord { ProcessId = 42, ImageFileName = "app.exe" }])).Rank(0, 1));
        Assert.Equal("app.exe", row.ImageName);
        Assert.False(row.AmbiguousLifetime);
        Assert.Null(Assert.Single(new ProcessCpuRanking(cpu, new FakeProcesses([])).Rank(0, 1)).ImageName);
    }

    private static CSwitchEventInfo Switch(DateTime time, uint oldThread, uint newThread) =>
        new() { Timestamp = time, ProcessorNumber = 0, OldThreadId = oldThread, NewThreadId = newThread,
            OldThreadState = 0, NewThreadPriority = 0, OldThreadPriority = 0, PreviousCState = 0,
            OldThreadWaitReason = 0, OldThreadWaitMode = 0, OldThreadWaitIdealProcessor = 0, NewThreadWaitTime = 0 };

    private sealed record FakeProcesses(IReadOnlyList<ProcessRecord> Processes) : IProcessDataSource;
}
