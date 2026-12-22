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
            ("TID/PID 重用分離生命週期", ThreadReuse),
            ("活躍期間分母不被全程稀釋", ActiveDenominator),
            ("DiskIO 只按同步 IRP 重疊歸類", DiskSyncFlag),
            ("雙磁碟忙碌逐裝置取最差", DiskDeviceBusy),
            ("TCP 重傳代理分母不誇大", TcpProxyDenominator),
            ("高 hard fault 無停頓不報記憶體問題", MemoryHardFaultOnly),
            ("遺失事件時分數停用", LostEventScore),
            ("音訊週期逾時 → 長 DPC 驅動程式 + 程式啟動關聯", AudioMissFromDpc),
            ("健康追蹤不產生發現", HealthyTrace),
            ("音訊 Pump 逾時與 TCP 重傳", DeviceRules),
            ("Win32k UI 延遲與 TSA 執行緒歸因", UiResponsiveness),
        })
        {
            try { test(); Console.WriteLine($"PASS {name}"); }
            catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
        }
        Console.WriteLine(failed == 0 ? "All self-tests passed." : $"{failed} self-test(s) failed.");
        return failed == 0 ? 0 : 1;
    }

    private static TraceData Trace(double lengthMs, List<SwitchRec> switches, List<ReadyRec>? readies = null,
        List<InterruptRec>? interrupts = null, List<ProcRec>? processes = null, List<ThreadRec>? threads = null,
        List<ImageRec>? images = null, List<DiskRec>? disk = null, List<HardFaultRec>? faults = null) => new()
    {
        Metadata = new EtlReadResult(),
        Start = T0, End = Ms(lengthMs), Cores = 2,
        Switches = [.. switches.OrderBy(s => s.Time)],
        Readies = [.. (readies ?? []).OrderBy(r => r.Time)],
        Interrupts = [.. (interrupts ?? []).OrderBy(i => i.Start)],
        Disk = [.. (disk ?? [])],
        HardFaults = [.. (faults ?? [])],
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

    private static void LostEventScore()
    {
        var trace = Trace(1000,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(1), 0, 100, 0, 5, 6, 0, 8)]);
        trace.Metadata.EventsLost = 1;
        HealthReport report = new Analyzer(trace).Run("lost.etl");
        if (report.HealthScore is not null) throw new Exception("lost-event score should be unavailable");
    }

    private static void MemoryHardFaultOnly()
    {
        var faults = Enumerable.Range(0, 100).Select(i => new HardFaultRec(Ms(i * 10), Ms(i * 10 + 1), 100, 4096)).ToList();
        var trace = Trace(1000,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(1), 0, 100, 0, 5, 6, 0, 8)],
            threads: [Th(100, 10)], faults: faults);
        HealthReport report = new Analyzer(trace).Run("fault-only.etl");
        if (report.Findings.Any(f => f.Id == "memory"))
            throw new Exception("high hard-fault without stall was reported as memory pressure: " +
                $"some={report.Kpi.GetValueOrDefault("記憶體")} findings={string.Join(",", report.Findings.Select(f => f.Id))}");
    }

    private static void TcpProxyDenominator()
    {
        Equal(0.05, Analyzer.RetransmitPerSendEvent(30, 600), "TCP retransmit proxy ratio");
        Equal(0, Analyzer.RetransmitPerSendEvent(30, 0), "TCP retransmit zero sends");
    }

    private static void DiskDeviceBusy()
    {
        long bin = Dur(10);
        var disks = new[]
        {
            (Disk: 0u, Start: T0, End: T0 + bin),
            (Disk: 1u, Start: T0 + bin, End: T0 + 2 * bin),
        };
        double[] worst = Analyzer.WorstDeviceBusy(disks, T0, bin, 2);
        Equal(1, worst[0], "device 0 busy");
        Equal(1, worst[1], "device 1 busy");
    }

    private static void DiskSyncFlag()
    {
        var asyncTrace = Trace(40,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(5), 0, 100, 0, 5, 6, 0, 8), new(Ms(25), 0, 0, 100, 0, 0, 8, 0)],
            threads: [Th(100, 10)],
            disk: [new(Ms(5), Ms(25), 100, 0, 4096, DiskIoKind.Read, 0)]);
        var asyncModel = SchedModel.Build(asyncTrace, new Identity(asyncTrace));
        Equal(20, Stats.TicksToMs(asyncModel.ThreadInstances.Values.Single(t => t.Pid == 10).Time[(int)TState.Waiting]), "async IRP waiting");
        Equal(0, Stats.TicksToMs(asyncModel.ThreadInstances.Values.Single(t => t.Pid == 10).Time[(int)TState.DiskIO]), "async IRP not disk");

        var syncTrace = Trace(40,
            [new(Ms(0), 0, 0, 100, 0, 0, 8, 0), new(Ms(5), 0, 100, 0, 5, 6, 0, 8), new(Ms(25), 0, 0, 100, 0, 0, 8, 0)],
            threads: [Th(100, 10)],
            disk: [new(Ms(5), Ms(25), 100, 0, 4096, DiskIoKind.Read, 4)]);
        var syncModel = SchedModel.Build(syncTrace, new Identity(syncTrace));
        Equal(20, Stats.TicksToMs(syncModel.ThreadInstances.Values.Single(t => t.Pid == 10).Time[(int)TState.DiskIO]), "sync IRP disk");
        Equal(0.2, syncModel.DiskSome.Average(), "DiskIO some");
    }

    private static void ActiveDenominator()
    {
        long[] activations = [Ms(0), Ms(100), Ms(200), Ms(300), Ms(400), Ms(500), Ms(600), Ms(700), Ms(800), Ms(900), Ms(1000)];
        double active10 = Analyzer.ActiveSeconds([activations], T0, Ms(10_000));
        double activeFull = Analyzer.ActiveSeconds([activations], T0, Ms(60_000));
        Equal(1, active10, "active denominator test");
        if (activeFull > 2) throw new Exception($"activation span unexpectedly >2s: {activeFull}");
        double perMin = 3 / activeFull * 60;
        if (perMin <= 0) throw new Exception("active per-minute denominator is zero");
    }

    private static void ThreadReuse()
    {
        var trace = Trace(40,
            [
                new(Ms(0), 0, 0, 100, 0, 0, 8, 0),
                new(Ms(10), 0, 100, 0, 5, 6, 0, 8),
                new(Ms(10), 0, 0, 100, 0, 0, 8, 0),
                new(Ms(40), 0, 100, 0, 5, 6, 0, 8),
            ],
            threads:
            [
                new(Ms(0), 100, 10, true, false),
                new(Ms(10), 100, 10, false, false),
                new(Ms(10), 100, 20, true, false),
            ]);
        var m = SchedModel.Build(trace, new Identity(trace));
        var instances = m.ThreadInstances.Values.Where(t => t.Tid == 100).ToList();
        if (instances.Count != 2) throw new Exception($"TID 100 reused instances: {instances.Count}");
        ThreadStats oldLife = instances.Single(t => t.Pid == 10);
        ThreadStats newLife = instances.Single(t => t.Pid == 20);
        Equal(10, Stats.TicksToMs(oldLife.Time[(int)TState.Running]), "old PID running");
        Equal(30, Stats.TicksToMs(newLife.Time[(int)TState.Running]), "new PID running");
        Equal(10, Stats.TicksToMs(oldLife.OnCpu), "old PID on-cpu");
        Equal(30, Stats.TicksToMs(newLife.OnCpu), "new PID on-cpu");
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
        // chrome 啟動後在核心 0 執行 80 ms(實際負載);conhost 同時啟動但沒用 CPU,不應被列為加害者。
        sw.Add(new(Ms(905), 0, 0, 700, 0, 0, 8, 0));
        sw.Add(new(Ms(985), 0, 700, 0, 5, 6, 0, 8));
        const ulong badBase = 0xFFFF_F800_0010_0000;
        var trace = Trace(2000, sw, rd,
            interrupts: [new(Ms(1001), Ms(1007), 1, badBase + 0x100, true)],
            processes: [Pr(50, "audiodg.exe"), new ProcRec(Ms(900), 77, 1, "chrome.exe", "", true, false), new ProcRec(Ms(950), 78, 1, "conhost.exe", "", true, false)],
            threads: [Th(500, 50), Th(700, 77)],
            images: [new(T0, 0, badBase, 0x10000, "badnet.sys", true)]);
        HealthReport report = new Analyzer(trace).Run("synthetic.etl");
        if (report.Findings.Any(f => f.Id == "rt-50"))
            throw new Exception("DPC-connected realtime finding was not merged into causal chain");
        Finding dpcChain = report.Findings.FirstOrDefault(f => f.Id == "dpc-isr") ?? throw new Exception("no DPC causal root");
        if (dpcChain.Severity < Severity.Critical) throw new Exception($"DPC chain severity {dpcChain.Severity}");
        if (!dpcChain.Evidence.Any(e => e.Contains("斷音") || e.Contains("即時週期"))) throw new Exception("DPC chain did not retain realtime evidence");
        Finding start = report.Findings.FirstOrDefault(f => f.Id == "process-start") ?? throw new Exception("no process-start finding");
        if (!start.Culprits.Any(c => c.Name.StartsWith("chrome.exe"))) throw new Exception("chrome start not correlated");
        if (start.Culprits.Any(c => c.Name.StartsWith("conhost.exe"))) throw new Exception("idle conhost start blamed");
        if (report.Findings.FirstOrDefault(f => f.Id == "dpc-isr") is not { } dpc || dpc.Culprits[0].Name != "badnet.sys")
            throw new Exception("dpc finding missing");
        if (report.Findings[0].Id != "dpc-isr") throw new Exception($"ranking: first is {report.Findings[0].Id}");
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
        if (report.Healthy.Any(c => c.Name is "裝置(PnP)" or "Wi-Fi" or "記憶體"))
            throw new Exception("missing provider data was reported healthy");
        if (!report.Use.Any(r => r.Resource is "裝置(PnP)" or "Wi-Fi" && r.Status == Status.Unknown))
            throw new Exception("missing PnP/Wi-Fi provider data was not reported unknown");
    }

    private static void DeviceRules()
    {
        // 音訊 Pump 每 10 ms 一次;3 次間隔 30 ms(逾時),1 次間隔 1 秒(串流重新開始,不算)。
        // app.exe 送出 600 個封包、重傳 30 次(5%)。
        List<SwitchRec> sw = [];
        for (int k = 0; k < 300; k++)
        {
            sw.Add(new(Ms(k * 10), 0, 0, 100, 0, 0, 8, 0));
            sw.Add(new(Ms(k * 10 + 1), 0, 100, 0, 5, 6, 0, 8));
        }
        List<DeviceEventRec> dev = [];
        for (int k = 0; k < 300; k++)
        {
            long delta = k is 50 or 120 or 200 ? 300000 : k == 250 ? 10_000_000 : 100000;
            dev.Add(new(Ms(k * 10), DeviceSource.Audio, 135, 5, 0, 0, "Pump: Correct Position",
                new Dictionary<string, string> { ["PumpInstance"] = "0x1", ["TimeDelta"] = delta.ToString(), ["DevicePeriod"] = "100000" }));
            dev.Add(new(Ms(k * 10), DeviceSource.Audio, 140, 5, 0, 0, "Pump: ProcPassDuration",
                new Dictionary<string, string> { ["PumpInstance"] = "0x1", ["WorkDuration"] = "9000", ["MaxWorkDuration"] = "40000" }));
        }
        TraceData trace = new()
        {
            Metadata = new EtlReadResult(),
            Start = T0, End = Ms(3000), Cores = 2,
            Switches = [.. sw.OrderBy(s => s.Time)],
            Threads = [Th(100, 10)], Processes = [Pr(10, "app.exe")],
            DeviceEvents = dev,
            Net = [.. Enumerable.Range(0, 600).Select(i => new NetRec(Ms(i * 5), 10, 1400, true))],
            NetControl = [.. Enumerable.Range(0, 30).Select(i => new NetCtlRec(Ms(i * 100), TcpIpControlKind.Retransmit, 10, 443, 0))],
        };
        HealthReport report = new Analyzer(trace).Run("devices.etl");
        Finding audio = report.Findings.FirstOrDefault(f => f.Id == "audio-engine") ?? throw new Exception("no audio-engine finding");
        if (!audio.Title.Contains("3 次")) throw new Exception($"audio title: {audio.Title}");
        Finding net = report.Findings.FirstOrDefault(f => f.Id == "net-retransmit") ?? throw new Exception("no net-retransmit finding");
        if (net.Severity != Severity.High || !net.Culprits[0].Name.StartsWith("app.exe")) throw new Exception($"net {net.Severity} {net.Culprits.FirstOrDefault()?.Name}");
    }

    private static void UiResponsiveness()
    {
        List<SwitchRec> sw = [];
        for (int k = 0; k < 100; k++)
        {
            sw.Add(new(Ms(k * 10), 0, 0, 100, 0, 0, 8, 0));
            sw.Add(new(Ms(k * 10 + 1), 0, 100, 0, 5, 6, 0, 8));
        }
        TraceData trace = new()
        {
            Metadata = new EtlReadResult(),
            Start = T0,
            End = Ms(1000),
            Cores = 2,
            Switches = [.. sw],
            Processes = [Pr(10, "ui-test.exe")],
            Threads = [Th(100, 10)],
            Win32kMonitoringEnabled = true,
            DeviceEvents =
            [
                new(Ms(900), DeviceSource.Win32k, 38, 4, 0, 10, "MessageCheckDelay",
                    new Dictionary<string, string>
                    {
                        ["DelayTimeMs"] = "219",
                        ["ImagePath"] = @"C:\test\ui-test.exe",
                        ["TimeSinceOldestInputMs"] = "16",
                    }, 100),
            ],
        };
        HealthReport report = new Analyzer(trace).Run("ui.etl");
        Finding ui = report.Findings.FirstOrDefault(f => f.Id == "ui-responsiveness") ?? throw new Exception("no UI delay finding");
        if (ui.Severity != Severity.Low || !ui.Title.Contains("219 ms")) throw new Exception($"UI severity/title: {ui.Severity} {ui.Title}");
        if (!ui.Victims.Any(v => v.Name == "ui-test.exe (10)")) throw new Exception("UI process not identified");
        if (!ui.Evidence.Any(e => e.Contains("TSA("))) throw new Exception("no TSA context");
        if (report.Gaps.Any(g => g.Area.Contains("UI"))) throw new Exception("UI coverage still listed as missing");
    }
}
