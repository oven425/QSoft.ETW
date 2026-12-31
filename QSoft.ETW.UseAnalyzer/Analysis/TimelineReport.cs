using System.Text.Json.Serialization;
using System.Globalization;
using QSoft.ETW;

namespace QSoft.ETW.UseAnalyzer.Analysis;

internal sealed record TimelineBucket(WindowObservations Observations, IReadOnlyList<HistogramBin> DiskResponseBins);
internal sealed record TimelineProcessLifetime(double? StartSeconds, double? EndSeconds, string? ImageName);
internal sealed record TimelineProcess(uint ProcessId, IReadOnlyList<TimelineProcessLifetime> Lifetimes,
    IReadOnlyList<double> Samples, IReadOnlyList<double> NetworkSamples, IReadOnlyList<double> GpuSamples,
    IReadOnlyList<double> MemorySamples, IReadOnlyList<double> DiskSamples, IReadOnlyList<double> HardFaultSamples);
internal sealed record TimelineGpuEngine(int AdapterId, uint NodeOrdinal, string Name, IReadOnlyList<double?> BusySeconds);
internal sealed record TimelineCpuProcessor(byte ProcessorNumber, IReadOnlyList<double> ObservedSeconds, IReadOnlyList<double> BusySeconds);
internal sealed record TimelineGpuProcessQuality(int MissingProcessCount, int IncompleteCount, int InvalidIntervalCount);
internal sealed record TimelineProcessorFrequency(ushort Group, uint Number, IReadOnlyList<double> ObservedSeconds,
    IReadOnlyList<double> FrequencyPercentSeconds);
internal sealed record TimelineFrequencyData(long EventCount, long InvalidDurationCount,
    IReadOnlyList<TimelineProcessorFrequency> Processors);
internal sealed record TimelineInterruptProcessor(byte Processor, IReadOnlyList<double?> IsrSeconds,
    IReadOnlyList<double?> DpcSeconds, IReadOnlyList<long> LongDpcCompletions);
internal sealed record TimelineEnergyMeter(string MeterId, IReadOnlyList<double> EnergyMillijoules,
    IReadOnlyList<double> ObservedSeconds);
internal sealed record TimelineProcessMemoryQuality(int SnapshotEventCount, int ProcessSamples, uint PageSizeBytes);

/// <summary>保留一秒格線與可合併直方圖，供用戶端分析不同視窗。</summary>
internal sealed record TimelineReport(
    int SchemaVersion, DateTime TraceStart, DateTime TraceEnd, double BucketSeconds,
    IReadOnlyList<TimelineBucket> Buckets, IReadOnlyList<TimelineProcess> Processes,
    IReadOnlyList<TimelineGpuEngine> GpuEngines, IReadOnlyList<TimelineCpuProcessor> CpuProcessors, int GpuExecutionIntervals,
    int GpuUnresolvedDmaSubmissions, TimelineGpuProcessQuality GpuProcessQuality, TimelineFrequencyData CpuFrequency,
    IReadOnlyList<TimelineInterruptProcessor> InterruptProcessors, IReadOnlyList<TimelineEnergyMeter> EnergyMeters,
    TimelineProcessMemoryQuality ProcessMemoryQuality,
    ProcessDiskIoQuality ProcessDiskIoQuality,
    ProcessHardFaultQuality ProcessHardFaultQuality,
    TraceEvidence Evidence, ScoringConfiguration ExperimentalScoringConfiguration,
    TimelineEvents Events, double? UsableMemoryMiB)
{
    public static TimelineReport Create(ICpuSchedulingDataSource cpu, IDiskIoDataSource disk,
        INetworkDataSource network, IHardFaultDataSource faults, MemoryUtilizationSeries? memory,
        IProcessDataSource processes, IReadOnlyList<GpuEngineSeries> gpu, GpuProcessExecutionSeries gpuProcesses,
        IProcessorPerformanceDataSource frequency, IReadOnlyDictionary<byte, InterruptProcessorSeries> interrupts,
        IReadOnlyDictionary<ulong, EnergyMeterSeries> energy,
        IReadOnlyDictionary<uint, ProcessWorkingSetSeries> processMemory, TimelineProcessMemoryQuality processMemoryQuality,
        IProcessDiskIoDataSource processDiskIo, IProcessHardFaultDataSource processFaults,
        int gpuExecutionIntervals, int gpuUnresolvedDmaSubmissions, TraceEvidence evidence, TimelineEvents events,
        double? usableMemoryMiB = null)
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
        foreach (uint pid in cpu.Processes.Keys.Concat(network.Processes.Keys).Concat(gpuProcesses.EngineSeconds.Keys)
                     .Concat(processMemory.Keys).Concat(processDiskIo.Processes.Keys).Concat(processFaults.Processes.Keys).Distinct())
        {
            if (pid == 0) continue;
            var samples = new List<double>();
            if (cpu.Processes.TryGetValue(pid, out CpuProcessSeries? series))
            {
                for (int i = 0; i < grid.Count; i++)
                {
                    double running = series.RunningSeconds[i], ready = series.ReadySeconds[i], waiting = series.WaitingSeconds[i];
                    if (running != 0 || ready != 0 || waiting != 0)
                    {
                        samples.Add(i);
                        samples.Add(running);
                        samples.Add(ready);
                        samples.Add(waiting);
                    }
                }
            }
            var networkSamples = new List<double>();
            if (network.Processes.TryGetValue(pid, out NetworkTransferSeries? transfers))
            {
                for (int i = 0; i < grid.Count; i++)
                {
                    double send = transfers.SendBytes[i], receive = transfers.ReceiveBytes[i];
                    if (send != 0 || receive != 0)
                    {
                        networkSamples.Add(i);
                        networkSamples.Add(send);
                        networkSamples.Add(receive);
                    }
                }
            }
            var gpuSamples = new List<double>();
            if (gpuProcesses.EngineSeconds.TryGetValue(pid, out IReadOnlyList<double>? engineSeconds))
            {
                if (engineSeconds.Count != grid.Count) throw new InvalidDataException("GPU 程序格線長度不一致。");
                for (int i = 0; i < grid.Count; i++)
                {
                    if (engineSeconds[i] == 0) continue;
                    gpuSamples.Add(i);
                    gpuSamples.Add(engineSeconds[i]);
                }
            }
            var memorySamples = new List<double>();
            if (processMemory.TryGetValue(pid, out ProcessWorkingSetSeries? memorySeries))
            {
                WindowAnalyzer.EnsureSameGrid(grid, memorySeries.WorkingSetMiB.Grid);
                WindowAnalyzer.EnsureSameGrid(grid, memorySeries.PrivateWorkingSetMiB.Grid);
                for (int i = 0; i < grid.Count; i++)
                {
                    if (memorySeries.WorkingSetMiB.Maximum(i) is not double working ||
                        memorySeries.PrivateWorkingSetMiB.Maximum(i) is not double privateWorking) continue;
                    memorySamples.Add(i);
                    memorySamples.Add(working);
                    memorySamples.Add(privateWorking);
                    memorySamples.Add(memorySeries.WorkingSetMiB.Count(i));
                }
            }
            var diskSamples = new List<double>();
            if (processDiskIo.Processes.TryGetValue(pid, out ProcessDiskIoSeries? diskSeries))
            {
                WindowAnalyzer.EnsureSameGrid(grid, diskSeries.Grid);
                for (int i = 0; i < grid.Count; i++)
                {
                    double read = diskSeries.ReadBytes[i], write = diskSeries.WriteBytes[i];
                    if (read == 0 && write == 0) continue;
                    diskSamples.Add(i);
                    diskSamples.Add(read);
                    diskSamples.Add(write);
                }
            }
            var hardFaultSamples = new List<double>();
            if (processFaults.Processes.TryGetValue(pid, out ProcessHardFaultSeries? faultSeries))
            {
                WindowAnalyzer.EnsureSameGrid(grid, faultSeries.Grid);
                for (int i = 0; i < grid.Count; i++)
                {
                    long count = faultSeries.Counts[i];
                    if (count == 0) continue;
                    hardFaultSamples.Add(i);
                    hardFaultSamples.Add(count);
                    hardFaultSamples.Add(faultSeries.Bytes[i]);
                }
            }
            if (samples.Count > 0 || networkSamples.Count > 0 || gpuSamples.Count > 0 ||
                memorySamples.Count > 0 || diskSamples.Count > 0 || hardFaultSamples.Count > 0)
                processData.Add(new(pid, lifetimes.GetValueOrDefault(pid) ?? [], samples, networkSamples,
                    gpuSamples, memorySamples, diskSamples, hardFaultSamples));
        }

        var engines = new List<TimelineGpuEngine>();
        foreach (GpuEngineSeries item in gpu)
        {
            WindowAnalyzer.EnsureSameGrid(grid, item.BusySeconds.Grid);
            var busy = new double?[grid.Count];
            for (int i = 0; i < grid.Count; i++) busy[i] = item.BusySeconds.Sum(i);
            engines.Add(new(item.AdapterId, item.NodeOrdinal, item.DisplayName, busy));
        }
        TimelineCpuProcessor[] processors = [.. cpu.Processors.OrderBy(item => item.Key)
            .Select(item => new TimelineCpuProcessor(item.Key, item.Value.ObservedSeconds, item.Value.BusySeconds))];
        WindowAnalyzer.EnsureSameGrid(grid, frequency.Grid);
        TimelineProcessorFrequency[] frequencies = [.. frequency.Processors.OrderBy(item => item.Key.Group).ThenBy(item => item.Key.Number)
            .Select(item => new TimelineProcessorFrequency(item.Key.Group, item.Key.Number,
                item.Value.ObservedSeconds, item.Value.FrequencyPercentSeconds))];
        var interruptProcessors = new List<TimelineInterruptProcessor>();
        foreach (var item in interrupts.OrderBy(pair => pair.Key))
        {
            WindowAnalyzer.EnsureSameGrid(grid, item.Value.IsrSeconds.Grid);
            foreach (TimeSeries series in item.Value.DpcSeconds.Values)
                WindowAnalyzer.EnsureSameGrid(grid, series.Grid);
            var isr = new double?[grid.Count];
            var dpc = new double?[grid.Count];
            for (int i = 0; i < grid.Count; i++)
            {
                isr[i] = item.Value.IsrSeconds.Sum(i);
                foreach (TimeSeries series in item.Value.DpcSeconds.Values)
                {
                    if (series.Sum(i) is double value) dpc[i] = (dpc[i] ?? 0) + value;
                }
            }
            interruptProcessors.Add(new(item.Key, isr, dpc, item.Value.LongDpcCompletions));
        }
        var energyMeters = new List<TimelineEnergyMeter>();
        foreach (var item in energy.OrderBy(pair => pair.Key))
        {
            WindowAnalyzer.EnsureSameGrid(grid, item.Value.Grid);
            energyMeters.Add(new(item.Key.ToString(CultureInfo.InvariantCulture),
                item.Value.EnergyMillijoules, item.Value.ObservedSeconds));
        }
        return new(4, grid.Start, grid.End, grid.Bucket.TotalSeconds, buckets, processData,
            engines, processors, gpuExecutionIntervals, gpuUnresolvedDmaSubmissions,
            new(gpuProcesses.MissingProcessCount, gpuProcesses.IncompleteCount, gpuProcesses.InvalidIntervalCount),
            new(frequency.EventCount, frequency.InvalidDurationCount, frequencies),
            interruptProcessors, energyMeters, processMemoryQuality,
            new(processDiskIo.ReadWriteCompletionCount, processDiskIo.ResolvedIssuingThreadCount,
                processDiskIo.MissingIssuingThreadIdCount, processDiskIo.UnresolvedIssuingThreadCount,
                processDiskIo.MissingTransferSizeCount),
            new(processFaults.EventCount, processFaults.ResolvedThreadCount, processFaults.UnresolvedThreadCount),
            evidence, ExperimentalScoring.Configuration, events, usableMemoryMiB);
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
