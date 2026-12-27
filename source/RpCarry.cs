using System;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// A cigarette, a vape, a glass in a hand: the hand picked once and left alone, turned with the chest and not with the head, taken
// to the lips and back on one path and one clock, and the little there is in an arm that only holds something. The motion itself:
// RpMotion.cs, the arms: RpMotionData.cs ("Rp prop animations"). Here: from a prop, a body and how you've moved the hand to that,
// and back. All in the arm's own frame (HandPlace's: the left arm, metres of it).
internal sealed partial class PropHands {
    /// <summary>The arm for it: through a straw it's held lower.</summary>
    internal static PropArms.Row RpArmRow(Prop p) {
        if(p.Grasp > 0) return PropArms.All[p.Type] with { Held = RpTopArms[p.Grasp - 1] };
        // (gripped round its body: one by its handle's held as a glass of its kind is)
        var type = p.AsGripped == null ? RpKeptType(p) : RpHowOf(p.Type, p.Rig) is { Turned: not null } ? "rp_highball" : p.Type;
        return p.ByStraw && PropArms.All.TryGetValue(type + ".straw", out var by) ? by : PropArms.All[type];
    }
    internal static bool RpCarries(Prop p) => p.Side != null && p.ByHand && (p.AsGripped != null || PropArms.All.ContainsKey(p.Grasp > 0 ? p.Type : RpKeptType(p)));

    /// <summary>An arm carrying something, this moment: the body it's on and what's asked of it.</summary>
    internal readonly record struct RpBodyNow(Vector3 Shoulder, Quaternion Chest, float Outward, float ToTable, SlappyProps.Pose Lips, Vector3 Arm, double Time, SlappyProps.Pose? Stand = null);   // (Stand: where it's to go back to, the world's)

    internal sealed class RpCarry(Grips grips) {
        private const float D = MathF.PI / 180;
        internal readonly PropMotion Motion = new();
        private PropLife? life;
        /// <summary>What the hand shakes by just now (RpJittery.cs).</summary>
        internal Vector3 Shakes;
        private string type = string.Empty;
        private (float Palm, float Size, RpHandForm? Form) worked;
        private int pushed;
        internal RpGripped? HeldBy, LipsBy;
        private RpHandGrip held, atLips;
        private SlappyProps.Pose standAt;
        private PropMouth mouth;
        private readonly float[] arm = new float[HandPlace.Joints];
        private readonly Ape.Posing.ArmGuideDriver placed = new(HandPlace.Guide);      // (moved by its handle: its elbow as a sign's or a toy's goes, eased all the way)
        private SignEditData shown = SignEditData.None;    // (how you've moved it, as it's got to: a jump of it - a reset - gone over to)
        private float settles;                             // (just moved: the hand's still under the mouse)
        private Vector3 heldUp = Vector3.UnitY, spotOff;   // (what the solver's wrist didn't give of what was asked: that's kept to)
        private Quaternion handOff = Quaternion.Identity, kept = Quaternion.Identity;   // (kept: the prop's own turn in the hand)
        private float standing;                            // (held where it stands, not where it's only held: so much)
        private float round, roundTo;                      // (turned further than a wrist goes: the hand's gone round what it holds, by so much)
        private bool toLips, taking;                       // (taking: out of a pack - there instead of to the lips)
        private bool straw, lid;                           // (it's drunk through one; up through a lid)
        // (the arm at the pack, and which side of the cigarette its hand's on: worked out with the pack's own - PropScene.PackSpot)
        private static readonly float[] TakeArm = { 0, 0, 0, .0052f, .0873f, -.4522f, .4001f, .4699f, 1.9055f, -.2199f, .1834f, -.0019f };
        private static readonly Vector3 TakeSide = new(-.76f, .41f, -.50f);
        private float since, tipped;
        // (this moment's)
        internal Vector3 Wrist, Fingers, Palm, Elbow, Up, Side, Spot;
        internal Quaternion Collar = Quaternion.Identity;
        internal float Travel => Motion.Travel;
        internal bool Fresh { get; private set; } = true;

        private static float Ease(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

        /// <summary>Up and side of a prop as a turn (the chest's frame).</summary>
        internal static Quaternion Turned(Vector3 up, Vector3 side) {
            up = SafeNormal(up, Vector3.UnitY);
            side = SafeNormal(side - up * Vector3.Dot(side, up), RpAcross(up, Vector3.UnitX, Vector3.UnitZ));
            return Basis(side, Vector3.Cross(up, side), up);
        }

        internal void Step(float dt, Prop p, SignEditData edit, RpHandForm form, float palm, uint seed, float much, in RpBodyNow b) {
            dt = Math.Clamp(dt, .0005f, .1f);
            var (o, toTable) = (b.Outward, b.ToTable);
            var row = RpArmRow(p);
            var smoke = p.Rig.Kind == "smoke";
            var glass = p.Rig.Kind == "drink";
            var back = Quaternion.Inverse(b.Chest);
            Vector3 Own(Vector3 world) => PlacedHands.OwnSide(Vector3.Transform(world, back), o);

            // how it's held, in this hand
            var other = type != RpKeptType(p);
            var takes = p.Goal != null || taking && Motion.Travel > 0;
            // (one that\'s burning down: a millimetre further on in the fingers)
            var further = (int)(p.Pushed * 1000) != pushed;
            pushed = (int)(p.Pushed * 1000);
            var again = other || further || straw != p.ByStraw || lid != ((p.Tops & Top.Lid) != 0) || takes != taking || worked.Size != p.Size || worked.Form != form || MathF.Abs(palm - worked.Palm) > .01f * palm;
            taking = takes;
            straw = p.ByStraw;
            lid = (p.Tops & Top.Lid) != 0;
            if(again) {
                var how = RpKeptHow(p);
                var (inHand_, atMouth) = smoke ? RpSmokeHolds(how, p.Pose) : p.Grasp > 0 ? (how, RpHowOf(p.Type, p.Rig)) : (how, how);
                HeldBy = grips.For(inHand_, form, palm, p.Size, p.Rig.Anchor.Z);
                LipsBy = taking ? grips.For(RpPluckOf(RpHowOf(p.Type, p.Rig)), form, palm, p.Size, p.Rig.Anchor.Z) : atMouth == inHand_ ? HeldBy : grips.For(atMouth, form, palm, p.Size, p.Rig.Anchor.Z);
                if(glass && !taking && RpNearNeck(p, atMouth, HandPlace.Arm / toTable) is { Up: > 0 } neck) {
                    var by = grips.For(neck.How, form, palm, p.Size, p.Rig.Anchor.Z);
                    LipsBy = by with { At = by.At - by.Axis * (neck.Up / palm) };
                }
                RpHandGrip Of(RpGripped g) => new(g.At * (palm * toTable), g.Axis, g.Side);
                (held, atLips) = (Of(HeldBy), Of(LipsBy));
                var size = p.Size * b.ToTable;
                // (a glass: its rim, the nearest of it. A bottle: the lips over its opening - off one edge of a neck so narrow it flipped to the other)
                mouth = taking ? default : straw ? new(GlassTops.StrawMouth(p.Rig, p.Tops).Along * size, GlassTops.StrawMouth(p.Rig, p.Tops).Out * size) : glass ? new((p.Rig.Rim[2] - p.Rig.Anchor.Z) * size, p.Rig.Cap.Length > 0 ? 0 : p.Rig.Wall[^1][1] * size) : new((p.Rig.Mouth.Length == 3 ? p.Rig.Mouth[2] + p.Pushed - p.Rig.Anchor.Z : 0) * size, 0);
                (type, worked) = (RpKeptType(p), (palm, p.Size, form));
            }
            if(other) life = new PropLife(seed, smoke ? PropLife.Kind.Smoke : glass ? PropLife.Kind.Glass : PropLife.Kind.Other);
            // the arm it's held with: once - and as you've moved it, just there
            var was = shown;
            var jump = Vector3.Distance(shown.Move, edit.Move) + .3f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(shown.Turn, edit.Turn)), 0, 1));
            if(other || jump < 2e-4f) shown = edit with { Elbow = Vector3.Zero, Swing = 0 };
            else {
                var k = 1 - MathF.Exp(-dt * (jump > .08f ? 11 : 30));
                shown = new SignEditData(Vector3.Lerp(shown.Move, edit.Move, k), Quaternion.Normalize(Quaternion.Slerp(shown.Turn, edit.Turn, k)), Vector3.Zero, 0);
            }
            var moved = other || shown.Move != was.Move || shown.Turn != was.Turn;
            var stood = standing;
            standing = b.Stand == null ? MathF.Max(0, standing - dt / .5f) : other ? 1 : MathF.Min(1, standing + dt / .4f);
            if(b.Stand is { } stands) standAt = stands;
            settles = moved && !other ? .3f : MathF.Max(0, settles - dt);
            static bool None(in SignEditData e) => e.Move == Vector3.Zero && 1 - MathF.Abs(e.Turn.W) < 1e-6f;
            if(again || moved || standing > 0 || stood > 0 || !None(shown) && (settles > 0 || !placed.Settled || round != roundTo)) {
                var at = HandPlace.Guide.Pose(row.Held);
                var (spot, up, side) = held.In(at.Wrist, at.Fingers, at.Palm);
                // (its front ahead - a flat one's under the thumb)
                var press = p.Rig.Kind == "vape" ? at.Fingers * RpPress.X + at.Palm * RpPress.Y : -Vector3.UnitZ;
                Vector3 upNow = PlacedHands.OwnSide(up, o), behind = PlacedHands.OwnSide(press, o);
                behind = SafeNormal(behind - upNow * Vector3.Dot(behind, upNow), RpAcross(upNow, Vector3.UnitX, Vector3.UnitZ));
                kept = Quaternion.Normalize(Quaternion.Inverse(Turned(upNow, PlacedHands.OwnSide(side, o))) * Basis(Vector3.Cross(behind, upNow), behind, upNow));
                if(p.AsGripped is { } roll) kept = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, roll);
                else if(RpHowOf(p.Type, p.Rig).Turned is { } turned) kept = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (o > 0 ? turned : 180 - turned) * D);
                else if(p.Rig.Can) {
                    // (the hole in its lid, its front, is what comes to the lips: the lowest of it there, the near side)
                    Vector3 upThere = PlacedHands.OwnSide(row.Up, o), far = RpAcross(upThere, Vector3.UnitZ, Vector3.UnitY);
                    kept = Quaternion.Normalize(Quaternion.Inverse(Turned(upThere, PlacedHands.OwnSide(row.Side, o))) * Basis(Vector3.Cross(far, upThere), far, upThere));
                }
                if(None(shown) && standing <= 0) {
                    row.Held.CopyTo(arm, 0);
                    (spotOff, handOff, heldUp, round, roundTo) = (Vector3.Zero, Quaternion.Identity, up, 0, 0);
                } else {
                    var by = PlacedHands.OwnSide(shown.Turn, o);
                    (spot, up, side) = (spot + PlacedHands.OwnSide(shown.Move, o) * HandPlace.Arm, Vector3.Transform(up, by), Vector3.Transform(side, by));
                    // (had up from a table for a sip: from there, and back there. In the very grip it has it by, whichever way the arm has to go for that)
                    if(standing > 0) {
                        var (lies, k) = (Quaternion.Normalize(back * standAt.Turn), Ease(standing));
                        var its = Quaternion.Normalize(lies * Quaternion.Conjugate(kept));
                        spot = Vector3.Lerp(spot, HandPlace.Shoulder + Own(standAt.At - b.Shoulder) * b.ToTable, k);
                        var turned = Quaternion.Slerp(Turned(PlacedHands.OwnSide(up, o), PlacedHands.OwnSide(side, o)), its, k);
                        (up, side) = (PlacedHands.OwnSide(Vector3.Transform(Vector3.UnitZ, turned), o), PlacedHands.OwnSide(Vector3.Transform(Vector3.UnitX, turned), o));
                        (round, roundTo) = (0, 0);
                    } else
                    // (the hand turned with it, just as it's dragged - till no wrist does that: then round it, no more than it takes)
                    if(other) round = roundTo = Strained(row.Held, spot, up, side, 0) ? Round(row.Held, spot, up, side, 0, true) : 0;
                    else if(settles > 0 && MathF.Abs(round - roundTo) < 3 * D && (roundTo != 0 || Strained(arm, spot, up, side, 0))) roundTo = Round(arm, spot, up, side, roundTo, false);
                    round = MathF.Abs(roundTo - round) < 1e-3f ? roundTo : round + Math.Clamp((roundTo - round) * (1 - MathF.Exp(-dt * 12)), -4 * dt, 4 * dt);
                    side = Vector3.Transform(side, Quaternion.CreateFromAxisAngle(up, round));
                    var (w, f, n) = held.Hand(spot, up, side);
                    var off = w - HandPlace.Shoulder;
                    if(off.Length() > .985f * HandPlace.Arm) { w = HandPlace.Shoulder + Vector3.Normalize(off) * (.985f * HandPlace.Arm); spot = held.In(w, f, n).Spot; }
                    // (the elbow: as it's held with while it's near there, more and more the solver's the further off it's put. Both go
                    // along with the hand, and neither's ever worked out afresh: that was the arm snapping over once it was let be)
                    if(other) placed.Reset(); else if(None(was) && stood <= 0) placed.From(arm);
                    if(!HandPlace.Step(placed, HandPlace.Goal(w, f, n), dt).Found) return;
                    var share = PlacedHands.MovedShare(shown, SignEditData.None);
                    Span<float> q = stackalloc float[HandPlace.Joints];
                    PropMotion.Put(row.Held, w, f, n, 0, q);
                    Ape.Posing.ArmGuidePose own = HandPlace.Guide.Pose(q), solved = HandPlace.Guide.Pose(placed.Now);
                    var way = PlacedHands.ElbowBetween(Vector3.Normalize(own.Elbow - own.Shoulder), Vector3.Normalize(solved.Elbow - solved.Shoulder), w - HandPlace.Shoulder, share);
                    float Mix(int joint) => row.Held[joint] + (placed.Now[joint] - row.Held[joint]) * share;
                    PropMotion.Put(way, Mix(HandPlace.Lift), Mix(HandPlace.Forward), w, f, n, q);
                    q.CopyTo(arm);
                    var got = HandPlace.Guide.Pose(arm);
                    var had = held.In(got.Wrist, got.Fingers, got.Palm);
                    (spotOff, handOff, heldUp) = (spot - had.Spot, Quaternion.Normalize(Quaternion.Inverse(RpFrame(got.Fingers, got.Palm)) * RpFrame(f, n)), had.Up);
                }
                Motion.Hold(arm);
            }

            // (what's at the lips is the lowest of its rim: that's where the drink is)
            if(glass && !straw) mouth = mouth with { Down = -Own(Vector3.UnitY) };
            // to the lips, and back
            if(p.AtLips && !toLips) { Motion.ToLips(taking ? TakeArm : row.Lips, PropScene.There(p)); since = 0; if(Motion.Travel <= 0) tipped = float.NaN; }
            else if(!p.AtLips && toLips) Motion.Back(PropScene.Back(p));
            toLips = p.AtLips;
            since += dt;
            var lips = HandPlace.Shoulder + Own(b.Lips.At - b.Shoulder) * b.ToTable;
            (Vector3 Spot, Vector3 Up, Vector3 Side)? want = null;
            if(taking) { if(p.Goal is { } to) want = (HandPlace.Shoulder + Own(to.At - b.Shoulder) * b.ToTable, Own(to.Axis(Vector3.UnitZ)), TakeSide); }
            else if(toLips || Motion.Travel > 0) {
                var face = PlacedHands.OwnSide(Quaternion.Normalize(back * b.Lips.Turn), o);
                // (a drink's not brought round square to a face that's turned off: the lips on it, its way more the chest's)
                var square = glass ? Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, face, .55f)) : face;
                var (up, side) = (row.Up, row.Side);
                var size = p.Size * b.ToTable;
                (up, side) = (Vector3.Transform(up, square), Vector3.Transform(side, square));
                if(glass) {
                    // (over as far as it's asked, from straight up - the world's, whatever the head and the chest do: DrinkSips)
                    // (off them it only ever comes further up, never over again: that was a hop)
                    var to = toLips ? p.Tilt : MathF.Min(float.IsNaN(tipped) ? 9 : tipped, (straw ? GlassTops.StrawTilt(p.Rig) : Tilt(p.Rig, .85f)) * (p.Rig.Cap.Length > 0 ? .77f : .40f));
                    if(float.IsNaN(tipped)) tipped = to;
                    tipped += Math.Clamp((to - tipped) * (1 - MathF.Exp(-dt / .06f)), -3.2f * dt, 3.2f * dt);
                    var straight = Own(Vector3.UnitY);
                    var over = SafeNormal(Vector3.Cross(straight, up), Vector3.UnitX);
                    var fix = Quaternion.CreateFromAxisAngle(over, tipped - MathF.Acos(Math.Clamp(Vector3.Dot(straight, up), -1, 1)));
                    (up, side) = (Vector3.Transform(up, fix), Vector3.Transform(side, fix));
                }
                var ahead = Vector3.Transform(Vector3.UnitZ, face);
                var out_ = mouth.Along > 0 ? -up : up;     // (a vape's mouthpiece is its top end)
                var spot = glass ? lips + ahead * (.003f * size) - up * mouth.Along : lips - ahead * (PropScene.LipsIn * size) - out_ * (PropScene.LipsDeep * size) - up * mouth.Along;
                // (straight in along itself, the last of the way - and straight out again)
                if(!glass) spot += out_ * (.018f * size * (1 - Ease((Motion.Travel - .30f) / .70f)));
                if(mouth.Out > 0) spot -= mouth.Edge(up, -ahead) * mouth.Out;
                want = (spot, up, side);
            }
            if(life != null) {
                life.Much = Math.Clamp(much, 0, 2);
                life.Calm = p.Busy && !p.Lipped || p.Mouth || settles > 0;
                life.Lit = p.Lit;
                life.Shakes = Shakes;
            }
            Motion.Step(dt, held, atLips, mouth, want, lips, Own(Vector3.UnitY), glass, heldUp, life, new PropLife.Body(b.Shoulder * b.ToTable, b.Chest, b.Arm, b.Time, p.Fill, o));

            // the hand, just as asked: what the solver's wrist left out put back while it's held
            var pose = HandPlace.Guide.Pose(Motion.Now);
            var there = Motion.Travel;
            var grip = RpHandGrip.Between(held, atLips, there);
            var hand = Quaternion.Normalize(RpFrame(pose.Fingers, pose.Palm) * Quaternion.Slerp(Quaternion.Identity, handOff, 1 - there));
            (Fingers, Palm) = (Vector3.Transform(Vector3.UnitZ, hand), Vector3.Transform(Vector3.UnitY, hand));
            var spotNow = grip.In(pose.Wrist, pose.Fingers, pose.Palm).Spot + spotOff * (1 - there);
            var inHand = grip.In(default, Fingers, Palm);
            (Up, Side) = (inHand.Up, inHand.Side);
            if(want is { } goal && there > .8f) {
                // (a face, an arm the lock doesn't get to: the hand moved for the rest)
                var miss = mouth.Of(goal.Spot, goal.Up, lips) - mouth.Of(spotNow, Up, lips);
                if(miss.Length() > .06f) miss *= .06f / miss.Length();
                spotNow += miss * Ease((there - .8f) / .2f);
            }
            Spot = spotNow;
            Wrist = spotNow - grip.In(default, Fingers, Palm).Spot;
            var reach = Wrist - HandPlace.Shoulder;
            if(reach.Length() > .985f * HandPlace.Arm) { var short_ = Vector3.Normalize(reach) * (.985f * HandPlace.Arm) - reach; Wrist += short_; Spot += short_; }
            Elbow = SafeNormal(pose.Elbow - pose.Shoulder, -Vector3.UnitY);
            Collar = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -o * Motion.Now[HandPlace.Forward]) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, o * Motion.Now[HandPlace.Lift]);
            Fresh = false;
        }

        private float Costs(ReadOnlySpan<float> from, Vector3 spot, Vector3 up, Vector3 side, float by, out float off) {
            var (w, f, n) = held.Hand(spot, up, Vector3.Transform(side, Quaternion.CreateFromAxisAngle(up, by)));
            Span<float> q = stackalloc float[HandPlace.Joints];
            PropMotion.Put(from, w, f, n, 40 * D, q);
            var p = HandPlace.Guide.Pose(q);
            off = MathF.Acos(Math.Clamp(Vector3.Dot(p.Fingers, f), -1, 1)) + MathF.Acos(Math.Clamp(Vector3.Dot(p.Palm, n), -1, 1));
            return PropMotion.Cost(q, PlacedHands.GripOf(w, f, n), f, n) + .02f * MathF.Abs(by) / D;
        }

        private bool Strained(ReadOnlySpan<float> from, Vector3 spot, Vector3 up, Vector3 side, float by) { Costs(from, spot, up, side, by, out var off); return off > 60 * D; }

        /// <summary>How far round what's held the hand has it easiest: a step from where it is, or looked for all the way round.</summary>
        private float Round(ReadOnlySpan<float> from, Vector3 spot, Vector3 up, Vector3 side, float now, bool all) {
            var best = now;
            var least = Costs(from, spot, up, side, now, out _);
            for(var k = all ? -11 : -1; k <= (all ? 12 : 1); k++) {
                var by = all ? k * 15 * D : now + k * 6 * D;
                var cost = Costs(from, spot, up, side, by, out _);
                if(cost < least - .1f) (least, best) = (cost, by);
            }
            return best;
        }

        /// <summary>The prop as it's in that hand: off the shoulder, in the chest's frame (the world's metres).</summary>
        internal SlappyProps.Pose Prop(float outward, float toTable) =>
            new(PlacedHands.OwnSide(Spot - HandPlace.Shoulder, outward) / toTable, Quaternion.Normalize(Turned(PlacedHands.OwnSide(Up, outward), PlacedHands.OwnSide(Side, outward)) * kept));

        /// <summary>...its up having been turned to another, the hand with it: as it's then.</summary>
        internal Quaternion With(Vector3 up, Vector3 side) => Quaternion.Normalize(Turned(up, side) * kept);

        /// <summary>The fingers, on their way from one hold to the other.</summary>
        private float[]? between;
        internal float[]? Shape() {
            if(HeldBy?.Shape is not { } a || LipsBy?.Shape is not { } c || ReferenceEquals(a, c) || Travel <= 0) return HeldBy?.Shape;
            if(Travel >= 1) return c;
            between ??= new float[a.Length];
            for(var i = 0; i < a.Length; i++) between[i] = a[i] + (c[i] - a[i]) * Travel;
            return between;
        }

        private static float Tilt(PropRig rig, float level) {
            var r = rig.Wall[^1][1];
            return rig.Cap.Length > 0 ? 1.64f + .31f * (1 - level) : Math.Clamp(MathF.Atan2(rig.Rim[2] - rig.Surface(level).z, r) + .24f, .43f, 1.56f);
        }

        /// <summary>Where on the prop is at the lips, it being there (own frame).</summary>
        internal Vector3 MouthOf(Vector3 spot, Vector3 up, Vector3 lips) => mouth.Of(spot, up, lips);
    }
}
