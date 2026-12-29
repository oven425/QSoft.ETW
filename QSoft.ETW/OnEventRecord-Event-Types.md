# `OnEventRecord` 解析的事件型別與欄位相依關係

本文盤點 `EtlFileReader.OnEventRecord` 直接建立或派發的事件酬載型別，不包含
其他程式碼後續彙整出的物件。

解析流程如下：

1. 檢查 `EVENT_RECORD.EventHeader`，依提供者、事件 ID 和／或 Opcode 分流。
2. 透過 TDH 屬性或特定資料配置的解析器讀取提供者定義的 `UserData`。
3. 建立具體的 `*Info` 酬載型別，並呼叫對應回呼。
4. 若事件含有 Activity 中繼資料，可能會為同一筆輸入記錄額外產生
   `CorrelationEventInfo`。

下表列出目前啟用的輸出路徑。由回呼觸發的路徑，只有在對應事件已有訂閱者時才會
呼叫回呼；依賴結構描述或酬載的解析器，也必須有有效的結構描述／資料。這是事件
型別盤點，不代表每份追蹤記錄都啟用了所有提供者或事件版本。

## 輸入資料與共用事件中繼資料

`EVENT_RECORD` 包含 `EVENT_HEADER`、提供者定義的 `UserData`，以及可選的
`ExtendedData`。`EVENT_HEADER` 提供 ProviderId、EventDescriptor、ProcessId、
ThreadId、TimeStamp 和 ActivityId。`UserData` 欄位的意義依提供者與版本而異。

不可將所有事件的標頭 PID/TID 都視為目標物件。Microsoft 文件指出，Process／Thread
建立事件可能是在父程序／執行緒的脈絡中記錄；事件酬載才帶有新建程序／執行緒的
識別碼。部分磁碟完成事件的結構描述也明確提供 `IssuingThreadId`。

`CorrelationEventInfo` 是從同一筆輸入記錄建立的附屬中繼資料，不是提供者酬載的
基底型別。它的 ActivityId／RelatedActivityId 用於事件關聯，不代表其他解析型別
彼此持有直接物件參考。

## 所有目前啟用的解析型別

「派發條件」列出 `OnEventRecord` 的分流條件與防護條件。「解析欄位／鍵」列出與
識別或型別相依有關的欄位；並非該酬載的完整屬性清單。

| 提供者／派發條件 | 解析出的 struct 或 class | 解析欄位／鍵與備註 |
|---|---|---|
| 任意事件；已訂閱 `CorrelationEvent`；標頭 ActivityId 非空或有 RelatedActivityId | `CorrelationEventInfo` | Timestamp／原始時間戳、ProviderId、EventId、Version、Opcode、標頭 PID/TID、ActivityId，以及可選的 RelatedActivityId。同一筆 `EVENT_RECORD` 的附屬中繼資料；不是提供者酬載的基底型別。 |
| Manifest 訂閱符合 ProviderId 和可選的 EventId；已訂閱 `ManifestEvent` | `ManifestEventInfo` | 共用事件中繼資料、解碼後的 `Fields`、原始 `Payload`。`Fields` 使用解析器內部可重用的儲存空間，只在回呼期間有效。 |
| SystemConfig 提供者；結構描述可用；已訂閱 `SystemConfigRecord` | `SystemConfigEventInfo` | Opcode、Version、Timestamp 和純量 `Properties`。符合條件的提供者記錄會先產生此型別，再進入下方專用的 SystemConfig 處理。 |
| SystemConfig Opcode 10；結構描述含可用的 `MemSize` 和 `PageSize` | 不產生 event-info 型別；寫入 `EtlReadResult` 中繼資料 | 設定 `UsableMemorySizeBytes` 和 `MemoryPageSizeBytes`。這是副作用，不是另一種解析出的事件型別。 |
| SystemConfig Opcode 15；已訂閱 `ServiceSnapshot` | `ServiceSnapshotEventInfo` | 酬載中的 ProcessId、服務狀態／名稱／顯示名稱、ProcessName 和 LoadOrderGroup。 |
| SystemConfig Opcode 22；已訂閱 `SystemConfigPnP` | `SystemConfigPnPEventInfo` | DeviceId、描述／易記名稱、PDO 名稱和 ServiceName。定義於 `GpuDataModels.cs`；沒有指向服務或程序的物件參考。 |
| 提供者符合 `SystemPowerEvents.IsPowerProvider`；EventId 可由 `TryGetKind` 對應；已訂閱 `SystemPowerStateChange` | `SystemPowerEventInfo` | ProviderId、EventId、Kind、標頭 PID/TID 和純量屬性字典。此分支會直接返回，不再進入後續分流。 |
| Kernel Processor Power 提供者；EventId 111；已有訂閱者且結構描述可用 | `ProcessorDeliveredPerformanceEventInfo` | Timestamp、Group／Number、實際效能／頻率和區間長度。Group + Number 識別邏輯處理器位置，不是程序。 |
| Kernel Memory 提供者；EventId 1、Version 1；已訂閱 `MemoryUtilization`；結構描述可用 | `MemoryUtilizationEventInfo` | Timestamp、頁面數量、各優先級陣列。不含 ProcessId／TID。 |
| Kernel Memory 提供者；EventId 2；已訂閱 `MemoryWorkingSetSnapshot`；酬載驗證成功 | `MemoryWorkingSetSnapshotEventInfo` | Timestamp、Version，以及 `ProcessWorkingSetEntry` 陣列 `Processes`。 |
| 位於有效的 Kernel Memory EventId 2 酬載內 | `ProcessWorkingSetEntry` | 每個酬載程序各一筆；包含 ProcessId 和工作集／認可／虛擬大小計數。此結構是快照的內含資料；PID 可與 Process 事件酬載比對。 |
| StackWalk 提供者；Opcode 32；已有訂閱者且酬載驗證成功 | `StackWalkEventInfo` | EventTimestamp、StackProcess、StackThread 和位址陣列。時間戳／PID／TID 描述被記錄堆疊的原始事件。 |
| PageFault 提供者；Opcode 32；已有訂閱者且酬載驗證成功 | `HardFaultEventInfo` | ThreadId、FileObject、虛擬位址、讀取偏移／大小、完成時間／起始時間。ThreadId 取自酬載；沒有直接的 FileIO 物件參考。 |
| Thread 提供者；Opcode 72；已訂閱 `ThreadSetName`；酬載驗證成功 | `ThreadSetNameEventInfo` | 酬載中的 ProcessId、ThreadId、Name 和 Timestamp。 |
| Thread 提供者；Opcode 36；已訂閱 `ThreadCSwitch`；酬載驗證成功 | `CSwitchEventInfo` | OldThreadId／NewThreadId、排程狀態、等待原因和處理器。解析器**不會**設定模型中可選的 OldProcessId／NewProcessId；兩者維持 null。 |
| Thread 提供者；Opcode 50；已訂閱 `ThreadReady`；酬載驗證成功 | `ReadyThreadEventInfo` | ReadiedThreadId、可選的 ReadyingThreadId／ReadyingProcessId、旗標、處理器和時間戳。 |
| Thread 提供者；Opcode 1、2、3 或 4；酬載驗證成功 | `ThreadStartStopEventInfo` | 酬載中的 ProcessId + ThreadId、Opcode／時間戳、堆疊界限、起始位址、優先級、標籤和可選名稱。Opcode 決定呼叫 Start／Stop／DCStart／DCStop 哪個回呼。 |
| PerfInfo 提供者；Opcode 46；已訂閱 `PerfInfoProfile`；酬載驗證成功 | `ProfileEventInfo` | 標頭 ProcessId／ThreadId、處理器、時間戳和取樣到的 InstructionPointer。標頭識別碼不可與其他提供者酬載中的識別碼混為一談。 |
| PerfInfo 提供者；Opcode 66、68 或 69；已訂閱相符的 DPC 回呼；酬載驗證成功 | `DpcEventInfo` | 處理器、時間戳、起始時間、Routine、經過時間。Opcode 決定是 threaded DPC、DPC 或 timer DPC。此型別不解析 PID/TID。 |
| PerfInfo 提供者；Opcode 67 或 50；已訂閱 `PerfInfoISR`；酬載驗證成功 | `InterruptEventInfo` | 處理器、時間戳、起始時間、Routine、向量／回傳值和經過時間。此型別不解析 PID/TID。 |
| KernelTraceControl 工作提供者；Opcode 36；RSDS 酬載驗證成功 | `ImagePdbIdentityEventInfo` | ImageBase、PdbGuid、PdbAge、PdbFileName 和時間戳。 |
| Image 提供者；Opcode 10、2、3 或 4；酬載驗證成功 | `ImageLoadEventInfo` | 酬載中的 ProcessId、標頭 ThreadId、ImageBase／ImageSize／FileName 和時間戳。Opcode 決定呼叫 Load／Unload／DCStart／DCStop 哪個回呼。 |
| 提供者符合 `TryGetUsbEventProvider`；已訂閱 `Usb` | `UsbEventInfo` | 提供者識別資訊、共用事件中繼資料、解碼後的 `Fields` 和原始 `Payload`。`Fields` 是解析器內部可重用的儲存空間；它和酬載檢視都只在回呼期間有效。 |
| DxgKrnl 提供者；已訂閱 `DxgKrnl` | `DxgKrnlEventInfo` | 標頭 PID/TID、處理器、事件中繼資料和原始酬載範圍。這是提供者事件封裝，不是已解碼的介面卡／裝置物件圖。 |
| FileIO 提供者；已訂閱 `FileIO`；結構描述／屬性解碼成功 | `FileIOEventInfo` | 標頭 PID/TID，以及可能存在的屬性：FileObject、Irp、ByteOffset、ByteCount、FileName 和複製出的 Fields 字典。 |
| ALPC 提供者，或 PerfInfo Opcode 51／52；已訂閱 `KernelClassicEvent`；屬性解碼成功 | `KernelClassicEventInfo` | ProviderId、標頭 PID/TID、事件中繼資料和複製出的 Fields 字典。 |
| Process 提供者；Opcode 1、2、3 或 4 | `ProcessInfo` | 酬載中的 ProcessId、ParentId、SessionId、映像／命令列和其他程序欄位。Opcode 決定呼叫 Start／Stop／DCStart／DCStop 哪個回呼。 |
| Process 提供者；Opcode 11 | `ProcessTerminateInfo` | 酬載中的 ProcessId 和時間戳。程式碼確實有此對應，但與此處查閱的 Process_V2 MOF 事件型別清單不符；請參閱[尚未釐清的對應](#process-opcode-11)。 |
| Process 提供者；Opcode 32 或 33 | `ProcessCounterEventInfo` | 酬載中的 ProcessId、事件中繼資料和程序記憶體／計數器數值。 |
| DiskIo 提供者；Opcode 10、11 或 14；已訂閱 `DiskIoComplete`；結構描述可用 | `DiskIoCompleteEventInfo` | HeaderProcessId／HeaderThreadId、FileObject、Irp、傳輸細節和可選的 IssuingThreadId。標頭識別碼與發出 I/O 的執行緒明確分開。 |
| TCP 或 UDP 提供者；Opcode 10、11、26 或 27；已訂閱 `TcpIpTransfer` | `TcpIpTransferEventInfo` | 酬載 PID、大小、來源／目的連接埠、通訊協定／方向及 IPv4／IPv6 分類。 |
| TCP 提供者；控制 Opcode 可識別；已訂閱 `TcpIpControl` | `TcpIpControlEventInfo` | Connect／Disconnect／Retransmit／Accept／Reconnect 會解析酬載 PID 和連接埠。Fail（Opcode 17）只解析 FailureCode；PID／連接埠維持預設值。 |
| WMI Activity 提供者；EventId 24；已訂閱回呼且酬載有效 | `WmiActivityEventInfo_24` | 標頭 PID/TID、ClientProcessId、Query、NamespaceName、IntervalMs、GroupOperationId。 |
| WMI Activity 提供者；EventId 11；已訂閱回呼且酬載有效 | `WmiActivityEventInfo_11` | 標頭 PID/TID；CorrelationId、GroupOperationId、OperationId、用戶端識別資訊、命名空間及操作欄位。 |
| WMI Activity 提供者；EventId 17；已訂閱回呼且酬載有效 | `WmiActivityEventInfo_17` | 標頭 ThreadId、酬載 ProcessId、CorrelationId、Protocol、Operation、User 和 Namespace。 |
| WMI Activity 提供者；EventId 12；已訂閱回呼且酬載有效 | `WmiActivityEventInfo_12` | 標頭 PID/TID、GroupOperationId、操作、HostId、提供者識別資訊和路徑。 |
| WMI Activity 提供者；EventId 5857；已訂閱回呼且酬載有效 | `WmiActivityEventInfo_5857` | 標頭 PID/TID、提供者名稱／路徑／代碼、HostProcess 和酬載 ProcessID。 |
| WMI Activity 提供者；EventId 5858；已訂閱回呼且酬載有效 | `WmiActivityEventInfo_5858` | 標頭 PID/TID、Id、用戶端識別資訊、元件／操作、結果和可能原因。 |
| WMI Activity 提供者；EventId 16；已訂閱回呼且酬載有效 | `WmiActivityEventInfo_16` | 標頭 PID/TID、OperationId、Operation、ErrorId 和 Message。 |
| WMI Activity 提供者；EventId 13；已訂閱回呼且酬載有效 | `WmiActivityEventInfo_13` | 標頭 PID/TID、OperationId 和 ResultCode。 |
| WMI Activity 提供者；EventId 100；已訂閱回呼且酬載有效 | `WmiActivityEventInfo_100` | 標頭 PID/TID、ComponentName、MessageDetail 和 FileName。 |
| WMI Activity 提供者；EventId 101；已訂閱回呼且酬載有效 | `WmiActivityEventInfo_101` | 標頭 PID/TID、ComponentName、ErrorId／ErrorDetail 和 FileName。 |
| WMI Activity 提供者；EventId 20；已訂閱回呼且酬載有效 | `WmiActivityEventInfo_20` | 標頭 PID/TID、OperationID、Operation、用戶端程序／電腦欄位和旗標。 |
| WMI Activity 提供者；EventId 22；已訂閱回呼且酬載有效 | `WmiActivityEventInfo_22` | 標頭 PID/TID、CorrelationId、GroupOperationId、OperationId、類別／方法、用戶端及命名空間欄位。 |
| WMI Activity 提供者；EventId 50 | 不解析型別 | 明確不處理。其他未對應的 WMI ID 只記錄結構描述資訊，不會派發具型別的酬載。 |
| Services 提供者；EventId 103 或 104；已訂閱 `ServiceGroup` | `ServiceGroupEventInfo` | 標頭 ThreadId、GroupName、時間戳；103 表示啟動，104 表示停止。 |
| Services 提供者；EventId 105；已訂閱 `ServiceStatusChange` | `ServiceStatusChangeEventInfo` | 酬載 PID、ServiceName、狀態／啟動類型、ImageName，以及作為 ServiceManagementThreadId 的標頭 ThreadId。 |
| Services Svchost 提供者；EventId 101 或 102；已訂閱 `ServiceMain` | `ServiceMainEventInfo` | ServiceName、時間戳；101 表示啟動，102 表示停止。 |
| Energy Estimation Engine 提供者；EventId 14；已訂閱回呼且酬載有效 | `EnergyEstimationEngineEventInfo_14` | CpuId、頻率欄位和 Energy。 |
| Energy Estimation Engine 提供者；EventId 18；已訂閱回呼且酬載有效 | `EnergyEstimationEngineEventInfo_18` | Component 和 EnergyDelta。 |
| Energy Estimation Engine 提供者；EventId 33；已訂閱回呼且酬載有效 | `EnergyEstimationEngineEventInfo_33` | SRU 工作項目、提供者狀態及裝置狀態欄位。 |
| Energy Estimation Engine 提供者；EventId 35；已訂閱回呼且酬載有效 | `EnergyEstimationEngineEventInfo_35` | Standby／DRIPS／啟用的累計值與增量。 |
| Energy Estimation Engine 提供者；EventId 37；已訂閱回呼且酬載有效 | `EnergyEstimationEngineEventInfo_37` | 標頭 PID/TID、AppName、能量組成、TimeInMSec、旗標和使用者 ID。標頭 PID 是寫入事件的程序脈絡，不可直接視為 AppName 所屬程序的 PID。 |
| Kernel ACPI 提供者；EventId 23（`FrequentAmlMethod`） | `KernelAcpiEventInfo_FrequentAmlMethod` | AmlMethodName 和 Frequency，以及事件中繼資料。 |
| Kernel ACPI 提供者；EventId 7（`AmlMethodTrace`） | `KernelAcpiEventInfo_AmlMethodTrace` | AmlMethodName／狀態／經過時間、處理器及標頭 PID/TID。 |
| Kernel ACPI 提供者；EventId 3（`TemperatureNotification`） | `KernelAcpiEventInfo_TemperatureNotification` | 散熱區執行個體和門檻值。 |
| Kernel ACPI 提供者；EventId 11（`TemperatureChange`） | `KernelAcpiEventInfo_TemperatureChange` | 散熱區執行個體和 Temperature。 |
| Kernel Power 提供者；EventId 63；已訂閱 `KernelPower_63` | `KernelPowerEventInfo_63` | 酬載 Pid、AppName、SubProcessTag、要求解析度和忽略旗標。 |
| Power Meter Polling 提供者；EventId 2；已訂閱回呼且結構描述可用 | `PowerMeterPollingEventInfo_2` | MeterId、ChannelName 和預設取樣週期。 |
| Power Meter Polling 提供者；EventId 3；已訂閱回呼且結構描述可用 | `PowerMeterPollingEventInfo_3` | MeterId 和 Value。 |
| Power Meter Polling 提供者；EventId 4；已訂閱回呼且結構描述可用 | `PowerMeterPollingEventInfo_4` | MeterId、AbsoluteEnergy 和 AbsoluteTime。 |

### 動態酬載封裝

上表也列出 `ManifestEventInfo`、`UsbEventInfo` 和 `DxgKrnlEventInfo`，雖然它們沒有
固定的領域結構描述。前兩者提供由 manifest 解碼的欄位；DxgKrnl 則提供原始酬載範圍。
請勿將它們當成 `ProcessRecord`、`UsbDevice` 或 GPU 物件執行個體。

## `UsbDataModels.cs` 型別關係與 Microsoft 文件核對

`UsbDataModels.cs` 中只有 `UsbEventInfo` 是逐筆 USB／相機事件的輸出酬載；其餘型別
分別是來源提供者列舉、欄位值／欄位集合，以及 TDH 結構描述解碼器的輔助型別。
Microsoft 文件可以核對 ETW 標頭、酬載、TDH 屬性和 USB 驅動堆疊角色；下列 C# 型別
和 `UsbFieldKind` 的轉換規則是本專案的模型，不是 MSDN 定義的 .NET 類別。

### C# 資料模型與解碼器關係

```mermaid
classDiagram
direction LR

class EVENT_RECORD {
  +EventHeader
  +UserData
}
class CorrelationEventInfo {
  +ProviderId
  +EventId
  +Version
  +Opcode
  +ActivityId
  +RelatedActivityId
}
class UsbEventInfo {
  +Timestamp
  +RawTimestamp
  +Provider
  +ProviderId
  +ProcessId
  +ThreadId
  +EventId
  +Version
  +Opcode
  +Level
  +Task
  +Keyword
  +TaskName
  +OpcodeName
  +PointerSize
  +IsFullyDecoded
  +Fields
  +Payload
}
class UsbEventProvider {
  <<enumeration>>
  UsbXhci
  UsbUcx
  UsbHub3
  UsbPort
  UsbHub
  UsbVideo
  CameraFrameServer
}
class UsbEventFields {
  +Keys
  +Values
  +Count
}
class UsbFieldValue {
  +Kind
  +RawBits
  +Text
  +IsHex
}
class UsbFieldKind {
  <<enumeration>>
  Integer
  Double
  Text
}
class UsbEventSchema {
  +TaskName
  +OpcodeName
  +Properties
  +TopLevelPropertyCount
}
class UsbSchemaProperty {
  +FullName
  +Flags
  +InType
  +OutType
  +Count
  +Length
  +StructStartIndex
  +StructMemberCount
}

EVENT_RECORD ..> UsbEventInfo : 解析 EventHeader 與 UserData
EVENT_RECORD ..> CorrelationEventInfo : 有 Activity 中繼資料時額外產生
UsbEventInfo --> UsbEventProvider : Provider
UsbEventInfo --> UsbEventFields : Fields（讀取器重用；僅回呼期間有效）
UsbEventFields *-- UsbFieldValue : 字典中的欄位值
UsbFieldValue --> UsbFieldKind : Kind 決定數值或文字解讀
UsbEventSchema *-- UsbSchemaProperty : Properties
UsbEventSchema ..> UsbEventFields : 依 TDH 結構描述解碼並填入
```

`UsbEventInfo` 沒有 `ActivityId` 屬性。ETW 文件將 ActivityId 定義在 `EVENT_HEADER`；
本讀取器另以 `CorrelationEventInfo` 保存同一筆輸入記錄的 ActivityId。要把該附屬中繼資料
對回 USB 酬載，使用兩者來自同一 `EVENT_RECORD` 的程式路徑及共同事件中繼資料；
跨提供者的 Activity 關聯則只有在記錄具有相同 Activity ID 時才成立。

`UsbEventFields` 是 manifest 欄位名稱到 `UsbFieldValue` 的字典，不是固定的 USB 裝置
模型。欄位名稱和結構依 ProviderId、EventId、Version 及該事件的 manifest 而變；名稱會
移除 manifest 的 `fid_` 前綴，struct 成員以 `結構名.成員名` 表示，struct 陣列則彙整成
Count、Sum 和 NonZeroCount 欄位。`UsbFieldValue` 將解析結果收斂為本專案定義的
Integer／Double／Text 表示。struct 成員及陣列由 `UsbEventSchema`／`UsbSchemaProperty`
處理。`TaskName`、`OpcodeName` 是顯示名稱，可能在地化；識別事件應使用 ProviderId、
EventId、Version、Opcode 等欄位。

### `UsbEventProvider` 與 Microsoft 文件所述堆疊

下表的提供者名稱與 GUID 對應由本專案的 `TryGetUsbEventProvider` 和
`TraceSessionBuilder` 建立。Microsoft USB ETW 文件核對其公開說明的驅動堆疊角色，
但沒有在該文件中列出每個事件的 manifest 欄位，因此不能把以下角色當成裝置物件外鍵。

| 列舉值 | 提供者／驅動程式角色 | Microsoft 文件核對結果 |
|---|---|---|
| `UsbHub3` | USB 3 Hub 驅動程式 | Hub／裝置加入移除、裝置摘要、連接埠狀態、電源狀態與列舉階段。 |
| `UsbUcx` | USB Host Controller Extension | 用戶端 I/O、端點／串流開關；文件亦描述 host controller 與 endpoint 的狀態機事件。 |
| `UsbXhci` | USB 3 xHCI 主控制器驅動程式 | 控制器屬性、送往硬體的命令、完成事件與完成碼。 |
| `UsbHub` | 舊版 USB 2 Hub 驅動程式 | USB 2 堆疊的 Hub 事件；官方架構文件將 Hub 驅動程式放在 port driver 上層。 |
| `UsbPort` | 舊版 USB 2 host-controller port driver／miniport 層 | USB port I/O、端點開關與 miniport 狀態轉換。 |
| `UsbVideo` | 程式碼映射到 `Microsoft-Windows-USBVideo`（UVC 驅動程式） | 本次查閱的 USB ETW 堆疊文件未提供此提供者的事件 manifest 欄位；不據此推導跨事件鍵。 |
| `CameraFrameServer` | 程式碼映射到 `Microsoft-Windows-MF-FrameServer` | 本次查閱的 USB ETW 堆疊文件未提供此提供者的事件 manifest 欄位；不據此推導與 USB stack 事件的鍵。 |

```mermaid
classDiagram
direction LR

class UsbEventProvider {
  <<enumeration>>
  UsbXhci
  UsbUcx
  UsbHub3
  UsbPort
  UsbHub
  UsbVideo
  CameraFrameServer
}
class UsbHub3Provider
class UsbUcxProvider
class UsbXhciProvider
class UsbHubProvider
class UsbPortProvider
class UsbVideoProvider
class CameraFrameServerProvider
class ActivityId

UsbEventProvider ..> UsbHub3Provider : UsbHub3
UsbEventProvider ..> UsbUcxProvider : UsbUcx
UsbEventProvider ..> UsbXhciProvider : UsbXhci
UsbEventProvider ..> UsbHubProvider : UsbHub
UsbEventProvider ..> UsbPortProvider : UsbPort
UsbEventProvider ..> UsbVideoProvider : UsbVideo
UsbEventProvider ..> CameraFrameServerProvider : CameraFrameServer
UsbHub3Provider ..> UsbUcxProvider : USB 3 驅動堆疊中的請求路徑
UsbUcxProvider ..> UsbXhciProvider : UCX 將請求轉交控制器驅動程式
UsbHubProvider ..> UsbPortProvider : USB 2 堆疊；Hub 位於 port driver 上層
UsbHub3Provider ..> ActivityId : 若事件使用相同 GUID 可跨提供者關聯
UsbUcxProvider ..> ActivityId : 若事件使用相同 GUID 可跨提供者關聯
UsbXhciProvider ..> ActivityId : 若事件使用相同 GUID 可跨提供者關聯
UsbHubProvider ..> ActivityId : 若事件使用相同 GUID 可跨提供者關聯
UsbPortProvider ..> ActivityId : 若事件使用相同 GUID 可跨提供者關聯
```

此圖的箭頭表示 Microsoft 文件描述的驅動堆疊請求方向或條件式 Activity ID 關聯，
不是 `UsbEventInfo` 之間的固定外鍵。`UsbVideoProvider` 和
`CameraFrameServerProvider` 刻意不連到 USB 2／3 驅動堆疊：目前查閱的官方 ETW 文件
不足以證實這種關聯。事件酬載中的 `UsbDevice`、裝置描述元、端點或 URB 欄位，必須
再依各提供者的實際 manifest 與事件版本判定是否能互相配對。

### 官方文件支持的範圍

- `EVENT_RECORD` 的 `UserData` 是事件專屬資料；Microsoft 指示使用 TDH 解析。
- `EVENT_HEADER` 提供記錄事件的 ProviderId、ProcessId、ThreadId、TimeStamp、
  ActivityId 及 EventDescriptor；`EVENT_DESCRIPTOR` 定義 Id、Version、Level、
  Opcode、Task 和 Keyword。
- `TdhGetEventInformation` 取得事件 metadata；`EVENT_PROPERTY_INFO` 描述屬性名稱、
  輸入／輸出型別、陣列數量與結構成員。這支持本解析器用 TDH manifest 建立動態欄位
  schema 的做法，但不表示所有 USB provider 共用相同欄位。
- Microsoft 的 USB ETW tracing 文件說明 Hub、port、Hub3、UCX、xHCI 各自記錄的
  活動類型；`Using activity ID GUIDs in USB ETW traces` 說明跨 provider 事件可在
  Activity ID 相同時關聯。
- Microsoft 文件不定義 `UsbEventInfo`、`UsbEventFields`、`UsbFieldValue`、
  `UsbEventProvider` 或 `UsbFieldKind` 這些 C# 型別；其欄位轉換、回呼生命週期和
  提供者 GUID 對應屬於本專案實作，需以原始碼核對。

## 欄位相依類別圖

以下虛線關聯表示「可用標示的欄位比對這些事件記錄」，不是 C# 型別持有的物件參考。
PID 或 TID 可能重複使用，因此比對時需考慮時間與生命週期。

### 程序與執行緒事件

```mermaid
classDiagram
direction LR

class ProcessInfo {
  +ProcessId
  +ParentId
  +TimeStamp
}
class ProcessTerminateInfo {
  +ProcessId
  +TimeStamp
}
class ProcessCounterEventInfo {
  +ProcessId
  +Timestamp
}
class ThreadStartStopEventInfo {
  +ProcessId
  +ThreadId
  +Timestamp
}
class ThreadSetNameEventInfo {
  +ProcessId
  +ThreadId
  +Name
}
class CSwitchEventInfo {
  +OldThreadId
  +NewThreadId
  +OldProcessId : null
  +NewProcessId : null
}
class ReadyThreadEventInfo {
  +ReadiedThreadId
  +ReadyingThreadId
  +ReadyingProcessId
}
class ProfileEventInfo {
  +ProcessId : Header
  +ThreadId : Header
  +Timestamp
}
class StackWalkEventInfo {
  +ProcessId : StackProcess
  +ThreadId : StackThread
  +EventTimestamp
  +Addresses[]
}

ProcessInfo ..> ProcessInfo : ParentId 對應 ProcessId（需依時間比對）
ProcessInfo ..> ProcessTerminateInfo : ProcessId
ProcessInfo ..> ProcessCounterEventInfo : ProcessId
ProcessInfo ..> ThreadStartStopEventInfo : 酬載 ProcessId
ThreadStartStopEventInfo ..> ThreadSetNameEventInfo : ProcessId + ThreadId
ThreadStartStopEventInfo ..> CSwitchEventInfo : ThreadId 對應 Old/NewThreadId
ThreadStartStopEventInfo ..> ReadyThreadEventInfo : ThreadId 對應 Readied/ReadyingThreadId
ThreadStartStopEventInfo ..> ProfileEventInfo : PID/TID 候選比對；Profile 使用標頭脈絡
StackWalkEventInfo ..> ProfileEventInfo : 比對時使用 EventTimestamp + 原始 PID/TID
```

依 Microsoft MOF 定義，`StackWalkEventInfo` 透過 EventTimestamp 和原始
StackProcess／StackThread 對應到原事件；原事件不一定是 profile 事件。
`CSwitchEventInfo` 的 C# 宣告中有可選的程序 ID 屬性，但 `ParseCSwitchPayload`
不會設定它們；實際解析出的相依欄位是 Old/NewThreadId。

### 其他以 PID 比對的候選關係

這些是欄位比對，不是物件參考。酬載中的 ID 通常識別受影響的程序；標頭 ID 則識別
寫入事件時所處的脈絡。

```mermaid
classDiagram
direction LR

class ProcessInfo {
  +ProcessId
  +TimeStamp
}
class ServiceSnapshotEventInfo {
  +ProcessId
  +ServiceName
}
class ServiceStatusChangeEventInfo {
  +ProcessId : 酬載
  +ServiceManagementThreadId : 標頭 TID
  +ServiceName
}
class TcpIpTransferEventInfo {
  +ProcessId : 酬載 PID
  +Timestamp
}
class TcpIpControlEventInfo {
  +ProcessId : 酬載 PID
  +Timestamp
}
class WmiActivityEventInfo_17 {
  +ProcessId : 酬載
}
class WmiActivityEventInfo_5857 {
  +ProcessID : 酬載
}
class KernelPowerEventInfo_63 {
  +Pid : 酬載
  +AppName
}
class ThreadStartStopEventInfo {
  +ThreadId : 酬載
}

ProcessInfo ..> ServiceSnapshotEventInfo : ProcessId + 追蹤時間
ProcessInfo ..> ServiceStatusChangeEventInfo : 酬載 ProcessId + 追蹤時間
ProcessInfo ..> TcpIpTransferEventInfo : 要求 PID + 追蹤時間
ProcessInfo ..> TcpIpControlEventInfo : 要求 PID + 追蹤時間
ProcessInfo ..> WmiActivityEventInfo_17 : 酬載 ProcessId + 追蹤時間
ProcessInfo ..> WmiActivityEventInfo_5857 : 酬載 ProcessID 候選比對
ProcessInfo ..> KernelPowerEventInfo_63 : 酬載 Pid 候選比對
ThreadStartStopEventInfo ..> ServiceStatusChangeEventInfo : 管理 TID 對應 ThreadId
```

`TcpIpControlEventInfo` 的 Fail Opcode 沒有解析 PID／連接埠，因此不能使用上圖的程序
關聯。WMI 用戶端程序 ID 不列為直接程序關聯：這些欄位也包含用戶端電腦脈絡，可能
描述遠端用戶端。`ImageLoadEventInfo` 同樣同時包含酬載 ProcessId（映像目標）和標頭
ThreadId（事件脈絡）；不可將兩者視為等價的擁有者識別鍵。

### 檔案、磁碟、映像與硬錯誤事件

```mermaid
classDiagram
direction LR

class ProcessInfo {
  +ProcessId
  +TimeStamp
}
class ThreadStartStopEventInfo {
  +ThreadId
  +Timestamp
}
class FileIOEventInfo {
  +FileObject
  +Irp
  +FileName
  +Timestamp
}
class DiskIoCompleteEventInfo {
  +FileObject
  +Irp
  +IssuingThreadId
  +HeaderProcessId
  +HeaderThreadId
}
class HardFaultEventInfo {
  +ThreadId
  +FileObject
  +Timestamp
}
class ImageLoadEventInfo {
  +ProcessId
  +ImageBase
  +Timestamp
}
class ImagePdbIdentityEventInfo {
  +ImageBase
  +PdbGuid
  +PdbAge
}

ProcessInfo ..> ImageLoadEventInfo : 酬載 ProcessId + 映像生命週期
FileIOEventInfo ..> DiskIoCompleteEventInfo : FileObject（FileIo_Name 記錄）
DiskIoCompleteEventInfo ..> ThreadStartStopEventInfo : IssuingThreadId 對應 ThreadId
HardFaultEventInfo ..> FileIOEventInfo : FileObject 候選比對
ImageLoadEventInfo ..> ImagePdbIdentityEventInfo : ImageBase 候選比對
```

Microsoft 文件指出，`FileIo_Name.FileObject` 可用來比對磁碟 I/O 的 FileObject。
文件也指出 IRP 可識別 I/O 活動；但此 ETL 讀取器目前不派發 DiskIo 初始化 Opcode，
因此圖中不宣稱讀取器會輸出初始化與完成事件配對。上圖的 `ImageBase` 和
HardFault `FileObject` 關聯是欄位比對候選，不是 C# 導覽屬性。

### 服務、WMI 活動、記憶體快照與電源計量器

```mermaid
classDiagram
direction LR

class ServiceStatusChangeEventInfo {
  +ServiceName
  +ProcessId
  +ServiceManagementThreadId
}
class ServiceSnapshotEventInfo {
  +ServiceName
  +ProcessId
  +ProcessName
}
class ServiceGroupEventInfo {
  +GroupName
  +ThreadId
}
class ServiceMainEventInfo {
  +ServiceName
}
class WmiActivityEventInfo_11 {
  +CorrelationId
  +GroupOperationId
  +OperationId
}
class WmiActivityEventInfo_12 {
  +GroupOperationId
}
class WmiActivityEventInfo_22 {
  +CorrelationId
  +GroupOperationId
  +OperationId
}
class WmiActivityEventInfo_24 {
  +GroupOperationId
}
class WmiActivityEventInfo_5858 {
  +Id
  +ClientProcessId
  +Component
  +Operation
  +ResultCode
}
class WmiActivityEventInfo_16 {
  +OperationId
  +ErrorId
}
class WmiActivityEventInfo_13 {
  +OperationId
  +ResultCode
}
class WmiActivityEventInfo_100 {
  +ComponentName
  +FileName
}
class WmiActivityEventInfo_101 {
  +ComponentName
  +ErrorId
}
class WmiActivityEventInfo_20 {
  +OperationID
  +ClientProcessId
  +ClientMachineFQDN
}
class MemoryWorkingSetSnapshotEventInfo {
  +Processes[]
}
class ProcessWorkingSetEntry {
  +ProcessId
}
class ProcessInfo {
  +ProcessId
  +TimeStamp
}
class SystemConfigPnPEventInfo {
  +ServiceName
  +DeviceId
}
class PowerMeterPollingEventInfo_2 {
  +MeterId
  +ChannelName
}
class PowerMeterPollingEventInfo_3 {
  +MeterId
  +Value
}
class PowerMeterPollingEventInfo_4 {
  +MeterId
  +AbsoluteEnergy
}

ServiceStatusChangeEventInfo ..> ServiceGroupEventInfo : 管理 TID 對應 ThreadId
ServiceStatusChangeEventInfo ..> ServiceMainEventInfo : ServiceName
ServiceSnapshotEventInfo ..> ServiceStatusChangeEventInfo : ServiceName 候選比對
SystemConfigPnPEventInfo ..> ServiceStatusChangeEventInfo : ServiceName 候選比對
WmiActivityEventInfo_11 ..> WmiActivityEventInfo_12 : GroupOperationId
WmiActivityEventInfo_11 ..> WmiActivityEventInfo_22 : CorrelationId + 操作 ID
WmiActivityEventInfo_11 ..> WmiActivityEventInfo_24 : GroupOperationId
MemoryWorkingSetSnapshotEventInfo *-- ProcessWorkingSetEntry : Processes[]
ProcessInfo ..> ProcessWorkingSetEntry : ProcessId
PowerMeterPollingEventInfo_2 ..> PowerMeterPollingEventInfo_3 : MeterId
PowerMeterPollingEventInfo_2 ..> PowerMeterPollingEventInfo_4 : MeterId
```

上圖中的服務／WMI／PID 關聯都是欄位比對候選；快照的 Processes 陣列則是真正內含的
值集合。WMI 的 ID 不一定都能互相比對：只有當兩種酬載都包含該識別碼，且位於提供者
的操作範圍內時，才可進行比對。此解析器中的電源計量器事件 2／3／4 共用 MeterId；
事件 2 提供通道名稱，事件 4 提供累計能量樣本。

### 其他已解析型別（無已確認的跨型別關聯）

檔案與磁碟型別已列於「檔案、磁碟、映像與硬錯誤事件」圖；TCP/IP 型別已列於
「其他以 PID 比對的候選關係」圖。以下類別也會由解析器產生，但目前沒有可確認的
跨型別關聯，因此以沒有連線的節點呈現。沒有連線不代表沒有解析該型別。

```mermaid
classDiagram
direction TB

class EVENT_RECORD {
  +EventHeader
  +UserData
}
class CorrelationEventInfo {
  +ActivityId
  +RelatedActivityId
}
class SystemConfigEventInfo {
  +Opcode
  +Version
  +Properties
}
class SystemPowerEventInfo {
  +ProviderId
  +EventId
  +Kind
}
class ProcessorDeliveredPerformanceEventInfo {
  +Group
  +Number
  +DeliveredPerformance
}
class MemoryUtilizationEventInfo {
  +Timestamp
  +PriorityLevels
  +InUsePageCount
}
class InterruptEventInfo {
  +Processor
  +Routine
  +Timestamp
}
class DpcEventInfo {
  +Processor
  +Routine
  +Timestamp
}
class EnergyEstimationEngineEventInfo_14 {
  +CpuId
  +Energy
}
class EnergyEstimationEngineEventInfo_18 {
  +Component
  +EnergyDelta
}
class EnergyEstimationEngineEventInfo_33 {
  +SruWorkItemType
  +ProviderState
  +DeviceState
}
class EnergyEstimationEngineEventInfo_35 {
  +DeltaStandbyTotal
  +DeltaDripsTotal
}
class EnergyEstimationEngineEventInfo_37 {
  +AppName
  +TimeInMSec
}
class KernelAcpiEventInfo_FrequentAmlMethod {
  +AmlMethodName
  +Frequency
}
class KernelAcpiEventInfo_AmlMethodTrace {
  +AmlMethodName
  +AmlElapsedTime
}
class KernelAcpiEventInfo_TemperatureNotification {
  +ThermalZoneDeviceInstance
  +_TMP
  +_PSV
}
class KernelAcpiEventInfo_TemperatureChange {
  +ThermalZoneDeviceInstance
  +Temperature
}
class KernelClassicEventInfo {
  +ProviderId
  +Fields
}
class ManifestEventInfo {
  +ProviderId
  +Fields
  +Payload
}
class UsbEventInfo {
  +ProviderId
  +Fields
  +Payload
}
class DxgKrnlEventInfo {
  +HeaderProcessId
  +HeaderThreadId
  +Payload
}

EVENT_RECORD ..> CorrelationEventInfo : 同一筆輸入記錄的關聯中繼資料
```

`EVENT_RECORD` 是輸入結構，不是解析器輸出的事件型別。`CorrelationEventInfo` 由同一
筆輸入記錄建立；其餘未連線類別表示目前沒有確認可用的跨型別欄位鍵。Manifest、USB
和 DxgKrnl 類別是動態／原始酬載封裝，不代表已解析出其所屬裝置或 GPU 物件。

### 尚未確認領域物件關聯的型別

以下是目前 `OnEventRecord` 路徑中各自獨立解析的酬載。部分型別有上圖列出的候選欄位，
但目前檢視的程式碼／結構描述並未證明它們是領域物件外鍵或穩定的配對鍵：

- `SystemConfigEventInfo`、`SystemConfigPnPEventInfo`、`SystemPowerEventInfo`
- `ProcessorDeliveredPerformanceEventInfo`
- `MemoryUtilizationEventInfo`
- `InterruptEventInfo`, `DpcEventInfo`
- `TcpIpTransferEventInfo`、`TcpIpControlEventInfo`：PID 可與程序生命週期比對，
  但沒有解析穩定的連線識別碼來配對傳輸／控制記錄。
- `EnergyEstimationEngineEventInfo_14`、`_18`、`_33`、`_35`、`_37`：各事件酬載
  彼此獨立；不可推定 Event 37 的標頭 PID 就是 AppName 所屬程序。
- `KernelAcpiEventInfo_FrequentAmlMethod`, `_AmlMethodTrace`,
  `_TemperatureNotification`, `_TemperatureChange`
- `KernelClassicEventInfo`
- `ManifestEventInfo`、`UsbEventInfo`、`DxgKrnlEventInfo`：動態／原始酬載封裝。

## 尚未釐清的對應與未使用的輔助程式

### Process Opcode 11

`ProcessProcessEvent` 將 Process 提供者 Opcode 11 對應到 `ProcessTerminateInfo`。
Microsoft 的 `Process_V2` MOF 頁面列出 Start／End／DCStart／DCEnd，以及事件型別 39
（`Defunct`），但沒有列出 Opcode 11 的此種對應。此列是程式碼中觀察到的對應，並非
經 MSDN 證實的等價關係；仍需提供者／版本特定的證據才能釐清。

### 此路徑不會輸出的已宣告型別

- `DiskIoEventInfo` 和 `DiskIoOperation` 雖在檔案中宣告，但不會由目前啟用的
  `OnEventRecord` 路徑派發。`ProcessDiskIoEvent` 呼叫已註解。
- `DiskIoOperationCompleted` 雖有宣告，但目前讀取器路徑沒有呼叫它。
- 目前啟用的 DiskIo 分支不處理 DiskIo TypeGroup2 初始化 Opcode；只派發完成事件
  Opcode 10、11 和 14。
- 這裡不會呼叫 `ProcessFileIoEvent`。目前啟用的 FileIO 分支會直接建立
  `FileIOEventInfo`。
- `ImageLoadEventInfoRef` 和 `TryParseImageLoadPayloadRef` 雖有宣告，但目前啟用的
  Image 提供者分支不使用它們，而是輸出 `ImageLoadEventInfo`。
- WMI EventId 50 明確不處理；未知的 WMI ID 只會記錄結構描述資訊。

## 程式碼與結構描述參考

### 儲存庫程式碼

- [`EtlFileReader.cs`](./EtlFileReader.cs)：`OnEventRecord` 從第 3102 行開始；
  程序分流在第 4936 行；磁碟完成事件解析器在第 5597 行；TCP/IP 解析器在第 5641 行；
  CSwitch 解析器在第 5834 行；StackWalk 解析器在第 5924 行。
- [`UsbDataModels.cs`](./UsbDataModels.cs)：USB 提供者列舉、逐筆事件酬載、動態欄位模型和 TDH 解碼器。
- [`TraceSession.cs`](./TraceSession.cs)：USB／相機提供者 GUID 與監控設定。
- [`GpuDataModels.cs`](./GpuDataModels.cs)：`SystemConfigPnPEventInfo` 和 `DxgKrnlEventInfo`。
- [`ManifestEventModels.cs`](./ManifestEventModels.cs)：`ManifestEventInfo`。

### Microsoft Learn／MSDN

- [EVENT_RECORD](https://learn.microsoft.com/windows/win32/api/evntcons/ns-evntcons-event_record)
  與 [EVENT_HEADER](https://learn.microsoft.com/windows/win32/api/evntcons/ns-evntcons-event_header)
- [EVENT_HEADER_EXTENDED_DATA_ITEM](https://learn.microsoft.com/windows/win32/api/evntcons/ns-evntcons-event_header_extended_data_item)
- [Process_V2](https://learn.microsoft.com/windows/win32/etw/process-v2) 與
  [Process_V2_TypeGroup1](https://learn.microsoft.com/windows/win32/etw/process-v2-typegroup1)
- [Thread_V2_TypeGroup1](https://learn.microsoft.com/windows/win32/etw/thread-v2-typegroup1)
- [CSwitch](https://learn.microsoft.com/windows/win32/etw/cswitch) 與
  [StackWalk_Event](https://learn.microsoft.com/windows/win32/etw/stackwalk-event)
- [DiskIo_TypeGroup1](https://learn.microsoft.com/windows/win32/etw/diskio-typegroup1),
  [DiskIo_TypeGroup2](https://learn.microsoft.com/windows/win32/etw/diskio-typegroup2),
  [DiskIo_TypeGroup3](https://learn.microsoft.com/windows/win32/etw/diskio-typegroup3),
  以及 [FileIo_Name](https://learn.microsoft.com/windows/win32/etw/fileio-name)
- [Image_Load](https://learn.microsoft.com/windows/win32/etw/image-load)
- [TcpIp_V0_TypeGroup1](https://learn.microsoft.com/windows/win32/etw/tcpip-v0-typegroup1)
- [追蹤 WMI 活動](https://learn.microsoft.com/windows/win32/wmisdk/tracing-wmi-activity)
- [Windows USB event tracing](https://learn.microsoft.com/windows-hardware/drivers/usbcon/usb-event-tracing-for-windows)
- [USB host-side driver architecture](https://learn.microsoft.com/windows-hardware/drivers/usbcon/usb-3-0-driver-stack-architecture)
- [Using activity ID GUIDs in USB ETW traces](https://learn.microsoft.com/windows-hardware/drivers/usbcon/using-usb-etw)
- [EVENT_DESCRIPTOR](https://learn.microsoft.com/windows/win32/api/evntprov/ns-evntprov-event_descriptor)
- [TdhGetEventInformation](https://learn.microsoft.com/windows/win32/api/tdh/nf-tdh-tdhgeteventinformation)
- [EVENT_PROPERTY_INFO](https://learn.microsoft.com/windows/win32/api/tdh/ns-tdh-event_property_info)
