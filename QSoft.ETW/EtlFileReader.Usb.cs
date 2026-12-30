namespace QSoft.ETW;

/// <summary><see cref="EtlFileReader.Usb"/> 事件來自哪一個 USB / 相機 provider。</summary>
public enum UsbEventProvider
{
    /// <summary>Microsoft-Windows-USB-USBXHCI（xHCI 主控制器驅動）。</summary>
    UsbXhci,

    /// <summary>Microsoft-Windows-USB-UCX（USB Host Controller Extension，URB 傳輸事件在這裡）。</summary>
    UsbUcx,

    /// <summary>Microsoft-Windows-USB-USBHUB3（USB 3 Hub 驅動：裝置 / port / 電源）。</summary>
    UsbHub3,

    /// <summary>Microsoft-Windows-USB-USBPORT（舊版 USB 2.0 主控制器驅動）。</summary>
    UsbPort,

    /// <summary>Microsoft-Windows-USB-USBHUB（舊版 USB 2.0 Hub 驅動）。</summary>
    UsbHub,

    /// <summary>USBVideo（UVC 類別驅動 usbvideo.sys）。</summary>
    UsbVideo,

    /// <summary>Microsoft-Windows-MF-FrameServer（Windows Camera Frame Server）。</summary>
    CameraFrameServer,
}

/// <summary>
/// USB / 相機 provider 的單筆事件，由 <see cref="EtlFileReader.Usb"/> 提供。
/// <see cref="Fields"/> 與 <see cref="Payload"/> 只在回呼期間有效。
/// </summary>
public readonly ref struct UsbEventInfo
{
    public required DateTime Timestamp { get; init; }

    /// <summary>ETL 原始時間戳，可用於同一份 ETL 內的精確排序。</summary>
    public required long RawTimestamp { get; init; }

    public required UsbEventProvider Provider { get; init; }
    public required Guid ProviderId { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required byte Level { get; init; }
    public required ushort Task { get; init; }
    public required ulong Keyword { get; init; }

    /// <summary>manifest 的 task 顯示名稱（TDH 會依系統語系在地化，例如 <c>URB_FUNCTION_ISOCH_TRANSFER</c>）；只適合顯示，判斷事件種類請用 <see cref="EventId"/>。</summary>
    public required string TaskName { get; init; }

    /// <summary>manifest 的 opcode 顯示名稱（同樣會在地化，例如 <c>Stop</c> / <c>停止</c>）。</summary>
    public required string OpcodeName { get; init; }

    /// <summary>事件內 Pointer 欄位的大小（4 或 8）。</summary>
    public required int PointerSize { get; init; }

    /// <summary>為 <see langword="false"/> 代表 manifest 無法解析，或 payload 與 manifest 不符而只解出部分欄位。</summary>
    public required bool IsFullyDecoded { get; init; }

    public required UsbEventFields Fields { get; init; }
    public required ReadOnlySpan<byte> Payload { get; init; }
}

public sealed partial class EtlFileReader
{
    unsafe partial void HookUsb(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled)
    {
        if (!TryGetUsbEventProvider(in record->EventHeader.ProviderId, out UsbEventProvider provider)) return;
        if (Usb is not null) DispatchUsbEvent(timestamp, rawTimestamp, provider, record);
        handled = true;
    }

    /// <summary>
    /// USB（USBXHCI / UCX / USBHUB3 / USBPORT / USBHUB）與相機（USBVideo / MF-FrameServer）provider 的事件，
    /// 欄位依 manifest 解碼（含 struct 成員）。沒有訂閱時這些事件不會被解碼。
    /// </summary>
    public delegate void UsbEventHandler(in UsbEventInfo data);
    public event UsbEventHandler? Usb;

    private static bool TryGetUsbEventProvider(in Guid providerId, out UsbEventProvider provider)
    {
        if (providerId == ReaderProviderIds.UsbUcx) { provider = UsbEventProvider.UsbUcx; return true; }
        if (providerId == ReaderProviderIds.UsbXhci) { provider = UsbEventProvider.UsbXhci; return true; }
        if (providerId == ReaderProviderIds.UsbHub3) { provider = UsbEventProvider.UsbHub3; return true; }
        if (providerId == ReaderProviderIds.UsbVideo) { provider = UsbEventProvider.UsbVideo; return true; }
        if (providerId == ReaderProviderIds.CameraFrameServer) { provider = UsbEventProvider.CameraFrameServer; return true; }
        if (providerId == ReaderProviderIds.UsbPort) { provider = UsbEventProvider.UsbPort; return true; }
        if (providerId == ReaderProviderIds.UsbHub) { provider = UsbEventProvider.UsbHub; return true; }
        provider = default;
        return false;
    }

    private unsafe void DispatchUsbEvent(DateTime timestamp, long rawTimestamp, UsbEventProvider provider, EVENT_RECORD* eventRecordPtr)
    {
        ref readonly EVENT_HEADER header = ref eventRecordPtr->EventHeader;
        var key = new SchemaKey(header.ProviderId, header.EventDescriptor.Id, header.EventDescriptor.Version, header.EventDescriptor.Opcode);
        if (!_usbSchemaCache.TryGetValue(key, out UsbEventSchema? schema))
        {
            nint infoPtr = GetOrAddSchema((nint)eventRecordPtr, in header);
            schema = infoPtr == 0 ? null : UsbEventSchema.Create(infoPtr);
            _usbSchemaCache[key] = schema;
        }

        int pointerSize = (int)GetPointerSize(in header);
        ReadOnlySpan<byte> payload = eventRecordPtr->UserData == 0
            ? default
            : new ReadOnlySpan<byte>((void*)eventRecordPtr->UserData, eventRecordPtr->UserDataLength);

        _usbFields.Clear();
        bool decoded = schema is not null && schema.Decode(payload, pointerSize, _usbFields);

        UsbEventInfo info = new()
        {
            Timestamp = timestamp,
            RawTimestamp = rawTimestamp,
            Provider = provider,
            ProviderId = header.ProviderId,
            ProcessId = header.ProcessId,
            ThreadId = header.ThreadId,
            EventId = header.EventDescriptor.Id,
            Version = header.EventDescriptor.Version,
            Opcode = header.EventDescriptor.Opcode,
            Level = header.EventDescriptor.Level,
            Task = header.EventDescriptor.Task,
            Keyword = header.EventDescriptor.Keyword,
            TaskName = schema?.TaskName ?? string.Empty,
            OpcodeName = schema?.OpcodeName ?? string.Empty,
            PointerSize = pointerSize,
            IsFullyDecoded = decoded,
            Fields = _usbFields,
            Payload = payload,
        };

        Usb!(in info);
    }
}
