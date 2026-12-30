using System.Buffers;
using System.Buffers.Binary;
using System.Net;

namespace QSoft.ETW;

public sealed partial class EtlFileReader
{
    unsafe partial void HookNetwork(DateTime timestamp, byte opcode, EVENT_RECORD* record, CachedSchema cache)
    {
        if (record->EventHeader.ProviderId == s_tcpIpProviderId || record->EventHeader.ProviderId == s_udpIpProviderId)
            DispatchNetwork(timestamp, opcode, record, cache);
    }

    private const byte NetSendOpcode = 10;
    private const byte NetRecvOpcode = 11;
    private const byte NetSendIPv6Opcode = 26;
    private const byte NetRecvIPv6Opcode = 27;

    /// <summary>Kernel TcpIp/UdpIp 傳送/接收事件(IPv4 與 IPv6),需以 EVENT_TRACE_FLAG_NETWORK_TCPIP 擷取。</summary>
    public delegate void TcpIpTransferEventHandler(in TcpIpTransferEventInfo data);
    public event TcpIpTransferEventHandler? TcpIpTransfer;

    /// <summary>Kernel TcpIp 連線/重傳事件,需以 EVENT_TRACE_FLAG_NETWORK_TCPIP 擷取。</summary>
    public delegate void TcpIpControlEventHandler(in TcpIpControlEventInfo data);
    public event TcpIpControlEventHandler? TcpIpControl;

    /// <summary>傳輸、連線、重傳或 TCP copy 的原始 schema 欄位。</summary>
    public delegate void NetworkPacketEventHandler(NetworkPacketEventInfo data);
    /// <summary>TCP Send/Receive，於相應舊 TcpIpTransfer 回呼之後呼叫。</summary>
    public event NetworkPacketEventHandler? TcpIpPacket;
    /// <summary>UDP Send/Receive，於相應舊 TcpIpTransfer 回呼之後呼叫。</summary>
    public event NetworkPacketEventHandler? UdpIpTransfer;
    /// <summary>TCP Connect/Accept/Disconnect/Reconnect，於舊 TcpIpControl 回呼之後呼叫。</summary>
    public event NetworkPacketEventHandler? TcpIpConnection;
    /// <summary>TCP Retransmit，於舊 TcpIpControl 回呼之後呼叫。</summary>
    public event NetworkPacketEventHandler? TcpIpRetransmit;
    /// <summary>TCP Copy，不會視為 Send。</summary>
    public event NetworkPacketEventHandler? TcpIpCopy;

    public delegate void NetworkFailEventHandler(in NetworkFailEventInfo data);
    /// <summary>TCP Fail，於舊 TcpIpControl 回呼之後呼叫。</summary>
    public event NetworkFailEventHandler? TcpIpFail;
    /// <summary>UDP Fail。</summary>
    public event NetworkFailEventHandler? UdpIpFail;

    private unsafe void DispatchNetwork(DateTime timestamp, byte opcode, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (TcpIpTransfer is not null &&
            opcode is NetSendOpcode or NetRecvOpcode or NetSendIPv6Opcode or NetRecvIPv6Opcode)
        {
            TcpIpTransferEventInfo netEvent = ParseTcpIpTransferPayload(timestamp, opcode, eventRecordPtr, cache);
            TcpIpTransfer(in netEvent);
        }
        else if (TcpIpControl is not null && eventRecordPtr->EventHeader.ProviderId == s_tcpIpProviderId &&
                 TryGetTcpIpControlKind(opcode, out TcpIpControlKind controlKind))
        {
            TcpIpControlEventInfo controlEvent = controlKind == TcpIpControlKind.Fail
                ? new TcpIpControlEventInfo
                {
                    Timestamp = timestamp,
                    Kind = controlKind,
                    Opcode = opcode,
                    FailureCode = GetRawProperty<ushort>(eventRecordPtr, "FailureCode", cache),
                }
                : new TcpIpControlEventInfo
                {
                    Timestamp = timestamp,
                    Kind = controlKind,
                    IsIPv6 = opcode >= 28,
                    Opcode = opcode,
                    ProcessId = GetRawProperty<uint>(eventRecordPtr, "PID", cache),
                    SourcePort = BinaryPrimitives.ReverseEndianness(GetRawProperty<ushort>(eventRecordPtr, "sport", cache)),
                    DestinationPort = BinaryPrimitives.ReverseEndianness(GetRawProperty<ushort>(eventRecordPtr, "dport", cache)),
                    IsLoopback = ReadTcpIpLoopback(eventRecordPtr, cache, opcode >= 28),
                };
            TcpIpControl(in controlEvent);
        }

        bool udp = eventRecordPtr->EventHeader.ProviderId == s_udpIpProviderId;
        if (opcode == 17)
        {
            NetworkFailEventHandler? handler = udp ? UdpIpFail : TcpIpFail;
            if (handler is not null)
            {
                ushort? proto = ReadNetworkValue<ushort>(eventRecordPtr, cache, "Proto");
                var failure = new NetworkFailEventInfo
                {
                    Timestamp = timestamp,
                    Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
                    Protocol = udp ? NetworkProtocol.Udp : NetworkProtocol.Tcp,
                    Opcode = opcode,
                    RawProto = proto,
                    AddressFamily = proto.HasValue ? (NetworkAddressFamily)proto.Value : null,
                    FailureCode = ReadNetworkValue<ushort>(eventRecordPtr, cache, "FailureCode"),
                };
                handler(in failure);
            }
            return;
        }

        NetworkPacketEventHandler? packetHandler = null;
        NetworkPacketKind kind;
        switch (opcode)
        {
            case 10 or 26: kind = NetworkPacketKind.Send; packetHandler = udp ? UdpIpTransfer : TcpIpPacket; break;
            case 11 or 27: kind = NetworkPacketKind.Receive; packetHandler = udp ? UdpIpTransfer : TcpIpPacket; break;
            case 12 or 28 when !udp: kind = NetworkPacketKind.Connect; packetHandler = TcpIpConnection; break;
            case 13 or 29 when !udp: kind = NetworkPacketKind.Disconnect; packetHandler = TcpIpConnection; break;
            case 14 or 30 when !udp: kind = NetworkPacketKind.Retransmit; packetHandler = TcpIpRetransmit; break;
            case 15 or 31 when !udp: kind = NetworkPacketKind.Accept; packetHandler = TcpIpConnection; break;
            case 16 or 32 when !udp: kind = NetworkPacketKind.Reconnect; packetHandler = TcpIpConnection; break;
            case 18 or 34 when !udp: kind = NetworkPacketKind.Copy; packetHandler = TcpIpCopy; break;
            default: return;
        }
        if (packetHandler is not null)
            packetHandler(ParseNetworkPacket(timestamp, opcode, kind, udp, eventRecordPtr, cache));
    }

    private static bool TryGetTcpIpControlKind(byte opcode, out TcpIpControlKind kind)
    {
        switch (opcode)
        {
            case 12 or 28: kind = TcpIpControlKind.Connect; return true;
            case 13 or 29: kind = TcpIpControlKind.Disconnect; return true;
            case 14 or 30: kind = TcpIpControlKind.Retransmit; return true;
            case 15 or 31: kind = TcpIpControlKind.Accept; return true;
            case 16 or 32: kind = TcpIpControlKind.Reconnect; return true;
            case 17: kind = TcpIpControlKind.Fail; return true;
            default: kind = default; return false;
        }
    }

    private unsafe TcpIpTransferEventInfo ParseTcpIpTransferPayload(DateTime timestamp, byte opcode, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        return new TcpIpTransferEventInfo
        {
            Timestamp = timestamp,
            Protocol = eventRecordPtr->EventHeader.ProviderId == s_udpIpProviderId ? NetworkProtocol.Udp : NetworkProtocol.Tcp,
            Direction = opcode is NetSendOpcode or NetSendIPv6Opcode ? NetworkDirection.Send : NetworkDirection.Receive,
            IsIPv6 = opcode is NetSendIPv6Opcode or NetRecvIPv6Opcode,
            Opcode = opcode,
            ProcessId = GetRawProperty<uint>(eventRecordPtr, "PID", cache),
            Size = GetRawProperty<uint>(eventRecordPtr, "size", cache),
            SourcePort = BinaryPrimitives.ReverseEndianness(GetRawProperty<ushort>(eventRecordPtr, "sport", cache)),
            DestinationPort = BinaryPrimitives.ReverseEndianness(GetRawProperty<ushort>(eventRecordPtr, "dport", cache)),
            IsLoopback = ReadTcpIpLoopback(eventRecordPtr, cache, opcode is NetSendIPv6Opcode or NetRecvIPv6Opcode),
        };
    }

    private static unsafe bool? ReadTcpIpLoopback(EVENT_RECORD* eventRecordPtr, CachedSchema cache, bool ipv6)
    {
        if (!ipv6) return TcpIpAddress.IsLoopbackIPv4(GetRawProperty<uint>(eventRecordPtr, "daddr", cache));
        UInt128 raw = GetRawProperty<UInt128>(eventRecordPtr, "daddr", cache);
        return TcpIpAddress.IsLoopbackIPv6(new ReadOnlySpan<byte>(&raw, 16));
    }

    private static unsafe T? ReadNetworkValue<T>(EVENT_RECORD* record, CachedSchema cache, string name) where T : unmanaged
        => TryGetRawProperty(record, name, cache, out T value) ? value : null;

    private static unsafe ushort? ReadNetworkPort(EVENT_RECORD* record, CachedSchema cache, string name)
    {
        ushort? port = ReadNetworkValue<ushort>(record, cache, name);
        return port.HasValue ? BinaryPrimitives.ReverseEndianness(port.Value) : null;
    }

    // The address's TDH input type varies; read its exact bytes rather than interpreting an integer.
    private struct RawIPv4 { public uint Value; }

    private static unsafe IPAddress? ReadNetworkAddress(EVENT_RECORD* record, CachedSchema cache, string name, bool ipv6)
    {
        if (ipv6)
        {
            if (!TryGetRawProperty(record, name, cache, out UInt128 raw)) return null;
            return new IPAddress(new ReadOnlySpan<byte>(&raw, 16));
        }
        if (!TryGetRawProperty(record, name, cache, out RawIPv4 address)) return null;
        return new IPAddress(new ReadOnlySpan<byte>(&address, 4));
    }

    private static unsafe NetworkPacketEventInfo ParseNetworkPacket(DateTime timestamp, byte opcode, NetworkPacketKind kind,
        bool udp, EVENT_RECORD* record, CachedSchema cache)
    {
        bool ipv6 = opcode is 26 or 27 or 28 or 29 or 30 or 31 or 32 or 34;
        bool connect = kind is NetworkPacketKind.Connect or NetworkPacketKind.Accept;
        bool send = !udp && kind == NetworkPacketKind.Send;
        return new NetworkPacketEventInfo
        {
            Timestamp = timestamp,
            Version = record->EventHeader.EventDescriptor.Version,
            Opcode = opcode,
            Protocol = udp ? NetworkProtocol.Udp : NetworkProtocol.Tcp,
            Kind = kind,
            AddressFamily = ipv6 ? NetworkAddressFamily.IPv6 : NetworkAddressFamily.IPv4,
            ProcessId = ReadNetworkValue<uint>(record, cache, "PID"),
            Size = ReadNetworkValue<uint>(record, cache, "size") ?? ReadNetworkValue<ushort>(record, cache, "size"),
            DestinationSize = udp && record->EventHeader.EventDescriptor.Version == 0 ? ReadNetworkValue<ushort>(record, cache, "dsize") : null,
            AddressObjectContext = udp && record->EventHeader.EventDescriptor.Version == 0 && TryGetRawPointerProperty(record, "context", cache, out ulong context) ? context : null,
            SourceAddress = ReadNetworkAddress(record, cache, "saddr", ipv6),
            DestinationAddress = ReadNetworkAddress(record, cache, "daddr", ipv6),
            SourcePort = ReadNetworkPort(record, cache, "sport"),
            DestinationPort = ReadNetworkPort(record, cache, "dport"),
            SequenceNumber = ReadNetworkValue<uint>(record, cache, "seqnum"),
            ConnectionId = TryGetRawPointerProperty(record, "connid", cache, out ulong connid) ? connid : null,
            MaximumSegmentSize = connect ? ReadNetworkValue<ushort>(record, cache, "mss") : null,
            SackOption = connect ? ReadNetworkValue<ushort>(record, cache, "sackopt") : null,
            TimestampOption = connect ? ReadNetworkValue<ushort>(record, cache, "tsopt") : null,
            WindowScaleOption = connect ? ReadNetworkValue<ushort>(record, cache, "wsopt") : null,
            ReceiveWindow = connect ? ReadNetworkValue<uint>(record, cache, "rcvwin") : null,
            ReceiveWindowScale = connect ? ReadNetworkValue<short>(record, cache, "rcvwinscale") : null,
            SendWindowScale = connect ? ReadNetworkValue<short>(record, cache, "sndwinscale") : null,
            SendStartTime = send ? ReadNetworkValue<uint>(record, cache, "startime") : null,
            SendEndTime = send ? ReadNetworkValue<uint>(record, cache, "endtime") : null,
        };
    }
}

public enum NetworkProtocol : byte
{
    Tcp,
    Udp,
}

public enum NetworkDirection : byte
{
    Send,
    Receive,
}

/// <summary>
/// Kernel TcpIp/UdpIp 傳送/接收事件(EVENT_TRACE_FLAG_NETWORK_TCPIP;opcode 10 Send / 11 Recv,
/// IPv6 為 26 / 27)。<see cref="ProcessId"/> 取自 payload 的 PID 欄位(標頭 PID 不可靠);
/// 連接埠已由網路位元組順序轉為主機順序。
/// </summary>
public readonly record struct TcpIpTransferEventInfo
{
    public DateTime Timestamp { get; init; }
    public NetworkProtocol Protocol { get; init; }
    public NetworkDirection Direction { get; init; }
    public bool IsIPv6 { get; init; }
    public NetworkAddressFamily AddressFamily => IsIPv6 ? NetworkAddressFamily.IPv6 : NetworkAddressFamily.IPv4;
    public byte Opcode { get; init; }
    public uint ProcessId { get; init; }
    public uint Size { get; init; }
    public ushort SourcePort { get; init; }
    public ushort DestinationPort { get; init; }
    /// <summary>daddr 是否為 loopback(127.0.0.0/8、::1、::ffff:127.x);payload 缺 daddr 或為全零時為 null。</summary>
    public bool? IsLoopback { get; init; }
}

/// <summary>Kernel TcpIp payload 位址(網路位元組序)的 loopback 判定。</summary>
public static class TcpIpAddress
{
    /// <summary>raw 為 payload 中 IPv4 daddr 的原始 UInt32(記憶體順序即網路順序);0 表示未知。</summary>
    public static bool? IsLoopbackIPv4(uint raw) => raw == 0 ? null : (raw & 0xFF) == 127;

    public static bool? IsLoopbackIPv6(ReadOnlySpan<byte> address)
    {
        if (address.Length != 16 || !address.ContainsAnyExcept((byte)0)) return null;
        if (!address[..15].ContainsAnyExcept((byte)0) && address[15] == 1) return true;
        bool mapped = !address[..10].ContainsAnyExcept((byte)0) && address[10] == 0xFF && address[11] == 0xFF;
        return mapped && address[12] == 127;
    }
}

public enum TcpIpControlKind : byte
{
    Connect,
    Disconnect,
    Retransmit,
    Accept,
    Reconnect,

    /// <summary>opcode 17 TcpIp/Fail;只有 <see cref="TcpIpControlEventInfo.FailureCode"/>,沒有 PID 與連接埠。</summary>
    Fail,
}

/// <summary>
/// Kernel TcpIp 連線控制事件(EVENT_TRACE_FLAG_NETWORK_TCPIP):opcode 12/28 Connect、13/29 Disconnect、
/// 14/30 Retransmit、15/31 Accept、16/32 Reconnect、17 Fail(IPv6 為後者)。連接埠已轉為主機順序。
/// </summary>
public readonly record struct TcpIpControlEventInfo
{
    public DateTime Timestamp { get; init; }
    public TcpIpControlKind Kind { get; init; }
    public bool IsIPv6 { get; init; }
    /// <summary>Fail 的舊回呼未保存 Proto，故為 null；請改用 TcpIpFail 取得原值。</summary>
    public NetworkAddressFamily? AddressFamily => Kind == TcpIpControlKind.Fail ? null : IsIPv6 ? NetworkAddressFamily.IPv6 : NetworkAddressFamily.IPv4;
    public byte Opcode { get; init; }
    public uint ProcessId { get; init; }
    public ushort SourcePort { get; init; }
    public ushort DestinationPort { get; init; }
    public uint FailureCode { get; init; }
    /// <summary>daddr 是否為 loopback;Fail 事件或缺 daddr 時為 null。</summary>
    public bool? IsLoopback { get; init; }
}

/// <summary>Windows 位址家族值；未列出的原始值仍可透過 enum 的底層值取得。</summary>
public enum NetworkAddressFamily : ushort
{
    IPv4 = 2,
    IPv6 = 23,
}

/// <summary>依 provider 與 opcode 辨識的事件種類；Copy 不代表 Send。</summary>
public enum NetworkPacketKind : byte
{
    Send, Receive, Connect, Disconnect, Retransmit, Accept, Reconnect, Copy,
}

/// <summary>
/// TCP/UDP 原始封包或控制事件。可空欄位代表 schema 未提供或 TDH 無法讀取，並非零；
/// PID 來自 payload，不使用 header PID。位址來自 saddr/daddr 的網路位元組序，
/// 不推測本機/遠端方向；IPv6 scope ID 未由此 schema 提供。連接埠為主機順序。
/// Connect/Accept 才有 TCP 選項，TCP Send 才有原始 send 時間；其他事件相應欄位為 null。
/// 各欄位按實際事件版本的 TDH schema 讀取，不保證舊版或未來版本提供相同欄位。
/// </summary>
public sealed record NetworkPacketEventInfo
{
    public DateTime Timestamp { get; init; }
    public byte Version { get; init; }
    public byte Opcode { get; init; }
    public NetworkProtocol Protocol { get; init; }
    public NetworkPacketKind Kind { get; init; }
    public NetworkAddressFamily AddressFamily { get; init; }
    public uint? ProcessId { get; init; }
    /// <summary>size；UDP V0 定義為來源封包大小。</summary>
    public uint? Size { get; init; }
    /// <summary>UDP V0 的 dsize；其他事件為 null。</summary>
    public ushort? DestinationSize { get; init; }
    /// <summary>UDP V0 的 context 原始指標值，不冒充 PID。</summary>
    public ulong? AddressObjectContext { get; init; }
    public IPAddress? SourceAddress { get; init; }
    public IPAddress? DestinationAddress { get; init; }
    public ushort? SourcePort { get; init; }
    public ushort? DestinationPort { get; init; }
    public uint? SequenceNumber { get; init; }
    /// <summary>來源 connid 指標值，位元寬度由事件決定；不是程序 PID。</summary>
    public ulong? ConnectionId { get; init; }
    public ushort? MaximumSegmentSize { get; init; }
    public ushort? SackOption { get; init; }
    public ushort? TimestampOption { get; init; }
    public ushort? WindowScaleOption { get; init; }
    public uint? ReceiveWindow { get; init; }
    public short? ReceiveWindowScale { get; init; }
    public short? SendWindowScale { get; init; }
    /// <summary>來源 startime 原始值，未轉換時間單位。</summary>
    public uint? SendStartTime { get; init; }
    /// <summary>來源 endtime 原始值，未轉換時間單位。</summary>
    public uint? SendEndTime { get; init; }
}

/// <summary>TCP/UDP Fail 的 uint16 Proto 與 FailureCode；不存在或讀取失敗時為 null。</summary>
public readonly struct NetworkFailEventInfo
{
    public DateTime Timestamp { get; init; }
    public byte Version { get; init; }
    public byte Opcode { get; init; }
    public NetworkProtocol Protocol { get; init; }
    /// <summary>來源 Proto 原始值；未知值不會轉成 IPv4。</summary>
    public ushort? RawProto { get; init; }
    /// <summary>Proto 的 enum 表示；未知值保留其底層數值，缺失時為 null。</summary>
    public NetworkAddressFamily? AddressFamily { get; init; }
    public ushort? FailureCode { get; init; }
}
