using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>What the games ask of the rest of the plugin.</summary>
internal sealed record GameParts(Settings Config, Action Save, Props Props, PropPack Pack, PropModels Models, PropDoings Doings, PropWaits Waits, PropOwners Owners, PropKeys Keys, PlacedProps Placed,
    PropHandles Handles, PropSharing Sharing, PropHands Hands, PropFaces Faces, PropEffects Effects, LooseModels Loose, Grips Grips, BallGame Balls, Pairs Pairs, PairRoster Roster, PairSounds PairSounds, ServerLink Server,
    Sounds Sounds, SoundEngine Engine, Phone Phone, PhoneCamera Camera, PhoneFlipCamera Eye, Walker Walker, StandingBody Standing, LeanView View, Tipsiness Tipsy, Crouching Crouching, KissBones KissBones, Scene Scene,
    Leashes Leashes, Fight Fight, LedAnimation Timelines, Overlay Overlay, GhostPicture Ghosts, QuickBar QuickBar, Keys Pressed);

/// <summary>A game: what it's played at, and the rest of the plugin under short names.</summary>
internal abstract class Game(GameParts parts, GameHub games) {
    protected GameParts its { get; } = parts;
    /// <summary>The other games there are.</summary>
    internal GameHub Games { get; } = games;

    protected Settings config => its.Config;
    protected void Save() => its.Save();
    protected Props props => its.Props;
    protected Pairs pairs => its.Pairs;
    protected Phone phone => its.Phone;
    protected Tipsiness tipsy => its.Tipsy;
    protected string IdentOf(nint who) => pairs.IdentOf(who);

    // ---- the props
    /// <summary>What's to be told you, where the props say such things.</summary>
    protected string rpSaid { set => its.Doings.Say(value); }
    protected bool RpAdopt(RpItem item) => its.Owners.RpAdopt(item);
    protected bool RpTrack(nint who) => its.Hands.RpTrack(who);
    protected string RpFirstName(nint who) => its.Sharing.RpFirstName(who);
    protected RpItem? RpHas(nint who, int side) => props.Has(who, side);
    /// <summary>What's in its menu, as for everything that's put up.</summary>
    protected void RpStandMenu(RpItem item, nint me) => its.Balls.RpStandMenu(item, me);
    /// <summary>One's being moved about, or looked for where it's to go: nothing else is clicked.</summary>
    protected bool RpMoving => its.Placed.IsPlacing || its.Placed.IsSliding;
    /// <summary>What's kept of a chair, of what's under a cloth: how the hand's round it.</summary>
    protected RpGripped RpGripFor(in RpHow how, RpHandForm hand, float palm, float size, float spot) => its.Grips.For(how, hand, palm, size, spot);
    protected static (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward)? LeanArm(nint who, int side, in RpArmView arm) => LeanPoses.LeanArm(who, side, arm);

    // ---- the body
    protected const float LeanStepMost = 1.05f;            // (metres, of a body that size: further off than that they walk)
    protected static bool OutNow => PassedOut.Me;
    protected void RpLookTo(nint who, Vector3 at, float seconds) => its.Faces.Heads.LookAt(who, at, seconds);

    // ---- the camera, the walking
    protected float cameraTurnSign => its.Camera.TurnSign;
    protected bool walkHook => its.Walker.IsOn;
    protected bool typingNow => its.Pressed.Typing;
    protected int CapturingKey => its.Pressed.Capturing;

    // ---- the sounds, the smoke
    protected void PlaySound(string name, Vector3 at, float volume, float far = 0, nint source = 0) => its.Sounds.Play(name, at, volume, far: far, source: source);
    protected float rpSmokeTime => its.Effects.Time;
    protected static readonly Random rpAir = new();
    protected static float Air(float from, float to) => from + (to - from) * rpAir.NextSingle();

    /// <summary>What it's called everywhere: one that's nobody else's to know has a number of its own.</summary>
    /// <summary>A small message that isn't to wait for the next state (only while the server passes them on: Quicker). to: as WhoeverIsAbout has it.</summary>
    protected void Quickly(string to, string what) => its.Server.Send("{\"t\":\"quick\",\"to\":[" + to + "],\"d\":\"" + what + "\"}");
    /// <summary>The pairs that are here, for Quickly. only: those of them it's for.</summary>
    protected string WhoeverIsAbout(Func<RemotePlayer, bool>? only = null) {
        var t = new System.Text.StringBuilder(); var n = 0;
        foreach(var (uid, r) in pairs.ByCode) if(r.Owner != 0 && n < 40 && (only == null || only(r))) t.Append(n++ > 0 ? ",\"" : "\"").Append(uid).Append('"');
        return t.ToString();
    }
    internal static string PoolKey(RpItem item) => item.Key.Length > 0 ? item.Key : "#" + item.P.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Whose keys those are (GamePanels.AllControls), by what it's played on.</summary>
    internal static string KeysOf(Prop p) => p.Rig.Kind switch { "race" => "racehelp", "pool" => "poolhelp", "hoop" => "ballhelp", "dartboard" => "darthelp", "board" => p.Pose == 1 ? "checkershelp" : "chesshelp", _ => CardTables.CardKindOf(p) switch { CardKind.Roulette => "roulettehelp", CardKind.Blackjack => "blackjackhelp", _ => "pokerhelp" } };
}
