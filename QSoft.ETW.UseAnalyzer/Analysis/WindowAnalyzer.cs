using QSoft.ETW;

namespace QSoft.ETW.UseAnalyzer.Analysis;

/// <summary>視窗內已觀察到的資料；不代表完整資源使用率或 provider coverage。</summary>
internal sealed record WindowObservations(
    double DurationSeconds,
    double ObservedCoreSeconds,
    double? ObservedNonIdlePercent,
    double ObservedReadyThreadSeconds,
    double? MinimumAvailableMiB,
    long MemorySamples,
    long ObservedHardFaults,
    double ObservedNetworkSendBytes,
    double ObservedNetworkReceiveBytes,
    long ObservedTcpRetransmitEvents,
    double ObservedDiskReadBytes,
    double ObservedDiskWriteBytes,
    long ObservedDiskCompletions,
    long DiskResponseSamples,
    double? ObservedDiskResponseP95Milliseconds,
    bool DiskResponseP95Overflow);

internal sealed class WindowAnalyzer
{
    private readonly ICpuSchedulingDataSource _cpu;
    private readonly INetworkDataSource _network;
    private readonly IHardFaultDataSource _faults;
    private readonly MemoryUtilizationSeries _memory;
    private readonly DiskIoSeries[] _disks;

    public WindowAnalyzer(ICpuSchedulingDataSource cpu, IDiskIoDataSource disk,
        INetworkDataSource network, IHardFaultDataSource faults, MemoryUtilizationSeries memory)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(disk);
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(faults);
        ArgumentNullException.ThrowIfNull(memory);
        EnsureSameGrid(cpu.Grid, disk.Grid);
        EnsureSameGrid(cpu.Grid, network.Grid);
        EnsureSameGrid(cpu.Grid, faults.Grid);
        EnsureSameGrid(cpu.Grid, memory.AvailableMiB.Grid);
        _cpu = cpu;
        _network = network;
        _faults = faults;
        _memory = memory;
        _disks = [.. disk.Disks.Values, disk.UnknownDisk];
    }

    /// <summary>計算 [startInclusive, endExclusive) 格線範圍內的觀察值。</summary>
    public WindowObservations Analyze(int startInclusive, int endExclusive)
    {
        TimeGrid grid = _cpu.Grid;
        ArgumentOutOfRangeException.ThrowIfNegative(startInclusive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(startInclusive, grid.Count);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(endExclusive, startInclusive);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(endExclusive, grid.Count);
        DateTime start = grid.BucketStart(startInclusive);
        DateTime end = endExclusive == grid.Count ? grid.End : grid.BucketStart(endExclusive);
        double duration = (ToTimelineTime(end) - ToTimelineTime(start)).TotalSeconds;
        double observed = 0, busy = 0, ready = 0, read = 0, write = 0;
        double send = 0, receive = 0;
        double? memoryMinimum = null;
        long completions = 0, memorySamples = 0, faults = 0, retransmits = 0;
        var latency = new LogHistogram();
        foreach (CpuProcessorSeries processor in _cpu.Processors.Values)
        {
            for (int i = startInclusive; i < endExclusive; i++)
            {
                observed += processor.ObservedSeconds[i];
                busy += processor.BusySeconds[i];
            }
        }
        for (int i = startInclusive; i < endExclusive; i++)
        {
            ready += _cpu.ReadySeconds[i];
            send += _network.System.SendBytes[i];
            receive += _network.System.ReceiveBytes[i];
            if (_memory.AvailableMiB.Minimum(i) is double minimum)
                memoryMinimum = Math.Min(memoryMinimum ?? minimum, minimum);
            checked
            {
                faults += _faults.Counts[i];
                retransmits += _network.TcpRetransmitEvents[i];
                memorySamples += _memory.AvailableMiB.Count(i);
            }
        }
        foreach (DiskIoSeries disk in _disks)
        {
            for (int i = startInclusive; i < endExclusive; i++)
            {
                read += disk.ReadBytes[i];
                write += disk.WriteBytes[i];
                checked { completions += disk.CompletedOperations[i]; }
            }
            latency.Merge(disk.ResponseLatency.MergeRange(startInclusive, endExclusive));
        }
        double? p95 = latency.Percentile(.95);
        bool overflow = p95 is double value && double.IsPositiveInfinity(value);
        return new(duration, observed, observed > 0 ? 100 * busy / observed : null,
            ready, memoryMinimum, memorySamples, faults, send, receive, retransmits,
            read, write, completions, latency.Count,
            p95 is double finite && double.IsFinite(finite) ? finite / 1000 : null, overflow);
    }

    private static void EnsureSameGrid(TimeGrid expected, TimeGrid actual)
    {
        if (expected.Start != actual.Start || expected.Start.Kind != actual.Start.Kind ||
            expected.End != actual.End || expected.End.Kind != actual.End.Kind ||
            expected.Bucket != actual.Bucket)
            throw new ArgumentException("資料來源必須使用相同的時間格線。");
    }

    private static DateTime ToTimelineTime(DateTime time) =>
        time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : time;
}
