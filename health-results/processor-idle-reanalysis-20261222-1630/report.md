# 系統健檢報告

## 執行資訊

| 項目 | 值 |
|---|---|
| 執行時間 | 2026-12-22 16:36:54 |
| 模式 | 分析既有 ETL |
| 指令 | `SystemHealth --analyze health-results\power-acdc-switch-20261222-1608\capture.etl --output health-results\processor-idle-reanalysis-20261222-1630` |
| 機器 | HP-5CG2162MT7(Microsoft Windows NT 10.0.26200.0) |
| 工具版本 | 1.0.0.0 |
| Trace | `C:\Users\HsBe954\source\repos\QSoft.ETW\health-results\power-acdc-switch-20261222-1608\capture.etl`(335.4 MB) |
| Trace 開始 / 長度 | 2026-12-22 16:18:11 / 191.4 秒 |
| 環境 | 8 核心、15.7 GB、1154 個行程 |
| 遺失 | 事件 0、緩衝區 0 |
| 耗時 | 讀取 20.4 秒、分析 100.3 秒 |
| 事件數 | CSwitch 4,635,487、ReadyThread 2,531,792、DPC/ISR 437,320、Disk 0、HardFault 0、Stack 0、Profile 0、FileIO 0、ALPC 0、SystemCall 0、USB URB 0、TCP 連線/重傳 0、PnP 0、WLAN 0、Audio 0、GPU TDR 0、Win32k UI 0 |

## 總覽

- **健康分數**:0(100 減去各發現的嚴重度權重(嚴重 25/高 15/中 7/低 2);已合併因果鏈只計最高嚴重度)
- **發現**:9 項(嚴重 0、高 7、中 0、低 2)
- **CPU 平均使用率**:71.5%
- **CPU 壓力 (some)**:100.0%
- **CPU some 滾動 10s**:99.5%
- **CPU stall 總秒數**:191.3 s
- **Memory stall 總秒數**:78.8 s
- **Disk stall 總秒數**:0.0 s
- **DPC/ISR 佔 CPU**:0.8%
- **即時工作逾時**:123
- **畫面卡頓**:—
- **磁碟最差裝置延遲 P95**:—

## 電源來源分段(Windows 擴充)

| 來源 | 起點 (s) | 終點 (s) | CPU 平均 % | Delivered Frequency 平均 % 基頻 | 散熱事件 | 最高觀測熱區溫度 |
|---|---:|---:|---:|---:|---:|---:|
| 未知 | 0.00 | 41.00 | 79.2 | 107.0 | 0 | ? |
| DC/電池 | 41.00 | 63.47 | 78.0 | 78.7 | 0 | ? |
| AC | 63.47 | 124.37 | 66.3 | 110.1 | 0 | ? |
| DC/電池 | 124.37 | 165.16 | 49.4 | 77.0 | 0 | ? |
| AC | 165.16 | 191.35 | 99.9 | 108.0 | 0 | ? |

AC/DC 來源只在觀察到 Kernel-Power 來源事件後標示；熱區溫度是 ACPI 事件樣本，不保證代表 CPU 封裝溫度。

## C-state / Core Parking

- **Core Parking 擷取**:未啟用/未知;ParkCore 0 次、UnparkCore 0 次
- **C-state 說明**:下表是 CPU 從 idle thread 切回工作執行緒時，CSwitch 記錄的 PreviousCState 原始值分布；它代表 idle loop 中最後進入的狀態，不是各 C-state 停留時間，也未映射成 C1/C2 等名稱。
| PreviousCState (raw) | Idle exit 次數 | 佔比 |
|---:|---:|---:|
| 0 | 382,296 | 63.1% |
| 1 | 78,220 | 12.9% |
| 2 | 145,267 | 24.0% |

## 問題清單

| # | 嚴重度 | 問題 | 症狀 | 資源 | 信心 |
|---|---|---|---|---|---|
| 1 | 高 | 鎖競爭:(unknown) (4294967295) 等鎖 417166 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 2 | 高 | CPU 尖峰:91.6 秒內所有核心忙碌且有執行緒排隊,連帶 2 項影響 | 整體變慢、開程式時卡頓 | CPU | 高 |
| 3 | 高 | 鎖競爭:backgroundTaskHost.exe (25968) 等鎖 4045 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 4 | 高 | 鎖競爭:conhost.exe (30248) 等鎖 2814 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 5 | 高 | 記憶體壓力:分頁停頓 41.2%(峰值 100.0%) | 切換程式或開新程式時卡頓 | 記憶體 | 中 |
| 6 | 高 | 音訊可能斷音/爆音:audiodg.exe 有 6 次週期逾時 | 聲音斷續、爆音 | CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤) | 中 |
| 7 | 高 | 驅動程式 DPC/ISR 過長:最長 3.8 ms(dxgkrnl.sys 等 4 個) | 音訊爆音、滑鼠/畫面頓一下 | CPU(中斷層) | 高 |
| 8 | 低 | CPU 忙碌時頻率偏低 | 效能時好時壞 | CPU 頻率 | 低 |
| 9 | 低 | 核心閒置時仍延遲喚醒:52 次 ≥ 2 ms | 偶發反應延遲、音訊/輸入不穩 | CPU 電源管理 | 中 |

### 1. [高] 鎖競爭:(unknown) (4294967295) 等鎖 417166 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 79826648 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:(unknown) (4294967295)(79826648.4 ms 等鎖)

### 2. [高] CPU 尖峰:91.6 秒內所有核心忙碌且有執行緒排隊,連帶 2 項影響

- **分類**:整體變慢、開程式時卡頓 × CPU × 需求超過核心數(排隊)
- **信心**:高(由 CSwitch 精確計算使用率與可執行佇列)
- **方法**:USE(Utilization + Saturation)
- **摘要**:CPU 壓力(some)平均 100.0%,共 102 個飽和時段合計 91.6 秒。 同時段的 即時週期工作逾時:chrome.exe 117 次、程式啟動時伴隨卡頓/斷音:456 次啟動、2261 個症狀 已合併到此發現(同一原因,只算一次)。
- **建議**:檢查加害行程是否為預期工作;背景工作可降低優先權或改到閒置時段。
- **加害者**:System (4)(144.4 CPU 秒)、DefendpointService.exe (5304)(76.6 CPU 秒)、svchost.exe (3600)(60.2 CPU 秒)、Code.exe (21276)(57.1 CPU 秒)、Code.exe (11612)(38.2 CPU 秒)、Zoom.exe (1480)(6.0 次;(來自:即時週期工作逾時:chrome.exe 117 次))、TouchpointAnalyticsClientService.exe (8128)(5.0 次;(來自:即時週期工作逾時:chrome.exe 117 次))、Code.exe (21832)(4.0 次;(來自:即時週期工作逾時:chrome.exe 117 次))、wa_3rd_party_host_32.exe (20676)(2.0 個症狀;啟動後 3 秒 CPU 2546 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:456 次啟動、2261 個症狀))、PanGpHipMp.exe (24124)(3.0 個症狀;啟動後 3 秒 CPU 1797 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:456 次啟動、2261 個症狀))、dotnet.exe (29800)(8.0 個症狀;啟動後 3 秒 CPU 1449 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:456 次啟動、2261 個症狀))、Code.exe (3488)(15.0 個症狀;啟動後 3 秒 CPU 1232 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:456 次啟動、2261 個症狀))、backgroundTaskHost.exe (25968)(1.0 個症狀;啟動後 3 秒 CPU 1157 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:456 次啟動、2261 個症狀))、svchost.exe (15064)(2.0 個症狀;啟動後 3 秒 CPU 984 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:456 次啟動、2261 個症狀))、NuGet.Mcp.Server.exe (29968)(11.0 個症狀;啟動後 3 秒 CPU 944 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:456 次啟動、2261 個症狀))、node.exe (28132)(6.0 個症狀;啟動後 3 秒 CPU 891 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:456 次啟動、2261 個症狀))、node.exe (22536)(9.0 個症狀;啟動後 3 秒 CPU 793 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:456 次啟動、2261 個症狀))、git-credential-manager.exe (12272)(7.0 個症狀;啟動後 3 秒 CPU 709 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:456 次啟動、2261 個症狀))
- **受害者**:System (4)(462405.3 ms 等 CPU)、Zoom.exe (1480)(196423.6 ms 等 CPU)、DefendpointService.exe (5304)(173980.8 ms 等 CPU)、Zoom.exe (3104)(118127.6 ms 等 CPU)、CSFalconService.exe (4500)(113040.7 ms 等 CPU)、chrome.exe(117.0 次逾時)

證據:

- 同一尖峰的連帶影響:即時週期工作逾時:chrome.exe 117 次
-   chrome.exe (21364) / TID 21368:週期 78.2 ms,2428 次啟動,117 次逾時,喚醒延遲 P99 75.7 ms
-   1.25s:間隔 78.2 ms,喚醒延遲 39.3 ms → CPU 競爭(排程延遲)(dotnet.exe (27736));前 3 秒內啟動:git.exe、conhost.exe;同時段最長 DPC 25 µs(storport.sys,CPU 3);可執行但等 CPU 39.3 ms;CPU 壓力 100.0%
-   3.25s:間隔 78.2 ms,喚醒延遲 44.3 ms → CPU 競爭(排程延遲)(spoolsv.exe (6128));前 3 秒內啟動:git.exe、conhost.exe;同時段最長 DPC 18 µs(ntoskrnl.exe,CPU 1);可執行但等 CPU 44.3 ms;CPU 壓力 100.0%
-   4.23s:間隔 78.2 ms,喚醒延遲 58.8 ms → CPU 競爭(排程延遲)(Zoom.exe (1480));前 3 秒內啟動:git.exe、conhost.exe;同時段最長 DPC 31 µs(storport.sys,CPU 1);可執行但等 CPU 58.8 ms;CPU 壓力 100.0%
- 同一尖峰的連帶影響:程式啟動時伴隨卡頓/斷音:456 次啟動、2261 個症狀

時段(共 10 個):

- 162.70–191.30 s:CPU 最高:System (4)
- 108.00–114.30 s:CPU 最高:System (4)
- 7.70–12.80 s:CPU 最高:System (4)
- 79.50–82.30 s:CPU 最高:System (4)
- 0.00–2.60 s:CPU 最高:System (4)
- 103.20–105.80 s:CPU 最高:System (4)
- 2.90–5.00 s:CPU 最高:System (4)
- 17.30–19.10 s:CPU 最高:services.exe (1272)
- 43.20–44.90 s:CPU 最高:System (4)
- 50.60–52.30 s:CPU 最高:System (4)

### 3. [高] 鎖競爭:backgroundTaskHost.exe (25968) 等鎖 4045 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 774033 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:backgroundTaskHost.exe (25968)(774032.8 ms 等鎖)

### 4. [高] 鎖競爭:conhost.exe (30248) 等鎖 2814 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 538399 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:conhost.exe (30248)(538399.0 ms 等鎖)

### 5. [高] 記憶體壓力:分頁停頓 41.2%(峰值 100.0%)

- **分類**:切換程式或開新程式時卡頓 × 記憶體 × 工作集被換出,存取時須從磁碟讀回(hard fault)
- **信心**:中(只有 wait reason,沒有 hard fault 事件)
- **方法**:USE(Saturation=分頁停頓)+ TSA
- **摘要**:hard fault 0.0/s。
- **建議**:關閉佔用大量記憶體的程式或增加 RAM;確認分頁檔位於 SSD。
- **受害者**:(unknown) (4294967295)(83057.7 ms 分頁等待)、Code.exe (10860)(77347.8 ms 分頁等待)、node.exe (30392)(1576.8 ms 分頁等待)、node.exe (28132)(1357.6 ms 分頁等待)、copilot-language-server.exe (13532)(983.7 ms 分頁等待)、copilot-runtime.exe (23304)(672.0 ms 分頁等待)

時段(共 7 個):

- 15.60–15.70 s:分頁停頓
- 41.00–41.30 s:分頁停頓
- 63.50–63.80 s:分頁停頓
- 63.90–64.00 s:分頁停頓
- 64.30–64.40 s:分頁停頓
- 113.50–113.60 s:分頁停頓
- 114.00–191.35 s:分頁停頓

### 6. [高] 音訊可能斷音/爆音:audiodg.exe 有 6 次週期逾時

- **分類**:聲音斷續、爆音 × CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤) × 週期執行緒未在期限內被喚醒或取得 CPU
- **信心**:中(逾時與 TSA 狀態由事件量測;DPC/排程加害者是同核時間窗與佔用比例推論)
- **方法**:RED(Errors=逾時) + TSA + 時間窗關聯
- **摘要**:偵測到 1 條週期執行緒(週期約 10.0 ms),共 6 次超過期限(1.9 次/分)。活躍期間約 191.2 秒;主要原因:CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤) 6 次。
- **建議**:開啟 DISPATCHER 與堆疊重新擷取,以找出喚醒來源。
- **加害者**:svchost.exe (3600)(2.0 次)、System (4)(2.0 次)、chrome.exe (15016)(1.0 次)、Code.exe (11612)(1.0 次)
- **受害者**:audiodg.exe(6.0 次逾時)

證據:

- audiodg.exe (29228) / TID 18660:週期 10.0 ms,19038 次啟動,6 次逾時,喚醒延遲 P99 130 µs
- 25.86s:間隔 719 ms,喚醒延遲 20 µs → CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)(chrome.exe (15016));前 3 秒內啟動:git.exe、conhost.exe;同時段最長 DPC 369 µs(zapprd.sys,CPU 7);CPU 壓力 100.0%
- 33.19s:間隔 229 ms,喚醒延遲 14 µs → CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)(svchost.exe (3600));前 3 秒內啟動:git.exe、conhost.exe、backgroundTaskHost.exe;同時段最長 DPC 29 µs(ntoskrnl.exe,CPU 3);CPU 壓力 100.0%
- 36.29s:間隔 28.0 ms,喚醒延遲 26 µs → CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)(svchost.exe (3600));前 3 秒內啟動:RuntimeBroker.exe、git.exe、conhost.exe;CPU 壓力 100.0%
- 62.41s:間隔 20.2 ms,喚醒延遲 87 µs → CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)(Code.exe (11612));前 3 秒內啟動:conhost.exe、git.exe;可執行但等 CPU 134 µs;CPU 壓力 100.0%
- 67.28s:間隔 18.6 ms,喚醒延遲 16 µs → CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)(System (4));前 3 秒內啟動:git.exe、conhost.exe;CPU 壓力 100.0%
- 184.39s:間隔 18.1 ms,喚醒延遲 10 µs → CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)(System (4));前 3 秒內啟動:git.exe、conhost.exe、node.exe;CPU 壓力 100.0%

時段(共 6 個):

- 25.86–26.57 s:CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)
- 33.19–33.41 s:CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)
- 36.29–36.31 s:CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)
- 62.41–62.42 s:CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)
- 67.28–67.29 s:CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)
- 184.39–184.40 s:CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)

### 7. [高] 驅動程式 DPC/ISR 過長:最長 3.8 ms(dxgkrnl.sys 等 4 個)

- **分類**:音訊爆音、滑鼠/畫面頓一下 × CPU(中斷層) × 驅動程式在高 IRQL 執行過久,阻擋同核心所有執行緒
- **信心**:高(DPC/ISR 精確時間 + 驅動模組對應)
- **方法**:USE(Saturation=單次執行時間、單核佔比)
- **摘要**:DPC/ISR 共佔 CPU 0.8%;≥ 1 ms 的有 34 次;單核佔比超過 25% 的時段 15 個。
- **建議**:更新列出的驅動程式(Wi-Fi、網卡、儲存、ACPI、GPU 常見);Microsoft 建議 DPC < 100 µs。
- **加害者**:ndis.sys(3.8 ms 最長;總 374 ms,21152 次,≥1 ms 16 次)、ACPI.sys(1.9 ms 最長;總 853 ms,6000 次,≥1 ms 10 次)、tcpip.sys(1.4 ms 最長;總 374 ms,5435 次,≥1 ms 6 次)、dxgkrnl.sys(1.3 ms 最長;總 4408 ms,90733 次,≥1 ms 2 次)、storport.sys(0.8 ms 最長;總 788 ms,78952 次,≥1 ms 0 次)、ntoskrnl.exe(0.7 ms 最長;總 1796 ms,92059 次,≥1 ms 0 次)

時段(共 10 個):

- 40.00–40.10 s:單核 DPC/ISR 38.6%
- 40.80–40.90 s:單核 DPC/ISR 26.0%
- 41.40–41.50 s:單核 DPC/ISR 36.9%
- 42.30–42.40 s:單核 DPC/ISR 27.3%
- 43.70–43.80 s:單核 DPC/ISR 30.5%
- 46.50–46.60 s:單核 DPC/ISR 27.4%
- 47.90–48.00 s:單核 DPC/ISR 30.8%
- 49.30–49.40 s:單核 DPC/ISR 25.2%
- 62.30–62.40 s:單核 DPC/ISR 29.1%
- 64.10–64.20 s:單核 DPC/ISR 34.5%

### 8. [低] CPU 忙碌時頻率偏低

- **分類**:效能時好時壞 × CPU 頻率 × 電源計畫或 EPP 偏向省電
- **信心**:低(只有頻率與使用率的時間窗關聯)
- **方法**:USE(資源控制)
- **摘要**:CPU 使用率 ≥ 50% 但實際頻率 < 60% 基頻的時間共 6.8 秒；症狀時間窗重疊散熱事件 0 筆。
- **建議**:檢查散熱(風扇、出風口)與電源模式;插上電源比較。

### 9. [低] 核心閒置時仍延遲喚醒:52 次 ≥ 2 ms

- **分類**:偶發反應延遲、音訊/輸入不穩 × CPU 電源管理 × 深層 C-state 退出或核心停駐(core parking)
- **信心**:中(TSA 顯示目標核心原本閒置;C-state 本身未直接量測)
- **方法**:TSA(Runnable 拆解)
- **摘要**:執行緒被喚醒後等了 ≥ 2 ms 才執行,但當時接手的核心是閒置的,共 52 次(最長 99.3 ms)。
- **建議**:切換到「最佳效能」電源模式比較;檢查 BIOS C-state 與電源計畫的核心停駐設定。
- **受害者**:System (4)(17.0 次)、Zoom.exe (1480)(6.0 次)、Zoom.exe (3104)(4.0 次)、Avecto.IC3.Client.Host.exe (5952)(3.0 次)、CSFalconService.exe (4500)(2.0 次)

## 資源健康度(USE)

| 資源 | U 使用率 | S 飽和度 | E 錯誤 | 判定 | 備註 |
|---|---|---|---|---|---|
| CPU | 71.5%(峰值 100.0%) | some 100.0%,P95 100.0%;喚醒延遲 P99 515 ms | ?(WHEA 未收集) | ✗ 異常 | some = 至少一個執行緒可執行卻等不到 CPU 的時間比例(Windows 定義,非 Linux PSI) |
| CPU 子指標:DPC/ISR | 0.8%(單核最高 4.5%) | 單核 bin 峰值 41.8%;≥1 ms 的 DPC/ISR 34 次 | — | ✗ 異常 | CPU 子指標,非獨立資源;最長單次 3.8 ms |
| 記憶體 | ? | 分頁停頓 some 41.2%;hard fault 0.0/s | ?(commit 失敗未收集) | △ 注意 | Windows hard-fault/paging wait 代理;不是 Linux memory PSI;full 未實作 |
| 磁碟 | ? | ? | ? | ? 未量測 | 需 DISK_IO 旗標 |
| 網路 | ? | ? | ? | ? 未量測 | 需 NETWORK_TCPIP 旗標 |
| GPU | ? | ? | ? | ? 未量測 | 需 WithGpuMonitoring() |
| 裝置(PnP) [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;Kernel-PnP |
| Wi-Fi [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;WLAN-AutoConfig |
| 鎖(Windows 擴充) | — | 鎖等待 722301 ms/s;some 100.0% | — | ✗ 異常 | Windows TSA wait-reason 擴充,不是 Linux PSI;核心鎖:KeyedEvent/Resource/PushLock/Mutex |
| CPU 配額 | — | WrCpuRateControl 0 µs | — | ✓ 正常 | Job 物件 CPU 速率限制 |
| CPU 頻率 | 平均 98% 基頻 | 忙碌時 < 60% 的 bin:68 個 | 散熱事件 0 筆;與症狀重疊 0 筆 | △ 注意 | — |
| 電源/熱(Windows 擴充) | 忙碌時 Delivered Frequency 平均 99% 基頻 | ? (C-state 喚醒延遲與 Core Parking 未量測) | 熱事件 0 筆;症狀時間窗重疊 0 筆 | ? 未量測 | 證據列;熱事件不是直接的 CPU 封裝溫度,未以此列單獨扣分 |

## 關鍵路徑(RED)

| 路徑 | Rate | Errors | Duration | 判定 | 備註 |
|---|---|---|---|---|---|
| 即時週期:chrome.exe (21364) / TID 21368 | 13/s(週期 78.2 ms,優先權 26) | 117 次逾時(37.0/活躍分) | 喚醒延遲 P99 75.7 ms | ✗ 異常 | MMCSS/即時優先權 |
| 即時週期:audiodg.exe (29228) / TID 18660 | 100/s(週期 10.0 ms,優先權 22) | 6 次逾時(1.9/活躍分) | 喚醒延遲 P99 130 µs | ✗ 異常 | 音訊引擎/音訊執行緒 |
| 即時週期:chrome.exe (21364) / TID 6776 | 100/s(週期 10.0 ms,優先權 26) | 0 次逾時(0.0/活躍分) | 喚醒延遲 P99 130 µs | ✓ 正常 | MMCSS/即時優先權 |
| 即時週期:chrome.exe (21364) / TID 13232 "wasapi_render_thread" | 100/s(週期 10.0 ms,優先權 26) | 0 次逾時(0.0/活躍分) | 喚醒延遲 P99 85 µs | ✓ 正常 | MMCSS/即時優先權 |
| 即時週期:chrome.exe (21364) / TID 8180 "wasapi_render_thread" | 100/s(週期 10.0 ms,優先權 26) | 0 次逾時(0.0/活躍分) | 喚醒延遲 P99 105 µs | ✓ 正常 | MMCSS/即時優先權 |
| 執行緒喚醒(優先權 ≥ 13) | 2831/s | 340 次 > 10 ms | P50 10 µs / P99 128 µs | ✓ 正常 | Ready → Running |

## 行程影響(前 15 名)

| 行程 | 角色 | CPU % | 拖慢別人 ms | 被拖慢 ms | 等 CPU | 分頁 | 磁碟 | 鎖 | 被中斷 | 限速 |
|---|---|---|---|---|---|---|---|---|---|---|
| DefendpointService.exe (5304) | 受害者 | 6.3 | 200284 | 14731637 | 14605065 | 328 | 0 | 125748 | 496 | 0 |
| System (4) | 受害者 | 12.6 | 318138 | 5342635 | 5341502 | 0 | 0 | 0 | 1133 | 0 |
| ZSATray.exe (14156) | 受害者 | 0.1 | 2467 | 3174156 | 2999967 | 16 | 0 | 174162 | 11 | 0 |
| Avecto.IC3.Client.Host.exe (5952) | 受害者 | 0.2 | 2970 | 3116098 | 3116049 | 23 | 0 | 10 | 16 | 0 |
| backgroundTaskHost.exe (25968) | 受害者 | 0.1 | 837 | 2632429 | 1858390 | 0 | 0 | 774033 | 7 | 0 |
| Microsoft.Management.Services.IntuneWindowsAgent.exe (6580) | 受害者 | 0.1 | 2105 | 2568268 | 2568194 | 60 | 0 | 3 | 11 | 0 |
| TouchpointAnalyticsClientService.exe (8128) | 受害者 | 1.2 | 31839 | 2473429 | 2473127 | 87 | 0 | 116 | 99 | 0 |
| chrome.exe (3780) | 受害者 | 0.0 | 2 | 2359727 | 2359727 | 0 | 0 | 0 | 0 | 0 |
| copilot-runtime.exe (23304) | 受害者 | 0.7 | 47958 | 2234311 | 2233420 | 672 | 0 | 139 | 80 | 0 |
| LegacyHost.exe (19872) | 受害者 | 0.0 | 689 | 1662120 | 1661887 | 2 | 0 | 228 | 4 | 0 |
| chrome.exe (28064) | 受害者 | 0.0 | 120 | 1353742 | 949918 | 0 | 0 | 403822 | 2 | 0 |
| pwsh.exe (1988) | 受害者 | 0.0 | 708 | 1332065 | 1158414 | 0 | 0 | 173649 | 3 | 0 |
| svchost.exe (3600) | 受害者 | 7.6 | 210176 | 1297703 | 1201865 | 85 | 0 | 94881 | 871 | 0 |
| wa_3rd_party_host_32.exe (20676) | 受害者 | 0.2 | 5342 | 1260585 | 893848 | 29 | 0 | 366686 | 21 | 0 |
| svchost.exe (5688) | 受害者 | 0.4 | 8412 | 1213916 | 1213692 | 0 | 0 | 186 | 38 | 0 |

## 驅動程式 DPC/ISR(前 10 名)

| 模組 | DPC ms | ISR ms | 次數 | 最長 µs | ≥1 ms 次數 | 單核最高 % |
|---|---|---|---|---|---|---|
| dxgkrnl.sys | 2179.1 | 2229.1 | 90,733 | 1321.3 | 2 | 2.21 |
| Wdf01000.sys | 1773.2 | 705.4 | 47,914 | 609.3 | 0 | 1.20 |
| ntoskrnl.exe | 1796.5 | 0.0 | 92,059 | 731.3 | 0 | 0.15 |
| ACPI.sys | 514.7 | 338.2 | 6,000 | 1877.3 | 10 | 0.45 |
| storport.sys | 684.4 | 103.6 | 78,952 | 757.8 | 0 | 0.08 |
| zapprd.sys | 471.2 | 0.0 | 18,838 | 685.5 | 0 | 0.08 |
| afd.sys | 385.1 | 0.0 | 32,908 | 214.8 | 0 | 0.07 |
| ndis.sys | 303.9 | 70.0 | 21,152 | 3758.2 | 16 | 0.19 |
| tcpip.sys | 373.5 | 0.0 | 5,435 | 1383.5 | 6 | 0.18 |
| stornvme.sys | 158.1 | 0.0 | 39,414 | 126.2 | 0 | 0.02 |

## 已排除

- **即時週期:chrome.exe (21364) / TID 6776**:週期 10.0 ms,無逾時
- **即時週期:chrome.exe (21364) / TID 13232 "wasapi_render_thread"**:週期 10.0 ms,無逾時
- **即時週期:chrome.exe (21364) / TID 8180 "wasapi_render_thread"**:週期 10.0 ms,無逾時
- **GPU 穩定性**:沒有 TDR(GPU 逾時重設)
- **喚醒頻率**:沒有行程超過 2000 次/秒

## 未涵蓋

- **記憶體飽和(hard fault)**:缺 PageFault HardFault;EVENT_TRACE_FLAG_MEMORY_HARD_FAULTS
- **記憶體使用率**:缺 Kernel-Memory MemInfo;WithProvider(KernelMemoryProviderGuid, KernelMemoryMemInfoKeyword)
- **磁碟 USE/RED**:缺 DiskIo;EVENT_TRACE_FLAG_DISK_IO
- **網路**:缺 TcpIp/UdpIp;EVENT_TRACE_FLAG_NETWORK_TCPIP
- **GPU 與畫面 Present**:缺 DxgKrnl;WithGpuMonitoring()
- **C-state 停留與深 C-state 喚醒**:缺 已列出 CSwitch idle-exit PreviousCState 原始值分布；尚無各 C-state residency 或按 state 分組的 Ready-to-Running 延遲;Kernel-Processor-Power idle accounting/rundown 欄位需另行驗證；PreviousCState 只表示 idle loop 中最後進入的狀態
- **CPU Core Parking**:缺 本次擷取未啟用 ParkCore/UnparkCore 事件;WithSystemPowerMonitoring(includeProcessorIdleAndParking: true)
- **呼叫堆疊(鎖/喚醒位置)**:缺 StackWalk;WithKernelStackTracing(ContextSwitch/ReadyThread),--stacks
- **UI 延遲**:缺 Win32k UIUnresponsiveness 事件;WithWin32kUiMonitoring()
- **USB**:缺 UCX/USBHUB3;WithUsbMonitoring()
- **網路重傳/連線失敗**:缺 TcpIp 控制事件;EVENT_TRACE_FLAG_NETWORK_TCPIP
- **PnP 裝置事件**:缺 Kernel-PnP;WithPnPMonitoring()
- **Wi-Fi 連線事件**:缺 WLAN-AutoConfig;WithWlanMonitoring()
- **音訊引擎 Pump/glitch**:缺 Microsoft-Windows-Audio;WithAudioGlitchMonitoring()(需有播放音訊)
- **Memory/Disk full PSI**:缺 全執行緒同時停頓定義;尚未實作;目前只提供 some 與 stall 總秒數
- **網路 loopback 分離**:缺 TcpIp 位址資訊;尚未實作位址分層,loopback 不應納入對外 Mbps
- **Off-CPU Stack 分類**:缺 CSwitch/ReadyThread StackWalk;尚未建立 Waiting-Network/GPU/Input/File 分類表
- **IOCP/ALPC/FileIO 深度事件**:缺 IOQueue/ALPC/FileIO;尚未支援專屬配對與佇列等待
- **Baseline diff**:缺 兩份 report.json;尚未支援 --baseline
- **門檻校準場景**:缺 已知負載 ETL;尚未完成實機校準場景
- **面向子分數**:缺 畫面/記憶體/處理器公式;尚未定案,目前只顯示整體分數
- **儲存/網卡硬體錯誤**:缺 WHEA、Storport 重設、NDIS;尚未支援

## Provider 欄位驗證

事件為零可能只是測試期間未觸發；需同時檢查欄位解碼數，不能單靠事件數判定 provider 正常。

| Provider／來源 | 狀態 | 事件數 | 有效 payload 樣本 | 詳情 |
|---|---|---:|---:|---|
| Kernel CSwitch/ReadyThread | 有 payload 樣本 | 7,167,279 | 7,167,279 | CSwitch 4635487; ReadyThread 2531792 |
| Kernel DPC/ISR | 有 payload 樣本 | 437,320 | 437,320 | valid interval 437320; invalid 0 |
| Kernel DiskIO | 啟用狀態未知、未觀察到事件 | 0 | 0 | synchronous IRP 0 |
| Kernel TcpIp | 啟用狀態未知、未觀察到事件 | 0 | 0 | transfer 0; control 0 |
| Kernel Memory / HardFault | 啟用狀態未知、未觀察到事件 | 0 | 0 | MemInfo 0; HardFault 0 |
| Kernel FileIO | 啟用狀態未知、未觀察到事件 | 0 | 0 | FileName 0; FileObject 0; IRP 0; opcodes  |
| Kernel ALPC | 啟用狀態未知、未觀察到事件 | 0 | 0 | opcodes ; decoded fields 0 |
| Kernel SystemCall | 啟用狀態未知、未觀察到事件 | 0 | 0 | opcodes ; decoded fields 0 |
| Kernel Profile/Stack | 啟用狀態未知、未觀察到事件 | 0 | 0 | Profile 0; Stack 0 |
| DxgKrnl GPU | 啟用狀態未知、未觀察到事件 | 0 | 0 | DMA 0; engine 0; TDR events 0 |
| USB stack | 啟用狀態未知、未觀察到事件 | 0 | 0 | devices 0; transfers 0; errors 0 |
| Kernel-PnP | 啟用狀態未知、未觀察到事件 | 0 | 0 | event IDs  |
| WLAN-AutoConfig | 啟用狀態未知、未觀察到事件 | 0 | 0 | event IDs  |
| Microsoft-Windows-Audio | 啟用狀態未知、未觀察到事件 | 0 | 0 | event IDs  |
| Win32k UI | 啟用狀態未知、未觀察到事件 | 0 | 0 | DelayTimeMs 0 |
| WMI Activity | 啟用狀態未知、未觀察到事件 | 0 | 0 | operations 0 |
| CPU Power/Frequency/Thermal | 有 payload 樣本 | 50,960 | 50,960 | frequency 50954; power/thermal 6 |
| Processor-Power idle/core parking | 啟用狀態未知、未觀察到事件 | 0 | 0 | ParkCore 0; UnparkCore 0; event IDs  |

