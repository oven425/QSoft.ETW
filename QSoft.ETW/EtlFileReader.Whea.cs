namespace QSoft.ETW;

/// <summary>依 WHEA-Logger manifest 事件識別的錯誤類別。</summary>
public enum WheaEventKind { Other, Hardware, PciExpress, Processor, AmdNorthbridge, Memory, PciBus, PciDevice, ArmProcessor }

/// <summary>依已知事件描述表示的錯誤狀態，而非 ETW Level；Serious 不保證系統一定當機。</summary>
public enum WheaErrorDisposition { Unknown, Information, Serious, Corrected }

/// <summary>WHEA-Logger 事件；Fields、Fields.Raw 和 Payload 僅在回呼期間有效。</summary>
public readonly ref struct WheaEventInfo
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
    public required WheaEventKind Kind { get; init; }
    public required WheaErrorDisposition Disposition { get; init; }
    /// <summary>manifest 欄位是否完整解碼；不代表 CPER 已解析或硬體欄位有效。</summary>
    public required bool IsFullyDecoded { get; init; }
    public required WheaEventFields Fields { get; init; }
    public required ReadOnlySpan<byte> Payload { get; init; }
}

/// <summary>manifest 原始欄位；null 表示欄位不存在、型別不符或解碼失敗。需自行依事件類型及 ValidBits 判斷硬體欄位有效性。</summary>
public sealed record WheaEventFields
{
    internal WheaEventFields(UsbEventFields raw, UsbEventSchema? schema) { Raw = raw; Schema = schema; }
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
    private string? Text(string name, TdhInType type) => Schema?.HasScalarType(name, type) == true && Raw.TryGetValue(name, out UsbFieldValue value) && value.Kind == UsbFieldKind.Text ? value.Text : null;

    public uint? ErrorSource => U32("ErrorSource");
    public uint? ErrorType => U32("ErrorType");
    public ulong? ValidBits => U64("ValidBits");
    public Guid? FruId => Guid.TryParse(Text("FRUId", TdhInType.Guid), out Guid id) ? id : null;
    public string? FruText => Text("FRUText", TdhInType.AnsiString);
    public uint? ApicId => U32("ApicId");
    public uint? McaBank => U32("MCABank");
    public ulong? MciStat => U64("MciStat");
    public ulong? MciStatus => U64("MciStatus");
    public ulong? MciAddr => U64("MciAddr");
    public ulong? MciMisc => U64("MciMisc");
    public uint? PortType => U32("PortType");
    public uint? Bus => U32("Bus");
    public uint? Device => U32("Device");
    public uint? Function => U32("Function");
    public uint? Segment => U32("Segment");
    public uint? SecondaryBus => U32("SecondaryBus");
    public uint? SecondaryDevice => U32("SecondaryDevice");
    public uint? SecondaryFunction => U32("SecondaryFunction");
    public uint? Slot => U32("Slot");
    public uint? VendorId => U32("VendorID") ?? U32("VendorId");
    public uint? DeviceId => U32("DeviceID") ?? U32("DeviceId");
    public uint? ClassCode => U32("ClassCode");
    public uint? UncorrectableErrorStatus => U32("UncorrectableErrorStatus");
    public uint? CorrectableErrorStatus => U32("CorrectableErrorStatus");
    public string? PrimaryDeviceName => Text("PrimaryDeviceName", TdhInType.UnicodeString);
    public string? SecondaryDeviceName => Text("SecondaryDeviceName", TdhInType.UnicodeString);
    public ulong? ErrorStatus => U64("ErrorStatus");
    public ulong? PhysicalAddress => U64("PhysicalAddress");
    public ulong? PhysicalAddressMask => U64("PhysicalAddressMask");
    public uint? Node => U32("Node");
    public uint? Card => U32("Card");
    public uint? Module => U32("Module");
    public uint? Bank => U32("Bank");
    public uint? Row => U32("Row");
    public uint? Column => U32("Column");
    public uint? BitPosition => U32("BitPosition");
    public uint? BusNumber => U32("BusNumber");
    public uint? BusSegment => U32("BusSegment");
    public uint? DeviceNumber => U32("DeviceNumber");
    public uint? FunctionNumber => U32("FunctionNumber");
    public uint? SegmentNumber => U32("SegmentNumber");
    public uint? Length => U32("Length");
    /// <summary>manifest RawData 的十六進位表示；不是已解析的 CPER。可能不存在，例如 PCIe V1。</summary>
    public string? RawDataHex => Text("RawData", TdhInType.Binary);
    public string? HeaderLogHex => Text("HeaderLog", TdhInType.Binary);
}

public sealed partial class EtlFileReader
{
    private static readonly Guid s_wheaProviderId = new("c26c4f3c-3f66-4e99-8f8a-39405cfed220");
    public delegate void WheaEventHandler(in WheaEventInfo data);
    /// <summary>Microsoft-Windows-WHEA-Logger 事件；只在有訂閱者時解析。</summary>
    public event WheaEventHandler? Whea;

    unsafe partial void HookWhea(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled)
    {
        if (record->EventHeader.ProviderId != s_wheaProviderId) return;
        if (Whea is not null) DispatchWhea(timestamp, rawTimestamp, record);
        handled = true;
    }

    private static (WheaEventKind Kind, WheaErrorDisposition Disposition) GetWheaClassification(ushort id, byte version)
    {
        if (version != 0 && !(version == 1 && id is 16 or 17 or 40 or 41)) return (WheaEventKind.Other, WheaErrorDisposition.Unknown);
        WheaEventKind kind = id switch
        {
            1 or 2 or 3 => WheaEventKind.Hardware,
            16 or 17 or 40 or 41 => WheaEventKind.PciExpress,
            18 or 19 => WheaEventKind.Processor,
            20 or 21 => WheaEventKind.AmdNorthbridge,
            22 or 23 or 46 or 47 or 48 or 49 => WheaEventKind.Memory,
            24 or 25 or 42 or 43 => WheaEventKind.PciBus,
            26 or 27 or 44 or 45 => WheaEventKind.PciDevice,
            28 or 29 => WheaEventKind.ArmProcessor,
            _ => WheaEventKind.Other,
        };
        WheaErrorDisposition disposition = id switch
        {
            3 => WheaErrorDisposition.Information,
            1 or 16 or 18 or 20 or 22 or 24 or 26 or 29 or 40 or 42 or 44 or 46 or 48 => WheaErrorDisposition.Serious,
            2 or 17 or 19 or 21 or 23 or 25 or 27 or 28 or 41 or 43 or 45 or 47 or 49 => WheaErrorDisposition.Corrected,
            _ => WheaErrorDisposition.Unknown,
        };
        return (kind, disposition);
    }

    private unsafe void DispatchWhea(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record)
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
        var (kind, disposition) = GetWheaClassification(header.EventDescriptor.Id, header.EventDescriptor.Version);
        WheaEventInfo info = new()
        {
            Timestamp = timestamp, RawTimestamp = rawTimestamp, ProcessId = header.ProcessId, ThreadId = header.ThreadId,
            EventId = header.EventDescriptor.Id, Version = header.EventDescriptor.Version, Opcode = header.EventDescriptor.Opcode,
            Level = header.EventDescriptor.Level, Task = header.EventDescriptor.Task, Keyword = header.EventDescriptor.Keyword,
            Kind = kind, Disposition = disposition, IsFullyDecoded = decoded,
            Fields = new WheaEventFields(_usbFields, schema), Payload = payload,
        };
        try { Whea!(in info); }
        finally { _usbFields.Clear(); }
    }
}
