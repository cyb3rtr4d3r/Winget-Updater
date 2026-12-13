namespace WingetUpdater.Models;

public sealed record WingetPackage(
    string Name,
    string Id,
    string CurrentVersion,
    string AvailableVersion,
    string Source,
    bool IsPinned = false,
    string? PinType = null);
