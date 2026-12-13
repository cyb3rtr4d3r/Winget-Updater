namespace WingetUpdater.Models;

public sealed record WingetPin(
    string Name,
    string Id,
    string Version,
    string Source,
    string PinType);
