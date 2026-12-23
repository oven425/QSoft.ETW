using QSoft.ETW;

namespace ConsoleApp_SystemHealth;

// 所有時間皆為 DateTime.Ticks(100 ns)。callback 只把值複製進 List,分析階段不再碰 reader。
internal readonly record struct ProcRec(long Time, uint Pid, uint ParentPid, string Name, string CommandLine, bool Start, bool Rundown);
internal readonly record struct ThreadRec(long Time, uint Tid, uint Pid, bool Start, bool Rundown);
internal readonly record struct ThreadNameRec(long Time, uint Tid, uint Pid, string Name);
// OldState/OldWaitReason:舊執行緒離開 CPU 的原因(KTHREAD_STATE / KWAIT_REASON)。
internal readonly record struct SwitchRec(long Time, byte Core, uint OldTid, uint NewTid,
    sbyte OldState, sbyte OldWaitReason, sbyte NewPriority, sbyte OldPriority, byte? PreviousCState = null);
// WakerTid = uint.MaxValue 表示未知;FromDpc 時喚醒者是 DPC/ISR。
internal readonly record struct ReadyRec(long Time, byte Core, uint Tid, uint WakerTid, uint WakerPid, bool FromDpc);
internal readonly record struct InterruptRec(long Start, long End, byte Core, ulong Routine, bool IsDpc);
internal readonly record struct DiskRec(long Start, long End, uint IssuingTid, uint Disk, uint Size, DiskIoKind Kind, uint IrpFlags)
{
    public bool IsSynchronous => (IrpFlags & 4) != 0;
}
internal readonly record struct NetRec(long Time, uint Pid, uint Size, bool Send);
internal readonly record struct HardFaultRec(long Start, long End, uint Tid, uint Bytes);
internal readonly record struct MemRec(long Time, long AvailablePages, long CommitPages, long ModifiedPages, long InUsePages);
internal readonly record struct WmiRec(long Time, uint Pid, string Operation);
internal readonly record struct ImageRec(long Time, uint Pid, ulong Base, ulong Size, string Name, bool Rundown)
{
    public string FullPath { get; init; } = "";
    public bool Unload { get; init; }
    public uint? CheckSum { get; init; }
    public uint? TimeDateStamp { get; init; }
}
internal readonly record struct PresentRec(long Time, uint Pid, uint Tid);
internal readonly record struct FreqRec(long Time, uint Cpu, uint FreqPercent);
internal readonly record struct PowerRec(long Time, SystemPowerEventKind Kind, string Text,
    bool? AcOnline = null, double? TemperatureC = null, string ThermalZone = "");
internal readonly record struct StackRec(long EventTime, byte Processor, uint Pid, uint Tid, ulong[] Addresses);
internal readonly record struct NetCtlRec(long Time, TcpIpControlKind Kind, uint Pid, ushort RemotePort, uint FailureCode);
internal enum DeviceSource { PnP, Wlan, Audio, Gpu, Win32k, ProcessorPower }
// manifest 事件的欄位(名稱→字串值);數量少(每分鐘數百筆以內),直接複製保存。
internal sealed record DeviceEventRec(long Time, DeviceSource Source, ushort EventId, byte Level, byte Opcode, uint Pid, string Task,
    IReadOnlyDictionary<string, string> Fields, uint Tid = 0)
{
    public string Get(string name) => Fields.TryGetValue(name, out string? v) ? v : "";
    public long GetLong(string name) => long.TryParse(Get(name), out long v) ? v
        : Get(name) is { Length: > 2 } h && h.StartsWith("0x") && long.TryParse(h[2..], System.Globalization.NumberStyles.HexNumber, null, out v) ? v : 0;
}

internal sealed class TraceData
{
    public required EtlReadResult Metadata { get; init; }
    public long Start { get; init; }
    public long End { get; init; }
    public int Cores { get; init; }
    public List<ProcRec> Processes { get; init; } = [];
    public List<ThreadRec> Threads { get; init; } = [];
    public List<ThreadNameRec> ThreadNames { get; init; } = [];
    public List<SwitchRec> Switches { get; init; } = [];
    public List<ReadyRec> Readies { get; init; } = [];
    public List<InterruptRec> Interrupts { get; init; } = [];
    public List<DiskRec> Disk { get; init; } = [];
    public List<NetRec> Net { get; init; } = [];
    public List<HardFaultRec> HardFaults { get; init; } = [];
    public List<MemRec> Memory { get; init; } = [];
    public List<WmiRec> Wmi { get; init; } = [];
    public List<ImageRec> Images { get; init; } = [];
    public List<PresentRec> Presents { get; init; } = [];
    public List<FreqRec> Frequency { get; init; } = [];
    public List<PowerRec> Power { get; init; } = [];
    public List<StackRec> Stacks { get; init; } = [];
    public List<NetCtlRec> NetControl { get; init; } = [];
    public List<DeviceEventRec> DeviceEvents { get; init; } = [];
    public List<FileIOEventInfo> FileIo { get; init; } = [];
    public List<KernelClassicEventInfo> KernelEvents { get; init; } = [];
    public List<ProfileEventInfo> Profiles { get; init; } = [];
    public IGpuDataSource? Gpu { get; init; }
    public IUsbDataSource? Usb { get; init; }
    public bool Win32kMonitoringEnabled { get; init; }
    public bool PnPMonitoringEnabled { get; init; }
    public bool WlanMonitoringEnabled { get; init; }
    public bool UsbMonitoringEnabled { get; init; }
    public bool KernelCpuMonitoringEnabled { get; init; }
    public bool PowerMonitoringEnabled { get; init; }
    public bool ProcessorIdleParkingMonitoringEnabled { get; init; }
    public bool DiskMonitoringEnabled { get; init; }
    public bool NetworkMonitoringEnabled { get; init; }
    public bool WmiMonitoringEnabled { get; init; }
    public bool AudioMonitoringEnabled { get; init; }
    public bool MemoryMonitoringEnabled { get; init; }
    public bool GpuMonitoringEnabled { get; init; }
    public bool FileIoMonitoringEnabled { get; init; }
    public bool AlpcMonitoringEnabled { get; init; }
    public bool SystemCallMonitoringEnabled { get; init; }
    public bool ProfileMonitoringEnabled { get; init; }
    public bool StackMonitoringEnabled { get; init; }
    public bool MonitoringSelectionKnown { get; init; }
    public int InvalidInterrupts { get; init; }
    public uint? SelfProcessId { get; init; }

    public double DurationSeconds => (End - Start) / (double)TimeSpan.TicksPerSecond;

    public static TraceData Read(string path, bool win32kMonitoringEnabled = false,
        bool pnpMonitoringEnabled = false, bool wlanMonitoringEnabled = false,
        bool audioMonitoringEnabled = false, bool memoryMonitoringEnabled = false,
        bool gpuMonitoringEnabled = false, bool fileIoMonitoringEnabled = false,
        bool alpcMonitoringEnabled = false, bool systemCallMonitoringEnabled = false,
        bool profileMonitoringEnabled = false, uint? selfProcessId = null, bool usbMonitoringEnabled = false,
        bool kernelCpuMonitoringEnabled = false, bool diskMonitoringEnabled = false,
        bool networkMonitoringEnabled = false, bool wmiMonitoringEnabled = false,
        bool powerMonitoringEnabled = false, bool stackMonitoringEnabled = false,
        bool monitoringSelectionKnown = false, bool processorIdleParkingMonitoringEnabled = false)
    {
        EtlFileReader reader = new();
        List<ProcRec> processes = [];
        List<ThreadRec> threads = [];
        List<ThreadNameRec> names = [];
        List<SwitchRec> switches = [];
        List<ReadyRec> readies = [];
        List<InterruptRec> interrupts = [];
        List<DiskRec> disk = [];
        List<NetRec> net = [];
        List<HardFaultRec> faults = [];
        List<MemRec> memory = [];
        List<WmiRec> wmi = [];
        List<ImageRec> images = [];
        List<PresentRec> presents = [];
        List<FreqRec> freq = [];
        List<PowerRec> power = [];
        List<StackRec> stacks = [];
        List<NetCtlRec> netControl = [];
        List<DeviceEventRec> deviceEvents = [];
        List<FileIOEventInfo> fileIo = [];
        List<KernelClassicEventInfo> kernelEvents = [];
        List<ProfileEventInfo> profiles = [];
        int invalidInterrupts = 0;
        long first = long.MaxValue, last = long.MinValue;
        var gpu = reader.UseGpuData();
        var usb = reader.UseUsbData();
        reader.SubscribeManifestEvents(TraceSessionBuilder.KernelPnPProviderGuid);
        reader.SubscribeManifestEvents(TraceSessionBuilder.WlanAutoConfigProviderGuid);
        reader.SubscribeManifestEvents(TraceSessionBuilder.AudioProviderGuid, [.. TraceSessionBuilder.AudioGlitchEventIds, 135, 140]);
        reader.SubscribeManifestEvents(TraceSessionBuilder.DxgKrnlProviderGuid, [.. TraceSessionBuilder.DxgKrnlTdrEventIds]);
        reader.SubscribeManifestEvents(TraceSessionBuilder.Win32kProviderGuid, [.. TraceSessionBuilder.Win32kUiDelayEventIds]);
        reader.SubscribeManifestEvents(TraceSessionBuilder.KernelProcessorPowerProviderGuid, 14, 15, 19, 21, 40, 44, 50, 51, 67, 68, 72, 138);
        reader.ManifestEvent += (in ManifestEventInfo x) =>
        {
            DeviceSource source = x.ProviderId == TraceSessionBuilder.KernelPnPProviderGuid ? DeviceSource.PnP
                : x.ProviderId == TraceSessionBuilder.WlanAutoConfigProviderGuid ? DeviceSource.Wlan
                : x.ProviderId == TraceSessionBuilder.AudioProviderGuid ? DeviceSource.Audio
                : x.ProviderId == TraceSessionBuilder.Win32kProviderGuid ? DeviceSource.Win32k
                : x.ProviderId == TraceSessionBuilder.KernelProcessorPowerProviderGuid ? DeviceSource.ProcessorPower
                : DeviceSource.Gpu;
            Dictionary<string, string> fields = new(StringComparer.Ordinal);
            foreach (var (k, v) in x.Fields) fields[k] = v.ToString();
            deviceEvents.Add(new(x.Timestamp.Ticks, source, x.EventId, x.Level, x.Opcode, x.ProcessId, x.TaskName, fields, x.ThreadId));
        };
        reader.TcpIpControl += (in TcpIpControlEventInfo x) =>
            netControl.Add(new(x.Timestamp.Ticks, x.Kind, x.ProcessId, x.DestinationPort, x.FailureCode));
        reader.FileIO += (in FileIOEventInfo x) => fileIo.Add(x);
        reader.KernelClassicEvent += (in KernelClassicEventInfo x) =>
            kernelEvents.Add(x);
        reader.PerfInfoProfile += x => profiles.Add(x);

        reader.ProcessStart += (in ProcessInfo x) => processes.Add(Proc(x, true, false));
        reader.ProcessStop += (in ProcessInfo x) => processes.Add(Proc(x, false, false));
        reader.ProcessDCStart += (in ProcessInfo x) => processes.Add(Proc(x, true, true));
        reader.ProcessDCStop += (in ProcessInfo x) => processes.Add(Proc(x, false, true));
        reader.ThreadStart += (in ThreadStartStopEventInfo x) => threads.Add(new(x.Timestamp.Ticks, x.ThreadId, x.ProcessId, true, false));
        reader.ThreadStop += (in ThreadStartStopEventInfo x) => threads.Add(new(x.Timestamp.Ticks, x.ThreadId, x.ProcessId, false, false));
        reader.ThreadDCStart += (in ThreadStartStopEventInfo x) => threads.Add(new(x.Timestamp.Ticks, x.ThreadId, x.ProcessId, true, true));
        reader.ThreadDCStop += (in ThreadStartStopEventInfo x) => threads.Add(new(x.Timestamp.Ticks, x.ThreadId, x.ProcessId, false, true));
        reader.ThreadSetName += (in ThreadSetNameEventInfo x) => names.Add(new(x.Timestamp.Ticks, x.ThreadId, x.ProcessId, x.Name ?? ""));
        reader.ThreadCSwitch += (in CSwitchEventInfo x) =>
        {
            long t = x.Timestamp.Ticks;
            Track(t);
            switches.Add(new(t, x.ProcessorNumber, x.OldThreadId, x.NewThreadId,
                (sbyte)x.OldThreadState, (sbyte)x.OldThreadWaitReason,
                (sbyte)Math.Clamp(x.NewThreadPriority, sbyte.MinValue, sbyte.MaxValue),
                (sbyte)Math.Clamp(x.OldThreadPriority, sbyte.MinValue, sbyte.MaxValue),
                x.OldThreadId == 0 ? (byte?)x.PreviousCState : null));
        };
        reader.ThreadReady += (in ReadyThreadEventInfo x) =>
        {
            bool fromDpc = (x.Flags & ReadyThreadFlags.ReadiedFromDpc) != 0;
            readies.Add(new(x.Timestamp.Ticks, x.ProcessorNumber, x.ReadiedThreadId,
                fromDpc ? uint.MaxValue : x.ReadyingThreadId ?? uint.MaxValue,
                fromDpc ? uint.MaxValue : x.ReadyingProcessId ?? uint.MaxValue, fromDpc));
        };
        reader.StackWalk += x => stacks.Add(new(x.EventTimestamp.Ticks, x.ProcessorNumber, x.ProcessId, x.ThreadId, x.Addresses));
        reader.PerfInfoDPC += Dpc;
        reader.PerfInfoThreadedDPC += Dpc;
        reader.PerfInfoTimerDPC += Dpc;
        reader.PerfInfoISR += (in InterruptEventInfo x) => Interrupt(x.InitialTimestamp, x.Timestamp, x.ProcessorNumber, x.Routine, false);
        reader.DiskIoComplete += (in DiskIoCompleteEventInfo x) =>
        {
            if (x.ResponseTimeMSec is not { } ms || ms < 0) return;
            long end = x.Timestamp.Ticks;
            disk.Add(new(end - (long)(ms * TimeSpan.TicksPerMillisecond), end, x.IssuingThreadId ?? 0, x.DiskNumber, x.TransferSize, x.Kind, x.IrpFlags));
        };
        reader.TcpIpTransfer += (in TcpIpTransferEventInfo x) =>
            net.Add(new(x.Timestamp.Ticks, x.ProcessId, x.Size, x.Direction == NetworkDirection.Send));
        reader.HardFault += (in HardFaultEventInfo x) =>
        {
            long end = x.Timestamp.Ticks;
            long start = x.InitialTimestamp is { } s && s.Ticks <= end ? s.Ticks : end;
            faults.Add(new(start, end, x.ThreadId, x.ByteCount));
        };
        reader.MemoryUtilization += (in MemoryUtilizationEventInfo x) =>
            memory.Add(new(x.Timestamp.Ticks, x.ZeroPageCount + x.FreePageCount + x.StandbyTotalPageCount,
                x.CommitPageCount, x.ModifiedPageCount, x.InUsePageCount));
        reader.WmiActivity_11 += (in WmiActivityEventInfo_11 x) =>
        {
            if (x.IsLocal) wmi.Add(new(x.Timestamp.Ticks, x.ClientProcessId, x.Operation ?? ""));
        };
        reader.ImageLoad += (in ImageLoadEventInfo x) => Image(x, false, false);
        reader.ImageDCStart += (in ImageLoadEventInfo x) => Image(x, true, false);
        reader.ImageDCStop += (in ImageLoadEventInfo x) => Image(x, true, false);
        reader.ImageUnload += (in ImageLoadEventInfo x) => Image(x, false, true);
        reader.ProcessorDeliveredPerformance += (in ProcessorDeliveredPerformanceEventInfo x) =>
            freq.Add(new(x.Timestamp.Ticks, x.Number, x.DeliveredFrequency));
        reader.SystemPowerStateChange += (in SystemPowerEventInfo x) =>
        {
            if (x.Kind is SystemPowerEventKind.KernelTimerResolutionRequest) return;
            bool? acOnline = x.Kind == SystemPowerEventKind.PowerSourceChange
                ? x.GetInt64("AcOnline") switch { 1 => true, 0 => false, _ => null }
                : null;
            long? rawTemperature = x.GetInt64("_TMP");
            double? temperatureC = rawTemperature is > 0 ? rawTemperature.Value / 10.0 - 273.15 : null;
            power.Add(new(x.Timestamp.Ticks, x.Kind, SystemPowerEvents.Describe(x), acOnline, temperatureC,
                x.GetString("ThermalZoneDeviceInstance")));
        };

        reader.ProcessFile(path);
        IGpuDataSource gpuData = gpu.Result;
        presents.AddRange(gpuData.DmaPackets
            .Where(p => p.IsPresent && p.SubmittingProcessId is not null)
            .Select(p => new PresentRec(p.SoftwareSubmitTime.Ticks, p.SubmittingProcessId!.Value, p.SubmittingThreadId ?? 0)));
        EtlReadResult meta = reader.Result;
        long start = meta.TraceStartTime?.Ticks ?? first;
        long end = meta.TraceEndTime?.Ticks ?? last;
        // 檔頭時間可能涵蓋 session 啟動前的空檔;以實際排程事件為準較能代表觀測區間。
        if (first != long.MaxValue) { start = Math.Max(start, first); end = Math.Min(end, last); }
        if (end <= start) { start = first == long.MaxValue ? 0 : first; end = Math.Max(start + 1, last); }

        disk.RemoveAll(d => d.End < start || d.Start > end);
        faults.RemoveAll(f => f.End < start || f.Start > end);
        net.RemoveAll(n => n.Time < start || n.Time > end);
        memory.RemoveAll(m => m.Time < start || m.Time > end);
        presents.RemoveAll(p => p.Time < start || p.Time > end);
        freq.RemoveAll(f => f.Time < start || f.Time > end);
        power.RemoveAll(p => p.Time < start || p.Time > end);
        stacks.RemoveAll(s => s.EventTime < start || s.EventTime > end);
        netControl.RemoveAll(n => n.Time < start || n.Time > end);
        deviceEvents.RemoveAll(e => e.Time < start || e.Time > end);
        fileIo.RemoveAll(e => e.Timestamp.Ticks < start || e.Timestamp.Ticks > end);
        kernelEvents.RemoveAll(e => e.Timestamp.Ticks < start || e.Timestamp.Ticks > end);
        profiles.RemoveAll(e => e.Timestamp.Ticks < start || e.Timestamp.Ticks > end);

        switches.Sort((a, b) => a.Time.CompareTo(b.Time));
        readies.Sort((a, b) => a.Time.CompareTo(b.Time));
        interrupts.Sort((a, b) => a.Start.CompareTo(b.Start));
        disk.Sort((a, b) => a.Start.CompareTo(b.Start));
        faults.Sort((a, b) => a.Start.CompareTo(b.Start));
        return new TraceData
        {
            Metadata = meta, Start = start, End = end,
            Cores = (int)Math.Max(1, Math.Max(meta.ProcessorCount, switches.Count == 0 ? 1 : switches.Max(s => s.Core) + 1)),
            Processes = processes, Threads = threads, ThreadNames = names, Switches = switches, Readies = readies,
            Interrupts = interrupts, Disk = disk, Net = net, HardFaults = faults, Memory = memory, Wmi = wmi,
            Images = images, Presents = presents, Frequency = freq, Power = power, Stacks = stacks, Gpu = gpuData, Usb = usb.Result,
            NetControl = netControl, DeviceEvents = deviceEvents, Win32kMonitoringEnabled = win32kMonitoringEnabled,
            PnPMonitoringEnabled = pnpMonitoringEnabled, WlanMonitoringEnabled = wlanMonitoringEnabled,
            UsbMonitoringEnabled = usbMonitoringEnabled,
            KernelCpuMonitoringEnabled = kernelCpuMonitoringEnabled, DiskMonitoringEnabled = diskMonitoringEnabled,
            NetworkMonitoringEnabled = networkMonitoringEnabled, WmiMonitoringEnabled = wmiMonitoringEnabled,
            PowerMonitoringEnabled = powerMonitoringEnabled,
            ProcessorIdleParkingMonitoringEnabled = processorIdleParkingMonitoringEnabled,
            AudioMonitoringEnabled = audioMonitoringEnabled, MemoryMonitoringEnabled = memoryMonitoringEnabled,
            GpuMonitoringEnabled = gpuMonitoringEnabled,
            FileIo = fileIo, KernelEvents = kernelEvents, Profiles = profiles,
            FileIoMonitoringEnabled = fileIoMonitoringEnabled,
            AlpcMonitoringEnabled = alpcMonitoringEnabled,
            SystemCallMonitoringEnabled = systemCallMonitoringEnabled,
            ProfileMonitoringEnabled = profileMonitoringEnabled, StackMonitoringEnabled = stackMonitoringEnabled,
            MonitoringSelectionKnown = monitoringSelectionKnown,
            SelfProcessId = selfProcessId,
            InvalidInterrupts = invalidInterrupts,
        };

        void Track(long t)
        {
            if (t < first) first = t;
            if (t > last) last = t;
        }

        void Dpc(in DpcEventInfo x) => Interrupt(x.InitialTimestamp, x.Timestamp, x.ProcessorNumber, x.Routine, true);

        void Interrupt(DateTime? begin, DateTime finish, byte core, ulong? routine, bool isDpc)
        {
            if (begin is not { } b || b > finish) { invalidInterrupts++; return; }
            interrupts.Add(new(b.Ticks, finish.Ticks, core, routine ?? 0, isDpc));
        }

        void Image(in ImageLoadEventInfo x, bool rundown, bool unload)
        {
            if (x.ImageBase is ulong b && x.ImageSize is ulong s && s > 0)
                images.Add(new(x.Timestamp.Ticks, x.ProcessId, b, s,
                    Path.GetFileName(x.FileName ?? "") is { Length: > 0 } n ? n : "(unnamed)", rundown)
                {
                    FullPath = x.FileName ?? "",
                    Unload = unload,
                    CheckSum = x.ImageCheckSum,
                    TimeDateStamp = x.TimeDateStamp,
                });
        }
    }

    private static ProcRec Proc(ProcessInfo x, bool start, bool rundown) =>
        new(x.TimeStamp.Ticks, x.ProcessId, x.ParentId, x.ImageFileName ?? "(unknown)", x.CommandLine ?? "", start, rundown);
}

/// <summary>以時間解析 TID→PID 與 PID→名稱(PID/TID 會被重用)。</summary>
internal sealed class Identity
{
    private readonly record struct ThreadLife(long Start, long End, uint Pid);
    private readonly record struct ProcessLife(long Start, long End, string Name, string CommandLine);

    private readonly Dictionary<uint, List<ThreadLife>> _threads = [];
    private readonly Dictionary<uint, List<ProcessLife>> _processes = [];
    private readonly Dictionary<(uint Pid, uint Tid), List<(long Time, string Name)>> _threadNames = [];

    public Identity(TraceData trace)
    {
        foreach (ThreadRec t in trace.Threads.OrderBy(t => t.Time))
        {
            if (!_threads.TryGetValue(t.Tid, out var list)) _threads[t.Tid] = list = [];
            if (t.Start)
            {
                long start = t.Rundown ? trace.Start : t.Time;
                list.Add(new ThreadLife(start, long.MaxValue, t.Pid));
            }
            else
            {
                for (int i = list.Count - 1; i >= 0; i--)
                    if (list[i].Pid == t.Pid)
                    {
                        list[i] = list[i] with { End = t.Time };
                        break;
                    }
            }
        }
        foreach (var list in _threads.Values) list.Sort((a, b) => a.Start.CompareTo(b.Start));
        foreach (ProcRec p in trace.Processes.OrderBy(p => p.Time))
        {
            if (!_processes.TryGetValue(p.Pid, out var list)) _processes[p.Pid] = list = [];
            if (p.Start)
            {
                long start = p.Rundown ? trace.Start : p.Time;
                list.Add(new ProcessLife(start, long.MaxValue, p.Name, p.CommandLine));
            }
            else
            {
                for (int i = list.Count - 1; i >= 0; i--)
                    if (list[i].Start != long.MaxValue)
                    {
                        list[i] = list[i] with { End = p.Time };
                        break;
                    }
            }
        }
        foreach (var list in _processes.Values) list.Sort((a, b) => a.Start.CompareTo(b.Start));
        foreach (ThreadNameRec n in trace.ThreadNames.Where(n => n.Name.Length > 0).OrderBy(n => n.Time))
        {
            var key = (n.Pid, n.Tid);
            if (!_threadNames.TryGetValue(key, out var names)) _threadNames[key] = names = [];
            names.Add((n.Time, n.Name));
        }
    }

    public uint Pid(uint tid, long time)
    {
        if (tid == 0) return 0;
        if (!_threads.TryGetValue(tid, out var list)) return uint.MaxValue;
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i].Start <= time && time < list[i].End) return list[i].Pid;
        return uint.MaxValue;
    }

    public ThreadIdentity Thread(uint tid, long time)
    {
        uint pid = Pid(tid, time);
        long start = traceStartFallback(tid, time);
        ProcessIdentity process = Process(pid, time);
        if (pid != uint.MaxValue && _threads.TryGetValue(tid, out var list))
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].Pid == pid && list[i].Start <= time && time < list[i].End)
                    return new ThreadIdentity(pid, tid, list[i].Start, process.StartTicks);
        return new ThreadIdentity(pid, tid, start, process.StartTicks);
    }

    public ProcessIdentity Process(uint pid, long time)
    {
        if (pid is 0 or 4) return new(pid, 0);
        if (_processes.TryGetValue(pid, out var list))
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].Start <= time && time < list[i].End) return new(pid, list[i].Start);
        return new(pid, long.MinValue);
    }

    public long ThreadEnd(uint tid, long time)
    {
        if (_threads.TryGetValue(tid, out var list))
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].Start <= time && time < list[i].End) return list[i].End;
        return long.MaxValue;
    }

    private long traceStartFallback(uint tid, long time) => time;

    public string ProcessName(uint pid, long time)
    {
        if (pid == 0) return "Idle";
        if (pid == 4) return "System";
        if (pid == uint.MaxValue || !_processes.TryGetValue(pid, out var list)) return "(unknown)";
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i].Start <= time && time < list[i].End) return list[i].Name;
        return list.Count > 0 ? list[^1].Name : "(unknown)";
    }

    public string? ThreadName(uint tid, uint pid, long time)
    {
        string? Find((uint Pid, uint Tid) key)
        {
            if (!_threadNames.TryGetValue(key, out var names)) return null;
            for (int i = names.Count - 1; i >= 0; i--)
                if (names[i].Time <= time) return names[i].Name;
            return null;
        }

        return Find((pid, tid)) ?? Find((0, tid));
    }

    public string Label(uint pid, long time) => $"{ProcessName(pid, time)} ({pid})";
}

/// <summary>把位址對應到模組(核心映像共用,使用者映像依行程)。</summary>
internal sealed class ModuleResolver
{
    private readonly ImageRec[] _kernel;
    private readonly Dictionary<uint, ImageRec[]> _user = [];

    public ModuleResolver(IEnumerable<ImageRec> images)
    {
        ImageRec[] uniqueImages = [.. images.Where(i => !i.Unload && i.Size > 0)
            .GroupBy(i => (i.Pid, i.Base, i.Size, i.Name, i.FullPath))
            .Select(g => g.OrderByDescending(i => i.Time).First())];
        List<ImageRec> kernel = [];
        Dictionary<uint, List<ImageRec>> user = [];
        foreach (ImageRec image in uniqueImages)
        {
            if (image.Base >= 0xFFFF_8000_0000_0000) kernel.Add(image);
            else
            {
                if (!user.TryGetValue(image.Pid, out List<ImageRec>? list)) user[image.Pid] = list = [];
                list.Add(image);
            }
        }
        _kernel = [.. kernel.OrderBy(i => i.Base).ThenBy(i => i.Time)];
        foreach (var (pid, list) in user) _user[pid] = [.. list.OrderBy(i => i.Base).ThenBy(i => i.Time)];
    }

    public bool HasKernelImages => _kernel.Length > 0;

    public ImageRec? ResolveImage(ulong address, uint pid = uint.MaxValue)
    {
        if (address >= 0xFFFF_8000_0000_0000) return Find(_kernel, address);
        return _user.TryGetValue(pid, out ImageRec[]? list) ? Find(list, address) : null;
    }

    public string? Resolve(ulong address, uint pid = uint.MaxValue) => ResolveImage(address, pid)?.Name;

    private static ImageRec? Find(ImageRec[] list, ulong address)
    {
        int lo = 0, hi = list.Length - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            if (list[mid].Base <= address) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        // 往回找:較早載入、範圍較大的映像可能涵蓋此位址(重疊僅在重新載入時發生)。
        for (int i = found; i >= 0 && i > found - 4; i--)
            if (address - list[i].Base < list[i].Size) return list[i];
        return null;
    }
}
