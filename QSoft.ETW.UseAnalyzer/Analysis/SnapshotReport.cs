using System.Text.Json.Serialization;
using QSoft.ETW;

namespace QSoft.ETW.UseAnalyzer.Analysis;

internal sealed record GpuWindowObservation(
    int AdapterId, uint NodeOrdinal, string Name, double? ObservedBusySeconds, double? ObservedBusyPercent);

/// <summary>單一半開視窗的觀察資料；證據品質為整段追蹤的摘要。</summary>
internal sealed record SnapshotReport(
    int SchemaVersion, DateTime TraceStart, DateTime TraceEnd, double BucketSeconds,
    int StartBucket, int EndBucketExclusive, DateTime WindowStart, DateTime WindowEnd,
    WindowObservations Observations, IReadOnlyList<ProcessCpuObservation> CpuRanking,
    IReadOnlyList<GpuWindowObservation> GpuEngines, int GpuExecutionIntervals,
    int GpuUnresolvedDmaSubmissions, TraceEvidence Evidence,
    ScoringConfiguration ExperimentalScoringConfiguration, ScoringResult ExperimentalScore)
{
    public static SnapshotReport Create(TimeGrid grid, int start, int end, WindowObservations observations,
        IReadOnlyList<ProcessCpuObservation> ranking, IReadOnlyList<GpuEngineSeries> gpu,
        int gpuExecutionIntervals, int gpuUnresolvedDmaSubmissions, TraceEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(start, grid.Count);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(end, start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(end, grid.Count);
        DateTime windowStart = grid.BucketStart(start);
        DateTime windowEnd = end == grid.Count ? grid.End : grid.BucketStart(end);
        DateTime elapsedStart = windowStart.Kind == DateTimeKind.Local ? windowStart.ToUniversalTime() : windowStart;
        DateTime elapsedEnd = windowEnd.Kind == DateTimeKind.Local ? windowEnd.ToUniversalTime() : windowEnd;
        double duration = (elapsedEnd - elapsedStart).TotalSeconds;
        var engines = new List<GpuWindowObservation>();
        foreach (GpuEngineSeries item in gpu)
        {
            TimeGrid sourceGrid = item.BusySeconds.Grid;
            if (sourceGrid.Start != grid.Start || sourceGrid.Start.Kind != grid.Start.Kind ||
                sourceGrid.End != grid.End || sourceGrid.End.Kind != grid.End.Kind || sourceGrid.Bucket != grid.Bucket)
                throw new ArgumentException("GPU 資料來源必須使用相同的時間格線。", nameof(gpu));
            double busy = 0;
            bool missing = false;
            for (int i = start; i < end; i++)
            {
                if (item.BusySeconds.Sum(i) is double value) busy += value;
                else missing = true;
            }
            engines.Add(new(item.AdapterId, item.NodeOrdinal, item.DisplayName,
                missing ? null : busy, missing ? null : 100 * busy / duration));
        }
        return new(1, grid.Start, grid.End, grid.Bucket.TotalSeconds, start, end, windowStart, windowEnd,
            observations, ranking, engines, gpuExecutionIntervals, gpuUnresolvedDmaSubmissions, evidence,
            ExperimentalScoring.Configuration, ExperimentalScoring.Evaluate(observations, evidence));
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SnapshotReport))]
internal partial class SnapshotJsonContext : JsonSerializerContext;
