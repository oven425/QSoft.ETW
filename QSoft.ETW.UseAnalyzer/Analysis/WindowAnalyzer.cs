using QSoft.ETW;

namespace QSoft.ETW.UseAnalyzer.Analysis;

/// <summary>視窗內已觀察到的資料；不代表完整資源使用率或 provider coverage。</summary>
internal sealed record WindowObservations(
    double DurationSeconds,
    double ObservedCoreSeconds,
    double? ObservedNonIdlePercent,
    double ObservedReadyThreadSeconds,
    double ObservedDiskReadBytes,
    double ObservedDiskWriteBytes,
    long ObservedDiskCompletions,
    long DiskResponseSamples,
    double? ObservedDiskResponseP95Milliseconds,
    bool DiskResponseP95Overflow);

internal sealed class WindowAnalyzer
{
    private readonly ICpuSchedulingDataSource _cpu;
    private readonly DiskIoSeries[] _disks;

    public WindowAnalyzer(ICpuSchedulingDataSource cpu, IDiskIoDataSource disk)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(disk);
        if (cpu.Grid.Start != disk.Grid.Start || cpu.Grid.Start.Kind != disk.Grid.Start.Kind ||
            cpu.Grid.End != disk.Grid.End || cpu.Grid.End.Kind != disk.Grid.End.Kind ||
            cpu.Grid.Bucket != disk.Grid.Bucket)
            throw new ArgumentException("資料來源必須使用相同的時間格線。", nameof(disk));
        _cpu = cpu;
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
        long completions = 0;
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
            ready += _cpu.ReadySeconds[i];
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
            ready, read, write, completions, latency.Count,
            p95 is double finite && double.IsFinite(finite) ? finite / 1000 : null, overflow);
    }

    private static DateTime ToTimelineTime(DateTime time) =>
        time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : time;
}
