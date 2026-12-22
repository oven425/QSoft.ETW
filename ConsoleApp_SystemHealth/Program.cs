using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ConsoleApp_SystemHealth;
using QSoft.ETW;

try
{
    if (args is ["--self-test"])
    {
        return SelfTests.Run();
    }
    if (args is ["--help"] or ["-h"])
    {
        Console.WriteLine("SystemHealth [--output DIRECTORY] [--seconds N] [--stacks] [--profile]");
        Console.WriteLine("             | --analyze FILE.etl [--output DIRECTORY] | --self-test");
        Console.WriteLine("擷取(需系統管理員)或分析既有 ETL,輸出整體健檢報告 report.html / report.json / report.md。");
        Console.WriteLine("預設擷取 60 秒;擷取期間照常操作,問題重現後按 Ctrl+C 可提早結束並分析。");
        return 0;
    }
    string? input = null;
    int seconds = 60;
    bool stacks = false;
    bool profile = false;
    string output = Path.Combine(Environment.CurrentDirectory, "health-results", DateTime.Now.ToString("yyyyMMdd_HHmmss"));
    for (int i = 0; i < args.Length; i++)
    {
        if (args[i] == "--analyze" && i + 1 < args.Length) input = Path.GetFullPath(args[++i]);
        else if (args[i] == "--output" && i + 1 < args.Length) output = Path.GetFullPath(args[++i]);
        else if (args[i] == "--seconds" && i + 1 < args.Length) seconds = int.Parse(args[++i]);
        else if (args[i] == "--stacks") stacks = true;
        else if (args[i] == "--profile") profile = true;
        else throw new ArgumentException($"Unknown or incomplete option: {args[i]}. Use --help.");
    }
    if (seconds <= 0) throw new ArgumentOutOfRangeException(nameof(seconds), "Capture duration must be positive.");
    Directory.CreateDirectory(output);
    DateTime runAt = DateTime.Now;
    bool captured = input is null;
    (uint EventsLost, uint BuffersLost) captureLoss = default;

    if (input is null)
    {
        input = Path.Combine(output, "capture.etl");
        if (File.Exists(input)) throw new IOException($"Refusing to overwrite an existing trace: {input}");
        captureLoss = Capture(input, seconds, stacks, profile);
    }
    else if (!File.Exists(input)) throw new FileNotFoundException("ETL not found.", input);

    Console.WriteLine($"讀取 {input}");
    var watch = System.Diagnostics.Stopwatch.StartNew();
    TraceData trace = TraceData.Read(input, win32kMonitoringEnabled: captured,
        pnpMonitoringEnabled: captured, wlanMonitoringEnabled: captured,
        audioMonitoringEnabled: captured, memoryMonitoringEnabled: captured,
        gpuMonitoringEnabled: captured, fileIoMonitoringEnabled: captured,
        alpcMonitoringEnabled: captured, systemCallMonitoringEnabled: captured,
        profileMonitoringEnabled: captured && profile);
    if (captured)
    {
        trace.Metadata.EventsLost = Math.Max(trace.Metadata.EventsLost, captureLoss.EventsLost);
        trace.Metadata.BuffersLost = Math.Max(trace.Metadata.BuffersLost, captureLoss.BuffersLost);
    }
    double readSeconds = watch.Elapsed.TotalSeconds;
    Console.WriteLine($"  {trace.DurationSeconds:F1} 秒;CSwitch {trace.Switches.Count:N0}、ReadyThread {trace.Readies.Count:N0}、DPC/ISR {trace.Interrupts.Count:N0}、" +
                      $"Disk {trace.Disk.Count:N0}、HardFault {trace.HardFaults.Count:N0}、Stack {trace.Stacks.Count:N0}(讀取 {readSeconds:F1} 秒)");
    DumpDeepEvents(trace);
    watch.Restart();
    HealthReport report = new Analyzer(trace).Run(input);
    double analyzeSeconds = watch.Elapsed.TotalSeconds;
    Console.WriteLine($"  分析 {analyzeSeconds:F1} 秒");
    if (Environment.GetEnvironmentVariable("SYSTEMHEALTH_DUMP_DEVICES") == "1") DumpDevices(trace);

    RunRecord run = new()
    {
        Mode = captured ? "擷取並分析" : "分析既有 ETL",
        CommandLine = "SystemHealth " + string.Join(" ", args),
        RunAt = runAt,
        Machine = Environment.MachineName,
        OsVersion = Environment.OSVersion.VersionString,
        ToolVersion = typeof(Analyzer).Assembly.GetName().Version?.ToString() ?? "?",
        CaptureSeconds = captured ? seconds : null,
        StacksEnabled = captured ? stacks : trace.Stacks.Count > 0,
        TraceFileBytes = new FileInfo(input).Length,
        EventCounts = new()
        {
            ["CSwitch"] = trace.Switches.Count,
            ["ReadyThread"] = trace.Readies.Count,
            ["DPC/ISR"] = trace.Interrupts.Count,
            ["Disk"] = trace.Disk.Count,
            ["HardFault"] = trace.HardFaults.Count,
            ["Stack"] = trace.Stacks.Count,
            ["Profile"] = trace.Profiles.Count,
            ["FileIO"] = trace.FileIo.Count,
            ["ALPC"] = trace.KernelEvents.Count(e => e.ProviderId == TraceSessionBuilder.AlpcProviderGuid),
            ["SystemCall"] = trace.KernelEvents.Count(e => e.ProviderId != TraceSessionBuilder.AlpcProviderGuid),
            ["USB URB"] = trace.Usb?.Transfers.Count ?? 0,
            ["TCP 連線/重傳"] = trace.NetControl.Count,
            ["PnP"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.PnP),
            ["WLAN"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.Wlan),
            ["Audio"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.Audio),
            ["GPU TDR"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.Gpu),
            ["Win32k UI"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.Win32k),
        },
        ReadSeconds = readSeconds,
        AnalyzeSeconds = analyzeSeconds,
        Report = report,
    };

    string htmlPath = Path.Combine(output, "report.html"), jsonPath = Path.Combine(output, "report.json"), mdPath = Path.Combine(output, "report.md");
    File.WriteAllText(htmlPath, HtmlReport.Build(report), new UTF8Encoding(false));
    File.WriteAllText(mdPath, MarkdownReport.Build(run), new UTF8Encoding(false));
    JsonSerializerOptions options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
    };
    File.WriteAllText(jsonPath, JsonSerializer.Serialize(report, options), new UTF8Encoding(false));

    Console.WriteLine();
    Console.WriteLine($"健康分數:{(report.HealthScore is { } s ? s.ToString("F0") : "N/A")}({report.ScoreNote})");
    foreach (Finding f in report.Findings.Take(10))
        Console.WriteLine($"  [{f.Severity}] {f.Title}(信心 {f.Confidence})");
    if (report.Findings.Count == 0) Console.WriteLine("  沒有發現問題。");
    if (report.Gaps.Count > 0)
        Console.WriteLine($"未涵蓋:{string.Join("、", report.Gaps.Select(g => g.Area))}");
    Console.WriteLine($"HTML 報告:{htmlPath}");
    Console.WriteLine($"JSON 報告:{jsonPath}");
    Console.WriteLine($"Markdown 報告:{mdPath}");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"{ex.GetType().Name}: {ex.Message}");
    return 1;
}

static void DumpDeepEvents(TraceData trace)
{
    if (trace.FileIo.Count > 0)
    {
        Console.WriteLine("[FileIO]");
        foreach (var g in trace.FileIo.GroupBy(e => e.Opcode).OrderByDescending(g => g.Count()))
            Console.WriteLine($"  op={g.Key} n={g.Count()} withName={g.Count(e => e.FileName.Length > 0)} withIrp={g.Count(e => e.Irp != 0)}");
        var sample = trace.FileIo.FirstOrDefault(e => e.FileName.Length > 0);
        if (sample.FileName.Length > 0)
            Console.WriteLine($"  sample: op={sample.Opcode} pid={sample.ProcessId} tid={sample.ThreadId} file=\"{sample.FileName}\" fileObject=0x{sample.FileObject:X} irp=0x{sample.Irp:X}");
        Console.WriteLine("  sample fields: " + string.Join(", ", sample.Fields.Select(f => $"{f.Key}={(f.Value.Length > 80 ? f.Value[..80] : f.Value)}")));
    }
    if (trace.Profiles.Count > 0)
    {
        var topProcesses = trace.Profiles.GroupBy(p => p.ProcessId).OrderByDescending(g => g.Count()).Take(5);
        Console.WriteLine($"[Profile] n={trace.Profiles.Count} uniquePid={trace.Profiles.Select(p => p.ProcessId).Distinct().Count()} uniqueTid={trace.Profiles.Select(p => p.ThreadId).Distinct().Count()}");
        foreach (var g in topProcesses) Console.WriteLine($"  pid={g.Key} n={g.Count()}");
    }
    if (trace.KernelEvents.Count > 0)
    {
        Console.WriteLine("[ALPC/SystemCall]");
        foreach (var g in trace.KernelEvents.GroupBy(e => (e.ProviderId, e.Opcode)).OrderByDescending(g => g.Count()))
            Console.WriteLine($"  provider={g.Key.ProviderId} op={g.Key.Opcode} n={g.Count()} fields={g.First().Fields.Count}");
    }
}

static void DumpDevices(TraceData trace)
{
    foreach (var g in trace.DeviceEvents.GroupBy(e => (e.Source, e.EventId, e.Opcode)).OrderBy(g => g.Key.Source).ThenBy(g => g.Key.EventId))
    {
        DeviceEventRec x = g.First();
        Console.WriteLine($"[{g.Key.Source}] id={g.Key.EventId} op={g.Key.Opcode} lvl={x.Level} n={g.Count()} pid={x.Pid} tid={x.Tid} task={x.Task} :: " +
            string.Join("; ", x.Fields.Select(f => $"{f.Key}={(f.Value.Length > 60 ? f.Value[..60] : f.Value)}")));
    }
    foreach (var g in trace.NetControl.GroupBy(n => n.Kind)) Console.WriteLine($"[TCP] {g.Key} n={g.Count()}");
    if (trace.Usb is { } u)
    {
        Console.WriteLine($"[USB] devices={u.Devices.Count} transfers={u.Transfers.Count} failed={u.Transfers.Count(t => !t.IsSuccess)} errors={u.Errors.Count} power={u.PowerTransitions.Count} port={u.PortStatusChanges.Count}");
        foreach (var d in u.Devices) Console.WriteLine($"   dev {d.Handle:X} {d.HardwareId} {d.Description} port={d.PortPath} root={d.IsRootHub}");
        foreach (var e in u.Errors.Take(10)) Console.WriteLine($"   err {e.Provider} id={e.EventId} {e.TaskName} {e.Details[..Math.Min(150, e.Details.Length)]}");
        foreach (var c in u.EventCounts.OrderByDescending(c => c.Count).Take(12)) Console.WriteLine($"   cnt {c.Provider} id={c.EventId} {c.TaskName}/{c.OpcodeName} n={c.Count}");
    }
}

static (uint EventsLost, uint BuffersLost) Capture(string path, int seconds, bool stacks, bool profile)
{
    TraceSessionBuilder builder = new TraceSessionBuilder()
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_PROCESS)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_THREAD)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_IMAGE_LOAD)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_CSWITCH)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_DISPATCHER)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_DPC)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_INTERRUPT)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_DISK_IO)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_NETWORK_TCPIP)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_MEMORY_HARD_FAULTS)
        .WithProvider(TraceSessionBuilder.WmiActivityProviderGuid)
        .WithProvider(TraceSessionBuilder.KernelMemoryProviderGuid, TraceSessionBuilder.KernelMemoryMemInfoKeyword)
        .WithGpuMonitoring()
        .WithSystemPowerMonitoring(includeProcessorDeliveredFrequency: true)
        .WithUsbMonitoring(UsbTransferTraceLevel.Headers)
        .WithPnPMonitoring()
        .WithWlanMonitoring()
        .WithAudioGlitchMonitoring()
        .WithWin32kUiMonitoring()
        .WithFileIoMonitoring(includeInit: true)
        .WithAlpcMonitoring()
        .WithSystemCallMonitoring()
        .WithSessionNamePrefix("SystemHealth")
        .WithOutputPath(path);
    if (stacks)
        builder = builder.WithKernelStackTracing(KernelStackTraceTarget.ContextSwitch)
                         .WithKernelStackTracing(KernelStackTraceTarget.ReadyThread);
    if (profile)
        builder = builder.WithProfileMonitoring()
                         .WithKernelStackTracing(KernelStackTraceTarget.Profile);
    using TraceSession session = builder.Build();
    if (!session.IsElevated())
        throw new UnauthorizedAccessException("擷取需要以系統管理員身分執行。未啟動任何追蹤;可用 --analyze 分析既有 ETL。");
    using CancellationTokenSource stop = new();
    ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; stop.Cancel(); };
    Console.CancelKeyPress += handler;
    try
    {
        session.Start();
        Console.WriteLine($"擷取中,最長 {seconds} 秒。請重現問題(例如播放音樂時開啟程式),完成後按 Ctrl+C 提早結束。");
        for (int elapsed = 0; elapsed < seconds && !stop.IsCancellationRequested; elapsed++)
        {
            try { Task.Delay(1000, stop.Token).Wait(); } catch (AggregateException) { break; }
            if ((elapsed + 1) % 10 == 0) Console.WriteLine($"  {elapsed + 1}/{seconds} 秒");
        }
    }
    finally
    {
        session.Stop();
        Console.CancelKeyPress -= handler;
    }
    return (session.EventsLost, session.LogBuffersLost + session.RealTimeBuffersLost);
}
