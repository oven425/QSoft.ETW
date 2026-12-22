# 系統健檢報告

## 執行資訊

| 項目 | 值 |
|---|---|
| 執行時間 | 2026-12-22 16:12:24 |
| 模式 | 分析既有 ETL |
| 指令 | `SystemHealth --analyze health-results\real-validation-20261222-1342\capture.etl --output health-results\power-validation-baseline-20261222-1606` |
| 機器 | HP-5CG2162MT7(Microsoft Windows NT 10.0.26200.0) |
| 工具版本 | 1.0.0.0 |
| Trace | `C:\Users\HsBe954\source\repos\QSoft.ETW\health-results\real-validation-20261222-1342\capture.etl`(193.4 MB) |
| Trace 開始 / 長度 | 2026-12-22 13:42:14 / 19.4 秒 |
| 環境 | 8 核心、15.7 GB、410 個行程 |
| 遺失 | 事件 0、緩衝區 0 |
| 耗時 | 讀取 38.9 秒、分析 3.5 秒 |
| 事件數 | CSwitch 427,759、ReadyThread 236,576、DPC/ISR 49,514、Disk 7,348、HardFault 3,175、Stack 0、Profile 0、FileIO 307,298、ALPC 58,633、SystemCall 4,148,636、USB URB 0、TCP 連線/重傳 60、PnP 0、WLAN 0、Audio 3,346、GPU TDR 0、Win32k UI 0 |

## 總覽

- **健康分數**:25(100 減去各發現的嚴重度權重(嚴重 25/高 15/中 7/低 2);已合併因果鏈只計最高嚴重度)
- **發現**:5 項(嚴重 0、高 5、中 0、低 0)
- **CPU 平均使用率**:57.3%
- **CPU 壓力 (some)**:100.0%
- **CPU some 滾動 10s**:99.9%
- **CPU stall 總秒數**:19.4 s
- **Memory stall 總秒數**:0.4 s
- **Disk stall 總秒數**:0.0 s
- **DPC/ISR 佔 CPU**:0.6%
- **即時工作逾時**:0
- **畫面卡頓**:—
- **磁碟最差裝置延遲 P95**:228 µs

## 問題清單

| # | 嚴重度 | 問題 | 症狀 | 資源 | 信心 |
|---|---|---|---|---|---|
| 1 | 高 | 鎖競爭:(unknown) (4294967295) 等鎖 42512 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 2 | 高 | 鎖競爭:git.exe (28904) 等鎖 2366 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 3 | 高 | 鎖競爭:conhost.exe (28032) 等鎖 2205 ms/s | 程式反應慢但 CPU 不高 | 核心鎖(軟體資源) | 中 |
| 4 | 高 | 記憶體壓力:分頁停頓 1.9%(峰值 94.6%) | 切換程式或開新程式時卡頓 | 記憶體 | 高 |
| 5 | 高 | CPU 飽和:4.7 秒內所有核心忙碌且有執行緒排隊 | 整體變慢、操作延遲 | CPU | 高 |

### 1. [高] 鎖競爭:(unknown) (4294967295) 等鎖 42512 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 824509 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:(unknown) (4294967295)(824509.4 ms 等鎖)

### 2. [高] 鎖競爭:git.exe (28904) 等鎖 2366 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 45883 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:git.exe (28904)(45882.7 ms 等鎖)

### 3. [高] 鎖競爭:conhost.exe (28032) 等鎖 2205 ms/s

- **分類**:程式反應慢但 CPU 不高 × 核心鎖(軟體資源) × 多執行緒爭用同一鎖,持有者釋放才喚醒
- **信心**:中(TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner)
- **方法**:TSA(Lock 狀態)+ 喚醒鏈
- **摘要**:整段追蹤共等鎖 42762 ms。
- **建議**:若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。
- **受害者**:conhost.exe (28032)(42761.7 ms 等鎖)

### 4. [高] 記憶體壓力:分頁停頓 1.9%(峰值 94.6%)

- **分類**:切換程式或開新程式時卡頓 × 記憶體 × 工作集被換出,存取時須從磁碟讀回(hard fault)
- **信心**:高(HardFault 事件 + TSA 分頁等待)
- **方法**:USE(Saturation=分頁停頓)+ TSA
- **摘要**:hard fault 163.7/s,可用記憶體最低 12.5%。
- **建議**:關閉佔用大量記憶體的程式或增加 RAM;確認分頁檔位於 SSD。
- **受害者**:(unknown) (4294967295)(3194.9 ms 分頁等待)、dotnet.exe (25652)(775.3 ms 分頁等待)、MemCompression (3576)(118.8 ms 分頁等待)、svchost.exe (3532)(42.1 ms 分頁等待)、msedgewebview2.exe (27540)(21.8 ms 分頁等待)、System (4)(8.5 ms 分頁等待)

時段(共 1 個):

- 19.30–19.39 s:分頁停頓

### 5. [高] CPU 飽和:4.7 秒內所有核心忙碌且有執行緒排隊

- **分類**:整體變慢、操作延遲 × CPU × 需求超過核心數(排隊)
- **信心**:高(由 CSwitch 精確計算使用率與可執行佇列)
- **方法**:USE(Utilization + Saturation)
- **摘要**:CPU 壓力(some)平均 100.0%,共 11 個飽和時段合計 4.7 秒。
- **建議**:檢查加害行程是否為預期工作;背景工作可降低優先權或改到閒置時段。
- **加害者**:msedgewebview2.exe (27540)(10.4 CPU 秒)、System (4)(5.6 CPU 秒)、DefendpointService.exe (5304)(2.8 CPU 秒)、svchost.exe (3600)(2.0 CPU 秒)、Code.exe (21276)(1.7 CPU 秒)
- **受害者**:System (4)(11460.9 ms 等 CPU)、MemCompression (3576)(5010.8 ms 等 CPU)、Zoom.exe (1480)(4685.0 ms 等 CPU)、DefendpointService.exe (5304)(3758.1 ms 等 CPU)、LensService.exe (6376)(3547.5 ms 等 CPU)

時段(共 10 個):

- 0.80–2.50 s:CPU 最高:System (4)
- 9.60–11.10 s:CPU 最高:msedgewebview2.exe (27540)
- 11.20–11.60 s:CPU 最高:msedgewebview2.exe (27540)
- 3.80–4.00 s:CPU 最高:Code.exe (21276)
- 9.30–9.50 s:CPU 最高:msedgewebview2.exe (27540)
- 13.30–13.50 s:CPU 最高:System (4)
- 0.50–0.60 s:CPU 最高:System (4)
- 4.60–4.70 s:CPU 最高:Code.exe (21276)
- 7.70–7.80 s:CPU 最高:Code.exe (22724)
- 18.00–18.10 s:CPU 最高:MemCompression (3576)

## 資源健康度(USE)

| 資源 | U 使用率 | S 飽和度 | E 錯誤 | 判定 | 備註 |
|---|---|---|---|---|---|
| CPU | 57.3%(峰值 100.0%) | some 100.0%,P95 100.0%;喚醒延遲 P99 52.7 ms | ?(WHEA 未收集) | ✗ 異常 | some = 至少一個執行緒可執行卻等不到 CPU 的時間比例(Windows 定義,非 Linux PSI) |
| CPU 子指標:DPC/ISR | 0.6%(單核最高 3.1%) | 單核 bin 峰值 10.0%;≥1 ms 的 DPC/ISR 0 次 | — | △ 注意 | CPU 子指標,非獨立資源;最長單次 857 µs |
| 記憶體 | 可用最低 12.5% | 分頁停頓 some 1.9%;hard fault 163.7/s | ?(commit 失敗未收集) | △ 注意 | Windows hard-fault/paging wait 代理;不是 Linux memory PSI;full 未實作 |
| 磁碟 | 最忙裝置 #0 busy 4.1%(峰值 43.7%) | Disk IO some 0.0%;平均並行度 0.04;最差裝置延遲 P95 228 µs | ?(I/O 錯誤未收集) | ✓ 正常 | 378.9 IOPS;Disk IO some 只計同步 IRP 等待 |
| 網路 | 1.34 Mbps | ? (TCP backlog/drop 未收集) | 重傳 0 次(0.0% 每送出事件)、連線重試 0、失敗 0 | ✓ 正常 | Mbps 是吞吐量,不是鏈路利用率;重傳列為錯誤代理,無鏈路分母 |
| GPU | 3D 0 11.5%(峰值 27.8%) | 排隊 P95 3.3 ms | TDR 0 | ✓ 正常 | — |
| USB [Windows 診斷] | 5 個裝置,0 URB/s | D0 喚醒最長 0 ms | URB 失敗 0、錯誤事件 0、斷線 0 | ✓ 正常 | Windows 診斷擴充,不是 USE 資源;已排除正常的 URB 取消 |
| 裝置(PnP) [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;Kernel-PnP |
| Wi-Fi [Windows 診斷] | ? | ? | ? | ? 未量測 | Windows 診斷擴充,不是 USE 資源;WLAN-AutoConfig |
| 音訊引擎 [Windows 診斷] | 工作 P99 2.3 ms / 預算 4.0 ms | Pump 逾時 0 次 | glitch 0 | ✓ 正常 | Windows 診斷擴充,不是 USE 資源;Microsoft-Windows-Audio |
| 鎖(Windows 擴充) | — | 鎖等待 66208 ms/s;some 99.5% | — | ✗ 異常 | Windows TSA wait-reason 擴充,不是 Linux PSI;核心鎖:KeyedEvent/Resource/PushLock/Mutex |
| CPU 配額 | — | WrCpuRateControl 0 µs | — | ✓ 正常 | Job 物件 CPU 速率限制 |
| CPU 頻率 | 平均 116% 基頻 | 忙碌時 < 60% 的 bin:0 個 | 散熱事件 0 筆;與症狀重疊 0 筆 | ✓ 正常 | — |

## 關鍵路徑(RED)

| 路徑 | Rate | Errors | Duration | 判定 | 備註 |
|---|---|---|---|---|---|
| 即時週期:audiodg.exe (9060) / TID 28092 | 100/s(週期 10.0 ms,優先權 22) | 0 次逾時(0.0/活躍分) | 喚醒延遲 P99 151 µs | ✓ 正常 | 音訊引擎/音訊執行緒 |
| 即時週期:chrome.exe (21364) / TID 26988 | 100/s(週期 10.0 ms,優先權 26) | 0 次逾時(0.0/活躍分) | 喚醒延遲 P99 145 µs | ✓ 正常 | MMCSS/即時優先權 |
| 執行緒喚醒(優先權 ≥ 13) | 3163/s | 1 次 > 10 ms | P50 9 µs / P99 124 µs | ✓ 正常 | Ready → Running |
| 磁碟 I/O(裝置 #0) | 378.9 IOPS | ? | P50 90 µs / P95 228 µs / P99 397 µs | ✓ 正常 | — |
| WMI 查詢 | 6.0/s | ? | ? | ✓ 正常 | WMI-Activity 11(只有起點) |
| 音訊引擎 Pump 0x1F8B07B41F0 | 86/s(週期 10.0 ms) | 0 次逾時、0 次超時 | 工作 P99 2.3 ms / 預算 4.0 ms;最長間隔 正常 | ✓ 正常 | audiodg 的實際處理節拍 |
| TCP 連線建立 | 40.2/分 | 重試 0、失敗 0 | ?(未量測握手時間) | ✓ 正常 | Kernel TcpIp Connect/Reconnect/Fail |

## 行程影響(前 15 名)

| 行程 | 角色 | CPU % | 拖慢別人 ms | 被拖慢 ms | 等 CPU | 分頁 | 磁碟 | 鎖 | 被中斷 | 限速 |
|---|---|---|---|---|---|---|---|---|---|---|
| conhost.exe (20752) | 受害者 | 0.1 | 235 | 71900 | 53718 | 0 | 0 | 18180 | 2 | 0 |
| git.exe (2840) | 受害者 | 0.1 | 184 | 67354 | 67353 | 0 | 0 | 0 | 1 | 0 |
| git.exe (24976) | 受害者 | 0.1 | 17 | 66432 | 66431 | 0 | 0 | 0 | 1 | 0 |
| conhost.exe (17840) | 受害者 | 0.1 | 2 | 64941 | 64938 | 0 | 0 | 2 | 1 | 0 |
| DefendpointService.exe (5304) | 受害者 | 3.8 | 4855 | 61146 | 61062 | 0 | 0 | 51 | 34 | 0 |
| conhost.exe (30392) | 受害者 | 0.1 | 4 | 56761 | 37703 | 0 | 0 | 19057 | 0 | 0 |
| git.exe (5124) | 受害者 | 0.1 | 9 | 55978 | 55978 | 0 | 0 | 0 | 1 | 0 |
| conhost.exe (26244) | 受害者 | 0.1 | 714 | 53186 | 35262 | 0 | 0 | 17922 | 1 | 0 |
| git.exe (3728) | 受害者 | 0.1 | 714 | 52130 | 52124 | 0 | 0 | 3 | 3 | 0 |
| conhost.exe (17492) | 受害者 | 0.1 | 878 | 52069 | 52064 | 0 | 0 | 3 | 2 | 0 |
| conhost.exe (356) | 受害者 | 0.1 | 260 | 51713 | 51711 | 0 | 0 | 1 | 1 | 0 |
| git.exe (7124) | 受害者 | 0.1 | 520 | 51636 | 51632 | 0 | 0 | 3 | 1 | 0 |
| conhost.exe (26148) | 受害者 | 0.1 | 142 | 50792 | 50790 | 0 | 0 | 0 | 1 | 0 |
| System (4) | 受害者 | 9.6 | 10094 | 45689 | 45586 | 8 | 0 | 0 | 94 | 0 |
| git.exe (30284) | 受害者 | 0.1 | 3 | 46298 | 23147 | 0 | 0 | 23151 | 0 | 0 |

## 驅動程式 DPC/ISR(前 10 名)

| 模組 | DPC ms | ISR ms | 次數 | 最長 µs | ≥1 ms 次數 | 單核最高 % |
|---|---|---|---|---|---|---|
| dxgkrnl.sys | 137.6 | 198.6 | 8,526 | 244.8 | 0 | 1.71 |
| Wdf01000.sys | 106.0 | 61.1 | 4,020 | 424.4 | 0 | 0.85 |
| storport.sys | 129.9 | 19.2 | 14,738 | 230.3 | 0 | 0.16 |
| ntoskrnl.exe | 135.1 | 0.0 | 7,875 | 244.8 | 0 | 0.11 |
| afd.sys | 30.8 | 0.0 | 3,476 | 95.2 | 0 | 0.05 |
| stornvme.sys | 29.2 | 0.0 | 7,363 | 52.2 | 0 | 0.03 |
| zapprd.sys | 24.9 | 0.0 | 1,329 | 591.7 | 0 | 0.05 |
| tcpip.sys | 20.9 | 0.0 | 364 | 506.1 | 0 | 0.10 |
| ACPI.sys | 12.0 | 7.5 | 131 | 856.6 | 0 | 0.10 |
| ndis.sys | 9.9 | 4.2 | 1,306 | 665.5 | 0 | 0.07 |

## 已排除

- **即時週期:audiodg.exe (9060) / TID 28092**:週期 10.0 ms,無逾時
- **即時週期:chrome.exe (21364) / TID 26988**:週期 10.0 ms,無逾時
- **排程延遲**:高優先權喚醒延遲 P99 124 µs
- **DPC/ISR**:佔 CPU 0.6%,最長 857 µs
- **磁碟**:最差裝置延遲 P95 228 µs,378.9 IOPS
- **GPU**:3D 0 11.5%,排隊 P95 3.3 ms
- **GPU 穩定性**:沒有 TDR(GPU 逾時重設)
- **音訊引擎**:1 個串流、1673 次處理,無延遲或 glitch;工作時間 P99 2.3 ms
- **USB**:5 個裝置,0 URB/s,失敗 0 筆,無斷線
- **網路連線**:TCP 重傳 0 次(0.0% 每送出事件),連線 13 次、重試 0 次
- **CPU 頻率/散熱**:忙碌時未見明顯降頻
- **程式啟動衝擊**:65 個程式啟動,啟動後 3 秒內沒有伴隨卡頓或逾時
- **喚醒頻率**:沒有行程超過 2000 次/秒
- **WMI**:6.0 次/秒

## 未涵蓋

- **AC/DC 電源來源**:缺 未觀察到 Kernel-Power 105;目前來源未知;WithSystemPowerMonitoring()
- **C-state 停留與深 C-state 喚醒**:缺 尚無已驗證的 Processor Idle 進出/停留資料;目前不從單一 CSwitch PreviousCState 推定停留時間
- **CPU Core Parking**:缺 核心停放/解除停放狀態尚未收集;尚未加入並驗證 Processor Parking 事件來源
- **呼叫堆疊(鎖/喚醒位置)**:缺 StackWalk;WithKernelStackTracing(ContextSwitch/ReadyThread),--stacks
- **UI 延遲**:缺 Win32k UIUnresponsiveness 事件;WithWin32kUiMonitoring()
- **USB**:缺 UCX/USBHUB3;WithUsbMonitoring()
- **PnP 裝置事件**:缺 Kernel-PnP;WithPnPMonitoring()
- **Wi-Fi 連線事件**:缺 WLAN-AutoConfig;WithWlanMonitoring()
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
| Kernel CSwitch/ReadyThread | 有 payload 樣本 | 664,335 | 664,335 | CSwitch 427759; ReadyThread 236576 |
| Kernel DPC/ISR | 有 payload 樣本 | 49,514 | 49,514 | valid interval 49514; invalid 0 |
| Kernel DiskIO | 有 payload 樣本 | 7,348 | 7,348 | synchronous IRP 0 |
| Kernel TcpIp | 有 payload 樣本 | 1,377 | 1,377 | transfer 1317; control 60 |
| Kernel Memory / HardFault | 有 payload 樣本 | 3,208 | 3,208 | MemInfo 33; HardFault 3175 |
| Kernel FileIO | 有 payload 樣本 | 307,298 | 307,298 | FileName 45580; FileObject 171461; IRP 0; opcodes 32,35,36,64,65,66,67,68,69,70,71,72,73,74,75,76,77,79,80 |
| Kernel ALPC | 有 payload 樣本 | 58,633 | 58,633 | opcodes 33,34,35,36,37; decoded fields 59848 |
| Kernel SystemCall | 有 payload 樣本 | 4,148,636 | 4,148,636 | opcodes 51,52; decoded fields 4148636 |
| Kernel Profile/Stack | 啟用狀態未知、未觀察到事件 | 0 | 0 | Profile 0; Stack 0 |
| DxgKrnl GPU | 有 payload 樣本 | 4,606 | 4,606 | DMA 2303; engine 2303; TDR events 0 |
| USB stack | 有 payload 樣本 | 7 | 5 | devices 7; transfers 0; errors 0 |
| Kernel-PnP | 啟用狀態未知、未觀察到事件 | 0 | 0 | event IDs  |
| WLAN-AutoConfig | 啟用狀態未知、未觀察到事件 | 0 | 0 | event IDs  |
| Microsoft-Windows-Audio | 有 payload 樣本 | 3,346 | 3,346 | event IDs 135,140 |
| Win32k UI | 啟用狀態未知、未觀察到事件 | 0 | 0 | DelayTimeMs 0 |
| WMI Activity | 有 payload 樣本 | 116 | 116 | operations 7 |
| CPU Power/Frequency/Thermal | 有 payload 樣本 | 4,467 | 4,467 | frequency 4464; power/thermal 3 |

