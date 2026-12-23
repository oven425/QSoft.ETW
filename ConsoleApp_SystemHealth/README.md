# ConsoleApp_SystemHealth

以 QSoft.ETW 為核心的「系統健檢」工具：**不需要事先描述問題**，擷取或讀取一份 ETL 後，自動套用 Brendan Gregg 的 USE / TSA / Off-CPU 方法與 Tom Wilkie 的 RED 方法，輸出一份依影響排序的整體問題報告（`report.html` + `report.json` + `report.md`）。`report.md` 另外記錄這次執行的資訊（指令、機器、事件數、耗時），方便存檔和比對前後兩次結果。

## 使用方式

```powershell
# 擷取(需系統管理員)。預設 60 秒,問題重現後按 Ctrl+C 可提早結束並分析
dotnet run --project ConsoleApp_SystemHealth -- --seconds 60
# 同時收集 CSwitch/ReadyThread 呼叫堆疊(增加 ETL 大小與分析時間)
dotnet run --project ConsoleApp_SystemHealth -- --seconds 60 --stacks
# 以約 1 ms 間隔採樣 CPU 指令與呼叫堆疊,產生 On-CPU 火焰圖
dotnet run --project ConsoleApp_SystemHealth -- --seconds 30 --profile
# 分析既有 ETL(不需系統管理員)
dotnet run --project ConsoleApp_SystemHealth -- --analyze trace.etl --output out
# 自我測試(合成事件,不需 ETL)
dotnet run --project ConsoleApp_SystemHealth -- --self-test
# Counter-only 快篩(不啟動 ETW)
dotnet run --project ConsoleApp_SystemHealth -- --triage --seconds 60
# 依快篩建議收斂 ETW 來源;未指定 --focus 時仍採完整來源
dotnet run --project ConsoleApp_SystemHealth -- --seconds 60 --focus cpu,memory,disk
```

預設輸出到 `health-results\yyyyMMdd_HHmmss\`。
`--triage` 輸出 `triage.json` / `triage.md`,以 CPU、可用記憶體、磁碟忙碌與延遲提出深入追蹤方向；它是低成本定位線索,不是因果判定。`--focus` 可選 `cpu,memory,disk,network,gpu,audio,ui,devices,deep`，並保留核心排程事件；省略時仍啟用既有完整來源。ETW 報告會列出實際擷取來源、事件數與 provider 欄位樣本狀態。

CPU 焦點也收集電源/散熱事件；Kernel-Power AC/DC 來源變更會形成分段與時間標記，頻率與 ACPI 熱區樣本按來源分段彙總。Processor-Power idle exit 會列出 CSwitch `PreviousCState` 原始值分布，並收集 ParkCore/UnparkCore、SoftParkStateChange 與 idle rundown 事件；原始狀態分布不是 C-state residency，亦未映射為 C1/C2。AC/DC 狀態未觀察到時顯示未知；ACPI 熱區溫度不保證代表 CPU 封裝溫度。C-state 停留時間與按深 C-state 分組的喚醒延遲仍未實作。

`--profile` 會額外啟用約 1 ms 的 On-CPU 指令採樣與 Profile StackWalk，請用短時間、針對性的擷取以控制 ETL 大小與分析成本。報告提供全機及高採樣行程的自包含 SVG 火焰圖；可解析時使用本機映像/PDB 符號，否則顯示模組與位移，不連線外部符號伺服器。應用啟動量測以 ProcessStart 到 DxgKrnl 首個 Present 作圖形應用首幀代理；Present 不保證畫面已實際顯示，沒有 Present 也不代表啟動失敗。

## 報告內容

| 區塊 | 說明 |
|---|---|
| KPI | 健康分數（100 扣除各發現權重：嚴重 25／高 15／中 7／低 2）、CPU、DPC/ISR、即時逾時、畫面卡頓、磁碟延遲 |
| 問題清單 | 每項以「症狀 × 資源 × 機制」描述，附信心等級、證據、加害者／受害者、時間窗與建議 |
| 時間軸熱圖 | 各資源壓力的時間分佈，疊加 RED 症狀與程式啟動標記 |
| USE 表 | 各資源的 Utilization／Saturation／Errors；量不到的標 `?` |
| RED 表 | 自動辨識的使用者可感受路徑（即時週期執行緒、畫面 Present、執行緒喚醒、磁碟 I/O、應用啟動到首個 Present） |
| 行程 | 加害者（造成他人等待）與受害者（受到延誤）排名，含 Running 占比與 Profile 樣本 |
| On-CPU 火焰圖 | 使用 `--profile` 時提供全機與高採樣行程的內嵌 SVG；JSON 保留 folded stacks |
| 驅動程式 | DPC/ISR 依模組彙總 |
| 已排除／未涵蓋 | 檢查過且正常的項目；因缺少事件而無法判斷的項目及開啟方式 |
| Provider 驗證 | 每種事件來源的啟用狀態、事件數、解碼 payload 樣本數；零事件只代表該段時間未觀察到,不等於 provider 故障 |

分析既有 ETL 時若沒有擷取來源中繼資料，無事件來源會標示「啟用狀態未知」，不會推斷為未啟用。

信心等級：**高** = TSA 因果拆解（精確事件）；**中** = 時間窗關聯；**低** = 推論。追蹤有遺失事件時，所有發現的信心等級降一級。

## 分析方法

1. **TSA 狀態機**（`Scheduling.cs`）：合併 CSwitch 與 ReadyThread 事件，把每個執行緒的時間拆成 Running／Interrupted（被 DPC/ISR 搶走）／Runnable（排程延遲）／Preempted／Paging／DiskIO／Lock／Ipc／Sleep／Throttled／Suspended／Waiting。等待原因依 KWAIT_REASON 分類；一般等待期間若有自己發出的磁碟 I/O 或 hard fault，改歸到 DiskIO／Paging。System（PID 4）工作執行緒的分頁／鎖待命不算停頓。
2. **歸咎**：Runnable 期間歸咎給當時佔用該核心的行程；核心閒置卻仍延遲則歸咎給電源管理（C-state／核心停駐）。鎖等待歸咎給喚醒者（釋放者，需要 ReadyThread）。
3. **USE**：CPU（使用率、some 壓力，相當於 PSI 概念）、DPC/ISR（單核佔比）、記憶體（分頁停頓、可用記憶體）、磁碟、網路（TCP 重傳率、連線重試／失敗）、GPU（含 TDR）、USB、PnP 裝置、Wi-Fi、音訊引擎、CPU 頻率、散熱節流、鎖。
4. **RED 路徑自動辨識**：
   - 週期執行緒：屬於 audiodg；或執行緒名稱含 audio／mmcss／media 且優先權 ≥ 16；或優先權 ≥ 24。另需至少 50 次啟動、中位週期在 0.5–100 ms、規律度 ≥ 0.6。一般程式在優先權 16–23 的計時器執行緒不算，避免誤判。
   - **間隔逾時**只用在音訊執行緒，判定條件：間隔 > max(1.8×週期, 週期+3 ms)，且同一時段能找到直接原因（長 DPC/ISR、本執行緒在排隊、分頁）。否則多半只是串流暫停，不計入。
   - **喚醒延遲逾時**需要 ReadyThread：延遲 > max(0.5×週期, 2 ms)。
   - 畫面：依行程統計 Present 間隔，卡頓定義為間隔 > max(2×中位數, 中位數+8 ms)。
   - 音訊引擎 Pump（Microsoft-Windows-Audio 135／140）：間隔 `TimeDelta` > 1.5×`DevicePeriod` 算逾時，超過 50 個週期則視為串流重新開始；`WorkDuration` > `MaxWorkDuration` 算超時。glitch 事件（18、19、26–49、142）直接計為錯誤。
   - UI 訊息/輸入處理（Microsoft-Windows-Win32k 37／38／172／173）：以 `DelayTimeMs` 計數與排序，並在事件延遲區間對應目標 TID 的 Running／Runnable／資源等待狀態。事件測得的延遲不等同視窗整段無回應時間；TSA 是時間窗關聯，不單獨證明因果。
   - USB URB 與 TCP 連線建立。
5. **時間窗關聯**：程式啟動後 3 秒內的症狀密度，至少要是「非啟動時段」基線的 3 倍，且該程式在這 3 秒內用了 ≥ 50 ms CPU，才列為「程式啟動伴隨卡頓／斷音」。加害者依實際 CPU 時間排序。
6. **合併同一原因**：「程式啟動衝擊」與「即時逾時（原因為 CPU）」的時間窗若有一半以上落在「CPU 飽和」時段內，會併成同一個「CPU 尖峰」發現，只扣一次分。本工具自身（以及啟動它的 dotnet）不列為加害者。
7. **裝置層規則**（`Devices.cs`）：
   - USB：URB 失敗（排除正常的取消）、錯誤事件、連接埠斷線、D0 喚醒 ≥ 500 ms。
   - 網路：重傳 ≥ 20 次且 ≥ 送出事件的 2%；連線重試偏多。
   - Wi-Fi：8002 連線失敗、8003 中斷、8004 封鎖。
   - PnP：219／401／411／860 啟動失敗、1010／1011 意外移除、902／904 Watchdog、216→218 啟動 ≥ 2 秒、810 重新列舉風暴。
   - GPU：540／541 TDR。
   - Win32k UI：37／38 桌面輸入/訊息延遲、172／173 沉浸式應用程式輸入/訊息延遲；Severity 依事件延遲與次數分級。

## 資料需求

擷取模式會自動開啟以下來源：

- Kernel 旗標：`PROCESS`、`THREAD`、`IMAGE_LOAD`、`CSWITCH`、`DISPATCHER`（ReadyThread）、`DPC`、`INTERRUPT`、`DISK_IO`、`NETWORK_TCPIP`、`MEMORY_HARD_FAULTS`
- Provider：Kernel-Memory MemInfo、WMI-Activity、DxgKrnl（GPU 與 TDR）、Processor-Power（頻率／散熱）、USB（UCX／USBHUB3，Headers 層級）、Kernel-PnP、WLAN-AutoConfig、Microsoft-Windows-Audio（已排除高頻診斷事件）、Microsoft-Windows-Win32k（UIUnresponsiveness keyword）

加上 `--stacks` 時，另外收集 CSwitch 與 ReadyThread 的呼叫堆疊，會增加 ETL 大小與分析時間。Off-CPU Waiting 分類使用等待執行緒恢復執行時的 switch-in 堆疊，依模組名稱啟發式分類其剛結束的等待；不是函式符號解析或因果證明，未命中者保留為「未知」。分析既有 ETL 時，缺少的來源會列在報告的「未涵蓋範圍」。

## QSoft.ETW 擴充

為了支援這個工具，`EtlFileReader` 新增了以下事件：

- `ThreadReady`（ReadyThread，opcode 50）
- `StackWalk`（StackWalk provider，opcode 32）
- `HardFault`（PageFault provider，opcode 32）
- `TcpIpControl`：TCP 連線、中斷、重傳、接受、重試、失敗（Kernel TcpIp opcode 12–17／28–32）
- `ManifestEvent`：搭配 `SubscribeManifestEvents(providerId, eventIds)`，用 TDH 解碼任何 manifest provider 的事件。欄位只在回呼期間有效。

`TraceSession` 的 `KernelStackTraceTarget` 新增了 `ReadyThread`。`TraceSessionBuilder` 也新增了以下方法與常數：

- 方法：`WithPnPMonitoring()`、`WithWlanMonitoring()`、`WithAudioGlitchMonitoring()`、`WithWin32kUiMonitoring()`
- 常數：Kernel-PnP、WLAN、Audio、Win32k 的 provider GUID 與 keyword、`AudioGlitchEventIds`、`AudioNoisyEventIds`、`DxgKrnlTdrEventIds`、`Win32kUiDelayEventIds`

除錯時可設定環境變數 `SYSTEMHEALTH_DUMP_DEVICES=1`，把裝置事件的 ID 與欄位印到主控台。

> Win32k UI 延遲 payload 已在測試視窗上驗證：事件 38 `MessageCheckDelay` 解出 `DelayTimeMs`、`ImagePath`、PID 與 TID，且能與排程狀態關聯。其他 provider 的不同 OS／事件版本仍需更多實際追蹤驗證。
