using System.Globalization;
using QSoft.ETW;

namespace QSoft.ETW.UseAnalyzer.Analysis;

internal sealed record TimelineCountSeries(string Kind, IReadOnlyList<long> Counts);
internal sealed record TimelineEventQuality(
    long AudioEvents, long AudioDecodeIncomplete, int GpuTdrEvents, long GpuTdrDecodeIncomplete,
    int WheaEvents, long WheaDecodeIncomplete, long NetworkEvents, long NetworkDecodeIncomplete,
    long StorageEvents, long StorageDecodeIncomplete, long MmcssEvents, long MmcssDecodeIncomplete);
internal sealed record TimelineEvents(
    IReadOnlyList<TimelineCountSeries> AudioGlitchRelated,
    IReadOnlyList<TimelineCountSeries> GpuTdrRelated,
    IReadOnlyList<TimelineCountSeries> Whea,
    IReadOnlyList<TimelineCountSeries> NetworkDiagnostics,
    IReadOnlyList<TimelineCountSeries> StorageDiagnostics,
    IReadOnlyList<TimelineCountSeries> MmcssRelated,
    IReadOnlyList<long> UsbVideoFrames, IReadOnlyList<long> UsbErrors, TimelineEventQuality Quality)
{
    public static TimelineEvents Create(TimeGrid grid, IAudioDataSource audio, IGpuTdrDataSource tdr,
        IWheaDataSource whea, UsbCameraSeries usb, ITcpipDiagnosticDataSource network,
        IStorageHealthDataSource storage, IMmcssDataSource mmcss)
    {
        WindowAnalyzer.EnsureSameGrid(grid, audio.Grid);
        WindowAnalyzer.EnsureSameGrid(grid, tdr.Grid);
        WindowAnalyzer.EnsureSameGrid(grid, whea.Grid);
        WindowAnalyzer.EnsureSameGrid(grid, usb.Grid);
        WindowAnalyzer.EnsureSameGrid(grid, network.Grid);
        WindowAnalyzer.EnsureSameGrid(grid, storage.Grid);
        WindowAnalyzer.EnsureSameGrid(grid, mmcss.Grid);
        TimelineCountSeries[] audioCounts = [.. audio.CountsByKind
            .Where(item => item.Key is AudioEventKind.Glitch or AudioEventKind.EngineGlitch or
                AudioEventKind.GlitchCount or AudioEventKind.GlitchThreshold)
            .Select(item => new TimelineCountSeries(item.Key.ToString(), item.Value))];
        TimelineCountSeries[] tdrCounts = [.. tdr.CountsByEventId.OrderBy(item => item.Key)
            .Select(item => new TimelineCountSeries(item.Key.ToString(CultureInfo.InvariantCulture), item.Value))];
        TimelineCountSeries[] wheaCounts = [.. whea.CountsByDisposition.OrderBy(item => item.Key)
            .Select(item => new TimelineCountSeries(item.Key.ToString(), item.Value))];
        TimelineCountSeries[] networkCounts = [.. network.CountsByKind
            .Where(item => item.Key is TcpipDiagnosticKind.Drop or TcpipDiagnosticKind.RetransmitTimeout or
                TcpipDiagnosticKind.ConnectFailure or TcpipDiagnosticKind.AcceptFailure or
                TcpipDiagnosticKind.BindFailure or TcpipDiagnosticKind.EndpointCreateFailure)
            .Select(item => new TimelineCountSeries(item.Key.ToString(), item.Value))];
        TimelineCountSeries[] storageCounts = [.. storage.CountsByKind
            .Where(item => item.Key is StorageEventKind.Reset or StorageEventKind.LinkDown or StorageEventKind.LinkUp or
                StorageEventKind.Retry or StorageEventKind.Timeout or StorageEventKind.ErrorSummary or
                StorageEventKind.Error or StorageEventKind.DeviceWarning or StorageEventKind.DeviceFailed)
            .Select(item => new TimelineCountSeries(item.Key.ToString(), item.Value))];
        TimelineCountSeries[] mmcssCounts = [.. mmcss.CountsByKind
            .Where(item => item.Key is MmcssEventKind.DeadlineExpired or MmcssEventKind.PreDeadlineExpired or
                MmcssEventKind.ThreadBufferingStart or MmcssEventKind.ThreadBufferingStop)
            .Select(item => new TimelineCountSeries(item.Key.ToString(), item.Value))];
        return new(audioCounts, tdrCounts, wheaCounts, networkCounts, storageCounts, mmcssCounts,
            usb.VideoFrames, usb.UsbErrors,
            new(audio.EventCount, audio.DecodeIncompleteCount, tdr.Events.Count, tdr.DecodeIncompleteCount,
                whea.Events.Count, whea.DecodeIncompleteCount, network.EventCount, network.DecodeIncompleteCount,
                storage.EventCount, storage.DecodeIncompleteCount, mmcss.EventCount, mmcss.DecodeIncompleteCount));
    }
}
