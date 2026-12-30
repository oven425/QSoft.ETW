using System.Text.Json.Serialization;
using QSoft.ETW;

namespace QSoft.ETW.UseAnalyzer.Analysis;

internal sealed record TimelineBucket(WindowObservations Observations, IReadOnlyList<HistogramBin> DiskResponseBins);
internal sealed record TimelineProcessSample(int Bucket, double RunningSeconds, double ReadySeconds, double WaitingSeconds);
internal sealed record TimelineProcessLifetime(double? StartSeconds, double? EndSeconds, string? ImageName);
internal sealed record TimelineProcess(uint ProcessId, IReadOnlyList<TimelineProcessLifetime> Lifetimes,
    IReadOnlyList<TimelineProcessSample> Samples);
internal sealed record TimelineGpuEngine(int AdapterId, uint NodeOrdinal, string Name, IReadOnlyList<double?> BusySeconds);

/// <summary>保留一秒格線與可合併直方圖，供用戶端分析不同視窗。</summary>
internal sealed record TimelineReport(
    int SchemaVersion, DateTime TraceStart, DateTime TraceEnd, double BucketSeconds,
    IReadOnlyList<TimelineBucket> Buckets, IReadOnlyList<TimelineProcess> Processes,
    IReadOnlyList<TimelineGpuEngine> GpuEngines, int GpuExecutionIntervals,
    int GpuUnresolvedDmaSubmissions, TraceEvidence Evidence, ScoringConfiguration ExperimentalScoringConfiguration)
{
    public static TimelineReport Create(ICpuSchedulingDataSource cpu, IDiskIoDataSource disk,
        INetworkDataSource network, IHardFaultDataSource faults, MemoryUtilizationSeries? memory,
        IProcessDataSource processes, IReadOnlyList<GpuEngineSeries> gpu,
        int gpuExecutionIntervals, int gpuUnresolvedDmaSubmissions, TraceEvidence evidence)
    {
        TimeGrid grid = cpu.Grid;
        var analyzer = new WindowAnalyzer(cpu, disk, network, faults, memory);
        DiskIoSeries[] disks = [.. disk.Disks.Values, disk.UnknownDisk];
        var buckets = new TimelineBucket[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            var bins = new List<HistogramBin>();
            foreach (DiskIoSeries item in disks) bins.AddRange(item.ResponseLatency.GetBins(i));
            buckets[i] = new(analyzer.Analyze(i, i + 1), bins);
        }

        var lifetimes = processes.Processes.GroupBy(p => p.ProcessId).ToDictionary(g => g.Key, g =>
            g.Select(p => new TimelineProcessLifetime(Offset(p.StartTime, grid), Offset(p.EndTime, grid),
                string.IsNullOrWhiteSpace(p.ImageFileName) ? null : p.ImageFileName)).ToArray());
        var processData = new List<TimelineProcess>();
        foreach (var (pid, series) in cpu.Processes)
        {
            if (pid == 0) continue;
            var samples = new List<TimelineProcessSample>();
            for (int i = 0; i < grid.Count; i++)
            {
                double running = series.RunningSeconds[i], ready = series.ReadySeconds[i], waiting = series.WaitingSeconds[i];
                if (running != 0 || ready != 0 || waiting != 0)
                    samples.Add(new(i, running, ready, waiting));
            }
            if (samples.Count > 0)
                processData.Add(new(pid, lifetimes.GetValueOrDefault(pid) ?? [], samples));
        }

        var engines = new List<TimelineGpuEngine>();
        foreach (GpuEngineSeries item in gpu)
        {
            TimeGrid source = item.BusySeconds.Grid;
            if (source.Start != grid.Start || source.Start.Kind != grid.Start.Kind ||
                source.End != grid.End || source.End.Kind != grid.End.Kind || source.Bucket != grid.Bucket)
                throw new ArgumentException("GPU 資料來源必須使用相同的時間格線。", nameof(gpu));
            var busy = new double?[grid.Count];
            for (int i = 0; i < grid.Count; i++) busy[i] = item.BusySeconds.Sum(i);
            engines.Add(new(item.AdapterId, item.NodeOrdinal, item.DisplayName, busy));
        }
        return new(1, grid.Start, grid.End, grid.Bucket.TotalSeconds, buckets, processData,
            engines, gpuExecutionIntervals, gpuUnresolvedDmaSubmissions, evidence, ExperimentalScoring.Configuration);
    }

    private static double? Offset(DateTime? time, TimeGrid grid)
    {
        if (time is not DateTime value) return null;
        if (value.Kind != grid.Start.Kind)
            throw new InvalidDataException("程序生命週期與時間格線的時間種類不同。");
        long ticks = value.Kind == DateTimeKind.Local ? value.ToUniversalTime().Ticks : value.Ticks;
        long start = grid.Start.Kind == DateTimeKind.Local ? grid.Start.ToUniversalTime().Ticks : grid.Start.Ticks;
        return (ticks - start) / (double)TimeSpan.TicksPerSecond;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TimelineReport))]
internal partial class TimelineJsonContext : JsonSerializerContext;
