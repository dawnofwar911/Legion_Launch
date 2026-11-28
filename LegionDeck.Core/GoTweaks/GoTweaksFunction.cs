namespace LegionDeck.Core.GoTweaks;

/// <summary>
/// The subset of GoTweaks' Shared.Enums.Function that LegionDeck uses.
/// These are WIRE IDs: GoTweaks' enum is positional, so each value here must match
/// its ordinal in GoTweaks/Shared/Enums/Function.cs. Values taken from the
/// fix/security-hardening branch (Nov 2026). Never renumber; add new ones explicitly.
/// </summary>
public enum GoTweaksFunction
{
    None = 0,
    TDP = 2,
    CurrentTDP = 3,
    RunningGame = 4,
    PerGameProfile = 5,
    DeviceType = 95,
    DeviceDisplayName = 99,
    LegionPerformanceMode = 112,      // int: Quiet=1, Balanced=2, Performance=3, Custom=255
    LegionCustomTDPSlow = 113,        // int watts (SPL)
    LegionCustomTDPFast = 114,        // int watts (SPPT)
    LegionCustomTDPPeak = 115,        // int watts (FPPT)
    LegionCPUCurrentTemp = 121,       // int °C
    LegionCPUFanRPM = 123,            // int RPM
    AutoTDPEnabled = 197,             // bool
    ProfileCustomGamePath = 226,      // string: '|'-separated exe paths always treated as games
}

/// <summary>Shared.Enums.Command (also positional).</summary>
public enum GoTweaksCommand
{
    Get = 0,
    Set = 1,
    BatchGet = 2,
    Response = 3,
}
