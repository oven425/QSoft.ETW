using System.Runtime.InteropServices;
using System.Text;

namespace ConsoleApp_SystemHealth;

internal sealed record TriageSample(DateTime Time, double CpuPercent, double MaxCoreCpuPercent, double ProcessorQueueLength,
    double DpcPercent, double InterruptPercent, double AvailableMemoryMb, double DiskBusyPercent, double DiskLatencyMs);
internal sealed record TriageReport(
    DateTime StartedAt,
    int RequestedSeconds,
    int SampleIntervalMs,
    double DurationSeconds,
    double CpuP95,
    double MaxCoreCpuP95,
    double MaxCoreCpuMax,
    double MaxCoreCpuAbove80Seconds,
    double ProcessorQueueP95,
    double ProcessorQueueMax,
    double ProcessorQueueAbove1Seconds,
    double DpcP95,
    double InterruptP95,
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
    private const uint PdhMoreData = 0x800007D2;
    internal const int SampleIntervalMs = 250;
    internal const double MinRecommendationSeconds = 10;
    internal const string InsufficientWindowMessage =
        "Counter window shorter than 10 s; rerun triage longer before choosing a focus.";

    private static readonly string[] CounterPaths =
    [
        @"\Processor(_Total)\% Processor Time",
        @"\Memory\Available MBytes",
        @"\PhysicalDisk(_Total)\% Disk Time",
        @"\PhysicalDisk(_Total)\Avg. Disk sec/Transfer",
        @"\Processor(_Total)\% DPC Time",
        @"\Processor(_Total)\% Interrupt Time",
        @"\System\Processor Queue Length",
    ];

    // [分類] Evidence | 資料: 每秒 per-core CPU、queue、DPC/Interrupt、memory 與 disk counters | 分母: 有效秒數與核心數 | 判讀: 單核尖峰保留 max/超門檻秒數,PDH invalid 直接報錯
    public static TriageReport Capture(int seconds, CancellationToken cancellationToken)
    {
        if (seconds <= 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        DateTime startedAt = DateTime.Now;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        string[] coreCounterPaths = [.. ExpandCounterPath(@"\Processor(*)\% Processor Time")
            .Where(path => !IsAggregateProcessorCounterPath(path))];
        if (coreCounterPaths.Length == 0)
            throw new InvalidOperationException("No per-core processor counters were expanded.");
        using PdhQuery query = new([.. CounterPaths, .. coreCounterPaths]);
        query.Collect();
        ulong totalMemoryBytes = GetTotalPhysicalMemory();

        List<TriageSample> samples = [];
        int coreCounterOffset = CounterPaths.Length;
        int sampleCount = checked((int)Math.Ceiling(seconds * 1000d / SampleIntervalMs));
        int samplesPerProgress = Math.Max(1, 10_000 / SampleIntervalMs);
        for (int i = 0; i < sampleCount; i++)
        {
            if (cancellationToken.WaitHandle.WaitOne(SampleIntervalMs)) break;
            query.Collect();
            double maxCoreCpu = coreCounterPaths.Select((_, index) => query.ReadPercent(coreCounterOffset + index)).Max();
            samples.Add(new(DateTime.Now,
                query.ReadPercent(0),
                maxCoreCpu,
                query.ReadNonNegative(6),
                query.ReadPercent(4),
                query.ReadPercent(5),
                query.ReadNonNegative(1),
                query.ReadNonNegative(2),
                query.ReadNonNegative(3) * 1000));
            if ((i + 1) % samplesPerProgress == 0)
                Console.WriteLine($"  {(i + 1) * SampleIntervalMs / 1000}/{seconds} 秒");
        }
        if (samples.Count == 0) throw new InvalidOperationException("No counter samples were collected.");

        double cpuP95 = Stats.Percentile(Stats.Sorted(samples.Select(s => s.CpuPercent)), 95);
        double maxCoreCpuP95 = Stats.Percentile(Stats.Sorted(samples.Select(s => s.MaxCoreCpuPercent)), 95);
        double maxCoreCpuMax = samples.Max(s => s.MaxCoreCpuPercent);
        double maxCoreCpuAbove80Seconds = SecondsAboveThreshold(samples.Select(s => s.MaxCoreCpuPercent), 80);
        double processorQueueP95 = Stats.Percentile(Stats.Sorted(samples.Select(s => s.ProcessorQueueLength)), 95);
        double processorQueueMax = samples.Max(s => s.ProcessorQueueLength);
        double processorQueueAbove1Seconds = SecondsAboveThreshold(samples.Select(s => s.ProcessorQueueLength), 1);
        double dpcP95 = Stats.Percentile(Stats.Sorted(samples.Select(s => s.DpcPercent)), 95);
        double interruptP95 = Stats.Percentile(Stats.Sorted(samples.Select(s => s.InterruptPercent)), 95);
        double memoryMin = samples.Min(s => s.AvailableMemoryMb);
        double memoryMinPercent = memoryMin / (totalMemoryBytes / 1024d / 1024d) * 100;
        double diskBusyP95 = Stats.Percentile(Stats.Sorted(samples.Select(s => s.DiskBusyPercent)), 95);
        double diskLatencyP95 = Stats.Percentile(Stats.Sorted(samples.Select(s => s.DiskLatencyMs)), 95);

        return new(startedAt, seconds, SampleIntervalMs, timer.Elapsed.TotalSeconds, cpuP95, maxCoreCpuP95, maxCoreCpuMax,
            maxCoreCpuAbove80Seconds, processorQueueP95, processorQueueMax, processorQueueAbove1Seconds,
            dpcP95, interruptP95, memoryMin, memoryMinPercent, diskBusyP95, diskLatencyP95,
            RecommendFocus(cpuP95, memoryMinPercent, diskBusyP95, diskLatencyP95, maxCoreCpuP95,
                processorQueueP95, dpcP95, interruptP95, maxCoreCpuAbove80Seconds, processorQueueAbove1Seconds,
                maxCoreCpuMax, samples.Count * SampleIntervalMs / 1000.0),
            samples);
    }

    internal static bool IsAggregateProcessorCounterPath(string path)
    {
        int open = path.IndexOf('(');
        int close = path.IndexOf(')', open + 1);
        return open >= 0 && close > open &&
            path.AsSpan(open + 1, close - open - 1).Equals("_Total", StringComparison.OrdinalIgnoreCase);
    }

    internal static double SecondsAboveThreshold(IEnumerable<double> samples, double threshold) =>
        samples.Count(value => value >= threshold) * SampleIntervalMs / 1000.0;

    // [分類] Evidence | 資料: per-core max/P95、短時尖峰、queue、DPC/Interrupt 與資源壓力 | 分母: P95、最大值或超門檻秒數 | 判讀: 磁碟 busy 單獨不足以建議 Disk
    internal static IReadOnlyList<string> RecommendFocus(double cpuP95, double availableMemoryMinPercent,
        double diskBusyP95, double diskLatencyP95Ms, double maxCoreCpuP95 = 0, double processorQueueP95 = 0,
        double dpcP95 = 0, double interruptP95 = 0, double maxCoreCpuAbove80Seconds = 0,
        double processorQueueAbove1Seconds = 0, double maxCoreCpuMax = 0, double observedSeconds = double.PositiveInfinity)
    {
        // 太短的視窗中 P95 幾乎就是最大值,單一瞬間尖峰會被當成持續壓力,不下結論。
        if (observedSeconds < MinRecommendationSeconds)
            return [InsufficientWindowMessage];
        List<string> focus = [];
        if (cpuP95 >= 80 && processorQueueP95 >= 1 ||
            maxCoreCpuP95 >= 80 ||
            maxCoreCpuAbove80Seconds >= 3 ||
            maxCoreCpuMax >= 95 ||
            dpcP95 >= 10 || interruptP95 >= 10)
            focus.Add("CPU");
        if (availableMemoryMinPercent <= 10) focus.Add("Memory");
        if (diskLatencyP95Ms >= 50) focus.Add("Disk");
        if (focus.Count == 0) focus.Add("No dominant CPU/memory/disk saturation detected; collect a symptom-focused trace if needed.");
        return focus;
    }

    private static string[] ExpandCounterPath(string wildcardPath)
    {
        uint characterCount = 0;
        uint status = PdhExpandWildCardPath(null, wildcardPath, null, ref characterCount, 0);
        if (status != PdhMoreData || characterCount == 0)
            throw new InvalidOperationException($"PdhExpandWildCardPath({wildcardPath}) failed with PDH status 0x{status:X8}.");
        StringBuilder expanded = new((int)characterCount);
        status = PdhExpandWildCardPath(null, wildcardPath, expanded, ref characterCount, 0);
        if (status != 0)
            throw new InvalidOperationException($"PdhExpandWildCardPath({wildcardPath}) failed with PDH status 0x{status:X8}.");
        string[] paths = expanded.ToString().Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (paths.Length == 0)
            throw new InvalidOperationException($"PdhExpandWildCardPath({wildcardPath}) returned no counters.");
        return paths;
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
        private readonly IReadOnlyList<string> _counterPaths;

        public PdhQuery(IReadOnlyList<string> counterPaths)
        {
            _counterPaths = counterPaths;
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
            EnsureSuccess(status, $"PdhGetFormattedCounterValue({_counterPaths[index]})");
            if (value.CStatus is not (PdhStatusValidData or PdhStatusNewData) || !double.IsFinite(value.DoubleValue))
                throw new InvalidOperationException($"Counter {_counterPaths[index]} returned invalid data status 0x{value.CStatus:X8}.");
            return value.DoubleValue;
        }

        public double ReadPercent(int index)
        {
            double value = Read(index);
            if (value is < 0 or > 100)
                throw new InvalidOperationException($"Counter {_counterPaths[index]} returned out-of-range percentage {value}.");
            return value;
        }

        public double ReadNonNegative(int index)
        {
            double value = Read(index);
            if (value < 0)
                throw new InvalidOperationException($"Counter {_counterPaths[index]} returned a negative value {value}.");
            return value;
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

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhExpandWildCardPathW")]
    private static extern uint PdhExpandWildCardPath(string? dataSource, string wildcardPath,
        StringBuilder? expandedPaths, ref uint characterCount, uint flags);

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
