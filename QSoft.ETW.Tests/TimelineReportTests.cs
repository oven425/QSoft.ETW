using System.Text.Json;
using QSoft.ETW;
using QSoft.ETW.UseAnalyzer.Analysis;

namespace QSoft.ETW.Tests;

public class TimelineReportTests
{
    [Fact]
    public void ExportsMergeableDiskBinsAndSparseProcessLifetimes()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(2.5), TimeSpan.FromSeconds(1));
        var cpu = new CpuSchedulingAccumulator(grid);
        cpu.StartThread(new() { Timestamp = start, ThreadId = 10, ProcessId = 42, Opcode = 1, Name = "" });
        cpu.Switch(new() { Timestamp = start, ProcessorNumber = 0, OldThreadId = 0, NewThreadId = 10,
            OldThreadState = 0, NewThreadPriority = 0, OldThreadPriority = 0, PreviousCState = 0,
            OldThreadWaitReason = 0, OldThreadWaitMode = 0, OldThreadWaitIdealProcessor = 0, NewThreadWaitTime = 0 });
        cpu.Complete(0, 0);
        var disk = new DiskIoAccumulator(grid);
        disk.Add(new DiskIoMatchedOperation { Completion = new() { Timestamp = start, ResponseTimeMSec = 5 } });
        disk.Add(new DiskIoMatchedOperation { Completion = new() { Timestamp = start.AddSeconds(1), ResponseTimeMSec = 20 } });
        var network = new NetworkAccumulator(grid);
        network.AddTransfer(new() { Timestamp = start, Kind = NetworkPacketKind.Send, ProcessId = 42, Size = 100 });
        network.AddTransfer(new() { Timestamp = start.AddSeconds(1), Kind = NetworkPacketKind.Receive, ProcessId = 99, Size = 200 });
        var processes = new FakeProcesses(
            [new ProcessRecord { ProcessId = 42, ImageFileName = "first.exe", EndTime = start.AddSeconds(.5) },
             new ProcessRecord { ProcessId = 42, ImageFileName = "second.exe", StartTime = start.AddSeconds(.5) }]);
        var empty = new ObservationEvidence(0, false, []);
        var evidence = new TraceEvidence(empty, empty, empty, empty, empty, empty);
        var gpu = new GpuProcessExecutionSeries(new Dictionary<uint, IReadOnlyList<double>>
            { [42] = [0, .5, 0], [55] = [1, 0, 0] }, 1, 2, 3);
        var frequency = new ProcessorPerformanceAccumulator(grid);
        frequency.Add(new() { Timestamp = start.AddSeconds(1.5), Group = 1, Number = 2,
            DurationInUs = 1_000_000, DeliveredFrequency = 50 });
        var interrupt = new InterruptProcessorSeries(1, grid);
        interrupt.IsrSeconds.Add(0, .1);
        interrupt.DpcSeconds[EtlDeferredProcedureCallType.Normal].Add(1, .2);
        interrupt.LongDpcCompletions[1] = 1;
        var meter = new EnergyMeterSeries(ulong.MaxValue, grid);
        meter.EnergyMillijoules[0] = 100;
        meter.ObservedSeconds[0] = .5;
        var processMemory = new ProcessWorkingSetSeries(grid);
        processMemory.WorkingSetMiB.Add(0, 1);
        processMemory.PrivateWorkingSetMiB.Add(0, .5);
        var processDiskIo = new ProcessDiskIoAccumulator(grid);
        processDiskIo.Add(new DiskIoCompleteEventInfo { Timestamp = start, Kind = DiskIoKind.Read,
            IssuingThreadId = 10, TransferSizeValue = 4096 }, 42);
        var processFaults = new ProcessHardFaultAccumulator(grid);
        processFaults.Add(new HardFaultEventInfo { Timestamp = start, ThreadId = 10, ByteCount = 8192,
            ProcessorNumber = 0, ReadOffset = 0, VirtualAddress = 0, FileObject = 0 }, 42);
        var report = TimelineReport.Create(cpu, disk, network, new HardFaultAccumulator(grid),
            null, processes, [], gpu, frequency, new Dictionary<byte, InterruptProcessorSeries> { [1] = interrupt },
            new Dictionary<ulong, EnergyMeterSeries> { [ulong.MaxValue] = meter },
            new Dictionary<uint, ProcessWorkingSetSeries> { [42] = processMemory },
            new TimelineProcessMemoryQuality(3, 10, 4096),
            processDiskIo, processFaults,
            0, 0, evidence, EmptyEvents(grid), 16_000);

        using JsonDocument json = JsonDocument.Parse(
            JsonSerializer.SerializeToUtf8Bytes(report, TimelineJsonContext.Default.TimelineReport));
        JsonElement root = json.RootElement;
        Assert.Equal(4, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(16_000, root.GetProperty("usableMemoryMiB").GetDouble());
        Assert.Equal(3, root.GetProperty("buckets").GetArrayLength());
        Assert.Equal(1, root.GetProperty("cpuProcessors").GetArrayLength());
        Assert.Equal(1, root.GetProperty("cpuProcessors")[0].GetProperty("busySeconds")[0].GetDouble());
        Assert.Equal(.5, root.GetProperty("cpuProcessors")[0].GetProperty("observedSeconds")[2].GetDouble());
        Assert.Equal(.5, root.GetProperty("buckets")[2].GetProperty("observations").GetProperty("durationSeconds").GetDouble());
        Assert.Equal(1, root.GetProperty("buckets")[0].GetProperty("diskResponseBins")[0].GetProperty("count").GetInt64());
        Assert.Equal(1, root.GetProperty("buckets")[1].GetProperty("diskResponseBins")[0].GetProperty("count").GetInt64());
        JsonElement process = root.GetProperty("processes").EnumerateArray().Single(p => p.GetProperty("processId").GetUInt32() == 42);
        Assert.Equal(42u, process.GetProperty("processId").GetUInt32());
        Assert.Equal(2, process.GetProperty("lifetimes").GetArrayLength());
        Assert.Equal(.5, process.GetProperty("lifetimes")[1].GetProperty("startSeconds").GetDouble());
        Assert.Equal(12, process.GetProperty("samples").GetArrayLength());
        Assert.Equal(0, process.GetProperty("samples")[0].GetInt32());
        Assert.Equal(1, process.GetProperty("samples")[1].GetDouble());
        Assert.Equal(1, process.GetProperty("samples")[4].GetInt32());
        Assert.Equal(100, process.GetProperty("networkSamples")[1].GetDouble());
        Assert.Equal(.5, process.GetProperty("gpuSamples")[1].GetDouble());
        Assert.Equal(2, root.GetProperty("gpuProcessQuality").GetProperty("incompleteCount").GetInt32());
        Assert.Equal(25, root.GetProperty("cpuFrequency").GetProperty("processors")[0]
            .GetProperty("frequencyPercentSeconds")[0].GetDouble());
        Assert.Equal(.1, root.GetProperty("interruptProcessors")[0].GetProperty("isrSeconds")[0].GetDouble());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("interruptProcessors")[0].GetProperty("dpcSeconds")[0].ValueKind);
        Assert.Equal(.2, root.GetProperty("interruptProcessors")[0].GetProperty("dpcSeconds")[1].GetDouble());
        Assert.Equal("18446744073709551615", root.GetProperty("energyMeters")[0].GetProperty("meterId").GetString());
        Assert.Equal(100, root.GetProperty("energyMeters")[0].GetProperty("energyMillijoules")[0].GetDouble());
        Assert.Equal(1, process.GetProperty("memorySamples")[1].GetDouble());
        Assert.Equal(.5, process.GetProperty("memorySamples")[2].GetDouble());
        Assert.Equal(4096, process.GetProperty("diskSamples")[1].GetDouble());
        Assert.Equal(1, root.GetProperty("processDiskIoQuality").GetProperty("resolvedIssuingThreadCount").GetInt64());
        Assert.Equal(1, process.GetProperty("hardFaultSamples")[1].GetDouble());
        Assert.Equal(1, root.GetProperty("processHardFaultQuality").GetProperty("resolvedThreadCount").GetInt64());
        Assert.Equal(4096u, root.GetProperty("processMemoryQuality").GetProperty("pageSizeBytes").GetUInt32());
        JsonElement gpuOnly = root.GetProperty("processes").EnumerateArray().Single(p => p.GetProperty("processId").GetUInt32() == 55);
        Assert.Equal(1, gpuOnly.GetProperty("gpuSamples")[1].GetDouble());
        JsonElement networkOnly = root.GetProperty("processes").EnumerateArray().Single(p => p.GetProperty("processId").GetUInt32() == 99);
        Assert.Equal(0, networkOnly.GetProperty("samples").GetArrayLength());
        Assert.Equal(200, networkOnly.GetProperty("networkSamples")[2].GetDouble());
    }

    [Fact]
    public void RejectsMixedLifetimeTimeKinds()
    {
        var grid = new TimeGrid(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 1, 1, 0, 0, 1, DateTimeKind.Utc), TimeSpan.FromSeconds(1));
        var empty = new ObservationEvidence(0, false, []);
        var evidence = new TraceEvidence(empty, empty, empty, empty, empty, empty);
        var processes = new FakeProcesses([new ProcessRecord { ProcessId = 1, StartTime = new DateTime(2026, 1, 1) }]);
        Assert.Throws<InvalidDataException>(() => TimelineReport.Create(new CpuSchedulingAccumulator(grid),
            new DiskIoAccumulator(grid), new NetworkAccumulator(grid), new HardFaultAccumulator(grid),
            null, processes, [], new GpuProcessExecutionSeries(new Dictionary<uint, IReadOnlyList<double>>(), 0, 0, 0),
            new ProcessorPerformanceAccumulator(grid), new Dictionary<byte, InterruptProcessorSeries>(),
            new Dictionary<ulong, EnergyMeterSeries>(),
            new Dictionary<uint, ProcessWorkingSetSeries>(), new TimelineProcessMemoryQuality(0, 0, 0),
            new ProcessDiskIoAccumulator(grid),
            new ProcessHardFaultAccumulator(grid),
            0, 0, evidence, EmptyEvents(grid)));
    }

    private static TimelineEvents EmptyEvents(TimeGrid grid) =>
        TimelineEvents.Create(grid, new AudioAccumulator(grid), new GpuTdrAccumulator(grid),
            new WheaAccumulator(grid), new UsbCameraSeries(grid), new TcpipDiagnosticAccumulator(grid),
            new StorageHealthAccumulator(grid), new MmcssAccumulator(grid));

    private sealed record FakeProcesses(IReadOnlyList<ProcessRecord> Processes) : IProcessDataSource;
}
