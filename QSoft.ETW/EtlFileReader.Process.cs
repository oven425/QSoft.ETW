namespace QSoft.ETW;

public sealed partial class EtlFileReader
{
    unsafe partial void HookProcess(DateTime timestamp, byte opcode, EVENT_RECORD* record, CachedSchema cache)
    {
        if (record->EventHeader.ProviderId == s_processProviderId)
            ProcessProcessEvent(opcode, timestamp, record, cache);
    }

    public delegate void ProcessEventHandler(in ProcessInfo process);
    /// <summary>對應 Process provider 的 Opcode 1(Start):追蹤期間內真正建立的新程序。</summary>
    public event ProcessEventHandler? ProcessStart;
    /// <summary>對應 Process provider 的 Opcode 2(Stop):追蹤期間內真正終止的程序。</summary>
    public event ProcessEventHandler? ProcessStop;
    /// <summary>
    /// 對應 Process provider 的 Opcode 3(DCStart):追蹤「開始」當下的 rundown,列出當時已在執行的既存程序,
    /// 語意上與 ProcessStart(這段追蹤期間內真正建立的新程序)不同,故獨立成事件,不與 ProcessStart 混用
    /// (比照既有的 ThreadDCStart 與 ThreadStart 區分方式)。
    /// </summary>
    public event ProcessEventHandler? ProcessDCStart;
    /// <summary>
    /// 對應 Process provider 的 Opcode 4(DCStop):追蹤「結束」當下的 rundown,列出當時仍在執行的程序,
    /// 語意是「這個程序在追蹤結束當下仍存活」,並非終止事件,故獨立成事件,不可比照 ProcessStop 處理
    /// (比照既有的 ThreadDCStop 與 ThreadStop 區分方式;此區分先前缺漏,已修正,詳見
    /// <see cref="ProcessDataSourceCollector"/> 文件註解)。
    /// </summary>
    public event ProcessEventHandler? ProcessDCStop;

    /// <summary>
    /// 對應 Process provider 的 Opcode 11(Terminate)。此事件的 TDH schema 只定義 ProcessId 一個欄位,
    /// 不含 ImageFileName/UserSID 等完整資訊,因此獨立為輕量事件,避免與 ProcessStart/ProcessStop
    /// (opcode 1/2/3/4,擁有完整 ProcessInfo)混用造成接收端誤判欄位缺漏原因。
    /// </summary>
    public delegate void ProcessTerminateEventHandler(in ProcessTerminateInfo data);
    public event ProcessTerminateEventHandler? ProcessTerminate;

    public delegate void ProcessCounterEventHandler(in ProcessCounterEventInfo data);
    public event ProcessCounterEventHandler? ProcessCounter;

    private unsafe ProcessCounterEventInfo ParseProcessCounterEvent(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        return new ProcessCounterEventInfo
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = GetRawProperty<uint>(eventRecordPtr, "ProcessId", cache),
            PageFaultCount = GetRawProperty<uint>(eventRecordPtr, "PageFaultCount", cache),
            HandleCount = GetRawProperty<uint>(eventRecordPtr, "HandleCount", cache),
            PeakVirtualSize = GetRawPointerProperty(eventRecordPtr, "PeakVirtualSize", cache),
            PeakWorkingSetSize = GetRawPointerProperty(eventRecordPtr, "PeakWorkingSetSize", cache),
            PeakPagefileUsage = GetRawPointerProperty(eventRecordPtr, "PeakPagefileUsage", cache),
            QuotaPeakPagedPoolUsage = GetRawPointerProperty(eventRecordPtr, "QuotaPeakPagedPoolUsage", cache),
            QuotaPeakNonPagedPoolUsage = GetRawPointerProperty(eventRecordPtr, "QuotaPeakNonPagedPoolUsage", cache),
            VirtualSize = GetRawPointerProperty(eventRecordPtr, "VirtualSize", cache),
            WorkingSetSize = GetRawPointerProperty(eventRecordPtr, "WorkingSetSize", cache),
            PagefileUsage = GetRawPointerProperty(eventRecordPtr, "PagefileUsage", cache),
            QuotaPagedPoolUsage = GetRawPointerProperty(eventRecordPtr, "QuotaPagedPoolUsage", cache),
            QuotaNonPagedPoolUsage = GetRawPointerProperty(eventRecordPtr, "QuotaNonPagedPoolUsage", cache),
            PrivatePageCount = GetRawPointerProperty(eventRecordPtr, "PrivatePageCount", cache),
        };
    }

    private unsafe void ProcessProcessEvent(byte opcode, DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (opcode is 32 or 33)
        {
            ProcessCounterEventInfo counter = ParseProcessCounterEvent(timestamp, eventRecordPtr, cache);
            ProcessCounter?.Invoke(in counter);
            return;
        }

        if (opcode == 11)
        {
            var terminateInfo = new ProcessTerminateInfo
            {
                ProcessId = GetRawProperty<uint>(eventRecordPtr, "ProcessId", cache, 0),
                TimeStamp = timestamp
            };
            ProcessTerminate?.Invoke(in terminateInfo);
            return;
        }

        if (opcode is 1 or 3 or 2 or 4)
        {
            var process = new ProcessInfo
            {
                UniqueProcessKey = GetRawProperty<UIntPtr>(eventRecordPtr, "UniqueProcessKey", cache, 0),
                ProcessId = GetRawProperty<uint>(eventRecordPtr, "ProcessId", cache, 0),
                ParentId = GetRawProperty<uint>(eventRecordPtr, "ParentId", cache, 0),
                SessionId = GetRawProperty<uint>(eventRecordPtr, "SessionId", cache, 0),
                ExitStatus = GetRawProperty<int>(eventRecordPtr, "ExitStatus", cache, 0),
                DirectoryTableBase = GetRawProperty<UIntPtr>(eventRecordPtr, "DirectoryTableBase", cache, 0),
                Flags = GetRawProperty<uint>(eventRecordPtr, "Flags", cache, 0),
                UserSID = GetRawPropertySidString(eventRecordPtr, "UserSID", cache, GetPointerSize(in eventRecordPtr->EventHeader)),
                ImageFileName = GetRawPropertyString(eventRecordPtr, "ImageFileName", cache),
                CommandLine = GetRawPropertyString(eventRecordPtr, "CommandLine", cache),
                PackageFullName = GetRawPropertyString(eventRecordPtr, "PackageFullName", cache),
                ApplicationId = GetRawPropertyString(eventRecordPtr, "ApplicationId", cache),
                TimeStamp = timestamp
            };
            switch (opcode)
            {
                case 1:
                    ProcessStart?.Invoke(process);
                    break;
                case 3:
                    ProcessDCStart?.Invoke(process);
                    break;
                case 2:
                    ProcessStop?.Invoke(process);
                    break;
                case 4:
                    ProcessDCStop?.Invoke(process);
                    break;
            }
        }
    }
}

public readonly record struct ProcessInfo
{
    public UIntPtr UniqueProcessKey { get; init; }
    public uint ProcessId { get; init; }
    public uint ParentId { get; init; }
    public uint SessionId { get; init; }
    public int ExitStatus { get; init; }
    public UIntPtr DirectoryTableBase { get; init; }
    public uint Flags { get; init; }
    /// <summary>使用者 SID 字串(例如 "S-1-5-21-..."),無法解析時為空字串。</summary>
    public string UserSID { get; init; }
    public string ImageFileName { get; init; }
    public string CommandLine { get; init; }
    public string PackageFullName { get; init;  }
    public string ApplicationId { get; init; }    
    public DateTime TimeStamp { get; init; }
}

public readonly record struct ProcessTerminateInfo
{
    public uint ProcessId { get; init; }
    public DateTime TimeStamp { get; init; }
}

public readonly record struct ProcessCounterEventInfo
{
    public DateTime Timestamp { get; init; }
    public ushort EventId { get; init; }
    public byte Version { get; init; }
    public byte Opcode { get; init; }
    public uint ProcessId { get; init; }
    public uint PageFaultCount { get; init; }
    public uint HandleCount { get; init; }
    public ulong PeakVirtualSize { get; init; }
    public ulong PeakWorkingSetSize { get; init; }
    public ulong PeakPagefileUsage { get; init; }
    public ulong QuotaPeakPagedPoolUsage { get; init; }
    public ulong QuotaPeakNonPagedPoolUsage { get; init; }
    public ulong VirtualSize { get; init; }
    public ulong WorkingSetSize { get; init; }
    public ulong PagefileUsage { get; init; }
    public ulong QuotaPagedPoolUsage { get; init; }
    public ulong QuotaNonPagedPoolUsage { get; init; }
    public ulong PrivatePageCount { get; init; }
}
