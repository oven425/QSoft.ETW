using System.Runtime.InteropServices;

namespace QSoft.ETW;

public sealed partial class EtlFileReader
{
    unsafe partial void HookPerfInfo(DateTime timestamp, EVENT_RECORD* record, ref bool handled)
    {
        if (record->EventHeader.ProviderId == s_perfInfoProviderId)
            handled = DispatchPerfInfo(timestamp, record);
    }

    private const byte SampledProfileOpcode = 46;
    private const byte ThreadDpcOpcode = 66;
    private const byte InterruptOpcode = 67;
    private const byte InterruptOpcodeAlt = 50;
    private const byte DpcOpcode = 68;
    private const byte TimerDpcOpcode = 69;

    public delegate void PerfInfoDpcEventHandler(in DpcEventInfo data);
    public event PerfInfoDpcEventHandler? PerfInfoThreadedDPC;
    public event PerfInfoDpcEventHandler? PerfInfoDPC;
    public event PerfInfoDpcEventHandler? PerfInfoTimerDPC;

    public delegate void PerfInfoIsrEventHandler(in InterruptEventInfo data);
    public event PerfInfoIsrEventHandler? PerfInfoISR;

    public delegate void PerfInfoProfileEventHandler(ProfileEventInfo data);
    public event PerfInfoProfileEventHandler? PerfInfoProfile;

    private unsafe bool DispatchPerfInfo(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
    {
        byte perfInfoOpcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode;
        if (perfInfoOpcode == SampledProfileOpcode)
        {
            var profilehr = ProcessProfileEvent(timestamp, eventRecordPtr->BufferContext.ProcessorNumber, in eventRecordPtr->EventHeader, eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
            if (profilehr != null)
            {
                PerfInfoProfile?.Invoke(profilehr);
            }
            return true;
        }

        if (perfInfoOpcode is ThreadDpcOpcode or DpcOpcode or TimerDpcOpcode)
        {
            var dpchr = ProcessDpcEvent(timestamp, eventRecordPtr->BufferContext.ProcessorNumber, in eventRecordPtr->EventHeader, eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
            if (dpchr is { } dpcEventValue)
            {
                PerfInfoDpcEventHandler? handler = perfInfoOpcode switch
                {
                    ThreadDpcOpcode => PerfInfoThreadedDPC,
                    DpcOpcode => PerfInfoDPC,
                    TimerDpcOpcode => PerfInfoTimerDPC,
                    _ => null,
                };
                handler?.Invoke(in dpcEventValue);
            }
            return true;
        }

        if (perfInfoOpcode is InterruptOpcode or InterruptOpcodeAlt)
        {
            var interrupt = ProcessInterruptEvent(timestamp, eventRecordPtr->BufferContext.ProcessorNumber, in eventRecordPtr->EventHeader, eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
            if (interrupt is { } interruptEventValue)
            {
                PerfInfoISR?.Invoke(in interruptEventValue);
            }
            return true;
        }
        return false;
    }

    private ProfileEventInfo? ProcessProfileEvent(DateTime timestamp, byte processorNumber, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        var pointerSize = GetPointerSize(in header);
        if (userData == 0 || userDataLength < pointerSize)
        {
            return null;
        }

        ulong instructionPointer = ReadPointer(userData, 0, pointerSize);
        return new ProfileEventInfo
        {
            Timestamp = timestamp,
            ProcessorNumber = processorNumber,
            ProcessId = header.ProcessId,
            ThreadId = header.ThreadId,
            EventId = header.EventDescriptor.Id,
            Version = header.EventDescriptor.Version,
            Opcode = header.EventDescriptor.Opcode,
            InstructionPointer = instructionPointer
        };
    }

    private DpcEventInfo? ProcessDpcEvent(DateTime timestamp, byte processorNumber, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        var pointerSize = GetPointerSize(in header);
        const int InitialTimeSize = sizeof(ulong);
        int requiredLength = InitialTimeSize + (int)pointerSize;
        if (userData == 0 || userDataLength < requiredLength)
        {
            return null;
        }

        long initialTimeRaw = Marshal.ReadInt64(userData, 0);
        ulong initialTime = unchecked((ulong)initialTimeRaw);
        ulong routine = ReadPointer(userData, InitialTimeSize, pointerSize);

        return new DpcEventInfo
        {
            Timestamp = timestamp,
            ProcessorNumber = processorNumber,
            EventId = header.EventDescriptor.Id,
            Version = header.EventDescriptor.Version,
            Opcode = header.EventDescriptor.Opcode,
            InitialTime = initialTime,
            InitialTimestamp = ConvertRawTimestamp(initialTimeRaw),
            Routine = routine,
            ElapsedTimeMSec = ComputeElapsedTimeMSec(initialTimeRaw, header.TimeStamp),
        };
    }

    private InterruptEventInfo? ProcessInterruptEvent(DateTime timestamp, byte processorNumber, in EVENT_HEADER header, nint userData, int userDataLength)
    {
        var pointerSize = GetPointerSize(in header);
        const int InitialTimeSize = sizeof(ulong);
        const int ReturnValueSize = sizeof(byte);
        const int VectorSize = sizeof(byte);
        int routineOffset = InitialTimeSize;
        int returnValueOffset = routineOffset + (int)pointerSize;
        int vectorOffset = returnValueOffset + ReturnValueSize;
        int requiredLength = vectorOffset + VectorSize;
        if (userData == 0 || userDataLength < requiredLength)
        {
            return null;
        }

        long initialTimeRaw = Marshal.ReadInt64(userData, 0);
        ulong initialTime = unchecked((ulong)initialTimeRaw);
        ulong routine = ReadPointer(userData, routineOffset, pointerSize);
        byte returnValue = Marshal.ReadByte(userData, returnValueOffset);
        byte vector = Marshal.ReadByte(userData, vectorOffset);

        return new InterruptEventInfo
        {
            Timestamp = timestamp,
            ProcessorNumber = processorNumber,
            EventId = header.EventDescriptor.Id,
            Version = header.EventDescriptor.Version,
            Opcode = header.EventDescriptor.Opcode,
            InitialTime = initialTime,
            InitialTimestamp = ConvertRawTimestamp(initialTimeRaw),
            Routine = routine,
            ReturnValue = returnValue,
            Vector = vector,
            ElapsedTimeMSec = ComputeElapsedTimeMSec(initialTimeRaw, header.TimeStamp),
        };
    }
}

public sealed class InterruptEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public ulong? InitialTime { get; init; }
    /// <summary>由 <see cref="InitialTime"/> 依 ETL clock type 換算得到的 ISR 進入時間。</summary>
    public DateTime? InitialTimestamp { get; init; }
    public ulong? Routine { get; init; }
    public byte? ReturnValue { get; init; }
    public byte? Vector { get; init; }

    /// <summary>
    /// ISR 執行耗時(毫秒),由事件完成時的原始時間戳減去 <see cref="InitialTime"/> 後，
    /// 依 ETL clock type 直接換算而得；語意對應 TraceEvent ISRTraceData 的 ElapsedTimeMSec 欄位。
    /// </summary>
    public double? ElapsedTimeMSec { get; init; }
}

public sealed class ProfileEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required byte ProcessorNumber { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public ulong? InstructionPointer { get; init; }
}

public sealed class DpcEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public ulong? InitialTime { get; init; }
    /// <summary>由 <see cref="InitialTime"/> 依 ETL clock type 換算得到的 DPC 進入時間。</summary>
    public DateTime? InitialTimestamp { get; init; }
    public ulong? Routine { get; init; }

    /// <summary>
    /// DPC 執行耗時(毫秒),由事件完成時的原始時間戳減去 <see cref="InitialTime"/> 後，
    /// 依 ETL clock type 直接換算而得；語意對應 TraceEvent DPCTraceData 的 ElapsedTimeMSec 欄位。
    /// </summary>
    public double? ElapsedTimeMSec { get; init; }
}

public sealed partial class EtlReadResult
{
    public List<ProfileEventInfo> ProfileEvents { get; } = [];
    public List<DpcEventInfo> DpcEvents { get; } = [];
}
