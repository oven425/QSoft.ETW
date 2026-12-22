using QSoft.ETW;

namespace ConsoleApp_SystemHealth;

internal static class Stats
{
    public static double Percentile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 0) return double.NaN;
        double rank = p / 100.0 * (sorted.Count - 1);
        int lo = (int)Math.Floor(rank), hi = (int)Math.Ceiling(rank);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }

    public static double[] Sorted(IEnumerable<double> values)
    {
        double[] a = [.. values];
        Array.Sort(a);
        return a;
    }

    public static string Ms(double ms) => double.IsNaN(ms) ? "—" : ms >= 100 ? $"{ms:F0} ms" : ms >= 1 ? $"{ms:F1} ms" : $"{ms * 1000:F0} µs";
    public static string Pct(double v) => double.IsNaN(v) ? "—" : $"{v * 100:F1}%";
    public static double TicksToMs(long ticks) => ticks / (double)TimeSpan.TicksPerMillisecond;
}

/// <summary>週期性即時執行緒(音訊引擎、MMCSS 工作等)的一次逾時。</summary>
internal sealed record DeadlineMiss(long Start, long End, double GapMs, double LatencyMs, string Cause, string Culprit, string CulpritKind, string Detail)
{
    /// <summary>是否找到直接原因(DPC/ISR、CPU 競爭、分頁、CPU 飽和);間接/未知為 false。</summary>
    public bool Direct { get; init; } = true;
}

internal sealed class PeriodicThread
{
    public required uint Tid { get; init; }
    public required uint Pid { get; init; }
    public required string Label { get; init; }
    public required double PeriodMs { get; init; }
    public required int Activations { get; init; }
    public required int Priority { get; init; }
    public required bool AudioLike { get; init; }
    public double LatencyP99Ms { get; init; } = double.NaN;
    public List<long> ActivationTimes { get; } = [];
    public List<DeadlineMiss> Misses { get; } = [];
}

internal sealed class FrameStream
{
    public required uint Pid { get; init; }
    public required string Label { get; init; }
    public required double MedianMs { get; init; }
    public required double P99Ms { get; init; }
    public required int Frames { get; init; }
    public required long FirstFrameTicks { get; init; }
    public required long LastFrameTicks { get; init; }
    public List<(long Start, long End, double Ms)> Hitches { get; } = [];
}

/// <summary>分析流程:先算各資源的 USE 與各路徑的 RED,再由 <see cref="Rules"/> 轉成依影響排序的發現。</summary>
internal sealed partial class Analyzer
{
    private readonly TraceData _t;
    private readonly Identity _id;
    private readonly SchedModel _m;
    private readonly ModuleResolver _mods;
    private readonly double _dur;
    private readonly Dictionary<ulong, string> _routineCache = [];

    // 衍生指標(供規則與報表共用)
    private double[] _cpuUtil = [];
    private double[] _diskBusy = [];
    private double[] _diskLatency = [];
    private double[] _gpuBusy = [];
    private double[] _freqBin = [];
    private double[] _diskLatSorted = [];
    private double[] _wakeLatSorted = [];
    private double[] _hiPriWakeLatSorted = [];
    private readonly List<PeriodicThread> _periodic = [];
    private Dictionary<ThreadIdentity, List<WaitSpan>>? _pagingByTid;
    private List<ProcRec>? _starts;
    private readonly List<FrameStream> _frames = [];
    private readonly List<DriverRow> _drivers = [];
    private readonly Dictionary<uint, double> _diskBytesByPid = [];
    private readonly Dictionary<uint, long> _diskCountByPid = [];
    private readonly Dictionary<uint, double> _netBytesByPid = [];
    private readonly HashSet<uint> _gpuPids = [];
    private double _gpuQueueP95Ms = double.NaN;
    private string _gpuTopEngine = "";
    private double _gpuOverall = double.NaN;

    public Analyzer(TraceData trace)
    {
        _t = trace;
        _id = new Identity(trace);
        _m = SchedModel.Build(trace, _id);
        _mods = new ModuleResolver(trace.Images);
        _dur = Math.Max(1e-6, trace.DurationSeconds);
    }

    internal SchedModel Model => _m;

    public HealthReport Run(string path)
    {
        ComputeCpu();
        ComputeInterrupts();
        ComputeDisk();
        ComputeNetwork();
        ComputeGpu();
        ComputeFrequency();
        ComputePeriodic();
        ComputeFrames();

        List<Finding> findings = [];
        List<Check> healthy = [];
        Rules(findings, healthy);
        bool degraded = _t.Metadata.EventsLost > 0 || _t.Metadata.BuffersLost > 0;
        if (degraded)
            foreach (Finding f in findings.Where(f => f.Confidence > Confidence.Low))
            {
                f.Confidence--;
                f.ConfidenceReason += "(追蹤有遺失事件,信心降一級)";
            }
        foreach (Finding f in findings) f.Score += (int)f.Severity * 1000;
        findings.Sort((a, b) => a.Severity != b.Severity ? b.Severity.CompareTo(a.Severity) : b.Score.CompareTo(a.Score));

        double penalty = findings.Sum(f => f.Severity switch
        {
            Severity.Critical => 25, Severity.High => 15, Severity.Medium => 7, Severity.Low => 2, _ => 0,
        });
        bool scorable = _t.Switches.Count > 0 && !degraded;
        HealthReport report = new()
        {
            TracePath = path,
            TraceStart = new DateTime(_t.Start),
            DurationSeconds = _dur,
            Cores = _m.Cores,
            MemoryGb = _t.Metadata.UsableMemorySizeBytes / 1024.0 / 1024 / 1024,
            ProcessCount = _t.Processes.Select(p => p.Pid).Distinct().Count(),
            EventsLost = _t.Metadata.EventsLost,
            BuffersLost = _t.Metadata.BuffersLost,
            HealthScore = scorable ? Math.Max(0, 100 - penalty) : null,
            ScoreNote = _t.Switches.Count == 0 ? "缺少 CSwitch 事件,無法評分"
                : degraded ? "追蹤有遺失事件,分數不可靠且已停用"
                : "100 減去各發現的嚴重度權重(嚴重 25/高 15/中 7/低 2)",
            BinSeconds = _m.BinTicks / (double)TimeSpan.TicksPerSecond,
            Findings = findings,
            Healthy = healthy,
            Use = BuildUse(),
            Red = BuildRed(),
            Processes = BuildProcesses(),
            Drivers = _drivers,
            Heat = BuildHeat(),
            Markers = BuildMarkers(findings),
            Gaps = BuildGaps(),
        };
        report.Kpi["CPU 平均使用率"] = Stats.Pct(_cpuUtil.Average());
        report.Kpi["CPU 壓力 (some)"] = Stats.Pct(_m.CpuSome.Average());
        int rollingBins = (int)Math.Min(_m.Bins, Math.Max(1, TimeSpan.FromSeconds(10).Ticks / _m.BinTicks));
        report.Kpi["CPU some 滾動 10s"] = Stats.Pct(_m.CpuSome.Skip(Math.Max(0, _m.Bins - rollingBins)).Average());
        report.Kpi["CPU stall 總秒數"] = $"{_m.CpuSome.Average() * _dur:F1} s";
        report.Kpi["Memory stall 總秒數"] = $"{_m.PagingSome.Average() * _dur:F1} s";
        report.Kpi["Disk stall 總秒數"] = $"{_m.DiskSome.Average() * _dur:F1} s";
        report.Kpi["DPC/ISR 佔 CPU"] = Stats.Pct(_m.CoreInterruptTicks.Sum() / (double)(_m.End - _m.Start) / _m.Cores);
        report.Kpi["即時工作逾時"] = _periodic.Count == 0 ? "—"
            : !_m.HasReady && !_periodic.Any(p => p.AudioLike) ? "?(需 DISPATCHER)"
            : _periodic.Sum(p => p.Misses.Count).ToString();
        report.Kpi["畫面卡頓"] = _frames.Count == 0 ? "—" : _frames.Sum(f => f.Hitches.Count).ToString();
        report.Kpi["磁碟延遲 P95"] = _diskLatSorted.Length == 0 ? "—" : Stats.Ms(Stats.Percentile(_diskLatSorted, 95));
        return report;
    }

    // ───────────────────────────── 指標計算 ─────────────────────────────

    private void ComputeCpu()
    {
        _cpuUtil = [.. _m.CpuBusy.Select(b => b / (_m.BinTicks * (double)_m.Cores))];
        _wakeLatSorted = Stats.Sorted(_m.Runnable.Where(r => r.AfterWake).Select(r => Stats.TicksToMs(r.End - r.Start)));
        _hiPriWakeLatSorted = Stats.Sorted(_m.Runnable
            .Where(r => r.AfterWake && _m.ThreadAt(r.Tid, r.Start) is { } s && s.MaxPriority >= 13)
            .Select(r => Stats.TicksToMs(r.End - r.Start)));
    }

    private string Routine(ulong routine)
    {
        if (_routineCache.TryGetValue(routine, out var name)) return name;
        name = routine == 0 ? "(未知)" : _mods.Resolve(routine) ?? $"0x{routine:X}";
        _routineCache[routine] = name;
        return name;
    }

    private void ComputeInterrupts()
    {
        long span = _m.End - _m.Start;
        var byModule = _t.Interrupts.GroupBy(i => Routine(i.Routine));
        foreach (var g in byModule)
        {
            double dpc = 0, isr = 0, max = 0;
            long count = 0, over = 0;
            long[] perCore = new long[_m.Cores];
            foreach (InterruptRec i in g)
            {
                long d = i.End - i.Start;
                if (i.IsDpc) dpc += d; else isr += d;
                count++;
                max = Math.Max(max, d);
                if (d >= TimeSpan.TicksPerMillisecond) over++;
                if (i.Core < perCore.Length) perCore[i.Core] += d;
            }
            _drivers.Add(new DriverRow(g.Key, dpc / TimeSpan.TicksPerMillisecond, isr / TimeSpan.TicksPerMillisecond, count,
                max / 10.0, over, perCore.Max() * 100.0 / span));
        }
        _drivers.Sort((a, b) => (b.DpcMs + b.IsrMs).CompareTo(a.DpcMs + a.IsrMs));
    }

    internal static double[] WorstDeviceBusy(IEnumerable<(uint Disk, long Start, long End)> disks, long start, long binTicks, int bins)
    {
        double[] worst = new double[bins];
        foreach (var device in disks.GroupBy(d => d.Disk))
        {
            double[] deviceBusy = SchedModel.UnionPerBin(device.Select(d => (d.Start, d.End)), start, binTicks, bins);
            for (int b = 0; b < bins; b++) worst[b] = Math.Max(worst[b], deviceBusy[b]);
        }
        return worst;
    }

    private void ComputeDisk()
    {
        _diskBusy = WorstDeviceBusy(_t.Disk.Select(d => (d.Disk, d.Start, d.End)), _m.Start, _m.BinTicks, _m.Bins);
        double[] sum = new double[_m.Bins], count = new double[_m.Bins];
        foreach (DiskRec d in _t.Disk)
        {
            int b = _m.Bin(d.End);
            sum[b] += Stats.TicksToMs(d.End - d.Start);
            count[b]++;
            uint pid = d.IssuingTid == 0 ? uint.MaxValue : _id.Pid(d.IssuingTid, d.Start);
            _diskBytesByPid[pid] = _diskBytesByPid.GetValueOrDefault(pid) + d.Size;
            _diskCountByPid[pid] = _diskCountByPid.GetValueOrDefault(pid) + 1;
        }
        _diskLatency = [.. sum.Select((s, i) => count[i] == 0 ? 0 : s / count[i])];
        _diskLatSorted = Stats.Sorted(_t.Disk.Select(d => Stats.TicksToMs(d.End - d.Start)));
    }

    private void ComputeNetwork()
    {
        foreach (NetRec n in _t.Net) _netBytesByPid[n.Pid] = _netBytesByPid.GetValueOrDefault(n.Pid) + n.Size;
    }

    private void ComputeGpu()
    {
        _gpuBusy = new double[_m.Bins];
        if (_t.Gpu is not { } gpu || gpu.EngineExecutions.Count == 0) return;
        double best = -1;
        foreach (var node in gpu.EngineExecutions.GroupBy(e => (e.AdapterId, e.NodeOrdinal)))
        {
            var merged = SchedModel.MergeNested(node.Select(e => (e.SubmitTime.Ticks, (e.CompleteTime ?? new DateTime(_m.End)).Ticks)));
            double[] busy = new double[_m.Bins];
            long total = 0;
            foreach (var (s, e) in merged) { SchedModel.Distribute(busy, _m.Start, _m.BinTicks, s, e); total += Math.Min(e, _m.End) - Math.Max(s, _m.Start); }
            for (int i = 0; i < busy.Length; i++) _gpuBusy[i] = Math.Max(_gpuBusy[i], busy[i] / _m.BinTicks);
            double share = total / (double)(_m.End - _m.Start);
            if (share > best)
            {
                best = share;
                var meta = gpu.Nodes.FirstOrDefault(n => n.AdapterId == node.Key.AdapterId && n.NodeOrdinal == node.Key.NodeOrdinal);
                _gpuTopEngine = meta?.DisplayName is { Length: > 0 } dn ? dn : $"Node {node.Key.NodeOrdinal}";
            }
        }
        _gpuOverall = best;
        var queue = Stats.Sorted(gpu.DmaPackets.Select(p => (p.ExecutionStartTime - p.SoftwareSubmitTime).TotalMilliseconds));
        _gpuQueueP95Ms = Stats.Percentile(queue, 95);
        foreach (var p in gpu.DmaPackets) if (p.SubmittingProcessId is uint pid) _gpuPids.Add(pid);
    }

    private void ComputeFrequency()
    {
        if (_t.Frequency.Count == 0) return;
        double[] sum = new double[_m.Bins], n = new double[_m.Bins];
        foreach (FreqRec f in _t.Frequency)
        {
            int b = _m.Bin(f.Time);
            sum[b] += f.FreqPercent;
            n[b]++;
        }
        _freqBin = [.. sum.Select((s, i) => n[i] == 0 ? double.NaN : s / n[i])];
    }

    private void ComputePeriodic()
    {
        HashSet<uint> audioPids = [.. _t.Processes.Where(p => p.Name.Equals("audiodg.exe", StringComparison.OrdinalIgnoreCase)).Select(p => p.Pid)];
        Dictionary<ThreadIdentity, List<RunnableSpan>>? runnableByTid = null;
        foreach (ThreadStats st in _m.Threads.Values)
        {
            string? tname = _id.ThreadName(st.Tid);
            bool named = tname?.Contains("audio", StringComparison.OrdinalIgnoreCase) ?? false;
            bool media = named || (tname is { } n0 && (n0.Contains("mmcss", StringComparison.OrdinalIgnoreCase) || n0.Contains("media", StringComparison.OrdinalIgnoreCase)));
            bool audio = audioPids.Contains(st.Pid) || (named && st.MaxPriority >= 16);
            // 優先權 16-23 常見於一般程式的計時器/UI 執行緒,只有名稱表明是媒體工作或 ≥ 24(MMCSS Pro Audio 等)才視為即時工作。
            bool realtime = audio || (media && st.MaxPriority >= 16) || st.MaxPriority >= 24;
            if (st.Activations.Count < 50 || st.Pid is 0 or 4 || !realtime || IsSelf(st.Pid)) continue;
            int n = st.Activations.Count;
            double[] gaps = new double[n - 1];
            for (int i = 1; i < n; i++) gaps[i - 1] = Stats.TicksToMs(st.Activations[i] - st.Activations[i - 1]);
            double[] sorted = [.. gaps];
            Array.Sort(sorted);
            double median = Stats.Percentile(sorted, 50);
            if (median < 0.5 || median > 100) continue;
            double regular = gaps.Count(g => Math.Abs(g - median) <= median * 0.5) / (double)gaps.Length;
            if (regular < 0.6) continue;

            double[] lat = [.. st.ActivationLatency.Where(l => l >= 0).Select(l => Stats.TicksToMs(l))];
            Array.Sort(lat);
            PeriodicThread pt = new()
            {
                Tid = st.Tid, Pid = st.Pid, PeriodMs = median, Activations = n, Priority = st.MaxPriority, AudioLike = audio,
                Label = $"{_id.ProcessName(st.Pid, _m.End)} ({st.Pid}) / TID {st.Tid}" + (_id.ThreadName(st.Tid) is { Length: > 0 } tn ? $" \"{tn}\"" : ""),
                LatencyP99Ms = lat.Length > 0 ? Stats.Percentile(lat, 99) : double.NaN,
            };
            pt.ActivationTimes.AddRange(st.Activations);
            double missGap = Math.Max(median * 1.8, median + 3);
            for (int i = 1; i < n; i++)
            {
                double gap = gaps[i - 1];
                long prev = st.Activations[i - 1], cur = st.Activations[i];
                long latency = st.ActivationLatency[i];
                double latMs = latency >= 0 ? Stats.TicksToMs(latency) : double.NaN;
                // 間隔法只適用於嚴格週期的音訊執行緒;其他執行緒(如 dwm)閒置時節奏本來就會變慢,只用喚醒延遲判斷。
                bool gapMiss = audio && gap > missGap && gap < 1000;
                bool latMiss = !double.IsNaN(latMs) && latMs > Math.Max(median * 0.5, 2);
                if (!gapMiss && !latMiss) continue;
                runnableByTid ??= _m.Runnable.GroupBy(r => r.Identity).ToDictionary(g => g.Key, g => g.ToList());
                long w0 = gapMiss ? prev + (long)(median * TimeSpan.TicksPerMillisecond) : cur;
                long w1 = gapMiss ? cur : cur + Math.Max(0, latency);
                DeadlineMiss miss = Diagnose(st, w0, w1, gapMiss ? gap : median, latMs, runnableByTid);
                // 間隔逾時若找不到直接原因,多半是串流暫停/停止,不算逾時。
                if (!latMiss && !miss.Direct) continue;
                pt.Misses.Add(miss);
            }
            _periodic.Add(pt);
        }
        _periodic.Sort((a, b) => b.Misses.Count.CompareTo(a.Misses.Count));
    }

    /// <summary>單次逾時的因果拆解(TSA + 同時段 DPC/ISR + 系統壓力 + 程式啟動)。</summary>
    private DeadlineMiss Diagnose(ThreadStats st, long w0, long w1, double gapMs, double latMs,
        Dictionary<ThreadIdentity, List<RunnableSpan>> runnableByTid)
    {
        List<string> notes = [];
        // 1) 同時段最長的 DPC/ISR(音訊週期通常由驅動程式 DPC 觸發,長 DPC 會延後它)
        InterruptRec? longest = null;
        int lo = LowerBound(_t.Interrupts, w0 - TimeSpan.TicksPerMillisecond * 50);
        for (int i = lo; i < _t.Interrupts.Count && _t.Interrupts[i].Start < w1; i++)
        {
            InterruptRec r = _t.Interrupts[i];
            if (r.End <= w0) continue;
            if (longest is null || r.End - r.Start > longest.Value.End - longest.Value.Start) longest = r;
        }
        double longestMs = longest is { } li ? Stats.TicksToMs(li.End - li.Start) : 0;

        // 2) 執行緒在窗內的 TSA 狀態
        long runnableTicks = 0;
        uint occupant = uint.MaxValue;
        long occupantTicks = 0;
        byte? runnableCore = null;
        if (runnableByTid.TryGetValue(st.Identity, out var spans))
            foreach (RunnableSpan r in spans)
            {
                if (r.End <= w0 || r.Start >= w1) continue;
                long o = Math.Min(r.End, w1) - Math.Max(r.Start, w0);
                runnableTicks += o;
                if (o > occupantTicks) { occupantTicks = o; occupant = r.OccupantTid; }
                if (o > 0) runnableCore = r.Core;
            }
        if (runnableCore is { } core && longest is { } dpc && dpc.Core != core)
            longest = null;
        long paging = 0;
        _pagingByTid ??= _m.ResourceWaits.Where(w => w.State == TState.Paging).GroupBy(w => w.Identity).ToDictionary(g => g.Key, g => g.ToList());
        if (_pagingByTid.TryGetValue(st.Identity, out var pws))
            foreach (WaitSpan w in pws)
                if (w.End > w0 && w.Start < w1) paging += Math.Min(w.End, w1) - Math.Max(w.Start, w0);
        long window = Math.Max(1, w1 - w0);
        int b0 = _m.Bin(w0), b1 = _m.Bin(w1);
        double cpuSome = 0;
        for (int b = b0; b <= b1; b++) cpuSome = Math.Max(cpuSome, _m.CpuSome[b]);
        _starts ??= [.. _t.Processes.Where(p => p.Start && !p.Rundown).OrderBy(p => p.Time)];
        List<string> starts = [];
        for (int i = LowerBound(_starts, w0 - TimeSpan.TicksPerSecond * 3); i < _starts.Count && _starts[i].Time <= w1; i++)
            if (!starts.Contains(_starts[i].Name)) starts.Add(_starts[i].Name);
        if (starts.Count > 0) notes.Add("前 3 秒內啟動:" + string.Join("、", starts.Take(4)));
        if (longest is { } l) notes.Add($"同時段最長 {(l.IsDpc ? "DPC" : "ISR")} {Stats.Ms(longestMs)}({Routine(l.Routine)},CPU {l.Core})");
        if (runnableTicks > 0) notes.Add($"可執行但等 CPU {Stats.Ms(Stats.TicksToMs(runnableTicks))}");
        if (cpuSome > 0) notes.Add($"CPU 壓力 {Stats.Pct(cpuSome)}");

        bool direct = true;
        string cause, culprit, kind;
        if (longest is { } lr && longestMs >= Math.Min(1, gapMs * 0.25))
        { cause = "DPC/ISR 過長"; culprit = Routine(lr.Routine); kind = "驅動程式"; }
        else if (runnableTicks > window * 0.3)
        {
            cause = "CPU 競爭(排程延遲)";
            culprit = occupant == 0 ? "(核心閒置:C-state/核心停駐)" : occupant == uint.MaxValue ? "(未知)" : _id.Label(_id.Pid(occupant, w0), w0);
            kind = occupant == 0 ? "電源管理" : "行程";
        }
        else if (paging > window * 0.3) { cause = "分頁(記憶體)"; culprit = _id.ProcessName(st.Pid, w0); kind = "記憶體"; }
        else if (cpuSome >= 0.5) { cause = "CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)"; culprit = TopCpu(b0, b1); kind = "行程"; direct = !double.IsNaN(latMs); }
        else if (starts.Count > 0) { cause = "程式啟動期間(間接)"; culprit = starts[0]; kind = "行程"; direct = false; }
        else { cause = "未觸發(上游未送資料或計時器延遲)"; culprit = "(未知)"; kind = "未知"; direct = false; }
        return new DeadlineMiss(w0, w1, gapMs, latMs, cause, culprit, kind, string.Join(";", notes)) { Direct = direct };
    }

    private string TopCpu(int b0, int b1)
    {
        uint best = uint.MaxValue;
        double max = 0;
        foreach (var (pid, arr) in _m.ProcessCpuPerBin)
        {
            double s = 0;
            for (int b = b0; b <= b1; b++) s += arr[b];
            if (s > max) { max = s; best = pid; }
        }
        return best == uint.MaxValue ? "(未知)" : _id.Label(best, _m.BinStart(b0));
    }

    private static int LowerBound(List<InterruptRec> list, long time)
    {
        int lo = 0, hi = list.Count;
        while (lo < hi) { int mid = (lo + hi) >>> 1; if (list[mid].Start < time) lo = mid + 1; else hi = mid; }
        return lo;
    }

    private static int LowerBound(List<ProcRec> list, long time)
    {
        int lo = 0, hi = list.Count;
        while (lo < hi) { int mid = (lo + hi) >>> 1; if (list[mid].Time < time) lo = mid + 1; else hi = mid; }
        return lo;
    }

    private void ComputeFrames()
    {
        if (_t.Gpu is not { } gpu) return;
        foreach (var g in gpu.DmaPackets.Where(p => p.IsPresent && p.SubmittingProcessId is not null).GroupBy(p => p.SubmittingProcessId!.Value))
        {
            long[] times = [.. g.Select(p => p.SoftwareSubmitTime.Ticks).Distinct().Order()];
            if (times.Length < 60) continue;
            double[] gaps = new double[times.Length - 1];
            for (int i = 1; i < times.Length; i++) gaps[i - 1] = Stats.TicksToMs(times[i] - times[i - 1]);
            double[] sorted = [.. gaps];
            Array.Sort(sorted);
            double median = Stats.Percentile(sorted, 50);
            if (median > 50) continue; // < 20 fps 的串流不視為連續動畫
            FrameStream fs = new()
            {
                Pid = g.Key, Label = _id.Label(g.Key, times[0]), MedianMs = median, P99Ms = Stats.Percentile(sorted, 99), Frames = times.Length,
                FirstFrameTicks = times[0], LastFrameTicks = times[^1],
            };
            double limit = Math.Max(median * 2, median + 8);
            for (int i = 0; i < gaps.Length; i++)
                if (gaps[i] > limit && gaps[i] < 1000) fs.Hitches.Add((times[i], times[i + 1], gaps[i]));
            _frames.Add(fs);
        }
        _frames.Sort((a, b) => b.Hitches.Count.CompareTo(a.Hitches.Count));
    }

    // ───────────────────────────── 報表表格 ─────────────────────────────

    private List<UseRow> BuildUse()
    {
        List<UseRow> rows = [];
        double util = _cpuUtil.Average(), some = _m.CpuSome.Average(), someP95 = Stats.Percentile(Stats.Sorted(_m.CpuSome), 95);
        rows.Add(new("CPU", $"{Stats.Pct(util)}(峰值 {Stats.Pct(_cpuUtil.Max())})",
            _m.HasReady ? $"some {Stats.Pct(some)},P95 {Stats.Pct(someP95)};喚醒延遲 P99 {Stats.Ms(Stats.Percentile(_wakeLatSorted, 99))}"
                        : $"some {Stats.Pct(some)}(僅搶佔,未開 DISPATCHER)",
            "?(WHEA 未收集)", Grade(someP95, 0.3, 0.6), "some = 至少一個執行緒可執行卻等不到 CPU 的時間比例(類 PSI)"));
        long span = _m.End - _m.Start;
        double intr = _m.CoreInterruptTicks.Sum() / (double)span / _m.Cores;
        double maxCore = _m.CoreInterruptTicks.Max() / (double)span;
        double peakCore = _m.InterruptMaxCore.Max();
        rows.Add(new("DPC/ISR", $"{Stats.Pct(intr)}(單核最高 {Stats.Pct(maxCore)})",
            $"單核 bin 峰值 {Stats.Pct(peakCore)};≥1 ms 的 DPC/ISR {_drivers.Sum(d => d.Over1ms)} 次",
            "—", _t.Interrupts.Count == 0 ? Status.Unknown : Grade(peakCore, 0.1, 0.25),
            _t.Interrupts.Count == 0 ? "需 DPC + INTERRUPT 旗標" : $"最長單次 {Stats.Ms(_drivers.Select(d => d.MaxUs).DefaultIfEmpty(0).Max() / 1000)}"));
        string memUtil = "?";
        if (_t.Memory.Count > 0 && _t.Metadata.UsableMemorySizeBytes > 0)
        {
            double totalPages = _t.Metadata.UsableMemorySizeBytes / 4096.0;
            memUtil = $"可用最低 {Stats.Pct(_t.Memory.Min(m => m.AvailablePages) / totalPages)}";
        }
        double pagingSome = _m.PagingSome.Average();
        rows.Add(new("記憶體", memUtil,
            $"分頁停頓 some {Stats.Pct(pagingSome)};hard fault {_t.HardFaults.Count / _dur:F1}/s",
            "?(commit 失敗未收集)", _t.HardFaults.Count == 0 && _t.Memory.Count == 0 ? Status.Unknown : Grade(Stats.Percentile(Stats.Sorted(_m.PagingSome), 95), 0.05, 0.2),
            _t.HardFaults.Count == 0 ? "需 MEMORY_HARD_FAULTS 旗標" : ""));
        if (_t.Disk.Count > 0)
            rows.Add(new("磁碟", $"忙碌 {Stats.Pct(_diskBusy.Average())}(峰值 {Stats.Pct(_diskBusy.Max())})",
                    $"Disk IO some {Stats.Pct(_m.DiskSome.Average())};平均並行度 {_t.Disk.Sum(d => (double)(d.End - d.Start)) / (_m.End - _m.Start):F2};延遲 P95 {Stats.Ms(Stats.Percentile(_diskLatSorted, 95))}",
                "?(I/O 錯誤未收集)", Grade(Stats.Percentile(_diskLatSorted, 95), 50, 200), $"{_t.Disk.Count / _dur:F1} IOPS"));
        else rows.Add(new("磁碟", "?", "?", "?", Status.Unknown, "需 DISK_IO 旗標"));
        rows.Add(_t.Net.Count > 0
            ? new("網路", $"{_t.Net.Sum(n => (double)n.Size) / _dur / 1024 / 1024 * 8:F2} Mbps", NetSaturation(), NetErrors(), NetStatus(), "TCP/UDP 傳輸量;重傳代理比率 ÷ 送出事件")
            : new("網路", "?", "?", "?", Status.Unknown, "需 NETWORK_TCPIP 旗標"));
        rows.Add(_t.Gpu is { EngineExecutions.Count: > 0 }
            ? new("GPU", $"{_gpuTopEngine} {Stats.Pct(_gpuOverall)}(峰值 {Stats.Pct(_gpuBusy.Max())})", $"排隊 P95 {Stats.Ms(_gpuQueueP95Ms)}",
                TdrErrors(), Dev(DeviceSource.Gpu).Any() ? Status.Bad : Grade(_gpuBusy.Max(), 0.9, 0.98), "")
            : new("GPU", "?", "?", "?", Status.Unknown, "需 WithGpuMonitoring()"));
        AddDeviceUse(rows);
        double lockMs = _m.Threads.Values.Sum(s => Stats.TicksToMs(s.Time[(int)TState.Lock]));
        rows.Add(new("鎖(軟體資源)", "—", $"鎖等待 {lockMs / _dur:F0} ms/s;some {Stats.Pct(_m.LockSome.Average())}", "—",
            _t.Switches.Count == 0 ? Status.Unknown : Grade(lockMs / _dur, 200, 1000), "核心鎖:KeyedEvent/Resource/PushLock/Mutex"));
        double throttled = _m.Threads.Values.Sum(s => Stats.TicksToMs(s.Time[(int)TState.Throttled]));
        rows.Add(new("CPU 配額", "—", $"WrCpuRateControl {Stats.Ms(throttled)}", "—", throttled > 200 ? Status.Warn : Status.Ok, "Job 物件 CPU 速率限制"));
        if (_t.Frequency.Count > 0)
        {
            var valid = _freqBin.Where(f => !double.IsNaN(f)).ToArray();
            rows.Add(new("CPU 頻率", $"平均 {valid.Average():F0}% 基頻", $"忙碌時 < 60% 的 bin:{LowFreqBusyBins()} 個",
                $"散熱事件 {ThermalEvents().Count} 筆", ThermalEvents().Count > 0 ? Status.Warn : Status.Ok, ""));
        }
        return rows;
    }

    private int LowFreqBusyBins()
    {
        int n = 0;
        for (int b = 0; b < _freqBin.Length; b++)
            if (!double.IsNaN(_freqBin[b]) && _freqBin[b] < 60 && _cpuUtil[b] >= 0.5) n++;
        return n;
    }

    private List<PowerRec> ThermalEvents() => [.. _t.Power.Where(p => p.Kind is SystemPowerEventKind.ThermalPassiveCooling
        or SystemPowerEventKind.ExternalProcessorThrottle or SystemPowerEventKind.FirmwareFrequencyCap
        or SystemPowerEventKind.AcpiDevicePassiveCooling or SystemPowerEventKind.ProcessorPerfStatesDegraded)];

    private static Status Grade(double v, double warn, double bad) =>
        double.IsNaN(v) ? Status.Unknown : v >= bad ? Status.Bad : v >= warn ? Status.Warn : Status.Ok;

    private List<RedRow> BuildRed()
    {
        List<RedRow> rows = [];
        foreach (PeriodicThread p in _periodic.Take(8))
        {
            double rate = p.Activations / _dur;
            bool measurable = p.AudioLike || _m.HasReady;
            rows.Add(new($"即時週期:{p.Label}", $"{rate:F0}/s(週期 {p.PeriodMs:F1} ms,優先權 {p.Priority})",
                measurable ? $"{p.Misses.Count} 次逾時({p.Misses.Count / (_dur / 60):F1}/分)" : "?(需 DISPATCHER)",
                double.IsNaN(p.LatencyP99Ms) ? "喚醒延遲 ?(需 DISPATCHER)" : $"喚醒延遲 P99 {Stats.Ms(p.LatencyP99Ms)}",
                !measurable ? Status.Unknown : p.Misses.Count == 0 ? Status.Ok : p.Misses.Count >= 5 ? Status.Bad : Status.Warn,
                p.AudioLike ? "音訊引擎/音訊執行緒" : "MMCSS/即時優先權"));
        }
        foreach (FrameStream f in _frames.Take(5))
            rows.Add(new($"畫面 Present:{f.Label}", $"{1000 / f.MedianMs:F0} fps({f.Frames} 張)",
                $"{f.Hitches.Count} 次卡頓(>{Math.Max(f.MedianMs * 2, f.MedianMs + 8):F0} ms)",
                $"P50 {Stats.Ms(f.MedianMs)} / P99 {Stats.Ms(f.P99Ms)}", f.Hitches.Count == 0 ? Status.Ok : f.Hitches.Count >= 10 ? Status.Bad : Status.Warn, ""));
        if (_m.HasReady && _wakeLatSorted.Length > 0)
        {
            int slow = _hiPriWakeLatSorted.Count(l => l > 10);
            rows.Add(new("執行緒喚醒(優先權 ≥ 13)", $"{_hiPriWakeLatSorted.Length / _dur:F0}/s", $"{slow} 次 > 10 ms",
                $"P50 {Stats.Ms(Stats.Percentile(_hiPriWakeLatSorted, 50))} / P99 {Stats.Ms(Stats.Percentile(_hiPriWakeLatSorted, 99))}",
                Grade(Stats.Percentile(_hiPriWakeLatSorted, 99), 5, 20), "Ready → Running"));
        }
        if (_t.Disk.Count > 0)
            rows.Add(new("磁碟 I/O", $"{_t.Disk.Count / _dur:F1} IOPS", "?",
                $"P50 {Stats.Ms(Stats.Percentile(_diskLatSorted, 50))} / P95 {Stats.Ms(Stats.Percentile(_diskLatSorted, 95))} / P99 {Stats.Ms(Stats.Percentile(_diskLatSorted, 99))}",
                Grade(Stats.Percentile(_diskLatSorted, 95), 50, 200), ""));
        if (_t.Wmi.Count > 0)
            rows.Add(new("WMI 查詢", $"{_t.Wmi.Count / _dur:F1}/s", "?", "?", _t.Wmi.Count / _dur > 20 ? Status.Warn : Status.Ok, "WMI-Activity 11(只有起點)"));
        AddDeviceRed(rows);
        return rows;
    }

    private List<ProcessRow> BuildProcesses()
    {
        Dictionary<uint, double> imposed = [];
        foreach (var ((victim, culprit), ticks) in _m.OccupantBlame.Concat(_m.LockBlame))
            if (culprit != 0 && culprit != victim) imposed[culprit] = imposed.GetValueOrDefault(culprit) + Stats.TicksToMs(ticks);
        long span = _m.End - _m.Start;
        List<ProcessRow> rows = [];
        foreach (var g in _m.Threads.Values.Where(t => t.Pid != 0 && t.Pid != uint.MaxValue).GroupBy(t => t.Pid))
        {
            double Sum(TState s) => g.Sum(t => Stats.TicksToMs(t.Time[(int)s]));
            double cpu = g.Sum(t => (double)t.OnCpu) / span / _m.Cores;
            double runnable = Sum(TState.Runnable) + Sum(TState.Preempted), paging = Sum(TState.Paging), disk = Sum(TState.DiskIO),
                lck = Sum(TState.Lock), intr = Sum(TState.Interrupted), thr = Sum(TState.Throttled);
            double suffered = runnable + paging + disk + lck + intr + thr;
            double imp = imposed.GetValueOrDefault(g.Key);
            string role = imp > suffered * 1.5 && imp > 100 ? "加害者" : suffered > imp * 1.5 && suffered > 100 ? "受害者" : imp + suffered > 100 ? "兩者" : "";
            rows.Add(new(_id.ProcessName(g.Key, _m.End), g.Key, cpu * 100, imp, suffered, runnable, paging, disk, lck, intr, thr, role));
        }
        return [.. rows.OrderByDescending(r => Math.Max(r.ImposedMs, r.SufferedMs) + r.CpuPercent * _dur * 10).Take(30)];
    }

    private List<HeatRow> BuildHeat()
    {
        List<HeatRow> rows =
        [
            new("CPU 使用率", "%", _cpuUtil, 0.8, 0.95),
            new("CPU 壓力 (some)", "%", _m.CpuSome, 0.3, 0.6),
        ];
        if (_t.Interrupts.Count > 0) rows.Add(new("DPC/ISR 單核最高", "%", _m.InterruptMaxCore, 0.1, 0.25));
        if (_t.HardFaults.Count > 0 || _m.PagingSome.Any(v => v > 0)) rows.Add(new("記憶體分頁停頓", "%", _m.PagingSome, 0.05, 0.2));
        if (_t.Disk.Count > 0) rows.Add(new("磁碟忙碌", "%", _diskBusy, 0.7, 0.95));
        if (_t.Gpu is { EngineExecutions.Count: > 0 }) rows.Add(new("GPU 最忙引擎", "%", _gpuBusy, 0.85, 0.97));
        rows.Add(new("鎖等待 (some)", "%", _m.LockSome, 0.5, 0.9));
        return rows;
    }

    private List<Marker> BuildMarkers(List<Finding> findings)
    {
        List<Marker> markers = [];
        double Sec(long t) => (t - _m.Start) / (double)TimeSpan.TicksPerSecond;
        foreach (PeriodicThread p in _periodic)
            foreach (DeadlineMiss miss in p.Misses)
                markers.Add(new(Sec(miss.Start), "即時逾時", $"{p.Label}:{miss.Cause}"));
        foreach (FrameStream f in _frames)
            foreach (var h in f.Hitches)
                markers.Add(new(Sec(h.Start), "畫面卡頓", $"{f.Label}:{h.Ms:F0} ms"));
        foreach (ProcRec p in _t.Processes.Where(p => p.Start && !p.Rundown && p.Time >= _m.Start && p.Time <= _m.End))
            markers.Add(new(Sec(p.Time), "程式啟動", p.Name));
        foreach (PowerRec p in ThermalEvents()) markers.Add(new(Sec(p.Time), "散熱/降頻", p.Text));
        foreach (AudioPump p in Pumps())
            foreach (long t in p.LateTimes) markers.Add(new(Sec(t), "音訊 Pump 逾時", $"Pump {p.Instance}"));
        foreach (DeviceEventRec e in Dev(DeviceSource.Win32k))
            markers.Add(new(Sec(e.Time), "UI 延遲", $"{UiTarget(e)} {e.GetLong("DelayTimeMs")} ms ({e.Task})"));
        foreach (DeviceEventRec e in _t.DeviceEvents.Where(e => e.Source != DeviceSource.Audio && (e.Source != DeviceSource.PnP
                     || PnPFailureIds.Contains(e.EventId) || PnPSurpriseRemovalIds.Contains(e.EventId) || PnPWatchdogIds.Contains(e.EventId))))
            markers.Add(new(Sec(e.Time), e.Source switch { DeviceSource.Gpu => "GPU TDR", DeviceSource.Wlan => "Wi-Fi", _ => "PnP" }, $"{e.EventId} {e.Task}"));
        foreach (NetCtlRec r in _t.NetControl.Where(r => r.Kind == TcpIpControlKind.Retransmit).Take(300))
            markers.Add(new(Sec(r.Time), "TCP 重傳", $"{P(r.Pid)} → {r.RemotePort}"));
        return markers;
    }

    private List<Gap> BuildGaps()
    {
        List<Gap> gaps = [];
        if (_t.Switches.Count == 0) gaps.Add(new("CPU/TSA", "CSwitch", "EVENT_TRACE_FLAG_CSWITCH"));
        if (_t.Readies.Count == 0) gaps.Add(new("喚醒延遲、喚醒鏈、鎖持有者回推", "ReadyThread", "EVENT_TRACE_FLAG_DISPATCHER"));
        if (_t.Interrupts.Count == 0) gaps.Add(new("DPC/ISR", "DPC/ISR 事件", "EVENT_TRACE_FLAG_DPC + EVENT_TRACE_FLAG_INTERRUPT"));
        else if (!_mods.HasKernelImages) gaps.Add(new("DPC/ISR 驅動程式名稱", "核心映像載入/rundown", "EVENT_TRACE_FLAG_IMAGE_LOAD"));
        if (!_t.MemoryMonitoringEnabled && _t.HardFaults.Count == 0) gaps.Add(new("記憶體飽和(hard fault)", "PageFault HardFault", "EVENT_TRACE_FLAG_MEMORY_HARD_FAULTS"));
        if (!_t.MemoryMonitoringEnabled && _t.Memory.Count == 0) gaps.Add(new("記憶體使用率", "Kernel-Memory MemInfo", "WithProvider(KernelMemoryProviderGuid, KernelMemoryMemInfoKeyword)"));
        if (_t.Disk.Count == 0) gaps.Add(new("磁碟 USE/RED", "DiskIo", "EVENT_TRACE_FLAG_DISK_IO"));
        if (_t.Net.Count == 0) gaps.Add(new("網路", "TcpIp/UdpIp", "EVENT_TRACE_FLAG_NETWORK_TCPIP"));
        if (_t.Gpu is not { EngineExecutions.Count: > 0 }) gaps.Add(new("GPU 與畫面 Present", "DxgKrnl", "WithGpuMonitoring()"));
        if (_t.Frequency.Count == 0) gaps.Add(new("CPU 實際頻率", "Processor-Power 111", "WithSystemPowerMonitoring(includeProcessorDeliveredFrequency: true)"));
        if (_t.Stacks.Count == 0) gaps.Add(new("呼叫堆疊(鎖/喚醒位置)", "StackWalk", "WithKernelStackTracing(ContextSwitch/ReadyThread),--stacks"));
        if (!_t.Win32kMonitoringEnabled && !Dev(DeviceSource.Win32k).Any())
            gaps.Add(new("UI 延遲", "Win32k UIUnresponsiveness 事件", "WithWin32kUiMonitoring()"));
        if (_t.Usb is not { Transfers.Count: > 0 }) gaps.Add(new("USB", "UCX/USBHUB3", "WithUsbMonitoring()"));
        if (_t.NetControl.Count == 0) gaps.Add(new("網路重傳/連線失敗", "TcpIp 控制事件", "EVENT_TRACE_FLAG_NETWORK_TCPIP"));
        if (!_t.PnPMonitoringEnabled && !Dev(DeviceSource.PnP).Any()) gaps.Add(new("PnP 裝置事件", "Kernel-PnP", "WithPnPMonitoring()"));
        if (!_t.WlanMonitoringEnabled && !Dev(DeviceSource.Wlan).Any()) gaps.Add(new("Wi-Fi 連線事件", "WLAN-AutoConfig", "WithWlanMonitoring()"));
        if (!_t.AudioMonitoringEnabled && !Dev(DeviceSource.Audio).Any()) gaps.Add(new("音訊引擎 Pump/glitch", "Microsoft-Windows-Audio", "WithAudioGlitchMonitoring()(需有播放音訊)"));
        gaps.Add(new("Memory/Disk full PSI", "全執行緒同時停頓定義", "尚未實作;目前只提供 some 與 stall 總秒數"));
        gaps.Add(new("網路 loopback 分離", "TcpIp 位址資訊", "尚未實作位址分層,loopback 不應納入對外 Mbps"));
        gaps.Add(new("Off-CPU Stack 分類", "CSwitch/ReadyThread StackWalk", "尚未建立 Waiting-Network/GPU/Input/File 分類表"));
        gaps.Add(new("IOCP/ALPC/FileIO 深度事件", "IOQueue/ALPC/FileIO", "尚未支援專屬配對與佇列等待"));
        gaps.Add(new("Baseline diff", "兩份 report.json", "尚未支援 --baseline"));
        gaps.Add(new("門檻校準場景", "已知負載 ETL", "尚未完成實機校準場景"));
        gaps.Add(new("面向子分數", "畫面/記憶體/處理器公式", "尚未定案,目前只顯示整體分數"));
        gaps.Add(new("儲存/網卡硬體錯誤", "WHEA、Storport 重設、NDIS", "尚未支援"));
        return gaps;
    }
}
