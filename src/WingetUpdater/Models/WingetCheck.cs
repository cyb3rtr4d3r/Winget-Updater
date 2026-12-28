namespace WingetUpdater.Models;

/// <summary>
/// Last successful winget check done by the app. Kept on disk so findings stay valid after a restart.
/// </summary>
public sealed record WingetCheck
{
    public int Schema { get; init; } = 1;
    public DateTimeOffset CheckedAt { get; init; }
    public IReadOnlyList<WingetCheckItem> Packages { get; init; } = [];

    public WingetCheck WithPackage(string id, Func<WingetCheckItem, WingetCheckItem> change) => this with
    {
        Packages = Packages
            .Select(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase) ? change(p) : p)
            .ToList()
    };
}

/// <param name="UpgradedAt">Set after the app upgraded the package; older data listing it is then out of date.</param>
public sealed record WingetCheckItem(
    string Id,
    string Name,
    string Current,
    string Available,
    bool IsPinned = false,
    DateTimeOffset? UpgradedAt = null);
