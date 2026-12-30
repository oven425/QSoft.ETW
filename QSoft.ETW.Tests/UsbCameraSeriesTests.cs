using QSoft.ETW;

namespace QSoft.ETW.Tests;

public class UsbCameraSeriesTests
{
    [Fact]
    public void CountsFrameCompletionAndGlobalUsbErrorsWithinTrace()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grid = new TimeGrid(start, start.AddSeconds(2), TimeSpan.FromSeconds(1));
        IUsbDataSource source = new FakeUsbSource(
            [new UsbVideoFrameRecord { CompletionTime = start.AddMilliseconds(999) },
             new UsbVideoFrameRecord { CompletionTime = start.AddSeconds(1) },
             new UsbVideoFrameRecord { CompletionTime = start.AddSeconds(2) }],
            [new UsbErrorRecord { Timestamp = start.AddSeconds(1) }]);

        UsbCameraSeries series = source.GetUsbCameraSeries(grid);

        Assert.Equal([1L, 1L], series.VideoFrames);
        Assert.Equal([0L, 1L], series.UsbErrors);
    }

    private sealed record FakeUsbSource(
        IReadOnlyList<UsbVideoFrameRecord> VideoFrames,
        IReadOnlyList<UsbErrorRecord> Errors) : IUsbDataSource
    {
        public IReadOnlyList<UsbControllerRecord> Controllers => [];
        public IReadOnlyList<UsbDeviceRecord> Devices => [];
        public IReadOnlyList<UsbEndpointRecord> Endpoints => [];
        public IReadOnlyList<UsbTransferRecord> Transfers => [];
        public IReadOnlyList<UsbEndpointTransferSummary> EndpointSummaries => [];
        public IReadOnlyList<UsbPowerTransitionRecord> PowerTransitions => [];
        public IReadOnlyList<UsbPortStatusRecord> PortStatusChanges => [];
        public IReadOnlyList<UsbVideoDeviceEventRecord> VideoDeviceEvents => [];
        public IReadOnlyList<CameraDeviceRecord> CameraDevices => [];
        public IReadOnlyList<CameraStreamRecord> CameraStreams => [];
        public IReadOnlyList<CameraCaptureStatisticsRecord> CaptureStatistics => [];
        public IReadOnlyList<CameraMediaTypeRecord> MediaTypeChanges => [];
        public IReadOnlyList<UsbEventCountRecord> EventCounts => [];
    }
}
