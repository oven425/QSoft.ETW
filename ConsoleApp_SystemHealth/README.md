# ConsoleApp_SystemHealth

以 QSoft.ETW 為核心的「系統健檢」工具：**不需要事先描述問題**，擷取或讀取一份 ETL 後，自動套用 Brendan Gregg 的 USE / TSA / Off-CPU 方法與 Tom Wilkie 的 RED 方法，輸出一份依影響排序的整體問題報告（`report.html` + `report.json` + `report.md`）。`report.md` 另外記錄這次執行的資訊（指令、機器、事件數、耗時），方便存檔和比對前後兩次結果。

## 使用方式

```powershell
# 擷取(需系統管理員)。預設 60 秒,問題重現後按 Ctrl+C 可提早結束並分析
dotnet run --project ConsoleApp_SystemHealth -- --seconds 60
# 同時收集 CSwitch/ReadyThread 呼叫堆疊(可回推鎖/喚醒位置所在模組)
dotnet run --project ConsoleApp_SystemHealth -- --seconds 60 --stacks
# 分析既有 ETL(不需系統管理員)
dotnet run --project ConsoleApp_SystemHealth -- --analyze trace.etl --output out
# 自我測試(合成事件,不需 ETL)
dotnet run --project ConsoleApp_SystemHealth -- --self-test
```

預設輸出到 `health-results\yyyyMMdd_HHmmss\`。

## 報告內容

| 區塊 | 說明 |
|---|---|
| KPI | 健康分數（100 扣除各發現權重：嚴重 25／高 15／中 7／低 2）、CPU、DPC/ISR、即時逾時、畫面卡頓、磁碟延遲 |
| 問題清單 | 每項以「症狀 × 資源 × 機制」描述，附信心等級、證據、加害者／受害者、時間窗與建議 |
| 時間軸熱圖 | 各資源壓力的時間分佈，疊加 RED 症狀與程式啟動標記 |
| USE 表 | 各資源的 Utilization／Saturation／Errors；量不到的標 `?` |
| RED 表 | 自動辨識的使用者可感受路徑（即時週期執行緒、畫面 Present、執行緒喚醒、磁碟 I/O） |
| 行程 | 加害者（造成他人等待）與受害者（受到延誤）排名 |
| 驅動程式 | DPC/ISR 依模組彙總 |
| 已排除／未涵蓋 | 檢查過且正常的項目；因缺少事件而無法判斷的項目及開啟方式 |

信心等級：**高** = TSA 因果拆解（精確事件）；**中** = 時間窗關聯；**低** = 推論。追蹤有遺失事件時，所有發現的信心等級降一級。

## 分析方法

1. **TSA 狀態機**（`Scheduling.cs`）：合併 CSwitch 與 ReadyThread 事件，把每個執行緒的時間拆成 Running／Interrupted（被 DPC/ISR 搶走）／Runnable（排程延遲）／Preempted／Paging／DiskIO／Lock／Ipc／Sleep／Throttled／Suspended／Waiting。等待原因依 KWAIT_REASON 分類；一般等待期間若有自己發出的磁碟 I/O 或 hard fault，改歸到 DiskIO／Paging。System（PID 4）工作執行緒的分頁／鎖待命不算停頓。
2. **歸咎**：Runnable 期間歸咎給當時佔用該核心的行程；核心閒置卻仍延遲則歸咎給電源管理（C-state／核心停駐）。鎖等待歸咎給喚醒者（釋放者，需要 ReadyThread）。
3. **USE**：CPU（使用率、some 壓力，相當於 PSI 概念）、DPC/ISR（單核佔比）、記憶體（分頁停頓、可用記憶體）、磁碟、網路、GPU、CPU 頻率、散熱節流、鎖。
4. **RED 路徑自動辨識**：
   - 週期執行緒：優先權 ≥ 16 或屬於 audiodg，且至少 50 次啟動、中位週期在 0.5–100 ms、規律度 ≥ 0.6。
   - **間隔逾時**只用在音訊執行緒，判定條件：間隔 > max(1.8×週期, 週期+3 ms)，且同一時段能找到直接原因（長 DPC/ISR、本執行緒在排隊、分頁）。否則多半只是串流暫停，不計入。
   - **喚醒延遲逾時**需要 ReadyThread：延遲 > max(0.5×週期, 2 ms)。
   - 畫面：依行程統計 Present 間隔，卡頓定義為間隔 > max(2×中位數, 中位數+8 ms)。
5. **時間窗關聯**：程式啟動後 3 秒內的症狀密度，至少要是「非啟動時段」基線的 3 倍，才列為「程式啟動伴隨卡頓／斷音」。

## 資料需求

擷取模式會自動開啟以下來源：`PROCESS`、`THREAD`、`IMAGE_LOAD`、`CSWITCH`、`DISPATCHER`（ReadyThread）、`DPC`、`INTERRUPT`、`DISK_IO`、`NETWORK_TCPIP`、`MEMORY_HARD_FAULTS`、Kernel-Memory MemInfo、WMI-Activity、DxgKrnl（GPU）、Processor-Power（頻率／散熱）；加上 `--stacks` 時另外收集 CSwitch 與 ReadyThread 的呼叫堆疊。分析既有 ETL 時，缺少的來源會列在報告的「未涵蓋範圍」。

## QSoft.ETW 擴充

為了支援這個工具，`EtlFileReader` 新增了以下事件：

- `ThreadReady`（ReadyThread，opcode 50）
- `StackWalk`（StackWalk provider，opcode 32）
- `HardFault`（PageFault provider，opcode 32）

`TraceSession` 的 `KernelStackTraceTarget` 也新增了 `ReadyThread`。

> 注意：這三種事件的 payload 版本差異，目前只依照公開 MOF 定義實作，尚未用含有這些事件的真實追蹤驗證。
