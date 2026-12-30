namespace QSoft.ETW;

/// <summary>依 Audio provider 的 Event ID 分類；不是推測的音訊播放狀態。</summary>
public enum AudioEventKind
{
    Other,
    GlitchThreshold,
    GlitchCount,
    StreamFormat,
    StreamSoundLevel,
    StreamSuspension,
    StreamMode,
    StreamCategory,
    Glitch,
    Device,
    PumpDeadline,
    PumpPositionCorrection,
    PumpWorkDuration,
    EngineGlitch,
    EngineEndpoint,
    StreamStart,
    StreamStop,
}

/// <summary>
/// Microsoft-Windows-Audio 事件。Fields 和 Payload 僅在回呼期間有效；需保存時應複製。
/// IsFullyDecoded 為 false 時，欄位可能不完整；即使為 true，事件也未必包含所有強型別屬性。
/// </summary>
public readonly ref struct AudioEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required long RawTimestamp { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required byte Level { get; init; }
    public required ushort Task { get; init; }
    public required ulong Keyword { get; init; }
    public required int PointerSize { get; init; }
    public required AudioEventKind Kind { get; init; }
    public required bool IsFullyDecoded { get; init; }
    public required AudioEventFields Fields { get; init; }
    public required ReadOnlySpan<byte> Payload { get; init; }
}

/// <summary>
/// Audio manifest 的欄位。屬性對應原始名稱及型別；缺失、解碼失敗或型別不符時為 null。
/// Raw 包含所有解碼成功的欄位，含未列出的其他 Audio 事件欄位；僅在回呼期間有效。
/// 指標為原始值，不能跨程序解參考；未標明單位的值維持來源單位。
/// </summary>
public sealed record AudioEventFields
{
    internal AudioEventFields(UsbEventFields raw, UsbEventSchema? schema, ushort eventId) { Raw = raw; Schema = schema; EventId = eventId; }
    public UsbEventFields Raw { get; }
    private UsbEventSchema? Schema { get; }
    private ushort EventId { get; }
    private bool HasType(string name, TdhInType type) => Schema?.HasScalarType(name, type) == true;
    private ulong? V(string name, TdhInType type) => HasType(name, type) && Raw.TryGetValue(name, out UsbFieldValue value) && value.Kind == UsbFieldKind.Integer ? value.RawBits : null;
    private ulong? U(string name) => V(name, TdhInType.UInt64);
    private ulong? P(string name) => V(name, TdhInType.Pointer);
    private uint? U32(string name) => V(name, TdhInType.UInt32) is ulong value && value <= uint.MaxValue ? (uint)value : null;
    private long? I(string name) => V(name, TdhInType.Int64) is ulong value ? unchecked((long)value) : null;
    private bool? B(string name) => V(name, TdhInType.Boolean) is ulong value ? value != 0 : null;
    private string? S(string name) => HasType(name, TdhInType.UnicodeString) && Raw.TryGetValue(name, out UsbFieldValue value) && value.Kind == UsbFieldKind.Text ? value.Text : null;

    public uint? AudioDgTerminationCode => U32("dwAudioDgTerminationCode");
    public uint? GlitchCount => U32("dwGlitchCount");
    public ulong? TimeWindowHns => U("hnsTimeWindow");
    public uint? Format => U32("Format");
    public uint? SamplingRate => U32("SamplingRate");
    public bool? AudioSrvStreamResourceType => B("bAudioSrvStreamResourceType");
    public string? AppId => S("AppId");
    public uint? SoundLevel => U32("SoundLevel");
    public bool? IsSuspended => B("bIsSuspended");
    public bool? IsExclusiveModeStream => B("bExclusiveModeStream");
    public bool? IsOffloadStream => B("bOffloadStream");
    /// <summary>事件 payload 的 PID，與事件標頭 ProcessId 不一定相同。</summary>
    public uint? PayloadProcessId => U32("PID");
    public uint? Category => U32("Category");
    public uint? ConversionType => U32("ConverstionType");
    public ulong? Monitor => P("pCMonitor");
    public ulong? FormatConverter => P("pCAudioFormatConvert");
    public ulong? ClientInputEndpoint => P("pCCrossProcessClientInputEndpoint");
    public ulong? ClientOutputEndpoint => P("pCCrossProcessClientOutputEndpoint");
    public ulong? ServerInputEndpoint => P("pCCrossProcessServerInputEndpoint");
    public ulong? ServerOutputEndpoint => P("pCCrossProcessServerOutputEndpoint");
    public ulong? Owner => P("pOwner");
    public ulong? AudioBasePin => P("pCAudioBasePin");
    public ulong? CaptureRealtimePin => P("pCAudioCapturePinRealtimeStreaming");
    public ulong? RenderRealtimePin => P("pCAudioRenderPinRealtimeStreaming");
    public ulong? CaptureStandardPin => P("pCAudioCapturePinStandardStreaming");
    public ulong? RenderStandardPin => P("pCAudioRenderPinStandardStreaming");
    public ulong? DevicePosition => U("DevicePosition");
    public ulong? QpcPosition => U("QPCPosition");
    public uint? Unused => U32("Unused");
    public ulong? WriteBytePosition => U("WriteBytePos");
    public ulong? ReadBytePosition => U("ReadBytePos");
    public uint? BytesToWrite => U32("BytesToWrite");
    public uint? WriteOffset => U32("WriteOffset");
    public uint? ReadOffset => U32("ReadOffset");
    public uint? EndOfDataOffset => U32("EndOfDataOffset");
    public uint? BufferSize => U32("BufferSize");
    public uint? BytesAvailable => U32("BytesAvailable");
    public uint? DroppedBytes => U32("DroppedBytes");
    public uint? NextStreamingPacketToComplete => U32("NextStreamingPacketToComplete");
    public uint? MaxPacketCount => U32("MaxPacketCount");
    public ulong? IoctlTimeHns => U("IoctlTimeHNS");
    public ulong? LockedDataPointer => P("pLockedDataPointer") ?? P("LockedDataPointer");
    public bool? LockedEqualsUnrolled => B("bLockedEqualsUnrolled");
    public ulong? GlitchStreamPosition => U("GlitchStreamPosition");
    public uint? GlitchDuration => U32("GlitchDuration");
    /// <summary>ID 142 的 WritePosition 是有號值；其他事件為 null。</summary>
    public long? EngineWritePosition => EventId == 142 ? I("WritePosition") : null;
    /// <summary>ID 42/43/44 的 WritePosition 是無號值；其他事件為 null。</summary>
    public ulong? WritePosition => EventId is 42 or 43 or 44 ? U("WritePosition") : null;
    public ulong? PlayPosition => U("PlayPosition");
    public ulong? StreamPosition => U("StreamPosition");
    public ulong? StreamPosMinusReadPos => U("StreamPosMinusReadPos");
    public ulong? ReadPosMinusStreamPos => U("ReadPosMinusStreamPos");
    public ulong? TotalPosition => U("TotalPosition");
    public ulong? WritePosMinusTotalPos => U("WritePosMinusTotalPos");
    public ulong? ValidPositionEnd => U("ValidPositionEnd");
    public ulong? ValidPositionStart => U("ValidPositionStart");
    public ulong? StreamPosMinusValidPosEnd => U("StreamPosMinusValidPosEnd");
    public ulong? ValidPosStartMinusStreamPos => U("ValidPosStartMinusStreamPos");
    public uint? FrameCount => U32("FrameCount");
    public uint? AvailableFrames => U32("AvailableFrames");
    public uint? Flow => U32("flow");
    public uint? Role => U32("role");
    public uint? TargetProcessId => U32("TargetProcessId");
    public string? DefaultDeviceId => S("DefaultDeviceId");
    public ulong? Object => P("object");
    public string? DeviceId => S("DeviceId");
    public string? DeviceName => S("DeviceName");
    public uint? NewState => U32("NewState");
    public ulong? PumpInstance => P("PumpInstance");
    public uint? TaskGroup => U32("TaskGroup");
    public long? SoftDeadlineHns => I("SoftDeadlineHns");
    public long? HardDeadlineHns => I("HardDeadlineHns");
    public bool? Success => B("success");
    public ulong? SampleIndex => U("SampleIndex");
    public ulong? OriginalProcessingStart => U("OrigProcessingStart");
    public ulong? NewProcessingStart => U("NewProcessingStart");
    public long? StartCorrection => I("StartCorrection");
    public ulong? TimeDelta => U("TimeDelta");
    public uint? SampleDelta => U32("SampleDelta");
    public ulong? DevicePeriod => U("DevicePeriod");
    public ulong? ActualDevicePeriod => U("ActualDevicePeriod");
    public ulong? WindowWidthMs => U("WindowWidth_ms");
    public long? WorkDuration => I("WorkDuration");
    public long? MaxWorkDuration => I("MaxWorkDuration");
    public ulong? ObjectInstance => P("objInstance");
    public uint? Type => U32("ucType");
    public ulong? GlitchFrameCount => U("GlitchFrameCount");
    public ulong? PinHandle => U("PinHandle");
    public uint? FormatTag => U32("FormatTag");
    public uint? SampleRate => U32("SampleRate");
    public uint? BitsPerSample => U32("BitsPerSample");
    public uint? Channels => U32("Channels");
    public uint? Period => U32("Period");
    public uint? Latency => U32("Latency");
}

public sealed partial class EtlFileReader
{
    private static readonly Guid s_audioProviderId = new("ae4bd3be-f36f-45b6-8d21-bdd6fb832853");

    public delegate void AudioEventHandler(in AudioEventInfo data);
    /// <summary>Microsoft-Windows-Audio 事件；依實際 manifest 解碼，未訂閱時不解析。</summary>
    public event AudioEventHandler? Audio;

    unsafe partial void HookAudio(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled)
    {
        if (record->EventHeader.ProviderId != s_audioProviderId) return;
        if (Audio is not null) DispatchAudio(timestamp, rawTimestamp, record);
        handled = true;
    }

    private static AudioEventKind GetAudioKind(ushort id) => id switch
    {
        18 => AudioEventKind.GlitchThreshold,
        19 => AudioEventKind.GlitchCount,
        20 => AudioEventKind.StreamFormat,
        21 => AudioEventKind.StreamSoundLevel,
        22 => AudioEventKind.StreamSuspension,
        23 => AudioEventKind.StreamMode,
        24 => AudioEventKind.StreamStart,
        25 => AudioEventKind.StreamStop,
        >= 26 and <= 49 => AudioEventKind.Glitch,
        58 or 61 or 62 or 63 or 64 or 65 => AudioEventKind.Device,
        116 => AudioEventKind.PumpDeadline,
        135 => AudioEventKind.PumpPositionCorrection,
        140 => AudioEventKind.PumpWorkDuration,
        142 => AudioEventKind.EngineGlitch,
        150 => AudioEventKind.EngineEndpoint,
        _ => AudioEventKind.Other,
    };

    private unsafe void DispatchAudio(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record)
    {
        ref readonly EVENT_HEADER header = ref record->EventHeader;
        var key = new SchemaKey(header.ProviderId, header.EventDescriptor.Id, header.EventDescriptor.Version, header.EventDescriptor.Opcode);
        if (!_usbSchemaCache.TryGetValue(key, out UsbEventSchema? schema))
        {
            nint schemaPointer = GetOrAddSchema((nint)record, in header);
            schema = schemaPointer == 0 ? null : UsbEventSchema.Create(schemaPointer);
            _usbSchemaCache[key] = schema;
        }
        int pointerSize = (int)GetPointerSize(in header);
        ReadOnlySpan<byte> payload = record->UserData == 0 ? default : new ReadOnlySpan<byte>((void*)record->UserData, record->UserDataLength);
        _usbFields.Clear();
        bool decoded = schema is not null && schema.Decode(payload, pointerSize, _usbFields);
        AudioEventInfo info = new()
        {
            Timestamp = timestamp, RawTimestamp = rawTimestamp, ProcessId = header.ProcessId, ThreadId = header.ThreadId,
            EventId = header.EventDescriptor.Id, Version = header.EventDescriptor.Version, Opcode = header.EventDescriptor.Opcode,
            Level = header.EventDescriptor.Level, Task = header.EventDescriptor.Task, Keyword = header.EventDescriptor.Keyword,
            PointerSize = pointerSize, Kind = GetAudioKind(header.EventDescriptor.Id), IsFullyDecoded = decoded,
            Fields = new AudioEventFields(_usbFields, schema, header.EventDescriptor.Id), Payload = payload,
        };
        try { Audio!(in info); }
        finally { _usbFields.Clear(); }
    }
}
