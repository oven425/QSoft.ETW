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
        Console.WriteLine("             | --triage [--output DIRECTORY] [--seconds N]");
        Console.WriteLine("             | [--focus cpu,memory,disk,network,gpu,audio,ui,devices,fileio,deep]");
        Console.WriteLine("             | --analyze FILE.etl [--output DIRECTORY] | --self-test");
        Console.WriteLine("--triage 只讀取 Windows 效能計數器,不啟動 ETW;其他擷取需系統管理員。");
        Console.WriteLine("  triage 建議門檻(量測不足 10 秒不建議):");
        Console.WriteLine("    CPU    : 總 CPU P95>=80% 且 queue P95>=1、單核 P95>=80%、單核>=80% 累計>=3 秒、");
        Console.WriteLine("             單核 Max>=95%、DPC 或 Interrupt P95>=10%");
        Console.WriteLine("    Memory : 最低可用記憶體 <=10%");
        Console.WriteLine("    Disk   : _Total 平均延遲 P95>=50 ms(busy% 單獨不觸發)");
        Console.WriteLine("  --focus 會自動納入依賴來源,未列出的來源不擷取:");
        Console.WriteLine("    cpu→+WMI,WHEA  memory→+disk,WHEA,Resource-Exhaustion,WorkingSet  network→+WLAN,WMI,TCPIP ConnectPath,AFD,ThreadPoolIO  audio→+cpu,WMI");
        Console.WriteLine("    ui→+gpu  devices→+audio,cpu,WLAN,WMI  deep→+fileio(fileio 不含 ALPC/SystemCall)");
        Console.WriteLine("    disk→+StorPort(Warning 以上);gpu/fileio 不帶其他來源;Focused capture 不給總分。");
        Console.WriteLine("輸出整體健檢報告 report.html / report.json / report.md。");
        Console.WriteLine("預設擷取 60 秒;擷取期間照常操作,問題重現後按 Ctrl+C 可提早結束並分析。");
        return 0;
    }
    string? input = null;
    int seconds = 60;
    bool stacks = false;
    bool profile = false;
    bool triage = false;
    string? focusArgument = null;
    string output = Path.Combine(Environment.CurrentDirectory, "health-results", DateTime.Now.ToString("yyyyMMdd_HHmmss"));
    for (int i = 0; i < args.Length; i++)
    {
        if (args[i] == "--analyze" && i + 1 < args.Length) input = Path.GetFullPath(args[++i]);
        else if (args[i] == "--output" && i + 1 < args.Length) output = Path.GetFullPath(args[++i]);
        else if (args[i] == "--seconds" && i + 1 < args.Length) seconds = int.Parse(args[++i]);
        else if (args[i] == "--stacks") stacks = true;
        else if (args[i] == "--profile") profile = true;
        else if (args[i] == "--triage") triage = true;
        else if (args[i] == "--focus" && i + 1 < args.Length) focusArgument = args[++i];
        else throw new ArgumentException($"Unknown or incomplete option: {args[i]}. Use --help.");
    }
    if (seconds <= 0) throw new ArgumentOutOfRangeException(nameof(seconds), "Capture duration must be positive.");
    if (triage && input is not null) throw new ArgumentException("--triage cannot be combined with --analyze.");
    if (triage && (stacks || profile)) throw new ArgumentException("--triage does not support --stacks or --profile.");
    if (triage && focusArgument is not null) throw new ArgumentException("--triage does not use --focus.");
    if (focusArgument is not null && input is not null) throw new ArgumentException("--focus applies only to live ETW capture.");
    CaptureSelection selection = new(ParseFocus(focusArgument));
    Directory.CreateDirectory(output);
    if (triage)
    {
        using CancellationTokenSource stop = new();
        ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += handler;
        TriageReport result;
        try
        {
            Console.WriteLine($"Counter-only 快篩中,最長 {seconds} 秒;按 Ctrl+C 提早結束。");
            result = WindowsTriage.Capture(seconds, stop.Token);
        }
        finally { Console.CancelKeyPress -= handler; }

        JsonSerializerOptions triageOptions = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        string triageJson = Path.Combine(output, "triage.json");
        string triageMarkdown = Path.Combine(output, "triage.md");
        if (File.Exists(triageJson) || File.Exists(triageMarkdown))
            throw new IOException($"Refusing to overwrite an existing triage report in {output}.");
        File.WriteAllText(triageJson, JsonSerializer.Serialize(result, triageOptions), new UTF8Encoding(false));
        File.WriteAllText(triageMarkdown, BuildTriageMarkdown(result), new UTF8Encoding(false));
        Console.WriteLine($"Counter 取樣間隔 {result.SampleIntervalMs} ms;CPU P95 {result.CpuP95:F1}%;單核心最大 CPU P95/Max {result.MaxCoreCpuP95:F1}/{result.MaxCoreCpuMax:F1}%（≥80% {result.MaxCoreCpuAbove80Seconds:F1}s）;" +
                          $"佇列 P95/Max {result.ProcessorQueueP95:F1}/{result.ProcessorQueueMax:F1}（≥1 {result.ProcessorQueueAbove1Seconds:F0}s）;" +
                          $"DPC/Interrupt P95 {result.DpcP95:F1}/{result.InterruptP95:F1}%;可用記憶體最低 {result.AvailableMemoryMinMb:F0} MB ({result.AvailableMemoryMinPercent:F1}%);" +
                          $"磁碟忙碌 P95 {result.DiskBusyP95:F1}%;各取樣全磁碟平均延遲(Avg. Disk sec/Transfer _Total)的 P95 {result.DiskLatencyP95Ms:F2} ms。");
        Console.WriteLine($"建議追蹤焦點:{string.Join("、", result.RecommendedFocus)}");
        Console.WriteLine($"Triage JSON:{triageJson}");
        Console.WriteLine($"Triage Markdown:{triageMarkdown}");
        return 0;
    }

    DateTime runAt = DateTime.Now;
    bool captured = input is null;
    (uint EventsLost, uint BuffersLost) captureLoss = default;

    if (input is null)
    {
        input = Path.Combine(output, "capture.etl");
        if (File.Exists(input)) throw new IOException($"Refusing to overwrite an existing trace: {input}");
        captureLoss = Capture(input, seconds, stacks, profile, selection);
    }
    else if (!File.Exists(input)) throw new FileNotFoundException("ETL not found.", input);

    Console.WriteLine($"讀取 {input}");
    var watch = System.Diagnostics.Stopwatch.StartNew();
    TraceData trace = TraceData.Read(input, win32kMonitoringEnabled: captured && selection.Includes("ui"),
        pnpMonitoringEnabled: captured && selection.Includes("devices"),
        wlanMonitoringEnabled: captured && (selection.Includes("devices") || selection.Includes("wlan")),
        audioMonitoringEnabled: captured && selection.Includes("audio"), memoryMonitoringEnabled: captured && selection.Includes("memory"),
        gpuMonitoringEnabled: captured && selection.Includes("gpu"), dwmMonitoringEnabled: captured && selection.Includes("gpu"),
        fileIoMonitoringEnabled: captured && selection.Includes("fileio"),
        alpcMonitoringEnabled: captured && selection.Includes("deep"), systemCallMonitoringEnabled: captured && selection.Includes("deep"),
        profileMonitoringEnabled: captured && profile,
        selfProcessId: captured ? (uint)Environment.ProcessId : null,
        usbMonitoringEnabled: captured && selection.Includes("devices"),
        cameraMonitoringEnabled: captured && selection.Includes("devices"),
        kernelCpuMonitoringEnabled: captured,
        diskMonitoringEnabled: captured && selection.Includes("disk"),
        networkMonitoringEnabled: captured && selection.Includes("network"),
        wmiMonitoringEnabled: captured && selection.Includes("wmi"),
        powerMonitoringEnabled: captured && selection.Includes("cpu"),
        stackMonitoringEnabled: captured && stacks,
        monitoringSelectionKnown: captured,
        processorIdleParkingMonitoringEnabled: captured && selection.Includes("cpu"),
        fullCapture: captured && selection.IsFull,
        captureFocus: selection.IncludedScopes,
        wheaMonitoringEnabled: captured && (selection.Includes("cpu") || selection.Includes("memory")),
        storPortMonitoringEnabled: captured && selection.Includes("disk"),
        resourceExhaustionMonitoringEnabled: captured && selection.Includes("memory"),
        tcpipConnectMonitoringEnabled: captured && selection.Includes("network"));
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
        CaptureSources = captured ? CaptureSources(selection, stacks, profile) : [],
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
            ["Winsock AFD"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.WinsockAfd),
            [".NET ThreadPoolIO"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.DotNetThreadPool),
            ["PnP"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.PnP),
            ["WLAN"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.Wlan),
            ["Audio"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.Audio),
            ["GPU TDR"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.Gpu),
            ["Win32k UI"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.Win32k),
            ["WHEA"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.Whea),
            ["StorPort"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.StorPort),
            ["Resource-Exhaustion"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.ResourceExhaustion),
            ["WMI 11/13/5858"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.Wmi),
            ["TCPIP ConnectPath"] = trace.DeviceEvents.Count(e => e.Source == DeviceSource.Tcpip),
            ["Memory WorkingSet snapshots"] = trace.WorkingSetSnapshots.Count,
            ["ProcessMemory snapshots"] = trace.CaptureMetadata?.ProcessMemory?.Count ?? 0,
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

static string BuildTriageMarkdown(TriageReport report)
{
    StringBuilder markdown = new();
    markdown.AppendLine("# Counter-only 系統快篩").AppendLine()
        .AppendLine($"- 開始時間:{report.StartedAt:yyyy-MM-dd HH:mm:ss}")
        .AppendLine($"- 量測時間:{report.DurationSeconds:F1} 秒(要求 {report.RequestedSeconds} 秒)")
        .AppendLine($"- Counter 取樣間隔:{report.SampleIntervalMs} ms")
        .AppendLine($"- CPU P95:{report.CpuP95:F1}%")
        .AppendLine($"- 單核心最大 CPU P95/Max:{report.MaxCoreCpuP95:F1}/{report.MaxCoreCpuMax:F1}%;≥80% {report.MaxCoreCpuAbove80Seconds:F1} 秒")
        .AppendLine($"- Processor Queue Length P95/Max:{report.ProcessorQueueP95:F1}/{report.ProcessorQueueMax:F1};≥1 {report.ProcessorQueueAbove1Seconds:F0} 秒")
        .AppendLine($"- DPC/Interrupt P95:{report.DpcP95:F1}/{report.InterruptP95:F1}%")
        .AppendLine($"- 可用記憶體最低:{report.AvailableMemoryMinMb:F0} MB ({report.AvailableMemoryMinPercent:F1}%)")
        .AppendLine($"- 磁碟忙碌 P95(_Total % Disk Time,多磁碟可超過 100%):{report.DiskBusyP95:F1}%")
        .AppendLine($"- 磁碟延遲:各取樣全磁碟平均延遲(Avg. Disk sec/Transfer _Total)的 P95 {report.DiskLatencyP95Ms:F2} ms;不是逐 I/O 延遲 P95")
        .AppendLine()
        .AppendLine("建議的深入追蹤焦點:");
    foreach (string focus in report.RecommendedFocus) markdown.AppendLine($"- {focus}");
    string[] focusIds = [.. report.RecommendedFocus.Select(focus => focus switch
    {
        "CPU" => "cpu",
        "Memory" => "memory",
        "Disk" => "disk",
        _ => "",
    }).Where(focus => focus.Length > 0)];
    if (focusIds.Length == report.RecommendedFocus.Count)
        markdown.AppendLine().AppendLine($"可用 `--focus {string.Join(",", focusIds)}` 收斂下一次 ETW 擷取來源。");
    else if (report.RecommendedFocus.Contains(WindowsTriage.InsufficientWindowMessage))
        markdown.AppendLine().AppendLine($"量測不足 {WindowsTriage.MinRecommendationSeconds:F0} 秒，不提供焦點建議；請延長快篩時間。");
    else
        markdown.AppendLine().AppendLine("沒有單一資源飽和訊號；可保留完整來源或依實際症狀選擇焦點。");
    markdown.AppendLine().AppendLine("此快篩只使用 Windows 效能計數器；建議是定位線索，不等同 ETW 因果證據。");
    return markdown.ToString();
}

static HashSet<string>? ParseFocus(string? value)
{
    if (value is null) return null;
    string[] requested = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    if (requested.Length == 0) throw new ArgumentException("--focus requires one or more comma-separated focus names.");
    if (requested.Length == 1 && requested[0].Equals("full", StringComparison.OrdinalIgnoreCase)) return null;
    string[] supported = ["cpu", "memory", "disk", "network", "gpu", "audio", "ui", "devices", "fileio", "deep"];
    HashSet<string> focus = new(requested, StringComparer.OrdinalIgnoreCase);
    string[] unknown = [.. focus.Except(supported, StringComparer.OrdinalIgnoreCase)];
    if (unknown.Length > 0) throw new ArgumentException($"Unknown --focus value(s): {string.Join(", ", unknown)}.");
    return focus;
}

static List<string> CaptureSources(CaptureSelection selection, bool stacks, bool profile)
{
    List<string> sources = ["Kernel: Process, Thread, ImageLoad, CSwitch, Dispatcher, DPC, Interrupt"];
    if (selection.Includes("disk")) sources.Add("Kernel DiskIO, StorPort(Warning 以上)");
    if (selection.Includes("network"))
        sources.Add("Kernel TcpIp, Microsoft-Windows-TCPIP ConnectPath, Winsock AFD, .NET ThreadPoolIO");
    if (selection.Includes("wmi")) sources.Add("WMI-Activity");
    if (selection.Includes("cpu") || selection.Includes("memory")) sources.Add("WHEA-Logger");
    if (selection.Includes("memory")) sources.Add("Kernel HardFaults, Kernel Memory(MemInfo), Resource-Exhaustion-Detector");
    if (selection.Includes("gpu")) sources.Add("DxgKrnl GPU, TDR; DWM frame/composition");
    if (selection.Includes("audio")) sources.Add("Audio");
    if (selection.Includes("ui")) sources.Add("Win32k UI");
    if (selection.Includes("devices")) sources.Add("USB, Kernel-PnP");
    if (selection.Includes("wlan")) sources.Add("WLAN-AutoConfig");
    if (selection.Includes("fileio")) sources.Add("Kernel FileIO");
    if (selection.Includes("deep")) sources.Add("ALPC, SystemCall");
    if (selection.Includes("cpu")) sources.Add("CPU frequency/power/thermal, C-state exit and core parking");
    if (stacks) sources.Add("Kernel stacks: ContextSwitch, ReadyThread");
    if (profile) sources.Add("Profile samples and Profile stacks");
    return sources;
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

static (uint EventsLost, uint BuffersLost) Capture(string path, int seconds, bool stacks, bool profile, CaptureSelection selection)
{
    TraceSessionBuilder builder = new TraceSessionBuilder()
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_PROCESS)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_THREAD)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_IMAGE_LOAD)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_CSWITCH)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_DISPATCHER)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_DPC)
        .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_INTERRUPT);

    if (selection.Includes("disk")) builder.WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_DISK_IO);
    if (selection.Includes("network")) builder.WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_NETWORK_TCPIP)
        .WithProvider(ErrorProviders.Tcpip, ErrorProviders.TcpipConnectPathKeyword)
        .WithNetworkIoMonitoring();
    if (selection.Includes("wmi")) builder.WithProvider(TraceSessionBuilder.WmiActivityProviderGuid);
    if (selection.Includes("cpu") || selection.Includes("memory")) builder.WithProvider(ErrorProviders.Whea);
    // StorPort 只收 Warning 以上,避免逐 I/O 的 Verbose 事件灌爆 trace。
    if (selection.Includes("disk")) builder.WithProvider(ErrorProviders.StorPort, 3, 0xFFFFFFFFFFFFFFFF);
    if (selection.Includes("memory")) builder.WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_MEMORY_HARD_FAULTS)
        .WithProvider(TraceSessionBuilder.KernelMemoryProviderGuid, 5,
            TraceSessionBuilder.KernelMemoryMemInfoKeyword | TraceSessionBuilder.SystemMemoryWorkingSetKeyword,
            captureStateOnEnable: true, captureStateOnStop: true)
        .WithProvider(ErrorProviders.ResourceExhaustion);
    if (selection.Includes("gpu")) builder
        .WithGpuMonitoring(TraceSessionBuilder.DxgKrnlPowerKeyword)
        .WithDisplayFrameMonitoring();
    if (selection.Includes("cpu")) builder.WithSystemPowerMonitoring(includeProcessorDeliveredFrequency: true,
        includeProcessorIdleAndParking: true);
    if (selection.Includes("devices")) builder.WithCameraMonitoring(UsbTransferTraceLevel.Headers).WithPnPMonitoring();
    if (selection.Includes("wlan") || selection.Includes("devices")) builder.WithWlanMonitoring();
    if (selection.Includes("audio")) builder.WithAudioGlitchMonitoring();
    if (selection.Includes("ui")) builder.WithWin32kUiMonitoring();
    if (selection.Includes("fileio")) builder.WithFileIoMonitoring(includeInit: true);
    if (selection.Includes("deep")) builder.WithAlpcMonitoring().WithSystemCallMonitoring();

    builder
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
    using CaptureMetadataSampler metadataSampler = new(path);
    try
    {
        session.Start();
        metadataSampler.Start();
        Console.WriteLine($"擷取中,最長 {seconds} 秒。請重現問題(例如播放音樂時開啟程式),完成後按 Ctrl+C 提早結束。");
        for (int elapsed = 0; elapsed < seconds && !stop.IsCancellationRequested; elapsed++)
        {
            try { Task.Delay(1000, stop.Token).Wait(); } catch (AggregateException) { break; }
            if ((elapsed + 1) % 10 == 0) Console.WriteLine($"  {elapsed + 1}/{seconds} 秒");
        }
    }
    finally
    {
        try { session.Stop(); }
        finally
        {
            try { metadataSampler.Stop(); }
            finally { Console.CancelKeyPress -= handler; }
        }
    }
    return (session.EventsLost, session.LogBuffersLost + session.RealTimeBuffersLost);
}
