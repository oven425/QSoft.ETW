using System.Runtime.InteropServices;

namespace ConsoleApp_SystemHealth;

internal sealed record DisplaySnapshot(
    string Source,
    string? FriendlyName,
    string? DevicePath,
    string OutputTechnology,
    long AdapterLuid,
    uint SourceId,
    uint TargetId,
    uint Width,
    uint Height,
    double? RefreshHz,
    uint? BitsPerPixel,
    int PositionX,
    int PositionY,
    bool Primary);

internal sealed record DisplayTopologyResult(List<DisplaySnapshot> Displays, string? Error);

internal static class DisplayTopologyReader
{
    private const uint QueryOnlyActivePaths = 0x2;
    private const int ErrorInsufficientBuffer = 122;
    private const int DisplayConfigGetSourceName = 1;
    private const int DisplayConfigGetTargetName = 2;

    public static DisplayTopologyResult Read()
    {
        if (!OperatingSystem.IsWindows())
            return new([], "Display topology is available only on Windows.");

        List<string> errors = [];
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int status = GetDisplayConfigBufferSizes(QueryOnlyActivePaths, out uint pathCount, out uint modeCount);
            if (status != 0)
                return new([], $"GetDisplayConfigBufferSizes failed with Win32 error {status}.");

            DisplayConfigPathInfo[] paths = new DisplayConfigPathInfo[checked((int)pathCount)];
            DisplayConfigModeInfo[] modes = new DisplayConfigModeInfo[checked((int)modeCount)];
            uint actualPathCount = pathCount, actualModeCount = modeCount;
            status = QueryDisplayConfig(QueryOnlyActivePaths, ref actualPathCount, paths,
                ref actualModeCount, modes, IntPtr.Zero);
            if (status == ErrorInsufficientBuffer) continue;
            if (status != 0)
                return new([], $"QueryDisplayConfig failed with Win32 error {status}.");

            Dictionary<string, MonitorBounds> bounds = ReadMonitorBounds(errors);
            List<DisplaySnapshot> displays = [];
            for (int i = 0; i < actualPathCount; i++)
            {
                DisplayConfigPathInfo path = paths[i];
                DisplayConfigSourceDeviceName sourceName = new()
                {
                    Header = new()
                    {
                        Type = DisplayConfigGetSourceName,
                        Size = (uint)Marshal.SizeOf<DisplayConfigSourceDeviceName>(),
                        AdapterId = path.SourceInfo.AdapterId,
                        Id = path.SourceInfo.Id,
                    },
                    ViewGdiDeviceName = string.Empty,
                };
                int sourceStatus = GetDisplayConfigDeviceInfo(ref sourceName);
                string source = sourceStatus == 0 ? sourceName.ViewGdiDeviceName : string.Empty;
                if (sourceStatus != 0) errors.Add($"source name lookup failed ({sourceStatus}) for path {i}");

                DisplayConfigTargetDeviceName targetName = new()
                {
                    Header = new()
                    {
                        Type = DisplayConfigGetTargetName,
                        Size = (uint)Marshal.SizeOf<DisplayConfigTargetDeviceName>(),
                        AdapterId = path.TargetInfo.AdapterId,
                        Id = path.TargetInfo.Id,
                    },
                    MonitorFriendlyDeviceName = string.Empty,
                    MonitorDevicePath = string.Empty,
                };
                int targetStatus = GetDisplayConfigDeviceInfo(ref targetName);
                if (targetStatus != 0) errors.Add($"target name lookup failed ({targetStatus}) for path {i}");

                DevMode mode = new()
                {
                    DeviceName = string.Empty,
                    FormName = string.Empty,
                    Size = (ushort)Marshal.SizeOf<DevMode>(),
                };
                bool hasMode = source.Length > 0 && EnumDisplaySettings(source, -1, ref mode);
                if (source.Length > 0 && !hasMode)
                    errors.Add($"EnumDisplaySettings failed with Win32 error {Marshal.GetLastWin32Error()} for {source}");
                double? refreshHz = path.TargetInfo.RefreshRate.Denominator > 0
                    ? (double)path.TargetInfo.RefreshRate.Numerator / path.TargetInfo.RefreshRate.Denominator
                    : null;
                if (refreshHz is not > 0 && hasMode && mode.DisplayFrequency > 1)
                    refreshHz = mode.DisplayFrequency;
                bounds.TryGetValue(source, out MonitorBounds? monitor);

                displays.Add(new(
                    source,
                    string.IsNullOrWhiteSpace(targetName.MonitorFriendlyDeviceName) ? null : targetName.MonitorFriendlyDeviceName,
                    string.IsNullOrWhiteSpace(targetName.MonitorDevicePath) ? null : targetName.MonitorDevicePath,
                    OutputTechnologyName(path.TargetInfo.OutputTechnology),
                    LuidValue(path.TargetInfo.AdapterId),
                    path.SourceInfo.Id,
                    path.TargetInfo.Id,
                    hasMode ? mode.PelsWidth : 0,
                    hasMode ? mode.PelsHeight : 0,
                    refreshHz,
                    hasMode ? mode.BitsPerPel : null,
                    hasMode ? mode.PositionX : monitor?.Bounds.Left ?? 0,
                    hasMode ? mode.PositionY : monitor?.Bounds.Top ?? 0,
                    monitor?.Primary ?? false));
            }

            if (displays.Count == 0)
                errors.Add("QueryDisplayConfig returned no active display paths.");
            string? error = errors.Count == 0 ? null : string.Join("; ", errors.Take(8));
            return new(displays, error);
        }

        return new([], "Display topology changed repeatedly while it was being queried.");
    }

    private static Dictionary<string, MonitorBounds> ReadMonitorBounds(List<string> errors)
    {
        Dictionary<string, MonitorBounds> result = new(StringComparer.OrdinalIgnoreCase);
        MonitorEnumProc callback = (monitor, _, _, _) =>
        {
            MonitorInfoEx info = new()
            {
                Size = (uint)Marshal.SizeOf<MonitorInfoEx>(),
                Device = string.Empty,
            };
            if (GetMonitorInfo(monitor, ref info) && !string.IsNullOrWhiteSpace(info.Device))
                result[info.Device] = new(info.Monitor, (info.Flags & 1) != 0);
            else
                errors.Add($"GetMonitorInfo failed with Win32 error {Marshal.GetLastWin32Error()}");
            return true;
        };
        if (!EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero))
            errors.Add($"EnumDisplayMonitors failed with Win32 error {Marshal.GetLastWin32Error()}");
        GC.KeepAlive(callback);
        return result;
    }

    private static long LuidValue(DisplayLuid luid) => ((long)luid.HighPart << 32) | luid.LowPart;

    private static string OutputTechnologyName(uint technology) => technology switch
    {
        0 => "Other",
        1 => "HD15",
        2 => "S-Video",
        3 => "Composite",
        4 => "Component",
        5 => "DVI",
        6 => "HDMI",
        8 => "LVDS",
        9 => "D-JPN",
        10 => "SDI",
        11 => "DisplayPort (external)",
        12 => "DisplayPort (embedded)",
        13 => "UDI (external)",
        14 => "UDI (embedded)",
        15 => "SDTV dongle",
        16 => "Miracast",
        17 => "Indirect wired",
        18 => "Indirect virtual",
        0x80000000 => "Internal",
        _ => $"Unknown ({technology})",
    };

    private sealed record MonitorBounds(Rect Bounds, bool Primary);

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayLuid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigRational
    {
        public uint Numerator;
        public uint Denominator;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigPathSourceInfo
    {
        public DisplayLuid AdapterId;
        public uint Id;
        public uint ModeInfoIdx;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigPathTargetInfo
    {
        public DisplayLuid AdapterId;
        public uint Id;
        public uint ModeInfoIdx;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public DisplayConfigRational RefreshRate;
        public uint ScanLineOrdering;
        public int TargetAvailable;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigPathInfo
    {
        public DisplayConfigPathSourceInfo SourceInfo;
        public DisplayConfigPathTargetInfo TargetInfo;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct DisplayConfigModeUnion
    {
        [FieldOffset(0)]
        private ulong _reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigModeInfo
    {
        public uint InfoType;
        public uint Id;
        public DisplayLuid AdapterId;
        public DisplayConfigModeUnion ModeInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigDeviceInfoHeader
    {
        public int Type;
        public uint Size;
        public DisplayLuid AdapterId;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayConfigSourceDeviceName
    {
        public DisplayConfigDeviceInfoHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string ViewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayConfigTargetDeviceName
    {
        public DisplayConfigDeviceInfoHeader Header;
        public uint Flags;
        public uint OutputTechnology;
        public ushort EdidManufactureId;
        public ushort EdidProductCodeId;
        public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string MonitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string MonitorDevicePath;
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

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements,
        [Out] DisplayConfigPathInfo[] pathArray, ref uint numModeInfoArrayElements,
        [Out] DisplayConfigModeInfo[] modeInfoArray, IntPtr currentTopologyId);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static extern int GetDisplayConfigDeviceInfo(ref DisplayConfigSourceDeviceName requestPacket);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    private static extern int GetDisplayConfigDeviceInfo(ref DisplayConfigTargetDeviceName requestPacket);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettings(string deviceName, int modeNumber, ref DevMode mode);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);
}
