namespace QSoft.ETW;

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
