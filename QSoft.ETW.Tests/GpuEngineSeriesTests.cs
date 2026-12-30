using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class GpuEngineSeriesTests
{
    [Fact]
    public void UsesEachActualBucketWindowAndPreservesBusyDuration()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(2.5), TimeSpan.FromSeconds(1));
        var source = new FakeGpuSource(start);

        GpuEngineSeries engine = Assert.Single(source.GetGpuEngineSeries(grid));

        Assert.Equal(0.75, engine.BusySeconds.Sum(0));
        Assert.Equal(1, engine.BusySeconds.Sum(1));
        Assert.Equal(0.25, engine.BusySeconds.Sum(2));
        Assert.Equal(start.AddSeconds(2.5), source.LastWindowEnd);
        Assert.Equal(2, engine.BusySeconds.Coarsen(3).Sum(0));
    }

    [Fact]
    public void ProcessIntervalsMergePerNodeAndExcludeUnknownOrUnfinished()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(2.5), TimeSpan.FromSeconds(1));
        GpuEngineExecution Make(uint? pid, uint node, double begin, double? end) => new()
        {
            AdapterId = 1, NodeOrdinal = node, EngineAffinity = 0, ContextHandle = 1,
            ProcessId = pid, PacketType = default, SubmissionId = 1,
            SubmitTime = start.AddSeconds(begin), CompleteTime = end is double value ? start.AddSeconds(value) : null
        };
        var source = new FakeGpuSource(start)
        {
            Executions = [Make(7, 0, .5, 1.5), Make(7, 0, 1, 2), Make(7, 1, 1, 1.5),
                Make(8, 0, 2, 3), Make(null, 0, 0, 1), Make(7, 0, 0, null), Make(7, 0, 2, 1)]
        };
        var result = source.GetGpuProcessExecutionSeries(grid);
        Assert.Equal([.5, 1.5, 0], result.EngineSeconds[7]);
        Assert.Equal([0, 0, .5], result.EngineSeconds[8]);
        Assert.Equal(1, result.MissingProcessCount);
        Assert.Equal(1, result.IncompleteCount);
        Assert.Equal(1, result.InvalidIntervalCount);
    }

    private sealed class FakeGpuSource(DateTime traceStart) : IGpuDataSource
    {
        public DateTime LastWindowEnd { get; private set; }
        public IReadOnlyList<GpuAdapterRecord> Adapters => [];
        public IReadOnlyList<GpuNodeRecord> Nodes => [];
        public IReadOnlyList<GpuSegmentRecord> Segments => [];
        public IReadOnlyList<GpuDmaPacket> DmaPackets => [];
        public IReadOnlyList<GpuEngineExecution> Executions { get; init; } = [];
        public IReadOnlyList<GpuEngineExecution> EngineExecutions => Executions;
        public IReadOnlyList<GpuSegmentResidencySample> SegmentResidencySamples => [];
        public IReadOnlyList<GpuProcessMemoryUsageChange> ProcessMemoryUsageChanges => [];
        public IReadOnlyList<GpuPerformanceSample> PerformanceSamples => [];
        public int UnresolvedDmaSubmitCount => 0;
        public DateTime? TraceStartTime => traceStart;
        public DateTime? TraceEndTime => traceStart.AddSeconds(2.5);

        public IReadOnlyList<GpuEngineUtilization> GetEngineUtilization(DateTime windowStart, DateTime windowEnd)
        {
            LastWindowEnd = windowEnd;
            DateTime busyStart = traceStart.AddSeconds(0.25);
            DateTime busyEnd = traceStart.AddSeconds(2.25);
            DateTime overlapStart = windowStart > busyStart ? windowStart : busyStart;
            DateTime overlapEnd = windowEnd < busyEnd ? windowEnd : busyEnd;
            return [new GpuEngineUtilization
            {
                AdapterId = 1, NodeOrdinal = 0, EngineType = GpuEngineType.Graphics3D, DisplayName = "3D 0",
                BusyTime = overlapEnd > overlapStart ? overlapEnd - overlapStart : TimeSpan.Zero,
                WindowDuration = windowEnd - windowStart
            }];
        }
    }
}
