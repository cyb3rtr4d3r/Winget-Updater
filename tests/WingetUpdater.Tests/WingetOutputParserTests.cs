using WingetUpdater.Services;
using Xunit;

namespace WingetUpdater.Tests;

public class WingetOutputParserTests
{
    [Fact]
    public void ParseUpgradeList_EnglishRealOutput_ParsesAllPackagesAccurately()
    {
        const string sample = """
            Name                                                               Id                                Version         Available       Source
            -------------------------------------------------------------------------------------------------------------------------------------------
            7-Zip 25.01 (x64)                                                  7zip.7zip                         25.01           26.06           winget
            Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.40.33816 Microsoft.VCRedist.2015+.x64      14.40.33816.0   14.52.37029.0   winget
            Python Launcher                                                    Python.Launcher                   < 3.14.7        3.15.3          winget
            Zoom                                                               Zoom.Zoom.EXE                     5.9.3 (3169)    7.2.5 (51704)   winget
            4 upgrades available.
            """;

        var packages = WingetOutputParser.ParseUpgradeList(sample);

        Assert.Equal(4, packages.Count);

        Assert.Equal("7-Zip 25.01 (x64)", packages[0].Name);
        Assert.Equal("7zip.7zip", packages[0].Id);
        Assert.Equal("25.01", packages[0].CurrentVersion);
        Assert.Equal("26.06", packages[0].AvailableVersion);
        Assert.Equal("winget", packages[0].Source);

        Assert.Equal("Python.Launcher", packages[2].Id);
        Assert.Equal("< 3.14.7", packages[2].CurrentVersion);
        Assert.Equal("3.15.3", packages[2].AvailableVersion);

        Assert.Equal("Zoom.Zoom.EXE", packages[3].Id);
        Assert.Equal("5.9.3 (3169)", packages[3].CurrentVersion);
        Assert.Equal("7.2.5 (51704)", packages[3].AvailableVersion);
    }

    [Fact]
    public void ParseUpgradeList_CzechLocalizedHeaders_ParsesSingleSpaceAvailableHeader()
    {
        const string sample = """
            Název                    ID                  Verze       K dispozici   Zdroj
            -----------------------------------------------------------------------------
            VLC media player         VideoLAN.VLC        3.0.23      3.0.24        winget
            Bitwarden                Bitwarden.Bitwarden 2026.7.0    2026.11.1     winget
            2 dostupných aktualizací.
            """;

        var packages = WingetOutputParser.ParseUpgradeList(sample);

        Assert.Equal(2, packages.Count);
        Assert.Equal("VLC media player", packages[0].Name);
        Assert.Equal("VideoLAN.VLC", packages[0].Id);
        Assert.Equal("3.0.23", packages[0].CurrentVersion);
        Assert.Equal("3.0.24", packages[0].AvailableVersion);
        Assert.Equal("winget", packages[0].Source);
    }

    [Fact]
    public void ParseUpgradeList_WithSpinnersAndAnsiCodes_StripsNoiseAndParsesTable()
    {
        string sample =
            "\x1B[32m-\r\\\r|\r/\r\x1B[0m\n" +
            "Name                Id                  Version   Available  Source\n" +
            "-------------------------------------------------------------------\n" +
            "Obsidian            Obsidian.Obsidian   1.8.4     1.15.1     winget\n" +
            "\n" +
            "The following packages have an upgrade available, but require explicit targeting:\n" +
            "Name                Id                  Version   Available  Source\n" +
            "-------------------------------------------------------------------\n" +
            "SomeExplicitApp     Some.Explicit       1.0       2.0        winget\n";

        var packages = WingetOutputParser.ParseUpgradeList(sample);

        Assert.Single(packages);
        Assert.Equal("Obsidian.Obsidian", packages[0].Id);
    }

    [Fact]
    public void ParseUpgradeList_NoUpgrades_ReturnsEmptyList()
    {
        const string sample = "No installed package found matching input criteria.";

        var packages = WingetOutputParser.ParseUpgradeList(sample);

        Assert.Empty(packages);
    }

    [Fact]
    public void IsNoisyProgressLine_DetectsSpinnerAndBlockBars()
    {
        Assert.True(WingetOutputParser.IsNoisyProgressLine("   "));
        Assert.True(WingetOutputParser.IsNoisyProgressLine("  /  "));
        Assert.True(WingetOutputParser.IsNoisyProgressLine("  ██████████████░░░░░░░░  12.4 MB / 45.0 MB"));
        Assert.False(WingetOutputParser.IsNoisyProgressLine("Successfully installed"));
    }

    [Fact]
    public void ParsePinList_EnglishOutputWithOptionalPinnedVersion_ParsesAllPins()
    {
        const string sample = """
            Name                 Id                    Version     Source  Pin type  Pinned version
            ---------------------------------------------------------------------------------------
            7-Zip 25.01 (x64)    7zip.7zip             25.01       winget  Pinning
            Python 3.12          Python.Python.3.12    3.12.4      winget  Gating    3.12.*
            """;

        var pins = WingetOutputParser.ParsePinList(sample);

        Assert.Equal(2, pins.Count);
        Assert.Equal("7zip.7zip", pins[0].Id);
        Assert.Equal("winget", pins[0].Source);
        Assert.Equal("Pinning", pins[0].PinType);
        Assert.Equal("Python.Python.3.12", pins[1].Id);
        Assert.Equal("Gating", pins[1].PinType);
    }

    [Fact]
    public void ParsePinList_CzechLocalizedHeaders_ParsesPins()
    {
        const string sample = """
            Název                ID                    Verze       Zdroj   Typ připnutí
            ---------------------------------------------------------------------------
            VLC media player     VideoLAN.VLC          3.0.23      winget  Blocking
            """;

        var pins = WingetOutputParser.ParsePinList(sample);

        Assert.Single(pins);
        Assert.Equal("VideoLAN.VLC", pins[0].Id);
        Assert.Equal("Blocking", pins[0].PinType);
    }

    [Fact]
    public void ParsePinList_NoPinsConfigured_ReturnsEmptyList()
    {
        const string sample = "There are no pins configured.";

        var pins = WingetOutputParser.ParsePinList(sample);

        Assert.Empty(pins);
    }

    [Theory]
    [InlineData(
        "Name     Id                Version Available Source\n" +
        "---------------------------------------------------\n" +
        "DeepL    DeepL.DeepL       Unknown 26.12.2   winget\n" +
        "Obsidian Obsidian.Obsidian 1.15.1  1.16.2    winget\n" +
        "2 upgrades available.\n",
        2, "DeepL.DeepL", "Unknown", "26.12.2")]
    [InlineData(
        "Name  Id          Version Available Source\n" +
        "------------------------------------------\n" +
        "DeepL DeepL.DeepL Unknown 26.12.2   winget\n" +
        "1 upgrades available.\n",
        1, "DeepL.DeepL", "Unknown", "26.12.2")]
    [InlineData(
        "Name Id        Version       Available Source\n" +
        "---------------------------------------------\n" +
        "Zoom Zoom.Zoom 5.9.3 (31690) 7.2.5     winget\n",
        1, "Zoom.Zoom", "5.9.3 (31690)", "7.2.5")]
    [InlineData(
        "Název    ID                Verze   K dispozici Zdroj\n" +
        "----------------------------------------------------\n" +
        "DeepL    DeepL.DeepL       Unknown 26.12.2     winget\n" +
        "Obsidian Obsidian.Obsidian 1.15.1  1.16.2      winget\n" +
        "2 dostupných aktualizací.\n",
        2, "DeepL.DeepL", "Unknown", "26.12.2")]
    [InlineData(
        "Name     Id                Version Available Source\n" +
        "---------------------------------------------------\n" +
        "Obsidian Obsidian.Obsidian 1.15.1  2         winget\n",
        1, "Obsidian.Obsidian", "1.15.1", "2")]
    public void ParseUpgradeList_ColumnsSeparatedBySingleSpace_ParsesAllPackages(
        string sample, int count, string id, string current, string available)
    {
        foreach (string output in new[] { sample, sample.Replace("\n", "\r\n") })
        {
            var packages = WingetOutputParser.ParseUpgradeList(output);

            Assert.Equal(count, packages.Count);
            Assert.Equal(id, packages[0].Id);
            Assert.Equal(current, packages[0].CurrentVersion);
            Assert.Equal(available, packages[0].AvailableVersion);
            Assert.All(packages, p => Assert.Equal("winget", p.Source));
        }
    }

    [Fact]
    public void ParsePinList_ColumnsSeparatedBySingleSpace_ParsesPins()
    {
        const string sample =
            "Name     Id                Version Source Pin type\n" +
            "--------------------------------------------------\n" +
            "Obsidian Obsidian.Obsidian 1.15.1  winget Pinning\n";

        var pin = Assert.Single(WingetOutputParser.ParsePinList(sample));

        Assert.Equal("Obsidian.Obsidian", pin.Id);
        Assert.Equal("1.15.1", pin.Version);
        Assert.Equal("winget", pin.Source);
        Assert.Equal("Pinning", pin.PinType);
    }

    [Fact]
    public void ParseUpgradeList_UnreadableTable_ThrowsInsteadOfReportingNoUpgrades()
    {
        const string sample =
            "Something else\n" +
            "--------------------------------------------------\n" +
            "Obsidian Obsidian.Obsidian 1.15.1 1.16.2 winget\n";

        Assert.Throws<InvalidOperationException>(() => WingetOutputParser.ParseUpgradeList(sample));
        Assert.Throws<InvalidOperationException>(() => WingetOutputParser.ParsePinList(sample));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(unchecked((int)0x8A150014))]
    [InlineData(unchecked((int)0x8A15002B))]
    public void ParseUpgradeResult_NothingToUpgrade_ReturnsEmptyList(int exitCode)
    {
        Assert.Empty(WingetOutputParser.ParseUpgradeResult(
            "No installed package found matching input criteria.", string.Empty, exitCode));
    }

    [Fact]
    public void ParseUpgradeResult_WingetFailed_ThrowsWithCodeAndReason()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => WingetOutputParser.ParseUpgradeResult(
            "  -\r\nFailed to open the source.\r\n", string.Empty, unchecked((int)0x8A150045)));

        Assert.Contains("0x8A150045", ex.Message);
        Assert.Contains("Failed to open the source.", ex.Message);
    }
}
