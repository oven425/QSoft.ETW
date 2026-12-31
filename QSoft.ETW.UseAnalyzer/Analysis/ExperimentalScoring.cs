namespace QSoft.ETW.UseAnalyzer.Analysis;

internal sealed record ScoringConfiguration(double WorstWeight, IReadOnlyList<ScoringRule> Rules);

/// <summary>沿用 mock 的示意數值，不是經驗證的診斷準則。</summary>
internal static class ExperimentalScoring
{
    public static ScoringConfiguration Configuration => new(.7,
    [
        new("cpu.observed", "cpu", "cpu.observedNonIdlePercent", ThresholdDirection.Above, 90, 1.5, 15),
        new("disk.response", "disk", "disk.responseP95Milliseconds", ThresholdDirection.Above, 20, 1d / 3, 25),
        new("memory.available", "memory", "memory.availablePercent", ThresholdDirection.Below, 5, 7, 35),
        new("memory.hardFaults", "memory", "memory.hardFaultsPerSecond", ThresholdDirection.Above, 100, 1d / 30, 35)
    ]);

    public static ScoringResult Evaluate(WindowObservations observations, TraceEvidence evidence,
        double? usableMemoryMiB = null)
    {
        if (usableMemoryMiB is double capacity && (!double.IsFinite(capacity) || capacity <= 0))
            throw new ArgumentOutOfRangeException(nameof(usableMemoryMiB));
        ScoringConfiguration config = Configuration;
        var metrics = new Dictionary<string, ScoreMetric>
        {
            ["cpu.observedNonIdlePercent"] = new(observations.ObservedNonIdlePercent, evidence.Cpu.IsKnownIncomplete),
            ["disk.responseP95Milliseconds"] = new(observations.ObservedDiskResponseP95Milliseconds, evidence.Disk.IsKnownIncomplete),
            ["memory.availablePercent"] = new(
                usableMemoryMiB is > 0 && observations.MinimumAvailableMiB is double available
                    ? 100 * available / usableMemoryMiB.Value
                    : null,
                evidence.Memory.IsKnownIncomplete),
            ["memory.hardFaultsPerSecond"] = new(
                observations.ObservedHardFaults > 0 ? observations.ObservedHardFaults / observations.DurationSeconds : null,
                evidence.HardFault.IsKnownIncomplete || !evidence.HardFault.HasObservations)
        };
        return new ScoringEngine(config.Rules, config.WorstWeight).Evaluate(metrics);
    }
}
