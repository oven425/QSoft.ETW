namespace QSoft.ETW;

/// <summary>將追蹤的半開區間 [Start, End) 切分成固定寬度的時間格線。</summary>
/// <remarks>時間必須使用相同的 DateTimeKind 與時鐘基準。本地時間以 UTC 刻度計算經過時間。</remarks>
public sealed class TimeGrid
{
    private readonly long _startTicks;
    private readonly long _endTicks;

    public TimeGrid(DateTime start, DateTime end, TimeSpan bucket)
    {
        if (start.Kind != end.Kind)
            throw new ArgumentException("起點與終點必須使用相同的 DateTimeKind。", nameof(end));
        long startTicks = GetTimelineTicks(start);
        long endTicks = GetTimelineTicks(end);
        if (endTicks <= startTicks)
            throw new ArgumentOutOfRangeException(nameof(end), "終點必須晚於起點。");
        if (bucket <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(bucket), "格線寬度必須大於零。");

        long duration = endTicks - startTicks;
        long count = 1 + (duration - 1) / bucket.Ticks;
        if (count > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(bucket), "格線數量超出支援範圍。");

        Start = start;
        End = end;
        Bucket = bucket;
        Count = (int)count;
        _startTicks = startTicks;
        _endTicks = endTicks;
    }

    public DateTime Start { get; }
    public DateTime End { get; }
    public TimeSpan Bucket { get; }
    public int Count { get; }

    /// <summary>使用 ETL 標頭提供的追蹤起訖時間建立格線。</summary>
    public static TimeGrid FromResult(EtlReadResult result, TimeSpan bucket)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.TraceStartTime is not { } start || result.TraceEndTime is not { } end)
            throw new InvalidOperationException("ETL 缺少追蹤起點或終點，無法建立時間格線。");
        return new TimeGrid(start, end, bucket);
    }

    /// <summary>回傳時間所屬格線的索引；不在追蹤範圍內時回傳 -1。</summary>
    public int IndexOf(DateTime time)
    {
        ValidateKind(time, nameof(time));
        long ticks = GetTimelineTicks(time);
        return ticks < _startTicks || ticks >= _endTicks ? -1 : (int)((ticks - _startTicks) / Bucket.Ticks);
    }

    public DateTime BucketStart(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        long ticks = _startTicks + index * Bucket.Ticks;
        return Start.Kind == DateTimeKind.Local
            ? new DateTime(ticks, DateTimeKind.Utc).ToLocalTime()
            : new DateTime(ticks, Start.Kind);
    }

    /// <summary>將區間裁切到追蹤範圍，並依照各格線的重疊時間呼叫委派。</summary>
    public void SpreadInterval(DateTime start, DateTime end, Action<int, TimeSpan> addOverlap)
    {
        ArgumentNullException.ThrowIfNull(addOverlap);
        ValidateKind(start, nameof(start));
        ValidateKind(end, nameof(end));
        long startTicks = GetTimelineTicks(start);
        long intervalEndTicks = GetTimelineTicks(end);
        if (intervalEndTicks < startTicks)
            throw new ArgumentOutOfRangeException(nameof(end), "區間終點不可早於起點。");

        long beginTicks = Math.Max(startTicks, _startTicks);
        long endTicks = Math.Min(intervalEndTicks, _endTicks);
        if (beginTicks >= endTicks)
            return;

        int index = (int)((beginTicks - _startTicks) / Bucket.Ticks);
        while (beginTicks < endTicks)
        {
            long bucketStartTicks = _startTicks + index * Bucket.Ticks;
            long available = endTicks - bucketStartTicks;
            long nextTicks = available <= Bucket.Ticks ? endTicks : bucketStartTicks + Bucket.Ticks;
            addOverlap(index, TimeSpan.FromTicks(nextTicks - beginTicks));
            beginTicks = nextTicks;
            index++;
        }
    }

    /// <summary>以整數倍寬度建立同一起訖時間的較粗格線。</summary>
    public TimeGrid Coarsen(int factor)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(factor);
        if (Bucket.Ticks > TimeSpan.MaxValue.Ticks / factor)
            throw new ArgumentOutOfRangeException(nameof(factor), "格線寬度超出支援範圍。");
        return new TimeGrid(Start, End, TimeSpan.FromTicks(Bucket.Ticks * factor));
    }

    private void ValidateKind(DateTime value, string parameterName)
    {
        if (value.Kind != Start.Kind)
            throw new ArgumentException("時間必須與格線使用相同的 DateTimeKind。", parameterName);
    }

    private static long GetTimelineTicks(DateTime value) =>
        value.Kind == DateTimeKind.Local ? value.ToUniversalTime().Ticks : value.Ticks;
}
