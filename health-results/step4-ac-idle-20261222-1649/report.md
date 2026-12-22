# 系統健檢報告

## 執行資訊

| 項目 | 值 |
|---|---|
| 執行時間 | 2026-12-22 16:49:22 |
| 模式 | 擷取並分析 |
| 指令 | `SystemHealth --focus cpu --seconds 180 --output health-results\step4-ac-idle-20261222-1649` |
| 機器 | HP-5CG2162MT7(Microsoft Windows NT 10.0.26200.0) |
| 工具版本 | 1.0.0.0 |
| 擷取設定 | 180 秒,stack 關 |
| 擷取來源 | Kernel: Process, Thread, ImageLoad, CSwitch, Dispatcher, DPC, Interrupt；CPU frequency/power/thermal, C-state exit and core parking |
| Trace | `C:\Users\HsBe954\source\repos\QSoft.ETW\health-results\step4-ac-idle-20261222-1649\capture.etl`(294.8 MB) |
| Trace 開始 / 長度 | 2026-12-22 16:49:23 / 182.5 秒 |
| 環境 | 8 核心、15.7 GB、427 個行程 |
| 遺失 | 事件 0、緩衝區 0 |
| 耗時 | 讀取 10.1 秒、分析 5.7 秒 |
| 事件數 | CSwitch 2,494,122、ReadyThread 1,402,445、DPC/ISR 334,625、Disk 0、HardFault 0、Stack 0、Profile 0、FileIO 0、ALPC 0、SystemCall 0、USB URB 0、TCP 連線/重傳 0、PnP 0、WLAN 0、Audio 0、GPU TDR 0、Win32k UI 0 |

## 總覽

- **健康分數**:18(100 減去各發現的嚴重度權重(嚴重 25/高 15/中 7/低 2);已合併因果鏈只計最高嚴重度)
- **發現**:6 項(嚴重 0、高 5、中 1、低 0)
- **CPU 平均使用率**:26.5%
- **CPU 壓力 (some)**:99.8%
- **CPU some 滾動 10s**:99.2%
- **CPU stall 總秒數**:182.1 s
- **Memory stall 總秒數**:83.5 s
- **Disk stall 總秒數**:0.0 s
- **DPC/ISR 佔 CPU**:0.5%
- **即時工作逾時**:—
- **畫面卡頓**:—
- **磁碟最差裝置延遲 P95**:—

## 電源來源分段(Windows 擴充)

| 來源 | 起點 (s) | 終點 (s) | CPU 平均 % | Delivered Frequency 平均 % 基頻 | 散熱事件 | 最高觀測熱區溫度 |
|---|---:|---:|---:|---:|---:|---:|
| 未知 | 0.00 | 182.52 | 26.5 | 113.5 | 0 | ? |

AC/DC 來源只在觀察到 Kernel-Power 來源事件後標示；熱區溫度是 ACPI 事件樣本，不保證代表 CPU 封裝溫度。

## C-state / Core Parking

- **Core Parking 擷取**:已啟用;ParkCore 0 次、UnparkCore 0 次
- **C-state 說明**:下表是 CPU 從 idle thread 切回工作執行緒時，CSwitch 記錄的 PreviousCState 原始值分布；它代表 idle loop 中最後進入的狀態，不是各 C-state 停留時間，也未映射成 C1/C2 等名稱。
| PreviousCState (raw) | Idle exit 次數 | 佔比 |
|---:|---:|---:|
| 0 | 84,519 | 13.4% |
| 1 | 59,954 | 9.5% |
| 2 | 485,149 | 77.1% |

## 問題清單

| # | 嚴重度 | 問題 | 症狀 | 資源 | 信心 |
|---|---|---|---|---|---|
| 1 | 高 | 鎖競爭:(unknown) (4294967295) 等鎖 50873 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 2 | 高 | 鎖競爭:Code.exe (24676) 等鎖 2894 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 3 | 高 | 鎖競爭:git.exe (19792) 等鎖 2721 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 4 | 高 | 記憶體壓力:分頁停頓 45.8%(峰值 100.0%) | 切換程式或開新程式時卡頓 | 記憶體 | 中 |
| 5 | 高 | CPU 飽和:2.3 秒內所有核心忙碌且有執行緒排隊 | 整體變慢、操作延遲 | CPU | 高 |
| 6 | 中 | 驅動程式 DPC/ISR 過長:最長 1.7 ms(tcpip.sys 等 1 個) | 音訊爆音、滑鼠/畫面頓一下 | CPU(中斷層) | 高 |

### 1. [高] 鎖競爭:(unknown) (4294967295) 等鎖 50873 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 9285357 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:(unknown) (4294967295)(9285357.3 ms 等鎖)

### 2. [高] 鎖競爭:Code.exe (24676) 等鎖 2894 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 528137 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:Code.exe (24676)(528137.0 ms 等鎖)

### 3. [高] 鎖競爭:git.exe (19792) 等鎖 2721 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 496648 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:git.exe (19792)(496647.5 ms 等鎖)

### 4. [高] 記憶體壓力:分頁停頓 45.8%(峰值 100.0%)

- **分類**:切換程式或開新程式時卡頓 × 記憶體 × 工作集被換出,存取時須從磁碟讀回(hard fault)
- **信心**:中(只有 wait reason,沒有 hard fault 事件)
- **方法**:USE(Saturation=分頁停頓)+ TSA
- **摘要**:hard fault 0.0/s。
- **建議**:關閉佔用大量記憶體的程式或增加 RAM;確認分頁檔位於 SSD。
- **受害者**:(unknown) (4294967295)(390223.2 ms 分頁等待)、MSBuild.exe (21916)(56352.5 ms 分頁等待)、msedgewebview2.exe (28632)(18.9 ms 分頁等待)、Avecto.IC3.Client.Host.exe (5952)(14.0 ms 分頁等待)、svchost.exe (3600)(13.1 ms 分頁等待)、TouchpointAnalyticsClientService.exe (8128)(10.5 ms 分頁等待)

時段(共 1 個):

- 99.00–182.50 s:分頁停頓

### 5. [高] CPU 飽和:2.3 秒內所有核心忙碌且有執行緒排隊

- **分類**:整體變慢、操作延遲 × CPU × 需求超過核心數(排隊)
- **信心**:高(由 CSwitch 精確計算使用率與可執行佇列)
- **方法**:USE(Utilization + Saturation)
- **摘要**:CPU 壓力(some)平均 99.8%,共 13 個飽和時段合計 2.3 秒。
- **建議**:檢查加害行程是否為預期工作;背景工作可降低優先權或改到閒置時段。
- **加害者**:System (4)(2.2 CPU 秒)、Code.exe (21276)(2.0 CPU 秒)、DefendpointService.exe (5304)(1.5 CPU 秒)、Code.exe (8388)(1.5 CPU 秒)、svchost.exe (3600)(1.4 CPU 秒)
- **受害者**:Zoom.exe (1480)(12174.5 ms 等 CPU)、System (4)(10251.9 ms 等 CPU)、Zoom.exe (3104)(7807.2 ms 等 CPU)、LensService.exe (6376)(7349.4 ms 等 CPU)、TouchpointAnalyticsClientService.exe (8128)(3577.2 ms 等 CPU)

時段(共 10 個):

- 133.60–134.00 s:CPU 最高:chrome.exe (15016)
- 11.90–12.20 s:CPU 最高:Code.exe (21276)
- 22.60–22.90 s:CPU 最高:System (4)
- 72.60–72.90 s:CPU 最高:services.exe (1272)
- 56.50–56.70 s:CPU 最高:Code.exe (21276)
- 9.70–9.80 s:CPU 最高:explorer.exe (11112)
- 16.00–16.10 s:CPU 最高:DefendpointService.exe (5304)
- 16.30–16.40 s:CPU 最高:System (4)
- 16.60–16.70 s:CPU 最高:System (4)
- 16.80–16.90 s:CPU 最高:System (4)

### 6. [中] 驅動程式 DPC/ISR 過長:最長 1.7 ms(tcpip.sys 等 1 個)

- **分類**:音訊爆音、滑鼠/畫面頓一下 × CPU(中斷層) × 驅動程式在高 IRQL 執行過久,阻擋同核心所有執行緒
- **信心**:高(DPC/ISR 精確時間 + 驅動模組對應)
- **方法**:USE(Saturation=單次執行時間、單核佔比)
- **摘要**:DPC/ISR 共佔 CPU 0.5%;≥ 1 ms 的有 1 次;單核佔比超過 25% 的時段 0 個。
- **建議**:更新列出的驅動程式(Wi-Fi、網卡、儲存、ACPI、GPU 常見);Microsoft 建議 DPC < 100 µs。
- **加害者**:tcpip.sys(1.7 ms 最長;總 193 ms,2244 次,≥1 ms 1 次)、ACPI.sys(0.9 ms 最長;總 55 ms,379 次,≥1 ms 0 次)、dxgkrnl.sys(0.8 ms 最長;總 4189 ms,127114 次,≥1 ms 0 次)、ndis.sys(0.6 ms 最長;總 80 ms,9482 次,≥1 ms 0 次)、Wdf01000.sys(0.5 ms 最長;總 147 ms,3760 次,≥1 ms 0 次)、zapprd.sys(0.4 ms 最長;總 102 ms,2767 次,≥1 ms 0 次)

## 資源健康度(USE)

| 資源 | U 使用率 | S 飽和度 | E 錯誤 | 判定 | 備註 |
|---|---|---|---|---|---|
| CPU | 26.5%(峰值 100.0%) | some 99.8%,P95 100.0%;喚醒延遲 P99 850 µs | ?(WHEA 未收集) | ✗ 異常 | some = 至少一個執行緒可執行卻等不到 CPU 的時間比例(Windows 定義,非 Linux PSI) |
| CPU 子指標:DPC/ISR | 0.5%(單核最高 2.7%) | 單核 bin 峰值 12.7%;≥1 ms 的 DPC/ISR 1 次 | — | △ 注意 | CPU 子指標,非獨立資源;最長單次 1.7 ms |
| 記憶體 | ? | 分頁停頓 some 45.8%;hard fault 0.0/s | ?(commit 失敗未收集) | △ 注意 | Windows hard-fault/paging wait 代理;不是 Linux memory PSI;full 未實作 |
| 磁碟 | ? | ? | ? | ? 未量測 | 需 DISK_IO 旗標 |
| 網路 | ? | ? | ? | ? 未量測 | 需 NETWORK_TCPIP 旗標 |
| GPU | ? | ? | ? | ? 未量測 | 需 WithGpuMonitoring() |
| 裝置(PnP) [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;Kernel-PnP |
| Wi-Fi [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;WLAN-AutoConfig |
| 鎖(Windows 擴充) | — | 鎖等待 124822 ms/s;some 99.8% | — | ✗ 異常 | Windows TSA wait-reason 擴充,不是 Linux PSI;核心鎖:KeyedEvent/Resource/PushLock/Mutex |
| CPU 配額 | — | WrCpuRateControl 0 µs | — | ✓ 正常 | Job 物件 CPU 速率限制 |
| CPU 頻率 | 平均 113% 基頻 | 忙碌時 < 60% 的 bin:0 個 | 散熱事件 0 筆;與症狀重疊 0 筆 | ✓ 正常 | — |
| 電源/熱(Windows 擴充) | 忙碌時 Delivered Frequency 平均 131% 基頻 | ? (C-state 喚醒延遲與 Core Parking 未量測) | 熱事件 0 筆;症狀時間窗重疊 0 筆 | ? 未量測 | 證據列;熱事件不是直接的 CPU 封裝溫度,未以此列單獨扣分 |

## 關鍵路徑(RED)

| 路徑 | Rate | Errors | Duration | 判定 | 備註 |
|---|---|---|---|---|---|
| 執行緒喚醒(優先權 ≥ 13) | 1802/s | 0 次 > 10 ms | P50 11 µs / P99 136 µs | ✓ 正常 | Ready → Running |

## 行程影響(前 15 名)

| 行程 | 角色 | CPU % | 拖慢別人 ms | 被拖慢 ms | 等 CPU | 分頁 | 磁碟 | 鎖 | 被中斷 | 限速 |
|---|---|---|---|---|---|---|---|---|---|---|
| System (4) | 受害者 | 1.6 | 6889 | 3556336 | 3556149 | 0 | 0 | 0 | 187 | 0 |
| Avecto.IC3.Client.Host.exe (5952) | 受害者 | 0.2 | 365 | 2152779 | 2152752 | 14 | 0 | 0 | 13 | 0 |
| ZSATray.exe (14156) | 受害者 | 0.0 | 314 | 1928681 | 1928671 | 0 | 0 | 3 | 7 | 0 |
| chrome.exe (27616) | 受害者 | 0.0 | 2 | 1875218 | 1534279 | 0 | 0 | 340938 | 0 | 0 |
| chrome.exe (15356) | 受害者 | 0.0 | 23 | 1798558 | 1503801 | 0 | 0 | 294756 | 1 | 0 |
| Code.exe (24676) | 受害者 | 0.0 | 0 | 1760457 | 1232320 | 0 | 0 | 528137 | 0 | 0 |
| Microsoft.Management.Services.IntuneWindowsAgent.exe (6580) | 受害者 | 0.0 | 224 | 1668118 | 1668110 | 0 | 0 | 0 | 8 | 0 |
| LegacyHost.exe (19872) | 受害者 | 0.0 | 34 | 1664373 | 1664371 | 0 | 0 | 1 | 1 | 0 |
| chrome.exe (7592) | 受害者 | 0.0 | 1 | 1612638 | 1612638 | 0 | 0 | 0 | 0 | 0 |
| chrome.exe (5460) | 受害者 | 0.0 | 24 | 1541824 | 1401660 | 0 | 0 | 140163 | 1 | 0 |
| chrome.exe (15824) | 受害者 | 0.1 | 42 | 1480316 | 1406873 | 0 | 0 | 73439 | 4 | 0 |
| chrome.exe (18004) | 受害者 | 0.0 | 8 | 1429347 | 1319401 | 0 | 0 | 109945 | 0 | 0 |
| DefendpointService.exe (5304) | 受害者 | 0.3 | 974 | 1418137 | 1418084 | 0 | 0 | 40 | 13 | 0 |
| TouchpointAnalyticsClientService.exe (8128) | 受害者 | 0.6 | 939 | 1400022 | 1255387 | 11 | 0 | 144591 | 34 | 0 |
| NuGet.Mcp.Server.exe (4128) | 受害者 | 0.0 | 40 | 1353412 | 1192178 | 0 | 0 | 161232 | 1 | 0 |

## 驅動程式 DPC/ISR(前 10 名)

| 模組 | DPC ms | ISR ms | 次數 | 最長 µs | ≥1 ms 次數 | 單核最高 % |
|---|---|---|---|---|---|---|
| dxgkrnl.sys | 2147.2 | 2041.8 | 127,114 | 806.6 | 0 | 2.29 |
| ntoskrnl.exe | 1475.0 | 0.0 | 79,920 | 394.6 | 0 | 0.15 |
| storport.sys | 306.7 | 52.3 | 51,306 | 178.1 | 0 | 0.04 |
| afd.sys | 280.4 | 0.0 | 29,759 | 217.5 | 0 | 0.10 |
| tcpip.sys | 193.4 | 0.0 | 2,244 | 1702.4 | 1 | 0.10 |
| Wdf01000.sys | 134.3 | 12.3 | 3,760 | 484.6 | 0 | 0.08 |
| zapprd.sys | 101.6 | 0.0 | 2,767 | 404.7 | 0 | 0.01 |
| ndis.sys | 52.2 | 27.8 | 9,482 | 592.3 | 0 | 0.04 |
| stornvme.sys | 72.4 | 0.0 | 25,582 | 67.2 | 0 | 0.01 |
| ACPI.sys | 27.4 | 27.2 | 379 | 877.6 | 0 | 0.03 |

## 已排除

- **即時週期工作**:未偵測到週期性即時執行緒(沒有播放音訊或 MMCSS 工作)
- **排程延遲**:高優先權喚醒延遲 P99 136 µs
- **GPU 穩定性**:沒有 TDR(GPU 逾時重設)
- **CPU 頻率/散熱**:忙碌時未見明顯降頻
- **程式啟動衝擊**:36 個程式啟動,啟動後 3 秒內沒有伴隨卡頓或逾時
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
| Kernel CSwitch/ReadyThread | 有 payload 樣本 | 3,896,567 | 3,896,567 | CSwitch 2494122; ReadyThread 1402445 |
| Kernel DPC/ISR | 有 payload 樣本 | 334,625 | 334,625 | valid interval 334625; invalid 0 |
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
| CPU Power/Frequency/Thermal | 有 payload 樣本 | 48,658 | 48,658 | frequency 48656; power/thermal 2 |
| Processor-Power idle/core parking | 有 payload 樣本 | 34 | 34 | ParkCore 0; UnparkCore 0; event IDs 19,44,51,67,68,72 |

