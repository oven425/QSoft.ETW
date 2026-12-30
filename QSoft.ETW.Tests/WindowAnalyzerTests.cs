using QSoft.ETW;
using QSoft.ETW.UseAnalyzer.Analysis;

namespace QSoft.ETW.Tests;

public class WindowAnalyzerTests
{
    [Fact]
    public void MergesResponseSamplesAndWeightsCpuByObservedCoreTime()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(2.5), TimeSpan.FromSeconds(1));
        var cpu = new CpuSchedulingAccumulator(grid);
        cpu.Switch(Switch(start.AddSeconds(.25), 0, 10));
        cpu.Switch(Switch(start.AddSeconds(1.25), 10, 0));
        cpu.Complete(0, 0);
        var disk = new DiskIoAccumulator(grid);
        disk.Add(new DiskIoMatchedOperation
        {
            Completion = new() { Timestamp = start.AddSeconds(.5), Kind = DiskIoKind.Read,
                DiskNumberValue = 1, TransferSizeValue = 4096, ResponseTimeMSec = 5 }
        });
        disk.Add(new DiskIoMatchedOperation
        {
            Completion = new() { Timestamp = start.AddSeconds(1.5), Kind = DiskIoKind.Write,
                TransferSizeValue = 2048, ResponseTimeMSec = 20 }
        });

        WindowObservations result = CreateAnalyzer(cpu, disk).Analyze(0, 3);

        Assert.Equal(2.5, result.DurationSeconds);
        Assert.Equal(2.25, result.ObservedCoreSeconds, 5);
        Assert.Equal(100 / 2.25, result.ObservedNonIdlePercent!.Value, 5);
        Assert.Equal(4096, result.ObservedDiskReadBytes);
        Assert.Equal(2048, result.ObservedDiskWriteBytes);
        Assert.Equal(2, result.DiskResponseSamples);
        Assert.InRange(result.ObservedDiskResponseP95Milliseconds!.Value, 20, 22);
        Assert.False(result.DiskResponseP95Overflow);
    }

    [Fact]
    public void RejectsMismatchedGridsAndInvalidWindows()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(2), TimeSpan.FromSeconds(1));
        var other = new TimeGrid(start, start.AddSeconds(3), TimeSpan.FromSeconds(1));
        var cpu = new CpuSchedulingAccumulator(grid);
        Assert.Throws<ArgumentException>(() => CreateAnalyzer(cpu, new DiskIoAccumulator(other)));
        var analyzer = CreateAnalyzer(cpu, new DiskIoAccumulator(grid));
        Assert.Throws<ArgumentOutOfRangeException>(() => analyzer.Analyze(1, 1));
        Assert.Null(analyzer.Analyze(0, 1).ObservedNonIdlePercent);
    }

    [Fact]
    public void ReportsHistogramOverflowWithoutReturningInfinity()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(1), TimeSpan.FromSeconds(1));
        var disk = new DiskIoAccumulator(grid);
        disk.Add(new DiskIoMatchedOperation
        {
            Completion = new() { Timestamp = start, ResponseTimeMSec = 200_000 }
        });

        WindowObservations result = CreateAnalyzer(new CpuSchedulingAccumulator(grid), disk).Analyze(0, 1);
        Assert.True(result.DiskResponseP95Overflow);
        Assert.Null(result.ObservedDiskResponseP95Milliseconds);
    }

    [Fact]
    public void CombinesMemorySamplesNetworkAndFaultEvents()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(3), TimeSpan.FromSeconds(1));
        var network = new NetworkAccumulator(grid);
        network.AddTransfer(new() { Timestamp = start, Kind = NetworkPacketKind.Send, Size = 100 });
        network.AddTransfer(new() { Timestamp = start.AddSeconds(1), Kind = NetworkPacketKind.Receive, Size = 200 });
        network.AddRetransmit(start.AddSeconds(1));
        var faults = new HardFaultAccumulator(grid);
        faults.Add(new HardFaultEventInfo { Timestamp = start, ThreadId = 1, ByteCount = 4096,
            ProcessorNumber = 0, ReadOffset = 0, VirtualAddress = 0, FileObject = 0 });
        var memory = new MemoryUtilizationSeries(grid);
        memory.AvailableMiB.Add(0, 80);
        memory.AvailableMiB.Add(1, 20);
        memory.AvailableMiB.Add(1, 40);
        var analyzer = new WindowAnalyzer(new CpuSchedulingAccumulator(grid), new DiskIoAccumulator(grid),
            network, faults, memory);

        WindowObservations result = analyzer.Analyze(0, 2);

        Assert.Equal(20, result.MinimumAvailableMiB);
        Assert.Equal(3, result.MemorySamples);
        Assert.Equal(1, result.ObservedHardFaults);
        Assert.Equal(100, result.ObservedNetworkSendBytes);
        Assert.Equal(200, result.ObservedNetworkReceiveBytes);
        Assert.Equal(1, result.ObservedTcpRetransmitEvents);
        Assert.Null(analyzer.Analyze(2, 3).MinimumAvailableMiB);
    }

    [Fact]
    public void MissingPageSizeLeavesMemoryUnknownEvenWhenOtherDataIsAvailable()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(1), TimeSpan.FromSeconds(1));
        var analyzer = new WindowAnalyzer(new CpuSchedulingAccumulator(grid), new DiskIoAccumulator(grid),
            new NetworkAccumulator(grid), new HardFaultAccumulator(grid), null);
        WindowObservations result = analyzer.Analyze(0, 1);
        Assert.Null(result.MinimumAvailableMiB);
        Assert.Equal(0, result.MemorySamples);
    }

    private static WindowAnalyzer CreateAnalyzer(ICpuSchedulingDataSource cpu, IDiskIoDataSource disk) =>
        new(cpu, disk, new NetworkAccumulator(cpu.Grid), new HardFaultAccumulator(cpu.Grid),
            new MemoryUtilizationSeries(cpu.Grid));

    private static CSwitchEventInfo Switch(DateTime time, uint oldThread, uint newThread) =>
        new() { Timestamp = time, ProcessorNumber = 0, OldThreadId = oldThread, NewThreadId = newThread,
            OldThreadState = 0, NewThreadPriority = 0, OldThreadPriority = 0, PreviousCState = 0,
            OldThreadWaitReason = 0, OldThreadWaitMode = 0, OldThreadWaitIdealProcessor = 0, NewThreadWaitTime = 0 };
}
