using System.Text;
using QSoft.ETW;

try
{
    var reader = new EtlFileReader();
    reader.RunTcpipDiagnosticSelfTests();
    if (args.Length > 0) reader.CheckTcpipDiagnosticTrace(args[0]);
    Console.WriteLine("TCPIP diagnostic self-tests passed.");
    return 0;
}
catch (Exception error) { Console.Error.WriteLine(error); return 1; }

namespace QSoft.ETW
{
    public sealed partial class EtlFileReader
    {
        private static void AssertTcpip(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        internal unsafe void RunTcpipDiagnosticSelfTests()
        {
            (ushort Id, byte Version, TcpipDiagnosticKind Kind)[] cases =
            [
                (1001,0,TcpipDiagnosticKind.EndpointCreate), (1002,0,TcpipDiagnosticKind.ConnectRequest),
                (1005,0,TcpipDiagnosticKind.BindFailure), (1005,1,TcpipDiagnosticKind.BindFailure),
                (1006,0,TcpipDiagnosticKind.BindFailure), (1006,1,TcpipDiagnosticKind.BindFailure), (1007,0,TcpipDiagnosticKind.BindFailure), (1007,1,TcpipDiagnosticKind.BindFailure),
                (1008,0,TcpipDiagnosticKind.Bind), (1008,1,TcpipDiagnosticKind.Bind), (1009,0,TcpipDiagnosticKind.EndpointClose), (1009,1,TcpipDiagnosticKind.EndpointClose),
                (1010,0,TcpipDiagnosticKind.EndpointCreateFailure), (1010,1,TcpipDiagnosticKind.EndpointCreateFailure),
                (1011,0,TcpipDiagnosticKind.EndpointCreateFailure), (1011,1,TcpipDiagnosticKind.EndpointCreateFailure), (1012,0,TcpipDiagnosticKind.EndpointCreateFailure), (1012,1,TcpipDiagnosticKind.EndpointCreateFailure),
                (1013,0,TcpipDiagnosticKind.EndpointCreate), (1013,1,TcpipDiagnosticKind.EndpointCreate), (1013,2,TcpipDiagnosticKind.EndpointCreate),
                (1014,0,TcpipDiagnosticKind.AcceptFailure), (1014,1,TcpipDiagnosticKind.AcceptFailure), (1015,0,TcpipDiagnosticKind.AcceptFailure), (1016,0,TcpipDiagnosticKind.AcceptFailure), (1016,1,TcpipDiagnosticKind.AcceptFailure), (1017,0,TcpipDiagnosticKind.Accept), (1017,1,TcpipDiagnosticKind.Accept),
                (1018,0,TcpipDiagnosticKind.ConnectFailure), (1018,1,TcpipDiagnosticKind.ConnectFailure), (1019,0,TcpipDiagnosticKind.ConnectFailure), (1019,1,TcpipDiagnosticKind.ConnectFailure),
                (1020,0,TcpipDiagnosticKind.ConnectFailure), (1020,1,TcpipDiagnosticKind.ConnectFailure), (1021,0,TcpipDiagnosticKind.ConnectFailure), (1021,1,TcpipDiagnosticKind.ConnectFailure),
                (1046,0,TcpipDiagnosticKind.RetransmitTimeout), (1046,1,TcpipDiagnosticKind.RetransmitTimeout),
                (1077,0,TcpipDiagnosticKind.Retransmit), (1127,0,TcpipDiagnosticKind.AddressAdded), (1128,0,TcpipDiagnosticKind.AddressRemoved),
                (1145,0,TcpipDiagnosticKind.RouteAdded), (1145,1,TcpipDiagnosticKind.RouteAdded),
                (1146,0,TcpipDiagnosticKind.RouteRemoved), (1146,1,TcpipDiagnosticKind.RouteRemoved),
                (1147,0,TcpipDiagnosticKind.RouteChanged), (1147,1,TcpipDiagnosticKind.RouteChanged),
                (1186,0,TcpipDiagnosticKind.Retransmit), (1187,0,TcpipDiagnosticKind.Retransmit), (1351,0,TcpipDiagnosticKind.Retransmit), (1351,1,TcpipDiagnosticKind.RetransmitTimeout),
                (1415,0,TcpipDiagnosticKind.Retransmit), (1418,0,TcpipDiagnosticKind.Retransmit), (1419,0,TcpipDiagnosticKind.Retransmit), (1421,0,TcpipDiagnosticKind.Retransmit),
                (1214,0,TcpipDiagnosticKind.Drop), (1215,0,TcpipDiagnosticKind.Drop), (1215,1,TcpipDiagnosticKind.Drop), (1215,2,TcpipDiagnosticKind.Drop),
                (1423,0,TcpipDiagnosticKind.Drop), (1423,1,TcpipDiagnosticKind.Drop), (1478,0,TcpipDiagnosticKind.Drop),
            ];
            foreach (var test in cases) foreach (bool pointer32 in new[] { true, false }) CheckTcpipEvent(test.Id, test.Version, test.Kind, pointer32);
            AssertTcpip(GetTcpipDiagnosticKind(1001, 1) == TcpipDiagnosticKind.Other && GetTcpipDiagnosticKind(1146, 2) == TcpipDiagnosticKind.Other, "unknown version");
            AssertTcpip(GetTcpipDiagnosticKind(1015, 1) == TcpipDiagnosticKind.Other && GetTcpipDiagnosticKind(1351, 2) == TcpipDiagnosticKind.Other && GetTcpipDiagnosticKind(1214, 1) == TcpipDiagnosticKind.Other && GetTcpipDiagnosticKind(1215, 3) == TcpipDiagnosticKind.Other && GetTcpipDiagnosticKind(1423, 2) == TcpipDiagnosticKind.Other && GetTcpipDiagnosticKind(1478, 1) == TcpipDiagnosticKind.Other, "new unknown versions");
            CheckTcpipUnknown();
            Console.WriteLine($"Synthetic: {cases.Length} ID/version cases x 32/64-bit, manifest fields, socket addresses and truncation.");
        }
        private unsafe void CheckTcpipEvent(ushort id, byte version, TcpipDiagnosticKind kind, bool pointer32)
        {
            EVENT_RECORD record = MakeTcpipRecord(id, version, pointer32);
            nint ptr = GetOrAddSchema((nint)(&record), in record.EventHeader);
            AssertTcpip(ptr != 0, $"schema missing {id}/{version}");
            UsbEventSchema schema = UsbEventSchema.Create(ptr);
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
            foreach (UsbSchemaProperty property in schema.Properties.Take(schema.TopLevelPropertyCount))
            {
                AssertTcpip(!property.IsArray && !property.IsStruct, $"unexpected layout {id}/{property.FullName}");
                switch (property.InType)
                {
                    case TdhInType.UInt8: writer.Write((byte)7); break;
                    case TdhInType.UInt32: writer.Write(property.FullName.EndsWith("Length", StringComparison.Ordinal) && property.FullName != "DestinationPrefixLength" ? 16u : 1234u); break;
                    case TdhInType.UInt64: writer.Write(123456UL); break;
                    case TdhInType.Pointer: if (pointer32) writer.Write(0x12345678u); else writer.Write(0x12345678UL); break;
                    case TdhInType.AnsiString: writer.Write(Encoding.ASCII.GetBytes("test\0")); break;
                    case TdhInType.Binary: writer.Write(new byte[] { 2, 0, 0x1F, 0x90, 127, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0 }); break;
                    default: throw new InvalidOperationException($"unexpected type {id}/{property.FullName}/{property.InType}");
                }
            }
            byte[] payload = stream.ToArray();
            fixed (byte* bytes = payload)
            {
                record.UserData = (nint)bytes; record.UserDataLength = (ushort)payload.Length;
                var reader = new EtlFileReader(); reader.SubscribeManifestEvents(s_tcpipDiagnosticProviderId, id); var order = new List<string>();
                reader.ManifestEvent += (in ManifestEventInfo data) => { order.Add("manifest"); AssertTcpip(data.IsFullyDecoded, $"manifest {id}"); };
                reader.TcpipDiagnostic += (in TcpipDiagnosticEventInfo e) =>
                {
                    order.Add("tcpip"); AssertTcpip(e.EventId == id && e.Version == version && e.Kind == kind && e.IsFullyDecoded && e.RawTimestamp == 123 && e.Payload.SequenceEqual(payload), $"event {id}/{version}");
                    AssertTcpip(e.Fields.Raw.Count == schema.TopLevelPropertyCount, $"fields {id}");
                    if (e.Fields.Raw.ContainsKey("LocalAddress")) AssertTcpip(e.Fields.LocalAddress?.Address.ToString() == "127.0.0.1" && e.Fields.LocalAddress.Port == 8080, $"local address {id}");
                    if (e.Fields.Raw.ContainsKey("Tcb")) AssertTcpip(e.Fields.Tcb == 0x12345678, $"TCB {id}");
                    if (e.Fields.Raw.ContainsKey("Status")) AssertTcpip(e.Fields.Status == 1234, $"status {id}");
                    if (e.Fields.Raw.ContainsKey("RexmitCount")) AssertTcpip(e.Fields.RetransmitCount == 1234, $"retransmit {id}");
                    if (e.Fields.Raw.ContainsKey("Metric")) AssertTcpip(e.Fields.RouteMetric == 1234, $"route {id}");
                    if (e.Fields.Raw.ContainsKey("LocalSockAddr")) AssertTcpip(e.Fields.LocalAddress?.Address.ToString() == "127.0.0.1" && e.Fields.RemoteAddress?.Port == 8080, $"drop socket {id}");
                    if (kind == TcpipDiagnosticKind.Drop && (e.Fields.Raw.ContainsKey("Reason") || e.Fields.Raw.ContainsKey("DropReason"))) AssertTcpip(e.Fields.DropReason == 1234, $"drop reason {id}");
                    if (kind != TcpipDiagnosticKind.Drop) AssertTcpip(e.Fields.DropReason is null, $"non-drop reason {id}");
                    if (e.Fields.Raw.ContainsKey("PacketCount")) AssertTcpip(e.Fields.PacketCount == 1234, $"packet count {id}");
                    if (e.Fields.Raw.ContainsKey("PathDirection")) AssertTcpip(e.Fields.PathDirection == 1234, $"direction {id}");
                    if (e.Fields.Raw.ContainsKey("IPTransportProtocol")) AssertTcpip(e.Fields.TransportProtocol == 1234, $"transport {id}");
                    if (e.Fields.Raw.ContainsKey("IfIndex") || e.Fields.Raw.ContainsKey("Interface")) AssertTcpip(e.Fields.InterfaceIndex == 1234, $"interface {id}");
                    if (e.Fields.Raw.ContainsKey("IcmpType")) AssertTcpip(e.Fields.IcmpType == 1234 && e.Fields.IcmpCode == 1234, $"ICMP {id}");
                    if (e.Fields.Raw.ContainsKey("SourceAddress")) AssertTcpip(e.Fields.SourceAddressHex == "02001F907F0000010000000000000000" && e.Fields.DestinationAddressHex == "02001F907F0000010000000000000000", $"drop addresses {id}");
                };
                bool handled = false; reader.DispatchEarlyProviders(DateTime.UnixEpoch, 123, &record, ref handled);
                AssertTcpip(handled && string.Join(',', order) == "manifest,tcpip" && reader._usbFields.Count == 0, $"dispatch {id}");
                var truncated = new EtlFileReader(); bool incomplete = false;
                truncated.TcpipDiagnostic += (in TcpipDiagnosticEventInfo e) => incomplete = !e.IsFullyDecoded;
                record.UserDataLength--; handled = false; truncated.HookTcpipDiagnostic(DateTime.UnixEpoch, 0, &record, ref handled);
                AssertTcpip(handled && incomplete, $"truncated {id}");
            }
        }
        private unsafe void CheckTcpipUnknown()
        {
            EVENT_RECORD record = MakeTcpipRecord(65535, 0, false); var reader = new EtlFileReader(); int count = 0;
            reader.TcpipDiagnostic += (in TcpipDiagnosticEventInfo e) => { count++; AssertTcpip(e.Kind == TcpipDiagnosticKind.Other && !e.IsFullyDecoded && e.Fields.Status is null, "unknown"); };
            bool handled = false; reader.HookTcpipDiagnostic(DateTime.UnixEpoch, 0, &record, ref handled);
            AssertTcpip(handled && count == 1, "unknown dispatch"); record.EventHeader.ProviderId = Guid.Empty; handled = false;
            reader.HookTcpipDiagnostic(DateTime.UnixEpoch, 0, &record, ref handled); AssertTcpip(!handled && count == 1, "wrong provider");
            var schema = new UsbEventSchema { TaskName = "", OpcodeName = "", TopLevelPropertyCount = 1, Properties = [new UsbSchemaProperty { FullName = "Status", Flags = 0, InType = TdhInType.UInt64, OutType = 0, Count = 1, Length = 0 }] };
            var fields = new UsbEventFields(); fields.Set("Status", new UsbFieldValue(UsbFieldKind.Integer, 1, null, false));
            AssertTcpip(new TcpipDiagnosticFields(fields, schema).Status is null, "wrong type");
            var reasonSchema = new UsbEventSchema { TaskName = "", OpcodeName = "", TopLevelPropertyCount = 1, Properties = [new UsbSchemaProperty { FullName = "Reason", Flags = 0, InType = TdhInType.UInt32, OutType = 0, Count = 1, Length = 0 }] };
            var reasonFields = new UsbEventFields(); reasonFields.Set("Reason", new UsbFieldValue(UsbFieldKind.Integer, 7, null, false));
            AssertTcpip(new TcpipDiagnosticFields(reasonFields, reasonSchema).DropReason is null && new TcpipDiagnosticFields(reasonFields, reasonSchema, TcpipDiagnosticKind.Drop).DropReason == 7, "reason classification");
            var addressSchema = new UsbEventSchema { TaskName = "", OpcodeName = "", TopLevelPropertyCount = 1, Properties = [new UsbSchemaProperty { FullName = "LocalAddress", Flags = 0, InType = TdhInType.Binary, OutType = 0, Count = 1, Length = 28 }] };
            var addressFields = new UsbEventFields();
            addressFields.Set("LocalAddress", new UsbFieldValue(UsbFieldKind.Text, 0, "170001BB0000000020010DB800000000000000000000000103000000", false));
            var address = new TcpipDiagnosticFields(addressFields, addressSchema).LocalAddress;
            AssertTcpip(address?.Address.ToString() == "2001:db8::1%3" && address.Port == 443 && address.ScopeId == 3, "IPv6 socket");
            addressFields.Set("LocalAddress", new UsbFieldValue(UsbFieldKind.Text, 0, "170001BB", false));
            AssertTcpip(new TcpipDiagnosticFields(addressFields, addressSchema).LocalAddress is null, "truncated IPv6 socket");
            var throwing = new EtlFileReader(); throwing.TcpipDiagnostic += (in TcpipDiagnosticEventInfo _) => throw new InvalidOperationException("subscriber");
            record = MakeTcpipRecord(1001, 0, false);
            try { throwing.HookTcpipDiagnostic(DateTime.UnixEpoch, 0, &record, ref handled); throw new Exception("exception swallowed"); }
            catch (InvalidOperationException e) when (e.Message == "subscriber") { }
            AssertTcpip(throwing._usbFields.Count == 0, "callback cleanup");
        }
        private static EVENT_RECORD MakeTcpipRecord(ushort id, byte version, bool pointer32)
        {
            EVENT_RECORD record = default; record.EventHeader.ProviderId = s_tcpipDiagnosticProviderId;
            record.EventHeader.Flags = pointer32 ? (ushort)0x20 : (ushort)0x40;
            record.EventHeader.EventDescriptor.Id = id; record.EventHeader.EventDescriptor.Version = version;
            return record;
        }
        internal void CheckTcpipDiagnosticTrace(string path)
        {
            long count = 0, decoded = 0, target = 0, targetDecoded = 0, addresses = 0; var ids = new Dictionary<ushort, long>();
            TcpipDiagnostic += (in TcpipDiagnosticEventInfo e) =>
            {
                count++; if (e.IsFullyDecoded) decoded++; ids[e.EventId] = ids.GetValueOrDefault(e.EventId) + 1;
                if (e.Kind != TcpipDiagnosticKind.Other) { target++; if (e.IsFullyDecoded) targetDecoded++; }
                if (e.EventId == 1002 && e.Version == 0 && e.IsFullyDecoded)
                {
                    AssertTcpip(e.Fields.Tcb.HasValue && e.Fields.LocalAddress is not null && e.Fields.RemoteAddress is not null, "real connect fields");
                    addresses++;
                }
            };
            ProcessFile(path); Console.WriteLine($"TCPIP events={count}, decoded={decoded}, targeted={target}, targeted decoded={targetDecoded}, connect addresses={addresses}: " + string.Join(", ", ids.OrderBy(x => x.Key).Select(x => $"{x.Key}:{x.Value}")));
            AssertTcpip(count > 0 && target > 0 && target == targetDecoded && addresses > 0, "missing or incomplete targeted events");
        }
    }
}
