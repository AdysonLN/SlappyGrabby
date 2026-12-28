using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using Dalamud.Bindings.ImGui;
using SlappyProps;
using static GrabbySlappy.CardTables;
using static GrabbySlappy.Races;

namespace GrabbySlappy;

/// <summary>What the props ask of a firework or a sparkler.</summary>
internal sealed class FireProps(GameParts its, GameHub Games) : TableGame {
    private Props props => its.Props;

    internal override bool Has(string kind) => kind is "firework" or "sparkler";
    internal override bool Several => true;
    internal override Vector3 Beside(Vector3 spot, Quaternion turn) => Games.Fire.FireSpot(spot, turn);
    internal override void PutUp(RpItem item) => Games.Fire.FirePutUp(item);
    internal override void Menu(RpItem item, nint me) => Games.Fire.FireMenu(item, me);
    internal override string PutUpSays(string type) => "Shift + drag moves it, click it to light it. Right-click for its colours and more.";
    internal override (string[] Poses, string[] Tips, string[] Dyes, (string Name, string Dyes)[] Sets)? Words(string type) => Fireworks.FireWords(type);
    /// <summary>One that's going off stays where it is.</summary>
    internal override bool Played(RpItem item) => item.P is { Rig.Kind: "firework", Lit: true } && props.Scene?.FireOver(item.P) != true;
    internal override string Says(RpItem item) => Games.Fire.FireSaying(item.P);
    internal override string SaysMore(RpItem item) => item.P.Fire.More();
    internal override void Hears(RpItem item, string said) { var both = said.Split('|'); if(FireSet.Read(both[0]) is { } fire) Games.Fire.FireHeard(item, both.Length > 1 ? fire.With(both[1]) : fire, both[0].Split(':') is { Length: 7 } words ? words[6] : string.Empty); }
    internal override void Again(RpItem item) => Games.Fire.FireAgain(item);
    internal override (string Name, Action Does)? First(RpItem item, int free) => item.P.Rig.Kind == "firework" ? Games.Fire.FireFirst(item, free) : null;
    internal override float Comes => 2.4f;
    internal override void Hues(RpItem item) { if(item.P.Rig.Kind == "sparkler") Games.Fire.RpSparkHues(item.P); }
    internal override bool Holds(nint who, int side) => Games.Fire.FireRests(who, side) != null;
    internal override bool Aim(nint who, int side, in RpArmView arm, out LaidHand? to) { to = Games.Fire.FireRests(who, side) is { } on ? Games.Cards.Bodies.CardAim(who, side, arm, on) : null; return true; }
}
