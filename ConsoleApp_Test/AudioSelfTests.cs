using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using QSoft.ETW;

try
{
    var reader = new EtlFileReader();
    reader.RunAudioSelfTests();
    if (args.Length != 0) reader.CheckAudioTrace(args[0]);
    Console.WriteLine("Audio self-tests passed.");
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
        private static void AssertAudio(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        internal unsafe void RunAudioSelfTests()
        {
            ushort[] ids = [18, 19, 20, 21, 22, 23, 24, 25, .. Enumerable.Range(26, 24).Select(x => (ushort)x), 58, 61, 62, 63, 64, 65, 116, 135, 140, 142, 150];
            foreach (ushort id in ids)
            foreach (bool pointer32 in new[] { true, false })
                CheckAudioSchema(id, pointer32);
            CheckAudioMissingSchema();
            CheckAudioSubscriberException();
            CheckAudioSubscriptions();
            CheckManifestStrings();
            CheckAudioTypeMismatch();
            AssertAudio(GetAudioKind(24) == AudioEventKind.StreamStart && GetAudioKind(25) == AudioEventKind.StreamStop, "stream start/stop classification");
            Console.WriteLine($"Synthetic: {ids.Length} event IDs x 32/64-bit, every schema field, typed properties, truncated payload, unknown schema and callback cleanup.");
        }

        private unsafe void CheckAudioSchema(ushort id, bool pointer32)
        {
            EVENT_RECORD record = AudioRecord(id, pointer32);
            nint schemaPointer = GetOrAddSchema((nint)(&record), in record.EventHeader);
            AssertAudio(schemaPointer != 0, $"Audio TDH schema missing for {id} v{record.EventHeader.EventDescriptor.Version}");
            UsbEventSchema schema = UsbEventSchema.Create(schemaPointer);
            var expected = new Dictionary<string, object>(StringComparer.Ordinal);
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            foreach (UsbSchemaProperty property in schema.Properties.Take(schema.TopLevelPropertyCount))
            {
                AssertAudio(!property.IsArray && !property.IsStruct, $"Unexpected array/struct in event {id}: {property.FullName}");
                switch (property.InType)
                {
                    case TdhInType.UInt32: writer.Write(1234u); expected.Add(property.FullName, 1234UL); break;
                    case TdhInType.UInt64: writer.Write(123456789012UL); expected.Add(property.FullName, 123456789012UL); break;
                    case TdhInType.Int64: writer.Write(-1234567L); expected.Add(property.FullName, unchecked((ulong)-1234567L)); break;
                    case TdhInType.Boolean: writer.Write(1u); expected.Add(property.FullName, 1UL); break;
                    case TdhInType.Pointer:
                        if (pointer32) writer.Write(0x12345678u); else writer.Write(0x1234567887654321UL);
                        expected.Add(property.FullName, pointer32 ? 0x12345678UL : 0x1234567887654321UL); break;
                    case TdhInType.UnicodeString:
                        writer.Write(Encoding.Unicode.GetBytes("audio-test\0")); expected.Add(property.FullName, "audio-test"); break;
                    default: throw new InvalidOperationException($"Unsupported test schema {id}: {property.FullName} {property.InType}");
                }
            }
            byte[] payload = stream.ToArray();
            fixed (byte* bytes = payload)
            {
                record.UserData = (nint)bytes;
                record.UserDataLength = checked((ushort)payload.Length);
                var reader = new EtlFileReader();
                var order = new List<string>();
                reader.SubscribeManifestEvents(s_audioProviderId, id);
                reader.ManifestEvent += (in ManifestEventInfo data) => { order.Add("manifest"); AssertAudio(data.IsFullyDecoded, $"manifest {id}"); };
                int callbacks = 0;
                reader.Audio += (in AudioEventInfo data) =>
                {
                    order.Add("audio"); callbacks++;
                    AssertAudio(data.EventId == id && data.PointerSize == (pointer32 ? 4 : 8) && data.IsFullyDecoded && data.Kind != AudioEventKind.Other, $"audio header {id}");
                    AssertAudio(data.Fields.Raw.Count == expected.Count, $"audio field count {id}");
                    foreach ((string name, object value) in expected)
                    {
                        AssertAudio(data.Fields.Raw.TryGetValue(name, out UsbFieldValue field), $"missing {id}/{name}");
                        AssertAudio(value is string text ? field.Kind == UsbFieldKind.Text && field.Text == text : field.Kind == UsbFieldKind.Integer && field.RawBits == (ulong)value, $"wrong {id}/{name}");
                        CheckTypedAudioProperty(data.Fields, id, name, value);
                    }
                    AssertAudio(data.Fields.Raw.TryGetValue("not-present", out _) == false, "unexpected absent field");
                };
                bool handled = false;
                reader.DispatchEarlyProviders(DateTime.UnixEpoch, 123, &record, ref handled);
                AssertAudio(handled && callbacks == 1 && string.Join(',', order) == "manifest,audio", $"dispatch order {id}");
                AssertAudio(reader._usbFields.Count == 0, $"fields retained after callback {id}");
                if (payload.Length > 0)
                {
                    var truncated = new EtlFileReader();
                    bool sawTruncated = false;
                    truncated.Audio += (in AudioEventInfo data) => { sawTruncated = !data.IsFullyDecoded; };
                    record.UserDataLength--;
                    handled = false;
                    truncated.HookAudio(DateTime.UnixEpoch, 123, &record, ref handled);
                    AssertAudio(handled && sawTruncated, $"truncated {id}");
                }
            }
        }

        private static void CheckTypedAudioProperty(AudioEventFields fields, ushort id, string name, object expected)
        {
            string propertyName = name switch
            {
                "dwAudioDgTerminationCode" => "AudioDgTerminationCode", "dwGlitchCount" => "GlitchCount", "hnsTimeWindow" => "TimeWindowHns",
                "bAudioSrvStreamResourceType" => "AudioSrvStreamResourceType", "bIsSuspended" => "IsSuspended",
                "bExclusiveModeStream" => "IsExclusiveModeStream", "bOffloadStream" => "IsOffloadStream", "PID" => "PayloadProcessId",
                "ConverstionType" => "ConversionType", "pCMonitor" => "Monitor", "pCAudioFormatConvert" => "FormatConverter",
                "pCCrossProcessClientInputEndpoint" => "ClientInputEndpoint", "pCCrossProcessClientOutputEndpoint" => "ClientOutputEndpoint",
                "pCCrossProcessServerInputEndpoint" => "ServerInputEndpoint", "pCCrossProcessServerOutputEndpoint" => "ServerOutputEndpoint",
                "pOwner" => "Owner", "pCAudioBasePin" => "AudioBasePin", "pCAudioCapturePinRealtimeStreaming" => "CaptureRealtimePin",
                "pCAudioRenderPinRealtimeStreaming" => "RenderRealtimePin", "pCAudioCapturePinStandardStreaming" => "CaptureStandardPin",
                "pCAudioRenderPinStandardStreaming" => "RenderStandardPin", "QPCPosition" => "QpcPosition", "WriteBytePos" => "WriteBytePosition",
                "ReadBytePos" => "ReadBytePosition", "IoctlTimeHNS" => "IoctlTimeHns", "pLockedDataPointer" => "LockedDataPointer",
                "bLockedEqualsUnrolled" => "LockedEqualsUnrolled", "flow" => "Flow", "role" => "Role", "object" => "Object",
                "success" => "Success", "OrigProcessingStart" => "OriginalProcessingStart", "WindowWidth_ms" => "WindowWidthMs",
                "objInstance" => "ObjectInstance", "ucType" => "Type", "WritePosition" when id == 142 => "EngineWritePosition",
                _ => name,
            };
            PropertyInfo property = typeof(AudioEventFields).GetProperty(propertyName) ?? throw new InvalidOperationException($"Missing typed property {id}/{name}: {propertyName}");
            object? actual = property.GetValue(fields);
            bool equal = expected is string ? Equals(actual, expected) : actual switch
            {
                bool b => b == ((ulong)expected != 0),
                uint u => u == (ulong)expected,
                ulong u => u == (ulong)expected,
                long s => unchecked((ulong)s) == (ulong)expected,
                _ => false,
            };
            AssertAudio(equal, $"typed property {id}/{name}: {actual} expected {expected}");
        }

        private unsafe void CheckAudioMissingSchema()
        {
            EVENT_RECORD record = AudioRecord(65535, false);
            var reader = new EtlFileReader(); int calls = 0;
            reader.Audio += (in AudioEventInfo e) => { calls++; AssertAudio(!e.IsFullyDecoded && e.Kind == AudioEventKind.Other && e.Fields.GlitchCount is null, "unknown schema fallback"); };
            bool handled = false;
            reader.HookAudio(DateTime.UnixEpoch, 0, &record, ref handled);
            AssertAudio(handled && calls == 1, "unknown audio event");
            record.EventHeader.ProviderId = Guid.Empty; handled = false;
            reader.HookAudio(DateTime.UnixEpoch, 0, &record, ref handled);
            AssertAudio(!handled && calls == 1, "unrelated provider");
        }

        private unsafe void CheckAudioSubscriberException()
        {
            EVENT_RECORD record = AudioRecord(19, false);
            byte[] payload = new byte[12];
            fixed (byte* p = payload)
            {
                record.UserData = (nint)p; record.UserDataLength = 12;
                var reader = new EtlFileReader();
                reader.Audio += (in AudioEventInfo _) => throw new InvalidOperationException("subscriber");
                bool handled = false;
                try { reader.HookAudio(DateTime.UnixEpoch, 0, &record, ref handled); throw new Exception("subscriber exception swallowed"); }
                catch (InvalidOperationException e) when (e.Message == "subscriber") { }
                AssertAudio(reader._usbFields.Count == 0, "cleanup after subscriber throws");
            }
        }

        private unsafe void CheckAudioSubscriptions()
        {
            EVENT_RECORD record = AudioRecord(19, false);
            byte[] payload = new byte[12];
            fixed (byte* p = payload)
            {
                record.UserData = (nint)p; record.UserDataLength = 12;
                var reader = new EtlFileReader();
                int manifest = 0, audio = 0;
                reader.SubscribeManifestEvents(s_audioProviderId, 19);
                reader.ManifestEvent += (in ManifestEventInfo _) => manifest++;
                AudioEventHandler handler = (in AudioEventInfo _) => audio++;
                bool handled = false;
                reader.DispatchEarlyProviders(DateTime.UnixEpoch, 0, &record, ref handled);
                AssertAudio(handled && manifest == 1 && audio == 0, "manifest-only subscription");
                reader.Audio += handler;
                handled = false;
                reader.DispatchEarlyProviders(DateTime.UnixEpoch, 0, &record, ref handled);
                AssertAudio(handled && manifest == 2 && audio == 1, "both subscriptions");
                reader.Audio -= handler;
                handled = false;
                reader.DispatchEarlyProviders(DateTime.UnixEpoch, 0, &record, ref handled);
                AssertAudio(handled && manifest == 3 && audio == 1, "audio unsubscribe");
                var audioOnly = new EtlFileReader();
                audioOnly.Audio += handler;
                handled = false;
                audioOnly.DispatchEarlyProviders(DateTime.UnixEpoch, 0, &record, ref handled);
                AssertAudio(handled && audio == 2, "audio-only subscription");
            }
        }

        private static void CheckManifestStrings()
        {
            foreach (TdhInType type in new[] { TdhInType.UnicodeString, TdhInType.AnsiString })
            {
                var schema = new UsbEventSchema
                {
                    TaskName = "", OpcodeName = "", TopLevelPropertyCount = 1,
                    Properties = [new UsbSchemaProperty { FullName = "text", Flags = 0, InType = type, OutType = 0, Count = 1, Length = 0 }],
                };
                byte[] complete = type == TdhInType.UnicodeString ? Encoding.Unicode.GetBytes("ok\0") : Encoding.ASCII.GetBytes("ok\0");
                var fields = new UsbEventFields();
                AssertAudio(schema.Decode(complete, 8, fields) && fields["text"].Text == "ok", $"complete {type}");
                fields.Clear();
                AssertAudio(!schema.Decode(complete.AsSpan(0, complete.Length - 1), 8, fields) && !fields.ContainsKey("text"), $"truncated {type}");
                fields.Clear();
                AssertAudio(!schema.Decode(complete.AsSpan(0, complete.Length - (type == TdhInType.UnicodeString ? 2 : 1)), 8, fields), $"unterminated {type}");
            }
        }

        private static void CheckAudioTypeMismatch()
        {
            var schema = new UsbEventSchema
            {
                TaskName = "", OpcodeName = "", TopLevelPropertyCount = 2,
                Properties =
                [
                    new UsbSchemaProperty { FullName = "dwGlitchCount", Flags = 0, InType = TdhInType.UInt64, OutType = 0, Count = 1, Length = 0 },
                    new UsbSchemaProperty { FullName = "success", Flags = 0, InType = TdhInType.UInt32, OutType = 0, Count = 1, Length = 0 },
                ],
            };
            var raw = new UsbEventFields();
            raw.Set("dwGlitchCount", new UsbFieldValue(UsbFieldKind.Integer, 1, null, false));
            raw.Set("success", new UsbFieldValue(UsbFieldKind.Integer, 1, null, false));
            var fields = new AudioEventFields(raw, schema, 19);
            AssertAudio(fields.GlitchCount is null && fields.Success is null, "wrong schema types projected as valid");
            AssertAudio(fields.Raw.Count == 2, "mismatched raw fields not retained");
        }

        private static EVENT_RECORD AudioRecord(ushort id, bool pointer32)
        {
            EVENT_RECORD record = default;
            record.EventHeader.ProviderId = s_audioProviderId;
            record.EventHeader.Flags = pointer32 ? (ushort)0x20 : (ushort)0x40;
            record.EventHeader.EventDescriptor.Id = id;
            record.EventHeader.EventDescriptor.Version = id == 116 ? (byte)3 : id is 58 or 61 or 62 or 63 or 64 or 65 ? (byte)1 : (byte)0;
            record.EventHeader.EventDescriptor.Opcode = id is >= 26 and <= 49 ? (byte)(id - 11) : (byte)0;
            return record;
        }

        internal void CheckAudioTrace(string path)
        {
            long count = 0, decoded = 0;
            var ids = new Dictionary<ushort, long>();
            Audio += (in AudioEventInfo e) =>
            {
                count++;
                if (e.IsFullyDecoded)
                {
                    decoded++;
                    if (e.EventId == 116 && e.Version == 3)
                        AssertAudio(e.Fields.PumpInstance.HasValue && e.Fields.TaskGroup.HasValue && e.Fields.SoftDeadlineHns.HasValue && e.Fields.HardDeadlineHns.HasValue && e.Fields.Success.HasValue, "real deadline fields");
                    if (e.EventId == 135 && e.Version == 0)
                        AssertAudio(e.Fields.SampleIndex.HasValue && e.Fields.StartCorrection.HasValue && e.Fields.ActualDevicePeriod.HasValue, "real position fields");
                    if (e.EventId == 140 && e.Version == 0)
                        AssertAudio(e.Fields.WorkDuration.HasValue && e.Fields.MaxWorkDuration.HasValue, "real duration fields");
                }
                ids[e.EventId] = ids.GetValueOrDefault(e.EventId) + 1;
            };
            ProcessFile(path);
            Console.WriteLine($"ETL audio={count}, decoded={decoded}; " + string.Join(", ", ids.OrderBy(x => x.Key).Select(x => $"{x.Key}:{x.Value}")));
            AssertAudio(count > 0, "ETL contains no Audio provider events");
        }
    }
}
