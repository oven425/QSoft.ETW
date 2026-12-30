using System.Text.Json;
using QSoft.ETW;
using QSoft.ETW.UseAnalyzer.Analysis;

namespace QSoft.ETW.Tests;

public class SnapshotReportTests
{
    [Fact]
    public void SerializesPartialLastBucketAndUnknownValues()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(2.5), TimeSpan.FromSeconds(1));
        var engine = new GpuEngineSeries(new GpuEngineUtilization
        {
            AdapterId = 1, NodeOrdinal = 0, EngineType = GpuEngineType.Graphics3D, DisplayName = "3D",
            BusyTime = TimeSpan.Zero, WindowDuration = TimeSpan.FromSeconds(1)
        }, grid);
        engine.BusySeconds.Add(1, .5);
        engine.BusySeconds.Add(2, .25);
        var unknown = new GpuEngineSeries(new GpuEngineUtilization
        {
            AdapterId = 1, NodeOrdinal = 1, EngineType = GpuEngineType.Graphics3D, DisplayName = "3D 1",
            BusyTime = TimeSpan.Zero, WindowDuration = TimeSpan.FromSeconds(1)
        }, grid);
        unknown.BusySeconds.Add(1, .2);
        var cpu = new CpuSchedulingAccumulator(grid);
        var disk = new DiskIoAccumulator(grid);
        var network = new NetworkAccumulator(grid);
        var faults = new HardFaultAccumulator(grid);
        var observations = new WindowAnalyzer(cpu, disk, network, faults, null).Analyze(1, 3);
        var empty = new ObservationEvidence(0, false, []);
        var evidence = new TraceEvidence(empty, empty, empty, empty, empty, empty);
        var report = SnapshotReport.Create(grid, 1, 3, observations, [], [engine, unknown], 1, 0, evidence);

        using JsonDocument json = JsonDocument.Parse(
            JsonSerializer.SerializeToUtf8Bytes(report, SnapshotJsonContext.Default.SnapshotReport));
        JsonElement root = json.RootElement;
        Assert.Equal(1, root.GetProperty("startBucket").GetInt32());
        Assert.Equal(3, root.GetProperty("endBucketExclusive").GetInt32());
        Assert.Equal(start.AddSeconds(2.5), root.GetProperty("windowEnd").GetDateTime());
        Assert.Equal(1.5, root.GetProperty("observations").GetProperty("durationSeconds").GetDouble());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("observations").GetProperty("observedNonIdlePercent").ValueKind);
        Assert.Equal(50, root.GetProperty("gpuEngines")[0].GetProperty("observedBusyPercent").GetDouble());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("gpuEngines")[1].GetProperty("observedBusyPercent").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("experimentalScore").GetProperty("score").ValueKind);
        Assert.True(root.GetProperty("experimentalScore").GetProperty("isPartial").GetBoolean());
    }

    [Fact]
    public void RejectsMismatchedGpuGrid()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(2), TimeSpan.FromSeconds(1));
        var other = new TimeGrid(start, start.AddSeconds(3), TimeSpan.FromSeconds(1));
        var gpu = new GpuEngineSeries(new GpuEngineUtilization
        {
            AdapterId = 1, NodeOrdinal = 0, EngineType = GpuEngineType.Graphics3D, DisplayName = "3D",
            BusyTime = TimeSpan.Zero, WindowDuration = TimeSpan.FromSeconds(1)
        }, other);
        var observations = new WindowAnalyzer(new CpuSchedulingAccumulator(grid), new DiskIoAccumulator(grid),
            new NetworkAccumulator(grid), new HardFaultAccumulator(grid), null).Analyze(0, 1);
        var empty = new ObservationEvidence(0, false, []);
        var evidence = new TraceEvidence(empty, empty, empty, empty, empty, empty);
        Assert.Throws<ArgumentException>(() => SnapshotReport.Create(grid, 0, 1, observations, [],
            [gpu], 0, 0, evidence));
    }
}
