using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace QSoft.ETW;

public sealed partial class EtlFileReader
{
    unsafe partial void HookThread(DateTime timestamp, EVENT_RECORD* record, ref bool handled)
    {
        if (record->EventHeader.ProviderId != s_threadProviderId) return;
        DispatchThread(timestamp, record);
        handled = true;
    }

    private const byte CSwitchOpcode = 36;
    private const byte ReadyThreadOpcode = 50;
    private const byte ThreadStartOpcode = 1;
    private const byte ThreadEndOpcode = 2;
    private const byte ThreadDCStartOpcode = 3;
    private const byte ThreadDCEndOpcode = 4;
    private const byte ThreadSetNameOpcode = 72;

    public delegate void ThreadCSwitchEventHandler(in CSwitchEventInfo data);
    public event ThreadCSwitchEventHandler? ThreadCSwitch;
    public delegate void ThreadReadyEventHandler(in ReadyThreadEventInfo data);
    /// <summary>ReadyThread(opcode 50):執行緒被喚醒轉為 Ready。擷取需 EVENT_TRACE_FLAG_DISPATCHER。</summary>
    public event ThreadReadyEventHandler? ThreadReady;
    public delegate void ThreadStartStopEventHandler(in ThreadStartStopEventInfo data);
    public event ThreadStartStopEventHandler? ThreadStart;
    public event ThreadStartStopEventHandler? ThreadStop;
    public event ThreadStartStopEventHandler? ThreadDCStart;
    public event ThreadStartStopEventHandler? ThreadDCStop;
    public delegate void ThreadSetNameEventHandler(in ThreadSetNameEventInfo data);
    /// <summary>執行緒事後透過 SetThreadDescription() 命名/改名時觸發(對應 opcode=72，詳見型別文件註解)。</summary>
    public event ThreadSetNameEventHandler? ThreadSetName;

    private unsafe void DispatchThread(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
    {
        byte threadOpcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode;
        if (threadOpcode == ThreadSetNameOpcode)
        {
            if (ThreadSetName is not null)
            {
                var setNameEvent = ParseThreadSetNamePayload(timestamp, eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
                if (setNameEvent is { } setNameEventValue)
                    ThreadSetName(in setNameEventValue);
            }
            return;
        }
        if (threadOpcode == CSwitchOpcode)
        {
            if (ThreadCSwitch is not null)
            {
                CSwitchEventInfo? cswitchEvent = ParseCSwitchPayload(timestamp, eventRecordPtr->BufferContext.ProcessorNumber,
                    eventRecordPtr->EventHeader.EventDescriptor.Version, eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
                if (cswitchEvent is { } cswitchEventValue)
                    ThreadCSwitch(in cswitchEventValue);
            }
            return;
        }
        if (threadOpcode == ReadyThreadOpcode)
        {
            if (ThreadReady is not null &&
                ParseReadyThreadPayload(timestamp, eventRecordPtr->BufferContext.ProcessorNumber, in eventRecordPtr->EventHeader,
                    eventRecordPtr->UserData, eventRecordPtr->UserDataLength) is { } readyEvent)
                ThreadReady(in readyEvent);
            return;
        }
        if (threadOpcode is ThreadStartOpcode or ThreadEndOpcode or ThreadDCStartOpcode or ThreadDCEndOpcode)
        {
            var threadEvent = ParseThreadStartStopPayload(timestamp, threadOpcode, in eventRecordPtr->EventHeader, eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
            if (threadEvent is { } threadEventValue)
            {
                ThreadStartStopEventHandler? handler = threadOpcode switch
                {
                    ThreadStartOpcode => ThreadStart,
                    ThreadEndOpcode => ThreadStop,
                    ThreadDCStartOpcode => ThreadDCStart,
                    ThreadDCEndOpcode => ThreadDCStop,
                    _ => null,
                };
                handler?.Invoke(in threadEventValue);
            }
        }
    }

    private ThreadStartStopEventInfo? ParseThreadStartStopPayload(DateTime timestamp, byte opcode, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        const int FixedHeaderSize = sizeof(uint) + sizeof(uint);
        if (userData == 0 || userDataLength < FixedHeaderSize)
            return null;
        uint processId = unchecked((uint)Marshal.ReadInt32(userData, 0));
        uint threadId = unchecked((uint)Marshal.ReadInt32(userData, 4));
        var pointerSize = GetPointerSize(in header);
        int pointersOffset = FixedHeaderSize;
        int pointersLength = 7 * (int)pointerSize;
        int tailOffset = pointersOffset + pointersLength;
        const int TailSize = sizeof(uint) + 4;
        bool hasFullPayload = userDataLength >= tailOffset + TailSize;
        ulong? ReadOptionalPointer(int index) => hasFullPayload ? ReadPointer(userData, pointersOffset + index * (int)pointerSize, pointerSize) : null;
        string threadName = string.Empty;
        if (hasFullPayload)
        {
            int nameOffset = tailOffset + TailSize;
            int nameBytes = userDataLength - nameOffset;
            if (nameBytes >= 2)
            {
                string raw = Marshal.PtrToStringUni(userData + nameOffset, nameBytes / 2);
                int nulIndex = raw.IndexOf('\0');
                threadName = nulIndex >= 0 ? raw[..nulIndex] : raw;
            }
        }
        return new ThreadStartStopEventInfo
        {
            Timestamp = timestamp, Opcode = opcode, ProcessId = processId, ThreadId = threadId,
            StackBase = ReadOptionalPointer(0), StackLimit = ReadOptionalPointer(1),
            UserStackBase = ReadOptionalPointer(2), UserStackLimit = ReadOptionalPointer(3),
            Affinity = ReadOptionalPointer(4), Win32StartAddr = ReadOptionalPointer(5), TebBase = ReadOptionalPointer(6),
            SubProcessTag = hasFullPayload ? unchecked((uint)Marshal.ReadInt32(userData, tailOffset)) : null,
            BasePriority = hasFullPayload ? Marshal.ReadByte(userData, tailOffset + 4) : null,
            PagePriority = hasFullPayload ? Marshal.ReadByte(userData, tailOffset + 5) : null,
            IoPriority = hasFullPayload ? Marshal.ReadByte(userData, tailOffset + 6) : null,
            ThreadFlags = hasFullPayload ? Marshal.ReadByte(userData, tailOffset + 7) : null,
            Name = threadName,
        };
    }

    private ThreadSetNameEventInfo? ParseThreadSetNamePayload(DateTime timestamp, nint userData, int userDataLength)
    {
        const int FixedHeaderSize = sizeof(uint) + sizeof(uint);
        if (userData == 0 || userDataLength < FixedHeaderSize)
            return null;
        uint processId = unchecked((uint)Marshal.ReadInt32(userData, 0));
        uint threadId = unchecked((uint)Marshal.ReadInt32(userData, 4));
        string name = string.Empty;
        int nameBytes = userDataLength - FixedHeaderSize;
        if (nameBytes >= 2)
        {
            string raw = Marshal.PtrToStringUni(userData + FixedHeaderSize, nameBytes / 2);
            int nulIndex = raw.IndexOf('\0');
            name = nulIndex >= 0 ? raw[..nulIndex] : raw;
        }
        return new ThreadSetNameEventInfo { Timestamp = timestamp, ProcessId = processId, ThreadId = threadId, Name = name };
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly struct CSwitchPayloadRaw
    {
        public readonly uint NewThreadId;
        public readonly uint OldThreadId;
        public readonly sbyte NewThreadPriority;
        public readonly sbyte OldThreadPriority;
        public readonly byte PreviousCState;
        public readonly byte SpareByte;
        public readonly sbyte OldThreadWaitReason;
        public readonly byte WaitModeOrFlags;
        public readonly sbyte OldThreadState;
        public readonly sbyte OldThreadWaitIdealProcessor;
        public readonly uint NewThreadWaitTime;
        public readonly uint Reserved;
    }

    private unsafe CSwitchEventInfo? ParseCSwitchPayload(DateTime timestamp, byte processorNumber, byte version, nint userData, int userDataLength)
    {
        if (userData == 0 || userDataLength < sizeof(CSwitchPayloadRaw))
            return null;
        CSwitchPayloadRaw raw = Unsafe.ReadUnaligned<CSwitchPayloadRaw>((void*)userData);
        int oldThreadWaitMode;
        int? oldThreadBamQosLevel = null;
        int? newThreadBamQosLevel = null;
        if (version >= 4)
        {
            oldThreadWaitMode = raw.WaitModeOrFlags & 0x1;
            oldThreadBamQosLevel = (raw.WaitModeOrFlags >> 1) & 0x7;
            newThreadBamQosLevel = (raw.WaitModeOrFlags >> 4) & 0x7;
        }
        else
        {
            oldThreadWaitMode = unchecked((sbyte)raw.WaitModeOrFlags);
        }
        return new CSwitchEventInfo
        {
            Timestamp = timestamp, ProcessorNumber = processorNumber,
            NewThreadId = raw.NewThreadId, OldThreadId = raw.OldThreadId,
            NewThreadPriority = raw.NewThreadPriority, OldThreadPriority = raw.OldThreadPriority,
            PreviousCState = raw.PreviousCState, OldThreadWaitReason = raw.OldThreadWaitReason,
            OldThreadWaitMode = oldThreadWaitMode, OldThreadState = raw.OldThreadState,
            OldThreadWaitIdealProcessor = raw.OldThreadWaitIdealProcessor,
            NewThreadWaitTime = unchecked((int)raw.NewThreadWaitTime),
            OldThreadBamQosLevel = oldThreadBamQosLevel, NewThreadBamQosLevel = newThreadBamQosLevel,
        };
    }

    private ReadyThreadEventInfo? ParseReadyThreadPayload(DateTime timestamp, byte processorNumber, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        if (userData == 0 || userDataLength < sizeof(uint) + 3)
            return null;
        return new ReadyThreadEventInfo
        {
            Timestamp = timestamp,
            ProcessorNumber = processorNumber,
            ReadiedThreadId = unchecked((uint)Marshal.ReadInt32(userData, 0)),
            AdjustReason = unchecked((sbyte)Marshal.ReadByte(userData, 4)),
            AdjustIncrement = unchecked((sbyte)Marshal.ReadByte(userData, 5)),
            Flags = (ReadyThreadFlags)Marshal.ReadByte(userData, 6),
            ReadyingThreadId = header.ThreadId == uint.MaxValue ? null : header.ThreadId,
            ReadyingProcessId = header.ProcessId == uint.MaxValue ? null : header.ProcessId,
        };
    }
}

public sealed class ThreadInfo
{
    public required uint ThreadId { get; init; }
    public required uint ProcessId { get; init; }
    public required DateTime StartTime { get; init; }
    public DateTime? EndTime { get; set; }
    public IReadOnlyDictionary<string, string> Properties { get; init; } = new Dictionary<string, string>();
}

public readonly record struct ThreadStartStopEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public ulong? StackBase { get; init; }
    public ulong? StackLimit { get; init; }
    public ulong? UserStackBase { get; init; }
    public ulong? UserStackLimit { get; init; }
    public ulong? Affinity { get; init; }
    public ulong? Win32StartAddr { get; init; }
    public ulong? TebBase { get; init; }
    public uint? SubProcessTag { get; init; }
    public int? BasePriority { get; init; }
    public int? PagePriority { get; init; }
    public int? IoPriority { get; init; }
    public int? ThreadFlags { get; init; }

    /// <summary>
    /// 執行緒名稱。實測 dump 原始 payload bytes 後發現：Start/DCStart 事件的固定欄位(至 ThreadFlags 為止)之後，
    /// 其實還帶有一段「Null 結尾的 UTF-16 執行緒名稱字串」，未命名的執行緒也會有僅含 Null 結尾字元的 2 bytes；
    /// 已用同一份 ETL 交叉比對 TraceProcessor 的 IThread.Name 輸出，兩者語意完全一致(如 "Idle Thread"、
    /// ".NET TP Worker"、"CrRendererMain" 等均相符)。
    /// 注意：這裡只反映「執行緒建立當下」的名稱——若執行緒是先建立、之後才呼叫 Win32 SetThreadDescription()
    /// API 命名/改名(常見於 .NET ThreadPool 工作執行緒，建立時未命名、首次執行任務時才設名稱)，
    /// 此欄位仍會是空字串，需另外訂閱 <see cref="EtlFileReader.ThreadSetName"/> 事件才能補上，
    /// 兩者合併後才能完全對應 TraceProcessor 的 IThread.Name(已實測驗證：同時使用兩者，
    /// 與 TraceProcessor 的 Name 不同筆數從 226/7175 降至 0/6386，完全一致)。
    /// </summary>
    public string Name { get; init; }
}

/// <summary>
/// ThreadSetName 事件(對應 SetThreadDescription() API，opcode=72)，用於補上 Start/DCStart 當下尚未設定、
/// 而是事後才透過 SetThreadDescription() 命名的執行緒名稱(詳見 <see cref="EtlFileReader"/> 內
/// ThreadSetNameOpcode 常數的文件註解)。
/// </summary>
public readonly record struct ThreadSetNameEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required string Name { get; init; }
}

public readonly record struct CSwitchEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required byte ProcessorNumber { get; init; }
    public required uint NewThreadId { get; init; }
    public required uint OldThreadId { get; init; }
    public uint? NewProcessId { get; init; }
    public uint? OldProcessId { get; init; }
    public required int NewThreadPriority { get; init; }
    public required int OldThreadPriority { get; init; }
    public required int PreviousCState { get; init; }
    public required int OldThreadWaitReason { get; init; }
    public required int OldThreadWaitMode { get; init; }
    public required int OldThreadState { get; init; }
    public required int OldThreadWaitIdealProcessor { get; init; }
    public required int NewThreadWaitTime { get; init; }

    /// <summary>
    /// BAM QoS(Bandwidth Allocation Manager Quality of Service)3-bit 原始值(0-7),解碼自
    /// WMI_CONTEXTSWAP.Flags(offset 0x0D),對應舊執行緒(Old Thread)。僅在 CSwitch 事件 Version 4 以上
    /// (Windows 10 1709+)才有值;Version &lt; 4 一律為 null,因為該版本不含此欄位,offset 0x0D 整個位元組
    /// 就是 <see cref="OldThreadWaitMode"/>。
    /// </summary>
    public int? OldThreadBamQosLevel { get; init; }

    /// <summary>
    /// 同 <see cref="OldThreadBamQosLevel"/>,但對應新排程執行緒(New Thread),對應 WPA「CPU Usage (Precise)」/
    /// 「Process Activity Summary」報表中依 New Thread BamQoSLevel 分組的欄位。
    /// </summary>
    public int? NewThreadBamQosLevel { get; init; }
}

/// <summary>ReadyThread 旗標(Thread provider opcode 50 的 Flag 欄位)。</summary>
[Flags]
public enum ReadyThreadFlags : byte
{
    None = 0,
    /// <summary>由 DPC/ISR 喚醒;此時事件標頭的執行緒只是被中斷的執行緒,不是真正的喚醒者。</summary>
    ReadiedFromDpc = 0x1,
    KernelStackSwappedOut = 0x2,
    ProcessSwappedOut = 0x4,
}

/// <summary>
/// Thread provider opcode 50(ReadyThread,需 EVENT_TRACE_FLAG_DISPATCHER):某執行緒從等待轉為可執行(Ready)。
/// 搭配 CSwitch 可拆出「等待事件」與「等待 CPU(排程延遲)」兩段時間,並得知是誰喚醒了它。
/// </summary>
public readonly record struct ReadyThreadEventInfo
{
    public required DateTime Timestamp { get; init; }
    /// <summary>執行喚醒動作的處理器。</summary>
    public required byte ProcessorNumber { get; init; }
    /// <summary>被喚醒(轉為 Ready)的執行緒。</summary>
    public required uint ReadiedThreadId { get; init; }
    /// <summary>喚醒者執行緒(事件標頭);未記錄時為 null。<see cref="ReadyThreadFlags.ReadiedFromDpc"/> 時是被中斷的執行緒。</summary>
    public uint? ReadyingThreadId { get; init; }
    /// <summary>喚醒者行程(事件標頭);未記錄時為 null。</summary>
    public uint? ReadyingProcessId { get; init; }
    public required sbyte AdjustReason { get; init; }
    public required sbyte AdjustIncrement { get; init; }
    public required ReadyThreadFlags Flags { get; init; }
}

public sealed partial class EtlReadResult
{
    public List<ThreadInfo> Threads { get; } = [];
    public List<CSwitchEventInfo> CSwitchEvents { get; } = [];
}
