using QSoft.ETW;

namespace ConsoleApp_SystemHealth;

/// <summary>以合成事件驗證 TSA 狀態機、歸咎與端到端規則(不需 ETL 或系統管理員權限)。</summary>
internal static class SelfTests
{
    private static readonly long T0 = new DateTime(2025, 1, 1).Ticks;
    private static long Ms(double ms) => T0 + (long)(ms * TimeSpan.TicksPerMillisecond);
    private static long Dur(double ms) => (long)(ms * TimeSpan.TicksPerMillisecond);

    public static int Run()
    {
        int failed = 0;
        foreach (var (name, test) in new (string, Action)[]
        {
            ("TSA 拆解:執行/等待/排程延遲與歸咎", WaitReadyRun),
            ("鎖等待歸咎給釋放者", LockBlame),
            ("DPC 從執行時間扣除", InterruptDeduction),
            ("音訊週期逾時 → 長 DPC 驅動程式 + 程式啟動關聯", AudioMissFromDpc),
            ("健康追蹤不產生發現", HealthyTrace),
        })
        {
            try { test(); Console.WriteLine($"PASS {name}"); }
            catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
        }
        Console.WriteLine(failed == 0 ? "All self-tests passed." : $"{failed} self-test(s) failed.");
        return failed == 0 ? 0 : 1;
    }

    private static TraceData Trace(double lengthMs, List<SwitchRec> switches, List<ReadyRec>? readies = null,
        List<InterruptRec>? interrupts = null, List<ProcRec>? processes = null, List<ThreadRec>? threads = null, List<ImageRec>? images = null) => new()
    {
        Metadata = new EtlReadResult(),
        Start = T0, End = Ms(lengthMs), Cores = 2,
        Switches = [.. switches.OrderBy(s => s.Time)],
        Readies = [.. (readies ?? []).OrderBy(r => r.Time)],
        Interrupts = [.. (interrupts ?? []).OrderBy(i => i.Start)],
        Processes = processes ?? [], Threads = threads ?? [], Images = images ?? [],
    };

    private static ThreadRec Th(uint tid, uint pid) => new(T0, tid, pid, true, true);
    private static ProcRec Pr(uint pid, string name) => new(T0, pid, 0, name, "", true, true);

    private static void Equal(double expected, double actual, string what, double tolerance = 0.01)
    {
        if (Math.Abs(expected - actual) > tolerance) throw new Exception($"{what}: expected {expected}, got {actual}");
    }

    private static void WaitReadyRun()
    {
        // TID 100(PID 10) 在 core 0 執行到 10 ms 後等待(UserRequest);TID 300(PID 30)接手。
        // 30 ms 時被 TID 200(PID 20)喚醒,35 ms 才取得 CPU → 等待 20 ms、排程延遲 5 ms(佔用者 PID 30)。
        var trace = Trace(50,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(10), 0, 100, 300, 5, 6, 8, 8), new(Ms(35), 0, 300, 100, 1, 32, 8, 8)],
            [new(Ms(30), 1, 100, 200, 20, false)],
            threads: [Th(100, 10), Th(200, 20), Th(300, 30)]);
        var m = SchedModel.Build(trace, new Identity(trace));
        ThreadStats t = m.Threads[100];
        Equal(10 + 15, Stats.TicksToMs(t.Time[(int)TState.Running]), "running");
        Equal(20, Stats.TicksToMs(t.Time[(int)TState.Waiting]), "waiting");
        Equal(5, Stats.TicksToMs(t.Time[(int)TState.Runnable]), "runnable");
        Equal(5, Stats.TicksToMs(m.OccupantBlame[(10, 30)]), "occupant blame");
        Equal(20, Stats.TicksToMs(m.WaitDependency[(10, 20)]), "wait dependency");
        // TID 300 於 35 ms 被搶占後到追蹤結束(50 ms)都沒有再執行。
        Equal(15, Stats.TicksToMs(m.Threads[300].Time[(int)TState.Preempted]), "preempted occupant");
    }

    private static void LockBlame()
    {
        var trace = Trace(40,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(5), 0, 100, 0, 5, 28, 0, 8), new(Ms(25), 0, 0, 100, 0, 0, 8, 0)],
            [new(Ms(25), 1, 100, 200, 20, false)],
            threads: [Th(100, 10), Th(200, 20)]);
        var m = SchedModel.Build(trace, new Identity(trace));
        Equal(20, Stats.TicksToMs(m.Threads[100].Time[(int)TState.Lock]), "lock time");
        Equal(20, Stats.TicksToMs(m.LockBlame[(10, 20)]), "lock blame");
    }

    private static void InterruptDeduction()
    {
        var trace = Trace(10, [new(Ms(0), 0, 0, 100, 0, 0, 8, 0)],
            interrupts: [new(Ms(2), Ms(3), 0, 0, true), new(Ms(2.5), Ms(2.8), 0, 0, false)],
            threads: [Th(100, 10)]);
        var m = SchedModel.Build(trace, new Identity(trace));
        Equal(1, Stats.TicksToMs(m.Threads[100].Time[(int)TState.Interrupted]), "interrupted (nested merged)");
        Equal(9, Stats.TicksToMs(m.Threads[100].Time[(int)TState.Running]), "running");
    }

    private static void AudioMissFromDpc()
    {
        // audiodg 的音訊執行緒每 10 ms 由 DPC 喚醒;第 100、101 次沒出現(間隔 30 ms),期間 badnet.sys 的 DPC 執行 6 ms。
        List<SwitchRec> sw = [];
        List<ReadyRec> rd = [];
        for (int k = 0; k < 200; k++)
        {
            if (k is 100 or 101) continue;
            double t = k * 10;
            rd.Add(new(Ms(t), 1, 500, uint.MaxValue, uint.MaxValue, true));
            sw.Add(new(Ms(t + 0.1), 1, 0, 500, 0, 0, 24, 0));
            sw.Add(new(Ms(t + 1), 1, 500, 0, 5, 6, 0, 24));
        }
        const ulong badBase = 0xFFFF_F800_0010_0000;
        var trace = Trace(2000, sw, rd,
            interrupts: [new(Ms(1001), Ms(1007), 1, badBase + 0x100, true)],
            processes: [Pr(50, "audiodg.exe"), new ProcRec(Ms(900), 77, 1, "chrome.exe", "", true, false)],
            threads: [Th(500, 50)],
            images: [new(T0, 0, badBase, 0x10000, "badnet.sys", true)]);
        HealthReport report = new Analyzer(trace).Run("synthetic.etl");
        Finding rt = report.Findings.FirstOrDefault(f => f.Id == "rt-50") ?? throw new Exception("no realtime finding");
        if (rt.Severity < Severity.High) throw new Exception($"severity {rt.Severity}");
        if (rt.Confidence != Confidence.High) throw new Exception($"confidence {rt.Confidence}");
        if (rt.Culprits.FirstOrDefault()?.Name != "badnet.sys") throw new Exception($"culprit {rt.Culprits.FirstOrDefault()?.Name}");
        Finding start = report.Findings.FirstOrDefault(f => f.Id == "process-start") ?? throw new Exception("no process-start finding");
        if (!start.Culprits.Any(c => c.Name.StartsWith("chrome.exe"))) throw new Exception("chrome start not correlated");
        if (report.Findings.FirstOrDefault(f => f.Id == "dpc-isr") is not { } dpc || dpc.Culprits[0].Name != "badnet.sys")
            throw new Exception("dpc finding missing");
        if (report.Findings[0].Id != "rt-50") throw new Exception($"ranking: first is {report.Findings[0].Id}");
        string html = HtmlReport.Build(report);
        if (!html.Contains("badnet.sys") || html.Contains("<script")) throw new Exception("html content");
    }

    private static void HealthyTrace()
    {
        List<SwitchRec> sw = [];
        for (int k = 0; k < 100; k++)
        {
            sw.Add(new(Ms(k * 10), 0, 0, 100, 0, 0, 8, 0));
            sw.Add(new(Ms(k * 10 + 1), 0, 100, 0, 5, 6, 0, 8));
        }
        var trace = Trace(1000, sw, threads: [Th(100, 10)], processes: [Pr(10, "app.exe")]);
        HealthReport report = new Analyzer(trace).Run("healthy.etl");
        if (report.Findings.Count != 0) throw new Exception("unexpected: " + string.Join(", ", report.Findings.Select(f => f.Id)));
        if (report.HealthScore != 100) throw new Exception($"score {report.HealthScore}");
    }
}
