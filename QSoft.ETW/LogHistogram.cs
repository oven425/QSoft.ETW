namespace QSoft.ETW;

/// <summary>非空直方圖格線；上界為 null 表示超出有限範圍。</summary>
public readonly record struct HistogramBin(double? UpperBoundMicroseconds, long Count);

/// <summary>以微秒為單位、每倍數八格的可合併延遲直方圖。</summary>
/// <remarks>百分位數回傳該格的上界；超過最大有限上界的值回傳正無限大。</remarks>
public sealed class LogHistogram
{
    private static readonly double[] UpperBounds = CreateUpperBounds();
    private readonly long[] _counts = new long[UpperBounds.Length + 1];

    public long Count { get; private set; }

    /// <summary>依上界順序匯出非空格線，可用於合併多個視窗而不平均百分位數。</summary>
    public IReadOnlyList<HistogramBin> GetBins()
    {
        var bins = new List<HistogramBin>();
        for (int i = 0; i < _counts.Length; i++)
            if (_counts[i] != 0)
                bins.Add(new(i < UpperBounds.Length ? UpperBounds[i] : null, _counts[i]));
        return bins;
    }

    /// <summary>記錄非負、有限的延遲，單位為微秒。</summary>
    public void Add(double microseconds)
    {
        if (!double.IsFinite(microseconds) || microseconds < 0)
            throw new ArgumentOutOfRangeException(nameof(microseconds));

        int index = Array.BinarySearch(UpperBounds, microseconds);
        if (index < 0)
            index = ~index;
        checked
        {
            long count = Count + 1;
            _counts[index]++;
            Count = count;
        }
    }

    /// <summary>將另一個相同規格的直方圖合併到目前的直方圖。</summary>
    public void Merge(LogHistogram other)
    {
        ArgumentNullException.ThrowIfNull(other);
        long total = checked(Count + other.Count);
        for (int i = 0; i < _counts.Length; i++)
            checked { _ = _counts[i] + other._counts[i]; }
        for (int i = 0; i < _counts.Length; i++)
            _counts[i] += other._counts[i];
        Count = total;
    }

    /// <summary>回傳 nearest-rank 百分位數的格線上界；沒有樣本時回傳 null。</summary>
    public double? Percentile(double percentile)
    {
        if (!double.IsFinite(percentile) || percentile < 0 || percentile > 1)
            throw new ArgumentOutOfRangeException(nameof(percentile));
        if (Count == 0)
            return null;

        double rank = Math.Max(1, Math.Ceiling(percentile * Count));
        long cumulative = 0;
        for (int i = 0; i < _counts.Length; i++)
        {
            cumulative += _counts[i];
            if (cumulative >= rank)
                return i < UpperBounds.Length ? UpperBounds[i] : double.PositiveInfinity;
        }
        throw new InvalidOperationException("直方圖的樣本數不一致。");
    }

    private static double[] CreateUpperBounds()
    {
        var bounds = new List<double>();
        for (int i = 0; ; i++)
        {
            double upperBound = Math.Pow(2, i / 8.0);
            bounds.Add(upperBound);
            if (upperBound >= 100_000_000)
                return bounds.ToArray();
        }
    }
}
