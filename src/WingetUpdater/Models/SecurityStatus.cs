namespace WingetUpdater.Models;

public sealed record SecurityStatus
{
    public int? Schema { get; init; }
    public string? Device { get; init; }
    public SecurityLastAttempt? LastAttempt { get; init; }
    public DateTimeOffset? CollectedAt { get; init; }
    public SecurityOsInfo? Os { get; init; }
    public SecurityUpdatesInfo? Updates { get; init; }
    public IReadOnlyList<SecurityAntivirusItem>? Antivirus { get; init; }
    public SecurityDefenderInfo? Defender { get; init; }
    public SecurityFirewallInfo? Firewall { get; init; }
    public IReadOnlyList<SecurityBitLockerVolume>? Bitlocker { get; init; }
    public SecurityRdpInfo? Rdp { get; init; }
    public bool? Smb1 { get; init; }
    public int? OutdatedCount { get; init; }
    public int? CollectErrors { get; init; }
}

public sealed record SecurityLastAttempt
{
    public DateTimeOffset? At { get; init; }
    public bool? Ok { get; init; }
    public string? Error { get; init; }
    public bool? Delivered { get; init; }
}

public sealed record SecurityOsInfo
{
    public string? Caption { get; init; }
    public string? Build { get; init; }
    public DateTimeOffset? LastBoot { get; init; }
}

public sealed record SecurityUpdatesInfo
{
    public DateTimeOffset? LastInstall { get; init; }
    public bool? RebootPending { get; init; }
}

public sealed record SecurityAntivirusItem
{
    public string? Name { get; init; }
    public bool? Enabled { get; init; }
    public bool? Outdated { get; init; }
}

public sealed record SecurityDefenderInfo
{
    public bool? Enabled { get; init; }
    public bool? RealTimeProtection { get; init; }
    public bool? Outdated { get; init; }
}

public sealed record SecurityFirewallInfo
{
    public bool? Domain { get; init; }
    public bool? Private { get; init; }
    public bool? Public { get; init; }
}

public sealed record SecurityBitLockerVolume
{
    public string? Mount { get; init; }
    public string? Protection { get; init; }
}

public sealed record SecurityRdpInfo
{
    public bool? Enabled { get; init; }
    public bool? Nla { get; init; }
}
