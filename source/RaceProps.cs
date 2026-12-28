using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SlappyProps;
using static GrabbySlappy.CardTables;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

/// <summary>What the props ask of a race track.</summary>
internal sealed class RaceProps(GameParts its, GameHub Games) : TableGame {
    private Settings config => its.Config;
    private Props props => its.Props;

    internal override bool Has(string kind) => kind == "race";
    internal override string PutUpSays(string type) => "Shift + drag moves it, it takes some room. Click it to race.";
    internal override float Over(RpItem item) => config.RpRaceLift;   // (up on its stand)
    internal override (string[] Poses, string[] Tips, string[] Dyes, (string Name, string Dyes)[] Sets)? Words(string type) => (Races.RpRacePoses, Races.RpRaceTips, Races.RpRaceDyes, Races.RpRaceSets);
    internal override bool Stirs(RpItem item) => Games.Races.RaceStirs(item);
    internal override bool Played(RpItem item) => Games.Races.RacePlayed(item);
    internal override bool MineIs(RpItem item) => Games.Races.RaceMineIs(item);
    internal override Part[]? Parts(RpItem item) => Games.Races.RaceParts(item);
    internal override (string Name, Action Does)? First(RpItem item, int free) => Games.Races.raceMine == Game.PoolKey(item) ? null : ("Race", () => Games.Races.RaceJoin(Game.PoolKey(item)));
    internal override void Menu(RpItem item, nint me) => Games.Races.RaceMenu(item);
    internal override void MenuOfYours(RpItem item, nint me) {
        var p = item.P;
        Look.PanelHeading("Track", Dalamud.Interface.FontAwesomeIcon.ArrowsAlt, 234 * UiScale);
        ImGui.SetNextItemWidth(150 * UiScale);
        var wide = p.Size / RaceTrack.Smallest * 100;
        if(ImGui.SliderFloat("Size", ref wide, 100, RaceTrack.Biggest / RaceTrack.Smallest * 100, "%.0f%%", ImGuiSliderFlags.AlwaysClamp) && its.Owners.RpAdopt(item)) { config.RpRaceSize = p.Size = Math.Clamp(wide / 100 * RaceTrack.Smallest, RaceTrack.Smallest, RaceTrack.Biggest); props.Scene?.Put(p.Id, p.PutAt, p.PutYaw); }
        if(ImGui.IsItemDeactivatedAfterEdit()) its.Save();
        var foot = its.Balls.RpFootOf(item);
        ImGui.SetNextItemWidth(150 * UiScale);
        var high = config.RpRaceLift * 100;
        if(ImGui.SliderFloat("Height", ref high, 0, 150, "%.0f cm") && its.Owners.RpAdopt(item)) { config.RpRaceLift = Math.Clamp(high / 100, 0, 1.5f); props.Scene?.Put(p.Id, foot + Vector3.UnitY * config.RpRaceLift, p.PutYaw); }
        if(ImGui.IsItemDeactivatedAfterEdit()) its.Save();
    }
}
