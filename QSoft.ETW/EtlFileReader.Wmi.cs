using System.Text;

namespace QSoft.ETW;

public sealed partial class EtlFileReader
{
    unsafe partial void HookWmi(DateTime timestamp, EVENT_RECORD* record, CachedSchema cache)
    {
        if (record->EventHeader.ProviderId == ReaderProviderIds.WmiActivity)
            DispatchWmi(timestamp, record, cache);
    }

    public delegate void WmiActivityEventHandler_24(in WmiActivityEventInfo_24 data);
    public event WmiActivityEventHandler_24? WmiActivity_24;
    public delegate void WmiActivityEventHandler_11(in WmiActivityEventInfo_11 data);
    public event WmiActivityEventHandler_11? WmiActivity_11;
    public delegate void WmiActivityEventHandler_17(in WmiActivityEventInfo_17 data);
    public event WmiActivityEventHandler_17? WmiActivity_17;
    public delegate void WmiActivityEventHandler_12(in WmiActivityEventInfo_12 data);
    public event WmiActivityEventHandler_12? WmiActivity_12;
    public delegate void WmiActivityEventHandler_13(in WmiActivityEventInfo_13 data);
    public event WmiActivityEventHandler_13? WmiActivity_13;
    public delegate void WmiActivityEventHandler_16(in WmiActivityEventInfo_16 data);
    public event WmiActivityEventHandler_16? WmiActivity_16;
    public delegate void WmiActivityEventHandler_20(in WmiActivityEventInfo_20 data);
    public event WmiActivityEventHandler_20? WmiActivity_20;
    public delegate void WmiActivityEventHandler_22(in WmiActivityEventInfo_22 data);
    public event WmiActivityEventHandler_22? WmiActivity_22;
    public delegate void WmiActivityEventHandler_100(in WmiActivityEventInfo_100 data);
    public event WmiActivityEventHandler_100? WmiActivity_100;
    public delegate void WmiActivityEventHandler_101(in WmiActivityEventInfo_101 data);
    public event WmiActivityEventHandler_101? WmiActivity_101;
    public delegate void WmiActivityEventHandler_5857(in WmiActivityEventInfo_5857 data);
    public event WmiActivityEventHandler_5857? WmiActivity_5857;
    public delegate void WmiActivityEventHandler_5858(in WmiActivityEventInfo_5858 data);
    public event WmiActivityEventHandler_5858? WmiActivity_5858;

    private unsafe void DispatchWmi(DateTime timestamp, EVENT_RECORD* record, CachedSchema cache)
    {
        switch (record->EventHeader.EventDescriptor.Id)
        {
            case 24:
                if (WmiActivity_24 is not null && ParseWmiActivityPayload_24(timestamp, record, cache) is { } e24) WmiActivity_24(in e24);
                break;
            case 11:
                if (WmiActivity_11 is not null && ParseWmiActivityPayload_11(timestamp, record, cache) is { } e11) WmiActivity_11(in e11);
                break;
            case 17:
                if (WmiActivity_17 is not null && ParseWmiActivityPayload_17(timestamp, record, cache) is { } e17) WmiActivity_17(in e17);
                break;
            case 12:
                if (WmiActivity_12 is not null && ParseWmiActivityPayload_12(timestamp, record, cache) is { } e12) WmiActivity_12(in e12);
                break;
            case 5857:
                if (WmiActivity_5857 is not null && ParseWmiActivityPayload_5857(timestamp, record, cache) is { } e5857) WmiActivity_5857(in e5857);
                break;
            case 5858:
                if (WmiActivity_5858 is not null && ParseWmiActivityPayload_5858(timestamp, record, cache) is { } e5858) WmiActivity_5858(in e5858);
                break;
            case 16:
                if (WmiActivity_16 is not null && ParseWmiActivityPayload_16(timestamp, record, cache) is { } e16) WmiActivity_16(in e16);
                break;
            case 13:
                if (WmiActivity_13 is not null && ParseWmiActivityPayload_13(timestamp, record, cache) is { } e13) WmiActivity_13(in e13);
                break;
            case 100:
                if (WmiActivity_100 is not null && ParseWmiActivityPayload_100(timestamp, record, cache) is { } e100) WmiActivity_100(in e100);
                break;
            case 101:
                if (WmiActivity_101 is not null && ParseWmiActivityPayload_101(timestamp, record, cache) is { } e101) WmiActivity_101(in e101);
                break;
            case 20:
                if (WmiActivity_20 is not null && ParseWmiActivityPayload_20(timestamp, record, cache) is { } e20) WmiActivity_20(in e20);
                break;
            case 22:
                if (WmiActivity_22 is not null && ParseWmiActivityPayload_22(timestamp, record, cache) is { } e22) WmiActivity_22(in e22);
                break;
            case 50:
                break;
            default:
                var strb = new StringBuilder();
                strb.Append($"wmi {record->EventHeader.EventDescriptor.Id} ");
                foreach (var property in cache.Properties)
                    strb.Append($"{property.Key}:{property.Value.InType} ");
                strb.AppendLine();
                System.Diagnostics.Trace.WriteLine(strb.ToString());
                break;
        }
    }

    private unsafe WmiActivityEventInfo_17? ParseWmiActivityPayload_17(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_17
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            CorrelationId = GetRawPropertyString(eventRecordPtr, "CorrelationId", schema),
            ProcessId = GetRawProperty<uint>(eventRecordPtr, "ProcessId", schema),
            Protocol = GetRawPropertyString(eventRecordPtr, "Protocol", schema),
            Operation = GetRawPropertyString(eventRecordPtr, "Operation", schema),
            User = GetRawPropertyString(eventRecordPtr, "User", schema),
            Namespace = GetRawPropertyString(eventRecordPtr, "Namespace", schema),
        };
    }

    private unsafe WmiActivityEventInfo_20? ParseWmiActivityPayload_20(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_20
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            OperationID = GetRawProperty<uint>(eventRecordPtr, "OperationID", schema),
            Operation = GetRawPropertyString(eventRecordPtr, "Operation", schema),
            Flags = GetRawProperty<uint>(eventRecordPtr, "Flags", schema),
            ClientProcessId = GetRawProperty<uint>(eventRecordPtr, "ClientProcessId", schema),
            ClientMachineFQDN = GetRawPropertyString(eventRecordPtr, "ClientMachineFQDN", schema),
            ClientProcessCreationTime = GetRawProperty<ulong>(eventRecordPtr, "ClientProcessCreationTime", schema),
            IsLocal = GetRawProperty<bool>(eventRecordPtr, "IsLocal", schema),
        };
    }

    private unsafe WmiActivityEventInfo_22? ParseWmiActivityPayload_22(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_22
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            CorrelationId = GetRawPropertyString(eventRecordPtr, "CorrelationId", schema),
            GroupOperationId = GetRawProperty<uint>(eventRecordPtr, "GroupOperationId", schema),
            OperationId = GetRawProperty<uint>(eventRecordPtr, "OperationId", schema),
            ClassName = GetRawPropertyString(eventRecordPtr, "ClassName", schema),
            MethodName = GetRawPropertyString(eventRecordPtr, "MethodName", schema),
            ImplementationClass = GetRawPropertyString(eventRecordPtr, "ImplementationClass", schema),
            ClientMachine = GetRawPropertyString(eventRecordPtr, "ClientMachine", schema),
            ClientMachineFQDN = GetRawPropertyString(eventRecordPtr, "ClientMachineFQDN", schema),
            User = GetRawPropertyString(eventRecordPtr, "User", schema),
            ClientProcessId = GetRawProperty<uint>(eventRecordPtr, "ClientProcessId", schema),
            ClientProcessCreationTime = GetRawProperty<ulong>(eventRecordPtr, "ClientProcessCreationTime", schema),
            NamespaceName = GetRawPropertyString(eventRecordPtr, "NamespaceName", schema),
            IsLocal = GetRawProperty<bool>(eventRecordPtr, "IsLocal", schema),
        };
    }

    private unsafe WmiActivityEventInfo_24? ParseWmiActivityPayload_24(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_24
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            ClientProcessId = GetRawProperty<uint>(eventRecordPtr, "ClientProcessId", schema),
            IntervalMs = GetRawProperty<uint>(eventRecordPtr, "IntervalMs", schema),
            Query = GetRawPropertyString(eventRecordPtr, "Query", schema),
            NamespaceName = GetRawPropertyString(eventRecordPtr, "NamespaceName", schema),
            GroupOperationId = GetRawProperty<uint>(eventRecordPtr, "GroupOperationId", schema),
        };
    }

    private unsafe WmiActivityEventInfo_5857? ParseWmiActivityPayload_5857(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_5857
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            ProviderName = GetRawPropertyString(eventRecordPtr, "ProviderName", schema),
            Code = GetRawProperty<uint>(eventRecordPtr, "Code", schema),
            HostProcess = GetRawPropertyString(eventRecordPtr, "HostProcess", schema),
            ProviderPath = GetRawPropertyString(eventRecordPtr, "ProviderPath", schema),
            ProcessID = GetRawProperty<uint>(eventRecordPtr, "ProcessID", schema),
        };
    }

    private unsafe WmiActivityEventInfo_16? ParseWmiActivityPayload_16(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;
        return new WmiActivityEventInfo_16
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            OperationId = GetRawProperty<uint>(eventRecordPtr, "OperationId", schema),
            Operation = GetRawPropertyString(eventRecordPtr, "Operation", schema),
            ErrorId = GetRawProperty<uint>(eventRecordPtr, "ErrorId", schema),
            Message = GetRawPropertyString(eventRecordPtr, "Message", schema),
        };
    }

    private unsafe WmiActivityEventInfo_100? ParseWmiActivityPayload_100(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_100
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            ComponentName = GetRawPropertyString(eventRecordPtr, "ComponentName", schema),
            MessageDetail = GetRawPropertyString(eventRecordPtr, "MessageDetail", schema),
            FileName = GetRawPropertyString(eventRecordPtr, "FileName", schema),
        };
    }

    private unsafe WmiActivityEventInfo_101? ParseWmiActivityPayload_101(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_101
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            ComponentName = GetRawPropertyString(eventRecordPtr, "ComponentName", schema),
            ErrorId = GetRawProperty<uint>(eventRecordPtr, "ErrorId", schema),
            ErrorDetail = GetRawPropertyString(eventRecordPtr, "ErrorDetail", schema),
            FileName = GetRawPropertyString(eventRecordPtr, "FileName", schema),
        };
    }

    private unsafe WmiActivityEventInfo_13? ParseWmiActivityPayload_13(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_13
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            OperationId = GetRawProperty<uint>(eventRecordPtr, "OperationId", schema),
            ResultCode = GetRawProperty<uint>(eventRecordPtr, "ResultCode", schema),
        };
    }

    private unsafe WmiActivityEventInfo_11? ParseWmiActivityPayload_11(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_11
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            CorrelationId = GetRawPropertyString(eventRecordPtr, "CorrelationId", schema),
            GroupOperationId = GetRawProperty<uint>(eventRecordPtr, "GroupOperationId", schema),
            OperationId = GetRawProperty<uint>(eventRecordPtr, "OperationId", schema),
            Operation = GetRawPropertyString(eventRecordPtr, "Operation", schema),
            ClientMachine = GetRawPropertyString(eventRecordPtr, "ClientMachine", schema),
            ClientMachineFQDN = GetRawPropertyString(eventRecordPtr, "ClientMachineFQDN", schema),
            User = GetRawPropertyString(eventRecordPtr, "User", schema),
            ClientProcessId = GetRawProperty<uint>(eventRecordPtr, "ClientProcessId", schema),
            ClientProcessCreationTime = GetRawProperty<UInt64>(eventRecordPtr, "ClientProcessCreationTime", schema),
            NamespaceName = GetRawPropertyString(eventRecordPtr, "NamespaceName", schema),
            IsLocal = GetRawProperty<bool>(eventRecordPtr, "IsLocal", schema),
        };
    }

    private unsafe WmiActivityEventInfo_12? ParseWmiActivityPayload_12(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;
        return new WmiActivityEventInfo_12
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            GroupOperationId = GetRawProperty<uint>(eventRecordPtr, "GroupOperationId", schema),
            Operation = GetRawPropertyString(eventRecordPtr, "Operation", schema),
            HostId = GetRawProperty<uint>(eventRecordPtr, "HostId", schema),
            ProviderName = GetRawPropertyString(eventRecordPtr, "ProviderName", schema),
            ProviderGuid = GetRawPropertyString(eventRecordPtr, "ProviderGuid", schema),
            Path = GetRawPropertyString(eventRecordPtr, "Path", schema),
        };
    }

    private unsafe WmiActivityEventInfo_5858? ParseWmiActivityPayload_5858(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;

        return new WmiActivityEventInfo_5858
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            Id = GetRawPropertyString(eventRecordPtr, "Id", schema),
            ClientMachine = GetRawPropertyString(eventRecordPtr, "ClientMachine", schema),
            User = GetRawPropertyString(eventRecordPtr, "User", schema),
            ClientProcessId = GetRawProperty<uint>(eventRecordPtr, "ClientProcessId", schema),
            Component = GetRawPropertyString(eventRecordPtr, "Component", schema),
            Operation = GetRawPropertyString(eventRecordPtr, "Operation", schema),
            ResultCode = GetRawProperty<int>(eventRecordPtr, "ResultCode", schema),
            PossibleCause = GetRawPropertyString(eventRecordPtr, "PossibleCause", schema),
        };
    }
}

public readonly record struct WmiActivityEventInfo_11
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string CorrelationId { get; init; }
    public uint GroupOperationId { get; init; }
    public uint OperationId { get; init; }
    public string Operation { get; init; }
    public string ClientMachine { get; init; }
    public string ClientMachineFQDN { get; init; }
    public string User { get; init; }
    public uint ClientProcessId { get; init; }
    public ulong ClientProcessCreationTime { get; init; }
    public string NamespaceName { get; init; }
    public bool IsLocal { get; init; }
}

public readonly record struct WmiActivityEventInfo_12
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public uint GroupOperationId { get; init; }
    public string Operation { get; init; }
    public uint HostId { get; init; }
    public string ProviderName { get; init; }
    public string ProviderGuid { get; init; }
    public string Path { get; init; }
}

public readonly record struct WmiActivityEventInfo_17
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ThreadId { get; init; }
    public string CorrelationId { get; init; }
    public uint ProcessId { get; init; }
    public string Protocol { get; init; }
    public string Operation { get; init; }
    public string User { get; init; }
    public string Namespace { get; init; }
}

public readonly record struct WmiActivityEventInfo_20
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public uint OperationID { get; init; }
    public string Operation { get; init; }
    public uint Flags { get; init; }
    public uint ClientProcessId { get; init; }
    public string ClientMachineFQDN { get; init; }
    public ulong ClientProcessCreationTime { get; init; }
    public bool IsLocal { get; init; }
}

public readonly record struct WmiActivityEventInfo_22
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string CorrelationId { get; init; }
    public uint GroupOperationId { get; init; }
    public uint OperationId { get; init; }
    public string ClassName { get; init; }
    public string MethodName { get; init; }
    public string ImplementationClass { get; init; }
    public string ClientMachine { get; init; }
    public string ClientMachineFQDN { get; init; }
    public string User { get; init; }
    public uint ClientProcessId { get; init; }
    public ulong ClientProcessCreationTime { get; init; }
    public string NamespaceName { get; init; }
    public bool IsLocal { get; init; }
}

public readonly record struct WmiActivityEventInfo_24
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string NamespaceName { get; init; }
    public uint ClientProcessId { get; init;  }
    public uint IntervalMs { get; init; }
    public string Query { get; init; }
    public uint GroupOperationId { get; init; }
}

public readonly record struct WmiActivityEventInfo_5857
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string ProviderName { get; init; }
    public uint Code { get; init; }
    public string HostProcess { get; init; }
    public uint ProcessID { get; init; }
    public string ProviderPath { get; init; }
}

public readonly record struct WmiActivityEventInfo_5858
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string Id { get; init; }
    public string ClientMachine { get; init; }
    public string User { get; init; }
    public uint ClientProcessId { get; init; }
    public string Component { get; init; }
    public string Operation { get; init; }
    public int ResultCode { get; init; }
    public string PossibleCause { get; init; }
}

public readonly record struct WmiActivityEventInfo_100
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string ComponentName { get; init; }
    public string MessageDetail { get; init; }
    public string FileName { get; init; }
}

public readonly record struct WmiActivityEventInfo_101
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string ComponentName { get; init; }
    public uint ErrorId { get; init; }
    public string ErrorDetail { get; init; }
    public string FileName { get; init; }
}

public readonly record struct WmiActivityEventInfo_13
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public uint OperationId { get; init; }
    public uint ResultCode { get; init; }
}

public readonly record struct WmiActivityEventInfo_16
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public uint OperationId { get; init; }
    public string Operation { get; init; }
    public uint ErrorId { get; init; }
    public string Message { get; init; }
}
