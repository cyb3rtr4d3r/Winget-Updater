using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using WingetUpdater.Models;

namespace WingetUpdater.Services;

public sealed class SystemMetricsService : ISystemMetricsService
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint Low;
        public uint High;
        public ulong ToUInt64() => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    public CpuTimesSample? ReadCpuTimes()
    {
        try
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user))
            {
                return null;
            }

            return new CpuTimesSample(idle.ToUInt64(), kernel.ToUInt64(), user.ToUInt64());
        }
        catch
        {
            return null;
        }
    }

    public MemorySnapshot? ReadMemory()
    {
        try
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref status) || status.ullTotalPhys == 0)
            {
                return null;
            }

            ulong used = status.ullTotalPhys >= status.ullAvailPhys
                ? status.ullTotalPhys - status.ullAvailPhys
                : 0;

            return new MemorySnapshot(status.ullTotalPhys, used);
        }
        catch
        {
            return null;
        }
    }

    public TimeSpan? ReadUptime()
    {
        try
        {
            long ms = Environment.TickCount64;
            return ms >= 0 ? TimeSpan.FromMilliseconds(ms) : null;
        }
        catch
        {
            return null;
        }
    }

    public IReadOnlyList<DiskSpaceInfo> ReadFixedDisks()
    {
        var result = new List<DiskSpaceInfo>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady || drive.TotalSize <= 0)
                    {
                        continue;
                    }

                    string label = drive.Name.TrimEnd('\\');
                    result.Add(new DiskSpaceInfo(label, drive.AvailableFreeSpace, drive.TotalSize));
                }
                catch
                {
                    // Skip inaccessible or disappearing volumes.
                }
            }
        }
        catch
        {
            return [];
        }

        return result;
    }

    public BatterySnapshot ReadBattery()
    {
        try
        {
            if (!GetSystemPowerStatus(out var status))
            {
                return new BatterySnapshot(BatteryStatusKind.Unknown, null, false);
            }

            return ParsePowerStatus(status.ACLineStatus, status.BatteryFlag, status.BatteryLifePercent);
        }
        catch
        {
            return new BatterySnapshot(BatteryStatusKind.Unknown, null, false);
        }
    }

    public IReadOnlyList<TopProcessMemoryItem> ReadTopMemoryProcesses(int maxCount = 3)
    {
        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch
        {
            return [];
        }

        var samples = new List<(string Name, long WorkingSet)>();
        foreach (var process in processes)
        {
            try
            {
                string name = process.ProcessName;
                long workingSet = process.WorkingSet64;
                if (!string.IsNullOrWhiteSpace(name) && workingSet > 0)
                {
                    samples.Add((name, workingSet));
                }
            }
            catch (InvalidOperationException)
            {
                // Process exited while reading.
            }
            catch (Win32Exception)
            {
                // Access denied or protected process.
            }
            catch (UnauthorizedAccessException)
            {
                // Access denied.
            }
            catch
            {
                // Ignore transient errors.
            }
            finally
            {
                process.Dispose();
            }
        }

        return AggregateTopProcesses(samples, maxCount);
    }

    public static double? ComputeCpuPercent(CpuTimesSample previous, CpuTimesSample current)
    {
        if (current.Idle < previous.Idle || current.Kernel < previous.Kernel || current.User < previous.User)
        {
            return null;
        }

        ulong idleDelta = current.Idle - previous.Idle;
        ulong kernelDelta = current.Kernel - previous.Kernel;
        ulong userDelta = current.User - previous.User;
        ulong totalDelta = kernelDelta + userDelta;

        if (totalDelta == 0 || idleDelta > totalDelta)
        {
            return null;
        }

        double busy = totalDelta - idleDelta;
        return Math.Clamp(busy / totalDelta * 100.0, 0.0, 100.0);
    }

    public static BatterySnapshot ParsePowerStatus(byte acLineStatus, byte batteryFlag, byte batteryLifePercent)
    {
        if (batteryFlag == 255)
        {
            return new BatterySnapshot(BatteryStatusKind.Unknown, null, false);
        }

        if ((batteryFlag & 128) != 0)
        {
            return new BatterySnapshot(BatteryStatusKind.NoBattery, null, false);
        }

        if (batteryLifePercent == 255)
        {
            return new BatterySnapshot(BatteryStatusKind.Unknown, null, false);
        }

        int pct = Math.Clamp((int)batteryLifePercent, 0, 100);
        bool isCharging = (batteryFlag & 8) != 0;
        bool isPluggedIn = acLineStatus == 1;
        return new BatterySnapshot(BatteryStatusKind.Present, pct, isCharging, isPluggedIn);
    }

    public static IReadOnlyList<TopProcessMemoryItem> AggregateTopProcesses(
        IEnumerable<(string Name, long WorkingSetBytes)> samples,
        int maxCount = 3)
    {
        if (maxCount <= 0)
        {
            return [];
        }

        var totals = new Dictionary<string, (string DisplayName, long Bytes)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, bytes) in samples)
        {
            if (string.IsNullOrWhiteSpace(name) || bytes <= 0)
            {
                continue;
            }

            if (totals.TryGetValue(name, out var existing))
            {
                totals[name] = (existing.DisplayName, existing.Bytes + bytes);
            }
            else
            {
                totals[name] = (name, bytes);
            }
        }

        return totals.Values
            .OrderByDescending(v => v.Bytes)
            .ThenBy(v => v.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Take(maxCount)
            .Select(v => new TopProcessMemoryItem(v.DisplayName, v.Bytes))
            .ToList();
    }

    public static string FormatUptime(TimeSpan? uptime)
    {
        if (uptime is null || uptime.Value < TimeSpan.Zero)
        {
            return "nezjištěno";
        }

        var ts = uptime.Value;
        if (ts.Days > 0)
        {
            string dayWord = ts.Days == 1 ? "den" : (ts.Days <= 4 ? "dny" : "dní");
            string hourWord = ts.Hours == 1 ? "hodina" : (ts.Hours is >= 2 and <= 4 ? "hodiny" : "hodin");
            return $"{ts.Days} {dayWord} {ts.Hours} {hourWord}";
        }

        if (ts.Hours > 0)
        {
            return $"{ts.Hours} h {ts.Minutes} min";
        }

        return $"{ts.Minutes} min";
    }

    public static (string UsedGb, string TotalGb) FormatMemoryGb(MemorySnapshot snapshot)
    {
        const double gb = 1024.0 * 1024.0 * 1024.0;
        var cs = CultureInfo.GetCultureInfo("cs-CZ");
        string used = string.Create(cs, $"{snapshot.UsedBytes / gb:0.0}");
        string total = string.Create(cs, $"z {Math.Round(snapshot.TotalBytes / gb):0} GB");
        return (used, total);
    }
}
