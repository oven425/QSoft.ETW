using System.Reflection;
using System.Text;
using QSoft.ETW;

try
{
    var reader = new EtlFileReader();
    reader.RunMmcssSelfTests();
    if (args.Length != 0) reader.CheckMmcssTrace(args[0], args.Skip(1).ToArray());
    Console.WriteLine("MMCSS self-tests passed.");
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
        private static void AssertMmcss(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        internal unsafe void RunMmcssSelfTests()
        {
            (ushort Id, MmcssEventKind Kind)[] cases =
            [
                (1, MmcssEventKind.PriorityChange), (2, MmcssEventKind.SchedulerWakeup), (3, MmcssEventKind.SchedulerSleep),
                (5, MmcssEventKind.ServiceStart), (6, MmcssEventKind.ServiceStop), (7, MmcssEventKind.ThreadJoin),
                (8, MmcssEventKind.ThreadLeave), (12, MmcssEventKind.TaskYield), (13, MmcssEventKind.TaskYieldCancel),
                (14, MmcssEventKind.MultimediaMode), (15, MmcssEventKind.DeadlineExpired), (16, MmcssEventKind.TurboEngaged),
                (17, MmcssEventKind.ThreadBufferingStart), (18, MmcssEventKind.ThreadBufferingStop),
                (19, MmcssEventKind.PreDeadlineExpired), (20, MmcssEventKind.ThreadSetCharacteristics),
            ];
            foreach (var test in cases)
            foreach (bool pointer32 in new[] { true, false }) CheckMmcssEvent(test.Id, test.Kind, pointer32);
            CheckMmcssUnknown();
            CheckMmcssTypeMismatch();
            CheckMmcssSubscriptions();
            Console.WriteLine($"Synthetic: {cases.Length} event IDs x 32/64-bit, fields, truncation, subscriptions and callback order.");
        }

        private unsafe void CheckMmcssEvent(ushort id, MmcssEventKind expectedKind, bool pointer32)
        {
            EVENT_RECORD record = MakeMmcssRecord(id, pointer32);
            nint ptr = GetOrAddSchema((nint)(&record), in record.EventHeader);
            AssertMmcss(ptr != 0, $"TDH schema missing: {id}");
            UsbEventSchema schema = UsbEventSchema.Create(ptr);
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            var expected = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (UsbSchemaProperty property in schema.Properties.Take(schema.TopLevelPropertyCount))
            {
                AssertMmcss(!property.IsArray && !property.IsStruct, $"unexpected layout {id}/{property.FullName}");
                switch (property.InType)
                {
                    case TdhInType.UInt8: writer.Write((byte)17); expected.Add(property.FullName, (byte)17); break;
                    case TdhInType.UInt32: writer.Write(1234u); expected.Add(property.FullName, 1234u); break;
                    case TdhInType.UnicodeString: writer.Write(Encoding.Unicode.GetBytes("Pro Audio\0")); expected.Add(property.FullName, "Pro Audio"); break;
                    default: throw new InvalidOperationException($"unexpected type {id}/{property.FullName}/{property.InType}");
                }
            }
            byte[] payload = stream.ToArray();
            fixed (byte* bytes = payload)
            {
                record.UserData = (nint)bytes;
                record.UserDataLength = (ushort)payload.Length;
                var reader = new EtlFileReader();
                reader.SubscribeManifestEvents(s_mmcssProviderId, id);
                var order = new List<string>();
                reader.ManifestEvent += (in ManifestEventInfo data) => { order.Add("manifest"); AssertMmcss(data.IsFullyDecoded, $"manifest {id}"); };
                reader.Mmcss += (in MmcssEventInfo data) =>
                {
                    order.Add("mmcss");
                    AssertMmcss(data.Timestamp == DateTime.UnixEpoch && data.RawTimestamp == 123 && data.ProcessId == 88 && data.ThreadId == 99 && data.EventId == id && data.Version == 1 && data.Kind == expectedKind && data.IsFullyDecoded, $"metadata {id}");
                    AssertMmcss(data.Fields.Raw.Count == expected.Count, $"field count {id}");
                    foreach ((string name, object value) in expected)
                    {
                        string propertyName = name switch { "ProcessID" => "PayloadProcessId", "ThreadID" => "PayloadThreadId", _ => name };
                        PropertyInfo property = typeof(MmcssEventFields).GetProperty(propertyName) ?? throw new InvalidOperationException($"missing typed property {name}");
                        AssertMmcss(Equals(property.GetValue(data.Fields), value), $"field {id}/{name}");
                    }
                };
                bool handled = false;
                reader.DispatchEarlyProviders(DateTime.UnixEpoch, 123, &record, ref handled);
                AssertMmcss(handled && string.Join(',', order) == "manifest,mmcss" && reader._usbFields.Count == 0, $"dispatch {id}");
                if (payload.Length > 0)
                {
                    var truncated = new EtlFileReader();
                    bool received = false;
                    truncated.Mmcss += (in MmcssEventInfo data) => { received = !data.IsFullyDecoded; };
                    record.UserDataLength--;
                    handled = false;
                    truncated.HookMmcss(DateTime.UnixEpoch, 0, &record, ref handled);
                    AssertMmcss(handled && received, $"truncated {id}");
                }
            }
        }

        private unsafe void CheckMmcssUnknown()
        {
            EVENT_RECORD record = MakeMmcssRecord(65535, false);
            var reader = new EtlFileReader(); int count = 0;
            reader.Mmcss += (in MmcssEventInfo e) => { count++; AssertMmcss(!e.IsFullyDecoded && e.Kind == MmcssEventKind.Other && e.Fields.TaskIndex is null, "unknown schema"); };
            bool handled = false;
            reader.HookMmcss(DateTime.UnixEpoch, 0, &record, ref handled);
            AssertMmcss(handled && count == 1, "unknown event");
            record.EventHeader.ProviderId = Guid.Empty; handled = false;
            reader.HookMmcss(DateTime.UnixEpoch, 0, &record, ref handled);
            AssertMmcss(!handled && count == 1, "wrong provider");
        }

        private static void CheckMmcssTypeMismatch()
        {
            var schema = new UsbEventSchema
            {
                TaskName = "", OpcodeName = "", TopLevelPropertyCount = 1,
                Properties = [new UsbSchemaProperty { FullName = "TaskIndex", Flags = 0, InType = TdhInType.UInt64, OutType = 0, Count = 1, Length = 0 }],
            };
            var raw = new UsbEventFields(); raw.Set("TaskIndex", new UsbFieldValue(UsbFieldKind.Integer, 1, null, false));
            var fields = new MmcssEventFields(raw, schema);
            AssertMmcss(fields.TaskIndex is null && fields.Raw.Count == 1, "wrong type must not project as valid");
        }

        private unsafe void CheckMmcssSubscriptions()
        {
            EVENT_RECORD record = MakeMmcssRecord(1, false);
            byte[] payload = new byte[13];
            fixed (byte* bytes = payload)
            {
                record.UserData = (nint)bytes; record.UserDataLength = (ushort)payload.Length;
                var reader = new EtlFileReader(); int manifest = 0, mmcss = 0;
                reader.SubscribeManifestEvents(s_mmcssProviderId, 1);
                reader.ManifestEvent += (in ManifestEventInfo _) => manifest++;
                MmcssEventHandler handler = (in MmcssEventInfo _) => mmcss++;
                bool handled = false;
                reader.DispatchEarlyProviders(DateTime.UnixEpoch, 0, &record, ref handled);
                AssertMmcss(handled && manifest == 1 && mmcss == 0, "manifest-only");
                reader.Mmcss += handler; handled = false;
                reader.DispatchEarlyProviders(DateTime.UnixEpoch, 0, &record, ref handled);
                AssertMmcss(handled && manifest == 2 && mmcss == 1, "both callbacks");
                reader.Mmcss -= handler; handled = false;
                reader.DispatchEarlyProviders(DateTime.UnixEpoch, 0, &record, ref handled);
                AssertMmcss(handled && manifest == 3 && mmcss == 1, "unsubscribe");
                var throwing = new EtlFileReader();
                throwing.Mmcss += (in MmcssEventInfo _) => throw new InvalidOperationException("subscriber");
                try { throwing.HookMmcss(DateTime.UnixEpoch, 0, &record, ref handled); throw new Exception("exception swallowed"); }
                catch (InvalidOperationException e) when (e.Message == "subscriber") { }
                AssertMmcss(throwing._usbFields.Count == 0, "callback exception cleanup");
            }
        }

        private static EVENT_RECORD MakeMmcssRecord(ushort id, bool pointer32)
        {
            EVENT_RECORD record = default;
            record.EventHeader.ProviderId = s_mmcssProviderId;
            record.EventHeader.Flags = pointer32 ? (ushort)0x20 : (ushort)0x40;
            record.EventHeader.ProcessId = 88; record.EventHeader.ThreadId = 99;
            record.EventHeader.EventDescriptor.Id = id;
            record.EventHeader.EventDescriptor.Version = 1;
            record.EventHeader.EventDescriptor.Opcode = id == 17 ? (byte)1 : id == 18 ? (byte)2 : (byte)0;
            return record;
        }

        internal void CheckMmcssTrace(string path, string[] expectedTasks)
        {
            long count = 0, decoded = 0;
            var ids = new Dictionary<ushort, long>();
            var seenTasks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Mmcss += (in MmcssEventInfo e) =>
            {
                count++; if (e.IsFullyDecoded) decoded++;
                ids[e.EventId] = ids.GetValueOrDefault(e.EventId) + 1;
                if (e.IsFullyDecoded && e.EventId == 7 && e.Version == 1)
                {
                    AssertMmcss(e.Fields.PayloadThreadId.HasValue && e.Fields.TaskName is not null && e.Fields.TaskIndex.HasValue, "real thread join fields");
                    seenTasks.Add(e.Fields.TaskName!);
                }
                if (e.IsFullyDecoded && e.EventId == 1 && e.Version == 1)
                    AssertMmcss(e.Fields.PayloadProcessId.HasValue && e.Fields.PayloadThreadId.HasValue && e.Fields.Priority.HasValue && e.Fields.TaskIndex.HasValue, "real priority fields");
            };
            ProcessFile(path);
            Console.WriteLine($"ETL mmcss={count}, decoded={decoded}; " + string.Join(", ", ids.OrderBy(x => x.Key).Select(x => $"{x.Key}:{x.Value}")));
            Console.WriteLine("Joined tasks: " + string.Join(", ", seenTasks.OrderBy(x => x)));
            AssertMmcss(count > 0, "ETL contains no MMCSS events");
            foreach (string task in expectedTasks) AssertMmcss(seenTasks.Contains(task), $"missing expected task: {task}");
        }
    }
}
