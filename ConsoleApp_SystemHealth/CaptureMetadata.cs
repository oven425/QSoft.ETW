using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConsoleApp_SystemHealth;

internal sealed record ForegroundSample(
    [property: JsonPropertyName("tSec")] double TSec,
    [property: JsonPropertyName("pid")] uint? Pid,
    [property: JsonPropertyName("displayDeviceName")] string? DisplayDeviceName = null);

internal sealed record LastInputSample(
    [property: JsonPropertyName("tSec")] double TSec,
    [property: JsonPropertyName("idleSec")] double? IdleSec);

internal sealed record CommitSample(
    [property: JsonPropertyName("tSec")] double TSec,
    [property: JsonPropertyName("commitTotalMb")] double CommitTotalMb,
    [property: JsonPropertyName("commitLimitMb")] double CommitLimitMb,
    [property: JsonPropertyName("commitPeakMb")] double CommitPeakMb);

internal sealed record ProcessMemoryEntry(
    [property: JsonPropertyName("pid")] uint Pid,
    [property: JsonPropertyName("workingSetBytes")] long WorkingSetBytes,
    [property: JsonPropertyName("privateBytes")] long PrivateBytes);

internal sealed record ProcessMemorySnapshot(
    [property: JsonPropertyName("tSec")] double TSec,
    [property: JsonPropertyName("processes")] List<ProcessMemoryEntry> Processes,
    [property: JsonPropertyName("skippedProcesses")] int SkippedProcesses);

internal sealed record CaptureMeta(
    [property: JsonPropertyName("foreground")] List<ForegroundSample> Foreground,
    [property: JsonPropertyName("lastInput")] List<LastInputSample> LastInput,
    [property: JsonPropertyName("displayHz")] double? DisplayHz,
    [property: JsonPropertyName("displayTopology")] List<DisplaySnapshot>? Displays = null,
    [property: JsonPropertyName("displayTopologyError")] string? DisplayTopologyError = null,
    [property: JsonPropertyName("storageTopology")] List<StorageDiskSnapshot>? StorageDisks = null,
    [property: JsonPropertyName("storageTopologyError")] string? StorageTopologyError = null,
    [property: JsonPropertyName("networkInterfaces")] List<NetworkInterfaceSample>? NetworkInterfaces = null,
    [property: JsonPropertyName("networkTopologyError")] string? NetworkTopologyError = null,
    [property: JsonPropertyName("commit")] List<CommitSample>? Commit = null,
    [property: JsonPropertyName("processMemory")] List<ProcessMemorySnapshot>? ProcessMemory = null)
{
    public uint? ForegroundPidAt(double tSec)
    {
        int lo = 0, hi = Foreground.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (Foreground[mid].TSec <= tSec) lo = mid + 1;
            else hi = mid;
        }
        return lo == 0 ? null : Foreground[lo - 1].Pid;
    }

    public string? ForegroundDisplayDeviceAt(double tSec)
    {
        int index = ForegroundIndexAt(tSec);
        return index < 0 ? null : Foreground[index].DisplayDeviceName;
    }

    public double? DisplayHzAt(double tSec)
    {
        string? device = ForegroundDisplayDeviceAt(tSec);
        if (Displays is { Count: > 0 })
            return device is null ? null : Displays.FirstOrDefault(d =>
                string.Equals(d.Source, device, StringComparison.OrdinalIgnoreCase))?.RefreshHz;
        return DisplayHz;
    }

    public bool? IsUserIdleAt(double tSec)
    {
        int lo = 0, hi = LastInput.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (LastInput[mid].TSec <= tSec) lo = mid + 1;
            else hi = mid;
        }
        return lo == 0 || LastInput[lo - 1].IdleSec is not { } idle ? null : idle > 60;
    }

    private int ForegroundIndexAt(double tSec)
    {
        int lo = 0, hi = Foreground.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (Foreground[mid].TSec <= tSec) lo = mid + 1;
            else hi = mid;
        }
        return lo == 0 ? -1 : lo - 1;
    }
}

internal sealed class CaptureMetadataSampler(string tracePath) : IDisposable
{
    private readonly string _metadataPath = Path.Combine(
        Path.GetDirectoryName(Path.GetFullPath(tracePath)) ?? Environment.CurrentDirectory, "capture-meta.json");
    private readonly Stopwatch _clock = new();
    private readonly List<ForegroundSample> _foreground = [];
    private readonly List<LastInputSample> _lastInput = [];
    private CancellationTokenSource? _stop;
    private Task? _pollTask;
    private uint? _previousPid;
    private string? _previousDisplayDevice;
    private bool _hasPreviousPid;
    private double? _displayHz;
    private DisplayTopologyResult? _displayTopology;
    private StorageTopologyResult? _storageTopology;
    private readonly List<NetworkInterfaceSample> _networkInterfaceSamples = [];
    private readonly List<CommitSample> _commit = [];
    private readonly List<ProcessMemorySnapshot> _processMemory = [];
    private readonly HashSet<string> _networkTopologyErrors = new(StringComparer.Ordinal);
    private double? _lastNetworkSampleSec;

    public void Start()
    {
        if (_pollTask is not null) throw new InvalidOperationException("Capture metadata sampling has already started.");
        _stop = new CancellationTokenSource();
        _clock.Start();
        _displayHz = ReadDisplayHz();
        _displayTopology = DisplayTopologyReader.Read();
        _storageTopology = StorageTopologyReader.Read();
        Record();
        _pollTask = Task.Run(() => Poll(_stop.Token));
    }

    public void Stop()
    {
        if (_pollTask is null) return;
        _stop!.Cancel();
        try { _pollTask.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
        _clock.Stop();
        RecordNetworkInterfaces(_clock.Elapsed.TotalSeconds, force: true);
        CaptureMeta metadata = new(_foreground, _lastInput, _displayHz,
            _displayTopology?.Displays, _displayTopology?.Error,
            _storageTopology?.Disks, _storageTopology?.Error,
            _networkInterfaceSamples,
            _networkTopologyErrors.Count == 0 ? null : string.Join("; ", _networkTopologyErrors),
            _commit,
            _processMemory);
        JsonSerializerOptions options = new() { WriteIndented = true };
        File.WriteAllText(_metadataPath, JsonSerializer.Serialize(metadata, options), new UTF8Encoding(false));
        _pollTask = null;
    }

    public void Dispose()
    {
        Stop();
        _stop?.Dispose();
    }

    private async Task Poll(CancellationToken cancellationToken)
    {
        while (true)
        {
            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            Record();
        }
    }

    private void Record()
    {
        double tSec = _clock.Elapsed.TotalSeconds;
        (uint? pid, string? displayDevice) = ForegroundWindow();
        if (!_hasPreviousPid || pid != _previousPid ||
            !string.Equals(displayDevice, _previousDisplayDevice, StringComparison.OrdinalIgnoreCase))
        {
            _foreground.Add(new(tSec, pid, displayDevice));
            _previousPid = pid;
            _previousDisplayDevice = displayDevice;
            _hasPreviousPid = true;
        }
        _lastInput.Add(new(tSec, IdleSeconds()));
        RecordNetworkInterfaces(tSec);
    }

    private void RecordNetworkInterfaces(double tSec, bool force = false)
    {
        if (_lastNetworkSampleSec is { } last &&
            (force ? tSec - last < 0.1 : tSec - last < 1.0))
            return;

        NetworkTopologyResult result = NetworkTopologyReader.Read();
        _networkInterfaceSamples.Add(new(tSec, result.Interfaces));
        if (result.Error is { Length: > 0 })
            _networkTopologyErrors.Add(result.Error);
        _lastNetworkSampleSec = tSec;
        if (ReadCommit(tSec) is { } commit) _commit.Add(commit);
        _processMemory.Add(ReadProcessMemory(tSec));
    }

    private static ProcessMemorySnapshot ReadProcessMemory(double tSec)
    {
        List<ProcessMemoryEntry> entries = [];
        int skipped = 0;
        foreach (Process process in Process.GetProcesses())
        {
            try
            {
                uint pid = checked((uint)process.Id);
                long workingSet = process.WorkingSet64;
                long privateBytes = process.PrivateMemorySize64;
                if (workingSet >= 0 && privateBytes >= 0)
                    entries.Add(new(pid, workingSet, privateBytes));
                else
                    skipped++;
            }
            catch (InvalidOperationException)
            {
                skipped++;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                skipped++;
            }
            finally
            {
                process.Dispose();
            }
        }
        return new(tSec, entries, skipped);
    }

    private static CommitSample? ReadCommit(double tSec)
    {
        if (!GetPerformanceInfo(out PerformanceInformation info, (uint)Marshal.SizeOf<PerformanceInformation>())) return null;
        double pageMb = (double)info.PageSize / (1024 * 1024);
        return new(tSec, (double)info.CommitTotal * pageMb, (double)info.CommitLimit * pageMb, (double)info.CommitPeak * pageMb);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceInformation
    {
        public uint Size;
        public nuint CommitTotal;
        public nuint CommitLimit;
        public nuint CommitPeak;
        public nuint PhysicalTotal;
        public nuint PhysicalAvailable;
        public nuint SystemCache;
        public nuint KernelTotal;
        public nuint KernelPaged;
        public nuint KernelNonpaged;
        public nuint PageSize;
        public uint HandleCount;
        public uint ProcessCount;
        public uint ThreadCount;
    }

    [DllImport("kernel32.dll", EntryPoint = "K32GetPerformanceInfo", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPerformanceInfo(out PerformanceInformation info, uint size);

    private static (uint? Pid, string? DisplayDevice) ForegroundWindow()
    {
        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out uint pid) == 0 || pid == 0)
            return (null, null);
        IntPtr monitor = MonitorFromWindow(window, 2);
        if (monitor == IntPtr.Zero) return (pid, null);
        MonitorInfoEx info = new() { Size = (uint)Marshal.SizeOf<MonitorInfoEx>(), Device = string.Empty };
        return GetMonitorInfo(monitor, ref info) ? (pid, info.Device) : (pid, null);
    }

    private static double? IdleSeconds()
    {
        LastInputInfo info = new() { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info)) return null;
        uint elapsedMilliseconds = unchecked((uint)Environment.TickCount - info.Time);
        return elapsedMilliseconds / 1000.0;
    }

    private static double? ReadDisplayHz()
    {
        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero) return null;
        IntPtr monitor = MonitorFromWindow(window, 2);
        if (monitor == IntPtr.Zero) return null;
        MonitorInfoEx info = new() { Size = (uint)Marshal.SizeOf<MonitorInfoEx>(), Device = string.Empty };
        if (!GetMonitorInfo(monitor, ref info)) return null;
        DevMode mode = new() { DeviceName = string.Empty, FormName = string.Empty, Size = (ushort)Marshal.SizeOf<DevMode>() };
        if (!EnumDisplaySettings(info.Device, -1, ref mode) || mode.DisplayFrequency is < 20 or > 1000) return null;
        return mode.DisplayFrequency;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public uint Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        public ushort SpecVersion;
        public ushort DriverVersion;
        public ushort Size;
        public ushort DriverExtra;
        public uint Fields;
        public int PositionX;
        public int PositionY;
        public uint DisplayOrientation;
        public uint DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TTOption;
        public short Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string FormName;
        public ushort LogPixels;
        public uint BitsPerPel;
        public uint PelsWidth;
        public uint PelsHeight;
        public uint DisplayFlags;
        public uint DisplayFrequency;
        public uint ICMMethod;
        public uint ICMIntent;
        public uint MediaType;
        public uint DitherType;
        public uint Reserved1;
        public uint Reserved2;
        public uint PanningWidth;
        public uint PanningHeight;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettings(string deviceName, int modeNumber, ref DevMode mode);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
}
