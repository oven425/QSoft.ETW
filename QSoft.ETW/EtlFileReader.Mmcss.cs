namespace QSoft.ETW;

/// <summary>依 Microsoft-Windows-MMCSS Event ID 辨識的事件種類。</summary>
public enum MmcssEventKind
{
    Other,
    PriorityChange,
    SchedulerWakeup,
    SchedulerSleep,
    ServiceStart,
    ServiceStop,
    ThreadJoin,
    ThreadLeave,
    TaskYield,
    TaskYieldCancel,
    MultimediaMode,
    DeadlineExpired,
    TurboEngaged,
    ThreadBufferingStart,
    ThreadBufferingStop,
    PreDeadlineExpired,
    ThreadSetCharacteristics,
}

/// <summary>MMCSS 事件；Fields 與 Payload 僅在回呼期間有效，需保存時應複製。</summary>
public readonly ref struct MmcssEventInfo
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
    public required MmcssEventKind Kind { get; init; }
    /// <summary>false 表示 schema 不可用或欄位未完整解碼；仍提供原始 payload。</summary>
    public required bool IsFullyDecoded { get; init; }
    public required MmcssEventFields Fields { get; init; }
    public required ReadOnlySpan<byte> Payload { get; init; }
}

/// <summary>MMCSS manifest 欄位。缺失、型別不符或解碼失敗為 null；Raw 僅在回呼期間有效。</summary>
public sealed record MmcssEventFields
{
    internal MmcssEventFields(UsbEventFields raw, UsbEventSchema? schema) { Raw = raw; Schema = schema; }
    public UsbEventFields Raw { get; }
    private UsbEventSchema? Schema { get; }
    private ulong? Value(string name, TdhInType type) => Schema?.HasScalarType(name, type) == true &&
        Raw.TryGetValue(name, out UsbFieldValue value) && value.Kind == UsbFieldKind.Integer ? value.RawBits : null;
    private uint? U32(string name) => Value(name, TdhInType.UInt32) is ulong v && v <= uint.MaxValue ? (uint)v : null;
    private byte? U8(string name) => Value(name, TdhInType.UInt8) is ulong v && v <= byte.MaxValue ? (byte)v : null;
    private string? Text(string name) => Schema?.HasScalarType(name, TdhInType.UnicodeString) == true &&
        Raw.TryGetValue(name, out UsbFieldValue value) && value.Kind == UsbFieldKind.Text ? value.Text : null;

    /// <summary>事件 payload 的 ProcessID，未必與標頭 ProcessId 相同。</summary>
    public uint? PayloadProcessId => U32("ProcessID");
    /// <summary>事件 payload 的 ThreadID，未必與標頭 ThreadId 相同。</summary>
    public uint? PayloadThreadId => U32("ThreadID");
    public byte? Priority => U8("Priority");
    public uint? TaskIndex => U32("TaskIndex");
    public uint? Reason => U32("Reason");
    /// <summary>來源 Duration 原始值，單位尚未確認。</summary>
    public uint? Duration => U32("Duration");
    /// <summary>來源 PreDuration 原始值，單位尚未確認。</summary>
    public uint? PreDuration => U32("PreDuration");
    public byte? MediumPriority => U8("MediumPriority");
    public byte? LowPriority => U8("LowPriority");
    public byte? UberLowPriority => U8("UberLowPriority");
    public string? TaskName => Text("TaskName");
    public byte? Category => U8("Category");
    public byte? Flags => U8("Flags");
    public byte? OriginalBasePriority => U8("OriginalBasePriority");
    public uint? ThreadTag => U32("ThreadTag");
    public uint? TurboEngaged => U32("TurboEngaged");
    public string? TaskName1 => Text("TaskName1");
    public string? TaskName2 => Text("TaskName2");
}

public sealed partial class EtlFileReader
{
    private static readonly Guid s_mmcssProviderId = new("36008301-e154-466c-acec-5f4cbd6b4694");
    public delegate void MmcssEventHandler(in MmcssEventInfo data);
    /// <summary>Microsoft-Windows-MMCSS 事件；只在有訂閱者時解析。</summary>
    public event MmcssEventHandler? Mmcss;

    unsafe partial void HookMmcss(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled)
    {
        if (record->EventHeader.ProviderId != s_mmcssProviderId) return;
        if (Mmcss is not null) DispatchMmcss(timestamp, rawTimestamp, record);
        handled = true;
    }

    private static MmcssEventKind GetMmcssKind(ushort id) => id switch
    {
        1 => MmcssEventKind.PriorityChange,
        2 => MmcssEventKind.SchedulerWakeup,
        3 => MmcssEventKind.SchedulerSleep,
        5 => MmcssEventKind.ServiceStart,
        6 => MmcssEventKind.ServiceStop,
        7 => MmcssEventKind.ThreadJoin,
        8 => MmcssEventKind.ThreadLeave,
        12 => MmcssEventKind.TaskYield,
        13 => MmcssEventKind.TaskYieldCancel,
        14 => MmcssEventKind.MultimediaMode,
        15 => MmcssEventKind.DeadlineExpired,
        16 => MmcssEventKind.TurboEngaged,
        17 => MmcssEventKind.ThreadBufferingStart,
        18 => MmcssEventKind.ThreadBufferingStop,
        19 => MmcssEventKind.PreDeadlineExpired,
        20 => MmcssEventKind.ThreadSetCharacteristics,
        _ => MmcssEventKind.Other,
    };

    private unsafe void DispatchMmcss(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record)
    {
        ref readonly EVENT_HEADER header = ref record->EventHeader;
        var key = new SchemaKey(header.ProviderId, header.EventDescriptor.Id, header.EventDescriptor.Version, header.EventDescriptor.Opcode);
        if (!_usbSchemaCache.TryGetValue(key, out UsbEventSchema? schema))
        {
            nint schemaPointer = GetOrAddSchema((nint)record, in header);
            schema = schemaPointer == 0 ? null : UsbEventSchema.Create(schemaPointer);
            _usbSchemaCache[key] = schema;
        }
        ReadOnlySpan<byte> payload = record->UserData == 0 ? default : new ReadOnlySpan<byte>((void*)record->UserData, record->UserDataLength);
        _usbFields.Clear();
        bool decoded = schema is not null && schema.Decode(payload, (int)GetPointerSize(in header), _usbFields);
        MmcssEventInfo info = new()
        {
            Timestamp = timestamp, RawTimestamp = rawTimestamp, ProcessId = header.ProcessId, ThreadId = header.ThreadId,
            EventId = header.EventDescriptor.Id, Version = header.EventDescriptor.Version, Opcode = header.EventDescriptor.Opcode,
            Level = header.EventDescriptor.Level, Task = header.EventDescriptor.Task, Keyword = header.EventDescriptor.Keyword,
            Kind = GetMmcssKind(header.EventDescriptor.Id), IsFullyDecoded = decoded,
            Fields = new MmcssEventFields(_usbFields, schema), Payload = payload,
        };
        try { Mmcss!(in info); }
        finally { _usbFields.Clear(); }
    }
}
