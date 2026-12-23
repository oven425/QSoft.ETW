# SystemHealth 筆電擴充計畫：一步步加上去

場景：一台 Windows 筆電、單次 60 秒擷取（或分析 ETL）、使用者是機主本人。
現有骨架：USE＋TSA＋PSI some＋RED＋規則扣分（見 systemhealth-pipeline-walkthrough.md）。
本計畫六個擴充，依價值/成本排序，每步獨立可交付、可驗收，不依賴後面步驟。
與既有 33 項改版計畫（systemhealth-change-plan.md）的關係在每步註明，不重複。

總原則：
- 先修量測正確性，再加新分析。步驟 0 是前置。
- 每步先合成測試（Linux harness 可跑）再實機驗證，provider 欄位語意未實機確認前標「未驗證」。
- 新指標先進證據層（報告附錄/JSON），證明判讀價值後才進規則扣分。
- 擷取成本要量：每加一個 provider，記錄 ETL 大小與遺失事件變化。

---

## 步驟 0（前置）：正確性修正

狀態：**已完成（2026-12-22）**；PID/TID 重用、無資料不作健康判定、同步 DiskIO 判別、TCP 重傳代理分母皆有回歸測試。既有 ETL 的擷取來源設定未知時，報告也不再誤標為「未啟用」。

為什麼：新分析建立在錯誤量測上只會放大錯誤。
內容（33 項計畫第 1 類，挑四項先行）：
1. TID/PID 重用身份（PID/TID＋啟動時間）。
2. 無資料≠健康（provider 存在性偵測，PnP/Wi-Fi 無資料不顯示 Ok）。
3. DiskIo 帶 IoFlags，DiskIO 推論只算同步（SynchronousApi=4）。
4. 重傳分母改封包估計或改名標示。
驗收：23 項 self-test 全通過，涵蓋四項正確性修正及 Provider「已啟用但未觸發／未啟用／設定未知」狀態；以 19.4 秒既有 ETL 重分析，零事件且來源設定未知的 Provider 顯示未知，而不是未啟用。
成本：中。全部在演算法層，Linux harness 可驗。

## 步驟 1：基線差異（Baseline Diff）

為什麼：單機場景最大的問題是門檻校準——「some 34% 算不算嚴重」沒有絕對答案，但「比這台平常高三倍」有。基線把絕對門檻變相對偏離，是最便宜的校準。

怎麼做：
1. report.json 加 schema 版本號與機器指紋（核心數、記憶體、OS build），diff 前先驗相容。
2. 新增 `--baseline <report.json>`：載入基線，逐指標算比值/差值（some、P95/P99、error 次數、finding 集合）。
3. 報告加「與基線差異」區塊：變差前五名、變好前五名、新增/消失的 finding。
4. 規則層加相對觸發（可選第二階段）：指標 > 基線 3× 且絕對值過最低門檻才升級 severity，避免小數字倍增誤報。
5. 使用流程寫進 README：健康時跑一次存 baseline.json；覺得卡時跑一次帶 --baseline。

驗收：同一 ETL 自我 diff 全零；合成兩份 JSON（改三個數字）diff 只列那三個；實機健康/負載各跑一次，差異清單符合人工判讀。
成本：低。純 JSON 處理，不碰擷取。對應 33 項「流程基線」類。

## 步驟 2：Off-CPU 堆疊分類（Waiting 拆解）

為什麼：TSA 的 Waiting 是兜底，網路/GPU/輸入等待全混在一起；症狀解釋卡在這裡。`--stacks` 已有 CSwitch/ReadyThread 堆疊基礎。

怎麼做：
1. 擷取：`--stacks` 開 StackWalk 於 CSwitch；以等待執行緒恢復執行時（等待結束/Ready 後）的 switch-in 堆疊分類剛結束的等待。量測 ETL 增量與遺失率，決定是否預設開。
2. 分類表：堆疊頂部函數/模組對映等待類別——Winsock/AFD（等網路）、DxgKrnl/Present（等 GPU）、Win32k GetMessage（等輸入）、ntdll 鎖函數（等鎖細分）、FileIO 路徑（等檔案）。
3. TSA 加第二層狀態：Waiting 底下分 Waiting-Network/GPU/Input/File/Unknown，第一層 12 狀態不變，報告可展開。
4. 歸咎升級：Lock 等待用堆疊確認鎖類型；realtime 逾時看該執行緒當時狀態＋堆疊，取代目前同窗 DPC 推論（順便加同核心檢查）。
5. 符號解析：ImageLoad 已收集；堆疊只存模組＋偏移，報告端解析，避免擷取期成本。

驗收：合成資料注入已知堆疊，分類正確；實機開一個同步 recv 卡住的測試程式，Waiting-Network 正確指認；Waiting-Unknown 占比下降有數字。
成本：中高。分類表要實機迭代，先做五類、Unknown 兜底誠實標示。對應 33 項 TSA 擴充優先序 1。

實作/驗證紀錄（2026-12-22）：已實作模組啟發式分類，等待堆疊以等待執行緒下一次 switch-in 的精確時間戳/TID 配對（Ready 後找到該執行緒首次恢復執行的事件），避免以 switch-out TID 錯配。建置成功，26 項 self-test 全通過；合成測試也確認 switch-out 的錯誤堆疊不會被採用。重分析同一份 13.4 秒 ETL 後，119,559 段兜底 Waiting 中有 116,140 段匹配堆疊；未知等待由原本 100% 降至 93.2% 累積等待時間（下降 6.8 個百分點），但仍以未知為主。

本機 loopback 同步 `recv` 實測阻塞 5,009 ms；ETL 對應到 pwsh 測試執行緒 5,008.8 ms 的等待，分類為網路，並有 2 筆精確 switch-in 堆疊。12 秒設定的 trace 實際 16.8 秒、289.4 MB、779,207 筆 StackWalk，事件/緩衝區遺失均為 0；擷取期間全機 CPU 平均 72.3%，背景負載偏高。這確認指定同步等待可被分類，但 ETL 高成本仍需留意；尚未量出同負載不開 `--stacks` 的增量，也尚未完成其他網路/GPU/UI/檔案場景及符號解析。實測報告：`health-results/offcpu-sync-recv-validation-20261222-1710/report.md`。

## 步驟 3：火焰圖（On-CPU Profiling）

為什麼：TSA 說慢在 Running 之後沒有下文。背景程式吃 CPU 是筆電常見主訴，需要指認函數不只是行程。

怎麼做：
1. 擷取：加 Profile 事件（~1ms 採樣 IP＋堆疊），獨立開關 `--profile`，量測成本後決定預設。
2. 聚合：依行程→堆疊路徑合併採樣數，輸出摺疊堆疊格式（folded stacks）進 JSON，報告內嵌 SVG 火焰圖（自寫產生器，不引外部 JS 庫，保持單檔報告）。
3. 與 TSA 對照呈現：行程表加「Running 占比」欄，點行程看該行程火焰圖；全機火焰圖放附錄。
4. 差異火焰圖（第二階段）：配合步驟 1 基線，兩次採樣相減，變慢函數標紅。

驗收：合成採樣聚合正確；實機跑已知熱迴圈程式，火焰圖頂部函數正確；報告單檔開啟無外部依賴。
成本：中。SVG 產生器是主要工作量。對應 issues I 節 Profile 項。

實作/驗證紀錄（2026-12-22）：**第一階段完成**。`--profile` 獨立啟用約 1 ms Profile IP/堆疊採樣；JSON 輸出 folded stacks，HTML 以不依賴外部資源或 JavaScript 的 SVG 呈現全機與高採樣行程火焰圖，行程表可連到個別圖。Profile 事件標頭的 PID/TID 可能是 `0xFFFFFFFF`，分析改用同時間/處理器的 Profile StackWalk 還原執行緒與行程；本機映像路徑也支援 NT 裝置路徑轉磁碟代號，才能找到同目錄 PDB。

實機以已知 native 熱迴圈驗收：8.7 秒 ETL、74.0 MB、事件/緩衝區遺失均為 0；65,776 個 Profile 樣本中 64,904 個匹配堆疊，解析出 9 個函式符號，頂部摺疊堆疊指向 `hotloop.exe!hot_loop`（6,211 樣本）。單檔 HTML 有內嵌 SVG、沒有 script 或外部 URL。分析耗時 354 秒，測試機背景負載高；Profile 適合短時間、針對性擷取，不應預設開啟。實測報告：`health-results/profile-symbol-validation/report.md`。

差異火焰圖仍待步驟 1 基線完成後再做。

## 步驟 4：電源與熱（筆電特有）

狀態：**部分完成（2026-12-22）**；AC/DC 分段已通過實機 ETW 切換驗證；已加入 CSwitch idle-exit `PreviousCState` 分布及 Processor-Power idle rundown、ParkCore/UnparkCore 事件擷取。C-state residency 與按 C-state 分組的喚醒延遲仍未實作；`PreviousCState` 是 idle loop 最後進入的狀態，不可當作停留時間。

為什麼：桌機/伺服器沒有這塊，筆電效能問題一半在這裡：插電 vs 電池、C-state 喚醒延遲、核心停放、熱節流。現有 delayed-wake-while-idle finding 是推論，可變量測。

怎麼做：
1. 擷取：Kernel-Power 電源來源切換；Kernel-Processor-Power idle/rundown 與 ParkCore/UnparkCore；Processor-Power 頻率/熱。
2. 指標：各 C-state 停留占比、喚醒延遲分佈（Ready 到 Running 且核心原在深 C-state）、插電/電池分段標記、頻率-溫度-使用率三線對照。
3. 規則：喚醒延遲 P99 高且深 C-state 占比高→finding 附電源計畫建議；熱節流期間與症狀時間窗重疊才扣分（避免無症狀扣分）。
4. 報告：USE 表加「電源」列（U=頻率達成率、S=喚醒延遲、E=熱事件），標 Windows 擴充。

驗收：實機電池/插電各跑一次，指標方向正確；拔電源中途切換，時間窗標記正確。欄位語意實機確認前標未驗證。
成本：中。Provider 欄位驗證是主要風險。對應 issues I 節 Power 項。

實機紀錄：180 秒設定的 CPU focus ETW trace 實際跨度 191.4 秒，事件/緩衝區遺失均為 0；觀察到 4 次 Kernel-Power AC/DC 來源事件，報告切成未知、DC、AC、DC、AC 五段，並列出每段 CPU 使用率與 Delivered Frequency 平均值。測試期間 CPU 使用率各段差異很大，因此不能由本次資料判斷 AC/DC 對效能的因果影響；未觀察到熱區溫度樣本，溫度相關尚未實機驗證。

新增 idle/Core Parking 實機驗證：60 秒設定的 CPU focus trace 實際跨度 68.5 秒，事件/緩衝區遺失均為 0；解析到 34 筆 Processor-Power idle/rundown 事件（IDs 19、44、51、67、68、72）。CSwitch idle exit 的 `PreviousCState` 原始值：0 為 161,624 次（76.5%）、1 為 18,397 次（8.7%）、2 為 31,296 次（14.8%）。ParkCore/UnparkCore 來源已啟用，但本次各觀察到 0 次；該 trace CPU 壓力很高，不能用來證明低負載時不會停放核心。

180 秒 AC 閒置重測實際跨度 182.5 秒，事件/緩衝區遺失均為 0；Provider idle/rundown 為 34 筆（IDs 19、44、51、67、68、72），ParkCore、UnparkCore 與 SoftParkStateChange（ID 138）均為 0。`PreviousCState` 原始值 0/1/2 分別為 84,009/54,407/424,850 次（14.9%/9.7%/75.4%）。但 CPU 平均使用率 25.8%、CPU some 99.9%，並出現 1.5 秒全核心飽和，因此此 trace 不是乾淨的閒置基準；AC 是依測試者當時確認，ETL 未記錄來源切換事件，報告故標示未知。Core Parking 是否會在低負載觸發仍待更低負載實測；C-state residency/喚醒延遲分組仍待資料欄位驗證。

180 秒電池閒置測試實際跨度 184.4 秒，事件/緩衝區遺失均為 0；電池來源由測試者確認，擷取後 Windows `Win32_Battery.BatteryStatus=1`（使用電池）。觀察到 ParkCore 516 次、UnparkCore 516 次，`PreviousCState` 原始值 0/1/2 分別為 468,090/109,806/234,042 次（57.7%/13.5%/28.8%）。這確認電池測試中確實發生並解析到核心停放轉換；但 CPU 平均使用率 52.9%、CPU some 100%，且有 20.5 秒全核心飽和，並非閒置樣本。AC 與電池兩次負載差異大（AC 平均 25.8%），不可把停放差異歸因於供電來源。後續需在相近且較低負載下重複 AC/電池測試；C-state residency 與喚醒延遲分組仍未實作。

## 步驟 5：開機／喚醒／應用啟動（症狀場景）

為什麼：筆電使用者最有感的三件事，目前工具只量穩態 60 秒，量不到這些場景。

怎麼做：
1. 應用啟動（先做，最易）：以 ProcessStart 到 DxgKrnl 首個 Present 作圖形應用首幀代理，分段：建立→首個映像、映像載入區間、最後映像→首個 Present。Present 不等於畫面已實際顯示；非 GUI 或沒有 Present 的程式保留為未觀測，不判成失敗。逾時門檻尚未校準；主執行緒首次 GetMessage 與真正可互動時間尚未量測。
2. 睡眠喚醒：Kernel-Power resume 事件分段（裝置喚醒、驅動 D0 延遲已有 USB 部分，擴到 PnP 全體），慢裝置排行。
3. 開機（最後，成本最高）：需 boot trace（WPR boot 模式或 autologger），與現有擷取流程不同，獨立子命令 `--boot` 分析既有 boot ETL，不做即時擷取。

驗收：啟動已知程式三次，時間與人工碼表同數量級、分段加總等於總時間；喚醒慢裝置排行與裝置管理員實況可對照。
成本：啟動低、喚醒中、開機高（獨立流程）。

實作/驗證紀錄（2026-12-22）：**部分完成**，目前只完成應用啟動場景；睡眠喚醒與開機仍未實作。報告列出啟動分段、首次 Present、P50/P95 與時間軸標記，沒有首幀時明確標為未觀測。以自製 Direct3D 應用在追蹤開始後啟動，ETL 16.1 秒、69.6 MB、事件/緩衝區遺失均為 0；62 次 ProcessStart 中 1 次可配對首個 Present。測試程式的建立→首個映像 390.1 ms、映像載入區間 1,726.9 ms、最後映像→首個 Present 5.95 ms，總計 2,122.9 ms。當時 CPU some 約 99.8%、全核心飽和 11.7 秒，且 Present 間隔出現 46 次掉格，因此這是量測管線驗證，不是正常啟動效能基準；其餘未配對啟動主要為非圖形/背景程式，不可視為失敗。實測報告：`health-results/application-present-validation3/report.md`。

## 步驟 6：SLO 式症狀定義與分數重構

為什麼：分數目前是規則觸發計數，意義不清。SLO 把症狀定義成合約，違反比例直接是分數依據；配合基線（步驟 1）與因果鏈去重，分數才可跨時間比較。

怎麼做：
1. 定義症狀 SLO（初始值，實機校準後調整）：畫面間隔 99% <33ms；UI 延遲事件 0 次 >200ms；音訊逾時率 <0.1%；喚醒延遲 P99 <10ms。
2. 每個 SLO 算達成率與違反量（次數×幅度），取代階梯 severity：連續扣分函數，違反越重扣越多，無跳級。
3. 因果鏈去重：同一時間窗、同一受害症狀的 finding 合併扣一次（擴充 MergeCpuSpike 到 DPC→音訊、記憶體→畫面）。
4. 分數旁永遠顯示原始 SLO 達成率與基線差異；分數標「啟發式」直到校準場景跑完。
5. 校準場景清單：閒置、文書、VS 編譯、遊戲、電池模式各一份 ETL＋人工感受評分，對照分數調權重。

驗收：五個校準場景分數排序與人工感受一致；同一 ETL 重跑分數穩定；合成因果鏈只扣一次。
成本：中。主要是校準迭代，不是程式量。對應 33 項正確性（去重）與呈現（分數公式）。

---

## 建議執行順序與里程碑

| 順序 | 步驟 | 理由 |
|---|---|---|
| 1 | 步驟 0 正確性 | 地基，全部可合成驗證 |
| 2 | 步驟 1 基線 | 成本最低、立即解校準痛點 |
| 3 | 步驟 2 Off-CPU | 症狀解釋的關鍵缺口 |
| 4 | 步驟 4 電源熱 | 筆電特有、推論變量測 |
| 5 | 步驟 3 火焰圖 | 補 Running 內部 |
| 6 | 步驟 5 啟動→喚醒→開機 | 場景擴充，依成本分段 |
| 7 | 步驟 6 SLO 分數 | 等基線與去重就緒後收尾 |

每步完成定義：合成測試過＋實機跑一次＋報告呈現＋README 更新，四項齊才算完成。
明確不做：異常偵測（無歷史）、Amdahl/USL/Roofline（容量規劃）、Network/USB/File PSI（已定案）、GitHub 寫入（未授權）。
