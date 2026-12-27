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

/// <summary>A game: what it's played at, and the rest of the plugin under the names it's had from the start - the games' files are the same as in the builds before
/// the refactor, and what's mended in one goes into the other.</summary>
internal abstract class Game(GameParts parts) : TableGame {
    protected readonly GameParts its = parts;
    /// <summary>The other games there are.</summary>
    internal GameHub Games { get; set; } = null!;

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
    protected static (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward)? LeanArm(nint who, int side, PropHands.RpArm arm) => LeanPoses.LeanArm(who, side, arm.View);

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
    internal static string PoolKey(RpItem item) => item.Key.Length > 0 ? item.Key : "#" + item.P.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>All of them, for one another, and what they have in common: their menus (GameMenus.cs), the window they're started from (GamesWindow.cs), the game's
/// own bars out of the way (GameScreen.cs), sat still at a table (GamesHold.cs).</summary>
internal sealed partial class GameHub {
    private readonly GameParts its;
    internal PoolTables Pool { get; }
    internal CardTables Cards { get; }
    internal BoardTables Boards { get; }
    internal Races Races { get; }
    internal Fireworks Fire { get; }

    internal GameHub(GameParts parts) {
        its = parts;
        (Pool, Cards, Boards, Races, Fire) = (new(parts), new(parts), new(parts), new(parts), new(parts));
        foreach(var game in new Game[] { Pool, Cards, Boards, Races, Fire }) game.Games = this;
    }

    private Settings config => its.Config;
    private void Save() => its.Save();
    private Phone phone => its.Phone;
    private Props props => its.Props;
}
