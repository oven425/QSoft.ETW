using System.Globalization;
using System.Text;

namespace ConsoleApp_SystemHealth;

/// <summary>把 <see cref="RunRecord"/> 輸出成 Markdown,方便直接閱讀與跨次比對(diff)。</summary>
internal static class MarkdownReport
{
    private static string F(double v, string fmt = "F1") => double.IsNaN(v) ? "—" : v.ToString(fmt, CultureInfo.InvariantCulture);
    private static string N(ulong? v) => v?.ToString("N0", CultureInfo.InvariantCulture) ?? "?";

    // 表格儲存格內不可有換行或未跳脫的 |。
    private static string C(string? s) => string.IsNullOrEmpty(s) ? "—" : s.Replace("\r", "").Replace("\n", " ").Replace("|", "\\|");

    private static string SevName(Severity s) => s switch
    {
        Severity.Critical => "嚴重", Severity.High => "高", Severity.Medium => "中", Severity.Low => "低", _ => "資訊",
    };
    private static string ConfName(Confidence c) => c switch { Confidence.High => "高", Confidence.Medium => "中", _ => "低" };
    private static string StatusName(Status s) => s switch { Status.Ok => "✓ 正常", Status.Warn => "△ 注意", Status.Bad => "✗ 異常", _ => "? 未量測" };
    private static string SloStateName(string s) => s switch
    {
        "ok" => "正常", "violated" => "違反", "unmeasured" => "未量測", "insufficient" => "樣本不足", _ => s,
    };
    private static string SloSli(SloRow row) => row.Sli is not { } value ? "?"
        : row.Dimension is "frame" or "audio" or "wake" ? $"{value * 100:F2}%"
        : row.Dimension == "ui_response" ? $"{value:F2}/分" : F(value);

    public static string Build(RunRecord run)
    {
        HealthReport r = run.Report;
        StringBuilder m = new();
        m.AppendLine("# 系統健檢報告").AppendLine();

        m.AppendLine("## 執行資訊").AppendLine();
        m.AppendLine("| 項目 | 值 |").AppendLine("|---|---|");
        m.AppendLine($"| 執行時間 | {run.RunAt:yyyy-MM-dd HH:mm:ss} |");
        m.AppendLine($"| 模式 | {C(run.Mode)} |");
        m.AppendLine($"| 指令 | `{run.CommandLine.Replace("|", "\\|")}` |");
        m.AppendLine($"| 機器 | {C(run.Machine)}({C(run.OsVersion)}) |");
        m.AppendLine($"| 工具版本 | {C(run.ToolVersion)} |");
        if (run.CaptureSeconds is { } cs) m.AppendLine($"| 擷取設定 | {cs} 秒,stack {(run.StacksEnabled ? "開" : "關")} |");
        if (run.CaptureSources.Count > 0) m.AppendLine($"| 擷取來源 | {C(string.Join("；", run.CaptureSources))} |");
        m.AppendLine($"| Trace | `{r.TracePath}`({F(run.TraceFileBytes / 1048576.0)} MB) |");
        m.AppendLine($"| Trace 開始 / 長度 | {r.TraceStart:yyyy-MM-dd HH:mm:ss} / {F(r.DurationSeconds)} 秒 |");
        m.AppendLine($"| 環境 | {r.Cores} 核心、{F(r.MemoryGb)} GB、{r.ProcessCount} 個行程 |");
        m.AppendLine($"| 遺失 | 事件 {r.EventsLost:N0}、緩衝區 {r.BuffersLost:N0} |");
        m.AppendLine($"| 耗時 | 讀取 {F(run.ReadSeconds)} 秒、分析 {F(run.AnalyzeSeconds)} 秒 |");
        if (run.EventCounts.Count > 0)
            m.AppendLine($"| 事件數 | {string.Join("、", run.EventCounts.Select(p => $"{p.Key} {p.Value:N0}"))} |");
        m.AppendLine();

        m.AppendLine("## 總覽").AppendLine();
        m.AppendLine($"- **健康分數**:{(r.HealthScore is { } s ? F(s, "F0") : "N/A")}({C(r.ScoreNote)})");
        m.AppendLine($"- **擷取範圍**:{C(r.CaptureScope)}");
        if (r.UncapturedFocus.Count > 0)
            m.AppendLine($"- **未擷取**:{C(string.Join("、", r.UncapturedFocus))}");
        int[] counts = [.. Enumerable.Range(0, 5).Select(i => r.Findings.Count(f => (int)f.Severity == i))];
        m.AppendLine($"- **發現**:{r.Findings.Count(f => f.Severity > Severity.Info)} 項(嚴重 {counts[4]}、高 {counts[3]}、中 {counts[2]}、低 {counts[1]})");
        foreach (var (k, v) in r.Kpi) m.AppendLine($"- **{k}**:{v}");
        m.AppendLine();
        m.AppendLine("### 症狀 SLO 維度").AppendLine();
        m.AppendLine("| 維度 | 狀態 | SLI | 目標 | 來源 | 扣分 | 說明 |").AppendLine("|---|---|---:|---|---|---:|---|");
        foreach (SloRow slo in r.Slo)
            m.AppendLine($"| {slo.Dimension} | {SloStateName(slo.State)} | {SloSli(slo)} | {C(slo.Target)} | {(slo.Source == "public" ? "公開" : "自訂")} | {(slo.Deduction is { } deduction ? F(deduction) : "?")} | {C(slo.Note)} |");
        m.AppendLine();

        m.AppendLine("## 顯示器拓樸與 GPU 呈現").AppendLine();
        m.AppendLine("顯示器清單是擷取開始時以 Windows DisplayConfig API 取得的快照，不是 ETW 事件；GPU/Present 活動來自 DxgKrnl ETW。Present 是應用程式提交畫面的代理，不等於螢幕已完成掃描輸出。");
        if (r.DisplayTopologyError is { Length: > 0 })
            m.AppendLine($"- **顯示器拓樸讀取限制**:{C(r.DisplayTopologyError)}");
        m.AppendLine("| GDI 輸出 | 螢幕名稱 | 輸出技術 | 解析度 | 更新率 | 桌面位置 | 主螢幕 | GPU adapter | Adapter LUID |");
        m.AppendLine("|---|---|---|---:|---:|---|---|---|---|");
        if (r.Displays.Count == 0) m.AppendLine("| ? | ? | ? | ? | ? | ? | ? | ? | ? |");
        foreach (DisplayMonitorRow display in r.Displays)
            m.AppendLine($"| {C(display.Source)} | {C(display.MonitorName)} | {C(display.OutputTechnology)} | " +
                $"{(display.Width > 0 && display.Height > 0 ? $"{display.Width}×{display.Height}" : "?")} | " +
                $"{(display.RefreshHz is { } hz ? $"{F(hz)} Hz" : "?")} | {display.PositionX},{display.PositionY} | " +
                $"{(display.Primary ? "是" : "否")} | {C(display.AdapterName)} | {display.AdapterLuid} |");
        m.AppendLine("螢幕 DevicePath、target ID 與完整拓樸保留於 JSON；Adapter LUID 可與 DxgKrnl GPU adapter 對照。輸出技術是 Windows/驅動程式回報值，轉接器或 dock 可能不等於實際線材；顯示器清單不包含畫面內容。").AppendLine();

        m.AppendLine("### DWM frame/composition ETW").AppendLine();
        m.AppendLine($"- **DWM provider**:{(r.DwmMonitoringEnabled ? "已啟用" : "未啟用/未知")}; detailed frame {r.DwmFrames.DetailedFrameSamples:N0} 筆（Rendered {r.DwmFrames.RenderedFrames:N0}、Presented {r.DwmFrames.PresentedFrames:N0}、Confirmed {r.DwmFrames.ConfirmedFrames:N0}）；frame inconsistency {r.DwmFrames.FrameInconsistencyEvents:N0} 筆；回報的最大螢幕數 {r.DwmFrames.MaxReportedMonitorCount}");
        m.AppendLine($"- **DWM FPS**:{(r.DwmFrames.LatestReportedFramesPerSecond is { } fps ? fps.ToString(CultureInfo.InvariantCulture) : "?")}; 最新 CPUTimePerFrame raw:{(r.DwmFrames.LatestCpuTimePerFrameRaw is { } cpuTime ? cpuTime.ToString(CultureInfo.InvariantCulture) : "?")}");
        m.AppendLine("| DWM frame counter 行程 | PID | 樣本 | FrameId 起訖 | FrameId 增量 | ID 跳號 | 每 ID 間隔中位數 (ms) | P95 (ms) | 中位數反推計數速率 (Hz；非 FPS) |")
            .AppendLine("|---|---:|---:|---|---:|---:|---:|---:|---:|");
        if (r.DwmFrames.FrameCounters.Count == 0) m.AppendLine("| ? | ? | 0 | ? | 0 | 0 | ? | ? | ? |");
        foreach (DwmFrameCounterRow counter in r.DwmFrames.FrameCounters)
            m.AppendLine($"| {C(counter.Process)} | {counter.Pid} | {counter.Samples:N0} | {counter.FirstFrameId}–{counter.LastFrameId} | " +
                $"{counter.FrameIdAdvances:N0} | {counter.FrameIdJumps:N0} | {F(counter.MedianIntervalMs)} | {F(counter.P95IntervalMs)} | {F(counter.EstimatedCadenceHz)} |");
        m.AppendLine("間隔依 FrameId 增量正規化，反推速率是 compositor 計數器事件的統計代理，可能混合多輸出；不是逐螢幕刷新率、應用 FPS 或掉幀率。").AppendLine();
        m.AppendLine("| DWM 輸出 | Adapter LUID | Target ID | Event | Task | 次數 | 不同 HWND | PresentCount 範圍 |")
            .AppendLine("|---|---|---:|---:|---|---:|---:|---|");
        if (r.DwmFrames.Outputs.Count == 0) m.AppendLine("| ? | ? | ? | ? | ? | 0 | 0 | ? |");
        foreach (DwmOutputActivityRow output in r.DwmFrames.Outputs.Take(100))
            m.AppendLine($"| {C(output.Output)} | {output.AdapterLuid} | {output.TargetId} | {output.EventId} | {C(output.Task)} | " +
                $"{output.Events:N0} | {output.DistinctWindows:N0} | {(output.MinPresentCount is { } min && output.MaxPresentCount is { } max ? $"{min}–{max}" : "?")} |");
        m.AppendLine("DWM timing payloads and raw-unit fields are retained in JSON. DWM frame counts describe compositor activity, not a particular application's FPS; output-target mapping is only available for events carrying matching adapter LUID/target ID.").AppendLine();
        m.AppendLine("| DWM Event ID | Opcode | Task | 次數 | Payload 樣本 | 欄位 |").AppendLine("|---:|---:|---|---:|---:|---|");
        if (r.DwmFrames.EventCounts.Count == 0) m.AppendLine("| ? | ? | ? | 0 | 0 | ? |");
        foreach (DwmProviderEventRow eventRow in r.DwmFrames.EventCounts.Take(50))
            m.AppendLine($"| {eventRow.EventId} | {eventRow.Opcode} | {C(eventRow.Task)} | {eventRow.Count:N0} | {eventRow.PayloadSamples:N0} | {C(eventRow.Fields)} |");
        if (r.DwmFrames.EventCounts.Count > 50)
            m.AppendLine($"僅列出前 50 種 DWM event；JSON 保留全部 {r.DwmFrames.EventCounts.Count} 種。");
        m.AppendLine();

        m.AppendLine("### GPU 引擎（adapter/node）").AppendLine();
        m.AppendLine("| Adapter | Adapter LUID | Node | 引擎 | Busy | 忙碌時間 (ms) | execution | 未完成 |").AppendLine("|---|---|---:|---|---:|---:|---:|---:|");
        if (r.GpuEngines.Count == 0) m.AppendLine("| ? | ? | ? | ? | ? | ? | 0 | 0 |");
        foreach (GpuEngineActivityRow engine in r.GpuEngines.Take(100))
            m.AppendLine($"| {C(engine.AdapterName)} ({engine.AdapterId}) | {engine.AdapterLuid} | {engine.NodeOrdinal} | {C(engine.Engine)} | " +
                $"{F(engine.UtilizationPercent)}% | {F(engine.BusyMs)} | {engine.Executions:N0} | {engine.IncompleteExecutions:N0} |");
        m.AppendLine("GPU busy 依 DxgKrnl DMA execution 區間估算；不同引擎可重疊，不應將各引擎百分比相加。").AppendLine();

        m.AppendLine("### GPU 行程提交與記憶體").AppendLine();
        m.AppendLine("| 行程 | PID | Adapter | Node | 引擎 | DMA packets | Present packets | execution (ms) | 軟體佇列 P95 (ms) | 硬體佇列 P95 (ms) |")
            .AppendLine("|---|---:|---|---:|---|---:|---:|---:|---:|---:|");
        if (r.GpuProcessActivities.Count == 0) m.AppendLine("| ? | ? | ? | ? | ? | 0 | 0 | ? | ? | ? |");
        foreach (GpuProcessActivityRow process in r.GpuProcessActivities.Take(100))
            m.AppendLine($"| {C(process.Process)} | {process.Pid} | {C(process.AdapterName)} ({process.AdapterId}) | {process.NodeId} | {C(process.Engine)} | " +
                $"{process.DmaPackets:N0} | {process.PresentPackets:N0} | {F(process.ExecutionMs)} | {F(process.SoftwareQueueP95Ms)} | {F(process.HardwareQueueP95Ms)} |");
        if (r.GpuProcessActivities.Count > 100)
            m.AppendLine($"僅列出前 100 筆 GPU 行程/node；JSON 保留全部 {r.GpuProcessActivities.Count:N0} 筆。");
        m.AppendLine("行程歸因依 QueueSubmit 的 PID；engine execution 屬於建立 GPU context 的行程，兩者語意不同。").AppendLine();
        m.AppendLine("| 行程 | PID | Adapter | Physical adapter | Segment group | 最後回報用量 (bytes) | 變化事件 |")
            .AppendLine("|---|---:|---|---:|---|---:|---:|");
        if (r.GpuProcessMemory.Count == 0) m.AppendLine("| ? | ? | ? | ? | ? | ? | 0 |");
        foreach (GpuProcessMemoryRow memory in r.GpuProcessMemory.Take(100))
            m.AppendLine($"| {C(memory.Process)} | {memory.Pid} | {C(memory.AdapterName)} ({memory.AdapterId}) | {memory.PhysicalAdapterIndex} | " +
                $"{C(memory.SegmentGroup)} | {memory.LastReportedBytes:N0} | {memory.ChangeEvents:N0} |");
        m.AppendLine("GPU 記憶體列是追蹤期間觀察到的最後一筆 NewUsageBytes；若 ETW 未提供初始值，不能視為完整的擷取起始/結束差值。").AppendLine();

        if (r.PowerSegments.Count > 0)
        {
            m.AppendLine("## 電源來源分段(Windows 擴充)").AppendLine();
            m.AppendLine("| 來源 | 起點 (s) | 終點 (s) | CPU 平均 % | Delivered Frequency 平均 % 基頻 | 散熱事件 | 最高觀測熱區溫度 |");
            m.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
            foreach (PowerSegmentRow p in r.PowerSegments)
                m.AppendLine($"| {C(p.Source)} | {F(p.StartSec, "F2")} | {F(p.EndSec, "F2")} | {F(p.AverageCpuPercent ?? double.NaN)} | {F(p.AverageDeliveredFrequencyPercent ?? double.NaN)} | {p.ThermalEvents} | {(p.MaxObservedTemperatureC is { } temp ? $"{F(temp)} °C" : "?")} |");
            m.AppendLine();
            m.AppendLine("AC/DC 來源只在觀察到 Kernel-Power 來源事件後標示；Delivered Frequency 依 event 111 的 DurationInUs 做時間加權。AcOnline 與熱區 `_TMP`(0.1 K 換算 °C)欄位語意尚未經實機驗證；熱區溫度是 ACPI 事件樣本，不保證代表 CPU 封裝溫度。").AppendLine();
        }
        m.AppendLine("## C-state / Core Parking").AppendLine();
        m.AppendLine($"- **Core Parking 擷取**:{(r.ProcessorIdleParkingMonitoringEnabled ? "已啟用" : "未啟用/未知")};ParkCore {r.CoreParkEvents} 次、UnparkCore {r.CoreUnparkEvents} 次");
        m.AppendLine("- **C-state 說明**:下表是 CPU 從 idle thread 切回工作執行緒時，CSwitch 記錄的 PreviousCState 原始值分布；它代表 idle loop 中最後進入的狀態，不是各 C-state 停留時間，也未映射成 C1/C2 等名稱。");
        m.AppendLine("| PreviousCState (raw) | Idle exit 次數 | 佔比 |").AppendLine("|---:|---:|---:|");
        if (r.CStateExits.Count == 0) m.AppendLine("| ? | 0 | ? |");
        foreach (CStateExitRow c in r.CStateExits)
            m.AppendLine($"| {c.PreviousCState} | {c.ExitCount:N0} | {F(c.PercentOfObservedExits)}% |");
        m.AppendLine();
        m.AppendLine($"- **Idle-state residency**:配對 {r.CStateResidencyCoreCount} 核心 start/stop accounting snapshots，平均觀測窗 {F(r.CStateResidencyWindowSeconds ?? double.NaN, "F2")} s；數值為跨核心累積時間。");
        m.AppendLine("| Idle-state raw index | Residency (core-ms) | 佔觀測 idle residency | cores |").AppendLine("|---:|---:|---:|---:|");
        if (r.CStateResidency.Count == 0) m.AppendLine("| ? | ? | ? | 0 |");
        foreach (CStateResidencyRow c in r.CStateResidency)
            m.AppendLine($"| {c.IdleStateIndex} | {F(c.ResidencyMs)} | {F(c.PercentOfObservedIdleMs)}% | {c.CoreCount} |");
        m.AppendLine("Processor-Power event 19 的累積 TotalTime 以 start/stop 差值計算；這些仍是平台 raw idle-state index，未假設等同 C1/C2。").AppendLine();
        m.AppendLine("### 每核心 Parked 區間").AppendLine();
        m.AppendLine("| Group | Core | 類型 | 起點 (s) | 終點 (s) | 時長 (ms) | 結束事件已觀察 |").AppendLine("|---:|---:|---|---:|---:|---:|---|");
        if (r.CoreParkingIntervals.Count == 0) m.AppendLine("| ? | ? | ? | ? | ? | ? | ? |");
        foreach (CoreParkingIntervalRow p in r.CoreParkingIntervals.Take(200))
            m.AppendLine($"| {p.Group} | {p.Core} | {p.Mode} | {F(p.StartSec, "F3")} | {F(p.EndSec, "F3")} | {F(p.DurationMs)} | {(p.EndObserved ? "是" : "否（追蹤結束截斷）")} |");
        if (r.CoreParkingIntervals.Count > 200)
            m.AppendLine($"| … | … | … | … | … | … | Markdown 僅顯示前 200 筆；完整清單共 {r.CoreParkingIntervals.Count:N0} 筆，見 JSON |");
        m.AppendLine();

        m.AppendLine("## Kernel Queue 等待（WrQueue）").AppendLine();
        m.AppendLine("此處統計 KWAIT_REASON `WrQueue` 的執行緒等待區間；可能包含 IOCP，但不是 IOCP 專屬證據。等待時間表示執行緒正在等 kernel queue，不代表封包佇列深度或 backlog；封包 enqueue/dequeue 延遲需應用程式層 instrumentation。").AppendLine();
        m.AppendLine("| 行程 | PID | 執行緒數 | 等待段數 | 累積等待 (ms) | P95 (ms) | 最大 (ms) |")
            .AppendLine("|---|---:|---:|---:|---:|---:|---:|");
        if (r.KernelQueueWaits.Count == 0) m.AppendLine("| ? | ? | 0 | 0 | 0 | ? | ? |");
        foreach (KernelQueueWaitRow wait in r.KernelQueueWaits.Take(100))
            m.AppendLine($"| {C(wait.Process)} | {wait.Pid} | {wait.ThreadCount:N0} | {wait.WaitCount:N0} | {F(wait.TotalMs)} | {F(wait.P95Ms)} | {F(wait.MaxMs)} |");
        if (r.KernelQueueWaits.Count > 100)
            m.AppendLine($"| … | … | … | … | … | … | Markdown 僅顯示前 100 個行程；完整清單共 {r.KernelQueueWaits.Count:N0} 筆，見 JSON |");
        m.AppendLine();

        m.AppendLine("## USB 裝置與端點活動").AppendLine();
        m.AppendLine("USB Headers ETW 可按裝置/endpoint 列出 URB 次數、傳輸位元組、方向與錯誤；HID 傳輸可作滑鼠活動代理，但不解碼移動/點擊內容。這不是 USB bus utilization；裝置描述/VID/PID/Port path 也不一定等於 Device Manager 顯示名稱。").AppendLine();
        m.AppendLine("| 裝置 | VID/PID | Port path | USB class | Endpoint | Transfer | 方向 | URB | bytes/s | 失敗 | 非 Interrupt 延遲 P95 (ms) |")
            .AppendLine("|---|---|---|---|---|---|---|---:|---:|---:|---:|");
        if (r.UsbEndpointActivities.Count == 0) m.AppendLine("| ? | ? | ? | ? | ? | ? | ? | 0 | ? | 0 | ? |");
        foreach (UsbEndpointActivityRow endpoint in r.UsbEndpointActivities.Take(200))
            m.AppendLine($"| {C(endpoint.Device)} | {C(endpoint.HardwareId.Length > 0 ? endpoint.HardwareId : "—")} | {C(endpoint.PortPath.Length > 0 ? endpoint.PortPath : "—")} | {C(endpoint.DeviceClass)} | {C(endpoint.Endpoint)} | {C(endpoint.TransferType)} | {C(endpoint.Direction)} | {endpoint.TransferCount:N0} | {F(endpoint.BytesPerSecond)} | {endpoint.FailedTransferCount:N0} | {F(endpoint.P95TransferMs ?? double.NaN)} |");
        if (r.UsbEndpointActivities.Count > 200)
            m.AppendLine($"| … | … | … | … | … | … | … | … | … | … | Markdown 僅顯示前 200 筆；JSON 保留全部 {r.UsbEndpointActivities.Count:N0} 筆 |");
        m.AppendLine();
        m.AppendLine("### USB/HID/Audio/Camera 驅動 DPC/ISR").AppendLine();
        m.AppendLine("依已解析的驅動模組列出 DPC/ISR；控制器驅動可能同時服務多個 USB 裝置，僅是模組層級關聯，不能單獨歸因到某一台裝置。").AppendLine();
        m.AppendLine("| 模組 | DPC ms | ISR ms | 次數 | 最長 us | ≥1 ms |").AppendLine("|---|---:|---:|---:|---:|---:|");
        if (r.DeviceStackDrivers.Count == 0) m.AppendLine("| 未觀察到已知 USB/HID 驅動模組 | ? | ? | 0 | ? | 0 |");
        foreach (DriverRow driver in r.DeviceStackDrivers)
            m.AppendLine($"| {C(driver.Module)} | {F(driver.DpcMs)} | {F(driver.IsrMs)} | {driver.Count:N0} | {F(driver.MaxUs)} | {driver.Over1ms:N0} |");
        m.AppendLine();

        m.AppendLine("## Webcam UVC / Frame Server").AppendLine();
        m.AppendLine($"UVC frame events 共 {r.CameraVideoFrameCount:N0} 筆、BytesCopied {r.CameraVideoBytesCopied:N0} bytes；只記錄影格/串流統計，不還原影像。").AppendLine();
        m.AppendLine("| 相機 | VID/PID | Stream | Samples | 平均 FPS | Requests | Input | Output | Dropped |")
            .AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|");
        if (r.CameraStreams.Count == 0)
            m.AppendLine($"| ? | ? | ? | 0 | ? | ? | ? | ? | ? |");
        foreach (CameraStreamActivityRow stream in r.CameraStreams.Take(100))
            m.AppendLine($"| {C(stream.Device)} | {C(stream.HardwareId.Length > 0 ? stream.HardwareId : "—")} | {(stream.StreamId?.ToString() ?? "—")} | {stream.Samples:N0} | {F(stream.AverageFramesPerSecond)} | {N(stream.Requests)} | {N(stream.Input)} | {N(stream.Output)} | {N(stream.Dropped)} |");
        if (r.CameraStreams.Count > 100)
            m.AppendLine($"| … | … | … | … | … | … | … | … | … | JSON 保留全部 {r.CameraStreams.Count:N0} 筆 |");
        m.AppendLine(r.CameraVideoFrameCount > 0 || r.CameraStreams.Any(stream => stream.Samples > 0)
            ? "已觀察到相機串流/frame 活動；只代表活動時間相關，不證明其造成系統負載。"
            : r.CameraMonitoringEnabled
                ? "Camera provider 已啟用；若沒有 stream/frame，請在擷取期間保持相機預覽或錄影。"
                : "Camera provider 未啟用或既有 ETL 無擷取中繼資料；相機資料可能未收集。");
        m.AppendLine();
        m.AppendLine("USB Audio class 裝置若有 URB endpoint 會列在 USB 表；內建喇叭則使用音訊引擎 Pump/glitch 資料，但目前未將 PumpInstance 對應到實體播放端點。").AppendLine();

        m.AppendLine("## 磁碟拓樸與 Windows 裝置對應").AppendLine();
        if (r.StorageTopologyError is { Length: > 0 })
            m.AppendLine($"- **磁碟拓樸讀取限制**:{C(r.StorageTopologyError)}");
        m.AppendLine("| Disk number | Device Manager 名稱 | Vendor | Model | Bus | Volume / mount point |");
        m.AppendLine("|---:|---|---|---|---|---|");
        if (r.StorageTopology.Count == 0)
            m.AppendLine("| ? | ? | ? | ? | ? | 未提供擷取 metadata 或沒有可讀取的磁碟拓樸 |");
        foreach (StorageDiskSnapshot disk in r.StorageTopology)
        {
            string volumes = string.Join("; ", disk.Volumes.Select(volume =>
            {
                string mounts = volume.MountPaths.Length == 0 ? "(no mount path)" : string.Join(", ", volume.MountPaths);
                return $"{mounts} [{volume.VolumeName}; offset {volume.StartingOffsetBytes:N0}; extent {volume.SizeBytes:N0} bytes]";
            }));
            m.AppendLine($"| {disk.DiskNumber} | {C(disk.DeviceManagerName)} | {C(disk.Vendor)} | {C(disk.Model)} | {C(disk.BusType)} | {C(volumes)} |");
        }
        m.AppendLine("Disk number 由 ETW DiskIO 對應到 Windows 實體/虛擬磁碟介面；Volume extents 連結 volume mount point。RAID、Storage Spaces、VHD 或 USB bridge 顯示的是 Windows 儲存堆疊所見裝置，未必是最底層實體媒體。").AppendLine();

        m.AppendLine("## 相機串流期間的 FileIO / DiskIO").AppendLine();
        FileIoDiskCorrelationSummary correlation = r.FileIoDiskCorrelation;
        m.AppendLine($"- FileIO 有 IRP/FileObject 的事件：{correlation.FileIoEventsWithIrp:N0}/{correlation.FileIoEventsWithFileObject:N0}；DiskIO：{correlation.DiskIoOperations:N0} 筆（IRP {correlation.DiskIoWithIrp:N0}、FileObject {correlation.DiskIoWithFileObject:N0}）。以 IRP 配對 {correlation.MatchedByIrp:N0} 筆、僅以 FileObject 配對 {correlation.MatchedByFileObject:N0} 筆，仍未配對 {correlation.UnmatchedDiskIoWithIdentity:N0} 筆。未配對不代表沒有對應檔案，表示 ETW 欄位不足以建立可靠連結。");
        m.AppendLine("| 配對類型 | 行程 | FileIO 路徑/名稱 | Disk | DiskIO | bytes | 累積延遲 (ms) | P95 (ms) | FileIO 時差 P95 (ms) |")
            .AppendLine("|---|---|---|---:|---:|---:|---:|---:|---:|");
        if (correlation.Links.Count == 0) m.AppendLine("| ? | ? | ? | ? | 0 | 0 | 0 | ? | ? |");
        foreach (FileIoDiskLinkRow link in correlation.Links.Take(100))
            m.AppendLine($"| {link.MatchType} | {C(link.Process)} ({link.Pid}) | {C(link.FilePath)} | {link.Disk} | {link.DiskOperations:N0} | {link.Bytes:N0} | {F(link.TotalLatencyMs)} | {F(link.P95LatencyMs)} | {F(link.FileIoTimeDeltaP95Ms)} |");
        m.AppendLine("FileName 是 ETW 回報值，可能只有 basename 或不完整路徑。IRP 候選須有可配對的 FileIO 開始／結束、時間重疊且 FileObject 相容；FileObject 列僅代表路徑候選，並非同一 I/O request。時間、IRP 和指標仍可能受事件遺失及重用影響，不能單獨證明相機因果。FileIO 行程以操作 TTID 及有效執行緒生命週期推導，缺資料時為 unknown。").AppendLine();
        m.AppendLine("下表把 FileIO 事件與 DiskIO issuing-thread 資料標記在相機 stream 活躍時間窗；FileIO 依 EventID/Opcode 分列，bytes 為 Read/Write 的 IoSize 請求量，不是實際完成量，且未去重。FileIO 檔案位移與 DiskIO 磁碟位移不可直接相等比較。相機時間窗重疊只是關聯線索，不等於相機造成 I/O。").AppendLine();
        m.AppendLine("| 行程 | 檔案路徑 | EventID | Opcode | FileIO events | 請求 bytes | 相機期間 events | 相機期間請求 bytes |")
            .AppendLine("|---|---|---:|---:|---:|---:|---:|---:|");
        if (r.FileIoActivities.Count == 0) m.AppendLine("| ? | ? | ? | ? | 0 | 0 | 0 | 0 |");
        foreach (FileIoActivityRow file in r.FileIoActivities.Take(100))
            m.AppendLine($"| {C(file.Process)} ({file.Pid}) | {C(file.Path)} | {file.EventId} | {file.Opcode} | {file.EventCount:N0} | {file.RawByteCount:N0} | {file.CameraWindowEventCount:N0} | {file.CameraWindowRawByteCount:N0} |");
        if (r.FileIoActivities.Count > 100)
            m.AppendLine($"| … | … | … | … | … | … | … | … | Markdown 僅顯示前 100 筆；JSON 保留全部 {r.FileIoActivities.Count:N0} 筆 |");
        m.AppendLine();
        m.AppendLine("| 行程 | Disk | FileIO 路徑 | 配對狀態 | DiskIO 次數 | bytes | 累積延遲 (ms) | P95 (ms) |")
            .AppendLine("|---|---:|---|---|---:|---:|---:|---:|");
        if (r.CameraDiskIoActivities.Count == 0) m.AppendLine("| ? | ? | ? | ? | 0 | 0 | 0 | ? |");
        foreach (CameraDiskIoRow io in r.CameraDiskIoActivities.Take(100))
            m.AppendLine($"| {C(io.Process)} ({io.Pid}) | {io.Disk} | {C(io.FilePath)} | {io.MatchType} | {io.Operations:N0} | {io.Bytes:N0} | {F(io.TotalLatencyMs)} | {F(io.P95LatencyMs)} |");
        m.AppendLine("FileIO/DiskIO 需以 `--focus devices,disk,fileio` 擷取；`fileio` 焦點不會額外啟用高成本的 SystemCall/ALPC 深度事件。").AppendLine();

        m.AppendLine("## Off-CPU Waiting 堆疊分類").AppendLine();
        m.AppendLine($"- **兜底 Waiting**:{r.OffCpuWaitingCount:N0} 段、累積執行緒等待 {F(r.OffCpuWaitingMs)} ms；等待執行緒恢復執行時的 CSwitch switch-in 堆疊對應 {r.OffCpuMatchedStackCount:N0} 段。");
        m.AppendLine("- **解讀限制**:以等待執行緒下一次 switch-in(恢復執行)的整條堆疊模組**推測**其剛結束的等待原因；不是函式符號或因果證明。整條堆疊只命中單一類別才分類，命中多個類別互相衝突、或未命中堆疊/模組者保留為「未知」，且「有分類堆疊」只計入已分類者。需以 `--stacks` 擷取。");
        m.AppendLine("| 等待類別 | 等待段數 | 累積等待時間 (ms) | 兜底 Waiting 時間占比 | 有分類堆疊 | 主要模組 |").AppendLine("|---|---:|---:|---:|---:|---|");
        foreach (OffCpuWaitRow w in r.OffCpuWaits)
            m.AppendLine($"| {C(w.Category)} | {w.WaitCount:N0} | {F(w.WaitMs)} | {F(w.PercentOfWaitingMs)}% | {w.MatchedStackCount:N0} | {C(w.TopModules.Length > 0 ? w.TopModules : "—")} |");
        m.AppendLine();

        m.AppendLine("## 問題清單").AppendLine();
        AppendFindingSection(m, "症狀（SLO 違反）", r.Findings.Where(f => f.IsSymptom).ToList());
        AppendFindingSection(m, "證據層（資源與原因）", r.Findings.Where(f => !f.IsSymptom).ToList());

        m.AppendLine("## 資源健康度(USE)").AppendLine();
        m.AppendLine("| 資源 | U 使用率 | S 飽和度 | E 錯誤 | 判定 | 備註 |").AppendLine("|---|---|---|---|---|---|");
        foreach (UseRow u in r.Use) m.AppendLine($"| {C(u.Resource)} | {C(u.Utilization)} | {C(u.Saturation)} | {C(u.Errors)} | {StatusName(u.Status)} | {C(u.Note)} |");
        m.AppendLine();
        m.AppendLine("### 網卡鏈路利用率與 Loopback").AppendLine();
        m.AppendLine("以下數據來自 live capture 的 Windows 網卡 counters；RX/TX 分別以該介面回報的 link speed 為分母，列出平均與區間峰值。Loopback counters 獨立列出，不計算外部鏈路百分比。TCP/IP ETW 的行程 throughput 仍可能包含 loopback，且不會冒充 per-NIC 歸因。Link speed 是驅動/介面回報值；Wi-Fi 百分比不是 airtime/PHY utilization，虛擬介面亦可能與底層介面重疊。").AppendLine();
        if (r.NetworkTopologyError is { Length: > 0 })
            m.AppendLine($"- **網卡 counter 讀取限制**:{C(r.NetworkTopologyError)}");
        m.AppendLine("| 介面 | Index | 類型 | 狀態 | counter interval | RX (B/s) | TX (B/s) | RX 利用率 avg/peak | TX 利用率 avg/peak | Link speed (Mbps) | 備註 |")
            .AppendLine("|---|---:|---|---|---:|---:|---:|---:|---:|---:|---|");
        if (r.NetworkInterfaces.Count == 0)
            m.AppendLine("| ? | ? | ? | ? | 0 | ? | ? | ? | ? | ? | 沒有 live capture 網卡 metadata |");
        foreach (NetworkInterfaceUsageRow networkInterface in r.NetworkInterfaces.Take(100))
        {
            string utilization(double? average, double? peak) =>
                $"{F(average ?? double.NaN)}% / {F(peak ?? double.NaN)}%";
            string speed = networkInterface.LinkSpeedBitsPerSecond is { } bitsPerSecond
                ? F(bitsPerSecond / 1_000_000.0)
                : "?";
            string name = networkInterface.IsLoopback
                ? $"{networkInterface.Name} (Loopback)"
                : networkInterface.Name;
            string note = string.Join("; ", new[]
            {
                networkInterface.IsLoopback ? "loopback 不計外部鏈路利用率" : "",
                networkInterface.Note,
            }.Where(value => value.Length > 0));
            m.AppendLine($"| {C(name)} | {networkInterface.InterfaceIndex} | {C(networkInterface.InterfaceType)} | {C(networkInterface.OperationalStatus)} | " +
                $"{networkInterface.ValidIntervals:N0} | {F(networkInterface.ReceiveBytesPerSecond ?? double.NaN, "F0")} | " +
                $"{F(networkInterface.TransmitBytesPerSecond ?? double.NaN, "F0")} | " +
                $"{utilization(networkInterface.AverageReceiveUtilizationPercent, networkInterface.PeakReceiveUtilizationPercent)} | " +
                $"{utilization(networkInterface.AverageTransmitUtilizationPercent, networkInterface.PeakTransmitUtilizationPercent)} | {speed} | {C(note)} |");
        }
        if (r.NetworkInterfaces.Count > 100)
            m.AppendLine($"僅列出前 100 個介面；JSON 保留全部 {r.NetworkInterfaces.Count:N0} 筆。");
        m.AppendLine("rate 由相鄰約 1 秒 counter delta 計算；counter reset/index 變動區間會略過。若 link speed 在區間兩端不同，利用率以較低的回報值估算；平均/峰值只涵蓋有效且 link speed 已知的區間，沒有有效樣本或速度時顯示 ?。不將多個 virtual/physical interface 相加，以免重複計算。").AppendLine();

        m.AppendLine("## 關鍵路徑(RED)").AppendLine();
        m.AppendLine("| 路徑 | Rate | Errors | Duration | 判定 | 備註 |").AppendLine("|---|---|---|---|---|---|");
        foreach (RedRow d in r.Red) m.AppendLine($"| {C(d.Path)} | {C(d.Rate)} | {C(d.Errors)} | {C(d.Duration)} | {StatusName(d.Status)} | {C(d.Note)} |");
        m.AppendLine();

        m.AppendLine("## 應用啟動到首幀").AppendLine();
        m.AppendLine($"追蹤內啟動 {r.ApplicationStartup.Starts} 次；首幀可量測 {r.ApplicationStartup.FirstPresentCount} 次；未觀測首幀 {r.ApplicationStartup.NoFirstPresentCount} 次；P50 {F(r.ApplicationStartup.MedianMs ?? double.NaN)} ms / P95 {F(r.ApplicationStartup.P95Ms ?? double.NaN)} ms。");
        m.AppendLine("首幀以 DxgKrnl 首個 Present 為圖形應用代理；未觀測 Present 不直接判為失敗，逾時門檻尚未校準。").AppendLine();
        m.AppendLine("| 行程 | 啟動時間 (s) | 建立→首個映像 (ms) | 映像載入區間 (ms) | 最後映像→首幀 (ms) | 啟動→首幀 (ms) | 結果 |")
            .AppendLine("|---|---:|---:|---:|---:|---:|---|");
        foreach (ApplicationStartupRow startup in r.ApplicationStarts.Take(100))
            m.AppendLine($"| {C(startup.Name)} ({startup.Pid}) | {F(startup.StartSec)} | {F(startup.CreationToFirstImageMs ?? double.NaN)} | {F(startup.ImageLoadWindowMs ?? double.NaN)} | {F(startup.LastImageToFirstPresentMs ?? double.NaN)} | {F(startup.StartupMs ?? double.NaN)} | {(startup.FirstPresentObserved ? "已觀測首幀" : "未觀測（不代表失敗）")} |");
        if (r.ApplicationStarts.Count > 100) m.AppendLine().AppendLine($"僅列出前 100 次啟動；JSON 保留全部 {r.ApplicationStarts.Count} 筆。");
        m.AppendLine();

        m.AppendLine("## 行程影響(前 15 名)").AppendLine();
        m.AppendLine("「拖慢別人」是近似值：CPU 佔用依同核心佔用比例分攤(上限為該行程 on-CPU 時間)，加上鎖持有回推；跨受害者可能重疊，角色「疑似延誤他人」不是因果證明。").AppendLine();
        m.AppendLine("| 行程 | 角色 | CPU % | Running % | Profile CPU % | Profile 樣本 | 火焰圖 | 拖慢別人 ms | 被拖慢 ms | 等 CPU | 分頁 | 磁碟 | 鎖 | 被中斷 | 限速 |");
        m.AppendLine("|---|---|---:|---:|---:|---:|---:|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach (ProcessRow p in r.Processes.Take(15))
            m.AppendLine($"| {C(p.Name)} ({p.Pid}) | {C(p.Role)} | {F(p.CpuPercent)} | {F(p.RunningPercent)} | {F(p.ProfileCpuPercent)} | {p.ProfileSamples:N0} | {(p.ProfileGraphId is null ? "—" : "見 HTML")} | {F(p.ImposedMs, "F0")} | {F(p.SufferedMs, "F0")} | {F(p.RunnableMs, "F0")} | {F(p.PagingMs, "F0")} | {F(p.DiskMs, "F0")} | {F(p.LockMs, "F0")} | {F(p.InterruptedMs, "F0")} | {F(p.ThrottledMs, "F0")} |");
        m.AppendLine();

        m.AppendLine("## On-CPU Profile 火焰圖").AppendLine();
        if (r.MachineProfile is null) m.AppendLine("沒有 Profile 樣本；擷取時加上 `--profile`。");
        else
        {
            m.AppendLine($"樣本 {r.ProfileSampleCount:N0}；精確匹配堆疊 {r.ProfileMatchedStackCount:N0}；解析函式符號 {r.ProfileResolvedSymbolCount:N0} 個唯一位址。CPU % 由約 1 ms 採樣估算；未解析 frame 顯示模組+位移。符號只使用本機映像/PDB，不連線外部符號伺服器。").AppendLine();
            m.AppendLine("| 全機常見 folded stack | 樣本 |").AppendLine("|---|---:|");
            foreach (FoldedProfileStack stack in r.MachineProfile.FoldedStacks.Take(20))
                m.AppendLine($"| `{C(stack.Stack)}` | {stack.Samples:N0} |");
            m.AppendLine();
            m.AppendLine("HTML 報告包含可展開的全機與高採樣行程 SVG 火焰圖；JSON 的 `FoldedStacks` 保存摺疊堆疊資料。");
        }
        m.AppendLine();

        m.AppendLine("## 驅動程式 DPC/ISR(前 10 名)").AppendLine();
        m.AppendLine("| 模組 | DPC ms | ISR ms | 次數 | 最長 µs | ≥1 ms 次數 | 單核最高 % |").AppendLine("|---|---|---|---|---|---|---|");
        foreach (DriverRow d in r.Drivers.Take(10))
            m.AppendLine($"| {C(d.Module)} | {F(d.DpcMs)} | {F(d.IsrMs)} | {d.Count:N0} | {F(d.MaxUs)} | {d.Over1ms:N0} | {F(d.MaxCorePercent, "F2")} |");
        m.AppendLine();

        m.AppendLine("## 已排除").AppendLine();
        if (r.Healthy.Count == 0) m.AppendLine("(無)");
        foreach (Check c in r.Healthy) m.AppendLine($"- **{c.Name}**:{c.Result}");
        m.AppendLine();

        m.AppendLine("## 未涵蓋").AppendLine();
        if (r.Gaps.Count == 0) m.AppendLine("(無)");
        foreach (Gap g in r.Gaps) m.AppendLine($"- **{g.Area}**:缺 {g.Missing};{g.HowToEnable}");
        m.AppendLine();

        m.AppendLine("## Provider 欄位驗證").AppendLine();
        m.AppendLine("事件為零可能只是測試期間未觸發；需同時檢查欄位解碼數，不能單靠事件數判定 provider 正常。").AppendLine();
        m.AppendLine("| Provider／來源 | 狀態 | 原因 | 事件數 | 有效 payload 樣本 | 詳情 |").AppendLine("|---|---|---|---:|---:|---|");
        foreach (ProviderValidationRow provider in r.ProviderValidation)
            m.AppendLine($"| {C(provider.Provider)} | {provider.State} | {C(provider.Reason)} | {provider.EventCount:N0} | {provider.PayloadSamples:N0} | {C(provider.Detail)} |");
        m.AppendLine();
        return m.ToString();
    }

    private static void AppendFindingSection(StringBuilder m, string title, List<Finding> findings)
    {
        m.AppendLine($"### {title} ({findings.Count})").AppendLine();
        if (findings.Count == 0)
        {
            m.AppendLine("(無)").AppendLine();
            return;
        }
        m.AppendLine("| # | 嚴重度 | 問題 | 症狀 | 資源 | 信心 | SLO 扣分 |")
            .AppendLine("|---|---|---|---|---|---|---:|");
        int i = 0;
        foreach (Finding f in findings)
            m.AppendLine($"| {++i} | {SevName(f.Severity)} | {C(f.Title)} | {C(f.Symptom)} | {C(f.Resource)} | {ConfName(f.Confidence)} | {(f.SloDeduction is { } deduction ? F(deduction) : "—")} |");
        m.AppendLine();

        i = 0;
        foreach (Finding f in findings)
        {
            m.AppendLine($"#### {++i}. [{SevName(f.Severity)}] {f.Title}").AppendLine();
            m.AppendLine($"- **分類**:{f.Symptom} × {f.Resource} × {f.Mechanism}");
            if (f.SloDeduction is { } scoreDeduction) m.AppendLine($"- **SLO 扣分**:{F(scoreDeduction)}");
            m.AppendLine($"- **信心**:{ConfName(f.Confidence)}({f.ConfidenceReason})");
            m.AppendLine($"- **方法**:{f.Method}");
            m.AppendLine($"- **摘要**:{f.Summary}");
            if (!string.IsNullOrWhiteSpace(f.Recommendation)) m.AppendLine($"- **建議**:{f.Recommendation}");
            AppendParties(m, "加害者", f.Culprits);
            AppendParties(m, "受害者", f.Victims);
            if (f.Evidence.Count > 0)
            {
                m.AppendLine().AppendLine("證據:").AppendLine();
                foreach (string e in f.Evidence) m.AppendLine($"- {e}");
            }
            if (f.Windows.Count > 0)
            {
                const int MaxWindows = 10;
                m.AppendLine().AppendLine($"時段(共 {f.Windows.Count} 個{(f.Windows.Count > MaxWindows ? $",列出前 {MaxWindows} 個" : "")}):").AppendLine();
                foreach (TimeWindow w in f.Windows.Take(MaxWindows)) m.AppendLine($"- {F(w.StartSec, "F2")}–{F(w.EndSec, "F2")} s:{w.Note}");
            }
            m.AppendLine();
        }
    }

    private static void AppendParties(StringBuilder m, string label, List<Party> parties)
    {
        if (parties.Count == 0) return;
        m.AppendLine($"- **{label}**:" + string.Join("、", parties.Select(p =>
            $"{p.Name}({F(p.Value)} {p.Unit}{(string.IsNullOrEmpty(p.Note) ? "" : ";" + p.Note)})")));
    }

}
