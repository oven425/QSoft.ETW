using System.Globalization;
using System.Text;

namespace ConsoleApp_SystemHealth;

/// <summary>把 <see cref="RunRecord"/> 輸出成 Markdown,方便直接閱讀與跨次比對(diff)。</summary>
internal static class MarkdownReport
{
    private static string F(double v, string fmt = "F1") => double.IsNaN(v) ? "—" : v.ToString(fmt, CultureInfo.InvariantCulture);

    // 表格儲存格內不可有換行或未跳脫的 |。
    private static string C(string? s) => string.IsNullOrEmpty(s) ? "—" : s.Replace("\r", "").Replace("\n", " ").Replace("|", "\\|");

    private static string SevName(Severity s) => s switch
    {
        Severity.Critical => "嚴重", Severity.High => "高", Severity.Medium => "中", Severity.Low => "低", _ => "資訊",
    };
    private static string ConfName(Confidence c) => c switch { Confidence.High => "高", Confidence.Medium => "中", _ => "低" };
    private static string StatusName(Status s) => s switch { Status.Ok => "✓ 正常", Status.Warn => "△ 注意", Status.Bad => "✗ 異常", _ => "? 未量測" };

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
        int[] counts = [.. Enumerable.Range(0, 5).Select(i => r.Findings.Count(f => (int)f.Severity == i))];
        m.AppendLine($"- **發現**:{r.Findings.Count(f => f.Severity > Severity.Info)} 項(嚴重 {counts[4]}、高 {counts[3]}、中 {counts[2]}、低 {counts[1]})");
        foreach (var (k, v) in r.Kpi) m.AppendLine($"- **{k}**:{v}");
        m.AppendLine();

        m.AppendLine("## 問題清單").AppendLine();
        if (r.Findings.Count == 0) m.AppendLine("沒有發現問題。").AppendLine();
        else
        {
            m.AppendLine("| # | 嚴重度 | 問題 | 症狀 | 資源 | 信心 |").AppendLine("|---|---|---|---|---|---|");
            int i = 0;
            foreach (Finding f in r.Findings)
                m.AppendLine($"| {++i} | {SevName(f.Severity)} | {C(f.Title)} | {C(f.Symptom)} | {C(f.Resource)} | {ConfName(f.Confidence)} |");
            m.AppendLine();

            i = 0;
            foreach (Finding f in r.Findings)
            {
                m.AppendLine($"### {++i}. [{SevName(f.Severity)}] {f.Title}").AppendLine();
                m.AppendLine($"- **分類**:{f.Symptom} × {f.Resource} × {f.Mechanism}");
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

        m.AppendLine("## 資源健康度(USE)").AppendLine();
        m.AppendLine("| 資源 | U 使用率 | S 飽和度 | E 錯誤 | 判定 | 備註 |").AppendLine("|---|---|---|---|---|---|");
        foreach (UseRow u in r.Use) m.AppendLine($"| {C(u.Resource)} | {C(u.Utilization)} | {C(u.Saturation)} | {C(u.Errors)} | {StatusName(u.Status)} | {C(u.Note)} |");
        m.AppendLine();

        m.AppendLine("## 關鍵路徑(RED)").AppendLine();
        m.AppendLine("| 路徑 | Rate | Errors | Duration | 判定 | 備註 |").AppendLine("|---|---|---|---|---|---|");
        foreach (RedRow d in r.Red) m.AppendLine($"| {C(d.Path)} | {C(d.Rate)} | {C(d.Errors)} | {C(d.Duration)} | {StatusName(d.Status)} | {C(d.Note)} |");
        m.AppendLine();

        m.AppendLine("## 行程影響(前 15 名)").AppendLine();
        m.AppendLine("| 行程 | 角色 | CPU % | 拖慢別人 ms | 被拖慢 ms | 等 CPU | 分頁 | 磁碟 | 鎖 | 被中斷 | 限速 |");
        m.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (ProcessRow p in r.Processes.Take(15))
            m.AppendLine($"| {C(p.Name)} ({p.Pid}) | {C(p.Role)} | {F(p.CpuPercent)} | {F(p.ImposedMs, "F0")} | {F(p.SufferedMs, "F0")} | {F(p.RunnableMs, "F0")} | {F(p.PagingMs, "F0")} | {F(p.DiskMs, "F0")} | {F(p.LockMs, "F0")} | {F(p.InterruptedMs, "F0")} | {F(p.ThrottledMs, "F0")} |");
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
        return m.ToString();
    }

    private static void AppendParties(StringBuilder m, string label, List<Party> parties)
    {
        if (parties.Count == 0) return;
        m.AppendLine($"- **{label}**:" + string.Join("、", parties.Select(p =>
            $"{p.Name}({F(p.Value)} {p.Unit}{(string.IsNullOrEmpty(p.Note) ? "" : ";" + p.Note)})")));
    }
}
