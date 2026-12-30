using System.Reflection;
using QSoft.ETW;

internal static class GpuSelfTests
{
    private static readonly DateTime Start = new(2026, 1, 1);

    public static int Run(string? etlPath)
    {
        try
        {
            foreach (int pointerSize in new[] { 4, 8 })
            {
                CheckDecoding(pointerSize);
                CheckTdrDecoding(pointerSize);
            }
            CheckTdrManifest();
            CheckSubscriptions();
            CheckCollector();
            if (etlPath is not null) CheckTrace(etlPath);
            Console.WriteLine("GPU self-tests passed (32/64-bit layouts, subscriptions, collector pairing).");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static void CheckDecoding(int p)
    {
        var cases = new (ushort Id, Type Type, byte[] Payload)[]
        {
            (17, typeof(GpuAdapterPointerEvent), Data(p, w => w.P(101))),
            (23, typeof(GpuAdapterPointerEvent), Data(p, w => w.P(101))),
            (116, typeof(GpuAdapterPointerEvent), Data(p, w => w.P(101))),
            (259, typeof(GpuAdapterPointerEvent), Data(p, w => w.P(101))),
            (24, typeof(GpuAdapterPointerEvent), Data(p, w => { w.P(9); w.P(101); })),
            (25, typeof(GpuAdapterPointerEvent), Data(p, w => { w.P(9); w.P(101); })),
            (26, typeof(GpuAdapterPointerEvent), Data(p, w => { w.P(9); w.P(101); })),
            (175, typeof(GpuDmaSubmitEvent), Data(p, w => { w.P(1); w.P(2); w.U(3); w.L(4); w.U(5); })),
            (177, typeof(GpuDmaIsrEvent), Data(p, w => { w.P(1); w.U(2); w.L(4); w.U(5); w.U(6); })),
            (178, typeof(GpuQueueSubmitEvent), Data(p, w => { w.P(1); w.U(2); w.U(3); w.L(4); w.U(5); w.U(6); w.U(7); })),
            (27, typeof(GpuDeviceEvent), Device(p)), (28, typeof(GpuDeviceEvent), Device(p)), (29, typeof(GpuDeviceEvent), Device(p)),
            (30, typeof(GpuContextEvent), Context(p)), (31, typeof(GpuContextEvent), Context(p)), (32, typeof(GpuContextEvent), Context(p)),
            (433, typeof(GpuAssociateEvent), Data(p, w => { w.P(1); w.P(2); w.P(3); w.P(4); })),
            (471, typeof(GpuProcessEvent), Data(p, w => { w.P(1); w.P(2); })),
            (491, typeof(GpuProcessEvent), Data(p, w => { w.P(1); w.P(2); })),
            (110, typeof(GpuAdapterEvent), Data(p, w => { w.P(101); w.U(3); w.B(1); w.B(2); w.B(3); for (uint i = 1; i <= 9; i++) w.U(i); w.L(10); })),
            (250, typeof(GpuNodeEvent), Data(p, w => { w.P(101); w.U(2); w.U(3); w.B(65); w.B(0); w.B(0); w.B(0); })),
            (78, typeof(GpuSegmentEvent), Data(p, w => { w.U(1); w.P(101); w.L(2); w.L(3); w.L(4); w.U(5); w.U(6); w.L(7); w.P(8); w.B(9); })),
            (274, typeof(GpuResidencyEvent), Data(p, w => { w.P(101); w.U(2); w.L(3); })),
            (367, typeof(GpuUsageEvent), Data(p, w => { w.L(1); w.L(2); w.P(101); w.U(4); w.S(5); w.B(6); })),
            (509, typeof(GpuPerformanceEvent), Data(p, w => { w.L(1); w.U(2); w.L(3); w.L(4); w.L(5); w.L(6); w.U(7); w.L(8); w.U(9); w.L(10); w.L(11); })),
        };
        foreach (var c in cases)
        {
            IGpuEvent decoded = Decode(c.Id, c.Payload, p, 37);
            Check(decoded.GetType() == c.Type, $"event {c.Id} type ({p})");
            Check(decoded.Header.EventId == c.Id && decoded.Header.Version == 37 && decoded.Header.PointerSize == p && decoded.Header.ProcessId == 42, "header preserved");
            bool fields = decoded switch
            {
                GpuAdapterPointerEvent x => x.Adapter == 101,
                GpuDmaSubmitEvent x => x.Context == 1 && x.PacketType == 3 && x.SubmissionId == 4 && x.QueueSequence == 5,
                GpuDmaIsrEvent x => x.Context == 1 && x.CompletionId == 4 && x.InterruptType == 6,
                GpuQueueSubmitEvent x => x.Context == 1 && x.PacketType == 2 && x.SubmitSequence == 3 && x.Present,
                GpuDeviceEvent x => x.Process == 42 && x.Adapter == 101 && x.Device == 2 && x.DxgProcess == 3,
                GpuContextEvent x => x.Device == 2 && x.NodeOrdinal == 0 && x.EngineAffinity == 1 && x.Context == 7 && x.ContextHandle == 8,
                GpuAssociateEvent x => x.DxgObject == 1 && x.SchedulerObject == 2 && x.KmdHandle == 3 && x.OsHandle == 4,
                GpuProcessEvent x => x.DxgProcess == 1 && x.ProcessId == 2,
                GpuAdapterEvent x => x.Adapter == 101 && x.NumberOfLinksInChain == 2 && x.BusType == 4 && x.VendorId == 5 && x.DeviceId == 6 && x.SubVendorId == 7 && x.SubSystemId == 8 && x.RevisionId == 9 && x.Luid == 10,
                GpuNodeEvent x => x.Adapter == 101 && x.NodeOrdinal == 2 && x.EngineType == 3 && x.FriendlyName == "A",
                GpuSegmentEvent x => x.SegmentId == 1 && x.Adapter == 101 && x.BaseAddress == 2 && x.CpuTranslatedAddress == 3 && x.Size == 4 && x.NumberOfBanks == 5 && x.Flags == 6 && x.CommitLimit == 7 && x.SystemMemoryEndAddress == 8 && x.Group == 9,
                GpuResidencyEvent x => x.Adapter == 101 && x.SegmentId == 2 && x.Bytes == 3,
                GpuUsageEvent x => x.NewUsage == 1 && x.OldUsage == 2 && x.Adapter == 101 && x.ProcessId == 4 && x.PhysicalAdapterIndex == 5 && x.Group == 6,
                GpuPerformanceEvent x => x.Luid == 1 && x.PhysicalAdapterIndex == 2 && x.MemoryFrequency == 3 && x.Power == 4 && x.Temperature == 5 && x.FanRpm == 6 && x.EngineOrdinal == 7 && x.EngineFrequency == 8 && x.EngineVoltage == 9 && x.EngineLatency == 10 && x.DdiElapsed == 11,
                _ => false,
            };
            Check(fields, $"event {c.Id} fields ({p})");
            int minimum = c.Id == 250 ? p + 8 : c.Id is 27 or 28 or 29 ? 3 * p + 4 : c.Payload.Length;
            if (minimum > 0) Check(Decode(c.Id, c.Payload[..(minimum - 1)], p) is GpuUnparsedEvent, $"event {c.Id} truncation ({p})");
        }
        if (p == 8)
            Check(Decode(17, Data(p, w => w.P(0x1234567887654321)), p) is GpuAdapterPointerEvent { Adapter: 0x1234567887654321 }, "64-bit pointer retained");
        Check(Decode(999, [], p) is GpuUnparsedEvent, "unknown event");
        Check(Decode(175, cases.Single(x => x.Id == 175).Payload, p) is GpuDmaSubmitEvent { Context: 1, PacketType: 3, SubmissionId: 4, QueueSequence: 5 }, "DMA fields");
        Check(Decode(250, cases.Single(x => x.Id == 250).Payload, p) is GpuNodeEvent { Adapter: 101, NodeOrdinal: 2, EngineType: 3, FriendlyName: "A" }, "node fields");
        Check(Decode(367, cases.Single(x => x.Id == 367).Payload, p) is GpuUsageEvent { NewUsage: 1, OldUsage: 2, Adapter: 101, ProcessId: 4, PhysicalAdapterIndex: 5, Group: 6 }, "usage fields");
        byte[] device = Device(p);
        Check(Decode(27, device[..(3 * p + 4)], p) is GpuDeviceEvent { Adapter: 101, Device: 2, DxgProcess: 0 }, "optional device suffix");
        Check(!typeof(GpuNodeEvent).IsValueType && typeof(GpuDmaSubmitEvent).IsValueType && typeof(GpuEventHeader).IsValueType, "record/struct policy");
    }

    private static void CheckTdrDecoding(int p)
    {
        ulong adapter = p == 4 ? 0x87654321UL : 0x1234567887654321UL;
        var cases = new (ushort Id, byte[] Payload, Func<IGpuEvent, bool> Matches)[]
        {
            (540, Data(p, w => { w.P(adapter); w.U(2); w.U(3); w.L(0x123456789abcdef0); w.L(0xfedcba9876543210); w.U(6); w.U(7); }),
                e => e is GpuTdrEngineTimeoutEvent x && x.Adapter == adapter && x.NodeOrdinal == 2 && x.EngineOrdinal == 3 && x.LastHwCompletedFenceId == 0x123456789abcdef0 && x.LastHwSubmittedFenceId == 0xfedcba9876543210 && x.NumberOfPendingSuspendRequests == 6 && x.NumberOfReadyInteractiveHwQueues == 7),
            (541, Data(p, w => { w.P(adapter); w.U(8); w.U(9); w.L(0xfedcba9876543210); }),
                e => e is GpuTdrVSyncTimeoutEvent x && x.Adapter == adapter && x.VidPnSourceId == 8 && x.LayerIndex == 9 && x.PresentId == 0xfedcba9876543210),
            (547, Data(p, w => { w.P(adapter); w.U(0x87654321); }),
                e => e is GpuTdrCaptureDumpStartEvent x && x.Adapter == adapter && x.Flags == 0x87654321),
            (548, Data(p, w => { w.P(adapter); w.U(0x87654321); w.U(0xc0000001); }),
                e => e is GpuTdrCaptureDumpFinishEvent x && x.Adapter == adapter && x.Flags == 0x87654321 && x.Status == 0xc0000001),
        };
        foreach (var test in cases)
        {
            IGpuEvent decoded = Decode(test.Id, test.Payload, p);
            Check(test.Matches(decoded) && decoded.Header.EventId == test.Id && decoded.Header.Version == 0 && decoded.Header.PointerSize == p && decoded.Header.ProcessId == 42, $"TDR fields/header {test.Id} ({p})");
            for (int length = 0; length < test.Payload.Length; length++)
                Check(Decode(test.Id, test.Payload[..length], p) is GpuUnparsedEvent, $"TDR truncated {test.Id}/{length} ({p})");
            Check(Decode(test.Id, test.Payload, p, 1) is GpuUnparsedEvent, $"TDR unknown version {test.Id}");
            var wrongOpcode = Make(test.Id, test.Payload, p, 1, 0, 1);
            Check(EtlFileReader.DecodeGpuEvent(in wrongOpcode) is GpuUnparsedEvent, $"TDR unknown opcode {test.Id}");
            var wrongPointer = Make(test.Id, test.Payload, 0, 1, 0);
            Check(EtlFileReader.DecodeGpuEvent(in wrongPointer) is GpuUnparsedEvent, $"TDR invalid pointer size {test.Id}");
            Check(test.Matches(Decode(test.Id, [.. test.Payload, 0xff], p)), $"TDR extra bytes {test.Id}");
        }
        if (p == 8)
        {
            var reader = new EtlFileReader();
            IGpuEvent? actual = null;
            reader.GpuEvent += e => actual = e;
            foreach (var test in cases)
            {
                actual = null;
                Fire(reader, test.Id, test.Payload, 5);
                Check(actual is not null && test.Matches(actual) && actual.Header.RawTimestamp == 5, $"TDR typed subscription {test.Id}");
            }
        }
    }

    private static void CheckTdrManifest()
    {
        const ushort pointer = 16, u32 = 8, u64 = 10;
        var cases = new (ushort Id, (string Name, ushort Type)[] Fields)[]
        {
            (540, [("pDxgAdapter", pointer), ("NodeOrdinal", u32), ("EngineOrdinal", u32), ("LastHwCompletedFenceId", u64), ("LastHwSubmittedFenceId", u64), ("NumberOfPendingSuspendRequests", u32), ("NumberOfReadyInteractiveHwQueues", u32)]),
            (541, [("pDxgAdapter", pointer), ("VidPnSourceId", u32), ("LayerIndex", u32), ("PresentId", u64)]),
            (547, [("pDxgAdapter", pointer), ("Flags", u32)]),
            (548, [("pDxgAdapter", pointer), ("Flags", u32), ("Status", u32)]),
        };
        foreach (var test in cases)
        {
            var events = TdhManifestMapReader.QueryManifestEventInfo(TraceSessionBuilder.DxgKrnlProviderGuid, test.Id).Where(e => e.Version == 0 && e.Opcode == 0).ToArray();
            if (events.Length == 0)
            {
                Console.WriteLine($"TDR manifest {test.Id} v0 unavailable; schema comparison skipped.");
                continue;
            }
            Check(events.Length == 1 && (events[0].Keyword & TraceSessionBuilder.DxgKrnlBaseKeyword) != 0, $"TDR descriptor {test.Id}");
            Check(events[0].Properties.Select(p => (p.Name, p.InType)).SequenceEqual(test.Fields), $"TDR manifest schema {test.Id}");
        }
    }

    private static void CheckSubscriptions()
    {
        var reader = new EtlFileReader();
        var calls = new List<string>();
        void Raw(in DxgKrnlEventInfo _) => calls.Add("raw");
        void A(IGpuEvent _) => calls.Add("a");
        void B(IGpuEvent _) => calls.Add("b");
        reader.GpuEvent += A;
        reader.DxgKrnl += Raw;
        reader.GpuEvent += B;
        reader.GpuEvent += A;
        Fire(reader, 999, [], 1);
        Check(string.Join(',', calls) == "a,raw,b,a", "raw and typed subscription ordering");
        reader.GpuEvent -= A;
        calls.Clear(); Fire(reader, 999, [], 2);
        Check(string.Join(',', calls) == "a,raw,b", "last matching subscription removed");
        reader.GpuEvent -= A; reader.GpuEvent -= B; reader.DxgKrnl -= Raw;
        Check(RawHandler(reader) is null, "all raw bridges detached");
        Action<IGpuEvent> pair = A;
        pair += B;
        reader.GpuEvent += pair; reader.GpuEvent += pair;
        reader.GpuEvent -= pair;
        calls.Clear(); Fire(reader, 999, [], 3);
        Check(string.Join(',', calls) == "a,b", "multicast removal");
        reader.GpuEvent -= pair;
        void Throw(IGpuEvent _) => throw new InvalidOperationException("subscriber");
        reader.GpuEvent += Throw; reader.DxgKrnl += Raw;
        calls.Clear();
        try { Fire(reader, 999, [], 4); throw new Exception("exception not propagated"); }
        catch (InvalidOperationException ex) when (ex.Message == "subscriber") { }
        Check(calls.Count == 0, "exception stops later raw handlers");
        reader.GpuEvent -= Throw; reader.DxgKrnl -= Raw;
    }

    private static void CheckCollector()
    {
        var reader = new EtlFileReader();
        var pending = reader.UseGpuData();
        IEtlReaderPlugin collector = reader.Plugins.Single();
        collector.Attach(reader);
        Fire(reader, 27, Device(8), 1);
        Fire(reader, 26, Data(8, w => { w.P(0); w.P(101); }), 2);
        Fire(reader, 30, Context(8), 3);
        Fire(reader, 178, Data(8, w => { w.P(7); w.U(0); w.U(12); w.L(0); w.U(0); w.U(0); w.U(1); }), 4);
        Fire(reader, 175, Data(8, w => { w.P(7); w.P(0); w.U(0); w.L(55); w.U(12); }), 5);
        Fire(reader, 177, Data(8, w => { w.P(7); w.U(0); w.L(55); w.U(0); w.U(1); }), 8);
        Fire(reader, 175, Data(8, w => { w.P(999); w.P(0); w.U(0); w.L(56); w.U(12); }), 9);
        collector.Complete(new EtlReadResult { TraceStartTime = Start, TraceEndTime = Start.AddTicks(20) });
        IGpuDataSource gpu = pending.Result;
        Check(gpu.DmaPackets.Count == 1 && gpu.EngineExecutions.Count == 1 && gpu.UnresolvedDmaSubmitCount == 1, "collector pairing and unresolved count");
        var packet = gpu.DmaPackets[0];
        Check(packet.SubmissionId == 55 && packet.ContextHandle == 7 && packet.IsPresent && packet.SubmittingProcessId == 42 && packet.SubmittingThreadId == 43 && packet.ExecutionDuration == TimeSpan.FromTicks(3), "paired packet fields");
        collector.Detach(reader);
        Check(RawHandler(reader) is null, "collector bridge detached");
    }

    private static void CheckTrace(string path)
    {
        int rawCount = 0, typedCount = 0, tdrCount = 0, tdrDecoded = 0;
        IGpuEvent? expected = null;
        var reader = new EtlFileReader();
        void Raw(in DxgKrnlEventInfo e)
        {
            rawCount++; expected = EtlFileReader.DecodeGpuEvent(in e);
            if (e.EventId is 540 or 541 or 547 or 548)
            {
                tdrCount++;
                if (expected is not GpuUnparsedEvent) tdrDecoded++;
            }
        }
        void Typed(IGpuEvent e) { typedCount++; Check(Equals(expected, e), "trace raw/typed event mismatch"); }
        reader.DxgKrnl += Raw;
        reader.GpuEvent += Typed;
        reader.ProcessFile(path);
        Check(rawCount > 0 && rawCount == typedCount, "trace raw/typed counts");
        reader.DxgKrnl -= Raw;
        reader.GpuEvent -= Typed;
        int typedOnly = 0;
        void Only(IGpuEvent _) => typedOnly++;
        reader.GpuEvent += Only;
        reader.ProcessFile(path);
        reader.GpuEvent -= Only;
        Check(typedOnly == rawCount, "typed-only dispatch count");
        Console.WriteLine($"GPU trace: {rawCount} raw/typed events and {typedOnly} typed-only events match; TDR events={tdrCount}, decoded={tdrDecoded}.");
    }

    private static byte[] Device(int p) => Data(p, w => { w.P(42); w.P(101); w.U(0); w.P(2); w.U(0); w.U(0); w.U(0); w.P(3); });
    private static byte[] Context(int p) => Data(p, w => { w.P(2); w.U(0); w.U(1); for (int i = 0; i < 6; i++) w.U(0); w.P(7); w.P(8); });
    private static IGpuEvent Decode(ushort id, byte[] payload, int pointerSize, byte version = 0)
    {
        var e = Make(id, payload, pointerSize, 1, version);
        return EtlFileReader.DecodeGpuEvent(in e);
    }
    private static void Fire(EtlFileReader reader, ushort id, byte[] payload, long raw)
    {
        var e = Make(id, payload, 8, raw, 0);
        RawHandler(reader)?.Invoke(in e);
    }
    private static EtlFileReader.DxgKrnlEventHandler? RawHandler(EtlFileReader r) =>
        (EtlFileReader.DxgKrnlEventHandler?)typeof(EtlFileReader).GetField("DxgKrnl", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(r);
    private static DxgKrnlEventInfo Make(ushort id, byte[] payload, int p, long raw, byte version, byte opcode = 0) => new()
    {
        Timestamp = Start.AddTicks(raw), RawTimestamp = raw, ProcessId = 42, ThreadId = 43, ProcessorNumber = 1,
        EventId = id, Version = version, Opcode = opcode, Level = 0, Task = 0, Keyword = 0, PointerSize = p, Payload = payload,
    };
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static byte[] Data(int pointerSize, Action<Writer> write)
    {
        using var stream = new MemoryStream();
        using var binary = new BinaryWriter(stream);
        write(new Writer(binary, pointerSize));
        return stream.ToArray();
    }
    private sealed class Writer(BinaryWriter w, int p)
    {
        public void P(ulong v) { if (p == 4) w.Write((uint)v); else w.Write(v); }
        public void U(uint v) => w.Write(v);
        public void L(ulong v) => w.Write(v);
        public void S(ushort v) => w.Write(v);
        public void B(byte v) => w.Write(v);
    }
}
