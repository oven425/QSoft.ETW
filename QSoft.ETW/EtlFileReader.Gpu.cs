using System.Buffers.Binary;

namespace QSoft.ETW;

/// <summary>DxgKrnl 原始事件標頭，時間戳及識別資訊與 DxgKrnl 回呼一致。</summary>
public readonly record struct GpuEventHeader(DateTime Timestamp, long RawTimestamp, uint ProcessId, uint ThreadId,
    byte ProcessorNumber, ushort EventId, byte Version, byte Opcode, byte Level, ushort Task, ulong Keyword, int PointerSize);

/// <summary>GPU 解碼事件；不支援或截斷的 payload 以 <see cref="GpuUnparsedEvent"/> 表示。</summary>
public interface IGpuEvent { GpuEventHeader Header { get; } }
public readonly record struct GpuUnparsedEvent(GpuEventHeader Header) : IGpuEvent;
public readonly record struct GpuAdapterPointerEvent(GpuEventHeader Header, ulong Adapter) : IGpuEvent;
public readonly record struct GpuDmaSubmitEvent(GpuEventHeader Header, ulong Context, uint PacketType, ulong SubmissionId, uint QueueSequence) : IGpuEvent;
public readonly record struct GpuDmaIsrEvent(GpuEventHeader Header, ulong Context, ulong CompletionId, uint InterruptType) : IGpuEvent;
public readonly record struct GpuQueueSubmitEvent(GpuEventHeader Header, ulong Context, uint PacketType, uint SubmitSequence, bool Present) : IGpuEvent;
public readonly record struct GpuDeviceEvent(GpuEventHeader Header, ulong Process, ulong Adapter, ulong Device, ulong DxgProcess) : IGpuEvent;
public readonly record struct GpuContextEvent(GpuEventHeader Header, ulong Device, uint NodeOrdinal, uint EngineAffinity, ulong Context, ulong ContextHandle) : IGpuEvent;
public readonly record struct GpuAssociateEvent(GpuEventHeader Header, ulong DxgObject, ulong SchedulerObject, ulong KmdHandle, ulong OsHandle) : IGpuEvent;
public readonly record struct GpuProcessEvent(GpuEventHeader Header, ulong DxgProcess, ulong ProcessId) : IGpuEvent;
public readonly record struct GpuAdapterEvent(GpuEventHeader Header, ulong Adapter, uint NumberOfLinksInChain, uint BusType, uint VendorId, uint DeviceId, uint SubVendorId, uint SubSystemId, uint RevisionId, long Luid) : IGpuEvent;
public sealed record GpuNodeEvent(GpuEventHeader Header, ulong Adapter, uint NodeOrdinal, uint EngineType, string FriendlyName) : IGpuEvent;
public readonly record struct GpuSegmentEvent(GpuEventHeader Header, uint SegmentId, ulong Adapter, ulong BaseAddress, ulong CpuTranslatedAddress, ulong Size, uint NumberOfBanks, uint Flags, ulong CommitLimit, ulong SystemMemoryEndAddress, byte Group) : IGpuEvent;
public readonly record struct GpuResidencyEvent(GpuEventHeader Header, ulong Adapter, uint SegmentId, ulong Bytes) : IGpuEvent;
public readonly record struct GpuUsageEvent(GpuEventHeader Header, ulong NewUsage, ulong OldUsage, ulong Adapter, uint ProcessId, ushort PhysicalAdapterIndex, byte Group) : IGpuEvent;
public readonly record struct GpuPerformanceEvent(GpuEventHeader Header, long Luid, uint PhysicalAdapterIndex, ulong MemoryFrequency, ulong Power, ulong Temperature, ulong FanRpm, uint EngineOrdinal, ulong EngineFrequency, uint EngineVoltage, ulong EngineLatency, ulong DdiElapsed) : IGpuEvent;
/// <summary>DxgKrnl TDR 引擎逾時（540 v0）。Adapter 為追蹤期間的內部指標。</summary>
public readonly record struct GpuTdrEngineTimeoutEvent(GpuEventHeader Header, ulong Adapter, uint NodeOrdinal, uint EngineOrdinal, ulong LastHwCompletedFenceId, ulong LastHwSubmittedFenceId, uint NumberOfPendingSuspendRequests, uint NumberOfReadyInteractiveHwQueues) : IGpuEvent;
/// <summary>DxgKrnl TDR VSync 逾時（541 v0）。Adapter 為追蹤期間的內部指標。</summary>
public readonly record struct GpuTdrVSyncTimeoutEvent(GpuEventHeader Header, ulong Adapter, uint VidPnSourceId, uint LayerIndex, ulong PresentId) : IGpuEvent;
/// <summary>DxgKrnl TDR dump 擷取開始（547 v0）；Flags 為原始值。</summary>
public readonly record struct GpuTdrCaptureDumpStartEvent(GpuEventHeader Header, ulong Adapter, uint Flags) : IGpuEvent;
/// <summary>DxgKrnl TDR dump 擷取結束（548 v0）；Flags 和 Status 為原始值。</summary>
public readonly record struct GpuTdrCaptureDumpFinishEvent(GpuEventHeader Header, ulong Adapter, uint Flags, uint Status) : IGpuEvent;

public sealed partial class EtlFileReader
{
    unsafe partial void HookGpu(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled)
    {
        if (record->EventHeader.ProviderId != ReaderProviderIds.DxgKrnl) return;
        if (DxgKrnl is not null) DispatchDxgKrnlEvent(timestamp, rawTimestamp, record);
        handled = true;
    }

    /// <summary>
    /// Microsoft-Windows-DxgKrnl(GPU / WDDM)的原始事件：DMA packet、Queue packet、Adapter / Node / Segment、
    /// Device / Context、GPU 記憶體用量、GPU 效能資料…。<see cref="DxgKrnlEventInfo.Payload"/> 只在回呼期間有效。
    /// 沒有訂閱者時，DxgKrnl 事件會在建立 TDH schema 之前就被略過，不增加額外成本。
    /// </summary>
    public delegate void DxgKrnlEventHandler(in DxgKrnlEventInfo data);
    public event DxgKrnlEventHandler? DxgKrnl;

    private unsafe void DispatchDxgKrnlEvent(DateTime timestamp, long rawTimestamp, EVENT_RECORD* eventRecordPtr)
    {
        ref readonly EVENT_HEADER header = ref eventRecordPtr->EventHeader;
        DxgKrnlEventInfo info = new()
        {
            Timestamp = timestamp,
            RawTimestamp = rawTimestamp,
            ProcessId = header.ProcessId,
            ThreadId = header.ThreadId,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = header.EventDescriptor.Id,
            Version = header.EventDescriptor.Version,
            Opcode = header.EventDescriptor.Opcode,
            Level = header.EventDescriptor.Level,
            Task = header.EventDescriptor.Task,
            Keyword = header.EventDescriptor.Keyword,
            PointerSize = (int)GetPointerSize(in header),
            Payload = eventRecordPtr->UserData == 0
                ? default
                : new ReadOnlySpan<byte>((void*)eventRecordPtr->UserData, eventRecordPtr->UserDataLength),
        };

        DxgKrnl!(in info);
    }

    private readonly object _gpuEventLock = new();
    private readonly List<(Action<IGpuEvent> Callback, DxgKrnlEventHandler Bridge)> _gpuHandlers = [];

    /// <summary>
    /// 解碼 collector 支援的 DxgKrnl payload；未知或截斷事件仍以標頭回報。
    /// 僅在有訂閱者時解碼；與原始 DxgKrnl 回呼一樣同步執行。
    /// 不推測不同版本的額外欄位，採用既有 GPU collector 的版面及截斷行為。
    /// </summary>
    public event Action<IGpuEvent> GpuEvent
    {
        add
        {
            if (value is null) return;
            lock (_gpuEventLock)
            {
                foreach (Action<IGpuEvent> callback in value.GetInvocationList())
                {
                    void Bridge(in DxgKrnlEventInfo e) => callback(DecodeGpuEvent(in e));
                    DxgKrnlEventHandler bridge = Bridge;
                    _gpuHandlers.Add((callback, bridge));
                    DxgKrnl += bridge;
                }
            }
        }
        remove
        {
            if (value is null) return;
            Delegate[] callbacks = value.GetInvocationList();
            lock (_gpuEventLock)
            {
                for (int i = _gpuHandlers.Count - callbacks.Length; i >= 0; i--)
                {
                    int j = 0;
                    while (j < callbacks.Length && _gpuHandlers[i + j].Callback == (Action<IGpuEvent>)callbacks[j]) j++;
                    if (j != callbacks.Length) continue;
                    for (j = callbacks.Length - 1; j >= 0; j--)
                    {
                        DxgKrnl -= _gpuHandlers[i + j].Bridge;
                        _gpuHandlers.RemoveAt(i + j);
                    }
                    break;
                }
            }
        }
    }

    /// <summary>依現有 collector 版面解碼原始事件，不支援或截斷時回傳標頭事件。</summary>
    public static IGpuEvent DecodeGpuEvent(in DxgKrnlEventInfo e)
    {
        var h = new GpuEventHeader(e.Timestamp, e.RawTimestamp, e.ProcessId, e.ThreadId, e.ProcessorNumber,
            e.EventId, e.Version, e.Opcode, e.Level, e.Task, e.Keyword, e.PointerSize);
        var r = new GpuPayloadReader(e.Payload, e.PointerSize);
        IGpuEvent result;
        switch (e.EventId)
        {
            case 17: case 23: case 116: case 259:
                result = new GpuAdapterPointerEvent(h, r.ReadPointer()); break;
            case 24: case 25: case 26:
                r.ReadPointer(); result = new GpuAdapterPointerEvent(h, r.ReadPointer()); break;
            case 175:
            {
                ulong context = r.ReadPointer(); r.ReadPointer(); uint type = r.ReadUInt32();
                result = new GpuDmaSubmitEvent(h, context, type, r.ReadUInt64(), r.ReadUInt32()); break;
            }
            case 177:
            {
                ulong context = r.ReadPointer(); r.ReadUInt32(); ulong completion = r.ReadUInt64(); r.ReadUInt32();
                result = new GpuDmaIsrEvent(h, context, completion, r.ReadUInt32()); break;
            }
            case 178:
            {
                ulong context = r.ReadPointer(); uint type = r.ReadUInt32(); uint sequence = r.ReadUInt32();
                r.ReadUInt64(); r.ReadUInt32(); r.ReadUInt32();
                result = new GpuQueueSubmitEvent(h, context, type, sequence, r.ReadUInt32() != 0); break;
            }
            case 27: case 28: case 29:
            {
                ulong process = r.ReadPointer(); ulong adapter = r.ReadPointer(); r.ReadUInt32(); ulong device = r.ReadPointer();
                if (r.Overrun) return new GpuUnparsedEvent(h);
                r.ReadUInt32(); r.ReadUInt32(); r.ReadUInt32(); ulong dxgProcess = r.ReadPointer();
                // The old collector accepts a truncated optional suffix as DxgProcess=0.
                return new GpuDeviceEvent(h, process, adapter, device, r.Overrun ? 0 : dxgProcess);
            }
            case 30: case 31: case 32:
            {
                ulong device = r.ReadPointer(); uint node = r.ReadUInt32(); uint affinity = r.ReadUInt32();
                for (int i = 0; i < 6; i++) r.ReadUInt32();
                result = new GpuContextEvent(h, device, node, affinity, r.ReadPointer(), r.ReadPointer()); break;
            }
            case 433:
                result = new GpuAssociateEvent(h, r.ReadPointer(), r.ReadPointer(), r.ReadPointer(), r.ReadPointer()); break;
            case 471: case 491:
                result = new GpuProcessEvent(h, r.ReadPointer(), r.ReadPointer()); break;
            case 110:
            {
                ulong adapter = r.ReadPointer(); uint size = r.ReadUInt32(); r.Skip(size); r.ReadUInt32();
                uint links = r.ReadUInt32(); r.ReadUInt32();
                result = new GpuAdapterEvent(h, adapter, links, r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(),
                    r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt32(), (long)r.ReadUInt64()); break;
            }
            case 250:
                result = new GpuNodeEvent(h, r.ReadPointer(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUnicodeString()); break;
            case 78:
                result = new GpuSegmentEvent(h, r.ReadUInt32(), r.ReadPointer(), r.ReadUInt64(), r.ReadUInt64(),
                    r.ReadUInt64(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt64(), r.ReadPointer(), r.ReadByte()); break;
            case 274:
                result = new GpuResidencyEvent(h, r.ReadPointer(), r.ReadUInt32(), r.ReadUInt64()); break;
            case 367:
                result = new GpuUsageEvent(h, r.ReadUInt64(), r.ReadUInt64(), r.ReadPointer(), r.ReadUInt32(), r.ReadUInt16(), r.ReadByte()); break;
            case 509:
                result = new GpuPerformanceEvent(h, (long)r.ReadUInt64(), r.ReadUInt32(), r.ReadUInt64(), r.ReadUInt64(),
                    r.ReadUInt64(), r.ReadUInt64(), r.ReadUInt32(), r.ReadUInt64(), r.ReadUInt32(), r.ReadUInt64(), r.ReadUInt64()); break;
            case 540 when e.Version == 0 && e.Opcode == 0 && e.PointerSize is 4 or 8:
                result = new GpuTdrEngineTimeoutEvent(h, r.ReadPointer(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt64(), r.ReadUInt64(), r.ReadUInt32(), r.ReadUInt32()); break;
            case 541 when e.Version == 0 && e.Opcode == 0 && e.PointerSize is 4 or 8:
                result = new GpuTdrVSyncTimeoutEvent(h, r.ReadPointer(), r.ReadUInt32(), r.ReadUInt32(), r.ReadUInt64()); break;
            case 547 when e.Version == 0 && e.Opcode == 0 && e.PointerSize is 4 or 8:
                result = new GpuTdrCaptureDumpStartEvent(h, r.ReadPointer(), r.ReadUInt32()); break;
            case 548 when e.Version == 0 && e.Opcode == 0 && e.PointerSize is 4 or 8:
                result = new GpuTdrCaptureDumpFinishEvent(h, r.ReadPointer(), r.ReadUInt32(), r.ReadUInt32()); break;
            default:
                return new GpuUnparsedEvent(h);
        }
        return r.Overrun ? new GpuUnparsedEvent(h) : result;
    }

    private ref struct GpuPayloadReader(ReadOnlySpan<byte> data, int pointerSize)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private readonly int _pointerSize = pointerSize;
        private int _position;
        public bool Overrun { get; private set; }
        private bool Ensure(long count)
        {
            if (Overrun || count < 0 || _position + count > _data.Length) { Overrun = true; return false; }
            return true;
        }
        public byte ReadByte() => Ensure(1) ? _data[_position++] : (byte)0;
        public ushort ReadUInt16() { if (!Ensure(2)) return 0; ushort v = BinaryPrimitives.ReadUInt16LittleEndian(_data[_position..]); _position += 2; return v; }
        public uint ReadUInt32() { if (!Ensure(4)) return 0; uint v = BinaryPrimitives.ReadUInt32LittleEndian(_data[_position..]); _position += 4; return v; }
        public ulong ReadUInt64() { if (!Ensure(8)) return 0; ulong v = BinaryPrimitives.ReadUInt64LittleEndian(_data[_position..]); _position += 8; return v; }
        public ulong ReadPointer() => _pointerSize == 4 ? ReadUInt32() : ReadUInt64();
        public void Skip(long count) { if (Ensure(count)) _position += (int)count; }
        public string ReadUnicodeString()
        {
            if (Overrun) return string.Empty;
            ReadOnlySpan<byte> rest = _data[_position..];
            int length = 0;
            while (length + 1 < rest.Length && (rest[length] != 0 || rest[length + 1] != 0)) length += 2;
            string text = System.Text.Encoding.Unicode.GetString(rest[..length]);
            _position += Math.Min(length + 2, rest.Length);
            return text;
        }
    }
}

/// <summary>
/// Microsoft-Windows-DxgKrnl(GPU / WDDM)的單筆原始事件，由 <see cref="EtlFileReader.DxgKrnl"/> 提供。
/// <see cref="Payload"/> 直接指向 ETW 緩衝區，只在回呼期間有效，需要的欄位請在回呼內複製出來。
/// 欄位版面請見 provider manifest（Windows SDK 內 GPUView\LDDMCore.man）。
/// </summary>
public readonly ref struct DxgKrnlEventInfo
{
    public required DateTime Timestamp { get; init; }

    /// <summary>ETL 的原始時間戳（QPC 為計數值）。同一份 ETL 內可用來做精確排序，不受 DateTime 換算影響。</summary>
    public required long RawTimestamp { get; init; }

    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required byte Level { get; init; }
    public required ushort Task { get; init; }
    public required ulong Keyword { get; init; }

    /// <summary>事件內 Pointer 欄位的大小（位元組，4 或 8）。</summary>
    public required int PointerSize { get; init; }

    public required ReadOnlySpan<byte> Payload { get; init; }
}
