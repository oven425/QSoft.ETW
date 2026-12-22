# ConsoleApp_SystemHealth 新增／改正詳細計畫

記錄日期：2026-12-20（Asia/Taipei）
對象：`oven425/QSoft.ETW` master `b6e36c35` 的 `ConsoleApp_SystemHealth`
來源：2026-12-18～12-20 本對話的 review、Linux 方法符合度檢查、指標演算法稽核、Linux 合成資料驗證、report.html 呈現迭代、TSA/PSI/Network 深入討論。
配套文件：`systemhealth-linux-conformance-issues.md`（問題清單）、`systemhealth-metric-algorithm-audit.md`（30 指標稽核）、`systemhealth-algorithm-validation.md`（合成驗證，14 測試全過、重現全部稽核缺陷）。

每項格式：為什麼（問題與證據）／怎麼改（具體做法與位置）／預期目的（改完得到什麼）／驗收（怎麼確認）／優先序與成本。

狀態圖例：**已修正** = 已進程式並有合成驗證；**部分修正** = 部分量測／呈現已改善，仍有後續 provider 或校準工作；**待實機** = 需 Windows/硬體欄位驗證。

本輪範圍：依使用者指示，#27、#31 與 HTML UI 改版暫緩；依賴 #31 的 #32 也暫緩。需真實 ETL 或 Windows 負載驗證的項目，不以合成測試冒充已完成。

---

## 一、正確性修正（不改，結論不可信）

### 1. PID/TID 重用合併
- 狀態：**已修正（2026-12-21）**。
- 為什麼：`Scheduling.cs` 以 TID 為鍵統計執行緒、`ThreadStats.Pid` 在 TID 首次出現時固定、行程彙總以 PID 為鍵、執行緒名稱以 TID 為鍵。TID/PID 被新行程重用時，時間、啟動次數、優先權、週期性、歸咎全部串到別人身上。舊版 SystemImpact 有 `PID@startTicks` 身份，這版退步。合成驗證已重現：TID 重用後 Pid 停在舊值、Running 合併成 40ms 而非 10+30ms 兩段。
- 怎麼改：身份改為 PID/TID + 啟動時間（Process/Thread 啟停事件提供生命週期）；排程、CPU、歸咎、行程列、磁碟／GPU／網路／WMI 責任歸屬以行程生命週期分組；執行緒名稱依 PID/TID/時間解析。缺少生命週期事件時保留未知起始標記。
- 預期目的：所有 per-process/per-thread 數字與歸咎在行程 churn 高的場景（建置、瀏覽器）仍正確。
- 驗收：合成測試涵蓋 TID/PID 重用；同 PID 不同啟動時間的 CPU 統計、行程列與名稱均保持分離。
- 優先序：最高。成本：中（鍵型別全面更換）。

### 2. 健康分數因果鏈重複扣分
- 狀態：**已修正（2026-12-21）**；已合併 CPU尖峰，並新增 DPC/ISR→即時逾時/音訊引擎因果鏈去重。
- 為什麼：分數是各 finding severity 權重加總（Critical 25／High 15／Medium 7／Low 2）。同一次音訊 glitch 可同時觸發即時逾時、音訊引擎逾時、長 DPC/ISR 三個 finding，扣三次。現有合併只處理 CPU 尖峰關聯。合成驗證重現：即時 Critical 25 + DPC High 15 = 扣 40，分數 60，單一根因。
- 怎麼改：以因果鏈為扣分單位。先定義鏈的識別規則（同時間窗 + 同受害者 + 已知機制關係，如 DPC→音訊、音訊執行緒+Pump 同源），鏈內只扣最高 severity 或遞減加權；扣分瀑布改以鏈呈現。
- 預期目的：分數反映「問題有幾個根因」而非「規則觸發幾次」，跨機器/跨時間可比。
- 驗收：合成音訊 glitch 場景只扣一條鏈；既有 self-test 分數預期值同步更新並說明。
- 優先序：最高。成本：中（需先定鏈規則，屬設計決策）。

### 3. 速率分母用全程時間稀釋短問題
- 為什麼：週期執行緒逾時、音訊逾時等 per-minute/per-second 嚴重度以全程擷取時間為分母。音訊只播 10 秒、60 秒擷取，嚴重度被稀釋 6 倍。
- 怎麼改：分母改活躍期間（該路徑有活動的時間窗總長）；RED 補比例分母：逾時÷啟動次數、Present 卡頓÷總幀數、UI 延遲需總訊息量或標示不完整。
- 預期目的：短而嚴重的問題不再被長擷取稀釋，severity 與使用者感受對齊。
- 驗收：合成 10 秒活躍/60 秒擷取場景，severity 與 10 秒擷取一致。
- 優先序：高。成本：低到中。

### 4. 無資料顯示為健康
- 狀態：**已修正（2026-12-22）**；已區分已啟用、未啟用與舊 ETL 設定未知，無資料的 Wi-Fi 錯誤欄位改為 `?`。
- 為什麼：`Devices.cs` 無條件加 PnP/Wi-Fi USE 列，分析沒開該 provider 的舊 ETL 也顯示 Ok；記憶體規則在無資料時可加「正常」檢查；`BuildGaps()` 以零事件推斷來源缺失，provider 有開但剛好零事件會誤報未涵蓋。合成驗證重現 PnP/Wi-Fi 無資料 Ok。
- 怎麼改：記錄 provider/旗標實際啟用狀態，區分「未開啟」「有開零事件」「有開且量測正常」；所有 healthy 檢查以資料存在為前提；無資料列顯示 `?` 並進缺口清單。
- 預期目的：報告覆蓋完整度誠實，讀者不會把沒量當沒事。
- 驗收：合成空 TraceData，PnP/Wi-Fi/記憶體顯示未知而非 Ok；有開零事件不列缺口；既有 ETL 缺少擷取中繼資料時，Provider 狀態顯示未知。
- 優先序：最高。成本：低。

### 5. DiskIO 同步/非同步判別
- 為什麼：DiskIO 狀態以「Waiting 且自己 I/O 重疊」推論，`DiskRec` 無同步旗標；非同步 I/O 在飛、執行緒等別的東西時誤歸 DiskIO，現值是上界，io some 照算會偏高。
- 怎麼改：`TraceData` 解析 DiskIo 事件時把 `IoFlags` 帶進 `DiskRec`（Microsoft DiskIOFlags：SynchronousApi=4、PagingIO=2）；`Scheduling` 推論只認同步 I/O 重疊；paging I/O 與一般檔案 I/O 分開統計；報告揭露旗標是 IRP 層級性質。
- 預期目的：DiskIO 狀態與 io some 從上界變實測，資料庫/備份等非同步負載不誤判。
- 驗收：合成測試非同步重疊不歸 DiskIO、同步重疊歸 DiskIO。
- 優先序：高（io some 的前提）。成本：低。

### 6. 磁碟 busy 跨磁碟 union 與平均佇列誤名
- 為什麼：busy 是所有磁碟 I/O 區間 union，NVMe 平行時可達 95%+ 但延遲正常，`RuleDisk` 可只因 busy 觸發 finding；「平均佇列」算法是區間總長÷時長，含服務時間，是平均並行度不是等待佇列。合成驗證重現（busy 平均 10%/峰值 100%、佇列 0.20 且零等待）。
- 怎麼改：逐裝置算 busy 與延遲，彙總取最差裝置；佇列改名為平均並行度或改算真等待佇列；finding 觸發以延遲/saturation 為主證據，busy 高單獨不觸發。
- 預期目的：多碟/NVMe 機器不誤報，指標名稱與算法一致。
- 驗收：合成雙碟平行場景不觸發 finding；欄位名稱與定義相符。
- 優先序：高。成本：低。

### 7. TCP 重傳分母與分類
- 為什麼：重傳比率是重傳次數÷送出事件數，不是÷segment 數，2%/5% 門檻不等於遺失率；且重傳放在 USE 的 S 欄，分類上是 error。合成驗證：顯示 20% High，segment 估計約 2%。
- 怎麼改：取得 segment 計數改真分母，或改名「每送出事件重傳次數」並重校門檻；重傳移至 E 欄，S 欄量不到標 `?`（backlog/drop/socket buffer 滿才是 saturation）。
- 預期目的：網路錯誤嚴重度不誇大，USE 分類成立。
- 驗收：已知重傳場景比率與封包遺失率同量級。
- 優先序：高。成本：低到中（視 segment 計數可得性）。

### 8. 歸咎信心校正
- 為什麼：Runnable 歸咎只算最後佔用核心者，多人輪流佔用時全算給最後一個；鎖歸咎假設喚醒者即釋放者；`Diagnose()` 把即時逾時歸因長 DPC/ISR 時未查同核，其他核的中斷也可能被歸咎。這些近似多標 Confidence.High。
- 怎麼改：DPC 歸因加同核檢查；佔用者歸咎改按佔用時間比例分攤或降信心；鎖/DPC 因果歸咎信心降為中，證據欄寫明近似方式。
- 預期目的：信心等級與證據強度相符，讀者知道哪些是量測、哪些是推論。
- 驗收：合成異核 DPC 場景不歸因；報告信心標示與規則一致。
- 優先序：高。成本：低到中。

### 9. 喚醒延遲優先權過濾
- 為什麼：高優先權喚醒統計用執行緒歷史最高優先權（MaxPriority）過濾，低優先權時期發生的延遲被算進高優先權統計。合成驗證重現：優先權 8 時的 20ms 延遲被計入 ≥13 統計。
- 怎麼改：記錄每次喚醒當下優先權（ReadyThread/CSwitch 事件帶優先權），以當下值過濾；順帶記錄 priority 變更事件解釋排隊。
- 預期目的：喚醒延遲 P50/P99 對即時/音訊執行緒的判讀正確。
- 驗收：合成優先權變化場景，延遲歸入正確級距。
- 優先序：中。成本：低。

### 10. 單核飽和漏報
- 為什麼：`RuleCpu` 要求 some≥50% 且全核平均使用率≥85% 的 bin，多核機器單核打滿不觸發；喚醒延遲與即時規則只補一部分，一般前景單核瓶頸缺專門 finding。Hsu 實機報告 CPU 使用率 13.9%、some 34.4% 即屬此類矛盾。
- 怎麼改：加單核/少核飽和規則（per-core busy 與 runnable 等待並看），或以 wake latency 與受害者等待為觸發，證據寫明集中於少數核心。
- 預期目的：最常見的桌面卡頓型態（單執行緒瓶頸）有正式 finding。
- 驗收：合成單核打滿場景觸發且不誤觸多核平均負載。
- 優先序：高。成本：低。

### 11. hard fault 率單獨觸發記憶體 finding
- 為什麼：≥50/s 即可觸發，即使 paging stall 與可用記憶體正常；快速 SSD 上程式啟動的 demand paging 會誤報。
- 怎麼改：要求 stall（paging some）或可用記憶體同時異常才觸發，hard fault 率降為輔助證據。
- 預期目的：記憶體 finding 與真壓力對齊。
- 驗收：合成高 hard fault 低 stall 場景不觸發。
- 優先序：中。成本：低。

### 12. 遺失事件與分數品質門檻
- 為什麼：lost events/buffers 只降信心、分數照給；舊版 SystemImpact 是嚴格門檻（coverage 不足或遺失分數 null）。放寬是否刻意未定。
- 怎麼改：決定政策：遺失量超門檻時分數封頂或 N/A 並寫明理由；報告揭露本次開啟來源與遺失量（擷取成本）。
- 預期目的：不可靠資料不產生權威感分數。
- 驗收：合成遺失場景分數依政策處理。
- 優先序：中（待 Hsu 決策）。成本：低。

### 13. 時間窗邊界與自我排除
- 為什麼：trace 起訖以首末 CSwitch 修剪，裝置事件落在區間外時相對時間窗可為負或超時長；部分總量未裁切邊界。自我排除靠行程名稱比對，改名/single-file 部署會失效，工具自身進加害者名單。
- 怎麼改：所有區間/總量裁切到 trace 邊界；自我排除改以 PID（自身與父行程）為主、名稱為輔。
- 預期目的：邊界數字不溢出，工具不自我歸咎。
- 驗收：合成邊界外事件不產生負時間窗；改名部署仍排除自身。
- 優先序：中。成本：低。

---

## 二、PSI 補齊

### 14. io some
- 狀態：**已修正（2026-12-21）**；同步 IRP 重疊等待已計入 DiskIO some。
- 為什麼：PSI 三資源中 io 缺席，磁碟 saturation 用 busy/佇列/延遲代替，沒有停頓比例形式；DiskIO 等待區間其實已有。
- 怎麼改：DiskIO 等待區間 union 除以 bin 長，與 CPU/記憶體 some 同法；前提是先完成第 5 項同步旗標，否則偏高。報告標示定義與 Linux io PSI 差異。
- 預期目的：三資源 some 齊全，可互相比較哪個資源在讓系統停頓。
- 驗收：合成 DiskIO 等待場景 some 值與手算一致。
- 優先序：高。成本：低。

### 15. memory/io full
- 狀態：**部分修正（2026-12-21）**；報告明確列為未實作，不會生成假數字。
- 為什麼：full（所有 non-idle task 同時停頓）是區分局部瓶頸與系統性停擺的關鍵，目前全缺。難在定義：Windows 須自定義 non-idle 集合。
- 怎麼改：先定定義並寫進報告：排除 idle、System 工作執行緒、suspended、等輸入 GUI 執行緒；以 bin 為單位算「集合內全部執行緒都在該資源等待」的時間比例。定義未定前報告明說未實作，不默默近似。
- 預期目的：能回答「是某程式卡還是整台停擺」。
- 驗收：合成全停頓場景 full 接近 some；局部場景 full 接近零。
- 優先序：中（待定義決策）。成本：中。

### 16. 滾動窗與 stall 總秒數、定義揭露
- 狀態：**已修正（2026-12-21）**；KPI 已提供 CPU 滾動 10 秒、CPU/Memory/Disk stall 總秒數。
- 為什麼：目前全程平均加 100ms bin P95；PSI 的 avg10 與 total 是判讀與跨次比較的基礎。記憶體 some 範圍比 Linux 窄、LockSome 非 PSI、門檻自訂，這些未在報告揭露，讀者可能借用 Linux 經驗值。
- 怎麼改：顯示 stall 總秒數（平均×時長）、10 秒滾動 some；60 秒擷取明說 avg300 不適用；每項 some 標定義與 Linux 差異，LockSome 標 Windows 擴充。
- 預期目的：數字可跨次比較，方法論宣稱不過頭。
- 驗收：報告每項 PSI 形式指標附定義行。
- 優先序：中。成本：低。

---

## 三、USE/RED 分類與分母

### 17. 網路 USE 修正
- 狀態：**部分修正（2026-12-21）**；Saturation 已改為未知且重傳改為明確代理比率，loopback 位址分層仍待實作。
- 為什麼：U 欄是 Mbps 吞吐量不是 utilization（無鏈路速度分母）；loopback 流量混入，`NetRec` 未存位址無法分開，本機 IPC 可灌水 Mbps；S 欄放重傳（見第 7 項）。
- 怎麼改：取得介面鏈路速度算使用率百分比，Mbps 輔助；`NetRec` 存位址，loopback 分開統計；S 欄改 backlog/drop 或標 `?`。
- 預期目的：網路忙碌判讀正確，本機流量不冒充對外頻寬。
- 驗收：loopback 大流量場景對外使用率不上升。
- 優先序：中。成本：低到中。

### 18. USE 列歸位
- 狀態：**部分修正（2026-12-21）**；未量資料已多處標為 `?`/Unknown。
- 為什麼：DPC/ISR 是 CPU 的一部分，獨立成列重複計算；PnP/Wi-Fi/音訊引擎是裝置錯誤與 RED 路徑不是 USE 資源；USB 的 U 是裝置數與速率、S 是 duration；鎖與 CPU 配額 U/E 為「—」。
- 怎麼改：DPC/ISR 降為 CPU 子列；PnP/Wi-Fi/音訊/USB 移出 USE 或標 Windows 擴充且 U/S 標 `?`；鎖/配額定義 utilization（持有比例/配額用量）或明說只量 saturation。
- 預期目的：USE 表每格能回答忙碌比例/等待量/錯誤數，方法論宣稱成立。
- 驗收：逐格檢查分類與分母，量不到一律 `?`。
- 優先序：中。成本：低。

### 19. RED 完整度
- 狀態：**部分修正（2026-12-21）**；活躍期間分母與遺失欄位已改善，完整直方圖仍待實作。
- 為什麼：UI rate 是延遲事件率無總量分母；WMI 只有 rate，duration/errors 為 `?`；TCP 握手 duration 未量；磁碟 I/O errors 未收集；duration 只有百分位看不到雙峰；喚醒/磁碟 I/O 套 RED 是擴充未標示。
- 怎麼改：不完整列明標缺哪欄與原因；duration 保留直方圖 bucket 計數（JSON），供跨次合併；擴充列標示。
- 預期目的：RED 表不假裝完整，分佈可累積比較。
- 驗收：每列 rate/errors/duration 狀態明確。
- 優先序：中。成本：低。

---

## 四、TSA 等待分類擴充（ETW 補資料）

### 20. StackWalk 分類 Waiting
- 狀態：**收集已實機驗證、分類待完成**；QSoft.ETW 已支援 Ready/CSwitch StackWalk；10 秒實機追蹤取得 345,834 筆 StackWalk，尚未建立 Waiting-Network/GPU/Input/File 分類表。
- 為什麼：網路/GPU/輸入等待混在 Waiting 兜底，WaitReason 無專屬值；`--stacks` 已有但只用於歸咎。Waiting 佔比大時 TSA 拆解品質下降。
- 怎麼改：CSwitch/ReadyThread stack 依等待瞬間呼叫堆疊分類（recv/WSARecv/WinHTTP→Network、GPU fence/present→GPU、GetMessage→Input 等），分類規則表公開，無法分類維持 Waiting 並顯示比例。
- 預期目的：Waiting 兜底縮小，症狀解釋（UI 卡同步 recv）有直接證據；不進健康分數，進證據層。
- 驗收：合成/實機場景 Waiting 分類覆蓋率與誤判抽查。
- 優先序：擴充類第一。成本：中高（stack 解析與規則維護）。

### 21. IOQueue（IOCP 佇列等待）
- 狀態：**部分實機驗證**；ALPC 及 SystemCall 已實機觀測；IOQueue 專用配對仍待實作。
- 為什麼：非同步 I/O 完成後在 IOCP 佇列等執行緒來取的時間目前完全看不到，是非同步架構的應用層喚醒延遲。
- 怎麼改：開 IOQueue kernel 旗標，量完成到取走的延遲分佈與佇列深度，per-process 呈現。
- 預期目的：非同步程式「I/O 完成了卻沒人處理」的停頓可見。
- 優先序：擴充類第二。成本：中。

### 22. ALPC 事件
- 狀態：**已實機驗證收集、配對待完成**；Provider `45d8cccd-539f-4b72-a8b7-5c683142609a` 的 21,419 筆事件已解析（native summary 約 21,898）；Send/Receive/Wait/Unwait opcode 已確認，port/process 配對待完成。
- 為什麼：Ipc 狀態只知等 ALPC，不知等哪個 port/行程，歸咎靠喚醒者推論。
- 怎麼改：開 EVENT_TRACE_FLAG_ALPC，訊息發送/接收/回覆配對，Ipc 等待歸屬到對端行程。
- 預期目的：IPC 歸咎由推論變直接，服務相依卡頓可定位。
- 優先序：擴充類第三。成本：中。

### 23. FileIO 證據升級（不做 file PSI）
- 狀態：**已實機驗證收集、配對待完成**；10 秒追蹤取得 162,078 筆 FileIO；38,728 筆 FileRundown、Create/Delete/Rename、Read/Write/Close 等 opcode 已驗證；`FileObject` 已可解析 hex，init/completion 配對與路徑歸屬待完成。
- 為什麼：檔案等待與 DiskIO 重疊，file some 重複計；但哪個檔案/路徑、同步/非同步、named pipe、網路磁碟機、防毒掃描，DiskIo 看不到。
- 怎麼改：開 FileIO/FileIOInit，IRP 配對起訖，等待歸屬到路徑；named pipe 以 `\Device\NamedPipe\` 前綴辨識；不算 file some。
- 預期目的：DiskIO finding 能指出檔案層原因。
- 優先序：中。成本：中（事件量大，需過濾）。

### 24. 其他 ETW 補充
- 狀態：**已部分實機驗證**；SystemCall opcode 51/52 各約 899k/894k 筆、`--profile` 取得 36,661 筆；Profile PID header 為 `FFFFFFFF`，需使用 TID/IP/堆疊關聯；PMC/軟 fault 分類仍待實作。
- SystemCall：syscall 進出，知進 kernel 做什麼待多久；量大，深挖模式開。
- Profile 採樣 + PMC：Running 拆到函式層級；cache miss/branch mispredict 補「Running 但在等記憶體」盲區。
- Power/C-state：驗證 delayed-wake-while-idle 的 C-state 推測，目前是推論。
- PageFault 全種類：soft fault/demand zero 看記憶體壓力前兆。
- VirtualAlloc/Registry：Waiting 外停頓來源，深挖時開。
- 預期目的：依查詢目的分級開啟，不全開（見第 26 項）。
- 優先序：低到中。成本：各異。

### 25. Network/GPU/USB 取捨（已定方向）
- 狀態：**部分修正**；方向已記錄；AFD/DNS 實機欄位仍待驗證。
- Network 不做 PSI 形式（等遠端回應為主，進分數誤報），做症狀診斷與 DNS 解析時間（Microsoft-Windows-DNS-Client），進證據層。AFD provider 是否暴露同步旗標未驗證，需實機查欄位；備案是 AFD 區間加 CSwitch 阻塞推論。
- USB 不做 PSI，維持 URB 失敗/斷線/D0 喚醒 RED；USB 外接碟已在 DiskIo。
- GPU 等待靠第 20 項 stack 分類，不另算 some。

---

## 五、流程與基線

### 26. 計數器快篩與分級擷取
- 狀態：**已實作並完成短時實機驗證（2026-12-22）**；counter-only triage、`--focus` 分級擷取、來源記錄及 Provider 欄位驗證摘要均已加入。
- 為什麼：預設全開 kernel 旗標加九個 provider 追蹤 60 秒，observer effect 與 lost events 風險高；Linux 方法是先低成本計數器定位資源再追蹤。
- 怎麼改：counter-only triage 模式先定位，追蹤模式依定位開需要的來源；報告記錄開啟來源、事件量、遺失量。
- 驗證：3 秒 triage smoke 成功；5 秒 CPU／記憶體 focus capture 實際 trace 9.6 秒、遺失事件為 0，未選來源正確標記「未啟用」。短時樣本只驗證流程，不能作為門檻校準。
- 效能修正：focus ETL 首次分析耗時 168.1 秒，定位為 `ThreadAt` 對所有執行緒生命週期線性掃描；改用 TID 索引後，同一 ETL 分析降至 10.0 秒。
- 預期目的：量測干擾可控，結論可信度可判讀。
- 優先序：中。成本：中。

### 27. Baseline diff
- 狀態：**未開始**；缺口已在報告中顯示。
- 為什麼：無基線時門檻只能說「超過自訂門檻」不能說「異常」；report.json 已存但無自動差異分析。
- 怎麼改：兩次 report.json 關鍵指標自動 diff（some、延遲分佈、finding 增減），措辭守住無基線不寫異常。
- 預期目的：改完有沒有效可驗證，校準有依據。
- 優先序：中。成本：低到中。

### 28. 門檻校準場景
- 狀態：**完成 10 分鐘低干擾實機量測；已知場景門檻校準仍未完成**。
- 為什麼：各規則 warn/bad 門檻無已知場景校準紀錄，分數排序是否符合感受未知。
- 怎麼改：已知負載各錄一份（單核打滿、音訊 glitch、磁碟延遲、TDR、記憶體壓力、健康閒置），檢查 severity 與分數排序，調整門檻並記錄。
- 本次量測：counter-only 收集 600 個樣本，耗時 614.2 秒；自然使用中的系統 CPU P95 98.9%、可用記憶體最低 1664 MB（10.4%）、磁碟忙碌 P95 10.8%、延遲 P95 4.94 ms，建議深入追蹤 CPU。沒有施加合成負載，結果只能作為當下基線觀察；不據此調整門檻，也不宣稱已校準音訊、磁碟壓力、TDR 或記憶體壓力場景。
- 預期目的：分數與門檻有實證基礎，不再是拍腦袋。
- 優先序：中。成本：中（需 Windows 實機）。

### 29. Provider payload 實機驗證
- 狀態：**部分實機驗證（2026-12-22）**；以 19.4 秒 full ETL 重跑 Provider 檢查，事件與緩衝區遺失均為 0；CSwitch/ReadyThread、DPC/ISR、DiskIO、TcpIp、Memory/HardFault、FileIO、ALPC、SystemCall、GPU、USB、Audio、WMI、CPU Power 均有 payload 樣本。FileIO IRP 與 USB transfer 為 0；Profile/Stack、PnP、WLAN、Win32k 在此 ETL 未啟用；TDR 等未觀察到不能視為欄位已校準。
- 尚待：FileIO IRP 配對、USB transfer、Profile/Stack、PnP/WLAN/Win32k、Audio 欄位語意、GPU/TDR 與各硬體對照仍需對應負載驗證；「有 payload」只證明該 trace 有可解碼樣本，不代表所有欄位語意已確認。
- 為什麼：MemInfo 可用頁、GPU queue 欄位、音訊 Pump 週期/工作單位、Win32k DelayTimeMs、AFD 同步旗標、loopback 是否進 TcpIp 事件，皆未實機確認；音訊 Pump 取首次觀測值假設單位，格式變更會 silently 出錯。
- 怎麼改：Windows 上逐項對照（工作管理員、已知負載、測試視窗），結果寫回 README 與報告信心標示。
- 預期目的：欄位語意從假設變驗證。
- 優先序：高（多項修正的前提）。成本：中（需實機時間）。

### 30. Self-test 補強
- 狀態：**已持續補強（2026-12-22）**；目前 25 項 self-test 全通過，涵蓋同 PID/TID 生命週期重用、Provider 設定未知、AC/DC 分段、C-state idle-exit 分布、Core Parking Provider、熱事件症狀關聯、triage 焦點建議、來源選擇、活躍分母、同步 DiskIO、雙磁碟、TCP、記憶體、遺失事件等。
- 為什麼：現有 7 測試涵蓋狀態機/歸咎/DPC 扣減/音訊/健康/Pump/UI；缺 provider 缺席狀態、分數去重、TID 重用、規則邊界、缺口推斷、lost events、severity 邊界。Linux 驗證的 14 個已知答案測試已證明這些缺口會重現缺陷。
- 怎麼改：把驗證用合成測試移植進 SelfTests.cs，新增項目隨每項修正同步加測試；Win32k 路徑解析注意跨平台分隔符假設（Linux 上 Path.GetFileName 不切反斜線）。
- 預期目的：修正不回歸，缺陷有常駐守門。
- 優先序：隨各項同步。成本：低。

---

## 七、明確不做（避免稀釋訊號）

- Network PSI／USB PSI／File PSI：理由見第 23、25 項。
- 每個資源都套 some：只補 io some，其餘 TSA 狀態加 RED。
- GitHub 連接器：Hsu 已定 public 讀取就夠，不再推；不推 code/issue/PR 進 repo，未經授權不改 repo。
- 扣分瀑布與壓力色帶上第一頁：Hsu 明確否決。
- 文字卡三層版原型：Hsu 明確否決，方向已改圖表兩頁。

## 八、建議執行順序

1. 身份重用（1）、無資料≠健康（4）、分數因果鏈（2）與分母（3）：結論可信度地基。
2. 同步旗標（5）→ io some（14）；磁碟 busy/佇列（6）、重傳（7）、歸咎信心（8）、單核飽和（10）。
3. Provider payload 實機驗證（29）與門檻校準（28）穿插進行。
4. USE/RED 歸位與分母（17–19）、PSI 揭露（16）、狀態一致性（33）。
5. 呈現改版（31）平行推進，圖定案後做子分數與模板（32）。
6. 擴充：StackWalk 分類（20）、IOQueue（21）、ALPC（22）、FileIO（23）。
7. 流程：快篩分級（26）、baseline diff（27）、full 定義（15）。
8. 每項同步補 self-test（30）。
