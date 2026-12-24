using QSoft.ETW;

namespace ConsoleApp_SystemHealth;

internal sealed partial class Analyzer
{
    private double Sec(long t) => Math.Clamp((t - _m.Start) / (double)TimeSpan.TicksPerSecond, 0, _dur);

    /// <summary>連續超過門檻的 bin 合併成時間窗。</summary>
    private List<(int From, int To)> Windows(Func<int, bool> bad, int minBins = 1)
    {
        List<(int, int)> result = [];
        int start = -1;
        for (int b = 0; b <= _m.Bins; b++)
        {
            bool isBad = b < _m.Bins && bad(b);
            if (isBad && start < 0) start = b;
            else if (!isBad && start >= 0)
            {
                if (b - start >= minBins) result.Add((start, b - 1));
                start = -1;
            }
        }
        return result;
    }

    private TimeWindow Window((int From, int To) w, string note) =>
        new(Sec(_m.BinStart(w.From)), Math.Min(_dur, Sec(_m.BinStart(w.To + 1))), note);

    private string P(uint pid) => _id.Label(pid, _m.End);
    private string P(ProcessIdentity process) =>
        _id.Label(process.Pid, process.StartTicks == long.MinValue ? _m.Start : process.StartTicks);

    private HashSet<uint>? _self;

    /// <summary>本工具(與啟動它的 dotnet 主機)自身的行程:擷取期間讀寫 ETW 緩衝區的負載不應列為加害者。</summary>
    private bool IsSelf(uint pid)
    {
        if (_self is null)
        {
            var tool = _t.Processes.Where(p => p.Name.StartsWith("ConsoleApp_SystemHealth", StringComparison.OrdinalIgnoreCase)).ToList();
            _self = _t.SelfProcessId is { } selfPid ? [selfPid] : [];
            foreach (ProcRec p in tool) _self.Add(p.Pid);
            foreach (ProcRec p in tool)
                if (_t.Processes.Any(x => x.Pid == p.ParentPid && x.Name.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))) _self.Add(p.ParentPid);
        }
        return _self.Contains(pid);
    }

    // [分類] Evidence | 資料: 各 USE/RED/TSA 規則的量測結果 | 分母: 由個別規則定義 | 判讀: findings 用於症狀或證據層解釋,不直接計入 SLO 分數
    private void Rules(List<Finding> findings, List<Check> healthy)
    {
        RuleRealtime(findings, healthy);
        RuleFrames(findings, healthy);
        RuleCpu(findings, healthy);
        RuleWakeLatency(findings, healthy);
        RuleInterrupts(findings, healthy);
        RuleMemory(findings, healthy);
        RuleDisk(findings, healthy);
        RuleLocks(findings, healthy);
        RuleThrottle(findings, healthy);
        RuleGpu(findings, healthy);
        RuleTdr(findings, healthy);
        RuleAudioEngine(findings, healthy);
        RuleUsb(findings, healthy);
        RuleNetwork(findings, healthy);
        RuleWlan(findings, healthy);
        RulePnP(findings, healthy);
        RuleUiResponsiveness(findings, healthy);
        RuleFrequency(findings, healthy);
        RuleProcessStarts(findings, healthy);
        RuleWakeStorms(findings, healthy);
        RuleWmi(findings, healthy);
        MergeCausalGraph(findings);
        RuleQuality(findings);
    }

    internal static double? RetransmitPerSendEvent(int retransmits, int sends) =>
        sends <= 0 ? null : retransmits / (double)sends;

    // [分類] RED-Rate | 資料: 同一週期工作啟動時間 union | 分母: 啟動後活躍區間秒數 | 判讀: 相鄰啟動間隔 > maxGap 視為暫停並切段,重疊行程的活躍時間只計一次
    internal static double ActiveSeconds(IEnumerable<IEnumerable<long>> activationGroups, long traceStart, long traceEnd,
        long maxGapTicks = TimeSpan.TicksPerSecond)
    {
        List<(long Start, long End)> intervals = [];
        foreach (IEnumerable<long> activation in activationGroups)
        {
            long[] times = activation.OrderBy(t => t).ToArray();
            if (times.Length == 0) continue;
            long segmentStart = times[0];
            for (int i = 1; i <= times.Length; i++)
            {
                if (i < times.Length && times[i] - times[i - 1] <= maxGapTicks) continue;
                intervals.Add((Math.Max(traceStart, segmentStart), Math.Min(traceEnd, times[i - 1])));
                if (i < times.Length) segmentStart = times[i];
            }
        }
        intervals = intervals.Where(i => i.End > i.Start).OrderBy(i => i.Start).ToList();
        long union = 0;
        long start = long.MinValue, end = long.MinValue;
        foreach (var (s, e) in intervals)
        {
            if (start == long.MinValue) { start = s; end = e; }
            else if (s <= end) end = Math.Max(end, e);
            else { union += end - start; start = s; end = e; }
        }
        if (start != long.MinValue) union += end - start;
        return union <= 0 ? 0 : union / (double)TimeSpan.TicksPerSecond;
    }

    private static double SharedCauseShare(Finding a, Finding b)
    {
        double best = 0;
        foreach (Party left in a.Culprits.Where(c => c.Value > 0))
        {
            double leftTotal = a.Culprits.Where(c => c.Kind == left.Kind && c.Unit == left.Unit && c.Value > 0)
                .Sum(c => c.Value);
            foreach (Party right in b.Culprits.Where(c => c.Value > 0 &&
                         c.Name == left.Name && c.Kind == left.Kind))
            {
                double rightTotal = b.Culprits.Where(c => c.Kind == right.Kind && c.Unit == right.Unit && c.Value > 0)
                    .Sum(c => c.Value);
                best = Math.Max(best, Math.Min(left.Value / leftTotal, right.Value / rightTotal));
            }
        }
        return best;
    }

    private static double TimeWindowOverlapShare(Finding a, Finding b)
    {
        List<(double Start, double End)> left = MergeWindows(a.Windows);
        List<(double Start, double End)> right = MergeWindows(b.Windows);
        double leftDuration = left.Sum(w => w.End - w.Start);
        double rightDuration = right.Sum(w => w.End - w.Start);
        if (leftDuration <= 0 || rightDuration <= 0) return 0;
        double overlap = 0;
        int i = 0, j = 0;
        while (i < left.Count && j < right.Count)
        {
            overlap += Math.Max(0, Math.Min(left[i].End, right[j].End) - Math.Max(left[i].Start, right[j].Start));
            if (left[i].End < right[j].End) i++;
            else j++;
        }
        if (a.SloDimensions.Count > 0 && b.SloDimensions.Count == 0) return overlap / leftDuration;
        if (b.SloDimensions.Count > 0 && a.SloDimensions.Count == 0) return overlap / rightDuration;
        return Math.Min(overlap / leftDuration, overlap / rightDuration);
    }

    private static List<(double Start, double End)> MergeWindows(IEnumerable<TimeWindow> windows)
    {
        List<(double Start, double End)> merged = [];
        foreach (TimeWindow window in windows.Where(w => w.EndSec > w.StartSec).OrderBy(w => w.StartSec))
        {
            if (merged.Count > 0 && window.StartSec <= merged[^1].End)
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, window.EndSec));
            else
                merged.Add((window.StartSec, window.EndSec));
        }
        return merged;
    }

    private static void MergeFinding(Finding root, Finding finding, double causeShare, double timeShare)
    {
        if ((int)finding.Severity > (int)root.Severity) root.Severity = finding.Severity;
        if ((int)finding.Confidence < (int)root.Confidence)
        {
            root.Confidence = finding.Confidence;
            root.ConfidenceReason = "因果圖合併包含較低信心的關聯證據；共享 culprit 與時間重疊不等同因果證明。";
        }
        foreach (SloDimension dimension in finding.SloDimensions)
            if (!root.SloDimensions.Contains(dimension)) root.SloDimensions.Add(dimension);
        root.Evidence.Add($"因果圖關聯:{finding.Title}（主要 culprit 份額 {causeShare:P0}、時間窗重疊 {timeShare:P0}）");
        root.Evidence.AddRange(finding.Evidence.Take(4).Select(e => "  " + e));
        foreach (Party culprit in finding.Culprits)
            if (!root.Culprits.Any(c => c.Name == culprit.Name && c.Kind == culprit.Kind))
                root.Culprits.Add(culprit with { Note = $"{culprit.Note}(來自:{finding.Title})".TrimStart() });
        foreach (Party victim in finding.Victims)
            if (!root.Victims.Any(v => v.Name == victim.Name && v.Kind == victim.Kind))
                root.Victims.Add(victim);
        foreach (TimeWindow window in finding.Windows)
            if (!root.Windows.Contains(window)) root.Windows.Add(window);
    }

    // [分類] Evidence | 資料: finding 的 culprit 份額與實際時間窗重疊 | 分母: 同類 culprit 貢獻與症狀 union 時長(非症狀間取較小比例) | 判讀: 兩項皆至少 50%,無窗或僅傳遞鏈不合併
    internal static void MergeCausalGraph(List<Finding> findings)
    {
        if (findings.Count < 2) return;
        Finding[] nodes = [.. findings];
        bool[,] edges = new bool[nodes.Length, nodes.Length];
        List<(int Left, int Right, double CauseShare, double TimeShare)> candidates = [];
        for (int i = 0; i < nodes.Length; i++)
            for (int j = i + 1; j < nodes.Length; j++)
            {
                double causeShare = SharedCauseShare(nodes[i], nodes[j]);
                double timeShare = TimeWindowOverlapShare(nodes[i], nodes[j]);
                if (causeShare < 0.5 || timeShare < 0.5) continue;
                edges[i, j] = edges[j, i] = true;
                candidates.Add((i, j, causeShare, timeShare));
            }

        int[] parent = [.. Enumerable.Range(0, nodes.Length)];
        int Find(int item)
        {
            while (parent[item] != item)
            {
                parent[item] = parent[parent[item]];
                item = parent[item];
            }
            return item;
        }
        foreach (var edge in candidates.OrderByDescending(e => Math.Min(e.CauseShare, e.TimeShare)))
        {
            int leftRoot = Find(edge.Left), rightRoot = Find(edge.Right);
            if (leftRoot == rightRoot) continue;
            int[] leftMembers = Enumerable.Range(0, nodes.Length).Where(i => Find(i) == leftRoot).ToArray();
            int[] rightMembers = Enumerable.Range(0, nodes.Length).Where(i => Find(i) == rightRoot).ToArray();
            if (leftMembers.Any(left => rightMembers.Any(right => !edges[left, right]))) continue;
            parent[rightRoot] = leftRoot;
        }

        List<Finding> removed = [];
        foreach (IGrouping<int, int> group in Enumerable.Range(0, nodes.Length).GroupBy(Find).Where(g => g.Count() > 1).ToList())
        {
            int[] members = group.ToArray();
            Finding root = members.Select(i => nodes[i])
                .OrderBy(f => f.SloDimensions.Count == 0 ? 1 : 0)
                .ThenByDescending(f => f.SloDimensions.Count)
                .ThenByDescending(f => f.Severity)
                .ThenByDescending(f => f.Confidence)
                .ThenByDescending(f => f.Culprits.Count)
                .First();
            int rootIndex = members.First(i => ReferenceEquals(nodes[i], root));
            foreach (int i in members)
            {
                Finding child = nodes[i];
                if (child == root) continue;
                int left = Math.Min(rootIndex, i), right = Math.Max(rootIndex, i);
                var edge = candidates.First(e => e.Left == left && e.Right == right);
                MergeFinding(root, child, edge.CauseShare, edge.TimeShare);
                removed.Add(child);
            }
        }
        findings.RemoveAll(removed.Contains);
    }

    // 1. RED:即時週期工作(音訊)逾時
    // [分類] RED-Errors | 資料: 音訊/MMCSS 週期啟動與 deadline miss | 分母: 活躍期間秒數 | 判讀: 音訊 deadline miss 需有可辨識的直接延遲原因
    private void RuleRealtime(List<Finding> findings, List<Check> healthy)
    {
        if (_periodic.Count == 0)
        {
            healthy.Add(new("即時週期工作", _t.Switches.Count == 0 ? "無 CSwitch,無法偵測" : "未偵測到週期性即時執行緒(沒有播放音訊或 MMCSS 工作)"));
            return;
        }
        foreach (var group in _periodic.Where(p => p.Misses.Count > 0).GroupBy(p => p.Process))
        {
            var misses = group.SelectMany(p => p.Misses).OrderBy(m => m.Start).ToList();
            bool audio = group.Any(p => p.AudioLike);
            double activeSeconds = ActiveSeconds(group.Select(p => p.ActivationTimes), _m.Start, _m.End);
            if (activeSeconds <= 0)
                activeSeconds = misses.Min(m => m.Start) == misses.Max(m => m.End)
                    ? _dur
                    : Math.Max(1, (misses.Max(m => m.End) - misses.Min(m => m.Start)) / (double)TimeSpan.TicksPerSecond);
            double perMin = misses.Count / Math.Max(activeSeconds, 1) * 60;
            Severity sev = audio
                ? (misses.Count >= 10 || perMin >= 3 ? Severity.Critical : misses.Count >= 2 ? Severity.High : Severity.Medium)
                : (perMin >= 5 ? Severity.High : Severity.Medium);
            var causes = misses.GroupBy(m => m.Cause).OrderByDescending(g => g.Count()).ToList();
            long processTime = group.Key.StartTicks == long.MinValue ? _m.Start : group.Key.StartTicks;
            string name = _id.ProcessName(group.Key.Pid, processTime);
            Finding f = new()
            {
                Id = $"rt-{group.Key.Pid}-{group.Key.StartTicks}",
                Severity = sev,
                Score = misses.Count * (audio ? 50 : 10),
                Title = audio ? $"音訊可能斷音/爆音:{name} 有 {misses.Count} 次週期逾時" : $"即時週期工作逾時:{name} {misses.Count} 次",
                Symptom = audio ? "聲音斷續、爆音" : "週期性工作延遲(可能造成影音/輸入卡頓)",
                Resource = string.Join(" / ", causes.Take(2).Select(c => c.Key)),
                Mechanism = "週期執行緒未在期限內被喚醒或取得 CPU",
                Confidence = Confidence.Medium,
                ConfidenceReason = _m.HasReady
                    ? "逾時與 TSA 狀態由事件量測;DPC/排程加害者是同核時間窗與佔用比例推論"
                    : "未開 DISPATCHER:只能用時間窗關聯推論原因",
                Method = "RED(Errors=逾時) + TSA + 時間窗關聯",
                Summary = $"偵測到 {group.Count()} 條週期執行緒(週期約 {group.First().PeriodMs:F1} ms),共 {misses.Count} 次超過期限({perMin:F1} 次/分)。" +
                          $"活躍期間約 {activeSeconds:F1} 秒;主要原因:{string.Join("、", causes.Take(3).Select(c => $"{c.Key} {c.Count()} 次"))}。",
                Recommendation = causes[0].Key switch
                {
                    "DPC/ISR 過長" => "更新或停用列出的驅動程式(網路/儲存/ACPI 常見);用 LatencyMon 交叉確認。",
                    "CPU 競爭(排程延遲)" => "檢查加害行程的 CPU 使用;確認音訊應用程式有使用 MMCSS(Pro Audio)。",
                    "分頁(記憶體)" => "增加可用記憶體或關閉大量佔用記憶體的程式。",
                    "CPU 飽和" => "降低同時執行的高負載程式,或延後背景工作。",
                    "程式啟動期間(間接)" => "啟動程式時造成的瞬間負載;檢查該程式啟動時的 CPU/磁碟/DPC 活動。",
                    _ => "開啟 DISPATCHER 與堆疊重新擷取,以找出喚醒來源。",
                },
            };
            if (audio) f.SloDimensions.Add(SloDimension.Audio);
            foreach (var p in group)
                f.Evidence.Add($"{p.Label}:週期 {p.PeriodMs:F1} ms,{p.Activations} 次啟動,{p.Misses.Count} 次逾時" +
                               (double.IsNaN(p.LatencyP99Ms) ? "" : $",喚醒延遲 P99 {Stats.Ms(p.LatencyP99Ms)}"));
            foreach (DeadlineMiss m in misses.Take(8))
                f.Evidence.Add($"{Sec(m.Start):F2}s:間隔 {Stats.Ms(m.GapMs)}" + (double.IsNaN(m.LatencyMs) ? "" : $",喚醒延遲 {Stats.Ms(m.LatencyMs)}") +
                               $" → {m.Cause}({m.Culprit})" + (m.Detail.Length > 0 ? $";{m.Detail}" : ""));
            foreach (var c in misses.Where(m => m.Culprit != "(未知)").GroupBy(m => (m.Culprit, m.CulpritKind)).OrderByDescending(g => g.Count()).Take(5))
                f.Culprits.Add(new(c.Key.Culprit, c.Key.CulpritKind, c.Count(), "次"));
            f.Victims.Add(new(name, "行程", misses.Count, "次逾時"));
            foreach (DeadlineMiss m in misses.Take(20)) f.Windows.Add(new(Sec(m.Start), Sec(m.End), m.Cause));
            findings.Add(f);
        }
        foreach (var p in _periodic.Where(p => p.Misses.Count == 0).Take(3))
            healthy.Add(new($"即時週期:{p.Label}", $"週期 {p.PeriodMs:F1} ms,無逾時"));
    }

    // 2. RED:畫面 Present 卡頓
    // [分類] RED-Duration | 資料: 每個 Present stream 的相鄰間隔 | 分母: stream 活躍時間 | 判讀: 超過雙倍中位間隔視為掉格,背景 stream 不進前景 SLO
    private void RuleFrames(List<Finding> findings, List<Check> healthy)
    {
        if (_t.Gpu is null) return;
        foreach (FrameStream f in _frames)
        {
            if (f.Hitches.Count == 0) { healthy.Add(new($"畫面:{f.Label}", $"{1000 / f.MedianMs:F0} fps,無卡頓")); continue; }
            double activeSeconds = Math.Max(1, f.ActiveSeconds);
            double perMin = f.Hitches.Count / activeSeconds * 60;
            double hitchRate = f.Hitches.Count / (double)Math.Max(1, f.ActiveIntervals);
            bool dwm = f.Label.StartsWith("dwm.exe", StringComparison.OrdinalIgnoreCase);
            Finding x = new()
            {
                Id = $"frame-{f.Process.Pid}-{f.Process.StartTicks}",
                Severity = perMin >= 10 || (dwm && f.Hitches.Count >= 5) ? Severity.High : f.Hitches.Count >= 3 ? Severity.Medium : Severity.Low,
                Score = f.Hitches.Sum(h => h.Ms),
                Title = $"畫面卡頓:{f.Label} {f.Hitches.Count} 次掉格",
                Symptom = dwm ? "整個桌面畫面停頓" : "應用程式畫面卡頓",
                Resource = "GPU/CPU(見時間窗)",
                Mechanism = "Present 間隔超過正常值兩倍",
                Confidence = Confidence.Medium,
                ConfidenceReason = "以 Present 間隔偵測症狀,原因以時間窗關聯推論",
                Method = "RED(Duration=Present 間隔) + 時間窗關聯",
                Summary = $"正常約 {1000 / f.MedianMs:F0} fps(P50 {Stats.Ms(f.MedianMs)}),有 {f.Hitches.Count} 次間隔超過 {Math.Max(f.MedianMs * 2, f.MedianMs + 8):F0} ms,最長 {Stats.Ms(f.Hitches.Max(h => h.Ms))};卡頓 {f.Hitches.Count}/{f.ActiveIntervals} 個活躍間隔({hitchRate:P2}),活躍約 {activeSeconds:F1} 秒(已扣除 ≥1 秒暫停)。",
                Recommendation = "對照下方時間窗的 CPU/DPC/GPU 壓力;若 GPU 引擎接近滿載,降低畫質或關閉其他 GPU 工作。",
            };
            if (f.Hitches.Any(h => IsForegroundAt(f.Process.Pid, h.Start) == true))
                x.SloDimensions.Add(SloDimension.Frame);
            foreach (var h in f.Hitches.OrderByDescending(h => h.Ms).Take(6))
            {
                int b0 = _m.Bin(h.Start), b1 = _m.Bin(h.End);
                x.Evidence.Add($"{Sec(h.Start):F2}s:{Stats.Ms(h.Ms)};CPU 壓力 {Stats.Pct(Range(_m.CpuSome, b0, b1).Max())}、DPC 單核 {Stats.Pct(Range(_m.InterruptMaxCore, b0, b1).Max())}、GPU {Stats.Pct(Range(_gpuBusy, b0, b1).Max())},CPU 最高:{TopCpu(b0, b1)}");
                x.Windows.Add(new(Sec(h.Start), Sec(h.End), $"{h.Ms:F0} ms"));
            }
            x.Victims.Add(new(f.Label, "行程", f.Hitches.Count, "次"));
            findings.Add(x);
        }
    }

    private static IEnumerable<double> Range(double[] a, int b0, int b1)
    {
        for (int b = b0; b <= b1 && b < a.Length; b++) yield return a[b];
        if (b0 >= a.Length) yield return 0;
    }

    // 3. USE:CPU 飽和
    // [分類] USE-Saturation | 資料: runnable union、全核利用率與單核 busy | 分母: bin 時間 / 核心容量 | 判讀: some-only 壓力不得標成全核或單核飽和
    private void RuleCpu(List<Finding> findings, List<Check> healthy)
    {
        if (_t.Switches.Count == 0) return;
        bool[] allCoreBins = [.. Enumerable.Range(0, _m.Bins)
            .Select(b => _m.CpuSome[b] >= 0.5 && _cpuUtil[b] >= 0.85)];
        List<(int From, int To)> allCoreWindows = Windows(b => allCoreBins[b]);
        bool[] anySingleCoreBins = SingleCoreSaturationBins(_m.CoreBusyPerBin, _m.CpuSome);
        bool[] singleCoreOnlyBins = [.. Enumerable.Range(0, _m.Bins)
            .Select(b => anySingleCoreBins[b] && !allCoreBins[b])];
        List<(int From, int To)> singleCoreWindows = Windows(b => singleCoreOnlyBins[b]);
        bool saturation = allCoreWindows.Count > 0 || singleCoreWindows.Count > 0;
        bool pressureOnly = !saturation && _m.CpuSome.Average() >= 0.2;
        bool[] saturationBins = [.. Enumerable.Range(0, _m.Bins)
            .Select(b => allCoreBins[b] || singleCoreOnlyBins[b])];
        List<(int From, int To)> windows = saturation
            ? Windows(b => saturationBins[b])
            : pressureOnly ? Windows(b => _m.CpuSome[b] >= 0.2) : [];
        double binSeconds = _m.BinTicks / (double)TimeSpan.TicksPerSecond;
        double badSec = windows.Sum(w => w.To - w.From + 1) * binSeconds;
        double allCoreBadSec = allCoreWindows.Sum(w => w.To - w.From + 1) * _m.BinTicks / (double)TimeSpan.TicksPerSecond;
        double singleCoreBadSec = singleCoreWindows.Sum(w => w.To - w.From + 1) * _m.BinTicks / (double)TimeSpan.TicksPerSecond;
        bool singleCoreMode = allCoreWindows.Count == 0 && singleCoreWindows.Count > 0;
        double some = _m.CpuSome.Average();
        if (badSec < 1 && some < 0.2)
        {
            healthy.Add(new("CPU 飽和", $"some 平均 {Stats.Pct(some)},飽和時間 {badSec:F1} s"));
            return;
        }
        Dictionary<ProcessIdentity, double> culprit = [];
        foreach (var w in windows)
            foreach (var (process, arr) in _m.ProcessCpuPerBin)
                for (int b = w.From; b <= w.To; b++) culprit[process] = culprit.GetValueOrDefault(process) + arr[b];
        Finding f = new()
        {
            Id = pressureOnly ? "cpu-pressure" : "cpu-saturation",
            Severity = pressureOnly ? some >= 0.5 ? Severity.High : Severity.Medium
                : singleCoreMode ? singleCoreBadSec >= Math.Max(10, _dur * 0.1) ? Severity.High : Severity.Medium
                : allCoreBadSec >= Math.Max(10, _dur * 0.1) || some >= 0.3 ? Severity.High : Severity.Medium,
            Score = badSec * 10 + some * 100,
            Title = pressureOnly
                ? $"CPU 壓力:some 平均 {Stats.Pct(some)},有可執行緒排隊但未達核心飽和門檻"
                : singleCoreMode
                ? $"CPU 單核心瓶頸:{badSec:F1} 秒有核心接近滿載且執行緒排隊"
                : allCoreWindows.Count > 0 && singleCoreBadSec > 0
                ? $"CPU 飽和:全核 {allCoreBadSec:F1} 秒、單核瓶頸另有 {singleCoreBadSec:F1} 秒"
                : $"CPU 飽和:{badSec:F1} 秒內所有核心忙碌且有執行緒排隊",
            Symptom = "整體變慢、操作延遲",
            Resource = "CPU",
            Mechanism = pressureOnly ? "有可執行緒排隊，但未達全核或單核飽和條件"
                : singleCoreMode ? "單一核心需求超過該核心容量(排隊)"
                : allCoreWindows.Count > 0 && singleCoreWindows.Count > 0 ? "全核與單核瓶頸均造成執行緒排隊"
                : "需求超過核心數(排隊)",
            Confidence = Confidence.High,
            ConfidenceReason = "由 CSwitch 精確計算使用率與可執行佇列",
            Method = "USE(Utilization + Saturation)",
            Summary = pressureOnly
                ? $"CPU 壓力(some)平均 {Stats.Pct(some)},有排程佇列等待；未觀察到符合全核或單核飽和門檻的時間窗。"
                : singleCoreMode
                ? $"CPU 壓力(some)平均 {Stats.Pct(some)},至少一個核心在相同時間窗忙碌 ≥ 85% 且有排隊,合計 {badSec:F1} 秒。"
                : $"CPU 壓力(some)平均 {Stats.Pct(some)}；全核飽和 {allCoreBadSec:F1} 秒、單核飽和 {singleCoreBadSec:F1} 秒，共 {windows.Count} 個飽和時段合計 {badSec:F1} 秒。",
            Recommendation = "檢查加害行程是否為預期工作;背景工作可降低優先權或改到閒置時段。",
        };
        foreach (var (process, ticks) in culprit.Where(kv => !IsSelf(kv.Key.Pid)).OrderByDescending(kv => kv.Value).Take(5))
            f.Culprits.Add(new(P(process), "行程", Stats.TicksToMs((long)ticks) / 1000, "CPU 秒"));
        if (_t.Stacks.Count > 0)
            f.Evidence.Add("擷取時開啟了呼叫堆疊(--stacks):System 行程與本工具的 CPU 含堆疊回溯與事件寫入的追蹤開銷,本工具已從加害者排除。");
        foreach (var (victim, ticks) in _m.OccupantBlame.Where(kv => kv.Key.Culprit.Pid != 0).GroupBy(kv => kv.Key.Victim)
                     .Select(g => (g.Key, g.Sum(kv => kv.Value))).OrderByDescending(x => x.Item2).Take(5))
            f.Victims.Add(new(P(victim), "行程", Stats.TicksToMs(ticks), "ms 等 CPU"));
        HashSet<(int From, int To)> addedWindows = [];
        foreach ((int From, int To) w in allCoreWindows.Concat(singleCoreWindows)
                     .GroupBy(w => (w.From, w.To)).Select(g => g.Key)
                     .Concat(pressureOnly ? windows : [])
                     .Distinct()
                     .OrderByDescending(w => w.To - w.From).Take(10))
        {
            if (!addedWindows.Add(w)) continue;
            bool allCore = allCoreWindows.Contains(w);
            bool singleCore = singleCoreWindows.Contains(w);
            string kind = allCore && singleCore ? "全核+單核" : allCore ? "全核" : singleCore ? "單核" : "CPU 壓力";
            f.Windows.Add(Window(w, $"{kind};CPU 最高:{TopCpu(w.From, w.To)}"));
        }
        findings.Add(f);
    }

    // 4. TSA:高優先權執行緒喚醒延遲(核心閒置仍延遲 → 電源管理)
    internal static bool HasMeasuredHealthyWakeLatency(int sampleCount, double p99, int idleDelayCount) =>
        sampleCount >= 100 && p99 < 5 && idleDelayCount < 20;

    // [分類] TSA-Blame | 資料: 高優先權 ReadyThread 與各核心佔用區間 | 分母: wake latency 樣本數 | 判讀: 閒置核心延遲只提示電源管理,不等同直接量得 C-state
    private void RuleWakeLatency(List<Finding> findings, List<Check> healthy)
    {
        if (!_m.HasReady) return;
        double p99 = Stats.Percentile(_hiPriWakeLatSorted, 99);
        var idleDelays = _m.Runnable.Where(r => r.AfterWake && !r.Truncated && r.OccupantTid == 0 && r.End - r.Start >= TimeSpan.TicksPerMillisecond * 2).ToList();
        if (HasMeasuredHealthyWakeLatency(_hiPriWakeLatSorted.Length, p99, idleDelays.Count))
        {
            healthy.Add(new("排程延遲", $"高優先權喚醒延遲 P99 {Stats.Ms(p99)}"));
            return;
        }
        if (idleDelays.Count >= 20)
        {
            int hardParkedWakes = idleDelays.Count(r => CoreParkingSpans.Any(p =>
                p.Group == 0 && p.Core == r.Core && p.Mode == "hard" && p.Start <= r.Start && r.Start < p.End));
            int softParkedWakes = idleDelays.Count(r => CoreParkingSpans.Any(p =>
                p.Group == 0 && p.Core == r.Core && p.Mode == "soft" && p.Start <= r.Start && r.Start < p.End));
            var stateCounts = idleDelays.Where(r => r.PreviousCState.HasValue)
                .GroupBy(r => r.PreviousCState!.Value).OrderBy(g => g.Key)
                .Select(g => $"{g.Key}:{g.Count()}");
            Finding f = new()
            {
                Id = "idle-wake-latency",
                Severity = idleDelays.Count / _dur >= 5 ? Severity.Medium : Severity.Low,
                Score = idleDelays.Count,
                Title = $"核心閒置時仍延遲喚醒:{idleDelays.Count} 次 ≥ 2 ms",
                Symptom = "偶發反應延遲、音訊/輸入不穩",
                Resource = "CPU 電源管理",
                Mechanism = "深層 C-state 退出或核心停駐(core parking)",
                Confidence = Confidence.Medium,
                ConfidenceReason = "TSA 顯示目標核心原本閒置；PreviousCState 是原始 idle-exit 狀態值，Parking 僅在可觀測區間內做時間關聯，不證明因果",
                Method = "TSA(Runnable 拆解)",
                Summary = $"執行緒被喚醒後等了 ≥ 2 ms 才執行,但當時接手的核心是閒置的,共 {idleDelays.Count} 次(最長 {Stats.Ms(idleDelays.Max(r => Stats.TicksToMs(r.End - r.Start)))})。",
                Recommendation = "切換到「最佳效能」電源模式比較;檢查 BIOS C-state 與電源計畫的核心停駐設定。",
            };
            if (stateCounts.Any())
                f.Evidence.Add($"idle-exit PreviousCState raw 分布（state:次數）:{string.Join(", ", stateCounts)}。");
            if (hardParkedWakes + softParkedWakes > 0)
                f.Evidence.Add($"ReadyThread 時核心處於可觀測 parked 區間:{hardParkedWakes} hard、{softParkedWakes} soft；只表示同時出現。");
            foreach (var g in idleDelays.Select(r => _m.ThreadAt(r.Tid, r.Start)?.ProcessIdentity)
                         .Where(p => p is not null).GroupBy(p => p!.Value).OrderByDescending(g => g.Count()).Take(5))
                f.Victims.Add(new(P(g.Key), "行程", g.Count(), "次"));
            findings.Add(f);
        }
        if (!double.IsNaN(p99) && p99 >= 5)
        {
            var top = _m.OccupantBlame.Where(kv => kv.Key.Culprit.Pid != 0).GroupBy(kv => kv.Key.Culprit)
                .Select(g => (Process: g.Key, Ms: Stats.TicksToMs(g.Sum(kv => kv.Value)))).OrderByDescending(x => x.Ms).Take(5).ToList();
            Finding f = new()
            {
                Id = "wake-latency",
                Severity = p99 >= 20 ? Severity.High : Severity.Medium,
                Score = p99,
                Title = $"高優先權執行緒喚醒延遲 P99 {Stats.Ms(p99)}",
                Symptom = "互動反應延遲",
                Resource = "CPU 排程",
                Mechanism = "被喚醒後等待 CPU",
                Confidence = Confidence.Medium,
                ConfidenceReason = "ReadyThread → CSwitch 精確量測等待時間;佔用者依各 runnable 區間內的 CPU 使用比例分攤",
                Method = "RED(Duration) + TSA",
                Summary = $"優先權 ≥ 13 的執行緒喚醒後 P50 {Stats.Ms(Stats.Percentile(_hiPriWakeLatSorted, 50))}、P99 {Stats.Ms(p99)} 才取得 CPU。",
                Recommendation = "檢查同時段佔用 CPU 的行程(疑似延誤者;分攤值為近似,非因果證明)是否以過高優先權執行。",
            };
            f.SloDimensions.Add(SloDimension.Wake);
            foreach (var (process, ms) in top) f.Culprits.Add(new(P(process), "行程", ms, "ms 造成他人等待(近似分攤)"));
            findings.Add(f);
        }
    }

    // 5. USE:DPC/ISR
    // [分類] USE-Utilization | 資料: DPC/ISR 執行時間與每核心負載 | 分母: 核心時間 | 判讀: 門檻依最長延遲與熱區時間窗
    private void RuleInterrupts(List<Finding> findings, List<Check> healthy)
    {
        if (_t.Interrupts.Count == 0) return;
        long span = _m.End - _m.Start;
        double total = _m.CoreInterruptTicks.Sum() / (double)span / _m.Cores;
        var longOnes = _drivers.Where(d => d.MaxUs >= 1000).ToList();
        var hotWindows = Windows(b => _m.InterruptMaxCore[b] >= 0.25);
        if (longOnes.Count == 0 && hotWindows.Count == 0 && total < 0.05)
        {
            healthy.Add(new("DPC/ISR", $"佔 CPU {Stats.Pct(total)},最長 {Stats.Ms(_drivers.Select(d => d.MaxUs).DefaultIfEmpty(0).Max() / 1000)}"));
            return;
        }
        double maxUs = _drivers.Max(d => d.MaxUs);
        Finding f = new()
        {
            Id = "dpc-isr",
            Severity = maxUs >= 4000 || hotWindows.Count > 0 ? Severity.High : longOnes.Count > 0 ? Severity.Medium : Severity.Low,
            Score = maxUs / 100 + hotWindows.Count * 5,
            Title = $"驅動程式 DPC/ISR 過長:最長 {Stats.Ms(maxUs / 1000)}" + (longOnes.Count > 0 ? $"({longOnes[0].Module} 等 {longOnes.Count} 個)" : ""),
            Symptom = "音訊爆音、滑鼠/畫面頓一下",
            Resource = "CPU(中斷層)",
            Mechanism = "驅動程式在高 IRQL 執行過久,阻擋同核心所有執行緒",
            Confidence = _mods.HasKernelImages ? Confidence.High : Confidence.Medium,
            ConfidenceReason = _mods.HasKernelImages ? "DPC/ISR 精確時間 + 驅動模組對應" : "缺少核心映像載入事件,無法對應驅動名稱",
            Method = "USE(Saturation=單次執行時間、單核佔比)",
            Summary = $"DPC/ISR 共佔 CPU {Stats.Pct(total)};≥ 1 ms 的有 {_drivers.Sum(d => d.Over1ms)} 次;單核佔比超過 25% 的時段 {hotWindows.Count} 個。",
            Recommendation = "更新列出的驅動程式(Wi-Fi、網卡、儲存、ACPI、GPU 常見);Microsoft 建議 DPC < 100 µs。",
        };
        foreach (DriverRow d in _drivers.OrderByDescending(d => d.MaxUs).Take(6))
            f.Culprits.Add(new(d.Module, "驅動程式", d.MaxUs / 1000, "ms 最長", $"總 {d.DpcMs + d.IsrMs:F0} ms,{d.Count} 次,≥1 ms {d.Over1ms} 次"));
        foreach (var w in hotWindows.Take(10)) f.Windows.Add(Window(w, $"單核 DPC/ISR {Stats.Pct(Range(_m.InterruptMaxCore, w.From, w.To).Max())}"));
        findings.Add(f);
    }

    // 6. USE:記憶體
    // [分類] USE-Saturation | 資料: hard fault、可用記憶體與 paging wait | 分母: 追蹤時間 / 實體記憶體 | 判讀: fault 數量本身不是停頓,需有等待證據
    private void RuleMemory(List<Finding> findings, List<Check> healthy)
    {
        double some = _m.PagingSome.Average();
        double peak = _m.PagingSome.Max();
        double faultRate = _t.HardFaults.Count / _dur;
        double availMin = double.NaN;
        if (_t.Memory.Count > 0 && _t.Metadata.UsableMemorySizeBytes > 0)
            availMin = _t.Memory.Min(m => m.AvailablePages) / (_t.Metadata.UsableMemorySizeBytes / 4096.0);
        bool lowMem = !double.IsNaN(availMin) && availMin < 0.1;
        if (some < 0.02 && peak < 0.3 && !lowMem)
        {
            if (_t.MemoryMonitoringEnabled || _t.Memory.Count > 0 || _t.HardFaults.Count > 0)
                healthy.Add(new("記憶體", $"分頁停頓 {Stats.Pct(some)},hard fault {faultRate:F1}/s" + (double.IsNaN(availMin) ? "" : $",可用最低 {Stats.Pct(availMin)}")));
            return;
        }
        Finding f = new()
        {
            Id = "memory",
            Severity = some >= 0.1 || peak >= 0.6 || (!double.IsNaN(availMin) && availMin < 0.05) ? Severity.High : Severity.Medium,
            Score = some * 1000 + faultRate,
            Title = $"記憶體壓力:分頁停頓 {Stats.Pct(some)}(峰值 {Stats.Pct(peak)})",
            Symptom = "切換程式或開新程式時卡頓",
            Resource = "記憶體",
            Mechanism = "工作集被換出,存取時須從磁碟讀回(hard fault)",
            Confidence = _t.HardFaults.Count > 0 ? Confidence.High : Confidence.Medium,
            ConfidenceReason = _t.HardFaults.Count > 0 ? "HardFault 事件 + TSA 分頁等待" : "只有 wait reason,沒有 hard fault 事件",
            Method = "USE(Saturation=分頁停頓)+ TSA",
            Summary = $"hard fault {faultRate:F1}/s" + (double.IsNaN(availMin) ? "" : $",可用記憶體最低 {Stats.Pct(availMin)}") + "。",
            Recommendation = "關閉佔用大量記憶體的程式或增加 RAM;確認分頁檔位於 SSD。",
        };
        foreach (var g in _m.Threads.Values.GroupBy(t => t.ProcessIdentity).Select(g => (g.Key, Ms: g.Sum(t => Stats.TicksToMs(t.Time[(int)TState.Paging]))))
                     .Where(x => x.Ms > 0).OrderByDescending(x => x.Ms).Take(6))
            f.Victims.Add(new(P(g.Key), "行程", g.Ms, "ms 分頁等待"));
        foreach (var w in Windows(b => _m.PagingSome[b] >= 0.3).Take(10)) f.Windows.Add(Window(w, "分頁停頓"));
        findings.Add(f);
    }

    // 7. USE/RED:磁碟
    // [分類] USE-Duration | 資料: 觀測到的磁碟 I/O 延遲分布與裝置 busy | 分母: DiskIo completion 樣本 | 判讀: busy 單獨不代表使用者可感延遲
    private void RuleDisk(List<Finding> findings, List<Check> healthy)
    {
        if (_diskObservedCount < 20) return;
        double p95 = Stats.Percentile(_diskWorstLatSorted, 95), p99 = Stats.Percentile(_diskWorstLatSorted, 99);
        var busy = Windows(b => _diskBusy[b] >= 0.95, 3);
        if (p95 < 50 && p99 < 200)
        {
            healthy.Add(new("磁碟", $"最差裝置延遲 P95 {Stats.Ms(p95)},{_diskObservedCount / _dur:F1} IOPS"));
            return;
        }
        Finding f = new()
        {
            Id = "disk",
            Severity = p99 >= 200 || p95 >= 100 ? Severity.High : Severity.Medium,
            Score = p95,
            Title = $"磁碟 #{_diskWorstDevice} 延遲偏高:P95 {Stats.Ms(p95)}、P99 {Stats.Ms(p99)}",
            Symptom = "開啟檔案/程式緩慢、短暫凍結",
            Resource = "磁碟",
            Mechanism = busy.Count > 0 ? "裝置忙碌/並行度飽和" : "單次 I/O 回應慢",
            Confidence = Confidence.High,
            ConfidenceReason = "DiskIo 完成事件的回應時間",
            Method = "USE(Saturation) + RED(Duration)",
            Summary = $"{_diskObservedCount} 次 I/O,{_t.Disk.Where(d => d.End >= _m.Start && d.End <= _m.End).Sum(d => (double)d.Size) / 1024 / 1024:F0} MB;最忙裝置飽和時段 {busy.Count} 個。",
            Recommendation = "找出大量 I/O 的行程(防毒掃描、更新、索引);檢查磁碟健康與剩餘空間。",
        };
        foreach (var (process, bytes) in _diskBytesByPid.OrderByDescending(kv => kv.Value).Take(5))
            f.Culprits.Add(new(process.Pid == uint.MaxValue ? "(未知/系統快取)" : P(process), "行程", bytes / 1024 / 1024, "MB", $"{_diskCountByPid.GetValueOrDefault(process)} 次"));
        foreach (var g in _m.Threads.Values.GroupBy(t => t.ProcessIdentity).Select(g => (g.Key, Ms: g.Sum(t => Stats.TicksToMs(t.Time[(int)TState.DiskIO]))))
                     .Where(x => x.Ms > 0).OrderByDescending(x => x.Ms).Take(5))
            f.Victims.Add(new(P(g.Key), "行程", g.Ms, "ms 等磁碟"));
        foreach (var w in busy.Take(10)) f.Windows.Add(Window(w, "磁碟 100% 忙碌"));
        findings.Add(f);
    }

    // 8. TSA:鎖競爭(喚醒者回推為持有者)
    // [分類] TSA-Blame | 資料: Lock wait 與喚醒者/持鎖者線索 | 分母: Lock wait ticks | 判讀: 喚醒者是時間窗推論,信心不高於量測依據
    private void RuleLocks(List<Finding> findings, List<Check> healthy)
    {
        if (_t.Switches.Count == 0) return;
        var perProcess = _m.Threads.Values.GroupBy(t => t.ProcessIdentity)
            .Select(g => (Process: g.Key, Ms: g.Sum(t => Stats.TicksToMs(t.Time[(int)TState.Lock]))))
            .Where(x => x.Process.Pid != 0 && x.Ms / _dur >= 100).OrderByDescending(x => x.Ms).ToList();
        if (perProcess.Count == 0)
        {
            healthy.Add(new("鎖競爭", "沒有行程的核心鎖等待 ≥ 100 ms/s"));
            return;
        }
        var stackModules = LockStackModules();
        foreach (var (process, ms) in perProcess.Take(3))
        {
            Finding f = new()
            {
                Id = $"lock-{process.Pid}-{process.StartTicks}",
                Severity = ms / _dur >= 500 ? Severity.High : Severity.Medium,
                Score = ms / _dur,
                Title = $"鎖競爭:{P(process)} 等鎖 {ms / _dur:F0} ms/s",
                Symptom = "程式反應慢但 CPU 不高",
                Resource = "核心鎖(軟體資源)",
                Mechanism = "多執行緒爭用同一鎖,持有者釋放才喚醒",
                Confidence = Confidence.Medium,
                ConfidenceReason = "TSA 偵測鎖等待;ReadyThread 喚醒者是近似持有者,未直接驗證 lock owner",
                Method = "TSA(Lock 狀態)+ 喚醒鏈",
                Summary = $"整段追蹤共等鎖 {Stats.Ms(ms)}。",
                Recommendation = "若持有者為其他行程(如防毒、檔案系統過濾驅動),檢查其活動;同行程則是程式本身的鎖設計。",
            };
            foreach (var ((victim, culprit), ticks) in _m.LockBlame.Where(kv => kv.Key.Victim == process).OrderByDescending(kv => kv.Value).Take(5))
                f.Culprits.Add(new(P(culprit), "行程", Stats.TicksToMs(ticks), "ms(釋放鎖者)"));
            if (stackModules.TryGetValue(process, out var mods))
                f.Evidence.Add("釋放鎖時的堆疊模組:" + string.Join("、", mods.OrderByDescending(kv => kv.Value).Take(5).Select(kv => $"{kv.Key}×{kv.Value}")));
            f.Victims.Add(new(P(process), "行程", ms, "ms 等鎖"));
            findings.Add(f);
        }
    }

    /// <summary>以 ReadyThread 堆疊(喚醒者=釋放鎖者)找出鎖等待結束處的模組,依受害行程分組。</summary>
    private Dictionary<ProcessIdentity, Dictionary<string, int>> LockStackModules()
    {
        Dictionary<ProcessIdentity, Dictionary<string, int>> result = [];
        if (_t.Stacks.Count == 0) return result;
        Dictionary<(long, uint), ulong[]> index = [];
        foreach (StackRec s in _t.Stacks) index.TryAdd((s.EventTime, s.Tid), s.Addresses);
        foreach (WaitSpan w in _m.ResourceWaits)
        {
            if (w.State != TState.Lock || w.WakerTid == uint.MaxValue) continue;
            if (!index.TryGetValue((w.End, w.WakerTid), out var stack)) continue;
            uint wakerPid = _id.Pid(w.WakerTid, w.End);
            string? module = stack.Select(a => _mods.Resolve(a, wakerPid))
                .FirstOrDefault(m => m is not null && !m.Equals("ntoskrnl.exe", StringComparison.OrdinalIgnoreCase)
                    && !m.Equals("ntdll.dll", StringComparison.OrdinalIgnoreCase));
            if (module is null) continue;
            ProcessIdentity victim = _m.ThreadAt(w.Tid, w.Start)?.ProcessIdentity ?? new(0, 0);
            if (!result.TryGetValue(victim, out var map)) result[victim] = map = [];
            map[module] = map.GetValueOrDefault(module) + 1;
        }
        return result;
    }

    // 9. USE:CPU 配額
    // [分類] TSA-State | 資料: Throttled 等待區間 | 分母: 執行緒時間 ticks | 判讀: 與一般 Waiting 分開,作為 CPU 配額證據
    private void RuleThrottle(List<Finding> findings, List<Check> healthy)
    {
        var throttled = _m.Threads.Values.GroupBy(t => t.ProcessIdentity)
            .Select(g => (Process: g.Key, Ms: g.Sum(t => Stats.TicksToMs(t.Time[(int)TState.Throttled])))).Where(x => x.Ms >= 200).ToList();
        if (throttled.Count == 0) return;
        Finding f = new()
        {
            Id = "cpu-quota",
            Severity = Severity.Medium,
            Score = throttled.Sum(x => x.Ms),
            Title = $"CPU 配額限制:{throttled.Count} 個行程被節流",
            Symptom = "特定程式變慢",
            Resource = "CPU 配額(Job 物件)",
            Mechanism = "WrCpuRateControl:超過 CPU 速率上限被暫停",
            Confidence = Confidence.High,
            ConfidenceReason = "wait reason 直接表示",
            Method = "USE(資源控制)",
            Summary = "這些行程的 Job 物件設有 CPU 使用上限(容器、沙箱或管理軟體)。",
            Recommendation = "確認是否有管理工具或沙箱設定 CPU 上限。",
        };
        foreach (var (process, ms) in throttled.OrderByDescending(x => x.Ms).Take(5)) f.Victims.Add(new(P(process), "行程", ms, "ms"));
        findings.Add(f);
    }

    // 10. USE:GPU
    // [分類] USE-Utilization | 資料: GPU engine busy 區間與 frame 時窗 | 分母: 引擎觀測時間 | 判讀: GPU 飽和是原因證據,不單獨扣症狀 SLO
    private void RuleGpu(List<Finding> findings, List<Check> healthy)
    {
        if (_t.Gpu is not { EngineExecutions.Count: > 0 }) return;
        var sat = Windows(b => _gpuBusy[b] >= 0.97, Math.Max(1, (int)(TimeSpan.TicksPerSecond * 2 / _m.BinTicks)));
        if (sat.Count == 0 && !(_gpuQueueP95Ms > 50))
        {
            healthy.Add(new("GPU", $"{_gpuTopEngine} {Stats.Pct(_gpuOverall)},排隊 P95 {Stats.Ms(_gpuQueueP95Ms)}"));
            return;
        }
        Finding f = new()
        {
            Id = "gpu",
            Severity = Severity.Medium,
            Score = sat.Count * 10 + (double.IsNaN(_gpuQueueP95Ms) ? 0 : _gpuQueueP95Ms),
            Title = $"GPU 飽和:{_gpuTopEngine} 持續滿載 {sat.Count} 段",
            Symptom = "畫面掉格、影片不順",
            Resource = "GPU",
            Mechanism = "GPU 工作排隊",
            Confidence = Confidence.High,
            ConfidenceReason = "DxgKrnl DMA 執行區間",
            Method = "USE",
            Summary = $"最忙引擎 {_gpuTopEngine} 平均 {Stats.Pct(_gpuOverall)};排隊 P95 {Stats.Ms(_gpuQueueP95Ms)}。",
            Recommendation = "找出使用 GPU 的程式(瀏覽器硬體加速、遊戲、影像處理)。",
        };
        if (_t.Gpu is { } gpu)
            foreach (var g in gpu.DmaPackets.Where(p => p.SubmittingProcessId is not null)
                         .GroupBy(p => _id.Process(p.SubmittingProcessId!.Value, p.SoftwareSubmitTime.Ticks))
                         .Select(g => (g.Key, Ms: g.Sum(p => p.ExecutionDuration.TotalMilliseconds))).OrderByDescending(x => x.Ms).Take(5))
                f.Culprits.Add(new(P(g.Key), "行程", g.Ms, "ms GPU 執行"));
        foreach (var w in sat.Take(10)) f.Windows.Add(Window(w, "GPU 滿載"));
        findings.Add(f);
    }

    // 11. 頻率/散熱
    // [分類] Evidence | 資料: delivered frequency、power source 與 thermal event | 分母: 有效頻率樣本/重疊症狀窗 | 判讀: 電源/熱訊號用於解釋,不是直接的症狀扣分
    private void RuleFrequency(List<Finding> findings, List<Check> healthy)
    {
        List<PowerRec> thermal = ThermalEventsOverlappingSymptoms(findings);
        int lowBins = _freqBin.Length == 0 ? 0 : LowFreqBusyBins();
        if (thermal.Count == 0 && lowBins * _m.BinTicks < TimeSpan.TicksPerSecond * 2)
        {
            if (_t.Frequency.Count > 0) healthy.Add(new("CPU 頻率/散熱", "忙碌時未見明顯降頻"));
            return;
        }
        Finding f = new()
        {
            Id = "thermal",
            Severity = thermal.Count > 0 ? Severity.Medium : Severity.Low,
            Score = thermal.Count * 10 + lowBins,
            Title = thermal.Count > 0 ? $"症狀時段重疊散熱/韌體降頻:{thermal.Count} 筆事件" : "CPU 忙碌時頻率偏低",
            Symptom = "效能時好時壞",
            Resource = "CPU 頻率",
            Mechanism = thermal.Count > 0 ? "熱節流或韌體限制頻率" : "電源計畫或 EPP 偏向省電",
            Confidence = thermal.Count > 0 ? Confidence.High : Confidence.Low,
            ConfidenceReason = thermal.Count > 0 ? "Kernel-Power/ACPI 散熱事件" : "只有頻率與使用率的時間窗關聯",
            Method = "USE(資源控制)",
            Summary = $"CPU 使用率 ≥ 50% 但實際頻率 < 60% 基頻的時間共 {lowBins * _m.BinTicks / (double)TimeSpan.TicksPerSecond:F1} 秒；症狀時間窗重疊散熱事件 {thermal.Count} 筆。",
            Recommendation = "檢查散熱(風扇、出風口)與電源模式;插上電源比較。",
        };
        foreach (PowerRec p in thermal.Take(6)) f.Evidence.Add($"{Sec(p.Time):F2}s:{p.Text}");
        findings.Add(f);
    }

    private List<PowerRec> ThermalEventsOverlappingSymptoms(IReadOnlyCollection<Finding> findings)
    {
        return [.. ThermalEvents().Where(powerEvent =>
        {
            int bin = (int)((powerEvent.Time - _m.Start) / _m.BinTicks);
            if (bin < 0 || bin >= _cpuUtil.Length || _cpuUtil[bin] < 0.5) return false;
            double eventSec = (powerEvent.Time - _m.Start) / (double)TimeSpan.TicksPerSecond;
            return findings.Where(f => f.Id != "thermal")
                .SelectMany(f => f.Windows)
                .Any(w => eventSec >= w.StartSec - 0.5 && eventSec <= w.EndSec + 0.5);
        })];
    }

    // 12. 時間窗關聯:程式啟動造成的衝擊(對應「打開程式時聲音斷掉」)
    private static List<(long, long)> MergeWindows(IEnumerable<(long, long)> windows)
    {
        List<(long, long)> merged = [];
        foreach (var (a, b) in windows.OrderBy(w => w.Item1))
        {
            if (merged.Count > 0 && a <= merged[^1].Item2) merged[^1] = (merged[^1].Item1, Math.Max(merged[^1].Item2, b));
            else merged.Add((a, b));
        }
        return merged;
    }

    // [分類] RED-Rate | 資料: ProcessStart 後的 frame/即時症狀與 CPU 時間 | 分母: 啟動後 3 秒窗及非啟動基線 | 判讀: CPU 使用不足 50ms 的啟動不歸咎
    private void RuleProcessStarts(List<Finding> findings, List<Check> healthy)
    {
        var starts = _t.Processes.Where(p => p.Start && !p.Rundown && p.Time > _m.Start && p.Time < _m.End && !IsSelf(p.Pid)).ToList();
        if (starts.Count == 0) return;
        var symptoms = _periodic.SelectMany(p => p.Misses.Select(m => (m.Start, Kind: p.AudioLike ? "音訊逾時" : "即時逾時")))
            .Concat(_frames.SelectMany(f => f.Hitches.Select(h => (h.Start, Kind: "畫面卡頓")))).ToList();
        // 提升倍數:啟動後 3 秒的症狀密度需明顯高於「非啟動時段」的基線,避免長追蹤中的偶然重疊。
        const long win = TimeSpan.TicksPerSecond * 3;
        var startWindows = MergeWindows(starts.Select(p => (p.Time, p.Time + win)));
        double insideSec = startWindows.Sum(w => (Math.Min(w.Item2, _m.End) - w.Item1) / (double)TimeSpan.TicksPerSecond);
        int outsideHits = symptoms.Count(s => !startWindows.Any(w => s.Start >= w.Item1 && s.Start <= w.Item2));
        double baselinePer3s = outsideHits / Math.Max(1, _dur - insideSec) * 3;
        List<(ProcRec P, int Hits, double Cpu, double Some)> impacts = [];
        foreach (ProcRec p in starts)
        {
            long w1 = p.Time + TimeSpan.TicksPerSecond * 3;
            int hits = symptoms.Count(s => s.Start >= p.Time && s.Start <= w1);
            int b0 = _m.Bin(p.Time), b1 = _m.Bin(w1);
            double some = Range(_m.CpuSome, b0, b1).Average();
            double cpu = _m.ProcessCpuPerBin.TryGetValue(_id.Process(p.Pid, p.Time), out var arr) ? Range(arr, b0, b1).Sum() : 0;
            // 啟動後 3 秒內幾乎沒用 CPU 的程式(例如 conhost、短命的輔助程式)不可能造成負載,只是時間上巧合。
            if (hits > 0 && hits >= baselinePer3s * 3 && Stats.TicksToMs((long)cpu) >= 50) impacts.Add((p, hits, Stats.TicksToMs((long)cpu), some));
        }
        if (impacts.Count == 0)
        {
            healthy.Add(new("程式啟動衝擊", $"{starts.Count} 個程式啟動,啟動後 3 秒內沒有伴隨卡頓或逾時"));
            return;
        }
        int totalHits = impacts.Sum(i => i.Hits);
        bool audio = symptoms.Any(s => s.Kind == "音訊逾時");
        Finding f = new()
        {
            Id = "process-start",
            Severity = totalHits >= 3 && audio ? Severity.High : totalHits > 0 ? Severity.Medium : Severity.Low,
            Score = totalHits * 20 + impacts.Count,
            Title = $"程式啟動時伴隨卡頓/斷音:{impacts.Count} 次啟動、{totalHits} 個症狀",
            Symptom = "開啟程式時聲音斷掉或畫面停頓",
            Resource = "CPU/磁碟/DPC(啟動瞬間負載)",
            Mechanism = "程式啟動的突發負載(載入映像、初始化、掃毒)",
            Confidence = Confidence.Medium,
            ConfidenceReason = "時間窗關聯:啟動後 3 秒內出現症狀;因果細節見對應的即時/畫面發現",
            Method = "時間窗關聯(RED 症狀 × 事件)",
            Summary = $"以下程式啟動後 3 秒內的症狀數,達非啟動時段基線({baselinePer3s:F2} 個/3 秒)的 3 倍以上。",
            Recommendation = "對照「即時逾時」發現中的原因欄;若為 DPC 則與啟動程式無直接關係,而是驅動程式在同時段被觸發(例如防毒、網路)。",
        };
        foreach (var i in impacts.OrderByDescending(i => i.Cpu).ThenByDescending(i => i.Hits).Take(10))
        {
            f.Culprits.Add(new($"{i.P.Name} ({i.P.Pid})", "行程", i.Hits, "個症狀", $"啟動後 3 秒 CPU {i.Cpu:F0} ms,CPU 壓力 {Stats.Pct(i.Some)}"));
            f.Windows.Add(new(Sec(i.P.Time), Sec(i.P.Time) + 3, $"{i.P.Name} 啟動"));
        }
        findings.Add(f);
    }

    // 13. 效率:喚醒風暴
    // [分類] Evidence | 資料: CSwitch switch-in 次數 | 分母: 行程活躍時間秒數 | 判讀: 高喚醒率提示耗電/計時器問題,不代表症狀已被使用者感知
    private void RuleWakeStorms(List<Finding> findings, List<Check> healthy)
    {
        var storms = _m.Threads.Values.Where(t => t.Pid != 0 && t.Pid != 4 && !IsSelf(t.Pid)).GroupBy(t => t.ProcessIdentity)
            .Select(g => (Process: g.Key, Rate: g.Sum(t => t.SwitchIns) / _dur)).Where(x => x.Rate >= 2000).OrderByDescending(x => x.Rate).ToList();
        if (storms.Count == 0) { healthy.Add(new("喚醒頻率", "沒有行程超過 2000 次/秒")); return; }
        Finding f = new()
        {
            Id = "wake-storm",
            Severity = Severity.Low,
            Score = storms[0].Rate / 100,
            Title = $"高頻喚醒:{P(storms[0].Process)} 每秒 {storms[0].Rate:F0} 次",
            Symptom = "耗電、CPU 無法進入深層省電",
            Resource = "CPU(效率)",
            Mechanism = "計時器或忙碌輪詢",
            Confidence = Confidence.High,
            ConfidenceReason = "CSwitch 計數",
            Method = "Workload Characterization",
            Summary = "這些行程的執行緒每秒被排程上 CPU 的次數極高。",
            Recommendation = "多為效率問題;若同時有音訊/畫面症狀才需優先處理。",
        };
        foreach (var (process, rate) in storms.Take(5)) f.Culprits.Add(new(P(process), "行程", rate, "次/秒"));
        findings.Add(f);
    }

    // 14. WMI 查詢風暴
    // [分類] Evidence | 資料: WMI-Activity 操作與行程 | 分母: 追蹤時間 | 判讀: 輪詢是 CPU 症狀路徑的原因線索,不直接進 SLO
    private void RuleWmi(List<Finding> findings, List<Check> healthy)
    {
        if (_t.Wmi.Count == 0) return;
        var top = _t.Wmi.GroupBy(w => _id.Process(w.Pid, w.Time))
            .Select(g => (Process: g.Key, Rate: g.Count() / _dur, Op: g.GroupBy(x => x.Operation).OrderByDescending(x => x.Count()).First().Key))
            .Where(x => x.Rate >= 10).OrderByDescending(x => x.Rate).ToList();
        if (top.Count == 0) { healthy.Add(new("WMI", $"{_t.Wmi.Count / _dur:F1} 次/秒")); return; }
        Finding f = new()
        {
            Id = "wmi",
            Severity = top[0].Rate >= 50 ? Severity.Medium : Severity.Low,
            Score = top[0].Rate,
            Title = $"WMI 查詢頻繁:{P(top[0].Process)} 每秒 {top[0].Rate:F0} 次",
            Symptom = "WmiPrvSE 佔用 CPU、間歇卡頓",
            Resource = "WMI 服務",
            Mechanism = "輪詢式查詢",
            Confidence = Confidence.High,
            ConfidenceReason = "WMI-Activity 11 事件",
            Method = "RED(Rate)",
            Summary = "這些行程持續輪詢 WMI(常見於硬體監控、管理代理程式)。",
            Recommendation = "調低監控工具的輪詢頻率。",
        };
        foreach (var x in top.Take(5)) f.Culprits.Add(new(P(x.Process), "行程", x.Rate, "次/秒", x.Op.Length > 120 ? x.Op[..120] + "…" : x.Op));
        findings.Add(f);
    }

    // [分類] Unknown | 資料: ETW lost events/buffers 與中斷資料有效性 | 分母: 此次擷取 | 判讀: 品質退化時降低信心並停用 SLO 分數
    private void RuleQuality(List<Finding> findings)
    {
        var meta = _t.Metadata;
        if (meta.EventsLost == 0 && meta.BuffersLost == 0 && _t.InvalidInterrupts == 0) return;
        findings.Add(new Finding
        {
            Id = "trace-quality",
            Severity = Severity.Info,
            Title = $"追蹤品質:遺失 {meta.EventsLost} 個事件、{meta.BuffersLost} 個緩衝區",
            Symptom = "—",
            Resource = "追蹤本身",
            Mechanism = "ETW 緩衝區不足",
            Confidence = Confidence.High,
            Method = "資料品質檢查",
            Summary = "遺失事件會讓時間線出現空洞,所有發現的信心已降一級。" + (_t.InvalidInterrupts > 0 ? $" 另有 {_t.InvalidInterrupts} 筆 DPC/ISR 時間無效。" : ""),
            Recommendation = "加大緩衝區或縮短擷取時間後重新擷取。",
        });
    }
}
