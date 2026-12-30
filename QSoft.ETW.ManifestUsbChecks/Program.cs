using QSoft.ETW;

if (args.Length != 1)
    throw new ArgumentException("Supply an ETL containing USB or camera provider events.");

var reader = new EtlFileReader();
foreach (Guid provider in new[]
{
    ReaderProviderIds.UsbXhci, ReaderProviderIds.UsbUcx, ReaderProviderIds.UsbHub3,
    ReaderProviderIds.UsbPort, ReaderProviderIds.UsbHub, ReaderProviderIds.UsbVideo,
    ReaderProviderIds.CameraFrameServer,
})
    reader.SubscribeManifestEvents(provider);

long manifestCount = 0;
long usbCount = 0;
Guid providerId = default;
ushort eventId = 0;
long rawTimestamp = 0;
bool decoded = false;
byte[] payload = [];
Dictionary<string, UsbFieldValue> fields = [];
reader.ManifestEvent += (in ManifestEventInfo e) =>
{
    if (manifestCount != usbCount)
        throw new InvalidOperationException("A manifest callback was not followed by its USB callback.");
    manifestCount++;
    providerId = e.ProviderId;
    eventId = e.EventId;
    rawTimestamp = e.RawTimestamp;
    decoded = e.IsFullyDecoded;
    payload = e.Payload.ToArray();
    fields = e.Fields.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
};
reader.Usb += (in UsbEventInfo e) =>
{
    if (manifestCount != usbCount + 1 || providerId != e.ProviderId || eventId != e.EventId ||
        rawTimestamp != e.RawTimestamp || decoded != e.IsFullyDecoded ||
        !e.Payload.SequenceEqual(payload) || fields.Count != e.Fields.Count)
        throw new InvalidOperationException("Manifest and USB callbacks did not report the same event.");
    foreach (var pair in fields)
    {
        if (!e.Fields.TryGetValue(pair.Key, out UsbFieldValue value) ||
            value.Kind != pair.Value.Kind || value.RawBits != pair.Value.RawBits ||
            value.Text != pair.Value.Text || value.IsHex != pair.Value.IsHex)
            throw new InvalidOperationException("Manifest and USB decoded fields differ.");
    }
    usbCount++;
};
reader.ProcessFile(args[0]);
if (usbCount == 0 || usbCount != manifestCount)
    throw new InvalidOperationException("The trace did not exercise paired manifest and USB callbacks.");
Console.WriteLine($"PASS manifest={manifestCount}, USB={usbCount}");
