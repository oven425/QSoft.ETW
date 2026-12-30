namespace QSoft.ETW;

public sealed partial class EtlFileReader
{
    unsafe partial void HookService(DateTime timestamp, EVENT_RECORD* record, CachedSchema cache)
    {
        if (record->EventHeader.ProviderId == ReaderProviderIds.Services)
            DispatchServices(timestamp, record, cache);
        else if (record->EventHeader.ProviderId == ReaderProviderIds.ServicesSvchost)
            DispatchServiceMain(timestamp, record, cache);
    }

    unsafe partial void DispatchServiceSnapshot(EVENT_RECORD* record, CachedSchema cache)
    {
        if (ServiceSnapshot is not null)
        {
            ServiceSnapshotEventInfo snapshot = ParseServiceSnapshotPayload(record, cache);
            ServiceSnapshot(in snapshot);
        }
    }

    /// <summary>對應 Microsoft-Windows-Services 的 EventId=105(StatusChange):服務狀態變化(含目前所在的 ProcessId)。</summary>
    public delegate void ServiceStatusChangeEventHandler(in ServiceStatusChangeEventInfo data);
    public event ServiceStatusChangeEventHandler? ServiceStatusChange;
    public delegate void ServiceGroupEventHandler(in ServiceGroupEventInfo data);
    public event ServiceGroupEventHandler? ServiceGroup;
    public delegate void ServiceMainEventHandler(in ServiceMainEventInfo data);
    public event ServiceMainEventHandler? ServiceMain;
    public delegate void ServiceSnapshotEventHandler(in ServiceSnapshotEventInfo data);
    public event ServiceSnapshotEventHandler? ServiceSnapshot;

    private unsafe void DispatchServices(DateTime timestamp, EVENT_RECORD* record, CachedSchema cache)
    {
        switch (record->EventHeader.EventDescriptor.Id)
        {
            case 103 or 104 when ServiceGroup is not null:
                ServiceGroupEventInfo group = ParseServiceGroupPayload(timestamp, record, cache,
                    isStart: record->EventHeader.EventDescriptor.Id == 103);
                ServiceGroup(in group);
                break;
            case 105 when ServiceStatusChange is not null:
                ServiceStatusChangeEventInfo status = ParseServiceStatusChangePayload(timestamp, record, cache);
                ServiceStatusChange(in status);
                break;
        }
    }

    private unsafe void DispatchServiceMain(DateTime timestamp, EVENT_RECORD* record, CachedSchema cache)
    {
        ushort eventId = record->EventHeader.EventDescriptor.Id;
        if (eventId is 101 or 102 && ServiceMain is not null)
        {
            ServiceMainEventInfo serviceMain = ParseServiceMainPayload(timestamp, record, cache, isStart: eventId == 101);
            ServiceMain(in serviceMain);
        }
    }

    private static unsafe ServiceStatusChangeEventInfo ParseServiceStatusChangePayload(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        return new ServiceStatusChangeEventInfo
        {
            Timestamp = timestamp,
            ExecutionPhase = GetRawProperty<uint>(eventRecordPtr, "ExecutionPhase", schema),
            CurrentState = GetRawProperty<uint>(eventRecordPtr, "CurrentState", schema),
            StartType = GetRawProperty<uint>(eventRecordPtr, "StartType", schema),
            ProcessId = GetRawProperty<uint>(eventRecordPtr, "PID", schema),
            ServiceName = GetRawPropertyString(eventRecordPtr, "ServiceName", schema),
            ImageName = GetRawPropertyString(eventRecordPtr, "ImageName", schema),
            ServiceManagementThreadId = eventRecordPtr->EventHeader.ThreadId,
        };
    }

    private static unsafe ServiceGroupEventInfo ParseServiceGroupPayload(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema, bool isStart)
    {
        return new ServiceGroupEventInfo
        {
            Timestamp = timestamp,
            IsStart = isStart,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            GroupName = GetRawPropertyString(eventRecordPtr, "GroupName", schema),
        };
    }

    private static unsafe ServiceMainEventInfo ParseServiceMainPayload(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema, bool isStart)
    {
        return new ServiceMainEventInfo
        {
            Timestamp = timestamp,
            IsStart = isStart,
            ServiceName = GetRawPropertyString(eventRecordPtr, "ServiceName", schema),
        };
    }

    private static unsafe ServiceSnapshotEventInfo ParseServiceSnapshotPayload(EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        return new ServiceSnapshotEventInfo
        {
            ProcessId = GetRawPropertyAny<uint>(eventRecordPtr, schema, 0, "ProcessId", "PID"),
            CurrentState = GetRawPropertyAny<uint>(eventRecordPtr, schema, 0, "ServiceState", "State", "CurrentState"),
            SubProcessTag = GetRawProperty<uint>(eventRecordPtr, "SubProcessTag", schema),
            ServiceName = GetRawPropertyString(eventRecordPtr, "ServiceName", schema),
            DisplayName = GetRawPropertyString(eventRecordPtr, "DisplayName", schema),
            ProcessName = GetRawPropertyString(eventRecordPtr, "ProcessName", schema),
            LoadOrderGroup = GetRawPropertyString(eventRecordPtr, "LoadOrderGroup", schema),
        };
    }
}

public readonly record struct ServiceStatusChangeEventInfo
{
    public DateTime Timestamp { get; init; }
    public uint ExecutionPhase { get; init; }
    public uint CurrentState { get; init; }
    public uint StartType { get; init; }
    public uint ProcessId { get; init; }
    public string ServiceName { get; init; }
    public string ImageName { get; init; }
    public uint ServiceManagementThreadId { get; init; }
}

public readonly record struct ServiceGroupEventInfo
{
    public DateTime Timestamp { get; init; }
    public bool IsStart { get; init; }
    public uint ThreadId { get; init; }
    public string GroupName { get; init; }
}

public readonly record struct ServiceMainEventInfo
{
    public DateTime Timestamp { get; init; }
    public bool IsStart { get; init; }
    public string ServiceName { get; init; }
}

public readonly record struct ServiceSnapshotEventInfo
{
    public uint ProcessId { get; init; }
    public uint CurrentState { get; init; }
    public uint SubProcessTag { get; init; }
    public string ServiceName { get; init; }
    public string DisplayName { get; init; }
    public string ProcessName { get; init; }
    public string LoadOrderGroup { get; init; }
}
