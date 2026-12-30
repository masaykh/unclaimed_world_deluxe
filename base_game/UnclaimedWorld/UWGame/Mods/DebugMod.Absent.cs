namespace UWGame.Mods;

/// <summary>
/// The debug overlays and test-scenario picker, compiled OUT. See PeatMod.Absent.cs for the
/// pattern and HealingMod.Absent.cs for why every member answers what the studio's code answered.
/// </summary>
public static class DebugMod
{
    /// <summary>Always false: the mod is not present in this build.</summary>
    public const bool Enabled = false;

    /// <summary>Always false: the studio never constructed the dev panel and neither do we.</summary>
    public const bool ShowMainMenuDevPanel = false;

    /// <summary>Always false: no overlay can be on when there is no switch for one.</summary>
    public const bool AnyOverlayOn = false;

    /// <summary>Zero: there are no developer overlays to put on the HUD panel.</summary>
    public static int OverlayCount => 0;

    /// <summary>Nothing to label.</summary>
    public static string OverlayLabel(int index)
    {
        return string.Empty;
    }

    /// <summary>Nothing to describe.</summary>
    public static string OverlayToolTip(int index)
    {
        return string.Empty;
    }

    /// <summary>Always off, as the studio shipped every Kensei.Dev overlay.</summary>
    public static bool OverlayIsOn(int index)
    {
        return false;
    }

    /// <summary>Writes nothing.</summary>
    public static void SetOverlay(int index, bool on)
    {
    }

    /// <summary>The prefix the mod's settings would carry.</summary>
    public const string ModId = "debug";

    /// <summary>Registers nothing.</summary>
    public static void RegisterSettings()
    {
    }

    /// <summary>
    /// The caller's own fallback, which is the studio's hard-coded TwinklerEatTest. The TEST
    /// button behaves exactly as it did before this mod existed.
    /// </summary>
    public static string TestScenarioName(string fallback)
    {
        return fallback;
    }

    /// <summary>Remembers nothing: without the mod the TEST SCENARIO list opens on the studio's scenario.</summary>
    public static void RememberTestScenario(string name)
    {
    }

    /// <summary>
    /// The studio's own Options.RecordGame, unchanged. Without the mod there is no control for it
    /// and it stays exactly as reachable - or not - as the studio left it.
    /// </summary>
    public static bool RecordGame(bool studioValue)
    {
        return studioValue;
    }

    /// <summary>
    /// Writes nothing. Every Kensei.Dev overlay stays at its shipped value - which is off, since
    /// nothing in the retail game ever set one.
    /// </summary>
    public static void ApplyOverlays()
    {
    }

    /// <summary>Draws no additional ranges without the mod.</summary>
    public static void DrawTriggerRanges(UWGame.ClientSide.MapClient map)
    {
    }

    /// <summary>Always false: there is no credits key, as the retail game had none.</summary>
    public const bool CreditsKeyActive = false;

    /// <summary>Kept because Client.HandleInput reads it inside a dead branch. Registered with nothing.</summary>
    public static readonly ModSetting CreditsKey =
        new ModSetting(ModId, "creditsKey", ModSettingKind.Key, Microsoft.Xna.Framework.Input.Keys.None.ToString());

    /// <summary>Read inside the same dead branch.</summary>
    public static decimal CreditsAmount => 0m;

    /// <summary>Adds nothing: a replay's AddCredits from a modded build changes no credits here.</summary>
    public static void AddCredits(UWGame.SimSide.Allegiances.Allegiance allegiance, decimal amount)
    {
    }
}
