using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace WinIslands.Services;

/// <summary>
/// Windows 原生设备枚举。
/// WinRT 的 DeviceInformation 条件查询在部分系统/驱动环境下会返回
/// ERROR_FILE_NOT_FOUND（即使设备实际在线），因此连接提醒使用 SetupAPI 和
/// bthprops 原生 API 作为可靠数据源。
/// </summary>
internal static class NativeDeviceEnumerator
{
    private const int DigcfPresent = 0x2;
    private const int DigcfDeviceInterface = 0x10;
    private const int ErrorNoMoreItems = 259;
    private const uint SpdrpDeviceDesc = 0x0;
    private const uint SpdrpFriendlyName = 0xC;

    private static readonly Guid UsbDeviceInterfaceClass = new("A5DCBF10-6530-11D2-901F-00C04FB951ED");

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public int Size;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevInfoData
    {
        public int Size;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BluetoothFindRadioParams
    {
        public int Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BluetoothDeviceSearchParams
    {
        public int Size;
        [MarshalAs(UnmanagedType.Bool)] public bool ReturnAuthenticated;
        [MarshalAs(UnmanagedType.Bool)] public bool ReturnRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool ReturnUnknown;
        [MarshalAs(UnmanagedType.Bool)] public bool ReturnConnected;
        [MarshalAs(UnmanagedType.Bool)] public bool IssueInquiry;
        public byte TimeoutMultiplier;
        public IntPtr Radio;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSystemTime
    {
        public ushort Year;
        public ushort Month;
        public ushort DayOfWeek;
        public ushort Day;
        public ushort Hour;
        public ushort Minute;
        public ushort Second;
        public ushort Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BluetoothDeviceInfo
    {
        public int Size;
        public ulong Address;
        public uint ClassOfDevice;
        [MarshalAs(UnmanagedType.Bool)] public bool Connected;
        [MarshalAs(UnmanagedType.Bool)] public bool Remembered;
        [MarshalAs(UnmanagedType.Bool)] public bool Authenticated;
        public NativeSystemTime LastSeen;
        public NativeSystemTime LastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string Name;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(
        ref Guid classGuid, IntPtr enumerator, IntPtr parentWindow, int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet,
        IntPtr deviceInfoData,
        ref Guid interfaceClassGuid,
        uint memberIndex,
        ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet,
        ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData,
        int deviceInterfaceDetailDataSize,
        out int requiredSize,
        ref SpDevInfoData deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceId(
        IntPtr deviceInfoSet,
        ref SpDevInfoData deviceInfoData,
        StringBuilder deviceInstanceId,
        int deviceInstanceIdSize,
        out int requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceRegistryProperty(
        IntPtr deviceInfoSet,
        ref SpDevInfoData deviceInfoData,
        uint property,
        out uint propertyRegDataType,
        byte[]? propertyBuffer,
        int propertyBufferSize,
        out int requiredSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstRadio(
        ref BluetoothFindRadioParams findRadioParams, out IntPtr radio);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindNextRadio(IntPtr find, out IntPtr radio);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindRadioClose(IntPtr find);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstDevice(
        ref BluetoothDeviceSearchParams searchParams, ref BluetoothDeviceInfo deviceInfo);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindNextDevice(IntPtr find, ref BluetoothDeviceInfo deviceInfo);

    [DllImport("bthprops.cpl", SetLastError = true)]
    private static extern bool BluetoothFindDeviceClose(IntPtr find);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>返回当前在线 USB 设备：Key=设备实例 ID，Value=友好名称/设备描述。</summary>
    internal static Dictionary<string, string> GetPresentUsbDevices()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var interfaceClass = UsbDeviceInterfaceClass;
        var deviceInfoSet = SetupDiGetClassDevs(
            ref interfaceClass, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        if (deviceInfoSet == IntPtr.Zero || deviceInfoSet == new IntPtr(-1))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "SetupDiGetClassDevs failed");

        try
        {
            for (uint index = 0; ; index++)
            {
                var interfaceData = new SpDeviceInterfaceData
                {
                    Size = Marshal.SizeOf<SpDeviceInterfaceData>()
                };
                if (!SetupDiEnumDeviceInterfaces(
                        deviceInfoSet, IntPtr.Zero, ref interfaceClass, index, ref interfaceData))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error != ErrorNoMoreItems)
                        throw new Win32Exception(error, "SetupDiEnumDeviceInterfaces failed");
                    break;
                }

                var devInfo = new SpDevInfoData { Size = Marshal.SizeOf<SpDevInfoData>() };
                SetupDiGetDeviceInterfaceDetail(
                    deviceInfoSet, ref interfaceData, IntPtr.Zero, 0, out var requiredSize, ref devInfo);
                if (requiredSize <= 0) continue;

                var detail = Marshal.AllocHGlobal(requiredSize);
                try
                {
                    // SP_DEVICE_INTERFACE_DETAIL_DATA.cbSize 是 4 字节 cbSize + 1 个 WCHAR 的对齐值。
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(
                            deviceInfoSet, ref interfaceData, detail, requiredSize, out _, ref devInfo))
                        continue;
                }
                finally
                {
                    Marshal.FreeHGlobal(detail);
                }

                var instanceId = new StringBuilder(1024);
                if (!SetupDiGetDeviceInstanceId(
                        deviceInfoSet, ref devInfo, instanceId, instanceId.Capacity, out _))
                    continue;
                var id = instanceId.ToString();
                if (string.IsNullOrWhiteSpace(id)) continue;

                var name = GetRegistryString(deviceInfoSet, ref devInfo, SpdrpFriendlyName)
                           ?? GetRegistryString(deviceInfoSet, ref devInfo, SpdrpDeviceDesc)
                           ?? "USB 设备";
                result[id] = name.Trim();
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }

        return result;
    }

    /// <summary>返回当前已连接的蓝牙设备：Key=蓝牙地址，Value=设备名。</summary>
    internal static Dictionary<string, string> GetConnectedBluetoothDevices()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var findRadioParams = new BluetoothFindRadioParams
        {
            Size = Marshal.SizeOf<BluetoothFindRadioParams>()
        };
        var radioFinder = BluetoothFindFirstRadio(ref findRadioParams, out var radio);
        if (radioFinder == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            if (error != 0 && error != ErrorNoMoreItems)
                throw new Win32Exception(error, "BluetoothFindFirstRadio failed");
            return result;
        }

        try
        {
            do
            {
                try
                {
                    var search = new BluetoothDeviceSearchParams
                    {
                        Size = Marshal.SizeOf<BluetoothDeviceSearchParams>(),
                        ReturnAuthenticated = true,
                        ReturnRemembered = true,
                        ReturnUnknown = false,
                        ReturnConnected = true,
                        IssueInquiry = false,
                        TimeoutMultiplier = 1,
                        Radio = radio
                    };
                    var info = new BluetoothDeviceInfo
                    {
                        Size = Marshal.SizeOf<BluetoothDeviceInfo>(),
                        Name = string.Empty
                    };
                    var deviceFinder = BluetoothFindFirstDevice(ref search, ref info);
                    if (deviceFinder == IntPtr.Zero)
                    {
                        var error = Marshal.GetLastWin32Error();
                        if (error != 0 && error != ErrorNoMoreItems)
                            throw new Win32Exception(error, "BluetoothFindFirstDevice failed");
                        continue;
                    }

                    try
                    {
                        do
                        {
                            if (info.Connected)
                            {
                                var name = string.IsNullOrWhiteSpace(info.Name)
                                    ? $"Bluetooth {info.Address:X12}"
                                    : info.Name.Trim();
                                result[$"bt:{info.Address:X12}"] = name;
                            }

                            info = new BluetoothDeviceInfo
                            {
                                Size = Marshal.SizeOf<BluetoothDeviceInfo>(),
                                Name = string.Empty
                            };
                        }
                        while (BluetoothFindNextDevice(deviceFinder, ref info));
                    }
                    finally
                    {
                        BluetoothFindDeviceClose(deviceFinder);
                    }
                }
                finally
                {
                    CloseHandle(radio);
                }
            }
            while (BluetoothFindNextRadio(radioFinder, out radio));
        }
        finally
        {
            BluetoothFindRadioClose(radioFinder);
        }

        return result;
    }

    private static string? GetRegistryString(
        IntPtr deviceInfoSet, ref SpDevInfoData devInfo, uint property)
    {
        SetupDiGetDeviceRegistryProperty(
            deviceInfoSet, ref devInfo, property, out _, null, 0, out var requiredSize);
        if (requiredSize <= 0) return null;

        var buffer = new byte[requiredSize];
        if (!SetupDiGetDeviceRegistryProperty(
                deviceInfoSet, ref devInfo, property, out _, buffer, buffer.Length, out _))
            return null;

        return Encoding.Unicode.GetString(buffer).TrimEnd('\0', ' ');
    }
}
