using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace QSoft.ETW;

public sealed partial class EtlFileReader
{
    unsafe partial void HookPowerEarly(DateTime timestamp, EVENT_RECORD* record, ref bool handled)
    {
        if (DispatchSystemPower(timestamp, record))
        {
            handled = true;
            return;
        }
        if (record->EventHeader.ProviderId != s_processorPowerProviderId) return;
        DispatchProcessorPower(timestamp, record);
        handled = true;
    }

    public delegate void KernelAcpiTemperatureNotificationEventHandler(in KernelAcpiEventInfo_TemperatureNotification data);
    public event KernelAcpiTemperatureNotificationEventHandler? KernelAcpiTemperatureNotification;
    public delegate void KernelAcpiAmlMethodTraceEventHandler(in KernelAcpiEventInfo_AmlMethodTrace data);
    public event KernelAcpiAmlMethodTraceEventHandler? KernelAcpiAmlMethodTrace;
    public delegate void KernelAcpiTemperatureChangeEventHandler(in KernelAcpiEventInfo_TemperatureChange data);
    public event KernelAcpiTemperatureChangeEventHandler? KernelAcpiTemperatureChange;
    public delegate void KernelAcpiFrequentAmlMethodEventHandler(in KernelAcpiEventInfo_FrequentAmlMethod data);
    public event KernelAcpiFrequentAmlMethodEventHandler? KernelAcpiFrequentAmlMethod;
    public delegate void KernelPowerEventHandler(KernelPowerEventInfo data);
    public event KernelPowerEventHandler? KernelPower;
    public delegate void EnergyEstimationEngine_37Handler(in EnergyEstimationEngineEventInfo_37 data);
    public event EnergyEstimationEngine_37Handler? EnergyEstimationEngine_37;
    public delegate void EnergyEstimationEngine_33Handler(in EnergyEstimationEngineEventInfo_33 data);
    public event EnergyEstimationEngine_33Handler? EnergyEstimationEngine_33;
    public delegate void EnergyEstimationEngine_14Handler(in EnergyEstimationEngineEventInfo_14 data);
    public event EnergyEstimationEngine_14Handler? EnergyEstimationEngine_14;
    public delegate void EnergyEstimationEngine_18Handler(in EnergyEstimationEngineEventInfo_18 data);
    public event EnergyEstimationEngine_18Handler? EnergyEstimationEngine_18;
    public delegate void EnergyEstimationEngine_35Handler(in EnergyEstimationEngineEventInfo_35 data);
    public event EnergyEstimationEngine_35Handler? EnergyEstimationEngine_35;
    public delegate void PowerMeterPollingEventInfo_4Handler(in PowerMeterPollingEventInfo_4 data);
    public event PowerMeterPollingEventInfo_4Handler? PowerMeterPollingEventInfo_4;
    /// <summary>PMP Event ID 2(EnergyMeterRundown,通道名稱中繼)。</summary>
    public delegate void PowerMeterPollingEventInfo_2Handler(in PowerMeterPollingEventInfo_2 data);
    public event PowerMeterPollingEventInfo_2Handler? PowerMeterPollingEventInfo_2;
    /// <summary>PMP Event ID 3(單一計量瞬時值回報)。</summary>
    public delegate void PowerMeterPollingEventInfo_3Handler(in PowerMeterPollingEventInfo_3 data);
    public event PowerMeterPollingEventInfo_3Handler? PowerMeterPollingEventInfo_3;
    /// <summary>Kernel Power Event ID 63(電源請求解析度變更/是否忽略請求)。</summary>
    public delegate void KernelPowerEventHandler_63(in KernelPowerEventInfo_63 data);
    public event KernelPowerEventHandler_63? KernelPower_63;

    /// <summary>Kernel-Processor-Power Event 111 (每顆處理器的實際交付頻率),需啟用該 provider 的 keyword 0x80。</summary>
    public delegate void ProcessorDeliveredPerformanceEventHandler(in ProcessorDeliveredPerformanceEventInfo data);
    public event ProcessorDeliveredPerformanceEventHandler? ProcessorDeliveredPerformance;

    /// <summary>
    /// 系統電源/散熱/計時器狀態變化(對照表見 <see cref="SystemPowerEvents"/>):睡眠/喚醒、新式待命、AC/DC、
    /// 電源計畫/模式、熱區被動/主動散熱、外部/韌體降頻、計時器解析度、Idle resiliency。
    /// 擷取需 <see cref="TraceSessionBuilder.WithSystemPowerMonitoring"/>。
    /// </summary>
    public delegate void SystemPowerStateChangeEventHandler(in SystemPowerEventInfo data);
    public event SystemPowerStateChangeEventHandler? SystemPowerStateChange;

    private unsafe bool DispatchSystemPower(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
    {
        if (SystemPowerStateChange is null ||
            !SystemPowerEvents.IsPowerProvider(in eventRecordPtr->EventHeader.ProviderId) ||
            !SystemPowerEvents.TryGetKind(eventRecordPtr->EventHeader.ProviderId, eventRecordPtr->EventHeader.EventDescriptor.Id, out SystemPowerEventKind powerKind))
            return false;

        CachedSchema? powerEventSchema = GetOrAddCachedSchema(eventRecordPtr);
        SystemPowerEventInfo powerEvent = new()
        {
            Timestamp = timestamp,
            ProviderId = eventRecordPtr->EventHeader.ProviderId,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Kind = powerKind,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            Properties = powerEventSchema is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : ReadScalarProperties(eventRecordPtr, powerEventSchema),
        };
        SystemPowerStateChange(in powerEvent);
        return true;
    }

    private unsafe void DispatchProcessorPower(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
    {
        if (eventRecordPtr->EventHeader.EventDescriptor.Id == 19)
            DispatchProcessorIdleAccounting(timestamp, eventRecordPtr);
        if (ProcessorDeliveredPerformance is not null &&
            eventRecordPtr->EventHeader.EventDescriptor.Id == ProcessorDeliveredPerfEventId)
        {
            CachedSchema? powerSchema = GetOrAddCachedSchema(eventRecordPtr);
            if (powerSchema is not null)
            {
                ProcessorDeliveredPerformanceEventInfo perf = new()
                {
                    Timestamp = timestamp,
                    Group = (ushort)GetRawPropertyUInt64(eventRecordPtr, "Group", powerSchema),
                    Number = (uint)GetRawPropertyUInt64(eventRecordPtr, "Number", powerSchema),
                    DeliveredPerformance = (uint)GetRawPropertyUInt64(eventRecordPtr, "DeliveredPerformance", powerSchema),
                    DeliveredFrequency = (uint)GetRawPropertyUInt64(eventRecordPtr, "DeliveredFrequency", powerSchema),
                    DurationInUs = (uint)GetRawPropertyUInt64(eventRecordPtr, "DurationInUs", powerSchema),
                };
                ProcessorDeliveredPerformance(in perf);
            }
        }
    }
}

/// <summary>
/// Microsoft-Windows-Kernel-Processor-Power Event 111 (DeliveredPerfChange,keyword 0x80 PerfDiag)。
/// 每個 PPM 檢查週期(約 30 ms)每顆邏輯處理器一筆;<see cref="DeliveredFrequency"/> 為相對於基本頻率的百分比,
/// 涵蓋事件時間往前 <see cref="DurationInUs"/> 微秒的區間。
/// </summary>
public readonly record struct ProcessorDeliveredPerformanceEventInfo
{
    public DateTime Timestamp { get; init; }
    public ushort Group { get; init; }
    public uint Number { get; init; }
    public uint DeliveredPerformance { get; init; }
    public uint DeliveredFrequency { get; init; }
    public uint DurationInUs { get; init; }
}

/// <summary>系統電源/散熱狀態變化的種類(<see cref="SystemPowerEventInfo.Kind"/>)。</summary>
public enum SystemPowerEventKind
{
    /// <summary>Kernel-Power 42 PreSleepNotification:即將進入 S3/S4。</summary>
    SleepEnter,
    /// <summary>Kernel-Power 107 PostSleepNotification:已從睡眠恢復。</summary>
    SleepResume,
    /// <summary>Kernel-Power 59:進入離開模式(Away Mode)。</summary>
    AwayModeEnter,
    /// <summary>Kernel-Power 506 CsEnterReason:進入新式待命。</summary>
    ModernStandbyEnter,
    /// <summary>Kernel-Power 507 CsExitReason:結束新式待命(含 DurationInUs、DripsResidencyInUs、EnergyDrain)。</summary>
    ModernStandbyExit,
    /// <summary>Kernel-Power 187:使用者模式呼叫 SetSuspendState/SetSystemPowerState。</summary>
    PowerActionRequested,
    /// <summary>Kernel-Power 566 SystemSessionSwitch:系統工作階段(螢幕開/關、待命)切換。</summary>
    SystemSessionSwitch,
    /// <summary>Kernel-Power 172:待命中網路連線能力狀態。</summary>
    StandbyConnectivityChange,
    /// <summary>Kernel-Power 105 AcDcStateChange:AC/電池切換(AcOnline、RemainingCapacity、FullChargeCapacity)。</summary>
    PowerSourceChange,
    /// <summary>UMPO 12 PowerSchemeChanged:某行程變更電源計畫(ProcessPath、OldSchemeGuid、NewSchemeGuid)。</summary>
    PowerSchemeChanged,
    /// <summary>UMPO 51 OverlayPowerSchemeChanged:電源模式(最佳效能/平衡/省電)變更。</summary>
    PowerModeOverlayChanged,
    /// <summary>UMPO 22:重新套用電源設定。</summary>
    PowerSettingsReapplied,
    /// <summary>Kernel-Power 80 CoolingModeChange:熱區主動/被動散熱模式切換。</summary>
    ThermalCoolingModeChange,
    /// <summary>Kernel-Power 82/114(Operational)、81/113(Diagnostic):熱區被動散熱(CPU 降頻,含 _PSV、_TMP 單位 0.1K)。</summary>
    ThermalPassiveCooling,
    /// <summary>Kernel-Power 84/116(Operational)、83/115(Diagnostic):熱區主動散熱(風扇)。</summary>
    ThermalActiveCooling,
    /// <summary>Kernel-ACPI 4:熱區警戒點(_PSV/_ACx/_HOT/_CRT)變更。</summary>
    AcpiThermalTripPointChange,
    /// <summary>Kernel-ACPI 5/6/8:主動散熱裝置(風扇)開關。</summary>
    AcpiCoolingDevicePower,
    /// <summary>Kernel-ACPI 9:被動散熱裝置節流百分比(Throttle)。</summary>
    AcpiDevicePassiveCooling,
    /// <summary>Kernel-ACPI 10:散熱裝置狀態 rundown。</summary>
    AcpiDeviceCoolingRundown,
    /// <summary>Kernel-ACPI 20:ACPI 裝置重設。</summary>
    AcpiDeviceReset,
    /// <summary>Kernel-Power 91(Operational)/90(Diagnostic):處理器被核心電源管理員以外的機制節流(ThrottleMSR)。</summary>
    ExternalProcessorThrottle,
    /// <summary>Kernel-Processor-Power 7/8/37/38:處理器速度受系統韌體限制(CapDurationInSeconds、PpcChanges…)。</summary>
    FirmwareFrequencyCap,
    /// <summary>Kernel-Processor-Power 136:處理器效能狀態控制在降級狀態運作。</summary>
    ProcessorPerfStatesDegraded,
    /// <summary>Kernel-Power 95:系統計時器解析度已變更(NewResolution,100 ns)。</summary>
    TimerResolutionChanged,
    /// <summary>Kernel-Power 96:計時器解析度 rundown(CurrentPeriod/MinimumPeriod/MaximumPeriod)。</summary>
    TimerResolutionRundown,
    /// <summary>Kernel-Power 97:目前有效的計時器解析度要求(RequestedPeriod、Pid、AppName)。</summary>
    TimerResolutionRequestRundown,
    /// <summary>Kernel-Power 557:核心內部要求變更計時器解析度。</summary>
    KernelTimerResolutionRequest,
    /// <summary>Kernel-Power 118:Idle resiliency 開始。</summary>
    IdleResiliencyStart,
    /// <summary>Kernel-Power 119:Idle resiliency 結束。</summary>
    IdleResiliencyEnd,
}

/// <summary><see cref="SystemPowerEventKind"/> 的分類。</summary>
public enum SystemPowerEventCategory
{
    SleepAndStandby,
    PowerSource,
    PowerPolicy,
    Thermal,
    ProcessorThrottle,
    TimerResolution,
    IdleResiliency,
}

/// <summary>
/// 系統層級的電源/散熱/計時器狀態變化(Kernel-Power、Kernel-Processor-Power、UserModePowerService、Kernel-ACPI)。
/// 這些事件會改變整機的效能基準(睡眠中斷時間序列、AC/DC 與電源模式改變頻率上限、散熱/韌體降頻),
/// 分析 app 影響時應先以它們切分時間區段。<see cref="Properties"/> 為 TDH 解出的純量欄位;
/// 有號整數以十進位(可能為負)、GUID 以 "D" 格式、FILETIME 以 ISO 8601 表示。
/// 擷取設定見 <see cref="TraceSessionBuilder.WithSystemPowerMonitoring"/>。
/// </summary>
public readonly record struct SystemPowerEventInfo
{
    public DateTime Timestamp { get; init; }
    public Guid ProviderId { get; init; }
    public ushort EventId { get; init; }
    public byte Version { get; init; }
    public SystemPowerEventKind Kind { get; init; }
    public uint ProcessId { get; init; }
    public uint ThreadId { get; init; }
    public IReadOnlyDictionary<string, string> Properties { get; init; }

    public SystemPowerEventCategory Category => SystemPowerEvents.GetCategory(Kind);

    public string GetString(string name) =>
        Properties is not null && Properties.TryGetValue(name, out string? value) ? value : string.Empty;

    public long? GetInt64(string name) =>
        Properties is not null && Properties.TryGetValue(name, out string? value) &&
        long.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long result)
            ? result
            : null;
}

/// <summary>系統電源事件的 (Provider, EventId) → <see cref="SystemPowerEventKind"/> 對照表。</summary>
public static class SystemPowerEvents
{
    private static readonly Dictionary<(Guid Provider, ushort EventId), SystemPowerEventKind> s_kinds = Build();

    private static Dictionary<(Guid, ushort), SystemPowerEventKind> Build()
    {
        Guid kp = PowerProviderIds.KernelPower;
        Guid ppm = PowerProviderIds.KernelProcessorPower;
        Guid umpo = PowerProviderIds.UserModePowerService;
        Guid acpi = PowerProviderIds.KernelAcpi;
        return new()
        {
            [(kp, 42)] = SystemPowerEventKind.SleepEnter,
            [(kp, 107)] = SystemPowerEventKind.SleepResume,
            [(kp, 59)] = SystemPowerEventKind.AwayModeEnter,
            [(kp, 506)] = SystemPowerEventKind.ModernStandbyEnter,
            [(kp, 507)] = SystemPowerEventKind.ModernStandbyExit,
            [(kp, 187)] = SystemPowerEventKind.PowerActionRequested,
            [(kp, 566)] = SystemPowerEventKind.SystemSessionSwitch,
            [(kp, 172)] = SystemPowerEventKind.StandbyConnectivityChange,
            [(kp, 105)] = SystemPowerEventKind.PowerSourceChange,
            [(kp, 80)] = SystemPowerEventKind.ThermalCoolingModeChange,
            [(kp, 81)] = SystemPowerEventKind.ThermalPassiveCooling,
            [(kp, 82)] = SystemPowerEventKind.ThermalPassiveCooling,
            [(kp, 113)] = SystemPowerEventKind.ThermalPassiveCooling,
            [(kp, 114)] = SystemPowerEventKind.ThermalPassiveCooling,
            [(kp, 83)] = SystemPowerEventKind.ThermalActiveCooling,
            [(kp, 84)] = SystemPowerEventKind.ThermalActiveCooling,
            [(kp, 115)] = SystemPowerEventKind.ThermalActiveCooling,
            [(kp, 116)] = SystemPowerEventKind.ThermalActiveCooling,
            [(kp, 90)] = SystemPowerEventKind.ExternalProcessorThrottle,
            [(kp, 91)] = SystemPowerEventKind.ExternalProcessorThrottle,
            [(kp, 95)] = SystemPowerEventKind.TimerResolutionChanged,
            [(kp, 96)] = SystemPowerEventKind.TimerResolutionRundown,
            [(kp, 97)] = SystemPowerEventKind.TimerResolutionRequestRundown,
            [(kp, 557)] = SystemPowerEventKind.KernelTimerResolutionRequest,
            [(kp, 118)] = SystemPowerEventKind.IdleResiliencyStart,
            [(kp, 119)] = SystemPowerEventKind.IdleResiliencyEnd,
            [(ppm, 7)] = SystemPowerEventKind.FirmwareFrequencyCap,
            [(ppm, 8)] = SystemPowerEventKind.FirmwareFrequencyCap,
            [(ppm, 37)] = SystemPowerEventKind.FirmwareFrequencyCap,
            [(ppm, 38)] = SystemPowerEventKind.FirmwareFrequencyCap,
            [(ppm, 136)] = SystemPowerEventKind.ProcessorPerfStatesDegraded,
            [(umpo, 12)] = SystemPowerEventKind.PowerSchemeChanged,
            [(umpo, 51)] = SystemPowerEventKind.PowerModeOverlayChanged,
            [(umpo, 22)] = SystemPowerEventKind.PowerSettingsReapplied,
            [(acpi, 4)] = SystemPowerEventKind.AcpiThermalTripPointChange,
            [(acpi, 5)] = SystemPowerEventKind.AcpiCoolingDevicePower,
            [(acpi, 6)] = SystemPowerEventKind.AcpiCoolingDevicePower,
            [(acpi, 8)] = SystemPowerEventKind.AcpiCoolingDevicePower,
            [(acpi, 9)] = SystemPowerEventKind.AcpiDevicePassiveCooling,
            [(acpi, 10)] = SystemPowerEventKind.AcpiDeviceCoolingRundown,
            [(acpi, 20)] = SystemPowerEventKind.AcpiDeviceReset,
        };
    }

    /// <summary>所有對應到 <see cref="SystemPowerEventKind"/> 的 (Provider, EventId)。</summary>
    public static IReadOnlyCollection<(Guid Provider, ushort EventId)> Mapped => s_kinds.Keys;

    public static bool TryGetKind(Guid providerId, ushort eventId, out SystemPowerEventKind kind) =>
        s_kinds.TryGetValue((providerId, eventId), out kind);

    internal static bool IsPowerProvider(in Guid providerId) =>
        providerId == PowerProviderIds.KernelPower ||
        providerId == PowerProviderIds.KernelProcessorPower ||
        providerId == PowerProviderIds.UserModePowerService ||
        providerId == PowerProviderIds.KernelAcpi;

    public static SystemPowerEventCategory GetCategory(SystemPowerEventKind kind) => kind switch
    {
        SystemPowerEventKind.SleepEnter or SystemPowerEventKind.SleepResume or SystemPowerEventKind.AwayModeEnter or
        SystemPowerEventKind.ModernStandbyEnter or SystemPowerEventKind.ModernStandbyExit or
        SystemPowerEventKind.PowerActionRequested or SystemPowerEventKind.SystemSessionSwitch or
        SystemPowerEventKind.StandbyConnectivityChange => SystemPowerEventCategory.SleepAndStandby,
        SystemPowerEventKind.PowerSourceChange => SystemPowerEventCategory.PowerSource,
        SystemPowerEventKind.PowerSchemeChanged or SystemPowerEventKind.PowerModeOverlayChanged or
        SystemPowerEventKind.PowerSettingsReapplied => SystemPowerEventCategory.PowerPolicy,
        SystemPowerEventKind.ExternalProcessorThrottle or SystemPowerEventKind.FirmwareFrequencyCap or
        SystemPowerEventKind.ProcessorPerfStatesDegraded => SystemPowerEventCategory.ProcessorThrottle,
        SystemPowerEventKind.TimerResolutionChanged or SystemPowerEventKind.TimerResolutionRundown or
        SystemPowerEventKind.TimerResolutionRequestRundown or
        SystemPowerEventKind.KernelTimerResolutionRequest => SystemPowerEventCategory.TimerResolution,
        SystemPowerEventKind.IdleResiliencyStart or SystemPowerEventKind.IdleResiliencyEnd => SystemPowerEventCategory.IdleResiliency,
        _ => SystemPowerEventCategory.Thermal,
    };

    private static readonly Dictionary<Guid, string> s_schemeNames = new()
    {
        [new("381b4222-f694-41f0-9685-ff5bb260df2e")] = "平衡",
        [new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c")] = "高效能",
        [new("a1841308-3541-4fab-bc81-f71556f20b4a")] = "省電",
        [new("e9a42b02-d5df-448d-aa00-03f14749eb61")] = "極致效能",
        [new("961cc777-2547-4f9d-8174-7d86181b8a7a")] = "最佳電源效率",
        [new("3af9b8d9-7c97-431d-ad78-34a8bfea439f")] = "較佳效能",
        [new("ded574b5-45a0-4f42-8737-46345c09c238")] = "最佳效能",
        [Guid.Empty] = "平衡(預設)",
    };

    /// <summary>電源計畫/電源模式 GUID 的中文名稱;不認得時回傳 GUID 本身。</summary>
    public static string SchemeName(string guidText) =>
        Guid.TryParse(guidText, out Guid guid) && s_schemeNames.TryGetValue(guid, out string? name) ? name : guidText;

    /// <summary>以中文描述事件內容(供報告/時間軸顯示)。</summary>
    public static string Describe(in SystemPowerEventInfo e)
    {
        static string Ms(long? hundredNs) => hundredNs is { } v ? $"{v / 10000.0:0.###} ms" : "?";
        static string Celsius(long? deciKelvin) => deciKelvin is { } v and > 0 ? $"{v / 10.0 - 273.15:F1}°C" : "?";
        string zone = e.GetString("ThermalZoneDeviceInstance");
        return e.Kind switch
        {
            SystemPowerEventKind.SleepEnter => $"系統進入睡眠(S{e.GetInt64("TargetState")})",
            SystemPowerEventKind.SleepResume => $"系統從睡眠(S{e.GetInt64("WakeFromState") ?? e.GetInt64("EffectiveState")})恢復",
            SystemPowerEventKind.AwayModeEnter => "系統進入離開模式",
            SystemPowerEventKind.ModernStandbyEnter => $"進入新式待命(Reason={e.GetInt64("Reason")})",
            SystemPowerEventKind.ModernStandbyExit => e.GetInt64("DurationInUs") is { } dur and > 0
                ? $"結束新式待命:持續 {dur / 1e6:F1} 秒,DRIPS {100.0 * (e.GetInt64("DripsResidencyInUs") ?? 0) / dur:F0}%"
                : "結束新式待命",
            SystemPowerEventKind.PowerActionRequested => $"{e.GetString("ApiCallerName")} 呼叫 API 要求變更系統電源狀態",
            SystemPowerEventKind.SystemSessionSwitch => $"系統工作階段切換(Reason={e.GetInt64("Reason")})",
            SystemPowerEventKind.StandbyConnectivityChange => $"待命連線狀態={e.GetInt64("State")}(Reason={e.GetInt64("Reason")})",
            SystemPowerEventKind.PowerSourceChange =>
                (e.GetInt64("AcOnline") == 1 ? "切換到 AC 電源" : "切換到電池") +
                (e.GetInt64("FullChargeCapacity") is { } full and > 0
                    ? $"(電量 {100.0 * (e.GetInt64("RemainingCapacity") ?? 0) / full:F0}%)"
                    : string.Empty),
            SystemPowerEventKind.PowerSchemeChanged =>
                $"{Path.GetFileName(e.GetString("ProcessPath"))}(PID {e.GetInt64("ProcessPid")})將電源計畫「{SchemeName(e.GetString("OldSchemeGuid"))}」→「{SchemeName(e.GetString("NewSchemeGuid"))}」",
            SystemPowerEventKind.PowerModeOverlayChanged =>
                $"{Path.GetFileName(e.GetString("ProcessPath"))}(PID {e.GetInt64("ProcessPid")})將電源模式「{SchemeName(e.GetString("OldSchemeGuid"))}」→「{SchemeName(e.GetString("NewSchemeGuid"))}」",
            SystemPowerEventKind.PowerSettingsReapplied => "重新套用電源設定",
            SystemPowerEventKind.ThermalCoolingModeChange => $"熱區 {zone} 散熱模式改為 {e.GetString("CoolingMode")}",
            SystemPowerEventKind.ThermalPassiveCooling =>
                $"熱區 {zone} 被動散熱(CPU 降頻)狀態={e.GetString("PassiveCoolingState")},溫度 {Celsius(e.GetInt64("_TMP"))} / 被動門檻 {Celsius(e.GetInt64("_PSV"))}",
            SystemPowerEventKind.ThermalActiveCooling =>
                $"熱區 {zone} 主動散熱(風扇)狀態={e.GetString("ActiveCoolingState")},溫度 {Celsius(e.GetInt64("_TMP"))}",
            SystemPowerEventKind.AcpiThermalTripPointChange =>
                $"熱區 {zone} 警戒點變更:溫度 {Celsius(e.GetInt64("_TMP"))},被動 {Celsius(e.GetInt64("_PSV"))},臨界 {Celsius(e.GetInt64("_CRT"))}",
            SystemPowerEventKind.AcpiCoolingDevicePower =>
                $"散熱裝置 {FirstNonEmpty(e.GetString("FanDeviceInstance"), e.GetString("DeviceInstance"))} 電源={e.GetString("PowerState")}",
            SystemPowerEventKind.AcpiDevicePassiveCooling => $"裝置 {e.GetString("DeviceInstance")} 被動散熱節流 {e.GetInt64("Throttle")}%",
            SystemPowerEventKind.AcpiDeviceCoolingRundown =>
                $"散熱裝置 {e.GetString("DeviceInstance")} 電源={e.GetInt64("PowerState")},節流 {e.GetInt64("Throttle")}%",
            SystemPowerEventKind.AcpiDeviceReset => $"ACPI 裝置 {e.GetString("DeviceBiosName")} 重設(Status=0x{e.GetInt64("Status") ?? 0:X})",
            SystemPowerEventKind.ExternalProcessorThrottle =>
                $"CPU {e.GetInt64("ProcessorId")} 被核心電源管理員以外的機制節流(ThrottleMSR=0x{e.GetInt64("ThrottleMSR") ?? 0:X},{e.GetInt64("ElapsedTime")})",
            SystemPowerEventKind.FirmwareFrequencyCap =>
                $"CPU {(e.GetInt64("Number") ?? e.GetInt64("Processor"))} 速度受韌體限制 {e.GetInt64("CapDurationInSeconds")} 秒(PPC 變更 {e.GetInt64("PpcChanges")}、TPC 變更 {e.GetInt64("TpcChanges")})",
            SystemPowerEventKind.ProcessorPerfStatesDegraded => "處理器效能狀態控制在降級狀態運作",
            SystemPowerEventKind.TimerResolutionChanged => $"系統計時器解析度變為 {Ms(e.GetInt64("NewResolution"))}",
            SystemPowerEventKind.TimerResolutionRundown =>
                $"目前計時器解析度 {Ms(e.GetInt64("CurrentPeriod"))}(可用 {Ms(e.GetInt64("MinimumPeriod"))}–{Ms(e.GetInt64("MaximumPeriod"))})",
            SystemPowerEventKind.TimerResolutionRequestRundown =>
                $"{FirstNonEmpty(e.GetString("AppName"), "?")}(PID {e.GetInt64("Pid")})要求計時器解析度 {Ms(e.GetInt64("RequestedPeriod"))}" +
                (e.GetInt64("RequestIgnored") == 1 ? "(已忽略)" : string.Empty),
            SystemPowerEventKind.KernelTimerResolutionRequest => $"核心要求計時器解析度 {Ms(e.GetInt64("RequestedResolution"))}",
            SystemPowerEventKind.IdleResiliencyStart => $"Idle resiliency 開始(時脈週期 {Ms(e.GetInt64("RequestedResolution"))})",
            SystemPowerEventKind.IdleResiliencyEnd => "Idle resiliency 結束",
            _ => e.Kind.ToString(),
        };

        static string FirstNonEmpty(string a, string b) => string.IsNullOrEmpty(a) ? b : a;
    }
}

/// <summary>
/// 對應 Power Meter Polling 提供者 Event ID 2(EnergyMeterRundown):能源計量通道(rail)的中繼資料,
/// 包含穩定的 MeterId(可作為與 Event ID 4 <see cref="PowerMeterPollingEventInfo_4"/> 對應的 join key)、
/// 預設輪詢週期,以及通道名稱(例如 SYSTEM_PVBAT、CPU_VCCSA_1)。
/// </summary>
public readonly record struct PowerMeterPollingEventInfo_2
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public ulong MeterId { get; init; }
    public ulong DefaultSamplingPeriodInMs { get; init; }
    /// <summary>UTF-16 字元數,含 NUL 結尾字元。</summary>
    public uint ChannelNameLength { get; init; }
    public string ChannelName { get; init; }
}

public readonly record struct PowerMeterPollingEventInfo_4
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public ulong MeterId { get; init; }
    public ulong AbsoluteEnergy { get; init; }
    public ulong AbsoluteTime { get; init; }
}

public readonly record struct PowerMeterPollingEventInfo_3
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public ulong MeterId { get; init; }
    public ulong Value { get; init; }
}

public enum KernelAcpiEventId : ushort
{
    TemperatureNotification = 3,
    AmlMethodTrace = 7,
    TemperatureChange = 11,
    FrequentAmlMethod = 23,
}

public readonly record struct KernelAcpiEventInfo_FrequentAmlMethod
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public ushort AmlMethodNameLength { get; init; }
    public string AmlMethodName { get; init; }
    public UInt64 Frequency { get; init; }
}

public readonly record struct KernelAcpiEventInfo_AmlMethodTrace
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public ushort AmlMethodNameLength { get; init; }
    public string AmlMethodName { get; init; }
    public ushort AmlMethodState { get; init; }
    public UInt64 AmlElapsedTime { get; init; }
}

public readonly record struct KernelAcpiEventInfo_TemperatureNotification
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public ushort ThermalZoneDeviceInstanceLength { get; init; }
    public string ThermalZoneDeviceInstance { get; init; }
    public uint _TMP { get; init; }
    public uint _PSV { get; init; }
    public uint _AC0 { get; init; }
    public uint _AC1 { get; init; }
    public uint _AC2 { get; init; }
    public uint _AC3 { get; init; }
    public uint _AC4 { get; init; }
    public uint _AC5 { get; init; }
    public uint _AC6 { get; init; }
    public uint _AC7 { get; init; }
    public uint _AC8 { get; init; }
    public uint _AC9 { get; init; }
    public uint _HOT { get; init; }
    public uint _CRT { get; init; }
}

public readonly record struct KernelAcpiEventInfo_TemperatureChange
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public ushort ThermalZoneDeviceInstanceLength { get; init; }
    public string ThermalZoneDeviceInstance { get; init; }
    public uint Temperature { get; init; }
}

public sealed class KernelPowerEventInfo
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
}

public readonly record struct KernelPowerEventInfo_63
{
    public DateTime Timestamp { get; init; }
    public ushort EventId { get; init; }
    public byte Version { get; init; }
    public byte Opcode { get; init; }
    public uint ProcessId { get; init; }
    public uint ThreadId { get; init; }
    public uint RequestedResolution { get; init; }
    public uint Pid { get; init; }
    public ushort AppNameLength { get; init; }
    public string AppName { get; init; }
    public uint SubProcessTag { get; init; }
    public bool RequestIgnored { get; init; }
}

public readonly record struct EnergyEstimationEngineEventInfo_37
{
    public required DateTime Timestamp { get; init; }
    public byte ProcessorNumber { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public required uint ProcessId { get; init; }
    public required uint ThreadId { get; init; }
    public string AppName { get; init; }
    public ushort UserId { get; init; }
    public ulong CpuEnergy { get; init; }
    public ulong GpuEnergy { get; init; }
    public ulong DisplayEnergy { get; init; }
    public ulong DiskEnergy { get; init; }
    public ulong NetworkEnergy { get; init; }
    public ulong MbbEnergy { get; init; }

    public ulong LossEnergy { get; init; }
    public ulong OtherEnergy { get; init; }
    public ulong EmiEnergy { get; init; }
    public uint TimeInMSec { get; init; }
    public ulong NpuEnergy { get; init; }

    /// <summary>保留供系統內部使用的能耗欄位,目前無公開定義,分析時建議忽略。</summary>
    public ulong ForInternalUse { get; init; }

    /// <summary>
    /// 位元旗標(map=mapDeviceState,已用本機 TdhGetEventMapInformation 對 eeprov.dll manifest 驗證無誤):
    /// 0x1=DC(使用電池)、0x2=MonitorOn(螢幕開啟)、
    /// 0x4=EnergySaver(省電模式)、0x8=LPE(深度低電力狀態)、0x10=Foreground(前景)、0x80=Container。
    /// </summary>
    public uint RecordFlags { get; init; }

    /// <summary>
    /// 位元旗標(map=mapRecordMeasured),標示本筆記錄中哪些能耗分量是「硬體實測」而非估算。
    /// 已用本機 TdhGetEventMapInformation 對 eeprov.dll manifest 驗證,mapRecordMeasured 實際共 12 個位元:
    /// 0x1=Metadata、0x2=MetadataExt、0x4=Loss、0x8=CPU、0x10=SOC、0x20=Display、
    /// 0x40=Disk、0x80=Network、0x100=MBB、0x200=Other、0x400=Internal、0x800=EMI。
    /// </summary>
    public uint RecordMeasured { get; init; }

    /// <summary>
    /// 應用程式互動狀態(map=mapAppInteractivityState,已用本機 TdhGetEventMapInformation 驗證無誤):
    /// 0=NotUnique、1=Minimized、2=Visible、3=Focus。
    /// </summary>
    public uint InteractivityState { get; init; }

    /// <summary>本次能耗記錄是否已提交/認可(非 0 表示已提交)。</summary>
    public uint Committed { get; init; }

    /// <summary>本行程「代表其他行程執行工作」(Work-On-Behalf-Of)所產生的 CPU 能耗(單位:mJ)。</summary>
    public ulong WorkOnBehalfCPUEnergy { get; init; }

    /// <summary>由其他行程轉嫁歸屬到本行程的 CPU 能耗(單位:mJ)。</summary>
    public ulong AttributedCPUEnergy { get; init; }
}

/// <summary>
/// 對應 Event ID 33 (QueryStats):記錄本次能源估算查詢週期的觸發原因與裝置狀態快照(AC/DC、螢幕開關、省電模式等),
/// 是解讀 Event 37 能耗數值不可或缺的情境資料。
/// </summary>
public readonly record struct EnergyEstimationEngineEventInfo_33
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public uint SruWorkItemType { get; init; }
    public uint ProviderState { get; init; }
    public uint DeviceState { get; init; }
}

/// <summary>
/// 對應 Event ID 14 (QueryStatsCpuPowerInfo):每顆邏輯 CPU 在本次查詢間隔的原始能耗量測值(估算前的硬體輸入資料)。
/// </summary>
public readonly record struct EnergyEstimationEngineEventInfo_14
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public uint CpuId { get; init; }
    public byte CurrentFrequency { get; init; }
    public byte LastBusyFrequency { get; init; }
    public ulong Energy { get; init; }
}

public readonly record struct EnergyEstimationEngineEventInfo_18
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }
    public uint Component { get; init; }
    public ulong EnergyDelta { get; init; }
}

/// <summary>
/// 對應 Event ID 35 (StandbyDripsTime):每次 Modern Standby(連線待機)週期結束時回報的待機品質計數器,
/// 單位為 100ns tick(QPC 時間刻度)。Last/Curr 為上次與本次的累計總量,Delta 為本次週期的差值,
/// 可用來計算「DRIPS 深度閒置佔比」與「待機期間被喚醒(Activation)佔比」,是診斷待機耗電的關鍵資料。
/// </summary>
public readonly record struct EnergyEstimationEngineEventInfo_35
{
    public required DateTime Timestamp { get; init; }
    public required ushort EventId { get; init; }
    public required byte Version { get; init; }
    public required byte Opcode { get; init; }

    /// <summary>上次回報時的 Modern Standby 累計總時間。</summary>
    public ulong LastStandbyTotal { get; init; }
    /// <summary>本次回報時的 Modern Standby 累計總時間。</summary>
    public ulong CurrStandbyTotal { get; init; }
    /// <summary>本次待機週期的 Standby 總時間差值(Curr - Last)。</summary>
    public ulong DeltaStandbyTotal { get; init; }

    /// <summary>上次回報時進入 DRIPS(SoC 最深層閒置狀態)的累計總時間。</summary>
    public ulong LastDripsTotal { get; init; }
    /// <summary>本次回報時進入 DRIPS 的累計總時間。</summary>
    public ulong CurrDripsTotal { get; init; }
    /// <summary>本次待機週期的 DRIPS 總時間差值,DeltaDripsTotal / DeltaStandbyTotal 即為深度閒置佔比。</summary>
    public ulong DeltaDripsTotal { get; init; }

    /// <summary>上次回報時待機期間被喚醒(Activation)的累計總時間。</summary>
    public ulong LastActivationTotal { get; init; }
    /// <summary>本次回報時待機期間被喚醒的累計總時間。</summary>
    public ulong CurrActivationTotal { get; init; }
    /// <summary>本次待機週期被喚醒的總時間差值,數值越高代表待機時越常被喚醒、越耗電。</summary>
    public ulong DeltaActivationTotal { get; init; }
}

public sealed partial class EtlFileReader
{
    unsafe partial void HookPowerProviders(DateTime timestamp, EVENT_RECORD* record, CachedSchema cache)
    {
        if (record->EventHeader.ProviderId == ReaderProviderIds.EnergyEstimationEngine)
            DispatchEnergyEstimation(timestamp, record, cache);
        else if (record->EventHeader.ProviderId == PowerProviderIds.KernelAcpi)
            DispatchKernelAcpi(timestamp, record, cache);
        else if (record->EventHeader.ProviderId == PowerProviderIds.KernelPower)
            DispatchKernelPower(timestamp, record, cache);
        else if (record->EventHeader.ProviderId == ReaderProviderIds.PowerMeterPolling)
            DispatchPowerMeter(timestamp, record, cache);
    }

    private unsafe void DispatchEnergyEstimation(DateTime timestamp, EVENT_RECORD* record, CachedSchema cache)
    {
        switch (record->EventHeader.EventDescriptor.Id)
        {
            case 14:
                if (EnergyEstimationEngine_14 is not null && ParseEnergyEstimationEnginePayload_14(timestamp, record, cache) is { } e14) EnergyEstimationEngine_14.Invoke(in e14);
                break;
            case 18:
                if (EnergyEstimationEngine_18 is not null && ParseEnergyEstimationEnginePayload_18(timestamp, record, cache) is { } e18) EnergyEstimationEngine_18.Invoke(in e18);
                break;
            case 33:
                if (EnergyEstimationEngine_33 is not null && ParseEnergyEstimationEnginePayload_33(timestamp, record, cache) is { } e33) EnergyEstimationEngine_33.Invoke(in e33);
                break;
            case 35:
                if (EnergyEstimationEngine_35 is not null && ParseEnergyEstimationEnginePayload_35(timestamp, record, cache) is { } e35) EnergyEstimationEngine_35.Invoke(in e35);
                break;
            case 37:
                if (EnergyEstimationEngine_37 is not null && ParseEnergyEstimationEnginePayload_37(timestamp, record, cache) is { } e37) EnergyEstimationEngine_37.Invoke(in e37);
                break;
        }
    }

    private unsafe void DispatchKernelAcpi(DateTime timestamp, EVENT_RECORD* record, CachedSchema cache)
    {
        switch ((KernelAcpiEventId)record->EventHeader.EventDescriptor.Id)
        {
            case KernelAcpiEventId.TemperatureNotification:
                if (KernelAcpiTemperatureNotification is not null && ProcessKernelAcpiTemperatureNotificationEvent(timestamp, record, cache) is { } notification) KernelAcpiTemperatureNotification(in notification);
                break;
            case KernelAcpiEventId.AmlMethodTrace:
                if (KernelAcpiAmlMethodTrace is not null && ProcessKernelAcpiAmlMethodTraceEvent(timestamp, record, cache) is { } trace) KernelAcpiAmlMethodTrace(in trace);
                break;
            case KernelAcpiEventId.TemperatureChange:
                if (KernelAcpiTemperatureChange is not null && ProcessKernelAcpiTemperatureChangeEvent(timestamp, record, cache) is { } change) KernelAcpiTemperatureChange(in change);
                break;
            case KernelAcpiEventId.FrequentAmlMethod:
                if (KernelAcpiFrequentAmlMethod is not null && ProcessKernelAcpiFrequentAmlMethodEvent(timestamp, record, cache) is { } frequent) KernelAcpiFrequentAmlMethod(in frequent);
                break;
            default:
                var strb = new StringBuilder();
                strb.Append($"acpi {record->EventHeader.EventDescriptor.Id} ");
                foreach (var oo in cache.Properties)
                    strb.Append($"{oo.Key}:{oo.Value.InType} ");
                strb.AppendLine();
                System.Diagnostics.Trace.WriteLine(strb.ToString());
                break;
        }
    }

    private unsafe void DispatchKernelPower(DateTime timestamp, EVENT_RECORD* record, CachedSchema cache)
    {
        if (record->EventHeader.EventDescriptor.Id == 63 && KernelPower_63 is not null &&
            ProcessKernelPowerEvent_63(timestamp, record, cache) is { } power)
            KernelPower_63(in power);
    }

    private unsafe void DispatchPowerMeter(DateTime timestamp, EVENT_RECORD* record, CachedSchema cache)
    {
        switch (record->EventHeader.EventDescriptor.Id)
        {
            case 2:
                if (PowerMeterPollingEventInfo_2 is not null && ProcessPowerMeterPollingEvent_2(timestamp, record, cache) is { } e2) PowerMeterPollingEventInfo_2(in e2);
                break;
            case 3:
                if (PowerMeterPollingEventInfo_3 is not null && ProcessPowerMeterPollingEvent_3(timestamp, record, cache) is { } e3) PowerMeterPollingEventInfo_3(in e3);
                break;
            case 4:
                if (PowerMeterPollingEventInfo_4 is not null && ProcessPowerMeterPollingEvent_4(timestamp, record, cache) is { } e4) PowerMeterPollingEventInfo_4(in e4);
                break;
            default:
                var strb = new StringBuilder();
                strb.Append($"pmt {record->EventHeader.EventDescriptor.Id} ");
                foreach (var oo in cache.Properties)
                    strb.Append($"{oo.Key}:{oo.Value.InType} ");
                strb.AppendLine();
                System.Diagnostics.Trace.WriteLine(strb.ToString());
                break;
        }
    }

    private unsafe EnergyEstimationEngineEventInfo_37? ParseEnergyEstimationEnginePayload_37(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr == null) return null;
        uint processId = eventRecordPtr->EventHeader.ProcessId;

        var e3 = new EnergyEstimationEngineEventInfo_37
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = processId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            AppName = GetRawPropertyString(eventRecordPtr, "AppName", cache, ""),
            CpuEnergy = GetRawProperty<ulong>(eventRecordPtr, "CpuEnergy", cache),
            GpuEnergy = GetRawPropertyAny<ulong>(eventRecordPtr, cache, 0, "GpuEnergy", "SocEnergy"),
            DiskEnergy = GetRawProperty<ulong>(eventRecordPtr, "DiskEnergy", cache),
            DisplayEnergy = GetRawProperty<ulong>(eventRecordPtr, "DisplayEnergy", cache),
            NetworkEnergy = GetRawProperty<ulong>(eventRecordPtr, "NetworkEnergy", cache),
            MbbEnergy = GetRawProperty<ulong>(eventRecordPtr, "MbbEnergy", cache),
            LossEnergy = GetRawProperty<ulong>(eventRecordPtr, "LossEnergy", cache),
            NpuEnergy = GetRawProperty<ulong>(eventRecordPtr, "NpuEnergy", cache),
            EmiEnergy = GetRawProperty<ulong>(eventRecordPtr, "EmiEnergy", cache),
            OtherEnergy = GetRawProperty<ulong>(eventRecordPtr, "OtherEnergy", cache),
            TimeInMSec = GetRawProperty<uint>(eventRecordPtr, "TimeInMSec", cache),
            UserId = GetRawProperty<ushort>(eventRecordPtr, "UserId", cache),
            ForInternalUse = GetRawProperty<ulong>(eventRecordPtr, "ForInternalUse", cache),
            RecordFlags = GetRawProperty<uint>(eventRecordPtr, "RecordFlags", cache),
            RecordMeasured = GetRawProperty<uint>(eventRecordPtr, "RecordMeasured", cache),
            InteractivityState = GetRawProperty<uint>(eventRecordPtr, "InteractivityState", cache),
            Committed = GetRawProperty<uint>(eventRecordPtr, "Committed", cache),
            WorkOnBehalfCPUEnergy = GetRawProperty<ulong>(eventRecordPtr, "WorkOnBehalfCPUEnergy", cache),
            AttributedCPUEnergy = GetRawProperty<ulong>(eventRecordPtr, "AttributedCPUEnergy", cache),
        };

        return e3;
    }

    private unsafe EnergyEstimationEngineEventInfo_33? ParseEnergyEstimationEnginePayload_33(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr == null) return null;
        return new EnergyEstimationEngineEventInfo_33
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            SruWorkItemType = GetRawProperty<uint>(eventRecordPtr, "SruWorkItemType", cache),
            ProviderState = GetRawProperty<uint>(eventRecordPtr, "ProviderState", cache),
            DeviceState = GetRawProperty<uint>(eventRecordPtr, "DeviceState", cache),
        };
    }

    private unsafe EnergyEstimationEngineEventInfo_14? ParseEnergyEstimationEnginePayload_14(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr == null) return null;
        return new EnergyEstimationEngineEventInfo_14
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            CpuId = GetRawProperty<uint>(eventRecordPtr, "CpuId", cache),
            CurrentFrequency = GetRawProperty<byte>(eventRecordPtr, "CurrentFrequency", cache),
            LastBusyFrequency = GetRawProperty<byte>(eventRecordPtr, "LastBusyFrequency", cache),
            Energy = GetRawProperty<ulong>(eventRecordPtr, "Energy", cache),
        };
    }

    private unsafe EnergyEstimationEngineEventInfo_18? ParseEnergyEstimationEnginePayload_18(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr == null) return null;
        return new EnergyEstimationEngineEventInfo_18
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            Component = GetRawProperty<uint>(eventRecordPtr, "Component", cache),
            EnergyDelta = GetRawProperty<ulong>(eventRecordPtr, "EnergyDelta", cache),
        };
    }

    private unsafe EnergyEstimationEngineEventInfo_35? ParseEnergyEstimationEnginePayload_35(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr == null) return null;
        return new EnergyEstimationEngineEventInfo_35
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            LastStandbyTotal = GetRawProperty<ulong>(eventRecordPtr, "LastStandbyTotal", cache),
            CurrStandbyTotal = GetRawProperty<ulong>(eventRecordPtr, "CurrStandbyTotal", cache),
            DeltaStandbyTotal = GetRawProperty<ulong>(eventRecordPtr, "DeltaStandbyTotal", cache),
            LastDripsTotal = GetRawProperty<ulong>(eventRecordPtr, "LastDripsTotal", cache),
            CurrDripsTotal = GetRawProperty<ulong>(eventRecordPtr, "CurrDripsTotal", cache),
            DeltaDripsTotal = GetRawProperty<ulong>(eventRecordPtr, "DeltaDripsTotal", cache),
            LastActivationTotal = GetRawProperty<ulong>(eventRecordPtr, "LastActivationTotal", cache),
            CurrActivationTotal = GetRawProperty<ulong>(eventRecordPtr, "CurrActivationTotal", cache),
            DeltaActivationTotal = GetRawProperty<ulong>(eventRecordPtr, "DeltaActivationTotal", cache),
        };
    }

    private unsafe KernelAcpiEventInfo_TemperatureNotification? ProcessKernelAcpiTemperatureNotificationEvent(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr is null) return null;
        return new KernelAcpiEventInfo_TemperatureNotification
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            ThermalZoneDeviceInstanceLength = GetRawProperty<ushort>(eventRecordPtr, "ThermalZoneDeviceInstanceLength", schema),
            ThermalZoneDeviceInstance = GetRawPropertyString(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification.ThermalZoneDeviceInstance), schema),
            _TMP = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._TMP), schema),
            _PSV = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._PSV), schema),
            _AC0 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC0), schema),
            _AC1 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC1), schema),
            _AC2 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC2), schema),
            _AC3 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC3), schema),
            _AC4 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC4), schema),
            _AC5 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC5), schema),
            _AC6 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC6), schema),
            _AC7 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC7), schema),
            _AC8 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC8), schema),
            _AC9 = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._AC9), schema),
            _HOT = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._HOT), schema),
            _CRT = GetRawProperty<uint>(eventRecordPtr, nameof(KernelAcpiEventInfo_TemperatureNotification._CRT), schema),
        };
    }

    private unsafe KernelAcpiEventInfo_AmlMethodTrace? ProcessKernelAcpiAmlMethodTraceEvent(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr is null) return null;
        return new KernelAcpiEventInfo_AmlMethodTrace
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            AmlMethodNameLength = GetRawProperty<ushort>(eventRecordPtr, "AmlMethodNameLength", schema),
            AmlMethodName = GetRawPropertyString(eventRecordPtr, "AmlMethodName", schema),
            AmlMethodState = GetRawProperty<ushort>(eventRecordPtr, "AmlMethodState", schema),
            AmlElapsedTime = GetRawProperty<ulong>(eventRecordPtr, "AmlElapsedTime", schema),
        };
    }

    private unsafe KernelAcpiEventInfo_TemperatureChange? ProcessKernelAcpiTemperatureChangeEvent(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;
        return new KernelAcpiEventInfo_TemperatureChange
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            ThermalZoneDeviceInstanceLength = GetRawProperty<ushort>(eventRecordPtr, "ThermalZoneDeviceInstanceLength", schema),
            ThermalZoneDeviceInstance = GetRawPropertyString(eventRecordPtr, "ThermalZoneDeviceInstance", schema),
            Temperature = GetRawProperty<uint>(eventRecordPtr, "Temperature", schema),

        };
    }

    private unsafe KernelAcpiEventInfo_FrequentAmlMethod? ProcessKernelAcpiFrequentAmlMethodEvent(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema schema)
    {
        if (eventRecordPtr == null) return null;
        return new KernelAcpiEventInfo_FrequentAmlMethod
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            ProcessId = eventRecordPtr->EventHeader.ProcessId,
            ThreadId = eventRecordPtr->EventHeader.ThreadId,
            AmlMethodNameLength = GetRawProperty<ushort>(eventRecordPtr, "AmlMethodNameLength", schema),
            AmlMethodName = GetRawPropertyString(eventRecordPtr, "AmlMethodName", schema),
            Frequency = GetRawProperty<ulong>(eventRecordPtr, "Frequency", schema),
        };
    }

    private unsafe KernelPowerEventInfo_63? ProcessKernelPowerEvent_63(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr is null) return null;
        return new KernelPowerEventInfo_63
        {
            Timestamp = timestamp,
            RequestedResolution = GetRawProperty<uint>(eventRecordPtr, "RequestedResolution", cache),
            Pid = GetRawProperty<uint>(eventRecordPtr, "Pid", cache),
            AppNameLength = GetRawProperty<ushort>(eventRecordPtr, "AppNameLength", cache),
            AppName = GetRawPropertyString(eventRecordPtr, "AppName", cache),
            SubProcessTag = GetRawProperty<uint>(eventRecordPtr, "SubProcessTag", cache),
            RequestIgnored = GetRawProperty<bool>(eventRecordPtr, "RequestIgnored", cache),
        };
    }

    private unsafe PowerMeterPollingEventInfo_2? ProcessPowerMeterPollingEvent_2(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr is null) return null;
        return new PowerMeterPollingEventInfo_2
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            MeterId = GetRawPointerProperty(eventRecordPtr, "MeterId", cache),
            DefaultSamplingPeriodInMs = GetRawProperty<ulong>(eventRecordPtr, "DefaultSamplingPeriodInMs", cache),
            ChannelNameLength = GetRawProperty<uint>(eventRecordPtr, "ChannelNameLength", cache),
            ChannelName = GetRawPropertyString(eventRecordPtr, "ChannelName", cache),
        };
    }

    private unsafe PowerMeterPollingEventInfo_4? ProcessPowerMeterPollingEvent_4(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr is null) return null;
        return new PowerMeterPollingEventInfo_4
        {
            Timestamp = timestamp,
            ProcessorNumber = eventRecordPtr->BufferContext.ProcessorNumber,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            MeterId = GetRawPointerProperty(eventRecordPtr, "MeterId", cache),
            AbsoluteEnergy = GetRawProperty<ulong>(eventRecordPtr, "AbsoluteEnergy", cache),
            AbsoluteTime = GetRawProperty<ulong>(eventRecordPtr, "AbsoluteTime", cache),
        };
    }

    private unsafe PowerMeterPollingEventInfo_3? ProcessPowerMeterPollingEvent_3(DateTime timestamp, EVENT_RECORD* eventRecordPtr, CachedSchema cache)
    {
        if (eventRecordPtr is null) return null;
        return new PowerMeterPollingEventInfo_3
        {
            Timestamp = timestamp,
            EventId = eventRecordPtr->EventHeader.EventDescriptor.Id,
            Version = eventRecordPtr->EventHeader.EventDescriptor.Version,
            Opcode = eventRecordPtr->EventHeader.EventDescriptor.Opcode,
            MeterId = GetRawPointerProperty(eventRecordPtr, "MeterId", cache),
            Value = GetRawProperty<uint>(eventRecordPtr, "Value", cache),
        };
    }
}

/// <summary>Kernel Processor Power Event 19 的 idle accounting 摘要；目前僅解析時間統計所需的欄位。</summary>
public sealed record ProcessorIdleAccountingEventInfo(
    DateTime Timestamp, byte Version, ushort Group, byte Number, uint ResetCount,
    ulong StartTime, ulong[] StateTimes)
{
    /// <summary>解析 Event 19 version 0–2；不支援的版本或無效資料回傳 false。</summary>
    public static bool TryParse(DateTime timestamp, byte version, ReadOnlySpan<byte> payload,
        [NotNullWhen(true)] out ProcessorIdleAccountingEventInfo? result)
    {
        const int headerSize = 24;
        const int stateSize = 416;
        const int selectionAccountingSize = 80;
        result = null;
        if (version > 2 || payload.Length < headerSize) return false;

        uint count = BinaryPrimitives.ReadUInt32LittleEndian(payload);
        if (count is 0 or > 256) return false;
        int stateCount = (int)count;
        int offset = headerSize + stateCount * stateSize;
        int tailSize = version == 0 ? 3 : version == 1 ? 11 : 15;
        if (payload.Length < offset + tailSize) return false;
        if (version == 2)
        {
            uint selectionCount = BinaryPrimitives.ReadUInt32LittleEndian(payload[(offset + 11)..]);
            if (selectionCount > 1024) return false;
            tailSize += (int)selectionCount * selectionAccountingSize;
        }
        if (payload.Length != offset + tailSize) return false;

        ulong[] stateTimes = new ulong[stateCount];
        for (int i = 0; i < stateCount; i++)
            stateTimes[i] = BinaryPrimitives.ReadUInt64LittleEndian(payload[(headerSize + i * stateSize)..]);

        result = new ProcessorIdleAccountingEventInfo(timestamp, version,
            BinaryPrimitives.ReadUInt16LittleEndian(payload[offset..]), payload[offset + 2],
            BinaryPrimitives.ReadUInt32LittleEndian(payload[8..]),
            BinaryPrimitives.ReadUInt64LittleEndian(payload[16..]), stateTimes);
        return true;
    }
}

/// <summary>無法解析的 Kernel Processor Power Event 19 中繼資料。</summary>
public readonly record struct ProcessorIdleAccountingDecodeFailure(DateTime Timestamp, byte Version);

public sealed partial class EtlFileReader
{
    public delegate void ProcessorIdleAccountingEventHandler(ProcessorIdleAccountingEventInfo data);
    public event ProcessorIdleAccountingEventHandler? ProcessorIdleAccounting;

    public delegate void ProcessorIdleAccountingDecodeFailureHandler(in ProcessorIdleAccountingDecodeFailure data);
    public event ProcessorIdleAccountingDecodeFailureHandler? ProcessorIdleAccountingDecodeFailed;

    private unsafe void DispatchProcessorIdleAccounting(DateTime timestamp, EVENT_RECORD* eventRecordPtr)
    {
        if (ProcessorIdleAccounting is null && ProcessorIdleAccountingDecodeFailed is null) return;
        byte version = eventRecordPtr->EventHeader.EventDescriptor.Version;
        ReadOnlySpan<byte> payload = eventRecordPtr->UserData == 0
            ? default
            : new ReadOnlySpan<byte>((void*)eventRecordPtr->UserData, eventRecordPtr->UserDataLength);
        if (ProcessorIdleAccountingEventInfo.TryParse(timestamp, version, payload, out var info))
        {
            ProcessorIdleAccounting?.Invoke(info);
        }
        else if (ProcessorIdleAccountingDecodeFailed is not null)
        {
            var failure = new ProcessorIdleAccountingDecodeFailure(timestamp, version);
            ProcessorIdleAccountingDecodeFailed(in failure);
        }
    }
}
