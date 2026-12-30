using QSoft.ETW.UseAnalyzer.Analysis;

namespace QSoft.ETW.Tests;

public class ScoringEngineTests
{
    [Fact]
    public void ScoresOnlyAvailableRulesAndMarksResultPartial()
    {
        var engine = new ScoringEngine(
            [new("cpu.util", "cpu", "cpu", ThresholdDirection.Above, 90, 1.5, 15),
             new("cpu.ready", "cpu", "ready", ThresholdDirection.Above, 4, 4, 40),
             new("memory.available", "memory", "freePercent", ThresholdDirection.Below, 10, 3, 20)], .7);

        ScoringResult result = engine.Evaluate(new Dictionary<string, ScoreMetric>
        {
            ["cpu"] = new(95, false), ["ready"] = new(12, true), ["freePercent"] = new(null, false)
        });

        Assert.Equal(92, result.Score);
        Assert.True(result.IsPartial);
        Assert.Equal(8, Assert.Single(result.Deductions).Points);
        Assert.Null(result.Resources.Single(r => r.Resource == "memory").Score);
    }

    [Fact]
    public void ReturnsUnknownForMissingMetricsAndRejectsInvalidInput()
    {
        var rule = new ScoringRule("disk.latency", "disk", "latency", ThresholdDirection.Above, 20, 1, 25);
        var engine = new ScoringEngine([rule], .7);
        Assert.Null(engine.Evaluate(new Dictionary<string, ScoreMetric>()).Score);
        Assert.Throws<ArgumentException>(() => engine.Evaluate(new Dictionary<string, ScoreMetric>
            { ["latency"] = new(double.PositiveInfinity, false) }));
        Assert.Throws<ArgumentException>(() => new ScoringEngine([rule, rule], .7));
    }

    [Fact]
    public void AppliesCapsBelowThresholdAndWorstResourceWeight()
    {
        var engine = new ScoringEngine(
            [new("cpu.util", "cpu", "cpu", ThresholdDirection.Above, 90, 2, 15),
             new("cpu.ready", "cpu", "ready", ThresholdDirection.Above, 4, 4, 40),
             new("memory.available", "memory", "freePercent", ThresholdDirection.Below, 10, 3, 20)], .7);

        ScoringResult result = engine.Evaluate(new Dictionary<string, ScoreMetric>
        {
            ["cpu"] = new(100, false), ["ready"] = new(9, false), ["freePercent"] = new(5, false)
        });

        Assert.False(result.IsPartial);
        Assert.Equal(65, result.Resources.Single(r => r.Resource == "cpu").Score);
        Assert.Equal(85, result.Resources.Single(r => r.Resource == "memory").Score);
        Assert.Equal(68, result.Score);
        Assert.Equal(new[] { 20, 15, 15 }, result.Deductions.Select(d => d.Points));
    }

    [Fact]
    public void ZeroRateDoesNotProduceInvalidScoreForExtremeFiniteValues()
    {
        var engine = new ScoringEngine(
            [new("rule", "cpu", "value", ThresholdDirection.Above, -double.MaxValue, 0, 100)], .7);
        ScoringResult result = engine.Evaluate(new Dictionary<string, ScoreMetric>
            { ["value"] = new(double.MaxValue, false) });
        Assert.Equal(100, result.Score);
        Assert.Empty(result.Deductions);
    }

    [Fact]
    public void ExperimentalScoringSkipsKnownIncompleteDisk()
    {
        var observations = new WindowObservations(1, 1, 96, 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 1, 50, false);
        var good = new ObservationEvidence(1, false, []);
        var incomplete = new ObservationEvidence(1, true, []);
        var evidence = new TraceEvidence(good, good, good, incomplete, good, good);

        ScoringResult score = ExperimentalScoring.Evaluate(observations, evidence);

        Assert.Equal(91, score.Score);
        Assert.True(score.IsPartial);
        Assert.Equal("cpu.observed", Assert.Single(score.Deductions).RuleId);
        Assert.Null(score.Resources.Single(r => r.Resource == "disk").Score);
    }
}
