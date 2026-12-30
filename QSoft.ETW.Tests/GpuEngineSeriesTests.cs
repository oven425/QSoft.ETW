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

    private sealed class FakeGpuSource(DateTime traceStart) : IGpuDataSource
    {
        public DateTime LastWindowEnd { get; private set; }
        public IReadOnlyList<GpuAdapterRecord> Adapters => [];
        public IReadOnlyList<GpuNodeRecord> Nodes => [];
        public IReadOnlyList<GpuSegmentRecord> Segments => [];
        public IReadOnlyList<GpuDmaPacket> DmaPackets => [];
        public IReadOnlyList<GpuEngineExecution> EngineExecutions => [];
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
