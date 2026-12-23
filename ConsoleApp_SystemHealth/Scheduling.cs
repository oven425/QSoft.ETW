using QSoft.ETW;

namespace ConsoleApp_SystemHealth;

/// <summary>Brendan Gregg TSA(Thread State Analysis)狀態;前兩項為 On-CPU,其餘為 Off-CPU。</summary>
internal enum TState
{
    Running, Interrupted, Runnable, Preempted, Paging, DiskIO, Lock, Ipc, Sleep, Throttled, Suspended, Waiting, QueueWait,
}

internal readonly record struct ProcessIdentity(uint Pid, long StartTicks);
internal readonly record struct ThreadIdentity(uint Pid, uint Tid, long StartTicks, long ProcessStartTicks);
internal readonly record struct RunSlice(long Start, long End, byte Core, uint Tid, ThreadIdentity Identity);
/// <summary>可執行但未取得 CPU 的區間(排程延遲)。Occupant 為取得 CPU 前最後讓出核心的執行緒;Truncated 表示 trace 結束時仍在等 CPU,長度只是下限。</summary>
internal readonly record struct RunnableSpan(long Start, long End, uint Tid, byte Core, uint OccupantTid, bool AfterWake,
    ThreadIdentity Identity, byte? PreviousCState = null, bool Truncated = false);
internal readonly record struct WaitSpan(long Start, long End, uint Tid, TState State, uint WakerTid, bool FromDpc, ThreadIdentity Identity);
internal readonly record struct OffCpuWaitSpan(long Start, long End, long WaitingTicks, uint Tid, ThreadIdentity Identity);
internal readonly record struct KernelQueueWaitSpan(long Start, long End, uint Tid, ThreadIdentity Identity);

internal sealed class ThreadStats
{
    public uint Tid;
    public uint Pid;
    public long StartTicks;
    public long EndTicks = long.MaxValue;
    public long ProcessStartTicks;
    public ProcessIdentity ProcessIdentity => new(Pid, ProcessStartTicks);
    public ThreadIdentity Identity => new(Pid, Tid, StartTicks, ProcessStartTicks);
    public readonly long[] Time = new long[Enum.GetValues<TState>().Length];
    public int MaxPriority = int.MinValue;
    public int SwitchIns;
    /// <summary>從等待被喚醒的時間點(有 ReadyThread 時為 Ready 時間,否則為 switch-in)。</summary>
    public readonly List<long> Activations = [];
    /// <summary>對應 <see cref="Activations"/> 的喚醒→執行延遲(ticks);-1 表示無 ReadyThread 資料。</summary>
    public readonly List<long> ActivationLatency = [];
    public readonly List<int> ActivationPriority = [];
    public long OnCpu => Time[(int)TState.Running] + Time[(int)TState.Interrupted];

    public int PriorityForActivation(long time)
    {
        int index = Activations.BinarySearch(time);
        return index >= 0 && index < ActivationPriority.Count ? ActivationPriority[index] : -1;
    }
}

internal sealed class SchedModel
{
    public required long Start { get; init; }
    public required long End { get; init; }
    public required long BinTicks { get; init; }
    public required int Bins { get; init; }
    public required int Cores { get; init; }
    public required bool HasReady { get; init; }
    /// <summary>CSwitch OldTid 與該核心上一筆 NewTid 不一致的次數(事件遺失或亂序);斷點前後的執行時間不歸給任何執行緒。</summary>
    public int SwitchResyncs { get; init; }
    /// <summary>各核心首個 CSwitch 前的時間總和;無法得知誰在執行,不計入執行緒或 CPU busy。</summary>
    public long UnobservedLeadInTicks { get; init; }
    public required Dictionary<uint, ThreadStats> Threads { get; init; }
    public required Dictionary<uint, List<ThreadStats>> ThreadsByTid { get; init; }
    public required Dictionary<ThreadIdentity, ThreadStats> ThreadInstances { get; init; }
    public required List<RunSlice> Slices { get; init; }
    public required List<RunnableSpan> Runnable { get; init; }
    public required List<WaitSpan> ResourceWaits { get; init; }
    public required List<OffCpuWaitSpan> OffCpuWaits { get; init; }
    public required List<KernelQueueWaitSpan> KernelQueueWaits { get; init; }
    /// <summary>(受害行程, 佔用行程) → 排程延遲 ticks;佔用 PID=0 表示核心閒置仍延遲(C-state/parking/親和性)。</summary>
    public required Dictionary<(ProcessIdentity Victim, ProcessIdentity Culprit), long> OccupantBlame { get; init; }
    /// <summary>(受害行程, 喚醒者行程) → 鎖等待 ticks;喚醒者即釋放鎖者。</summary>
    public required Dictionary<(ProcessIdentity Victim, ProcessIdentity Culprit), long> LockBlame { get; init; }
    /// <summary>(等待者行程, 喚醒者行程) → 一般等待 ticks(依賴關係,非必然是問題)。</summary>
    public required Dictionary<(ProcessIdentity Victim, ProcessIdentity Culprit), long> WaitDependency { get; init; }
    public required double[] CpuBusy { get; init; }
    public required double[] CpuSome { get; init; }
    public required double[] PagingSome { get; init; }
    public required double[] DiskSome { get; init; }
    public required double[] LockSome { get; init; }
    public required double[] InterruptBusy { get; init; }
    public required double[] InterruptMaxCore { get; init; }
    public required Dictionary<ProcessIdentity, double[]> ProcessCpuPerBin { get; init; }
    public required long[] CoreInterruptTicks { get; init; }
    public required long[] CoreBusyTicks { get; init; }
    public required double[][] CoreBusyPerBin { get; init; }

    public int Bin(long t) => (int)Math.Clamp((t - Start) / BinTicks, 0, Bins - 1);
    public long BinStart(int bin) => Start + bin * BinTicks;
    public ThreadStats? ThreadAt(uint tid, long time)
    {
        if (!ThreadsByTid.TryGetValue(tid, out List<ThreadStats>? instances)) return null;
        ThreadStats? best = null;
        foreach (ThreadStats st in instances)
        {
            if (st.StartTicks > time || time >= st.EndTicks) continue;
            if (best is null || st.StartTicks > best.StartTicks) best = st;
        }
        return best;
    }

    private const int ModeUnknown = 0, ModeRunning = 1, ModeRunnable = 2, ModeWaiting = 3, ModeDead = 4;

    private sealed class Live
    {
        public required ThreadStats Stats;
        public int Mode;
        public long Since;
        public TState WaitState;
        public bool AfterWake;
        public long ReadyAt = -1;
    }

    // [分類] TSA-State / TSA-Blame | 資料: CSwitch、ReadyThread、同執行緒磁碟 I/O 與 hard-fault 區間 | 分母: 每個執行緒在 trace 內的時間 ticks | 判讀: ReadyThread 拆 Runnable,佔用者/喚醒者只提供時間窗歸因
    public static SchedModel Build(TraceData trace, Identity id)
    {
        long start = trace.Start, end = trace.End;
        long binTicks = Math.Max(TimeSpan.TicksPerMillisecond * 100, (end - start) / 6000);
        int bins = (int)Math.Max(1, (end - start + binTicks - 1) / binTicks);
        int cores = trace.Cores;
        Dictionary<ThreadIdentity, ThreadStats> stats = [];
        Dictionary<ThreadIdentity, Live> live = [];
        List<RunSlice> slices = new(trace.Switches.Count + cores);
        List<RunnableSpan> runnable = new(trace.Switches.Count);
        List<WaitSpan> waits = [];
        List<OffCpuWaitSpan> offCpuWaits = [];
        List<KernelQueueWaitSpan> kernelQueueWaits = [];
        Dictionary<(ProcessIdentity, ProcessIdentity), long> occupant = [], lockBlame = [], dependency = [];
        var diskByThread = IntervalsByThread(trace.Disk.Where(d => d.IssuingTid != 0).Select(d => (d.IssuingTid, d.Start, d.End)));
        var faultByThread = IntervalsByThread(trace.HardFaults.Select(f => (f.Tid, f.Start, f.End)));
        uint[] coreTid = new uint[cores];
        long[] coreSince = new long[cores];
        bool[] coreSeen = new bool[cores];
        Array.Fill(coreSince, start);
        int resyncs = 0;
        long leadIn = 0;

        int si = 0, ri = 0;
        var sw = trace.Switches;
        var rd = trace.Readies;
        while (si < sw.Count || ri < rd.Count)
        {
            // 同一時間先處理 Ready,再處理被它喚醒後的 CSwitch。
            if (ri < rd.Count && (si >= sw.Count || rd[ri].Time <= sw[si].Time))
            {
                ReadyRec r = rd[ri++];
                if (r.Time < start || r.Time > end || r.Tid == 0) continue;
                Live t = Get(r.Tid, r.Time);
                if (t.Mode == ModeWaiting)
                {
                    CloseWait(t, r.Time, r.WakerTid, r.FromDpc);
                    t.Stats.Activations.Add(r.Time);
                    t.Stats.ActivationLatency.Add(-2); // 於 switch-in 時填入實際延遲
                    t.Stats.ActivationPriority.Add(-1);
                    t.Mode = ModeRunnable; t.Since = r.Time; t.AfterWake = true; t.ReadyAt = r.Time;
                }
                else if (t.Mode == ModeUnknown)
                {
                    t.Mode = ModeRunnable; t.Since = r.Time; t.AfterWake = true; t.ReadyAt = r.Time;
                }
                continue;
            }

            SwitchRec s = sw[si++];
            if (s.Time < start || s.Time > end || s.Core >= cores) continue;
            byte core = s.Core;
            // 舊執行緒離開 CPU。首個 CSwitch 前無法得知它從何時開始執行,不假設自 trace 起點就在跑。
            if (!coreSeen[core])
            {
                coreSeen[core] = true; coreTid[core] = s.OldTid; coreSince[core] = s.Time;
                leadIn += s.Time - start;
            }
            else if (coreTid[core] != s.OldTid)
            {
                // 事件遺失:上一筆 NewTid 的離開點不明,放棄該段執行並讓它回到未知狀態,等下一筆事件重新同步。
                resyncs++;
                if (coreTid[core] != 0 && Get(coreTid[core], coreSince[core]) is { Mode: ModeRunning } lost) lost.Mode = ModeUnknown;
                coreSince[core] = s.Time;
            }
            uint oldTid = s.OldTid;
            long runStart = coreSince[core];
            if (s.Time > runStart)
            {
                ThreadIdentity oldIdentity = id.Thread(oldTid, runStart);
                slices.Add(new(runStart, s.Time, core, oldTid, oldIdentity));
            }
            if (oldTid != 0)
            {
                Live o = Get(oldTid, runStart);
                o.Stats.Time[(int)TState.Running] += s.Time - runStart;
                o.Stats.MaxPriority = Math.Max(o.Stats.MaxPriority, s.OldPriority);
                TState? next = Categorize(s.OldState, s.OldWaitReason);
                if (next is null) { o.Mode = ModeDead; }
                else if (next is TState.Preempted)
                {
                    o.Mode = ModeRunnable; o.Since = s.Time; o.AfterWake = false; o.ReadyAt = -1;
                }
                else { o.Mode = ModeWaiting; o.Since = s.Time; o.WaitState = next.Value; }
            }

            // 新執行緒取得 CPU
            uint newTid = s.NewTid;
            coreTid[core] = newTid; coreSince[core] = s.Time;
            if (newTid == 0) continue;
            Live n = Get(newTid, s.Time);
            n.Stats.SwitchIns++;
            n.Stats.MaxPriority = Math.Max(n.Stats.MaxPriority, s.NewPriority);
            if (n.Mode == ModeRunnable)
            {
                TState state = n.AfterWake ? TState.Runnable : TState.Preempted;
                n.Stats.Time[(int)state] += s.Time - n.Since;
                if (s.Time > n.Since)
                {
                    runnable.Add(new(n.Since, s.Time, newTid, core, oldTid, n.AfterWake, n.Stats.Identity,
                        oldTid == 0 ? s.PreviousCState : null));
                    ProcessIdentity victim = n.Stats.ProcessIdentity;
                    for (int i = slices.Count - 1; i >= 0; i--)
                    {
                        RunSlice occupied = slices[i];
                        if (occupied.End <= n.Since) break;
                        if (occupied.Core != core || occupied.Start >= s.Time) continue;
                        long overlap = Math.Min(occupied.End, s.Time) - Math.Max(occupied.Start, n.Since);
                        if (overlap <= 0) continue;
                        ProcessIdentity culprit = occupied.Tid == 0 ? new(0, 0) : stats[occupied.Identity].ProcessIdentity;
                        if (victim != culprit) Add(occupant, (victim, culprit), overlap);
                    }
                }
                if (n.AfterWake && n.Stats.ActivationLatency.Count > 0 && n.Stats.ActivationLatency[^1] == -2)
                {
                    n.Stats.ActivationLatency[^1] = s.Time - n.ReadyAt;
                    n.Stats.ActivationPriority[^1] = s.NewPriority;
                }
            }
            else if (n.Mode == ModeWaiting)
            {
                // 沒有 ReadyThread(未開 DISPATCHER):整段視為等待,無法拆出排程延遲。
                CloseWait(n, s.Time, uint.MaxValue, false);
                n.Stats.Activations.Add(s.Time);
                n.Stats.ActivationLatency.Add(-1);
                n.Stats.ActivationPriority.Add(s.NewPriority);
            }
            n.Mode = ModeRunning; n.Since = s.Time;
        }

        // 追蹤結束:關閉仍在執行/等待中的區間。
        for (int c = 0; c < cores; c++)
        {
            if (!coreSeen[c] || end <= coreSince[c]) continue;
            slices.Add(new(coreSince[c], end, (byte)c, coreTid[c], id.Thread(coreTid[c], coreSince[c])));
            if (coreTid[c] != 0) Get(coreTid[c], end).Stats.Time[(int)TState.Running] += end - coreSince[c];
        }
        foreach (Live t in live.Values)
        {
            if (t.Mode == ModeRunnable && end > t.Since)
            {
                t.Stats.Time[(int)(t.AfterWake ? TState.Runnable : TState.Preempted)] += end - t.Since;
                runnable.Add(new(t.Since, end, t.Stats.Tid, 0, uint.MaxValue, t.AfterWake, t.Stats.Identity, Truncated: true));
            }
            else if (t.Mode == ModeWaiting) CloseWait(t, end, uint.MaxValue, false);
            for (int i = 0; i < t.Stats.ActivationLatency.Count; i++)
                if (t.Stats.ActivationLatency[i] == -2) t.Stats.ActivationLatency[i] = -1;
        }

        // DPC/ISR:從執行中的執行緒扣除(Interrupted),並建立每核心/每 bin 的中斷負載。
        double[] interruptBusy = new double[bins];
        double[][] perCoreInterrupt = new double[cores][];
        long[] coreInterrupt = new long[cores];
        for (int c = 0; c < cores; c++) perCoreInterrupt[c] = new double[bins];
        var interruptsByCore = trace.Interrupts.Where(i => i.Core < cores && i.End > start && i.Start < end)
            .GroupBy(i => i.Core).ToDictionary(g => g.Key, g => MergeNested(g.Select(i => (Math.Max(i.Start, start), Math.Min(i.End, end)))));
        foreach (var (core, list) in interruptsByCore)
            foreach (var (a, b) in list)
            {
                coreInterrupt[core] += b - a;
                Distribute(interruptBusy, start, binTicks, a, b);
                Distribute(perCoreInterrupt[core], start, binTicks, a, b);
            }
        foreach (var group in slices.Where(s => s.Tid != 0).GroupBy(s => s.Core))
        {
            if (!interruptsByCore.TryGetValue(group.Key, out var ints)) continue;
            int j = 0;
            foreach (RunSlice slice in group.OrderBy(s => s.Start))
            {
                while (j < ints.Count && ints[j].End <= slice.Start) j++;
                long stolen = 0;
                for (int k = j; k < ints.Count && ints[k].Start < slice.End; k++)
                    stolen += Math.Min(ints[k].End, slice.End) - Math.Max(ints[k].Start, slice.Start);
                if (stolen <= 0) continue;
                ThreadStats st = stats[slice.Identity];
                st.Time[(int)TState.Running] -= stolen;
                st.Time[(int)TState.Interrupted] += stolen;
            }
        }
        double[] interruptMaxCore = new double[bins];
        for (int b = 0; b < bins; b++)
            for (int c = 0; c < cores; c++)
                interruptMaxCore[b] = Math.Max(interruptMaxCore[b], perCoreInterrupt[c][b] / binTicks);

        double[] cpuBusy = new double[bins];
        long[] coreBusy = new long[cores];
        double[][] coreBusyPerBin = new double[cores][];
        for (int c = 0; c < cores; c++) coreBusyPerBin[c] = new double[bins];
        Dictionary<ProcessIdentity, double[]> procCpu = [];
        foreach (RunSlice s in slices)
        {
            if (s.Tid == 0) continue;
            coreBusy[s.Core] += s.End - s.Start;
            Distribute(cpuBusy, start, binTicks, s.Start, s.End);
            Distribute(coreBusyPerBin[s.Core], start, binTicks, s.Start, s.End);
            ProcessIdentity process = stats[s.Identity].ProcessIdentity;
            if (!procCpu.TryGetValue(process, out var arr)) procCpu[process] = arr = new double[bins];
            Distribute(arr, start, binTicks, s.Start, s.End);
        }
        for (int c = 0; c < cores; c++)
            for (int b = 0; b < bins; b++)
                coreBusyPerBin[c][b] /= binTicks;

        Dictionary<uint, ThreadStats> threadsByKey = [];
        foreach (ThreadStats st in stats.Values.OrderBy(s => s.StartTicks))
        {
            if (!threadsByKey.ContainsKey(st.Tid)) threadsByKey[st.Tid] = st;
            else
            {
                uint key = st.Tid;
                unchecked
                {
                    key = (uint)(0x80000000u | ((uint)st.Pid << 8) ^ (uint)(st.StartTicks / 10000));
                }
                while (threadsByKey.ContainsKey(key)) key++;
                threadsByKey[key] = st;
            }
        }
        Dictionary<uint, List<ThreadStats>> threadsByTid = stats.Values
            .GroupBy(st => st.Tid)
            .ToDictionary(g => g.Key, g => g.OrderBy(st => st.StartTicks).ToList());

        return new SchedModel
        {
            Start = start, End = end, BinTicks = binTicks, Bins = bins, Cores = cores, HasReady = trace.Readies.Count > 0,
            SwitchResyncs = resyncs, UnobservedLeadInTicks = leadIn,
            Threads = threadsByKey, ThreadsByTid = threadsByTid, ThreadInstances = stats, Slices = slices,
            Runnable = runnable, ResourceWaits = waits, OffCpuWaits = offCpuWaits, KernelQueueWaits = kernelQueueWaits,
            OccupantBlame = occupant, LockBlame = lockBlame, WaitDependency = dependency,
            CpuBusy = cpuBusy,
            CpuSome = UnionPerBin(runnable.Select(r => (r.Start, r.End)), start, binTicks, bins),
            PagingSome = UnionPerBin(waits.Where(w => w.State == TState.Paging).Select(w => (w.Start, w.End)), start, binTicks, bins),
            DiskSome = UnionPerBin(waits.Where(w => w.State == TState.DiskIO).Select(w => (w.Start, w.End)), start, binTicks, bins),
            LockSome = UnionPerBin(waits.Where(w => w.State == TState.Lock).Select(w => (w.Start, w.End)), start, binTicks, bins),
            InterruptBusy = interruptBusy, InterruptMaxCore = interruptMaxCore, ProcessCpuPerBin = procCpu,
            CoreInterruptTicks = coreInterrupt, CoreBusyTicks = coreBusy, CoreBusyPerBin = coreBusyPerBin,
        };

        Live Get(uint tid, long time)
        {
            ThreadIdentity identity = id.Thread(tid, time);
            if (live.TryGetValue(identity, out var t)) return t;
            ThreadStats st = new()
            {
                Tid = tid, Pid = identity.Pid, StartTicks = identity.StartTicks,
                ProcessStartTicks = identity.ProcessStartTicks, EndTicks = id.ThreadEnd(tid, time),
            };
            stats[identity] = st;
            return live[identity] = new Live { Stats = st };
        }

        // [分類] TSA-State | 資料: 等待原因與同執行緒 I/O / hard-fault 重疊 | 分母: 本次 Waiting 區間 | 判讀: 依優先順序拆成 Paging、DiskIO、一般 Waiting,DiskSome 只用 I/O 子區間
        void CloseWait(Live t, long at, uint wakerTid, bool fromDpc)
        {
            long s0 = t.Since;
            if (at <= s0) return;
            TState state = t.WaitState;
            // System 行程的工作執行緒(零頁、修改頁寫出等)以 WrFreePage/WrPageOut 等原因待命,不是停頓。
            if (t.Stats.Pid is 0 or 4 && state is TState.Paging or TState.Lock) state = TState.Waiting;
            long total = at - s0;
            if (state == TState.Waiting)
            {
                // 只把同一 issuing TID 的實際磁碟 I/O 重疊段歸為 DiskIO，避免整段等待被誤算。
                List<(long Start, long End)> faultIntervals = Intersections(faultByThread, t.Stats.Tid, s0, at);
                List<(long Start, long End)> diskIntervals = SubtractIntervals(
                    Intersections(diskByThread, t.Stats.Tid, s0, at), faultIntervals);
                long faulted = faultIntervals.Sum(i => i.End - i.Start);
                long disk = diskIntervals.Sum(i => i.End - i.Start);
                if (faulted > 0) t.Stats.Time[(int)TState.Paging] += faulted;
                if (disk > 0) t.Stats.Time[(int)TState.DiskIO] += disk;
                foreach (var interval in diskIntervals)
                    waits.Add(new(interval.Start, interval.End, t.Stats.Tid, TState.DiskIO, wakerTid, fromDpc, t.Stats.Identity));
                total -= faulted + disk;
            }
            t.Stats.Time[(int)state] += total;
            if (state == TState.Waiting && total > 0)
                offCpuWaits.Add(new(s0, at, total, t.Stats.Tid, t.Stats.Identity));
            if (state == TState.QueueWait)
                kernelQueueWaits.Add(new(s0, at, t.Stats.Tid, t.Stats.Identity));
            if (state is TState.Paging or TState.Lock or TState.Throttled or TState.DiskIO)
                waits.Add(new(s0, at, t.Stats.Tid, state, wakerTid, fromDpc, t.Stats.Identity));
            if (wakerTid != uint.MaxValue && !fromDpc)
            {
                ProcessIdentity waker = Get(wakerTid, at).Stats.ProcessIdentity;
                if (waker != t.Stats.ProcessIdentity)
                {
                    if (state == TState.Lock) Add(lockBlame, (t.Stats.ProcessIdentity, waker), at - s0);
                    else if (state is TState.Waiting or TState.Ipc) Add(dependency, (t.Stats.ProcessIdentity, waker), at - s0);
                }
            }
        }
    }

    /// <summary>[分類] TSA-State | 資料: KTHREAD_STATE + KWAIT_REASON | 分母: 無,逐段狀態分類 | 判讀: null 表示執行緒結束,其餘映射為排程/等待類別。</summary>
    public static TState? Categorize(sbyte state, sbyte reason)
    {
        switch (state)
        {
            case 1 or 3 or 7: return TState.Preempted;   // Ready / Standby / DeferredReady
            case 4: return null;                         // Terminated
            case 6: return TState.Paging;                // Transition:核心堆疊被換出
            case 5: break;                               // Waiting
            default: return TState.Waiting;
        }
        return reason switch
        {
            1 or 2 or 3 or 8 or 9 or 10 or 18 or 19 or 23 or 39 => TState.Paging,
            21 or 27 or 28 or 29 or 34 or 35 => TState.Lock,
            4 or 11 => TState.Sleep,
            5 or 12 => TState.Suspended,
            24 => TState.Throttled,
            16 or 17 => TState.Ipc,
            15 => TState.QueueWait,
            30 or 31 or 32 or 33 or 38 => TState.Preempted,
            _ => TState.Waiting,
        };
    }

    public static string WaitReasonName(int reason) => reason switch
    {
        0 => "Executive", 1 => "FreePage", 2 => "PageIn", 3 => "PoolAllocation", 4 => "DelayExecution",
        5 => "Suspended", 6 => "UserRequest", 7 => "WrExecutive", 8 => "WrFreePage", 9 => "WrPageIn",
        10 => "WrPoolAllocation", 11 => "WrDelayExecution", 12 => "WrSuspended", 13 => "WrUserRequest",
        14 => "WrEventPair", 15 => "WrQueue", 16 => "WrLpcReceive", 17 => "WrLpcReply", 18 => "WrVirtualMemory",
        19 => "WrPageOut", 20 => "WrRendezvous", 21 => "WrKeyedEvent", 22 => "WrTerminated", 23 => "WrProcessInSwap",
        24 => "WrCpuRateControl", 25 => "WrCalloutStack", 26 => "WrKernel", 27 => "WrResource", 28 => "WrPushLock",
        29 => "WrMutex", 30 => "WrQuantumEnd", 31 => "WrDispatchInt", 32 => "WrPreempted", 33 => "WrYieldExecution",
        34 => "WrFastMutex", 35 => "WrGuardedMutex", 36 => "WrRundown", 37 => "WrAlertByThreadId",
        38 => "WrDeferredPreempt", 39 => "WrPhysicalFault", _ => $"Reason{reason}",
    };

    private static void Add(Dictionary<(ProcessIdentity, ProcessIdentity), long> map, (ProcessIdentity, ProcessIdentity) key, long value) =>
        map[key] = map.GetValueOrDefault(key) + value;

    private static Dictionary<uint, List<(long Start, long End)>> IntervalsByThread(IEnumerable<(uint Tid, long Start, long End)> items)
    {
        Dictionary<uint, List<(long, long)>> result = [];
        foreach (var (tid, s, e) in items)
        {
            if (!result.TryGetValue(tid, out var l)) result[tid] = l = [];
            l.Add((s, e));
        }
        foreach (uint key in result.Keys.ToArray()) result[key] = MergeNested(result[key]);
        return result;
    }

    private static List<(long Start, long End)> Intersections(
        Dictionary<uint, List<(long Start, long End)>> map, uint tid, long start, long end)
    {
        List<(long Start, long End)> result = [];
        if (!map.TryGetValue(tid, out var list)) return result;
        int lo = 0, hi = list.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (list[mid].End <= start) lo = mid + 1;
            else hi = mid;
        }
        for (int i = lo; i < list.Count && list[i].Start < end; i++)
        {
            long overlapStart = Math.Max(list[i].Start, start);
            long overlapEnd = Math.Min(list[i].End, end);
            if (overlapEnd > overlapStart) result.Add((overlapStart, overlapEnd));
        }
        return result;
    }

    private static List<(long Start, long End)> SubtractIntervals(
        List<(long Start, long End)> intervals, List<(long Start, long End)> exclusions)
    {
        List<(long Start, long End)> result = [];
        int firstExclusion = 0;
        foreach (var interval in intervals)
        {
            long cursor = interval.Start;
            while (firstExclusion < exclusions.Count && exclusions[firstExclusion].End <= cursor)
                firstExclusion++;
            for (int i = firstExclusion; i < exclusions.Count && exclusions[i].Start < interval.End; i++)
            {
                if (exclusions[i].Start > cursor)
                    result.Add((cursor, Math.Min(interval.End, exclusions[i].Start)));
                cursor = Math.Max(cursor, exclusions[i].End);
                if (cursor >= interval.End) break;
            }
            if (cursor < interval.End) result.Add((cursor, interval.End));
        }
        return result;
    }

    /// <summary>[分類] TSA-State | 資料: 同執行緒或同核心的重疊時間區間 | 分母: 時間 ticks | 判讀: 合併重疊區間避免同一時刻重複計時。</summary>
    public static List<(long Start, long End)> MergeNested(IEnumerable<(long Start, long End)> items)
    {
        List<(long Start, long End)> sorted = [.. items.Where(i => i.End > i.Start).OrderBy(i => i.Start)];
        List<(long Start, long End)> merged = new(sorted.Count);
        foreach (var it in sorted)
        {
            if (merged.Count > 0 && it.Start <= merged[^1].End)
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, it.End));
            else merged.Add(it);
        }
        return merged;
    }

    /// <summary>[分類] USE-Saturation | 資料: 至少一個區間存在的時間 union | 分母: bin 時間 | 判讀: 同一 bin 的重疊區間只計一次,代表 some 而非等待者總和。</summary>
    public static double[] UnionPerBin(IEnumerable<(long Start, long End)> items, long start, long binTicks, int bins)
    {
        double[] result = new double[bins];
        foreach (var (s, e) in MergeNested(items)) Distribute(result, start, binTicks, s, e);
        for (int i = 0; i < bins; i++) result[i] /= binTicks;
        return result;
    }

    public static void Distribute(double[] bins, long start, long binTicks, long s, long e)
    {
        if (e <= s) return;
        long a = Math.Max(s, start);
        long limit = start + binTicks * bins.Length;
        e = Math.Min(e, limit);
        while (a < e)
        {
            int b = (int)((a - start) / binTicks);
            long binEnd = start + (b + 1) * binTicks;
            long seg = Math.Min(e, binEnd) - a;
            bins[b] += seg;
            a += seg;
        }
    }
}
