namespace QSoft.ETW;

/// <summary>處理常式位址的符號解析狀態。</summary>
public enum HandlerSymbolResolutionStatus
{
    /// <summary>呼叫端未要求載入符號；Address、ModuleName 與 RVA 仍可使用。</summary>
    NotRequested,
    /// <summary>無法由 Image Load/Rundown 資料找到包含該位址的模組。</summary>
    ModuleNotMapped,
    /// <summary>找得到 ETL 內的模組紀錄，但本機找不到對應的映像檔。</summary>
    ImageFileNotFound,
    /// <summary>找到同名映像，但其 PE timestamp/checksum/size 與 ETL 記錄不符。</summary>
    ImageIdentityMismatch,
    /// <summary>映像存在，但無法讀取或驗證其 PE 標頭。</summary>
    ImageReadFailed,
    /// <summary>DbgHelp 無法載入映像或其符號。</summary>
    ModuleLoadFailed,
    /// <summary>DbgHelp 已載入模組，但找不到包含該位址的符號。</summary>
    SymbolNotFound,
    /// <summary>已成功解析符號。</summary>
    Resolved,
    /// <summary>ETL 提供了 PDB GUID/Age，但在指定的 symbol path 找不到相符的 PDB。</summary>
    PdbFileNotFound,
}

/// <summary>
/// DPC/ISR 處理常式的單一可符號化 frame，語意對應 TraceProcessor 的 HandlerStackFrame。
/// 這不是完整呼叫堆疊；Address 直接來自 PerfInfo DPC/ISR payload 的 Routine 欄位。
/// </summary>
public sealed record HandlerStackFrameInfo(
    ulong Address,
    string ModuleName,
    ulong? RelativeVirtualAddress,
    string? SymbolName,
    ulong? SymbolDisplacement,
    HandlerSymbolResolutionStatus SymbolResolutionStatus,
    int? NativeErrorCode);

public sealed class ProcessRecord
{
    public required uint ProcessId { get; init; }
    public uint ParentProcessId { get; init; }
    public uint SessionId { get; init; }
    public ulong ObjectAddress { get; init; }
    public ulong DirectoryTableBase { get; init; }
    public uint Flags { get; init; }
    public int? ExitCode { get; set; }
    public string UserSid { get; init; } = string.Empty;
    public string PackageFullName { get; init; } = string.Empty;
    public string ApplicationId { get; init; } = string.Empty;
    public ProcessRecord? Parent { get; internal set; }

    /// <summary>
    /// 程序建立時間。僅在追蹤期間內觀察到真正的 Start(而非 DCStart/rundown)時才會有值；
    /// 若此程序是透過 DCStart(追蹤開始前就已存在，只是被 rundown 掃描到)才第一次被觀察到，則維持 null。
    /// 對應 TraceProcessor 的 IProcess.CreateTime 語意，比照 <see cref="ThreadRecord.CreateTime"/> 已驗證過的作法
    /// (原本是 non-nullable DateTime、且未區分 DCStart，一律填入觀察到的時間戳記，與 TraceProcessor 不符，已修正)。
    /// </summary>
    public DateTime? StartTime { get; init; }

    /// <summary>
    /// 程序結束時間(僅真正的 Stop，opcode 2)。追蹤結束時仍未收到 Stop 者(程序仍存活)維持 null——
    /// 比照 <see cref="ThreadRecord.ExitTime"/> 已實測驗證的作法：ProcessDCStop(opcode 4)是追蹤結束當下的
    /// rundown，語意為「仍存活」而非「已終止」，不可比照真正的 Stop 設定此欄位(原本兩者混用、且會於收尾時
    /// 強制對所有仍存活的程序補上追蹤結束時間戳記，導致與 TraceProcessor 的 IProcess.ExitTime 不符，已修正)。
    /// </summary>
    public DateTime? EndTime { get; set; }
    public TimeSpan? Duration =>
        StartTime is DateTime startTime && EndTime is DateTime endTime
            ? endTime - startTime
            : null;
    public string ImageFileName { get; init; } = string.Empty;
    public string CommandLine { get; init; } = string.Empty;
    public List<ModuleInfo> Modules { get; } = [];
}

/// <summary>
/// 對應 TraceProcessor 的 ServiceState。Microsoft-Windows-Services EventId=105 與
/// SystemConfig/Services 事件使用 SERVICE_STATUS 的原始值 1~7，解析時會轉成此處的 0~6。
/// </summary>
public enum ServiceState : uint
{
    Stopped = 0,
    StartPending = 1,
    StopPending = 2,
    Running = 3,
    ContinuePending = 4,
    PausePending = 5,
    Paused = 6,
}

/// <summary>
/// 對應 TraceProcessor 的 ServiceStartType。EventId=105 的原始 SCM StartType 只有
/// Auto(2)/Demand(3)會直接參與映射；Auto 再依第一次 start transition 的 ExecutionPhase
/// 區分 Auto 與 DelayedAuto，其餘原始值對應 Unknown。
/// </summary>
public enum ServiceStartType : uint
{
    Unknown = 0,
    Auto = 1,
    DelayedAuto = 2,
    Demand = 3,
}

public enum ServiceTransitionType
{
    Start,
    Stop,
}

/// <summary>對應 TraceProcessor 的 IServiceGroup。</summary>
public sealed class ServiceGroupRecord
{
    public required string Name { get; init; }
    public required uint ThreadId { get; init; }
    public DateTime? StartTime { get; init; }
    public DateTime? StopTime { get; internal set; }
    public TimeSpan? Duration =>
        StartTime is DateTime start && StopTime is DateTime stop ? stop - start : null;
}

/// <summary>單一次服務狀態變化紀錄，對應 TraceProcessor 的 IServiceStateChange。</summary>
public sealed class ServiceStateChangeRecord
{
    public required DateTime Timestamp { get; init; }
    public required ServiceState State { get; init; }
    public required uint ProcessId { get; init; }
    public required string ImageName { get; init; }
    public required uint ServiceManagementThreadId { get; init; }
    public ProcessRecord? Process { get; internal set; }
    public ThreadRecord? ServiceManagementThread { get; internal set; }
    public ProcessRecord? ServiceManagementProcess { get; internal set; }

    /// <summary>EventId=105 的原始 ExecutionPhase；TraceProcessor 僅間接使用它判斷 DelayedAuto。</summary>
    public required uint ExecutionPhase { get; init; }

    /// <summary>EventId=105 的原始 SCM StartType；TraceProcessor 的 IServiceStateChange 不直接公開此欄位。</summary>
    public required uint RawStartType { get; init; }
}

/// <summary>對應 TraceProcessor 的 IServiceTransition.ServiceMainCallTimeRange。</summary>
public sealed class ServiceMainCallTimeRange
{
    public required DateTime StartTime { get; init; }
    public required DateTime EndTime { get; init; }
    public TimeSpan Duration => EndTime - StartTime;
}

/// <summary>對應 TraceProcessor 的 IServiceTransition。</summary>
public sealed class ServiceTransitionRecord
{
    public required ServiceTransitionType TransitionType { get; init; }
    public required ServiceStateChangeRecord StartEvent { get; init; }
    public ServiceStateChangeRecord? EndEvent { get; internal set; }
    public List<ServiceStateChangeRecord> Checkpoints { get; } = [];
    public ServiceMainCallTimeRange? ServiceMainCallTimeRange { get; internal set; }
}

/// <summary>單一服務的存續期間彙總資訊,對應 TraceProcessor 的 IService,由內建關聯引擎於解析過程中依 ServiceName 建立與更新。</summary>
public sealed class ServiceRecord
{
    public required string ServiceName { get; init; }
    public string Name => ServiceName;
    public ServiceGroupRecord? Group { get; internal set; }
    public string ImageFileName { get; set; } = string.Empty;
    /// <summary>
    /// 最近一次狀態變化回報的所在 ProcessId(服務可能因 svchost 共用行程而在不同啟動間換過 PID)。
    /// 原始事件回報 0 時(例如服務尚未指派/已停止)會如實保留為 0,不轉換成 null,
    /// 對應 TraceProcessor 的 IServiceStateChange.ProcessId(非 nullable,同樣保留原始 0 值)。
    /// 此欄位為 nullable 純粹是因為型別語意上允許「尚未收到任何狀態變化」，並非代表 0 的特殊處理。
    /// </summary>
    public uint? ProcessId { get; set; }
    public ServiceState? CurrentState { get; set; }
    public ServiceStartType? StartType { get; set; }
    public List<ServiceStateChangeRecord> StateChanges { get; } = [];
    public List<ServiceTransitionRecord> Transitions { get; } = [];
}

/// <summary>對應 TraceProcessor 的 IServiceSnapshot，來源為 SystemConfig/Services rundown。</summary>
public sealed class ServiceSnapshotRecord
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required string DisplayName { get; init; }
    public required string GroupName { get; init; }
    public required int ProcessId { get; init; }
    public required string ProcessName { get; init; }
    public required ServiceState State { get; init; }
}

/// <summary>
/// 對應 Windows MEMORY_PRIORITY_* 常數(winnt.h),文件記載的有效範圍為 1(VeryLow)~5(Normal)。
/// 已用 .NET 反射直接讀取 TraceProcessor 組件確認 IThread.PagePriority 底層列舉數值：
/// TraceProcessor 的 MemoryPriority 列舉數值範圍同樣是 1(VeryLow)~5(Normal)，與原始位元組完全相同，
/// 可直接轉換、不需位移(先前僅憑印出的列舉「名稱」比對誤判成需要 -1，已修正)。
/// 實測另外發現：少數執行緒(約 0.3%)的原始位元組實際為 0(非文件記載的 1-5 範圍)，
/// TraceProcessor 對此不做任何驗證、直接轉型成列舉(印出時因無對應名稱而顯示底層數值 0)；
/// 為與其逐筆比對一致，EtlFileReader 端也改為直接轉型、不篩選範圍(見 ThreadRecord.PagePriority 文件註解)，
/// 此列舉因此可能出現未定義的 0 這個值，呼叫端不應假設一定落在上述 5 個具名成員內。
/// </summary>
public enum ThreadMemoryPriority
{
    VeryLow = 1,
    Low = 2,
    Medium = 3,
    BelowNormal = 4,
    Normal = 5,
}

/// <summary>
/// 對應 Windows IO_PRIORITY_HINT 列舉(winnt.h),數值範圍 0(VeryLow)~4(Critical)。
/// 已實測擷取同一份 ETL 並與 TraceProcessor 的 IThread.IoPriority 實際輸出比對確認：
/// 數值定義與原始事件位元組完全相同，可直接轉換，不需位移。
/// </summary>
public enum ThreadIoPriority
{
    VeryLow = 0,
    Low = 1,
    Normal = 2,
    High = 3,
    Critical = 4,
}

/// <summary>
/// 單一執行緒存續期間的彙總資訊，對應 TraceProcessor 的 IThread，由 <see cref="EtlReaderPlugins"/> 內的
/// UseThreads() 內建關聯引擎依 ThreadId 建立與收尾(用法與呼叫順序同 <see cref="ProcessRecord"/>)。
/// 兩者的完整比對(型別欄位、優先權數值轉換公式、Name 語意)已於 2026-09 評估並實測驗證，詳見各屬性註解。
/// </summary>
public sealed class ThreadRecord
{
    public required uint ThreadId { get; init; }
    public required uint ProcessId { get; init; }

    /// <summary>
    /// 執行緒建立時間。僅在追蹤期間內觀察到真正的 Start(而非 DCStart/rundown)時才會有值；
    /// 若此執行緒是透過 DCStart(追蹤開始前就已存在，只是被 rundown 掃描到)才第一次被觀察到，則維持 null。
    /// 對應 TraceProcessor 的 IThread.CreateTime 語意——已實測驗證：同一份 ETL 中，透過 DCStart 觀察到的
    /// 既存執行緒(例如當下仍在執行的瀏覽器分頁執行緒)，TraceProcessor 回傳的 CreateTime 一律是 null。
    /// </summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>
    /// 執行緒結束時間(Stop 或 DCStop)。追蹤結束時仍未收到 Stop/DCStop 者(執行緒仍存活)維持 null，
    /// 刻意不像 <see cref="ProcessRecord.EndTime"/> 那樣在收尾時補上追蹤結束時間戳記——
    /// 已實測驗證：TraceProcessor 對於追蹤結束時仍存活的執行緒，IThread.ExitTime 就是 null，並不會補值。
    /// </summary>
    public DateTime? ExitTime { get; set; }

    /// <summary>CreateTime 與 ExitTime 皆有值時的存續時間，否則為 null(語意同 TraceProcessor 的 IThread.Duration)。</summary>
    public TimeSpan? Duration => CreateTime is DateTime start && ExitTime is DateTime end ? end - start : null;

    /// <summary>執行緒核心層堆疊基底位址(對應 TraceProcessor IThread.KernelStackRange.BaseAddress)。</summary>
    public ulong? StackBase { get; init; }

    /// <summary>執行緒核心層堆疊邊界位址(對應 TraceProcessor IThread.KernelStackRange.LimitAddress)。</summary>
    public ulong? StackLimit { get; init; }

    /// <summary>
    /// 執行緒使用者層堆疊基底位址(對應 TraceProcessor IThread.UserStackRange?.BaseAddress)。
    /// 純核心模式執行緒(例如 Idle Thread、System 行程內的核心工作執行緒)沒有使用者層堆疊，
    /// 原始事件對此一律回傳位元組 0，但 TraceProcessor 的 UserStackRange 型別是 Nullable&lt;AddressRange&gt;，
    /// 對這類執行緒回傳 null 而非位址 0；經比對確認語意相同、僅表示方式不同，故此處已將 0 正規化成 null。
    /// (核心層堆疊 StackBase/StackLimit 則每個執行緒都一定存在，故不做此正規化。)
    /// </summary>
    public ulong? UserStackBase { get; init; }

    /// <summary>執行緒使用者層堆疊邊界位址(對應 TraceProcessor IThread.UserStackRange?.LimitAddress)，0 正規化成 null 的理由同 <see cref="UserStackBase"/>。</summary>
    public ulong? UserStackLimit { get; init; }

    /// <summary>可執行處理器集合遮罩(對應 TraceProcessor IThread.ProcessorAffinity)。</summary>
    public ulong? ProcessorAffinity { get; init; }

    /// <summary>執行緒起始函式位址(對應 TraceProcessor IThread.StartAddress)。</summary>
    public ulong? StartAddress { get; init; }

    /// <summary>
    /// StartAddress 反查得到的模組檔名，查無對應模組時為 "&lt;未映射&gt;"。
    /// 對應 TraceProcessor IThread.StartFrame.Image.FileName 的「模組層級」部分——本專案未做 PDB 符號解析，
    /// 無法像 TraceProcessor 一樣進一步給出函式層級的 Symbol，屬「陽春版」StartFrame。
    /// </summary>
    public string StartAddressModuleName { get; set; } = "<未映射>";

    /// <summary>StartAddress 相對於所屬模組 ImageBase 的位移(RVA)，查無對應模組時為 null。</summary>
    public ulong? StartAddressModuleOffset { get; set; }

    /// <summary>執行緒環境區塊(TEB)位址(對應 TraceProcessor IThread.ThreadEnviromentBlockAddress)。</summary>
    public ulong? TebBase { get; init; }

    /// <summary>
    /// 服務索引標籤，取自原始事件的 SubProcessTag，僅在此執行緒隸屬於 svchost.exe 等共用服務行程時才有值
    /// (對應 TraceProcessor IThread.ServiceId)。原始 SubProcessTag 以 0 代表「無服務標籤」，
    /// 但 TraceProcessor 的 ServiceId(Nullable&lt;Int32&gt;)對此一律回傳 null 而非 0，
    /// 經反射確認兩者語意相同、僅表示方式不同，故此處已將 0 正規化成 null，與 TraceProcessor 一致。
    /// </summary>
    public uint? ServiceId { get; init; }

    /// <summary>排程優先權(對應 TraceProcessor IThread.BasePriority)，數值與原始事件相同，無需轉換。</summary>
    public int? BasePriority { get; init; }

    /// <summary>
    /// 記憶體分頁優先權(對應 TraceProcessor IThread.PagePriority)，由 <see cref="ThreadStartStopEventInfo.PagePriority"/>
    /// 直接轉型而來，換算公式與驗證方式見 <see cref="ThreadMemoryPriority"/> 文件註解。
    /// 僅在 Start/DCStart payload 為截斷版本(<see cref="ThreadStartStopEventInfo.PagePriority"/> 本身為 null)時才是 null，
    /// 其餘情況(含原始位元組為文件未記載的 0)一律直接轉型、不篩選範圍，比照 TraceProcessor 的作法。
    /// </summary>
    public ThreadMemoryPriority? PagePriority { get; init; }

    /// <summary>
    /// IO 優先權提示(對應 TraceProcessor IThread.IoPriority)，由 <see cref="ThreadStartStopEventInfo.IoPriority"/>
    /// 直接轉換而來(數值定義相同，無需位移)，驗證方式見 <see cref="ThreadIoPriority"/> 文件註解。
    /// </summary>
    public ThreadIoPriority? IoPriority { get; init; }

    /// <summary>
    /// 執行緒名稱(對應 TraceProcessor IThread.Name)。沒有名稱時為 null，語意與驗證方式見
    /// <see cref="ThreadStartStopEventInfo.Name"/> 文件註解。
    /// </summary>
    public string? Name { get; set; }
}
/// <summary>
/// 對應 TraceProcessor 的 PowerSourceType:解碼自 Event 37 的 RecordFlags 位 0x1,標示本次估算週期當下的供電來源。
/// </summary>
public enum PowerSourceType
{
    /// <summary>使用市電/外接電源(RecordFlags 位 0x1 未設定)。</summary>
    AC,

    /// <summary>使用電池供電(RecordFlags 位 0x1 已設定)。</summary>
    DC,
}

public sealed class EnergyEstimationInterval
{
    /// <summary>
    /// 回報此筆能耗的 ProcessId(來自 Event 37 的 EventHeader.ProcessId,即「呼叫 EventWrite 寫入此事件的行程」)。
    /// 注意:這通常是 Energy Estimation Engine 服務本身的宿主行程 PID,並非 <see cref="ImageName"/> 所指應用程式的 PID
    /// ──實測同一次擷取中所有記錄的 ProcessId 皆相同,可見其不具備「區分不同應用程式」的作用。
    /// TraceProcessor 的 IEnergyEstimationInterval 也沒有對應的數值型 PID 欄位,佐證此設計:
    /// 它完全以字串(ConsumerId,即 AppName 原文)分辨消耗者身分,不依賴 PID。
    /// </summary>
    public required uint ProcessId { get; init; }

    /// <summary>
    /// 對應 TraceProcessor 的 ImageName;來源事件的 AppName 欄位原文(未經任何加工),可能為空字串。
    /// 注意與 TraceProcessor 的差異(反組譯 EnergyEstimationIntervalFlyweight 證實):TraceProcessor 的
    /// ImageName 是取 AppName 第一個空白字元前的子字串(例如 AppName="svchost.exe [NetworkService] [Dnscache]"
    /// 時,TraceProcessor.ImageName 只會是 "svchost.exe";本欄位則原封不動保留整段字串)。TraceProcessor 另有
    /// 本類別未提供的對應欄位:ServiceGroup/ServiceName(當 AppName 以 "svchost.exe" 開頭且含中括號時,解析出
    /// 所屬服務群組/服務名稱)、OtherConsumerName(當該筆記錄無法對應到真實行程/路徑時使用,即虛擬耗能項目,
    /// 如上方類別註解提到的 RAPL/EMI 匯總項)。
    /// </summary>
    public string ImageName { get; init; } = string.Empty;

    /// <summary>本次估算週期結束時間,即 Event 37 的 Timestamp。</summary>
    public required DateTime StartTime { get; init; }

    /// <summary>本次估算週期結束時間(即 Event 37 的 Timestamp);StartTime 則是從此時間往前推 TimeInMSec 毫秒推算而來。</summary>
    public required DateTime StopTime { get; init; }

    public ulong CpuEnergy { get; init; }
    public ulong DisplayEnergy { get; init; }
    public ulong DiskEnergy { get; init; }
    public ulong NetworkEnergy { get; init; }
    public ulong MobileBroadbandEnergy { get; init; }

    public ulong LossEnergy { get; init; }
    public ulong OtherEnergy { get; init; }

    public ulong SystemOnChipEnergy { get; init; }

    public ulong TotalEnergy { get; init; }

    /// <summary>依 TotalEnergy 除以本次週期時長換算的平均功率(毫瓦,mW);週期時長為 0 時回傳 0。</summary>
    public double TotalPowerMilliwatts { get; init; }

    /// <summary>解碼自 RecordFlags 位 0x2:本次週期是否使用電池(螢幕開啟)。</summary>
    public bool IsScreenOn { get; init; }

    /// <summary>解碼自 RecordFlags 位 0x4:本次週期省電模式是否啟用。</summary>
    public bool IsBatterySaverActive { get; init; }

    public bool IsApplicationInForeground { get; init; }

    public PowerSourceType SourceType { get; init; }

    public ushort UserId { get; init; }
}

public sealed class EnergyMeasurementInterval
{
    /// <summary>能源計量通道的穩定識別碼,來自 Event 2/4 共用的 MeterId 欄位,可作為兩者的 join key。</summary>
    public required ulong MeterId { get; init; }

    /// <summary>
    /// 對應 TraceProcessor 的 ChannelName;取自 <see cref="PowerMeterPollingEventInfo_2"/> 的 ChannelName
    /// (例如 SYSTEM_PVBAT、CPU_VCCSA_1)。若尚未收到對應 MeterId 的 Rundown 事件,以 "0x{MeterId:X}" 代替。
    /// </summary>
    public required string ChannelName { get; init; }

    /// <summary>本區間起始時間,即前一筆讀數的 Timestamp。</summary>
    public required DateTime StartTime { get; init; }

    /// <summary>本區間結束時間,即本筆讀數的 Timestamp。</summary>
    public required DateTime StopTime { get; init; }

    /// <summary>
    /// 本區間耗能(單位:毫焦耳 mJ),由硬體回報的 AbsoluteEnergy(單位為 picowatt-hours,任意零點)前後兩筆差值換算而來:
    /// 1 picowatt-hour = 3600 picojoule = 3.6×10⁻⁶ mJ。AbsoluteEnergy 為遞增累加值,理論上不會倒退;
    /// 若因硬體重置等原因偵測到負差值,此處以 0 計。
    /// </summary>
    public required double TotalEnergy { get; init; }

    /// <summary>依 TotalEnergy 除以區間時長換算的平均功率(毫瓦,mW);區間時長為 0 時回傳 0。</summary>
    public required double TotalPowerMilliwatts { get; init; }
}

/// <summary>
/// DPC(Deferred Procedure Call)執行型態,對應 TraceProcessor 的 DeferredProcedureCallType,
/// 但 TraceProcessor 只有 Normal/Timer 兩種值。EtlFileReader 額外保留 <see cref="ThreadedDpc"/>,
/// 反映 PerfInfoThreadedDPC(Opcode 66)與 PerfInfoDPC(Opcode 68)實際上是不同 Opcode 的原始事實。
/// 與 TraceProcessor 比對時,<see cref="ThreadedDpc"/> 應併入 <see cref="Normal"/> 才是對等比較
/// (見 ConsoleApp_Test 示範程式的比對邏輯)。
/// </summary>
public enum EtlDeferredProcedureCallType
{
    Normal,
    Timer,
    ThreadedDpc,
}

/// <summary>
/// 單一次 ISR(Interrupt Service Routine)執行區間,對應 TraceProcessor 的 IInterruptServiceRoutineInterval。
/// 由 <see cref="EtlReaderPlugins.InterruptHandlingDataSourceExtensions.UseInterruptHandlingData"/> 建立;
/// 原始資料來自 <see cref="EtlFileReader.PerfInfoISR"/>(<see cref="InterruptEventInfo"/>)。
/// </summary>
public sealed class InterruptServiceRoutineInterval
{
    /// <summary>ISR 開始執行時間；由事件 payload 的 InitialTime 依 ETL clock type 直接換算。</summary>
    public required DateTime StartTime { get; init; }

    /// <summary>ISR 執行完成時間,即原始事件的 Timestamp(傳統 PerfInfo ISR 事件於執行完成當下才會記錄)。</summary>
    public required DateTime StopTime { get; init; }

    public required byte Processor { get; init; }
    public ulong? HandlerRoutineAddress { get; init; }

    /// <summary>依 <see cref="HandlerRoutineAddress"/> 反查得到的模組(驅動程式)檔名;查無對應模組時為 "&lt;未映射&gt;"。</summary>
    public string HandlerModuleName { get; init; } = "<未映射>";

    /// <summary>
    /// 由 <see cref="HandlerRoutineAddress"/>、映像範圍與選用的 DbgHelp 符號解析結果合成的單一 frame。
    /// 這不是完整 ISR 呼叫堆疊；Routine 不存在時為 null。
    /// </summary>
    public HandlerStackFrameInfo? HandlerStackFrame { get; init; }

    public byte? Vector { get; init; }
    public byte? ReturnValue { get; init; }

    /// <summary>
    /// 對應 TraceProcessor 以 StopTime-StartTime 換算的耗時(毫秒)。
    /// 由原始完成時間與 payload InitialTime 的差值直接換算，語意對應 TraceProcessor。
    /// </summary>
    public double DurationMSec => (StopTime - StartTime).TotalMilliseconds;
}

/// <summary>
/// 單一次 DPC(Deferred Procedure Call)執行區間,對應 TraceProcessor 的 IDeferredProcedureCallInterval。
/// 由 <see cref="EtlReaderPlugins.InterruptHandlingDataSourceExtensions.UseInterruptHandlingData"/> 建立;
/// 原始資料來自 <see cref="EtlFileReader.PerfInfoDPC"/>/<see cref="EtlFileReader.PerfInfoThreadedDPC"/>/
/// <see cref="EtlFileReader.PerfInfoTimerDPC"/>(<see cref="DpcEventInfo"/>)。
/// </summary>
public sealed class DeferredProcedureCallInterval
{
    /// <summary>DPC 開始執行時間；由事件 payload 的 InitialTime 依 ETL clock type 直接換算。</summary>
    public required DateTime StartTime { get; init; }

    /// <summary>DPC 執行完成時間,即原始事件的 Timestamp。</summary>
    public required DateTime StopTime { get; init; }

    public required byte Processor { get; init; }
    public ulong? HandlerRoutineAddress { get; init; }
    public string HandlerModuleName { get; init; } = "<未映射>";
    /// <summary>
    /// 由 <see cref="HandlerRoutineAddress"/>、映像範圍與選用的 DbgHelp 符號解析結果合成的單一 frame。
    /// 這不是完整 DPC 呼叫堆疊；Routine 不存在時為 null。
    /// </summary>
    public HandlerStackFrameInfo? HandlerStackFrame { get; init; }
    public required EtlDeferredProcedureCallType CallType { get; init; }

    /// <summary>
    /// 對應 TraceProcessor 以 StopTime-StartTime 換算的耗時(毫秒)。
    /// 由原始完成時間與 payload InitialTime 的差值直接換算，語意對應 TraceProcessor。
    /// </summary>
    public double DurationMSec => (StopTime - StartTime).TotalMilliseconds;
}










public sealed class ModuleInfo
{
    public required uint ProcessId { get; init; }
    public required DateTime LoadTime { get; init; }
    public DateTime? UnloadTime { get; set; }
    public string FileName { get; init; } = string.Empty;
    public required ulong ImageBase { get; init; }
    public required ulong ImageSize { get; init; }
    public ulong? DefaultBase { get; init; }
    public uint? ImageCheckSum { get; init; }
    public uint? TimeDateStamp { get; init; }
    /// <summary>由合併 ETL 的 DbgID_RSDS 事件提供；可用於無原始映像檔時從符號伺服器精確搜尋 PDB。</summary>
    public Guid? PdbGuid { get; set; }
    public uint? PdbAge { get; set; }
    public string? PdbFileName { get; set; }
    public uint? LoadingThreadId { get; init; }
    public uint? UnloadingThreadId { get; set; }
    public bool IsRundown { get; set; }
}
