using System;
using System.Linq;

namespace LegionDeck.Core.Services;

/// <summary>
/// Apps that are owned in a store but aren't games, and that GoTweaks launches and controls
/// itself (its Lossless Scaling panel has Launch). LegionDeck keeps them out of the library and Home.
/// </summary>
public static class CompanionTools
{
    private static readonly string[] Names = { "losslessscaling" };
    private static readonly string[] SteamAppIds = { "993090" }; // Lossless Scaling

    public static bool IsTool(string? id, string? source, string? name)
    {
        if (source == "Steam" && id != null && SteamAppIds.Contains(id)) return true;
        if (string.IsNullOrEmpty(name)) return false;
        var n = LocalLibraryService.NormalizeName(name);
        return Names.Contains(n);
    }
}
