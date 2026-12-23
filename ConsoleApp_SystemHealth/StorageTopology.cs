using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;

namespace ConsoleApp_SystemHealth;

internal sealed record StorageVolumeExtentSnapshot(string VolumeName, string[] MountPaths,
    long StartingOffsetBytes, long SizeBytes);

internal sealed record StorageDiskSnapshot(uint DiskNumber, string DevicePath, string? DeviceManagerName,
    string? Vendor, string? Model, string BusType, List<StorageVolumeExtentSnapshot> Volumes);

internal sealed record StorageTopologyResult(List<StorageDiskSnapshot> Disks, string? Error);

internal static class StorageTopologyReader
{
    private const uint DigcfPresent = 0x2;
    private const uint DigcfDeviceInterface = 0x10;
    private const uint SpdrpDeviceDesc = 0;
    private const uint SpdrpFriendlyName = 12;
    private const uint IoctlStorageGetDeviceNumber = 0x002D1080;
    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const uint IoctlVolumeGetVolumeDiskExtents = 0x00560000;
    private const int ErrorNoMoreItems = 259;
    private const int ErrorMoreData = 234;
    private const int ErrorInsufficientBuffer = 122;
    private static readonly Guid DiskInterfaceGuid = new("53f56307-b6bf-11d0-94f2-00a0c91efb8b");

    public static StorageTopologyResult Read()
    {
        if (!OperatingSystem.IsWindows())
            return new([], "Storage topology is available only on Windows.");

        List<string> errors = [];
        Dictionary<uint, string> deviceNames = ReadDiskInterfaceNames(errors);
        Dictionary<uint, List<StorageVolumeExtentSnapshot>> volumes = ReadVolumeExtents(errors);
        uint[] diskNumbers = [.. deviceNames.Keys.Union(volumes.Keys).Order()];
        List<StorageDiskSnapshot> disks = [];
        foreach (uint number in diskNumbers)
        {
            (string? vendor, string? model, string busType) = ReadDeviceDescriptor(number, errors);
            disks.Add(new(number, $@"\\.\PhysicalDrive{number}", deviceNames.GetValueOrDefault(number),
                vendor, model, busType, volumes.GetValueOrDefault(number) ?? []));
        }

        if (disks.Count == 0 && errors.Count == 0)
            errors.Add("No present disk interfaces or mounted-volume extents were returned.");
        return new(disks, errors.Count == 0 ? null : string.Join("; ", errors.Take(12)));
    }

    private static Dictionary<uint, string> ReadDiskInterfaceNames(List<string> errors)
    {
        Dictionary<uint, string> result = [];
        Guid interfaceGuid = DiskInterfaceGuid;
        using SafeDeviceInfoSet deviceSet = SetupDiGetClassDevs(ref interfaceGuid, IntPtr.Zero, IntPtr.Zero,
            DigcfPresent | DigcfDeviceInterface);
        if (deviceSet.IsInvalid)
        {
            errors.Add($"SetupDiGetClassDevs failed with Win32 error {Marshal.GetLastWin32Error()}.");
            return result;
        }

        for (uint index = 0; ; index++)
        {
            SpDeviceInterfaceData interfaceData = new() { Size = (uint)Marshal.SizeOf<SpDeviceInterfaceData>() };
            if (!SetupDiEnumDeviceInterfaces(deviceSet, IntPtr.Zero, ref interfaceGuid, index, ref interfaceData))
            {
                int error = Marshal.GetLastWin32Error();
                if (error != ErrorNoMoreItems) errors.Add($"SetupDiEnumDeviceInterfaces failed with Win32 error {error}.");
                break;
            }

            if (!SetupDiGetDeviceInterfaceDetail(deviceSet, ref interfaceData, IntPtr.Zero, 0,
                    out uint required, IntPtr.Zero) && Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
            {
                errors.Add($"Disk interface detail sizing failed with Win32 error {Marshal.GetLastWin32Error()}.");
                continue;
            }
            if (required == 0 || required > 1024 * 1024) continue;

            IntPtr detail = Marshal.AllocHGlobal((int)required);
            IntPtr deviceInfo = Marshal.AllocHGlobal(Marshal.SizeOf<SpDeviceInfoData>());
            try
            {
                Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                Marshal.StructureToPtr(new SpDeviceInfoData
                {
                    Size = (uint)Marshal.SizeOf<SpDeviceInfoData>(),
                }, deviceInfo, false);
                if (!SetupDiGetDeviceInterfaceDetail(deviceSet, ref interfaceData, detail, required,
                        out _, deviceInfo))
                {
                    errors.Add($"Disk interface detail lookup failed with Win32 error {Marshal.GetLastWin32Error()}.");
                    continue;
                }

                string path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4)) ?? "";
                uint? diskNumber = TryGetDeviceNumber(path);
                if (diskNumber is null) continue;
                SpDeviceInfoData info = Marshal.PtrToStructure<SpDeviceInfoData>(deviceInfo);
                string? friendlyName = ReadDeviceProperty(deviceSet, deviceInfo, SpdrpFriendlyName);
                friendlyName ??= ReadDeviceProperty(deviceSet, deviceInfo, SpdrpDeviceDesc);
                if (!string.IsNullOrWhiteSpace(friendlyName)) result[diskNumber.Value] = friendlyName;
            }
            finally
            {
                Marshal.FreeHGlobal(detail);
                Marshal.FreeHGlobal(deviceInfo);
            }
        }

        return result;
    }

    private static Dictionary<uint, List<StorageVolumeExtentSnapshot>> ReadVolumeExtents(List<string> errors)
    {
        Dictionary<uint, List<StorageVolumeExtentSnapshot>> result = [];
        StringBuilder volumeName = new(1024);
        IntPtr find = FindFirstVolume(volumeName, (uint)volumeName.Capacity);
        if (find == new IntPtr(-1))
        {
            errors.Add($"FindFirstVolume failed with Win32 error {Marshal.GetLastWin32Error()}.");
            return result;
        }

        try
        {
            while (true)
            {
                string name = volumeName.ToString();
                string[] mountPaths = ReadVolumeMountPaths(name, errors);
                foreach ((uint disk, long offset, long size) in ReadVolumeDiskExtents(name, errors))
                {
                    if (!result.TryGetValue(disk, out List<StorageVolumeExtentSnapshot>? rows))
                        result[disk] = rows = [];
                    rows.Add(new(name, mountPaths, offset, size));
                }

                volumeName.Clear();
                if (FindNextVolume(find, volumeName, (uint)volumeName.Capacity)) continue;
                int error = Marshal.GetLastWin32Error();
                if (error != ErrorNoMoreItems) errors.Add($"FindNextVolume failed with Win32 error {error}.");
                break;
            }
        }
        finally
        {
            FindVolumeClose(find);
        }
        return result;
    }

    private static string[] ReadVolumeMountPaths(string volumeName, List<string> errors)
    {
        GetVolumePathNamesForVolumeName(volumeName, IntPtr.Zero, 0, out uint required);
        int error = Marshal.GetLastWin32Error();
        if (required == 0 && error != ErrorMoreData && error != ErrorInsufficientBuffer) return [];
        if (required > 1024 * 1024) return [];
        IntPtr buffer = Marshal.AllocHGlobal(checked((int)Math.Max(required, 2) * sizeof(char)));
        try
        {
            if (!GetVolumePathNamesForVolumeName(volumeName, buffer, required, out uint returned))
            {
                errors.Add($"Volume mount-path lookup failed with Win32 error {Marshal.GetLastWin32Error()}.");
                return [];
            }
            int length = checked((int)Math.Min(returned, required));
            string multiString = Marshal.PtrToStringUni(buffer, length) ?? "";
            return [.. multiString.Split('\0', StringSplitOptions.RemoveEmptyEntries)];
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static List<(uint Disk, long Offset, long Size)> ReadVolumeDiskExtents(string volumeName,
        List<string> errors)
    {
        List<(uint Disk, long Offset, long Size)> result = [];
        string openPath = volumeName.TrimEnd('\\');
        using SafeFileHandle volume = CreateFile(openPath, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (volume.IsInvalid)
        {
            errors.Add($"Opening volume for disk mapping failed with Win32 error {Marshal.GetLastWin32Error()}.");
            return result;
        }

        const int bufferSize = 64 * 1024;
        IntPtr buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            if (!DeviceIoControl(volume, IoctlVolumeGetVolumeDiskExtents, IntPtr.Zero, 0,
                    buffer, bufferSize, out uint returned, IntPtr.Zero))
            {
                int error = Marshal.GetLastWin32Error();
                if (error != ErrorMoreData)
                {
                    errors.Add($"Volume disk-extent query failed with Win32 error {error}.");
                    return result;
                }
            }
            if (returned < 8) return result;
            int count = Marshal.ReadInt32(buffer);
            if (count < 0 || count > (returned - 8) / 24) return result;
            for (int i = 0; i < count; i++)
            {
                int offset = checked(8 + i * 24);
                result.Add((unchecked((uint)Marshal.ReadInt32(buffer, offset)),
                    Marshal.ReadInt64(buffer, offset + 8), Marshal.ReadInt64(buffer, offset + 16)));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
        return result;
    }

    private static (string? Vendor, string? Model, string BusType) ReadDeviceDescriptor(uint number,
        List<string> errors)
    {
        string path = $@"\\.\PhysicalDrive{number}";
        using SafeFileHandle device = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (device.IsInvalid) return (null, null, "Unknown");
        IntPtr query = Marshal.AllocHGlobal(12);
        IntPtr descriptor = Marshal.AllocHGlobal(4096);
        try
        {
            Marshal.WriteInt32(query, 0, 0);
            Marshal.WriteInt32(query, 4, 0);
            Marshal.WriteInt32(query, 8, 0);
            if (!DeviceIoControl(device, IoctlStorageQueryProperty, query, 12, descriptor, 4096,
                    out uint returned, IntPtr.Zero) || returned < 36)
            {
                errors.Add($"Storage descriptor for disk {number} unavailable (Win32 error {Marshal.GetLastWin32Error()}).");
                return (null, null, "Unknown");
            }

            int size = Math.Min(4096, checked((int)returned));
            uint vendorOffset = unchecked((uint)Marshal.ReadInt32(descriptor, 12));
            uint modelOffset = unchecked((uint)Marshal.ReadInt32(descriptor, 16));
            uint bus = unchecked((uint)Marshal.ReadInt32(descriptor, 28));
            return (ReadDescriptorString(descriptor, size, vendorOffset),
                ReadDescriptorString(descriptor, size, modelOffset), BusTypeName(bus));
        }
        finally
        {
            Marshal.FreeHGlobal(query);
            Marshal.FreeHGlobal(descriptor);
        }
    }

    private static string? ReadDeviceProperty(SafeDeviceInfoSet set, IntPtr deviceInfo, uint property)
    {
        if (SetupDiGetDeviceRegistryProperty(set, deviceInfo, property, out _, IntPtr.Zero, 0, out uint required) ||
            required == 0 || required > 1024 * 1024) return null;
        IntPtr buffer = Marshal.AllocHGlobal((int)required);
        try
        {
            if (!SetupDiGetDeviceRegistryProperty(set, deviceInfo, property, out _, buffer, required, out _))
                return null;
            return Marshal.PtrToStringUni(buffer)?.TrimEnd('\0');
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static uint? TryGetDeviceNumber(string path)
    {
        using SafeFileHandle device = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (device.IsInvalid) return null;
        IntPtr output = Marshal.AllocHGlobal(12);
        try
        {
            if (!DeviceIoControl(device, IoctlStorageGetDeviceNumber, IntPtr.Zero, 0,
                    output, 12, out uint returned, IntPtr.Zero) || returned < 12) return null;
            return unchecked((uint)Marshal.ReadInt32(output, 4));
        }
        finally
        {
            Marshal.FreeHGlobal(output);
        }
    }

    private static string? ReadDescriptorString(IntPtr descriptor, int size, uint offset)
    {
        if (offset == 0 || offset >= size) return null;
        StringBuilder value = new();
        for (int i = checked((int)offset); i < size; i++)
        {
            char character = (char)Marshal.ReadByte(descriptor, i);
            if (character == '\0') break;
            value.Append(character);
        }
        string text = value.ToString().Trim();
        return text.Length == 0 ? null : text;
    }

    private static string BusTypeName(uint busType) => busType switch
    {
        1 => "SCSI", 2 => "ATAPI", 3 => "ATA", 4 => "IEEE 1394", 5 => "SSA", 6 => "Fibre Channel",
        7 => "USB", 8 => "RAID", 9 => "iSCSI", 10 => "SAS", 11 => "SATA", 12 => "SD", 13 => "MMC",
        14 => "Virtual", 15 => "File-backed virtual", 16 => "Storage Spaces", 17 => "NVMe", 18 => "SCM",
        19 => "UFS", _ => "Unknown",
    };

    private sealed class SafeDeviceInfoSet : SafeHandleZeroOrMinusOneIsInvalid
    {
        public SafeDeviceInfoSet() : base(true) { }
        protected override bool ReleaseHandle() => SetupDiDestroyDeviceInfoList(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public uint Size;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInfoData
    {
        public uint Size;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern SafeDeviceInfoSet SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator,
        IntPtr parent, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(SafeDeviceInfoSet deviceInfoSet, IntPtr deviceInfoData,
        ref Guid interfaceClassGuid, uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);
    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(SafeDeviceInfoSet deviceInfoSet,
        ref SpDeviceInterfaceData deviceInterfaceData, IntPtr detailData, uint detailDataSize,
        out uint requiredSize, IntPtr deviceInfoData);
    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceRegistryPropertyW", SetLastError = true)]
    private static extern bool SetupDiGetDeviceRegistryProperty(SafeDeviceInfoSet deviceInfoSet,
        IntPtr deviceInfoData, uint property, out uint propertyRegDataType, IntPtr propertyBuffer,
        uint propertyBufferSize, out uint requiredSize);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint controlCode, IntPtr inputBuffer,
        int inputBufferSize, IntPtr outputBuffer, int outputBufferSize, out uint bytesReturned, IntPtr overlapped);
    [DllImport("kernel32.dll", EntryPoint = "FindFirstVolumeW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstVolume(StringBuilder volumeName, uint bufferLength);
    [DllImport("kernel32.dll", EntryPoint = "FindNextVolumeW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool FindNextVolume(IntPtr findVolume, StringBuilder volumeName, uint bufferLength);
    [DllImport("kernel32.dll", EntryPoint = "FindVolumeClose", SetLastError = true)]
    private static extern bool FindVolumeClose(IntPtr findVolume);
    [DllImport("kernel32.dll", EntryPoint = "GetVolumePathNamesForVolumeNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumePathNamesForVolumeName(string volumeName, IntPtr volumePathNames,
        uint bufferLength, out uint returnLength);
}
