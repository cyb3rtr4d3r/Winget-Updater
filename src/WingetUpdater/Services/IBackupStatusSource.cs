using WingetUpdater.Models;

namespace WingetUpdater.Services;

public interface IBackupStatusSource
{
    string ToolName { get; }
    BackupStatusSnapshot ReadStatus();
}
