# `OnEventRecord` 解析的事件型別與欄位相依關係

本文盤點 `EtlFileReader.OnEventRecord` 直接建立或派發的事件酬載型別，不包含
其他程式碼後續彙整出的物件。

FileIO 與 DiskIO 的回呼、配對生命週期、派發與酬載解析分別位於
`EtlFileReader.FileIo.cs` 與 `EtlFileReader.DiskIo.cs`。主檔以可省略的
partial void hook 呼叫，在原本位置派發；FileIO 仍先呼叫通用事件、再呼叫
強型別事件、最後呼叫配對操作。DiskIO 完成事件仍先呼叫完成回呼、再呼叫
配對回呼與舊版操作回呼。

### 可選 I/O 建置範圍

`QSoft.ETW.ModuleBuildChecks` 提供來源編譯矩陣：以 `dotnet build
QSoft.ETW.ModuleBuildChecks\QSoft.ETW.ModuleBuildChecks.csproj -p:IoModule=FileIo`
建置僅啟用 FileIO；`IoModule=DiskIo` 僅啟用 DiskIO，`Both`（預設）啟用兩者，
`None` 不啟用兩者。預設矩陣包含 **QSoft.ETW 目錄中其他所有 `.cs`**；
加上 `-p:MinimalSources=true` 可改為僅編譯以下最小來源組合，並同樣使用
`IoModule=None`、`FileIo`、`DiskIo` 或 `Both` 切換：

- Core：`EtlFileReader.cs`。
- Core + FileIO：上述核心加 `EtlFileReader.FileIo.cs`。
- Core + DiskIO：上述核心加 `EtlFileReader.DiskIo.cs`。
- Core + FileIO + DiskIO：上述兩個 I/O 檔案與核心。
- Full：所有 `QSoft.ETW/*.cs`（預設矩陣的 `IoModule=Both`）。

各 I/O 檔案包含自己的事件型別、配對器與 `EtlReadResult` partial 欄位；
完整組合保留既有 public 型別與 API。不啟用某模組時，該模組的型別、回呼與
`EtlReadResult` I/O 欄位也不提供。核心仍包含各 provider 的識別常數、有序分流判斷
及可省略的 partial hook；不是完全與 provider 無關的核心。
聚合 plugin 仍須其訂閱的模組。

`QSoft.ETW.IoOrderChecks` 可接收同時包含 FileIO 和 DiskIO 的實際 ETL，驗證
上述回呼順序及配對路徑；測試需要適用的 Windows 環境及追蹤檔。以
`health-results\20261223_142611\capture.etl` 測得 FileIO 514,074 筆、強型別
514,034 筆、配對 221,228 筆；DiskIO 完成及配對各 3,531 筆，與重構前一致。
單一追蹤檔不能涵蓋所有事件版本或 payload。

`QSoft.ETW.ModuleRuntimeChecks` 實際編譯並執行上述四種最小來源組合；例如先執行
`dotnet build QSoft.ETW.ModuleRuntimeChecks\QSoft.ETW.ModuleRuntimeChecks.csproj -t:Rebuild -p:IoModule=DiskIo`，
再用 `dotnet QSoft.ETW.ModuleRuntimeChecks\bin\Debug\net10.0-windows7.0\QSoft.ETW.ModuleRuntimeChecks.dll 路徑\capture.etl`
檢查事件及配對回呼。切換 `IoModule` 時須重新建置；執行 I/O 組合需使用含對應事件的 ETL。

其他 provider 的事件模型、回呼及解析位於各自的 `EtlFileReader.<module>.cs`。
核心內的有序派發呼叫可省略的 partial hook，不再需要 `OtherProviders` 檔；
未包含的 hook 不執行。順序保持 Correlation／Manifest、早期 provider、FileIO、
KernelClassic、DiskIO 或其他 provider；PerfInfo 未處理 opcode 繼續向下分派。
`ImageLoadRef` 與 `KernelPower` 既有未派發行為不變。

### 其他 provider 最小來源及執行檢查

以下每組都需要 `EtlFileReader.cs`，再加列出的檔案（專案需啟用 unsafe、implicit
usings、nullable，並使用支援目前語法的 .NET SDK）：

- **兩檔**：`EtlFileReader.<module>.cs`，module 為 `Network`、`StackWalk`、`Gpu`、
  `Wmi`、`Process`、`Thread`、`PerfInfo`、`Memory`、`Image`、`Service`、`Power` 或 `SystemConfig`。
- **Usb 或 ManifestKernel**：對應的 `EtlFileReader.Usb.cs` 或
  `EtlFileReader.ManifestKernel.cs`，另加 `EtlManifestDecoder.cs`；兩者共用 manifest
  解碼器、schema cache 與欄位緩衝，不可各複製一份。
- `Service` 的一般服務事件可單獨使用；要收到 `ServiceSnapshot` 還需同時包含
  `SystemConfig`。聚合 plugin 另需其訂閱的所有 provider 及相關模型。

`EtlReadResult` 的 Thread、PerfInfo 及 SystemConfig 專屬欄位隨模組提供。
跨功能衍生模型位於 `EtlDerivedDataModels.cs`；`EtlAnalysisResult` 與
`EtlReadResult.Analysis` 位於 `EtlReaderPlugins.cs`，不屬於原始事件解析核心。
完整組合維持原本型別完整名稱及種類；未包含模組時不提供該模組的事件與專屬結果欄位。

聚合分析 plugin 的精確來源見 `QSoft.ETW.ModuleBuildChecks\AnalysisSources.props`；例如以
`-p:MinimalSources=true -p:IoModule=None -p:AnalysisSources=true` 編譯，
必要時另以 `GpuSources`、`UsbSources`、`InterruptSources` 選入相關聚合來源。

例如以 `dotnet build QSoft.ETW.ProviderBuildChecks\QSoft.ETW.ProviderBuildChecks.csproj
-t:Rebuild -p:MinimalSources=true -p:Only=Network` 編譯精確來源；可將 `Only`
改為上列任一 module。預設不指定 `MinimalSources` 時，`Only`／`Omit` 檢查的是
含共用來源、排除聚合 plugin 的較大組合，不等於最小來源。

要在 Windows 實際跑單一模組回呼，可用 `dotnet run --project
QSoft.ETW.ProviderBuildChecks\QSoft.ETW.ProviderBuildChecks.csproj
-p:MinimalSources=true -p:Only=Thread -p:SmokeTest=true -- 路徑\capture.etl
--require-events`；不保證追蹤檔含所選事件時可省略最後一個參數。此檢查只訂閱
該模組代表性回呼；StackWalk 另執行合成事件的派發與欄位斷言。這些檢查不等於
所有事件版本與欄位都已驗證。

`QSoft.ETW.ManifestUsbChecks` 以最小來源同時訂閱 USB provider 的 manifest 和 USB
回呼，對照同一事件的派發順序、payload 與解碼欄位。執行時需提供含 USB 或相機事件的 ETL。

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
| USB／相機 provider 符合 `TryGetUsbEventProvider`；已訂閱 `Usb`（明細見下節） | `UsbEventInfo` | USB provider 事件共用這個原始回呼型別；含 provider/event descriptor、中繼資料、TDH 解碼的 `Fields` 和原始 `Payload`。`Fields` 與酬載檢視只在回呼期間有效。 |
| SystemConfig 提供者；結構描述可用；已訂閱 `SystemConfigRecord` | `SystemConfigEventInfo` | Opcode、Version、Timestamp 和純量 `Properties`。符合條件的提供者記錄會先產生此型別，再進入下方專用的 SystemConfig 處理。 |
| SystemConfig Opcode 10；結構描述含可用的 `MemSize` 和 `PageSize` | 不產生 event-info 型別；寫入 `EtlReadResult` 中繼資料 | 設定 `UsableMemorySizeBytes` 和 `MemoryPageSizeBytes`。這是副作用，不是另一種解析出的事件型別。 |
| SystemConfig Opcode 15；已訂閱 `ServiceSnapshot` | `ServiceSnapshotEventInfo` | 酬載中的 ProcessId、服務狀態／名稱／顯示名稱、ProcessName 和 LoadOrderGroup。 |
| SystemConfig Opcode 22；已訂閱 `SystemConfigPnP` | `SystemConfigPnPEventInfo` | DeviceId、描述／易記名稱、PDO 名稱和 ServiceName。定義於 `EtlFileReader.SystemConfig.cs`；沒有指向服務或程序的物件參考。 |
| 提供者符合 `SystemPowerEvents.IsPowerProvider`；EventId 可由 `TryGetKind` 對應；已訂閱 `SystemPowerStateChange` | `SystemPowerEventInfo` | ProviderId、EventId、Kind、標頭 PID/TID 和純量屬性字典。此分支會直接返回，不再進入後續分流。 |
| Kernel Processor Power 提供者；EventId 19；已訂閱 `ProcessorIdleAccounting` | `ProcessorIdleAccountingEventInfo` | Version 0–2 的 Group、Number、ResetCount、StartTime 與各狀態時間；僅解析這些統計欄位。無效或不支援的資料透過 `ProcessorIdleAccountingDecodeFailed` 通知。 |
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
| DxgKrnl 提供者；已訂閱 `DxgKrnl` | `DxgKrnlEventInfo` | 標頭 PID/TID、處理器、事件中繼資料和原始酬載範圍。這是提供者事件封裝，不是已解碼的介面卡／裝置物件圖。 |
| DxgKrnl 提供者；已訂閱 `GpuEvent` | `IGpuEvent` | 依 event ID 解碼 collector 使用的欄位：Adapter、Device、Context、Process、Associate、DMA／Queue、Node、Segment、Residency、Usage、Performance；`Header` 保留版本及標頭。未知或截斷時回報 `GpuUnparsedEvent`；Device 可選尾端截斷時沿用零值。版本版面沿用既有實作，非所有版本均已驗證。原始 `DxgKrnl` 保持不變。 |
| FileIO 提供者；已訂閱通用 `FileIO` 回呼；結構描述／屬性解碼成功 | `FileIOEventInfo` | 每筆可解碼記錄的通用 DTO；含標頭 PID/TID、`Fields`、可選 FileObject／Irp／FileKey／operation TID、offset／size／flags、create／directory／status 欄位。`ResolvedFileName` 由 reader 關聯後補入，可能為 null。 |
| FileIO 提供者；已訂閱相符的強型別 FileIO 回呼；欄位解碼成功且 opcode 對應 | `FileIoNameEventInfo`、`FileIoCreateEventInfo`、`FileIoSimpleOpEventInfo`、`FileIoReadWriteEventInfo`、`FileIoInfoEventInfo`、`FileIoDirectoryEventInfo`、`FileIoOperationEndEventInfo` | `EtlFileReader` 從同筆通用 DTO 依 opcode 投影的回呼資料；對應 Microsoft FileIO MOF 欄位，不是額外的 ETW 記錄。各類型與成員見 FileIO 明細。 |
| ALPC 提供者，或 PerfInfo Opcode 51／52；已訂閱 `KernelClassicEvent`；屬性解碼成功 | `KernelClassicEventInfo` | ProviderId、標頭 PID/TID、事件中繼資料和複製出的 Fields 字典。 |
| Process 提供者；Opcode 1、2、3 或 4 | `ProcessInfo` | 酬載中的 ProcessId、ParentId、SessionId、映像／命令列和其他程序欄位。Opcode 決定呼叫 Start／Stop／DCStart／DCStop 哪個回呼。 |
| Process 提供者；Opcode 11 | `ProcessTerminateInfo` | 酬載中的 ProcessId 和時間戳。程式碼確實有此對應，但與此處查閱的 Process_V2 MOF 事件型別清單不符；請參閱[尚未釐清的對應](#process-opcode-11)。 |
| Process 提供者；Opcode 32 或 33 | `ProcessCounterEventInfo` | 酬載中的 ProcessId、事件中繼資料和程序記憶體／計數器數值。 |
| DiskIo 提供者；Opcode 10、11 或 14；已訂閱完成或配對回呼；結構描述可用 | `DiskIoCompleteEventInfo` | 標頭 PID/TID、讀寫／Flush 欄位、可選的 IssuingThreadId。`*Value` 欄位區分缺失與零；Flush 沒有傳輸大小、位移或 FileObject。 |
| DiskIo 提供者；Opcode 12、13 或 15；已訂閱 `DiskIoInit` 或配對回呼 | `DiskIoInitEventInfo` | 起始事件的 Irp 和可選 IssuingThreadId；需錄製 `DISK_IO_INIT`。 |
| DiskIo 提供者；Opcode 34、35、37、52 或 53；已訂閱 `DiskIoDriver` | `DiskIoDriverEventInfo` | 依事件 schema 解析 driver 程式位址、IRP、UniqMatchId 等可選欄位；需錄製 `DRIVER`。 |
| DiskIo 提供者；Opcode 16；已訂閱 `DiskIoRedirected` | `DiskIoRedirectedEventInfo` | RedirectedInit 原始 payload；Microsoft 文件未列明 schema，payload 只在回呼期間有效。 |
| Microsoft-Windows-Disk／StorPort；已訂閱 `Disk`／`StorPort` | `StorageEventInfo` | 依各自 manifest 解碼裝置、狀態、延遲與逐筆 I/O；詳見儲存堆疊明細。 |
| TCP 或 UDP 提供者；Opcode 10、11、26 或 27；已訂閱 `TcpIpTransfer` | `TcpIpTransferEventInfo` | 相容回呼：payload PID、大小、連接埠、協定與方向；舊的缺欄位預設值語意不變。 |
| TCP 提供者；控制 Opcode 可識別；已訂閱 `TcpIpControl` | `TcpIpControlEventInfo` | 相容回呼：Connect／Disconnect／Retransmit／Accept／Reconnect 或 Fail；Fail 的 `FailureCode` 依 uint16 讀取，其 PID／連接埠仍為預設值，`AddressFamily` 為 null。 |
| TCP／UDP 已訂閱下列強型別回呼 | `NetworkPacketEventInfo`、`NetworkFailEventInfo` | 直接讀取同一筆記錄的 TDH schema，欄位及覆蓋範圍見下節。 |
| Microsoft-Windows-TCPIP；已訂閱 `TcpipDiagnostic` | `TcpipDiagnosticEventInfo` | 常用連線、端點、重傳、路由與位址診斷；詳見下節。 |
| Microsoft-Windows-Audio；已訂閱 `Audio` | `AudioEventInfo` | 依 TDH manifest 解碼，提供 `Kind`、有型別的 `Fields` 屬性，以及其他事件的原始欄位；詳見 Audio 明細。 |
| Microsoft-Windows-MMCSS；已訂閱 `Mmcss` | `MmcssEventInfo` | 排程、執行緒、優先權和 task 事件；提供 manifest 欄位及未知事件的原始 payload，詳見 MMCSS 明細。 |
| Microsoft-Windows-WHEA-Logger；已訂閱 `Whea` | `WheaEventInfo` | 硬體錯誤事件、manifest 欄位及原始 payload；詳見 WHEA 明細。 |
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

### Network 強型別事件

需啟用 `EVENT_TRACE_FLAG_NETWORK_TCPIP`，以 TCP／UDP provider 和 opcode 分派：

| 回呼 | Opcode | 資料 |
|---|---|---|
| `TcpIpPacket` | TCP 10／26 Send、11／27 Receive | `NetworkPacketEventInfo` |
| `UdpIpTransfer` | UDP 10／26 Send、11／27 Receive | `NetworkPacketEventInfo`；亦可沿用 `TcpIpTransfer` 並篩選 `Protocol == Udp`。 |
| `TcpIpConnection` | 12／28 Connect、13／29 Disconnect、15／31 Accept、16／32 Reconnect | `NetworkPacketEventInfo`；Connect／Accept 額外讀取 mss、sackopt、tsopt、wsopt、rcvwin 及兩個 winscale。 |
| `TcpIpRetransmit` | TCP 14／30 | `NetworkPacketEventInfo` |
| `TcpIpCopy` | TCP 18／34 | `NetworkPacketEventInfo`，`Kind == Copy`，不當成 Send 或送往舊 Transfer。 |
| `TcpIpFail`、`UdpIpFail` | 對應 provider 的 17 | `NetworkFailEventInfo`，`RawProto` 和 `FailureCode` 是可空 uint16；`AddressFamily` 保留未知數值而非假設 IPv4。 |

訂閱舊及新回呼時，先執行原本的 `TcpIpTransfer`／`TcpIpControl`，再執行對應的新回呼；
舊 Control 的 Fail `IsIPv6` 維持 false 相容語意，不能據此判斷家族，請用 `TcpIpFail`。
`NetworkAddressFamily` 的 IPv4／IPv6 分別為 Windows AF_INET 2／AF_INET6 23。
新資料包含 `Version`、opcode、payload PID／size、來源和目的 `IPAddress`、主機序連接埠、
seqnum 和依事件指標寬度讀取的 connid；TCP Send 的 `SendStartTime`／`SendEndTime` 是未轉換的原始值。
任何缺欄或 TDH 讀取失敗均為 null；全零 IP 位址仍是來源位址，不代表缺失。IPv6 沒有 scope ID。
UDP V0 的 `size`／`dsize` 分別是來源／目的封包大小，`AddressObjectContext` 保留 context，
不將其轉作 PID。V0／V1 schema 比 V2 欄位少，實際仍依該筆事件的 TDH schema，
並非保證所有版本皆有全部欄位；未知 opcode 不分派。這些事件不自動進行跨事件連線配對。
所提供的 capture 中，部分 V2 IPv4 記錄的 TDH `connid` 屬性讀取失敗（例如 TCP Copy
payload 為 28 bytes、TDH 描述 pointer 為 8 bytes），因此 `ConnectionId` 為 null；
不從不足或不一致的版面猜測其值。

第一手來源：[TCP](https://learn.microsoft.com/windows/win32/etw/tcpip)、
[UDP](https://learn.microsoft.com/windows/win32/etw/udpip)、
[TCP Fail](https://learn.microsoft.com/windows/win32/etw/tcpip-fail)、
[UDP Fail](https://learn.microsoft.com/windows/win32/etw/udpip-fail)、
[TCP TypeGroup1](https://learn.microsoft.com/windows/win32/etw/tcpip-typegroup1)、
[TypeGroup2](https://learn.microsoft.com/windows/win32/etw/tcpip-typegroup2)、
[TypeGroup3](https://learn.microsoft.com/windows/win32/etw/tcpip-typegroup3)、
[TypeGroup4](https://learn.microsoft.com/windows/win32/etw/tcpip-typegroup4)、
[SendIPv4](https://learn.microsoft.com/windows/win32/etw/tcpip-sendipv4)、
[SendIPv6](https://learn.microsoft.com/windows/win32/etw/tcpip-sendipv6)、
[UDP TypeGroup1](https://learn.microsoft.com/windows/win32/etw/udpip-typegroup1)、
[TypeGroup2](https://learn.microsoft.com/windows/win32/etw/udpip-typegroup2)、
[TCP V0](https://learn.microsoft.com/windows/win32/etw/tcpip-v0-typegroup1)、
[TCP V1](https://learn.microsoft.com/windows/win32/etw/tcpip-v1-typegroup1)、
[UDP V0](https://learn.microsoft.com/windows/win32/etw/udpip-v0-typegroup1)、
[UDP V1](https://learn.microsoft.com/windows/win32/etw/udpip-v1-typegroup1)。

### Microsoft-Windows-TCPIP 診斷事件

`WithTcpipDiagnosticMonitoring(keywords)` 啟用 manifest provider，預設選取連線、端點、重傳、丟包、路由與位址診斷 keyword；可指定其他 keyword，0 表示全部，可能大量產生事件。此 provider 不同於 kernel TCP/IP；也不會自動啟用 kernel network flag。

訂閱 `TcpipDiagnostic`；獨立來源組合為 `EtlFileReader.cs`、`EtlFileReader.Network.Tcpip.cs`、`EtlManifestDecoder.cs`。本機 manifest 已分類的事件包括 1001/1013 建立端點、1005–1007 bind 失敗、1008/1009 bind/close、1010–1012 端點建立失敗、1002/1018–1021 連線、1014–1017 accept、1046/1077/1186/1187/1351/1415/1418/1419/1421 重傳診斷、1214/1215/1423/1478 丟包、1127/1128 位址變更及 1145–1147 路由建立／刪除／變更；只分類已知版本。1351 v0 為重傳，v1 為重傳逾時。強型別欄位涵蓋 status、PID、指標、位址、丟包原因／數量、RTT/RTO 原始值及路由欄位；不假設未確認的時間單位。`LocalAddress`／`RemoteAddress` 解析 SOCKADDR IPv4/IPv6，其他二進位位址保留十六進位原始值。指標不是永久識別碼。

其他 ID／版本歸為 Other；保留原始 payload 與共用解碼器能讀出的欄位，未全面實作或驗證所有事件。`IsFullyDecoded` 為 false 代表 schema 不可用或解碼不完整；true 也不代表已解讀所有二進位語意。欄位、Raw 和 Payload 僅在回呼期間有效；其他 manifest 訂閱先呼叫。事件是否出現取決於 keyword、系統及負載。

### Disk／StorPort 儲存堆疊事件

`WithDiskMonitoring()` 與 `WithStorPortMonitoring()` 分別啟用 provider 的預設 keyword；`includeIoDetails: true` 選全部 keyword，包含可能高頻的逐筆 I/O。Disk 預設保留 cache、retry、timeout、reset 的 mask，但在本機 manifest 中後三者沒有對應事件，主要能選到 cache；209 retry 屬於 read/write keyword，預設不會選取。磁碟錯誤診斷應以 StorPort 為主。StorPort 預設包含 Storage-Storport Operational channel 與既有 reset、port notification、pause/resume、retry、timeout、reset keyword。Operational 可選到錯誤摘要、裝置故障等事件，但實際事件量取決於系統和負載；keyword 不保證事件一定產生或低頻。`WithProvider` 對同 GUID 後設定會覆蓋先前設定。

StorPort 已確認的事件版本包括 500 v5／509 v1 逾時、504 v4 錯誤摘要、549 v2／587 v1／591–592 v1 錯誤、535 v3 潛在故障、536／558 v3 裝置故障；其他未分類的事件仍可透過 Raw 取得已解碼欄位。

訂閱 `EtlFileReader.Disk`／`StorPort`，取得 `StorageEventInfo`、強型別 `Fields`、其他已解出 manifest 欄位 `Fields.Raw` 與 `Payload`。獨立來源組合是 `EtlFileReader.cs`、`EtlFileReader.DiskIo.Storage.cs`、`EtlManifestDecoder.cs`；不依賴既有 kernel `DiskIo.cs`。Manifest 訂閱先於專屬回呼。欄位只在存在、型別相容且已解碼時提供；未知 ID／版本歸為 Other。欄位、Raw 和 Payload 僅在回呼期間有效，應複製所需值；`IsFullyDecoded` 為 false 時可能仍有部分欄位。`RequestDuration` 與 `LengthOfTransfer` 不假設單位；`*100ns` 與 `TransferBlocks` 保留 manifest 標示的單位。

這些事件與 kernel DiskIo 在不同層，不能直接加總；IRP 和 OriginalIrp 可能不同、重用或缺失，不自動配對。收不到事件不代表裝置正常。其他 provider 不受影響，可執行 `dotnet run --project ConsoleApp_Test\ConsoleApp_Test.csproj -p:StorageSelfTest=true` 驗證解析，並以 `dotnet run --project ConsoleApp_Test\ConsoleApp_Test.csproj -p:CaptureSettingsSelfTest=true` 驗證擷取設定。

### WHEA-Logger 事件

`TraceSessionBuilder.WithWheaMonitoring()` 啟用 Microsoft-Windows-WHEA-Logger（Verbose、keyword 0），`EtlFileReader.Whea` 接收事件。獨立來源組合為 `EtlFileReader.cs`、`EtlFileReader.Whea.cs`、`EtlManifestDecoder.cs`。若同時訂閱通用 `ManifestEvent`，先呼叫 Manifest。這不是 Kernel-WHEA，也不查詢歷史 System Event Log。

依本機 manifest 的 V0／PCIe V1 分類：1–3 通用、16/17/40/41 PCIe、18/19 處理器、20/21 AMD 北橋、22/23/46–49 記憶體、24–27/42–45 PCI 匯流排或裝置、28/29 ARM。未知 ID／版本不推斷分類或嚴重度；`Disposition` 依已知事件描述而非 ETW Level，其中 `Serious` 不保證系統一定當機。欄位以 manifest 型別解碼，`Fields.Raw` 提供其他欄位。個別欄位缺失、型別不符或未能解碼為 null；有值僅代表取得原始值，**需依各事件的 ValidBits 判斷硬體欄位是否有效**。PCIe V1 不包含 V0 的 RawData；`RawDataHex` 是原始二進位的十六進位表示，未解析 CPER。`IsFullyDecoded` 僅指 manifest 欄位解碼，並不保證資料語意有效。`Fields`、`Fields.Raw` 和 `Payload` 僅在回呼期間有效，應複製所需值。

ETL 只能記錄追蹤期間收到的事件；當機後補報及歷史記錄應另外查詢 System Event Log，兩者不保證完全相同。`dotnet run --project ConsoleApp_Test\ConsoleApp_Test.csproj -p:WheaSelfTest=true` 使用本機 manifest 測試；不會注入硬體錯誤。

### MMCSS 事件

以 `TraceSessionBuilder.WithMmcssMonitoring()` 啟用 Microsoft-Windows-MMCSS provider（Verbose、keyword 0）；以 `EtlFileReader.Mmcss` 接收事件。獨立來源組合為 `EtlFileReader.cs`、`EtlFileReader.Mmcss.cs` 和 `EtlManifestDecoder.cs`；不需要 Audio、USB 或 Manifest Reader。若同時訂閱通用 `ManifestEvent`，先呼叫 Manifest，再呼叫 MMCSS。

| Event ID | 種類 | `MmcssEventFields` 欄位 |
|---|---|---|
| 1 | 優先權變更 | `PayloadProcessId`、`PayloadThreadId`、`Priority`、`TaskIndex` |
| 2、3 | 排程器喚醒／休眠 | `Reason`；休眠另有 `Duration` |
| 5、6 | 服務啟動／停止 | 事件標頭 |
| 7、8 | 執行緒加入／離開 | payload TID、task 名稱及索引、priority、category、flags 或原始 base priority |
| 12、13 | yield／取消 | `TaskIndex`；yield 另有 `Duration`、`PreDuration` |
| 14–16 | multimedia mode、deadline 到期、turbo | `TaskIndex`／`ThreadTag` 或 `TurboEngaged` |
| 17–20 | buffering、pre-deadline、執行緒特性 | payload TID、TaskIndex 或 task 名稱 |

以上依本機 Version 1 manifest；欄位缺失、型別不符或解碼失敗為 null，`Duration`、`PreDuration`、`Reason` 等保留原始值，不假設單位或數值意義。其他 ID 以 `Kind.Other` 回報，`Fields.Raw` 提供已解出欄位；未知 schema 或截斷時 `IsFullyDecoded` 為 false 且可取得 `Payload`。`Fields`、`Fields.Raw` 和 `Payload` 僅在回呼期間有效。標頭 PID／TID 與 payload PID／TID 不一定相同；`TaskIndex` 不保證永久唯一。要分析實際 CPU 排程仍須另外啟用 kernel context switch。

執行 `dotnet run --project ConsoleApp_Test\ConsoleApp_Test.csproj -p:MmcssSelfTest=true` 可用本機 manifest 測試各事件；在 `--` 後提供 ETL 路徑可加跑真實追蹤。

### Audio 事件

訂閱 `EtlFileReader.Audio` 可取得 Microsoft-Windows-Audio 的事件。獨立來源組合需要 `EtlFileReader.cs`、`EtlFileReader.Audio.cs` 和共用的 `EtlManifestDecoder.cs`；不依賴 USB Reader 或 Manifest Reader。若同時訂閱通用 `ManifestEvent`，先呼叫 Manifest，再呼叫 Audio。

| Event ID | 分類 | `AudioEventFields` 欄位範例 |
|---|---|---|
| 18、19 | glitch 門檻、計數 | `AudioDgTerminationCode`、`GlitchCount`、`TimeWindowHns` |
| 20–25 | 串流格式、音量、模式、開始與停止 | `Format`、`SamplingRate`、`AppId`、`PayloadProcessId`、`Category`、`IsExclusiveModeStream` |
| 26–49 | render／capture、跨程序緩衝區及 KS endpoint glitch | 各指標、位置、offset、buffer／frame 數、`DroppedBytes`、`IoctlTimeHns`、`GlitchDuration` |
| 58、61–65 | 音訊裝置 | `DeviceId`、`DefaultDeviceId`、`DeviceName`、`Flow`、`Role`、`NewState` |
| 116、135、140 | Pump 排程、位置修正、處理時間 | deadline、sample／device period、位置修正、`WorkDuration` |
| 142 | Audio Engine glitch | `EngineWritePosition`、`PlayPosition`、`StreamPosition`、`GlitchFrameCount` |
| 150 | Audio Engine endpoint | `SampleRate`、`BitsPerSample`、`Channels`、`Period`、`Latency`、`BufferSize` |

上述欄位依本機 Microsoft-Windows-Audio manifest 定義，會依事件和版本變化；缺失、型別不符或解碼失敗為 null，未標明單位的值不轉換。`WritePosition` 在 42–44 為無號，142 的有號值則以 `EngineWritePosition` 提供。`Kind.Other` 的其他 Audio 事件仍可透過 `Fields.Raw` 取得 manifest 解出之欄位。`IsFullyDecoded == false` 表示 schema 不可用或欄位解碼不完整；`Fields`、`Fields.Raw` 和 `Payload` 僅在回呼期間有效，應複製所需值。

`WithAudioGlitchMonitoring()` 不會錄製全部 Audio 事件：它選取特定 keyword 並排除高頻 event ID。`WithAudioGlitchMonitoring(includeStreamEvents: true)` 額外選取 PlaybackManager channel，可擷取 20–25，但也可能增加其他事件；原無參數呼叫的擷取範圍不變。24、25 的 `Kind` 分別為 `StreamStart`、`StreamStop`；保留原有 `StreamCategory` 列舉值以維持相容。是否產生事件取決於實際工作負載。可執行 `dotnet run --project ConsoleApp_Test\ConsoleApp_Test.csproj -p:AudioSelfTest=true` 驗證本機 manifest 的目標事件及 32／64 位元 payload，附加 ETL 檔案路徑則可加跑實際檔案。

### USB／相機 provider 的原始型別明細

USB 列不是少列了多個專用型別：`EtlFileReader` 將以下七個 provider GUID 全部送進同一個 `UsbEventInfo` 回呼，並以 ProviderId、EventId、Version、Opcode 取得各事件的 TDH schema。程式沒有 `UsbHub3EventInfo`、`UsbUcxEventInfo` 等 provider 專屬事件 class；`UsbEventProvider` 是 `UsbEventInfo.Provider` 的來源列舉，不是另一種事件酬載型別。

| 程式辨識的 provider | `OnEventRecord` 輸出型別 | Microsoft Learn 核對 |
|---|---|---|
| `Microsoft-Windows-USB-USBXHCI` | `UsbEventInfo` | [USB ETW tracing](https://learn.microsoft.com/windows-hardware/drivers/usbcon/usb-event-tracing-for-windows) 說明 xHCI provider 記錄控制器屬性與低階操作，包括送往硬體的命令及完成事件。 |
| `Microsoft-Windows-USB-UCX` | `UsbEventInfo` | 同一份 USB ETW 文件說明 UCX provider 記錄 client I/O、endpoint／stream 開關事件。 |
| `Microsoft-Windows-USB-USBHUB3` | `UsbEventInfo` | 同一份文件說明 Hub3 provider 記錄 hub/device 加入移除、裝置摘要、port 狀態、電源狀態及列舉階段。 |
| `Microsoft-Windows-USB-USBPORT` | `UsbEventInfo` | 同一份文件說明舊 USB port provider 記錄 client I/O、endpoint 開關和 miniport 狀態轉換；[USB host-side driver architecture](https://learn.microsoft.com/windows-hardware/drivers/usbcon/usb-3-0-driver-stack-architecture) 說明 USB 2 堆疊中的 port driver。 |
| `Microsoft-Windows-USB-USBHUB` | `UsbEventInfo` | USB ETW 文件說明舊 USB hub provider 的裝置加入移除、裝置摘要及 port 狀態事件；host-side architecture 說明 hub driver 位於 USB 2 堆疊。 |
| `Microsoft-Windows-USBVideo` | `UsbEventInfo` | 本專案將此 GUID 映射為 USBVideo；上述 Microsoft USB ETW 文件未提供此 provider 的逐事件 manifest/schema，因此不宣稱其事件欄位已由該文件核實。 |
| `Microsoft-Windows-MF-FrameServer` | `UsbEventInfo` | 本專案將此 GUID 映射為 Frame Server；上述 Microsoft USB ETW 文件未提供此 provider 的逐事件 manifest/schema，因此不宣稱其事件欄位已由該文件核實。 |

Microsoft 文件核對的是 provider／driver stack 的角色與公開描述，不是本專案的 GUID 對照、每個 Windows 版本的 EventId 清單或 payload 欄位。後者依本機 manifest/TDH schema 解碼；因此表內只有一種原始事件型別 `UsbEventInfo`，而 USB 欄位層級關聯仍須按 provider、版本和實際 schema 標成程式觀察或候選關係。

### 動態酬載封裝

上表也列出 `ManifestEventInfo`、`UsbEventInfo` 和 `DxgKrnlEventInfo`，雖然它們沒有
固定的領域結構描述。前兩者提供由 manifest 解碼的欄位；DxgKrnl 則提供原始酬載範圍。
請勿將它們當成 `ProcessRecord`、`UsbDevice` 或 GPU 物件執行個體。

### GPU 強型別事件（專案實作）

`GpuEvent` 同步回報 `IGpuEvent`；`Header` 包含原始事件版本、時間、PID/TID 等資訊。依 EventId 分型：

| EventId | 型別 |
|---|---|
| 17、23、24、25、26、116、259 | `GpuAdapterPointerEvent` |
| 27–29 | `GpuDeviceEvent` |
| 30–32 | `GpuContextEvent` |
| 78、110、250 | `GpuSegmentEvent`、`GpuAdapterEvent`、`GpuNodeEvent`（依序） |
| 175、177、178 | `GpuDmaSubmitEvent`、`GpuDmaIsrEvent`、`GpuQueueSubmitEvent`（依序） |
| 274、367、509 | `GpuResidencyEvent`、`GpuUsageEvent`、`GpuPerformanceEvent`（依序） |
| 433、471、491 | `GpuAssociateEvent`（433）、`GpuProcessEvent`（471／491） |
| 540 v0、541 v0 | `GpuTdrEngineTimeoutEvent`、`GpuTdrVSyncTimeoutEvent` |
| 547 v0、548 v0 | `GpuTdrCaptureDumpStartEvent`、`GpuTdrCaptureDumpFinishEvent` |

TDR 事件依本機 DxgKrnl manifest v0 解碼：540 含 Node／Engine、Fence ID 與 queue 計數，541 含 VidPnSourceId、LayerIndex 與 PresentId，547／548 含 Flags，548 另有 Status；Flags 與 Status 均為原始值。Adapter 是內部指標，只可在同一追蹤中謹慎關聯，不能單憑這些事件判斷故障根因。`WithGpuMonitoring()` 已包含 Base keyword，但產生與否取決於實際系統；Base 也包含其他高頻 GPU 事件。TDR 未知版本、opcode、指標寬度或截斷資料回報 `GpuUnparsedEvent`。

未知 ID 或必要欄位不足回報 `GpuUnparsedEvent`；Device 的可選尾端不足時，`DxgProcess` 沿用舊行為為 0。其他 GPU 事件沿用原 collector 的版本和字串終止符處理，不保證所有 Windows 版本結構都適用。原始 `DxgKrnl` 仍可獨立訂閱，payload 仍只在回呼期間有效。`GpuEvent` 透過介面傳遞值型別會發生 boxing；每個訂閱各自解碼，以保留與原始回呼的訂閱順序與例外傳遞。可執行 `dotnet run --project ConsoleApp_Test\ConsoleApp_Test.csproj -- gpu-self-test` 驗證。

## 關聯結論的證據等級

本文把關係分成三種，避免把程式的 join 實作誤寫成 Microsoft 保證的 ETW 語意：

1. **Microsoft 明確定義**：公開 MOF／ETW 文件列出欄位及其含義，或明確說明可用的比對方式。
2. **程式碼實作的關聯**：本專案依事件欄位、時間戳或 handle 組合資料；若 Microsoft 沒有公開相同 provider/version 的事件結構描述，只能說明為本專案行為。
3. **候選或未確認**：欄位值看起來可比對，但文件與程式都不足以證明其唯一性、生命週期或因果關係；圖中不得畫成確定的物件關聯。

Microsoft 的 `Process_V2_TypeGroup1` 明確提醒 PID 會重用，ParentId 也可能指向已結束或後來重用該 PID 的程序。因此涉及程序的關聯至少要依 PID 和事件時間判斷；即使如此，只有在追蹤包含足夠的 Start／End／Rundown 事件時才能可靠辨識程序執行個體。`Thread_V2_TypeGroup1` 則定義 Thread Start/End 酬載內的 ProcessId 與 TThreadId；`CSwitch` 定義 OldThreadId／NewThreadId，並沒有程序 ID。`StackWalk_Event` 的 EventTimeStamp 用來配回原事件，其 StackProcess／StackThread 是原事件的識別碼。

DiskIo_TypeGroup1 與 FileIo_Name 文件支持以 FileObject 比對磁碟 I/O 與檔案名稱；DiskIo_TypeGroup1 同時指出 IssuingThreadId 在部分 Windows 版本不支援。TcpIp_V0_TypeGroup1 將 PID 描述為與 request 相關的程序識別碼。這些官方定義支持下方標示為「欄位＋時間」的關係，但不會替本專案補上追蹤中缺失的事件或保證所有 Windows 版本都有相同欄位。

對於 Kernel-Memory、DxgKrnl、Services、WMI、Energy Estimation Engine、USBVideo 與 MF-FrameServer 等 provider，本次查到的 Microsoft 公開資料不足以逐一確認本專案使用的事件版本與所有 payload 欄位。以下會把這類關係標成「專案實作／需依實際 manifest 驗證」，不宣稱是通用的 MSDN schema。

## USB 事件型別關係與 Microsoft 文件核對

`UsbEventInfo` 是逐筆 USB／相機事件的輸出酬載，與來源提供者列舉均定義於
`EtlFileReader.Usb.cs`。欄位值／集合及 TDH 結構描述解碼器位於 USB 和其他 manifest
事件共用的 `EtlManifestDecoder.cs`。
Microsoft 文件可以核對 ETW 標頭、酬載、TDH 屬性和 USB 驅動堆疊角色；下列 C# 型別
和 `UsbFieldKind` 的轉換規則是本專案的模型，不是 MSDN 定義的 .NET 類別。

### USB provider 的原始回呼型別

圖中的 class members 列出原始 C# 型別明確宣告的所有 public 資料屬性；不列 record 編譯器合成的相等性／複製方法。`EVENT_RECORD` 則依 Microsoft 結構定義列出欄位。

```mermaid
classDiagram
direction TB

class EVENT_RECORD {
  +EventHeader : EVENT_HEADER
  +BufferContext : ETW_BUFFER_CONTEXT
  +ExtendedDataCount : USHORT
  +UserDataLength : USHORT
  +ExtendedData : PEVENT_HEADER_EXTENDED_DATA_ITEM
  +UserData : PVOID
  +UserContext : PVOID
}
class CorrelationEventInfo {
  +Timestamp : DateTime
  +RawTimestamp : long
  +ProviderId : Guid
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +ActivityId : Guid
  +RelatedActivityId : Guid?
}
class UsbEventInfo {
  +Timestamp : DateTime
  +RawTimestamp : long
  +Provider : UsbEventProvider
  +ProviderId : Guid
  +ProcessId : uint
  +ThreadId : uint
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +Level : byte
  +Task : ushort
  +Keyword : ulong
  +TaskName : string
  +OpcodeName : string
  +PointerSize : int
  +IsFullyDecoded : bool
  +Fields : UsbEventFields
  +Payload : ReadOnlySpan~byte~
}

EVENT_RECORD ..> UsbEventInfo : 解析 EventHeader 與 UserData
EVENT_RECORD ..> CorrelationEventInfo : 有 Activity 中繼資料時額外產生
```

此圖只放 `EtlFileReader` 對外回呼的原始事件型別：USB 各 provider 共用 `UsbEventInfo`，不是每個裝置／傳輸各有一個 `*Record` 子型別。事件種類由 ProviderId、EventId、Version、Opcode 識別；解碼後欄位與原始 payload 是 `UsbEventInfo` 的資料，不在此另畫成 class。

`UsbEventInfo` 沒有 `ActivityId` 屬性。ETW 文件將 ActivityId 定義在 `EVENT_HEADER`；
本讀取器另以 `CorrelationEventInfo` 保存同一筆輸入記錄的 ActivityId。要把該附屬中繼資料
對回 USB 酬載，使用兩者來自同一 `EVENT_RECORD` 的程式路徑及共同事件中繼資料；
跨提供者的 Activity 關聯則只有在記錄具有相同 Activity ID 時才成立。

`Fields` 是依該筆事件 manifest 解碼的欄位集合，非固定 USB device schema；名稱、型別及欄位數會依 ProviderId、EventId、Version 和 manifest 而變。`TaskName`、`OpcodeName` 是顯示名稱，可能在地化；識別事件應使用 ProviderId、EventId、Version、Opcode。此節不把 schema 解碼器或其輔助型別當成 ETW 原始事件類別。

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
flowchart TB
    subgraph USB3["USB 3 host stack"]
        direction TB
        HUB3["USBHUB3"]
        UCX["UCX"]
        XHCI["xHCI"]
        HUB3 --> UCX --> XHCI
    end
    subgraph USB2["USB 2 host stack"]
        direction TB
        HUB["USBHUB"]
        PORT["USBPORT"]
        HUB --> PORT
    end
    USBVIDEO["USBVideo"]
    FRAMESERVER["MF-FrameServer"]
```

這是 USB provider／驅動堆疊角色示意，不是 C# 類別圖，也不是所有事件必定通過的完整 I/O 時序。USBVideo 與 MF-FrameServer 刻意獨立放置：目前查到的 Microsoft 堆疊文件不足以把它們直接連到 USB 2／3 ETW provider。Microsoft Activity ID 文件只支持同一 GUID 跨 provider 關聯的條件；它不保證每個 provider 都會寫入相同 GUID。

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
- Microsoft 文件不定義本專案的 `UsbEventInfo` C# 回呼型別；它只規定 ETW 結構、provider 文件與各自公開的事件 schema。此處的封裝與欄位生命週期屬於本專案實作，需以原始碼核對。

## TaskManagerReplay 作為相依分析參考

TaskManagerReplay 只用來參考如何從 ETW 原始事件欄位推導「可能相依」：使用明確的 PID／TID／payload key，並把事件時間和程序／執行緒生命週期一併考慮。**以下類別圖只畫 `EtlFileReader` 解析／回呼的原始事件型別；不畫 TaskManagerReplay 的 stamp、lifetime table、ProcessModel 或其他彙整結果。**

### 從 consumer 的 join 方法回看原始欄位

TaskManagerReplay 顯示的可借鏡之處是 join 原則，不是它的類別或流程：以原始事件已解析的識別欄位建立候選關係，再用事件時間和生命週期限制匹配。下表列的是原始 `EtlFileReader` 型別間的候選欄位關係；相同關係的 class diagram 集中放在後方「欄位相依類別圖」，避免複製另一套 consumer 圖。

| 關係問題 | 原始事件型別 | 候選鍵與必要限制 |
|---|---|---|
| Process 父子關係、終止與計數 | `ProcessInfo`、`ProcessTerminateInfo`、`ProcessCounterEventInfo` | PID／ParentId + 事件時間；PID 重用使 ParentId 不是永久外鍵。`ProcessTerminateInfo` 的 Opcode 11 對應是 parser 觀察，尚未由 MSDN 核實。 |
| Thread 所屬 Process 與 CPU 排程 | `ThreadStartStopEventInfo`、`ThreadSetNameEventInfo`、`CSwitchEventInfo`、`ReadyThreadEventInfo` | TID／ProcessId + 時間；CSwitch 只有 Old/NewThreadId，程序歸屬需從 Thread 事件推得。 |
| Stack 對回原始事件 | `StackWalkEventInfo`、`EVENT_RECORD` | EventTimestamp、StackProcess、StackThread；需匹配原事件而非預設只對應 Profile。 |
| Disk I/O 的 issuing thread／process 候選 | `DiskIoCompleteEventInfo`、`ThreadStartStopEventInfo`、`ProcessInfo` | IssuingThreadId + 時間（欄位可能缺少）；HeaderProcessId fallback 是本專案策略。 |
| Network transfer 的程序候選 | `TcpIpTransferEventInfo`、`ProcessInfo` | payload PID + 時間；須按 opcode/version 區分 schema。 |
| Working Set snapshot 的程序候選 | `MemoryWorkingSetSnapshotEventInfo`、`ProcessWorkingSetEntry`、`ProcessInfo` | ProcessId + snapshot 時間；Kernel-Memory EventId 2 完整 payload 尚未由公開 Microsoft schema 確認。 |
| 系統樣本 | `ProcessorDeliveredPerformanceEventInfo`、`MemoryUtilizationEventInfo`、`InterruptEventInfo`、`DpcEventInfo` | 可依處理器與時間分析；沒有程序識別碼，不能只依時間重疊宣稱程序所有或因果。 |

Microsoft `Process_V2_TypeGroup1` 警告 PID 會重用，ParentId 也可能指向已結束或後來重用該 PID 的程序；因此 ProcessInfo 的 ParentId 關係是 PID＋時間的候選比對，不是永久外鍵。`Thread_V2_TypeGroup1` 定義 Thread Start/End payload 的 ProcessId 與 TThreadId；`CSwitch` 定義 OldThreadId／NewThreadId，沒有程序 ID。`StackWalk_Event` 的 EventTimeStamp 用來配回原事件，StackProcess／StackThread 是原事件識別碼。

TaskManagerReplay 的用法顯示應以時間定位這些原始型別的欄位關係，但其彙整類別不屬於本圖。Microsoft `DiskIo_TypeGroup1` 指出 IssuingThreadId 在部分 Windows 版本不支援；若沒有該欄位，本專案以 HeaderProcessId 作為 fallback，這是 parser/consumer 的策略，不是 MSDN 保證的 issuing-process 關係。`TcpIp_V0_TypeGroup1` 支持 V0 schema 的 PID 語意；它不證明其他 opcode／版本。Kernel-Memory EventId 2 的完整 payload schema 則未在本次核對到的公開 Microsoft 文件中確認，因此該程序比對保留為程式碼層級的候選關係。

參考程式本身也有時間界線限制：它選取某 PID 最新且 Start 不晚於事件時間的紀錄，但不拒絕事件時間已超過 End；TID 歷史也未以 Stop 時間封閉。這說明「加時間條件」是必要方向，不代表該 consumer 已嚴格驗證完整生命週期。

## USB／相機：從原始 provider 事件欄位推導候選相依

`ConsoleApp_UsbCameraTest` 提供已知工作負載：啟動 `WithCameraMonitoring` 擷取，在 ETL 中段開啟相機、串流指定秒數，再記錄實際開啟／串流時間和收到的影格數。分析器輸出 USB 裝置、端點、URB、USBVideo 影格和 Frame Server stream 統計，可用 ground-truth JSON 做實驗比對；這些聚合輸出只用於驗證，不是本文件類別圖中的原始型別。

### USB 原始事件的欄位關聯索引

這些 provider 事件都由讀取器回呼為同一個原始型別 `UsbEventInfo`。下表只記錄用於候選關聯的原始欄位與實證邊界；不將 USB data source 的聚合結果另畫成原始事件類別。

| `UsbEventInfo` 的事件／欄位線索 | 候選相依 | 證據與限制 |
|---|---|---|
| USB host/controller／hub／device／endpoint 事件中的 ControllerHandle、HubHandle、DeviceHandle、PipeHandle | 在同一 provider/schema 的相符事件間以 handle 和時間比對 | 是本專案 parser 觀察到的欄位關聯。Microsoft USB host-side driver architecture 支持控制器、hub、port／endpoint 的角色，但通用架構文件不定義本專案 provider manifest 的欄位，也不保證各 provider 數值可互換。 |
| USB URB 事件中的 URB pointer、DeviceHandle、PipeHandle | URB pointer 用於同一 URB 的事件配對；裝置／pipe handle 用於附加端點脈絡 | 專案 parser 的候選關聯，須以實際 provider schema 和 trace 驗證；不可視為跨 ETW provider 的通用 ID。 |
| USBVideo FillUserBuffer Start／Stop 的 buffer pointer | 相同 pointer 的開始／結束事件配對 | 是 parser 的 Start／Stop 配對方式；不代表該 buffer 與一筆 USB URB 一對一。 |
| MF-FrameServer CreateSample 的 StreamId | 相同 StreamId 下累計 sample，並與相機測試期間比較 | 是 parser 的 stream 統計方式；沒有證據可推論一個 sample 對應一筆 USB transfer 或一個 USBVideo buffer。 |
| 相機 symbolic link 中的 VID／PID，及 USB descriptor 的 idVendor、idProduct、iSerialNumber | VID／PID 作為相機與 USB 裝置間的候選映射 | Microsoft `USB_DEVICE_DESCRIPTOR` 將這三者定義為不同欄位。本專案目前用 VID／PID 選取第一個匹配且非 root hub 的裝置，沒有使用序號或 instance key，故映射不唯一。 |

Microsoft USB ETW 文件支持 USB 2／3 驅動堆疊角色；Activity ID 文件只支持「跨 provider 事件具有相同 Activity ID 時可關聯」這個條件式結論。它們沒有確認 USBVideo／MF-FrameServer 的本專案事件 ID、manifest 欄位或上述相機映射。這些需用實際 Windows manifest、`tracerpt`／`xperf` 與 `ConsoleApp_UsbCameraTest` ground truth 分開驗證。

## 其他 UML 圖可以回答什麼問題？

本文件的 class diagram 限定為 `EtlFileReader` 原始回呼型別及其欄位比對。若要補充其他角度，可另用下列 UML 圖，但應清楚標示它們不是原始型別類別圖：

| UML 圖 | 適合回答的問題 | 本專案建議內容 |
|---|---|---|
| Object／instance diagram | 某一份 ETL 的特定時間點實際有哪些原始事件記錄？ | 只用 `UsbEventInfo` 等回呼型別的事件 instance，標示 ProviderId、EventId、Version、Opcode、時間戳及實際欄位值；避免畫出聚合後的裝置／傳輸物件。 |
| Sequence diagram | 原始事件以何種時間次序出現？ | 以 `UsbEventInfo` 表示 provider event，按時間排列 USB URB、USBVideo buffer、Frame Server sample 的原始記錄；不描繪 TaskManagerReplay 或 plugin 的程式流程，也不暗示一對一因果。 |
| State machine diagram | 哪些原始事件可描述一個生命週期？ | 以原始 Start／Stop 或建立／完成事件作轉移標籤，並註明這是依 parser 欄位推導的分析狀態，不是新增 ETW 型別。 |
| Activity diagram | 原始事件的解碼／分流有哪些條件？ | 可描述 provider／EventId／Opcode 與 schema 解碼結果；此圖是 reader 行為，不是事件 type 相依圖。 |
| Component diagram | 專案中的程式元件如何分工？ | 可另行表示 reader、consumer 與測試 harness；它描述程式架構，不屬於本文件的 raw event type 範圍。 |

對本文件的問題，最直接的補充是 **以 raw `UsbEventInfo` instances 呈現的 object diagram**：可用同一 ETL 的時間戳、handle、VID／PID 與測試 ground truth 檢查候選 join，同時清楚保留其非唯一性與證據界線。

## 欄位相依類別圖

以下為原始事件欄位的候選比對索引；虛線關聯表示「可用標示的欄位比對這些事件記錄」，不是 C# 型別持有的物件參考。只把前述官方文件明確支持的語意視為已確認；其他 provider 的候選關係不可外推到所有 Windows 版本。PID 或 TID 可能重複使用，因此比對時需考慮時間與生命週期。

各圖的類別節點列出對應 C# 型別明確宣告的所有 public 資料屬性／欄位；僅為欄位比對的型別重複列出成員，不代表持有關係。

### 程序與執行緒事件

```mermaid
classDiagram
direction TB

class ProcessInfo {
  +UniqueProcessKey : UIntPtr
  +ProcessId : uint
  +ParentId : uint
  +SessionId : uint
  +ExitStatus : int
  +DirectoryTableBase : UIntPtr
  +Flags : uint
  +UserSID : string
  +ImageFileName : string
  +CommandLine : string
  +PackageFullName : string
  +ApplicationId : string
  +TimeStamp : DateTime
}
class ProcessTerminateInfo {
  +ProcessId : uint
  +TimeStamp : DateTime
}
class ProcessCounterEventInfo {
  +Timestamp : DateTime
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +ProcessId : uint
  +PageFaultCount : uint
  +HandleCount : uint
  +PeakVirtualSize : ulong
  +PeakWorkingSetSize : ulong
  +PeakPagefileUsage : ulong
  +QuotaPeakPagedPoolUsage : ulong
  +QuotaPeakNonPagedPoolUsage : ulong
  +VirtualSize : ulong
  +WorkingSetSize : ulong
  +PagefileUsage : ulong
  +QuotaPagedPoolUsage : ulong
  +QuotaNonPagedPoolUsage : ulong
  +PrivatePageCount : ulong
}
class ThreadStartStopEventInfo {
  +Timestamp : DateTime
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +StackBase : ulong?
  +StackLimit : ulong?
  +UserStackBase : ulong?
  +UserStackLimit : ulong?
  +Affinity : ulong?
  +Win32StartAddr : ulong?
  +TebBase : ulong?
  +SubProcessTag : uint?
  +BasePriority : int?
  +PagePriority : int?
  +IoPriority : int?
  +ThreadFlags : int?
  +Name : string
}
class ThreadSetNameEventInfo {
  +Timestamp : DateTime
  +ProcessId : uint
  +ThreadId : uint
  +Name : string
}
class CSwitchEventInfo {
  +Timestamp : DateTime
  +ProcessorNumber : byte
  +NewThreadId : uint
  +OldThreadId : uint
  +NewProcessId : uint?
  +OldProcessId : uint?
  +NewThreadPriority : int
  +OldThreadPriority : int
  +PreviousCState : int
  +OldThreadWaitReason : int
  +OldThreadWaitMode : int
  +OldThreadState : int
  +OldThreadWaitIdealProcessor : int
  +NewThreadWaitTime : int
  +OldThreadBamQosLevel : int?
  +NewThreadBamQosLevel : int?
}
class ReadyThreadEventInfo {
  +Timestamp : DateTime
  +ProcessorNumber : byte
  +ReadiedThreadId : uint
  +ReadyingThreadId : uint?
  +ReadyingProcessId : uint?
  +AdjustReason : sbyte
  +AdjustIncrement : sbyte
  +Flags : ReadyThreadFlags
}
class ProfileEventInfo {
  +Timestamp : DateTime
  +ProcessorNumber : byte
  +ProcessId : uint
  +ThreadId : uint
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +InstructionPointer : ulong?
}
class StackWalkEventInfo {
  +Timestamp : DateTime
  +EventTimestamp : DateTime
  +RawEventTimestamp : ulong
  +ProcessorNumber : byte
  +ProcessId : uint
  +ThreadId : uint
  +Addresses : ulong[]
}
class EVENT_RECORD {
  +EventHeader : EVENT_HEADER
  +BufferContext : ETW_BUFFER_CONTEXT
  +ExtendedDataCount : USHORT
  +UserDataLength : USHORT
  +ExtendedData : PEVENT_HEADER_EXTENDED_DATA_ITEM
  +UserData : PVOID
  +UserContext : PVOID
}

ProcessInfo ..> ProcessInfo : ParentId 對應 ProcessId（需依時間比對）
ProcessInfo ..> ProcessTerminateInfo : ProcessId + time；Opcode 11 mapping unverified
ProcessInfo ..> ProcessCounterEventInfo : ProcessId + time
ProcessInfo ..> ThreadStartStopEventInfo : payload ProcessId + time
ThreadStartStopEventInfo ..> ThreadSetNameEventInfo : ProcessId + ThreadId + time
ThreadStartStopEventInfo ..> CSwitchEventInfo : TID to Old/NewThreadId + time
ThreadStartStopEventInfo ..> ReadyThreadEventInfo : TID to Readied/ReadyingThreadId + time
ThreadStartStopEventInfo ..> ProfileEventInfo : PID/TID 候選比對；Profile 使用標頭脈絡
StackWalkEventInfo ..> EVENT_RECORD : EventTimestamp + 原始 PID/TID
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
direction TB

class ProcessInfo {
  +UniqueProcessKey : UIntPtr
  +ProcessId : uint
  +ParentId : uint
  +SessionId : uint
  +ExitStatus : int
  +DirectoryTableBase : UIntPtr
  +Flags : uint
  +UserSID : string
  +ImageFileName : string
  +CommandLine : string
  +PackageFullName : string
  +ApplicationId : string
  +TimeStamp : DateTime
}
class ServiceSnapshotEventInfo {
  +ProcessId : uint
  +CurrentState : uint
  +SubProcessTag : uint
  +ServiceName : string
  +DisplayName : string
  +ProcessName : string
  +LoadOrderGroup : string
}
class ServiceStatusChangeEventInfo {
  +Timestamp : DateTime
  +ExecutionPhase : uint
  +CurrentState : uint
  +StartType : uint
  +ProcessId : uint
  +ServiceName : string
  +ImageName : string
  +ServiceManagementThreadId : uint
}
class TcpIpTransferEventInfo {
  +Timestamp : DateTime
  +Protocol : NetworkProtocol
  +Direction : NetworkDirection
  +IsIPv6 : bool
  +Opcode : byte
  +ProcessId : uint
  +Size : uint
  +SourcePort : ushort
  +DestinationPort : ushort
  +IsLoopback : bool?
}
class TcpIpControlEventInfo {
  +Timestamp : DateTime
  +Kind : TcpIpControlKind
  +IsIPv6 : bool
  +Opcode : byte
  +ProcessId : uint
  +SourcePort : ushort
  +DestinationPort : ushort
  +FailureCode : uint
  +IsLoopback : bool?
}
class WmiActivityEventInfo_17 {
  +Timestamp : DateTime
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +ThreadId : uint
  +CorrelationId : string
  +ProcessId : uint
  +Protocol : string
  +Operation : string
  +User : string
  +Namespace : string
}
class WmiActivityEventInfo_5857 {
  +Timestamp : DateTime
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +ProviderName : string
  +Code : uint
  +HostProcess : string
  +ProcessID : uint
  +ProviderPath : string
}
class KernelPowerEventInfo_63 {
  +Timestamp : DateTime
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +RequestedResolution : uint
  +Pid : uint
  +AppNameLength : ushort
  +AppName : string
  +SubProcessTag : uint
  +RequestIgnored : bool
}
class ThreadStartStopEventInfo {
  +Timestamp : DateTime
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +StackBase : ulong?
  +StackLimit : ulong?
  +UserStackBase : ulong?
  +UserStackLimit : ulong?
  +Affinity : ulong?
  +Win32StartAddr : ulong?
  +TebBase : ulong?
  +SubProcessTag : uint?
  +BasePriority : int?
  +PagePriority : int?
  +IoPriority : int?
  +ThreadFlags : int?
  +Name : string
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

### 磁碟 I/O 原始事件

```mermaid
classDiagram
direction TB

class DiskIoInitEventInfo {
  +Timestamp : DateTime
  +Version : byte
  +Opcode : byte
  +EventType : DiskIoOpcode
  +Kind : DiskIoKind
  +HeaderProcessId : uint
  +HeaderThreadId : uint
  +Irp : ulong?
  +IssuingThreadId : uint?
}
class DiskIoCompleteEventInfo {
  +Timestamp : DateTime
  +Kind : DiskIoKind
  +Opcode : byte
  +EventType : DiskIoOpcode
  +Version : byte
  +Processor : ushort
  +HeaderProcessId : uint
  +HeaderThreadId : uint
  +DiskNumber : uint
  +IrpFlags : uint
  +TransferSize : uint
  +ByteOffset : long
  +FileObject : ulong
  +Irp : ulong
  +DiskNumberValue : uint?
  +IrpFlagsValue : uint?
  +TransferSizeValue : uint?
  +ByteOffsetValue : long?
  +FileObjectValue : ulong?
  +IrpValue : ulong?
  +Flags : DiskIrpFlags?
  +HighResResponseTimeRaw : ulong
  +HasHighResResponseTime : bool
  +ResponseTimeMSec : double?
  +IssuingThreadId : uint?
  +HasReadWriteFields : bool
  +EventId : ushort
}
class DiskIoDriverEventInfo {
  +Timestamp : DateTime
  +Version : byte
  +Opcode : byte
  +EventType : DiskIoOpcode
  +HeaderProcessId : uint
  +HeaderThreadId : uint
  +MajorFunction : uint?
  +MinorFunction : uint?
  +Routine : ulong?
  +FileObject : ulong?
  +Irp : ulong?
  +UniqMatchId : uint?
}
class DiskIoRedirectedEventInfo {
  +Timestamp : DateTime
  +Version : byte
  +HeaderProcessId : uint
  +HeaderThreadId : uint
  +Payload : ReadOnlySpan~byte~
}
class FileIOEventInfo {
  +Timestamp : DateTime
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +FileObject : ulong
  +Irp : ulong
  +ByteOffset : ulong
  +ByteCount : uint
  +FileName : string
  +Fields : IReadOnlyDictionary~string,string~
  +EventType : FileIoOpcode
  +FileObjectValue : ulong?
  +IrpValue : ulong?
  +FileKey : ulong?
  +OperationThreadId : uint?
  +Offset : ulong?
  +IoSize : uint?
  +IoFlags : uint?
  +CreateOptions : uint?
  +FileAttributes : uint?
  +ShareAccess : uint?
  +ExtraInfo : ulong?
  +NtStatus : uint?
  +InfoClass : uint?
  +DirectoryLength : uint?
  +FileIndex : uint?
  +OpenPath : string?
  +DirectoryPattern : string?
  +ResolvedFileName : string?
}
class ThreadStartStopEventInfo {
  +Timestamp : DateTime
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +StackBase : ulong?
  +StackLimit : ulong?
  +UserStackBase : ulong?
  +UserStackLimit : ulong?
  +Affinity : ulong?
  +Win32StartAddr : ulong?
  +TebBase : ulong?
  +SubProcessTag : uint?
  +BasePriority : int?
  +PagePriority : int?
  +IoPriority : int?
  +ThreadFlags : int?
  +Name : string
}

DiskIoInitEventInfo ..> DiskIoCompleteEventInfo : IRP + Kind + init time <= completion time
DiskIoCompleteEventInfo ..> ThreadStartStopEventInfo : IssuingThreadId + event time
FileIOEventInfo ..> DiskIoCompleteEventInfo : FileObject
```

`DiskIoInitEventInfo`、`DiskIoCompleteEventInfo`、`DiskIoDriverEventInfo` 和
`DiskIoRedirectedEventInfo` 是從 ETL 解析的原始型別。`DiskIoMatchedOperation`、
`DiskIoOperation` 則是 reader 將起始／完成事件整理後的輸出，不列入原始事件類別圖。

| Opcode／Microsoft MOF 類別 | 事件 | 公開 schema 與本專案解析 |
|---|---|---|
| 10、11／`DiskIo_TypeGroup1` | Read、Write 完成 | 官方欄位包括 DiskNumber、IrpFlags、TransferSize、ByteOffset、FileObject、Irp、HighResResponseTime 和 IssuingThreadId；舊版 schema 可能不同，且 IssuingThreadId 並非所有 Windows 版本都有。本專案以可選 `*Value` 保留缺欄與數值 0 的差異，Irp/FileObject 使用 pointer-aware 解碼。 |
| 14／`DiskIo_TypeGroup3` | FlushBuffers 完成 | TypeGroup3 schema 將 EventType 14 命名為 FlushBuffers；一般 `DiskIo` 頁面對事件 14 的說明文字稱為「Initialize write event」，與 TypeGroup3 不一致，本解析器依 TypeGroup3 欄位 schema 映射為 Flush。官方 schema 有 DiskNumber、IrpFlags、HighResResponseTime、Irp、IssuingThreadId；沒有 Read／Write 的 TransferSize、ByteOffset、FileObject。本專案以 `HasReadWriteFields` 表示必要讀寫欄位是否皆存在。 |
| 12、13、15／`DiskIo_TypeGroup2` | ReadInit、WriteInit、FlushInit | 官方 schema 有 Irp 與 IssuingThreadId；IssuingThreadId 在部分舊版 Windows 不支援。本專案將 Irp 及 issuing TID 解析為可選值。 |
| 34、35、37、52、53／Driver* MOF 類別 | Driver major call／return、completion routine、complete request／return | 欄位依 opcode 不同，見下表；本專案將 `RoutineAddr`／`Routine` 收斂為 `Routine`，缺欄時為 null。Microsoft 定義 `UniqMatchId` 可關聯 driver 事件；讀取器目前只解析，不建立該配對。 |
| 16／RedirectedInit | Redirected I/O 初始化 | Microsoft 的 `DiskIo` 文件說明其用途是將 WIM 內的 disk I/O 對應到檔名，但未在該頁列出 payload schema；本專案保留為回呼期間有效的原始 `Payload`。 |

| Driver opcode | Microsoft MOF 類別 | Microsoft 文件列出的欄位 |
|---|---|---|
| 34 | `DriverMajorFunctionCall` | MajorFunction、MinorFunction、RoutineAddr、FileObject、Irp、UniqMatchId |
| 35 | `DriverMajorFunctionReturn` | Irp、UniqMatchId |
| 37 | `DriverCompletionRoutine` | Routine、Irp、UniqMatchId |
| 52 | `DriverCompleteRequest` | RoutineAddr、Irp、UniqMatchId |
| 53 | `DriverCompleteRequestReturn` | Irp、UniqMatchId |

FileIO 訂閱任一通用、配對或強型別回呼時，reader 都建立 `FileIoCorrelation`。通用 `FileIO` 回呼收到每筆
可解碼的 `FileIOEventInfo`；強型別回呼則依 opcode 將同筆記錄轉成下方列出的 DTO。若相應回呼均已訂閱，
同筆記錄的派發順序是通用 DTO、強型別 DTO、配對結果。opcode 專屬的強型別 DTO 不含 `ResolvedFileName`；`FileIoMatchedOperation`
則以通用 `FileIOEventInfo` 作為 Start／End，因此保留該欄位。`FileIoOperation` 是衍生配對結果，
只有已訂閱 `FileIoOperation` 且 opcode 76 的結束事件能與唯一、非零 IRP 起始事件配對時才派發；
開始事件為 opcode 64–75 或 77。
其 `Duration` 是配對兩筆事件時間戳的差值，不是另一個 ETW payload 欄位；即使結束事件的狀態表示失敗，
明確配對仍會輸出 operation。`FileIoMatchedOperation` 不屬於原始事件型別類別圖。

Microsoft 的 FileIO MOF 說明，Name 事件 opcode 0／32／36 會提供 `FileObject` 與 `FileName`，opcode 35
是 FileDelete；`FileIo_Name.FileName` 是不含磁碟機代號的完整路徑。SimpleOp、ReadWrite、Info 與 DirEnum
的 `FileKey` 可與 Name 事件的 `FileObject` 對應；Create 另提供 `OpenPath`。reader 以這些欄位建立名稱候選，
成功的 Create 才可能把 `OpenPath` 記到該 FileObject。衝突、名稱不一致、指標生命週期不明或 Create 期間
發生 Rename 時會保守回傳 null；opcode 71 的 Rename 在成功或缺少狀態資訊時會使可能過時的名稱候選失效。
這些是欄位關聯，不是 C# 物件參考；FileIO 的 IRP 配對也不是 `DiskIoCorrelation` 的配對結果。

| FileIO opcode | 類型與欄位 |
|---|---|
| 0、32、35、36 | Name（Name／FileCreate／FileDelete／FileRundown）：`FileObject`、`FileName`。`FileName` 為不含磁碟機代號的完整路徑。 |
| 64 | Create：`IrpPtr`、`TTID`、`FileObject`、`CreateOptions`、`FileAttributes`、`ShareAccess`、`OpenPath`。 |
| 65、66、73 | Cleanup、Close、Flush（SimpleOp）：`IrpPtr`、`TTID`、`FileObject`、`FileKey`。 |
| 67、68 | Read、Write（ReadWrite）：`Offset`、`IrpPtr`、`TTID`、`FileObject`、`FileKey`、`IoSize`、`IoFlags`。Microsoft 定義 `IoSize` 為要求的位元組數，不一定是實際完成量。 |
| 69–71、74、75 | SetInfo、Delete、Rename、QueryInfo、FSControl（Info）：`IrpPtr`、`TTID`、`FileObject`、`FileKey`、`ExtraInfo`、`InfoClass`。 |
| 72、77 | DirEnum、DirNotify：`IrpPtr`、`TTID`、`FileObject`、`FileKey`、`Length`、`InfoClass`、`FileIndex`、`FileName`；`FileName` 是搜尋樣式，不是完整路徑。 |
| 76 | OperationEnd（OpEnd）：`IrpPtr`、`ExtraInfo`、`NtStatus`。可用 IRP 與開始事件配對；`ExtraInfo` 是檔案系統回報的額外資訊，例如 Read 實際讀取的位元組數。 |

強型別回呼依序對應 `FileIoName`（0、32、35、36）、`FileIoCreate`（64）、`FileIoSimpleOp`（65、66、73）、
`FileIoReadWrite`（67、68）、`FileIoInfo`（69–71、74、75）、`FileIoDirectory`（72、77）及
`FileIoOperationEnd`（76）。這些 DTO 是 `EtlFileReader` 對同筆已解析記錄的型別化投影，並非獨立新增的
Microsoft 事件 schema；各自的 `TryCreate` 會檢查 opcode，再從通用 `FileIOEventInfo` 取對應欄位。
這些公開 static 方法都以 `in FileIOEventInfo` 為輸入並回傳 bool；`out` 是對應型別，reference-record DTO 為 nullable。
Name、Create、Directory 含字串，為 `sealed record`；其他是 `readonly record struct`。
舊 `FileIOEventInfo` 保留通用欄位字典與相容欄位；未知 opcode 仍可由通用 `FileIO` 回呼取得，但不會觸發
強型別回呼。
`FileIoEventHeader` 是 reader 的輕量事件中繼資料投影；其中 ProcessId／ThreadId 取自 ETW 標頭，
`OperationThreadId` 才是 payload 的 TTID。

以下圖列出強型別 DTO 的公開資料屬性與明確宣告的 `TryCreate` 方法；不列 record 編譯器合成的成員。

```mermaid
classDiagram
direction TB

class FileIoEventHeader {
  +Timestamp : DateTime
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +EventType : FileIoOpcode
}
class FileIoNameEventInfo {
  +Header : FileIoEventHeader
  +FileObject : ulong?
  +FileName : string?
  +{static} TryCreate(in e, out result) : bool
}
class FileIoCreateEventInfo {
  +Header : FileIoEventHeader
  +Irp : ulong?
  +OperationThreadId : uint?
  +FileObject : ulong?
  +CreateOptions : uint?
  +FileAttributes : uint?
  +ShareAccess : uint?
  +OpenPath : string?
  +{static} TryCreate(in e, out result) : bool
}
class FileIoSimpleOpEventInfo {
  +Header : FileIoEventHeader
  +Irp : ulong?
  +OperationThreadId : uint?
  +FileObject : ulong?
  +FileKey : ulong?
  +{static} TryCreate(in e, out result) : bool
}
class FileIoReadWriteEventInfo {
  +Header : FileIoEventHeader
  +Offset : ulong?
  +Irp : ulong?
  +OperationThreadId : uint?
  +FileObject : ulong?
  +FileKey : ulong?
  +IoSize : uint?
  +IoFlags : uint?
  +{static} TryCreate(in e, out result) : bool
}
FileIoNameEventInfo --> FileIoEventHeader : Header
FileIoCreateEventInfo --> FileIoEventHeader : Header
FileIoSimpleOpEventInfo --> FileIoEventHeader : Header
FileIoReadWriteEventInfo --> FileIoEventHeader : Header
```

```mermaid
classDiagram
direction TB

class FileIoEventHeader {
  +Timestamp : DateTime
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +EventType : FileIoOpcode
}
class FileIoInfoEventInfo {
  +Header : FileIoEventHeader
  +Irp : ulong?
  +OperationThreadId : uint?
  +FileObject : ulong?
  +FileKey : ulong?
  +ExtraInfo : ulong?
  +InfoClass : uint?
  +{static} TryCreate(in e, out result) : bool
}
class FileIoDirectoryEventInfo {
  +Header : FileIoEventHeader
  +Irp : ulong?
  +OperationThreadId : uint?
  +FileObject : ulong?
  +FileKey : ulong?
  +Length : uint?
  +InfoClass : uint?
  +FileIndex : uint?
  +Pattern : string?
  +{static} TryCreate(in e, out result) : bool
}
class FileIoOperationEndEventInfo {
  +Header : FileIoEventHeader
  +Irp : ulong?
  +ExtraInfo : ulong?
  +NtStatus : uint?
  +{static} TryCreate(in e, out result) : bool
}
FileIoInfoEventInfo --> FileIoEventHeader : Header
FileIoDirectoryEventInfo --> FileIoEventHeader : Header
FileIoOperationEndEventInfo --> FileIoEventHeader : Header
```

`FileIOEventInfo.EventType` 與 `FileIoEventHeader.EventType` 都使用下列 reader enum；名稱是程式碼列舉，
數值對應上方核對過的 Microsoft FileIO opcode。

```mermaid
classDiagram
class FileIoOpcode {
  <<enumeration>>
  Name = 0
  NameCreate = 32
  NameDelete = 35
  NameRundown = 36
  Create = 64
  Cleanup = 65
  Close = 66
  Read = 67
  Write = 68
  SetInfo = 69
  Delete = 70
  Rename = 71
  DirectoryEnumeration = 72
  Flush = 73
  QueryInfo = 74
  FileSystemControl = 75
  OperationEnd = 76
  DirectoryNotification = 77
}
```

Microsoft 的 `FileIo` 文件說明一般 FileIO 事件記錄於操作開始；OpEnd 事件用來標記結束，且可獨立啟用。
因此 ETL 缺少 opcode 76 時，不能僅據此推斷操作沒有發生或已完成。
本專案的 `TraceSessionBuilder.WithFileIoMonitoring(includeInit)` 設定 `EVENT_TRACE_FLAG_FILE_IO` 與
`EVENT_TRACE_FLAG_DISK_FILE_IO`，並在 `includeInit` 為 true 時加上 `EVENT_TRACE_FLAG_FILE_IO_INIT`；
這是擷取設定，讀取既有 ETL 的 `EtlFileReader` 不會替缺少的事件補錄。

數值型別專屬欄位以 nullable 表示無法取得或不適用；`ProcessId`／`ThreadId` 仍是標頭值，
`OperationThreadId` 是 payload 的 `TTID`。舊 `FileObject`、`Irp`、`ByteOffset`、`ByteCount` 欄位
在缺欄時維持回傳 0；`FileName` 缺欄時為空字串；`Fields` 保留 TDH 成功格式化的欄位。未列出的 opcode
保留其 opcode 和字典，不推測未知 schema。訂閱 `FileIO`、`FileIoOperation` 或任一強型別回呼時會建立關聯器並填入
`EtlReadResult` 計數：`UnmatchedFileIoInitializations` 包含歧義起始事件及追蹤結束時仍未配對的起始事件；
`UnmatchedFileIoCompletions` 包含無起始事件或因歧義而未配對的結束事件。IRP 為零、重複 IRP、ETW 遺失、
指標重用或缺少 start/end 都可能使關聯無法判定。若事件時間戳倒退，關聯器會清除 pending／名稱／Create
狀態；若有 `FileIO` 訂閱，該筆仍派發原始 `FileIOEventInfo`，但 `ResolvedFileName` 為 null，且不產生配對 operation。

`FileObject` 可依 Microsoft `FileIo_Name` 文件與 DiskIo 的 `FileObject` 比對；FileIO 操作事件的 `FileKey`
則依各 MOF 類別說明對應 Name 事件的 `FileObject`。`IssuingThreadId` 可按事件時間對回
`ThreadStartStopEventInfo`，再由該型別的 ProcessId 找程序。這些是欄位關聯，不是 C# 物件參考。
如果 IssuingThreadId 缺少，HeaderProcessId 只作本專案的 fallback，不能據此斷定它是 issuing process。
本專案另以 `Irp` 優先、`IrpPtr` 次之讀取指標；`IrpPtr` 是 parser 的相容性 fallback 名稱，
不是上述 MOF 類別列出的欄位名。

### SystemHealth 的 FileIO–DiskIo 後處理關聯（非原始解析型別）

`ConsoleApp_SystemHealth.FileIoDiskCorrelator` 是 EtlFileReader 之外的 consumer；其 `FileIoDiskMatch` 不列入
原始事件類別圖。它先用 `DiskRec` 的非零 IRP 找出與 disk 時間區間重疊、且 FileObject 相容的配對 operation：
只有唯一候選才接受，多筆歧義候選直接略過。沒有候選時，若整批 FileIO 時間戳沒有倒退且 DiskRec 有非零
FileObject，才回退到 disk 結束時間以前最新的該 FileObject 證據；同一時間出現互相衝突的路徑則略過。
回退路徑不採用 opcode 35、64、66、71 的事件名稱；時間差是 IRP 配對的起始事件或回退證據時間與
disk 結束時間的絕對差。
Microsoft 文件支持 FileKey／FileObject 的欄位對應；上述 interval、候選唯一性與 fallback 條件是本專案策略，
不是 Microsoft 保證的因果關係。
SystemHealth 的報表路徑取 `ResolvedFileName`，若無值則只對 Name 類事件退回原始 `FileName`；路徑仍可能
不完整。報表另以 payload `OperationThreadId`（TTID）依事件時間查執行緒生命週期，再推導程序；
缺少有效 TTID／執行緒記錄時標為 unknown，不把標頭 PID/TID 當作操作 owner。FileIO 活動依程序、路徑、
EventID 與 Opcode 分組；Read/Write 的 bytes 加總使用相容欄位 `ByteCount`（parser 優先讀 `IoSize`，缺少時讀
`ByteCount`），而 `IoSize` 代表要求量、不是實際完成量，且報表未去重。相機 stream 時窗只計算時間重疊，
不證明相機造成該 I/O，也不把檔案位移與磁碟位移視為相同座標。

reader 僅在訂閱 `DiskIoOperation` 或相容事件 `DiskIoOperationCompleted` 時建立配對器；
配對依非零 IRP、相同 `DiskIoKind` 及 init timestamp 不晚於 completion timestamp。相同 IRP
同時有多筆起始事件時會標為歧義，不會猜測配對；事件遺失、IRP 重用、種類不符或沒有起始事件
都可能造成未配對。`DiskIoOperation` 每筆完成事件輸出一筆 `DiskIoMatchedOperation`；
沒有可明確配對的有效起始事件時，其 Initialization／ObservedDuration 為 null。舊 `DiskIoOperationCompleted`
仍會派發相容 DTO。配對計數只在建立配對器時追蹤，寫入
`EtlReadResult.UnmatchedDiskIoInitializations`／`UnmatchedDiskIoCompletions`。

完成事件需 `EVENT_TRACE_FLAG_DISK_IO`；要取得起始事件還需 `EVENT_TRACE_FLAG_DISK_IO_INIT`，
driver 事件另需 `EVENT_TRACE_FLAG_DRIVER`。`ResponseTimeMSec` 是 ETW 的
`HighResResponseTime` 依 ETL PerfFreq 換算的值；`ObservedDuration` 則是本專案 init 與 completion
時間戳的差值，兩者來源不同。舊的非 nullable 欄位保留相容性，需以對應 `*Value` 或
`HasHighResResponseTime` 判斷可用性。`DiskIrpFlags` 的某些 bit 依操作具有不同意義，不可將其
一概視為互斥種類。

### 檔案、硬錯誤與映像事件

```mermaid
classDiagram
direction TB

class FileIOEventInfo {
  +Timestamp : DateTime
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +FileObject : ulong
  +Irp : ulong
  +ByteOffset : ulong
  +ByteCount : uint
  +FileName : string
  +Fields : IReadOnlyDictionary~string,string~
  +EventType : FileIoOpcode
  +FileObjectValue : ulong?
  +IrpValue : ulong?
  +FileKey : ulong?
  +OperationThreadId : uint?
  +Offset : ulong?
  +IoSize : uint?
  +IoFlags : uint?
  +CreateOptions : uint?
  +FileAttributes : uint?
  +ShareAccess : uint?
  +ExtraInfo : ulong?
  +NtStatus : uint?
  +InfoClass : uint?
  +DirectoryLength : uint?
  +FileIndex : uint?
  +OpenPath : string?
  +DirectoryPattern : string?
  +ResolvedFileName : string?
}
class HardFaultEventInfo {
  +Timestamp : DateTime
  +InitialTimestamp : DateTime?
  +ProcessorNumber : byte
  +ThreadId : uint
  +ReadOffset : ulong
  +VirtualAddress : ulong
  +FileObject : ulong
  +ByteCount : uint
  +ElapsedTimeMSec : double?
}

HardFaultEventInfo ..> FileIOEventInfo : FileObject 候選比對
```

```mermaid
classDiagram
direction TB

class ProcessInfo {
  +UniqueProcessKey : UIntPtr
  +ProcessId : uint
  +ParentId : uint
  +SessionId : uint
  +ExitStatus : int
  +DirectoryTableBase : UIntPtr
  +Flags : uint
  +UserSID : string
  +ImageFileName : string
  +CommandLine : string
  +PackageFullName : string
  +ApplicationId : string
  +TimeStamp : DateTime
}
class ImageLoadEventInfo {
  +Timestamp : DateTime
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +ImageBase : ulong?
  +ImageSize : ulong?
  +ImageCheckSum : uint?
  +TimeDateStamp : uint?
  +DefaultBase : ulong?
  +FileName : string
}
class ImagePdbIdentityEventInfo {
  +Timestamp : DateTime
  +ImageBase : ulong
  +PdbGuid : Guid
  +PdbAge : uint
  +PdbFileName : string
}

ProcessInfo ..> ImageLoadEventInfo : payload ProcessId + image lifetime
ImageLoadEventInfo ..> ImagePdbIdentityEventInfo : ImageBase candidate
```

Microsoft 文件指出，`FileIo_Name.FileObject` 可用來比對磁碟 I/O 的 FileObject。
`ImageBase` 和 HardFault `FileObject` 關聯是欄位比對候選，不是 C# 導覽屬性。

### 服務、WMI、記憶體快照與電源計量器

```mermaid
classDiagram
direction TB

class ServiceStatusChangeEventInfo {
  +Timestamp : DateTime
  +ExecutionPhase : uint
  +CurrentState : uint
  +StartType : uint
  +ProcessId : uint
  +ServiceName : string
  +ImageName : string
  +ServiceManagementThreadId : uint
}
class ServiceSnapshotEventInfo {
  +ProcessId : uint
  +CurrentState : uint
  +SubProcessTag : uint
  +ServiceName : string
  +DisplayName : string
  +ProcessName : string
  +LoadOrderGroup : string
}
class ServiceGroupEventInfo {
  +Timestamp : DateTime
  +IsStart : bool
  +ThreadId : uint
  +GroupName : string
}
class ServiceMainEventInfo {
  +Timestamp : DateTime
  +IsStart : bool
  +ServiceName : string
}
class SystemConfigPnPEventInfo {
  +Timestamp : DateTime
  +Version : byte
  +DeviceId : string
  +DeviceDescription : string
  +FriendlyName : string
  +PdoName : string
  +ServiceName : string
}

ServiceStatusChangeEventInfo ..> ServiceGroupEventInfo : TID candidate
ServiceStatusChangeEventInfo ..> ServiceMainEventInfo : ServiceName candidate
ServiceSnapshotEventInfo ..> ServiceStatusChangeEventInfo : ServiceName candidate
SystemConfigPnPEventInfo ..> ServiceStatusChangeEventInfo : ServiceName candidate
```

```mermaid
classDiagram
direction TB

class WmiActivityEventInfo_11 {
  +Timestamp : DateTime
  +ProcessorNumber : byte
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +CorrelationId : string
  +GroupOperationId : uint
  +OperationId : uint
  +Operation : string
  +ClientMachine : string
  +ClientMachineFQDN : string
  +User : string
  +ClientProcessId : uint
  +ClientProcessCreationTime : ulong
  +NamespaceName : string
  +IsLocal : bool
}
class WmiActivityEventInfo_12 {
  +Timestamp : DateTime
  +ProcessorNumber : byte
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +GroupOperationId : uint
  +Operation : string
  +HostId : uint
  +ProviderName : string
  +ProviderGuid : string
  +Path : string
}
class WmiActivityEventInfo_22 {
  +Timestamp : DateTime
  +ProcessorNumber : byte
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +CorrelationId : string
  +GroupOperationId : uint
  +OperationId : uint
  +ClassName : string
  +MethodName : string
  +ImplementationClass : string
  +ClientMachine : string
  +ClientMachineFQDN : string
  +User : string
  +ClientProcessId : uint
  +ClientProcessCreationTime : ulong
  +NamespaceName : string
  +IsLocal : bool
}
class WmiActivityEventInfo_24 {
  +Timestamp : DateTime
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +NamespaceName : string
  +ClientProcessId : uint
  +IntervalMs : uint
  +Query : string
  +GroupOperationId : uint
}

WmiActivityEventInfo_11 ..> WmiActivityEventInfo_12 : GroupOperationId candidate
WmiActivityEventInfo_11 ..> WmiActivityEventInfo_22 : CorrelationId + operation ID candidate
WmiActivityEventInfo_11 ..> WmiActivityEventInfo_24 : GroupOperationId candidate
```

```mermaid
classDiagram
direction TB

class MemoryWorkingSetSnapshotEventInfo {
  +Timestamp : DateTime
  +Version : byte
  +Processes : IReadOnlyList~ProcessWorkingSetEntry~
}
class ProcessWorkingSetEntry {
  +ProcessId : uint
  +WorkingSetPageCount : long
  +CommitPageCount : long
  +VirtualSizePageCount : long
  +PrivateWorkingSetPageCount : long
}
class ProcessInfo {
  +UniqueProcessKey : UIntPtr
  +ProcessId : uint
  +ParentId : uint
  +SessionId : uint
  +ExitStatus : int
  +DirectoryTableBase : UIntPtr
  +Flags : uint
  +UserSID : string
  +ImageFileName : string
  +CommandLine : string
  +PackageFullName : string
  +ApplicationId : string
  +TimeStamp : DateTime
}
class PowerMeterPollingEventInfo_2 {
  +Timestamp : DateTime
  +ProcessorNumber : byte
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +MeterId : ulong
  +DefaultSamplingPeriodInMs : ulong
  +ChannelNameLength : uint
  +ChannelName : string
}
class PowerMeterPollingEventInfo_3 {
  +Timestamp : DateTime
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +MeterId : ulong
  +Value : ulong
}
class PowerMeterPollingEventInfo_4 {
  +Timestamp : DateTime
  +ProcessorNumber : byte
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +MeterId : ulong
  +AbsoluteEnergy : ulong
  +AbsoluteTime : ulong
}

MemoryWorkingSetSnapshotEventInfo *-- ProcessWorkingSetEntry : Processes[]
ProcessInfo ..> ProcessWorkingSetEntry : ProcessId + snapshot time (project join)
PowerMeterPollingEventInfo_2 ..> PowerMeterPollingEventInfo_3 : MeterId
PowerMeterPollingEventInfo_2 ..> PowerMeterPollingEventInfo_4 : MeterId
```

上圖中的 ServiceName、TID、WMI operation ID 與 MeterId 關係是本專案從實際解析欄位觀察到的候選比對；沒有足夠的公開 Microsoft event schema 可將它們一概視為跨版本穩定關係。Working-set `Processes` 陣列則是本專案 event payload 解析後的實際值集合，但其 EventId 2 schema 未在本次核對到的公開文件中確認。

### 其他已解析型別（無已確認的跨型別關聯）

檔案與磁碟型別已列於「檔案、磁碟、映像與硬錯誤事件」圖；TCP/IP 型別已列於
「其他以 PID 比對的候選關係」圖。以下類別也會由解析器產生，但目前沒有可確認的
跨型別關聯，因此以沒有連線的節點呈現。沒有連線不代表沒有解析該型別。

```mermaid
classDiagram
direction TB

class EVENT_RECORD {
  +EventHeader : EVENT_HEADER
  +BufferContext : ETW_BUFFER_CONTEXT
  +ExtendedDataCount : USHORT
  +UserDataLength : USHORT
  +ExtendedData : PEVENT_HEADER_EXTENDED_DATA_ITEM
  +UserData : PVOID
  +UserContext : PVOID
}
class CorrelationEventInfo {
  +Timestamp : DateTime
  +RawTimestamp : long
  +ProviderId : Guid
  +EventId : ushort
  +Version : byte
  +Opcode : byte
  +ProcessId : uint
  +ThreadId : uint
  +ActivityId : Guid
  +RelatedActivityId : Guid?
}

EVENT_RECORD ..> CorrelationEventInfo : 同一筆輸入記錄的關聯中繼資料
```

`EVENT_RECORD` 是輸入結構，不是解析器輸出的事件型別。其他未確認關係的解析 DTO 改用清單呈現，不再塞入一張無連線的大圖：

### 尚未確認領域物件關聯的型別

以下仍是目前 `OnEventRecord` 路徑的解析輸出；分組表示尚未確認穩定的跨型別 key，不代表型別不存在：

| 分類 | 型別 | 保留為未確認的原因 |
|---|---|---|
| 系統設定／狀態 | `SystemConfigEventInfo`、`SystemConfigPnPEventInfo`、`SystemPowerEventInfo` | 目前只有欄位或事件自身語意；未證實跨 provider 的穩定 instance key。 |
| 系統資源樣本 | `ProcessorDeliveredPerformanceEventInfo`、`MemoryUtilizationEventInfo`、`InterruptEventInfo`、`DpcEventInfo` | 處理器／系統時間序列，不是程序擁有的物件。 |
| 能源事件 | `EnergyEstimationEngineEventInfo_14`、`_18`、`_33`、`_35`、`_37` | 事件 payload 間沒有已由公開 schema 證實的共用 instance key；Event 37 的標頭 PID 不能直接當作 AppName 的程序 PID。 |
| Kernel ACPI | `KernelAcpiEventInfo_FrequentAmlMethod`、`_AmlMethodTrace`、`_TemperatureNotification`、`_TemperatureChange` | 有事件內欄位，未證實其跨事件識別鍵。 |
| 動態／原始酬載 | `KernelClassicEventInfo`、`ManifestEventInfo`、`UsbEventInfo`、`DxgKrnlEventInfo` | 依 provider/schema 解碼或保留原始 bytes，不等於完整的領域物件模型。 |
| 無連線識別碼 | `TcpIpTransferEventInfo`、`TcpIpControlEventInfo` | 可用 PID 做程序候選比對；沒有穩定 connection ID 就不把連線／傳輸畫成確定配對。 |

## 尚未釐清的對應與未使用的輔助程式

### Process Opcode 11

`ProcessProcessEvent` 將 Process 提供者 Opcode 11 對應到 `ProcessTerminateInfo`。
Microsoft 的 `Process_V2` MOF 頁面列出 Start／End／DCStart／DCEnd，以及事件型別 39
（`Defunct`），但沒有列出 Opcode 11 的此種對應。此列是程式碼中觀察到的對應，並非
經 MSDN 證實的等價關係；仍需提供者／版本特定的證據才能釐清。

### 此路徑不會輸出的已宣告型別

- 舊的 `DiskIoEventInfo` 清單仍未填入；應訂閱 `DiskIoInit`／`DiskIoComplete`。
  `DiskIoOperation` 是每筆完成事件的配對結果回呼，資料型別為
  `DiskIoMatchedOperation`；`DiskIoOperationCompleted` 保留舊的相容 DTO。
  沒有明確配對時，Initialization／ObservedDuration（舊 DTO 的 StartedAt／LatencyMilliseconds）
  為 null。只有訂閱其中一個配對結果回呼時才維護配對狀態及未配對計數。
- 這裡不會呼叫 `ProcessFileIoEvent`。目前啟用的 FileIO 分支由 `ParseFileIoPayload` 建立
  `FileIOEventInfo`，再由 `DispatchTypedFileIo` 按 opcode 派發已訂閱的強型別 DTO。
- `ImageLoadEventInfoRef` 和 `TryParseImageLoadPayloadRef` 雖有宣告，但目前啟用的
  Image 提供者分支不使用它們，而是輸出 `ImageLoadEventInfo`。
- WMI EventId 50 明確不處理；未知的 WMI ID 只會記錄結構描述資訊。

## 程式碼與結構描述參考

### 儲存庫程式碼

- [`EtlFileReader.cs`](./EtlFileReader.cs)：核心讀取生命週期、共用模型及 `OnEventRecord` 分流。
- [`EtlFileReader.FileIo.cs`](./EtlFileReader.FileIo.cs)：FileIO 事件、解析、`TryCreate`、名稱補入與 IRP 配對。
- [`EtlFileReader.DiskIo.cs`](./EtlFileReader.DiskIo.cs)：DiskIO 事件、解析及 IRP／種類／時間配對。
- [`ConsoleApp_SystemHealth/FileIoDiskCorrelator.cs`](../ConsoleApp_SystemHealth/FileIoDiskCorrelator.cs)：FileIO 與 disk 記錄的 consumer 後處理候選關聯，不是 EtlFileReader 原始型別。
- [`ConsoleApp_SystemHealth/Analyzer.cs`](../ConsoleApp_SystemHealth/Analyzer.cs)、
  [`MarkdownReport.cs`](../ConsoleApp_SystemHealth/MarkdownReport.cs)：TTID 執行緒／程序歸屬與 FileIO/磁碟活動報表的後處理；不新增原始 ETW 型別。
- [`EtlFileReader.Usb.cs`](./EtlFileReader.Usb.cs)：USB 提供者列舉、逐筆事件酬載與派發。
- [`EtlManifestDecoder.cs`](./EtlManifestDecoder.cs)：USB 與其他 manifest 事件共用的動態欄位模型及 TDH 解碼器。
- [`EtlReaderPlugins_UsbDataSource.cs`](./EtlReaderPlugins_UsbDataSource.cs)：USB handle、URB、USBVideo 與 Frame Server 彙整。
- [`TraceSession.cs`](./TraceSession.cs)：USB／相機提供者 GUID、FileIO 擷取旗標與監控設定。
- [`EtlFileReader.Gpu.cs`](./EtlFileReader.Gpu.cs)：GPU 原始及強型別事件模型和解析。
- [`EtlFileReader.SystemConfig.cs`](./EtlFileReader.SystemConfig.cs)：SystemConfig 和 PnP 事件模型及解析。
- [`EtlFileReader.ManifestKernel.cs`](./EtlFileReader.ManifestKernel.cs)：`ManifestEventInfo` 與 manifest／KernelClassic 回呼。
- [`GpuDataModels.cs`](./GpuDataModels.cs)：GPU 彙整模型。
- [`ReplayTrace.cs`](../ConsoleApp_TaskManagerReplay/ReplayTrace.cs)、
  [`ReplayBuilder.cs`](../ConsoleApp_TaskManagerReplay/ReplayBuilder.cs)：
  只作為原始事件欄位與時間 join 方法的參考；其衍生模型未納入本文件類別圖。
- [`ConsoleApp_UsbCameraTest/Program.cs`](../ConsoleApp_UsbCameraTest/Program.cs)：相機 ground-truth 擷取與 ETL 分析。

### Microsoft Learn／MSDN

- [EVENT_RECORD](https://learn.microsoft.com/windows/win32/api/evntcons/ns-evntcons-event_record)
  與 [EVENT_HEADER](https://learn.microsoft.com/windows/win32/api/evntcons/ns-evntcons-event_header)
- [EVENT_HEADER_EXTENDED_DATA_ITEM](https://learn.microsoft.com/windows/win32/api/evntcons/ns-evntcons-event_header_extended_data_item)
- [Process_V2](https://learn.microsoft.com/windows/win32/etw/process-v2) 與
  [Process_V2_TypeGroup1](https://learn.microsoft.com/windows/win32/etw/process-v2-typegroup1)
- [Thread_V2_TypeGroup1](https://learn.microsoft.com/windows/win32/etw/thread-v2-typegroup1)
- [CSwitch](https://learn.microsoft.com/windows/win32/etw/cswitch) 與
  [StackWalk_Event](https://learn.microsoft.com/windows/win32/etw/stackwalk-event)
- [DiskIo](https://learn.microsoft.com/windows/win32/etw/diskio)、
  [DiskIo_TypeGroup1](https://learn.microsoft.com/windows/win32/etw/diskio-typegroup1),
  [DiskIo_TypeGroup2](https://learn.microsoft.com/windows/win32/etw/diskio-typegroup2),
  [DiskIo_TypeGroup3](https://learn.microsoft.com/windows/win32/etw/diskio-typegroup3),
  以及 [FileIo_Name](https://learn.microsoft.com/windows/win32/etw/fileio-name)
- [FileIo](https://learn.microsoft.com/windows/win32/etw/fileio)、
  [FileIo_Create](https://learn.microsoft.com/windows/win32/etw/fileio-create)、
  [FileIo_SimpleOp](https://learn.microsoft.com/windows/win32/etw/fileio-simpleop)、
  [FileIo_ReadWrite](https://learn.microsoft.com/windows/win32/etw/fileio-readwrite)、
  [FileIo_Info](https://learn.microsoft.com/windows/win32/etw/fileio-info)、
  [FileIo_DirEnum](https://learn.microsoft.com/windows/win32/etw/fileio-direnum)、
  [FileIo_OpEnd](https://learn.microsoft.com/windows/win32/etw/fileio-opend)
- [DriverMajorFunctionCall](https://learn.microsoft.com/windows/win32/etw/drivermajorfunctioncall)、
  [DriverMajorFunctionReturn](https://learn.microsoft.com/windows/win32/etw/drivermajorfunctionreturn)、
  [DriverCompletionRoutine](https://learn.microsoft.com/windows/win32/etw/drivercompletionroutine)、
  [DriverCompleteRequest](https://learn.microsoft.com/windows/win32/etw/drivercompleterequest)、
  [DriverCompleteRequestReturn](https://learn.microsoft.com/windows/win32/etw/drivercompleterequestreturn)
- [Image_Load](https://learn.microsoft.com/windows/win32/etw/image-load)
- [TcpIp_V0_TypeGroup1](https://learn.microsoft.com/windows/win32/etw/tcpip-v0-typegroup1)
- [USB_DEVICE_DESCRIPTOR](https://learn.microsoft.com/windows-hardware/drivers/ddi/usbspec/ns-usbspec-_usb_device_descriptor)
- [追蹤 WMI 活動](https://learn.microsoft.com/windows/win32/wmisdk/tracing-wmi-activity)
- [Windows USB event tracing](https://learn.microsoft.com/windows-hardware/drivers/usbcon/usb-event-tracing-for-windows)
- [USB host-side driver architecture](https://learn.microsoft.com/windows-hardware/drivers/usbcon/usb-3-0-driver-stack-architecture)
- [Using activity ID GUIDs in USB ETW traces](https://learn.microsoft.com/windows-hardware/drivers/usbcon/using-usb-etw)
- [EVENT_DESCRIPTOR](https://learn.microsoft.com/windows/win32/api/evntprov/ns-evntprov-event_descriptor)
- [TdhGetEventInformation](https://learn.microsoft.com/windows/win32/api/tdh/nf-tdh-tdhgeteventinformation)
- [EVENT_PROPERTY_INFO](https://learn.microsoft.com/windows/win32/api/tdh/ns-tdh-event_property_info)
