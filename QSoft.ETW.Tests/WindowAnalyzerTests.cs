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

        WindowObservations result = new WindowAnalyzer(cpu, disk).Analyze(0, 3);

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
        Assert.Throws<ArgumentException>(() => new WindowAnalyzer(cpu, new DiskIoAccumulator(other)));
        var analyzer = new WindowAnalyzer(cpu, new DiskIoAccumulator(grid));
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

        WindowObservations result = new WindowAnalyzer(new CpuSchedulingAccumulator(grid), disk).Analyze(0, 1);
        Assert.True(result.DiskResponseP95Overflow);
        Assert.Null(result.ObservedDiskResponseP95Milliseconds);
    }

    private static CSwitchEventInfo Switch(DateTime time, uint oldThread, uint newThread) =>
        new() { Timestamp = time, ProcessorNumber = 0, OldThreadId = oldThread, NewThreadId = newThread,
            OldThreadState = 0, NewThreadPriority = 0, OldThreadPriority = 0, PreviousCState = 0,
            OldThreadWaitReason = 0, OldThreadWaitMode = 0, OldThreadWaitIdealProcessor = 0, NewThreadWaitTime = 0 };
}
