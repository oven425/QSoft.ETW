using QSoft.ETW;

if (args.Length != 1)
    throw new ArgumentException("Supply an ETL containing FileIO and DiskIO events.");

var reader = new EtlFileReader();
#if ANALYSIS
reader.UseBuiltInAnalysis();
var processes = reader.UseProcesses();
long contextSwitches = 0;
reader.ThreadCSwitch += (in CSwitchEventInfo _) => contextSwitches++;
#endif
#if GPU_PLUGIN
var gpu = reader.UseGpuData();
long gpuEvents = 0;
reader.GpuEvent += (IGpuEvent _) => gpuEvents++;
#endif
#if USB_PLUGIN
var usb = reader.UseUsbData();
long usbEvents = 0;
reader.Usb += (in UsbEventInfo _) => usbEvents++;
#endif
#if INTERRUPT_PLUGIN
var interrupts = reader.UseInterruptHandlingData();
#endif
#if FILE_IO
long fileCount = 0;
long fileOperations = 0;
reader.FileIO += (in FileIOEventInfo _) => fileCount++;
reader.FileIoOperation += (in FileIoMatchedOperation _) => fileOperations++;
#endif
#if DISK_IO
long diskCount = 0;
long diskOperations = 0;
reader.DiskIoComplete += (in DiskIoCompleteEventInfo _) => diskCount++;
reader.DiskIoOperation += (in DiskIoMatchedOperation _) => diskOperations++;
#endif
reader.ProcessFile(args[0]);
if (reader.TotalEventCount == 0)
    throw new InvalidOperationException("The trace contains no events.");
#if ANALYSIS
var analysis = reader.Result.Analysis ?? throw new InvalidOperationException("Analysis did not complete.");
if (contextSwitches == 0 || analysis.ProcessCpuSummaries.Count == 0 || processes.Result.Processes.Count == 0)
    throw new InvalidOperationException("The trace did not exercise analysis and process callbacks.");
Console.WriteLine($"Analysis: switches={contextSwitches}, CPU summaries={analysis.ProcessCpuSummaries.Count}, processes={processes.Result.Processes.Count}");
#endif
#if GPU_PLUGIN
if (gpuEvents == 0 || gpu.Result.Adapters.Count == 0)
    throw new InvalidOperationException("The trace did not exercise GPU callbacks and aggregation.");
Console.WriteLine($"GPU: events={gpuEvents}, adapters={gpu.Result.Adapters.Count}");
#endif
#if USB_PLUGIN
if (usbEvents > 0 && usb.Result.EventCounts.Count == 0)
    throw new InvalidOperationException("USB callbacks did not reach the collector.");
Console.WriteLine($"USB: events={usbEvents}, event types={usb.Result.EventCounts.Count}");
#endif
#if INTERRUPT_PLUGIN
if (interrupts.Result.DeferredProcedureCalls.Count == 0)
    throw new InvalidOperationException("The trace did not exercise interrupt aggregation.");
Console.WriteLine($"Interrupts: DPCs={interrupts.Result.DeferredProcedureCalls.Count}, ISRs={interrupts.Result.InterruptServiceRoutines.Count}");
#endif
#if FILE_IO
if (fileCount == 0 || fileOperations == 0)
    throw new InvalidOperationException("The trace did not exercise FileIO events and matching.");
Console.WriteLine($"FileIO={fileCount}, matched={fileOperations}");
#endif
#if DISK_IO
if (diskCount == 0 || diskOperations != diskCount)
    throw new InvalidOperationException("The trace did not exercise DiskIO completions and matching callbacks.");
Console.WriteLine($"DiskIO={diskCount}, matched callbacks={diskOperations}");
#endif
Console.WriteLine($"PASS TotalEvents={reader.TotalEventCount}");
