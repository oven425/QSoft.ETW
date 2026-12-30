namespace QSoft.ETW;

/// <summary>已觀察到的 USBVideo 畫面及 USB 錯誤事件數。</summary>
/// <remarks>無事件不代表已啟用 provider，也不代表相機或 USB 沒有問題。</remarks>
public sealed class UsbCameraSeries
{
    internal UsbCameraSeries(TimeGrid grid)
    {
        Grid = grid;
        VideoFrames = new long[grid.Count];
        UsbErrors = new long[grid.Count];
    }

    public TimeGrid Grid { get; }
    /// <summary>全部 USBVideo FillUserBuffer 完成事件；來源無法將畫面區分到個別相機或串流。</summary>
    public long[] VideoFrames { get; }
    /// <summary>全部 USB Critical / Error 事件，不限相機裝置。</summary>
    public long[] UsbErrors { get; }
}

public static class UsbCameraSeriesExtensions
{
    /// <summary>依完成時間或事件時間彙整 USBVideo 畫面和 USB 錯誤。</summary>
    /// <remarks>不根據相鄰畫面推論幀間隔或掉幀，因為來源可能包含多個相機。</remarks>
    public static UsbCameraSeries GetUsbCameraSeries(this IUsbDataSource source, TimeGrid grid)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(grid);
        var result = new UsbCameraSeries(grid);
        foreach (UsbVideoFrameRecord frame in source.VideoFrames)
        {
            int index = grid.IndexOf(frame.CompletionTime);
            if (index >= 0)
                checked { result.VideoFrames[index]++; }
        }
        foreach (UsbErrorRecord error in source.Errors)
        {
            int index = grid.IndexOf(error.Timestamp);
            if (index >= 0)
                checked { result.UsbErrors[index]++; }
        }
        return result;
    }
}
