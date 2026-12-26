using System.Globalization;

namespace WingetUpdater.Models;

public readonly record struct CpuTimesSample(ulong Idle, ulong Kernel, ulong User);

public sealed record MemorySnapshot(ulong TotalBytes, ulong UsedBytes)
{
    public double UsedPercent => TotalBytes > 0
        ? Math.Clamp((double)UsedBytes / TotalBytes * 100.0, 0.0, 100.0)
        : 0.0;
}

public sealed record DiskSpaceInfo(string Name, long FreeBytes, long TotalBytes)
{
    public double FreePercent => TotalBytes > 0
        ? Math.Clamp((double)FreeBytes / TotalBytes * 100.0, 0.0, 100.0)
        : 0.0;

    public double UsedPercent => TotalBytes > 0
        ? Math.Clamp(100.0 - FreePercent, 0.0, 100.0)
        : 0.0;

    /// <summary>
    /// Low-space warning strictly below 10 % free (exactly 10.0 % has no warning).
    /// </summary>
    public bool IsLowSpace => TotalBytes > 0 && FreePercent < 10.0;

    public string FreeOfTotalText => FormatFreeOfTotal(FreeBytes, TotalBytes);

    private static string FormatFreeOfTotal(long freeBytes, long totalBytes)
    {
        const double gb = 1024.0 * 1024.0 * 1024.0;
        const double tb = gb * 1024.0;

        if (totalBytes >= tb)
        {
            return string.Create(
                CultureInfo.GetCultureInfo("cs-CZ"),
                $"{freeBytes / tb:0.0} z {totalBytes / tb:0.0} TB");
        }

        return string.Create(
            CultureInfo.GetCultureInfo("cs-CZ"),
            $"{Math.Round(freeBytes / gb):0} z {Math.Round(totalBytes / gb):0} GB");
    }
}

public enum BatteryStatusKind
{
    NoBattery,
    Unknown,
    Present
}

public sealed record BatterySnapshot(
    BatteryStatusKind Kind,
    int? Percent,
    bool IsCharging,
    bool IsPluggedIn = false);

public sealed record TopProcessMemoryItem(string Name, long WorkingSetBytes)
{
    public string MemoryText => FormatMemory(WorkingSetBytes);

    private static string FormatMemory(long bytes)
    {
        const double mb = 1024.0 * 1024.0;
        const double gb = mb * 1024.0;
        var cs = CultureInfo.GetCultureInfo("cs-CZ");

        if (bytes >= gb)
        {
            return string.Create(cs, $"{bytes / gb:0.0} GB");
        }

        return string.Create(cs, $"{Math.Max(1, Math.Round(bytes / mb)):0} MB");
    }
}
