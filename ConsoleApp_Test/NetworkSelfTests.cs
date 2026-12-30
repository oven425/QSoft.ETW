using System.Net;
using System.Runtime.InteropServices;
using QSoft.ETW;

return NetworkSelfTests.Run(args);

internal static class NetworkSelfTests
{
    public static int Run(string[] args)
    {
        try
        {
            var synthetic = new EtlFileReader();
            try { synthetic.RunSyntheticNetworkTests(); }
            finally { synthetic.ReleaseSyntheticSchemas(); }
            if (args.Length > 0) CheckTrace(args[0]);
            Console.WriteLine("Network self-tests passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static void CheckTrace(string path)
    {
        var reader = new EtlFileReader();
        long transfers = 0, controls = 0, tcp = 0, udp = 0, connections = 0, retransmits = 0, copies = 0, fails = 0, addresses = 0, sequences = 0, options = 0, sendTimes = 0, ipv6 = 0, connids = 0;
        TcpIpTransferEventInfo transfer = default;
        TcpIpControlEventInfo control = default;
        string? error = null;
        void Verify(bool condition, string message) { if (!condition) error ??= message; }
        reader.TcpIpTransfer += (in TcpIpTransferEventInfo e) => { transfers++; transfer = e; };
        reader.TcpIpControl += (in TcpIpControlEventInfo e) => { controls++; control = e; };
        void Packet(NetworkPacketEventInfo e)
        {
            if (e.SourceAddress is not null && e.DestinationAddress is not null) addresses++;
            if (e.SequenceNumber is not null) sequences++;
            if (e.ConnectionId is not null) connids++;
            if (e.Kind is NetworkPacketKind.Connect or NetworkPacketKind.Accept && e.MaximumSegmentSize is not null) options++;
            if (e.Kind == NetworkPacketKind.Send && e.Protocol == NetworkProtocol.Tcp && e.SendStartTime is not null && e.SendEndTime is not null) sendTimes++;
            if (e.AddressFamily == NetworkAddressFamily.IPv6 && e.SourceAddress?.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) ipv6++;
        }
        void Transfer(NetworkPacketEventInfo e)
        {
            Verify(transfer.Timestamp == e.Timestamp && transfer.Opcode == e.Opcode && transfer.Protocol == e.Protocol &&
                   transfer.ProcessId == e.ProcessId && transfer.Size == e.Size && transfer.SourcePort == e.SourcePort &&
                   transfer.DestinationPort == e.DestinationPort, "real ETL transfer/order mismatch");
            Packet(e);
        }
        void Control(NetworkPacketEventInfo e)
        {
            Verify(control.Timestamp == e.Timestamp && control.Opcode == e.Opcode && control.ProcessId == e.ProcessId, "real ETL control/order mismatch");
            Packet(e);
        }
        reader.TcpIpPacket += e => { tcp++; Transfer(e); };
        reader.UdpIpTransfer += e => { udp++; Transfer(e); };
        reader.TcpIpConnection += e => { connections++; Control(e); };
        reader.TcpIpRetransmit += e => { retransmits++; Control(e); };
        reader.TcpIpCopy += e => { copies++; Verify(e.Kind == NetworkPacketKind.Copy, "real ETL copy kind"); Packet(e); };
        reader.TcpIpFail += (in NetworkFailEventInfo e) => { fails++; Verify(control.Timestamp == e.Timestamp && control.Opcode == 17, "real TCP fail order"); };
        reader.UdpIpFail += (in NetworkFailEventInfo _) => fails++;
        reader.ProcessFile(path);
        Assert(error is null, error ?? "real ETL callback error");
        Assert(transfers == tcp + udp, "real ETL transfer count");
        Assert(tcp > 0 && udp > 0 && connections > 0 && copies > 0 && addresses > 0 && sequences > 0 && options > 0 && sendTimes > 0 && ipv6 > 0, "capture lacks expected coverage");
        Console.WriteLine($"ETL: legacy-transfer={transfers}, legacy-control={controls}, tcp={tcp}, udp={udp}, connections={connections}, retransmits={retransmits}, copies={copies}, fails={fails}, addresses={addresses}, sequences={sequences}, connids={connids}, options={options}, send-times={sendTimes}, ipv6={ipv6}");
    }

    internal static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

namespace QSoft.ETW
{
    public sealed partial class EtlFileReader
    {
        internal unsafe void RunSyntheticNetworkTests()
        {
            var cases = new (bool Udp, byte Opcode, NetworkPacketKind Kind)[]
            {
                (false,10,NetworkPacketKind.Send), (false,11,NetworkPacketKind.Receive),
                (false,12,NetworkPacketKind.Connect), (false,13,NetworkPacketKind.Disconnect),
                (false,14,NetworkPacketKind.Retransmit), (false,15,NetworkPacketKind.Accept),
                (false,16,NetworkPacketKind.Reconnect), (false,18,NetworkPacketKind.Copy),
                (false,26,NetworkPacketKind.Send), (false,27,NetworkPacketKind.Receive),
                (false,28,NetworkPacketKind.Connect), (false,29,NetworkPacketKind.Disconnect),
                (false,30,NetworkPacketKind.Retransmit), (false,31,NetworkPacketKind.Accept),
                (false,32,NetworkPacketKind.Reconnect), (false,34,NetworkPacketKind.Copy),
                (true,10,NetworkPacketKind.Send), (true,11,NetworkPacketKind.Receive),
                (true,26,NetworkPacketKind.Send), (true,27,NetworkPacketKind.Receive),
            };
            foreach (var c in cases)
                foreach (bool pointer32 in new[] { false, true }) CheckPacket(c.Udp, c.Opcode, c.Kind, pointer32);
            foreach (bool udp in new[] { false, true })
                foreach (ushort proto in new ushort[] { 2, 23, 65500 }) CheckFail(udp, proto, false);
            CheckFail(false, 23, true);
            CheckFail(true, 23, true);
            CheckTruncatedFail();
            CheckMissingFields();
            CheckOlderVersions();
            CheckSubscriptions();
            CheckUnsupported();
            Console.WriteLine($"Synthetic: {cases.Length} packet opcode/provider cases x 32/64-bit; TCP/UDP fail IPv4, IPv6, unknown and missing fields; V0/V1; unsupported opcodes; callback order and subscriptions.");
        }

        internal void ReleaseSyntheticSchemas()
        {
            foreach (nint ptr in s_schemaCache.Values) if (ptr != 0) Marshal.FreeHGlobal(ptr);
            s_schemaCache.Clear();
            s_cachedSchemaCache.Clear();
        }

        private unsafe void CheckPacket(bool udp, byte opcode, NetworkPacketKind kind, bool pointer32)
        {
            bool ipv6 = opcode >= 26;
            byte[] payload = PacketPayload(udp, ipv6, kind, pointer32);
            fixed (byte* data = payload)
            {
                EVENT_RECORD record = MakeRecord(udp, opcode, 2, data, payload.Length);
                if (pointer32) record.EventHeader.Flags = 0x320;
                CachedSchema schema = GetOrAddCachedSchema(&record) ?? throw new Exception($"TDH schema missing: {udp}/{opcode}");
                var reader = new EtlFileReader();
                var calls = new List<string>();
                NetworkPacketEventInfo? actual = null;
                TcpIpTransferEventInfo? legacyTransfer = null;
                TcpIpControlEventInfo? legacyControl = null;
                reader.TcpIpTransfer += (in TcpIpTransferEventInfo e) => { calls.Add("transfer"); legacyTransfer = e; };
                reader.TcpIpControl += (in TcpIpControlEventInfo e) => { calls.Add("control"); legacyControl = e; };
                void Got(string callback, NetworkPacketEventInfo e) { calls.Add(callback); actual = e; }
                reader.TcpIpPacket += e => Got("tcp", e);
                reader.UdpIpTransfer += e => Got("udp", e);
                reader.TcpIpConnection += e => Got("connection", e);
                reader.TcpIpRetransmit += e => Got("retransmit", e);
                reader.TcpIpCopy += e => Got("copy", e);
                reader.HookNetwork(DateTime.UnixEpoch, opcode, &record, schema);
                string expectedCalls = kind switch
                {
                    NetworkPacketKind.Send or NetworkPacketKind.Receive => udp ? "transfer,udp" : "transfer,tcp",
                    NetworkPacketKind.Retransmit => "control,retransmit",
                    NetworkPacketKind.Copy => "copy",
                    _ => "control,connection",
                };
                NetworkSelfTests.Assert(string.Join(',', calls) == expectedCalls, $"dispatch {udp}/{opcode}: {string.Join(',', calls)}");
                NetworkSelfTests.Assert(actual is not null, "packet missing");
                NetworkPacketEventInfo e = actual!;
                NetworkSelfTests.Assert(e.Timestamp == DateTime.UnixEpoch && e.Version == 2 && e.Opcode == opcode && e.Kind == kind && e.Protocol == (udp ? NetworkProtocol.Udp : NetworkProtocol.Tcp) && e.AddressFamily == (ipv6 ? NetworkAddressFamily.IPv6 : NetworkAddressFamily.IPv4), $"packet metadata {udp}/{opcode}");
                NetworkSelfTests.Assert(e.ProcessId == 1234 && e.Size == 5678 && e.SourcePort == 12345 && e.DestinationPort == 443 && e.SequenceNumber == 0x11223344 && e.ConnectionId == (pointer32 ? 0x87654321UL : 0x1234567887654321UL), $"packet scalar fields {udp}/{opcode}/{pointer32}: connid={e.ConnectionId:x}");
                NetworkSelfTests.Assert(e.SourceAddress!.Equals(IPAddress.Parse(ipv6 ? "2001:db8::2" : "192.0.2.2")) && e.DestinationAddress!.Equals(IPAddress.Parse(ipv6 ? "::1" : "127.0.0.1")), $"addresses {udp}/{opcode}");
                bool connect = kind is NetworkPacketKind.Connect or NetworkPacketKind.Accept;
                NetworkSelfTests.Assert(connect ? e.MaximumSegmentSize == 1460 && e.SackOption == 1 && e.TimestampOption == 2 && e.WindowScaleOption == 3 && e.ReceiveWindow == 65535 && e.ReceiveWindowScale == -1 && e.SendWindowScale == 7 : e.MaximumSegmentSize is null && e.ReceiveWindow is null && e.SendWindowScale is null, $"connection options {udp}/{opcode}");
                bool send = !udp && kind == NetworkPacketKind.Send;
                NetworkSelfTests.Assert(send ? e.SendStartTime == 101 && e.SendEndTime == 102 : e.SendStartTime is null && e.SendEndTime is null, $"send-only fields {udp}/{opcode}");
                if (legacyTransfer is { } transfer)
                    NetworkSelfTests.Assert(transfer.ProcessId == 1234 && transfer.Size == 5678 && transfer.SourcePort == 12345 && transfer.DestinationPort == 443 && transfer.IsIPv6 == ipv6 && transfer.IsLoopback == true && transfer.Direction == (kind == NetworkPacketKind.Send ? NetworkDirection.Send : NetworkDirection.Receive), $"legacy transfer {udp}/{opcode}");
                if (legacyControl is { } control)
                    NetworkSelfTests.Assert(control.ProcessId == 1234 && control.SourcePort == 12345 && control.DestinationPort == 443 && control.IsIPv6 == ipv6 && control.IsLoopback == true && control.Kind.ToString() == kind.ToString(), $"legacy control {opcode}");
            }
        }

        private unsafe void CheckFail(bool udp, ushort proto, bool missing)
        {
            byte[] payload = [(byte)proto, (byte)(proto >> 8), 6, 0];
            fixed (byte* data = payload)
            {
                EVENT_RECORD record = MakeRecord(udp, 17, 2, data, payload.Length);
                CachedSchema schema = GetOrAddCachedSchema(&record) ?? throw new Exception("fail schema missing");
                if (missing) schema = Without(schema, "Proto", "FailureCode");
                var reader = new EtlFileReader(); var calls = new List<string>(); NetworkFailEventInfo? result = null;
                reader.TcpIpControl += (in TcpIpControlEventInfo e) => { calls.Add("control"); NetworkSelfTests.Assert(e.Kind == TcpIpControlKind.Fail && e.FailureCode == (missing ? 0u : 6u) && !e.IsIPv6 && e.AddressFamily is null && e.ProcessId == 0 && e.SourcePort == 0, "legacy fail"); };
                void Got(in NetworkFailEventInfo e) { calls.Add("fail"); result = e; }
                if (udp) reader.UdpIpFail += Got; else reader.TcpIpFail += Got;
                reader.HookNetwork(DateTime.UnixEpoch, 17, &record, schema);
                NetworkSelfTests.Assert(string.Join(',', calls) == (udp ? "fail" : "control,fail") && result.HasValue, "fail order");
                NetworkFailEventInfo e = result!.Value;
                NetworkSelfTests.Assert(e.Version == 2 && e.Opcode == 17 && e.Timestamp == DateTime.UnixEpoch && e.Protocol == (udp ? NetworkProtocol.Udp : NetworkProtocol.Tcp), "fail metadata");
                NetworkSelfTests.Assert(missing ? e.RawProto is null && e.AddressFamily is null && e.FailureCode is null : e.RawProto == proto && (ushort?)e.AddressFamily == proto && e.FailureCode == 6, $"fail fields {udp}/{proto}/{missing}");
            }
        }

        private unsafe void CheckTruncatedFail()
        {
            foreach (bool udp in new[] { false, true })
            {
                byte[] payload = [23, 0];
                fixed (byte* data = payload)
                {
                    EVENT_RECORD record = MakeRecord(udp, 17, 2, data, payload.Length);
                    CachedSchema schema = GetOrAddCachedSchema(&record)!;
                    var reader = new EtlFileReader(); NetworkFailEventInfo? result = null;
                    void Got(in NetworkFailEventInfo e) => result = e;
                    if (udp) reader.UdpIpFail += Got; else reader.TcpIpFail += Got;
                    reader.HookNetwork(DateTime.UnixEpoch, 17, &record, schema);
                    NetworkSelfTests.Assert(result is { RawProto: 23, AddressFamily: NetworkAddressFamily.IPv6, FailureCode: null }, $"truncated fail {udp}");
                }
            }
        }

        private unsafe void CheckMissingFields()
        {
            byte[] payload = PacketPayload(false, false, NetworkPacketKind.Connect);
            fixed (byte* data = payload)
            {
                EVENT_RECORD record = MakeRecord(false, 12, 2, data, payload.Length);
                CachedSchema schema = Without(GetOrAddCachedSchema(&record)!, "PID", "size", "saddr", "daddr", "sport", "dport", "seqnum", "connid", "mss", "rcvwin");
                var reader = new EtlFileReader(); NetworkPacketEventInfo? result = null; TcpIpControlEventInfo? old = null;
                reader.TcpIpControl += (in TcpIpControlEventInfo e) => old = e;
                reader.TcpIpConnection += e => result = e;
                reader.HookNetwork(DateTime.UnixEpoch, 12, &record, schema);
                NetworkSelfTests.Assert(result is { ProcessId: null, Size: null, SourceAddress: null, DestinationAddress: null, SourcePort: null, DestinationPort: null, SequenceNumber: null, ConnectionId: null, MaximumSegmentSize: null, ReceiveWindow: null, SackOption: 1 }, "missing packet fields");
                NetworkSelfTests.Assert(old is { ProcessId: 0, SourcePort: 0, DestinationPort: 0, IsLoopback: null }, "legacy missing fields");
            }
        }

        private unsafe void CheckOlderVersions()
        {
            foreach (bool udp in new[] { false, true })
            foreach (byte version in new byte[] { 0, 1 })
            {
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                byte[] source = [192, 0, 2, 2]; byte[] destination = [127, 0, 0, 1];
                byte[] sport = [0x30, 0x39]; byte[] dport = [0x01, 0xbb];
                if (version == 1)
                {
                    writer.Write(1234u); writer.Write(5678u); writer.Write(destination); writer.Write(source); writer.Write(dport); writer.Write(sport);
                }
                else if (udp)
                {
                    writer.Write(0x1234567887654321UL); writer.Write(source); writer.Write(sport); writer.Write((ushort)5678); writer.Write(destination); writer.Write(dport); writer.Write((ushort)321);
                }
                else
                {
                    writer.Write(destination); writer.Write(source); writer.Write(dport); writer.Write(sport); writer.Write(5678u); writer.Write(1234u);
                }
                byte[] payload = stream.ToArray();
                fixed (byte* data = payload)
                {
                    EVENT_RECORD record = MakeRecord(udp, 10, version, data, payload.Length);
                    CachedSchema schema = GetOrAddCachedSchema(&record) ?? throw new Exception($"older TDH schema missing {udp}/{version}");
                    var reader = new EtlFileReader(); NetworkPacketEventInfo? result = null;
                    if (udp) reader.UdpIpTransfer += e => result = e; else reader.TcpIpPacket += e => result = e;
                    reader.HookNetwork(DateTime.UnixEpoch, 10, &record, schema);
                    NetworkSelfTests.Assert(result is { Version: var v, Size: 5678, SourcePort: 12345, DestinationPort: 443, SequenceNumber: null, ConnectionId: null, SendStartTime: null } && v == version, $"older packet {udp}/{version}");
                    NetworkSelfTests.Assert(result!.SourceAddress!.Equals(IPAddress.Parse("192.0.2.2")) && result.DestinationAddress!.Equals(IPAddress.Parse("127.0.0.1")), $"older addresses {udp}/{version}");
                    if (udp && version == 0)
                        NetworkSelfTests.Assert(result.ProcessId is null && result.DestinationSize == 321 && result.AddressObjectContext == 0x1234567887654321UL, "UDP V0 fields");
                    else NetworkSelfTests.Assert(result.ProcessId == 1234 && result.DestinationSize is null && result.AddressObjectContext is null, $"older PID {udp}/{version}");
                }
            }
        }

        private unsafe void CheckSubscriptions()
        {
            foreach (bool udp in new[] { false, true })
            {
                byte[] payload = PacketPayload(udp, false, NetworkPacketKind.Send);
                fixed (byte* data = payload)
                {
                    EVENT_RECORD record = MakeRecord(udp, 10, 2, data, payload.Length);
                    CachedSchema schema = GetOrAddCachedSchema(&record)!;
                    var reader = new EtlFileReader();
                    int legacy = 0, typed = 0;
                    TcpIpTransferEventHandler old = (in TcpIpTransferEventInfo _) => legacy++;
                    NetworkPacketEventHandler current = _ => typed++;
                    reader.TcpIpTransfer += old;
                    reader.HookNetwork(DateTime.UnixEpoch, 10, &record, schema);
                    NetworkSelfTests.Assert(legacy == 1 && typed == 0, "legacy-only subscription");
                    reader.TcpIpTransfer -= old;
                    if (udp) reader.UdpIpTransfer += current; else reader.TcpIpPacket += current;
                    reader.HookNetwork(DateTime.UnixEpoch, 10, &record, schema);
                    NetworkSelfTests.Assert(legacy == 1 && typed == 1, "typed-only subscription");
                    if (udp) reader.UdpIpTransfer -= current; else reader.TcpIpPacket -= current;
                    reader.HookNetwork(DateTime.UnixEpoch, 10, &record, schema);
                    NetworkSelfTests.Assert(legacy == 1 && typed == 1, "unsubscribed callback");
                }
            }
        }

        private unsafe void CheckUnsupported()
        {
            byte[] payload = PacketPayload(false, false, NetworkPacketKind.Send);
            fixed (byte* data = payload)
            {
                EVENT_RECORD record = MakeRecord(false, 10, 2, data, payload.Length);
                CachedSchema schema = GetOrAddCachedSchema(&record)!;
                var reader = new EtlFileReader(); int calls = 0;
                reader.TcpIpTransfer += (in TcpIpTransferEventInfo _) => calls++;
                reader.TcpIpControl += (in TcpIpControlEventInfo _) => calls++;
                reader.TcpIpPacket += _ => calls++; reader.UdpIpTransfer += _ => calls++;
                reader.TcpIpConnection += _ => calls++; reader.TcpIpRetransmit += _ => calls++; reader.TcpIpCopy += _ => calls++;
                foreach (byte opcode in new byte[] { 0, 19, 33, 35, 255 }) reader.HookNetwork(DateTime.UnixEpoch, opcode, &record, schema);
                record.EventHeader.ProviderId = s_udpIpProviderId;
                foreach (byte opcode in new byte[] { 12, 13, 14, 15, 16, 18, 28, 29, 30, 31, 32, 34 }) reader.HookNetwork(DateTime.UnixEpoch, opcode, &record, schema);
                record.EventHeader.ProviderId = Guid.Empty;
                reader.HookNetwork(DateTime.UnixEpoch, 10, &record, schema);
                NetworkSelfTests.Assert(calls == 0, "unsupported opcode/provider was dispatched");
            }
        }

        private static CachedSchema Without(CachedSchema source, params string[] names) => new()
        {
            NativeInfoPtr = source.NativeInfoPtr,
            Properties = source.Properties.Where(p => !names.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value),
        };

        private unsafe EVENT_RECORD MakeRecord(bool udp, byte opcode, byte version, byte* data, int length)
        {
            EVENT_RECORD record = default;
            record.EventHeader.ProviderId = udp ? s_udpIpProviderId : s_tcpIpProviderId;
            record.EventHeader.Flags = 0x350;
            record.EventHeader.EventDescriptor.Version = version;
            record.EventHeader.EventDescriptor.Opcode = opcode;
            record.UserData = (nint)data;
            record.UserDataLength = checked((ushort)length);
            return record;
        }

        private static byte[] PacketPayload(bool udp, bool ipv6, NetworkPacketKind kind, bool pointer32 = false)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(1234u); writer.Write(5678u);
            writer.Write(IPAddress.Parse(ipv6 ? "::1" : "127.0.0.1").GetAddressBytes());
            writer.Write(IPAddress.Parse(ipv6 ? "2001:db8::2" : "192.0.2.2").GetAddressBytes());
            writer.Write(new byte[] { 0x01, 0xbb, 0x30, 0x39 });
            if (!udp && kind is NetworkPacketKind.Connect or NetworkPacketKind.Accept)
            {
                writer.Write((ushort)1460); writer.Write((ushort)1); writer.Write((ushort)2); writer.Write((ushort)3);
                writer.Write(65535u); writer.Write((short)-1); writer.Write((short)7);
            }
            else if (!udp && kind == NetworkPacketKind.Send) { writer.Write(101u); writer.Write(102u); }
            writer.Write(0x11223344u);
            if (pointer32) writer.Write(0x87654321u); else writer.Write(0x1234567887654321UL);
            return stream.ToArray();
        }
    }
}
