using Dalamud.Game.ClientState.Conditions;

namespace GrabbySlappy;

/// <summary>Where you are, as far as it says what may go on: a duty, a match, a cutscene, between two areas.</summary>
internal static class Whereabouts {
    /// <summary>In a duty or PvP: nobody moves you there - no following, no leash holding your keys, no /follow, no hops.</summary>
    internal static bool NoFollowHere => InDuty;   // (a PvP match is a duty - the PvP lobby, the Wolves' Den, isn't)

    /// <summary>In a PvP match - a duty. Not the PvP areas outside one (the Wolves' Den): the game calls those PvP too.</summary>
    internal static bool InPvPMatch => Client.IsPvP && InDuty;

    internal static bool InDuty =>
        Conditions[ConditionFlag.BoundByDuty] ||
        Conditions[ConditionFlag.BoundByDuty56] ||
        Conditions[ConditionFlag.BoundByDuty95];

    /// <summary>Cutscenes always work (a duty's cutscene too).</summary>
    internal static bool InCutscene =>
        Conditions[ConditionFlag.OccupiedInCutSceneEvent] ||
        Conditions[ConditionFlag.WatchingCutscene] ||
        Conditions[ConditionFlag.WatchingCutscene78];

    /// <summary>Characters can be posed this frame: logged in, not logging out, not between areas - while the game's
    /// taking characters away, one remembered from the frame's update can already be gone (reading it crashed the game).</summary>
    internal static bool WorldSteady() =>
        Client.IsLoggedIn && !Conditions[ConditionFlag.LoggingOut]
        && !Conditions[ConditionFlag.BetweenAreas] && !Conditions[ConditionFlag.BetweenAreas51];
}
