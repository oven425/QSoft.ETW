# ConsoleApp_SystemHealth

以 QSoft.ETW 為核心的「系統健檢」工具：**不需要事先描述問題**，擷取或讀取一份 ETL 後，自動套用 Brendan Gregg 的 USE / TSA / Off-CPU 方法與 Tom Wilkie 的 RED 方法，輸出包含症狀 SLO 與資源證據分層的報告（`report.html` + `report.json` + `report.md`）。`report.md` 另外記錄這次執行的資訊（指令、機器、事件數、耗時），方便存檔和比對前後兩次結果。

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
`--triage` 輸出 `triage.json` / `triage.md`，以總 CPU、排除 `_Total` 聚合項目的單核心負載、Processor Queue Length、DPC/Interrupt、可用記憶體及磁碟延遲提出深入追蹤方向；PDH 約每 250 ms 採樣，會保留單核心 Max 與門檻持續時間，短於取樣窗的尖峰仍可能被平均掉。磁碟忙碌值單獨不會觸發建議；實際量測不足 10 秒時不提供焦點建議。磁碟延遲是各取樣 `_Total` Avg. Disk sec/Transfer（全磁碟平均）的 P95，不是逐 I/O 延遲。它是低成本定位線索，不是因果判定。`--focus` 可選 `cpu,memory,disk,network,gpu,audio,ui,devices,fileio,deep`，並保留核心排程事件；依賴來源會自動納入（memory→disk I/O、network→WLAN/WMI-Activity、audio→CPU 電源/WMI、devices→USB camera + Audio Engine、UI→GPU），報告範圍會列出展開後的擷取焦點。省略時仍啟用既有完整來源。ETW 報告會列出實際擷取來源、事件數與 provider 欄位樣本狀態。

Triage 建議門檻（PDH 每 250 ms 一筆；實際量測少於 10 秒只輸出「視窗不足」）：

| 建議 | 觸發條件（任一成立） |
|---|---|
| CPU | 總 CPU P95 ≥ 80% **且** Processor Queue P95 ≥ 1；單核心 P95 ≥ 80%；單核心 ≥ 80% 累計 ≥ 3 秒；單核心 Max ≥ 95%；DPC 或 Interrupt P95 ≥ 10% |
| Memory | 最低可用記憶體 ≤ 實體記憶體 10% |
| Disk | `_Total` Avg. Disk sec/Transfer P95 ≥ 50 ms（% Disk Time 單獨不觸發） |

`--focus` 依賴展開與排除表（未列出的來源不擷取；核心排程事件一律保留；任何 focus 都不給總分）：

| focus | 報告範圍 | 一併啟用 | 不含 |
|---|---|---|---|
| cpu | cpu | 電源/散熱、WMI-Activity、WHEA-Logger | disk、network、gpu、audio |
| memory | memory, disk | DiskIO、StorPort、WHEA-Logger、Resource-Exhaustion-Detector、MemInfoWS 逐行程工作集 | fileio、network |
| disk | disk | StorPort（Warning 以上） | memory、fileio |
| network | network | TCPIP ConnectPath、Winsock AFD、.NET ThreadPoolIO、WLAN-AutoConfig、WMI-Activity | devices |
| gpu | gpu | — | ui（Win32k）、audio |
| audio | cpu, audio | CPU 電源、WMI-Activity | devices（USB） |
| ui | gpu, ui | DxgKrnl/DWM | audio |
| devices | cpu, audio, devices | USB/UVC/FrameServer、Audio Engine、WLAN、WMI-Activity | disk、fileio |
| fileio | fileio | — | ALPC/SystemCall（deep） |
| deep | fileio, deep | FileIO | — |
`devices` 焦點使用 USB Headers 記錄逐 endpoint URB 次數/位元組/方向/錯誤，並啟用 UVC USBVideo 與 MF-FrameServer 相機事件。HID interrupt URB 可作滑鼠活動代理，但不解碼移動/點擊內容；webcam 只記錄 frame/stream 統計，不收集影像。USB 音訊裝置可見 USB endpoint 傳輸代理；Audio Engine Pump/glitch 可在播放期間提供系統音訊健康指標，但目前不能映射到特定內建或 USB 播放端點。相機/USB 驅動 DPC/ISR 只按模組統計，時間重疊不等同裝置因果。
`--focus devices,disk,fileio --seconds 20` 可在相機預覽/錄影時收集 USB、UVC/Frame Server、音訊引擎、DiskIO 與 FileIO；`fileio` 單獨模式不啟用 `deep` 所含的 ALPC/SystemCall。FileIO 依原始 EventID/Opcode 顯示；若 FileIO 與 DiskIO 都有相同非零 IRP，且 FileObject 相容，報告會標為 IRP request match；沒有 IRP 時若 FileObject、offset/size 可對上，則另外標成較弱的 FileObject path candidate 並顯示事件時差，不宣稱同一 request。FileIO 的 FileName 是 ETW 原始回報，可能只有 basename 或不完整路徑；raw ByteCount 未按 IRP 去重。相機 stream 活躍時間窗會分別標示 FileIO 與 DiskIO；時間重疊仍不是相機造成 I/O 的證明，未配對者不以時間鄰近猜配。USB webcam stream 可能產生大量 ETW events，建議先做短時間擷取。
每次 live capture 也會在 ETL 同目錄寫入 `capture-meta.json`，記錄前景行程/所在螢幕、使用者閒置、每秒各行程 WorkingSet/PrivateMemory 補充快照，以及擷取開始時的磁碟拓樸快照：ETW Disk number 對應到 Windows Device Manager 磁碟介面的名稱、vendor/model/bus type，並列出 volume GUID、mount path 與 disk extent。逐行程記憶體補充快照來自 Windows Process API，不偽裝成 ETW；MemInfoWS provider 有事件時仍保留在獨立的 ETW 工作集資料中，兩者會以 PID 和時間對照。此為靜態快照；RAID、Storage Spaces、VHD 或 USB bridge 下的 Windows 裝置不一定等於最底層實體媒體。顯示器資料是 DisplayConfig/Win32 API 靜態快照，不是 ETW；DxgKrnl 動態資料則列出 adapter/node 引擎忙碌、GPU queue、行程提交與 GPU memory usage。另啟用 DWM Core 的 DetailedFrameInformation、frame inconsistency、Composition 與 DwmFrameRate keywords，分析 compositor frame flags/FPS、frame glitch 事件及帶有 adapter LUID/target ID 的 output flip；若有 Event 451 `CurrentFrameId`，亦計算依 DWM 行程分組的 FrameId 增量、跳號、每 ID 間隔與中位數反推計數速率。該速率是 compositor 計數器活動代理，可能混合多輸出，不能當成逐螢幕刷新率、應用 FPS 或實際掉幀。adapter LUID 可用來對應螢幕與 ETW GPU adapter；Present 仍是提交畫面的代理，不能證明 scan-out 或畫面內容。Frame SLO 會依前景視窗所在螢幕的更新率套用門檻；舊 metadata 保留單螢幕欄位相容。分析 ETL 時會自動載入同目錄 metadata；Focused capture 會揭露未擷取範圍且不提供總分，缺少 metadata 的舊 ETL 不推測前景行為。

Live capture 期間每秒透過 Windows 網路介面 API 記錄介面 index/type/status、byte counters 與回報 link speed。相鄰 counters 計算逐介面 RX/TX throughput 與分方向鏈路利用率（平均/峰值）；loopback throughput 另列且不算外部鏈路百分比。counter 重設、介面 index 變動、缺少 link speed 或舊 ETL 無 metadata 時不輸出虛假的利用率。ETW 行程/連線 bytes 仍無法精確對應網卡；loopback 依 TcpIp 目的位址（IPv4 127/8、IPv6 ::1、::ffff:127.x）排除於 TCP 重傳率與 ETW Mbps 外，位址未知者視為外部並在報告揭露；Wi-Fi link-speed 比例不是 airtime/PHY utilization，虛擬介面可能與底層介面重疊，因此不加總多張介面的利用率。

Markdown/JSON 的顯示器區塊列出每個活動輸出、螢幕名稱/連接技術、解析度/刷新率、桌面位置、primary 狀態及 DxgKrnl Adapter LUID 對應；GPU 區塊另列逐 adapter/node 引擎利用率、行程提交的 DMA/Present/queue 統計，以及追蹤期間最後回報的 GPU memory usage。這些是現有 ETW 欄位可解析的活動代理，不保證是螢幕實際掃描輸出或完整記憶體起訖值；完整螢幕 DevicePath 保留於 JSON。HTML 版面不變。

健康分數以畫面、UI 回應、音訊與喚醒四個症狀 SLO 維度計分，資源 USE 發現不直接扣分。每個維度的違反率與違反深度各自正規化到 0–1，違反程度為 `max(違反率, 0.5 × 深度)`；依畫面/UI/音訊/喚醒的 40/30/30/20 分上限扣分，總分為 `max(0, 100 − 各維度扣分總和)`。報告會以 `scoreCoverage` 與分數說明揭露納入子分數的維度數／4 及百分比；只有 4/4 才可能給總分，部分 coverage 只顯示各維度子分數，不會把部分分數重新正規化成完整總分。未量測、樣本不足、擷取短於 10 秒、範圍不明或 ETW 遺失事件時不給總分。門檻、上限與換算曲線尚未以閒置/文書/編譯/遊戲/電池等場景校準，因此分數僅反映該次已量測症狀，不是整機可靠度保證，且校準前不可跨不同擷取設定比較。發現清單分為「症狀（SLO 違反）」與「證據層（資源與原因）」；前者依 SLO 扣分排序並以違反程度標示嚴重度，後者依嚴重度、信心排序（各規則內部 Score 單位不同，只在同一規則內比較，不跨規則相加或排序），用來協助解釋症狀。

CPU 焦點也收集電源/散熱事件；Kernel-Power AC/DC 來源變更會形成分段與時間標記，頻率與 ACPI 熱區樣本按來源分段彙總。Processor-Power idle exit 會列出 CSwitch `PreviousCState` 原始值分布；event 19 的逐核心 idle-state residency 以擷取開始/停止 accounting snapshots 的累積值差計算，並在 JSON/Markdown 報告中保留 raw state index，不假設它等同 C1/C2。ParkCore/UnparkCore 與 SoftParkStateChange 會分開重建可觀測的逐核心 parked 區間，並與 idle-wake 的 ReadyThread 時點對照；時間重疊只屬關聯證據。缺失配對快照、payload 解碼失敗或 ETW 遺失事件時，不提供 residency 結果；追蹤開始前已停放的狀態仍未知。CSwitch 尚無 processor-group key，因此 wake/parking 對時限 Group 0；遇到其他 group 會列出資料限制。HTML 版面未變更。AC/DC 狀態未觀察到時顯示未知；ACPI 熱區溫度不保證代表 CPU 封裝溫度。

`--profile` 會額外啟用約 1 ms 的 On-CPU 指令採樣與 Profile StackWalk，請用短時間、針對性的擷取以控制 ETL 大小與分析成本。報告提供全機及高採樣行程的自包含 SVG 火焰圖；可解析時使用本機映像/PDB 符號，否則顯示模組與位移，不連線外部符號伺服器。應用啟動量測以 ProcessStart 到 DxgKrnl 首個 Present 作圖形應用首幀代理；Present 不保證畫面已實際顯示，沒有 Present 也不代表啟動失敗。

## 報告內容

| 區塊 | 說明 |
|---|---|
| KPI | 健康分數（四個症狀 SLO 維度扣分）、CPU、DPC/ISR、即時逾時、畫面卡頓、磁碟延遲 |
| 問題清單 | 分為症狀與證據層；症狀依 SLO 扣分排序，並附「症狀 × 資源 × 機制」、信心、證據、加害者／受害者、時間窗與建議 |
| 症狀 SLO | 畫面、UI 回應、音訊、喚醒的量測狀態、SLI、目標與扣分；前提不足時標未量測或樣本不足 |
| 顯示器拓樸/GPU 呈現 | 活動螢幕的解析度、更新率、輸出技術、桌面位置與 adapter LUID；DxgKrnl adapter/node 引擎忙碌、GPU queue、行程提交與記憶體變化；DWM compositor frame flags/FPS/glitch 與有 target ID 的 flip |
| GPU 行程/Present | DMA packet/PID、Present-marked packet、engine execution 與 queue 延遲；Present 是提交代理，不代表 scan-out 或逐螢幕掉幀 |
| 時間軸熱圖 | 各資源壓力的時間分佈，疊加 RED 症狀與程式啟動標記 |
| USE 表 | 各資源的 Utilization／Saturation／Errors；量不到的標 `?`。Errors 一律附分母，provider 未啟用時明示「未量測」而不是 0（見下方 Errors 來源） |
| 網卡鏈路利用率 | 逐介面 RX/TX counters、throughput、平均/峰值 link-speed 利用率；Loopback 獨立列出，不視為外部鏈路流量 |
| RED 表 | 自動辨識的使用者可感受路徑（即時週期執行緒、畫面 Present、執行緒喚醒、磁碟 I/O、應用啟動到首個 Present） |
| 行程 | 疑似延誤他人（造成他人等待，近似分攤且上限為該行程 on-CPU 時間）與受延誤排名，含 Running 占比與 Profile 樣本 |
| Kernel Queue 等待 | 依行程彙總 `WrQueue` 等待段數、累積時間、P95 與最大值；可能包含 IOCP，非 IOCP queue depth |
| USB 裝置/endpoint | USB descriptor 可辨識的裝置與端點傳輸次數、位元組、方向、失敗、非 Interrupt P95；不是 bus utilization |
| Webcam | USBVideo frame count/bytesCopied 與 FrameServer stream sample/FPS/drop statistics；不包含影像內容 |
| USB/HID/Audio/Camera DPC/ISR | 已知模組的中斷時間/次數；控制器模組可能服務多個裝置，不作單一裝置因果證明 |
| 磁碟拓樸 | Disk number 對應 Device Manager 磁碟介面名稱與型號、volume mount path/extent；靜態快照，不保證穿透 RAID/虛擬化到實體媒體 |
| FileIO↔DiskIO | 以相同非零 IRP 且相容 FileObject 精確連結檔案路徑與磁碟操作；未配對量明示，不用時間鄰近猜配 |
| 相機期間 FileIO/DiskIO | FileIO 原始事件依 EventID/Opcode 與路徑彙總；相機 stream 時窗內的 DiskIO 列 issuing thread/磁碟及可用的 IRP 配對路徑；時窗重疊不是相機因果 |
| On-CPU 火焰圖 | 使用 `--profile` 時提供全機與高採樣行程的內嵌 SVG；JSON 保留 folded stacks |
| 驅動程式 | DPC/ISR 依模組彙總 |
| 已排除／未涵蓋 | 檢查過且正常的項目；因缺少事件而無法判斷的項目及開啟方式 |
| Provider 驗證 | 每種事件來源的啟用狀態、事件數、解碼 payload 樣本數；零事件只代表該段時間未觀察到,不等於 provider 故障 |

分析既有 ETL 時若沒有擷取來源中繼資料，無事件來源會標示「啟用狀態未知」，不會推斷為未啟用。

信心等級：**高** = TSA 因果拆解（精確事件）；**中** = 時間窗關聯；**低** = 推論。追蹤有遺失事件時，所有發現的信心等級降一級。

## 分析方法

1. **TSA 狀態機**（`Scheduling.cs`）：合併 CSwitch 與 ReadyThread 事件，把每個執行緒的時間拆成 Running／Interrupted（被 DPC/ISR 搶走）／Runnable（排程延遲）／Preempted／Paging／DiskIO／Lock／Ipc／Sleep／Throttled／Suspended／Waiting／QueueWait。等待原因依 KWAIT_REASON 分類；`WrQueue` 另列為 kernel queue wait，可能包含 IOCP，但不代表 IOCP 專屬等待、封包佇列深度或 backlog；封包 enqueue/dequeue 需應用程式 instrumentation。一般 Waiting 期間只把同一 issuing TID 的磁碟 I/O 實際重疊子區間改歸 DiskIO，hard fault 重疊歸 Paging。實機同步與 overlapped 寫入都未呈現 `IrpFlags & 0x4` 差異，因此不以該位推斷 API 同步性。System（PID 4）工作執行緒的分頁／鎖待命不算停頓。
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
6. **因果圖合併**：兩個 finding 必須有同名、同類型的主要 culprit（雙方在各自同單位 culprit 貢獻中都至少占 50%），且實際時間窗重疊至少達症狀窗的一半；沒有可比較時間窗就不合併。合併保留子 finding 證據並採較低信心；不以中間 finding 傳遞合併，也不合併兩個不同 SLO 症狀。時間窗相關代表關聯，不單獨證明因果。
7. **裝置層規則**（`Devices.cs`）：
   - USB：URB 失敗（排除正常的取消）、錯誤事件、連接埠斷線、D0 喚醒 ≥ 500 ms。
   - 網路：非 loopback 重傳 ≥ 20 次且 ≥ 送出事件的 2%（未校準的代理門檻，信心 Medium）；沒有送出事件可當分母時列為 Low 信心，不判健康；連線重試偏多。
   - Wi-Fi：8002 連線失敗、8003 中斷、8004 封鎖。
   - PnP：219／401／411／860 啟動失敗、1010／1011 意外移除、902／904 Watchdog、216→218 啟動 ≥ 2 秒、810 重新列舉風暴。
   - GPU：540／541 TDR。
   - Win32k UI：37／38 桌面輸入/訊息延遲、172／173 沉浸式應用程式輸入/訊息延遲；Severity 依事件延遲與次數分級。

## 資料需求

擷取模式會自動開啟以下來源：

- Kernel 旗標：`PROCESS`、`THREAD`、`IMAGE_LOAD`、`CSWITCH`、`DISPATCHER`（ReadyThread）、`DPC`、`INTERRUPT`、`DISK_IO`、`NETWORK_TCPIP`、`MEMORY_HARD_FAULTS`
- Provider：Kernel-Memory MemInfo/MemInfoWS、WMI-Activity（11 開始／13 結束＋ResultCode／5858 錯誤）、DxgKrnl（GPU、queue、engine、TDR、PerfData、Power）、Processor-Power（頻率／散熱）、USB（UCX／USBHUB3，Headers 層級）、USBVideo、MF-FrameServer、Kernel-PnP、WLAN-AutoConfig、Microsoft-Windows-Winsock-AFD、.NET Runtime ThreadPoolIO、Microsoft-Windows-Audio（已排除高頻診斷事件）、Microsoft-Windows-Win32k（UIUnresponsiveness keyword）、WHEA-Logger、StorPort（Level ≤ Warning）、Resource-Exhaustion-Detector、Microsoft-Windows-TCPIP（ConnectPath keyword `0x400000000`）

Errors 來源與分母：

| 列 | 錯誤 | 分母／判讀 |
|---|---|---|
| CPU | WHEA 處理器 18–21、28/29：已修正（Level 3）／致命（Level ≤ 2） | 擷取期間計數；有致命為 Bad、有已修正為 Warn |
| 記憶體 | WHEA 記憶體 22/23、46–49；Resource-Exhaustion 1003（低虛擬記憶體，與 2004/1008 診斷取最大值）；`capture-meta.json` 每秒 `GetPerformanceInfo` commit/limit | commit 峰值占 limit 比例；≥ 90% 為 Warn，低虛擬記憶體為 Bad |
| 磁碟 | StorPort 錯誤（逾時 500/502/509、重設 1/2/501/550/561 等）；慢 I/O 警告 554/557/1438 另計 | 錯誤數 / DiskIO 完成數 |
| 網路、TCP 連線建立 | TCPIP 1002→1033 以 `Tcb` 配對握手時間；失敗 1034 等；1029 與 `STATUS_CANCELLED` 是用戶端取消，另計 | 以 `Tcb`＋世代去重的連線嘗試（Tcb 是 kernel 指標會重用），排除 loopback；沒有 TCPIP manifest 時退回 Kernel TcpIp Fail /(Connect+Fail) |
| WMI 查詢 | 13 的 ResultCode≠0 與 5858（無 OperationId）取最大值，避免重複計 | 11 的操作數；11→13 以 `OperationId` 配對 P50/P95/P99 |
| USB、Wi-Fi | URB 實際失敗（排除取消）；WLAN 8002 連線失敗 | URB 總數；8000 連線嘗試（或 8001+8002） |

NDIS 網卡硬體錯誤仍未收集。

加上 `--stacks` 時，另外收集 CSwitch 與 ReadyThread 的呼叫堆疊，會增加 ETL 大小與分析時間。Off-CPU Waiting 分類使用等待執行緒恢復執行時的 switch-in 堆疊，依模組名稱啟發式分類其剛結束的等待；不是函式符號解析或因果證明，未命中者保留為「未知」。分析既有 ETL 時，缺少的來源會列在報告的「未涵蓋範圍」。

## QSoft.ETW 擴充

為了支援這個工具，`EtlFileReader` 新增了以下事件：

- `ThreadReady`（ReadyThread，opcode 50）
- `StackWalk`（StackWalk provider，opcode 32）
- `HardFault`（PageFault provider，opcode 32）
- `TcpIpControl`：TCP 連線、中斷、重傳、接受、重試、失敗（Kernel TcpIp opcode 12–17／28–32）
- `ManifestEvent`：搭配 `SubscribeManifestEvents(providerId, eventIds)`，用 TDH 解碼任何 manifest provider 的事件。欄位只在回呼期間有效。

`TraceSession` 的 `KernelStackTraceTarget` 新增了 `ReadyThread`。`TraceSessionBuilder` 也新增了以下方法與常數：

- 方法：`WithPnPMonitoring()`、`WithWlanMonitoring()`、`WithAudioGlitchMonitoring()`、`WithCameraMonitoring()`、`WithWin32kUiMonitoring()`
- 常數：Kernel-PnP、WLAN、Audio、Win32k 的 provider GUID 與 keyword、`AudioGlitchEventIds`、`AudioNoisyEventIds`、`DxgKrnlTdrEventIds`、`Win32kUiDelayEventIds`

除錯時可設定環境變數 `SYSTEMHEALTH_DUMP_DEVICES=1`，把裝置事件的 ID 與欄位印到主控台。

> Win32k UI 延遲 payload 已在測試視窗上驗證：事件 38 `MessageCheckDelay` 解出 `DelayTimeMs`、`ImagePath`、PID 與 TID，且能與排程狀態關聯。其他 provider 的不同 OS／事件版本仍需更多實際追蹤驗證。
