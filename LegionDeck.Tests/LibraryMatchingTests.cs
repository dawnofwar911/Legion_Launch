using System.Collections.Generic;
using LegionDeck.Core.Services;
using Xunit;
using static LegionDeck.Core.Services.LocalLibraryService;

namespace LegionDeck.Tests;

// Guards the duplicate/merge fixes (#27, #40): the same game must match across a store's
// catalogue and the local install, and nothing else should.
public class LibraryMatchingTests
{
    [Theory]
    [InlineData("Forza Horizon 5", "Forza Horizon 5™")]
    [InlineData("Halo: The Master Chief Collection", "Halo The Master Chief Collection")]
    [InlineData("Ori & the Will of the Wisps", "Ori and the Will of the Wisps")]
    [InlineData("Microsoft Flight Simulator", "Microsoft Flight Simulator (PC)")]
    [InlineData("Sea of Thieves", "Sea of Thieves for Windows 10")]
    public void SameGame_NormalisesEqual(string a, string b)
        => Assert.Equal(NormalizeName(a), NormalizeName(b));

    [Theory]
    [InlineData("Football Manager 2024", "Football Manager 2026")]
    [InlineData("Forza Motorsport", "Forza Horizon 5")]
    [InlineData("Halo Infinite", "Halo 5")]
    public void DifferentGames_DoNotMatch(string a, string b)
        => Assert.NotEqual(NormalizeName(a), NormalizeName(b));

    [Fact]
    public void Empty_IsEmpty() => Assert.Equal("", NormalizeName(null));

    [Fact]
    public void InstallStatus_MatchesById_ThenByName_WithinStore()
    {
        var cloud = new List<InstalledGame>
        {
            new() { Id = "9NBLGGH4R315", Name = "Forza Horizon 5", Source = "Xbox", IsInstalled = false },
            new() { Id = "other", Name = "Sea of Thieves", Source = "Xbox", IsInstalled = false },
            new() { Id = "1", Name = "Sea of Thieves", Source = "Steam", IsInstalled = false },
            new() { Id = "x", Name = "Halo Infinite", Source = "Xbox", IsInstalled = true },
        };
        var local = new List<InstalledGame>
        {
            new() { Id = "9NBLGGH4R315", Name = "FH5", Source = "Xbox", InstallPath = @"D:\\XboxGames\\FH5", LaunchUri = "msgamelaunch://a" },
            new() { Id = "zzz", Name = "Sea of Thieves™", Source = "Xbox", InstallPath = @"D:\\XboxGames\\SoT" },
        };

        new LocalLibraryService().UpdateInstallationStatus(cloud, local);

        Assert.True(cloud[0].IsInstalled);                  // by id
        Assert.Equal("msgamelaunch://a", cloud[0].LaunchUri);
        Assert.True(cloud[1].IsInstalled);                  // by normalised name, same store
        Assert.False(cloud[2].IsInstalled);                 // same name, different store
        Assert.False(cloud[3].IsInstalled);                 // no local match clears a stale flag
    }
}
