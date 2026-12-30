using System.Buffers.Binary;
using System.Net;

namespace QSoft.ETW;

/// <summary>Microsoft-Windows-TCPIP 常用診斷事件；未列出的事件歸為 Other。</summary>
public enum TcpipDiagnosticKind { Other, EndpointCreate, EndpointCreateFailure, Bind, BindFailure, EndpointClose, ConnectRequest, ConnectFailure, Accept, AcceptFailure, Retransmit, RetransmitTimeout, AddressAdded, AddressRemoved, RouteAdded, RouteRemoved, RouteChanged, Drop }

/// <summary>Windows SOCKADDR 中的位址、網路連接埠與 IPv6 scope ID。</summary>
public sealed record TcpipSocketAddress(IPAddress Address, ushort Port, uint? ScopeId);

/// <summary>Microsoft-Windows-TCPIP 事件；Fields、Fields.Raw 和 Payload 僅在回呼期間有效。</summary>
public readonly ref struct TcpipDiagnosticEventInfo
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
    public required TcpipDiagnosticKind Kind { get; init; }
    /// <summary>共用 manifest decoder 是否解出全部欄位；不代表二進位欄位語意已解析。</summary>
    public required bool IsFullyDecoded { get; init; }
    public required TcpipDiagnosticFields Fields { get; init; }
    public required ReadOnlySpan<byte> Payload { get; init; }
}

/// <summary>常用 manifest 欄位；不存在、型別不符或未能解碼時為 null。</summary>
public sealed record TcpipDiagnosticFields
{
    internal TcpipDiagnosticFields(UsbEventFields raw, UsbEventSchema? schema, TcpipDiagnosticKind kind = TcpipDiagnosticKind.Other) { Raw = raw; Schema = schema; Kind = kind; }
    public UsbEventFields Raw { get; }
    private UsbEventSchema? Schema { get; }
    private TcpipDiagnosticKind Kind { get; }
    private ulong? Value(string name, TdhInType type) => Schema?.HasScalarType(name, type) == true && Raw.TryGetValue(name, out UsbFieldValue value) && value.Kind == UsbFieldKind.Integer ? value.RawBits : null;
    private uint? U32(string name) => Value(name, TdhInType.UInt32) is ulong v && v <= uint.MaxValue ? (uint)v : null;
    private ulong? Pointer(string name) => Value(name, TdhInType.Pointer);
    private string? Binary(string name) => Schema?.HasScalarType(name, TdhInType.Binary) == true && Raw.TryGetValue(name, out UsbFieldValue value) && value.Kind == UsbFieldKind.Text ? value.Text : null;
    public ulong? Endpoint => Pointer("Endpoint");
    public ulong? Tcb => Pointer("Tcb");
    public ulong? Route => Pointer("Route");
    public uint? Status => U32("Status");
    public uint? PayloadProcessId => U32("ProcessId") ?? U32("Pid");
    public ulong? ProcessStartKey => Value("ProcessStartKey", TdhInType.UInt64);
    public uint? AddressFamily => U32("AddressFamily");
    public uint? CompartmentId => U32("CompartmentId") ?? U32("Compartment");
    public uint? InterfaceIndex => U32("InterfaceIndex") ?? U32("Interface") ?? U32("IfIndex");
    public uint? DropReason => Kind == TcpipDiagnosticKind.Drop ? U32("DropReason") ?? U32("Reason") : null;
    public uint? PacketCount => U32("PacketCount");
    public uint? PathDirection => U32("PathDirection");
    public uint? TransportProtocol => U32("IPTransportProtocol");
    public uint? IcmpType => U32("IcmpType");
    public uint? IcmpCode => U32("IcmpCode");
    public uint? NewState => U32("NewState");
    public uint? RetransmitCount => U32("RexmitCount");
    public uint? Round => U32("Round");
    public uint? SmoothedRttRaw => U32("SRTT");
    public uint? RetransmitTimeoutRaw => U32("RTO");
    public uint? CongestionWindowRaw => U32("Cwnd");
    public uint? Bytes => U32("NumBytes");
    public uint? DestinationPrefixLength => U32("DestinationPrefixLength");
    public uint? RouteMetric => U32("Metric");
    public uint? RouteDeletionReason => U32("IP Unicast route deletion reason");
    public string? LocalAddressHex => Binary("LocalAddress") ?? Binary("LocalSockAddr");
    public string? RemoteAddressHex => Binary("RemoteAddress") ?? Binary("RemoteSockAddr");
    public string? SourceAddressHex => Binary("SourceAddress");
    public string? DestinationAddressHex => Binary("DestAddress");
    public string? DestinationPrefixHex => Binary("DestinationPrefix");
    public string? NextHopAddressHex => Binary("NextHopAddress");
    public string? Ipv6AddressHex => Binary("IPv6 Address");
    public uint? Ipv4AddressRaw => U32("IPv4 Address");
    public uint? IpProtocolRaw => U32("IPProtocol");
    public TcpipSocketAddress? LocalAddress => ParseSocketAddress(LocalAddressHex);
    public TcpipSocketAddress? RemoteAddress => ParseSocketAddress(RemoteAddressHex);

    private static TcpipSocketAddress? ParseSocketAddress(string? hex)
    {
        if (hex is null) return null;
        byte[] bytes = Convert.FromHexString(hex);
        if (bytes.Length < 4) return null;
        ushort family = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
        ushort port = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(2));
        if (family == 2 && bytes.Length >= 16) return new(new IPAddress(bytes.AsSpan(4, 4)), port, null);
        if (family == 23 && bytes.Length >= 28)
        {
            uint scope = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(24));
            return new(new IPAddress(bytes.AsSpan(8, 16), scope), port, scope);
        }
        return null;
    }
}

public sealed partial class EtlFileReader
{
    private static readonly Guid s_tcpipDiagnosticProviderId = new("2f07e2ee-15db-40f1-90ef-9d7ba282188a");
    public delegate void TcpipDiagnosticEventHandler(in TcpipDiagnosticEventInfo data);
    /// <summary>Microsoft-Windows-TCPIP 事件，與 kernel TCP/IP 事件不同。</summary>
    public event TcpipDiagnosticEventHandler? TcpipDiagnostic;

    unsafe partial void HookTcpipDiagnostic(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled)
    {
        if (record->EventHeader.ProviderId != s_tcpipDiagnosticProviderId) return;
        if (TcpipDiagnostic is not null) DispatchTcpipDiagnostic(timestamp, rawTimestamp, record);
        handled = true;
    }

    private static TcpipDiagnosticKind GetTcpipDiagnosticKind(ushort id, byte version)
    {
        if (id == 1013 && version <= 2) return TcpipDiagnosticKind.EndpointCreate;
        if (id is >= 1145 and <= 1147 && version <= 1)
            return id switch { 1145 => TcpipDiagnosticKind.RouteAdded, 1146 => TcpipDiagnosticKind.RouteRemoved, _ => TcpipDiagnosticKind.RouteChanged };
        if (id is >= 1005 and <= 1012 && version <= 1)
            return id switch { 1005 or 1006 or 1007 => TcpipDiagnosticKind.BindFailure, 1008 => TcpipDiagnosticKind.Bind, 1009 => TcpipDiagnosticKind.EndpointClose, _ => TcpipDiagnosticKind.EndpointCreateFailure };
        if (id is >= 1014 and <= 1021 && version <= 1)
            return id switch { 1014 or 1016 => TcpipDiagnosticKind.AcceptFailure, 1015 when version == 0 => TcpipDiagnosticKind.AcceptFailure, 1017 => TcpipDiagnosticKind.Accept, 1018 or 1019 or 1020 or 1021 => TcpipDiagnosticKind.ConnectFailure, _ => TcpipDiagnosticKind.Other };
        if ((id == 1046 && version <= 1) || (id == 1351 && version == 1)) return TcpipDiagnosticKind.RetransmitTimeout;
        if ((id == 1214 && version == 0) || (id == 1215 && version <= 2) || (id == 1423 && version <= 1) || (id == 1478 && version == 0)) return TcpipDiagnosticKind.Drop;
        if (version != 0) return TcpipDiagnosticKind.Other;
        return id switch
        {
            1001 => TcpipDiagnosticKind.EndpointCreate, 1002 => TcpipDiagnosticKind.ConnectRequest,
            1077 or 1186 or 1187 or 1351 or 1415 or 1418 or 1419 or 1421 => TcpipDiagnosticKind.Retransmit,
            1127 => TcpipDiagnosticKind.AddressAdded, 1128 => TcpipDiagnosticKind.AddressRemoved,
            _ => TcpipDiagnosticKind.Other,
        };
    }

    private unsafe void DispatchTcpipDiagnostic(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record)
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
        TcpipDiagnosticKind kind = GetTcpipDiagnosticKind(header.EventDescriptor.Id, header.EventDescriptor.Version);
        TcpipDiagnosticEventInfo info = new()
        {
            Timestamp = timestamp, RawTimestamp = rawTimestamp, ProcessId = header.ProcessId, ThreadId = header.ThreadId,
            EventId = header.EventDescriptor.Id, Version = header.EventDescriptor.Version, Opcode = header.EventDescriptor.Opcode,
            Level = header.EventDescriptor.Level, Task = header.EventDescriptor.Task, Keyword = header.EventDescriptor.Keyword,
            Kind = kind, IsFullyDecoded = decoded,
            Fields = new TcpipDiagnosticFields(_usbFields, schema, kind), Payload = payload,
        };
        try { TcpipDiagnostic!(in info); }
        finally { _usbFields.Clear(); }
    }
}
