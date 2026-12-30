namespace QSoft.ETW;

/// <summary>依 DiskIo 完成事件與可明確配對的起始事件建立的時間序列。</summary>
/// <remarks>
/// 配對的 outstanding 時間只包含完整配對的操作，並非完整的磁碟忙碌時間或實際硬體佇列深度。
/// 沒有事件不代表已啟用 provider，也不代表沒有 I/O。
/// </remarks>
public interface IDiskIoDataSource
{
    TimeGrid Grid { get; }
    IReadOnlyDictionary<uint, DiskIoSeries> Disks { get; }
    DiskIoSeries UnknownDisk { get; }
    long CompletionCount { get; }
    long MissingDiskNumberCount { get; }
    long MissingTransferSizeCount { get; }
    long InvalidDurationCount { get; }
    int UnmatchedInitializations { get; }
    int UnmatchedCompletions { get; }
}

public sealed class DiskIoSeries
{
    internal DiskIoSeries(TimeGrid grid)
    {
        Read = new double[grid.Count];
        Write = new double[grid.Count];
        Operations = new long[grid.Count];
        Outstanding = new double[grid.Count];
        ResponseLatency = new HistogramSeries(grid);
        MatchedLatency = new HistogramSeries(grid);
    }

    internal double[] Read { get; }
    internal double[] Write { get; }
    internal long[] Operations { get; }
    internal double[] Outstanding { get; }
    public IReadOnlyList<double> ReadBytes => Read;
    public IReadOnlyList<double> WriteBytes => Write;
    public IReadOnlyList<long> CompletedOperations => Operations;
    public IReadOnlyList<double> MatchedOutstandingSeconds => Outstanding;
    /// <summary>完成事件的 HighResResponseTime；單位為微秒。</summary>
    public HistogramSeries ResponseLatency { get; }
    /// <summary>Init 與完成事件之間的時間；單位為微秒。</summary>
    public HistogramSeries MatchedLatency { get; }
}

public static class DiskIoDataSourceExtensions
{
    /// <summary>擷取需 DISK_IO；配對起點另需 DISK_IO_INIT。Result 在讀檔完成後可用。</summary>
    public static IPendingResult<IDiskIoDataSource> UseDiskIoData(this EtlFileReader reader, TimeSpan? bucket = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TimeSpan width = bucket ?? TimeSpan.FromSeconds(1);
        if (width <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(bucket));
        var collector = new DiskIoDataSourceCollector(width);
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class DiskIoDataSourceCollector(TimeSpan bucket) : IEtlReaderPlugin, IPendingResult<IDiskIoDataSource>
{
    private DeferredTimeGrid? _grid;
    private EtlFileReader? _reader;
    private DiskIoAccumulator? _accumulator;
    private bool _completed;

    public IDiskIoDataSource Result => _completed && _accumulator is not null
        ? _accumulator : throw new InvalidOperationException("尚未完成 ProcessFile()，無法取得 DiskIo 資料。");

    public void Attach(EtlFileReader reader)
    {
        _grid = new DeferredTimeGrid(bucket);
        _reader = reader;
        _accumulator = null;
        _completed = false;
        reader.DiskIoOperation += OnOperation;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.DiskIoOperation -= OnOperation;
        _reader = null;
    }

    public void Complete(EtlReadResult result)
    {
        _accumulator ??= new DiskIoAccumulator(_grid!.Require(result));
        _accumulator.Complete(result.UnmatchedDiskIoInitializations, result.UnmatchedDiskIoCompletions);
        _completed = true;
    }

    private void OnOperation(in DiskIoMatchedOperation operation)
    {
        if (_accumulator is null && _grid!.TryGet(_reader!.Result) is { } grid)
            _accumulator = new DiskIoAccumulator(grid);
        _accumulator?.Add(in operation);
    }
}

internal sealed class DiskIoAccumulator(TimeGrid grid) : IDiskIoDataSource
{
    private readonly Dictionary<uint, DiskIoSeries> _disks = [];
    public TimeGrid Grid { get; } = grid;
    public IReadOnlyDictionary<uint, DiskIoSeries> Disks => _disks;
    public DiskIoSeries UnknownDisk { get; } = new(grid);
    public long CompletionCount { get; private set; }
    public long MissingDiskNumberCount { get; private set; }
    public long MissingTransferSizeCount { get; private set; }
    public long InvalidDurationCount { get; private set; }
    public int UnmatchedInitializations { get; private set; }
    public int UnmatchedCompletions { get; private set; }

    public void Add(in DiskIoMatchedOperation operation)
    {
        var completion = operation.Completion;
        CompletionCount++;
        DiskIoSeries disk;
        if (completion.DiskNumberValue is uint number)
        {
            if (!_disks.TryGetValue(number, out disk!))
                _disks.Add(number, disk = new DiskIoSeries(Grid));
        }
        else
        {
            MissingDiskNumberCount++;
            disk = UnknownDisk;
        }

        int index = Grid.IndexOf(completion.Timestamp);
        if (index >= 0)
        {
            disk.Operations[index]++;
            if (completion.Kind is DiskIoKind.Read or DiskIoKind.Write)
            {
                if (completion.TransferSizeValue is uint size)
                    (completion.Kind == DiskIoKind.Read ? disk.Read : disk.Write)[index] += size;
                else
                    MissingTransferSizeCount++;
            }
            if (completion.ResponseTimeMSec is double latency)
            {
                if (double.IsFinite(latency) && latency >= 0 && latency <= double.MaxValue / 1000)
                    disk.ResponseLatency.Add(index, latency * 1000);
                else
                    InvalidDurationCount++;
            }
        }

        if (operation.Initialization is not { } initialization) return;
        long start = Ticks(initialization.Timestamp);
        long end = Ticks(completion.Timestamp);
        if (initialization.Timestamp.Kind != completion.Timestamp.Kind || end < start)
        {
            InvalidDurationCount++;
            return;
        }
        Grid.SpreadInterval(initialization.Timestamp, completion.Timestamp,
            (i, overlap) => disk.Outstanding[i] += overlap.TotalSeconds);
        if (index >= 0)
            disk.MatchedLatency.Add(index, (end - start) / 10d);
    }

    public void Complete(int unmatchedInitializations, int unmatchedCompletions)
    {
        UnmatchedInitializations = unmatchedInitializations;
        UnmatchedCompletions = unmatchedCompletions;
    }

    private static long Ticks(DateTime value) => value.Kind == DateTimeKind.Local ? value.ToUniversalTime().Ticks : value.Ticks;
}
