namespace QSoft.ETW.UseAnalyzer.Analysis;

internal enum ThresholdDirection { Above, Below }

internal sealed record ScoringRule(
    string Id, string Resource, string Metric, ThresholdDirection Direction,
    double Threshold, double PointsPerUnit, double MaximumPoints);

/// <summary>已知不完整的值不參與評分；沒有已知缺漏不代表資料完整。</summary>
internal sealed record ScoreMetric(double? Value, bool IsKnownIncomplete);
internal sealed record ScoreDeduction(string RuleId, string Resource, string Metric, double Value, int Points);
internal sealed record ResourceScore(string Resource, int? Score, int EvaluatedRules, int TotalRules);
internal sealed record ScoringResult(int? Score, bool IsPartial,
    IReadOnlyList<ResourceScore> Resources, IReadOnlyList<ScoreDeduction> Deductions);

/// <summary>可設定的探索性門檻分數，不證明健康狀態或因果關係。</summary>
internal sealed class ScoringEngine
{
    private readonly ScoringRule[] _rules;
    private readonly double _worstWeight;

    public ScoringEngine(IEnumerable<ScoringRule> rules, double worstWeight)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (!double.IsFinite(worstWeight) || worstWeight < 0 || worstWeight > 1)
            throw new ArgumentOutOfRangeException(nameof(worstWeight));
        _rules = [.. rules];
        if (_rules.Length == 0)
            throw new ArgumentException("至少需要一個評分規則。", nameof(rules));
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (ScoringRule rule in _rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Id) || string.IsNullOrWhiteSpace(rule.Resource) ||
                string.IsNullOrWhiteSpace(rule.Metric) || !ids.Add(rule.Id) ||
                !Enum.IsDefined(rule.Direction) || !double.IsFinite(rule.Threshold) ||
                !double.IsFinite(rule.PointsPerUnit) || rule.PointsPerUnit < 0 ||
                !double.IsFinite(rule.MaximumPoints) || rule.MaximumPoints < 0 || rule.MaximumPoints > 100)
                throw new ArgumentException("評分規則無效或識別碼重複。", nameof(rules));
        }
        _worstWeight = worstWeight;
    }

    public ScoringResult Evaluate(IReadOnlyDictionary<string, ScoreMetric> metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        var resources = new List<ResourceScore>();
        var deductions = new List<ScoreDeduction>();
        foreach (var group in _rules.GroupBy(rule => rule.Resource, StringComparer.Ordinal))
        {
            int evaluated = 0, penalty = 0, count = 0;
            foreach (ScoringRule rule in group)
            {
                count++;
                if (!metrics.TryGetValue(rule.Metric, out ScoreMetric? metric) ||
                    metric.IsKnownIncomplete || metric.Value is not double value)
                    continue;
                if (!double.IsFinite(value))
                    throw new ArgumentException("評分指標必須是有限數值或 null。", nameof(metrics));
                evaluated++;
                double excess = rule.Direction == ThresholdDirection.Above
                    ? Math.Max(0, value - rule.Threshold) : Math.Max(0, rule.Threshold - value);
                double raw = rule.PointsPerUnit == 0 ? 0 : Math.Min(rule.MaximumPoints, excess * rule.PointsPerUnit);
                if (raw < 1) continue;
                int points = (int)Math.Round(raw, MidpointRounding.ToEven);
                penalty = Math.Min(100, penalty + points);
                deductions.Add(new(rule.Id, rule.Resource, rule.Metric, value, points));
            }
            resources.Add(new(group.Key, evaluated > 0 ? Math.Max(0, 100 - penalty) : null, evaluated, count));
        }
        int[] scores = [.. resources.Where(r => r.Score.HasValue).Select(r => r.Score!.Value)];
        int? total = scores.Length == 0 ? null : (int)Math.Round(
            _worstWeight * scores.Min() + (1 - _worstWeight) * scores.Average(), MidpointRounding.ToEven);
        return new(total, resources.Any(r => r.EvaluatedRules < r.TotalRules),
            resources, [.. deductions.OrderByDescending(d => d.Points)]);
    }
}
