using QSoft.ETW;
using QSoft.ETW.UseAnalyzer.Analysis;
using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8;
if (args is ["--help"] or ["-h"])
{
    Console.WriteLine("用法：QSoft.ETW.UseAnalyzer --probe <file.etl>");
    Console.WriteLine("      QSoft.ETW.UseAnalyzer --snapshot <file.etl> <起始格> <結束格不含> <output.json>");
    Console.WriteLine("      QSoft.ETW.UseAnalyzer --timeline <file.etl> <output.json>");
    Console.WriteLine("      QSoft.ETW.UseAnalyzer --capture <秒數> <output.etl>（需系統管理員）");
    Console.WriteLine("輸出為觀察資料，尚非互動式報表或健康診斷。");
    return 0;
}

bool snapshot = args.Length == 5 && args[0] == "--snapshot";
bool probe = args.Length == 2 && args[0] == "--probe";
bool timeline = args.Length == 3 && args[0] == "--timeline";
bool capture = args.Length == 3 && args[0] == "--capture";
if (!snapshot && !probe && !timeline && !capture)
{
    Console.Error.WriteLine("參數錯誤；使用 --help 查看用法。");
    return 1;
}

if (capture)
{
    if (!int.TryParse(args[1], out int seconds) || seconds is < 1 or > 3600)
    {
        Console.Error.WriteLine("擷取秒數必須介於 1 到 3600 秒。");
        return 1;
    }

    string outputPath = Path.GetFullPath(args[2]);
    if (!string.Equals(Path.GetExtension(outputPath), ".etl", StringComparison.OrdinalIgnoreCase))
    {
        Console.Error.WriteLine("追蹤輸出路徑必須使用 .etl 副檔名。");
        return 1;
    }
    if (File.Exists(outputPath) || Directory.Exists(outputPath))
    {
        Console.Error.WriteLine($"拒絕覆寫既有追蹤檔：{outputPath}");
        return 1;
    }

    try
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += handler;
        try
        {
            using TraceSession session = new TraceSessionBuilder()
                .WithConfig(KernelTraceFlags.EVENT_TRACE_FLAG_PROCESS |
                    KernelTraceFlags.EVENT_TRACE_FLAG_PROCESS_COUNTERS |
                    KernelTraceFlags.EVENT_TRACE_FLAG_THREAD |
                    KernelTraceFlags.EVENT_TRACE_FLAG_CSWITCH |
                    KernelTraceFlags.EVENT_TRACE_FLAG_DISPATCHER |
                    KernelTraceFlags.EVENT_TRACE_FLAG_DPC |
                    KernelTraceFlags.EVENT_TRACE_FLAG_INTERRUPT |
                    KernelTraceFlags.EVENT_TRACE_FLAG_DISK_IO |
                    KernelTraceFlags.EVENT_TRACE_FLAG_DISK_IO_INIT |
                    KernelTraceFlags.EVENT_TRACE_FLAG_MEMORY_HARD_FAULTS |
                    KernelTraceFlags.EVENT_TRACE_FLAG_NETWORK_TCPIP)
                .WithProvider(TraceSessionBuilder.KernelMemoryProviderGuid,
                    TraceSessionBuilder.KernelMemoryMemInfoKeyword | TraceSessionBuilder.KernelMemoryMemInfoExKeyword)
                .WithSystemPowerMonitoring(includeProcessorDeliveredFrequency: true)
                .WithGpuMonitoring()
                .WithCameraMonitoring()
                .WithAudioGlitchMonitoring(includeStreamEvents: true)
                .WithMmcssMonitoring()
                .WithStorPortMonitoring()
                .WithDiskMonitoring()
                .WithNetworkIoMonitoring()
                .WithTcpipDiagnosticMonitoring()
                .WithWheaMonitoring()
                .WithPnPMonitoring()
                .WithEtwFileCompression()
                .WithSessionNamePrefix("UseAnalyzer")
                .WithOutputPath(outputPath)
                .Build();
            if (!session.IsElevated())
                throw new UnauthorizedAccessException("ETW 擷取需要以系統管理員身分執行。");

            session.Start();
            try
            {
                Console.WriteLine($"擷取中：{seconds} 秒；輸出 {outputPath}");
                await Task.Delay(TimeSpan.FromSeconds(seconds), cancellation.Token);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                Console.WriteLine("收到取消要求，正在停止追蹤。");
            }
            finally
            {
                session.Stop();
            }
            return cancellation.IsCancellationRequested ? 2 : 0;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"{ex.GetType().Name}: {ex.Message}");
        return 1;
    }
}

string path = args[1];
int startBucket = 0, endBucket = 0;
if (snapshot && (!int.TryParse(args[2], out startBucket) || !int.TryParse(args[3], out endBucket) ||
    startBucket < 0 || endBucket <= startBucket))
{
    Console.Error.WriteLine("視窗必須使用非負的起始格與大於起始格的結束格。");
    return 1;
}

try
{
    var reader = new EtlFileReader();
    var cpuPending = reader.UseCpuSchedulingData();
    var memoryPending = reader.UseMemoryUtilizationData();
    var processMemoryPending = reader.UseProcessWorkingSetData();
    var diskPending = reader.UseDiskIoData();
    var processDiskIoPending = reader.UseProcessDiskIoData();
    var faultsPending = reader.UseHardFaultData();
    var processFaultsPending = reader.UseProcessHardFaultData();
    var networkPending = reader.UseNetworkData();
    var tcpipPending = reader.UseTcpipDiagnosticData();
    var storagePending = reader.UseStorageHealthData();
    var wheaPending = reader.UseWheaData();
    var audioPending = reader.UseAudioData();
    var mmcssPending = reader.UseMmcssData();
    var gpuPending = reader.UseGpuData();
    var interruptPending = reader.UseInterruptHandlingData();
    var usbPending = reader.UseUsbData();
    var meterPending = reader.UseEnergyMeterData();
    var processPending = reader.UseProcesses();
    var tdrPending = reader.UseGpuTdrData();
    var processorPerfPending = reader.UseProcessorPerformanceData();
    reader.ProcessFile(path);
    ICpuSchedulingDataSource cpu = cpuPending.Result;
    IMemoryUtilizationDataSource memory = memoryPending.Result;
    IProcessWorkingSetDataSource processMemory = processMemoryPending.Result;
    IDiskIoDataSource disk = diskPending.Result;
    IProcessDiskIoDataSource processDiskIo = processDiskIoPending.Result;
    IHardFaultDataSource faults = faultsPending.Result;
    IProcessHardFaultDataSource processFaults = processFaultsPending.Result;
    INetworkDataSource network = networkPending.Result;
    ITcpipDiagnosticDataSource tcpip = tcpipPending.Result;
    IStorageHealthDataSource storage = storagePending.Result;
    IWheaDataSource whea = wheaPending.Result;
    IAudioDataSource audio = audioPending.Result;
    IMmcssDataSource mmcss = mmcssPending.Result;
    IGpuDataSource gpu = gpuPending.Result;
    var gpuSeries = gpu.GetGpuEngineSeries(cpu.Grid);
    IInterruptHandlingDataSource interrupts = interruptPending.Result;
    var interruptSeries = interrupts.GetInterruptSeries(cpu.Grid);
    IUsbDataSource usb = usbPending.Result;
    var usbSeries = usb.GetUsbCameraSeries(cpu.Grid);
    IEnergyMeterDataSource meter = meterPending.Result;
    var meterSeries = meter.GetEnergyMeterSeries(cpu.Grid);
    uint pageSize = reader.Result.MemoryPageSizeBytes;
    double? usableMemoryMiB = reader.Result.UsableMemorySizeBytes > 0
        ? reader.Result.UsableMemorySizeBytes / 1048576d
        : null;
    MemoryUtilizationSeries? memorySeries = pageSize > 0 ? memory.GetMemorySeries(cpu.Grid, pageSize) : null;
    var processMemorySeries = pageSize > 0 ? processMemory.GetProcessWorkingSetSeries(cpu.Grid, pageSize) :
        new Dictionary<uint, ProcessWorkingSetSeries>();
    int windowEnd = snapshot ? endBucket : cpu.Grid.Count;
    var windowAnalyzer = new WindowAnalyzer(cpu, disk, network, faults, memorySeries);
    WindowObservations observations = windowAnalyzer.Analyze(startBucket, windowEnd);
    var processRanking = new ProcessCpuRanking(cpu, processPending.Result).Rank(startBucket, windowEnd);
    TraceEvidence evidence = TraceEvidence.Create(cpu, disk, network, faults, memory, pageSize);
    IGpuTdrDataSource tdr = tdrPending.Result;
    IProcessorPerformanceDataSource processorPerf = processorPerfPending.Result;
    if (snapshot)
    {
        SnapshotReport report = SnapshotReport.Create(cpu.Grid, startBucket, windowEnd, observations, processRanking,
            gpuSeries, gpu.EngineExecutions.Count, gpu.UnresolvedDmaSubmitCount, evidence, usableMemoryMiB);
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(report, SnapshotJsonContext.Default.SnapshotReport);
        using var output = new FileStream(args[4], FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write(json);
        Console.WriteLine($"已輸出單一視窗觀察資料至 {args[4]}。");
        return 0;
    }
    if (timeline)
    {
        TimelineReport report = TimelineReport.Create(cpu, disk, network, faults, memorySeries,
            processPending.Result, gpuSeries, gpu.GetGpuProcessExecutionSeries(cpu.Grid), processorPerf, interruptSeries, meterSeries,
            processMemorySeries, new(processMemory.Snapshots.Count, processMemory.Snapshots.Sum(x => x.Processes.Count), pageSize),
            processDiskIo, processFaults, gpu.EngineExecutions.Count, gpu.UnresolvedDmaSubmitCount, evidence,
            TimelineEvents.Create(cpu.Grid, audio, tdr, whea, usbSeries, tcpip, storage, mmcss), usableMemoryMiB);
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(report, TimelineJsonContext.Default.TimelineReport);
        using var output = new FileStream(args[2], FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write(json);
        Console.WriteLine($"已輸出時間格線觀察資料至 {args[2]}。");
        return 0;
    }
    Console.WriteLine($"追蹤：{cpu.Grid.Start:O} 至 {cpu.Grid.End:O}；格線數 {cpu.Grid.Count}");
    Console.WriteLine($"CSwitch={cpu.SwitchEvents:N0}，ReadyThread={cpu.ReadyEvents:N0}，記憶體快照={memory.Snapshots.Count:N0}");
    Console.WriteLine($"核心={cpu.Processors.Count}，已歸屬 PID={cpu.Processes.Count}，未歸屬執行秒數={cpu.UnattributedRunningSeconds.Sum():F3}");
    Console.WriteLine($"已觀察核心秒數={cpu.Processors.Values.Sum(x => x.ObservedSeconds.Sum()):F3}，非 Idle 執行秒數={cpu.Processors.Values.Sum(x => x.BusySeconds.Sum()):F3}（未修正 DPC/ISR）");
    Console.WriteLine($"已觀察 Ready 秒數={cpu.ReadySeconds.Sum():F3}，已完成 Ready 樣本={Enumerable.Range(0, cpu.Grid.Count).Sum(i => cpu.CompletedReadyLatency.Count(i)):N0}，未完成區間={cpu.IncompleteReadyIntervals:N0}");
    Console.WriteLine($"切換不一致={cpu.MismatchedSwitches:N0}，事件倒序={cpu.OutOfOrderEvents:N0}，重複 Ready={cpu.DuplicateReadyEvents:N0}，缺少 Ready 轉換={cpu.MissingReadyTransitions:N0}");
    Console.WriteLine($"事件遺失={cpu.EventsLost:N0}，緩衝區遺失={cpu.BuffersLost:N0}；ReadyThread=0 不代表 provider 已啟用且無等待。");
    var diskSeries = disk.Disks.Values.Append(disk.UnknownDisk).ToArray();
    Console.WriteLine($"DiskIo 完成={disk.CompletionCount:N0}，讀取位元組={diskSeries.Sum(x => x.ReadBytes.Sum()):N0}，寫入位元組={diskSeries.Sum(x => x.WriteBytes.Sum()):N0}");
    Console.WriteLine($"磁碟編號缺失={disk.MissingDiskNumberCount:N0}，大小缺失={disk.MissingTransferSizeCount:N0}，未配對 Init={disk.UnmatchedInitializations:N0}，未配對完成={disk.UnmatchedCompletions:N0}");
    Console.WriteLine($"HardFault={faults.EventCount:N0}，位元組={faults.Bytes.Sum():N0}，缺少延遲={faults.MissingLatencyCount:N0}；未觀察到事件不代表 provider 已啟用。");
    Console.WriteLine($"網路傳輸事件={network.TransferEvents:N0}，傳送位元組={network.System.SendBytes.Sum():N0}，接收位元組={network.System.ReceiveBytes.Sum():N0}（含 loopback）");
    Console.WriteLine($"TCP 重傳事件={network.TcpRetransmitEvents.Sum():N0}，TCPIP 診斷事件={tcpip.EventCount:N0}，保留重要事件={tcpip.Events.Count:N0}，解碼不完整={tcpip.DecodeIncompleteCount:N0}；事件數不等於封包數。");
    Console.WriteLine($"儲存裝置診斷事件={storage.EventCount:N0}，保留健康相關事件={storage.Events.Count:N0}，解碼不完整={storage.DecodeIncompleteCount:N0}；WHEA 事件={whea.Events.Count:N0}，解碼不完整={whea.DecodeIncompleteCount:N0}。");
    Console.WriteLine($"Audio 事件={audio.EventCount:N0}，保留={audio.Events.Count:N0}，解碼不完整={audio.DecodeIncompleteCount:N0}；MMCSS 事件={mmcss.EventCount:N0}，保留={mmcss.Events.Count:N0}，解碼不完整={mmcss.DecodeIncompleteCount:N0}。");
    Console.WriteLine($"GPU Node={gpuSeries.Count:N0}，執行區間={gpu.EngineExecutions.Count:N0}，無法關聯 DMA Submit={gpu.UnresolvedDmaSubmitCount:N0}；未觀察到事件不代表 GPU 閒置。");
    Console.WriteLine($"ISR={interrupts.InterruptServiceRoutines.Count:N0}，DPC={interrupts.DeferredProcedureCalls.Count:N0}，長 DPC 完成={interruptSeries.Values.Sum(x => x.LongDpcCompletions.Sum()):N0}；缺少事件不代表沒有中斷。");
    Console.WriteLine($"USBVideo 畫面={usbSeries.VideoFrames.Sum():N0}，USB 錯誤事件={usbSeries.UsbErrors.Sum():N0}；USB 錯誤不一定與相機有關。");
    Console.WriteLine($"能源計量通道={meterSeries.Count:N0}，計量區間={meter.Intervals.Count:N0}；不同通道不可任意相加。");
    string responseP95 = observations.DiskResponseP95Overflow ? "超出直方圖範圍" :
        observations.ObservedDiskResponseP95Milliseconds is double ms ? $"{ms:F3} ms" : "無樣本";
    string cpuPercent = observations.ObservedNonIdlePercent is double percent ? $"{percent:F1}%" : "無觀察";
    Console.WriteLine($"全程已觀察非 Idle 佔比={cpuPercent}（非完整 CPU 使用率）；磁碟完成事件延遲 p95={responseP95}，樣本={observations.DiskResponseSamples:N0}。");
    string available = observations.MinimumAvailableMiB is double mib ? $"{mib:F1} MiB" :
        pageSize == 0 && memory.Snapshots.Count > 0 ? "無法換算" : "無快照";
    Console.WriteLine($"可用記憶體快照最低值={available}，快照={observations.MemorySamples:N0}；網路與 hard fault 統計僅反映已觀察事件。");
    if (pageSize == 0 && memory.Snapshots.Count > 0)
        Console.WriteLine("ETL 缺少系統分頁大小，無法換算記憶體快照。");
    Console.WriteLine($"已觀察排程 PID={processRanking.Count:N0}，同視窗生命週期不唯一={processRanking.Count(x => x.AmbiguousLifetime):N0}；排名不是問題成因。");
    Console.WriteLine($"已知缺漏：CPU={evidence.Cpu.IsKnownIncomplete}，ReadyThread={evidence.ReadyThread.IsKnownIncomplete}，記憶體={evidence.Memory.IsKnownIncomplete}，磁碟={evidence.Disk.IsKnownIncomplete}，網路={evidence.Network.IsKnownIncomplete}，HardFault={evidence.HardFault.IsKnownIncomplete}；未發現缺漏不代表資料完整。");
    Console.WriteLine($"GPU TDR 相關事件={tdr.Events.Count:N0}，未完整解碼={tdr.DecodeIncompleteCount:N0}；事件數不等於 TDR 次數。");
    Console.WriteLine($"處理器 DeliveredFrequency 事件={processorPerf.EventCount:N0}，無效時間={processorPerf.InvalidDurationCount:N0}，處理器={processorPerf.Processors.Count:N0}；低頻率不等於節流。");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"{ex.GetType().Name}: {ex.Message}");
    return 1;
}
