using System.Runtime.InteropServices;

namespace ConsoleApp_SystemHealth;

internal sealed record TriageSample(DateTime Time, double CpuPercent, double AvailableMemoryMb, double DiskBusyPercent, double DiskLatencyMs);
internal sealed record TriageReport(
    DateTime StartedAt,
    int RequestedSeconds,
    double DurationSeconds,
    double CpuP95,
    double AvailableMemoryMinMb,
    double AvailableMemoryMinPercent,
    double DiskBusyP95,
    double DiskLatencyP95Ms,
    IReadOnlyList<string> RecommendedFocus,
    IReadOnlyList<TriageSample> Samples);

internal static class WindowsTriage
{
    private const uint PdhFormatDouble = 0x00000200;
    private const uint PdhStatusValidData = 0;
    private const uint PdhStatusNewData = 1;
    private const int SampleIntervalMs = 1000;

    private static readonly string[] CounterPaths =
    [
        @"\Processor(_Total)\% Processor Time",
        @"\Memory\Available MBytes",
        @"\PhysicalDisk(_Total)\% Disk Time",
        @"\PhysicalDisk(_Total)\Avg. Disk sec/Transfer",
    ];

    public static TriageReport Capture(int seconds, CancellationToken cancellationToken)
    {
        DateTime startedAt = DateTime.Now;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        using PdhQuery query = new(CounterPaths);
        query.Collect();
        ulong totalMemoryBytes = GetTotalPhysicalMemory();

        List<TriageSample> samples = [];
        for (int i = 0; i < seconds; i++)
        {
            if (cancellationToken.WaitHandle.WaitOne(SampleIntervalMs)) break;
            query.Collect();
            samples.Add(new(DateTime.Now,
                Math.Clamp(query.Read(0), 0, 100),
                Math.Max(0, query.Read(1)),
                Math.Max(0, query.Read(2)),
                Math.Max(0, query.Read(3) * 1000)));
            if ((i + 1) % 10 == 0) Console.WriteLine($"  {i + 1}/{seconds} 秒");
        }
        if (samples.Count == 0) throw new InvalidOperationException("No counter samples were collected.");

        double cpuP95 = Stats.Percentile(Stats.Sorted(samples.Select(s => s.CpuPercent)), 95);
        double memoryMin = samples.Min(s => s.AvailableMemoryMb);
        double memoryMinPercent = memoryMin / (totalMemoryBytes / 1024d / 1024d) * 100;
        double diskBusyP95 = Stats.Percentile(Stats.Sorted(samples.Select(s => s.DiskBusyPercent)), 95);
        double diskLatencyP95 = Stats.Percentile(Stats.Sorted(samples.Select(s => s.DiskLatencyMs)), 95);

        return new(startedAt, seconds, timer.Elapsed.TotalSeconds, cpuP95, memoryMin, memoryMinPercent, diskBusyP95, diskLatencyP95,
            RecommendFocus(cpuP95, memoryMinPercent, diskBusyP95, diskLatencyP95), samples);
    }

    internal static IReadOnlyList<string> RecommendFocus(double cpuP95, double availableMemoryMinPercent,
        double diskBusyP95, double diskLatencyP95Ms)
    {
        List<string> focus = [];
        if (cpuP95 >= 80) focus.Add("CPU");
        if (availableMemoryMinPercent <= 10) focus.Add("Memory");
        if (diskBusyP95 >= 80 || diskLatencyP95Ms >= 50) focus.Add("Disk");
        if (focus.Count == 0) focus.Add("No dominant CPU/memory/disk saturation detected; collect a symptom-focused trace if needed.");
        return focus;
    }

    private static ulong GetTotalPhysicalMemory()
    {
        MemoryStatus status = new() { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "GlobalMemoryStatusEx failed.");
        if (status.TotalPhysical == 0) throw new InvalidOperationException("GlobalMemoryStatusEx returned zero physical memory.");
        return status.TotalPhysical;
    }

    private sealed class PdhQuery : IDisposable
    {
        private readonly IntPtr _query;
        private readonly IntPtr[] _counters;

        public PdhQuery(IReadOnlyList<string> counterPaths)
        {
            uint status = PdhOpenQuery(null, IntPtr.Zero, out _query);
            EnsureSuccess(status, "PdhOpenQuery");
            _counters = new IntPtr[counterPaths.Count];
            try
            {
                for (int i = 0; i < counterPaths.Count; i++)
                {
                    status = PdhAddEnglishCounter(_query, counterPaths[i], IntPtr.Zero, out _counters[i]);
                    EnsureSuccess(status, $"PdhAddEnglishCounter({counterPaths[i]})");
                }
            }
            catch
            {
                PdhCloseQuery(_query);
                throw;
            }
        }

        public void Collect()
        {
            uint status = PdhCollectQueryData(_query);
            EnsureSuccess(status, "PdhCollectQueryData");
        }

        public double Read(int index)
        {
            uint status = PdhGetFormattedCounterValue(_counters[index], PdhFormatDouble, out _, out PdhFormattedValue value);
            EnsureSuccess(status, $"PdhGetFormattedCounterValue({CounterPaths[index]})");
            if (value.CStatus is not (PdhStatusValidData or PdhStatusNewData) || !double.IsFinite(value.DoubleValue))
                throw new InvalidOperationException($"Counter {CounterPaths[index]} returned invalid data status 0x{value.CStatus:X8}.");
            return value.DoubleValue;
        }

        public void Dispose()
        {
            uint status = PdhCloseQuery(_query);
            EnsureSuccess(status, "PdhCloseQuery");
        }

        private static void EnsureSuccess(uint status, string operation)
        {
            if (status != 0) throw new InvalidOperationException($"{operation} failed with PDH status 0x{status:X8}.");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFormattedValue
    {
        public uint CStatus;
        public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")]
    private static extern uint PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string fullCounterPath, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll", EntryPoint = "PdhCollectQueryData")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterValue")]
    private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint counterType, out PdhFormattedValue value);

    [DllImport("pdh.dll", EntryPoint = "PdhCloseQuery")]
    private static extern uint PdhCloseQuery(IntPtr query);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);
}
