using QSoft.ETW;
using QSoft.ETW.UseAnalyzer.Analysis;

namespace QSoft.ETW.Tests;

public class TraceEvidenceTests
{
    [Fact]
    public void EmptyEventsDoNotClaimCaptureOrCompleteness()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(1), TimeSpan.FromSeconds(1));
        var cpu = new CpuSchedulingAccumulator(grid);
        TraceEvidence evidence = TraceEvidence.Create(cpu, new DiskIoAccumulator(grid),
            new NetworkAccumulator(grid), new HardFaultAccumulator(grid), new FakeMemory([]), 0);

        Assert.False(evidence.Cpu.HasObservations);
        Assert.False(evidence.Network.HasObservations);
        Assert.Contains("CSwitch", evidence.ReadyThread.Limitations[0]);
    }

    [Fact]
    public void LossAndMissingPageSizeAreExposedEvenWhenEventsExist()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(1), TimeSpan.FromSeconds(1));
        var cpu = new CpuSchedulingAccumulator(grid);
        cpu.Complete(2, 0);
        IMemoryUtilizationDataSource memory = new FakeMemory(
            [new MemoryUtilizationEventInfo { Timestamp = start, PriorityLevels = 0 }]);
        TraceEvidence evidence = TraceEvidence.Create(cpu, new DiskIoAccumulator(grid),
            new NetworkAccumulator(grid), new HardFaultAccumulator(grid), memory, 0);

        Assert.True(evidence.Cpu.IsKnownIncomplete);
        Assert.True(evidence.Memory.HasObservations);
        Assert.True(evidence.Memory.IsKnownIncomplete);
        Assert.Contains(evidence.Memory.Limitations, message => message.Contains("分頁大小"));
        Assert.True(evidence.Disk.IsKnownIncomplete);
    }

    private sealed record FakeMemory(IReadOnlyList<MemoryUtilizationEventInfo> Snapshots) : IMemoryUtilizationDataSource;
}
