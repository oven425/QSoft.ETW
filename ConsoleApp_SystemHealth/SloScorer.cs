namespace ConsoleApp_SystemHealth;

internal static class SloScorer
{
    private const double DepthWeight = 0.5;
    private const double FramePenaltyLimit = 40;
    private const double UiPenaltyLimit = 30;
    private const double AudioPenaltyLimit = 30;
    private const double WakePenaltyLimit = 20;
    private const double FrameErrorBudget = 0.01;
    private const double FrameFullRate = 0.50;
    private const double FrameFrozenMs = 700;
    private const double UiThresholdMs = 200;
    private const double UiEventsPerMinuteFull = 12;
    private const double UiDepthFullMs = 3000;
    private const double AudioErrorBudget = 0.001;
    private const double AudioFullRate = 0.01;
    private const double AudioDepthFullPeriods = 10;
    private const double WakeThresholdMs = 10;
    private const double WakeErrorBudget = 0.01;
    private const double WakeFullRate = 0.50;
    private const double WakeDepthFullMs = 100;

    // [分類] SLO-Score | 資料: 各症狀 SLI 的違反率與違反深度 | 分母: 每維度扣分上限 | 判讀: max(rate, 0.5×depth) 限幅後連續扣分,缺量測或遺失事件停分
    public static SloScoreResult Score(IReadOnlyCollection<SloMeasurement> measurements, bool eventLoss)
    {
        SloDimension[] expected = [SloDimension.Frame, SloDimension.Ui, SloDimension.Audio, SloDimension.Wake];
        if (measurements.Count != expected.Length || measurements.Select(m => m.Dimension).Distinct().Count() != expected.Length ||
            expected.Any(d => measurements.All(m => m.Dimension != d)))
            throw new ArgumentException("Exactly one measurement for each SLO dimension is required.", nameof(measurements));

        List<SloDimensionResult> scored = [];
        foreach (SloDimension dimension in expected)
        {
            SloMeasurement measurement = measurements.Single(m => m.Dimension == dimension);
            if (eventLoss)
            {
                string lossState = measurement.State == MeasurementState.Unmeasured ? "unmeasured" : "insufficient";
                scored.Add(NotScored(measurement, "追蹤有遺失事件，總分與子分數停用", lossState));
                continue;
            }
            if (measurement.State is MeasurementState.Unmeasured or MeasurementState.Insufficient)
            {
                scored.Add(NotScored(measurement, measurement.Note));
                continue;
            }

            (double rateComponent, double depthComponent, double sli, double limit, string target, string source) =
                Evaluate(measurement);
            double violation = Math.Max(rateComponent, DepthWeight * depthComponent);
            double deduction = limit * violation;
            string state = violation > 0 ? "violated" : "ok";
            scored.Add(new(
                new(ToName(dimension), state, sli, target, source,
                    Math.Round(deduction, 1, MidpointRounding.AwayFromZero), measurement.Note),
                deduction, violation, SeverityFor(violation)));
        }

        bool complete = !eventLoss && scored.All(d => d.Deduction.HasValue);
        double? score = complete ? Math.Max(0, 100 - scored.Sum(d => d.Deduction!.Value)) : null;
        ScoreCoverage coverage = new(scored.Count(d => d.Deduction.HasValue), expected.Length);
        return new(score, scored, coverage);
    }

    private static SloDimensionResult NotScored(SloMeasurement measurement, string note, string? stateOverride = null) =>
        new(new(ToName(measurement.Dimension), measurement.State == MeasurementState.Insufficient
                ? "insufficient" : stateOverride ?? "unmeasured",
            null, Target(measurement.Dimension), Source(measurement.Dimension), null,
            string.IsNullOrWhiteSpace(note) ? "量測前提不成立" : note),
            null, null, Severity.Info);

    private static (double Rate, double Depth, double Sli, double Limit, string Target, string Source) Evaluate(SloMeasurement input)
    {
        if (input.Rate is not { } rate || input.MaxValue is not { } max ||
            !double.IsFinite(rate) || !double.IsFinite(max))
            throw new ArgumentException($"Measured SLO input for {input.Dimension} must have finite rate and maximum values.");

        return input.Dimension switch
        {
            SloDimension.Frame when input.Threshold is > 0 and < FrameFrozenMs =>
                (Normalize(rate, FrameErrorBudget, FrameFullRate),
                    Depth(max, input.Threshold.Value, FrameFrozenMs), rate, FramePenaltyLimit, Target(input.Dimension), Source(input.Dimension)),
            SloDimension.Ui =>
                (Clamp(rate / UiEventsPerMinuteFull),
                    Depth(max, UiThresholdMs, UiDepthFullMs), rate, UiPenaltyLimit, Target(input.Dimension), Source(input.Dimension)),
            SloDimension.Audio when input.Threshold is > 0 =>
                (Normalize(rate, AudioErrorBudget, AudioFullRate),
                    Depth(max, input.Threshold.Value, input.Threshold.Value * AudioDepthFullPeriods),
                    rate, AudioPenaltyLimit, Target(input.Dimension), Source(input.Dimension)),
            SloDimension.Wake =>
                (Normalize(rate, WakeErrorBudget, WakeFullRate),
                    Depth(max, WakeThresholdMs, WakeDepthFullMs), rate, WakePenaltyLimit, Target(input.Dimension), Source(input.Dimension)),
            _ => throw new ArgumentException($"Invalid threshold for measured SLO input {input.Dimension}."),
        };
    }

    private static double Normalize(double value, double budget, double full) =>
        Clamp((value - budget) / (full - budget));

    private static double Depth(double value, double threshold, double full)
    {
        if (value <= threshold) return 0;
        return Clamp(Math.Log2(value / threshold) / Math.Log2(full / threshold));
    }

    private static double Clamp(double value) => Math.Clamp(value, 0, 1);

    private static Severity SeverityFor(double violation) => violation switch
    {
        >= 0.7 => Severity.Critical,
        >= 0.4 => Severity.High,
        >= 0.15 => Severity.Medium,
        > 0 => Severity.Low,
        _ => Severity.Info,
    };

    private static string ToName(SloDimension dimension) => dimension switch
    {
        SloDimension.Frame => "frame",
        SloDimension.Ui => "ui_response",
        SloDimension.Audio => "audio",
        SloDimension.Wake => "wake",
        _ => throw new ArgumentOutOfRangeException(nameof(dimension)),
    };

    private static string Target(SloDimension dimension) => dimension switch
    {
        SloDimension.Frame => "前景活躍 frame 間隔 99% <= 2x 更新間隔；>700ms 為 0",
        SloDimension.Ui => ">200ms UI 延遲事件率趨近 0/分",
        SloDimension.Audio => "音訊逾時率 <0.1%；最長 gap <=10 個 pump 週期",
        SloDimension.Wake => "wake latency >10ms <=1%（等價 P99 <10ms）",
        _ => throw new ArgumentOutOfRangeException(nameof(dimension)),
    };

    private static string Source(SloDimension dimension) => dimension switch
    {
        SloDimension.Frame => "public",
        SloDimension.Ui => "public",
        SloDimension.Audio or SloDimension.Wake => "custom",
        _ => throw new ArgumentOutOfRangeException(nameof(dimension)),
    };
}
