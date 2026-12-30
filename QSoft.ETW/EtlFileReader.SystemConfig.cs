namespace QSoft.ETW;

public sealed partial class EtlFileReader
{
    unsafe partial void HookSystemConfig(DateTime timestamp, EVENT_RECORD* record, ref bool handled)
    {
        if (record->EventHeader.ProviderId != s_systemConfigProviderId) return;
        DispatchSystemConfig(timestamp, record);
        handled = true;
    }

    private const byte SystemConfigCpuOpcode = 10;
    private const byte SystemConfigServicesOpcode = 15;
    private const byte SystemConfigPnPOpcode = 22;

    /// <summary>所有 SystemConfig rundown 事件(不論 opcode),欄位以名稱→字串提供。</summary>
    public delegate void SystemConfigRecordEventHandler(in SystemConfigEventInfo data);
    public event SystemConfigRecordEventHandler? SystemConfigRecord;

    /// <summary>Kernel SystemConfig 的 PnP 裝置清單(opcode 22)，用來把 GPU Adapter 對應到裝置名稱與 Device Instance Id。</summary>
    public delegate void SystemConfigPnPEventHandler(in SystemConfigPnPEventInfo data);
    public event SystemConfigPnPEventHandler? SystemConfigPnP;

    private unsafe void DispatchSystemConfig(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
    {
        byte systemConfigOpcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode;
        CachedSchema? systemConfigSchema = GetOrAddCachedSchema(eventRecordPtr);
        if (systemConfigSchema is not null && SystemConfigRecord is not null)
        {
            SystemConfigEventInfo record = new()
            {
                Timestamp = timestamp,
                Opcode = systemConfigOpcode,
                Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
                Properties = ReadScalarProperties(eventRecordPtr, systemConfigSchema),
            };
            SystemConfigRecord(in record);
        }
        if (systemConfigSchema is not null && systemConfigOpcode == SystemConfigCpuOpcode)
        {
            uint memorySizeMegabytes = GetRawProperty<uint>(eventRecordPtr, "MemSize", systemConfigSchema);
            uint pageSizeBytes = GetRawProperty<uint>(eventRecordPtr, "PageSize", systemConfigSchema);
            if (memorySizeMegabytes > 0 && pageSizeBytes > 0)
            {
                _readResult!.UsableMemorySizeBytes = checked((ulong)memorySizeMegabytes * 1024UL * 1024UL);
                _readResult.MemoryPageSizeBytes = pageSizeBytes;
            }
        }
        else if (systemConfigSchema is not null && systemConfigOpcode == SystemConfigServicesOpcode)
        {
            DispatchServiceSnapshot(eventRecordPtr, systemConfigSchema);
        }
        else if (systemConfigSchema is not null && systemConfigOpcode == SystemConfigPnPOpcode && SystemConfigPnP is not null)
        {
            SystemConfigPnPEventInfo pnpEvent = ParseSystemConfigPnPPayload(timestamp, eventRecordPtr, systemConfigSchema);
            SystemConfigPnP(in pnpEvent);
        }
    }

    private static unsafe SystemConfigPnPEventInfo ParseSystemConfigPnPPayload(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        return new SystemConfigPnPEventInfo
        {
            Timestamp = timestamp,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            DeviceId = GetRawPropertyString(eventRecordPtr, "DeviceID", schema),
            DeviceDescription = GetRawPropertyString(eventRecordPtr, "DeviceDescription", schema),
            FriendlyName = GetRawPropertyString(eventRecordPtr, "FriendlyName", schema),
            PdoName = GetRawPropertyString(eventRecordPtr, "PdoName", schema),
            ServiceName = GetRawPropertyString(eventRecordPtr, "ServiceName", schema),
        };
    }
}

/// <summary>
/// NT Kernel Logger 自動產生的 SystemConfig rundown 事件(CPU、Processors、PhyDisk、LogDisk、NIC、Video、
/// Platform、Virtualization 等)。<see cref="Properties"/> 為 TDH 解出的純量欄位(字串或十進位數字字串)。
/// </summary>
public readonly record struct SystemConfigEventInfo
{
    public DateTime Timestamp { get; init; }
    public byte Opcode { get; init; }
    public byte Version { get; init; }
    public IReadOnlyDictionary<string, string> Properties { get; init; }
}

public sealed partial class EtlReadResult
{
    /// <summary>
    /// 作業系統可用的實體記憶體總位元組數，取自 NT Kernel Logger 自動產生的
    /// SystemConfig CPU 事件；未包含該事件時為 0。
    /// </summary>
    public ulong UsableMemorySizeBytes { get; set; }
    /// <summary>SystemConfig CPU 事件記錄的系統分頁大小；未包含該事件時為 0。</summary>
    public uint MemoryPageSizeBytes { get; set; }
}

/// <summary>Kernel SystemConfig 的 PnP 事件（opcode 22）：一個已安裝的裝置。</summary>
public readonly record struct SystemConfigPnPEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required byte Version { get; init; }

    /// <summary>裝置 Instance Id，例如 <c>PCI\VEN_8086&amp;DEV_9A49&amp;SUBSYS_880D103C&amp;REV_01\3&amp;11583659&amp;0&amp;10</c>。</summary>
    public required string DeviceId { get; init; }

    public required string DeviceDescription { get; init; }
    public required string FriendlyName { get; init; }

    /// <summary>Version 4 以上才有；較舊版本為空字串。</summary>
    public required string PdoName { get; init; }

    /// <summary>Version 4 以上才有；較舊版本為空字串。</summary>
    public required string ServiceName { get; init; }
}
