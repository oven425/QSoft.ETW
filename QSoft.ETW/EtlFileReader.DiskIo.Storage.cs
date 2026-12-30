namespace QSoft.ETW;

/// <summary>儲存堆疊的 manifest provider；不同於 kernel DiskIo。</summary>
public enum StorageEventProvider { Disk, StorPort }

/// <summary>依已知 provider、版本及 Event ID 識別的種類。</summary>
public enum StorageEventKind { Other, Cache, Reset, LinkDown, LinkUp, PortNotification, Pause, Resume, Performance, Read, Write, Complete, Retry, Flush, IoControl, Wmi, ControlComplete, Power, Pnp, Queue, Timeout, ErrorSummary, Error, DeviceWarning, DeviceFailed }

/// <summary>Disk 或 StorPort 事件；Fields、Fields.Raw 和 Payload 僅在回呼期間有效。</summary>
public readonly ref struct StorageEventInfo
{
    public required StorageEventProvider Provider { get; init; }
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
    public required StorageEventKind Kind { get; init; }
    /// <summary>只有 manifest 的所有欄位均成功解碼時為 true。</summary>
    public required bool IsFullyDecoded { get; init; }
    public required StorageEventFields Fields { get; init; }
    public required ReadOnlySpan<byte> Payload { get; init; }
}

/// <summary>manifest 欄位；不存在、型別不符或尚未解出時為 null。IRP 等位址僅供有限時間內關聯。</summary>
public sealed record StorageEventFields
{
    internal StorageEventFields(UsbEventFields raw, UsbEventSchema? schema) { Raw = raw; Schema = schema; }
    public UsbEventFields Raw { get; }
    private UsbEventSchema? Schema { get; }
    private ulong? Value(string name, params TdhInType[] types)
    {
        if (Schema is null || !Raw.TryGetValue(name, out UsbFieldValue value) || value.Kind != UsbFieldKind.Integer) return null;
        foreach (TdhInType type in types) if (Schema.HasScalarType(name, type)) return value.RawBits;
        return null;
    }
    private uint? U32(string name) => Value(name, TdhInType.UInt8, TdhInType.UInt16, TdhInType.UInt32, TdhInType.HexInt32) is ulong v && v <= uint.MaxValue ? (uint)v : null;
    private ulong? U64(string name) => Value(name, TdhInType.UInt64, TdhInType.HexInt64);
    private ulong? Pointer(string name) => Value(name, TdhInType.Pointer);
    public uint? DeviceNumber => U32("DeviceNumber");
    public uint? PortNumber => U32("PortNumber");
    public uint? Port => U32("Port");
    public uint? PathId => U32("PathID");
    public uint? Bus => U32("Bus");
    public uint? TargetId => U32("TargetID");
    public uint? Target => U32("Target");
    public uint? Lun => U32("LUN");
    public ulong? Irp => Pointer("Irp");
    public ulong? OriginalIrp => Pointer("OriginalIrp");
    public ulong? MiniportExtension => Pointer("MiniportExtension");
    public uint? Command => U32("Command");
    public uint? NtStatus => U32("NTStatus") ?? U32("NtStatus");
    public uint? Status => U32("Status");
    public uint? SrbStatus => U32("SrbStatus");
    public uint? ScsiStatus => U32("ScsiStatus");
    public uint? SenseKey => U32("SenseKey");
    public uint? AdditionalSense => U32("AddSense");
    public uint? AdditionalSenseQualifier => U32("AddSenseQ");
    public uint? CurrentRetryCount => U32("CurrentRetryCount");
    /// <summary>RequestDuration 原始值；單位依 provider 和事件而定，未轉換。</summary>
    public ulong? RequestDuration => Value("RequestDuration", TdhInType.UInt32, TdhInType.UInt64);
    public ulong? RequestDuration100ns => U64("RequestDuration_100ns");
    public ulong? BuildIoDuration100ns => U64("BuildIoDuration_100ns");
    public ulong? StartIoDuration100ns => U64("StartIoDuration_100ns");
    public ulong? Duration100ns => U64("Duration_100ns");
    public ulong? LogicalBlockAddress => U64("LBA");
    /// <summary>Disk manifest 的 LengthOfTransfer 原始值；不假設單位。</summary>
    public ulong? LengthOfTransfer => U64("LengthOfTransfer");
    public ulong? TransferBlocks => U64("LengthOfTransfer (in blocks)");
    public uint? ByteLengthOfTransfer => U32("ByteLengthOfTransfer");
    public uint? ReadCacheEnabled => U32("ReadCacheEnabled");
    public uint? WriteCacheEnabled => U32("WriteCacheEnabled");
    public uint? PauseTime => U32("PauseTime");
    public uint? LinkDownTime => U32("LinkDownTime");
    public uint? Timeout => U32("Timeout");
    public uint? TotalErrors => U32("TotalErrors");
    public uint? TotalReadWriteErrors => U32("TotalReadWriteErrors");
    public uint? TotalDeviceFailureErrors => U32("TotalDeviceFailureErrors");
    public uint? TimeoutsInMiniport => U32("TimeoutsInMiniport");
    public uint? RequestDurationMilliseconds => U32("RequestDuration_ms");
    public uint? LastErrorRequestDurationMilliseconds => U32("LastError_RequestDuration_ms");
    public uint? PnpRequestTimeoutCount => U32("PnPRequestTimeoutCount");
    public uint? StartFailureCode => U32("StartFailureCode");
    public ulong? NvmeErrorCount => U64("ErrorCount");
    public uint? NvmeCommandStatus => U32("CommandStatus");
}

public sealed partial class EtlFileReader
{
    private static readonly Guid s_storageDiskProviderId = new("6b4db0bc-9a3d-467d-81b9-a84c6f2f3d40");
    private static readonly Guid s_storPortProviderId = new("c4636a1e-7986-4646-bf10-7bc3b4a76e8e");
    public delegate void StorageEventHandler(in StorageEventInfo data);
    /// <summary>Microsoft-Windows-Disk 事件。</summary>
    public event StorageEventHandler? Disk;
    /// <summary>Microsoft-Windows-StorPort 事件。</summary>
    public event StorageEventHandler? StorPort;

    unsafe partial void HookStorage(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled)
    {
        Guid providerId = record->EventHeader.ProviderId;
        StorageEventProvider provider;
        StorageEventHandler? handler;
        if (providerId == s_storageDiskProviderId) { provider = StorageEventProvider.Disk; handler = Disk; }
        else if (providerId == s_storPortProviderId) { provider = StorageEventProvider.StorPort; handler = StorPort; }
        else return;
        if (handler is not null) DispatchStorage(timestamp, rawTimestamp, record, provider, handler);
        handled = true;
    }

    private static StorageEventKind GetStorageKind(StorageEventProvider provider, ushort id, byte version)
    {
        if (provider == StorageEventProvider.Disk && version == 1)
            return id switch
            {
                1 => StorageEventKind.Cache, 201 => StorageEventKind.Performance,
                202 or 204 or 206 => StorageEventKind.Read, 203 or 205 or 207 => StorageEventKind.Write,
                208 => StorageEventKind.Complete, 209 => StorageEventKind.Retry, 210 or 211 => StorageEventKind.Flush,
                212 => StorageEventKind.IoControl, 213 => StorageEventKind.Wmi, 214 => StorageEventKind.ControlComplete,
                215 or 216 => StorageEventKind.Power, 217 or 218 or 219 => StorageEventKind.Pnp, 220 => StorageEventKind.Queue, _ => StorageEventKind.Other,
            };
        if (provider != StorageEventProvider.StorPort) return StorageEventKind.Other;
        if ((id == 500 && version == 5) || (id == 509 && version == 1)) return StorageEventKind.Timeout;
        if (id == 504 && version == 4) return StorageEventKind.ErrorSummary;
        if ((id == 549 && version == 2) || (id is 587 or 591 or 592 && version == 1)) return StorageEventKind.Error;
        if (id == 535 && version == 3) return StorageEventKind.DeviceWarning;
        if (id is 536 or 558 && version == 3) return StorageEventKind.DeviceFailed;
        if (version == 2)
            return id switch
            {
                200 or 201 => StorageEventKind.Performance, 202 or 204 or 206 => StorageEventKind.Read,
                203 or 205 or 207 => StorageEventKind.Write, 215 or 216 => StorageEventKind.Power, _ => StorageEventKind.Other,
            };
        if (version != 1) return StorageEventKind.Other;
        return id switch
        {
            1 or 2 => StorageEventKind.Reset, 5 => StorageEventKind.LinkDown, 6 => StorageEventKind.LinkUp,
            4 or 7 or 12 or 25 => StorageEventKind.PortNotification, 8 or 10 => StorageEventKind.Pause,
            9 or 11 => StorageEventKind.Resume, 13 or 24 => StorageEventKind.Performance,
            208 => StorageEventKind.Complete, 209 => StorageEventKind.Retry, 210 or 211 => StorageEventKind.Flush,
            212 => StorageEventKind.IoControl, 213 => StorageEventKind.Wmi, 214 => StorageEventKind.ControlComplete,
            217 or 218 or 219 => StorageEventKind.Pnp, 220 => StorageEventKind.Queue, _ => StorageEventKind.Other,
        };
    }

    private unsafe void DispatchStorage(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, StorageEventProvider provider, StorageEventHandler handler)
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
        StorageEventInfo info = new()
        {
            Provider = provider, Timestamp = timestamp, RawTimestamp = rawTimestamp, ProcessId = header.ProcessId, ThreadId = header.ThreadId,
            EventId = header.EventDescriptor.Id, Version = header.EventDescriptor.Version, Opcode = header.EventDescriptor.Opcode,
            Level = header.EventDescriptor.Level, Task = header.EventDescriptor.Task, Keyword = header.EventDescriptor.Keyword,
            Kind = GetStorageKind(provider, header.EventDescriptor.Id, header.EventDescriptor.Version), IsFullyDecoded = decoded,
            Fields = new StorageEventFields(_usbFields, schema), Payload = payload,
        };
        try { handler(in info); }
        finally { _usbFields.Clear(); }
    }
}
