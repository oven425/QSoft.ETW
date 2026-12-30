using System.Text;
using QSoft.ETW;

try
{
    var reader = new EtlFileReader();
    reader.RunStorageSelfTests();
    if (args.Length != 0) reader.CheckStorageTrace(args[0], args.Length > 1 && args[1] == "health");
    Console.WriteLine("Storage self-tests passed.");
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
        private static void AssertStorage(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        internal unsafe void RunStorageSelfTests()
        {
            (StorageEventProvider Provider, ushort Id, byte Version, byte Opcode, StorageEventKind Kind)[] cases =
            [
                (StorageEventProvider.Disk, 1, 1, 11, StorageEventKind.Cache),
                (StorageEventProvider.Disk, 201, 1, 0, StorageEventKind.Performance),
                (StorageEventProvider.Disk, 202, 1, 100, StorageEventKind.Read),
                (StorageEventProvider.Disk, 203, 1, 100, StorageEventKind.Write),
                (StorageEventProvider.Disk, 208, 1, 101, StorageEventKind.Complete),
                (StorageEventProvider.Disk, 209, 1, 104, StorageEventKind.Retry),
                (StorageEventProvider.Disk, 210, 1, 0, StorageEventKind.Flush),
                (StorageEventProvider.Disk, 211, 1, 101, StorageEventKind.Flush),
                (StorageEventProvider.StorPort, 1, 1, 11, StorageEventKind.Reset),
                (StorageEventProvider.StorPort, 2, 1, 12, StorageEventKind.Reset),
                (StorageEventProvider.StorPort, 5, 1, 15, StorageEventKind.LinkDown),
                (StorageEventProvider.StorPort, 6, 1, 16, StorageEventKind.LinkUp),
                (StorageEventProvider.StorPort, 13, 1, 23, StorageEventKind.Performance),
                (StorageEventProvider.StorPort, 200, 2, 0, StorageEventKind.Performance),
                (StorageEventProvider.StorPort, 201, 2, 0, StorageEventKind.Performance),
                (StorageEventProvider.StorPort, 202, 2, 100, StorageEventKind.Read),
                (StorageEventProvider.StorPort, 203, 2, 100, StorageEventKind.Write),
                (StorageEventProvider.StorPort, 208, 1, 101, StorageEventKind.Complete),
                (StorageEventProvider.StorPort, 209, 1, 104, StorageEventKind.Retry),
                (StorageEventProvider.StorPort, 210, 1, 0, StorageEventKind.Flush),
                (StorageEventProvider.StorPort, 211, 1, 101, StorageEventKind.Flush),
                (StorageEventProvider.StorPort, 500, 5, 0, StorageEventKind.Timeout),
                (StorageEventProvider.StorPort, 504, 4, 0, StorageEventKind.ErrorSummary),
                (StorageEventProvider.StorPort, 509, 1, 0, StorageEventKind.Timeout),
                (StorageEventProvider.StorPort, 535, 3, 108, StorageEventKind.DeviceWarning),
                (StorageEventProvider.StorPort, 536, 3, 110, StorageEventKind.DeviceFailed),
                (StorageEventProvider.StorPort, 549, 2, 0, StorageEventKind.Error),
                (StorageEventProvider.StorPort, 558, 3, 112, StorageEventKind.DeviceFailed),
                (StorageEventProvider.StorPort, 587, 1, 142, StorageEventKind.Error),
                (StorageEventProvider.StorPort, 591, 1, 147, StorageEventKind.Error),
                (StorageEventProvider.StorPort, 592, 1, 148, StorageEventKind.Error),
            ];
            foreach (var test in cases)
            foreach (bool pointer32 in new[] { true, false })
                CheckStorageEvent(test.Provider, test.Id, test.Version, test.Opcode, test.Kind, pointer32);
            CheckStorageUnknownAndSubscriptions();
            Console.WriteLine($"Synthetic: {cases.Length} provider/version/ID cases x 32/64-bit, fields, truncation and callback order.");
        }

        private unsafe void CheckStorageEvent(StorageEventProvider provider, ushort id, byte version, byte opcode, StorageEventKind kind, bool pointer32)
        {
            EVENT_RECORD record = MakeStorageRecord(provider, id, version, opcode, pointer32);
            nint ptr = GetOrAddSchema((nint)(&record), in record.EventHeader);
            AssertStorage(ptr != 0, $"TDH schema missing: {provider}/{id}/{version}/{opcode}");
            UsbEventSchema schema = UsbEventSchema.Create(ptr);
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            var expected = new Dictionary<string, object>(StringComparer.Ordinal);
            var lengthFields = schema.Properties.Where(p => p.InType == TdhInType.Binary && (p.Flags & PROPERTY_FLAGS.PropertyParamLength) != 0)
                .Select(p => schema.Properties[p.Length].FullName).ToHashSet(StringComparer.Ordinal);
            foreach (UsbSchemaProperty property in schema.Properties.Take(schema.TopLevelPropertyCount))
            {
                AssertStorage(!property.IsArray && !property.IsStruct, $"unexpected layout {provider}/{id}/{property.FullName}");
                bool isLength = lengthFields.Contains(property.FullName);
                switch (property.InType)
                {
                    case TdhInType.UInt8: writer.Write(isLength ? (byte)5 : (byte)7); expected.Add(property.FullName, isLength ? 5UL : 7UL); break;
                    case TdhInType.UInt16: writer.Write(isLength ? (ushort)5 : (ushort)123); expected.Add(property.FullName, isLength ? 5UL : 123UL); break;
                    case TdhInType.UInt32:
                    case TdhInType.HexInt32: writer.Write(isLength ? 5u : 1234u); expected.Add(property.FullName, isLength ? 5UL : 1234UL); break;
                    case TdhInType.UInt64:
                    case TdhInType.HexInt64: writer.Write(0x123456789UL); expected.Add(property.FullName, 0x123456789UL); break;
                    case TdhInType.Boolean: writer.Write(1u); expected.Add(property.FullName, 1UL); break;
                    case TdhInType.Guid: var guid = new Guid("12345678-1234-5678-90ab-1234567890ab"); writer.Write(guid.ToByteArray()); expected.Add(property.FullName, guid.ToString()); break;
                    case TdhInType.Binary:
                        int length = (property.Flags & PROPERTY_FLAGS.PropertyParamLength) != 0 ? 5 : property.Length;
                        byte[] binary = Enumerable.Range(1, length).Select(x => (byte)x).ToArray(); writer.Write(binary); expected.Add(property.FullName, Convert.ToHexString(binary)); break;
                    case TdhInType.Pointer:
                        if (pointer32) writer.Write(0x12345678u); else writer.Write(0x12345678UL);
                        expected.Add(property.FullName, 0x12345678UL); break;
                    case TdhInType.UnicodeString: writer.Write(Encoding.Unicode.GetBytes("test\0")); expected.Add(property.FullName, "test"); break;
                    case TdhInType.AnsiString: writer.Write(Encoding.ASCII.GetBytes("test\0")); expected.Add(property.FullName, "test"); break;
                    default: throw new InvalidOperationException($"unexpected type {provider}/{id}/{property.FullName}/{property.InType}");
                }
            }
            byte[] payload = stream.ToArray();
            fixed (byte* bytes = payload)
            {
                record.UserData = (nint)bytes; record.UserDataLength = (ushort)payload.Length;
                var reader = new EtlFileReader(); var order = new List<string>();
                Guid providerId = provider == StorageEventProvider.Disk ? s_storageDiskProviderId : s_storPortProviderId;
                reader.SubscribeManifestEvents(providerId, id);
                reader.ManifestEvent += (in ManifestEventInfo data) => { order.Add("manifest"); AssertStorage(data.IsFullyDecoded, "manifest"); };
                StorageEventHandler handler = (in StorageEventInfo data) =>
                {
                    order.Add("storage");
                    AssertStorage(data.Provider == provider && data.Timestamp == DateTime.UnixEpoch && data.RawTimestamp == 123 && data.ProcessId == 88 && data.ThreadId == 99 && data.EventId == id && data.Version == version && data.Opcode == opcode && data.Kind == kind && data.IsFullyDecoded, $"metadata {provider}/{id}");
                    AssertStorage(data.Fields.Raw.Count == expected.Count && data.Payload.SequenceEqual(payload), $"fields {provider}/{id}");
                    foreach ((string name, object value) in expected)
                    {
                        AssertStorage(data.Fields.Raw.TryGetValue(name, out UsbFieldValue actual), $"missing {provider}/{id}/{name}");
                        AssertStorage(Equals(value, actual.Kind == UsbFieldKind.Integer ? actual.RawBits : actual.Text), $"value {provider}/{id}/{name}");
                    }
                    if (expected.ContainsKey("DeviceNumber")) AssertStorage(data.Fields.DeviceNumber == 1234, "device");
                    if (expected.ContainsKey("Irp")) AssertStorage(data.Fields.Irp == 0x12345678, "pointer");
                    if (expected.ContainsKey("OriginalIrp")) AssertStorage(data.Fields.OriginalIrp == 0x12345678, "original pointer");
                    if (expected.ContainsKey("RequestDuration")) AssertStorage(data.Fields.RequestDuration == (provider == StorageEventProvider.Disk ? 0x123456789UL : 1234UL), "duration");
                    if (expected.ContainsKey("RequestDuration_100ns")) AssertStorage(data.Fields.RequestDuration100ns == 0x123456789UL, "duration 100ns");
                    if (expected.ContainsKey("LengthOfTransfer (in blocks)")) AssertStorage(data.Fields.TransferBlocks == 0x123456789UL && data.Fields.LengthOfTransfer is null, "blocks");
                    if (expected.ContainsKey("LengthOfTransfer")) AssertStorage(data.Fields.LengthOfTransfer == 0x123456789UL && data.Fields.TransferBlocks is null, "length");
                    if (expected.ContainsKey("NTStatus")) AssertStorage(data.Fields.NtStatus == 1234 && data.Fields.SrbStatus == 7 && data.Fields.ScsiStatus == 7, "status");
                    if (expected.ContainsKey("CurrentRetryCount")) AssertStorage(data.Fields.CurrentRetryCount == 1234, "retry");
                    if (expected.ContainsKey("NtStatus")) AssertStorage(data.Fields.NtStatus == 1234, "NtStatus spelling");
                    if (expected.ContainsKey("TotalErrors")) AssertStorage(data.Fields.TotalErrors == 1234, "total errors");
                    if (expected.ContainsKey("TotalReadWriteErrors")) AssertStorage(data.Fields.TotalReadWriteErrors == 1234, "read/write errors");
                    if (expected.ContainsKey("TotalDeviceFailureErrors")) AssertStorage(data.Fields.TotalDeviceFailureErrors == 1234, "device errors");
                    if (expected.ContainsKey("TimeoutsInMiniport")) AssertStorage(data.Fields.TimeoutsInMiniport == 1234, "timeouts");
                    if (expected.ContainsKey("RequestDuration_ms")) AssertStorage(data.Fields.RequestDurationMilliseconds == 1234, "request duration ms");
                    if (expected.ContainsKey("LastError_RequestDuration_ms")) AssertStorage(data.Fields.LastErrorRequestDurationMilliseconds == 1234, "last duration ms");
                    if (expected.ContainsKey("PnPRequestTimeoutCount")) AssertStorage(data.Fields.PnpRequestTimeoutCount == 1234, "PnP timeouts");
                    if (expected.ContainsKey("StartFailureCode")) AssertStorage(data.Fields.StartFailureCode == 1234, "start failure");
                    if (expected.ContainsKey("ErrorCount")) AssertStorage(data.Fields.NvmeErrorCount == 0x123456789UL, "NVMe count");
                    if (expected.ContainsKey("CommandStatus")) AssertStorage(data.Fields.NvmeCommandStatus == 123, "NVMe status");
                };
                if (provider == StorageEventProvider.Disk) reader.Disk += handler; else reader.StorPort += handler;
                bool handled = false;
                reader.DispatchEarlyProviders(DateTime.UnixEpoch, 123, &record, ref handled);
                AssertStorage(handled && string.Join(',', order) == "manifest,storage" && reader._usbFields.Count == 0, $"dispatch {provider}/{id}");
                var truncated = new EtlFileReader(); bool incomplete = false;
                StorageEventHandler truncatedHandler = (in StorageEventInfo data) => incomplete = !data.IsFullyDecoded;
                if (provider == StorageEventProvider.Disk) truncated.Disk += truncatedHandler; else truncated.StorPort += truncatedHandler;
                record.UserDataLength--; handled = false;
                truncated.HookStorage(DateTime.UnixEpoch, 0, &record, ref handled);
                AssertStorage(handled && incomplete, $"truncated {provider}/{id}");
            }
        }

        private unsafe void CheckStorageUnknownAndSubscriptions()
        {
            AssertStorage(GetStorageKind(StorageEventProvider.Disk, 1, 1) == StorageEventKind.Cache && GetStorageKind(StorageEventProvider.StorPort, 1, 1) == StorageEventKind.Reset, "provider-specific classification");
            AssertStorage(GetStorageKind(StorageEventProvider.Disk, 201, 2) == StorageEventKind.Other && GetStorageKind(StorageEventProvider.StorPort, 201, 1) == StorageEventKind.Other, "unknown version");
            AssertStorage(GetStorageKind(StorageEventProvider.StorPort, 500, 4) == StorageEventKind.Other && GetStorageKind(StorageEventProvider.StorPort, 504, 5) == StorageEventKind.Other && GetStorageKind(StorageEventProvider.StorPort, 549, 3) == StorageEventKind.Other && GetStorageKind(StorageEventProvider.StorPort, 587, 2) == StorageEventKind.Other && GetStorageKind(StorageEventProvider.Disk, 504, 4) == StorageEventKind.Other, "new unknown versions and provider");
            EVENT_RECORD record = MakeStorageRecord(StorageEventProvider.Disk, 65535, 0, 0, false);
            var reader = new EtlFileReader(); int disk = 0, stor = 0;
            StorageEventHandler handler = (in StorageEventInfo e) => { disk++; AssertStorage(!e.IsFullyDecoded && e.Kind == StorageEventKind.Other && e.Fields.Irp is null, "unknown"); };
            reader.Disk += handler; reader.StorPort += (in StorageEventInfo _) => stor++;
            bool handled = false; reader.HookStorage(DateTime.UnixEpoch, 0, &record, ref handled);
            AssertStorage(handled && disk == 1 && stor == 0, "separate callbacks");
            reader.Disk -= handler; handled = false; reader.HookStorage(DateTime.UnixEpoch, 0, &record, ref handled);
            AssertStorage(handled && disk == 1 && stor == 0, "unsubscribe");
            record.EventHeader.ProviderId = Guid.Empty; handled = false; reader.HookStorage(DateTime.UnixEpoch, 0, &record, ref handled);
            AssertStorage(!handled, "wrong provider");
            var schema = new UsbEventSchema { TaskName = "", OpcodeName = "", TopLevelPropertyCount = 1, Properties = [new UsbSchemaProperty { FullName = "Irp", Flags = 0, InType = TdhInType.UInt64, OutType = 0, Count = 1, Length = 0 }] };
            var raw = new UsbEventFields(); raw.Set("Irp", new UsbFieldValue(UsbFieldKind.Integer, 1, null, false));
            AssertStorage(new StorageEventFields(raw, schema).Irp is null, "type mismatch");
            record = MakeStorageRecord(StorageEventProvider.Disk, 1, 1, 11, false);
            var throwing = new EtlFileReader(); throwing.Disk += (in StorageEventInfo _) => throw new InvalidOperationException("subscriber");
            try { throwing.HookStorage(DateTime.UnixEpoch, 0, &record, ref handled); throw new Exception("exception swallowed"); }
            catch (InvalidOperationException e) when (e.Message == "subscriber") { }
            AssertStorage(throwing._usbFields.Count == 0, "callback cleanup");
        }

        private static EVENT_RECORD MakeStorageRecord(StorageEventProvider provider, ushort id, byte version, byte opcode, bool pointer32)
        {
            EVENT_RECORD record = default;
            record.EventHeader.ProviderId = provider == StorageEventProvider.Disk ? s_storageDiskProviderId : s_storPortProviderId;
            record.EventHeader.Flags = pointer32 ? (ushort)0x20 : (ushort)0x40;
            record.EventHeader.ProcessId = 88; record.EventHeader.ThreadId = 99;
            record.EventHeader.EventDescriptor.Id = id; record.EventHeader.EventDescriptor.Version = version; record.EventHeader.EventDescriptor.Opcode = opcode;
            return record;
        }

        internal void CheckStorageTrace(string path, bool health)
        {
            var counts = new Dictionary<(StorageEventProvider, ushort, byte), (int Total, int Decoded)>();
            void Record(in StorageEventInfo e)
            {
                var key = (e.Provider, e.EventId, e.Version); var value = counts.GetValueOrDefault(key);
                counts[key] = (value.Total + 1, value.Decoded + (e.IsFullyDecoded ? 1 : 0));
                if (e.IsFullyDecoded && e.Provider == StorageEventProvider.StorPort && e.EventId == 201 && e.Version == 2)
                    AssertStorage(e.Fields.Irp.HasValue && e.Fields.RequestDuration100ns.HasValue && e.Fields.Command.HasValue && e.Fields.SrbStatus.HasValue, "real StorPort performance fields");
                if (e.IsFullyDecoded && e.Provider == StorageEventProvider.StorPort && e.EventId == 208 && e.Version == 1)
                    AssertStorage(e.Fields.Irp.HasValue && e.Fields.NtStatus.HasValue && e.Fields.SrbStatus.HasValue && e.Fields.ScsiStatus.HasValue, "real StorPort completion fields");
                if (e.IsFullyDecoded && e.Provider == StorageEventProvider.Disk && e.EventId == 212 && e.Version == 1)
                    AssertStorage(e.Fields.DeviceNumber.HasValue && e.Fields.Irp.HasValue, "real Disk fields");
            }
            Disk += Record; StorPort += Record;
            ProcessFile(path);
            foreach (var pair in counts.OrderBy(x => x.Key.Item1).ThenBy(x => x.Key.Item2))
                Console.WriteLine($"{pair.Key.Item1} {pair.Key.Item2} V{pair.Key.Item3}: {pair.Value.Total} events, {pair.Value.Decoded} decoded");
            if (health)
                Console.WriteLine($"Health trace I/O event IDs 200-209: {counts.Where(p => p.Key.Item2 is >= 200 and <= 209).Sum(p => p.Value.Total)}");
            else
                AssertStorage(counts.Keys.Any(k => k.Item1 == StorageEventProvider.Disk) && counts.Keys.Any(k => k.Item1 == StorageEventProvider.StorPort), "trace must contain both providers");
            AssertStorage(counts.Values.All(v => v.Total == v.Decoded), "trace contains incompletely decoded events");
            Console.WriteLine($"Total storage events: {counts.Values.Sum(v => v.Total)}");
        }
    }
}
