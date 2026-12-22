# 系統健檢報告

## 執行資訊

| 項目 | 值 |
|---|---|
| 執行時間 | 2026-12-22 17:19:20 |
| 模式 | 擷取並分析 |
| 指令 | `SystemHealth --seconds 12 --stacks --output health-results\offcpu-sync-recv-validation-20261222-1710` |
| 機器 | HP-5CG2162MT7(Microsoft Windows NT 10.0.26200.0) |
| 工具版本 | 1.0.0.0 |
| 擷取設定 | 12 秒,stack 開 |
| 擷取來源 | Kernel: Process, Thread, ImageLoad, CSwitch, Dispatcher, DPC, Interrupt；Kernel DiskIO；Kernel TcpIp, WMI Activity；Kernel HardFaults, Kernel Memory(MemInfo)；DxgKrnl GPU, TDR；Audio；Win32k UI；USB, Kernel-PnP, WLAN-AutoConfig；Kernel FileIO, ALPC, SystemCall；CPU frequency/power/thermal, C-state exit and core parking；Kernel stacks: ContextSwitch, ReadyThread |
| Trace | `C:\Users\HsBe954\source\repos\QSoft.ETW\health-results\offcpu-sync-recv-validation-20261222-1710\capture.etl`(289.4 MB) |
| Trace 開始 / 長度 | 2026-12-22 17:19:23 / 16.8 秒 |
| 環境 | 8 核心、15.7 GB、401 個行程 |
| 遺失 | 事件 0、緩衝區 0 |
| 耗時 | 讀取 73.4 秒、分析 20.0 秒 |
| 事件數 | CSwitch 363,148、ReadyThread 191,184、DPC/ISR 56,591、Disk 8,082、HardFault 2,767、Stack 779,207、Profile 0、FileIO 112,538、ALPC 12,613、SystemCall 3,084,919、USB URB 146、TCP 連線/重傳 100、PnP 0、WLAN 0、Audio 3,128、GPU TDR 0、Win32k UI 0 |

## 總覽

- **健康分數**:7(100 減去各發現的嚴重度權重(嚴重 25/高 15/中 7/低 2);已合併因果鏈只計最高嚴重度)
- **發現**:8 項(嚴重 1、高 3、中 3、低 1)
- **CPU 平均使用率**:72.3%
- **CPU 壓力 (some)**:99.1%
- **CPU some 滾動 10s**:99.9%
- **CPU stall 總秒數**:16.6 s
- **Memory stall 總秒數**:1.0 s
- **Disk stall 總秒數**:0.0 s
- **DPC/ISR 佔 CPU**:1.3%
- **即時工作逾時**:58
- **畫面卡頓**:—
- **磁碟最差裝置延遲 P95**:293 µs

## 電源來源分段(Windows 擴充)

| 來源 | 起點 (s) | 終點 (s) | CPU 平均 % | Delivered Frequency 平均 % 基頻 | 散熱事件 | 最高觀測熱區溫度 |
|---|---:|---:|---:|---:|---:|---:|
| 未知 | 0.00 | 16.79 | 72.3 | 100.3 | 0 | ? |

AC/DC 來源只在觀察到 Kernel-Power 來源事件後標示；熱區溫度是 ACPI 事件樣本，不保證代表 CPU 封裝溫度。

## C-state / Core Parking

- **Core Parking 擷取**:已啟用;ParkCore 0 次、UnparkCore 0 次
- **C-state 說明**:下表是 CPU 從 idle thread 切回工作執行緒時，CSwitch 記錄的 PreviousCState 原始值分布；它代表 idle loop 中最後進入的狀態，不是各 C-state 停留時間，也未映射成 C1/C2 等名稱。
| PreviousCState (raw) | Idle exit 次數 | 佔比 |
|---:|---:|---:|
| 0 | 53,605 | 78.9% |
| 1 | 5,060 | 7.4% |
| 2 | 9,301 | 13.7% |

## Off-CPU Waiting 堆疊分類

- **兜底 Waiting**:171,868 段、累積執行緒等待 22687765.7 ms；等待執行緒恢復執行時的 CSwitch switch-in 堆疊對應 162,677 段。
- **解讀限制**:以等待執行緒下一次 switch-in 的模組堆疊啟發式分類其剛結束的等待；不是函式符號或因果證明。未命中堆疊/模組者保留為「未知」。需以 `--stacks` 擷取。
| 等待類別 | 等待段數 | 累積等待時間 (ms) | 兜底 Waiting 時間占比 | 有分類堆疊 | 主要模組 |
|---|---:|---:|---:|---:|---|
| 未知 | 149,438 | 21379670.5 | 94.2% | 140,247 | — |
| 網路 | 4,039 | 778836.8 | 3.4% | 4,039 | mswsock.dll×3210, ndis.sys×826, afd.sys×1 |
| 輸入/UI | 5,382 | 440469.0 | 1.9% | 5,382 | win32kfull.sys×4606, win32kbase.sys×776 |
| GPU | 7,746 | 71207.4 | 0.3% | 7,746 | dxgmms2.sys×4807, dxgkrnl.sys×2852, d3d11.dll×87 |
| 檔案 | 5,263 | 17582.0 | 0.1% | 5,263 | Ntfs.sys×4809, FLTMGR.SYS×363, CLASSPNP.SYS×53 |

## 問題清單

| # | 嚴重度 | 問題 | 症狀 | 資源 | 信心 |
|---|---|---|---|---|---|
| 1 | 嚴重 | CPU 尖峰:5.2 秒內所有核心忙碌且有執行緒排隊,連帶 1 項影響 | 整體變慢、聲音斷續 | CPU | 高 |
| 2 | 高 | 鎖競爭:(unknown) (4294967295) 等鎖 16920 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 3 | 高 | 鎖競爭:pwsh.exe (27372) 等鎖 1536 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 4 | 高 | 記憶體壓力:分頁停頓 6.2%(峰值 100.0%) | 切換程式或開新程式時卡頓 | 記憶體 | 高 |
| 5 | 中 | 鎖競爭:msedgewebview2.exe (5660) 等鎖 393 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 6 | 中 | 驅動程式 DPC/ISR 過長:最長 1.2 ms(ndis.sys 等 1 個) | 音訊爆音、滑鼠/畫面頓一下 | CPU(中斷層) | 高 |
| 7 | 中 | 音訊引擎延遲:0 次處理逾時、2 次工作超時 | 聲音斷續、爆音 | 音訊引擎(audiodg) | 高 |
| 8 | 低 | 高頻喚醒:Code.exe (11612) 每秒 2363 次 | 耗電、CPU 無法進入深層省電 | CPU(效率) | 高 |

### 1. [嚴重] CPU 尖峰:5.2 秒內所有核心忙碌且有執行緒排隊,連帶 1 項影響

- **分類**:整體變慢、聲音斷續 × CPU × 需求超過核心數(排隊)
- **信心**:高(由 CSwitch 精確計算使用率與可執行佇列)
- **方法**:USE(Utilization + Saturation)
- **摘要**:CPU 壓力(some)平均 99.1%,共 13 個飽和時段合計 5.2 秒。 同時段的 音訊可能斷音/爆音:audiodg.exe 有 58 次週期逾時 已合併到此發現(同一原因,只算一次)。
- **建議**:檢查加害行程是否為預期工作;背景工作可降低優先權或改到閒置時段。
- **加害者**:Code.exe (11612)(5.4 CPU 秒)、Code.exe (21276)(4.7 CPU 秒)、Code.exe (8388)(3.8 CPU 秒)、System (4)(3.8 CPU 秒)、svchost.exe (3600)(3.7 CPU 秒)、chrome.exe (15504)(2.0 次;(來自:音訊可能斷音/爆音:audiodg.exe 有 58 次週期逾時))
- **受害者**:System (4)(15637.6 ms 等 CPU)、Zoom.exe (1480)(11943.7 ms 等 CPU)、Zoom.exe (3104)(5949.8 ms 等 CPU)、LensService.exe (6376)(5440.9 ms 等 CPU)、TouchpointAnalyticsClientService.exe (8128)(4035.1 ms 等 CPU)、audiodg.exe(58.0 次逾時)

證據:

- 擷取時開啟了呼叫堆疊(--stacks):System 行程與本工具的 CPU 含堆疊回溯與事件寫入的追蹤開銷,本工具已從加害者排除。
- 同一尖峰的連帶影響:音訊可能斷音/爆音:audiodg.exe 有 58 次週期逾時
-   audiodg.exe (25464) / TID 27160:週期 20.6 ms,666 次啟動,58 次逾時,喚醒延遲 P99 172 µs
-   0.78s:間隔 79.9 ms,喚醒延遲 14 µs → CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)(System (4));前 3 秒內啟動:chrome.exe;同時段最長 DPC 208 µs(dxgkrnl.sys,CPU 0);CPU 壓力 100.0%
-   0.86s:間隔 50.1 ms,喚醒延遲 13 µs → CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)(System (4));前 3 秒內啟動:chrome.exe;同時段最長 DPC 162 µs(dxgkrnl.sys,CPU 0);CPU 壓力 100.0%
-   0.91s:間隔 50.4 ms,喚醒延遲 18 µs → CPU 飽和(間接:本執行緒未排隊,可能是喚醒者被延誤)(chrome.exe (15504));前 3 秒內啟動:chrome.exe;同時段最長 DPC 176 µs(dxgkrnl.sys,CPU 0);CPU 壓力 100.0%

時段(共 10 個):

- 13.90–15.40 s:CPU 最高:svchost.exe (3600)
- 0.40–1.60 s:CPU 最高:System (4)
- 15.50–16.10 s:CPU 最高:svchost.exe (3600)
- 11.90–12.40 s:CPU 最高:Code.exe (8388)
- 1.90–2.20 s:CPU 最高:Code.exe (11612)
- 8.90–9.20 s:CPU 最高:Code.exe (21276)
- 16.20–16.40 s:CPU 最高:(未知)
- 3.00–3.10 s:CPU 最高:System (4)
- 3.80–3.90 s:CPU 最高:Code.exe (11612)
- 10.70–10.80 s:CPU 最高:Code.exe (8388)

### 2. [高] 鎖競爭:(unknown) (4294967295) 等鎖 16920 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 284039 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:(unknown) (4294967295)(284038.9 ms 等鎖)

### 3. [高] 鎖競爭:pwsh.exe (27372) 等鎖 1536 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 25784 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:pwsh.exe (27372)(25783.5 ms 等鎖)

### 4. [高] 記憶體壓力:分頁停頓 6.2%(峰值 100.0%)

- **分類**:切換程式或開新程式時卡頓 × 記憶體 × 工作集被換出,存取時須從磁碟讀回(hard fault)
- **信心**:高(HardFault 事件 + TSA 分頁等待)
- **方法**:USE(Saturation=分頁停頓)+ TSA
- **摘要**:hard fault 164.8/s,可用記憶體最低 6.8%。
- **建議**:關閉佔用大量記憶體的程式或增加 RAM;確認分頁檔位於 SSD。
- **受害者**:(unknown) (4294967295)(9621.9 ms 分頁等待)、pwsh.exe (27372)(545.6 ms 分頁等待)、ConsoleApp_SystemHealth.exe (26792)(172.0 ms 分頁等待)、copilot-runtime.exe (23304)(117.4 ms 分頁等待)、CrossDeviceResume.exe (13452)(116.6 ms 分頁等待)、System (4)(52.4 ms 分頁等待)

時段(共 3 個):

- 1.10–1.20 s:分頁停頓
- 9.00–9.10 s:分頁停頓
- 16.00–16.79 s:分頁停頓

### 5. [中] 鎖競爭:msedgewebview2.exe (5660) 等鎖 393 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 6605 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:msedgewebview2.exe (5660)(6605.1 ms 等鎖)

### 6. [中] 驅動程式 DPC/ISR 過長:最長 1.2 ms(ndis.sys 等 1 個)

- **分類**:音訊爆音、滑鼠/畫面頓一下 × CPU(中斷層) × 驅動程式在高 IRQL 執行過久,阻擋同核心所有執行緒
- **信心**:高(DPC/ISR 精確時間 + 驅動模組對應)
- **方法**:USE(Saturation=單次執行時間、單核佔比)
- **摘要**:DPC/ISR 共佔 CPU 1.3%;≥ 1 ms 的有 1 次;單核佔比超過 25% 的時段 0 個。
- **建議**:更新列出的驅動程式(Wi-Fi、網卡、儲存、ACPI、GPU 常見);Microsoft 建議 DPC < 100 µs。
- **加害者**:ndis.sys(1.2 ms 最長;總 57 ms,2301 次,≥1 ms 1 次)、tcpip.sys(0.8 ms 最長;總 40 ms,488 次,≥1 ms 0 次)、zapprd.sys(0.7 ms 最長;總 101 ms,3963 次,≥1 ms 0 次)、dxgkrnl.sys(0.5 ms 最長;總 603 ms,9633 次,≥1 ms 0 次)、Wdf01000.sys(0.5 ms 最長;總 241 ms,3650 次,≥1 ms 0 次)、ACPI.sys(0.4 ms 最長;總 5 ms,32 次,≥1 ms 0 次)

### 7. [中] 音訊引擎延遲:0 次處理逾時、2 次工作超時

- **分類**:聲音斷續、爆音 × 音訊引擎(audiodg) × 音訊 Pump 未在裝置週期內完成處理,硬體緩衝區可能欠載
- **信心**:高(Microsoft-Windows-Audio 引擎自身的 Pump 計時/glitch 事件(直接量測,不是推論))
- **方法**:RED(Rate=處理次數、Errors=逾時/glitch、Duration=間隔與工作時間)
- **摘要**:音訊 Pump 正常每 10 ms 處理一次;間隔超過 1.5 個週期 0 次(最長 0 µs),單次處理超過預算 2 次。
- **建議**:對照同時間的「即時逾時」與 DPC/ISR 發現;音訊 Pump 延遲多由 DPC 過長或 CPU 飽和造成。

證據:

- Pump 0x17577DD4670:1564 次、週期 10.0 ms,逾時 0 次,工作 P99 1.8 ms/預算 4.0 ms

### 8. [低] 高頻喚醒:Code.exe (11612) 每秒 2363 次

- **分類**:耗電、CPU 無法進入深層省電 × CPU(效率) × 計時器或忙碌輪詢
- **信心**:高(CSwitch 計數)
- **方法**:Workload Characterization
- **摘要**:這些行程的執行緒每秒被排程上 CPU 的次數極高。
- **建議**:多為效率問題;若同時有音訊/畫面症狀才需優先處理。
- **加害者**:Code.exe (11612)(2362.7 次/秒)

## 資源健康度(USE)

| 資源 | U 使用率 | S 飽和度 | E 錯誤 | 判定 | 備註 |
|---|---|---|---|---|---|
| CPU | 72.3%(峰值 100.0%) | some 99.1%,P95 100.0%;喚醒延遲 P99 546 ms | ?(WHEA 未收集) | ✗ 異常 | some = 至少一個執行緒可執行卻等不到 CPU 的時間比例(Windows 定義,非 Linux PSI) |
| CPU 子指標:DPC/ISR | 1.3%(單核最高 6.1%) | 單核 bin 峰值 10.1%;≥1 ms 的 DPC/ISR 1 次 | — | △ 注意 | CPU 子指標,非獨立資源;最長單次 1.2 ms |
| 記憶體 | 可用最低 6.8% | 分頁停頓 some 6.2%;hard fault 164.8/s | ?(commit 失敗未收集) | ✗ 異常 | Windows hard-fault/paging wait 代理;不是 Linux memory PSI;full 未實作 |
| 磁碟 | 最忙裝置 #0 busy 6.3%(峰值 30.5%) | Disk IO some 0.0%;平均並行度 0.07;最差裝置延遲 P95 293 µs | ?(I/O 錯誤未收集) | ✓ 正常 | 481.4 IOPS;Disk IO some 只計同步 IRP 等待 |
| 網路 | 5.96 Mbps | ? (TCP backlog/drop 未收集) | 重傳 0 次(0.0% 每送出事件)、連線重試 11、失敗 0 | ✓ 正常 | Mbps 是吞吐量,不是鏈路利用率;重傳列為錯誤代理,無鏈路分母 |
| GPU | 3D 0 34.2%(峰值 42.3%) | 排隊 P95 13.1 ms | TDR 0 | ✓ 正常 | — |
| USB [Windows 診斷] | 5 個裝置,9 URB/s | D0 喚醒最長 0 ms | URB 失敗 0、錯誤事件 0、斷線 0 | ✓ 正常 | Windows 診斷擴充,不是 USE 資源;已排除正常的 URB 取消 |
| 裝置(PnP) [Windows 診斷] | 0 個事件 | Watchdog 0、重新列舉 0 | 失敗/意外移除 0 | ✓ 正常 | Windows 診斷擴充,不是 USE 資源;Kernel-PnP |
| Wi-Fi [Windows 診斷] | ? | ? | 中斷/失敗 0 | ✓ 正常 | Windows 診斷擴充,不是 USE 資源;WLAN-AutoConfig |
| 音訊引擎 [Windows 診斷] | 工作 P99 1.8 ms / 預算 4.0 ms | Pump 逾時 0 次 | glitch 0 | ✓ 正常 | Windows 診斷擴充,不是 USE 資源;Microsoft-Windows-Audio |
| 鎖(Windows 擴充) | — | 鎖等待 19633 ms/s;some 98.0% | — | ✗ 異常 | Windows TSA wait-reason 擴充,不是 Linux PSI;核心鎖:KeyedEvent/Resource/PushLock/Mutex |
| CPU 配額 | — | WrCpuRateControl 0 µs | — | ✓ 正常 | Job 物件 CPU 速率限制 |
| CPU 頻率 | 平均 100% 基頻 | 忙碌時 < 60% 的 bin:0 個 | 散熱事件 0 筆;與症狀重疊 0 筆 | ✓ 正常 | — |
| 電源/熱(Windows 擴充) | 忙碌時 Delivered Frequency 平均 96% 基頻 | ? (C-state 喚醒延遲與 Core Parking 未量測) | 熱事件 0 筆;症狀時間窗重疊 0 筆 | ? 未量測 | 證據列;熱事件不是直接的 CPU 封裝溫度,未以此列單獨扣分 |

## 關鍵路徑(RED)

| 路徑 | Rate | Errors | Duration | 判定 | 備註 |
|---|---|---|---|---|---|
| 即時週期:audiodg.exe (25464) / TID 27160 | 40/s(週期 20.6 ms,優先權 16) | 58 次逾時(209.7/活躍分) | 喚醒延遲 P99 172 µs | ✗ 異常 | 音訊引擎/音訊執行緒 |
| 即時週期:audiodg.exe (25464) / TID 27040 | 102/s(週期 10.0 ms,優先權 22) | 0 次逾時(0.0/活躍分) | 喚醒延遲 P99 140 µs | ✓ 正常 | 音訊引擎/音訊執行緒 |
| 即時週期:chrome.exe (21364) / TID 31404 | 100/s(週期 10.0 ms,優先權 26) | 0 次逾時(0.0/活躍分) | 喚醒延遲 P99 103 µs | ✓ 正常 | MMCSS/即時優先權 |
| 執行緒喚醒(優先權 ≥ 13) | 3391/s | 4 次 > 10 ms | P50 23 µs / P99 132 µs | ✓ 正常 | Ready → Running |
| 磁碟 I/O(裝置 #0) | 481.4 IOPS | ? | P50 116 µs / P95 293 µs / P99 478 µs | ✓ 正常 | — |
| WMI 查詢 | 0.5/s | ? | ? | ✓ 正常 | WMI-Activity 11(只有起點) |
| UI 訊息/輸入處理 | 0.00/s(0.0/分) | 0 次延遲事件 | 無延遲樣本 | ✓ 正常 | Win32k UIUnresponsiveness;未收集總輸入/訊息數,Rate 為擷取秒數內的延遲事件數 |
| 音訊引擎 Pump 0x17577DD4670 | 93/s(週期 10.0 ms) | 0 次逾時、2 次超時 | 工作 P99 1.8 ms / 預算 4.0 ms;最長間隔 正常 | △ 注意 | audiodg 的實際處理節拍 |
| USB URB | 9/s | 0 筆失敗(0.0%) | — | ✓ 正常 | 延遲不含 Interrupt 端點(其等待時間取決於裝置何時有資料) |
| TCP 連線建立 | 85.8/分 | 重試 11、失敗 0 | ?(未量測握手時間) | ✓ 正常 | Kernel TcpIp Connect/Reconnect/Fail |

## 行程影響(前 15 名)

| 行程 | 角色 | CPU % | 拖慢別人 ms | 被拖慢 ms | 等 CPU | 分頁 | 磁碟 | 鎖 | 被中斷 | 限速 |
|---|---|---|---|---|---|---|---|---|---|---|
| pwsh.exe (27372) | 受害者 | 2.1 | 1086 | 164680 | 138324 | 546 | 0 | 25784 | 27 | 0 |
| System (4) | 受害者 | 5.9 | 7647 | 43180 | 43005 | 52 | 0 | 0 | 123 | 0 |
| Avecto.IC3.Client.Host.exe (5952) | 受害者 | 0.1 | 116 | 35824 | 35822 | 0 | 0 | 1 | 1 | 0 |
| chrome.exe (19744) | 受害者 | 0.3 | 323 | 33727 | 33686 | 24 | 0 | 10 | 6 | 0 |
| Microsoft.Management.Services.IntuneWindowsAgent.exe (6580) | 受害者 | 0.1 | 100 | 31404 | 31401 | 0 | 0 | 1 | 2 | 0 |
| DefendpointService.exe (5304) | 受害者 | 0.4 | 462 | 24441 | 24424 | 7 | 0 | 6 | 4 | 0 |
| Code.exe (11612) | 加害者 | 11.9 | 17818 | 1707 | 1183 | 7 | 0 | 249 | 268 | 0 |
| pwsh.exe (21708) | 受害者 | 0.0 | 23 | 19477 | 19476 | 0 | 0 | 0 | 1 | 0 |
| LegacyHost.exe (19872) | 受害者 | 0.0 | 38 | 18947 | 18946 | 0 | 0 | 1 | 0 | 0 |
| Code.exe (21276) | 加害者 | 9.3 | 17078 | 3469 | 3213 | 17 | 0 | 6 | 233 | 0 |
| TouchpointAnalyticsClientService.exe (8128) | 受害者 | 0.6 | 818 | 17995 | 17942 | 44 | 0 | 0 | 9 | 0 |
| ZSATunnel.exe (14096) | 受害者 | 0.7 | 1067 | 17318 | 17190 | 14 | 0 | 1 | 112 | 0 |
| svchost.exe (5688) | 受害者 | 0.2 | 204 | 16988 | 16977 | 1 | 0 | 8 | 2 | 0 |
| svchost.exe (6720) | 受害者 | 0.0 | 0 | 15726 | 15726 | 0 | 0 | 0 | 0 | 0 |
| node.exe (20808) | 受害者 | 0.0 | 0 | 15335 | 15335 | 0 | 0 | 0 | 0 | 0 |

## 驅動程式 DPC/ISR(前 10 名)

| 模組 | DPC ms | ISR ms | 次數 | 最長 µs | ≥1 ms 次數 | 單核最高 % |
|---|---|---|---|---|---|---|
| dxgkrnl.sys | 362.1 | 240.8 | 9,633 | 494.5 | 0 | 3.59 |
| storport.sys | 333.3 | 31.8 | 16,258 | 261.3 | 0 | 0.37 |
| Wdf01000.sys | 178.3 | 62.5 | 3,650 | 493.5 | 0 | 1.27 |
| ntoskrnl.exe | 220.9 | 0.0 | 9,125 | 330.6 | 0 | 0.23 |
| zapprd.sys | 100.9 | 0.0 | 3,963 | 681.2 | 0 | 0.17 |
| afd.sys | 59.8 | 0.0 | 2,750 | 143.2 | 0 | 0.20 |
| ndis.sys | 50.0 | 6.9 | 2,301 | 1234.4 | 1 | 0.33 |
| stornvme.sys | 47.9 | 0.0 | 8,122 | 69.5 | 0 | 0.05 |
| tcpip.sys | 40.1 | 0.0 | 488 | 846.7 | 0 | 0.21 |
| ACPI.sys | 2.3 | 2.4 | 32 | 357.4 | 0 | 0.03 |

## 已排除

- **即時週期:audiodg.exe (25464) / TID 27040**:週期 10.0 ms,無逾時
- **即時週期:chrome.exe (21364) / TID 31404**:週期 10.0 ms,無逾時
- **排程延遲**:高優先權喚醒延遲 P99 132 µs
- **磁碟**:最差裝置延遲 P95 293 µs,481.4 IOPS
- **GPU**:3D 0 34.2%,排隊 P95 13.1 ms
- **GPU 穩定性**:沒有 TDR(GPU 逾時重設)
- **USB**:5 個裝置,9 URB/s,失敗 0 筆,無斷線
- **網路連線**:TCP 重傳 0 次(0.0% 每送出事件),連線 24 次、重試 11 次
- **Wi-Fi**:provider 已啟用且期間沒有連線變化
- **裝置(PnP)**:provider 已啟用且期間沒有裝置變化
- **UI 訊息/輸入延遲**:擷取期間沒有 Win32k 延遲事件
- **CPU 頻率/散熱**:忙碌時未見明顯降頻
- **程式啟動衝擊**:4 個程式啟動,啟動後 3 秒內沒有伴隨卡頓或逾時
- **WMI**:0.5 次/秒

## 未涵蓋

- **AC/DC 電源來源**:缺 未觀察到 Kernel-Power 105;目前來源未知;WithSystemPowerMonitoring()
- **C-state 停留與深 C-state 喚醒**:缺 已列出 CSwitch idle-exit PreviousCState 原始值分布；尚無各 C-state residency 或按 state 分組的 Ready-to-Running 延遲;Kernel-Processor-Power idle accounting/rundown 欄位需另行驗證；PreviousCState 只表示 idle loop 中最後進入的狀態
- **CPU Core Parking**:缺 已啟用事件來源，但本次 trace 未觀察到 ParkCore/UnparkCore 轉換;延長追蹤並在低負載/電池狀態觀察
- **Memory/Disk full PSI**:缺 全執行緒同時停頓定義;尚未實作;目前只提供 some 與 stall 總秒數
- **網路 loopback 分離**:缺 TcpIp 位址資訊;尚未實作位址分層,loopback 不應納入對外 Mbps
- **Off-CPU Stack 分類**:缺 目前只依模組名稱啟發式分類；未解析函式符號，分類須以 Unknown 及模組證據解讀;報告端 PDB 符號解析與已知場景驗證尚未完成
- **IOCP/ALPC/FileIO 深度事件**:缺 IOQueue/ALPC/FileIO;尚未支援專屬配對與佇列等待
- **Baseline diff**:缺 兩份 report.json;尚未支援 --baseline
- **門檻校準場景**:缺 已知負載 ETL;尚未完成實機校準場景
- **面向子分數**:缺 畫面/記憶體/處理器公式;尚未定案,目前只顯示整體分數
- **儲存/網卡硬體錯誤**:缺 WHEA、Storport 重設、NDIS;尚未支援

## Provider 欄位驗證

事件為零可能只是測試期間未觸發；需同時檢查欄位解碼數，不能單靠事件數判定 provider 正常。

| Provider／來源 | 狀態 | 事件數 | 有效 payload 樣本 | 詳情 |
|---|---|---:|---:|---|
| Kernel CSwitch/ReadyThread | 有 payload 樣本 | 554,332 | 554,332 | CSwitch 363148; ReadyThread 191184 |
| Kernel DPC/ISR | 有 payload 樣本 | 56,591 | 56,591 | valid interval 56591; invalid 0 |
| Kernel DiskIO | 有 payload 樣本 | 8,082 | 8,082 | synchronous IRP 0 |
| Kernel TcpIp | 有 payload 樣本 | 3,737 | 3,733 | transfer 3637; control 100 |
| Kernel Memory / HardFault | 有 payload 樣本 | 2,798 | 2,798 | MemInfo 31; HardFault 2767 |
| Kernel FileIO | 有 payload 樣本 | 112,538 | 112,538 | FileName 32930; FileObject 71906; IRP 0; opcodes 32,35,36,64,65,66,67,68,69,70,71,72,73,74,75,76,77,79,80 |
| Kernel ALPC | 有 payload 樣本 | 12,613 | 12,613 | opcodes 33,34,35,36,37; decoded fields 12885 |
| Kernel SystemCall | 有 payload 樣本 | 3,084,919 | 3,084,919 | opcodes 51,52; decoded fields 3084919 |
| Kernel Profile/Stack | 有 payload 樣本 | 779,207 | 779,207 | Profile 0; Stack 779207; exact stack keys: switch-out 65, switch-in 488479, ReadyThread 0 |
| DxgKrnl GPU | 有 payload 樣本 | 7,589 | 7,589 | DMA 3791; engine 3798; TDR events 0 |
| USB stack | 有 payload 樣本 | 153 | 151 | devices 7; transfers 146; errors 0 |
| Kernel-PnP | 已啟用、期間未觸發 | 0 | 0 | event IDs  |
| WLAN-AutoConfig | 已啟用、期間未觸發 | 0 | 0 | event IDs  |
| Microsoft-Windows-Audio | 有 payload 樣本 | 3,128 | 3,128 | event IDs 135,140 |
| Win32k UI | 已啟用、期間未觸發 | 0 | 0 | DelayTimeMs 0 |
| WMI Activity | 有 payload 樣本 | 8 | 8 | operations 3 |
| CPU Power/Frequency/Thermal | 有 payload 樣本 | 4,195 | 4,195 | frequency 4191; power/thermal 4 |
| Processor-Power idle/core parking | 有 payload 樣本 | 34 | 34 | ParkCore/SoftParked 0; UnparkCore/SoftUnparked 0; event IDs 19,44,51,67,68,72 |

