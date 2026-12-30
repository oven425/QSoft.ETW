namespace QSoft.ETW;

/// <summary>依 CSwitch 與 ReadyThread 重建的已觀察排程資料。</summary>
/// <remarks>
/// CPU 時間不包含針對 DPC/ISR 的修正；不能直接視為完整的系統 CPU 使用率。
/// Ready 只包括追蹤中觀察到起點的區間；事件遺失、初始狀態及未能歸屬的執行緒會降低完整性。
/// 處理器編號來自事件的 byte 欄位，尚未區分 processor group。
/// </remarks>
public interface ICpuSchedulingDataSource
{
    TimeGrid Grid { get; }
    IReadOnlyDictionary<byte, CpuProcessorSeries> Processors { get; }
    IReadOnlyDictionary<uint, CpuProcessSeries> Processes { get; }
    IReadOnlyList<double> ReadySeconds { get; }
    IReadOnlyList<double> UnattributedRunningSeconds { get; }
    HistogramSeries CompletedReadyLatency { get; }
    long SwitchEvents { get; }
    long ReadyEvents { get; }
    long MismatchedSwitches { get; }
    long OutOfOrderEvents { get; }
    long DuplicateReadyEvents { get; }
    long IncompleteReadyIntervals { get; }
    long MissingReadyTransitions { get; }
    uint EventsLost { get; }
    uint BuffersLost { get; }
}

public sealed class CpuProcessorSeries
{
    internal CpuProcessorSeries(int count)
    {
        Observed = new double[count];
        Busy = new double[count];
    }

    internal double[] Observed { get; }
    internal double[] Busy { get; }
    public IReadOnlyList<double> ObservedSeconds => Observed;
    public IReadOnlyList<double> BusySeconds => Busy;
}

public sealed class CpuProcessSeries
{
    internal CpuProcessSeries(int count)
    {
        Running = new double[count];
        Ready = new double[count];
        Waiting = new double[count];
    }

    internal double[] Running { get; }
    internal double[] Ready { get; }
    internal double[] Waiting { get; }
    public IReadOnlyList<double> RunningSeconds => Running;
    public IReadOnlyList<double> ReadySeconds => Ready;
    public IReadOnlyList<double> WaitingSeconds => Waiting;
}

public static class CpuSchedulingDataSourceExtensions
{
    /// <summary>
    /// 串流彙整排程事件；擷取需 PROCESS、THREAD、CSWITCH 及 DISPATCHER 旗標。
    /// 開始讀檔前先呼叫本方法，完成 <see cref="EtlFileReader.ProcessFile"/> 後取得 Result。
    /// </summary>
    public static IPendingResult<ICpuSchedulingDataSource> UseCpuSchedulingData(
        this EtlFileReader reader, TimeSpan? bucket = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        TimeSpan width = bucket ?? TimeSpan.FromSeconds(1);
        if (width <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(bucket));
        var collector = new CpuSchedulingDataSourceCollector(width);
        reader.Plugins.Add(collector);
        return collector;
    }
}

internal sealed class CpuSchedulingDataSourceCollector(TimeSpan bucket) : IEtlReaderPlugin, IPendingResult<ICpuSchedulingDataSource>
{
    private EtlFileReader? _reader;
    private CpuSchedulingAccumulator? _accumulator;
    private string? _error;
    private bool _completed;

    public ICpuSchedulingDataSource Result => _completed && _accumulator is not null
        ? _accumulator
        : throw new InvalidOperationException("尚未完成 ProcessFile()，無法取得 CPU 排程資料。");

    public void Attach(EtlFileReader reader)
    {
        _reader = reader;
        _accumulator = null;
        _error = null;
        _completed = false;
        reader.ThreadCSwitch += OnSwitch;
        reader.ThreadReady += OnReady;
        reader.ThreadStart += OnThreadStart;
        reader.ThreadDCStart += OnThreadStart;
        reader.ThreadStop += OnThreadStop;
    }

    public void Detach(EtlFileReader reader)
    {
        reader.ThreadCSwitch -= OnSwitch;
        reader.ThreadReady -= OnReady;
        reader.ThreadStart -= OnThreadStart;
        reader.ThreadDCStart -= OnThreadStart;
        reader.ThreadStop -= OnThreadStop;
        _reader = null;
    }

    public void Complete(EtlReadResult result)
    {
        EnsureAccumulator(result);
        if (_error is not null)
            throw new InvalidOperationException(_error);
        _accumulator!.Complete(result.EventsLost, result.BuffersLost);
        _completed = true;
    }

    private void EnsureAccumulator(EtlReadResult result)
    {
        if (_accumulator is not null || _error is not null)
            return;
        try
        {
            _accumulator = new CpuSchedulingAccumulator(TimeGrid.FromResult(result, bucket));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _error = $"無法建立 CPU 排程時間格線：{ex.Message}";
        }
    }

    private CpuSchedulingAccumulator? GetAccumulator()
    {
        EnsureAccumulator(_reader!.Result);
        return _accumulator;
    }

    private void OnSwitch(in CSwitchEventInfo data) => GetAccumulator()?.Switch(in data);
    private void OnReady(in ReadyThreadEventInfo data) => GetAccumulator()?.Ready(in data);
    private void OnThreadStart(in ThreadStartStopEventInfo data) => GetAccumulator()?.StartThread(in data);
    private void OnThreadStop(in ThreadStartStopEventInfo data) => GetAccumulator()?.StopThread(in data);
}

internal sealed class CpuSchedulingAccumulator : ICpuSchedulingDataSource
{
    private readonly record struct RunningThread(uint ThreadId, uint? ProcessId, DateTime Start);
    private readonly record struct PendingThread(DateTime Start, uint? ProcessId);

    private readonly Dictionary<byte, RunningThread> _running = [];
    private readonly Dictionary<uint, uint> _threadProcesses = [];
    private readonly Dictionary<uint, PendingThread> _ready = [];
    private readonly Dictionary<uint, PendingThread> _waiting = [];
    private readonly Dictionary<byte, CpuProcessorSeries> _processors = [];
    private readonly Dictionary<uint, CpuProcessSeries> _processes = [];
    private readonly double[] _readySeconds;
    private readonly double[] _unattributedRunning;
    private long _lastEventTicks = long.MinValue;
    private bool _completed;

    public CpuSchedulingAccumulator(TimeGrid grid)
    {
        Grid = grid;
        _readySeconds = new double[grid.Count];
        _unattributedRunning = new double[grid.Count];
        CompletedReadyLatency = new HistogramSeries(grid);
    }

    public TimeGrid Grid { get; }
    public IReadOnlyDictionary<byte, CpuProcessorSeries> Processors => _processors;
    public IReadOnlyDictionary<uint, CpuProcessSeries> Processes => _processes;
    public IReadOnlyList<double> ReadySeconds => _readySeconds;
    public IReadOnlyList<double> UnattributedRunningSeconds => _unattributedRunning;
    public HistogramSeries CompletedReadyLatency { get; }
    public long SwitchEvents { get; private set; }
    public long ReadyEvents { get; private set; }
    public long MismatchedSwitches { get; private set; }
    public long OutOfOrderEvents { get; private set; }
    public long DuplicateReadyEvents { get; private set; }
    public long IncompleteReadyIntervals { get; private set; }
    public long MissingReadyTransitions { get; private set; }
    public uint EventsLost { get; private set; }
    public uint BuffersLost { get; private set; }

    public void StartThread(in ThreadStartStopEventInfo data)
    {
        if (!Accept(data.Timestamp)) return;
        _threadProcesses[data.ThreadId] = data.ProcessId;
    }

    public void StopThread(in ThreadStartStopEventInfo data)
    {
        if (!Accept(data.Timestamp)) return;
        if (_ready.Remove(data.ThreadId, out var ready))
        {
            AddReady(ready, data.Timestamp, completed: false);
            IncompleteReadyIntervals++;
        }
        if (_waiting.Remove(data.ThreadId, out var waiting))
            AddProcessSpan(waiting.ProcessId, waiting.Start, data.Timestamp, static p => p.Waiting);
        _threadProcesses.Remove(data.ThreadId);
    }

    public void Ready(in ReadyThreadEventInfo data)
    {
        ReadyEvents++;
        if (!Accept(data.Timestamp) || data.ReadiedThreadId == 0) return;
        uint tid = data.ReadiedThreadId;
        uint? pid = ProcessFor(tid);
        if (_waiting.Remove(tid, out var waiting))
        {
            pid ??= waiting.ProcessId;
            AddProcessSpan(waiting.ProcessId ?? pid, waiting.Start, data.Timestamp, static p => p.Waiting);
        }
        if (!_ready.TryAdd(tid, new(data.Timestamp, pid)))
            DuplicateReadyEvents++;
    }

    public void Switch(in CSwitchEventInfo data)
    {
        SwitchEvents++;
        if (!Accept(data.Timestamp)) return;

        if (_running.Remove(data.ProcessorNumber, out var previous))
        {
            if (previous.ThreadId == data.OldThreadId)
                AddRunning(data.ProcessorNumber, previous, data.Timestamp);
            else
                MismatchedSwitches++;
        }

        uint oldTid = data.OldThreadId;
        uint newTid = data.NewThreadId;
        if (oldTid != 0 && oldTid != newTid)
        {
            uint? oldPid = data.OldProcessId ?? ProcessFor(oldTid);
            if (data.OldThreadState is 1 or 3 or 7)
            {
                if (!_ready.TryAdd(oldTid, new(data.Timestamp, oldPid)))
                    DuplicateReadyEvents++;
            }
            else if (data.OldThreadState == 5)
                _waiting[oldTid] = new(data.Timestamp, oldPid);
        }

        if (_ready.Remove(newTid, out var ready))
            AddReady(ready with { ProcessId = ready.ProcessId ?? data.NewProcessId ?? ProcessFor(newTid) }, data.Timestamp, completed: true);
        else if (_waiting.Remove(newTid))
            MissingReadyTransitions++;

        _running[data.ProcessorNumber] = new(newTid, data.NewProcessId ?? ProcessFor(newTid), data.Timestamp);
    }

    public void Complete(uint eventsLost, uint buffersLost)
    {
        if (_completed) throw new InvalidOperationException("CPU 排程資料已完成。");
        foreach (var (processor, running) in _running)
            AddRunning(processor, running, Grid.End);
        foreach (var ready in _ready.Values)
        {
            AddReady(ready, Grid.End, completed: false);
            IncompleteReadyIntervals++;
        }
        foreach (var waiting in _waiting.Values)
            AddProcessSpan(waiting.ProcessId, waiting.Start, Grid.End, static p => p.Waiting);
        EventsLost = eventsLost;
        BuffersLost = buffersLost;
        _completed = true;
    }

    private bool Accept(DateTime timestamp)
    {
        if (timestamp.Kind != Grid.Start.Kind || Ticks(timestamp) < _lastEventTicks)
        {
            OutOfOrderEvents++;
            return false;
        }
        _lastEventTicks = Ticks(timestamp);
        return true;
    }

    private static long Ticks(DateTime time) => time.Kind == DateTimeKind.Local ? time.ToUniversalTime().Ticks : time.Ticks;
    private uint? ProcessFor(uint tid) => _threadProcesses.TryGetValue(tid, out uint pid) ? pid : null;

    private void AddRunning(byte processor, RunningThread running, DateTime end)
    {
        if (Ticks(end) < Ticks(running.Start)) return;
        if (!_processors.TryGetValue(processor, out var core))
            _processors.Add(processor, core = new CpuProcessorSeries(Grid.Count));
        Grid.SpreadInterval(running.Start, end, (i, overlap) =>
        {
            core.Observed[i] += overlap.TotalSeconds;
            if (running.ThreadId != 0) core.Busy[i] += overlap.TotalSeconds;
        });
        if (running.ThreadId == 0) return;
        uint? pid = running.ProcessId ?? ProcessFor(running.ThreadId);
        if (pid is null)
            Grid.SpreadInterval(running.Start, end, (i, overlap) => _unattributedRunning[i] += overlap.TotalSeconds);
        else
            AddProcessSpan(pid, running.Start, end, static p => p.Running);
    }

    private void AddReady(PendingThread ready, DateTime end, bool completed)
    {
        if (Ticks(end) < Ticks(ready.Start)) return;
        Grid.SpreadInterval(ready.Start, end, (i, overlap) => _readySeconds[i] += overlap.TotalSeconds);
        AddProcessSpan(ready.ProcessId, ready.Start, end, static p => p.Ready);
        int index = Grid.IndexOf(end);
        if (completed && index >= 0)
            CompletedReadyLatency.Add(index, (Ticks(end) - Ticks(ready.Start)) / 10d);
    }

    private void AddProcessSpan(uint? pid, DateTime start, DateTime end, Func<CpuProcessSeries, double[]> select)
    {
        if (pid is null || Ticks(end) < Ticks(start)) return;
        if (!_processes.TryGetValue(pid.Value, out var process))
            _processes.Add(pid.Value, process = new CpuProcessSeries(Grid.Count));
        double[] values = select(process);
        Grid.SpreadInterval(start, end, (i, overlap) => values[i] += overlap.TotalSeconds);
    }
}
