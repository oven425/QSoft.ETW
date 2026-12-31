# USE Analyzer

目前可檢查 ETL 的 CPU 排程、中斷、DiskIo、儲存裝置、WHEA、網路、記憶體、GPU、USBVideo、Audio、MMCSS 與能源計量資料；HTML 時間軸仍為開發中版本，尚未提供正式評分。

```powershell
dotnet test QSoft.ETW.Tests\QSoft.ETW.Tests.csproj
dotnet run --project QSoft.ETW.UseAnalyzer -- --probe <file.etl>
dotnet run --project QSoft.ETW.UseAnalyzer -- --snapshot <file.etl> <起始格> <結束格不含> <output.json>
dotnet run --project QSoft.ETW.UseAnalyzer -- --timeline <file.etl> <output.json>
node --test QSoft.ETW.UseAnalyzer\wwwroot\report-data.test.js
```

完整方案包含 C++ 專案，需使用 Visual Studio MSBuild 建置。時間格線使用半開區間
`[start, end)`，對本地時間以 UTC 刻度計算經過時間；呼叫者必須提供相同時鐘基準與
`DateTimeKind`。延遲直方圖的百分位數是估計的格線上界，超過可表示的有限範圍時回傳
正無限大，呼叫者不得將其當作有限的精確延遲。

`--snapshot` 將指定的半開格線範圍輸出為獨立 JSON，格線預設為一秒，最後一格可能較短；
目的檔案必須不存在。這只是單一視窗觀察資料，不是互動式 HTML 報表；輸出的分數僅為示意。
GPU Node 的已觀察忙碌比例來自重建的區間，即使為零也不能證明 GPU 閒置。JSON 中資料品質
是整段追蹤的摘要，不表示選定視窗的 provider coverage 已知。
`--timeline` 輸出逐格觀察值、磁碟延遲直方圖非空格線、GPU Node 與逐 PID 稀疏排程資料；
程序生命週期的時間為相對追蹤起點的秒數。JSON 中的評分規則僅供探索。
時間軸 schema v2 的程序 `samples` 是重複排列的 `[格線索引, 執行秒, Ready 秒, Waiting 秒]`
數值陣列，以減少長時間追蹤的檔案大小；網頁也可讀取舊版 v1 的物件陣列。
`networkSamples` 使用重複排列的 `[格線索引, 傳送位元組, 接收位元組]`，僅含 PID 可辨識的
已觀察傳輸；缺少大小或 PID 的事件無法完整歸屬，流量可能含 loopback。
跨格的磁碟延遲百分位數必須合併直方圖格線後計算，不能平均逐格 p95。
瀏覽器端視窗合併程式會保留未知值，程序名稱僅在視窗有唯一已知生命週期時顯示；
程序排程依 PID 彙整，因此名稱仍只是觀察關聯，不是因果歸屬。

以瀏覽器開啟 `wwwroot\health-report.html` 並選取 `--timeline` 產生的 JSON，可移動秒／分／時
控制項並選擇視窗；HTML、JavaScript 與 JSON 是獨立檔案，JSON 不會上傳。建置輸出中的
執行檔目錄及 `wwwroot` 均包含所需頁面與指令碼。`--timeline` 的 JSON 位置由指定的輸出路徑決定；
若要與執行檔放在一起，請將輸出路徑指定到執行檔目錄。目前程序排名涵蓋 CPU、Ready／Waiting、已觀察網路流量及 GPU DMA 區間；長時間追蹤的實際 ETL
檔案大小與效能尚未驗證。
時間軸另含 Audio Glitch 相關事件、USBVideo 畫面、所有裝置的 USB 錯誤、GPU TDR 相關事件
及 WHEA 事件；事件數不是實際故障次數。音訊／相機事件不提供程序因果歸屬或掉幀推估。
另顯示指定種類的 TCPIP、儲存裝置與 MMCSS 診斷事件；TCPIP Drop 事件數不是封包數，
儲存 Reset／Retry 不必然代表失敗，MMCSS 事件也不直接證明音訊故障。

`TimeSeries` 區分沒有樣本與值為零；粗化時保留總和與樣本數，因此平均值不會平均各格的平均值。
`HistogramSeries` 粗化時合併直方圖，而不是平均百分位數。兩者的平均皆非時間加權平均。

記憶體快照可使用 `GetMemorySeries(grid, memoryPageSizeBytes)` 轉為 MiB；缺少快照的格線
保持未知，呼叫端需從 ETL 取得實際分頁大小，不可預設是 4 KiB。

CPU 排程序列只涵蓋能由 CSwitch / ReadyThread 觀察的區間；未修正 DPC/ISR，且尚未支援
processor group，因此不能直接當作完整 CPU 使用率。需同時檢查事件遺失及歸屬品質；
沒有 ReadyThread 事件並不能證明其 provider 已啟用。程序序列依 PID 彙整，不區分
同一 PID 的不同生命週期；未觀察到起點的排程區間不會推定。

DiskIo 完成事件的回應時間與 Init/Complete 配對時間分開保存；配對的 outstanding 時間只
包含成功配對的完成事件，不能視為完整硬體佇列或磁碟使用率。HardFault 依 TID 彙整，
未直接推斷所屬程序。沒有事件不代表 provider 已啟用。

程序磁碟讀寫只在完成事件提供 `IssuingThreadId` 且能依該完成時間映射到 Thread Start／DCStart
生命週期時才歸屬 PID；缺欄或未映射的事件保留在資料品質計數，不以完成事件 Header PID 代替發出程序。
程序 Hard Fault 則以 fault 執行緒及事件時間映射 PID；未映射事件仍列入總計與品質資訊，但不強行歸屬程序。

探索性分數目前只含觀察到的 CPU 非 Idle 比例、磁碟完成事件延遲 p95 與 Hard Fault 事件速率。
Hard Fault 無樣本的視窗不當成零，也不評分；所有門檻都是可調示意值，不能據此宣稱健康狀態或因果。

網路使用 Kernel TCP/UDP 事件，可能含 loopback；重傳事件數不能直接除以傳輸事件數
當成封包重傳率。TCPIP 診斷事件的 header PID 不一定是受影響程序，Drop 事件數也不一定
等於丟失封包數；來源為回呼期間有效的欄位只複製需要的數值。
診斷事件保留 Drop、逾時及連線相關失敗的詳細紀錄，其餘種類僅保留每格事件數。
儲存裝置的 reset/retry 不必然是錯誤，錯誤摘要也可能是累計值；WHEA 只包含追蹤期間
的事件，不代表既有 Windows 事件記錄檔沒有錯誤。

Audio 與 MMCSS 保留問題及串流／排程相關事件，其他種類只計數。Audio 事件數不等於
實際可聽見的故障次數；header PID 不能直接視為播放程式，MMCSS 的 Duration 保持原始單位。
GPU 時間序列使用已重建的 Node 執行區間；缺少事件或未啟用 provider 時不能視為完整使用率。
GPU TDR 資料來源保留 DxgKrnl 540、541、547、548 事件及無法解碼者的標頭；
一個 TDR 過程可能包含多個事件，header PID 不等於造成逾時的程序。
處理器 DeliveredFrequency 依來源區間時長加權並保留 processor group；低頻率本身不表示節流。
時間軸顯示視窗內跨處理器的已觀察加權平均，JSON 另保留每個 group／processor 的分格資料。
既有解碼器的缺失數值欄位可能呈現為零，不能僅憑該值判斷頻率狀態。
ISR/DPC 時間為已觀察區間的總和；區間可能巢狀或重疊，不可直接相加當作 CPU 使用率，
目前處理器編號也未區分 processor group。長 DPC 以完成時間統計超過 100 微秒的事件。
時間軸提供逐處理器 ISR／DPC 區間總和與長 DPC 完成數，沒有區間樣本時顯示未知。
分析器以串流方式彙整中斷時間格線，不保留個別 ISR／DPC 區間；需要個別區間的呼叫端仍可使用既有的 `UseInterruptHandlingData()`。
USBVideo 畫面來源未區分相機或串流，因此只彙總完成數，不以相鄰事件推論掉幀；
USB 錯誤事件包含所有裝置，不能直接視為相機錯誤。
能源計量以區間內功率均勻為假設，依重疊時間分配至格線；不同通道不可任意相加。
報表顯示各通道的已觀察時間加權平均功率，通道 ID 以字串保留 64 位元精度。
既有來源會把計量器讀數倒退轉成零耗能，因而無法在此區分重置與真正的零耗能。
視窗分析彙總已觀察的 CPU 排程、記憶體快照、hard fault、網路與磁碟資料；CPU 非 Idle
比例以已觀察核心時間為分母，沒有修正 ISR/DPC。磁碟延遲 p95 由視窗內所有裝置的完成
事件直方圖合併計算；網路事件可能含 loopback，TCP 重傳事件數不能直接當作封包重傳率。
時間軸也提供逐處理器已觀察非 Idle 佔比，但不區分 processor group，也沒有修正 ISR／DPC。
程序表可按已觀察 Ready／Waiting 執行緒秒數排序；Waiting 不等於 I/O 等待，排名亦不代表受害者。
GPU 程序排名是可歸屬 Context 且已完成的 DMA 送出至完成中斷區間：同一程序與 Node 的重疊區間合併，不同 Node 相加。它不等於實際 GPU 執行時間或使用率，未完成區間不計；無法歸屬、未完成、無效及未關聯數量顯示為整段追蹤的資料限制。
程序工作集使用 Kernel-Memory MemInfoWS 快照及 ETL 分頁大小；相隔不超過 50 ms 的分塊事件先合併再分格。排名呈現視窗內已觀察快照的最大工作集／私用工作集，不插值、也不表示持續用量。PID 重用時名稱仍依生命週期規則判斷；缺快照顯示未知，不推定為零。
程序 CPU 排名僅呈現已觀察的排程時間；同一 PID 在視窗中有多個生命週期時不指派名稱。
事件遺失或缺少 rundown 時，即使有名稱也僅是觀察到的關聯，不代表程序造成問題。
資料品質標記分開記錄觀察量與已知缺漏；沒有事件不能證明 provider 啟用狀態，
未發現缺漏也不能證明資料完整。

探索性評分僅納入 CPU 已觀察非 Idle 佔比與磁碟完成事件延遲 p95，預設門檻沿用 mock，
不是通用標準或經驗證的診斷準則。網頁需手動啟用評分，門檻可在頁面調整，但不會寫回 JSON。
可使用「掃描整段」檢視目前視窗與門檻的連續示意觸發，並點選跳至該段最低分視窗；設定變更後需重新掃描。
缺失或已知不完整的指標不參與評分，沒有可評估指標時分數為未知，部分規則可評估時會標記
部分資料。即使有分數或門檻觸發，也不代表系統健康狀態或問題成因；CPU 排名只提供同時段的觀察關聯。
