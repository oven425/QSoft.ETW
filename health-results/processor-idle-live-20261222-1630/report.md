# 系統健檢報告

## 執行資訊

| 項目 | 值 |
|---|---|
| 執行時間 | 2026-12-22 16:39:29 |
| 模式 | 擷取並分析 |
| 指令 | `SystemHealth --focus cpu --seconds 60 --output health-results\processor-idle-live-20261222-1630` |
| 機器 | HP-5CG2162MT7(Microsoft Windows NT 10.0.26200.0) |
| 工具版本 | 1.0.0.0 |
| 擷取設定 | 60 秒,stack 關 |
| 擷取來源 | Kernel: Process, Thread, ImageLoad, CSwitch, Dispatcher, DPC, Interrupt；CPU frequency/power/thermal, C-state exit and core parking |
| Trace | `C:\Users\HsBe954\source\repos\QSoft.ETW\health-results\processor-idle-live-20261222-1630\capture.etl`(184.6 MB) |
| Trace 開始 / 長度 | 2026-12-22 16:39:32 / 68.5 秒 |
| 環境 | 8 核心、15.7 GB、727 個行程 |
| 遺失 | 事件 0、緩衝區 0 |
| 耗時 | 讀取 12.7 秒、分析 13.2 秒 |
| 事件數 | CSwitch 1,495,718、ReadyThread 836,327、DPC/ISR 179,437、Disk 0、HardFault 0、Stack 0、Profile 0、FileIO 0、ALPC 0、SystemCall 0、USB URB 0、TCP 連線/重傳 0、PnP 0、WLAN 0、Audio 0、GPU TDR 0、Win32k UI 0 |

## 總覽

- **健康分數**:18(100 減去各發現的嚴重度權重(嚴重 25/高 15/中 7/低 2);已合併因果鏈只計最高嚴重度)
- **發現**:6 項(嚴重 0、高 5、中 1、低 0)
- **CPU 平均使用率**:79.4%
- **CPU 壓力 (some)**:99.9%
- **CPU some 滾動 10s**:99.3%
- **CPU stall 總秒數**:68.5 s
- **Memory stall 總秒數**:3.1 s
- **Disk stall 總秒數**:0.0 s
- **DPC/ISR 佔 CPU**:1.0%
- **即時工作逾時**:17
- **畫面卡頓**:—
- **磁碟最差裝置延遲 P95**:—

## 電源來源分段(Windows 擴充)

| 來源 | 起點 (s) | 終點 (s) | CPU 平均 % | Delivered Frequency 平均 % 基頻 | 散熱事件 | 最高觀測熱區溫度 |
|---|---:|---:|---:|---:|---:|---:|
| 未知 | 0.00 | 68.53 | 79.5 | 105.8 | 0 | ? |

AC/DC 來源只在觀察到 Kernel-Power 來源事件後標示；熱區溫度是 ACPI 事件樣本，不保證代表 CPU 封裝溫度。

## C-state / Core Parking

- **Core Parking 擷取**:已啟用;ParkCore 0 次、UnparkCore 0 次
- **C-state 說明**:下表是 CPU 從 idle thread 切回工作執行緒時，CSwitch 記錄的 PreviousCState 原始值分布；它代表 idle loop 中最後進入的狀態，不是各 C-state 停留時間，也未映射成 C1/C2 等名稱。
| PreviousCState (raw) | Idle exit 次數 | 佔比 |
|---:|---:|---:|
| 0 | 161,624 | 76.5% |
| 1 | 18,397 | 8.7% |
| 2 | 31,296 | 14.8% |

## 問題清單

| # | 嚴重度 | 問題 | 症狀 | 資源 | 信心 |
|---|---|---|---|---|---|
| 1 | 高 | 鎖競爭:(unknown) (4294967295) 等鎖 136979 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 2 | 高 | CPU 尖峰:39.3 秒內所有核心忙碌且有執行緒排隊,連帶 3 項影響 | 整體變慢、聲音斷續、開程式時卡頓 | CPU | 高 |
| 3 | 高 | 鎖競爭:explorer.exe (11112) 等鎖 2663 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 4 | 高 | 鎖競爭:git.exe (21968) 等鎖 1889 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 5 | 高 | 記憶體壓力:分頁停頓 4.6%(峰值 100.0%) | 切換程式或開新程式時卡頓 | 記憶體 | 中 |
| 6 | 中 | 驅動程式 DPC/ISR 過長:最長 1.4 ms(ndis.sys 等 2 個) | 音訊爆音、滑鼠/畫面頓一下 | CPU(中斷層) | 高 |

### 1. [高] 鎖競爭:(unknown) (4294967295) 等鎖 136979 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 9387201 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:(unknown) (4294967295)(9387201.3 ms 等鎖)

### 2. [高] CPU 尖峰:39.3 秒內所有核心忙碌且有執行緒排隊,連帶 3 項影響

- **分類**:整體變慢、聲音斷續、開程式時卡頓 × CPU × 需求超過核心數(排隊)
- **信心**:高(由 CSwitch 精確計算使用率與可執行佇列)
- **方法**:USE(Utilization + Saturation)
- **摘要**:CPU 壓力(some)平均 99.9%,共 43 個飽和時段合計 39.3 秒。 同時段的 即時週期工作逾時:chrome.exe 14 次、音訊可能斷音/爆音:audiodg.exe 有 3 次週期逾時、程式啟動時伴隨卡頓/斷音:113 次啟動、297 個症狀 已合併到此發現(同一原因,只算一次)。
- **建議**:檢查加害行程是否為預期工作;背景工作可降低優先權或改到閒置時段。
- **加害者**:System (4)(67.1 CPU 秒)、DefendpointService.exe (5304)(35.3 CPU 秒)、svchost.exe (3600)(25.8 CPU 秒)、Code.exe (11612)(24.8 CPU 秒)、Code.exe (21276)(20.2 CPU 秒)、Zoom.exe (1480)(4.0 次;(來自:即時週期工作逾時:chrome.exe 14 次))、TouchpointAnalyticsClientService.exe (8128)(2.0 次;(來自:即時週期工作逾時:chrome.exe 14 次))、WmiPrvSE.exe (4472)(2.0 次;(來自:即時週期工作逾時:chrome.exe 14 次))、git.exe (18512)(1.0 個症狀;啟動後 3 秒 CPU 286 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:113 次啟動、297 個症狀))、git.exe (27636)(8.0 個症狀;啟動後 3 秒 CPU 274 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:113 次啟動、297 個症狀))、git.exe (16100)(8.0 個症狀;啟動後 3 秒 CPU 273 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:113 次啟動、297 個症狀))、git.exe (20900)(6.0 個症狀;啟動後 3 秒 CPU 271 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:113 次啟動、297 個症狀))、git.exe (13500)(2.0 個症狀;啟動後 3 秒 CPU 269 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:113 次啟動、297 個症狀))、git.exe (28624)(1.0 個症狀;啟動後 3 秒 CPU 267 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:113 次啟動、297 個症狀))、git.exe (12244)(1.0 個症狀;啟動後 3 秒 CPU 266 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:113 次啟動、297 個症狀))、git.exe (18252)(1.0 個症狀;啟動後 3 秒 CPU 265 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:113 次啟動、297 個症狀))、git.exe (25760)(1.0 個症狀;啟動後 3 秒 CPU 258 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:113 次啟動、297 個症狀))、git.exe (6064)(4.0 個症狀;啟動後 3 秒 CPU 257 ms,CPU 壓力 100.0%(來自:程式啟動時伴隨卡頓/斷音:113 次啟動、297 個症狀))
- **受害者**:System (4)(119953.5 ms 等 CPU)、DefendpointService.exe (5304)(58795.7 ms 等 CPU)、Zoom.exe (1480)(52472.0 ms 等 CPU)、CSFalconService.exe (4500)(37615.3 ms 等 CPU)、LensService.exe (6376)(37568.5 ms 等 CPU)、chrome.exe(14.0 次逾時)、audiodg.exe(3.0 次逾時)

證據:

- 同一尖峰的連帶影響:即時週期工作逾時:chrome.exe 14 次
-   chrome.exe (21364) / TID 21368:週期 79.6 ms,868 次啟動,14 次逾時,喚醒延遲 P99 46.9 ms
-   0.95s:間隔 79.6 ms,喚醒延遲 39.8 ms → CPU 競爭(排程延遲)(Zoom.exe (1480));前 3 秒內啟動:git.exe、conhost.exe;同時段最長 DPC 493 µs(dxgkrnl.sys,CPU 0);可執行但等 CPU 39.8 ms;CPU 壓力 100.0%
-   1.68s:間隔 79.6 ms,喚醒延遲 50.4 ms → CPU 競爭(排程延遲)(System (4));前 3 秒內啟動:git.exe、conhost.exe;同時段最長 DPC 52 µs(ntoskrnl.exe,CPU 2);可執行但等 CPU 50.4 ms;CPU 壓力 100.0%
-   1.80s:間隔 79.6 ms,喚醒延遲 41.7 ms → CPU 競爭(排程延遲)(System (4));前 3 秒內啟動:git.exe、conhost.exe;同時段最長 DPC 490 µs(dxgkrnl.sys,CPU 0);可執行但等 CPU 41.7 ms;CPU 壓力 100.0%
- 同一尖峰的連帶影響:音訊可能斷音/爆音:audiodg.exe 有 3 次週期逾時
-   audiodg.exe (29228) / TID 13144:週期 30.0 ms,1964 次啟動,2 次逾時,喚醒延遲 P99 136 µs
-   audiodg.exe (29228) / TID 18660:週期 10.0 ms,6648 次啟動,1 次逾時,喚醒延遲 P99 134 µs
-   62.97s:間隔 56.2 ms,喚醒延遲 17 µs → CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)(System (4));前 3 秒內啟動:git.exe、conhost.exe;同時段最長 DPC 52 µs(ntoskrnl.exe,CPU 4);CPU 壓力 100.0%
-   64.08s:間隔 24.1 ms,喚醒延遲 13 µs → CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)(System (4));前 3 秒內啟動:git.exe、conhost.exe;同時段最長 DPC 243 µs(dxgkrnl.sys,CPU 0);CPU 壓力 100.0%
- 同一尖峰的連帶影響:程式啟動時伴隨卡頓/斷音:113 次啟動、297 個症狀

時段(共 10 個):

- 0.00–6.60 s:CPU 最高:System (4)
- 62.00–68.50 s:CPU 最高:(未知)
- 46.90–49.70 s:CPU 最高:System (4)
- 32.20–34.20 s:CPU 最高:System (4)
- 10.20–12.00 s:CPU 最高:System (4)
- 12.10–13.90 s:CPU 最高:System (4)
- 16.30–18.00 s:CPU 最高:System (4)
- 8.50–10.00 s:CPU 最高:System (4)
- 18.10–19.50 s:CPU 最高:System (4)
- 14.50–15.70 s:CPU 最高:System (4)

### 3. [高] 鎖競爭:explorer.exe (11112) 等鎖 2663 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 182497 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:explorer.exe (11112)(182496.8 ms 等鎖)

### 4. [高] 鎖競爭:git.exe (21968) 等鎖 1889 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 129480 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:git.exe (21968)(129480.0 ms 等鎖)

### 5. [高] 記憶體壓力:分頁停頓 4.6%(峰值 100.0%)

- **分類**:切換程式或開新程式時卡頓 × 記憶體 × 工作集被換出,存取時須從磁碟讀回(hard fault)
- **信心**:中(只有 wait reason,沒有 hard fault 事件)
- **方法**:USE(Saturation=分頁停頓)+ TSA
- **摘要**:hard fault 0.0/s。
- **建議**:關閉佔用大量記憶體的程式或增加 RAM;確認分頁檔位於 SSD。
- **受害者**:(unknown) (4294967295)(2380.0 ms 分頁等待)、TouchpointAnalyticsClientService.exe (8128)(400.4 ms 分頁等待)、ZDPClassifier.exe (5876)(342.8 ms 分頁等待)、msedgewebview2.exe (28632)(224.1 ms 分頁等待)、msedgewebview2.exe (7836)(130.9 ms 分頁等待)、chrome.exe (19744)(115.1 ms 分頁等待)

時段(共 10 個):

- 2.30–2.50 s:分頁停頓
- 2.60–2.70 s:分頁停頓
- 5.10–5.20 s:分頁停頓
- 17.40–17.50 s:分頁停頓
- 32.10–32.40 s:分頁停頓
- 33.20–33.30 s:分頁停頓
- 33.40–33.50 s:分頁停頓
- 33.60–33.70 s:分頁停頓
- 33.80–33.90 s:分頁停頓
- 49.20–49.30 s:分頁停頓

### 6. [中] 驅動程式 DPC/ISR 過長:最長 1.4 ms(ndis.sys 等 2 個)

- **分類**:音訊爆音、滑鼠/畫面頓一下 × CPU(中斷層) × 驅動程式在高 IRQL 執行過久,阻擋同核心所有執行緒
- **信心**:高(DPC/ISR 精確時間 + 驅動模組對應)
- **方法**:USE(Saturation=單次執行時間、單核佔比)
- **摘要**:DPC/ISR 共佔 CPU 1.0%;≥ 1 ms 的有 5 次;單核佔比超過 25% 的時段 0 個。
- **建議**:更新列出的驅動程式(Wi-Fi、網卡、儲存、ACPI、GPU 常見);Microsoft 建議 DPC < 100 µs。
- **加害者**:ndis.sys(1.4 ms 最長;總 107 ms,5768 次,≥1 ms 4 次)、ACPI.sys(1.1 ms 最長;總 28 ms,178 次,≥1 ms 1 次)、tcpip.sys(0.9 ms 最長;總 137 ms,1469 次,≥1 ms 0 次)、dxgkrnl.sys(0.7 ms 最長;總 3140 ms,33305 次,≥1 ms 0 次)、zapprd.sys(0.6 ms 最長;總 106 ms,3647 次,≥1 ms 0 次)、Wdf01000.sys(0.6 ms 最長;總 760 ms,13328 次,≥1 ms 0 次)

## 資源健康度(USE)

| 資源 | U 使用率 | S 飽和度 | E 錯誤 | 判定 | 備註 |
|---|---|---|---|---|---|
| CPU | 79.4%(峰值 100.0%) | some 99.9%,P95 100.0%;喚醒延遲 P99 532 ms | ?(WHEA 未收集) | ✗ 異常 | some = 至少一個執行緒可執行卻等不到 CPU 的時間比例(Windows 定義,非 Linux PSI) |
| CPU 子指標:DPC/ISR | 1.0%(單核最高 5.9%) | 單核 bin 峰值 15.5%;≥1 ms 的 DPC/ISR 5 次 | — | △ 注意 | CPU 子指標,非獨立資源;最長單次 1.4 ms |
| 記憶體 | ? | 分頁停頓 some 4.6%;hard fault 0.0/s | ?(commit 失敗未收集) | △ 注意 | Windows hard-fault/paging wait 代理;不是 Linux memory PSI;full 未實作 |
| 磁碟 | ? | ? | ? | ? 未量測 | 需 DISK_IO 旗標 |
| 網路 | ? | ? | ? | ? 未量測 | 需 NETWORK_TCPIP 旗標 |
| GPU | ? | ? | ? | ? 未量測 | 需 WithGpuMonitoring() |
| 裝置(PnP) [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;Kernel-PnP |
| Wi-Fi [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;WLAN-AutoConfig |
| 鎖(Windows 擴充) | — | 鎖等待 236029 ms/s;some 99.9% | — | ✗ 異常 | Windows TSA wait-reason 擴充,不是 Linux PSI;核心鎖:KeyedEvent/Resource/PushLock/Mutex |
| CPU 配額 | — | WrCpuRateControl 0 µs | — | ✓ 正常 | Job 物件 CPU 速率限制 |
| CPU 頻率 | 平均 106% 基頻 | 忙碌時 < 60% 的 bin:0 個 | 散熱事件 0 筆;與症狀重疊 0 筆 | ✓ 正常 | — |
| 電源/熱(Windows 擴充) | 忙碌時 Delivered Frequency 平均 103% 基頻 | ? (C-state 喚醒延遲與 Core Parking 未量測) | 熱事件 0 筆;症狀時間窗重疊 0 筆 | ? 未量測 | 證據列;熱事件不是直接的 CPU 封裝溫度,未以此列單獨扣分 |

## 關鍵路徑(RED)

| 路徑 | Rate | Errors | Duration | 判定 | 備註 |
|---|---|---|---|---|---|
| 即時週期:chrome.exe (21364) / TID 21368 | 13/s(週期 79.6 ms,優先權 26) | 14 次逾時(12.4/活躍分) | 喚醒延遲 P99 46.9 ms | ✗ 異常 | MMCSS/即時優先權 |
| 即時週期:audiodg.exe (29228) / TID 13144 | 29/s(週期 30.0 ms,優先權 16) | 2 次逾時(1.8/活躍分) | 喚醒延遲 P99 136 µs | △ 注意 | 音訊引擎/音訊執行緒 |
| 即時週期:audiodg.exe (29228) / TID 18660 | 97/s(週期 10.0 ms,優先權 22) | 1 次逾時(0.9/活躍分) | 喚醒延遲 P99 134 µs | △ 注意 | 音訊引擎/音訊執行緒 |
| 即時週期:chrome.exe (21364) / TID 29764 | 100/s(週期 10.0 ms,優先權 26) | 0 次逾時(0.0/活躍分) | 喚醒延遲 P99 104 µs | ✓ 正常 | MMCSS/即時優先權 |
| 即時週期:chrome.exe (21364) / TID 27692 "wasapi_render_thread" | 100/s(週期 10.0 ms,優先權 26) | 0 次逾時(0.0/活躍分) | 喚醒延遲 P99 98 µs | ✓ 正常 | MMCSS/即時優先權 |
| 執行緒喚醒(優先權 ≥ 13) | 2228/s | 85 次 > 10 ms | P50 11 µs / P99 138 µs | ✓ 正常 | Ready → Running |

## 行程影響(前 15 名)

| 行程 | 角色 | CPU % | 拖慢別人 ms | 被拖慢 ms | 等 CPU | 分頁 | 磁碟 | 鎖 | 被中斷 | 限速 |
|---|---|---|---|---|---|---|---|---|---|---|
| DefendpointService.exe (5304) | 受害者 | 7.8 | 60457 | 2434690 | 2364624 | 6 | 0 | 69799 | 260 | 0 |
| System (4) | 受害者 | 15.9 | 99579 | 1206663 | 1206095 | 0 | 0 | 0 | 568 | 0 |
| ClientCertCheck.exe (30344) | 受害者 | 0.2 | 121 | 692461 | 692406 | 40 | 0 | 2 | 13 | 0 |
| chrome.exe (29444) | 受害者 | 0.0 | 9 | 557602 | 501845 | 0 | 0 | 55757 | 0 | 0 |
| chrome.exe (20888) | 受害者 | 0.0 | 4 | 537177 | 448043 | 0 | 0 | 89133 | 0 | 0 |
| Microsoft.Management.Services.IntuneWindowsAgent.exe (6580) | 受害者 | 0.0 | 471 | 390509 | 390505 | 0 | 0 | 0 | 3 | 0 |
| conhost.exe (16004) | 受害者 | 0.0 | 581 | 316037 | 252466 | 0 | 0 | 63569 | 1 | 0 |
| conhost.exe (17948) | 受害者 | 0.0 | 93 | 299549 | 299546 | 0 | 0 | 1 | 1 | 0 |
| conhost.exe (20892) | 受害者 | 0.0 | 215 | 297107 | 237410 | 0 | 0 | 59696 | 1 | 0 |
| ZSATray.exe (14156) | 受害者 | 0.1 | 714 | 290331 | 290324 | 0 | 0 | 5 | 2 | 0 |
| conhost.exe (10220) | 受害者 | 0.0 | 34 | 274532 | 274531 | 0 | 0 | 0 | 1 | 0 |
| git.exe (21296) | 受害者 | 0.0 | 955 | 266798 | 266795 | 0 | 0 | 0 | 2 | 0 |
| git.exe (20712) | 受害者 | 0.0 | 1013 | 259093 | 259076 | 0 | 0 | 15 | 2 | 0 |
| conhost.exe (11764) | 受害者 | 0.0 | 247 | 257431 | 257426 | 0 | 0 | 4 | 1 | 0 |
| git.exe (27268) | 受害者 | 0.0 | 451 | 255141 | 127651 | 0 | 0 | 127488 | 2 | 0 |

## 驅動程式 DPC/ISR(前 10 名)

| 模組 | DPC ms | ISR ms | 次數 | 最長 µs | ≥1 ms 次數 | 單核最高 % |
|---|---|---|---|---|---|---|
| dxgkrnl.sys | 1935.0 | 1205.1 | 33,305 | 709.6 | 0 | 4.57 |
| Wdf01000.sys | 498.5 | 261.7 | 13,328 | 615.8 | 0 | 0.79 |
| ntoskrnl.exe | 732.7 | 0.0 | 33,533 | 436.7 | 0 | 0.24 |
| storport.sys | 416.2 | 63.6 | 50,106 | 365.6 | 0 | 0.15 |
| afd.sys | 175.0 | 0.0 | 11,842 | 182.8 | 0 | 0.21 |
| tcpip.sys | 136.6 | 0.0 | 1,469 | 948.3 | 0 | 0.17 |
| ndis.sys | 83.6 | 23.0 | 5,768 | 1359.4 | 4 | 0.15 |
| zapprd.sys | 105.8 | 0.0 | 3,647 | 645.3 | 0 | 0.05 |
| stornvme.sys | 92.7 | 0.0 | 25,015 | 101.2 | 0 | 0.03 |
| ACPI.sys | 18.0 | 10.1 | 178 | 1065.6 | 1 | 0.04 |

## 已排除

- **即時週期:chrome.exe (21364) / TID 29764**:週期 10.0 ms,無逾時
- **即時週期:chrome.exe (21364) / TID 27692 "wasapi_render_thread"**:週期 10.0 ms,無逾時
- **排程延遲**:高優先權喚醒延遲 P99 138 µs
- **GPU 穩定性**:沒有 TDR(GPU 逾時重設)
- **CPU 頻率/散熱**:忙碌時未見明顯降頻
- **喚醒頻率**:沒有行程超過 2000 次/秒

## 未涵蓋

- **記憶體飽和(hard fault)**:缺 PageFault HardFault;EVENT_TRACE_FLAG_MEMORY_HARD_FAULTS
- **記憶體使用率**:缺 Kernel-Memory MemInfo;WithProvider(KernelMemoryProviderGuid, KernelMemoryMemInfoKeyword)
- **磁碟 USE/RED**:缺 DiskIo;EVENT_TRACE_FLAG_DISK_IO
- **網路**:缺 TcpIp/UdpIp;EVENT_TRACE_FLAG_NETWORK_TCPIP
- **GPU 與畫面 Present**:缺 DxgKrnl;WithGpuMonitoring()
- **AC/DC 電源來源**:缺 未觀察到 Kernel-Power 105;目前來源未知;WithSystemPowerMonitoring()
- **C-state 停留與深 C-state 喚醒**:缺 已列出 CSwitch idle-exit PreviousCState 原始值分布；尚無各 C-state residency 或按 state 分組的 Ready-to-Running 延遲;Kernel-Processor-Power idle accounting/rundown 欄位需另行驗證；PreviousCState 只表示 idle loop 中最後進入的狀態
- **CPU Core Parking**:缺 已啟用事件來源，但本次 trace 未觀察到 ParkCore/UnparkCore 轉換;延長追蹤並在低負載/電池狀態觀察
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
| Kernel CSwitch/ReadyThread | 有 payload 樣本 | 2,332,045 | 2,332,045 | CSwitch 1495718; ReadyThread 836327 |
| Kernel DPC/ISR | 有 payload 樣本 | 179,437 | 179,437 | valid interval 179437; invalid 0 |
| Kernel DiskIO | 未啟用 | 0 | 0 | synchronous IRP 0 |
| Kernel TcpIp | 未啟用 | 0 | 0 | transfer 0; control 0 |
| Kernel Memory / HardFault | 未啟用 | 0 | 0 | MemInfo 0; HardFault 0 |
| Kernel FileIO | 未啟用 | 0 | 0 | FileName 0; FileObject 0; IRP 0; opcodes  |
| Kernel ALPC | 未啟用 | 0 | 0 | opcodes ; decoded fields 0 |
| Kernel SystemCall | 未啟用 | 0 | 0 | opcodes ; decoded fields 0 |
| Kernel Profile/Stack | 未啟用 | 0 | 0 | Profile 0; Stack 0 |
| DxgKrnl GPU | 未啟用 | 0 | 0 | DMA 0; engine 0; TDR events 0 |
| USB stack | 未啟用 | 0 | 0 | devices 0; transfers 0; errors 0 |
| Kernel-PnP | 未啟用 | 0 | 0 | event IDs  |
| WLAN-AutoConfig | 未啟用 | 0 | 0 | event IDs  |
| Microsoft-Windows-Audio | 未啟用 | 0 | 0 | event IDs  |
| Win32k UI | 未啟用 | 0 | 0 | DelayTimeMs 0 |
| WMI Activity | 未啟用 | 0 | 0 | operations 0 |
| CPU Power/Frequency/Thermal | 有 payload 樣本 | 17,563 | 17,563 | frequency 17560; power/thermal 3 |
| Processor-Power idle/core parking | 有 payload 樣本 | 34 | 34 | ParkCore 0; UnparkCore 0; event IDs 19,44,51,67,68,72 |

