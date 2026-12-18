using System.Globalization;
using System.Net;
using System.Text;

namespace ConsoleApp_SystemHealth;

/// <summary>產生單一、自包含(無外部資源、無 script)的 HTML 健檢報告。</summary>
internal static class HtmlReport
{
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    private static string F(double v, string fmt = "F1") => double.IsNaN(v) ? "—" : v.ToString(fmt, CultureInfo.InvariantCulture);

    private static string SevName(Severity s) => s switch
    {
        Severity.Critical => "嚴重", Severity.High => "高", Severity.Medium => "中", Severity.Low => "低", _ => "資訊",
    };
    private static string ConfName(Confidence c) => c switch { Confidence.High => "高", Confidence.Medium => "中", _ => "低" };
    private static string StatusName(Status s) => s switch { Status.Ok => "正常", Status.Warn => "注意", Status.Bad => "異常", _ => "未量測" };

    public static string Build(HealthReport r)
    {
        StringBuilder h = new();
        h.Append("""
<!DOCTYPE html>
<html lang="zh-Hant"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>系統健檢報告</title>
<style>
:root{--fg:#1f2328;--muted:#59636e;--bg:#fff;--panel:#f6f8fa;--border:#d1d9e0;--crit:#a40e26;--high:#d1242f;--med:#bc4c00;--low:#9a6700;--info:#0969da;--ok:#1a7f37;--warn:#bf8700;--bad:#cf222e;--unk:#8c959f}
@media (prefers-color-scheme:dark){:root{--fg:#e6edf3;--muted:#9198a1;--bg:#0d1117;--panel:#151b23;--border:#3d444d;--crit:#ff7b72;--high:#f85149;--med:#f0883e;--low:#d29922;--info:#58a6ff;--ok:#3fb950;--warn:#d29922;--bad:#f85149;--unk:#6e7681}}
body{font-family:"Segoe UI","Microsoft JhengHei",sans-serif;color:var(--fg);background:var(--bg);margin:0;padding:24px;line-height:1.5}
main{max-width:1200px;margin:auto}h1{margin:0 0 4px}h2{border-bottom:1px solid var(--border);padding-bottom:4px;margin-top:32px}
.muted{color:var(--muted)}nav a{margin-right:12px;color:var(--info)}
.kpis{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:12px;margin:16px 0}
.kpi{background:var(--panel);border:1px solid var(--border);border-radius:8px;padding:10px 12px}.kpi b{display:block;font-size:1.4em}
.score{font-size:2.6em;font-weight:700}
table{border-collapse:collapse;width:100%;font-size:.92em}th,td{border-bottom:1px solid var(--border);padding:6px 8px;text-align:left;vertical-align:top}
th{background:var(--panel)}.scroll{overflow-x:auto}
details.f{border:1px solid var(--border);border-left-width:6px;border-radius:6px;margin:8px 0;padding:0 12px;background:var(--panel)}
details.f>summary{cursor:pointer;padding:10px 0;font-weight:600}
.sev{display:inline-block;min-width:3em;text-align:center;border-radius:4px;color:#fff;padding:0 6px;margin-right:8px;font-size:.85em}
.s4{border-left-color:var(--crit)}.s3{border-left-color:var(--high)}.s2{border-left-color:var(--med)}.s1{border-left-color:var(--low)}.s0{border-left-color:var(--info)}
.b4{background:var(--crit)}.b3{background:var(--high)}.b2{background:var(--med)}.b1{background:var(--low)}.b0{background:var(--info)}
.axes{display:flex;flex-wrap:wrap;gap:6px;margin:4px 0 8px}.axes span{border:1px solid var(--border);border-radius:12px;padding:0 8px;font-size:.85em}
.st{font-weight:600}.st-Ok{color:var(--ok)}.st-Warn{color:var(--warn)}.st-Bad{color:var(--bad)}.st-Unknown{color:var(--unk)}
ul{margin:4px 0 8px;padding-left:20px}svg text{fill:var(--fg);font-size:11px}
</style></head><body><main>
""");
        h.Append($"<h1>系統健檢報告</h1><p class=\"muted\">{E(Path.GetFileName(r.TracePath))} · 開始 {r.TraceStart:yyyy-MM-dd HH:mm:ss} · 長度 {F(r.DurationSeconds)} 秒 · {r.Cores} 核心" +
                 (r.MemoryGb > 0 ? $" · {F(r.MemoryGb)} GB" : "") + $" · {r.ProcessCount} 個行程</p>");
        h.Append("<nav aria-label=\"目錄\"><a href=\"#findings\">問題清單</a><a href=\"#timeline\">時間軸</a><a href=\"#use\">USE</a><a href=\"#red\">RED</a><a href=\"#procs\">行程</a><a href=\"#drivers\">驅動程式</a><a href=\"#healthy\">已排除</a><a href=\"#gaps\">未涵蓋</a></nav>");

        h.Append("<div class=\"kpis\">");
        h.Append($"<div class=\"kpi\"><span class=\"muted\">健康分數</span><b class=\"score\">{(r.HealthScore is { } s ? F(s, "F0") : "N/A")}</b><span class=\"muted\">{E(r.ScoreNote)}</span></div>");
        int[] counts = [.. Enumerable.Range(0, 5).Select(i => r.Findings.Count(f => (int)f.Severity == i))];
        h.Append($"<div class=\"kpi\"><span class=\"muted\">發現</span><b>{r.Findings.Count(f => f.Severity > Severity.Info)} 項</b>嚴重 {counts[4]} · 高 {counts[3]} · 中 {counts[2]} · 低 {counts[1]}</div>");
        foreach (var (k, v) in r.Kpi) h.Append($"<div class=\"kpi\"><span class=\"muted\">{E(k)}</span><b>{E(v)}</b></div>");
        h.Append("</div>");

        h.Append("<h2 id=\"findings\">問題清單(依影響排序)</h2>");
        if (r.Findings.Count == 0) h.Append("<p>沒有發現問題。</p>");
        int n = 0;
        foreach (Finding f in r.Findings)
        {
            int sev = (int)f.Severity;
            h.Append($"<details class=\"f s{sev}\"{(n++ < 3 ? " open" : "")}><summary><span class=\"sev b{sev}\">{SevName(f.Severity)}</span>{E(f.Title)}</summary>");
            h.Append($"<div class=\"axes\"><span>症狀:{E(f.Symptom)}</span><span>資源:{E(f.Resource)}</span><span>機制:{E(f.Mechanism)}</span><span>方法:{E(f.Method)}</span><span>信心:{ConfName(f.Confidence)}</span></div>");
            h.Append($"<p>{E(f.Summary)}</p>");
            if (f.ConfidenceReason.Length > 0) h.Append($"<p class=\"muted\">信心依據:{E(f.ConfidenceReason)}</p>");
            Parties(h, "加害者 / 原因", f.Culprits);
            Parties(h, "受害者", f.Victims);
            if (f.Evidence.Count > 0)
            {
                h.Append("<b>證據</b><ul>");
                foreach (string e in f.Evidence) h.Append($"<li>{E(e)}</li>");
                h.Append("</ul>");
            }
            if (f.Windows.Count > 0)
                h.Append("<p><b>時間窗</b>:" + string.Join("、", f.Windows.Take(12).Select(w => $"{F(w.StartSec, "F2")}–{F(w.EndSec, "F2")}s({E(w.Note)})")) + "</p>");
            if (f.Recommendation.Length > 0) h.Append($"<p><b>建議</b>:{E(f.Recommendation)}</p>");
            h.Append("</details>");
        }

        h.Append("<h2 id=\"timeline\">時間軸熱圖</h2><p class=\"muted\">每格為該時段的最大值;顏色深淺:綠=正常、黃=注意、紅=異常。下方標記為 RED 症狀與事件(滑鼠停留可看說明)。</p>");
        Heatmap(h, r);

        h.Append("<h2 id=\"use\">USE:資源健康度</h2><div class=\"scroll\"><table><tr><th>資源</th><th>使用率 (U)</th><th>飽和度 (S)</th><th>錯誤 (E)</th><th>狀態</th><th>備註</th></tr>");
        foreach (UseRow u in r.Use)
            h.Append($"<tr><td>{E(u.Resource)}</td><td>{E(u.Utilization)}</td><td>{E(u.Saturation)}</td><td>{E(u.Errors)}</td><td class=\"st st-{u.Status}\">{StatusName(u.Status)}</td><td class=\"muted\">{E(u.Note)}</td></tr>");
        h.Append("</table></div>");

        h.Append("<h2 id=\"red\">RED:關鍵路徑</h2><p class=\"muted\">自動辨識的使用者可感受路徑。Rate=頻率、Errors=逾時/卡頓、Duration=延遲分佈。</p><div class=\"scroll\"><table><tr><th>路徑</th><th>Rate</th><th>Errors</th><th>Duration</th><th>狀態</th><th>備註</th></tr>");
        if (r.Red.Count == 0) h.Append("<tr><td colspan=\"6\">沒有偵測到可分析的路徑。</td></tr>");
        foreach (RedRow x in r.Red)
            h.Append($"<tr><td>{E(x.Path)}</td><td>{E(x.Rate)}</td><td>{E(x.Errors)}</td><td>{E(x.Duration)}</td><td class=\"st st-{x.Status}\">{StatusName(x.Status)}</td><td class=\"muted\">{E(x.Note)}</td></tr>");
        h.Append("</table></div>");

        h.Append("<h2 id=\"procs\">行程:加害者與受害者</h2><p class=\"muted\">造成他人等待 = 佔用 CPU 使他人排隊 + 持有鎖使他人等待(TSA 喚醒鏈回推)。受到延誤 = 自身在等 CPU/分頁/磁碟/鎖/中斷/配額的時間。</p>");
        h.Append("<div class=\"scroll\"><table><tr><th>行程</th><th>CPU %</th><th>造成他人等待 (ms)</th><th>受到延誤 (ms)</th><th>等 CPU</th><th>分頁</th><th>磁碟</th><th>鎖</th><th>被中斷</th><th>配額</th><th>角色</th></tr>");
        foreach (ProcessRow p in r.Processes)
            h.Append($"<tr><td>{E(p.Name)} ({p.Pid})</td><td>{F(p.CpuPercent, "F2")}</td><td>{F(p.ImposedMs, "F0")}</td><td>{F(p.SufferedMs, "F0")}</td><td>{F(p.RunnableMs, "F0")}</td><td>{F(p.PagingMs, "F0")}</td><td>{F(p.DiskMs, "F0")}</td><td>{F(p.LockMs, "F0")}</td><td>{F(p.InterruptedMs, "F0")}</td><td>{F(p.ThrottledMs, "F0")}</td><td>{E(p.Role)}</td></tr>");
        h.Append("</table></div>");

        h.Append("<h2 id=\"drivers\">驅動程式 DPC/ISR</h2><div class=\"scroll\"><table><tr><th>模組</th><th>DPC (ms)</th><th>ISR (ms)</th><th>次數</th><th>最長 (µs)</th><th>≥ 1 ms 次數</th><th>單核佔比</th></tr>");
        if (r.Drivers.Count == 0) h.Append("<tr><td colspan=\"7\">沒有 DPC/ISR 資料。</td></tr>");
        foreach (DriverRow d in r.Drivers.Take(20))
            h.Append($"<tr><td>{E(d.Module)}</td><td>{F(d.DpcMs)}</td><td>{F(d.IsrMs)}</td><td>{d.Count}</td><td>{F(d.MaxUs, "F0")}</td><td>{d.Over1ms}</td><td>{F(d.MaxCorePercent, "F2")}%</td></tr>");
        h.Append("</table></div>");

        h.Append("<h2 id=\"healthy\">已檢查且正常</h2><ul>");
        foreach (Check c in r.Healthy) h.Append($"<li><b>{E(c.Name)}</b>:{E(c.Result)}</li>");
        h.Append("</ul>");

        h.Append("<h2 id=\"gaps\">未涵蓋範圍</h2><p class=\"muted\">以下項目因追蹤缺少資料而無法判斷(USE 表中的「?」)。</p><div class=\"scroll\"><table><tr><th>分析項目</th><th>缺少的事件</th><th>如何開啟</th></tr>");
        foreach (Gap g in r.Gaps) h.Append($"<tr><td>{E(g.Area)}</td><td>{E(g.Missing)}</td><td><code>{E(g.HowToEnable)}</code></td></tr>");
        h.Append("</table></div>");
        h.Append("<p class=\"muted\">方法論:Brendan Gregg USE Method / TSA Method / Off-CPU Analysis,Tom Wilkie RED Method。</p></main></body></html>");
        return h.ToString();
    }

    private static void Parties(StringBuilder h, string title, List<Party> parties)
    {
        if (parties.Count == 0) return;
        h.Append($"<b>{E(title)}</b><ul>");
        foreach (Party p in parties)
            h.Append($"<li>{E(p.Name)} <span class=\"muted\">[{E(p.Kind)}]</span> — {F(p.Value)} {E(p.Unit)}{(p.Note is { Length: > 0 } note ? $"({E(note)})" : "")}</li>");
        h.Append("</ul>");
    }

    private static void Heatmap(StringBuilder h, HealthReport r)
    {
        if (r.Heat.Count == 0) return;
        int bins = r.Heat[0].Values.Length;
        int cols = Math.Min(bins, 150);
        double per = bins / (double)cols;
        const int labelW = 130, cellH = 18, width = 900;
        double cellW = (width - labelW) / (double)cols;
        var kinds = r.Markers.Select(m => m.Kind).Distinct().ToList();
        int height = (r.Heat.Count + kinds.Count) * (cellH + 2) + 24;
        h.Append($"<div class=\"scroll\"><svg role=\"img\" aria-label=\"資源壓力時間熱圖\" viewBox=\"0 0 {width} {height}\" width=\"100%\" style=\"min-width:700px\">");
        int y = 0;
        foreach (HeatRow row in r.Heat)
        {
            h.Append($"<text x=\"0\" y=\"{y + 13}\">{E(row.Label)}</text>");
            for (int c = 0; c < cols; c++)
            {
                int b0 = (int)(c * per), b1 = Math.Max(b0 + 1, (int)((c + 1) * per));
                double v = 0;
                for (int b = b0; b < b1 && b < row.Values.Length; b++) v = Math.Max(v, row.Values[b]);
                string color = v >= row.BadAt ? "var(--bad)" : v >= row.WarnAt ? "var(--warn)" : "var(--ok)";
                double opacity = v >= row.WarnAt ? 0.9 : 0.1 + 0.5 * Math.Min(1, v / Math.Max(1e-9, row.WarnAt));
                double start = b0 * r.BinSeconds;
                h.Append($"<rect x=\"{F(labelW + c * cellW, "F1")}\" y=\"{y}\" width=\"{F(cellW + 0.3, "F2")}\" height=\"{cellH}\" fill=\"{color}\" fill-opacity=\"{F(opacity, "F2")}\"><title>{E(row.Label)} {F(start, "F1")}s:{F(v * 100)}%</title></rect>");
            }
            y += cellH + 2;
        }
        double total = bins * r.BinSeconds;
        foreach (string kind in kinds)
        {
            h.Append($"<text x=\"0\" y=\"{y + 13}\">▲ {E(kind)}</text>");
            string color = kind switch { "即時逾時" => "var(--crit)", "畫面卡頓" => "var(--high)", "程式啟動" => "var(--info)", _ => "var(--warn)" };
            foreach (Marker m in r.Markers.Where(m => m.Kind == kind).Take(400))
            {
                double x = labelW + m.Sec / total * (width - labelW);
                h.Append($"<rect x=\"{F(x, "F1")}\" y=\"{y + 2}\" width=\"2\" height=\"{cellH - 4}\" fill=\"{color}\"><title>{F(m.Sec, "F2")}s {E(m.Label)}</title></rect>");
            }
            y += cellH + 2;
        }
        for (int i = 0; i <= 5; i++)
        {
            double x = labelW + i * (width - labelW) / 5.0;
            h.Append($"<text x=\"{F(Math.Min(x, width - 30), "F0")}\" y=\"{y + 14}\">{F(total * i / 5, "F0")}s</text>");
        }
        h.Append("</svg></div>");
    }
}
