namespace QSoft.ETW;

/// <summary>依時間格線保存數值樣本的總和、最小值、最大值及樣本數。</summary>
/// <remarks>沒有樣本的格線回傳 null；平均值是樣本平均，不是時間加權平均。</remarks>
public sealed class TimeSeries
{
    private readonly double[] _sums;
    private readonly double[] _minimums;
    private readonly double[] _maximums;
    private readonly long[] _counts;

    public TimeSeries(TimeGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        Grid = grid;
        _sums = new double[grid.Count];
        _minimums = new double[grid.Count];
        _maximums = new double[grid.Count];
        _counts = new long[grid.Count];
    }

    public TimeGrid Grid { get; }

    public void Add(int index, double value)
    {
        if (!double.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), "樣本必須是有限數值。");
        long count = checked(_counts[index] + 1);
        double sum = _sums[index] + value;
        if (!double.IsFinite(sum))
            throw new OverflowException("樣本總和超出範圍。");

        if (_counts[index] == 0)
            _minimums[index] = _maximums[index] = value;
        else
        {
            _minimums[index] = Math.Min(_minimums[index], value);
            _maximums[index] = Math.Max(_maximums[index], value);
        }
        _sums[index] = sum;
        _counts[index] = count;
    }

    public long Count(int index) => _counts[index];
    public double? Sum(int index) => _counts[index] == 0 ? null : _sums[index];
    public double? Minimum(int index) => _counts[index] == 0 ? null : _minimums[index];
    public double? Maximum(int index) => _counts[index] == 0 ? null : _maximums[index];
    public double? Mean(int index) => _counts[index] == 0 ? null : _sums[index] / _counts[index];

    /// <summary>合併相鄰格線，平均值依樣本數而非各格線平均值計算。</summary>
    public TimeSeries Coarsen(int factor)
    {
        var result = new TimeSeries(Grid.Coarsen(factor));
        for (int i = 0; i < _counts.Length; i++)
        {
            if (_counts[i] == 0)
                continue;
            int target = i / factor;
            long count = checked(result._counts[target] + _counts[i]);
            double sum = result._sums[target] + _sums[i];
            if (!double.IsFinite(sum))
                throw new OverflowException("合併後的樣本總和超出範圍。");
            if (result._counts[target] == 0)
            {
                result._minimums[target] = _minimums[i];
                result._maximums[target] = _maximums[i];
            }
            else
            {
                result._minimums[target] = Math.Min(result._minimums[target], _minimums[i]);
                result._maximums[target] = Math.Max(result._maximums[target], _maximums[i]);
            }
            result._sums[target] = sum;
            result._counts[target] = count;
        }
        return result;
    }
}

/// <summary>以每個時間格線的直方圖彙整延遲，單位為微秒。</summary>
public sealed class HistogramSeries
{
    private readonly LogHistogram?[] _histograms;

    public HistogramSeries(TimeGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        Grid = grid;
        _histograms = new LogHistogram?[grid.Count];
    }

    public TimeGrid Grid { get; }

    public void Add(int index, double microseconds)
    {
        if (!double.IsFinite(microseconds) || microseconds < 0)
            throw new ArgumentOutOfRangeException(nameof(microseconds));
        (_histograms[index] ??= new LogHistogram()).Add(microseconds);
    }

    public long Count(int index) => _histograms[index]?.Count ?? 0;

    /// <summary>匯出該時間格線的非空直方圖格線，供跨視窗合併。</summary>
    public IReadOnlyList<HistogramBin> GetBins(int index) => _histograms[index]?.GetBins() ?? [];

    /// <summary>沒有樣本時回傳 null；超過有限範圍時回傳正無限大。</summary>
    public double? Percentile(int index, double percentile)
    {
        if (!double.IsFinite(percentile) || percentile < 0 || percentile > 1)
            throw new ArgumentOutOfRangeException(nameof(percentile));
        return _histograms[index]?.Percentile(percentile);
    }

    /// <summary>合併半開區間內的原始直方圖，供滑動視窗計算百分位數。</summary>
    public LogHistogram MergeRange(int startInclusive, int endExclusive)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(startInclusive);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(startInclusive, _histograms.Length);
        ArgumentOutOfRangeException.ThrowIfLessThan(endExclusive, startInclusive);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(endExclusive, _histograms.Length);
        var merged = new LogHistogram();
        for (int i = startInclusive; i < endExclusive; i++)
            if (_histograms[i] is { } histogram)
                merged.Merge(histogram);
        return merged;
    }

    /// <summary>合併直方圖的各個格線，不對各格線的百分位數取平均。</summary>
    public HistogramSeries Coarsen(int factor)
    {
        var result = new HistogramSeries(Grid.Coarsen(factor));
        for (int i = 0; i < _histograms.Length; i++)
        {
            if (_histograms[i] is not { } histogram)
                continue;
            int target = i / factor;
            (result._histograms[target] ??= new LogHistogram()).Merge(histogram);
        }
        return result;
    }
}
