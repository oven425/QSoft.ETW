using System.Globalization;
using QSoft.ETW;

namespace QSoft.ETW.UseAnalyzer.Analysis;

internal sealed record TimelineCountSeries(string Kind, IReadOnlyList<long> Counts);
internal sealed record TimelineEventQuality(
    long AudioEvents, long AudioDecodeIncomplete, int GpuTdrEvents, long GpuTdrDecodeIncomplete,
    int WheaEvents, long WheaDecodeIncomplete);
internal sealed record TimelineEvents(
    IReadOnlyList<TimelineCountSeries> AudioGlitchRelated,
    IReadOnlyList<TimelineCountSeries> GpuTdrRelated,
    IReadOnlyList<TimelineCountSeries> Whea,
    IReadOnlyList<long> UsbVideoFrames, IReadOnlyList<long> UsbErrors, TimelineEventQuality Quality)
{
    public static TimelineEvents Create(TimeGrid grid, IAudioDataSource audio, IGpuTdrDataSource tdr,
        IWheaDataSource whea, UsbCameraSeries usb)
    {
        WindowAnalyzer.EnsureSameGrid(grid, audio.Grid);
        WindowAnalyzer.EnsureSameGrid(grid, tdr.Grid);
        WindowAnalyzer.EnsureSameGrid(grid, whea.Grid);
        WindowAnalyzer.EnsureSameGrid(grid, usb.Grid);
        TimelineCountSeries[] audioCounts = [.. audio.CountsByKind
            .Where(item => item.Key is AudioEventKind.Glitch or AudioEventKind.EngineGlitch or
                AudioEventKind.GlitchCount or AudioEventKind.GlitchThreshold)
            .Select(item => new TimelineCountSeries(item.Key.ToString(), item.Value))];
        TimelineCountSeries[] tdrCounts = [.. tdr.CountsByEventId.OrderBy(item => item.Key)
            .Select(item => new TimelineCountSeries(item.Key.ToString(CultureInfo.InvariantCulture), item.Value))];
        TimelineCountSeries[] wheaCounts = [.. whea.CountsByDisposition.OrderBy(item => item.Key)
            .Select(item => new TimelineCountSeries(item.Key.ToString(), item.Value))];
        return new(audioCounts, tdrCounts, wheaCounts, usb.VideoFrames, usb.UsbErrors,
            new(audio.EventCount, audio.DecodeIncompleteCount, tdr.Events.Count, tdr.DecodeIncompleteCount,
                whea.Events.Count, whea.DecodeIncompleteCount));
    }
}
