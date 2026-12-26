using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// DPS into a hand (left hand / right hand spots): the hand's owner's game takes hold of the shaft with that hand - the
// arm reaching it, the fingers round it as any grip on a penis (Hands.cs) - and strokes it up and down on its own, as
// fast and as much of the shaft as the owner has set. Pairs see the hand as they see any hand of theirs; a stroke
// coming back down: the giver maybe moans, their face reacts.
// On a woman with no shaft showing, the hand fingers her instead: down over her mound, rubbing her and curling a finger
// into her pussy (her DPS spot) by turns, as the user posed it - each in-out hers: her moan, her face.
public sealed partial class Plugin {
    // (each hand stroking: whose hands - yours, or in GPose anyone's - and which; whose shaft, the hold, how far into its stroke)
    private readonly Dictionary<(nint On, int Side), (nint From, HandHold Hold)> handDps = new();
    /// <summary>A hand DPS's hold is its own: the mouse neither takes that hand nor lets go of it. (Either way the DPS took it back the next frame,
    /// from weight 0: the hand left the shaft and came again.)</summary>
    private bool DpsHolds(HandHold? hold) {
        if(hold is { Releasing: false }) foreach(var going in handDps.Values) if(going.Hold == hold) return true;
        return false;
    }
    /// <summary>That hand of theirs is busy in a hand DPS.</summary>
    private bool DpsHasHand(nint on, int side) => handDps.TryGetValue((on, side), out var going) && !going.Hold.Releasing;
    /// <summary>...or one of yours that this press would send: nothing to walk over for.</summary>
    private bool DpsHasHandFor(Press p) => (SelfActor()?.Address ?? 0) is var me and not 0 &&
        (p.Pair != null ? DpsHasHand(me, 0) || DpsHasHand(me, 1) : DpsHasHand(me, HandForTheirs(me, p.Target, SlapSide(p.Button))));
    private readonly Dictionary<(nint On, int Side), double> handDpsPhase = ByAddress.Map<(nint On, int Side), double>(k => k.On);
    // (since when a hand's hold has been the wrong way for the body - fingering a shaft, stroking a pussy)
    private readonly Dictionary<(nint On, int Side), double> handDpsWrongSince = ByAddress.Map<(nint On, int Side), double>(k => k.On);

    /// <summary>The hands that hold for this one: yours; in GPose, another actor's kept set (GPose.cs).</summary>
    private HandHold?[]? HandSetOf(nint on, nint me) {
        if(on == me) return hands;
        // (GPose's actors - or, out of it, an actor of your own or a pet: no game of its own to hold for it)
        if(!Client.IsGPosing && !LocalOrPet(on)) return null;
        if(!gposeHands.TryGetValue(on, out var set)) gposeHands[on] = set = new HandHold?[2];
        return set;
    }
    // (every hand on a shaft in a hand DPS - yours or a pair's: where along it last frame, and which way it went)
    private readonly Dictionary<(nint From, nint On, int Which), (float Grip, int Way, float Speed, double MovedAt)> handStrokeSeen = ByAddress.Map<(nint From, nint On, int Which), (float Grip, int Way, float Speed, double MovedAt)>(k => k.From, k => k.On);
    // (every hand stroking a shaft now - the DPS here and pairs' strokes this game wasn't told of: moans and faces go by it;
    // Finger: fingering her)
    internal (nint From, nint On, int Which, bool Finger)[] handStrokesNow = Array.Empty<(nint, nint, int, bool)>();
    // (whoever has fingers really in her now - her moans wait for them)
    private HashSet<nint> fingersInNow = new();

    /// <summary>Whether a hand DPS on this one fingers them: no penis on them (read off their skin - PenisMode.cs: no
    /// penis is a pussy), not a Lalafell, not the test toy. Null: not known yet (their skin's being read still).</summary>
    private unsafe bool? Fingered(nint actor) {
        if(actor == 0 || PropShaftOf(actor) != null) return false;
        if(Pose(actor, out _) == null) return null;
        if(DrawnLalafell(actor)) return false;
        // (a pair's own, sent)
        if(actor != (SelfActor()?.Address ?? 0) && RemoteFor(actor) is { PenisMode: { } sent }) return sent == PenisNone;
        if(SaysHasPussy(actor)) return true;   // ("I have a pussy": yours, an actor's - known before the skin's read)
        RequestSkin(actor);
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done) return null;
        return PenisModeOf(actor) == PenisNone;
    }

    /// <summary>That hand DPS fingers (not strokes): on the butthole - or no penis there.</summary>
    private bool HandFingers(nint from, nint on, int which) => DpsHand(which) && (DpsAnal(from, on, which) || dpsFinger.Contains((from, on, which)) || Fingered(from) == true);

    /// <summary>For the words only (asked before the models are read): fingered - or, not known yet, a woman.</summary>
    private bool FingeredInWords(nint actor) => Fingered(actor) ?? (actor != 0 && DrawnFemale(actor) && !DrawnLalafell(actor));

    /// <summary>A DPS into their pussy (0) or butthole (1) right now.</summary>
    private bool HoleTaken(nint actor, int hole) {
        foreach(var d in dpsNow) if(d.On == actor && d.Which == hole) return true;
        return false;
    }

    /// <summary>(The DPS window) whether that hand DPS is fingering her.</summary>
    internal bool FingeringNow(nint from, nint on, int which) {
        foreach(var s in handStrokesNow) if(s.Finger && s.From == from && s.On == on && s.Which == which) return true;
        return false;
    }

    // (how much her pussy opens round two fingers: as a DPS's weight - HoleOpen.cs; at most half way)
    private const float FingerOpen = 0.5f;
    // (the middle fingertip this near where the hand's shape puts it (metres): in her)
    private const float FingerInWithin = 0.02f;

    /// <summary>A fingering hand, a left one, in her j_kosi's frame - centimetres, hers (x down her legs, -y her front, z her
    /// left): the wrist, the middle finger's knuckle, middle and last joints and tip; Forward the wrist to the knuckle, Palm
    /// the way the palm faces.</summary>
    internal readonly record struct FingerPose(Vector3 Wrist, Vector3 Knuckle, Vector3 Middle, Vector3 Last, Vector3 Tip, Vector3 Forward, Vector3 Palm) {
        /// <summary>Turned round her left (kosi z) about the wrist.</summary>
        public FingerPose Turned(float degrees) {
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees * MathF.PI / 180);
            var wrist = Wrist;
            Vector3 Round(Vector3 p) => wrist + Vector3.Transform(p - wrist, turn);
            return new(Wrist, Round(Knuckle), Round(Middle), Round(Last), Round(Tip), Vector3.Transform(Forward, turn), Vector3.Transform(Palm, turn));
        }
    }

    // (rubbing her: a standing clit rub captured in the game (pose 1 of three), the right hand mirrored. Its kosi frame
    // checked against a standing body now: shoulder (-29.6, -6.8, 9.8) against (-28.0, -7.1, 11.4), elbow (-5.3, -4.3, 15.1)
    // against (-4.1, -3.2, 17.5). Poses 2 and 3 don't fit: Ktisis turned kosi without its children)
    private static readonly FingerPose FingerRubbing = new(new(10.19f, -12.63f, 3.41f), new(16.67f, -9.59f, 1.00f), new(18.66f, -6.11f, 0.47f),
        new(18.90f, -4.06f, 0.47f), new(19.08f, -2.42f, 0.46f), new(0.858f, 0.402f, -0.319f), new(-0.420f, 0.907f, 0.014f));
    // (in her: the same hand turned 10 degrees about the wrist - the tip up into her and back along her slit)
    private static readonly FingerPose FingerInside = FingerRubbing.Turned(10f);
    // (a hand without the last joints' bones: the middle finger's bends at its knuckle, middle and last joints, degrees)
    private const float FingerKnuckleBend = 37f, FingerMiddleBend = 25f, FingerLastBend = 5f;

    // (the fingering hand's fingers as the user's own were - each joint's local turn, x y z w: the left from pose 2, the
    // right from pose 1; the index and middle are aimed after (FingeringHand), the rest stay so - ring and little lying
    // along, the thumb in. A joint not captured is left as the game has it)
    private static readonly (string Joint, Quaternion Local)[][] FingerHandLocals = {
        new (string, Quaternion)[] {
            ("j_oya_a", new(0.9716f, -0.1628f, 0.1350f, 0.1067f)), ("j_oya_b", new(0f, 0f, -0.2121f, 0.9773f)),
            ("j_hito_a", new(0.6655f, 0.2636f, -0.1202f, 0.6878f)), ("j_hito_b", new(0.0196f, 0.0646f, -0.2723f, 0.9598f)),
            ("j_naka_a", new(0.6364f, 0.1835f, -0.0702f, 0.7459f)), ("j_naka_b", new(0.0395f, 0.0252f, -0.6098f, 0.7911f)),
            ("j_kusu_a", new(0.6862f, 0.1767f, -0.2489f, 0.6603f)), ("j_kusu_b", new(0.0167f, 0.0108f, -0.2827f, 0.9590f)),
            ("j_ko_a", new(0.6473f, 0.1069f, -0.1603f, 0.7375f)), ("j_ko_b", new(0.0297f, 0.0354f, -0.3930f, 0.9184f)),
        },
        new (string, Quaternion)[] {
            ("j_oya_a", new(-0.9207f, 0.3444f, -0.0850f, 0.1631f)), ("j_oya_b", new(-0.0338f, -0.1040f, 0.1627f, 0.9806f)),
            ("j_hito_a", new(-0.6984f, 0.0271f, 0.1440f, 0.7006f)), ("j_hito_b", new(0.0156f, -0.0017f, -0.0063f, 0.9999f)), ("iv_hito_c", new(-0.0014f, 0.0435f, 0.1059f, 0.9934f)),
            ("j_naka_a", new(-0.6322f, -0.2342f, -0.1609f, 0.7208f)), ("j_naka_b", new(0.0125f, -0.0450f, -0.2143f, 0.9757f)), ("iv_naka_c", new(-0.0002f, 0.0112f, -0.0099f, 0.9999f)),
            ("j_kusu_a", new(-0.6764f, -0.1769f, -0.1886f, 0.6897f)), ("j_kusu_b", new(-0.0051f, 0.0296f, -0.2564f, 0.9661f)), ("iv_kusu_c", new(0.0002f, 0.0017f, -0.0257f, 0.9997f)),
            ("j_ko_a", new(-0.6889f, -0.0480f, -0.1151f, 0.7141f)), ("j_ko_b", new(-0.0140f, 0.0012f, -0.0057f, 0.9999f)), ("iv_ko_c", new(0.0031f, -0.0259f, 0.1358f, 0.9904f)),
        },
    };
    // (the body the shapes were posed on - the user's own: her KissUnit (n_hara's rest height over
    // CarryData.CarriedHipsHigh), measured in game 2026-12-12; 0 would take every race's as hers)
    private const float FingerShapeUnit = 1.0514f;
    // (...and how wide her pussy is, half across (m): the middle of what APE measures (4 to 10 mm) - not measured on her
    // own body yet. A measured one wider or narrower spreads the index off the middle finger as much more or less)
    private const float FingerShapeHalf = 0.007f;
    // (the index alongside the middle finger: aimed at its spots moved this far - toward her right, for the left hand: kosi z)
    private static readonly Vector3 FingerIndexBeside = new(0f, 0f, -1.2f);

    /// <summary>The fingers are in her (measured as posed, just now): only then does she open, as deep as they are.</summary>
    private bool FingersIn(HandHold hold) => hold.FingerIn && hold.FingerInFrame >= renderFrame - 3;

    /// <summary>The fingers have been in her within the last moment: her strokes and moans go by it (a tip just out at the
    /// shallow end, or curled off the line at the deep one, doesn't stop and start them every stroke). A hand not posed
    /// lately (a pair off the screen, too far off to pose): nothing measured - taken as in, as it always was.</summary>
    private bool FingersInLately(HandHold hold) => hold.FingerInFrame < renderFrame - 3 || clock.Elapsed.TotalSeconds - hold.FingerInAt < 0.7;

    /// <summary>How deep fingers are, that far into their in-out (0 just in .. 1 as deep as they go) - the same sum on every screen.</summary>
    internal static float FingerStroke(double phase) => 0.5f - 0.5f * MathF.Cos((float)phase);

    /// <summary>Her pussy's spot now (world): the entrance, the way in, and toward her front there, square to the way in
    /// (where her clit is - her own front, from her hips and spine: lying down, bent over, it's still hers).</summary>
    private unsafe bool FingerSpot(nint actor, DpsHole hole, out Vector3 at, out Vector3 way, out Vector3 up, int which = 0) {
        up = default;
        if(!DpsHoleWorld(actor, which, hole, out at, out way) || !Root(actor, out _, out var turn, out _)) return false;
        var pose = Pose(actor, out _);
        var body = HandBody(actor);
        var front = Vector3.UnitZ;
        if(Read(pose, BoneIndex(body, pose, "j_kosi"), out var pelvis, out _) && Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chest, out _) &&
           Read(pose, BoneIndex(body, pose, "j_asi_a_l"), out var hipLeft, out _) && Read(pose, BoneIndex(body, pose, "j_asi_a_r"), out var hipRight, out _))
            front = SafeNormal(Vector3.Cross(hipLeft - hipRight, chest - pelvis), Vector3.UnitZ);   // (model: left x up = front)
        var bodyFront = SafeNormal(Vector3.Transform(front, turn), Vector3.UnitZ);
        up = SafeNormal(bodyFront - way * Vector3.Dot(bodyFront, way), SafeNormal(Vector3.Transform(Vector3.UnitY, turn), Vector3.UnitY));
        return true;
    }

    /// <summary>The middle fingertip as posed (your model space): past the last joint 0.8 of the bone before it, or past the
    /// middle joint 1.1 of the first bone - the way that last joint's turned (<see cref="TipWay"/>: bent there too).</summary>
    internal static unsafe bool FingerTip(Body body, hkaPose* pose, int side, out Vector3 tip) {
        tip = default;
        var s = SideName[side];
        if(!Read(pose, BoneIndex(body, pose, $"j_naka_a_{s}"), out var knuckle, out var knuckleTurn) || !Read(pose, BoneIndex(body, pose, $"j_naka_b_{s}"), out var middle, out var middleTurn)) return false;
        if(Read(pose, BoneIndex(body, pose, $"iv_naka_c_{s}"), out var last, out var lastTurn)) tip = last + TipWay(middle, middleTurn, last, lastTurn) * 0.8f;
        else tip = middle + TipWay(knuckle, knuckleTurn, middle, middleTurn) * 1.1f;
        return true;
    }

    /// <summary>A finger's last bone's way on (no bone at its end): the bone before it, in that one's own turn, carried by
    /// the last one's - as long as the bone before.</summary>
    internal static Vector3 TipWay(Vector3 before, Quaternion beforeTurn, Vector3 at, Quaternion atTurn) =>
        Vector3.Transform(Vector3.Transform(at - before, Quaternion.Inverse(beforeTurn)), atTurn);

    /// <summary>Fingering: every finger as the user's own were (<see cref="FingerHandLocals"/>), then index and middle
    /// together, their joints aimed at the hand's shape's spots for them (your model space: the middle finger's middle joint,
    /// last joint and tip - <see cref="FingerPose"/>, blended between rubbing and in her - the index's moved by
    /// <paramref name="indexBeside"/>); a hand without the last joints' bones bent at its knuckles, middle and last joints
    /// instead (radians, toward the palm).</summary>
    private unsafe void FingeringHand(Body body, hkaPose* pose, int side, Vector3 middleAt, Vector3 lastAt, Vector3 tipAt, Vector3 indexBeside,
                                      float knuckleBend, float middleBend, float lastBend, HashSet<int> touched) {
        // (each joint's own turn set, in the order listed - a finger's from its knuckle out: each one under the one before)
        foreach(var (joint, local) in FingerHandLocals[side]) {
            var bone = BoneIndex(body, pose, $"{joint}_{SideName[side]}");
            if(bone < 0 || bone >= pose->Skeleton->ParentIndices.Length || !Read(pose, bone, out var jointAt, out var jointTurn) ||
               !Read(pose, pose->Skeleton->ParentIndices[bone], out _, out var parentTurn)) continue;
            var wanted = Quaternion.Normalize(parentTurn * local);
            RotateSubtree(body, pose, bone, jointAt, Quaternion.Normalize(wanted * Quaternion.Inverse(jointTurn)), touched);
        }
        if(!HandFrame(body, pose, side, out var f, out var n, out var sAxis)) return;
        var s = SideName[side];
        var mirror = side == 0 ? -1f : 1f;   // (+: the little finger's side, as the shapes have it)
        var hinge = SafeNormal(Vector3.Cross(f, n), sAxis);   // (the fingers' joints: they all bend round this, toward the palm)
        Vector3 Bent(float by) => f * MathF.Cos(by) + n * MathF.Sin(by);   // (the hand's line, bent that far toward the palm)
        // (the index alongside the middle one, leaning in a little against it)
        foreach(var (finger, lean, beside) in new[] { ("hito", 0.04f, indexBeside), ("naka", 0f, Vector3.Zero) }) {
            var knuckle = BoneIndex(body, pose, $"j_{finger}_a_{s}");
            var middle = BoneIndex(body, pose, $"j_{finger}_b_{s}");
            var last = BoneIndex(body, pose, $"iv_{finger}_c_{s}");
            var leanWay = sAxis * lean * mirror;
            if(!Read(pose, knuckle, out var at, out _) || !Read(pose, middle, out var next, out _)) continue;
            // (each joint at its spot, one after another - from its own knuckle: the hand's where the arm put it)
            if(Read(pose, last, out _, out _)) {
                RotateSubtree(body, pose, knuckle, at, FromTo(next - at, middleAt + beside - at), touched);
                if(!Read(pose, middle, out var bAt, out var bTurn) || !Read(pose, last, out var cAt, out _)) continue;
                RotateSubtree(body, pose, middle, bAt, FromTo(cAt - bAt, lastAt + beside - bAt), touched);
                if(!Read(pose, middle, out bAt, out bTurn) || !Read(pose, last, out cAt, out var cTurn)) continue;
                RotateSubtree(body, pose, last, cAt, FromTo(TipWay(bAt, bTurn, cAt, cTurn), tipAt + beside - cAt), touched);
                continue;
            }
            // (no last joint's bone: bent by the shape's angles - the knuckle aimed, the middle joint turned (it holds the rest))
            var first = Bent(knuckleBend);
            RotateSubtree(body, pose, knuckle, at, FromTo(next - at, SafeNormal(first + leanWay, first)), touched);
            if(middleBend + lastBend > 0.001f && Read(pose, middle, out var bendAt, out _))
                RotateSubtree(body, pose, middle, bendAt, Quaternion.CreateFromAxisAngle(hinge, middleBend + lastBend), touched);
        }
    }

    /// <summary>Where along the shaft a stroke is (0 base .. 1 last joint): the top just under the tip, the bottom as
    /// far down as the amount set takes it.</summary>
    private HandStroke HandStrokeOf(int side, Settings? of = null) {
        var c = of ?? config;   // (whose hand: yours - or a GPose actor's own settings)
        if(c.HandStrokes is not { Length: 2 } || c.HandStrokes[0] == null || c.HandStrokes[1] == null)
            c.HandStrokes = new[] { c.HandStrokes is { Length: > 0 } a && a[0] != null ? a[0] : new HandStroke(), c.HandStrokes is { Length: > 1 } b && b[1] != null ? b[1] : new HandStroke() };
        return c.HandStrokes[side];
    }

    internal static float HandStrokeGrip(double phase, float lowest, float amountSet) {
        const float top = 1.08f;   // (past the last joint: over the tip)
        var amount = Math.Clamp(amountSet, 0.1f, 1f);
        var bottom = MathF.Max(lowest, top - amount * 0.98f);
        return bottom + (top - bottom) * (0.5f - 0.5f * MathF.Cos((float)phase));
    }

    /// <summary>Every frame (UI): your hands in a hand DPS taken hold / stroking / let go; everyone's strokes counted.</summary>
    private void UpdateHandDps() {
        moanStrokeRates.Clear();
        var strokeTime = clock.Elapsed.TotalSeconds;
        var me = SelfActor()?.Address ?? 0;
        var dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.1f);
        // whose hands on whose shaft: yours (from the DPS with you) - in GPose, anyone's picked there
        using var lent1 = Spare.Map(out Dictionary<nint, nint[]> wanted);
        using var lent2 = Spare.Set(out HashSet<(nint On, int Side)> wantedAnal);   // (those on the butthole: fingering it, whatever's in front)
        if(me != 0 && config.Enabled && PenisZone >= 0)
            foreach(var (from, on, which, _) in dpsNow) {
                if(!DpsHand(which) || on == 0 || (on != me && !Client.IsGPosing && !LocalOrPet(on))) continue;
                if(!wanted.TryGetValue(on, out var both)) wanted[on] = both = new nint[2];
                both[which == DpsLeftHand ? 0 : 1] = from;
                if(DpsAnal(from, on, which)) wantedAnal.Add((on, which == DpsLeftHand ? 0 : 1));
            }
        // (the test toy in your hands: your own hands on it, as on a pair's - the one picked, or both)
        var toyActor = dpsPropHandActor;
        if(me != 0 && config.Enabled && PenisZone >= 0 && DpsPropInHands && toyActor != 0 && PropShaftOf(toyActor) != null && !Client.IsGPosing) {
            if(!wanted.TryGetValue(me, out var mine)) wanted[me] = mine = new nint[2];
            if(config.DpsToyHole != DpsPropRightHand && mine[0] == 0) mine[0] = toyActor;
            if(config.DpsToyHole != DpsPropLeftHand && mine[1] == 0) mine[1] = toyActor;
        }
        // (over - or someone else's now, or the hand's on something else: that hand lets go)
        // (her body changed under it - a shaft now, or none - for a moment: let go, taken again the other way (a blip -
        // a frame the shaft didn't read - changes nothing); a DPS into her pussy meanwhile: the fingers out at once)
        var clockNow = clock.Elapsed.TotalSeconds;
        using var lent3 = Spare.List(handDps.Keys, out var now3);
        foreach(var key in now3) {
            var was = handDps[key];
            var from = wanted.TryGetValue(key.On, out var w) ? w[key.Side] : 0;
            var set = !ObjectAlive(key.On) ? null : key.On == me ? hands : gposeHands.GetValueOrDefault(key.On);
            // (a pet not drawn as a person any more: no arm to pose down - its hold gone at once, not left there)
            var armless = set != null && HandSetOf(key.On, me) == null;
            var analWanted = wantedAnal.Contains(key);
            // (switched between the butthole and the front: taken again the other way, at once)
            if(was.From == from && (was.Hold.FingerWhich == 1) != analWanted) { handDpsWrongSince[key] = clockNow - 1; }
            else if(was.From == from && HandFingers(from, key.On, key.Side, analWanted) is { } finger) {
                if(finger == was.Hold.Finger) handDpsWrongSince.Remove(key);
                else handDpsWrongSince.TryAdd(key, clockNow);
            }
            var changed = was.From == from && ((handDpsWrongSince.TryGetValue(key, out var wrongSince) && clockNow - wrongSince > 0.4) || (was.Hold.Finger && HoleTaken(from, was.Hold.FingerWhich)));
            if(was.From == from && !changed && !armless && set != null && set[key.Side] == was.Hold && !was.Hold.Releasing) continue;
            if(set != null && set[key.Side] == was.Hold && !was.Hold.Releasing) { was.Hold.Releasing = true; LetPartGo(was.Hold); }
            if(armless && set![key.Side] == was.Hold) set[key.Side] = null;
            handDps.Remove(key);
            handDpsPhase.Remove(key);
            handDpsWrongSince.Remove(key);
        }
        foreach(var (on, both) in wanted) {
            var set = HandSetOf(on, me);
            if(set == null) continue;
            for(var side = 0; side < 2; side++) {
                var from = both[side];
                if(from == 0) continue;
                var key = (on, side);
                if(!handDps.ContainsKey(key)) {
                    Vector3 centre, outward, up;
                    float size;
                    // (not known yet whether she has a penis drawn: no hold till it is - never stroking her bare shaft bones; the
                    // butthole: fingered whatever's in front)
                    var anal = wantedAnal.Contains(key);
                    if(HandFingers(from, on, side, anal) is not { } finger) {
                        if(LoggingOn && renderFrame % 120 == 0) Log.Trace("hand dps", $"{Who(from)}'s models are being read - the {new OurText(SideName[side])} hand waits");
                        continue;
                    }
                    DpsHole? pussy = null;
                    if(PropShaftOf(from) is { } toy && toy.Points.Length >= 2) {
                        // (the test toy: taken round its middle)
                        centre = (toy.Points[0] + toy.Points[^1]) * 0.5f;
                        var along = SafeNormal(toy.Points[^1] - toy.Points[0], Vector3.UnitY);
                        up = Vector3.Transform(Vector3.UnitY, toy.Turn);
                        outward = SafeNormal(Vector3.Cross(along, Vector3.Transform(Vector3.UnitX, toy.Turn)), Vector3.UnitZ);
                        size = GripSize;
                    } else if(finger) {
                        // (no shaft: her pussy - not with a Lalafell's hand, not while a DPS is in it, and one hand in it only:
                        // the other can be in her butthole meanwhile)
                        var said = LoggingOn && renderFrame % 120 == 0;
                        if(DrawnLalafell(on)) continue;
                        if(HoleTaken(from, anal ? 1 : 0)) { if(said) Log.Trace("hand dps", $"{Who(from)}'s {(anal ? "butthole" : "pussy")} has a DPS in it - the {new OurText(SideName[side])} hand leaves it"); continue; }
                        if(handDps.TryGetValue((on, 1 - side), out var other) && other.From == from && other.Hold.Finger && other.Hold.FingerWhich == (anal ? 1 : 0)) {
                            if(said) Log.Trace("hand dps", $"{Who(on)}'s other hand is in {Who(from)} already - the {new OurText(SideName[side])} hand does nothing");
                            continue;
                        }
                        pussy = DpsHoleFor(from, anal ? 1 : 0);
                        if(!FingerSpot(from, pussy, out centre, out var inward, out up, anal ? 1 : 0)) {
                            if(said) Log.Warning($"[hand dps] {Who(from)}'s pussy not found for the {new OurText(SideName[side])} hand");
                            continue;
                        }
                        outward = -inward;
                        size = 1;
                    } else if(TargetFor(from, PenisZone, out var t)) {
                        centre = t.Centre;
                        outward = Vector3.Normalize(Vector3.Transform(t.Outward, t.RootRotation));
                        up = Vector3.Normalize(Vector3.Transform(t.BodyUp, t.RootRotation));
                        size = t.Size;
                    } else {
                        if(LoggingOn && renderFrame % 120 == 0) Log.Warning($"[hand dps] {Who(from)}'s penis not found for the {new OurText(SideName[side])} hand");
                        continue;
                    }
                    if(set[side] is { } before && !before.Releasing) { before.Releasing = true; LetPartGo(before); }
                    var hold = new HandHold {
                        Side = side, Actor = from, Zone = PenisZone, SurfaceWorld = centre,
                        OutwardWorld = outward, HasTarget = true,
                        UpWorld = up, Weight = 0, Size = size,
                        Finger = finger, FingerHole = pussy, FingerWhich = anal ? 1 : 0,
                    };
                    StartGrip(hold, centre);
                    set[side] = hold;
                    handDps[key] = (from, hold);
                    // (the second hand on a shaft the first already strokes: a little behind it)
                    handDpsPhase[key] = handDps.TryGetValue((on, 1 - side), out var first) && first.From == from && handDpsPhase.TryGetValue((on, 1 - side), out var firstAt) ? firstAt - (PatsOn(from) ? Math.PI : 0.9) : 0;   // (tapping: the hands take turns)
                    if(LoggingOn) Log.Trace("hand dps", $"{Who(on)}'s {new OurText(SideName[side])} hand {(finger ? "fingers" : "takes the penis of")} {Who(from)}");
                }
                var going = handDps[key];
                var stroke = HandStrokeOf(side, SettingsFor(on));
                var phase = handDpsPhase.TryGetValue(key, out var p) ? p : 0;
                // (your own climax, fingering yourself: quicker as it builds, slow after - SoloClimax.cs)
                // (your hand: as fast as its row in the DPS window has it now - set there by you or the one it's on; DpsRates.cs)
                var strokeSet = on == me && !Client.IsGPosing ? RateNow(side) : stroke.Speed;
                // (coming on: quicker - past 240 too, if it was at it already)
                var buildUp = on == me && from == me ? SoloStrokeSpeed(me) : 1f;
                var speedNow = Math.Clamp(Math.Clamp(strokeSet, 10f, 240f) * buildUp, 10f, 240f * MathF.Max(1f, buildUp));
                // (a flaccid penis: patted, not stroked - at the pats' own speed)
                going.Hold.PatMode = Math.Clamp(stroke.Motion, 0, 2);
                var patting = !going.Hold.Finger && PatsFor(from, going.Hold.PatMode);
                going.Hold.Pat = patting;
                if(patting) speedNow = Math.Clamp(stroke.PatSpeed, 20f, 200f);
                phase += dt * speedNow / 60.0 * Math.PI * 2;
                if(phase > Math.PI * 2) phase -= Math.PI * 2;
                handDpsPhase[key] = phase;
                // (both hands on the one shaft - not one of them fingering the butthole meanwhile)
                var two = both[0] != 0 && both[0] == both[1] && !(handDps.TryGetValue((on, 1 - side), out var otherHand) && otherHand.Hold.Finger);
                // (climaxing - your own hand on your own: down at the base, held there till it's over)
                var climaxHold = on == me && from == me && ClimaxHoldsHand && !going.Hold.Finger;
                if(climaxHold) { phase = 0; handDpsPhase[key] = 0; }
                // (...fingering yourself, coming: pushed in deep and held - in again on each wave)
                var heldAt = 0.0;
                var soloHold = on == me && from == me && going.Hold.Finger && SoloHoldPhase(me, out heldAt);
                if(soloHold) { phase = heldAt; handDpsPhase[key] = phase; }
                // (fingering: how deep - 0 just in .. 1 as deep as it goes)
                var gripWanted = going.Hold.Finger ? FingerStroke(phase) : StrokeUnderLips(from, going.Hold, StrokeGripAt(going.Hold, phase, stroke.Amount, two, side));
                if(patting) gripWanted = PatGrip;
                going.Hold.GripT = climaxHold || soloHold ? going.Hold.GripT + (gripWanted - going.Hold.GripT) * MathF.Min(1f, dt * 10f) : gripWanted;
                going.Hold.StrokeSpeed = speedNow;
                // (patting: how hard - sent as the stroke's amount, so a pair's screen pats as hard)
                going.Hold.StrokeAmount = Math.Clamp(patting ? stroke.PatStrength : stroke.Amount, 0.1f, 1f);
                going.Hold.StrokePhase = phase;
                going.Hold.StartT = going.Hold.GripT;
                going.Hold.GripGoal = float.NaN;
                // (moved off the shaft - or, fingering, off her pussy: its own, so a shaft's don't carry over)
                // (as far as the edit handles take them - HandDpsEdit.cs)
                const float reach = HandEditReach, turn = HandEditTurn;
                going.Hold.StrokeNudge = going.Hold.Finger ? new Vector2(Math.Clamp(stroke.FingerLeft, -reach, reach), Math.Clamp(stroke.FingerForward, -reach, reach))
                    : new Vector2(Math.Clamp(stroke.Left, -reach, reach), Math.Clamp(stroke.Up, -reach, reach));
                going.Hold.FingerHigh = going.Hold.Finger ? Math.Clamp(stroke.FingerHigh, -reach, reach) : 0f;
                // (tapping: its own offsets - left / right, up / down, in front / back)
                if(patting) {
                    going.Hold.StrokeNudge = new Vector2(Math.Clamp(stroke.PatLeft, -reach, reach), Math.Clamp(stroke.PatUp, -reach, reach));
                    going.Hold.FingerHigh = Math.Clamp(stroke.PatForward, -reach, reach);
                    going.Hold.PatTurn = new Vector3(Math.Clamp(stroke.PatTurn, -turn, turn), Math.Clamp(stroke.PatTilt, -turn, turn), Math.Clamp(stroke.PatRoll, -turn, turn));
                }
                // (the elbow's handle: swung round the arm's line, its own for each - as the wheel turns a hold's, sent as it)
                going.Hold.ElbowTwist = Math.Clamp(patting ? stroke.ElbowPat : going.Hold.Finger ? stroke.ElbowFinger : stroke.ElbowStroke, -HandEditElbow, HandEditElbow);
                // (stroking only: where it's gripped from, the thumb's end, how thick it's taken - none of it fingering)
                if(going.Hold.Finger) continue;
                going.Hold.GripFrom = Math.Clamp(stroke.From, 0, 2);
                going.Hold.StrokeThick = Math.Clamp(stroke.Thick, -0.02f, HandEditThick);
                going.Hold.ThumbToBase = stroke.Thumb == 1;
            }
        }
        // pairs' strokes: run on this screen, frame by frame, from their speed, length and where in it they are - not glided
        // after the spot they send ~10 times a second (smooth at any speed)
        foreach(var remote in remotes.Values)
            for(var side = 0; side < 2; side++) {
                if(remote.Hands[side] is not { Stroking: true, StrokeRunHere: true, Releasing: false } h) continue;
                // (their own climax, fingering themselves: coming - held deep here as on theirs)
                if(h.Finger && h.Actor == remote.Owner && SoloHoldPhase(remote.Owner, out var heldThere)) {
                    h.StrokePhase = heldThere;
                    h.StrokePhaseFix = 0;
                    h.GripT += (FingerStroke(heldThere) - h.GripT) * MathF.Min(1f, dt * 10f);
                    h.GripGoal = float.NaN;
                    continue;
                }
                var fix = h.StrokePhaseFix * Math.Min(1.0, dt * 3);
                h.StrokePhaseFix -= fix;
                h.StrokePhase += dt * h.StrokeSpeed / 60.0 * Math.PI * 2 + fix;
                h.StrokePhase -= Math.Floor(h.StrokePhase / (Math.PI * 2)) * Math.PI * 2;
                var two = remote.Hands[1 - side] is { Stroking: true, Finger: false, Releasing: false } o && o.Actor == h.Actor;
                h.GripT = h.Finger ? FingerStroke(h.StrokePhase) : h.Pat ? PatGrip : StrokeUnderLips(h.Actor, h, StrokeGripAt(h, h.StrokePhase, h.StrokeAmount, two, side));
                h.GripGoal = float.NaN;
            }
        // strokes - each one coming back down to the base end: the giver's moan, their face (whoever's hand it is)
        using var lent4 = Spare.Set(out HashSet<(nint, nint, int)> seen);
        // (the DPS here - and pairs' stroking hands this game doesn't know the DPS of: on themselves, say)
        using var lent5 = Spare.List(out List<(nint From, nint On, int Which)> strokes);
        foreach(var (from, on, which, _) in dpsNow) if(DpsHand(which)) strokes.Add((from, on, which));
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0) continue;
            foreach(var h in remote.Hands)
                if(h is { Stroking: true, Releasing: false } && h.Zone == PenisZone && !strokes.Contains((h.Actor, remote.Owner, h.Side == 0 ? DpsLeftHand : DpsRightHand)))
                    strokes.Add((h.Actor, remote.Owner, h.Side == 0 ? DpsLeftHand : DpsRightHand));
        }
        var counted = strokes.Count;
        using var lent6 = Spare.Set(out HashSet<(nint, nint, int)> fingering);
        using var lent7 = Spare.Set(out HashSet<nint> fingersIn);
        var toyTug = 0f;
        // (your hands on the test toy: stroking it too - but nobody moans for it, nothing's counted, no face for it)
        if(toyActor != 0 && me != 0)
            for(var side = 0; side < 2; side++)
                if(hands[side] is { Releasing: false } toyHold && toyHold.Actor == toyActor && toyHold.Zone == PenisZone) strokes.Add((toyActor, me, side == 0 ? DpsLeftHand : DpsRightHand));
        foreach(var (from, on, which) in strokes) {
            var key = (from, on, which);
            seen.Add(key);
            var side = which == DpsLeftHand ? 0 : 1;
            HandHold? hold = null;
            if(on == me) hold = hands[side];
            else if((Client.IsGPosing || LocalOrPet(on)) && gposeHands.TryGetValue(on, out var gposeSet)) hold = gposeSet[side];
            else if(RemoteFor(on) is { } remote) {
                // (that side's hand - both can be on the one: each its own)
                if(remote.Hands[side] is { Releasing: false } sided && sided.Actor == from && sided.Zone == PenisZone) hold = sided;
                else foreach(var h in remote.Hands) if(h is { Releasing: false } && h.Actor == from && h.Zone == PenisZone) { hold = h; break; }
            }
            if(hold == null || hold.Actor != from || hold.Zone != PenisZone) continue;
            var grip = hold.GripT;
            hold.Stroking = true;
            // (a flaccid penis - whoever's hand: patted here as on their screen; each pat as the palm comes down on it)
            hold.Pat = !hold.Finger && from != toyActor && PatsFor(from, hold.PatMode);
            if(hold.Pat) {
                if(PatLanded(key, hold.StrokePhase)) {
                    PatHit(from, on, hold);
                    if(me != 0 && mainConfig.StatsOn) {
                        if(from == me) { config.StatStrokesTaken++; statsUnsaved = true; }
                        else if(on == me) { config.StatStrokesGiven++; statsUnsaved = true; }
                    }
                }
                if(SpringFor(BodyFor(from), PenisZone) is { } patSpring) patSpring.Held = false;
                handStrokeSeen.Remove(key);
                continue;
            }
            patPhaseSeen.Remove(key);
            if(from == toyActor && toyActor != 0) {
                // (the toy: tugged by the hand - as a body's shaft is - but nobody moans, nothing's counted)
                if(handStrokeSeen.TryGetValue(key, out var toyLast)) {
                    var toyMoving = dt > 0 ? (grip - toyLast.Grip) / dt : 0f;
                    var toyEased = toyLast.Speed + (toyMoving - toyLast.Speed) * (1f - MathF.Exp(-dt * 4f));
                    toyTug += Math.Clamp(toyEased * 0.015f, -0.03f, 0.03f);
                    handStrokeSeen[key] = (grip, 0, toyEased, -1);
                } else handStrokeSeen[key] = (grip, 0, 0f, -1);
                continue;
            }
            // (the shaft moves as animated - not stilled where the hand took it; fingering her: no shaft)
            var spring = hold.Finger ? null : SpringFor(BodyFor(from), PenisZone);
            if(spring != null) spring.Held = false;
            if(hold.Finger) fingering.Add(key);
            if(hold.Finger && FingersInLately(hold)) fingersIn.Add(from);
            // (your toy: the hand down at the base - or the fingers deep - all the way in)
            if(!hold.Finger) ToyStrokeNote(from, on, which, MathF.Max(1.08f - grip, 0f) * MathF.Max(hold.ShaftLength, 0.05f));
            else if(FingersInLately(hold)) ToyStrokeNote(from, on, which, grip * 0.06f);
            if(handStrokeSeen.TryGetValue(key, out var last)) {
                var movedAt = MathF.Abs(grip - last.Grip) > .0001f ? strokeTime : last.MovedAt;
                // Ignore a held grip even if its configured speed is high.
                if(strokeTime - movedAt < .16 && float.IsFinite(hold.StrokeSpeed) && (!hold.Finger || FingersInLately(hold)))
                    moanStrokeRates[from] = MathF.Max(moanStrokeRates.GetValueOrDefault(from), hold.StrokeSpeed);
                var way = grip > last.Grip + 0.002f ? 1 : grip < last.Grip - 0.002f ? -1 : last.Way;
                // (fingering: each in-out at its deepest - on its way back out - and only with the fingers really in her)
                if(hold.Finger ? last.Way > 0 && way < 0 && FingersInLately(hold) : last.Way < 0 && way > 0) {
                    var speed = 0.4f + Math.Clamp(MathF.Abs(last.Speed) / 3f, 0f, 1.5f) * 0.6f;
                    MoanImpact(from, on, speed, hold.Finger ? grip : hold.StrokeAmount);
                    // (strokes: given - your hand on someone else's; received - any hand on yours, your own too)
                    if(me != 0 && mainConfig.StatsOn) {
                        if(from == me) { config.StatStrokesTaken++; statsUnsaved = true; }
                        else if(on == me) { config.StatStrokesGiven++; statsUnsaved = true; }
                    }
                }
                // the shaft tugged by the hand: bobbing with it, the harder the faster it goes
                var moving = dt > 0 ? (grip - last.Grip) / dt : 0f;
                var eased = last.Speed + (moving - last.Speed) * (1f - MathF.Exp(-dt * 4f));
                // (as a grab pulls it: its spring chases the pull - up as the hand goes to the tip, down as it comes back)
                if(spring != null && TargetFor(from, PenisZone, out var t)) {
                    var dir = hold.ShaftDirWorld.LengthSquared() > 1e-6f ? Vector3.Normalize(hold.ShaftDirWorld) : Vector3.UnitZ;
                    var up = hold.UpWorld - dir * Vector3.Dot(hold.UpWorld, dir);
                    up = up.LengthSquared() > 1e-6f ? Vector3.Normalize(up) : Vector3.UnitY;
                    var pull = up * Math.Clamp(eased * 0.015f, -0.03f, 0.03f) * MathF.Max(hold.ShaftScale, 0.5f);
                    var (offset, turn) = GrabRules.GrabTargets(spring.Zone, ToModel(pull, t), t.Outward, t.SpinAxis, t.Size, Strength * config.PullLimit);
                    spring.BendDir = t.Outward;
                    spring.BendUp = t.BodyUp;
                    GrabRules.ClampBend(ref turn, t.Outward, t.BodyUp);
                    spring.OffsetTarget = offset;
                    spring.TurnTarget = turn;
                }
                handStrokeSeen[key] = (grip, way, eased, movedAt);
            } else handStrokeSeen[key] = (grip, 0, 0f, -1);
        }
        using var lentNow = Spare.List(out List<(nint From, nint On, int Which, bool Finger)> now);
        for(var i = 0; i < counted; i++) now.Add((strokes[i].From, strokes[i].On, strokes[i].Which, fingering.Contains(strokes[i])));
        handStrokesNow = Spare.Same(handStrokesNow, now);
        if(!fingersInNow.SetEquals(fingersIn)) fingersInNow = new(fingersIn);
        dpsPropTug = toyTug;
        if(handStrokeSeen.Count > seen.Count) foreach(var k in handStrokeSeen.Keys) if(!seen.Contains(k)) handStrokeSeen.Remove(k);
        if(patPhaseSeen.Count > 0) foreach(var k in patPhaseSeen.Keys) if(!seen.Contains(k)) patPhaseSeen.Remove(k);
    }

    /// <summary>A point that far along a chain of joints (0 the first, 1 the last; past 1: on out along the end) - on a
    /// smooth curve through them, not straight from joint to joint - and which way the curve runs there.</summary>
    internal static bool ShaftCurveAt(IReadOnlyList<Vector3> points, float t, out Vector3 at, out Vector3 dir) {
        at = dir = default;
        var n = points.Count;
        if(n < 2) return false;
        var lengths = new float[n];
        for(var i = 1; i < n; i++) lengths[i] = lengths[i - 1] + Vector3.Distance(points[i - 1], points[i]);
        var total = lengths[n - 1];
        if(total < 1e-5f) return false;
        var want = total * t;
        if(want >= total) {
            // (past the last joint: straight on, the way the curve ends)
            var endDir = SafeNormal(points[n - 1] - points[n - 2], Vector3.UnitZ);
            if(n >= 3) endDir = SafeNormal(endDir * 1.5f - SafeNormal(points[n - 2] - points[n - 3], endDir) * 0.5f, endDir);
            dir = endDir;
            at = points[n - 1] + endDir * (want - total);
            return true;
        }
        var seg = 0;
        while(seg < n - 2 && want > lengths[seg + 1]) seg++;
        var piece = MathF.Max(lengths[seg + 1] - lengths[seg], 1e-6f);
        var u = Math.Clamp((want - lengths[seg]) / piece, 0f, 1f);
        var p1 = points[seg];
        var p2 = points[seg + 1];
        var p0 = seg > 0 ? points[seg - 1] : 2 * p1 - p2;
        var p3 = seg + 2 < n ? points[seg + 2] : 2 * p2 - p1;
        var a = -p0 + 3 * p1 - 3 * p2 + p3;
        var b = 2 * p0 - 5 * p1 + 4 * p2 - p3;
        var c = -p0 + p2;
        at = 0.5f * (2 * p1 + c * u + b * u * u + a * u * u * u);
        dir = SafeNormal(0.5f * (c + 2 * b * u + 3 * a * u * u), SafeNormal(p2 - p1, Vector3.UnitZ));
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    /// <summary>(The bone update, after the shaft's been posed this frame) where the hand holds it now and which way
    /// it runs there (world) - so a stroking hand rides the shaft as drawn this very frame, not as it was the last.</summary>
    private unsafe bool StrokeShaftNow(nint actor, int chain, float grip, out Vector3 at, out Vector3 dir, out int used) {
        at = dir = default;
        used = -1;
        if(PenisZone < 0 || ZoneDef.All[PenisZone].Chains is not { } chains || !ObjectAlive(actor)) return false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(actor);
        for(var c = 0; c < chains.Length; c++) {
            if(chain >= 0 && c != chain) continue;
            if(ShaftJoints(actor, c, chains[c], body, pose, rootAt, rootTurn, rootScale) is { } points && ShaftCurveAt(points, grip, out at, out dir)) { used = c; return true; }
        }
        return false;
    }

    /// <summary>A stroking hand's spot on the shaft eased from one frame to the next - in the shaft owner's own frame, so
    /// it follows them walking or turning at once and only its own little hops along the shaft are smoothed out.</summary>
    private void SmoothStroke(HandHold hold, Vector3 at, Vector3 dir, float dt) {
        if(!Root(hold.Actor, out var rootAt, out var rootTurn, out var rootScale)) { hold.GripPointWorld = at; hold.ShaftDirWorld = dir; return; }
        var undo = Quaternion.Inverse(rootTurn);
        var size = MathF.Max(rootScale.Y, 0.01f);
        var localAt = Vector3.Transform(at - rootAt, undo) / size;
        var localDir = Vector3.Transform(dir, undo);
        // (only the way it runs is eased - lightly; where it is, never: the shaft moves with the animation, and an eased
        // spot trails behind it, off the shaft)
        if(!hold.StrokeKnown || Vector3.Dot(hold.StrokeDir, localDir) < 0.5f) hold.StrokeDir = localDir;
        else hold.StrokeDir = SafeNormal(hold.StrokeDir + (localDir - hold.StrokeDir) * (1f - MathF.Exp(-Math.Clamp(dt, 0f, 0.1f) * 30f)), localDir);
        hold.StrokeAt = localAt;
        hold.StrokeKnown = true;
        hold.GripPointWorld = rootAt + Vector3.Transform(hold.StrokeAt * size, rootTurn);
        hold.ShaftDirWorld = SafeNormal(Vector3.Transform(hold.StrokeDir, rootTurn), dir);
        DemoStrokeNote(hold);
    }

    /// <summary>A stroke on a shaft that's in someone's mouth too: the hand kept below the lips - its stroke squeezed into
    /// what's left out of the mouth (all the way in: held at the base).</summary>
    private float StrokeUnderLips(nint shaftOwner, HandHold hold, float grip) {
        var length = MathF.Max(hold.ShaftLength, 0.05f);
        var top = float.NaN;
        try {
            foreach(var (f, o, w, _) in dpsNow) {
                if(f != shaftOwner || w != 2 || o == 0 || OralOnPussy(f, o) || DpsAnal(f, o, 2)) continue;
                // (how far in it is - the bend's, last frame; not known yet: about half)
                var inside = mouthStates.TryGetValue(o, out var m) && m.LastIn >= 0 ? m.LastIn : length * 0.5f;
                var handHalf = Math.Clamp(0.05f / length, 0.06f, 0.3f);
                top = Math.Clamp((length - inside) / length - handHalf, 0f, 1.08f);
                break;
            }
        } catch(InvalidOperationException) { }   // (the mouths' list changed under us: as it was)
        if(float.IsNaN(top)) return grip;
        var lowest = Math.Clamp(0.065f / length, GripMin + 0.03f, 0.6f);
        if(top <= lowest) return lowest;
        return lowest + (grip - lowest) * (top - lowest) / (1.08f - lowest);
    }

    /// <summary>Where along the shaft a stroking hand is, that far into its stroke - the same sum on every screen.</summary>
    internal static float StrokeGripAt(HandHold hold, double phase, float amount, bool two, int side) {
        // (never down against the body: the hand's middle half a hand and a bit from the base)
        var lowest = Math.Clamp(0.065f / MathF.Max(hold.ShaftLength, 0.05f), GripMin + 0.03f, 0.6f);
        // (both hands on the one shaft: the left one's strokes stop a hand's width short of the bottom, the right's a
        // hand's width short of the top - each its own speed and length, never on top of each other)
        var handWidth = Math.Clamp(0.09f / MathF.Max(hold.ShaftLength, 0.05f), 0.12f, 0.45f);
        if(two && side == 1) return MathF.Max(lowest, HandStrokeGrip(phase, lowest + handWidth, amount) - handWidth);
        return HandStrokeGrip(phase, two ? MathF.Min(lowest + handWidth, 0.9f) : lowest, amount);
    }


    /// <summary>Whether a hand fingers them (true) or takes a shaft (false); null - their models not read yet. Tapping
    /// picked for that hand: the shaft, whatever their body's read as (a flaccid one not found, say).</summary>
    private bool? HandFingers(nint from, nint on, int side, bool anal) =>
        anal ? true : HandStrokeOf(side, SettingsFor(on)).Motion == 2 ? false : Fingered(from);

    /// <summary>(The DPS tiles' part picker) your hand's way on a penis: 0 by itself, 1 stroked, 2 tapped.</summary>
    internal int HandMotionOf(int which) => HandStrokeOf(which == DpsLeftHand ? 0 : 1).Motion;
    /// <summary>(The part picker) the hand's yours: on their shaft (the bottom row - theirs into your hand), or on yourself.
    /// (The top row with someone targeted is their hand on yours: theirs to pick.)</summary>
    internal bool HandIsMine(bool bottom) {
        var me = Objects.LocalPlayer?.Address ?? 0;
        var target = Targets.Target?.Address ?? 0;
        return bottom || target == 0 || target == me;
    }
    internal void SetHandMotion(int which, int motion) {
        var set = HandStrokeOf(which == DpsLeftHand ? 0 : 1);
        if(set.Motion == motion) return;
        set.Motion = motion;
        Save();
    }
    private static readonly string[] HandThumbWays = { "The tip", "The base" };
    private static readonly string[] HandStrokeFroms = { "The side", "The top", "Underneath" };

    /// <summary>(The DPS window) your hand's strokes: how fast, how much of the shaft.</summary>
    private int handsPicked;   // (the Hands dropdown: which hand's settings - 0 left, 1 right)

    private readonly int[] handsModeWas = new int[2];   // (what each hand was doing last time its settings were drawn: 0 nothing, 1 fingering, 2 stroking)

    internal bool HandDpsSettings(Settings config, float scale) {
        var changed = false;
        // (one dropdown for both hands: Left | Right picked at its top - the ones stroking lit green)
        var used = new bool[2];
        var fingering = new bool[2];
        var patting = new bool[2];
        foreach(var (key, going) in handDps) if(key.Side is 0 or 1) { used[key.Side] = true; if(going.Hold.Finger) fingering[key.Side] = true; if(going.Hold.Pat) patting[key.Side] = true; }
        var green = new Vector4(0.18f, 0.55f, 0.25f, 1f);
        if(!optionsWindow.DpsSection(0, "Hands##handdpshead", used[0] || used[1], green)) return false;
        for(var pick = 0; pick < 2; pick++) {
            if(pick == 1) ImGui.SameLine(0, 0);
            var on = handsPicked == pick;
            var colour = used[pick] ? green : on ? new Vector4(0.75f, 0.25f, 0.55f, 0.85f) : new Vector4(0.25f, 0.25f, 0.28f, 1f);
            ImGui.PushStyleColor(ImGuiCol.Button, on ? colour : colour * new Vector4(0.7f, 0.7f, 0.7f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, colour * new Vector4(1.15f, 1.15f, 1.15f, 1f));
            if(ImGui.Button(pick == 0 ? "Left##handspick" : "Right##handspick", new Vector2(70 * scale, 0))) handsPicked = pick;
            ImGui.PopStyleColor(2);
        }
        {
            var side = handsPicked;
            var set = HandStrokeOf(side);
            ImGui.PushID(side == 0 ? "lefthand" : "righthand");
            var width = MathF.Min(200 * scale, ImGui.CalcItemWidth());   // (no wider than the pane it's in leaves room for the words)
            ImGui.SetNextItemWidth(width);
            changed |= ImGui.SliderFloat("Speed", ref set.Speed, 10f, 240f, "%.0f a minute");
            changed |= ResetIconOf(set, HandStrokeDefault, "Speed");
            var amount = set.Amount * 100f;
            ImGui.SetNextItemWidth(width);
            if(ImGui.SliderFloat("Amount", ref amount, 10f, 100f, "%.0f%% of it")) { set.Amount = amount / 100f; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("On a shaft: how much of it the strokes take.\nOn a pussy: from rubbing her (low) to the fingers in (high).");
            changed |= ResetIconOf(set, HandStrokeDefault, "Amount");
            // (fingering / stroking: each its own dropdown - the one the hand's doing now opened as it starts, and lit)
            var mode = !used[side] ? 0 : fingering[side] ? 1 : patting[side] ? 3 : 2;
            var turned = mode != 0 && mode != handsModeWas[side];
            handsModeWas[side] = mode;
            // fingering: the hand moved off her pussy - its own, apart from a shaft's
            if(turned) ImGui.SetNextItemOpen(mode == 1);
            if(mode == 1) ImGui.PushStyleColor(ImGuiCol.Text, OptionsWindow.SoundLit);
            var fingerOpen = ImGui.TreeNode("Fingering##handfinger");
            if(mode == 1) ImGui.PopStyleColor();
            if(fingerOpen) {
            var fingerLeft = set.FingerLeft * 100f;
            ImGui.SetNextItemWidth(width);
            if(ImGui.SliderFloat("Left / right##finger", ref fingerLeft, -5f, 5f, "%.1f cm")) { set.FingerLeft = fingerLeft / 100f; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("Toward her left (+) or her right (-).");
            changed |= ResetIconOf(set, HandStrokeDefault, "FingerLeft");
            var fingerHigh = set.FingerHigh * 100f;
            ImGui.SetNextItemWidth(width);
            if(ImGui.SliderFloat("Up / down##finger", ref fingerHigh, -5f, 5f, "%.1f cm")) { set.FingerHigh = fingerHigh / 100f; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("Up her body (+) or down, toward her feet (-).");
            changed |= ResetIconOf(set, HandStrokeDefault, "FingerHigh");
            var fingerForward = set.FingerForward * 100f;
            ImGui.SetNextItemWidth(width);
            if(ImGui.SliderFloat("Forward / back##finger", ref fingerForward, -5f, 5f, "%.1f cm")) { set.FingerForward = fingerForward / 100f; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("Toward her front (+) or her back (-).");
            changed |= ResetIconOf(set, HandStrokeDefault, "FingerForward");
            ImGui.TreePop();
            }
            if(turned) ImGui.SetNextItemOpen(mode == 2);
            if(mode == 2) ImGui.PushStyleColor(ImGuiCol.Text, OptionsWindow.SoundLit);
            var strokeOpen = ImGui.TreeNode("Stroking##handstroke");
            if(mode == 2) ImGui.PopStyleColor();
            if(strokeOpen) {
            ImGui.SetNextItemWidth(width);
            changed |= ImGui.Combo("Grip from", ref set.From, HandStrokeFroms, HandStrokeFroms.Length);
            if(ImGui.IsItemHovered()) PluginTip.Text("Stroking only.");
            changed |= ResetIconOf(set, HandStrokeDefault, "From");
            ImGui.SetNextItemWidth(width);
            changed |= ImGui.Combo("Thumb toward", ref set.Thumb, HandThumbWays, HandThumbWays.Length);
            if(ImGui.IsItemHovered()) PluginTip.Text("Stroking only.");
            changed |= ResetIconOf(set, HandStrokeDefault, "Thumb");
            var left = set.Left * 100f;
            ImGui.SetNextItemWidth(width);
            if(ImGui.SliderFloat("Left / right", ref left, -10f, 10f, "%.1f cm")) { set.Left = left / 100f; changed = true; }
            changed |= ResetIconOf(set, HandStrokeDefault, "Left");
            var up = set.Up * 100f;
            ImGui.SetNextItemWidth(width);
            if(ImGui.SliderFloat("Up / down", ref up, -10f, 10f, "%.1f cm")) { set.Up = up / 100f; changed = true; }
            changed |= ResetIconOf(set, HandStrokeDefault, "Up");
            var thick = set.Thick * 100f;
            ImGui.SetNextItemWidth(width);
            if(ImGui.SliderFloat("Thickness", ref thick, -2f, 4f, "%+.1f cm")) { set.Thick = thick / 100f; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("Stroking only.");
            changed |= ResetIconOf(set, HandStrokeDefault, "Thick");
            ImGui.TreePop();
            }
            // a flaccid penis: patted from above instead - its own speed and how hard
            if(turned) ImGui.SetNextItemOpen(mode == 3);
            if(mode == 3) ImGui.PushStyleColor(ImGuiCol.Text, OptionsWindow.SoundLit);
            var patOpen = ImGui.TreeNode("Tapping##handpat");
            if(mode == 3) ImGui.PopStyleColor();
            if(ImGui.IsItemHovered()) PluginTip.Text("On a flaccid penis the hand taps it instead of stroking.");
            if(patOpen) {
            ImGui.SetNextItemWidth(width);
            changed |= ImGui.SliderFloat("Speed##pat", ref set.PatSpeed, 20f, 200f, "%.0f a minute");
            changed |= ResetIconOf(set, HandStrokeDefault, "PatSpeed");
            var patHard = set.PatStrength * 100f;
            ImGui.SetNextItemWidth(width);
            if(ImGui.SliderFloat("Strength##pat", ref patHard, 10f, 100f, "%.0f%%")) { set.PatStrength = patHard / 100f; changed = true; }
            changed |= ResetIconOf(set, HandStrokeDefault, "PatStrength");
            var patLeft = set.PatLeft * 100f;
            ImGui.SetNextItemWidth(width);
            if(ImGui.SliderFloat("Left / right##pat", ref patLeft, -10f, 10f, "%.1f cm")) { set.PatLeft = patLeft / 100f; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("Toward their left (+) or their right (-).");
            changed |= ResetIconOf(set, HandStrokeDefault, "PatLeft");
            var patUp = set.PatUp * 100f;
            ImGui.SetNextItemWidth(width);
            if(ImGui.SliderFloat("Up / down##pat", ref patUp, -10f, 10f, "%.1f cm")) { set.PatUp = patUp / 100f; changed = true; }
            changed |= ResetIconOf(set, HandStrokeDefault, "PatUp");
            var patForward = set.PatForward * 100f;
            ImGui.SetNextItemWidth(width);
            if(ImGui.SliderFloat("Forward / back##pat", ref patForward, -5f, 5f, "%.1f cm")) { set.PatForward = patForward / 100f; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("Further out in front of them (+) or closer (-).");
            changed |= ResetIconOf(set, HandStrokeDefault, "PatForward");
            ImGui.SetNextItemWidth(width);
            changed |= ImGui.SliderFloat("Turn##pat", ref set.PatTurn, -90f, 90f, "%.0f\u00b0");
            if(ImGui.IsItemHovered()) PluginTip.Text("Round them: the hand comes more from their left (+) or their right (-).");
            changed |= ResetIconOf(set, HandStrokeDefault, "PatTurn");
            ImGui.SetNextItemWidth(width);
            changed |= ImGui.SliderFloat("Tilt##pat", ref set.PatTilt, -60f, 60f, "%.0f\u00b0");
            if(ImGui.IsItemHovered()) PluginTip.Text("The fingers toward them (+) or away (-).");
            changed |= ResetIconOf(set, HandStrokeDefault, "PatTilt");
            ImGui.SetNextItemWidth(width);
            changed |= ImGui.SliderFloat("Roll##pat", ref set.PatRoll, -90f, 90f, "%.0f\u00b0");
            if(ImGui.IsItemHovered()) PluginTip.Text("The hand rolled round its fingers.");
            changed |= ResetIconOf(set, HandStrokeDefault, "PatRoll");
            ImGui.TreePop();
            }
            ImGui.PopID();
        }
        return changed;
    }
}
