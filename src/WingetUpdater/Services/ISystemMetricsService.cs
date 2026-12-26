using WingetUpdater.Models;

namespace WingetUpdater.Services;

public interface ISystemMetricsService
{
    CpuTimesSample? ReadCpuTimes();
    MemorySnapshot? ReadMemory();
    TimeSpan? ReadUptime();
    IReadOnlyList<DiskSpaceInfo> ReadFixedDisks();
    BatterySnapshot ReadBattery();
    IReadOnlyList<TopProcessMemoryItem> ReadTopMemoryProcesses(int maxCount = 3);
}
