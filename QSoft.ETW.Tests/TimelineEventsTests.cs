using QSoft.ETW;
using QSoft.ETW.UseAnalyzer.Analysis;

namespace QSoft.ETW.Tests;

public class TimelineEventsTests
{
    [Fact]
    public void PreservesEventKindsCountsAndDecodeLimitations()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(2), TimeSpan.FromSeconds(1));
        var audio = new AudioAccumulator(grid);
        var audioEvent = new AudioEventInfo
        {
            Timestamp = start, RawTimestamp = 42, ProcessId = 100, ThreadId = 200, EventId = 142, Version = 0,
            Opcode = 0, Level = 0, Task = 0, Keyword = 0, PointerSize = 8, Kind = AudioEventKind.EngineGlitch,
            IsFullyDecoded = false, Fields = new AudioEventFields(new UsbEventFields(), null, 142), Payload = [1]
        };
        audio.Add(in audioEvent);
        var tdr = new GpuTdrAccumulator(grid);
        tdr.Add(new GpuUnparsedEvent(new GpuEventHeader(start.AddSeconds(1), 1, 12, 13, 0, 548, 1, 0, 0, 0, 0, 8)));
        var whea = new WheaAccumulator(grid);
        var wheaEvent = new WheaEventInfo
        {
            Timestamp = start, RawTimestamp = 42, ProcessId = 1, ThreadId = 2, EventId = 19, Version = 0,
            Opcode = 0, Level = 0, Task = 0, Keyword = 0, Kind = WheaEventKind.Processor,
            Disposition = WheaErrorDisposition.Corrected, IsFullyDecoded = false,
            Fields = new WheaEventFields(new UsbEventFields(), null), Payload = [1]
        };
        whea.Add(in wheaEvent);
        var usb = new UsbCameraSeries(grid);
        usb.VideoFrames[1] = 4;
        usb.UsbErrors[0] = 1;
        var network = new TcpipDiagnosticAccumulator(grid);
        var networkEvent = new TcpipDiagnosticEventInfo
        {
            Timestamp = start, RawTimestamp = 42, ProcessId = 100, ThreadId = 200, EventId = 1214,
            Version = 0, Opcode = 0, Level = 0, Task = 0, Keyword = 0, Kind = TcpipDiagnosticKind.Drop,
            IsFullyDecoded = false, Fields = new TcpipDiagnosticFields(new UsbEventFields(), null), Payload = [1]
        };
        network.Add(in networkEvent);
        var storage = new StorageHealthAccumulator(grid);
        var storageEvent = new StorageEventInfo
        {
            Provider = StorageEventProvider.StorPort, Timestamp = start, RawTimestamp = 42, ProcessId = 1, ThreadId = 2,
            EventId = 1, Version = 1, Opcode = 0, Level = 0, Task = 0, Keyword = 0, Kind = StorageEventKind.Reset,
            IsFullyDecoded = false, Fields = new StorageEventFields(new UsbEventFields(), null), Payload = [1]
        };
        storage.Add(in storageEvent);
        var mmcss = new MmcssAccumulator(grid);
        var mmcssEvent = new MmcssEventInfo
        {
            Timestamp = start, RawTimestamp = 43, ProcessId = 1, ThreadId = 2, EventId = 15,
            Version = 0, Opcode = 0, Level = 0, Task = 0, Keyword = 0, Kind = MmcssEventKind.DeadlineExpired,
            IsFullyDecoded = false, Fields = new MmcssEventFields(new UsbEventFields(), null), Payload = [1]
        };
        mmcss.Add(in mmcssEvent);

        TimelineEvents events = TimelineEvents.Create(grid, audio, tdr, whea, usb, network, storage, mmcss);

        Assert.Equal("EngineGlitch", Assert.Single(events.AudioGlitchRelated).Kind);
        Assert.Equal([1L, 0L], events.AudioGlitchRelated[0].Counts);
        Assert.Equal("548", Assert.Single(events.GpuTdrRelated).Kind);
        Assert.Equal([0L, 1L], events.GpuTdrRelated[0].Counts);
        Assert.Equal("Corrected", Assert.Single(events.Whea).Kind);
        Assert.Equal("Drop", Assert.Single(events.NetworkDiagnostics).Kind);
        Assert.Equal("Reset", Assert.Single(events.StorageDiagnostics).Kind);
        Assert.Equal("DeadlineExpired", Assert.Single(events.MmcssRelated).Kind);
        Assert.Equal([0L, 4L], events.UsbVideoFrames);
        Assert.Equal([1L, 0L], events.UsbErrors);
        Assert.Equal(1, events.Quality.AudioDecodeIncomplete);
        Assert.Equal(1, events.Quality.GpuTdrDecodeIncomplete);
        Assert.Equal(1, events.Quality.WheaDecodeIncomplete);
        Assert.Equal(1, events.Quality.NetworkDecodeIncomplete);
        Assert.Equal(1, events.Quality.StorageDecodeIncomplete);
        Assert.Equal(1, events.Quality.MmcssDecodeIncomplete);
    }

    [Fact]
    public void RejectsMismatchedTimeGrids()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(2), TimeSpan.FromSeconds(1));
        var other = new TimeGrid(start, start.AddSeconds(3), TimeSpan.FromSeconds(1));
        Assert.Throws<ArgumentException>(() => TimelineEvents.Create(grid, new AudioAccumulator(other),
            new GpuTdrAccumulator(grid), new WheaAccumulator(grid), new UsbCameraSeries(grid),
            new TcpipDiagnosticAccumulator(grid), new StorageHealthAccumulator(grid), new MmcssAccumulator(grid)));
    }
}
