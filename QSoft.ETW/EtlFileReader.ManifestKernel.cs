namespace QSoft.ETW;

public sealed partial class EtlFileReader
{
    unsafe partial void HookManifest(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record)
        => DispatchCorrelationAndManifest(timestamp, rawTimestamp, record);

    unsafe partial void HookKernelClassic(DateTime timestamp, EVENT_RECORD* record)
        => DispatchKernelClassic(timestamp, record);

    public delegate void KernelClassicEventHandler(in KernelClassicEventInfo data);
    /// <summary>未另有強型別解析器的 NT Kernel Logger 事件，透過 TDH 字串欄位公開，供 SystemCall/ALPC 等深挖使用。</summary>
    public event KernelClassicEventHandler? KernelClassicEvent;

    public delegate void CorrelationEventHandler(in CorrelationEventInfo data);
    /// <summary>ETW ActivityId/RelatedActivityId 可用的原始事件索引。</summary>
    public event CorrelationEventHandler? CorrelationEvent;

    /// <summary>
    /// 以 <see cref="SubscribeManifestEvents"/> 訂閱的 manifest-based provider 事件，欄位以 TDH manifest 解碼（含 struct 成員）。
    /// 不影響同一事件原本的分派（例如 DxgKrnl 事件仍會送到 <see cref="DxgKrnl"/>）。
    /// </summary>
    public delegate void ManifestEventHandler(in ManifestEventInfo data);
    public event ManifestEventHandler? ManifestEvent;

    private readonly Dictionary<Guid, HashSet<ushort>?> _manifestSubscriptions = [];

    /// <summary>
    /// 讓 <see cref="ManifestEvent"/> 收到 <paramref name="providerId"/> 的事件；<paramref name="eventIds"/> 為空代表全部事件。
    /// 只解碼訂閱的事件，因此 DxgKrnl 這類大量 provider 請指定 event ID。
    /// </summary>
    public void SubscribeManifestEvents(Guid providerId, params ushort[] eventIds)
    {
        if (eventIds.Length == 0)
        {
            _manifestSubscriptions[providerId] = null;
            return;
        }
        if (!_manifestSubscriptions.TryGetValue(providerId, out HashSet<ushort>? ids))
            _manifestSubscriptions[providerId] = ids = [];
        ids?.UnionWith(eventIds);
    }

    private static unsafe Guid? ReadRelatedActivityId(EVENT_RECORD* eventRecordPtr)
    {
        const ushort RelatedActivityIdExtType = 0x0001;
        if (eventRecordPtr is null || eventRecordPtr->ExtendedDataCount == 0 || eventRecordPtr->ExtendedData == 0)
            return null;
        int itemSize = sizeof(EVENT_HEADER_EXTENDED_DATA_ITEM);
        for (int i = 0; i < eventRecordPtr->ExtendedDataCount; i++)
        {
            var item = (EVENT_HEADER_EXTENDED_DATA_ITEM*)(eventRecordPtr->ExtendedData + i * (nint)itemSize);
            if (item->ExtType != RelatedActivityIdExtType || item->DataSize < 16 || item->DataPtr == 0)
                continue;
            return *(Guid*)item->DataPtr;
        }
        return null;
    }

    private unsafe void DispatchCorrelationAndManifest(DateTime timestamp, long rawTimestamp, EVENT_RECORD* eventRecordPtr)
    {
        if (CorrelationEvent is not null)
        {
            ref readonly EVENT_HEADER header = ref eventRecordPtr->EventHeader;
            Guid? relatedActivityId = ReadRelatedActivityId(eventRecordPtr);
            if (header.ActivityId != Guid.Empty || relatedActivityId is not null)
            {
                CorrelationEventInfo info = new()
                {
                    Timestamp = timestamp, RawTimestamp = rawTimestamp, ProviderId = header.ProviderId,
                    EventId = header.EventDescriptor.Id, Version = header.EventDescriptor.Version,
                    Opcode = header.EventDescriptor.Opcode, ProcessId = header.ProcessId, ThreadId = header.ThreadId,
                    ActivityId = header.ActivityId, RelatedActivityId = relatedActivityId,
                };
                CorrelationEvent(in info);
            }
        }
        if (ManifestEvent is not null && _manifestSubscriptions.Count > 0 &&
            _manifestSubscriptions.TryGetValue(eventRecordPtr->EventHeader.ProviderId, out HashSet<ushort>? manifestIds) &&
            (manifestIds is null || manifestIds.Contains(eventRecordPtr->EventHeader.EventDescriptor.Id)))
            DispatchManifestEvent(timestamp, rawTimestamp, eventRecordPtr);
    }

    private unsafe void DispatchKernelClassic(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
    {
        if (KernelClassicEvent is null) return;
        byte classicOpcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode;
        bool isAlpc = eventRecordPtr->EventHeader.ProviderId == s_alpcProviderId;
        bool isSystemCall = eventRecordPtr->EventHeader.ProviderId == s_perfInfoProviderId && classicOpcode is 51 or 52;
        if (isAlpc || isSystemCall)
        {
            Dictionary<string, string>? fields = ReadProperties(eventRecordPtr, in eventRecordPtr->EventHeader);
            if (fields is not null)
            {
                KernelClassicEventInfo kernelEvent = new()
                {
                    ProviderId = eventRecordPtr->EventHeader.ProviderId,
                    Timestamp = timestamp,
                    EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
                    Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
                    Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
                    ProcessId = eventRecordPtr->EventHeader.ProcessId,
                    ThreadId = eventRecordPtr->EventHeader.ThreadId,
                    Fields = new Dictionary<string, string>(fields, StringComparer.OrdinalIgnoreCase),
                };
                KernelClassicEvent(in kernelEvent);
            }
        }
    }

    private unsafe void DispatchManifestEvent(DateTime timestamp, long rawTimestamp, EVENT_RECORD* eventRecordPtr)
    {
        ref readonly EVENT_HEADER header = ref eventRecordPtr->EventHeader;
        var key = new SchemaKey(header.ProviderId, header.EventDescriptor.Id, header.EventDescriptor.Version, header.EventDescriptor.Opcode);
        if (!_usbSchemaCache.TryGetValue(key, out UsbEventSchema? schema))
        {
            nint infoPtr = GetOrAddSchema((nint)eventRecordPtr, in header);
            schema = infoPtr == 0 ? null : UsbEventSchema.Create(infoPtr);
            _usbSchemaCache[key] = schema;
        }
        int pointerSize = (int)GetPointerSize(in header);
        ReadOnlySpan<byte> payload = eventRecordPtr->UserData == 0
            ? default : new ReadOnlySpan<byte>((void*)eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
        _usbFields.Clear();
        bool decoded = schema is not null && schema.Decode(payload, pointerSize, _usbFields);
        ManifestEventInfo info = new()
        {
            Timestamp = timestamp, RawTimestamp = rawTimestamp, ProviderId = header.ProviderId,
            ProcessId = header.ProcessId, ThreadId = header.ThreadId, EventId = header.EventDescriptor.Id,
            Version = header.EventDescriptor.Version, Opcode = header.EventDescriptor.Opcode,
            Level = header.EventDescriptor.Level, Task = header.EventDescriptor.Task, Keyword = header.EventDescriptor.Keyword,
            TaskName = schema?.TaskName ?? string.Empty, OpcodeName = schema?.OpcodeName ?? string.Empty,
            IsFullyDecoded = decoded, Fields = _usbFields, Payload = payload,
        };
        ManifestEvent!(in info);
        _usbFields.Clear();
    }
}

public readonly record struct KernelClassicEventInfo
{
    public required Guid ProviderId { get; init; }
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required IReadOnlyDictionary<string, string> Fields { get; init; }
}

/// <summary>包含 ETW Activity correlation metadata 的事件索引；只發送至少有一個非空 Activity ID 的事件。</summary>
public readonly record struct CorrelationEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required long RawTimestamp { get; init; }
    public required Guid ProviderId { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required Guid ActivityId { get; init; }
    public Guid? RelatedActivityId { get; init; }
}

/// <summary>
/// 以 <see cref="EtlFileReader.SubscribeManifestEvents"/> 訂閱的 manifest-based provider 單筆事件，由 <see cref="EtlFileReader.ManifestEvent"/> 提供。
/// <see cref="Fields"/> 的命名規則與 <see cref="UsbEventFields"/> 相同；<see cref="Fields"/> 與 <see cref="Payload"/> 只在回呼期間有效。
/// </summary>
public readonly ref struct ManifestEventInfo
{
    public required DateTime Timestamp { get; init; }

    /// <summary>ETL 原始時間戳，可用於同一份 ETL 內的精確排序。</summary>
    public required long RawTimestamp { get; init; }

    public required Guid ProviderId { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required byte Level { get; init; }
    public required ushort Task { get; init; }
    public required ulong Keyword { get; init; }

    /// <summary>manifest 的 task 顯示名稱（會依系統語系在地化），只適合顯示；判斷事件種類請用 <see cref="EventId"/>。</summary>
    public required string TaskName { get; init; }

    public required string OpcodeName { get; init; }

    /// <summary>為 <see langword="false"/> 代表 manifest 無法解析，或 payload 與 manifest 不符而只解出部分欄位。</summary>
    public required bool IsFullyDecoded { get; init; }

    public required UsbEventFields Fields { get; init; }
    public required ReadOnlySpan<byte> Payload { get; init; }
}
