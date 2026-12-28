using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Component.GUI;

using static GrabbySlappy.CardTables;

using static GrabbySlappy.PoolTables;

using static GrabbySlappy.Races;

namespace GrabbySlappy;

// The screen while a game's on: what's ours stays within the middle sixteen by nine of it, however wide it is, and the game's own bars are out of the way. The chat never is.
internal sealed partial class GameHub {
    /// <summary>The middle of the screen, sixteen by nine at most.</summary>
    internal static (Vector2 Min, Vector2 Size) GameArea(Vector2 at, Vector2 size) { var wide = MathF.Min(size.X, size.Y * 16 / 9f); return (new(at.X + (size.X - wide) / 2, at.Y), new(wide, size.Y)); }

    // (health and such, targets, what's cast, hot bars, the list of duties, the map, the party, enemies, money, gauges. Not the chat, nor windows you've opened, nor names over heads)
    internal static readonly string[] GameBars = {
        "_ParameterWidget", "_TargetInfo", "_TargetInfoMainTarget", "_TargetInfoBuffDebuff", "_TargetInfoCastBar", "_FocusTargetInfo", "_CastBar", "_LimitBreak", "_Status", "_StatusCustom0", "_StatusCustom1", "_StatusCustom2", "_StatusCustom3", "_ActionBar", "_ActionBar01", "_ActionBar02", "_ActionBar03", "_ActionBar04",
        "_ActionBar05", "_ActionBar06", "_ActionBar07", "_ActionBar08", "_ActionBar09", "_ActionBarEx", "_ActionCross", "_ActionDoubleCrossL", "_ActionDoubleCrossR", "_PartyList", "_AllianceList1", "_AllianceList2", "_EnemyList", "_Exp", "_ToDoList", "ScenarioTree", "_NaviMap", "_MainCommand", "_MainCross", "_BagWidget", "_Money", "_DTR",
    };
    private readonly HashSet<string> gameBarsGone = new();
    private bool GameOnScreen => Races.raceMine.Length > 0 && Races.RaceSits || Pool.poolMine.Length > 0 && Pool.poolCamOn || Boards.boardMine.Length > 0 && Boards.boardSat || Cards.cardMine.Length > 0 && Cards.cardSat;

    /// <summary>(The UI, every frame) out of the way while you're at one, back as you're not. Only what was there is brought back.</summary>
    private unsafe void GameBarsStep() {
        var away = GameOnScreen && config.RpGameHidesHud && config.Enabled && !phone.IsOut && !Client.IsGPosing && !GameGui.GameUiHidden; if(!away) { if(gameBarsGone.Count > 0) GameBarsBack(); return; }
        foreach(var name in GameBars) { var root = GameBar(name); if(root == null || !root->IsVisible()) continue; root->ToggleVisibility(false); gameBarsGone.Add(name); }
    }
    private unsafe void GameBarsBack() { foreach(var name in gameBarsGone) { var root = GameBar(name); if(root != null && !root->IsVisible()) root->ToggleVisibility(true); } gameBarsGone.Clear(); }
    internal static unsafe AtkResNode* GameBar(string name) { var addon = (AtkUnitBase*)GameGui.GetAddonByName(name).Address; return addon == null || !addon->IsReady ? null : addon->RootNode; }
}
