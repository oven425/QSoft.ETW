# 系統健檢報告

## 執行資訊

| 項目 | 值 |
|---|---|
| 執行時間 | 2026-12-22 16:53:49 |
| 模式 | 擷取並分析 |
| 指令 | `SystemHealth --focus cpu --seconds 180 --output health-results\step4-ac-idle-retest-20261222-1650` |
| 機器 | HP-5CG2162MT7(Microsoft Windows NT 10.0.26200.0) |
| 工具版本 | 1.0.0.0 |
| 擷取設定 | 180 秒,stack 關 |
| 擷取來源 | Kernel: Process, Thread, ImageLoad, CSwitch, Dispatcher, DPC, Interrupt；CPU frequency/power/thermal, C-state exit and core parking |
| Trace | `C:\Users\HsBe954\source\repos\QSoft.ETW\health-results\step4-ac-idle-retest-20261222-1650\capture.etl`(275.1 MB) |
| Trace 開始 / 長度 | 2026-12-22 16:53:50 / 182.5 秒 |
| 環境 | 8 核心、15.7 GB、413 個行程 |
| 遺失 | 事件 0、緩衝區 0 |
| 耗時 | 讀取 10.8 秒、分析 5.2 秒 |
| 事件數 | CSwitch 2,436,373、ReadyThread 1,380,389、DPC/ISR 332,923、Disk 0、HardFault 0、Stack 0、Profile 0、FileIO 0、ALPC 0、SystemCall 0、USB URB 0、TCP 連線/重傳 0、PnP 0、WLAN 0、Audio 0、GPU TDR 0、Win32k UI 0 |

## 總覽

- **健康分數**:25(100 減去各發現的嚴重度權重(嚴重 25/高 15/中 7/低 2);已合併因果鏈只計最高嚴重度)
- **發現**:5 項(嚴重 0、高 5、中 0、低 0)
- **CPU 平均使用率**:25.8%
- **CPU 壓力 (some)**:99.9%
- **CPU some 滾動 10s**:99.9%
- **CPU stall 總秒數**:182.4 s
- **Memory stall 總秒數**:0.5 s
- **Disk stall 總秒數**:0.0 s
- **DPC/ISR 佔 CPU**:0.4%
- **即時工作逾時**:0
- **畫面卡頓**:—
- **磁碟最差裝置延遲 P95**:—

## 電源來源分段(Windows 擴充)

| 來源 | 起點 (s) | 終點 (s) | CPU 平均 % | Delivered Frequency 平均 % 基頻 | 散熱事件 | 最高觀測熱區溫度 |
|---|---:|---:|---:|---:|---:|---:|
| 未知 | 0.00 | 182.49 | 25.8 | 105.5 | 0 | ? |

AC/DC 來源只在觀察到 Kernel-Power 來源事件後標示；熱區溫度是 ACPI 事件樣本，不保證代表 CPU 封裝溫度。

## C-state / Core Parking

- **Core Parking 擷取**:已啟用;ParkCore 0 次、UnparkCore 0 次
- **C-state 說明**:下表是 CPU 從 idle thread 切回工作執行緒時，CSwitch 記錄的 PreviousCState 原始值分布；它代表 idle loop 中最後進入的狀態，不是各 C-state 停留時間，也未映射成 C1/C2 等名稱。
| PreviousCState (raw) | Idle exit 次數 | 佔比 |
|---:|---:|---:|
| 0 | 84,009 | 14.9% |
| 1 | 54,407 | 9.7% |
| 2 | 424,850 | 75.4% |

## 問題清單

| # | 嚴重度 | 問題 | 症狀 | 資源 | 信心 |
|---|---|---|---|---|---|
| 1 | 高 | 鎖競爭:(unknown) (4294967295) 等鎖 33023 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 2 | 高 | 鎖競爭:sppsvc.exe (17488) 等鎖 4451 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 3 | 高 | 鎖競爭:chrome.exe (16372) 等鎖 2709 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 4 | 高 | CPU 飽和:1.5 秒內所有核心忙碌且有執行緒排隊 | 整體變慢、操作延遲 | CPU | 高 |
| 5 | 高 | 記憶體壓力:分頁停頓 0.3%(峰值 63.8%) | 切換程式或開新程式時卡頓 | 記憶體 | 中 |

### 1. [高] 鎖競爭:(unknown) (4294967295) 等鎖 33023 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 6026447 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:(unknown) (4294967295)(6026446.5 ms 等鎖)

### 2. [高] 鎖競爭:sppsvc.exe (17488) 等鎖 4451 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 812222 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:sppsvc.exe (17488)(812222.1 ms 等鎖)

### 3. [高] 鎖競爭:chrome.exe (16372) 等鎖 2709 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 494433 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:chrome.exe (16372)(494433.1 ms 等鎖)

### 4. [高] CPU 飽和:1.5 秒內所有核心忙碌且有執行緒排隊

- **分類**:整體變慢、操作延遲 × CPU × 需求超過核心數(排隊)
- **信心**:高(由 CSwitch 精確計算使用率與可執行佇列)
- **方法**:USE(Utilization + Saturation)
- **摘要**:CPU 壓力(some)平均 99.9%,共 7 個飽和時段合計 1.5 秒。
- **建議**:檢查加害行程是否為預期工作;背景工作可降低優先權或改到閒置時段。
- **加害者**:msedgewebview2.exe (28632)(6.1 CPU 秒)、svchost.exe (3600)(1.3 CPU 秒)、System (4)(0.8 CPU 秒)、Code.exe (11612)(0.4 CPU 秒)、WmiPrvSE.exe (4472)(0.4 CPU 秒)
- **受害者**:Zoom.exe (1480)(11854.3 ms 等 CPU)、System (4)(10227.9 ms 等 CPU)、LensService.exe (6376)(10169.3 ms 等 CPU)、Zoom.exe (3104)(7194.7 ms 等 CPU)、Code.exe (8388)(3436.7 ms 等 CPU)

時段(共 7 個):

- 61.90–62.50 s:CPU 最高:msedgewebview2.exe (28632)
- 1.20–1.50 s:CPU 最高:svchost.exe (3600)
- 61.60–61.80 s:CPU 最高:msedgewebview2.exe (28632)
- 51.10–51.20 s:CPU 最高:services.exe (1272)
- 61.40–61.50 s:CPU 最高:msedgewebview2.exe (28632)
- 62.60–62.70 s:CPU 最高:msedgewebview2.exe (28632)
- 62.80–62.90 s:CPU 最高:msedgewebview2.exe (28632)

### 5. [高] 記憶體壓力:分頁停頓 0.3%(峰值 63.8%)

- **分類**:切換程式或開新程式時卡頓 × 記憶體 × 工作集被換出,存取時須從磁碟讀回(hard fault)
- **信心**:中(只有 wait reason,沒有 hard fault 事件)
- **方法**:USE(Saturation=分頁停頓)+ TSA
- **摘要**:hard fault 0.0/s。
- **建議**:關閉佔用大量記憶體的程式或增加 RAM;確認分頁檔位於 SSD。
- **受害者**:msedgewebview2.exe (28632)(405.9 ms 分頁等待)、(unknown) (4294967295)(63.8 ms 分頁等待)、ms-teams.exe (26716)(34.1 ms 分頁等待)、MemCompression (3576)(26.3 ms 分頁等待)、devenv.exe (6052)(24.9 ms 分頁等待)、msedgewebview2.exe (14940)(12.8 ms 分頁等待)

時段(共 3 個):

- 61.30–61.40 s:分頁停頓
- 61.80–62.10 s:分頁停頓
- 182.40–182.49 s:分頁停頓

## 資源健康度(USE)

| 資源 | U 使用率 | S 飽和度 | E 錯誤 | 判定 | 備註 |
|---|---|---|---|---|---|
| CPU | 25.8%(峰值 100.0%) | some 99.9%,P95 100.0%;喚醒延遲 P99 1.0 ms | ?(WHEA 未收集) | ✗ 異常 | some = 至少一個執行緒可執行卻等不到 CPU 的時間比例(Windows 定義,非 Linux PSI) |
| CPU 子指標:DPC/ISR | 0.4%(單核最高 2.7%) | 單核 bin 峰值 10.7%;≥1 ms 的 DPC/ISR 0 次 | — | △ 注意 | CPU 子指標,非獨立資源;最長單次 833 µs |
| 記憶體 | ? | 分頁停頓 some 0.3%;hard fault 0.0/s | ?(commit 失敗未收集) | △ 注意 | Windows hard-fault/paging wait 代理;不是 Linux memory PSI;full 未實作 |
| 磁碟 | ? | ? | ? | ? 未量測 | 需 DISK_IO 旗標 |
| 網路 | ? | ? | ? | ? 未量測 | 需 NETWORK_TCPIP 旗標 |
| GPU | ? | ? | ? | ? 未量測 | 需 WithGpuMonitoring() |
| 裝置(PnP) [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;Kernel-PnP |
| Wi-Fi [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;WLAN-AutoConfig |
| 鎖(Windows 擴充) | — | 鎖等待 74729 ms/s;some 99.2% | — | ✗ 異常 | Windows TSA wait-reason 擴充,不是 Linux PSI;核心鎖:KeyedEvent/Resource/PushLock/Mutex |
| CPU 配額 | — | WrCpuRateControl 0 µs | — | ✓ 正常 | Job 物件 CPU 速率限制 |
| CPU 頻率 | 平均 106% 基頻 | 忙碌時 < 60% 的 bin:0 個 | 散熱事件 0 筆;與症狀重疊 0 筆 | ✓ 正常 | — |
| 電源/熱(Windows 擴充) | 忙碌時 Delivered Frequency 平均 128% 基頻 | ? (C-state 喚醒延遲與 Core Parking 未量測) | 熱事件 0 筆;症狀時間窗重疊 0 筆 | ? 未量測 | 證據列;熱事件不是直接的 CPU 封裝溫度,未以此列單獨扣分 |

## 關鍵路徑(RED)

| 路徑 | Rate | Errors | Duration | 判定 | 備註 |
|---|---|---|---|---|---|
| 即時週期:MemCompression (3576) / TID 3628 | 21/s(週期 0.5 ms,優先權 25) | 0 次逾時(0.0/活躍分) | 喚醒延遲 P99 19 µs | ✓ 正常 | MMCSS/即時優先權 |
| 即時週期:MemCompression (3576) / TID 3632 | 50/s(週期 0.5 ms,優先權 25) | 0 次逾時(0.0/活躍分) | 喚醒延遲 P99 17 µs | ✓ 正常 | MMCSS/即時優先權 |
| 執行緒喚醒(優先權 ≥ 13) | 1879/s | 0 次 > 10 ms | P50 10 µs / P99 148 µs | ✓ 正常 | Ready → Running |

## 行程影響(前 15 名)

| 行程 | 角色 | CPU % | 拖慢別人 ms | 被拖慢 ms | 等 CPU | 分頁 | 磁碟 | 鎖 | 被中斷 | 限速 |
|---|---|---|---|---|---|---|---|---|---|---|
| Microsoft.Management.Services.IntuneWindowsAgent.exe (6580) | 受害者 | 0.0 | 257 | 3556276 | 3556267 | 0 | 0 | 1 | 8 | 0 |
| System (4) | 受害者 | 1.6 | 7192 | 3213334 | 3213153 | 0 | 0 | 0 | 181 | 0 |
| ZSATray.exe (14156) | 受害者 | 0.0 | 315 | 2863537 | 2863527 | 0 | 0 | 2 | 7 | 0 |
| Avecto.IC3.Client.Host.exe (5952) | 受害者 | 0.1 | 421 | 2297096 | 2297076 | 9 | 0 | 0 | 10 | 0 |
| chrome.exe (4436) | 受害者 | 0.0 | 4 | 2180681 | 1696089 | 0 | 0 | 484592 | 0 | 0 |
| chrome.exe (16372) | 受害者 | 0.0 | 2 | 1977730 | 1483296 | 0 | 0 | 494433 | 0 | 0 |
| TouchpointAnalyticsClientService.exe (8128) | 受害者 | 0.4 | 880 | 1900068 | 1900035 | 8 | 0 | 3 | 22 | 0 |
| LegacyHost.exe (19872) | 受害者 | 0.0 | 43 | 1638017 | 1638015 | 0 | 0 | 1 | 1 | 0 |
| chrome.exe (29460) | 受害者 | 0.0 | 5 | 1480392 | 1345812 | 0 | 0 | 134580 | 0 | 0 |
| pwsh.exe (21868) | 受害者 | 0.0 | 30 | 1479035 | 1479033 | 0 | 0 | 0 | 1 | 0 |
| pwsh.exe (23608) | 受害者 | 0.0 | 167 | 1462866 | 1462833 | 0 | 0 | 29 | 4 | 0 |
| sppsvc.exe (17488) | 受害者 | 0.0 | 1 | 1462002 | 649779 | 0 | 0 | 812222 | 0 | 0 |
| chrome.exe (10652) | 受害者 | 0.0 | 1 | 1407464 | 1151563 | 0 | 0 | 255901 | 0 | 0 |
| svchost.exe (3600) | 受害者 | 7.1 | 5055 | 1320406 | 1320035 | 0 | 0 | 65 | 306 | 0 |
| chrome.exe (28132) | 受害者 | 0.0 | 59 | 1174035 | 847924 | 0 | 0 | 326110 | 1 | 0 |

## 驅動程式 DPC/ISR(前 10 名)

| 模組 | DPC ms | ISR ms | 次數 | 最長 µs | ≥1 ms 次數 | 單核最高 % |
|---|---|---|---|---|---|---|
| dxgkrnl.sys | 2027.9 | 2141.8 | 137,906 | 608.3 | 0 | 2.27 |
| ntoskrnl.exe | 1281.6 | 0.0 | 79,047 | 406.4 | 0 | 0.14 |
| storport.sys | 291.2 | 50.3 | 47,397 | 155.4 | 0 | 0.03 |
| afd.sys | 278.2 | 0.0 | 30,308 | 297.2 | 0 | 0.11 |
| tcpip.sys | 117.7 | 0.0 | 1,863 | 592.9 | 0 | 0.06 |
| ndis.sys | 65.8 | 25.8 | 8,462 | 529.2 | 0 | 0.05 |
| zapprd.sys | 78.7 | 0.0 | 1,929 | 341.6 | 0 | 0.01 |
| stornvme.sys | 69.8 | 0.0 | 23,641 | 56.6 | 0 | 0.01 |
| ACPI.sys | 24.1 | 24.3 | 386 | 832.6 | 0 | 0.03 |
| dxgmms2.sys | 7.7 | 0.0 | 1,151 | 63.4 | 0 | 0.00 |

## 已排除

- **即時週期:MemCompression (3576) / TID 3628**:週期 0.5 ms,無逾時
- **即時週期:MemCompression (3576) / TID 3632**:週期 0.5 ms,無逾時
- **排程延遲**:高優先權喚醒延遲 P99 148 µs
- **DPC/ISR**:佔 CPU 0.4%,最長 833 µs
- **GPU 穩定性**:沒有 TDR(GPU 逾時重設)
- **CPU 頻率/散熱**:忙碌時未見明顯降頻
- **程式啟動衝擊**:25 個程式啟動,啟動後 3 秒內沒有伴隨卡頓或逾時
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
| Kernel CSwitch/ReadyThread | 有 payload 樣本 | 3,816,762 | 3,816,762 | CSwitch 2436373; ReadyThread 1380389 |
| Kernel DPC/ISR | 有 payload 樣本 | 332,923 | 332,923 | valid interval 332923; invalid 0 |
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
| CPU Power/Frequency/Thermal | 有 payload 樣本 | 48,578 | 48,578 | frequency 48576; power/thermal 2 |
| Processor-Power idle/core parking | 有 payload 樣本 | 34 | 34 | ParkCore 0; UnparkCore 0; event IDs 19,44,51,67,68,72 |

