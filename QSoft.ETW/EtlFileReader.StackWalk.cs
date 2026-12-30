using System.Runtime.InteropServices;

namespace QSoft.ETW;

public sealed partial class EtlFileReader
{
    unsafe partial void HookStackWalk(DateTime timestamp, EVENT_RECORD* record, ref bool handled)
    {
        if (record->EventHeader.ProviderId != s_stackWalkProviderId) return;
        DispatchStackWalk(timestamp, record);
        handled = true;
    }

    private const byte StackWalkOpcode = 32;

    public delegate void StackWalkEventHandler(StackWalkEventInfo data);
    /// <summary>核心事件附帶的呼叫堆疊;擷取需 <see cref="TraceSessionBuilder.WithKernelStackTracing"/>。</summary>
    public event StackWalkEventHandler? StackWalk;

    private unsafe void DispatchStackWalk(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
    {
        if (StackWalk is not null &&
            eventRecordPtr->EventHeader.EventDescriptor.Opcode == StackWalkOpcode &&
            ParseStackWalkPayload(timestamp, eventRecordPtr->BufferContext.ProcessorNumber, in eventRecordPtr->EventHeader,
                eventRecordPtr->UserData, eventRecordPtr->UserDataLength) is { } stackEvent)
        {
            StackWalk(stackEvent);
        }
    }

    private StackWalkEventInfo? ParseStackWalkPayload(DateTime timestamp, byte processorNumber, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        // EventTimeStamp(uint64), StackProcess(uint32), StackThread(uint32), Stack1..N(pointer)
        const int FixedSize = sizeof(ulong) + sizeof(uint) + sizeof(uint);
        uint pointerSize = GetPointerSize(in header);
        if (userData == 0 || userDataLength < FixedSize)
        {
            return null;
        }

        long rawEventTimestamp = Marshal.ReadInt64(userData, 0);
        int frameCount = (userDataLength - FixedSize) / (int)pointerSize;
        ulong[] addresses = new ulong[frameCount];
        for (int i = 0; i < frameCount; i++)
        {
            addresses[i] = ReadPointer(userData, FixedSize + i * (int)pointerSize, pointerSize);
        }

        return new StackWalkEventInfo
        {
            Timestamp = timestamp,
            EventTimestamp = ConvertRawTimestamp(rawEventTimestamp),
            RawEventTimestamp = unchecked((ulong)rawEventTimestamp),
            ProcessorNumber = processorNumber,
            ProcessId = unchecked((uint)Marshal.ReadInt32(userData, sizeof(ulong))),
            ThreadId = unchecked((uint)Marshal.ReadInt32(userData, sizeof(ulong) + sizeof(uint))),
            Addresses = addresses,
        };
    }
}

/// <summary>
/// StackWalk provider opcode 32:附屬於另一個核心事件(CSwitch、SampledProfile、ReadyThread…)的呼叫堆疊,
/// 以 <see cref="EventTimestamp"/> 與 <see cref="ThreadId"/> 對應原事件。位址順序為由內(最新的框架)到外。
/// </summary>
public sealed class StackWalkEventInfo
{
    public required DateTime Timestamp { get; init; }
    /// <summary>所屬事件的時間戳(原始時鐘值換算而來),與該事件的 Timestamp 相同。</summary>
    public required DateTime EventTimestamp { get; init; }
    public required ulong RawEventTimestamp { get; init; }
    public required byte ProcessorNumber { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required ulong[] Addresses { get; init; }
}
