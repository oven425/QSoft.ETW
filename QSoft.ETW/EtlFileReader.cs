using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Dynamic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;


namespace QSoft.ETW;

public interface IEtlReaderPlugin
{
    void Attach(EtlFileReader reader);
    void Complete(EtlReadResult result);
    void Detach(EtlFileReader reader);
}

internal static class ReaderProviderIds
{
    internal static readonly Guid WmiActivity = new("1418ef04-b0b4-4623-bf7e-d74ab47bbdaa");
    internal static readonly Guid EnergyEstimationEngine = new("ddcc3826-a68a-4e0d-bcfd-9c06c27c6948");
    internal static readonly Guid PowerMeterPolling = new("306c4e0b-e148-543d-315b-c618eb93157c");
    internal static readonly Guid DxgKrnl = new("802ec45a-1e99-4b83-9920-87c98277ba9d");
    internal static readonly Guid Services = new("0063715b-eeda-4007-9429-ad526f62696e");
    internal static readonly Guid ServicesSvchost = new("06184c97-5201-480e-92af-3a3626c5b140");
    internal static readonly Guid UsbXhci = new("30e1d284-5d88-459c-83fd-6345b39b19ec");
    internal static readonly Guid UsbUcx = new("36da592d-e43a-4e28-af6f-4bc57c5a11e8");
    internal static readonly Guid UsbHub3 = new("ac52ad17-cc01-4f85-8df5-4dce4333c99b");
    internal static readonly Guid UsbPort = new("c88a4ef5-d048-4013-9408-e04b7db2814a");
    internal static readonly Guid UsbHub = new("7426a56b-e2d5-4b30-bdef-b31815c1a74a");
    internal static readonly Guid UsbVideo = new("da1d1dbd-3186-4fa2-bc2d-075efd9e43e2");
    internal static readonly Guid CameraFrameServer = new("9e22a3ed-7b32-4b99-b6c2-21dd6ace01e1");
}

internal static class PowerProviderIds
{
    internal static readonly Guid KernelAcpi = new("c514638f-7723-485b-bcfc-96565d735d4a");
    internal static readonly Guid KernelPower = new("331c3b3a-2005-44c2-ac5e-77220c37d6b4");
    internal static readonly Guid KernelProcessorPower = new("0f67e49f-fe51-4e9f-b490-6f2948cc6027");
    internal static readonly Guid UserModePowerService = new("ce8dee0b-d539-4000-b0f8-77bed049c590");
}

internal static class EtwNativeConstants
{
    internal const uint PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000u;
    internal const uint PROCESS_TRACE_MODE_RAW_TIMESTAMP = 0x00001000u;
    internal const ulong InvalidProcessTraceHandle = ulong.MaxValue;
    internal const uint ERROR_SUCCESS = 0;
    internal const uint ERROR_INSUFFICIENT_BUFFER = 122;
    internal const ushort EVENT_HEADER_FLAG_32_BIT_HEADER = 0x0020;
    internal const uint EVENT_TRACE_CLOCK_PERFCOUNTER = 1;
    internal const uint EVENT_TRACE_CLOCK_SYSTEMTIME = 2;
    internal const uint EVENT_TRACE_CLOCK_CPUCYCLE = 3;
}

[InlineArray(32)]
internal struct WCharBuffer32
{
    private ushort _element0;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SYSTEMTIME
{
    public ushort wYear;
    public ushort wMonth;
    public ushort wDayOfWeek;
    public ushort wDay;
    public ushort wHour;
    public ushort wMinute;
    public ushort wSecond;
    public ushort wMilliseconds;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TIME_ZONE_INFORMATION
{
    public int Bias;
    public WCharBuffer32 StandardName;
    public SYSTEMTIME StandardDate;
    public int StandardBias;
    public WCharBuffer32 DaylightName;
    public SYSTEMTIME DaylightDate;
    public int DaylightBias;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ETW_BUFFER_CONTEXT
{
    public byte ProcessorNumber;
    public byte Alignment;
    public ushort LoggerId;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_TRACE_HEADER
{
    public ushort Size;
    public ushort FieldTypeFlags;
    public byte Type;
    public byte Level;
    public ushort Version;
    public int ThreadId;
    public int ProcessId;
    public long TimeStamp;
    public Guid Guid;
    public int KernelTime;
    public int UserTime;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_TRACE
{
    public EVENT_TRACE_HEADER Header;
    public uint InstanceId;
    public uint ParentInstanceId;
    public Guid ParentGuid;
    public nint MofData;
    public uint MofLength;
    public uint ClientContext;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TRACE_LOGFILE_HEADER
{
    public uint BufferSize;
    public uint Version;
    public uint ProviderVersion;
    public uint NumberOfProcessors;
    public long EndTime;
    public uint TimerResolution;
    public uint MaximumFileSize;
    public uint LogFileMode;
    public uint BuffersWritten;
    public TRACE_LOGFILE_HEADER_UNION LogInstance;
    public nint LoggerName;
    public nint LogFileName;
    public TIME_ZONE_INFORMATION TimeZone;
    public long BootTime;
    public long PerfFreq;
    public long StartTime;
    public uint ReservedFlags;
    public uint BuffersLost;
}

[StructLayout(LayoutKind.Explicit)]
internal struct TRACE_LOGFILE_HEADER_UNION
{
    [FieldOffset(0)]
    public Guid LogInstanceGuid;

    [FieldOffset(0)]
    public uint StartBuffers;

    [FieldOffset(4)]
    public uint PointerSize;

    [FieldOffset(8)]
    public uint EventsLost;

    [FieldOffset(12)]
    public uint CpuSpeedInMHz;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct EVENT_TRACE_LOGFILEW
{
    public nint LogFileName;
    public nint LoggerName;
    public long CurrentTime;
    public uint BuffersRead;
    public uint ProcessTraceMode;
    public EVENT_TRACE CurrentEvent;
    public TRACE_LOGFILE_HEADER LogfileHeader;
    public nint BufferCallback;
    public uint BufferSize;
    public uint Filled;
    public uint EventsLost;
    public delegate* unmanaged[Stdcall]<EVENT_RECORD*, void> EventRecordCallback;
    public uint IsKernelTrace;
    public nint Context;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_DESCRIPTOR
{
    public ushort Id;
    public byte Version;
    public byte Channel;
    public byte Level;
    public byte Opcode;
    public ushort Task;
    public ulong Keyword;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_HEADER
{
    public ushort Size;
    public ushort HeaderType;
    public ushort Flags;
    public ushort EventProperty;
    public uint ThreadId;
    public uint ProcessId;
    public long TimeStamp;
    public Guid ProviderId;
    public EVENT_DESCRIPTOR EventDescriptor;
    public ulong ProcessorTime;
    public Guid ActivityId;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_RECORD
{
    public EVENT_HEADER EventHeader;
    public ETW_BUFFER_CONTEXT BufferContext;
    public ushort ExtendedDataCount;
    public ushort UserDataLength;
    public nint ExtendedData;
    public nint UserData;
    public nint UserContext;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_HEADER_EXTENDED_DATA_ITEM
{
    public ushort Reserved1;
    public ushort ExtType;
    public ushort LinkageAndReserved2;
    public ushort DataSize;
    public ulong DataPtr;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PROPERTY_DATA_DESCRIPTOR
{
    public ulong PropertyName;
    public uint ArrayIndex;
    public uint Reserved;
}

[Flags]
internal enum PROPERTY_FLAGS : int
{
    PropertyStruct = 0x1,
    PropertyParamLength = 0x2,
    PropertyParamCount = 0x4,
    PropertyWBEMXmlFragment = 0x8,
    PropertyParamFixedLength = 0x10,
    PropertyParamFixedCount = 0x20,
    PropertyHasTags = 0x40,
    PropertyHasCustomSchema = 0x80,
}

[StructLayout(LayoutKind.Sequential)]
internal struct TRACE_EVENT_INFO
{
    public Guid ProviderGuid;
    public Guid EventGuid;
    public EVENT_DESCRIPTOR EventDescriptor;
    public int DecodingSource;
    public int ProviderNameOffset;
    public int LevelNameOffset;
    public int ChannelNameOffset;
    public int KeywordsNameOffset;
    public int TaskNameOffset;
    public int OpcodeNameOffset;
    public int EventMessageOffset;
    public int ProviderMessageOffset;
    public int BinaryXMLOffset;
    public int BinaryXMLSize;
    public int ActivityIDNameOffset;
    public int RelatedActivityIDNameOffset;
    public int PropertyCount;
    public int TopLevelPropertyCount;
    public int Flags;
}


[StructLayout(LayoutKind.Sequential)]
internal struct EVENT_PROPERTY_INFO
{
    public PROPERTY_FLAGS Flags;
    public int NameOffset;
    public ushort InType;
    public ushort OutType;
    public int MapNameOffsetOrPadding;
    public ushort Count;
    public ushort Length;
    public int Reserved;
}

internal readonly record struct SchemaKey(Guid ProviderId, ushort Id, byte Version, byte Opcode);

/// <summary>
/// 對應 TDH (Trace Data Helper) 的 TDH_IN_TYPE,描述屬性原始資料的二進位格式/大小。
/// </summary>
internal enum TdhInType : ushort
{
    Null = 0,
    UnicodeString = 1,
    AnsiString = 2,
    Int8 = 3,
    UInt8 = 4,
    Int16 = 5,
    UInt16 = 6,
    Int32 = 7,
    UInt32 = 8,
    Int64 = 9,
    UInt64 = 10,
    Float = 11,
    Double = 12,
    Boolean = 13,
    Binary = 14,
    Guid = 15,
    Pointer = 16,
    FileTime = 17,
    SystemTime = 18,
    Sid = 19,
    HexInt32 = 20,
    HexInt64 = 21,
    /// <summary>MOF 固定長度 WCHAR 陣列(例如 SystemConfig 的 ComputerName/ProcessorName)。</summary>
    UnicodeChar = 306,
    AnsiChar = 307,
    WBEMSID = 310,
}

/// <summary>
/// 對應 TDH (Trace Data Helper) 的 TDH_OUT_TYPE,描述屬性的顯示/語意呈現方式。
/// </summary>
internal enum TdhOutType : ushort
{
    Null = 0,
    String = 1,
    DateTime = 2,
    Byte = 3,
    UnsignedByte = 4,
    Int = 6,
    UnsignedInt = 7,
    HexInt32 = 10,
    Pid = 12,
    Tid = 13,
    Port = 14,
    Ipv4 = 15,
    Guid = 21,
    HResult = 25,
    ErrorCode = 30,
}

internal readonly record struct CachedProperty(
    string Name,
    PROPERTY_FLAGS Flags,
    TdhInType InType,
    TdhOutType OutType,
    ushort Length);

internal sealed class CachedSchema
{
    public required nint NativeInfoPtr { get; init; }
    public required Dictionary<string, CachedProperty> Properties { get; init; }

    
}

public sealed partial class EtlReadResult
{
    public string SourceFilePath { get; internal set; } = string.Empty;
    public DateTime? TraceStartTime { get; set; }
    public DateTime? TraceEndTime { get; set; }
    public uint ProcessorCount { get; set; }
    public uint BuffersLost { get; set; }
    public uint EventsLost { get; set; }
    /// <summary>QueryPerformanceCounter 頻率(ticks/秒),取自 ETL 檔頭(TRACE_LOGFILE_HEADER.PerfFreq),
    /// 供外部自行換算 DPC/ISR 等事件內嵌的原始 QPC 時間戳記使用。未知時為 0。</summary>
    public long PerfFreq { get; set; }
    /// <summary>系統開機時間,取自 ETL 檔頭(TRACE_LOGFILE_HEADER.BootTime);未知時為 null。</summary>
    public DateTime? BootTime { get; set; }
    /// <summary>處理器基本頻率(MHz),取自 ETL 檔頭;未知時為 0。</summary>
    public uint CpuSpeedInMHz { get; set; }
}

internal static partial class NativeMethods
{
    [LibraryImport("advapi32.dll", EntryPoint = "OpenTraceW", SetLastError = true)]
    internal static partial ulong OpenTrace(ref EVENT_TRACE_LOGFILEW logfile);

    [LibraryImport("advapi32.dll", EntryPoint = "ProcessTrace", SetLastError = true)]
    internal static partial uint ProcessTrace(ref ulong handleArray, uint handleCount, nint startTime, nint endTime);

    [LibraryImport("advapi32.dll", EntryPoint = "CloseTrace")]
    internal static partial uint CloseTrace(ulong traceHandle);

    [LibraryImport("tdh.dll", EntryPoint = "TdhGetEventInformation")]
    internal static unsafe partial uint TdhGetEventInformation(EVENT_RECORD* pEvent, uint tdhContextCount, nint pTdhContext, nint pBuffer, ref uint pBufferSize);

    [LibraryImport("tdh.dll", EntryPoint = "TdhGetEventInformation")]
    internal static partial uint TdhGetEventInformation(nint pEvent, uint tdhContextCount, nint pTdhContext, nint pBuffer, ref uint pBufferSize);

    [LibraryImport("tdh.dll", EntryPoint = "TdhFormatProperty")]
    internal static partial uint TdhFormatProperty(
        nint pEventInfo,
        nint pMapInfo,
        uint pointerSize,
        ushort propertyInType,
        ushort propertyOutType,
        ushort propertyLength,
        ushort userDataLength,
        nint userData,
        ref uint bufferSize,
        nint buffer,
        out ushort userDataConsumed);


    [LibraryImport("tdh.dll", EntryPoint = "TdhGetPropertySize")]
    internal static unsafe partial uint TdhGetPropertySize(
    EVENT_RECORD* pEvent,
    uint tdhContextCount,
    nint pTdhContext,
    uint propertyDataCount,
    PROPERTY_DATA_DESCRIPTOR* pPropertyData,
    out uint propertySize);

    [LibraryImport("tdh.dll", EntryPoint = "TdhGetProperty")]
    internal static unsafe partial uint TdhGetProperty(
        EVENT_RECORD* pEvent,
        uint tdhContextCount,
        nint pTdhContext,
        uint propertyDataCount,
        PROPERTY_DATA_DESCRIPTOR* pPropertyData,
        uint bufferSize,
        byte* buffer);

    [LibraryImport("advapi32.dll", EntryPoint = "ConvertSidToStringSidW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ConvertSidToStringSid(nint sid, out nint stringSid);

    [LibraryImport("kernel32.dll", EntryPoint = "LocalFree")]
    internal static partial nint LocalFree(nint hMem);

}

public sealed partial class EtlFileReader
{
    private readonly Guid s_processProviderId = new("3d6fa8d0-fe05-11d0-9dda-00c04fd7ba7c");
    private readonly Guid s_imageLoadProviderId = new("2cb15d1d-5fc1-11d2-abe1-00a0c911f518");
    private readonly Guid s_kernelTraceControlTaskGuid = new("b3e675d7-2554-4f18-830b-2762732560de");
    private readonly Guid s_threadProviderId = new("3d6fa8d1-fe05-11d0-9dda-00c04fd7ba7c");
    private readonly Guid s_diskIoProviderId = new("3d6fa8d4-fe05-11d0-9dda-00c04fd7ba7c");
    private readonly Guid s_fileIoProviderId = new("90cbdc39-4a3e-11d1-84f4-0000f80464e3");
    private readonly Guid s_tcpIpProviderId = new("9a280ac0-c8e0-11d1-84e2-00c04fb998a2");
    private readonly Guid s_udpIpProviderId = new("bf3a50c5-a9c9-4988-a005-2df0b7c80f80");
    private readonly Guid s_processorPowerProviderId = new("0f67e49f-fe51-4e9f-b490-6f2948cc6027");
    private readonly Guid s_alpcProviderId = new("45d8cccd-539f-4b72-a8b7-5c683142609a");
    private const ushort ProcessorDeliveredPerfEventId = 111;
    private long _perfFrequency;
    private readonly Guid s_perfInfoProviderId = new("ce1dbfb4-137e-4da6-87b0-3f59aa102cbc");
    private readonly Guid s_kernelMemoryProviderId = new("d1d93ef7-e1f2-4f45-9943-03d245fe6c00");
    private readonly Guid s_systemConfigProviderId = new("01853a65-418f-4f36-aefc-dc0f1d2fd235");
    private readonly Guid s_stackWalkProviderId = new("def2fe46-7bd6-4b80-bd94-f57fe20d0ce3");
    private readonly Guid s_pageFaultProviderId = new("3d6fa8d3-fe05-11d0-9dda-00c04fd7ba7c");
    private long s_eventCount;

    private uint _timestampClockType;
    private long _timestampScaleNumerator;
    private long _timestampScaleDenominator;
    private long _timestampReferenceRaw;
    private long _timestampReferenceFileTime;
    private bool _timestampReferenceInitialized;

    // DateTime.MaxValue 對應的 FILETIME(3155378975999999999 - 504911232000000000);快取視窗只涵蓋離上限至少 2 天以外的值。
    private const long MaxFileTimeTicks = 2650467743999999999L;
    private const long MaxCacheableFileTime = MaxFileTimeTicks - 2 * TimeSpan.TicksPerDay;

    // 以下欄位只服務每筆事件都會經過的「原始時間戳 → Local DateTime」熱路徑(ConvertRawTimestamp)。
    private bool _timestampScaleIsIdentity;
    private long _timestampScaleFastLimit;
    private long _timestampWindowStart;
    private long _timestampWindowSpan;
    private DateTime _timestampWindowStartLocal;


    private EtlReadResult? _readResult;

    partial void ResetFileIo();
    partial void StartFileIo();
    partial void CompleteFileIo();
    unsafe partial void DispatchFileIo(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache);

    partial void ResetDiskIo();
    partial void StartDiskIo();
    partial void CompleteDiskIo();
    unsafe partial void DispatchDiskIoRedirected(DateTime timestamp, EVENT_RECORD* eventRecordPtr);
    unsafe partial void DispatchDiskIo(DateTime timestamp, byte opcode, EVENT_RECORD* eventRecordPtr, CachedSchema cache);

    unsafe partial void HookManifest(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record);
    unsafe partial void HookSystemConfig(DateTime timestamp, EVENT_RECORD* record, ref bool handled);
    unsafe partial void HookPowerEarly(DateTime timestamp, EVENT_RECORD* record, ref bool handled);
    unsafe partial void HookMemory(DateTime timestamp, EVENT_RECORD* record, ref bool handled);
    unsafe partial void HookStackWalk(DateTime timestamp, EVENT_RECORD* record, ref bool handled);
    unsafe partial void HookThread(DateTime timestamp, EVENT_RECORD* record, ref bool handled);
    unsafe partial void HookPerfInfo(DateTime timestamp, EVENT_RECORD* record, ref bool handled);
    unsafe partial void HookImage(DateTime timestamp, EVENT_RECORD* record, ref bool handled);
    unsafe partial void HookUsb(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled);
    unsafe partial void HookAudio(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled);
    unsafe partial void HookMmcss(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled);
    unsafe partial void HookWhea(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled);
    unsafe partial void HookStorage(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled);
    unsafe partial void HookTcpipDiagnostic(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled);
    unsafe partial void HookGpu(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled);
    unsafe partial void HookKernelClassic(DateTime timestamp, EVENT_RECORD* record);
    unsafe partial void HookProcess(DateTime timestamp, byte opcode, EVENT_RECORD* record, CachedSchema cache);
    unsafe partial void HookNetwork(DateTime timestamp, byte opcode, EVENT_RECORD* record, CachedSchema cache);
    unsafe partial void HookWmi(DateTime timestamp, EVENT_RECORD* record, CachedSchema cache);
    unsafe partial void HookService(DateTime timestamp, EVENT_RECORD* record, CachedSchema cache);
    unsafe partial void HookPowerProviders(DateTime timestamp, EVENT_RECORD* record, CachedSchema cache);

    private unsafe void DispatchEarlyProviders(DateTime timestamp, long rawTimestamp, EVENT_RECORD* record, ref bool handled)
    {
        HookManifest(timestamp, rawTimestamp, record);
        HookSystemConfig(timestamp, record, ref handled);
        if (handled) return;
        HookPowerEarly(timestamp, record, ref handled);
        if (handled) return;
        HookMemory(timestamp, record, ref handled);
        if (handled) return;
        HookStackWalk(timestamp, record, ref handled);
        if (handled) return;
        HookThread(timestamp, record, ref handled);
        if (handled) return;
        HookPerfInfo(timestamp, record, ref handled);
        if (handled) return;
        HookImage(timestamp, record, ref handled);
        if (handled) return;
        HookUsb(timestamp, rawTimestamp, record, ref handled);
        if (handled) return;
        HookAudio(timestamp, rawTimestamp, record, ref handled);
        if (handled) return;
        HookMmcss(timestamp, rawTimestamp, record, ref handled);
        if (handled) return;
        HookWhea(timestamp, rawTimestamp, record, ref handled);
        if (handled) return;
        HookStorage(timestamp, rawTimestamp, record, ref handled);
        if (handled) return;
        HookTcpipDiagnostic(timestamp, rawTimestamp, record, ref handled);
        if (handled) return;
        HookGpu(timestamp, rawTimestamp, record, ref handled);
    }

    private unsafe void DispatchKernelClassicHook(DateTime timestamp, EVENT_RECORD* record)
        => HookKernelClassic(timestamp, record);

    private unsafe void DispatchOtherProviders(DateTime timestamp, byte opcode, EVENT_RECORD* record, CachedSchema cache)
    {
        HookProcess(timestamp, opcode, record, cache);
        HookNetwork(timestamp, opcode, record, cache);
        HookWmi(timestamp, record, cache);
        HookService(timestamp, record, cache);
        HookPowerProviders(timestamp, record, cache);
    }
    unsafe partial void DispatchServiceSnapshot(EVENT_RECORD* record, CachedSchema cache);

    private readonly Dictionary<SchemaKey, nint> s_schemaCache = [];
    private readonly Dictionary<SchemaKey, CachedSchema?> s_cachedSchemaCache = [];
    partial void ResetManifestSchemaCache();
    partial void ClearManifestFields();

    public IList<IEtlReaderPlugin> Plugins { get; } = [];

    public long TotalEventCount => s_eventCount;

    public EtlReadResult Result => _readResult ?? throw new InvalidOperationException("尚未呼叫 ProcessFile()，無法取得解析結果。");

    public unsafe void ProcessFile(string etlFilePath)
    {
        if (!File.Exists(etlFilePath))
        {
            Console.Error.WriteLine($"找不到 ETL 檔案: {etlFilePath}");
            throw new InvalidOperationException("ETL 解析失敗。");
        }

        s_eventCount = 0;
        ResetDiskIo();
        ResetFileIo();
        s_schemaCache.Clear();
        s_cachedSchemaCache.Clear();
        ResetManifestSchemaCache();
        _readResult = new EtlReadResult
        {
            SourceFilePath = Path.GetFullPath(etlFilePath),
        };
        _timestampClockType = 0;
        _timestampScaleNumerator = 0;
        _timestampScaleDenominator = 0;
        _timestampReferenceRaw = 0;
        _timestampReferenceFileTime = 0;
        _timestampReferenceInitialized = false;
        _timestampScaleIsIdentity = false;
        _timestampScaleFastLimit = 0;
        _timestampWindowStart = 0;
        _timestampWindowSpan = 0;
        _timestampWindowStartLocal = default;

        nint logFileNamePtr = 0;
        ulong traceHandle = EtwNativeConstants.InvalidProcessTraceHandle;
        GCHandle readerHandle = default;

        try
        {
            foreach (IEtlReaderPlugin plugin in Plugins)
            {
                plugin.Attach(this);
            }

            logFileNamePtr = Marshal.StringToHGlobalUni(etlFilePath);
            readerHandle = GCHandle.Alloc(this);

            EVENT_TRACE_LOGFILEW logfile = new()
            {
                LogFileName = logFileNamePtr,
                ProcessTraceMode =
                    EtwNativeConstants.PROCESS_TRACE_MODE_EVENT_RECORD |
                    EtwNativeConstants.PROCESS_TRACE_MODE_RAW_TIMESTAMP,
                EventRecordCallback = &OnEventRecordCallback,
                Context = GCHandle.ToIntPtr(readerHandle),
            };

            traceHandle = NativeMethods.OpenTrace(ref logfile);
            if (traceHandle == EtwNativeConstants.InvalidProcessTraceHandle)
            {
                int openError = Marshal.GetLastPInvokeError();
                Console.Error.WriteLine($"OpenTrace 失敗,Win32 錯誤碼: {openError}");
                throw new InvalidOperationException("ETL 解析失敗。");
            }

            _readResult!.ProcessorCount = logfile.LogfileHeader.NumberOfProcessors;
            _readResult.BuffersLost = logfile.LogfileHeader.BuffersLost;
            _readResult.TraceStartTime = logfile.LogfileHeader.StartTime == 0
                ? null
                : DateTime.FromFileTime(logfile.LogfileHeader.StartTime);
            _readResult.TraceEndTime = logfile.LogfileHeader.EndTime == 0
                ? null
                : DateTime.FromFileTime(logfile.LogfileHeader.EndTime);
            _readResult.PerfFreq = logfile.LogfileHeader.PerfFreq;
            _readResult.BootTime = logfile.LogfileHeader.BootTime <= 0
                ? null
                : DateTime.FromFileTime(logfile.LogfileHeader.BootTime);
            _readResult.CpuSpeedInMHz = logfile.LogfileHeader.LogInstance.CpuSpeedInMHz;
            ConfigureTimestampConversion(in logfile.LogfileHeader);
            StartDiskIo();
            StartFileIo();

            Console.WriteLine("=== ETL 檔頭資訊 ===");
            Console.WriteLine($"處理器數量: {logfile.LogfileHeader.NumberOfProcessors}");
            Console.WriteLine($"緩衝區大小: {logfile.LogfileHeader.BufferSize} KB");
            Console.WriteLine($"已寫入緩衝區數: {logfile.LogfileHeader.BuffersWritten}");
            Console.WriteLine($"遺失緩衝區數: {logfile.LogfileHeader.BuffersLost}");
            Console.WriteLine("====================");

            uint processResult = NativeMethods.ProcessTrace(ref traceHandle, 1, 0, 0);

            if (processResult != 0)
            {
                Console.Error.WriteLine($"ProcessTrace 失敗,Win32 錯誤碼: {processResult}");
                throw new InvalidOperationException("ETL 解析失敗。");
            }

            _readResult.EventsLost = logfile.EventsLost;
            CompleteDiskIo();
            CompleteFileIo();

            foreach (IEtlReaderPlugin plugin in Plugins)
            {
                plugin.Complete(_readResult);
            }
        }
        finally
        {
            ResetDiskIo();
            ResetFileIo();
            foreach (IEtlReaderPlugin plugin in Plugins)
            {
                plugin.Detach(this);
            }

            if (traceHandle != EtwNativeConstants.InvalidProcessTraceHandle)
            {
                NativeMethods.CloseTrace(traceHandle);
            }

            if (logFileNamePtr != 0)
            {
                Marshal.FreeHGlobal(logFileNamePtr);
            }

            if (readerHandle.IsAllocated)
            {
                readerHandle.Free();
            }

            // 釋放 GetOrAddSchema 透過 Marshal.AllocHGlobal 配置的所有 schema 緩衝區,避免原生記憶體洩漏。
            foreach (nint schemaPtr in s_schemaCache.Values)
            {
                if (schemaPtr != 0)
                {
                    Marshal.FreeHGlobal(schemaPtr);
                }
            }

            s_schemaCache.Clear();
            s_cachedSchemaCache.Clear();
            ResetManifestSchemaCache();
            ClearManifestFields();
        }
    }

    private nint GetOrAddSchema(nint eventRecordPtr, in EVENT_HEADER header)
    {
        var key = new SchemaKey(header.ProviderId, header.EventDescriptor.Id, header.EventDescriptor.Version, header.EventDescriptor.Opcode);
        if (s_schemaCache.TryGetValue(key, out nint cachedInfoPtr))
        {
            return cachedInfoPtr;
        }

        uint bufferSize = 0;
        uint status = NativeMethods.TdhGetEventInformation(eventRecordPtr, 0, 0, 0, ref bufferSize);

        nint infoPtr = 0;
        if (status == EtwNativeConstants.ERROR_INSUFFICIENT_BUFFER && bufferSize > 0)
        {
            infoPtr = Marshal.AllocHGlobal((int)bufferSize);
            status = NativeMethods.TdhGetEventInformation(eventRecordPtr, 0, 0, infoPtr, ref bufferSize);

            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                Marshal.FreeHGlobal(infoPtr);
                infoPtr = 0;
            }
        }
        else if (status != EtwNativeConstants.ERROR_SUCCESS)
        {
            //Console.Error.WriteLine($"[Schema] TdhGetEventInformation 探測失敗: Provider={key.ProviderId} Id={key.Id} Version={key.Version} Opcode={key.Opcode} 錯誤碼={status}");
        }

        s_schemaCache[key] = infoPtr;
        return infoPtr;
    }

    private unsafe nint GetOrAddSchema_1(EVENT_RECORD* eventRecordPtr)
    {
        var key = new SchemaKey(eventRecordPtr->EventHeader.ProviderId, eventRecordPtr->EventHeader.EventDescriptor.Id, eventRecordPtr->EventHeader.EventDescriptor.Version, eventRecordPtr->EventHeader.EventDescriptor.Opcode);
        if (s_schemaCache.TryGetValue(key, out nint cachedInfoPtr))
        {
            return cachedInfoPtr;
        }

        uint bufferSize = 0;
        uint status = NativeMethods.TdhGetEventInformation(eventRecordPtr, 0, 0, 0, ref bufferSize);

        nint infoPtr = 0;
        if (status == EtwNativeConstants.ERROR_INSUFFICIENT_BUFFER && bufferSize > 0)
        {
            infoPtr = Marshal.AllocHGlobal((int)bufferSize);
            status = NativeMethods.TdhGetEventInformation(eventRecordPtr, 0, 0, infoPtr, ref bufferSize);

            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                Marshal.FreeHGlobal(infoPtr);
                infoPtr = 0;
            }
        }
        else if (status != EtwNativeConstants.ERROR_SUCCESS)
        {
            //Console.Error.WriteLine($"[Schema] TdhGetEventInformation 探測失敗: Provider={key.ProviderId} Id={key.Id} Version={key.Version} Opcode={key.Opcode} 錯誤碼={status}");
        }

        s_schemaCache[key] = infoPtr;
        return infoPtr;
    }

    private unsafe CachedSchema? GetOrAddCachedSchema(EVENT_RECORD* eventRecordPtr)
    {
        var key = new SchemaKey(eventRecordPtr->EventHeader.ProviderId, eventRecordPtr->EventHeader.EventDescriptor.Id, eventRecordPtr->EventHeader.EventDescriptor.Version, eventRecordPtr->EventHeader.EventDescriptor.Opcode);
        if (s_cachedSchemaCache.TryGetValue(key, out CachedSchema? cachedSchema))
        {
            return cachedSchema;
        }

        nint infoPtr = GetOrAddSchema_1(eventRecordPtr);
        if (infoPtr == 0)
        {
            s_cachedSchemaCache[key] = null;
            return null;
        }

        ref readonly TRACE_EVENT_INFO info = ref Unsafe.AsRef<TRACE_EVENT_INFO>((void*)infoPtr);
        int propertyInfoBase = Marshal.SizeOf<TRACE_EVENT_INFO>();
        int propertyInfoSize = Marshal.SizeOf<EVENT_PROPERTY_INFO>();
        var properties = new List<CachedProperty>(info.TopLevelPropertyCount);

        for (int i = 0; i < info.TopLevelPropertyCount; i++)
        {
            nint propertyInfoPtr = infoPtr + propertyInfoBase + (i * propertyInfoSize);
            ref readonly EVENT_PROPERTY_INFO property = ref Unsafe.AsRef<EVENT_PROPERTY_INFO>((void*)propertyInfoPtr);

            if ((property.Flags & PROPERTY_FLAGS.PropertyStruct) != 0)
            {
                continue;
            }

            string propertyName = Marshal.PtrToStringUni(infoPtr + property.NameOffset) ?? string.Empty;
            properties.Add(new CachedProperty(
                propertyName,
                property.Flags,
                (TdhInType)property.InType,
                (TdhOutType)property.OutType,
                property.Length));
        }

        cachedSchema = new CachedSchema
        {
            NativeInfoPtr = infoPtr,
            Properties = properties.ToDictionary(x=>x.Name)
        };
        s_cachedSchemaCache[key] = cachedSchema;
        return cachedSchema;
    }

    private unsafe CachedSchema? GetOrAddCachedSchema(nint eventRecordPtr, in EVENT_HEADER header)
    {
        var key = new SchemaKey(header.ProviderId, header.EventDescriptor.Id, header.EventDescriptor.Version, header.EventDescriptor.Opcode);
        if (s_cachedSchemaCache.TryGetValue(key, out CachedSchema? cachedSchema))
        {
            return cachedSchema;
        }

        nint infoPtr = GetOrAddSchema(eventRecordPtr, in header);
        if (infoPtr == 0)
        {
            s_cachedSchemaCache[key] = null;
            return null;
        }

        ref readonly TRACE_EVENT_INFO info = ref Unsafe.AsRef<TRACE_EVENT_INFO>((void*)infoPtr);
        int propertyInfoBase = Marshal.SizeOf<TRACE_EVENT_INFO>();
        int propertyInfoSize = Marshal.SizeOf<EVENT_PROPERTY_INFO>();
        var properties = new List<CachedProperty>(info.TopLevelPropertyCount);

        for (int i = 0; i < info.TopLevelPropertyCount; i++)
        {
            nint propertyInfoPtr = infoPtr + propertyInfoBase + (i * propertyInfoSize);
            ref readonly EVENT_PROPERTY_INFO property = ref Unsafe.AsRef<EVENT_PROPERTY_INFO>((void*)propertyInfoPtr);

            if ((property.Flags & PROPERTY_FLAGS.PropertyStruct) != 0)
            {
                continue;
            }

            string propertyName = Marshal.PtrToStringUni(infoPtr + property.NameOffset) ?? string.Empty;
            properties.Add(new CachedProperty(
                propertyName,
                property.Flags,
                (TdhInType)property.InType,
                (TdhOutType)property.OutType,
                property.Length));
        }

        cachedSchema = new CachedSchema
        {
            NativeInfoPtr = infoPtr,
            Properties = properties.ToDictionary(x=>x.Name)
        };
        s_cachedSchemaCache[key] = cachedSchema;
        return cachedSchema;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe void OnEventRecordCallback(EVENT_RECORD* eventRecordPtr)
    {
        ((EtlFileReader)GCHandle.FromIntPtr(eventRecordPtr->UserContext).Target!).OnEventRecord(eventRecordPtr);
    }

    private unsafe void OnEventRecord(EVENT_RECORD* eventRecordPtr)
    {
        s_eventCount++;

        long rawTimestamp = eventRecordPtr->EventHeader.TimeStamp;
        DateTime timestamp = ConvertRawTimestamp(rawTimestamp);
        bool handled = false;
        DispatchEarlyProviders(timestamp, rawTimestamp, eventRecordPtr, ref handled);
        if (handled)
            return;

        if (eventRecordPtr->EventHeader.ProviderId == s_diskIoProviderId &&
            eventRecordPtr->EventHeader.EventDescriptor.Opcode == 16)
        {
            DispatchDiskIoRedirected(timestamp, eventRecordPtr);
            return;
        }

        CachedSchema? cache = GetOrAddCachedSchema(eventRecordPtr);
        if (cache is null)
        {
            return;
        }

        if (eventRecordPtr->EventHeader.ProviderId == s_fileIoProviderId)
        {
            DispatchFileIo(timestamp, eventRecordPtr, cache);
        }

        DispatchKernelClassicHook(timestamp, eventRecordPtr);

        byte opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode;
        if (eventRecordPtr->EventHeader.ProviderId == s_diskIoProviderId)
        {
            DispatchDiskIo(timestamp, opcode, eventRecordPtr, cache);
        }
        else
        {
            DispatchOtherProviders(timestamp, opcode, eventRecordPtr, cache);
        }
    }

    Dictionary<string, string> m_Properties = new(StringComparer.OrdinalIgnoreCase);
    private unsafe Dictionary<string, string>? ReadProperties(EVENT_RECORD* eventRecordPtr, in EVENT_HEADER header)
    {
        nint infoPtr = GetOrAddSchema((nint)eventRecordPtr, in eventRecordPtr->EventHeader);
        if (infoPtr == 0)
        {
            return null;
        }

        m_Properties.Clear();
        ref readonly TRACE_EVENT_INFO info = ref Unsafe.AsRef<TRACE_EVENT_INFO>((void*)infoPtr);
        uint pointerSize = (header.Flags & EtwNativeConstants.EVENT_HEADER_FLAG_32_BIT_HEADER) != 0 ? 4u : 8u;
        int propertyInfoBase = Marshal.SizeOf<TRACE_EVENT_INFO>();
        int propertyInfoSize = Marshal.SizeOf<EVENT_PROPERTY_INFO>();

        for (int i = 0; i < info.TopLevelPropertyCount; i++)
        {
            nint propertyInfoPtr = infoPtr + propertyInfoBase + (i * propertyInfoSize);
            ref readonly EVENT_PROPERTY_INFO property = ref Unsafe.AsRef<EVENT_PROPERTY_INFO>((void*)propertyInfoPtr);
            string propertyName = Marshal.PtrToStringUni(infoPtr + property.NameOffset) ?? string.Empty;

            fixed (char* propertyNamePtr = propertyName)
            {
                PROPERTY_DATA_DESCRIPTOR descriptor = new()
                {
                    PropertyName = (ulong)propertyNamePtr,
                    ArrayIndex = uint.MaxValue,
                };

                uint status = NativeMethods.TdhGetPropertySize(eventRecordPtr, 0, 0, 1, &descriptor, out uint propertySize);
                if (status != EtwNativeConstants.ERROR_SUCCESS || propertySize > ushort.MaxValue)
                {
                    continue;
                }

                nint propertyDataPtr = Marshal.AllocHGlobal((int)propertySize);
                try
                {
                    status = NativeMethods.TdhGetProperty(eventRecordPtr, 0, 0, 1, &descriptor, propertySize, (byte*)propertyDataPtr);
                    if (status != EtwNativeConstants.ERROR_SUCCESS)
                    {
                        continue;
                    }

                    if (property.InType == (ushort)TdhInType.UnicodeString)
                    {
                        int characterCount = checked((int)propertySize / sizeof(char));
                        char* characters = (char*)propertyDataPtr;
                        if (characterCount > 0 && characters[characterCount - 1] == '\0')
                        {
                            characterCount--;
                        }

                        m_Properties[propertyName] = new string(characters, 0, characterCount);
                        continue;
                    }

                    if (property.InType == (ushort)TdhInType.AnsiString)
                    {
                        int byteCount = checked((int)propertySize);
                        byte* bytes = (byte*)propertyDataPtr;
                        if (byteCount > 0 && bytes[byteCount - 1] == 0)
                        {
                            byteCount--;
                        }

                        m_Properties[propertyName] = Encoding.Default.GetString(new ReadOnlySpan<byte>(bytes, byteCount));
                        continue;
                    }

                    uint formatBufferSize = 0;
                    ushort formattedPropertySize = (ushort)propertySize;
                    status = NativeMethods.TdhFormatProperty(
                        infoPtr, 0, pointerSize, property.InType, property.OutType,
                        formattedPropertySize, formattedPropertySize, propertyDataPtr, ref formatBufferSize, 0, out _);
                    if (status != EtwNativeConstants.ERROR_INSUFFICIENT_BUFFER || formatBufferSize == 0)
                    {
                        continue;
                    }

                    nint formatBufferPtr = Marshal.AllocHGlobal((int)formatBufferSize);
                    try
                    {
                        status = NativeMethods.TdhFormatProperty(
                            infoPtr, 0, pointerSize, property.InType, property.OutType,
                            formattedPropertySize, formattedPropertySize, propertyDataPtr, ref formatBufferSize, formatBufferPtr, out _);
                        if (status == EtwNativeConstants.ERROR_SUCCESS)
                        {
                            m_Properties[propertyName] = Marshal.PtrToStringUni(formatBufferPtr) ?? string.Empty;
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(formatBufferPtr);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(propertyDataPtr);
                }
            }
        }

        return m_Properties;
    }

    private static unsafe T GetRawProperty<T>(EVENT_RECORD* eventRecordPtr, string propertyName, CachedSchema cache, T defaultvalue = default) where T : unmanaged
        => TryGetRawProperty(eventRecordPtr, propertyName, cache, out T value) ? value : defaultvalue;

    private static unsafe bool TryGetRawProperty<T>(EVENT_RECORD* eventRecordPtr, string propertyName, CachedSchema cache, out T value) where T : unmanaged
    {
        value = default;
        if (!cache.Properties.TryGetValue(propertyName, out CachedProperty property))
        {
            return false;
        }

        TdhInType expectedInType = GetExpectedInType<T>();
        if (expectedInType != TdhInType.Null && !IsCompatibleInType(property.InType, expectedInType))
        {
            return false;
        }

        fixed (char* propertyNamePtr = propertyName)
        {
            PROPERTY_DATA_DESCRIPTOR descriptor = new()
            {
                PropertyName = (ulong)propertyNamePtr,
                ArrayIndex = uint.MaxValue,
            };

            uint status = NativeMethods.TdhGetPropertySize(eventRecordPtr, 0, 0, 1, &descriptor, out uint propertySize);
            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                return false;
            }

            if (typeof(T) == typeof(bool))
            {
                if (propertySize != sizeof(uint))
                {
                    return false;
                }

                uint rawBoolean = 0;
                status = NativeMethods.TdhGetProperty(eventRecordPtr, 0, 0, 1, &descriptor, propertySize, (byte*)&rawBoolean);
                if (status != EtwNativeConstants.ERROR_SUCCESS)
                {
                    return false;
                }

                bool booleanValue = rawBoolean != 0;
                value = Unsafe.As<bool, T>(ref booleanValue);
                return true;
            }

            if (propertySize != sizeof(T))
            {
                return false;
            }

            T rawValue = default;
            status = NativeMethods.TdhGetProperty(eventRecordPtr, 0, 0, 1, &descriptor, propertySize, (byte*)&rawValue);
            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                return false;
            }

            value = rawValue;
            return true;
        }
    }

    /// <summary>
    /// 依序嘗試多個候選欄位名稱,回傳第一個「目前事件 schema 中實際存在」的欄位值。
    /// 用途:同一個資料槽位在不同 Event 版本間改過名稱時(例如 Event 37 的 SoC/GPU 能耗欄位,
    /// Version 0/1 稱為 SocEnergy,Version 2 改名為 GpuEnergy,已用本機 TDH manifest 驗證),
    /// 避免因為寫死單一名稱查詢,導致舊版本事件的數值被靜默讀成預設值。
    /// </summary>
    private static unsafe T GetRawPropertyAny<T>(EVENT_RECORD* eventRecordPtr, CachedSchema cache, T defaultvalue, params string[] propertyNames) where T : unmanaged
    {
        foreach (string propertyName in propertyNames)
        {
            if (cache.Properties.ContainsKey(propertyName))
            {
                return GetRawProperty(eventRecordPtr, propertyName, cache, defaultvalue);
            }
        }

        return defaultvalue;
    }

    private static unsafe ulong GetRawPointerProperty(EVENT_RECORD* eventRecordPtr, string propertyName, CachedSchema cache, ulong defaultvalue = default)
        => TryGetRawPointerProperty(eventRecordPtr, propertyName, cache, out ulong value) ? value : defaultvalue;

    private static unsafe bool TryGetRawPointerProperty(EVENT_RECORD* eventRecordPtr, string propertyName, CachedSchema cache, out ulong value, uint arrayIndex = uint.MaxValue)
    {
        value = default;
        if (!cache.Properties.ContainsKey(propertyName))
        {
            return false;
        }

        fixed (char* propertyNamePtr = propertyName)
        {
            PROPERTY_DATA_DESCRIPTOR descriptor = new()
            {
                PropertyName = (ulong)propertyNamePtr,
                ArrayIndex = arrayIndex,
            };

            uint status = NativeMethods.TdhGetPropertySize(eventRecordPtr, 0, 0, 1, &descriptor, out uint propertySize);
            if (status != EtwNativeConstants.ERROR_SUCCESS || propertySize is not sizeof(uint) and not sizeof(ulong))
            {
                return false;
            }

            ulong rawValue = 0;
            status = NativeMethods.TdhGetProperty(eventRecordPtr, 0, 0, 1, &descriptor, propertySize, (byte*)&rawValue);
            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                return false;
            }

            value = rawValue;
            return true;
        }
    }

    /// <summary>
    /// 同 <see cref="GetRawPointerProperty"/>,但用於陣列型欄位的單一元素(例如 MemInfo 事件的
    /// StandbyPageCounts/RepurposedPageCounts,長度依 PriorityLevels 而定)。透過 TDH 的
    /// PROPERTY_DATA_DESCRIPTOR.ArrayIndex 指定索引,由 TDH 自行處理陣列元素定址,不需自行計算 byte offset。
    /// </summary>
    private static unsafe ulong GetRawPointerPropertyElement(EVENT_RECORD* eventRecordPtr, string propertyName, uint arrayIndex, CachedSchema cache, ulong defaultvalue = default)
        => TryGetRawPointerProperty(eventRecordPtr, propertyName, cache, out ulong value, arrayIndex) ? value : defaultvalue;

    private static TdhInType GetExpectedInType<T>() where T : unmanaged
    {
        if (typeof(T) == typeof(int)) return TdhInType.Int32;
        if (typeof(T) == typeof(uint)) return TdhInType.UInt32;
        if (typeof(T) == typeof(long)) return TdhInType.Int64;
        if (typeof(T) == typeof(ulong)) return TdhInType.UInt64;
        if (typeof(T) == typeof(short)) return TdhInType.Int16;
        if (typeof(T) == typeof(ushort)) return TdhInType.UInt16;
        if (typeof(T) == typeof(sbyte)) return TdhInType.Int8;
        if (typeof(T) == typeof(byte)) return TdhInType.UInt8;
        if (typeof(T) == typeof(float)) return TdhInType.Float;
        if (typeof(T) == typeof(bool)) return TdhInType.Boolean;
        return TdhInType.Null;
    }

    private static bool IsCompatibleInType(TdhInType actual, TdhInType expected)
    {
        return actual switch
        {
            _ when actual == expected => true,
            TdhInType.HexInt32 => expected is TdhInType.Int32 or TdhInType.UInt32,
            TdhInType.HexInt64 => expected is TdhInType.Int64 or TdhInType.UInt64,
            _ => false,
        };
    }

    /// <summary>以欄位實際的 TDH 整數型別讀取並轉成 ulong;非整數欄位回傳 defaultvalue。</summary>
    private static unsafe ulong GetRawPropertyUInt64(EVENT_RECORD* eventRecordPtr, string propertyName, CachedSchema cache, ulong defaultvalue = 0)
    {
        if (!cache.Properties.TryGetValue(propertyName, out CachedProperty property))
        {
            return defaultvalue;
        }

        return property.InType switch
        {
            TdhInType.UInt8 => GetRawProperty<byte>(eventRecordPtr, propertyName, cache),
            TdhInType.Int8 => (ulong)GetRawProperty<sbyte>(eventRecordPtr, propertyName, cache),
            TdhInType.UInt16 => GetRawProperty<ushort>(eventRecordPtr, propertyName, cache),
            TdhInType.Int16 => (ulong)GetRawProperty<short>(eventRecordPtr, propertyName, cache),
            TdhInType.UInt32 or TdhInType.HexInt32 => GetRawProperty<uint>(eventRecordPtr, propertyName, cache),
            TdhInType.Int32 => (ulong)GetRawProperty<int>(eventRecordPtr, propertyName, cache),
            TdhInType.UInt64 or TdhInType.HexInt64 => GetRawProperty<ulong>(eventRecordPtr, propertyName, cache),
            TdhInType.Int64 => (ulong)GetRawProperty<long>(eventRecordPtr, propertyName, cache),
            TdhInType.Boolean => GetRawProperty<bool>(eventRecordPtr, propertyName, cache) ? 1UL : 0UL,
            TdhInType.Pointer => GetRawPointerProperty(eventRecordPtr, propertyName, cache),
            _ => defaultvalue,
        };
    }

    private struct RawFileTime
    {
#pragma warning disable CS0649 // Filled by TdhGetProperty through a pointer.
        public long Value;
#pragma warning restore CS0649
    }

    /// <summary>讀出 schema 中所有字串、整數、GUID 與 FILETIME 欄位(陣列/結構/二進位欄位略過)。</summary>
    private static unsafe Dictionary<string, string> ReadScalarProperties(EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        foreach ((string name, CachedProperty property) in cache.Properties)
        {
            switch (property.InType)
            {
                case TdhInType.UnicodeString or TdhInType.AnsiString:
                    result[name] = GetRawPropertyString(eventRecordPtr, name, cache);
                    break;
                case TdhInType.UInt8 or TdhInType.UInt16 or
                     TdhInType.UInt32 or TdhInType.HexInt32 or
                     TdhInType.UInt64 or TdhInType.HexInt64 or
                     TdhInType.Boolean or TdhInType.Pointer:
                    result[name] = GetRawPropertyUInt64(eventRecordPtr, name, cache)
                        .ToString(System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case TdhInType.Int8 or TdhInType.Int16 or TdhInType.Int32 or TdhInType.Int64:
                    long signedValue = property.InType switch
                    {
                        TdhInType.Int8 => GetRawProperty<sbyte>(eventRecordPtr, name, cache),
                        TdhInType.Int16 => GetRawProperty<short>(eventRecordPtr, name, cache),
                        TdhInType.Int32 => GetRawProperty<int>(eventRecordPtr, name, cache),
                        _ => GetRawProperty<long>(eventRecordPtr, name, cache),
                    };
                    result[name] = signedValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case TdhInType.Guid:
                    result[name] = GetRawProperty<Guid>(eventRecordPtr, name, cache).ToString("D");
                    break;
                case TdhInType.FileTime:
                    long fileTime = GetRawProperty<RawFileTime>(eventRecordPtr, name, cache).Value;
                    result[name] = fileTime > 0 && fileTime < DateTime.MaxValue.ToFileTimeUtc()
                        ? DateTime.FromFileTimeUtc(fileTime).ToString("O", System.Globalization.CultureInfo.InvariantCulture)
                        : fileTime.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case TdhInType.UnicodeChar or TdhInType.AnsiChar:
                    result[name] = GetRawPropertyCharArray(eventRecordPtr, name, property.InType);
                    break;
            }
        }

        return result;
    }

    /// <summary>讀取固定長度字元陣列,截到第一個 NUL。</summary>
    private static unsafe string GetRawPropertyCharArray(EVENT_RECORD* eventRecordPtr, string propertyName, TdhInType inType)
    {
        fixed (char* propertyNamePtr = propertyName)
        {
            PROPERTY_DATA_DESCRIPTOR descriptor = new()
            {
                PropertyName = (ulong)propertyNamePtr,
                ArrayIndex = uint.MaxValue,
            };
            if (NativeMethods.TdhGetPropertySize(eventRecordPtr, 0, 0, 1, &descriptor, out uint size) != EtwNativeConstants.ERROR_SUCCESS || size == 0 || size > 65536)
            {
                return string.Empty;
            }

            byte* raw = stackalloc byte[(int)size];
            if (NativeMethods.TdhGetProperty(eventRecordPtr, 0, 0, 1, &descriptor, size, raw) != EtwNativeConstants.ERROR_SUCCESS)
            {
                return string.Empty;
            }

            if (inType == TdhInType.UnicodeChar)
            {
                ReadOnlySpan<char> chars = new(raw, (int)size / sizeof(char));
                int end = chars.IndexOf('\0');
                return new string(end >= 0 ? chars[..end] : chars);
            }

            ReadOnlySpan<byte> bytes = new(raw, (int)size);
            int nul = bytes.IndexOf((byte)0);
            return Encoding.Default.GetString(nul >= 0 ? bytes[..nul] : bytes);
        }
    }

    private static unsafe string GetRawPropertyString(EVENT_RECORD* eventRecordPtr, string propertyName, CachedSchema cache, string defaultvalue = "")
    {
        if (!cache.Properties.TryGetValue(propertyName, out CachedProperty property))
        {
            return defaultvalue;
        }
        if(property.InType != TdhInType.AnsiString && property.InType != TdhInType.UnicodeString)
        {
            return defaultvalue;
        }
        fixed (char* propertyNamePtr = propertyName)
        {
            PROPERTY_DATA_DESCRIPTOR descriptor = new()
            {
                PropertyName = (ulong)propertyNamePtr,
                ArrayIndex = uint.MaxValue,
            };

            uint status = NativeMethods.TdhGetPropertySize(eventRecordPtr, 0, 0, 1, &descriptor, out uint propertySize);

            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                return defaultvalue;
            }

            byte* rawValue = stackalloc byte[checked((int)propertySize)];
            status = NativeMethods.TdhGetProperty(eventRecordPtr, 0, 0, 1, &descriptor, propertySize, rawValue);
            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                return defaultvalue;
            }

            int byteCount = checked((int)propertySize);
            switch (property.InType)
            {
                case TdhInType.UnicodeString:
                    if ((byteCount & 1) != 0)
                    {
                        return defaultvalue;
                    }

                    int charCount = byteCount / sizeof(char);
                    char* chars = (char*)rawValue;
                    if (charCount > 0 && chars[charCount - 1] == '\0')
                    {
                        charCount--;
                    }

                    return new string(chars, 0, charCount);

                case TdhInType.AnsiString:
                    if (byteCount > 0 && rawValue[byteCount - 1] == 0)
                    {
                        byteCount--;
                    }

                    return Encoding.Default.GetString(new ReadOnlySpan<byte>(rawValue, byteCount));

                default:
                    return defaultvalue;
            }
        }
    }
    private static unsafe string GetRawPropertySidString(EVENT_RECORD* eventRecordPtr, string propertyName, CachedSchema cache, uint pointerSize, string defaultvalue = "")
    {
        if (!cache.Properties.TryGetValue(propertyName, out CachedProperty property))
        {
            return defaultvalue;
        }
        if (property.InType != TdhInType.Sid && property.InType != TdhInType.WBEMSID)
        {
            return defaultvalue;
        }

        fixed (char* propertyNamePtr = propertyName)
        {
            PROPERTY_DATA_DESCRIPTOR descriptor = new()
            {
                PropertyName = (ulong)propertyNamePtr,
                ArrayIndex = uint.MaxValue,
            };

            uint status = NativeMethods.TdhGetPropertySize(eventRecordPtr, 0, 0, 1, &descriptor, out uint propertySize);
            if (status != EtwNativeConstants.ERROR_SUCCESS || propertySize == 0)
            {
                return defaultvalue;
            }

            byte* rawValue = stackalloc byte[checked((int)propertySize)];
            status = NativeMethods.TdhGetProperty(eventRecordPtr, 0, 0, 1, &descriptor, propertySize, rawValue);
            if (status != EtwNativeConstants.ERROR_SUCCESS)
            {
                return defaultvalue;
            }

            byte* sidPtr = rawValue;
            uint sidByteCount = propertySize;

            if (property.InType == TdhInType.WBEMSID)
            {
                if (propertySize < sizeof(int))
                {
                    return defaultvalue;
                }

                // 前 4 bytes 是 SID 指標欄位;0 表示沒有附帶 SID。
                if (*(int*)rawValue == 0)
                {
                    return defaultvalue;
                }

                // TOKEN_USER(SID_AND_ATTRIBUTES)在 32 位元為 8 bytes,64 位元為 16 bytes。
                uint tokenSize = pointerSize == 4 ? 8u : 16u;
                if (propertySize < tokenSize + 8)
                {
                    return defaultvalue;
                }

                sidPtr = rawValue + tokenSize;
                sidByteCount = propertySize - tokenSize;
            }

            if (sidByteCount < 8)
            {
                return defaultvalue;
            }

            if (!NativeMethods.ConvertSidToStringSid((nint)sidPtr, out nint stringSidPtr))
            {
                return defaultvalue;
            }

            try
            {
                return Marshal.PtrToStringUni(stringSidPtr) ?? defaultvalue;
            }
            finally
            {
                NativeMethods.LocalFree(stringSidPtr);
            }
        }
    }

    private void ConfigureTimestampConversion(in TRACE_LOGFILE_HEADER header)
    {
        _timestampClockType = header.ReservedFlags;
        _timestampReferenceFileTime = header.StartTime;
        _perfFrequency = header.PerfFreq;

        switch (_timestampClockType)
        {
            case EtwNativeConstants.EVENT_TRACE_CLOCK_PERFCOUNTER when header.PerfFreq > 0:
                _timestampScaleNumerator = TimeSpan.TicksPerSecond;
                _timestampScaleDenominator = header.PerfFreq;
                break;
            case EtwNativeConstants.EVENT_TRACE_CLOCK_SYSTEMTIME:
                _timestampScaleNumerator = 1;
                _timestampScaleDenominator = 1;
                break;
            case EtwNativeConstants.EVENT_TRACE_CLOCK_CPUCYCLE when header.LogInstance.CpuSpeedInMHz > 0:
                _timestampScaleNumerator = 10;
                _timestampScaleDenominator = header.LogInstance.CpuSpeedInMHz;
                break;
            default:
                throw new InvalidDataException(
                    $"ETL 使用不支援或缺少換算資訊的 clock type：ReservedFlags={header.ReservedFlags}, " +
                    $"PerfFreq={header.PerfFreq}, CpuSpeedInMHz={header.LogInstance.CpuSpeedInMHz}。");
        }

        if (_timestampClockType != EtwNativeConstants.EVENT_TRACE_CLOCK_SYSTEMTIME &&
            _timestampReferenceFileTime <= 0)
        {
            throw new InvalidDataException("ETL 檔頭缺少 StartTime，無法將原始事件時間戳換算為 FILETIME。");
        }

        _timestampScaleIsIdentity = _timestampScaleNumerator == _timestampScaleDenominator;
        _timestampScaleFastLimit = long.MaxValue / _timestampScaleNumerator;
    }

    private DateTime ConvertRawTimestamp(long rawTimestamp)
    {
        if (_timestampClockType == EtwNativeConstants.EVENT_TRACE_CLOCK_SYSTEMTIME)
        {
            return FileTimeToLocalDateTime(rawTimestamp);
        }

        if (!_timestampReferenceInitialized)
        {
            _timestampReferenceRaw = rawTimestamp;
            _timestampReferenceInitialized = true;
        }

        long fileTime = checked(
            _timestampReferenceFileTime +
            ScaleRawTimestampDelta(rawTimestamp, _timestampReferenceRaw));
        return FileTimeToLocalDateTime(fileTime);
    }

    /// <summary>
    /// 結果與 <c>DateTime.FromFileTime(fileTime)</c> 逐位元相同,但同一秒內的事件不再每筆都呼叫 BCL。
    /// BCL 版每次約 50 ns(Windows 上需 P/Invoke FileTimeToSystemTime 處理閏秒,再查時區規則),
    /// 而一份 ETL 有數千萬筆事件,同一秒內就有數十萬筆。
    /// 做法:快取「對齊整秒」的 1 秒視窗起點之 Local DateTime,視窗內只做 AddTicks;視窗重建時以 BCL 驗證
    /// 起訖兩端相差剛好 1 秒(視窗內沒有 DST 轉換或閏秒)且都不在 DST 重複時段,驗證不過就不快取、直接走 BCL。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private DateTime FileTimeToLocalDateTime(long fileTime)
    {
        long offset = fileTime - _timestampWindowStart;
        return (ulong)offset < (ulong)_timestampWindowSpan
            ? _timestampWindowStartLocal.AddTicks(offset)
            : FileTimeToLocalDateTimeSlow(fileTime);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private DateTime FileTimeToLocalDateTimeSlow(long fileTime)
    {
        // 負值與接近 DateTime.MaxValue 的 FILETIME 不快取,交給 BCL 以維持原本的例外與邊界行為。
        if ((ulong)fileTime > MaxCacheableFileTime)
        {
            return DateTime.FromFileTime(fileTime);
        }

        long windowStart = fileTime - (fileTime % TimeSpan.TicksPerSecond);
        DateTime startLocal = DateTime.FromFileTime(windowStart);
        DateTime lastLocal = DateTime.FromFileTime(windowStart + TimeSpan.TicksPerSecond - 1);

        TimeZoneInfo localZone = TimeZoneInfo.Local;
        if (lastLocal.Ticks - startLocal.Ticks == TimeSpan.TicksPerSecond - 1 &&
            !localZone.IsAmbiguousTime(startLocal) &&
            !localZone.IsAmbiguousTime(lastLocal))
        {
            _timestampWindowStart = windowStart;
            _timestampWindowSpan = TimeSpan.TicksPerSecond;
            _timestampWindowStartLocal = startLocal;
            return startLocal.AddTicks(fileTime - windowStart);
        }

        _timestampWindowSpan = 0;
        return DateTime.FromFileTime(fileTime);
    }

    private double? ComputeElapsedTimeMSec(long initialTimeRaw, long stopTimeRaw)
    {
        if (stopTimeRaw < initialTimeRaw)
        {
            return null;
        }

        long elapsedFileTimeTicks = ScaleRawTimestampDelta(stopTimeRaw, initialTimeRaw);
        return elapsedFileTimeTicks / (double)TimeSpan.TicksPerMillisecond;
    }

    /// <summary>
    /// 計算 <c>(later - earlier)</c> 換算後的 FILETIME ticks。差值與乘法都放得進 long 時只用 long 運算
    /// (比例為 1 的常見情形直接回傳差值),否則退回 Int128,結果與例外行為與純 Int128 版本相同。
    /// </summary>
    private long ScaleRawTimestampDelta(long later, long earlier)
    {
        long delta = unchecked(later - earlier);

        // 兩數異號且差值符號與 later 不同代表 long 減法溢位,必須走 Int128。
        if (((later ^ earlier) & (later ^ delta)) >= 0)
        {
            if (_timestampScaleIsIdentity)
            {
                return delta;
            }

            long limit = _timestampScaleFastLimit;
            if (delta >= -limit && delta <= limit)
            {
                return delta * _timestampScaleNumerator / _timestampScaleDenominator;
            }
        }

        return ScaleRawTimestampDelta((Int128)later - earlier);
    }

    private long ScaleRawTimestampDelta(Int128 rawDelta) =>
        checked((long)((rawDelta * _timestampScaleNumerator) / _timestampScaleDenominator));


    private uint GetPointerSize(in EVENT_HEADER header)
    {
        return (header.Flags & EtwNativeConstants.EVENT_HEADER_FLAG_32_BIT_HEADER) != 0 ? 4u : 8u;
    }

    private readonly record struct DpcPayloadInfo(ulong InitialTime, ulong Routine);

    private ulong ReadPointer(nint address, int offset, uint pointerSize)
    {
        return pointerSize == 4
            ? unchecked((uint)Marshal.ReadInt32(address, offset))
            : unchecked((ulong)Marshal.ReadInt64(address, offset));
    }

    }
