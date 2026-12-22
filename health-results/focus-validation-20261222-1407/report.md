# 系統健檢報告

## 執行資訊

| 項目 | 值 |
|---|---|
| 執行時間 | 2026-12-22 14:05:34 |
| 模式 | 擷取並分析 |
| 指令 | `SystemHealth --seconds 5 --focus cpu,memory --output health-results\focus-validation-20261222-1407` |
| 機器 | HP-5CG2162MT7(Microsoft Windows NT 10.0.26200.0) |
| 工具版本 | 1.0.0.0 |
| 擷取設定 | 5 秒,stack 關 |
| 擷取來源 | Kernel: Process, Thread, ImageLoad, CSwitch, Dispatcher, DPC, Interrupt；Kernel HardFaults, Kernel Memory(MemInfo)；CPU frequency/power/thermal |
| Trace | `C:\Users\HsBe954\source\repos\QSoft.ETW\health-results\focus-validation-20261222-1407\capture.etl`(34.9 MB) |
| Trace 開始 / 長度 | 2026-12-22 14:05:35 / 9.6 秒 |
| 環境 | 8 核心、15.7 GB、428 個行程 |
| 遺失 | 事件 0、緩衝區 0 |
| 耗時 | 讀取 12.7 秒、分析 168.1 秒 |
| 事件數 | CSwitch 281,862、ReadyThread 149,673、DPC/ISR 24,494、Disk 0、HardFault 246、Stack 0、Profile 0、FileIO 0、ALPC 0、SystemCall 0、USB URB 0、TCP 連線/重傳 0、PnP 0、WLAN 0、Audio 0、GPU TDR 0、Win32k UI 0 |

## 總覽

- **健康分數**:16(100 減去各發現的嚴重度權重(嚴重 25/高 15/中 7/低 2);已合併因果鏈只計最高嚴重度)
- **發現**:7 項(嚴重 0、高 5、中 1、低 1)
- **CPU 平均使用率**:94.8%
- **CPU 壓力 (some)**:99.1%
- **CPU some 滾動 10s**:99.1%
- **CPU stall 總秒數**:9.5 s
- **Memory stall 總秒數**:1.2 s
- **Disk stall 總秒數**:0.0 s
- **DPC/ISR 佔 CPU**:1.0%
- **即時工作逾時**:0
- **畫面卡頓**:—
- **磁碟最差裝置延遲 P95**:—

## 問題清單

| # | 嚴重度 | 問題 | 症狀 | 資源 | 信心 |
|---|---|---|---|---|---|
| 1 | 高 | 鎖競爭:(unknown) (4294967295) 等鎖 61239 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 2 | 高 | 鎖競爭:mgssecsvc.exe (6276) 等鎖 931 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 3 | 高 | 鎖競爭:DefendpointService.exe (5304) 等鎖 890 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 4 | 高 | CPU 飽和:8.4 秒內所有核心忙碌且有執行緒排隊 | 整體變慢、操作延遲 | CPU | 高 |
| 5 | 高 | 記憶體壓力:分頁停頓 12.9%(峰值 100.0%) | 切換程式或開新程式時卡頓 | 記憶體 | 高 |
| 6 | 中 | 驅動程式 DPC/ISR 過長:最長 1.4 ms(Wdf01000.sys 等 2 個) | 音訊爆音、滑鼠/畫面頓一下 | CPU(中斷層) | 高 |
| 7 | 低 | 高頻喚醒:svchost.exe (24392) 每秒 3445 次 | 耗電、CPU 無法進入深層省電 | CPU(效率) | 高 |

### 1. [高] 鎖競爭:(unknown) (4294967295) 等鎖 61239 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 588739 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:(unknown) (4294967295)(588738.5 ms 等鎖)

### 2. [高] 鎖競爭:mgssecsvc.exe (6276) 等鎖 931 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 8948 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:mgssecsvc.exe (6276)(8947.8 ms 等鎖)

### 3. [高] 鎖競爭:DefendpointService.exe (5304) 等鎖 890 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 8557 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:DefendpointService.exe (5304)(8556.9 ms 等鎖)

### 4. [高] CPU 飽和:8.4 秒內所有核心忙碌且有執行緒排隊

- **分類**:整體變慢、操作延遲 × CPU × 需求超過核心數(排隊)
- **信心**:高(由 CSwitch 精確計算使用率與可執行佇列)
- **方法**:USE(Utilization + Saturation)
- **摘要**:CPU 壓力(some)平均 99.1%,共 5 個飽和時段合計 8.4 秒。
- **建議**:檢查加害行程是否為預期工作;背景工作可降低優先權或改到閒置時段。
- **加害者**:System (4)(11.6 CPU 秒)、(unknown) (4294967295)(7.0 CPU 秒)、DefendpointService.exe (5304)(6.2 CPU 秒)、Code.exe (21276)(4.7 CPU 秒)、svchost.exe (3600)(4.3 CPU 秒)
- **受害者**:System (4)(33468.1 ms 等 CPU)、DefendpointService.exe (5304)(18373.5 ms 等 CPU)、taskhostw.exe (16544)(15878.9 ms 等 CPU)、LensService.exe (6376)(15092.0 ms 等 CPU)、Zoom.exe (1480)(13581.7 ms 等 CPU)

時段(共 5 個):

- 0.00–3.80 s:CPU 最高:System (4)
- 4.20–6.60 s:CPU 最高:System (4)
- 8.30–9.60 s:CPU 最高:(未知)
- 7.20–7.80 s:CPU 最高:System (4)
- 6.70–7.00 s:CPU 最高:System (4)

### 5. [高] 記憶體壓力:分頁停頓 12.9%(峰值 100.0%)

- **分類**:切換程式或開新程式時卡頓 × 記憶體 × 工作集被換出,存取時須從磁碟讀回(hard fault)
- **信心**:高(HardFault 事件 + TSA 分頁等待)
- **方法**:USE(Saturation=分頁停頓)+ TSA
- **摘要**:hard fault 25.6/s,可用記憶體最低 11.4%。
- **建議**:關閉佔用大量記憶體的程式或增加 RAM;確認分頁檔位於 SSD。
- **受害者**:(unknown) (4294967295)(3223.3 ms 分頁等待)、dotnet.exe (18504)(396.8 ms 分頁等待)、DefendpointService.exe (5304)(132.8 ms 分頁等待)、svchost.exe (3308)(117.3 ms 分頁等待)、git.exe (15136)(54.7 ms 分頁等待)、devenv.exe (8700)(36.0 ms 分頁等待)

時段(共 3 個):

- 1.30–1.40 s:分頁停頓
- 2.60–2.70 s:分頁停頓
- 8.40–9.60 s:分頁停頓

### 6. [中] 驅動程式 DPC/ISR 過長:最長 1.4 ms(Wdf01000.sys 等 2 個)

- **分類**:音訊爆音、滑鼠/畫面頓一下 × CPU(中斷層) × 驅動程式在高 IRQL 執行過久,阻擋同核心所有執行緒
- **信心**:高(DPC/ISR 精確時間 + 驅動模組對應)
- **方法**:USE(Saturation=單次執行時間、單核佔比)
- **摘要**:DPC/ISR 共佔 CPU 1.0%;≥ 1 ms 的有 8 次;單核佔比超過 25% 的時段 0 個。
- **建議**:更新列出的驅動程式(Wi-Fi、網卡、儲存、ACPI、GPU 常見);Microsoft 建議 DPC < 100 µs。
- **加害者**:tcpip.sys(1.4 ms 最長;總 23 ms,286 次,≥1 ms 2 次)、Wdf01000.sys(1.2 ms 最長;總 271 ms,3266 次,≥1 ms 6 次)、ndis.sys(1.0 ms 最長;總 32 ms,1573 次,≥1 ms 0 次)、ACPI.sys(0.7 ms 最長;總 2 ms,13 次,≥1 ms 0 次)、zapprd.sys(0.5 ms 最長;總 37 ms,1630 次,≥1 ms 0 次)、ntoskrnl.exe(0.4 ms 最長;總 88 ms,5059 次,≥1 ms 0 次)

### 7. [低] 高頻喚醒:svchost.exe (24392) 每秒 3445 次

- **分類**:耗電、CPU 無法進入深層省電 × CPU(效率) × 計時器或忙碌輪詢
- **信心**:高(CSwitch 計數)
- **方法**:Workload Characterization
- **摘要**:這些行程的執行緒每秒被排程上 CPU 的次數極高。
- **建議**:多為效率問題;若同時有音訊/畫面症狀才需優先處理。
- **加害者**:svchost.exe (24392)(3444.6 次/秒)、(unknown) (4294967295)(2773.6 次/秒)、DefendpointService.exe (5304)(2039.9 次/秒)

## 資源健康度(USE)

| 資源 | U 使用率 | S 飽和度 | E 錯誤 | 判定 | 備註 |
|---|---|---|---|---|---|
| CPU | 94.8%(峰值 100.0%) | some 99.1%,P95 100.0%;喚醒延遲 P99 960 ms | ?(WHEA 未收集) | ✗ 異常 | some = 至少一個執行緒可執行卻等不到 CPU 的時間比例(Windows 定義,非 Linux PSI) |
| CPU 子指標:DPC/ISR | 1.0%(單核最高 5.9%) | 單核 bin 峰值 10.3%;≥1 ms 的 DPC/ISR 8 次 | — | △ 注意 | CPU 子指標,非獨立資源;最長單次 1.4 ms |
| 記憶體 | 可用最低 11.4% | 分頁停頓 some 12.9%;hard fault 25.6/s | ?(commit 失敗未收集) | ✗ 異常 | Windows hard-fault/paging wait 代理;不是 Linux memory PSI;full 未實作 |
| 磁碟 | ? | ? | ? | ? 未量測 | 需 DISK_IO 旗標 |
| 網路 | ? | ? | ? | ? 未量測 | 需 NETWORK_TCPIP 旗標 |
| GPU | ? | ? | ? | ? 未量測 | 需 WithGpuMonitoring() |
| 裝置(PnP) [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;Kernel-PnP |
| Wi-Fi [Windows 診斷] | ? | ? | 中斷/失敗 0 | ? 未量測 | Windows 診斷擴充,不是 USE 資源;WLAN-AutoConfig |
| 鎖(Windows 擴充) | — | 鎖等待 73883 ms/s;some 99.0% | — | ✗ 異常 | Windows TSA wait-reason 擴充,不是 Linux PSI;核心鎖:KeyedEvent/Resource/PushLock/Mutex |
| CPU 配額 | — | WrCpuRateControl 0 µs | — | ✓ 正常 | Job 物件 CPU 速率限制 |
| CPU 頻率 | 平均 92% 基頻 | 忙碌時 < 60% 的 bin:0 個 | 散熱事件 0 筆 | ✓ 正常 | — |

## 關鍵路徑(RED)

| 路徑 | Rate | Errors | Duration | 判定 | 備註 |
|---|---|---|---|---|---|
| 即時週期:audiodg.exe (9060) / TID 10952 | 100/s(週期 10.0 ms,優先權 22) | 0 次逾時(0.0/活躍分) | 喚醒延遲 P99 79 µs | ✓ 正常 | 音訊引擎/音訊執行緒 |
| 即時週期:chrome.exe (21364) / TID 14940 | 100/s(週期 10.0 ms,優先權 26) | 0 次逾時(0.0/活躍分) | 喚醒延遲 P99 38 µs | ✓ 正常 | MMCSS/即時優先權 |
| 執行緒喚醒(優先權 ≥ 13) | 6110/s | 32 次 > 10 ms | P50 8 µs / P99 68 µs | ✓ 正常 | Ready → Running |

## 行程影響(前 15 名)

| 行程 | 角色 | CPU % | 拖慢別人 ms | 被拖慢 ms | 等 CPU | 分頁 | 磁碟 | 鎖 | 被中斷 | 限速 |
|---|---|---|---|---|---|---|---|---|---|---|
| mgssecsvc.exe (6276) | 受害者 | 0.2 | 587 | 74946 | 65997 | 0 | 0 | 8948 | 0 | 0 |
| DefendpointService.exe (5304) | 受害者 | 8.7 | 22718 | 68770 | 60034 | 133 | 0 | 8557 | 46 | 0 |
| System (4) | 兩者 | 16.4 | 35966 | 50248 | 50162 | 0 | 0 | 0 | 85 | 0 |
| Code.exe (21276) | 加害者 | 6.4 | 30072 | 1045 | 975 | 0 | 0 | 0 | 70 | 0 |
| conhost.exe (24572) | 受害者 | 0.2 | 1303 | 29272 | 21731 | 0 | 0 | 7539 | 1 | 0 |
| git.exe (26064) | 受害者 | 0.3 | 853 | 26869 | 26866 | 0 | 0 | 0 | 3 | 0 |
| conhost.exe (30716) | 受害者 | 0.2 | 1454 | 26630 | 19368 | 0 | 0 | 7260 | 2 | 0 |
| git.exe (3068) | 受害者 | 0.3 | 1663 | 23317 | 23309 | 0 | 0 | 5 | 2 | 0 |
| git.exe (28972) | 受害者 | 0.3 | 1800 | 21829 | 21825 | 0 | 0 | 0 | 4 | 0 |
| ZSATray.exe (14156) | 受害者 | 0.1 | 157 | 21183 | 21182 | 0 | 0 | 0 | 1 | 0 |
| taskhostw.exe (16544) | 受害者 | 1.3 | 110 | 19692 | 19679 | 5 | 0 | 0 | 8 | 0 |
| git.exe (13344) | 受害者 | 0.4 | 1619 | 19240 | 12940 | 0 | 0 | 6293 | 7 | 0 |
| git.exe (26108) | 受害者 | 0.3 | 1430 | 18835 | 12690 | 0 | 0 | 6142 | 4 | 0 |
| TouchpointAnalyticsClientService.exe (8128) | 受害者 | 0.7 | 2231 | 18626 | 18618 | 0 | 0 | 1 | 7 | 0 |
| conhost.exe (17620) | 受害者 | 0.2 | 1282 | 17597 | 13747 | 0 | 0 | 3847 | 3 | 0 |

## 驅動程式 DPC/ISR(前 10 名)

| 模組 | DPC ms | ISR ms | 次數 | 最長 µs | ≥1 ms 次數 | 單核最高 % |
|---|---|---|---|---|---|---|
| Wdf01000.sys | 216.6 | 54.5 | 3,266 | 1152.4 | 6 | 2.60 |
| dxgkrnl.sys | 124.9 | 129.1 | 6,643 | 351.9 | 0 | 2.58 |
| ntoskrnl.exe | 88.4 | 0.0 | 5,059 | 376.0 | 0 | 0.20 |
| zapprd.sys | 37.2 | 0.0 | 1,630 | 497.5 | 0 | 0.11 |
| storport.sys | 29.1 | 4.2 | 2,826 | 186.0 | 0 | 0.09 |
| ndis.sys | 26.7 | 4.9 | 1,573 | 992.8 | 0 | 0.33 |
| tcpip.sys | 22.9 | 0.0 | 286 | 1385.4 | 2 | 0.19 |
| afd.sys | 18.6 | 0.0 | 1,634 | 121.8 | 0 | 0.19 |
| stornvme.sys | 6.8 | 0.0 | 1,412 | 40.5 | 0 | 0.02 |
| ACPI.sys | 1.8 | 0.6 | 13 | 672.4 | 0 | 0.03 |

## 已排除

- **即時週期:audiodg.exe (9060) / TID 10952**:週期 10.0 ms,無逾時
- **即時週期:chrome.exe (21364) / TID 14940**:週期 10.0 ms,無逾時
- **排程延遲**:高優先權喚醒延遲 P99 68 µs
- **GPU 穩定性**:沒有 TDR(GPU 逾時重設)
- **CPU 頻率/散熱**:忙碌時未見明顯降頻
- **程式啟動衝擊**:62 個程式啟動,啟動後 3 秒內沒有伴隨卡頓或逾時

## 未涵蓋

- **磁碟 USE/RED**:缺 DiskIo;EVENT_TRACE_FLAG_DISK_IO
- **網路**:缺 TcpIp/UdpIp;EVENT_TRACE_FLAG_NETWORK_TCPIP
- **GPU 與畫面 Present**:缺 DxgKrnl;WithGpuMonitoring()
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
| Kernel CSwitch/ReadyThread | 有 payload 樣本 | 431,535 | 431,535 | CSwitch 281862; ReadyThread 149673 |
| Kernel DPC/ISR | 有 payload 樣本 | 24,494 | 24,494 | valid interval 24494; invalid 0 |
| Kernel DiskIO | 未啟用 | 0 | 0 | synchronous IRP 0 |
| Kernel TcpIp | 未啟用 | 0 | 0 | transfer 0; control 0 |
| Kernel Memory / HardFault | 有 payload 樣本 | 262 | 262 | MemInfo 16; HardFault 246 |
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
| CPU Power/Frequency/Thermal | 有 payload 樣本 | 2,227 | 2,227 | frequency 2224; power/thermal 3 |

