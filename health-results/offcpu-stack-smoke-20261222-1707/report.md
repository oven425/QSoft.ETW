# 系統健檢報告

## 執行資訊

| 項目 | 值 |
|---|---|
| 執行時間 | 2026-12-22 17:12:06 |
| 模式 | 擷取並分析 |
| 指令 | `SystemHealth --focus cpu --stacks --seconds 10 --output health-results\offcpu-stack-smoke-20261222-1707` |
| 機器 | HP-5CG2162MT7(Microsoft Windows NT 10.0.26200.0) |
| 工具版本 | 1.0.0.0 |
| 擷取設定 | 10 秒,stack 開 |
| 擷取來源 | Kernel: Process, Thread, ImageLoad, CSwitch, Dispatcher, DPC, Interrupt；CPU frequency/power/thermal, C-state exit and core parking；Kernel stacks: ContextSwitch, ReadyThread |
| Trace | `C:\Users\HsBe954\source\repos\QSoft.ETW\health-results\offcpu-stack-smoke-20261222-1707\capture.etl`(119.8 MB) |
| Trace 開始 / 長度 | 2026-12-22 17:12:09 / 13.4 秒 |
| 環境 | 8 核心、15.7 GB、404 個行程 |
| 遺失 | 事件 0、緩衝區 0 |
| 耗時 | 讀取 12.6 秒、分析 2.9 秒 |
| 事件數 | CSwitch 240,950、ReadyThread 128,177、DPC/ISR 33,930、Disk 0、HardFault 0、Stack 509,193、Profile 0、FileIO 0、ALPC 0、SystemCall 0、USB URB 0、TCP 連線/重傳 0、PnP 0、WLAN 0、Audio 0、GPU TDR 0、Win32k UI 0 |

## 總覽

- **健康分數**:23(100 減去各發現的嚴重度權重(嚴重 25/高 15/中 7/低 2);已合併因果鏈只計最高嚴重度)
- **發現**:6 項(嚴重 0、高 5、中 0、低 1)
- **CPU 平均使用率**:58.1%
- **CPU 壓力 (some)**:99.3%
- **CPU some 滾動 10s**:99.0%
- **CPU stall 總秒數**:13.3 s
- **Memory stall 總秒數**:1.0 s
- **Disk stall 總秒數**:0.0 s
- **DPC/ISR 佔 CPU**:0.9%
- **即時工作逾時**:—
- **畫面卡頓**:—
- **磁碟最差裝置延遲 P95**:—

## 電源來源分段(Windows 擴充)

| 來源 | 起點 (s) | 終點 (s) | CPU 平均 % | Delivered Frequency 平均 % 基頻 | 散熱事件 | 最高觀測熱區溫度 |
|---|---:|---:|---:|---:|---:|---:|
| 未知 | 0.00 | 13.40 | 58.5 | 114.5 | 0 | ? |

AC/DC 來源只在觀察到 Kernel-Power 來源事件後標示；熱區溫度是 ACPI 事件樣本，不保證代表 CPU 封裝溫度。

## C-state / Core Parking

- **Core Parking 擷取**:已啟用;ParkCore 0 次、UnparkCore 0 次
- **C-state 說明**:下表是 CPU 從 idle thread 切回工作執行緒時，CSwitch 記錄的 PreviousCState 原始值分布；它代表 idle loop 中最後進入的狀態，不是各 C-state 停留時間，也未映射成 C1/C2 等名稱。
| PreviousCState (raw) | Idle exit 次數 | 佔比 |
|---:|---:|---:|
| 0 | 26,999 | 51.6% |
| 1 | 10,458 | 20.0% |
| 2 | 14,822 | 28.4% |

## Off-CPU Waiting 堆疊分類

- **兜底 Waiting**:119,559 段、14459122.2 ms；CSwitch switch-out 堆疊對應 0 段。
- **解讀限制**:依 switch-out 堆疊中的模組名稱做啟發式分類，並非函式符號或因果證明；未命中堆疊/模組者保留為「未知」。需以 `--stacks` 擷取。
| 等待類別 | 等待段數 | 等待時間 (ms) | 兜底 Waiting 時間占比 | 有分類堆疊 | 主要模組 |
|---|---:|---:|---:|---:|---|
| 未知 | 119,559 | 14459122.2 | 100.0% | 0 | — |
| 網路 | 0 | 0.0 | 0.0% | 0 | — |
| GPU | 0 | 0.0 | 0.0% | 0 | — |
| 輸入/UI | 0 | 0.0 | 0.0% | 0 | — |
| 檔案 | 0 | 0.0 | 0.0% | 0 | — |

## 問題清單

| # | 嚴重度 | 問題 | 症狀 | 資源 | 信心 |
|---|---|---|---|---|---|
| 1 | 高 | 鎖競爭:(unknown) (4294967295) 等鎖 12906 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 2 | 高 | 鎖競爭:DefendpointService.exe (5304) 等鎖 938 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 3 | 高 | 鎖競爭:PerfWatson2.exe (20648) 等鎖 930 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 4 | 高 | CPU 飽和:2.5 秒內所有核心忙碌且有執行緒排隊 | 整體變慢、操作延遲 | CPU | 高 |
| 5 | 高 | 記憶體壓力:分頁停頓 7.3%(峰值 100.0%) | 切換程式或開新程式時卡頓 | 記憶體 | 中 |
| 6 | 低 | 高頻喚醒:Code.exe (11612) 每秒 2239 次 | 耗電、CPU 無法進入深層省電 | CPU(效率) | 高 |

### 1. [高] 鎖競爭:(unknown) (4294967295) 等鎖 12906 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 172960 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:(unknown) (4294967295)(172959.9 ms 等鎖)

### 2. [高] 鎖競爭:DefendpointService.exe (5304) 等鎖 938 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 12565 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:DefendpointService.exe (5304)(12564.6 ms 等鎖)

### 3. [高] 鎖競爭:PerfWatson2.exe (20648) 等鎖 930 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 12458 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:PerfWatson2.exe (20648)(12458.3 ms 等鎖)

### 4. [高] CPU 飽和:2.5 秒內所有核心忙碌且有執行緒排隊

- **分類**:整體變慢、操作延遲 × CPU × 需求超過核心數(排隊)
- **信心**:高(由 CSwitch 精確計算使用率與可執行佇列)
- **方法**:USE(Utilization + Saturation)
- **摘要**:CPU 壓力(some)平均 99.3%,共 4 個飽和時段合計 2.5 秒。
- **建議**:檢查加害行程是否為預期工作;背景工作可降低優先權或改到閒置時段。
- **加害者**:System (4)(2.9 CPU 秒)、Code.exe (11612)(2.5 CPU 秒)、svchost.exe (3600)(1.6 CPU 秒)、Code.exe (8388)(1.6 CPU 秒)、VBCSCompiler.exe (15064)(1.5 CPU 秒)
- **受害者**:System (4)(11619.6 ms 等 CPU)、Zoom.exe (1480)(5160.9 ms 等 CPU)、LensService.exe (6376)(4567.8 ms 等 CPU)、Zoom.exe (3104)(2939.2 ms 等 CPU)、CSFalconService.exe (4500)(2479.3 ms 等 CPU)

證據:

- 擷取時開啟了呼叫堆疊(--stacks):System 行程與本工具的 CPU 含堆疊回溯與事件寫入的追蹤開銷,本工具已從加害者排除。

時段(共 4 個):

- 0.00–2.00 s:CPU 最高:System (4)
- 5.50–5.70 s:CPU 最高:System (4)
- 5.90–6.10 s:CPU 最高:System (4)
- 10.00–10.10 s:CPU 最高:Code.exe (8388)

### 5. [高] 記憶體壓力:分頁停頓 7.3%(峰值 100.0%)

- **分類**:切換程式或開新程式時卡頓 × 記憶體 × 工作集被換出,存取時須從磁碟讀回(hard fault)
- **信心**:中(只有 wait reason,沒有 hard fault 事件)
- **方法**:USE(Saturation=分頁停頓)+ TSA
- **摘要**:hard fault 0.0/s。
- **建議**:關閉佔用大量記憶體的程式或增加 RAM;確認分頁檔位於 SSD。
- **受害者**:(unknown) (4294967295)(671.2 ms 分頁等待)、devenv.exe (6052)(85.8 ms 分頁等待)、ZDPService.exe (14892)(62.1 ms 分頁等待)、Zoom.exe (1480)(55.3 ms 分頁等待)、ZSAUpm.exe (276)(51.1 ms 分頁等待)、chrome.exe (18840)(50.5 ms 分頁等待)

時段(共 6 個):

- 0.30–0.40 s:分頁停頓
- 0.50–0.60 s:分頁停頓
- 0.70–0.80 s:分頁停頓
- 0.90–1.10 s:分頁停頓
- 1.50–1.80 s:分頁停頓
- 13.00–13.40 s:分頁停頓

### 6. [低] 高頻喚醒:Code.exe (11612) 每秒 2239 次

- **分類**:耗電、CPU 無法進入深層省電 × CPU(效率) × 計時器或忙碌輪詢
- **信心**:高(CSwitch 計數)
- **方法**:Workload Characterization
- **摘要**:這些行程的執行緒每秒被排程上 CPU 的次數極高。
- **建議**:多為效率問題;若同時有音訊/畫面症狀才需優先處理。
- **加害者**:Code.exe (11612)(2238.9 次/秒)

## 資源健康度(USE)

| 資源 | U 使用率 | S 飽和度 | E 錯誤 | 判定 | 備註 |
|---|---|---|---|---|---|
| CPU | 58.1%(峰值 100.0%) | some 99.3%,P95 100.0%;喚醒延遲 P99 116 ms | ?(WHEA 未收集) | ✗ 異常 | some = 至少一個執行緒可執行卻等不到 CPU 的時間比例(Windows 定義,非 Linux PSI) |
| CPU 子指標:DPC/ISR | 0.9%(單核最高 5.0%) | 單核 bin 峰值 20.9%;≥1 ms 的 DPC/ISR 0 次 | — | △ 注意 | CPU 子指標,非獨立資源;最長單次 756 µs |
| 記憶體 | ? | 分頁停頓 some 7.3%;hard fault 0.0/s | ?(commit 失敗未收集) | △ 注意 | Windows hard-fault/paging wait 代理;不是 Linux memory PSI;full 未實作 |
| 磁碟 | ? | ? | ? | ? 未量測 | 需 DISK_IO 旗標 |
| 網路 | ? | ? | ? | ? 未量測 | 需 NETWORK_TCPIP 旗標 |
| GPU | ? | ? | ? | ? 未量測 | 需 WithGpuMonitoring() |
| 裝置(PnP) [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;Kernel-PnP |
| Wi-Fi [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;WLAN-AutoConfig |
| 鎖(Windows 擴充) | — | 鎖等待 18475 ms/s;some 98.5% | — | ✗ 異常 | Windows TSA wait-reason 擴充,不是 Linux PSI;核心鎖:KeyedEvent/Resource/PushLock/Mutex |
| CPU 配額 | — | WrCpuRateControl 0 µs | — | ✓ 正常 | Job 物件 CPU 速率限制 |
| CPU 頻率 | 平均 115% 基頻 | 忙碌時 < 60% 的 bin:0 個 | 散熱事件 0 筆;與症狀重疊 0 筆 | ✓ 正常 | — |
| 電源/熱(Windows 擴充) | 忙碌時 Delivered Frequency 平均 110% 基頻 | ? (C-state 喚醒延遲與 Core Parking 未量測) | 熱事件 0 筆;症狀時間窗重疊 0 筆 | ? 未量測 | 證據列;熱事件不是直接的 CPU 封裝溫度,未以此列單獨扣分 |

## 關鍵路徑(RED)

| 路徑 | Rate | Errors | Duration | 判定 | 備註 |
|---|---|---|---|---|---|
| 執行緒喚醒(優先權 ≥ 13) | 2321/s | 0 次 > 10 ms | P50 21 µs / P99 150 µs | ✓ 正常 | Ready → Running |

## 行程影響(前 15 名)

| 行程 | 角色 | CPU % | 拖慢別人 ms | 被拖慢 ms | 等 CPU | 分頁 | 磁碟 | 鎖 | 被中斷 | 限速 |
|---|---|---|---|---|---|---|---|---|---|---|
| conhost.exe (2592) | 受害者 | 0.2 | 528 | 37066 | 37057 | 0 | 0 | 7 | 2 | 0 |
| svchost.exe (3600) | 受害者 | 7.7 | 3805 | 34848 | 34710 | 50 | 0 | 21 | 67 | 0 |
| DefendpointService.exe (5304) | 受害者 | 1.3 | 2502 | 35501 | 22921 | 0 | 0 | 12565 | 15 | 0 |
| git.exe (23632) | 受害者 | 0.3 | 502 | 34296 | 22932 | 0 | 0 | 11361 | 4 | 0 |
| ZSATray.exe (14156) | 受害者 | 0.1 | 119 | 32393 | 32388 | 2 | 0 | 0 | 3 | 0 |
| Microsoft.Management.Services.IntuneWindowsAgent.exe (6580) | 受害者 | 0.1 | 94 | 31820 | 31815 | 3 | 0 | 0 | 2 | 0 |
| System (4) | 受害者 | 5.3 | 6228 | 28827 | 28763 | 0 | 0 | 0 | 63 | 0 |
| Avecto.IC3.Client.Host.exe (5952) | 受害者 | 0.0 | 55 | 28616 | 28612 | 3 | 0 | 0 | 1 | 0 |
| conhost.exe (24900) | 受害者 | 0.2 | 592 | 25534 | 25532 | 0 | 0 | 0 | 2 | 0 |
| explorer.exe (11112) | 受害者 | 0.1 | 33 | 23238 | 17258 | 0 | 0 | 5980 | 1 | 0 |
| conhost.exe (8804) | 受害者 | 0.1 | 38 | 22585 | 14917 | 0 | 0 | 7666 | 2 | 0 |
| PerfWatson2.exe (20648) | 受害者 | 0.1 | 22 | 22299 | 9835 | 5 | 0 | 12458 | 0 | 0 |
| WmiPrvSE.exe (4472) | 受害者 | 3.8 | 967 | 21636 | 14614 | 0 | 0 | 6998 | 23 | 0 |
| git.exe (29744) | 受害者 | 0.2 | 105 | 21859 | 14591 | 0 | 0 | 7266 | 2 | 0 |
| git.exe (30172) | 受害者 | 0.2 | 64 | 21799 | 14545 | 0 | 0 | 7252 | 1 | 0 |

## 驅動程式 DPC/ISR(前 10 名)

| 模組 | DPC ms | ISR ms | 次數 | 最長 µs | ≥1 ms 次數 | 單核最高 % |
|---|---|---|---|---|---|---|
| dxgkrnl.sys | 316.4 | 207.3 | 8,044 | 316.8 | 0 | 3.87 |
| storport.sys | 191.8 | 19.2 | 10,106 | 278.8 | 0 | 0.28 |
| ntoskrnl.exe | 143.5 | 0.0 | 6,793 | 234.4 | 0 | 0.23 |
| afd.sys | 34.7 | 0.0 | 2,230 | 163.5 | 0 | 0.26 |
| stornvme.sys | 27.6 | 0.0 | 5,046 | 49.8 | 0 | 0.04 |
| ACPI.sys | 10.4 | 9.1 | 173 | 511.7 | 0 | 0.15 |
| ndis.sys | 14.3 | 3.3 | 860 | 316.0 | 0 | 0.13 |
| zapprd.sys | 17.4 | 0.0 | 263 | 755.5 | 0 | 0.03 |
| tcpip.sys | 15.1 | 0.0 | 245 | 717.9 | 0 | 0.11 |
| dxgmms2.sys | 1.2 | 0.0 | 95 | 49.9 | 0 | 0.01 |

## 已排除

- **即時週期工作**:未偵測到週期性即時執行緒(沒有播放音訊或 MMCSS 工作)
- **排程延遲**:高優先權喚醒延遲 P99 150 µs
- **DPC/ISR**:佔 CPU 0.9%,最長 756 µs
- **GPU 穩定性**:沒有 TDR(GPU 逾時重設)
- **CPU 頻率/散熱**:忙碌時未見明顯降頻
- **程式啟動衝擊**:9 個程式啟動,啟動後 3 秒內沒有伴隨卡頓或逾時

## 未涵蓋

- **記憶體飽和(hard fault)**:缺 PageFault HardFault;EVENT_TRACE_FLAG_MEMORY_HARD_FAULTS
- **記憶體使用率**:缺 Kernel-Memory MemInfo;WithProvider(KernelMemoryProviderGuid, KernelMemoryMemInfoKeyword)
- **磁碟 USE/RED**:缺 DiskIo;EVENT_TRACE_FLAG_DISK_IO
- **網路**:缺 TcpIp/UdpIp;EVENT_TRACE_FLAG_NETWORK_TCPIP
- **GPU 與畫面 Present**:缺 DxgKrnl;WithGpuMonitoring()
- **AC/DC 電源來源**:缺 未觀察到 Kernel-Power 105;目前來源未知;WithSystemPowerMonitoring()
- **C-state 停留與深 C-state 喚醒**:缺 已列出 CSwitch idle-exit PreviousCState 原始值分布；尚無各 C-state residency 或按 state 分組的 Ready-to-Running 延遲;Kernel-Processor-Power idle accounting/rundown 欄位需另行驗證；PreviousCState 只表示 idle loop 中最後進入的狀態
- **CPU Core Parking**:缺 已啟用事件來源，但本次 trace 未觀察到 ParkCore/UnparkCore 轉換;延長追蹤並在低負載/電池狀態觀察
- **UI 延遲**:缺 Win32k UIUnresponsiveness 事件;WithWin32kUiMonitoring()
- **USB**:缺 UCX/USBHUB3;WithUsbMonitoring()
- **網路重傳/連線失敗**:缺 TcpIp 控制事件;EVENT_TRACE_FLAG_NETWORK_TCPIP
- **PnP 裝置事件**:缺 Kernel-PnP;WithPnPMonitoring()
- **Wi-Fi 連線事件**:缺 WLAN-AutoConfig;WithWlanMonitoring()
- **音訊引擎 Pump/glitch**:缺 Microsoft-Windows-Audio;WithAudioGlitchMonitoring()(需有播放音訊)
- **Memory/Disk full PSI**:缺 全執行緒同時停頓定義;尚未實作;目前只提供 some 與 stall 總秒數
- **網路 loopback 分離**:缺 TcpIp 位址資訊;尚未實作位址分層,loopback 不應納入對外 Mbps
- **Off-CPU Stack 分類**:缺 有 119559 段兜底 Waiting,但沒有對應 switch-out 堆疊;確認 --stacks 與 CSwitch StackWalk 關聯
- **Off-CPU Stack 分類**:缺 目前依模組名稱啟發式分類；未解析函式符號，分類需以 Unknown 及模組證據解讀;報告端 PDB 符號解析與已知場景驗證尚未完成
- **IOCP/ALPC/FileIO 深度事件**:缺 IOQueue/ALPC/FileIO;尚未支援專屬配對與佇列等待
- **Baseline diff**:缺 兩份 report.json;尚未支援 --baseline
- **門檻校準場景**:缺 已知負載 ETL;尚未完成實機校準場景
- **面向子分數**:缺 畫面/記憶體/處理器公式;尚未定案,目前只顯示整體分數
- **儲存/網卡硬體錯誤**:缺 WHEA、Storport 重設、NDIS;尚未支援

## Provider 欄位驗證

事件為零可能只是測試期間未觸發；需同時檢查欄位解碼數，不能單靠事件數判定 provider 正常。

| Provider／來源 | 狀態 | 事件數 | 有效 payload 樣本 | 詳情 |
|---|---|---:|---:|---|
| Kernel CSwitch/ReadyThread | 有 payload 樣本 | 369,127 | 369,127 | CSwitch 240950; ReadyThread 128177 |
| Kernel DPC/ISR | 有 payload 樣本 | 33,930 | 33,930 | valid interval 33930; invalid 0 |
| Kernel DiskIO | 未啟用 | 0 | 0 | synchronous IRP 0 |
| Kernel TcpIp | 未啟用 | 0 | 0 | transfer 0; control 0 |
| Kernel Memory / HardFault | 未啟用 | 0 | 0 | MemInfo 0; HardFault 0 |
| Kernel FileIO | 未啟用 | 0 | 0 | FileName 0; FileObject 0; IRP 0; opcodes  |
| Kernel ALPC | 未啟用 | 0 | 0 | opcodes ; decoded fields 0 |
| Kernel SystemCall | 未啟用 | 0 | 0 | opcodes ; decoded fields 0 |
| Kernel Profile/Stack | 有 payload 樣本 | 509,193 | 509,193 | Profile 0; Stack 509193 |
| DxgKrnl GPU | 未啟用 | 0 | 0 | DMA 0; engine 0; TDR events 0 |
| USB stack | 未啟用 | 0 | 0 | devices 0; transfers 0; errors 0 |
| Kernel-PnP | 未啟用 | 0 | 0 | event IDs  |
| WLAN-AutoConfig | 未啟用 | 0 | 0 | event IDs  |
| Microsoft-Windows-Audio | 未啟用 | 0 | 0 | event IDs  |
| Win32k UI | 未啟用 | 0 | 0 | DelayTimeMs 0 |
| WMI Activity | 未啟用 | 0 | 0 | operations 0 |
| CPU Power/Frequency/Thermal | 有 payload 樣本 | 3,146 | 3,146 | frequency 3144; power/thermal 2 |
| Processor-Power idle/core parking | 有 payload 樣本 | 34 | 34 | ParkCore/SoftParked 0; UnparkCore/SoftUnparked 0; event IDs 19,44,51,67,68,72 |

