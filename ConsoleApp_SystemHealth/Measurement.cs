namespace ConsoleApp_SystemHealth;

internal enum MeasurementState { Ok, Abnormal, Unmeasured, Insufficient }

internal sealed record MeasurementAssessment(MeasurementState State, string Reason)
{
    public Status ToStatus() => State switch
    {
        MeasurementState.Ok => Status.Ok,
        MeasurementState.Abnormal => Status.Bad,
        _ => Status.Unknown,
    };

    public static MeasurementAssessment Provider(bool selectionKnown, bool enabled, int events, int payloads,
        bool zeroEventsAreNormal = true)
    {
        if (events > 0 && !enabled && selectionKnown)
            return new(MeasurementState.Abnormal, "擷取設定標示未啟用，但觀察到事件");
        if (events > 0)
            return payloads > 0
                ? new(MeasurementState.Ok, selectionKnown ? "已觀察到有效事件樣本" : "已觀察到事件樣本；擷取設定未知")
                : new(MeasurementState.Insufficient, "有事件，但未解出有效 payload");
        if (!selectionKnown)
            return new(MeasurementState.Unmeasured, "啟用狀態未知、未觀察到事件");
        if (!enabled)
            return new(MeasurementState.Unmeasured, "未啟用");
        return zeroEventsAreNormal
            ? new(MeasurementState.Ok, "已啟用、期間未觸發")
            : new(MeasurementState.Unmeasured, "已啟用，但本次未觀察到所需活動");
    }
}
