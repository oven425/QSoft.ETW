using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace QSoft.ETW;

public sealed partial class EtlFileReader
{
    unsafe partial void HookMemory(DateTime timestamp, EVENT_RECORD* record, ref bool handled)
    {
        if (record->EventHeader.ProviderId == s_kernelMemoryProviderId)
            DispatchKernelMemory(timestamp, record);
        else if (record->EventHeader.ProviderId == s_pageFaultProviderId)
            DispatchHardFault(timestamp, record);
        else
            return;
        handled = true;
    }

    private const byte HardFaultOpcode = 32;

    public delegate void HardFaultEventHandler(in HardFaultEventInfo data);
    /// <summary>需從磁碟讀回分頁的缺頁;擷取需 EVENT_TRACE_FLAG_MEMORY_HARD_FAULTS。</summary>
    public event HardFaultEventHandler? HardFault;

    /// <summary>
    /// 對應 TraceProcessor 的 trace.UseMemoryUtilizationData():Microsoft-Windows-Kernel-Memory 提供者
    /// Event Id=1 Version=1(MemInfo)系統記憶體用量快照,須以 <see cref="TraceSessionBuilder.KernelMemoryProviderGuid"/>
    /// 搭配 <see cref="TraceSessionBuilder.KernelMemoryMemInfoKeyword"/> 關鍵字擷取才會觸發。
    /// </summary>
    public delegate void MemoryUtilizationEventHandler(in MemoryUtilizationEventInfo data);
    public event MemoryUtilizationEventHandler? MemoryUtilization;

    /// <summary>
    /// Microsoft-Windows-Kernel-Memory Event Id=2(MemInfoWS):所有行程的工作集/認可大小快照,
    /// 需以 <see cref="TraceSessionBuilder.KernelMemoryProviderGuid"/> 搭配 MEMINFO_EX 關鍵字(0x40)擷取。
    /// </summary>
    public delegate void MemoryWorkingSetSnapshotEventHandler(in MemoryWorkingSetSnapshotEventInfo data);
    public event MemoryWorkingSetSnapshotEventHandler? MemoryWorkingSetSnapshot;

    private unsafe void DispatchKernelMemory(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
    {
        if (MemoryUtilization is not null &&
            eventRecordPtr->EventHeader.EventDescriptor.Id == 1 &&
            eventRecordPtr->EventHeader.EventDescriptor.Version == 1)
        {
            CachedSchema? memorySchema = GetOrAddCachedSchema(eventRecordPtr);
            if (memorySchema is not null)
            {
                MemoryUtilizationEventInfo memoryEvent = ParseMemoryUtilizationPayload(timestamp, eventRecordPtr, memorySchema);
                MemoryUtilization(in memoryEvent);
            }
        }
        else if (MemoryWorkingSetSnapshot is not null && eventRecordPtr->EventHeader.EventDescriptor.Id == 2)
        {
            MemoryWorkingSetSnapshotEventInfo? wsEvent = ParseMemInfoWsPayload(timestamp, eventRecordPtr);
            if (wsEvent is { } wsEventValue)
                MemoryWorkingSetSnapshot(in wsEventValue);
        }
    }

    private unsafe void DispatchHardFault(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
    {
        if (HardFault is not null &&
            eventRecordPtr->EventHeader.EventDescriptor.Opcode == HardFaultOpcode &&
            ParseHardFaultPayload(timestamp, eventRecordPtr->BufferContext.ProcessorNumber, in eventRecordPtr->EventHeader,
                eventRecordPtr->UserData, eventRecordPtr->UserDataLength) is { } hardFault)
        {
            HardFault(in hardFault);
        }
    }

    private static unsafe MemoryUtilizationEventInfo ParseMemoryUtilizationPayload(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        byte priorityLevels = GetRawProperty<byte>(eventRecordPtr, "PriorityLevels", schema);
        uint levelCount = priorityLevels > 0 ? priorityLevels : 8u;

        long[] standby = new long[levelCount];
        long[] repurposed = new long[levelCount];
        for (uint i = 0; i < levelCount; i++)
        {
            standby[i] = unchecked((long)GetRawPointerPropertyElement(eventRecordPtr, "StandbyPageCounts", i, schema));
            repurposed[i] = unchecked((long)GetRawPointerPropertyElement(eventRecordPtr, "RepurposedPageCounts", i, schema));
        }

        return new MemoryUtilizationEventInfo
        {
            Timestamp = timestamp,
            PriorityLevels = priorityLevels,
            ZeroPageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "ZeroPageCount", schema)),
            FreePageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "FreePageCount", schema)),
            ModifiedPageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "ModifiedPageCount", schema)),
            ModifiedNoWritePageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "ModifiedNoWritePageCount", schema)),
            BadPageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "BadPageCount", schema)),
            StandbyPriorityPageCounts = standby,
            RepurposedPriorityPageCounts = repurposed,
            ModifiedPageFilePageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "ModifiedPageCountPageFile", schema)),
            PagedPoolPageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "PagedPoolPageCount", schema)),
            NonPagedPoolPageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "NonPagedPoolPageCount", schema)),
            MdlPageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "MdlPageCount", schema)),
            CommitPageCount = unchecked((long)GetRawPointerProperty(eventRecordPtr, "CommitPageCount", schema)),
        };
    }

    private unsafe MemoryWorkingSetSnapshotEventInfo? ParseMemInfoWsPayload(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
    {
        // 依 manifest 的 WSCommitInfo 結構(緊密排列):UInt32 ProcessID + N 個 Pointer;
        // Version 0 = 4 個(WS/Commit/VirtualSize/PrivateWS),Version 1 = 7 個,Version 2 = 8 個。
        byte version = eventRecordPtr->EventHeader.EventDescriptor.Version;
        int pointerCount = version switch { 0 => 4, 1 => 7, _ => 8 };
        int pointerSize = (int)GetPointerSize(in eventRecordPtr->EventHeader);
        int entrySize = 4 + pointerCount * pointerSize;
        var data = new ReadOnlySpan<byte>((void*)eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
        if (data.Length < 4)
        {
            return null;
        }

        uint count = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (count > (uint)((data.Length - 4) / entrySize))
        {
            return null;
        }

        var entries = new ProcessWorkingSetEntry[count];
        int offset = 4;
        for (int i = 0; i < entries.Length; i++, offset += entrySize)
        {
            ReadOnlySpan<byte> e = data.Slice(offset, entrySize);
            entries[i] = new ProcessWorkingSetEntry
            {
                ProcessId = BinaryPrimitives.ReadUInt32LittleEndian(e),
                WorkingSetPageCount = ReadPointer(e, 0),
                CommitPageCount = ReadPointer(e, 1),
                VirtualSizePageCount = ReadPointer(e, 2),
                PrivateWorkingSetPageCount = ReadPointer(e, 3),
            };
        }

        return new MemoryWorkingSetSnapshotEventInfo { Timestamp = timestamp, Version = version, Processes = entries };

        long ReadPointer(ReadOnlySpan<byte> entry, int index)
        {
            ReadOnlySpan<byte> slice = entry.Slice(4 + index * pointerSize, pointerSize);
            return pointerSize == 8
                ? unchecked((long)BinaryPrimitives.ReadUInt64LittleEndian(slice))
                : BinaryPrimitives.ReadUInt32LittleEndian(slice);
        }
    }

    private HardFaultEventInfo? ParseHardFaultPayload(DateTime timestamp, byte processorNumber, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        // InitialTime(uint64), ReadOffset(uint64), VirtualAddress(ptr), FileObject(ptr), TThreadId(uint32), ByteCount(uint32)
        uint pointerSize = GetPointerSize(in header);
        int pointersOffset = sizeof(ulong) * 2;
        int threadOffset = pointersOffset + (int)pointerSize * 2;
        if (userData == 0 || userDataLength < threadOffset + sizeof(uint) * 2)
        {
            return null;
        }

        long initialTimeRaw = Marshal.ReadInt64(userData, 0);
        return new HardFaultEventInfo
        {
            Timestamp = timestamp,
            InitialTimestamp = ConvertRawTimestamp(initialTimeRaw),
            ProcessorNumber = processorNumber,
            ReadOffset = unchecked((ulong)Marshal.ReadInt64(userData, sizeof(ulong))),
            VirtualAddress = ReadPointer(userData, pointersOffset, pointerSize),
            FileObject = ReadPointer(userData, pointersOffset + (int)pointerSize, pointerSize),
            ThreadId = unchecked((uint)Marshal.ReadInt32(userData, threadOffset)),
            ByteCount = unchecked((uint)Marshal.ReadInt32(userData, threadOffset + sizeof(uint))),
            ElapsedTimeMSec = ComputeElapsedTimeMSec(initialTimeRaw, header.TimeStamp),
        };
    }
}

/// <summary>
/// 單一次系統記憶體用量快照,對應 TraceProcessor 的 IMemoryUtilizationSnapshot。由
/// <see cref="EtlReaderPlugins.MemoryUtilizationDataSourceExtensions.UseMemoryUtilizationData"/> 建立。
/// 來源為 Microsoft-Windows-Kernel-Memory 提供者(<see cref="TraceSessionBuilder.KernelMemoryProviderGuid"/>)
/// Event Id=1 Version=1(MemInfo),須以該 GUID 搭配 <see cref="TraceSessionBuilder.KernelMemoryMemInfoKeyword"/>
/// 關鍵字擷取才會有此事件——與 <see cref="TraceSessionBuilder.SystemMemoryProviderGuid"/>(System Memory
/// Provider,僅是啟用用的控制平面 GUID,依官方文件其輸出事件不會標示為該 GUID)是兩個不同的提供者,
/// 已透過實際擷取驗證(啟用 SystemMemoryProviderGuid 並不會產生本事件)。
///
/// 所有 XxxPageCount 皆為「4KB 分頁數」,乘上 <see cref="PageSizeBytes"/> 即為位元組數,對應 TraceProcessor
/// DataSize 型別欄位的位元組語意。欄位名稱、型別、陣列長度(PriorityLevels)均已用本機實際擷取
/// (TdhGetPropertySize/TdhGetProperty)驗證,UserDataLength 209 bytes = 1(PriorityLevels)+5×8(單一分頁數
/// 欄位)+8×8(StandbyPriorityPageCounts)+8×8(RepurposedPriorityPageCounts)+5×8(其餘單一分頁數欄位)。
///
/// <see cref="RepurposedPriorityPageCounts"/> 是 MemInfo 事件中的單調累計計數器；
/// <see cref="RepurposedSubListPageCounts"/> 則是相鄰快照的逐優先權差值，第一筆為 0，
/// 對應 TraceProcessor 的 RepurposedSubListSizes。<see cref="InUsePageCount"/> 由 ETL 的
/// SystemConfig CPU 事件 MemSize 總頁數扣除 Zero/Free/Modified/ModifiedNoWrite/Bad/Standby 清單計算。
/// </summary>
public sealed class MemoryUtilizationEventInfo
{
    public const long PageSizeBytes = 4096;

    public required DateTime Timestamp { get; init; }

    public required byte PriorityLevels { get; init; }

    public long ZeroPageCount { get; init; }
    public long FreePageCount { get; init; }
    public long ModifiedPageCount { get; init; }
    public long ModifiedNoWritePageCount { get; init; }
    public long BadPageCount { get; init; }

    public IReadOnlyList<long> StandbyPriorityPageCounts { get; init; } = [];

    public IReadOnlyList<long> RepurposedPriorityPageCounts { get; init; } = [];

    public long ModifiedPageFilePageCount { get; init; }
    public long PagedPoolPageCount { get; init; }
    public long NonPagedPoolPageCount { get; init; }
    public long MdlPageCount { get; init; }
    public long CommitPageCount { get; init; }

    /// <summary>對應 TraceProcessor InUseListSize 的分頁數。</summary>
    public long InUsePageCount { get; internal set; }

    public long StandbyTotalPageCount => Sum(StandbyPriorityPageCounts);

    /// <summary>優先權 0 到 5 的 standby 分頁總數，對應 NonSuperfetchStandbyListSize。</summary>
    public long NonSuperfetchStandbyPageCount => Sum(StandbyPriorityPageCounts.Take(6));

    /// <summary>各優先權自上一筆快照後增加的 repurposed 分頁數，第一筆全部為 0。</summary>
    public IReadOnlyList<long> RepurposedSubListPageCounts { get; internal set; } = [];

    /// <summary>所有 <see cref="RepurposedSubListPageCounts"/> 的總和。</summary>
    public long RepurposedTotalPageCount => Sum(RepurposedSubListPageCounts);

    private static long Sum(IEnumerable<long> values)
    {
        long total = 0;
        foreach (long value in values)
        {
            total += value;
        }

        return total;
    }
}

/// <summary>MemInfoWS 快照中單一行程的記憶體用量(單位:4KB 分頁)。</summary>
public readonly record struct ProcessWorkingSetEntry
{
    public uint ProcessId { get; init; }
    public long WorkingSetPageCount { get; init; }
    public long CommitPageCount { get; init; }
    public long VirtualSizePageCount { get; init; }
    /// <summary>私用工作集,即工作管理員「記憶體(作用中的私用工作集)」欄位。</summary>
    public long PrivateWorkingSetPageCount { get; init; }
}

/// <summary>Kernel-Memory MemInfoWS(Event Id=2)的一次全行程快照。<see cref="Processes"/> 為新配置陣列,可在回呼後保留。</summary>
public readonly record struct MemoryWorkingSetSnapshotEventInfo
{
    public DateTime Timestamp { get; init; }
    public byte Version { get; init; }
    public IReadOnlyList<ProcessWorkingSetEntry> Processes { get; init; }
}

/// <summary>
/// PageFault provider opcode 32(HardFault,需 EVENT_TRACE_FLAG_MEMORY_HARD_FAULTS):
/// 必須從磁碟讀回分頁的缺頁。<see cref="Timestamp"/> 為完成時間,<see cref="InitialTimestamp"/> 為開始時間。
/// </summary>
public readonly record struct HardFaultEventInfo
{
    public required DateTime Timestamp { get; init; }
    public DateTime? InitialTimestamp { get; init; }
    public required byte ProcessorNumber { get; init; }
    /// <summary>發生缺頁(被阻塞)的執行緒。</summary>
    public required uint ThreadId { get; init; }
    public required ulong ReadOffset { get; init; }
    public required ulong VirtualAddress { get; init; }
    public required ulong FileObject { get; init; }
    public required uint ByteCount { get; init; }
    public double? ElapsedTimeMSec { get; init; }
}
