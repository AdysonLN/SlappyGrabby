using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Components;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.Havok.Animation.Rig;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace GrabbySlappy;

// The Toybox (DPS): toys of the plugin's own (LeashFiles/m8146b0001_toy1..6.mdl - ToyModels/build_toys.py), held in your
// left or right hand, each in two colours of your own and a size. The hand holding one is moved as a hand sign is (its
// handles while the Toybox is open: drag, turn, the wheel; the elbow swung) - held in the handjob grip (Hands.cs), the
// one-sided ones by the base. Out of a spot the toys are silicone: they sag and wobble with the hand (a spring toward
// their shape, stiffer near the hand). Motion (its button, or its key - pressed on and off, or held): the toy goes for the
// nearest spot to its tip from whichever way you hold it - yours, a pair's who allows DPS with you, an NPC's or an actor's -
// the hand taking it in and out and the shaft bent into the spot as a body's is (Dps.cs). The sleeve goes over the
// nearest shaft instead, stretched round it and down it till the tip comes out the far end; the wand presses its buzzing
// head on a spot. Pairs are sent the toy, the hand's edit and the spot it's in; each screen moves it.
public sealed partial class Plugin {
    internal enum ToyForm { Single, Double, Sleeve, Wand }

    /// <summary>A toy as its model has it (toy-model metres, along +Z). Tip: one-sided - its tip's z; double - each end's;
    /// sleeve - its length. Joints: along it (double: each way). HandAt: where the hand's little-finger edge holds a
    /// one-sided one (the double and the sleeve are held in the middle). Radius: as thick as it is in the hand (the grip
    /// opens round it; the spots open round it). Flop: how much it sags. RigidTo: hard up to there (the wand's handle).
    /// Curl: bent as it rests (radians, end to end). HeadAt / HeadRadius: the wand's head.</summary>
    internal sealed record ToyDef(string Type, string Name, string Blurb, ToyForm Form, float Tip, int Joints, float HandAt, float Radius,
        float Flop, float RigidTo, float Curl, float HeadAt, float HeadRadius, Vector3 Color, Vector3 Accent, string AccentName, float Size,
        float Thick = 1f, float Cup = 0f, float Bottom = 0f, bool Clear = false);
    // (Thick: its thickness at 1x. Cup: held by its base, cupped - the base's radius. Bottom: how far its base sits below z 0. Clear: can be see-through)

    internal static readonly ToyDef[] Toys = {
        new("toy1", "Dildo", "one-sided", ToyForm.Single, 0.200f, 15, 0.005f, 0.0185f, 1f, 0f, 0f, 0f, 0f,
            new(1f, 0.30f, 0.62f), new(1f, 0.30f, 0.62f), "Base", 1f, Cup: 0.030f, Bottom: 0.018f, Clear: true),
        new("toy2", "Double", "double-sided", ToyForm.Double, 0.180f, 7, 0f, 0.0175f, 1f, 0f, 0f, 0f, 0f,
            new(0.62f, 0.45f, 0.95f), new(0.62f, 0.45f, 0.95f), "Heads", 1f, Clear: true),
        new("toy3", "Tentacle", "one-sided, suckers", ToyForm.Single, 0.300f, 15, 0.005f, 0.026f, 1.6f, 0f, 0.75f, 0f, 0f,
            new(0.10f, 0.72f, 0.58f), new(0.80f, 0.95f, 0.35f), "Suckers", 1f, Cup: 0.040f, Bottom: 0.022f),
        new("toy4", "Flared", "one-sided, sheath", ToyForm.Single, 0.270f, 15, 0.02f, 0.024f, 0.8f, 0f, 0f, 0f, 0f,
            new(0.70f, 0.22f, 0.25f), new(0.06f, 0.06f, 0.07f), "Sheath", 1f, Cup: 0.036f),
        new("toy5", "Sleeve", "goes over a shaft", ToyForm.Sleeve, 0.130f, 15, 0f, 0.032f, 0f, 0f, 0f, 0f, 0f,
            new(0.55f, 0.78f, 0.98f), new(1f, 0.55f, 0.72f), "Inside", 1f, Thick: 0.65f, Clear: true),
        new("toy6", "Hitachi Wand", "vibrates", ToyForm.Wand, 0.277f, 15, 0.05f, 0.016f, 0f, 0.277f, 0f, 0.253f, 0.0226f,
            new(0.86f, 0.60f, 0.53f), new(0.95f, 0.76f, 0.74f), "Head", 1f),
    };
    internal static int ToyKinds => Toys.Length;
    internal static readonly string[] ToyTypes = Array.ConvertAll(Toys, t => t.Type);
    internal static readonly string[] ToyHandNames = { "Left hand", "Right hand" };
    private static readonly nint[] ToyHandSlots = { 56, 57 };   // (the stand-ins: the left hand's, the right hand's)
    internal static bool ToyHandSlot(nint leashed) => leashed == 56 || leashed == 57;

    internal const int ToySpotShaft = 9;                 // (a spot that's a shaft - the sleeve's)
    internal const int ToySpotBreasts = 10;              // (the wand on breasts - taking it: moans and the face, as any toy)
    private const float ToyNear = 0.45f, ToyLetGo = 0.9f;   // (a spot this near the tip: gone for; this far: let go of)
    private const float SleeveInner = 0.0132f;   // (its tightest: the ribs and the openings)           // (the sleeve's channel, its ribs in: toy-model metres)
    private const float WandNeck = 0.216f;               // (the wand: past here it buzzes)
    private const float ToyFreeArch = 2f;                // (Arch as sent: the toy goes just as the hand has it - an older plugin takes it for its most)
    private const float ToyRound = 105f * MathF.PI / 180f;   // (the hand comes at a spot from this far off its way in at most)
    private const float ToyShared = 45f * MathF.PI / 180f;   // (...further off than this the hand's turned out some)
    private const float ToyTurned = 85f * MathF.PI / 180f;   // (...and is turned this far off the way to it at most: past that the toy'd loop)
    private const float ToyCatch = 0.05f, ToyDrop = 0.07f;   // (by hand: the toy this near an opening goes in; pulled out this far past its tip it's free)
    private const float ToyArcMost = 110f * MathF.PI / 180f;   // (into a spot: curved at most this much (Arch 1), from the way it's held to the way in)
    private const float ToyApproachMost = 75f * MathF.PI / 180f;   // (the hand comes at a spot from in front of it - at most this far round)
    private const float ToyLeaveMost = 80f * MathF.PI / 180f;      // (the toy leaves the hand at most this far off the way to the spot)

    /// <summary>A way turned toward another till it's no more than this far off it (radians).</summary>
    internal static Vector3 TurnWithin(Vector3 way, Vector3 toward, float most) {
        var off = MathF.Acos(Math.Clamp(Vector3.Dot(way, toward), -1f, 1f));
        if(off <= most) return way;
        if(most < 1e-3f) return toward;
        var round = Vector3.Cross(toward, way);
        if(round.LengthSquared() < 1e-8f) round = Vector3.Cross(toward, MathF.Abs(toward.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        return SafeNormal(Vector3.Transform(toward, Quaternion.CreateFromAxisAngle(Vector3.Normalize(round), most)), toward);
    }

    /// <summary>How far a curve's end runs on its own way before it turns to the other, of the straight line between them: more
    /// the further off that it points, so it bends round (a circle's arc) and not all in one place.</summary>
    internal static float ToyRounding(Vector3 way, Vector3 apart) =>
        Math.Clamp(0.6667f / (1f + Math.Clamp(Vector3.Dot(way, apart), -0.6f, 1f)), 0.4f, 0.85f);

    /// <summary>The curve into a spot (as ArcToyInto makes it, unbowed): how long it is against the straight line between
    /// its ends - leaving along one way, arriving along another, its ends that way apart.</summary>
    internal static float ToyCurveRatio(Vector3 leave, Vector3 arrive, Vector3 apart) {
        Vector3 p1 = leave * ToyRounding(leave, apart), p2 = apart - arrive * ToyRounding(arrive, apart), was = Vector3.Zero;
        var length = 0f;
        for(var k = 1; k <= 24; k++) {
            float t = k / 24f, u = 1 - t;
            var at = p1 * (3 * u * u * t) + p2 * (3 * u * t * t) + apart * (t * t * t);
            length += Vector3.Distance(at, was);
            was = at;
        }
        return MathF.Max(length, 1f);
    }

    /// <summary>One hand's toy: yours as set, a pair's as sent.</summary>
    internal sealed class ToyHeld {
        public int Kind, Side;
        public Vector3 Color, Accent;
        public float Length = 1f, Width = 1f, Vibe, Flop = 1f;
        public SignEditData Edit = SignEditData.None;
        public bool Motion;
        public float Speed = 45f, DepthMin = 0.15f, DepthMax = 0.75f, Clear, Arch = 0.7f;
        public int Pattern;
        public nint Target;          // (a pair's: the one their toy's going into, if this screen lets it - resolved on the UI side)
        public int Spot = -1, End = 1;
        public bool Fixed;           // (...or a spot this screen can't name - an NPC's: where it is, as sent)
        public Vector3 FixedAt, FixedWay;
        public nint[]? WandOn;       // (a pair's wand: who may feel it here - yours goes by the spots yours may go for)
        /// <summary>The same, just held: not going in and out, not buzzing, at nobody.</summary>
        public ToyHeld PutAway() { var left = (ToyHeld)MemberwiseClone(); (left.Motion, left.Vibe, left.Target, left.Fixed, left.WandOn) = (false, 0, 0, false, null); return left; }
    }

    /// <summary>(The bone update) one hand's toy as it goes.</summary>
    internal sealed class ToyboxRun {
        public double Phase, LastAt;
        public float Weight;                   // (into the motion: 0 held where set, 1 going)
        public nint Target; public int Spot = -1, End = 1;
        public bool Fixed; public Vector3 FixedAt, FixedWay;
        public ArmJoints Joints;               // (the arm as posed: for the elbow's handle)
        public Vector3 GizmoAt; public Quaternion GizmoHeading = Quaternion.Identity; public float GizmoLength; public int GizmoFrame = -100;
        public readonly PutArm Put = new();
        public readonly PlacedHand Placed = new();   // (the arm that goes with the hand - HandPlaceArm.cs)
        public readonly ArmRise Rise = new();  // (up with it, and down again: ArmLife.cs)
        public readonly HandLife Life = new();
        public (Vector3 Wrist, Quaternion Hand) From; public float Over = 1;   // (in the place of a prop: over from where that had the hand - the chest's frame, arm lengths)
        public ToyHeld? Last; public bool Mine, Leaving;   // (put away: on its way down with the hand)
        public bool Engaged; public float HandIn;   // (at an opening - its tip caught, or further in: how much it's bent to go there)
        public Vector3 GripOwn, AimOwn; public bool WantKnown;   // (where the motion last had the hand, the chest's frame: eased back from as it stops)
        public Vector3 GripHeld, GripNow, Approach; public float DepthSpan;   // (for the handle: the grip as put and as the motion has it, the way in from there, how long the whole depth is - model space)
        public int Kind = -1;
        public Vector3[]? TipAt, TipSpeed, TipWas;   // (each free end: where it's swung to, how fast, where it'd be if hard last frame)
        public bool Pressing; public Vector3 PressWay;
        public float[]? Curl;                  // (each finger's curl round it)
        public bool HandKnown; public Vector3 HandAt, HandAxis, HandUp; public float HalfHand;   // (the toy in the hand as posed - model space)
        public bool AtBase, WasAtBase;         // (the sleeve: down at the shaft's base)
        public float ClimaxHold;               // (the one it's in coming: how much it's held deep)
        public float WantInside = float.NaN;   // (into a spot: how far in it's meant to be now - world metres)   // (the wand: on a spot now, and which way)
        public float[]? Expand;
        public List<Vector3>? Shaft; public float ShaftRadius, SleeveAt = float.NaN;   // (the sleeve: the shaft it's on, how far up it its opening is)
    }

    // (yours: which toy in each hand - -1 none; this session's)
    internal readonly int[] toyInHand = { -1, -1 };
    internal int toyPicked;                          // (the Toybox: the toy whose colours and size are shown)
    private bool toyMotionLatched, toyMotionKeyWas;
    internal bool ToyMotionOn => HoldingToys && (toyMotionLatched || (!config.ToyMotionToggle && config.ToyMotionKey != 0 && ComboDown(config.ToyMotionKey)));
    private (Vector3 Color, Vector3 Accent, float Clear)[] toyShown = Array.Empty<(Vector3, Vector3, float)>();   // (the colours each toy's made in: picked ones once they've settled)
    private double[] toyLookChangedAt = Array.Empty<double>();

    // (UI -> bone update, every frame: who holds what, and the spots yours may go for)
    private volatile (nint Actor, bool Mine, ToyHeld Toy)[] toyboxNow = Array.Empty<(nint, bool, ToyHeld)>();
    private volatile (nint Actor, int Spot)[] toyTargetsNow = Array.Empty<(nint, int)>();
    // (bone update -> UI: the spot each of your hands' toys went for)
    private readonly (nint Actor, int Spot, int End, Vector3 At, Vector3 Way)[] myToyPick = new (nint, int, int, Vector3, Vector3)[2];
    private readonly Dictionary<(nint Actor, int Side), ToyboxRun> toyboxRuns = ByAddress.Map<(nint Actor, int Side), ToyboxRun>(k => k.Actor);
    private volatile nint[] toyboxStandIns = Array.Empty<nint>();
    // (bone update -> UI: who's taking a toy now, and where - their moans, their face)
    private readonly Dictionary<(nint Actor, int Spot), double> toyTakenSeen = ByAddress.Map<(nint Actor, int Spot), double>(k => k.Actor);
    private volatile (nint Actor, int Spot)[] toyTakenNow = Array.Empty<(nint, int)>();
    private readonly Random toyboxRandom = new();

    /// <summary>A stand-in that's a toy with no one behind it - the test toy, a Toybox toy: no moans of its own, never counted.</summary>
    private bool ToyStandInActor(nint from) => from != 0 && (from == testToy.Actor || Array.IndexOf(toyboxStandIns, from) >= 0);

    /// <summary>Who's taking a Toybox toy now, and in what (0..2 a spot, ToySpotShaft their shaft).</summary>
    internal (nint Actor, int Spot)[] ToyboxTaken() => toyTakenNow;

    internal static string ToyEditKey(int kind, int side) => $"{kind}:{side}";

    private SignEditData MyToyEdit(int kind, int side) =>
        config.ToyEdits != null && config.ToyEdits.TryGetValue(ToyEditKey(kind, side), out var e) && SignEditRead(e) is { } read ? read :
        Toys[kind].Cup <= 0 ? SignEditData.None : side == 0 ? ToyCupHeld : ToyCupHeld.Mirrored;

    // (one cupped by its base, till you've moved it: leaned in over the belly, the fingers straight on - no wrist turns the palm up far enough
    // for it upright. The left hand's; an edit like any, so a pair's plugin has it the same)
    private static readonly SignEditData ToyCupHeld = new(Vector3.Zero, Quaternion.Normalize(RpFrame(new Vector3(0, -.3f, 1), Vector3.Normalize(new Vector3(-.6f, .65f, .76f))) *
        Quaternion.Inverse(RpFrame(new Vector3(-.4f, -.3f, 1), Vector3.Normalize(new Vector3(0, .65f, .76f))))), Vector3.Zero);

    private void SetMyToyEdit(int kind, int side, SignEditData edit) {
        if(SignEditClamp(edit) is not { } e) return;
        config.ToyEdits ??= new();
        config.ToyEdits[ToyEditKey(kind, side)] = SignEditKept(e);
        toyEditDirty = true;
    }
    private bool toyEditDirty;

    internal static T[] ToyArray<T>(T[]? had, Func<int, T> made) {
        var all = new T[ToyKinds];
        for(var k = 0; k < all.Length; k++) all[k] = had != null && k < had.Length ? had[k] : made(k);
        return all;
    }

    internal Vector3 ToyColor(int kind) => config.ToyColors is { } c && kind < c.Length ? Vector3.Clamp(c[kind], Vector3.Zero, Vector3.One) : Toys[kind].Color;
    internal Vector3 ToyAccent(int kind) => config.ToyAccents is { } c && kind < c.Length ? Vector3.Clamp(c[kind], Vector3.Zero, Vector3.One) : Toys[kind].Accent;
    internal static float ToyScaleOf(float[]? set, float[]? old, int kind) =>
        set is { } s && kind < s.Length && float.IsFinite(s[kind]) ? Math.Clamp(s[kind], 0.5f, 4f) :
        old is { } o && kind < o.Length && float.IsFinite(o[kind]) ? Math.Clamp(o[kind], 0.5f, 4f) : Toys[kind].Size;
    internal float ToyLength(int kind) => ToyScaleOf(config.ToyLengths, config.ToySizes, kind);
    internal float ToyWidth(int kind) => ToyScaleOf(config.ToyWidths, config.ToySizes, kind);
    internal float ToyClear(int kind) => 0f;   // (all solid for now)

    /// <summary>Off the Toybox's list for now: the double and the sleeve (still listed while one's held).</summary>
    internal static bool ToyHidden(int kind) => Toys[kind].Form is ToyForm.Double or ToyForm.Sleeve;
    private const float ToyFlop = 2f;   // (how floppy they all are - no setting)

    internal void SetToyColor(int kind, Vector3 color, bool accent) {
        if(accent) { config.ToyAccents = ToyArray(config.ToyAccents, k => Toys[k].Accent); config.ToyAccents[kind] = Vector3.Clamp(color, Vector3.Zero, Vector3.One); }
        else { config.ToyColors = ToyArray(config.ToyColors, k => Toys[k].Color); config.ToyColors[kind] = Vector3.Clamp(color, Vector3.Zero, Vector3.One); }
        if(kind < toyLookChangedAt.Length) toyLookChangedAt[kind] = clock.Elapsed.TotalSeconds;
    }

    internal void SetToyScale(int kind, float value, bool width) {
        if(width) { config.ToyWidths = ToyArray(config.ToyWidths, ToyWidth); config.ToyWidths[kind] = Math.Clamp(value, 0.5f, 4f); }
        else { config.ToyLengths = ToyArray(config.ToyLengths, ToyLength); config.ToyLengths[kind] = Math.Clamp(value, 0.5f, 4f); }
    }

    /// <summary>A toy into one hand, or out of it if it's there (-1: out of both) - both hands may hold the same one.</summary>
    internal void HoldToy(int kind, int side) {
        if(side is < 0 or > 1) { for(var s = 0; s < 2; s++) if(toyInHand[s] == kind) toyInHand[s] = -1; return; }
        if(toyInHand[side] == kind) { toyInHand[side] = -1; return; }
        ResetToyHand(kind, side);
        if(SelfActor() is { } me && props.Held(me.Address, side) is { } prop) props.Remove(prop.P.Id);   // (one thing in a hand)
        toyInHand[side] = kind;
    }

    internal bool HoldingToys => toyInHand[0] >= 0 || toyInHand[1] >= 0;

    internal void ToggleToyMotion() => toyMotionLatched = !toyMotionLatched;

    /// <summary>(The plugin turned off) your toys put away: not back in your hands, or going, once it's on again.</summary>
    private void PutToysAway() {
        toyInHand[0] = toyInHand[1] = -1;
        toyMotionLatched = false;
        toyAsking = toyAskSent = string.Empty;
        toyOnce.Clear();
        toyboxNow = Array.Empty<(nint, bool, ToyHeld)>();
        toyTargetsNow = Array.Empty<(nint, int)>();
        toyTakenNow = Array.Empty<(nint, int)>();
    }

    /// <summary>A pair's toy going in you (as they say).</summary>
    internal static bool ToyInMe(RemotePlayer remote, string mine) =>
        mine.Length > 0 && Array.Exists(remote.Toys.Toybox, t => t != null && t.TargetIdent == mine);

    /// <summary>A toy's look: its type, its second colour as the "skin" (t + hex - LeashSkins.cs), its colour as the handle's.</summary>
    internal static string ToyLook(int kind, Vector3 color, Vector3 accent, float clear) {
        int R(float v) => (int)MathF.Round(Math.Clamp(v, 0, 1) * 255);
        var solid = ToySolid(Toys[kind].Clear ? clear : 0f);
        return LookKey(ToyTypes[kind], $"t{R(accent.X):x2}{R(accent.Y):x2}{R(accent.Z):x2}" + (solid < 255 ? $"g{solid:x2}" : string.Empty), color);
    }

    /// <summary>How solid a see-through toy is drawn (255: not see-through) - in steps of 5%.</summary>
    internal static byte ToySolid(float clear) => (byte)Math.Clamp((int)MathF.Round((1f - MathF.Round(Math.Clamp(clear, 0f, 0.85f) * 20f) / 20f) * 255f), 0, 255);

    /// <summary>A toy look's second colour (sRGB) - null if it isn't one.</summary>
    internal static Vector3? ToyAccentOf(string skin) {
        if(skin.Length is not (7 or 10) || skin[0] != 't' || !uint.TryParse(skin[1..7], System.Globalization.NumberStyles.HexNumber, null, out var rgb)) return null;
        return new Vector3((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF) / 255f;
    }

    /// <summary>A see-through toy look's solidness - null: solid.</summary>
    internal static byte? ToySolidOf(string skin) =>
        skin.Length == 10 && skin[0] == 't' && skin[7] == 'g' && byte.TryParse(skin[8..], System.Globalization.NumberStyles.HexNumber, null, out var a) && a < 255 ? a : null;

    // ---------------------------------------------------------------- UI side, every frame

    private unsafe void UpdateToybox() {
        var me = SelfActor();
        var on = config.Enabled && config.DpsOn && me != null && !SelfLalafell;
        if(!on && HoldingToys) toyInHand[0] = toyInHand[1] = -1;
        // (the Motion key: pressed - on, again - off; held - on while it's down)
        var down = config.ToyMotionKey != 0 && ComboDown(config.ToyMotionKey);
        if(config.ToyMotionToggle && down && !toyMotionKeyWas && HoldingToys) toyMotionLatched = !toyMotionLatched;
        toyMotionKeyWas = down;
        if(!HoldingToys) toyMotionLatched = false;
        var now = clock.Elapsed.TotalSeconds;
        // (colours picked: the toy made in them once they've stayed a moment - not a new look every frame of a drag)
        if(toyShown.Length != ToyKinds) {
            toyShown = new (Vector3, Vector3, float)[ToyKinds];
            for(var k = 0; k < ToyKinds; k++) toyShown[k] = (ToyColor(k), ToyAccent(k), ToyClear(k));
            toyLookChangedAt = new double[ToyKinds];
        }
        for(var k = 0; k < ToyKinds; k++) {
            var want = (ToyColor(k), ToyAccent(k), ToyClear(k));
            if(toyShown[k] != want && now - toyLookChangedAt[k] > 0.35) toyShown[k] = want;
        }
        if(toyEditDirty && toyGizmoDrag < 0 && elbowDrag == null) { toyEditDirty = false; Save(); }
        using var lent1 = Spare.List(out List<(nint, bool, ToyHeld)> list);
        if(on) {
            var motion = ToyMotionOn;
            for(var side = 0; side < 2; side++) {
                var kind = toyInHand[side];
                if(kind < 0 || kind >= ToyKinds) continue;
                list.Add((me!.Address, true, new ToyHeld {
                    Kind = kind, Side = side, Color = toyShown[kind].Color, Accent = toyShown[kind].Accent, Clear = toyShown[kind].Clear, Arch = ToyFreeArch, Pattern = Toys[kind].Form == ToyForm.Wand ? 0 : Math.Clamp(config.ToyPattern, 0, ToyPatternNames.Length - 1), Length = ToyLength(kind), Width = ToyWidth(kind), Edit = MyToyEdit(kind, side),
                    Motion = motion, Speed = Math.Clamp(config.ToySpeed, 5f, 150f), DepthMin = Math.Clamp(config.ToyDepthMin, 0f, 1f), DepthMax = Math.Clamp(config.ToyDepth, 0.05f, 1f),
                    Vibe = Toys[kind].Form == ToyForm.Wand ? Math.Clamp(config.ToyVibe, 0f, 2f) : 0f, Flop = ToyFlop,
                }));
            }
        }
        // (the NPCs and actors about - near you: yours may go for them; near a pair: their wand's felt by them here too)
        using var lent2 = Spare.List(out List<(nint Address, Vector3 At)> npcs);
        var anyToys = HoldingToys;
        foreach(var remote in remotes.Values) if(remote.Toys.Toybox[0] != null || remote.Toys.Toybox[1] != null) anyToys = true;
        if(config.Enabled && config.DpsOn && me != null && anyToys)
            foreach(var obj in Objects) {
                if(obj is not Dalamud.Game.ClientState.Objects.Types.ICharacter || obj.Address == me.Address || RemoteFor(obj.Address) != null) continue;
                var local = LocalOne(obj.Address);
                var kind = obj.ObjectKind;
                // (other players: pairs only - but in GPose everyone there's a posed copy)
                if(!local && !(kind is ObjectKind.EventNpc or ObjectKind.BattleNpc) && !(kind == ObjectKind.Pc && Client.IsGPosing)) continue;
                if(Vector3.Distance(obj.Position, me.Position) > 8f || DrawnLalafell(obj.Address) || ToyStandInActor(obj.Address)) continue;
                var character = (CharacterStruct*)obj.Address;
                if(character->ModelContainer.ModelCharaId != 0 || character->GameObject.DrawObject == null) continue;   // (a drawn human)
                npcs.Add((obj.Address, obj.Position));
            }
        // (pairs': theirs as sent - the spot it's going into only if this screen lets it)
        if(config.Enabled)
            foreach(var remote in remotes.Values) {
                if(remote.Owner == 0 || !ObjectAlive(remote.Owner) || DrawnLalafell(remote.Owner) || PassedOut.Is(remote.Owner)) continue;
                foreach(var sent in remote.Toys.Toybox) {
                    if(sent == null || sent.Kind < 0 || sent.Kind >= ToyKinds) continue;
                    var glide = remote.Toys.ToyGlides[sent.Side].Now(sent, sent.Kind, new(sent.Edit.Move, sent.Edit.Turn, sent.Edit.Elbow, sent.Length, sent.Width, sent.Speed, sent.DepthMin, sent.DepthMax,
                        sent.Arch, sent.Vibe, sent.Fixed, sent.FixedAt, sent.FixedWay, sent.Edit.Swing), now);
                    var toy = new ToyHeld { Kind = sent.Kind, Side = sent.Side, Color = sent.Color, Accent = sent.Accent, Clear = 0f, Arch = glide.Arch, Pattern = sent.Pattern, Length = glide.Length, Width = glide.Width, Edit = new(glide.Move, glide.Turn, sent.Edit.Swing != 0 ? Vector3.Zero : glide.Elbow, glide.Swing),
                        Motion = sent.Motion, Speed = glide.Speed, DepthMin = glide.DepthMin, DepthMax = glide.DepthMax, Spot = sent.Spot, End = sent.End, Vibe = glide.Vibe, Flop = sent.Flop };
                    if(sent.TargetIdent.Length > 0 && sent.Spot is >= 0 and <= 2 or ToySpotShaft) {
                        var target = ToyTargetFor(sent.TargetIdent);
                        if(target != 0 && !DrawnLalafell(target) && ToyTargetAllowed(remote, target)) toy.Target = target;
                    } else if(sent.Fixed && sent.Spot is >= 0 and <= 2) {
                        toy.Fixed = true; toy.FixedAt = glide.FixedAt; toy.FixedWay = glide.FixedWay;
                    }
                    // (a pair's wand: felt here by whoever it's allowed on - as on their screen: themselves, you if you've let
                    // them, the pairs who've let them, the NPCs and actors near them)
                    if(Toys[sent.Kind].Form == ToyForm.Wand && Root(remote.Owner, out var holderAt, out _, out _)) {
                        using var lentFeelers = Spare.List(out List<nint> feelers);
                        feelers.Add(remote.Owner);
                        if(me != null && !SelfLalafell && ToyOkFrom(remote)) feelers.Add(me.Address);
                        foreach(var other in remotes.Values)
                            if(other != remote && other.Owner != 0 && ObjectAlive(other.Owner) && !DrawnLalafell(other.Owner) && ToyTargetAllowed(remote, other.Owner)) feelers.Add(other.Owner);
                        foreach(var (npc, npcAt) in npcs) if(Vector3.Distance(npcAt, holderAt) <= 4f) feelers.Add(npc);
                        toy.WandOn = feelers.ToArray();
                    }
                    list.Add((remote.Owner, false, toy));
                }
            }
        toyboxNow = list.Count == 0 ? Array.Empty<(nint, bool, ToyHeld)>() : list.ToArray();
        // (the spots yours may go for: your own, pairs' who allow DPS with you, NPCs' and actors' about)
        using var lent3 = Spare.List(out List<(nint, int)> targets);
        if(on && HoldingToys) {
            AddToyTargets(targets, me!.Address);
            var mine = MyIdent();
            foreach(var remote in remotes.Values) {
                if(remote.Owner == 0 || !ObjectAlive(remote.Owner) || DrawnLalafell(remote.Owner) || PassedOut.Is(remote.Owner)) continue;
                if(remote.Toys.ToyboxOk.Contains(mine) || remote.Dps.Accepts.Contains(mine) || scene.Dps.Between(me.Address, remote.Owner)) AddToyTargets(targets, remote.Owner);
            }
            foreach(var (npc, npcAt) in npcs) if(Vector3.Distance(npcAt, me.Position) <= 4f) AddToyTargets(targets, npc);
        }
        toyTargetsNow = Spare.Same(toyTargetsNow, targets);
        ToyAsks(me, on);
    }

    // ---- asking: Motion on near a pair who hasn't let your toys on them - they're asked, as for any DPS (your target if
    // it's one of them, else the nearest). Asked: yes once (while you hold one), always (their DPS allowed), or no.

    private string toyAskSent = string.Empty;   // (yours: who you're asking - an ident)
    private string toyAsking = string.Empty;    // (who's asking you - a uid)
    private readonly HashSet<string> toyOnce = new();   // (said yes once: while they hold one)

    /// <summary>A pair who may use their toys on you: allowed DPS with you, or said yes to once.</summary>
    private bool ToyOkFrom(RemotePlayer remote) =>
        DpsOkFrom(remote) || (!PassedOut.Me && toyOnce.Contains(remote.Uid) && !(dpsDenied.TryGetValue(remote.Uid, out var until) && until > DateTime.UtcNow));

    private void ToyAsks(Dalamud.Game.ClientState.Objects.Types.IGameObject? me, bool on) {
        // (yours: Motion on near a pair who hasn't let you)
        var ask = string.Empty;
        if(on && me != null && HoldingToys && ToyMotionOn) {
            var mine = MyIdent();
            var targeted = Targets.Target?.Address ?? 0;
            var best = 2.5f;
            foreach(var remote in remotes.Values) {
                if(remote.Owner == 0 || !ObjectAlive(remote.Owner) || DrawnLalafell(remote.Owner) || !Root(remote.Owner, out var theirs, out _, out _)) continue;
                if(remote.Toys.ToyboxOk.Contains(mine) || remote.Dps.Accepts.Contains(mine) || scene.Dps.Between(me.Address, remote.Owner)) continue;
                var far = remote.Owner == targeted ? 0f : Vector3.Distance(theirs, me.Position);
                if(far < best && IdentOf(remote.Owner) is { Length: > 0 } ident) { best = far; ask = ident; }
            }
        }
        toyAskSent = ask;
        // (theirs: asking you)
        if(toyOnce.Count > 0) toyOnce.RemoveWhere(uid => !remotes.TryGetValue(uid, out var r) || r.Owner == 0 || (r.Toys.Toybox[0] == null && r.Toys.Toybox[1] == null));
        var asking = string.Empty;
        if(config.Enabled && config.DpsOn && !SelfLalafell && me != null) {
            var mine = MyIdent();
            foreach(var remote in remotes.Values) {
                if(remote.Owner == 0) continue;
                if(ToyOkFrom(remote)) continue;
                if(asking.Length == 0 && remote.Toys.ToyAskTo == mine && !DrawnLalafell(remote.Owner) && !(dpsDenied.TryGetValue(remote.Uid, out var until) && until > DateTime.UtcNow)) asking = remote.Uid;
            }
        }
        toyAsking = asking;
        if(asking.Length > 0) DrawToyAskPrompt();
    }

    private void DrawToyAskPrompt() {
        if(!remotes.TryGetValue(toyAsking, out var remote) || remote.Owner == 0) return;
        if(PassedOut.Me || config.AutoDenyDps && !config.DefDpsOk) { dpsDenied[toyAsking] = DateTime.UtcNow.AddSeconds(20); return; }
        var name = NameOf(remote.Owner);
        var answer = ConsentPrompt("toy", remote, name, "wants to use a toy on you.", extra: AlwaysIsDps);
        if(answer == ConsentChoice.Always) {
            var pair = config.SyncPairs.Find(p => p.Uid == toyAsking);
            if(pair != null) pair.DpsOk = true;
            else if(AutoPrefMakeForUid(toyAsking, name) is { } auto) { auto.DpsOk = true; auto.Own |= OwnDps; }
            else toyOnce.Add(toyAsking);
            Save();
        }
        if(answer == ConsentChoice.Once) toyOnce.Add(toyAsking);
        if(answer == ConsentChoice.Deny) dpsDenied[toyAsking] = DateTime.UtcNow.AddSeconds(20);
    }

    private void AddToyTargets(List<(nint, int)> targets, nint who) {
        if(Fingered(who) == true) targets.Add((who, 0));
        targets.Add((who, 1));
        targets.Add((who, 2));
        if(PenisModeOf(who) != PenisNone) targets.Add((who, ToySpotShaft));
    }

    /// <summary>Whose ident that is: you or a pair.</summary>
    private nint ToyTargetFor(string ident) {
        if(ident == MyIdent()) return SelfActor()?.Address ?? 0;
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && IdentOf(remote.Owner) == ident) return remote.Owner;
        return 0;
    }

    /// <summary>A pair's toy going into this one: into themselves, into you if you allow DPS with them, into another pair if
    /// that one's said their toys may.</summary>
    private bool ToyTargetAllowed(RemotePlayer giver, nint target) {
        if(PassedOut.Is(target)) return false;
        if(target == giver.Owner) return true;
        if(SelfActor() is { } me && target == me.Address) return ToyOkFrom(giver);
        var giverIdent = IdentOf(giver.Owner);
        foreach(var remote in remotes.Values)
            if(remote.Owner == target) return giverIdent.Length > 0 && (remote.Toys.ToyboxOk.Contains(giverIdent) || remote.Dps.Accepts.Contains(giverIdent) || scene.Dps.Between(giver.Owner, target));
        return false;
    }

    // ---------------------------------------------------------------- the bone update

    private readonly Retry toyboxRest = new();

    private unsafe void ApplyToybox() {
        var list = toyboxNow;
        var now = clock.Elapsed.TotalSeconds;
        if(list.Length == 0 && toyboxRuns.Count == 0 || toyboxRest.Rests(now)) {
            if(toyboxRuns.Count > 0) toyboxRuns.Clear();
            if(toyboxStandIns.Length > 0) toyboxStandIns = Array.Empty<nint>();
            myToyPick[0] = myToyPick[1] = default;
        } else {
            using var lent4 = Spare.List(out List<nint> standIns);
            using var lent5 = Spare.List(out List<nint> posed);
            toyPropHolders.Clear();
            using var lent6 = Spare.Set(out HashSet<(nint, int)> seen);
            try {
                foreach(var (actor, mine, toy) in list) {
                    if(!ObjectAlive(actor)) continue;
                    seen.Add((actor, toy.Side));
                    if(!toyboxRuns.TryGetValue((actor, toy.Side), out var run))
                    {
                        toyboxRuns[(actor, toy.Side)] = run = new ToyboxRun();
                        // (in the place of a prop: the arm's up already)
                        if(rpArms.TryGetValue((actor, toy.Side), out var had) && had.Frame >= renderFrame - 2 && had.Hold != null) {
                            run.Rise.To(had.Weight);
                            (run.From, run.Over) = ((had.WristOwn, RpFrame(had.Fingers, had.Palm)), 0);
                        }
                    }
                    (run.Last, run.Mine, run.Leaving) = (toy, mine, false);
                    try {
                        if(ApplyOneToy(actor, mine, toy, run, now, out var prop, out var armPosed) && prop != 0) standIns.Add(prop);
                        if(armPosed && !posed.Contains(actor)) posed.Add(actor);
                    } catch(Exception ex) {
                        Log.Warning($"[toybox] {ex}");
                    }
                }
                // (put away: down with the hand, and gone by then - unless that's got something else to hold)
                if(toyboxRuns.Count > seen.Count) foreach(var (key, run) in new List<KeyValuePair<(nint Actor, int Side), ToyboxRun>>(toyboxRuns)) {
                    if(seen.Contains(key) || run.Last is not { } last || run.Rise.At <= 0 || now - run.LastAt > .5 || !ObjectAlive(key.Actor)) continue;
                    // (a prop in its place: down till that's ready to be held, then the arm's its - RpProps.cs)
                    if(rpArms.TryGetValue(key, out var taken) && taken.Weight > 0) continue;
                    if(!run.Leaving) (run.Leaving, run.Last) = (true, last = last.PutAway());
                    seen.Add(key);
                    try {
                        if(ApplyOneToy(key.Actor, run.Mine, last, run, now, out var prop, out var armPosed) && prop != 0) standIns.Add(prop);
                        if(armPosed && !posed.Contains(key.Actor)) posed.Add(key.Actor);
                    } catch(Exception ex) {
                        Log.Warning($"[toybox] {ex}");
                    }
                }
                WandReactions(now);
            } catch(Exception ex) {
                Log.Warning($"[toybox] left out for {toyboxRest.Failed(now):0} s: {ex}");
                // (whoever it was about isn't still there the next time)
                wandFelt.Clear();
                wandOn.Clear();
                wandGivenNow = 0f;
            }
            if(toyboxRuns.Count > seen.Count) foreach(var key in new List<(nint, int)>(toyboxRuns.Keys)) if(!seen.Contains(key)) toyboxRuns.Remove(key);
            toyboxStandIns = Spare.Same(toyboxStandIns, standIns);
            foreach(var who in posed) { RecordPre(who); Follow(who); }
        }
        // (who's taking one: kept a moment past the last frame it was in, so the moans don't stutter)
        if(toyTakenSeen.Count > 0) {
            using var lent8 = Spare.List(out List<(nint, int)> taken);
            using var lent9 = Spare.List(toyTakenSeen, out var now9);
            foreach(var (key, at) in now9)
                if(now - at > 0.6) toyTakenSeen.Remove(key); else taken.Add(key);
            toyTakenNow = Spare.Same(toyTakenNow, taken);
        } else if(toyTakenNow.Length > 0) toyTakenNow = Array.Empty<(nint, int)>();
    }

    /// <summary>One hand's toy: the arm where it's held (or taking it in and out), the toy in the grip - sagging, wobbling,
    /// bent into the spot or stretched over the shaft.</summary>
    private unsafe bool ApplyOneToy(nint actor, bool mine, ToyHeld toy, ToyboxRun run, double now, out nint prop, out bool armPosed) {
        prop = 0;
        armPosed = false;
        var def = Toys[toy.Kind];
        var side = toy.Side;
        if(run.Kind != toy.Kind) { run.Kind = toy.Kind; run.TipAt = null; run.Expand = null; run.Weight = 0; run.Target = 0; }
        if(!Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0) return false;
        // (the phone in this hand: no toy in it)
        var onPhone = mine ? phoneUp : RemoteFor(actor)?.Phone.PhoneUp == true;
        if(onPhone && side == PhoneSideOf(actor)) { run.Rise.To(0); return false; }
        var body = HandBody(actor);
        var s = SideName[side];
        int upper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", s)), fore = BoneIndex(body, pose, Sided.Bone("j_ude_b_", s)), hand = BoneIndex(body, pose, Sided.Bone("j_te_", s));
        if(upper < 0 || fore < 0 || hand < 0) return false;
        var lenM = Math.Clamp(toy.Length, 0.3f, 3f);             // (the toy's length and thickness in the body's own units...)
        var widM = Math.Clamp(toy.Width, 0.3f, 3f) * def.Thick;
        var bodyScale = MathF.Max(rootScale.Y, 0.05f);
        var lenW = lenM * bodyScale;                              // (...and in the world's)
        var widW = widM * bodyScale;
        var outward = side == 0 ? 1f : -1f;
        var dt = run.LastAt > 0 ? (float)Math.Clamp(now - run.LastAt, 0, 0.1) : 0f;
        run.LastAt = now;
        var toModel = Quaternion.Inverse(rootTurn);
        Vector3 ModelOf(Vector3 world) => Vector3.Transform(world - rootAt, toModel) / rootScale;
        Vector3 WorldOf(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);

        // ---- the arm (a hand doing something else - a grab: the toy stays in it as it is)
        run.Pressing = false;
        run.HandKnown = false;
        var elsewhere = HandsPosed(actor, hand) || HandsPosed(actor, fore);
        run.Rise.Step(MathF.Min(dt, .05f), !run.Leaving && !elsewhere, run.Leaving ? .54f : elsewhere ? .25f : .56f);
        if(elsewhere) run.Weight = 0;
        else armPosed = PoseToyArm(actor, body, pose, side, outward, def, toy, run, lenM, widM, dt, mine, ModelOf, WorldOf);

        // ---- the toy in the hand, as the hand is now: gripped across the palm - or a one-sided one's base on it, cupped
        Vector3 gripModel, axis, up;
        float halfHand;
        if(armPosed && run.HandKnown) { gripModel = run.HandAt; axis = run.HandAxis; up = run.HandUp; halfHand = run.HalfHand; }
        else if(!ToyInHand(body, pose, side, def, lenM, widM * ToySwell(def, run), out gripModel, out axis, out up, out halfHand)) return false;
        var zHand = ToyHandZ(def, halfHand, lenM);
        var axisW = SafeNormal(Vector3.Transform(axis, rootTurn), Vector3.UnitY);
        var upW = SafeNormal(Vector3.Transform(up, rootTurn), SafeNormal(Vector3.Cross(axisW, Vector3.UnitX), Vector3.UnitY));
        upW = SafeNormal(upW - axisW * Vector3.Dot(upW, axisW), Vector3.UnitY);
        var baseTurn = Basis(Vector3.Cross(upW, axisW), upW, axisW);   // (the toy's underside on the palm, its top - the veins, the buttons - out)
        var baseAt = WorldOf(gripModel) - axisW * (zHand * lenW);

        // ---- its joints as it'd lie if it were hard (the tentacle curled), then bent as a shaft bends: its free end
        // swinging on a firm spring, sagging a little under its weight
        var ends = def.Form == ToyForm.Double ? 2 : 1;
        var count = def.Joints;
        var step = def.Form == ToyForm.Sleeve ? def.Tip / (count - 1) : def.Tip / count;
        var tipPast = def.Form == ToyForm.Sleeve ? step * 0.5f : def.Tip - (count - 1) * step;   // (the tip past the last joint)
        using var lentPoints = Spare.Array(ends, out Vector3[][] points);
        using var lentTurns = Spare.Array(ends, out Quaternion[][] turns);
        using var lentTips = Spare.Array(ends, out Vector3[] tips);
        using var lentPoints0 = Spare.Array(count, out points[0]);
        using var lentTurns0 = Spare.Array(count, out turns[0]);
        using var lentPoints1 = Spare.Array(ends > 1 ? count : 0, out Vector3[] points1);
        using var lentTurns1 = Spare.Array(ends > 1 ? count : 0, out Quaternion[] turns1);
        if(ends > 1) (points[1], turns[1]) = (points1, turns1);
        if(run.TipAt == null || run.TipAt.Length != ends) {
            run.TipAt = new Vector3[ends];
            run.TipSpeed = new Vector3[ends];
            run.TipWas = new Vector3[ends];
            Array.Fill(run.TipAt, new Vector3(float.NaN));
        }
        for(var e = 0; e < ends; e++) {
            var way = e == 0 ? 1f : -1f;
            using var lentRigid = Spare.Array(count + 1, out Vector3[] rigid);
            using var lentRigidTurn = Spare.Array(count + 1, out Quaternion[] rigidTurn);
            using var lentZs = Spare.Array(count + 1, out float[] zs);
            var at = baseAt;
            var turn = baseTurn;
            for(var i = 0; i <= count; i++) {
                rigid[i] = at;
                zs[i] = way * (i < count ? i * step : (count - 1) * step + tipPast);
                if(i == count) { rigidTurn[i] = turn; break; }
                var length = i < count - 1 ? step : tipPast;
                // (each joint turned the way of the bit after it - the tentacle's curl a little more each one, past the hand)
                if(def.Curl != 0 && i * step >= zHand) turn = Quaternion.Normalize(turn * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -def.Curl * length / def.Tip));
                rigidTurn[i] = turn;
                at += Vector3.Transform(Vector3.UnitZ * way, turn) * (length * lenW);
            }
            // (held - hard: inside the hand, and the wand's handle)
            using var lentPinned = Spare.Array(count + 1, out bool[] pinned);
            for(var i = 0; i <= count; i++) {
                var z = MathF.Abs(zs[i]);
                pinned[i] = def.Form switch {
                    ToyForm.Double => z <= halfHand / lenM,
                    ToyForm.Sleeve => MathF.Abs(zs[i] - def.Tip / 2) <= halfHand / lenM,
                    _ => zs[i] <= def.HandAt + 1e-4f || zs[i] <= def.RigidTo,
                };
            }
            if(Array.IndexOf(pinned, true) < 0) pinned[0] = true;
            using var lentBent = Spare.Array(count + 1, out Vector3[] bent);
            ToyBend(rigid, zs, pinned, bent, ref run.TipAt[e], ref run.TipSpeed![e], ref run.TipWas![e], def.Flop * toy.Flop, dt);
            for(var i = 0; i < count; i++) {
                points[e][i] = bent[i];
                var was = rigid[i + 1] - rigid[i];
                var nowWay = bent[i + 1] - bent[i];
                turns[e][i] = was.LengthSquared() > 1e-12f && nowWay.LengthSquared() > 1e-12f ? Quaternion.Normalize(FromTo(was, nowWay) * rigidTurn[i]) : rigidTurn[i];
            }
            tips[e] = bent[count];
        }

        // ---- the stand-in
        var slot = ToyHandSlots[side];
        WantLeashActor(actor, slot, ToyLook(toy.Kind, toy.Color, toy.Accent, toy.Clear));
        prop = LeashActorOf(actor, slot);
        if(prop != 0) toyPropHolders[prop] = actor;   // (your real toys: what it does is its holder's - Toys.cs)

        // ---- into the spot: the leading end bent along its way in, as a body's shaft is
        Vector3 entry = default, wayIn = default, midAt = default, insideAt = default;
        var bend = MathF.Max(SmoothStep(run.HandIn), SmoothStep(run.Weight));
        var spotOk = bend > 0.01f && def.Form is ToyForm.Single or ToyForm.Double && ToySpotWorld(run, out entry, out wayIn, out midAt, out insideAt);
        if(spotOk) {
            var e = def.Form == ToyForm.Double && run.End < 0 ? 1 : 0;
            var first = 0;
            for(var i = 0; i < count; i++) if(i * step <= (def.Form == ToyForm.Double ? halfHand / lenM : def.HandAt + 1e-4f)) first = i;
            if(ArcToyInto(points[e], turns[e], ref tips[e], first, entry, wayIn, midAt, insideAt, run.WantInside, bend, out var far, out var length, out var weight)) {
                var inside = length - far;
                var girth = def.Radius / 0.0175f * toy.Width;
                if(!run.Fixed && run.Target != 0) {
                    if(prop != 0) jiggles.Note(prop, run.Target, run.Spot, far, length, weight, entry - points[e][first], entry);
                    if(run.Spot == 2) openMouths.Note(run.Target, inside, weight, girth);
                    else openHoles.Note(run.Target, run.Spot, inside, weight, girth);
                    if(weight > 0.3f && inside > 0f) toyTakenSeen[(run.Target, run.Spot)] = now;
                }
                // (its free end carries on from the bend - pulled back out, it springs straight)
                run.TipAt[e] = Vector3.Lerp(run.TipAt[e], tips[e], weight);
                run.TipSpeed![e] *= 1 - weight;
            }
        }
        // ---- the wand: its head buzzing; pressed on a spot, the one it's on feels it
        if(def.Form == ToyForm.Wand) {
            var buzzOn = toy.Vibe > 0.01f;
            var buzz = buzzOn ? toy.Vibe : 0f;   // (steady - no patterns for now)
            if(buzz > 0.01f) toysOnBodies.VibeSound((actor, 200 + toy.Side), points[0][count - 1], Math.Clamp(buzz, 0f, 1f), actor);
            if(buzz > 0.01f) {
                var shake = new Vector3((float)toyboxRandom.NextDouble() - 0.5f, (float)toyboxRandom.NextDouble() - 0.5f, (float)toyboxRandom.NextDouble() - 0.5f) * (0.0016f * widW * buzz);
                for(var i = 0; i < count; i++) {
                    var z = i * step;
                    if(z >= WandNeck - step) points[0][i] += shake * Math.Clamp((z - WandNeck + step) / (2 * step), 0.3f, 1f);
                }
            }
            if(buzzOn) {
                var at = Math.Clamp((int)(def.HeadAt / step), 0, count - 2);
                var head = Vector3.Lerp(points[0][at], points[0][at + 1], Math.Clamp(def.HeadAt / step - at, 0f, 1f));
                WandTouches(actor, mine, head, def.HeadRadius * widW, Math.Clamp(buzz, 0f, 2f), toy.WandOn);
            }
        }
        // ---- the sleeve: each ring on the shaft, snug round it - past the tip, back to its own size
        if(def.Form == ToyForm.Sleeve) {
            run.Expand ??= new float[count];
            if(run.Expand.Length != count) run.Expand = new float[count];
            using var lentWant = Spare.Array(count, out float[] want);
            for(var i = 0; i < count; i++) want[i] = 1f;
            if(run.Weight > 0.01f && run.Shaft is { Count: >= 2 } && float.IsFinite(run.SleeveAt)) {
                var shaftLength = LineLength(run.Shaft!);
                var w = SmoothStep(Math.Clamp(run.Weight, 0f, 1f));
                for(var i = 0; i < count; i++) {
                    var along = run.SleeveAt + i * step * lenW;
                    LineAt(run.Shaft!, along, out var p, out var d);
                    points[0][i] = Vector3.Lerp(points[0][i], p, w);
                    var turnNow = turns[0][i];
                    turns[0][i] = Quaternion.Normalize(Quaternion.Slerp(turnNow, FromTo(Vector3.Transform(Vector3.UnitZ, turnNow), d) * turnNow, w));
                    if(along > -0.004f && along < shaftLength + 0.002f) {
                        var radius = run.ShaftRadius * (along > shaftLength - 0.015f ? 0.9f : 1f);   // (narrower round the head's tip)
                        want[i] = 1f + (Math.Clamp(radius * 0.95f / (SleeveInner * widW), 0.7f, 4f) - 1f) * w;
                    }
                }
                LineAt(run.Shaft!, run.SleeveAt + ((count - 1) * step + tipPast) * lenW, out var past, out _);
                tips[0] = Vector3.Lerp(tips[0], past, w);
                if(run.Target != 0 && run.Weight > 0.5f) toyTakenSeen[(run.Target, ToySpotShaft)] = now;
            }
            // (each ring a little like its neighbours - eased, not snapped)
            for(var i = 0; i < count; i++) {
                var near = want[i] * 0.6f + 0.2f * ((i > 0 ? want[i - 1] : want[i]) + (i < count - 1 ? want[i + 1] : want[i]));
                run.Expand[i] = run.Expand[i] <= 0 ? near : run.Expand[i] + (near - run.Expand[i]) * Math.Clamp(dt * 14f, 0f, 1f);
            }
        }

        // ---- the stand-in's bones
        if(prop == 0) return false;
        var standPose = MinionPose(prop, out var skeleton);
        if(standPose == null || skeleton == null) return true;
        ShowStandIn(prop, actor, slot);
        PlaceStandIn(prop, skeleton, baseAt, 2f);
        var root = skeleton->Transform;
        var standAt = (Vector3)root.Position;
        Quaternion standTurn = root.Rotation;
        var standScale = MathF.Max(root.Scale.Y, 0.01f);
        var toStand = Quaternion.Inverse(standTurn);
        var there = elsewhere && !run.Leaving ? 1 : MathF.Max(.0001f, SmoothStep(Math.Clamp((run.Rise.Share - .02f) / .30f, 0, 1)));
        var heldAt = WorldOf(gripModel);
        for(var k = 0; k <= 15; k++) {
            Vector3 jointAt, jointRest;
            Quaternion jointTurn;
            float along = lenW, round = widW;   // (along the toy: its length; round it: its thickness)
            int e = 0, i = -1;
            if(k > 0) {
                if(def.Form == ToyForm.Double) { if(k <= count) i = k - 1; else if(k - 1 - count < count) { e = 1; i = k - 1 - count; } }
                else if(k <= count) i = k - 1;
            }
            if(i < 0) { jointAt = baseAt; jointTurn = baseTurn; jointRest = Vector3.Zero; }
            else {
                jointAt = points[e][i];
                jointTurn = turns[e][i];
                jointRest = new Vector3(0, 0, (e == 0 ? 1 : -1) * i * step);
                if(def.Form == ToyForm.Sleeve && run.Expand != null && run.Expand[i] > 0) round = widW * run.Expand[i];
            }
            // (from nothing as the hand sets off with it, to nothing as it's down again)
            if(there < 1) {
                jointAt = heldAt + (jointAt - heldAt) * there;
                (along, round) = (along * there, round * there);
            }
            var index = LeashBoneN(standPose, k);
            var bone = BoneAt(standPose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var (boneRest, boneRestTurn) = DpsPropRest(standPose, index);
            var from = boneRest - jointRest;
            var world = jointAt + Vector3.Transform(new Vector3(from.X * round, from.Y * round, from.Z * along), jointTurn);
            var t = Vector3.Transform(world - standAt, toStand) / standScale;
            var q = Quaternion.Normalize(toStand * jointTurn * boneRestTurn);
            if(!float.IsFinite(t.X + t.Y + t.Z) || !float.IsFinite(q.W)) return true;
            bone->Translation.X = t.X; bone->Translation.Y = t.Y; bone->Translation.Z = t.Z; bone->Translation.W = 1;
            bone->Rotation.X = q.X; bone->Rotation.Y = q.Y; bone->Rotation.Z = q.Z; bone->Rotation.W = q.W;
            // (the bone's own axis that lies along the toy takes its length; the other two its thickness)
            var scale = new Vector3(round / standScale);
            var ax = MathF.Abs(Vector3.Transform(Vector3.UnitX, boneRestTurn).Z);
            var ay = MathF.Abs(Vector3.Transform(Vector3.UnitY, boneRestTurn).Z);
            var az = MathF.Abs(Vector3.Transform(Vector3.UnitZ, boneRestTurn).Z);
            if(ax >= ay && ax >= az) scale.X = along / standScale; else if(ay >= az) scale.Y = along / standScale; else scale.Z = along / standScale;
            bone->Scale.X = scale.X; bone->Scale.Y = scale.Y; bone->Scale.Z = scale.Z; bone->Scale.W = 1;
        }
        return true;
    }

    /// <summary>Where along a toy (its model's z) the middle of the hand holds it.</summary>
    internal static float ToyHandZ(ToyDef def, float halfHand, float lenM) => def.Form switch {
        ToyForm.Double => 0f,
        ToyForm.Sleeve => def.Tip / 2,
        _ => def.Cup > 0f ? 0f : def.HandAt + halfHand / lenM,
    };

    /// <summary>A toy bent as a shaft bends: past where it's held, it curves smoothly toward its free end - a weight on a
    /// firm spring that lags as the hand moves, wobbles once or twice and settles, sagging a little (about 1.5 cm at the
    /// end of 20 cm held flat; more the further it sticks out). Each joint kept its length from the one before. World space.</summary>
    internal static void ToyBend(Vector3[] rigid, float[] zs, bool[] pinned, Vector3[] bent, ref Vector3 tip, ref Vector3 speed, ref Vector3 targetWas, float flop, float dt) {
        var n = rigid.Length;
        Array.Copy(rigid, bent, n);
        var hi = Array.LastIndexOf(pinned, true);
        var target = rigid[n - 1];
        var free = 0f;
        for(var i = Math.Max(hi, 0) + 1; i < n; i++) free += Vector3.Distance(rigid[i], rigid[i - 1]);
        if(hi < 0 || hi >= n - 1 || flop < 0.02f || free < 0.01f) { tip = target; speed = Vector3.Zero; targetWas = target; return; }
        if(!float.IsFinite(tip.X + tip.Y + tip.Z) || dt <= 0f || Vector3.Distance(tip, target) > 0.5f) { tip = target; speed = Vector3.Zero; targetWas = target; }
        var sag = MathF.Max(0.015f * flop * (free / 0.2f) * (free / 0.2f), 0.0005f);
        var k = MathF.Min(9.81f / sag, 20000f);
        var damp = 2f * 0.6f * MathF.Sqrt(k);
        var targetSpeed = dt > 0f ? (target - targetWas) / dt : Vector3.Zero;
        targetWas = target;
        var gravity = new Vector3(0, -9.81f, 0);
        var steps = Math.Clamp((int)MathF.Ceiling(dt * 240f), 1, 8);
        var h = dt / steps;
        for(var step = 0; step < steps; step++) {
            speed += ((target - tip) * k + (targetSpeed - speed) * damp + gravity) * h;
            tip += speed * h;
        }
        // (only across the toy does it bend it - at most a third of what sticks out)
        var axisEnd = SafeNormal(rigid[n - 1] - rigid[hi], Vector3.UnitZ);
        var off = tip - target;
        off -= axisEnd * Vector3.Dot(off, axisEnd);
        if(off.Length() > free * 0.35f) off = Vector3.Normalize(off) * free * 0.35f;
        var zEnd = zs[n - 1] - zs[hi];
        for(var i = hi + 1; i < n; i++) {
            var u = Math.Clamp((zs[i] - zs[hi]) / zEnd, 0f, 1f);
            bent[i] = rigid[i] + off * (u * u * (3 - u) * 0.5f);
        }
        for(var i = hi + 1; i < n; i++) bent[i] = bent[i - 1] + SafeNormal(bent[i] - bent[i - 1], rigid[i] - rigid[i - 1]) * Vector3.Distance(rigid[i], rigid[i - 1]);
        for(var i = 0; i < n; i++)
            if(!float.IsFinite(bent[i].X + bent[i].Y + bent[i].Z)) { Array.Copy(rigid, bent, n); tip = target; speed = Vector3.Zero; return; }
    }

    /// <summary>One end of a toy curved into a spot (world): from joint `first` (the part in the hand stays as it is), the way it
    /// leaves the hand, an arc to the spot that ends along its way in - then on inside, by the point between and the point
    /// inside (rounded, as a body's shaft goes). Blended in as it nears. False if it's nowhere near.</summary>
    internal static bool ArcToyInto(Vector3[] points, Quaternion[] turns, ref Vector3 tipAt, int first, Vector3 entry, Vector3 way, Vector3 midAt, Vector3 insideAt,
        float wantInside, float share, out float far, out float length, out float weight) {
        var J = points.Length;
        var along = new float[J + 1];
        var dirs = new Vector3[J];
        for(var i = first; i < J; i++) {
            var next = i < J - 1 ? points[i + 1] : tipAt;
            along[i + 1] = along[i] + Vector3.Distance(next, points[i]);
            dirs[i] = SafeNormal(next - points[i], Vector3.UnitZ);
        }
        length = along[J] - along[first];
        var start = points[first];
        far = Vector3.Distance(entry, start);
        weight = 0f;
        if(length <= 0.01f || far <= 1e-4f || !float.IsFinite(far)) return false;
        weight = SmoothStep(Math.Clamp((2.2f * length - far) / (0.95f * length), 0f, 1f)) * share;
        if(weight <= 0.001f) return true;
        // (the arc: a curve leaving along the toy, arriving along the way in - its length measured as it goes)
        way = SafeNormal(way, SafeNormal(entry - start, Vector3.UnitZ));
        var leave = dirs[first];
        const int N = 32;
        var curve = new Vector3[N + 1];
        var curveAt = new float[N + 1];
        // (bowed out to one side, if the hand's nearer than the depth set wants - it can't reach back: the toy bends out
        // between rather than going in deeper)
        var chordWay = SafeNormal(entry - start, way);
        float leaving = far * ToyRounding(leave, chordWay), arriving = far * ToyRounding(way, chordWay);
        var bowWay = leave - chordWay * Vector3.Dot(leave, chordWay);
        if(bowWay.LengthSquared() < 0.04f) bowWay = Vector3.Cross(chordWay, MathF.Abs(chordWay.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        bowWay = SafeNormal(bowWay, Vector3.UnitY);
        float Build(float bow) {
            Vector3 p1 = start + leave * leaving + bowWay * bow, p2 = entry - way * arriving + bowWay * bow;
            for(var k = 0; k <= N; k++) {
                float t = k / (float)N, u = 1 - t;
                curve[k] = start * (u * u * u) + p1 * (3 * u * u * t) + p2 * (3 * u * t * t) + entry * (t * t * t);
                curveAt[k] = k > 0 ? curveAt[k - 1] + Vector3.Distance(curve[k], curve[k - 1]) : 0f;
            }
            return curveAt[N];
        }
        var arc = Build(0f);
        var wantOutside = float.IsFinite(wantInside) ? length - wantInside : arc;
        if(wantOutside > arc + 0.003f) {
            float lo = 0f, hi = far * 1.5f;
            if(Build(hi) <= wantOutside) lo = hi;
            else for(var k = 0; k < 10; k++) { var mid = 0.5f * (lo + hi); if(Build(mid) < wantOutside) lo = mid; else hi = mid; }
            arc = Build(lo);
        }
        far = arc;
        var inside = new[] { entry, midAt, insideAt };
        var round = MathF.Max(length * 0.15f, 0.01f);
        Vector3 Path(float sAlong) {
            if(sAlong >= arc) return DpsPath(inside, round, sAlong - arc);
            var k = 1;
            while(k < N && curveAt[k] < sAlong) k++;
            var span = curveAt[k] - curveAt[k - 1];
            return Vector3.Lerp(curve[k - 1], curve[k], span > 1e-7f ? (sAlong - curveAt[k - 1]) / span : 0f);
        }
        for(var i = first + 1; i <= J; i++) {
            var sAlong = along[i] - along[first];
            var want = Path(sAlong);
            if(i < J) points[i] = Vector3.Lerp(points[i], want, weight); else tipAt = Vector3.Lerp(tipAt, want, weight);
        }
        for(var i = first; i < J; i++) {
            var sAlong = along[i] - along[first];
            var tangent = SafeNormal(Path(sAlong + 0.004f) - Path(sAlong), dirs[i]);
            var turned = Quaternion.Normalize(FromTo(dirs[i], tangent) * turns[i]);
            turns[i] = Quaternion.Normalize(Quaternion.Slerp(turns[i], turned, weight));
        }
        return true;
    }

    /// <summary>The spot a toy's going into (world): a body's, or one sent as a place (an NPC's on a pair's screen).</summary>
    private bool ToySpotWorld(ToyboxRun run, out Vector3 entry, out Vector3 way, out Vector3 midAt, out Vector3 insideAt) {
        entry = way = midAt = insideAt = default;
        if(run.Fixed) {
            entry = run.FixedAt;
            way = SafeNormal(run.FixedWay, -Vector3.UnitZ);
            midAt = entry + way * 0.06f;
            insideAt = entry + way * 0.16f;
            return float.IsFinite(entry.X);
        }
        if(run.Target == 0 || run.Spot is < 0 or > 2 || !ObjectAlive(run.Target)) return false;
        return DpsHoleWorld(run.Target, run.Spot, DpsHoleFor(run.Target, run.Spot), out entry, out way, out midAt, out insideAt);
    }

    /// <summary>(The bone update) a body's shaft, base to tip (world), and how thick it is - false: none.</summary>
    private unsafe bool ShaftLineWorld(nint actor, out List<Vector3> line, out float radius) {
        line = new List<Vector3>();
        radius = 0f;
        var mode = PenisModeOf(actor);
        if(mode == PenisNone || PenisZone < 0 || ZoneDef.All[PenisZone].Chains is not { Length: > 0 } chains) return false;
        if(!Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0) return false;
        var body = HandBody(actor);
        var chain = mode == PenisFlaccid && chains.Length > 1 ? chains[1] : chains[0];
        foreach(var name in chain) {
            if(!Read(pose, BoneIndex(body, pose, name), out var p, out _)) break;
            line.Add(rootAt + Vector3.Transform(p * rootScale, rootTurn));
        }
        if(line.Count < 2) return false;
        if(PenisTipWorld(actor, true, out var tip, out _, skinTip: true) && Vector3.Dot(tip - line[^1], line[^1] - line[^2]) > 0 && Vector3.Distance(tip, line[^1]) < 0.15f)
            line.Add(tip);
        var measured = MeasuredRadius(actor);
        radius = measured > 0 ? measured * config.PenisFit : config.PenisRadius * MathF.Max(rootScale.Y, 0.05f);
        return true;
    }

    internal static float LineLength(List<Vector3> line) {
        var total = 0f;
        for(var i = 1; i < line.Count; i++) total += Vector3.Distance(line[i], line[i - 1]);
        return total;
    }

    /// <summary>The point `s` along a line (and its way there) - before its start or past its end, on along its first / last bit.</summary>
    internal static void LineAt(List<Vector3> line, float s, out Vector3 at, out Vector3 way) {
        if(s <= 0f) { way = SafeNormal(line[1] - line[0], Vector3.UnitZ); at = line[0] + way * s; return; }
        for(var i = 1; i < line.Count; i++) {
            var piece = Vector3.Distance(line[i], line[i - 1]);
            if(s <= piece || i == line.Count - 1) {
                way = SafeNormal(line[i] - line[i - 1], Vector3.UnitZ);
                at = line[i - 1] + way * s;
                return;
            }
            s -= piece;
        }
        way = Vector3.UnitZ;
        at = line[^1];
    }

    /// <summary>The arm holding a toy: where its edit has the hand - or, in motion, taking it in and out of the spot / up and
    /// down the shaft / pressing the wand's head on. Model space throughout (the hand's and the elbow's handles kept in it). True: posed.</summary>
    private unsafe bool PoseToyArm(nint actor, Body body, hkaPose* pose, int side, float outward, ToyDef def, ToyHeld toy, ToyboxRun run, float lenM, float widM,
        float dt, bool mine, Func<Vector3, Vector3> modelOf, Func<Vector3, Vector3> worldOf) {
        var s = SideName[side];
        int upper = BoneIndex(body, pose, $"j_ude_a_{s}"), fore = BoneIndex(body, pose, $"j_ude_b_{s}"), hand = BoneIndex(body, pose, $"j_te_{s}");
        int chestIndex = BoneIndex(body, pose, "j_sebo_c");
        int indexI = BoneIndex(body, pose, $"j_hito_a_{s}"), littleI = BoneIndex(body, pose, $"j_ko_a_{s}");
        var top = handPoser.ArmTop(body, pose, side, upper);
        var touched = new HashSet<int>();
        var starts = new Dictionary<int, FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf>();
        // (the upper body helps a hand held out - not one going in and out: what it goes into may be on that body)
        var placed = run.Placed;
        var bodyHelps = run.Weight <= 0 && run.HandIn <= 0 && handPoser.UpperBodyFree(actor, body, pose, side);
        var bodyTurns = placed.Body > 0 || bodyHelps && placed.Share > 0;
        var bodyTurned = Quaternion.Identity;
        foreach(var index in Subtree(body, pose, top)) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var start = StartAfterHands(body, actor, index, *bone);
            *bone = start;
            starts[index] = start;
        }
        if(bodyTurns) handPoser.StartUpperBody(actor, body, pose, starts);
        var animated = Read(pose, upper, out var animUpper, out _) && Read(pose, hand, out var animHand, out _) ? animHand - animUpper : Vector3.Zero;
        var risen = run.Rise.Share;
        ResetToReference(body, pose, upper, touched);
        if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wristRest, out _)) return false;
        var heading = Quaternion.Identity;
        if(chestIndex >= 0 && Read(pose, chestIndex, out _, out var chestTurn))
            heading = Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTurn(pose, chestIndex)));
        Vector3 Chest(Vector3 v) => Vector3.Transform(v, heading);
        var length = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wristRest);
        var holderScale = MathF.Max(ModelScaleOf(worldOf), 0.05f);
        // (the hand's own size - at rest)
        var handLength = handPoser.PalmNormal(body, pose, side, out _, out var fingersRest, out _) ? Math.Clamp(fingersRest.Length(), 0.03f, 0.2f) : 0.08f;
        var halfHand = Read(pose, indexI, out var indexRest, out _) && Read(pose, littleI, out var littleRest, out _) ? Vector3.Distance(indexRest, littleRest) * 0.75f : 0.04f;
        var zHand = ToyHandZ(def, halfHand, lenM);
        var cup = def.Cup > 0f;
        // (off the palm: a gripped toy's middle - a cupped one's base)
        widM *= ToySwell(def, run);
        // (where it sits in the hand, by its size against the hand's - Grip hand logic / Grip cup)
        var gripDiameter = cup ? 2f * def.Cup * widM : 2f * def.Radius * widM;
        var place = GripPlaceAt(cup, Math.Clamp(gripDiameter / (2.11f * handLength), 0.02f, 6f));
        var slant = cup ? 0f : place[3] * MathF.PI / 180;

        // ---- held: in front of the belly, pointing forward and up out of the fist, the palm in - then the edit
        var spot = shoulder + Chest(new Vector3(outward * 0.12f, -0.62f, 0.5f)) * length;
        var axis = Chest(Vector3.Normalize(new Vector3(0, 0.65f, 0.76f)));
        var palmWay = Chest(new Vector3(-outward, -0.15f, 0));
        palmWay = SafeNormal(palmWay - axis * Vector3.Dot(palmWay, axis), Chest(-Vector3.UnitX * outward));
        // (cupped: the palm under its base, facing along it; the fingers forward and a little in)
        var cupFingers = Chest(new Vector3(-outward * 0.4f, -0.3f, 1f));
        if(cup) {
            palmWay = axis;
            cupFingers = SafeNormal(cupFingers - axis * Vector3.Dot(cupFingers, axis), Chest(Vector3.UnitZ));
            spot = shoulder + Chest(new Vector3(outward * 0.12f, -0.55f, 0.55f)) * length;
        }
        var want = toy.Edit;
        placedHands.EaseEdit(placed, want, Vector3.Transform(spot - shoulder, Quaternion.Inverse(heading)) / MathF.Max(length, .001f));
        // (an elbow set by its own handle, on an older plugin: as they have it)
        placedHands.EaseShare(placed, want.Elbow.LengthSquared() > 4e-4f ? 0 : 1, bodyHelps);
        var edit = placed.Shown;
        spot += Chest(edit.Move) * length;
        var twist = Quaternion.Normalize(heading * edit.Turn * Quaternion.Inverse(heading));
        axis = Vector3.Transform(axis, twist);
        palmWay = Vector3.Transform(palmWay, twist);
        cupFingers = Vector3.Transform(cupFingers, twist);
        var reach = spot - shoulder;
        if(reach.Length() > length * PlacedHands.ReachMost(placed)) spot = shoulder + Vector3.Normalize(reach) * length * PlacedHands.ReachMost(placed);
        // (the fingers' way for that: across the toy, slanted toward the thumb as the shaft grip is)
        Vector3 FingersFor(Vector3 a, Vector3 palm) {
            if(cup) return SafeNormal(cupFingers - a * Vector3.Dot(cupFingers, a), Chest(Vector3.UnitZ));
            var cross = SafeNormal(Vector3.Cross(a, palm) * outward, Chest(Vector3.UnitZ));
            return SafeNormal(cross * MathF.Cos(slant) + a * MathF.Sin(slant), cross);
        }
        // (where the grip is for a wrist there - and the wrist for a grip there)
        var outOfPalm = cup ? handLength * place[1] + def.Bottom * lenM : handLength * place[1] + def.Radius * widM;
        Vector3 GripFrom(Vector3 wrist, Vector3 a, Vector3 palm) => wrist + FingersFor(a, palm) * (handLength * place[0]) + palm * outOfPalm;
        Vector3 WristFor(Vector3 grip, Vector3 a, Vector3 palm) => grip - FingersFor(a, palm) * (handLength * place[0]) - palm * outOfPalm;
        var gripHeld = GripFrom(spot, axis, palmWay);
        // (the part that goes for a spot, as held: the tip - the double's either end; the wand's head; the sleeve's opening)
        Vector3 Lead(float end) => def.Form switch {
            ToyForm.Wand => gripHeld + axis * ((def.HeadAt - zHand) * lenM),
            ToyForm.Sleeve => gripHeld - axis * ((def.Tip / 2) * lenM),
            ToyForm.Double => gripHeld + axis * (end * def.Tip * lenM),
            _ => gripHeld + axis * ((def.Tip - zHand) * lenM),
        };

        // ---- the spot. Yours, in motion: the nearest to the toy as held (kept till it's far); by hand: the opening it's put
        // to - in and out as you move it. A pair's: as sent
        var wand = def.Form == ToyForm.Wand;
        var inHand = cup ? def.HandAt * lenM : halfHand;   // (past the grip, still in the hand)
        var free = MathF.Max(0.02f, (def.Form == ToyForm.Double ? def.Tip : def.Tip - zHand) * lenM - inHand);   // (what sticks out of it)
        if(!mine) {
            var said = !wand && (toy.Target != 0 || toy.Fixed) && run.Rise.At > .92f;   // (up there first)
            run.Engaged = said;
            if(said) {   // (none any more: let go of once it's eased out, below)
                run.Target = toy.Target;
                run.Spot = toy.Spot;
                run.End = toy.End < 0 ? -1 : 1;
                run.Fixed = toy.Fixed;
                run.FixedAt = toy.FixedAt;
                run.FixedWay = toy.FixedWay;
            }
        } else {
            run.Fixed = false;
            var gone = run.Target != 0 && (!ObjectAlive(run.Target) || !ToyTargetStill(run.Target, run.Spot));
            if(wand || gone) { run.Engaged = false; run.Target = 0; run.Spot = -1; }
            else if(run.Leaving || run.Rise.At <= .92f) run.Engaged = false;
            else if(toy.Motion) {
                if(run.Target != 0 && ToySpotDistance(run.Target, run.Spot, worldOf(Lead(run.End))) > ToyLetGo) { run.Target = 0; run.Spot = -1; }
                if(run.Target == 0) {
                    var best = ToyNear;
                    foreach(var (who, which) in toyTargetsNow) {
                        if(!ToyGoesIn(def, which)) continue;
                        for(var end = 1; end >= (def.Form == ToyForm.Double ? -1 : 1); end -= 2) {
                            var far = ToySpotDistance(who, which, worldOf(Lead(end)));
                            if(far < best) { best = far; run.Target = who; run.Spot = which; run.End = end; }
                        }
                    }
                }
                run.Engaged = run.Target != 0;
            } else run.Engaged = ToyByHand(run, def, run.Engaged, gripHeld, axis, inHand, free, modelOf);
        }
        run.HandIn = Math.Clamp(run.HandIn + dt / 0.18f * (run.Engaged ? 1 : -1), 0f, 1f);
        if(!run.Engaged && run.HandIn <= 0f && run.Weight <= 0f) { run.Target = 0; run.Spot = -1; run.Fixed = false; }
        var lead = def.Form == ToyForm.Double && run.End < 0 ? -1f : 1f;
        var going = toy.Motion && run.Engaged && ToyGoesIn(def, run.Spot);
        if(going && run.Weight <= 0f) run.Phase = 0;
        run.GripHeld = gripHeld;
        run.DepthSpan = 0f;
        run.WasAtBase = run.AtBase;
        run.Weight = Math.Clamp(run.Weight + dt / 0.6f * (going ? 1 : -1), 0f, 1f);
        Vector3 gripWant = default, axisWant = default;
        var haveWant = false;
        run.Shaft = null;
        run.AtBase = false;
        run.WantInside = float.NaN;
        var shallow = Math.Clamp(MathF.Min(toy.DepthMin, toy.DepthMax), 0f, 1f);
        var deep = Math.Clamp(MathF.Max(toy.DepthMin, toy.DepthMax), 0.05f, 1f);
        if(run.Weight > 0f && going) {
            var pattern = def.Form == ToyForm.Wand ? 0 : toy.Pattern;
            ToyStroke(pattern, run.Phase, out var pace);
            if(run.WasAtBase) pace *= 0.45f;   // (the sleeve down at the base: it stays there a while)
            run.Phase += dt * toy.Speed / 60.0 * run.Weight * pace * SoloStrokeSpeed(run.Target);   // (the one it's in building to a climax: quicker)
            var x = ToyStroke(pattern, run.Phase, out _);           // (0 the shallow end, 1 the deep end)
            // (...coming: pushed in deep and held, in again on each wave)
            var holding = ToyClimaxHold(run.Target, out var heldAt);
            run.ClimaxHold += ((holding ? 1f : 0f) - run.ClimaxHold) * MathF.Min(1f, dt * 5f);
            if(run.ClimaxHold > 0.001f) x += ((holding ? heldAt : 0.85f) - x) * run.ClimaxHold;
            var depthNow = shallow + (deep - shallow) * x;         // (how far in this moment: between the two depths)
            if(run.Spot == ToySpotShaft) {
                if(run.Target != 0 && ShaftLineWorld(run.Target, out var line, out var shaftRadius) && Root(run.Target, out _, out var theirTurn, out var theirScale)) {
                    var shaftLength = LineLength(line);
                    if(def.Form == ToyForm.Sleeve) {
                        // (down the shaft from its tip and back: at the deep end the tip comes out the far end)
                        // (deep past the base: it's down at the base - and stays a moment)
                        var travel = (shaftLength - 0.012f) * depthNow * 1.5f;
                        run.AtBase = travel >= shaftLength - 0.042f;
                        var sleeve = def.Tip * lenM * holderScale;
                        var at = shaftLength - Math.Clamp(travel, 0.03f, shaftLength - 0.012f);
                        run.Shaft = line;
                        run.ShaftRadius = shaftRadius;
                        run.SleeveAt = at;
                        LineAt(line, at + sleeve / 2, out var middle, out var dir);
                        gripWant = modelOf(middle);
                        axisWant = SafeNormal(modelOf(middle + dir) - gripWant, axis);
                        haveWant = true;
                        if(mine) myToyPick[side] = (run.Target, ToySpotShaft, 1, line[^1], dir);
                    } else {
                        // (the wand: its head pressed up under the shaft, just below its head - rubbed up and down it)
                        var rub = MathF.Sin((float)(run.Phase * Math.PI * 2)) * 0.008f * theirScale.Y;
                        LineAt(line, Math.Clamp(shaftLength - 0.03f * theirScale.Y + rub, 0.01f, shaftLength), out var on, out var along);
                        var under = Vector3.Transform(-Vector3.UnitY, theirTurn) + Vector3.Transform(-Vector3.UnitZ, theirTurn) * 0.6f;
                        under = SafeNormal(under - along * Vector3.Dot(under, along), SafeNormal(Vector3.Cross(along, Vector3.UnitX), -Vector3.UnitY));
                        var headW = on + under * (shaftRadius + def.HeadRadius * widM * holderScale * (0.92f - 0.12f * x));
                        var head = modelOf(headW);
                        var toShaft = SafeNormal(modelOf(on) - head, axis);
                        var comeFrom = SafeNormal(head - gripHeld, toShaft);
                        axisWant = SafeNormal(toShaft * 0.7f + comeFrom * 0.3f, toShaft);
                        gripWant = head - axisWant * ((def.HeadAt - zHand) * lenM);
                        haveWant = true;
                        run.Pressing = run.Weight > 0.5f;
                        run.PressWay = -under;
                        if(mine) myToyPick[side] = (run.Target, ToySpotShaft, 1, line[^1], along);
                    }
                }
            } else if(ToySpotWorld(run, out var entryW, out var wayW, out _, out _)) {
                var entry = modelOf(entryW);
                var wayIn = SafeNormal(modelOf(entryW + wayW) - entry, axis);
                var comeFrom = SafeNormal(entry - gripHeld, SafeNormal(entry - shoulder, Chest(Vector3.UnitZ)));
                if(def.Form == ToyForm.Wand) {
                    // (the head resting on it from outside - never in: rubbing round in small circles, pressing a little and easing off)
                    axisWant = SafeNormal(wayIn * 0.55f + comeFrom * 0.45f, comeFrom);
                    var p1 = SafeNormal(Vector3.Cross(wayIn, Vector3.UnitY), Vector3.UnitX);
                    var p2 = Vector3.Cross(wayIn, p1);
                    var phase = (float)(run.Phase * Math.PI * 2);
                    var head = entry - wayIn * (def.HeadRadius * widM + 0.008f - 0.003f * x) + (p1 * MathF.Cos(phase * 0.5f) + p2 * MathF.Sin(phase * 0.5f)) * (0.006f * widM);
                    gripWant = head - axisWant * ((def.HeadAt - zHand) * lenM);
                    run.Pressing = run.Weight > 0.5f;
                    run.PressWay = wayW;
                } else {
                    // (it goes in from wherever the hand's been put, pointing at the spot - and the hand turned from there bends
                    // it. An older plugin's: curved from the way it's held, by its Arch)
                    var most = MathF.Max(0.02f, free - 0.012f * lenM) * (run.Spot == 2 ? 0.6f : 1f);
                    var depth = -0.03f * lenM + (most + 0.03f * lenM) * depthNow;
                    var outside = MathF.Max(0.004f, free - depth);
                    var held = SafeNormal(axis * lead, wayIn);
                    Vector3 approach, aim;
                    if(toy.Arch > 1f) (approach, aim) = ToyAim(entry - gripHeld, wayIn, twist, outside / (def.Radius * widM * 2.1f));
                    else {
                        var fromWay = entry - gripHeld - held * inHand;
                        approach = TurnWithin(fromWay.LengthSquared() > 0.0004f ? Vector3.Normalize(fromWay) : wayIn, wayIn, ToyApproachMost);
                        aim = TurnWithin(TurnWithin(held, wayIn, Math.Clamp(toy.Arch, 0f, 1f) * ToyArcMost), approach, ToyLeaveMost);   // (never leaving the hand away from the spot: no loop)
                    }
                    run.WantInside = depth * holderScale;
                    var chord = outside / ToyCurveRatio(aim, wayIn, approach);   // (the curve's ends this far apart, for that much of it outside)
                    axisWant = aim;
                    gripWant = entry - approach * chord - aim * inHand;
                    // (for the handle: the line it was put on - not the one it's brought to, nearly all of it in)
                    run.Approach = TurnWithin(SafeNormal(entry - gripHeld, wayIn), wayIn, ToyRound);
                    run.GripNow = entry - run.Approach * Vector3.Distance(entry, gripWant);
                    run.DepthSpan = most + 0.03f * lenM;
                }
                haveWant = true;
                if(mine) myToyPick[side] = (run.Target, run.Spot, (int)lead, entryW, wayW);
            }
        }
        if(mine && !haveWant)
            myToyPick[side] = run.Engaged && ToySpotWorld(run, out var byHandAt, out var byHandWay, out _, out _) ? (run.Target, run.Spot, (int)lead, byHandAt, byHandWay) : default;
        // (stopped: the hand eased back to where it was put, not there at once)
        if(haveWant) { run.GripOwn = Vector3.Transform(gripWant - shoulder, Quaternion.Inverse(heading)); run.AimOwn = Vector3.Transform(axisWant, Quaternion.Inverse(heading)); run.WantKnown = true; }
        else if(run.Weight > 0f && run.WantKnown) { gripWant = shoulder + Chest(run.GripOwn); axisWant = Chest(run.AimOwn); haveWant = true; }
        else run.WantKnown = false;
        if(haveWant) {
            var turnTo = FromTo(axis * lead, axisWant);
            var w = SmoothStep(run.Weight);
            var part = Quaternion.Slerp(Quaternion.Identity, turnTo, w);
            var axisNow = Vector3.Transform(axis, turnTo);
            var palmNow = Vector3.Transform(palmWay, turnTo);
            var spotWant = WristFor(gripWant, axisNow, palmNow);
            spot = Vector3.Lerp(spot, spotWant, w);
            axis = Vector3.Transform(axis, part);
            palmWay = Vector3.Transform(palmWay, part);
            cupFingers = Vector3.Transform(cupFingers, part);
            reach = spot - shoulder;
            if(reach.Length() > length * 0.99f) spot = shoulder + Vector3.Normalize(reach) * length * 0.99f;
        }

        // ---- the arm reaching it: the elbow, the collarbone and the upper body as they go for a hand there
        var arm = placed.Share <= 0 ? null : placedHands.PlaceHand(placed, shoulder, spot, FingersFor(axis, palmWay), palmWay, heading, length, outward, mine && run.Weight <= 0f);
        var share = arm != null ? placed.Share : 0;
        if(arm is { } goes && bodyTurns && placed.Body > 0) bodyTurned = handPoser.TurnUpperBody(actor, body, pose, heading, goes.Body * (placed.Body * risen), outward, starts, touched);
        // (the little it moves by itself, while it's only held: on top of where it's been put - that's where the handle stays)
        var putAt = spot;
        var loose = risen * (1 - SmoothStep(run.Weight)) * (1 - SmoothStep(run.HandIn)) * (wand ? .5f : 1);
        if(length > .01f && Root(actor, out var standsAt, out var standsTurn, out var standsScale)) {
            var bodyWay = Quaternion.Inverse(heading);
            var (move, turned) = run.Life.Step(MathF.Min(dt, .1f), loose, (uint)(80 + side), toy.Edit, (standsAt + Vector3.Transform(shoulder * standsScale, standsTurn)) * (HandPlace.Arm / (length * MathF.Max(standsScale.Y, .05f))),
                Quaternion.Normalize(standsTurn * heading), Vector3.Transform(animated, bodyWay) * (HandPlace.Arm / length), outward, false, RpClock);
            spot += Chest(move * length);
            reach = spot - shoulder;
            if(reach.Length() > length * 0.99f) spot = shoulder + Vector3.Normalize(reach) * length * 0.99f;
            var by = Quaternion.Normalize(heading * turned * bodyWay);
            (axis, palmWay, cupFingers) = (Vector3.Transform(axis, by), Vector3.Transform(palmWay, by), Vector3.Transform(cupFingers, by));
        }
        if(run.Over < 1) {
            run.Over = MathF.Min(1, run.Over + dt / .42f);
            var over = SmoothStep(run.Over);
            spot = Vector3.Lerp(shoulder + Chest(run.From.Wrist) * length, spot, over);
            var back = Quaternion.Slerp(Quaternion.Normalize(heading * run.From.Hand * Quaternion.Inverse(RpFrame(FingersFor(axis, palmWay), palmWay))), Quaternion.Identity, over);
            (axis, palmWay, cupFingers) = (Vector3.Transform(axis, back), Vector3.Transform(palmWay, back), Vector3.Transform(cupFingers, back));
        }
        var local = Vector3.Transform(spot - shoulder, Quaternion.Inverse(heading)) / MathF.Max(length, .001f);
        run.GizmoHeading = heading;
        run.GizmoLength = length;
        run.GizmoFrame = renderFrame;
        var pole = Chest(new Vector3(outward * 0.6f, -1f, -0.18f));
        if(edit.Elbow != Vector3.Zero) pole = SafeNormal(pole, Chest(-Vector3.UnitY)) + Chest(edit.Elbow);
        if(top != upper && Read(pose, top, out var collar, out _)) {
            var swing = SignShoulder(local.Y, local.Z, outward, false);
            if(arm is { } lifts) swing = Quaternion.Slerp(swing, lifts.Collar, share);
            var frame = Quaternion.Normalize(bodyTurned * heading);
            RotateSubtree(body, pose, top, collar, frame * swing * Quaternion.Inverse(frame), touched);
        }
        if(Read(pose, upper, out var lifted, out _)) shoulder = lifted;
        if(arm is { } bends) pole = PlacedHands.ElbowBetween(pole, bends.Elbow, spot - shoulder, share);
        // (the hand turned: its fingers round the toy, the palm on it)
        var swung = handPoser.PlaceArm(body, pose, side, spot, FingersFor(axis, palmWay), palmWay, pole, edit.Swing, run.Put, touched);
        run.GizmoAt = putAt;
        run.Joints = ArmJointsOf(pose, upper, fore, hand, heading, swung);
        // (the fingers round it: from the grip opened up, each curled in till it touches - round the toy, or up round a base)
        // (the hand's shape for its size - from the tables - then each finger settled onto it: a small touch pass)
        if(!handPoser.TableGrip(actor, body, pose, side, touched, gripDiameter, cup, dt)) handPoser.GripFingersPose(body, pose, side, touched, cup ? 1f : 0.8f);
        if(ToyInHand(body, pose, side, def, lenM, widM, out var lineAt, out var lineWay, out _, out _))
            ToyWrapFingers(body, pose, side, touched, run, cup ? lineAt - lineWay * (def.Bottom * lenM) : lineAt, lineWay,
                cup ? def.Cup * widM : def.Radius * widM, cup ? -0.002f : float.NegativeInfinity, dt, -0.6f, 0.6f);
        // (on its way up, or down)
        if(run.Rise.At < 1) BlendArmRise(pose, Subtree(body, pose, top), fore, hand, starts, touched, run.Rise.At);
        // (the toy where this hand holds it, as posed - before Customize+ & co's turns on the arm are undone below, which
        // leaves the bones set so that it's drawn just here; the toy placed from this, it sits in the hand as drawn)
        run.HandKnown = ToyInHand(body, pose, side, def, lenM, widM, out run.HandAt, out run.HandAxis, out run.HandUp, out run.HalfHand);
        if(config.CancelArmChanges && BodyFor(actor).LocalDelta != null && CancelAfterUs(BodyFor(actor), body, pose, upper, hand, out _, fingers: false, share: risen))
            foreach(var index in Subtree(body, pose, upper)) touched.Add(index);
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            RememberAfterHands(body, actor, index, start, *bone, touched.Contains(index));
        }
        placedHands.NotePlaced(actor, body, pose, top, touched, bodyTurns);
        return true;
    }

    /// <summary>In motion: the way the hand comes at a spot - from where it's been put - and the way the toy leaves it: straight
    /// at the spot, turned as the hand's been turned. <paramref name="bend"/>: how far what's left outside bends at most
    /// (radians) - nearly all of it in, the hand's in line with the way in.</summary>
    internal static (Vector3 Approach, Vector3 Aim) ToyAim(Vector3 toSpot, Vector3 wayIn, Quaternion turned, float bend) {
        var most = Math.Clamp(bend, 0.15f, MathF.PI);
        // (both bends together: the angle it's put at first, then as much of the hand's turn as that leaves)
        var approach = TurnWithin(SafeNormal(toSpot, wayIn), wayIn, MathF.Min(ToyRound, most * 0.75f));
        var off = MathF.Acos(Math.Clamp(Vector3.Dot(approach, wayIn), -1f, 1f));
        // (from well round to the side: the hand turned out a little, the bend shared along the toy - not all at the opening)
        var aim = approach;
        var round = Vector3.Cross(wayIn, approach);
        if(off > ToyShared && round.LengthSquared() > 1e-6f)
            aim = Vector3.Transform(approach, Quaternion.CreateFromAxisAngle(Vector3.Normalize(round), (off - ToyShared) * 0.7f));
        return (approach, TurnWithin(Vector3.Transform(aim, turned), approach, Math.Clamp(most - off, 0f, ToyTurned)));
    }

    /// <summary>By hand: the opening your toy's at - the nearest its shaft or its tip is put to, kept while it reaches there and
    /// points anywhere near it. (Model space.)</summary>
    private bool ToyByHand(ToyboxRun run, ToyDef def, bool had, Vector3 grip, Vector3 axis, float inHand, float free, Func<Vector3, Vector3> modelOf) {
        if(def.Form is not (ToyForm.Single or ToyForm.Double)) return false;
        bool At(nint who, int spot, int end, float room, out float gap) {
            gap = float.MaxValue;
            if(spot is < 0 or > 2 || !DpsHoleWorld(who, spot, DpsHoleFor(who, spot), out var atW, out var wayW)) return false;
            Vector3 at = modelOf(atW), way = SafeNormal(modelOf(atW + wayW) - at, Vector3.UnitZ);
            return ToyReaches(grip + axis * (end * inHand), axis * end, free, at, way, room, out gap);
        }
        if(had) return At(run.Target, run.Spot, run.End, ToyDrop, out _);
        var best = float.MaxValue;
        foreach(var (who, which) in toyTargetsNow) {
            if(!ToyGoesIn(def, which)) continue;
            for(var end = 1; end >= (def.Form == ToyForm.Double ? -1 : 1); end -= 2)
                if(At(who, which, end, ToyCatch, out var gap) && gap < best) (best, run.Target, run.Spot, run.End) = (gap, who, which, end);
        }
        return best < float.MaxValue;
    }

    /// <summary>Does a toy leaving the hand here, this way, this much of it, reach an opening - and from its outside.</summary>
    internal static bool ToyReaches(Vector3 from, Vector3 way, float free, Vector3 opening, Vector3 wayIn, float room, out float gap) {
        var to = opening - from;
        // (caught by any of it being near; once in, held on to as long as it's not pulled out past its tip)
        gap = room > ToyCatch ? MathF.Max(0f, to.Length() - free) : DistanceToSegment(opening, from, from + way * free);
        if(gap > room) return false;
        var toward = SafeNormal(to, wayIn);
        return Vector3.Dot(toward, wayIn) > (room > ToyCatch ? -0.35f : -0.1f) && Vector3.Dot(way, toward) > (room > ToyCatch ? -0.1f : 0.3f);
    }

    // ---- the wand: whoever its head is held against - near a pussy, on a shaft, on breasts - feels it, as the toy remote's
    // toys are felt (RemoteToyProps.cs ToyReact): the flesh quivering, the body trembling, moans, the face. Stronger the
    // closer it is and the harder it buzzes.

    private readonly Dictionary<nint, ToyRun> wandFelt = new();   // (this frame's, by who)
    // (your real toys - Toys.cs: the wand on you, yours on someone - this frame's, and when; and each toy's stand-in's holder)
    private volatile float wandToyTaken, wandToyGiven;
    private float wandGivenNow;
    private long wandToyTicks;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, nint> toyPropHolders = ByAddress.Shared<nint>();
    private readonly HashSet<nint> wandOn = ByAddress.Set();                 // (who a wand was on last frame - their reactions' timers kept)
    private const float WandPussyArea = 0.12f, WandShaftArea = 0.03f, WandBreastArea = 0.05f, WandBallArea = 0.035f;   // (metres past the head's edge, a body's size)
    private const float WandBall = 0.022f;   // (a ball's size round its bone)

    // (a toy from the Toys window: whoever held it when the depth or stroke was noted)
    private nint ToyFrom(nint from) => toyPropHolders.TryGetValue(from, out var holder) ? holder : from;

    /// <summary>How far a point (world) is off a breast's surface, about: off the line from its bone out to its tip, less
    /// how thick it is round that - measured: off the ball it is (MeasuredParts.cs). False: no breast bone.</summary>
    private unsafe bool BreastGap(nint actor, int side, Vector3 point, out float gap) {
        if(MeasuredBreastGap(actor, side, point, out gap)) return true;
        gap = float.MaxValue;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(actor);
        var s = SideName[side];
        if(!Read(pose, BoneIndex(body, pose, $"j_mune_{s}"), out var baseAt, out _)) return false;
        var tipAt = Read(pose, BoneIndex(body, pose, $"iv_c_mune_{s}"), out var tip, out _) ? tip : baseAt + Vector3.UnitZ * 0.08f;
        var local = Vector3.Transform(point - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
        var thick = Math.Clamp(Vector3.Distance(baseAt, tipAt) * 0.8f, 0.035f, 0.12f);
        gap = (DistanceToSegment(local, baseAt, tipAt) - thick) * MathF.Max(rootScale.Y, 0.3f);
        return float.IsFinite(gap);
    }

    /// <summary>How far a point (world) is off one of the balls, round its bone - measured: off its skin. False: no such bone.</summary>
    private bool BallGap(nint actor, int side, Vector3 point, float body, out float gap) {
        if(MeasuredBreastGap(actor, side, point, out gap, testicle: true)) return true;
        if(!ToyBoneWorld(actor, BallBoneNames[side], out var ball)) return false;
        gap = Vector3.Distance(point, ball) - WandBall * body;
        return true;
    }

    /// <summary>A bone (the first of these it has) in the world.</summary>
    private unsafe bool ToyBoneWorld(nint actor, string[] names, out Vector3 world) {
        world = default;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(actor);
        foreach(var name in names)
            if(Read(pose, BoneIndex(body, pose, name), out var model, out _)) { world = rootAt + Vector3.Transform(model * rootScale, rootTurn); return true; }
        return false;
    }

    /// <summary>(The bone update) a buzzing wand's head (world): who it's on, and how much.</summary>
    private void WandTouches(nint holder, bool mine, Vector3 head, float headRadius, float buzz, nint[]? allowed) {
        var who = new List<nint>();
        if(mine) { foreach(var (actor, _) in toyTargetsNow) if(!who.Contains(actor)) who.Add(actor); }
        else if(allowed != null) { foreach(var actor in allowed) if(!who.Contains(actor)) who.Add(actor); }
        foreach(var actor in who) {
            if(!ObjectAlive(actor) || DrawnLalafell(actor) || !Root(actor, out _, out _, out var scale)) continue;
            var strength = buzz <= 0.01f ? 0f : Math.Clamp((0.3f + 0.45f * buzz) * ToyClimaxBoost(actor), 0f, 1f);
            var body = MathF.Max(scale.Y, 0.3f);
            var most = 0f;
            var now = clock.Elapsed.TotalSeconds;
            float Near(float distance, float area) => distance <= headRadius ? 1f : Math.Clamp(1f - (distance - headRadius) / (area * body), 0f, 1f);
            // (the pussy: round its opening)
            if(Fingered(actor) == true) {
                var hole = DpsHoleFor(actor, 0) is { Set: true } set ? set : DpsDefault(0);
                if(DpsHoleWorld(actor, 0, hole, out var entry, out _, out _, out _)) {
                    var near = Near(Vector3.Distance(head, entry), WandPussyArea);
                    if(near > 0.05f) toyTakenSeen[(actor, 0)] = now;
                    most = MathF.Max(most, near);
                }
            }
            // (a shaft: anywhere along it, off its skin)
            if(PenisShown(actor) == true && ShaftLineWorld(actor, out var line, out var radius)) {
                var least = float.MaxValue;
                for(var i = 1; i < line.Count; i++) least = MathF.Min(least, DistanceToSegment(head, line[i - 1], line[i]));
                var near = Near(least - radius, WandShaftArea);
                if(near > 0.05f) toyTakenSeen[(actor, ToySpotShaft)] = now;
                most = MathF.Max(most, near);
            }
            // (breasts: anywhere on them - off each one's surface, and round the nipple)
            for(var side = 0; side < 2; side++) {
                var near = BreastGap(actor, side, head, out var gap) ? Near(gap, WandBreastArea) : 0f;
                if(leashPoints.NipplePoint(actor, side, out var nipple, out _)) near = MathF.Max(near, Near(Vector3.Distance(head, nipple), WandBreastArea));
                if(near > 0.05f) toyTakenSeen[(actor, ToySpotBreasts)] = now;
                most = MathF.Max(most, near);
            }
            // (the balls: round each - measured: off its skin)
            if(PenisShown(actor) == true)
                for(var side = 0; side < 2; side++)
                    if(BallGap(actor, side, head, body, out var off)) {
                        var near = Near(off, WandBallArea);
                        if(near > 0.05f) toyTakenSeen[(actor, ToySpotShaft)] = now;
                        most = MathF.Max(most, near);
                    }
            if(most <= 0.01f) continue;
            if(!wandFelt.TryGetValue(actor, out var felt)) wandFelt[actor] = felt = new ToyRun { Receiver = actor, Shake = ToyShakeOf(actor) };
            felt.Most = MathF.Max(felt.Most, SmoothStep(most) * strength);
            if(mine && actor != holder) wandGivenNow = MathF.Max(wandGivenNow, SmoothStep(most) * strength);
        }
    }

    /// <summary>One coming with a toy in them: how deep it's held now (0 the shallow end .. 1 the deep end) - false: not coming.</summary>
    private bool ToyClimaxHold(nint actor, out float hold) {
        hold = 0f;
        var t = SoloT(actor);
        var coming = t - SoloBuild;
        if(t < 0 || coming < 0 || coming >= SoloCome) return false;
        var wave = coming > ReceiverBuild ? ReceiverWave(coming - ReceiverBuild) : 0f;
        hold = 0.8f + 0.2f * MathF.Min(1f, wave * 1.3f);
        return true;
    }

    /// <summary>How hard a toy's felt by one in a climax: more and more as it builds, all of it as they come, little just
    /// after - then back to as it was.</summary>
    private float ToyClimaxBoost(nint actor) {
        var t = SoloT(actor);
        if(t < 0) return 1f;
        if(t < SoloBuild) return 1f + 0.6f * SmoothStep((float)(t / SoloBuild));
        if(t < SoloBuild + SoloCome) return 1.6f;
        return SoloStrokeSpeed(actor);   // (slow after, back up to as it was)
    }

    /// <summary>A toy on you now - a Toybox toy in you or on you (yours, a pair's - the wand anywhere), the toy remote's
    /// buzzing on you: the climax heart's out, your climax built up to as by your own hand. OnShaft: on your shaft or balls;
    /// Elsewhere: in you, on your pussy or breasts.</summary>
    internal bool ToyOnMe() => ToyOnMe(out _, out _);

    private bool ToyOnMe(out bool onShaft, out bool elsewhere) {
        onShaft = elsewhere = false;
        var me = SelfActor()?.Address ?? 0;
        if(me == 0 || SelfLalafell) return false;
        foreach(var (on, spot) in ToyboxTaken())
            if(on == me && spot != 2) { if(spot == ToySpotShaft) onShaft = true; else elsewhere = true; }
        foreach(var run in toyRuns) if(run.Active && run.Receiver == me && run.Most > 0.03f) elsewhere = true;
        return onShaft || elsewhere;
    }

    /// <summary>(The bone update, after the toys) each one a wand's on, reacting.</summary>
    private void WandReactions(double now) {
        wandOn.Clear();
        foreach(var felt in wandFelt.Values) {
            if(!ObjectAlive(felt.Receiver)) continue;
            wandOn.Add(felt.Receiver);
            toysOnBodies.React(felt, now);
        }
        // (your real toys: the wand on you, yours on someone)
        var self = config.ToysOn ? OwnToys.ToySelf()?.Address ?? 0 : 0;
        wandToyTaken = self != 0 && wandFelt.TryGetValue(self, out var onMe) ? onMe.Most : 0f;
        wandToyGiven = self != 0 ? wandGivenNow : 0f;
        wandGivenNow = 0f;
        System.Threading.Volatile.Write(ref wandToyTicks, clock.ElapsedTicks);
        wandFelt.Clear();
    }

    /// <summary>How hard this one's body trembles with a toy: yours as you've set it (My toys), a pair's as they have.</summary>
    private float ToyShakeOf(nint who) =>
        SelfActor() is { } me && who == me.Address ? (config.RemoteToyShake ? Math.Clamp(config.RemoteToyShakeStrength, 0f, 3f) : 0f)
        : RemoteFor(who) is { } r && remoteToySides.TryGetValue(r.Uid, out var their) ? their.Shake : 1f;

    internal static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b) {
        var ab = b - a;
        var t = ab.LengthSquared() > 1e-10f ? Math.Clamp(Vector3.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f) : 0f;
        return Vector3.Distance(p, a + ab * t);
    }

    /// <summary>The spots a toy goes for: the sleeve - a shaft; the wand - a pussy, or under a shaft; the rest - a pussy, a
    /// butt, a mouth.</summary>
    internal static bool ToyGoesIn(ToyDef def, int spot) => def.Form switch {
        ToyForm.Sleeve => spot == ToySpotShaft,
        ToyForm.Wand => spot == 0 || spot == ToySpotShaft,
        _ => spot is >= 0 and <= 2,
    };

    /// <summary>Where a toy lies in the hand as posed now (model space): its line's point at the hand (a gripped one: the middle
    /// of the grip; a cupped one: its base, z 0), the line's way (base to tip), its top's way. Gripped: across the palm, slanted
    /// toward the thumb as the shaft grip is, the palm on it. Cupped: standing out of the palm, its base on it.</summary>
    private unsafe bool ToyInHand(Body body, hkaPose* pose, int side, ToyDef def, float lenM, float widM, out Vector3 at, out Vector3 axis, out Vector3 up, out float halfHand) {
        at = axis = up = default;
        halfHand = 0.04f;
        var s = SideName[side];
        if(!handPoser.PalmNormal(body, pose, side, out var palmFacing, out var fingers, out var palmCentre)) return false;
        if(!Read(pose, BoneIndex(body, pose, $"j_hito_a_{s}"), out var indexKnuckle, out _) || !Read(pose, BoneIndex(body, pose, $"j_ko_a_{s}"), out var littleKnuckle, out _)) return false;
        var f = SafeNormal(fingers, Vector3.UnitZ);
        var across = indexKnuckle - littleKnuckle;
        halfHand = across.Length() * 0.75f;
        // (where the tables put a thing its size: a cup's flat end - the base's underside - or a bar's middle line)
        if(def.Cup > 0f) {
            if(!handPoser.GripPlace(body, pose, side, 2f * def.Cup * widM, true, out var flatEnd, out axis, out var cupFingers)) return false;
            at = flatEnd + axis * (def.Bottom * lenM);
            up = SafeNormal(cupFingers - axis * Vector3.Dot(cupFingers, axis), Vector3.UnitY);   // (its underside toward the wrist)
            return true;
        }
        if(!handPoser.GripPlace(body, pose, side, 2f * def.Radius * widM, false, out at, out axis, out _)) return false;
        up = SafeNormal(palmFacing - axis * Vector3.Dot(palmFacing, axis), Vector3.UnitY);
        return true;
    }

    /// <summary>The sleeve stretched over a shaft: how much wider it is where the hand holds it (1: as it is).</summary>
    internal static float ToySwell(ToyDef def, ToyboxRun run) =>
        def.Form == ToyForm.Sleeve && run.Expand is { Length: > 0 } ex && float.IsFinite(ex[ex.Length / 2]) ? Math.Clamp(ex[ex.Length / 2], 1f, 4f) : 1f;

    internal static readonly string[] ToyFingers = { "hito", "naka", "kusu", "ko" };

    /// <summary>Each finger curled in (both its joints together, toward the palm) till it just touches the toy - a round bar:
    /// a line, its radius; from `from` along it on (a cupped base: only above the palm). Eased over a few frames.</summary>
    private unsafe void ToyWrapFingers(Body body, hkaPose* pose, int side, HashSet<int> touched, ToyboxRun run, Vector3 lineAt, Vector3 lineWay, float radius, float from, float dt,
        float curlLo = -0.5f, float curlHi = 1.9f) {
        if(!handPoser.HandFrame(body, pose, side, out var f, out var n, out _)) return;
        var hinge = SafeNormal(Vector3.Cross(f, n), Vector3.UnitX);   // (turning round it takes the fingers toward the palm side)
        var s = SideName[side];
        run.Curl ??= new float[ToyFingers.Length];
        // (which way curls them in: toward the palm side - checked on the middle finger, in case this hand's mirrored)
        {
            int a0 = BoneIndex(body, pose, $"j_naka_a_{s}"), b0 = BoneIndex(body, pose, $"j_naka_b_{s}");
            if(a0 >= 0 && b0 >= 0 && Read(pose, a0, out var pa0, out _) && Read(pose, b0, out var before, out _)) {
                RotateSubtree(body, pose, a0, pa0, Quaternion.CreateFromAxisAngle(hinge, 0.3f), touched);
                if(Read(pose, b0, out var after, out _) && Vector3.Dot(after - before, n) < 0f) hinge = -hinge;
                if(Read(pose, a0, out pa0, out _)) RotateSubtree(body, pose, a0, pa0, Quaternion.CreateFromAxisAngle(SafeNormal(Vector3.Cross(f, n), Vector3.UnitX), -0.3f), touched);
            }
        }
        const float Thick = 0.0075f;   // (a finger's half thickness)
        for(var d = 0; d < ToyFingers.Length; d++) {
            int a = BoneIndex(body, pose, $"j_{ToyFingers[d]}_a_{s}"), b = BoneIndex(body, pose, $"j_{ToyFingers[d]}_b_{s}"), c = BoneIndex(body, pose, $"iv_{ToyFingers[d]}_c_{s}");
            if(a < 0 || b < 0) continue;
            void Curl(float angle) {
                if(!Read(pose, a, out var pa, out _)) return;
                RotateSubtree(body, pose, a, pa, Quaternion.CreateFromAxisAngle(hinge, angle * 0.45f), touched);
                if(Read(pose, b, out var pb, out _)) RotateSubtree(body, pose, b, pb, Quaternion.CreateFromAxisAngle(hinge, angle * 0.55f), touched);
            }
            void Uncurl(float angle) {
                if(Read(pose, b, out var pb, out _)) RotateSubtree(body, pose, b, pb, Quaternion.CreateFromAxisAngle(hinge, -angle * 0.55f), touched);
                if(Read(pose, a, out var pa, out _)) RotateSubtree(body, pose, a, pa, Quaternion.CreateFromAxisAngle(hinge, -angle * 0.45f), touched);
            }
            float Clearance() {
                if(!Read(pose, a, out var pa, out _) || !Read(pose, b, out var pb, out _)) return 1f;
                var pc = c >= 0 && Read(pose, c, out var got, out _) ? got : pb + (pb - pa) * 0.6f;
                var tip = pc + (pc - pb) * 0.8f;
                var least = 1f;
                foreach(var p in stackalloc[] { Vector3.Lerp(pa, pb, 0.5f), pb, Vector3.Lerp(pb, pc, 0.5f), pc, Vector3.Lerp(pc, tip, 0.5f), tip }) {
                    var w = p - lineAt;
                    var along = Vector3.Dot(w, lineWay);
                    if(along < from) continue;
                    least = MathF.Min(least, (w - lineWay * along).Length() - radius - Thick);
                }
                return least;
            }
            // (the most it can curl and stay clear of it)
            float lo = curlLo, hi = curlHi;
            Curl(lo);
            var clearOpen = Clearance();
            Uncurl(lo);
            float want;
            if(clearOpen < 0f) want = lo;
            else {
                Curl(hi);
                var clearShut = Clearance();
                Uncurl(hi);
                if(clearShut >= 0f) want = hi;
                else {
                    for(var step = 0; step < 7; step++) {
                        var mid = 0.5f * (lo + hi);
                        Curl(mid);
                        var clear = Clearance();
                        Uncurl(mid);
                        if(clear >= 0f) lo = mid; else hi = mid;
                    }
                    want = lo;
                }
            }
            var had = run.Curl[d];
            run.Curl[d] = dt <= 0f || !float.IsFinite(had) ? want : had + (want - had) * Math.Clamp(dt * 16f, 0f, 1f);
            Curl(run.Curl[d]);
        }
    }

    internal static readonly string[] ToyPatternNames = { "Smooth", "Thrust", "Pound", "Tease", "Grind", "Build up", "Random" };
    internal static readonly string[] ToyPatternTips = {
        "Even strokes, in and out.", "In quick, out slow.", "In hard, held deep a beat, out.", "Three shallow, then one all the way.",
        "Kept deep, short strokes.", "Faster and deeper over a dozen strokes, then again.", "Each stroke its own depth and pace.",
    };

    /// <summary>A stroke pattern: how far in now (0 the shallow end, 1 the deep end) and how fast strokes go here. Every
    /// stroke (each whole number of the phase) starts and ends where the one before left off.</summary>
    internal static float ToyStroke(int pattern, double phase, out float pace) {
        var n = (long)Math.Floor(phase);
        var t = (float)(phase - n);
        static float Ease(float u) => 0.5f - 0.5f * MathF.Cos(Math.Clamp(u, 0f, 1f) * MathF.PI);
        var wave = 0.5f - 0.5f * MathF.Cos(t * MathF.PI * 2);
        pace = 1f;
        switch(pattern) {
            case 1: return t < 0.3f ? Ease(t / 0.3f) : 1f - Ease((t - 0.3f) / 0.7f);
            case 2:
                pace = 1.25f;
                return t < 0.22f ? (t / 0.22f) * (t / 0.22f) : t < 0.42f ? 1f : t < 0.78f ? 1f - Ease((t - 0.42f) / 0.36f) : 0f;
            case 3: return n % 4 == 3 ? wave : wave * 0.3f;
            case 4: pace = 1.4f; return 0.7f + 0.3f * wave;
            case 5: {
                var build = ((n % 12 + 12) % 12 + t) / 12f;
                pace = 0.6f + 1.2f * build;
                return wave * (0.35f + 0.65f * build);
            }
            case 6: {
                var hash = (uint)(n * 2654435761L) ^ 0x9E3779B9u;
                hash ^= hash >> 15; hash *= 0x2C1B3C6Du; hash ^= hash >> 12;
                pace = 0.7f + 0.7f * ((hash & 0xFFFF) / 65535f);
                return wave * (0.4f + 0.6f * ((hash >> 16) / 65535f));
            }
            default: return wave;
        }
    }

    /// <summary>(How many world metres a model metre is - from the converter.)</summary>
    internal static float ModelScaleOf(Func<Vector3, Vector3> worldOf) => Vector3.Distance(worldOf(Vector3.Zero), worldOf(Vector3.UnitY));

    /// <summary>How far a spot is from a point (world): a hole's opening, a shaft's tip.</summary>
    private float ToySpotDistance(nint who, int which, Vector3 from) {
        if(which == ToySpotShaft) return ShaftLineWorld(who, out var line, out _) ? Vector3.Distance(line[^1], from) : float.MaxValue;
        return DpsHoleWorld(who, which, DpsHoleFor(who, which), out var at, out _) ? Vector3.Distance(at, from) : float.MaxValue;
    }

    /// <summary>(The bone update) one of the spots yours may go for still.</summary>
    private bool ToyTargetStill(nint who, int which) {
        foreach(var (actor, spot) in toyTargetsNow) if(actor == who && spot == which) return true;
        return false;
    }

    // ---------------------------------------------------------------- the hand's handles (yours, while the Toybox is open - gone once Motion's on)

    private int toyGizmoDrag = -1;      // (which hand's)
    private bool toyGizmoFresh;         // (...just taken: not moved yet)
    private bool toyGizmoTurning;

    private void DrawToyGizmos() {
        if(toyboxWindow == null || !toyboxWindow.IsOpen || GameGui.GameUiHidden || SelfActor() is not { } me ||
           !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale)) {
            toyGizmoDrag = -1;
            return;
        }
        var io = ImGui.GetIO();
        var scale = UiScale;
        var anyHeld = false;
        for(var side = 0; side < 2; side++) {
            var kind = toyInHand[side];
            if(kind < 0 || !toyboxRuns.TryGetValue((me.Address, side), out var run) || renderFrame - run.GizmoFrame > 3 || run.GizmoLength < 0.001f) continue;
            var frame = Quaternion.Normalize(rootTurn * run.GizmoHeading);
            var edit = MyToyEdit(kind, side);
            var handAt = rootAt + Vector3.Transform(run.GizmoAt * rootScale, rootTurn);
            anyHeld |= Handle(side, handAt, 22f * scale, 0xFF40D8FF);

            bool Handle(int s, Vector3 world, float radius, uint lit) {
                if(!GameGui.WorldToScreen(world, out var screen)) return false;
                var mine = toyGizmoDrag == s;
                // (the hand itself lit, the preview on - else a circle; either only while the mouse is near)
                var off = Vector2.Distance(io.MousePos, screen) - radius;
                var ownHand = HandleReady(me.Address, s, PosePart.Hand) && MouseOffHand(me.Address, s, io.MousePos, out off);
                var circle = !ownHand || !HandleSeen(me.Address, s, PosePart.Hand);
                if(!mine && off > 50 * scale) return false;
                if(ownHand) {
                    LightHandle(me.Address, s, PosePart.Hand, off, off <= 3 * scale, mine);
                    if(!mine && off > 3 * scale && !circle) return false;
                }
                // (what takes the mouse: under it, on the hand)
                ImGui.SetNextWindowPos((ownHand && (mine || off <= 3 * scale) ? io.MousePos : screen) - new Vector2(radius), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new Vector2(radius * 2), ImGuiCond.Always);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
                            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse;
                var held = false;
                var hovered = false;
                if(ImGui.Begin($"##toygizmo{s}", flags)) {
                    ImGui.InvisibleButton("##handle", new Vector2(radius * 2), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
                    hovered = ImGui.IsItemHovered();
                    if(ImGui.IsItemActivated()) { toyGizmoDrag = s; toyGizmoFresh = true; toyGizmoTurning = ImGui.IsMouseDown(ImGuiMouseButton.Right); mine = true; }
                    held = ImGui.IsItemActive() && mine;
                    if(hovered || held) {
                        signGizmoBusy = true;
                        if(run.DepthSpan > 0f) PluginTip.Show("Toy hand", "Drag round for the angle, closer or further for the depth.", ("Move", "LMB + drag"), ("Bend", "RMB + drag"), ("Roll", "Shift + RMB"), ("Depth", "Wheel"));
                        else PluginTip.Show("Toy hand", "Push it in by hand, or start Motion.", ("Move", "LMB + drag"), ("Rotate", "RMB + drag"), ("Roll", "Shift + RMB"), ("Closer or further", "Wheel"));
                    }
                    if(held && io.MouseDelta != Vector2.Zero) {
                        // (taken from where the hand really is, and the arm going by itself from now on)
                        edit = edit with { Move = toyGizmoFresh ? run.Placed.Taken(edit.Move) : edit.Move, Elbow = Vector3.Zero };
                        var first = toyGizmoFresh;
                        toyGizmoFresh = false;
                        if(!toyGizmoTurning) {
                            if(handleScreen.ScreenMove(world, io.MouseDelta, out var move)) MoveToyHand(run, kind, s, edit, move, rootTurn, rootScale, first);
                        } else if(handleScreen.ScreenWays(world, out var right, out var down)) {
                            var camRight = Vector3.Normalize(right);
                            var sight = Vector3.Normalize(Vector3.Cross(right, down));
                            var up = Vector3.Transform(Vector3.UnitY, frame);
                            var degrees = MathF.PI / 180 * 0.45f;
                            var turn = io.KeyShift
                                ? Quaternion.CreateFromAxisAngle(sight, io.MouseDelta.X * degrees)
                                : Quaternion.CreateFromAxisAngle(up, io.MouseDelta.X * degrees) * Quaternion.CreateFromAxisAngle(camRight, io.MouseDelta.Y * degrees);
                            var inBody = Quaternion.Inverse(frame) * turn * frame;
                            SetMyToyEdit(kind, s, edit with { Turn = Quaternion.Normalize(inBody * edit.Turn) });
                        }
                    } else if(hovered && io.MouseWheel != 0 && CameraPosition(out var camera) && (world - camera).LengthSquared() > 1e-6f) {
                        if(run.DepthSpan > 0f) (config.ToyDepthMin, config.ToyDepth) = ShiftDepth(config.ToyDepthMin, config.ToyDepth, io.MouseWheel * 0.04f);
                        else MoveToyHand(run, kind, s, edit with { Move = run.Placed.Taken(edit.Move), Elbow = Vector3.Zero }, Vector3.Normalize(world - camera) * (io.MouseWheel * 0.02f), rootTurn, rootScale, true);
                        Save();
                    }
                }
                ImGui.End();
                ImGui.PopStyleVar();
                if(!circle) return held;
                var draw = ImGui.GetForegroundDrawList();
                draw.AddCircleFilled(screen, radius, held ? (lit & 0x00FFFFFFu) | 0x70000000u : hovered ? 0x50FFFFFFu : 0x30FFFFFFu);
                draw.AddCircle(screen, radius, held || hovered ? lit : 0xE0FFFFFFu, 0, 2.5f * scale);
                return held;
            }
        }
        if(!anyHeld) toyGizmoDrag = -1;
        // (the elbows: once no hand's under the mouse)
        for(var side = 0; side < 2; side++) {
            var kind = toyInHand[side];
            if(kind < 0 || !toyboxRuns.TryGetValue((me.Address, side), out var run)) continue;
            var edit = MyToyEdit(kind, side);
            if(ElbowHandle("toy", me.Address, side, run.Joints, edit.Swing, false, out var swing)) SetMyToyEdit(kind, side, edit with { Swing = swing, Elbow = Vector3.Zero });
        }
    }

    /// <summary>A toy's hand moved (world). In motion: round the spot - and nearer it or further off, the strokes deeper or
    /// shallower, as wide as they are.</summary>
    private void MoveToyHand(ToyboxRun run, int kind, int side, SignEditData edit, Vector3 move, Quaternion rootTurn, Vector3 rootScale, bool first) {
        if(run.DepthSpan > 0f) {
            // (from where the motion has the hand: the same line to the spot as where it was put, only nearer - what's dragged is
            // what moves)
            if(first) edit = edit with { Move = edit.Move + Vector3.Transform(run.GripNow - run.GripHeld, Quaternion.Inverse(run.GizmoHeading)) / MathF.Max(run.GizmoLength, 0.001f) };
            var inModel = Vector3.Transform(move, Quaternion.Inverse(rootTurn)) / rootScale;
            var nearer = Vector3.Dot(inModel, run.Approach);
            (config.ToyDepthMin, config.ToyDepth) = ShiftDepth(config.ToyDepthMin, config.ToyDepth, nearer / run.DepthSpan);
            move -= Vector3.Transform(run.Approach * nearer * rootScale, rootTurn);
        }
        SetMyToyEdit(kind, side, edit with { Move = edit.Move + ToyInBody(run, move, rootTurn, rootScale) });
    }

    /// <summary>The strokes' two depths moved together, stopping where either's at its end.</summary>
    internal static (float Shallow, float Deep) ShiftDepth(float shallow, float deep, float by) {
        shallow = Math.Clamp(shallow, 0f, 1f);
        deep = Math.Clamp(deep, MathF.Max(0.05f, shallow), 1f);
        by = Math.Clamp(by, -shallow, 1f - deep);
        return (shallow + by, deep + by);
    }

    internal static Vector3 ToyInBody(ToyboxRun run, Vector3 worldMove, Quaternion rootTurn, Vector3 rootScale) {
        var model = Vector3.Transform(worldMove, Quaternion.Inverse(rootTurn)) / rootScale;
        return Vector3.Transform(model, Quaternion.Inverse(run.GizmoHeading)) / MathF.Max(run.GizmoLength, 0.001f);
    }

    internal void ResetToyHand(int kind, int side) {
        if(config.ToyEdits?.Remove(ToyEditKey(kind, side)) == true) Save();
    }

    // ---------------------------------------------------------------- sync

    /// <summary>A pair's toy, as they sent it.</summary>
    internal sealed class ToySent {
        public int Kind, Side, Spot = -1, End = 1;
        public Vector3 Color, Accent, FixedAt, FixedWay;
        public float Length = 1f, Width = 1f, Speed = 45f, DepthMin = 0.15f, DepthMax = 0.75f, Vibe, Flop = 1f, Clear, Arch = 0.7f;
        public int Pattern;
        public SignEditData Edit = SignEditData.None;
        public bool Motion, Fixed;
        public string TargetIdent = string.Empty;
    }

    private const int ToySentLength = 39, ToySentIdent = 25;

    private string ToyboxState() {
        if(!config.DpsOn || SelfLalafell) return string.Empty;
        var text = new StringBuilder();
        var me = SelfActor();
        if(HoldingToys && me != null) {
            text.Append(",\"tyb\":[");
            var first = true;
            var swings = new float[2];
            foreach(var (actor, mine, toy) in toyboxNow) {
                if(!mine) continue;
                var pick = myToyPick[toy.Side];
                // (into you or a pair: who; into anyone else - an NPC, an actor: where. Motion off: put there by hand)
                var to = string.Empty;
                var place = false;
                if(pick.Actor != 0) {
                    if(pick.Actor == me.Address) to = MyIdent();
                    else if(RemoteFor(pick.Actor) != null) to = IdentOf(pick.Actor);
                    else if(pick.Spot is >= 0 and <= 2) place = true;
                }
                var e = toy.Edit;
                if(toyboxRuns.TryGetValue((actor, toy.Side), out var run) && run.Kind == toy.Kind) {
                    e = e with { Move = run.Placed.Taken(e.Move) };
                    if(e.Swing != 0) e = e with { Elbow = ElbowPull(run.Joints.Way) };
                }
                swings[toy.Side] = e.Swing;
                void N(float v) => text.Append(',').Append(F(v));
                text.Append(first ? "[" : ",[").Append(toy.Kind).Append(',').Append(toy.Side);
                N(toy.Color.X); N(toy.Color.Y); N(toy.Color.Z); N(toy.Accent.X); N(toy.Accent.Y); N(toy.Accent.Z); N(toy.Length); N(toy.Width); N(toy.Vibe);
                N(e.Move.X); N(e.Move.Y); N(e.Move.Z); N(e.Turn.X); N(e.Turn.Y); N(e.Turn.Z); N(e.Turn.W); N(e.Elbow.X); N(e.Elbow.Y); N(e.Elbow.Z);
                text.Append(',').Append(toy.Motion ? 1 : 0); N(toy.Speed); N(toy.DepthMin); N(toy.DepthMax);
                text.Append(",\"").Append(to).Append("\",").Append(to.Length > 0 || place ? pick.Spot : -1).Append(',').Append(pick.End < 0 ? -1 : 1).Append(',').Append(place ? 1 : 0);
                N(pick.At.X); N(pick.At.Y); N(pick.At.Z); N(pick.Way.X); N(pick.Way.Y); N(pick.Way.Z); N(toy.Flop); text.Append(',').Append(toy.Pattern); N(toy.Clear); N(toy.Arch);
                text.Append(']');
                first = false;
            }
            text.Append(']');
            SwingState(text, "tyw", swings[0], swings[1]);
        }
        // (whose toys may go into you: the pairs about whom you allow DPS with)
        var ok = new StringBuilder();
        var count = 0;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || count >= 16 || !ToyOkFrom(remote) || IdentOf(remote.Owner) is not { Length: > 0 } ident) continue;
            ok.Append(ok.Length == 0 ? "\"" : ",\"").Append(ident).Append('"');
            count++;
        }
        if(ok.Length > 0) text.Append(",\"tyk\":[").Append(ok).Append(']');
        if(HoldingToys && toyAskSent.Length > 0) text.Append(",\"tya\":\"").Append(toyAskSent).Append('"');
        return text.ToString();
    }

    internal static void ReceiveToybox(RemotePlayer remote, JsonElement d) {
        Array.Clear(remote.Toys.Toybox);
        remote.Toys.ToyboxOk.Clear();
        (remote.Toys.ToySwing[0], remote.Toys.ToySwing[1]) = ReceiveSwing(d, "tyw");
        if(d.TryGetProperty("tyb", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach(var one in list.EnumerateArray()) {
                if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() != ToySentLength || one[ToySentIdent].ValueKind != JsonValueKind.String) continue;
                var v = new float[ToySentLength];
                var bad = false;
                for(var i = 0; i < ToySentLength && !bad; i++) {
                    if(i == ToySentIdent) continue;
                    if(one[i].ValueKind == JsonValueKind.Number && one[i].TryGetSingle(out var x) && float.IsFinite(x)) v[i] = x; else bad = true;
                }
                if(bad || v[0] < 0 || v[0] >= ToyKinds || v[1] is < 0 or > 1) continue;
                var edit = SignEditClamp(new SignEditData(new Vector3(v[11], v[12], v[13]), new Quaternion(v[14], v[15], v[16], v[17]), new Vector3(v[18], v[19], v[20]))) ?? SignEditData.None;
                var side = (int)v[1];
                edit = edit with { Swing = remote.Toys.ToySwing[side] };
                var spot = (int)v[26];
                remote.Toys.Toybox[side] = new ToySent {
                    Kind = (int)v[0], Side = side,
                    Color = Vector3.Clamp(new Vector3(v[2], v[3], v[4]), Vector3.Zero, Vector3.One), Accent = Vector3.Clamp(new Vector3(v[5], v[6], v[7]), Vector3.Zero, Vector3.One),
                    Length = Math.Clamp(v[8], 0.5f, 4f), Width = Math.Clamp(v[9], 0.5f, 4f), Vibe = Math.Clamp(v[10], 0f, 2f), Edit = edit,
                    Motion = v[21] != 0, Speed = Math.Clamp(v[22], 5f, 150f), DepthMin = Math.Clamp(v[23], 0f, 1f), DepthMax = Math.Clamp(v[24], 0.05f, 1f),
                    TargetIdent = one[ToySentIdent].GetString() is { Length: <= 96 } t ? t : string.Empty,
                    Spot = spot is >= 0 and <= 2 or ToySpotShaft ? spot : -1, End = v[27] < 0 ? -1 : 1, Fixed = v[28] != 0,
                    FixedAt = new Vector3(v[29], v[30], v[31]), FixedWay = new Vector3(v[32], v[33], v[34]), Flop = Math.Clamp(v[35], 0f, 2f),
                    Pattern = Math.Clamp((int)v[36], 0, ToyPatternNames.Length - 1), Clear = Math.Clamp(v[37], 0f, 0.85f), Arch = v[38] > 1.5f ? ToyFreeArch : Math.Clamp(v[38], 0f, 1f),
                };
            }
        remote.Toys.ToyAskTo = d.TryGetProperty("tya", out var asks) && asks.ValueKind == JsonValueKind.String && asks.GetString() is { Length: > 0 and <= 96 } asked ? asked : string.Empty;
        if(d.TryGetProperty("tyk", out var ok) && ok.ValueKind == JsonValueKind.Array)
            foreach(var one in ok.EnumerateArray())
                if(one.ValueKind == JsonValueKind.String && one.GetString() is { Length: > 0 and <= 96 } ident && remote.Toys.ToyboxOk.Count < 16) remote.Toys.ToyboxOk.Add(ident);
    }
}
