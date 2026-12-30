using System.Text;
using QSoft.ETW;

try
{
    var reader = new EtlFileReader();
    reader.RunWheaSelfTests();
    if (args.Length != 0) reader.CheckWheaTrace(args[0]);
    Console.WriteLine("WHEA self-tests passed.");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}

namespace QSoft.ETW
{
    public sealed partial class EtlFileReader
    {
        private static void AssertWhea(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        internal unsafe void RunWheaSelfTests()
        {
            ushort[] ids = [1, 2, 3, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49];
            int count = 0;
            foreach (ushort id in ids)
            foreach (byte version in id is 16 or 17 or 40 or 41 ? new byte[] { 0, 1 } : new byte[] { 0 })
            foreach (bool pointer32 in new[] { true, false })
            {
                CheckWheaEvent(id, version, pointer32);
                count++;
            }
            CheckWheaUnknownAndTypes();
            Console.WriteLine($"Synthetic: {count} event/version/pointer combinations, all manifest fields, truncation and callback order.");
        }

        private unsafe void CheckWheaEvent(ushort id, byte version, bool pointer32)
        {
            EVENT_RECORD record = MakeWheaRecord(id, version, pointer32);
            nint ptr = GetOrAddSchema((nint)(&record), in record.EventHeader);
            AssertWhea(ptr != 0, $"TDH schema missing: {id}/{version}");
            UsbEventSchema schema = UsbEventSchema.Create(ptr);
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            var expected = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (UsbSchemaProperty property in schema.Properties.Take(schema.TopLevelPropertyCount))
            {
                AssertWhea(!property.IsArray && !property.IsStruct, $"unexpected layout {id}/{property.FullName}");
                switch (property.InType)
                {
                    case TdhInType.UInt8: writer.Write((byte)7); expected.Add(property.FullName, 7UL); break;
                    case TdhInType.UInt16: writer.Write((ushort)123); expected.Add(property.FullName, 123UL); break;
                    case TdhInType.UInt32:
                    case TdhInType.HexInt32:
                        uint number = property.FullName == "Length" ? 5u : 1234u;
                        writer.Write(number); expected.Add(property.FullName, (ulong)number); break;
                    case TdhInType.UInt64:
                    case TdhInType.HexInt64: writer.Write(0x123456789UL); expected.Add(property.FullName, 0x123456789UL); break;
                    case TdhInType.Guid:
                        Guid guid = new("00112233-4455-6677-8899-aabbccddeeff");
                        writer.Write(guid.ToByteArray()); expected.Add(property.FullName, guid.ToString()); break;
                    case TdhInType.AnsiString:
                        int ansiLength = property.Length;
                        AssertWhea(ansiLength > 4, $"unexpected ANSI length {id}");
                        byte[] ansi = new byte[ansiLength]; Encoding.ASCII.GetBytes("FRU").CopyTo(ansi, 0);
                        writer.Write(ansi); expected.Add(property.FullName, "FRU"); break;
                    case TdhInType.UnicodeString:
                        int chars = property.Length;
                        AssertWhea(chars > 4, $"unexpected Unicode length {id}");
                        byte[] text = new byte[chars * 2]; Encoding.Unicode.GetBytes("PCI").CopyTo(text, 0);
                        writer.Write(text); expected.Add(property.FullName, "PCI"); break;
                    case TdhInType.Binary:
                        int length = (property.Flags & PROPERTY_FLAGS.PropertyParamLength) != 0 ? 5 : property.Length;
                        byte[] binary = Enumerable.Range(1, length).Select(x => (byte)x).ToArray();
                        writer.Write(binary); expected.Add(property.FullName, Convert.ToHexString(binary)); break;
                    default: throw new InvalidOperationException($"unexpected type {id}/{property.FullName}/{property.InType}");
                }
            }
            byte[] payload = stream.ToArray();
            fixed (byte* bytes = payload)
            {
                record.UserData = (nint)bytes; record.UserDataLength = (ushort)payload.Length;
                var reader = new EtlFileReader();
                reader.SubscribeManifestEvents(s_wheaProviderId, id);
                var order = new List<string>();
                reader.ManifestEvent += (in ManifestEventInfo data) => { order.Add("manifest"); AssertWhea(data.IsFullyDecoded, $"manifest {id}/{version}"); };
                reader.Whea += (in WheaEventInfo data) =>
                {
                    order.Add("whea");
                    AssertWhea(data.Timestamp == DateTime.UnixEpoch && data.RawTimestamp == 123 && data.ProcessId == 88 && data.ThreadId == 99 && data.EventId == id && data.Version == version && data.IsFullyDecoded, $"metadata {id}/{version}");
                    AssertWhea(data.Kind != WheaEventKind.Other && data.Disposition != WheaErrorDisposition.Unknown && data.Fields.Raw.Count == expected.Count && data.Payload.SequenceEqual(payload), $"fields {id}/{version}");
                    foreach ((string name, object value) in expected)
                    {
                        AssertWhea(data.Fields.Raw.TryGetValue(name, out UsbFieldValue actual), $"missing {id}/{version}/{name}");
                        AssertWhea(Equals(value, actual.Kind == UsbFieldKind.Integer ? actual.RawBits : actual.Text), $"value {id}/{version}/{name}");
                    }
                    if (expected.ContainsKey("RawData")) AssertWhea(data.Fields.RawDataHex == "0102030405" && data.Fields.Length == 5, $"raw data {id}/{version}");
                    else AssertWhea(data.Fields.RawDataHex is null, $"absent raw data {id}/{version}");
                    if (expected.ContainsKey("ValidBits")) AssertWhea(data.Fields.ValidBits == 0x123456789UL && data.Fields.FruText == "FRU", $"common {id}/{version}");
                    if (id is 16 or 17 or 40 or 41) AssertWhea(data.Fields.VendorId == 1234 && data.Fields.HeaderLogHex == "0102030405060708090A0B0C0D0E0F10" && (version == 0 ? data.Fields.Slot == 1234 && data.Fields.PrimaryDeviceName is null : data.Fields.Slot is null && data.Fields.PrimaryDeviceName == "PCI"), $"PCIe version {id}/{version}");
                    if (id is 18 or 19) AssertWhea(data.Fields.ApicId == 1234 && data.Fields.McaBank == 1234 && data.Fields.MciStat == 0x123456789UL, $"processor {id}");
                    if (id is 22 or 23 or 46 or 47) AssertWhea(data.Fields.PhysicalAddress == 0x123456789UL && data.Fields.Node == 1234, $"memory {id}");
                };
                bool handled = false;
                reader.DispatchEarlyProviders(DateTime.UnixEpoch, 123, &record, ref handled);
                AssertWhea(handled && string.Join(',', order) == "manifest,whea" && reader._usbFields.Count == 0, $"dispatch {id}/{version}");
                var truncated = new EtlFileReader(); bool incomplete = false;
                truncated.Whea += (in WheaEventInfo data) => incomplete = !data.IsFullyDecoded;
                record.UserDataLength--; handled = false;
                truncated.HookWhea(DateTime.UnixEpoch, 0, &record, ref handled);
                AssertWhea(handled && incomplete, $"truncated {id}/{version}");
            }
        }

        private unsafe void CheckWheaUnknownAndTypes()
        {
            AssertWhea(GetWheaClassification(28, 0).Disposition == WheaErrorDisposition.Corrected && GetWheaClassification(29, 0).Disposition == WheaErrorDisposition.Serious, "ARM disposition");
            AssertWhea(GetWheaClassification(16, 2).Disposition == WheaErrorDisposition.Unknown && GetWheaClassification(18, 1).Kind == WheaEventKind.Other, "unknown version");
            EVENT_RECORD record = MakeWheaRecord(65535, 0, false);
            var reader = new EtlFileReader(); int count = 0;
            reader.Whea += (in WheaEventInfo data) => { count++; AssertWhea(!data.IsFullyDecoded && data.Kind == WheaEventKind.Other && data.Fields.ErrorSource is null, "unknown event"); };
            bool handled = false;
            reader.HookWhea(DateTime.UnixEpoch, 0, &record, ref handled);
            AssertWhea(handled && count == 1, "unknown dispatch");
            record.EventHeader.ProviderId = Guid.Empty; handled = false;
            reader.HookWhea(DateTime.UnixEpoch, 0, &record, ref handled);
            AssertWhea(!handled && count == 1, "wrong provider");
            var schema = new UsbEventSchema { TaskName = "", OpcodeName = "", TopLevelPropertyCount = 1, Properties = [new UsbSchemaProperty { FullName = "ErrorSource", Flags = 0, InType = TdhInType.UInt64, OutType = 0, Count = 1, Length = 0 }] };
            var raw = new UsbEventFields(); raw.Set("ErrorSource", new UsbFieldValue(UsbFieldKind.Integer, 1, null, false));
            AssertWhea(new WheaEventFields(raw, schema).ErrorSource is null, "type mismatch");
            record = MakeWheaRecord(1, 0, false);
            var throwing = new EtlFileReader();
            throwing.Whea += (in WheaEventInfo _) => throw new InvalidOperationException("subscriber");
            try { throwing.HookWhea(DateTime.UnixEpoch, 0, &record, ref handled); throw new Exception("exception swallowed"); }
            catch (InvalidOperationException e) when (e.Message == "subscriber") { }
            AssertWhea(throwing._usbFields.Count == 0, "callback cleanup");
        }

        private static EVENT_RECORD MakeWheaRecord(ushort id, byte version, bool pointer32)
        {
            EVENT_RECORD record = default;
            record.EventHeader.ProviderId = s_wheaProviderId;
            record.EventHeader.Flags = pointer32 ? (ushort)0x20 : (ushort)0x40;
            record.EventHeader.ProcessId = 88; record.EventHeader.ThreadId = 99;
            record.EventHeader.EventDescriptor.Id = id; record.EventHeader.EventDescriptor.Version = version;
            return record;
        }

        internal void CheckWheaTrace(string path)
        {
            long count = 0, decoded = 0;
            Whea += (in WheaEventInfo e) => { count++; if (e.IsFullyDecoded) decoded++; };
            ProcessFile(path);
            Console.WriteLine($"ETL WHEA events={count}, decoded={decoded}");
        }
    }
}
