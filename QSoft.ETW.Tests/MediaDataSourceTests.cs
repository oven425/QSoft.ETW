using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class MediaDataSourceTests
{
    [Fact]
    public void AudioRetainsRawGlitchEventsWithoutInventingApplication()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var source = new AudioAccumulator(new TimeGrid(start, start.AddSeconds(1), TimeSpan.FromSeconds(1)));
        var data = new AudioEventInfo
        {
            Timestamp = start, RawTimestamp = 42, ProcessId = 100, ThreadId = 200, EventId = 142, Version = 0,
            Opcode = 0, Level = 0, Task = 0, Keyword = 0, PointerSize = 8, Kind = AudioEventKind.EngineGlitch,
            IsFullyDecoded = false, Fields = new AudioEventFields(new UsbEventFields(), null, 142), Payload = [1]
        };
        source.Add(in data);
        Assert.Equal(1, source.CountsByKind[AudioEventKind.EngineGlitch][0]);
        Assert.Null(source.Events[0].PayloadProcessId);
        Assert.Null(source.Events[0].GlitchDurationRaw);
        Assert.Equal(1, source.DecodeIncompleteCount);
    }

    [Fact]
    public void MmcssRetainsDeadlineEventAndUnknownDuration()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var source = new MmcssAccumulator(new TimeGrid(start, start.AddSeconds(1), TimeSpan.FromSeconds(1)));
        var data = new MmcssEventInfo
        {
            Timestamp = start, RawTimestamp = 43, ProcessId = 1, ThreadId = 2, EventId = 15,
            Version = 0, Opcode = 0, Level = 0, Task = 0, Keyword = 0, Kind = MmcssEventKind.DeadlineExpired,
            IsFullyDecoded = false, Fields = new MmcssEventFields(new UsbEventFields(), null), Payload = [1]
        };
        source.Add(in data);
        Assert.Equal(1, source.CountsByKind[MmcssEventKind.DeadlineExpired][0]);
        Assert.Null(source.Events[0].PayloadThreadId);
        Assert.Null(source.Events[0].DurationRaw);
        Assert.Equal(1, source.DecodeIncompleteCount);
    }
}
