using QSoft.ETW;

if (args.Length is < 1 or > 2)
    throw new ArgumentException("Supply an ETL path and optionally --require-events.");

var reader = new EtlFileReader();
long callbacks = 0;
#if MODULE_Network
reader.TcpIpTransfer += (in TcpIpTransferEventInfo _) => callbacks++;
reader.TcpIpControl += (in TcpIpControlEventInfo _) => callbacks++;
#elif MODULE_StackWalk
new EtlFileReader().AssertSyntheticStackWalk();
reader.StackWalk += _ => callbacks++;
#elif MODULE_Gpu
reader.DxgKrnl += (in DxgKrnlEventInfo _) => callbacks++;
#elif MODULE_Wmi
reader.WmiActivity_11 += (in WmiActivityEventInfo_11 _) => callbacks++;
#elif MODULE_Process
reader.ProcessStart += (in ProcessInfo _) => callbacks++;
reader.ProcessDCStart += (in ProcessInfo _) => callbacks++;
#elif MODULE_Thread
reader.ThreadCSwitch += (in CSwitchEventInfo _) => callbacks++;
#elif MODULE_PerfInfo
reader.PerfInfoDPC += (in DpcEventInfo _) => callbacks++;
#elif MODULE_Memory
reader.HardFault += (in HardFaultEventInfo _) => callbacks++;
#elif MODULE_Image
reader.ImageLoad += (in ImageLoadEventInfo _) => callbacks++;
reader.ImageDCStart += (in ImageLoadEventInfo _) => callbacks++;
#elif MODULE_Service
reader.ServiceStatusChange += (in ServiceStatusChangeEventInfo _) => callbacks++;
#elif MODULE_SystemConfig
reader.SystemConfigRecord += (in SystemConfigEventInfo _) => callbacks++;
#elif MODULE_Power
reader.SystemPowerStateChange += (in SystemPowerEventInfo _) => callbacks++;
#elif MODULE_Usb
reader.Usb += (in UsbEventInfo _) => callbacks++;
#elif MODULE_ManifestKernel
reader.CorrelationEvent += (in CorrelationEventInfo _) => callbacks++;
#endif
reader.ProcessFile(args[0]);
if (reader.TotalEventCount == 0)
    throw new InvalidOperationException("The ETL contained no events.");
if (args.Length == 2 && (args[1] != "--require-events" || callbacks == 0))
    throw new InvalidOperationException("The selected module did not produce the required callbacks.");
Console.WriteLine($"PASS total={reader.TotalEventCount}, callbacks={callbacks}");

#if MODULE_StackWalk
namespace QSoft.ETW
{
    public sealed partial class EtlFileReader
    {
        internal unsafe void AssertSyntheticStackWalk()
        {
            bool seen = false;
            StackWalk += e => seen = e.ProcessId == 42 && e.ThreadId == 43 &&
                e.Addresses.Length == 1 && e.Addresses[0] == 0x1234;
            _timestampClockType = EtwNativeConstants.EVENT_TRACE_CLOCK_SYSTEMTIME;
            long time = DateTime.UtcNow.ToFileTimeUtc();
            ulong* payload = stackalloc ulong[] { (ulong)time, ((ulong)43 << 32) | 42, 0x1234 };
            EVENT_RECORD record = default;
            record.EventHeader.ProviderId = s_stackWalkProviderId;
            record.EventHeader.TimeStamp = time;
            record.EventHeader.EventDescriptor.Opcode = 32;
            record.UserData = (nint)payload;
            record.UserDataLength = 24;
            OnEventRecord(&record);
            if (!seen) throw new InvalidOperationException("Synthetic StackWalk was not dispatched and decoded.");
        }
    }
}
#endif
