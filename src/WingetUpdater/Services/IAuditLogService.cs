using WingetUpdater.Models;

namespace WingetUpdater.Services;

public interface IAuditLogService
{
    string LogFilePath { get; }
    string ActiveLogFilePath { get; }
    void Append(AuditLogEntry entry);
    IReadOnlyList<AuditLogEntry> ReadEntries();
    void OpenLogFile();
}
