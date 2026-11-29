using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace WinIslands.Services;

/// <summary>请求采样的系统指标；只采当前真正显示在岛上的项，避免无意义唤醒。</summary>
public readonly record struct MacSystemStatusRequest(
    bool Cpu, bool Memory, bool Network, bool Disk, bool Battery, bool Gpu);

/// <summary>macOS 系统状态快照。字段为 null 表示该项在当前机器上不可用。</summary>
public readonly record struct MacSystemStatusSnapshot(
    double? CpuPercent,
    double? GpuPercent,
    double? MemoryPercent,
    long? MemoryUsedBytes,
    long? MemoryTotalBytes,
    double? NetworkDownBytesPerSecond,
    double? NetworkUpBytesPerSecond,
    long? DiskFreeBytes,
    long? DiskTotalBytes,
    int? BatteryPercent,
    bool BatteryCharging,
    bool BatteryPresent,
    DateTime SampledAtUtc);

/// <summary>
/// macOS 11+ 兼容的系统指标采样器。
/// CPU / 内存走 Mach host_statistics（无子进程），网络走 getifaddrs，
/// 磁盘走 .NET DriveInfo；电量与 GPU 仅在其组件开启时低频调用系统命令。
/// 所有方法都可从后台线程调用，内部串行化并缓存结果。
/// </summary>
public sealed class MacSystemStatusService
{
    private const string LibSystem = "libSystem.B.dylib";
    private const int HostCpuLoadInfoFlavor = 3;
    private const int HostVmInfo64Flavor = 4;
    private const uint IffUp = 0x1;
    private const uint IffLoopback = 0x8;

    private readonly object _gate = new();
    private MacSystemStatusSnapshot _latest;
    private uint _hostPort;
    private bool _hostPortReady;
    private bool _cpuBaselineReady;
    private uint _prevUser, _prevSystem, _prevIdle, _prevNice;
    private long _prevNetIn, _prevNetOut;
    private DateTime _cpuAt, _memoryAt, _networkAt, _diskAt, _batteryAt, _gpuAt;
    private long _memoryTotal = -1;
    private long _pageSize = 4096;

    private static readonly Regex BatteryPercentRegex =
        new(@"(\d{1,3})%", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public bool IsSupported => OperatingSystem.IsMacOS();

    /// <summary>
    /// 采样请求中的指标。CPU/内存/网络最小间隔 2–3 秒，磁盘/电量 30 秒，
    /// GPU 5 秒；低电量模式再翻倍。未在请求中的项保留上次缓存值。
    /// </summary>
    public MacSystemStatusSnapshot Sample(MacSystemStatusRequest request, bool lowPower)
    {
        if (!OperatingSystem.IsMacOS()) return _latest;

        var now = DateTime.UtcNow;
        lock (_gate)
        {
            var scale = lowPower ? 2.0 : 1.0;

            if (request.Cpu && Due(_cpuAt, now, 2.0 * scale))
            {
                _cpuAt = now;
                if (TryReadCpu(out var cpu))
                    _latest = _latest with { CpuPercent = cpu };
            }

            if (request.Memory && Due(_memoryAt, now, 3.0 * scale))
            {
                _memoryAt = now;
                if (TryReadMemory(out var used, out var total, out var percent))
                    _latest = _latest with
                    {
                        MemoryUsedBytes = used,
                        MemoryTotalBytes = total,
                        MemoryPercent = percent,
                    };
            }

            if (request.Network && Due(_networkAt, now, 2.0 * scale))
            {
                var elapsed = _networkAt == default ? 0 : (now - _networkAt).TotalSeconds;
                _networkAt = now;
                if (TryReadNetwork(out var inBytes, out var outBytes))
                {
                    if (elapsed > 0.2 && _prevNetIn >= 0 && _prevNetOut >= 0)
                    {
                        var deltaIn = unchecked((uint)(inBytes - _prevNetIn));
                        var deltaOut = unchecked((uint)(outBytes - _prevNetOut));
                        _latest = _latest with
                        {
                            NetworkDownBytesPerSecond = deltaIn / elapsed,
                            NetworkUpBytesPerSecond = deltaOut / elapsed,
                        };
                    }
                    _prevNetIn = inBytes;
                    _prevNetOut = outBytes;
                }
            }

            if (request.Disk && Due(_diskAt, now, 30.0 * scale))
            {
                _diskAt = now;
                if (TryReadDisk(out var free, out var total))
                    _latest = _latest with { DiskFreeBytes = free, DiskTotalBytes = total };
            }

            if (request.Battery && Due(_batteryAt, now, 30.0 * scale))
            {
                _batteryAt = now;
                var battery = ReadBattery();
                _latest = _latest with
                {
                    BatteryPresent = battery.Present,
                    BatteryPercent = battery.Percent,
                    BatteryCharging = battery.Charging,
                };
            }

            if (request.Gpu && Due(_gpuAt, now, 5.0 * scale))
            {
                _gpuAt = now;
                if (TryReadGpu(out var gpu))
                    _latest = _latest with { GpuPercent = gpu };
            }

            return _latest with { SampledAtUtc = now };
        }
    }

    private static bool Due(DateTime last, DateTime now, double seconds)
        => last == default || (now - last).TotalSeconds >= seconds;

    private bool TryReadCpu(out double percent)
    {
        percent = 0;
        if (!EnsureHostPort()) return false;

        var count = 4u;
        if (host_statistics(_hostPort, HostCpuLoadInfoFlavor, out var info, ref count) != 0)
            return false;

        var user = info.User;
        var system = info.System;
        var idle = info.Idle;
        var nice = info.Nice;
        if (!_cpuBaselineReady)
        {
            _prevUser = user;
            _prevSystem = system;
            _prevIdle = idle;
            _prevNice = nice;
            _cpuBaselineReady = true;
            return false;
        }

        var du = (ulong)unchecked(user - _prevUser);
        var ds = (ulong)unchecked(system - _prevSystem);
        var di = (ulong)unchecked(idle - _prevIdle);
        var dn = (ulong)unchecked(nice - _prevNice);
        _prevUser = user;
        _prevSystem = system;
        _prevIdle = idle;
        _prevNice = nice;

        var total = du + ds + di + dn;
        if (total == 0) return false;
        percent = Math.Clamp((double)(total - di) * 100.0 / total, 0, 100);
        return true;
    }

    private bool TryReadMemory(out long used, out long total, out double percent)
    {
        used = 0;
        total = 0;
        percent = 0;
        if (!EnsureHostPort()) return false;
        if (_memoryTotal < 0)
        {
            _memoryTotal = ReadSysctlUInt64("hw.memsize");
            var pageSize = ReadSysctlUInt32("hw.pagesize");
            if (pageSize > 0) _pageSize = pageSize;
        }
        if (_memoryTotal <= 0) return false;

        var count = (uint)(Marshal.SizeOf<VmStatistics64>() / sizeof(uint));
        if (host_statistics64(_hostPort, HostVmInfo64Flavor, out var vm, ref count) != 0)
            return false;

        var freeBytes = ((long)vm.FreeCount + vm.SpeculativeCount) * _pageSize;
        used = Math.Clamp(_memoryTotal - freeBytes, 0, _memoryTotal);
        total = _memoryTotal;
        percent = Math.Clamp((double)used * 100.0 / total, 0, 100);
        return true;
    }

    private static bool TryReadNetwork(out long inBytes, out long outBytes)
    {
        inBytes = 0;
        outBytes = 0;
        if (getifaddrs(out var head) != 0) return false;
        try
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var ptr = head; ptr != IntPtr.Zero;)
            {
                var ifa = Marshal.PtrToStructure<IfAddrs>(ptr);
                ptr = ifa.Next;
                if (ifa.Name == IntPtr.Zero || ifa.Data == IntPtr.Zero) continue;
                var name = Marshal.PtrToStringAnsi(ifa.Name) ?? "";
                if (name.Length == 0 || !seen.Add(name)) continue;
                if ((ifa.Flags & IffUp) == 0 || (ifa.Flags & IffLoopback) != 0) continue;
                if (name.StartsWith("awdl", StringComparison.Ordinal) ||
                    name.StartsWith("llw", StringComparison.Ordinal)) continue;

                var data = Marshal.PtrToStructure<IfData>(ifa.Data);
                inBytes += data.Ibytes;
                outBytes += data.Obytes;
            }
            return true;
        }
        finally
        {
            freeifaddrs(head);
        }
    }

    private static bool TryReadDisk(out long free, out long total)
    {
        free = 0;
        total = 0;
        try
        {
            var drive = new DriveInfo("/");
            if (!drive.IsReady) return false;
            free = drive.AvailableFreeSpace;
            total = drive.TotalSize;
            return total > 0;
        }
        catch
        {
            return false;
        }
    }

    private static (bool Present, int? Percent, bool Charging) ReadBattery()
    {
        try
        {
            var output = RunCommand("/usr/bin/pmset", "-g", "batt");
            if (string.IsNullOrWhiteSpace(output)) return (false, null, false);
            var match = BatteryPercentRegex.Match(output);
            if (!match.Success ||
                !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var percent))
                return (false, null, false);
            var charging = output.Contains("; charging", StringComparison.OrdinalIgnoreCase) ||
                           output.Contains("; charged", StringComparison.OrdinalIgnoreCase);
            return (true, Math.Clamp(percent, 0, 100), charging);
        }
        catch
        {
            return (false, null, false);
        }
    }

    private static bool TryReadGpu(out double percent)
    {
        percent = 0;
        try
        {
            var output = RunCommand("/usr/sbin/ioreg", "-r", "-c", "IOAccelerator", "-d", "1");
            if (string.IsNullOrWhiteSpace(output)) return false;
            var match = Regex.Match(output, "\"Device Utilization %\"\\s*=\\s*(\\d+)",
                RegexOptions.CultureInvariant);
            if (!match.Success)
                match = Regex.Match(output, "\"GPU Activity\\(%\\)\"\\s*=\\s*(\\d+)",
                    RegexOptions.CultureInvariant);
            if (!match.Success) return false;
            if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
                return false;
            percent = Math.Clamp(value, 0, 100);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? RunCommand(string fileName, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            foreach (var arg in args) psi.ArgumentList.Add(arg);
            using var process = Process.Start(psi);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(2000))
            {
                try { process.Kill(); } catch { /* best effort */ }
                return null;
            }
            return output.GetAwaiter().GetResult();
        }
        catch
        {
            return null;
        }
    }

    private bool EnsureHostPort()
    {
        if (_hostPortReady) return _hostPort != 0;
        _hostPort = mach_host_self();
        _hostPortReady = true;
        return _hostPort != 0;
    }

    private static long ReadSysctlUInt64(string name)
    {
        try
        {
            ulong value = 0;
            nuint size = (nuint)sizeof(ulong);
            return sysctlbyname(name, ref value, ref size, IntPtr.Zero, 0) == 0 ? (long)value : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static uint ReadSysctlUInt32(string name)
    {
        try
        {
            uint value = 0;
            nuint size = (nuint)sizeof(uint);
            return sysctlbyname(name, ref value, ref size, IntPtr.Zero, 0) == 0 ? value : 0;
        }
        catch
        {
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HostCpuLoadInfo
    {
        public uint User;
        public uint System;
        public uint Idle;
        public uint Nice;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VmStatistics64
    {
        public uint FreeCount;
        public uint ActiveCount;
        public uint InactiveCount;
        public uint WireCount;
        public ulong ZeroFillCount;
        public ulong Reactivations;
        public ulong PageIns;
        public ulong PageOuts;
        public ulong Faults;
        public ulong CowFaults;
        public ulong Lookups;
        public ulong Hits;
        public ulong Purges;
        public uint PurgeableCount;
        public uint SpeculativeCount;
        public ulong Decompressions;
        public ulong Compressions;
        public ulong SwapIns;
        public ulong SwapOuts;
        public uint CompressorPageCount;
        public uint ThrottledCount;
        public uint ExternalPageCount;
        public uint InternalPageCount;
        public ulong TotalUncompressedPagesInCompressor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IfAddrs
    {
        public IntPtr Next;
        public IntPtr Name;
        public uint Flags;
        public IntPtr Addr;
        public IntPtr Netmask;
        public IntPtr DstAddr;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IfData
    {
        public byte Type;
        public byte TypeLen;
        public byte Physical;
        public byte AddrLen;
        public byte HdrLen;
        public byte RecvQuota;
        public byte XmitQuota;
        public byte Unused1;
        public uint Mtu;
        public uint Metric;
        public uint Baudrate;
        public uint Ipackets;
        public uint Ierrors;
        public uint Opackets;
        public uint Oerrors;
        public uint Collisions;
        public uint Ibytes;
        public uint Obytes;
        public uint Imcasts;
        public uint Omcasts;
        public uint Iqdrops;
        public uint Noproto;
        public uint RecvTiming;
        public uint XmitTiming;
    }

    [DllImport(LibSystem)]
    private static extern uint mach_host_self();

    [DllImport(LibSystem)]
    private static extern int host_statistics(uint host, int flavor, out HostCpuLoadInfo info, ref uint count);

    [DllImport(LibSystem)]
    private static extern int host_statistics64(uint host, int flavor, out VmStatistics64 info, ref uint count);

    [DllImport(LibSystem)]
    private static extern int sysctlbyname(string name, ref ulong oldp, ref nuint oldlenp, IntPtr newp, nuint newlen);

    [DllImport(LibSystem)]
    private static extern int sysctlbyname(string name, ref uint oldp, ref nuint oldlenp, IntPtr newp, nuint newlen);

    [DllImport(LibSystem)]
    private static extern int getifaddrs(out IntPtr ifap);

    [DllImport(LibSystem)]
    private static extern void freeifaddrs(IntPtr ifa);
}
