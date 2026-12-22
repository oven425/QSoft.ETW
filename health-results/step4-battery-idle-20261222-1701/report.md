# 系統健檢報告

## 執行資訊

| 項目 | 值 |
|---|---|
| 執行時間 | 2026-12-22 17:01:21 |
| 模式 | 擷取並分析 |
| 指令 | `SystemHealth --focus cpu --seconds 180 --output health-results\step4-battery-idle-20261222-1701` |
| 機器 | HP-5CG2162MT7(Microsoft Windows NT 10.0.26200.0) |
| 工具版本 | 1.0.0.0 |
| 擷取設定 | 180 秒,stack 關 |
| 擷取來源 | Kernel: Process, Thread, ImageLoad, CSwitch, Dispatcher, DPC, Interrupt；CPU frequency/power/thermal, C-state exit and core parking |
| Trace | `C:\Users\HsBe954\source\repos\QSoft.ETW\health-results\step4-battery-idle-20261222-1701\capture.etl`(314.2 MB) |
| Trace 開始 / 長度 | 2026-12-22 17:01:23 / 184.4 秒 |
| 環境 | 8 核心、15.7 GB、447 個行程 |
| 遺失 | 事件 0、緩衝區 0 |
| 耗時 | 讀取 19.0 秒、分析 21.6 秒 |
| 事件數 | CSwitch 3,267,733、ReadyThread 1,770,041、DPC/ISR 342,292、Disk 0、HardFault 0、Stack 0、Profile 0、FileIO 0、ALPC 0、SystemCall 0、USB URB 0、TCP 連線/重傳 0、PnP 0、WLAN 0、Audio 0、GPU TDR 0、Win32k UI 0 |

## 總覽

- **健康分數**:6(100 減去各發現的嚴重度權重(嚴重 25/高 15/中 7/低 2);已合併因果鏈只計最高嚴重度)
- **發現**:8 項(嚴重 0、高 6、中 0、低 2)
- **CPU 平均使用率**:52.9%
- **CPU 壓力 (some)**:100.0%
- **CPU some 滾動 10s**:99.3%
- **CPU stall 總秒數**:184.4 s
- **Memory stall 總秒數**:0.7 s
- **Disk stall 總秒數**:0.0 s
- **DPC/ISR 佔 CPU**:0.8%
- **即時工作逾時**:—
- **畫面卡頓**:—
- **磁碟最差裝置延遲 P95**:—

## 電源來源分段(Windows 擴充)

| 來源 | 起點 (s) | 終點 (s) | CPU 平均 % | Delivered Frequency 平均 % 基頻 | 散熱事件 | 最高觀測熱區溫度 |
|---|---:|---:|---:|---:|---:|---:|
| 未知 | 0.00 | 184.43 | 52.9 | 83.6 | 0 | ? |

AC/DC 來源只在觀察到 Kernel-Power 來源事件後標示；熱區溫度是 ACPI 事件樣本，不保證代表 CPU 封裝溫度。

## C-state / Core Parking

- **Core Parking 擷取**:已啟用;ParkCore 516 次、UnparkCore 516 次
- **C-state 說明**:下表是 CPU 從 idle thread 切回工作執行緒時，CSwitch 記錄的 PreviousCState 原始值分布；它代表 idle loop 中最後進入的狀態，不是各 C-state 停留時間，也未映射成 C1/C2 等名稱。
| PreviousCState (raw) | Idle exit 次數 | 佔比 |
|---:|---:|---:|
| 0 | 468,090 | 57.7% |
| 1 | 109,806 | 13.5% |
| 2 | 234,042 | 28.8% |

## 問題清單

| # | 嚴重度 | 問題 | 症狀 | 資源 | 信心 |
|---|---|---|---|---|---|
| 1 | 高 | 鎖競爭:(unknown) (4294967295) 等鎖 34438 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 2 | 高 | 鎖競爭:Code.exe (25968) 等鎖 3123 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 3 | 高 | 鎖競爭:conhost.exe (30432) 等鎖 1725 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 4 | 高 | CPU 飽和:20.5 秒內所有核心忙碌且有執行緒排隊 | 整體變慢、操作延遲 | CPU | 高 |
| 5 | 高 | 驅動程式 DPC/ISR 過長:最長 2.2 ms(ntoskrnl.exe 等 4 個) | 音訊爆音、滑鼠/畫面頓一下 | CPU(中斷層) | 高 |
| 6 | 高 | 記憶體壓力:分頁停頓 0.4%(峰值 100.0%) | 切換程式或開新程式時卡頓 | 記憶體 | 中 |
| 7 | 低 | 核心閒置時仍延遲喚醒:37 次 ≥ 2 ms | 偶發反應延遲、音訊/輸入不穩 | CPU 電源管理 | 中 |
| 8 | 低 | 高頻喚醒:Code.exe (11612) 每秒 2287 次 | 耗電、CPU 無法進入深層省電 | CPU(效率) | 高 |

### 1. [高] 鎖競爭:(unknown) (4294967295) 等鎖 34438 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 6351244 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:(unknown) (4294967295)(6351243.7 ms 等鎖)

### 2. [高] 鎖競爭:Code.exe (25968) 等鎖 3123 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 575933 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:Code.exe (25968)(575933.0 ms 等鎖)

### 3. [高] 鎖競爭:conhost.exe (30432) 等鎖 1725 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 318207 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:conhost.exe (30432)(318206.7 ms 等鎖)

### 4. [高] CPU 飽和:20.5 秒內所有核心忙碌且有執行緒排隊

- **分類**:整體變慢、操作延遲 × CPU × 需求超過核心數(排隊)
- **信心**:高(由 CSwitch 精確計算使用率與可執行佇列)
- **方法**:USE(Utilization + Saturation)
- **摘要**:CPU 壓力(some)平均 100.0%,共 58 個飽和時段合計 20.5 秒。
- **建議**:檢查加害行程是否為預期工作;背景工作可降低優先權或改到閒置時段。
- **加害者**:Code.exe (21276)(25.8 CPU 秒)、Code.exe (11612)(18.7 CPU 秒)、svchost.exe (3600)(17.6 CPU 秒)、System (4)(12.5 CPU 秒)、WmiPrvSE.exe (4472)(9.4 CPU 秒)
- **受害者**:System (4)(69881.6 ms 等 CPU)、Zoom.exe (1480)(42909.2 ms 等 CPU)、Zoom.exe (3104)(26922.2 ms 等 CPU)、LensService.exe (6376)(23680.6 ms 等 CPU)、svchost.exe (3600)(15137.6 ms 等 CPU)

時段(共 10 個):

- 34.40–38.40 s:CPU 最高:svchost.exe (3600)
- 0.30–2.40 s:CPU 最高:System (4)
- 6.80–8.00 s:CPU 最高:Code.exe (25968)
- 83.40–84.40 s:CPU 最高:System (4)
- 32.50–33.30 s:CPU 最高:services.exe (1272)
- 94.90–95.70 s:CPU 最高:svchost.exe (3600)
- 11.70–12.40 s:CPU 最高:svchost.exe (3600)
- 19.80–20.40 s:CPU 最高:Code.exe (21276)
- 29.30–29.90 s:CPU 最高:Code.exe (21276)
- 145.20–145.80 s:CPU 最高:System (4)

### 5. [高] 驅動程式 DPC/ISR 過長:最長 2.2 ms(ntoskrnl.exe 等 4 個)

- **分類**:音訊爆音、滑鼠/畫面頓一下 × CPU(中斷層) × 驅動程式在高 IRQL 執行過久,阻擋同核心所有執行緒
- **信心**:高(DPC/ISR 精確時間 + 驅動模組對應)
- **方法**:USE(Saturation=單次執行時間、單核佔比)
- **摘要**:DPC/ISR 共佔 CPU 0.8%;≥ 1 ms 的有 24 次;單核佔比超過 25% 的時段 4 個。
- **建議**:更新列出的驅動程式(Wi-Fi、網卡、儲存、ACPI、GPU 常見);Microsoft 建議 DPC < 100 µs。
- **加害者**:ndis.sys(2.2 ms 最長;總 249 ms,16515 次,≥1 ms 11 次)、ACPI.sys(1.8 ms 最長;總 251 ms,1766 次,≥1 ms 3 次)、ntoskrnl.exe(1.3 ms 最長;總 2094 ms,87340 次,≥1 ms 8 次)、tcpip.sys(1.2 ms 最長;總 255 ms,5212 次,≥1 ms 2 次)、zapprd.sys(0.9 ms 最長;總 439 ms,12782 次,≥1 ms 0 次)、dxgkrnl.sys(0.6 ms 最長;總 8077 ms,134045 次,≥1 ms 0 次)

時段(共 4 個):

- 4.90–5.00 s:單核 DPC/ISR 29.3%
- 113.70–113.80 s:單核 DPC/ISR 26.5%
- 117.70–117.80 s:單核 DPC/ISR 29.1%
- 145.90–146.00 s:單核 DPC/ISR 27.1%

### 6. [高] 記憶體壓力:分頁停頓 0.4%(峰值 100.0%)

- **分類**:切換程式或開新程式時卡頓 × 記憶體 × 工作集被換出,存取時須從磁碟讀回(hard fault)
- **信心**:中(只有 wait reason,沒有 hard fault 事件)
- **方法**:USE(Saturation=分頁停頓)+ TSA
- **摘要**:hard fault 0.0/s。
- **建議**:關閉佔用大量記憶體的程式或增加 RAM;確認分頁檔位於 SSD。
- **受害者**:(unknown) (4294967295)(718.1 ms 分頁等待)、svchost.exe (644)(81.3 ms 分頁等待)、LRS.PersonalPrint.Service.exe (8512)(71.9 ms 分頁等待)、LRS.PersonalPrint.Service.exe (6296)(62.1 ms 分頁等待)、TouchpointAnalyticsClientService.exe (8128)(34.6 ms 分頁等待)、copilot-runtime.exe (23304)(22.3 ms 分頁等待)

時段(共 4 個):

- 29.50–29.60 s:分頁停頓
- 35.60–35.70 s:分頁停頓
- 36.50–36.60 s:分頁停頓
- 184.10–184.40 s:分頁停頓

### 7. [低] 核心閒置時仍延遲喚醒:37 次 ≥ 2 ms

- **分類**:偶發反應延遲、音訊/輸入不穩 × CPU 電源管理 × 深層 C-state 退出或核心停駐(core parking)
- **信心**:中(TSA 顯示目標核心原本閒置;C-state 本身未直接量測)
- **方法**:TSA(Runnable 拆解)
- **摘要**:執行緒被喚醒後等了 ≥ 2 ms 才執行,但當時接手的核心是閒置的,共 37 次(最長 49.6 ms)。
- **建議**:切換到「最佳效能」電源模式比較;檢查 BIOS C-state 與電源計畫的核心停駐設定。
- **受害者**:System (4)(12.0 次)、LensService.exe (6376)(4.0 次)、Zoom.exe (1480)(4.0 次)、ZSATrayManager.exe (5716)(2.0 次)、ZDPService.exe (14892)(2.0 次)

### 8. [低] 高頻喚醒:Code.exe (11612) 每秒 2287 次

- **分類**:耗電、CPU 無法進入深層省電 × CPU(效率) × 計時器或忙碌輪詢
- **信心**:高(CSwitch 計數)
- **方法**:Workload Characterization
- **摘要**:這些行程的執行緒每秒被排程上 CPU 的次數極高。
- **建議**:多為效率問題;若同時有音訊/畫面症狀才需優先處理。
- **加害者**:Code.exe (11612)(2287.0 次/秒)

## 資源健康度(USE)

| 資源 | U 使用率 | S 飽和度 | E 錯誤 | 判定 | 備註 |
|---|---|---|---|---|---|
| CPU | 52.9%(峰值 100.0%) | some 100.0%,P95 100.0%;喚醒延遲 P99 3.5 ms | ?(WHEA 未收集) | ✗ 異常 | some = 至少一個執行緒可執行卻等不到 CPU 的時間比例(Windows 定義,非 Linux PSI) |
| CPU 子指標:DPC/ISR | 0.8%(單核最高 5.0%) | 單核 bin 峰值 29.3%;≥1 ms 的 DPC/ISR 24 次 | — | ✗ 異常 | CPU 子指標,非獨立資源;最長單次 2.2 ms |
| 記憶體 | ? | 分頁停頓 some 0.4%;hard fault 0.0/s | ?(commit 失敗未收集) | △ 注意 | Windows hard-fault/paging wait 代理;不是 Linux memory PSI;full 未實作 |
| 磁碟 | ? | ? | ? | ? 未量測 | 需 DISK_IO 旗標 |
| 網路 | ? | ? | ? | ? 未量測 | 需 NETWORK_TCPIP 旗標 |
| GPU | ? | ? | ? | ? 未量測 | 需 WithGpuMonitoring() |
| 裝置(PnP) [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;Kernel-PnP |
| Wi-Fi [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;WLAN-AutoConfig |
| 鎖(Windows 擴充) | — | 鎖等待 80153 ms/s;some 99.9% | — | ✗ 異常 | Windows TSA wait-reason 擴充,不是 Linux PSI;核心鎖:KeyedEvent/Resource/PushLock/Mutex |
| CPU 配額 | — | WrCpuRateControl 0 µs | — | ✓ 正常 | Job 物件 CPU 速率限制 |
| CPU 頻率 | 平均 84% 基頻 | 忙碌時 < 60% 的 bin:19 個 | 散熱事件 0 筆;與症狀重疊 0 筆 | △ 注意 | — |
| 電源/熱(Windows 擴充) | 忙碌時 Delivered Frequency 平均 88% 基頻 | ? (C-state 喚醒延遲與 Core Parking 未量測) | 熱事件 0 筆;症狀時間窗重疊 0 筆 | ? 未量測 | 證據列;熱事件不是直接的 CPU 封裝溫度,未以此列單獨扣分 |

## 關鍵路徑(RED)

| 路徑 | Rate | Errors | Duration | 判定 | 備註 |
|---|---|---|---|---|---|
| 執行緒喚醒(優先權 ≥ 13) | 1973/s | 2 次 > 10 ms | P50 16 µs / P99 152 µs | ✓ 正常 | Ready → Running |

## 行程影響(前 15 名)

| 行程 | 角色 | CPU % | 拖慢別人 ms | 被拖慢 ms | 等 CPU | 分頁 | 磁碟 | 鎖 | 被中斷 | 限速 |
|---|---|---|---|---|---|---|---|---|---|---|
| Code.exe (25968) | 受害者 | 1.0 | 18557 | 3751989 | 3175940 | 0 | 0 | 575933 | 115 | 0 |
| mgssecsvc.exe (6276) | 受害者 | 0.4 | 2015 | 3409937 | 3409897 | 0 | 0 | 3 | 38 | 0 |
| System (4) | 受害者 | 3.3 | 24402 | 3178645 | 3178205 | 0 | 0 | 0 | 440 | 0 |
| ZSATray.exe (14156) | 受害者 | 0.1 | 670 | 2970924 | 2970903 | 0 | 0 | 3 | 18 | 0 |
| Microsoft.Management.Services.IntuneWindowsAgent.exe (6580) | 受害者 | 0.1 | 641 | 2809538 | 2809523 | 0 | 0 | 0 | 14 | 0 |
| DefendpointService.exe (5304) | 受害者 | 0.8 | 6259 | 2643239 | 2360801 | 0 | 0 | 282368 | 70 | 0 |
| chrome.exe (25676) | 受害者 | 0.0 | 3 | 2302664 | 2302664 | 0 | 0 | 0 | 0 | 0 |
| Avecto.IC3.Client.Host.exe (5952) | 受害者 | 0.6 | 1563 | 1931509 | 1931432 | 17 | 0 | 0 | 60 | 0 |
| copilot-runtime.exe (23304) | 受害者 | 0.5 | 4761 | 1801435 | 1801361 | 22 | 0 | 4 | 47 | 0 |
| PerfWatson2.exe (20648) | 受害者 | 0.1 | 233 | 1761947 | 1761938 | 0 | 0 | 0 | 8 | 0 |
| TouchpointAnalyticsClientService.exe (8128) | 受害者 | 0.6 | 2179 | 1751645 | 1601443 | 35 | 0 | 150097 | 71 | 0 |
| chrome.exe (5092) | 受害者 | 0.0 | 159 | 1607116 | 1607113 | 0 | 0 | 1 | 1 | 0 |
| LegacyHost.exe (19872) | 受害者 | 0.0 | 158 | 1331509 | 1331499 | 0 | 0 | 7 | 4 | 0 |
| PerfWatson2.exe (7768) | 受害者 | 0.0 | 246 | 1308214 | 1308209 | 0 | 0 | 0 | 5 | 0 |
| chrome.exe (29532) | 受害者 | 0.0 | 9 | 1242121 | 931600 | 0 | 0 | 310521 | 0 | 0 |

## 驅動程式 DPC/ISR(前 10 名)

| 模組 | DPC ms | ISR ms | 次數 | 最長 µs | ≥1 ms 次數 | 單核最高 % |
|---|---|---|---|---|---|---|
| dxgkrnl.sys | 4393.6 | 3683.7 | 134,045 | 563.0 | 0 | 4.32 |
| ntoskrnl.exe | 2093.5 | 0.0 | 87,340 | 1287.2 | 8 | 0.19 |
| storport.sys | 393.9 | 63.7 | 34,080 | 268.7 | 0 | 0.05 |
| zapprd.sys | 439.3 | 0.0 | 12,782 | 945.5 | 0 | 0.07 |
| afd.sys | 347.3 | 0.0 | 31,073 | 261.1 | 0 | 0.10 |
| tcpip.sys | 254.7 | 0.0 | 5,212 | 1211.7 | 2 | 0.12 |
| ACPI.sys | 147.6 | 103.1 | 1,766 | 1786.7 | 3 | 0.14 |
| ndis.sys | 181.1 | 67.5 | 16,515 | 2235.2 | 11 | 0.13 |
| stornvme.sys | 95.4 | 0.0 | 17,260 | 128.8 | 0 | 0.01 |
| dxgmms2.sys | 10.6 | 0.0 | 1,192 | 108.3 | 0 | 0.00 |

## 已排除

- **即時週期工作**:未偵測到週期性即時執行緒(沒有播放音訊或 MMCSS 工作)
- **GPU 穩定性**:沒有 TDR(GPU 逾時重設)
- **CPU 頻率/散熱**:忙碌時未見明顯降頻
- **程式啟動衝擊**:53 個程式啟動,啟動後 3 秒內沒有伴隨卡頓或逾時

## 未涵蓋

- **記憶體飽和(hard fault)**:缺 PageFault HardFault;EVENT_TRACE_FLAG_MEMORY_HARD_FAULTS
- **記憶體使用率**:缺 Kernel-Memory MemInfo;WithProvider(KernelMemoryProviderGuid, KernelMemoryMemInfoKeyword)
- **磁碟 USE/RED**:缺 DiskIo;EVENT_TRACE_FLAG_DISK_IO
- **網路**:缺 TcpIp/UdpIp;EVENT_TRACE_FLAG_NETWORK_TCPIP
- **GPU 與畫面 Present**:缺 DxgKrnl;WithGpuMonitoring()
- **AC/DC 電源來源**:缺 未觀察到 Kernel-Power 105;目前來源未知;WithSystemPowerMonitoring()
- **C-state 停留與深 C-state 喚醒**:缺 已列出 CSwitch idle-exit PreviousCState 原始值分布；尚無各 C-state residency 或按 state 分組的 Ready-to-Running 延遲;Kernel-Processor-Power idle accounting/rundown 欄位需另行驗證；PreviousCState 只表示 idle loop 中最後進入的狀態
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
| Kernel CSwitch/ReadyThread | 有 payload 樣本 | 5,037,774 | 5,037,774 | CSwitch 3267733; ReadyThread 1770041 |
| Kernel DPC/ISR | 有 payload 樣本 | 342,292 | 342,292 | valid interval 342292; invalid 0 |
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
| CPU Power/Frequency/Thermal | 有 payload 樣本 | 48,760 | 48,760 | frequency 48758; power/thermal 2 |
| Processor-Power idle/core parking | 有 payload 樣本 | 1,066 | 1,066 | ParkCore/SoftParked 516; UnparkCore/SoftUnparked 516; event IDs 14,15,19,44,51,67,68,72 |

