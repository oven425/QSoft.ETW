using System.Buffers;

using System.Buffers.Binary;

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
                    FailureCode = GetRawProperty<uint>(eventRecordPtr, "FailureCode", cache),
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
    public byte Opcode { get; init; }
    public uint ProcessId { get; init; }
    public ushort SourcePort { get; init; }
    public ushort DestinationPort { get; init; }
    public uint FailureCode { get; init; }
    /// <summary>daddr 是否為 loopback;Fail 事件或缺 daddr 時為 null。</summary>
    public bool? IsLoopback { get; init; }
}
