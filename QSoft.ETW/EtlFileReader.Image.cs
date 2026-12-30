using System.Runtime.InteropServices;
using System.Text;

namespace QSoft.ETW;

public sealed partial class EtlFileReader
{
    unsafe partial void HookImage(DateTime timestamp, EVENT_RECORD* record, ref bool handled)
    {
        if (record->EventHeader.ProviderId == s_kernelTraceControlTaskGuid && record->EventHeader.EventDescriptor.Opcode == ImageIdDbgIdRsdsOpcode)
            DispatchImagePdbIdentity(timestamp, record);
        else if (record->EventHeader.ProviderId == s_imageLoadProviderId)
            DispatchImage(timestamp, record);
        else
            return;
        handled = true;
    }

    private const byte ImageUnloadOpcode = 2;
    private const byte ImageDCStartOpcode = 3;
    private const byte ImageDCStopOpcode = 4;
    private const byte ImageLoadOpcode = 10;
    private const byte ImageIdDbgIdRsdsOpcode = 36;

    public delegate void ImageLoadEventHandler(in ImageLoadEventInfo data);
    public event ImageLoadEventHandler? ImageLoad;
    public event ImageLoadEventHandler? ImageUnload;
    public event ImageLoadEventHandler? ImageDCStart;
    public event ImageLoadEventHandler? ImageDCStop;
    public delegate void ImagePdbIdentityEventHandler(in ImagePdbIdentityEventInfo data);
    /// <summary>讀取 KernelTraceControl merge 注入的 PDB GUID/Age，供跨機器符號解析使用。</summary>
    public event ImagePdbIdentityEventHandler? ImagePdbIdentity;
    public delegate void ImageLoadEventHandlerRef(in ImageLoadEventInfoRef data);
    public event ImageLoadEventHandlerRef? ImageLoadRef;

    private unsafe void DispatchImagePdbIdentity(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
    {
        ImagePdbIdentityEventInfo? identity = ParseImagePdbIdentity(timestamp, in eventRecordPtr->EventHeader,
            eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
        if (identity is { } identityValue)
            ImagePdbIdentity?.Invoke(in identityValue);
    }

    private unsafe void DispatchImage(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
    {
        byte imageOpcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode;
        if (imageOpcode is ImageLoadOpcode or ImageUnloadOpcode or ImageDCStartOpcode or ImageDCStopOpcode)
        {
            var imageEvent = ParseImageLoadPayload(timestamp, imageOpcode, in eventRecordPtr->EventHeader, eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
            if (imageEvent is { } imageEventValue)
            {
                switch (imageOpcode)
                {
                    case ImageLoadOpcode: ImageLoad?.Invoke(in imageEventValue); break;
                    case ImageUnloadOpcode: ImageUnload?.Invoke(in imageEventValue); break;
                    case ImageDCStartOpcode: ImageDCStart?.Invoke(in imageEventValue); break;
                    case ImageDCStopOpcode: ImageDCStop?.Invoke(in imageEventValue); break;
                }
            }
        }
    }

    private ImageLoadEventInfo? ParseImageLoadPayload(DateTime timestamp, byte opcode, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        var pointerSize = GetPointerSize(in header);
        int imageBaseOffset = 0;
        int imageSizeOffset = imageBaseOffset + (int)pointerSize;
        int processIdOffset = imageSizeOffset + (int)pointerSize;
        int imageCheckSumOffset = processIdOffset + sizeof(uint);
        int timeDateStampOffset = imageCheckSumOffset + sizeof(uint);
        int reserved0Offset = timeDateStampOffset + sizeof(uint);
        int defaultBaseOffset = reserved0Offset + sizeof(uint);
        int reservedTailOffset = defaultBaseOffset + (int)pointerSize;
        int fileNameOffset = reservedTailOffset + 4 * sizeof(uint);
        if (userData == 0 || userDataLength < processIdOffset + sizeof(uint))
            return null;
        uint processId = unchecked((uint)Marshal.ReadInt32(userData, processIdOffset));
        bool hasFullFixedPayload = userDataLength >= fileNameOffset;
        return new ImageLoadEventInfo
        {
            Timestamp = timestamp, Opcode = opcode, ProcessId = processId, ThreadId = header.ThreadId,
            ImageBase = hasFullFixedPayload ? ReadPointer(userData, imageBaseOffset, pointerSize) : null,
            ImageSize = hasFullFixedPayload ? ReadPointer(userData, imageSizeOffset, pointerSize) : null,
            ImageCheckSum = hasFullFixedPayload ? unchecked((uint)Marshal.ReadInt32(userData, imageCheckSumOffset)) : null,
            TimeDateStamp = hasFullFixedPayload ? unchecked((uint)Marshal.ReadInt32(userData, timeDateStampOffset)) : null,
            DefaultBase = hasFullFixedPayload ? ReadPointer(userData, defaultBaseOffset, pointerSize) : null,
            FileName = hasFullFixedPayload && fileNameOffset < userDataLength
                ? Marshal.PtrToStringUni(userData + fileNameOffset) ?? string.Empty : string.Empty,
        };
    }

    private unsafe ImagePdbIdentityEventInfo? ParseImagePdbIdentity(DateTime timestamp, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        int pointerSize = (int)GetPointerSize(in header);
        int guidOffset = pointerSize + sizeof(uint);
        int ageOffset = guidOffset + 16;
        int fileNameOffset = ageOffset + sizeof(uint);
        if (userData == 0 || userDataLength < fileNameOffset)
            return null;
        ulong imageBase = ReadPointer(userData, 0, (uint)pointerSize);
        Guid pdbGuid = Marshal.PtrToStructure<Guid>(userData + guidOffset);
        uint age = unchecked((uint)Marshal.ReadInt32(userData, ageOffset));
        int fileNameByteLength = userDataLength - fileNameOffset;
        ReadOnlySpan<byte> fileNameData = new((void*)(userData + fileNameOffset), fileNameByteLength);
        int terminatorIndex = fileNameData.IndexOf((byte)0);
        ReadOnlySpan<byte> fileName = terminatorIndex >= 0 ? fileNameData[..terminatorIndex] : fileNameData;
        return new ImagePdbIdentityEventInfo
        {
            Timestamp = timestamp, ImageBase = imageBase, PdbGuid = pdbGuid,
            PdbAge = age, PdbFileName = Encoding.UTF8.GetString(fileName),
        };
    }

    private unsafe bool TryParseImageLoadPayloadRef(DateTime timestamp, byte opcode, in EVENT_HEADER header, nint userData, int userDataLength, out ImageLoadEventInfoRef result)
    {
        result = default;
        var pointerSize = GetPointerSize(in header);
        int imageBaseOffset = 0;
        int imageSizeOffset = imageBaseOffset + (int)pointerSize;
        int processIdOffset = imageSizeOffset + (int)pointerSize;
        int imageCheckSumOffset = processIdOffset + sizeof(uint);
        int timeDateStampOffset = imageCheckSumOffset + sizeof(uint);
        int reserved0Offset = timeDateStampOffset + sizeof(uint);
        int defaultBaseOffset = reserved0Offset + sizeof(uint);
        int reservedTailOffset = defaultBaseOffset + (int)pointerSize;
        int fileNameOffset = reservedTailOffset + 4 * sizeof(uint);
        if (userData == 0 || userDataLength < processIdOffset + sizeof(uint))
            return false;
        uint processId = unchecked((uint)Marshal.ReadInt32(userData, processIdOffset));
        bool hasFullFixedPayload = userDataLength >= fileNameOffset;
        ReadOnlySpan<char> fileName = ReadOnlySpan<char>.Empty;
        if (hasFullFixedPayload && fileNameOffset < userDataLength)
        {
            int fileNameCharLength = (userDataLength - fileNameOffset) / sizeof(char);
            ReadOnlySpan<char> fileNameData = new((void*)(userData + fileNameOffset), fileNameCharLength);
            int terminatorIndex = fileNameData.IndexOf('\0');
            fileName = terminatorIndex >= 0 ? fileNameData[..terminatorIndex] : fileNameData;
        }
        result = new ImageLoadEventInfoRef
        {
            Timestamp = timestamp, Opcode = opcode, ProcessId = processId, ThreadId = header.ThreadId,
            ImageBase = hasFullFixedPayload ? ReadPointer(userData, imageBaseOffset, pointerSize) : 0,
            ImageSize = hasFullFixedPayload ? ReadPointer(userData, imageSizeOffset, pointerSize) : 0,
            ImageCheckSum = hasFullFixedPayload ? unchecked((uint)Marshal.ReadInt32(userData, imageCheckSumOffset)) : 0,
            TimeDateStamp = hasFullFixedPayload ? unchecked((uint)Marshal.ReadInt32(userData, timeDateStampOffset)) : 0,
            DefaultBase = hasFullFixedPayload ? ReadPointer(userData, defaultBaseOffset, pointerSize) : 0,
            FileName = fileName,
        };
        return true;
    }
}

public readonly record struct ImageLoadEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public uint ThreadId { get; init; }
    public ulong? ImageBase { get; init; }
    public ulong? ImageSize { get; init; }
    public uint? ImageCheckSum { get; init; }
    public uint? TimeDateStamp { get; init; }
    public ulong? DefaultBase { get; init; }
    public string FileName { get; init; }
}

/// <summary>KernelTraceControl merge 注入的 DbgID_RSDS image-to-PDB 身分資料。</summary>
public readonly record struct ImagePdbIdentityEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required ulong ImageBase { get; init; }
    public required Guid PdbGuid { get; init; }
    public required uint PdbAge { get; init; }
    public string PdbFileName { get; init; }
}

public readonly ref struct ImageLoadEventInfoRef
{
    public required DateTime Timestamp { get; init; }
    public required byte Opcode { get; init; }
    public uint ProcessId { get; init; }
    public uint ThreadId { get; init; }
    public ulong ImageBase { get; init; }
    public ulong ImageSize { get; init; }
    public uint ImageCheckSum { get; init; }
    public uint TimeDateStamp { get; init; }
    public ulong DefaultBase { get; init; }
    public ReadOnlySpan<char> FileName { get; init; }

}
