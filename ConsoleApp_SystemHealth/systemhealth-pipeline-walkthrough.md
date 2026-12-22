# QSoft.ETW SystemHealth 處理流程全解

版本：master b6e36c35（2026-12-18）。依據：ConsoleApp_SystemHealth 原始碼靜態閱讀＋Linux 合成驗證。
一句話：**ETW 事件 → 中性紀錄 → TSA 狀態重播 → USE/RED 指標 → 規則套門檻產生 finding → severity 權重扣分 → 報告。**
USE/RED 只負責「量什麼」，判斷與評分在規則層，都是自訂啟發式，不是 USE/RED 標準的一部分。

---

## 階段 0：擷取（Program.cs）

預設擷取 60 秒，或分析既有 ETL。`--stacks` 加開 CSwitch/ReadyThread 堆疊。

Kernel flags：PROCESS、THREAD、IMAGE_LOAD、CSWITCH、DISPATCHER（ReadyThread）、DPC、INTERRUPT、DISK_IO、NETWORK_TCPIP、MEMORY_HARD_FAULTS。

Manifest providers：Kernel-Memory（MemInfo）、WMI-Activity、DxgKrnl（GPU/TDR）、Processor-Power（頻率/熱）、USB UCX/USBHUB3、Kernel-PnP、WLAN-AutoConfig、Audio（pump/glitch）、Win32k（UI 無回應）。

注意：全部 provider 同時開，沒有 counter-only 分診模式，觀察者效應與遺失事件風險自負。

## 階段 1：事件 → 中性紀錄（TraceData.cs）

ETW 事件解析成與 ETW 無關的 record 清單，後面所有分析只吃 record：

- SwitchRec：核心、舊/新 TID、舊執行緒 KTHREAD_STATE＋KWAIT_REASON、優先權
- ReadyRec：被喚醒 TID、喚醒者 TID、是否 DPC 喚醒
- InterruptRec：DPC/ISR 區間＋routine（驅動）
- DiskRec：起訖、發出 TID、磁碟、大小、種類（無同步旗標——已知缺口）
- HardFaultRec、NetRec（時間/PID/大小/方向，無 TID 無位址）、GPU、USB、PnP、WLAN、Audio、UI 等裝置紀錄

這層隔離是演算法能在 Linux 上用合成資料驗證的原因。

## 階段 2：TSA 狀態重播（Scheduling.cs）

CSwitch＋ReadyThread 依時間合併重播（同時間 Ready 先於 CSwitch），每個執行緒維護 Live 狀態機：

1. Switch-out：結算 Running，用 `Categorize(OldState, OldWaitReason)` 決定進入哪個等待狀態或 Preempted/Dead。
2. ReadyThread：結束等待、記錄喚醒者（blame 來源）、進入 Runnable、開始計喚醒延遲。
3. Switch-in：結算 Runnable（排隊時間）或 Preempted；無 ReadyThread 資料時整段等待一次結算。
4. Trace 結束：未結算區間截斷。

WaitReason 分類表（12 狀態）：Running、Interrupted、Runnable、Preempted、Paging（WrPageIn/Transition 等）、DiskIO、Lock（WrMutex/WrPushLock 等）、Ipc（WrLpcReceive/Reply）、Sleep、Throttled（WrCpuRateControl）、Suspended、Waiting（兜底）。

後處理修正：
- DPC/ISR 區間合併後從 Running 扣除轉 Interrupted，巢狀中斷不重複扣。
- Waiting 區間與自身 hard fault 重疊部分切 Paging、與自身磁碟 I/O 重疊切 DiskIO（推論，async 會誤判——已知缺口）。
- System 行程（PID 0/4）的 Paging/Lock 改回 Waiting（standby 不是停滯）。

歸咎（blame）在狀態轉換時記錄：Runnable 結算時記核心最後佔用者；Lock 結束時記喚醒者。兩者都是近似推論。

## 階段 3：指標計算（Analyzer.cs）——USE 與 RED 在這裡量

### USE（資源層：每個資源問忙不忙／排不排隊／出不出錯）

| 資源 | U 利用率 | S 飽和 | E 錯誤 |
|---|---|---|---|
| CPU | 平均/尖峰使用率 | Runnable 區間 union＝CPU some、喚醒延遲 P50/P99 | ?（WHEA 未收集） |
| DPC/ISR | 佔 CPU 比例、單核最高 | 尖峰 bin | ≥1ms 長中斷次數 |
| 記憶體 | 可用記憶體最低 % | Paging 等待 union＝memory some、hard fault 率 | ?（commit 失敗未收集） |
| 磁碟 | busy（跨磁碟 union——已知錯誤） | 延遲 P50/P95/P99、平均並行數 | ?（I/O 錯誤狀態未收集） |
| 網路 | Mbps（無鏈路速度分母） | 重傳（分類應屬 E——已知問題） | 連線重試/失敗 |
| GPU | 引擎使用率 | 佇列 P95 | TDR 次數 |
| USB | 裝置數、URB/s | URB 持續時間 | URB 失敗（排除正常取消）、斷線、慢 D0 喚醒 |
| PnP / Wi-Fi | 事件數 | — | 啟動失敗、surprise removal、watchdog、斷線 |
| Lock | — | Lock 等待 union＝lock some | — |
| CPU quota / 頻率 | 頻率 % base | Throttled 時間 | 熱事件 |

PSI 完成度：只有 CPU some、memory paging some、lock some（擴充）；io some 未算（DiskIO 區間已有）、full 未定義、無滾動窗與總停滯秒數。

### RED（症狀層：每種操作問速率／失敗／持續時間）

| 操作 | R 速率 | E 失敗 | D 持續時間分佈 |
|---|---|---|---|
| Present 畫面 | fps | 停頓次數（間隔 >2× 正常） | 間隔 P50/P99 |
| 執行緒喚醒（優先權 ≥13） | 次/秒 | >10ms 次數 | P50/P99 |
| 磁碟 I/O | IOPS | ? | P50/P95/P99 |
| UI 輸入/訊息 | 延遲事件/秒（缺總請求分母） | 延遲事件數 | DelayTimeMs |
| TCP 連線 | 次/分 | 重試/失敗 | ?（握手時間未收集） |
| 音訊 pump | 次/秒 | 逾時/glitch（需直接原因才計） | 工作時間 |
| WMI | 次/分 | ? | ? |

分位數用線性內插；bin 化（100ms）算時間序列與 P95；比率多用整段擷取時間當分母（短活動會被稀釋——已知問題）。

## 階段 4：規則判斷（Rules.cs＋Devices.cs）

20 條規則逐條跑，每條二選一：超門檻產生 Finding（severity、confidence、證據、加害/受害、時間窗、建議），或未超標寫入 healthy 檢查清單（證明查過且排除）。主要規則與門檻型式：

- RuleRealtime：週期執行緒逾時次數/每分鐘 → Critical/High/Medium（音訊更嚴）
- RuleFrames：畫面停頓每分鐘次數、dwm 停頓 → High/Medium/Low
- RuleCpu：some≥50% 且全核使用率≥85% 的 bin 秒數（單核飽和會漏——已知問題）
- RuleWakeLatency：喚醒延遲 P99≥20ms → High
- RuleInterrupts：最長 DPC/ISR≥4ms 或熱窗 → High
- RuleMemory：paging some≥10% 或尖峰≥60% 或可用<5% → High（hard fault≥50/s 也可觸發——誤報風險）
- RuleDisk：延遲 P99≥200ms 或 P95≥100ms → High
- RuleLocks / RuleThrottle / RuleGpu / RuleFrequency：鎖等待、限速、GPU 飽和、熱/低頻
- RuleProcessStarts：症狀密度≥3× 非啟動基線且啟動後 3 秒 CPU≥50ms 才歸咎（防誤報）
- RuleWakeStorms / RuleWmi：喚醒風暴、WMI 速率
- Devices：RuleUiResponsiveness、RuleAudioEngine、RuleUsb、RuleNetwork（重傳比≥5% High，分母是 send 事件非封包——已知錯誤）、RuleWlan、RulePnP、RuleTdr
- RuleQuality：遺失事件/buffer 降信心

每條規則同時算內部 Score（排序用，非健康分）：如 realtime 逾時×50、frames 停頓毫秒總和、memory some×1000＋faultRate。

相關性合併只有 MergeCpuSpike（CPU 飽和＋行程啟動＋realtime 同窗合併）；DPC→音訊這類因果鏈未合併，會重複扣分（合成測試已證實）。

Diagnose 歸因：realtime 逾時找同窗 ≥1ms DPC/ISR 歸咎（未檢查同核心——信心高估）。

## 階段 5：評分（Analyzer.cs Run）

```
findings 排序：severity 高→低，同級比內部 Score（Score += severity×1000）
penalty = Σ severity 權重（Critical 25 / High 15 / Medium 7 / Low 2 / Info 0）
HealthScore = max(0, 100 − penalty)
```

- 無 CSwitch 事件：不給分（null）。
- 遺失事件/buffer：只降信心、標「僅供參考」，照樣給分。
- 覆蓋缺口 BuildGaps：以事件數為零推斷來源缺失（provider 開了但沒事件會誤判；PnP/Wi-Fi 無資料仍顯示 Ok——已知問題）。
- 自我排除：行程名比對 ConsoleApp_SystemHealth＋dotnet 父行程偵測。

實例（2026-12-18 實機報告）：3 High＋1 Medium＋2 Low → 100−15−15−15−7−2−2＝**44**。

## 階段 6：輸出

report.html（KPI、findings、熱圖、USE 表、RED 表、行程加害/受害表、驅動表、healthy 清單、覆蓋缺口）、report.json、report.md。呈現改版方向已定（圖多字少兩頁式），尚未實作。

---

## 合理性總評

- **量測層（階段 1–3）**：方法正確，saturation 是真等待量測不是推估；已知錯誤四項（跨磁碟 busy、重傳分母、TID 重用合併、缺來源推斷）合成測試全部重現。
- **判斷層（階段 4）**：規則＋門檻＋healthy 清單是合理骨架；門檻未校準、歸咎信心高估、因果鏈未去重。
- **評分層（階段 5）**：加權扣分是常見啟發式，適合分診（要不要處理、多嚴重），不適合跨機器/跨版本比較；階梯函數、權重任意、重複扣分是主要問題。
- 修法清單見 systemhealth-change-plan.md（33 項）。
