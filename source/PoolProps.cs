using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using SlappyProps;
using static GrabbySlappy.CardTables;

namespace GrabbySlappy;

/// <summary>What the props ask of a pool table.</summary>
internal sealed class PoolProps(GameParts its, GameHub Games) : TableGame {
    private Props props => its.Props;

    internal override bool Has(string kind) => kind == "pool";
    internal override string PutUpSays(string type) => "Shift + drag moves it: onto another table, and it's only its top. Click it to play.";
    internal override bool Stands(PropScene scene, RpItem item, Vector3 spot, float yaw, bool sliding) { Games.Pool.PoolStands(scene, item, spot, yaw, sliding); return true; }
    internal override (string[] Poses, string[] Tips, string[] Dyes, (string Name, string Dyes)[] Sets)? Words(string type) => (PoolTables.RpPoolPoses, PoolTables.RpPoolTips, PoolTables.RpPoolDyes, PoolTables.RpPoolSets);
    internal override bool Stirs(RpItem item) => Games.Pool.PoolStirs(item);
    internal override bool Played(RpItem item) => Games.Pool.PoolPlayed(item);
    internal override bool MineIs(RpItem item) => Games.Pool.PoolMineIs(item);
    internal override Part[]? Parts(RpItem item) => Games.Pool.PoolParts(item);
    internal override (string Name, Action Does)? First(RpItem item, int free) => Games.Pool.poolMine == Game.PoolKey(item) ? null : ("Play", () => Games.Pool.Hud.PoolAsk(item));
    internal override void Menu(RpItem item, nint me) => Games.Pool.PoolMenu(item);
    internal override void MenuOfYours(RpItem item, nint me) {
        var p = item.P;
        Look.PanelHeading("Placement", Dalamud.Interface.FontAwesomeIcon.ArrowsAlt, 234 * UiScale);
        var width = (234 * UiScale - ImGui.GetStyle().ItemSpacing.X) / 2;
        for(var i = 0; i < PoolTables.RpPoolPoses.Length; i++) {
            if(i > 0) ImGui.SameLine();
            if(Look.PanelChoice(i == 0 ? "Full table" : "Tabletop", width, p.Pose == i) && its.Owners.RpAdopt(item)) props.Scene?.SetPose(me, p.Id, i);
        }
        ImGui.SetNextItemWidth(150 * UiScale);
        var big = p.Size * 100;
        if(ImGui.SliderFloat("Size", ref big, PoolTables.PoolSmallest * 100, PoolTables.PoolBiggest * 100, "%.0f%%")) Games.Pool.PoolSized(item, big / 100);
        if(ImGui.IsItemDeactivatedAfterEdit()) its.Balls.RpStandsAgain(item);
    }
    internal override bool Holds(nint who, int side) => Games.Pool.Bodies.PoolHoldOf(who, side) != null;
    internal override bool Aim(nint who, int side, in RpArmView arm, out LaidHand? to) {
        to = null;
        if(Games.Pool.Bodies.PoolHoldOf(who, side) is not { } on) return true;
        // (how the cue's held still being worked out: a hand that's down waits for it)
        if(!on.Front && arm.Form is { } form && !its.Grips.Ready(PoolBodies.PoolGrips, form, arm.HandLength * arm.WorldScale, 1, 0)) return false;
        to = Games.Pool.Bodies.PoolAim(who, side, arm, on);
        return true;
    }
    internal override void Owners(HashSet<nint> owners) { foreach(var who in Games.Pool.Bodies.poolActs.Keys) owners.Add(who); }
}
