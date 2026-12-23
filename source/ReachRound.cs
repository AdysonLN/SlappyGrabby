using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// A hand on its way: from the animation's arm, or from where it just was (a click somewhere else with the hand still on you, a
// slide to your other side) - never there in one frame, and on your own body round it, not through it. Measured 2026-12-20: a
// click with the hand lock on had the hand up to 39 cm and 178 degrees off in one frame, and one reach in three went through the
// body: each bone turned the short way from one arm to the other, whatever's between.
public sealed partial class Plugin {
    // (a person's own reach: 0.4 - 0.5 s over 20 cm, more for a longer one; one rise and fall of speed, the path near straight)
    private const float ReachPerMetre = 0.6f;               // (seconds: a metre of way takes this much longer than ReachTime...)
    private const float ReachTimeMost = 0.7f;               // (...up to this)
    private const float ReachPickLeast = 0.04f, ReachPickWait = 0.2f;   // (seconds: this long in its place till the fingers and the spot are picked, at least and at most)
    private const float RoundClear = 0.055f;                // (m: the wrist's middle kept this far off your skin on the way)
    private const float RoundLow = -0.3f, RoundTall = 0.05f;    // (m: the outline's rows from here up - mid thigh - this tall each...)
    private const int RoundHigh = 23, RoundWide = 16;
    private const float RoundFarthest = 0.22f;              // (...and no further out than this)
    private const float LegWideLeast = 0.03f, LegWideMost = 0.16f;   // (m: a leg's bar no thinner or thicker than this)
    private const int WayPoints = 11, WaySweeps = 4, WaySweepsNew = 40;   // (the way: a band of this many points, pulled tight this often a frame at 60 a second - a new one this often)
    private const float WayKnuckles = 0.02f;                // (m: the knuckles kept this far off your skin on the way)
    // a way past its own shoulder joint - its ends further round the joint from each other than this (cosine), the straight
    // line nearer it than WayFolded, behind it or outside it: half way the wrist is this far (m) in front of the joint, and
    // as far to the front and inside of it (OverSide, against the outline): more in front of the shoulder than out to its
    // side. Lower than the arm folds to, under the joint, it's free again: by this much of how far lower
    private const float WayOverTurn = -0.2f, WayOverFront = 0.03f, WayOverBelow = 1.5f;
    private static readonly Vector3 OverSide = Vector3.Normalize(new Vector3(1, 0, -1));
    private const float WayFolded = 0.42f;                  // (of the arm's length: the wrist no nearer its own shoulder half way. The game's own arms: 1 in 20 under 0.38)
    private const float WayPull = 0.3f;                     // (m a second: a point of the way pulled tight goes no faster than this, on top of what the way's ends moved themselves)
    private const float WayKnuckleStep = 720 * MathF.PI / 180;   // (a second: the hand's turn at the wrist that keeps its knuckles out of you changing faster than this is a step in it...)
    private const float WayKnuckleTurn = 360 * MathF.PI / 180;   // (a second: ...made up for no faster than this)
    private const float WayLong = 0.3f, WayLiftLeast = 0.4f;    // (m: a way this long or more is lifted RoundClear off your skin; a shorter one less, down to this much of it)
    // a way through one leg: laid this far (m) to either side of the leg's middle, and the back of the leg kept only if
    // that's shorter than the front by this much
    private const float WayLegSide = 0.05f, WayLegBack = 0.85f;
    private const float SolidDeep = 0.03f;                  // (m: a straight way this far under your skin goes round instead)
    private const float RoundMost = 1.2f * MathF.PI;        // (no arm goes further round you than this: past it, it's the other way)
    private const float SlideHopFacing = -0.17f, SlideHopFar = 0.15f;   // (a slide on to skin facing over 100 degrees off, or this far (m): a way round, if you're in between)
    private const float GlidePushMost = 0.3f;               // (m a second: ...and pushed out, or let back, no faster than this)
    private const float GlideFull = 0.015f;                 // (m: gliding over from this far or more, all the way out of your skin)

    private sealed class DrawnArm {
        public HandHold? Hold;
        public int Frame;
        public readonly List<(int Index, Vector3 At, Quaternion Turn)> Bones = new();   // (against the chest)
    }
    private readonly Dictionary<(nint Actor, int Side), DrawnArm> drawnArms = new();

    /// <summary>Another hold on a hand that's on something already: it comes over from there. Let go (or out of reach) on its
    /// way over: it goes back from where it's drawn, round you, not on to where it was going - and back in reach on the way,
    /// over to the spot again from there. (Where it's going only ever changes at the start of a way: a way's end that moves
    /// can flip round your spine from one frame to the next)</summary>
    private void ComeFromLast(nint actor, int side, HandHold hold) {
        if(!drawnArms.TryGetValue((actor, side), out var last)) return;
        var was = last.Hold;
        last.Hold = hold;
        if(renderFrame - last.Frame is < 0 or > 3) return;
        var back = hold.Releasing || hold.Away;
        // (another hold, the last one still showing: blended in, or on its way back - that has no weight left to pass on)
        if(was != hold) { if(hold.Weight > 0 || was is { Coming: < 1 }) ComeOver(hold, last); }
        else if(back && hold.Coming < 1 && hold.Weight > 0) { if(ComeOver(hold, last)) hold.Weight = 0; }
        else if(!back && hold.Weight <= 0 && hold.Coming is > 0 and < 1) ComeOver(hold, last);
    }

    private static bool ComeOver(HandHold hold, DrawnArm from) {
        if(hold.Slap || hold.Pat || hold.Finger || hold.Leash || ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand || from.Bones.Count == 0) return false;
        hold.CameFrom = from.Bones.ToArray();
        hold.ComeArcs = new();
        hold.Coming = 0;
        hold.ReachWait = 0;
        hold.ReachFor = 0;
        hold.RoundFar = null;   // (a new way round)
        return true;
    }

    /// <summary>The way in's clock: it waits a moment for the fingers and the spot to be picked (your own body), so where it's
    /// going doesn't change on the way.</summary>
    private float ReachStep(HandHold hold, nint actor, float dt) {
        // (its first frame too: nothing's picked yet, and at 30 fps one step would have it past waiting)
        if(hold.Actor == actor && !hold.Releasing && !hold.Slap && !handsCheapNow && hold.Waiting && hold.ReachWait < ReachPickWait &&
           (hold.TargetFrame < 0 ? hold.ReachWait == 0 :
            hold.OwnFingers != Vector3.Zero && (hold.ReachWait < ReachPickLeast || hold.FingersFor != hold.SpotVertex || hold.RestTries != null))) {
            hold.ReachWait += Math.Clamp(dt, 0, 0.1f);
            return 0;
        }
        return dt / (hold.ReachFor > 0 ? hold.ReachFor : ReachTime);
    }

    /// <summary>The arm as it's drawn now, kept against the chest.</summary>
    private unsafe void KeepDrawnArm(nint actor, int side, HandHold hold, Body body, hkaPose* pose, int[] tree) {
        if(!Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chest, out var chestTurn)) return;
        if(!drawnArms.TryGetValue((actor, side), out var kept)) {
            if(drawnArms.Count > 64) foreach(var (who, old) in drawnArms) if(renderFrame - old.Frame > 3) drawnArms.Remove(who);   // (people long gone)
            drawnArms[(actor, side)] = kept = new DrawnArm();
        }
        kept.Hold = hold;
        kept.Frame = renderFrame;
        kept.Bones.Clear();
        var back = Quaternion.Inverse(chestTurn);
        foreach(var index in tree)
            if(Read(pose, index, out var at, out var turn)) kept.Bones.Add((index, Vector3.Transform(at - chest, back), Quaternion.Normalize(back * turn)));
    }

    /// <summary>The arm it came from, where the chest is now.</summary>
    private unsafe Dictionary<int, hkQsTransformf>? CameFromNow(HandHold hold, Body body, hkaPose* pose) {
        if(hold.CameFrom is not { } from || !Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chest, out var chestTurn)) return null;
        var arm = new Dictionary<int, hkQsTransformf>(from.Length);
        foreach(var (index, at, turn) in from) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var put = *bone;
            var modelAt = chest + Vector3.Transform(at, chestTurn);
            var modelTurn = Quaternion.Normalize(chestTurn * turn);
            put.Translation.X = modelAt.X; put.Translation.Y = modelAt.Y; put.Translation.Z = modelAt.Z;
            put.Rotation.X = modelTurn.X; put.Rotation.Y = modelTurn.Y; put.Rotation.Z = modelTurn.Z; put.Rotation.W = modelTurn.W;
            arm[index] = put;
        }
        return arm;
    }

    // your body's outline as posed: how far out from the spine your skin is, by how high up and which way round. (Round your
    // middle instead - the spine's at your back - the arms came in through you three times as often: tried 2026-12-20)
    private struct BodyRound {
        public Vector3 Foot, Up, Front, Out;
        public float Unit;
        public float[] Far;
        // your legs: not round your spine. Each thigh and each lower leg is a rounded bar from joint to joint, as wide as its
        // skin. (In the outline, seen from the spine, a thigh was solid from the spine to its far side: a hand going to the
        // inside of one was taken round the outside and in through it, 5 cm under the skin - measured 2026-12-21)
        public struct Bar { public Vector3 Top, End; public float WideTop, WideEnd; }
        public Bar Leg0, Leg1, Leg2, Leg3;
        public int Legs;
        private readonly Bar Leg(int i) => i switch { 0 => Leg0, 1 => Leg1, 2 => Leg2, _ => Leg3 };
        private static float OffBar(in Bar bar, Vector3 p, out Vector3 on, out float wide) {
            var along = bar.End - bar.Top;
            var t = Math.Clamp(Vector3.Dot(p - bar.Top, along) / MathF.Max(along.LengthSquared(), 1e-8f), 0, 1);
            on = bar.Top + along * t;
            wide = bar.WideTop + (bar.WideEnd - bar.WideTop) * t;
            return Vector3.Distance(p, on) - wide;
        }
        /// <summary>How far off your legs' skin (under 0: in one).</summary>
        public readonly float OffLegs(Vector3 p) {
            var least = float.MaxValue;
            for(var i = 0; i < Legs; i++) least = MathF.Min(least, OffBar(Leg(i), p, out _, out _));
            return least;
        }
        /// <summary>How many of your two legs the straight line between two points goes through, <paramref name="deep"/> under the skin or more.
        /// <paramref name="along"/>: the one it's deepest in, from its top to its end.</summary>
        public readonly int LegsThrough(Vector3 a, Vector3 b, float deep, out Vector3 along) {
            Span<bool> through = stackalloc bool[2];
            along = -Up;
            var deepest = -deep;
            for(var k = 1; k < 8; k++) {
                var p = Vector3.Lerp(a, b, k / 8f);
                for(var i = 0; i < Legs; i++) {
                    var off = OffBar(Leg(i), p, out _, out _);
                    if(off >= -deep) continue;
                    through[i / 2] = true;
                    if(off < deepest) (deepest, along) = (off, Leg(i).End - Leg(i).Top);
                }
            }
            return (through[0] ? 1 : 0) + (through[1] ? 1 : 0);
        }
        /// <summary>How deep under your trunk's skin - not your legs' (over 0).</summary>
        public float DeepTrunk(Vector3 p) { var (high, off, round) = Of(p); return Skin(high, round) - off; }
        /// <summary>The point, <paramref name="least"/> off your legs' skin or more: straight out from the middle of one it's nearer.
        /// (Out of one can be into the one before - your thighs side by side, a thigh and its calf with the knee bent: again,
        /// till none of them moves it. Once through them all, the last one's push stood: between your thighs that left the
        /// point in the first. 16 times at most: of points between two thighs 2 cm off the skin, 1 in 50 was still in one
        /// after 4, none after 16.)</summary>
        public readonly Vector3 OutOfLegs(Vector3 p, float least) {
            for(var again = 0; again < 16; again++) {
                var moved = false;
                for(var i = 0; i < Legs; i++) {
                    if(OffBar(Leg(i), p, out var on, out var wide) >= least - 1e-4f) continue;
                    var away = p - on;
                    var far = away.Length();
                    p = on + (far > 1e-4f ? away / far : Front) * MathF.Max(wide + least, 0);
                    moved = true;
                }
                if(!moved) break;
            }
            return p;
        }
        public (float High, float Off, float Round) Of(Vector3 p) {
            var v = p - Foot;
            var high = Vector3.Dot(v, Up);
            float front = Vector3.Dot(v, Front), side = Vector3.Dot(v, Out);
            return (high, MathF.Sqrt(front * front + side * side), MathF.Atan2(side, front));
        }
        public Vector3 At(float high, float off, float round) => Foot + Up * high + (Front * MathF.Cos(round) + Out * MathF.Sin(round)) * off;
        public Vector3 In(Vector3 p) { var v = p - Foot; return new(Vector3.Dot(v, Front), Vector3.Dot(v, Up), Vector3.Dot(v, Out)); }
        public Vector3 From(Vector3 p) => Foot + Front * p.X + Up * p.Y + Out * p.Z;
        /// <summary>How far out your skin is there - <paramref name="clear"/> more all round it. Over the top row it's rounded
        /// off to where your skin ends (a flat top: a hand over your head read as 8 cm inside it). Your legs aren't in it (they're
        /// their own, above): under your hips it's what's between them, and where there's no skin there's no room round it
        /// either - the room alone stood as a post under your hips, and a hand between your thighs went round it.</summary>
        public float Skin(float high, float round, float clear = 0) {
            var far = Far;
            var h = (high * Unit - RoundLow) / RoundTall - 0.5f;
            var share = 1f;
            float top = far[RoundHigh * RoundWide], crown = far[RoundHigh * RoundWide + 1];
            if(h > top) {
                var t = (h - top) / MathF.Max(crown - top + clear * Unit / RoundTall, 0.25f);
                if(t >= 1) return 0;
                share = MathF.Sqrt(1 - t * t);
                h = top;
            } else if(h < -0.5f) {
                share = 1 + (h + 0.5f) / 2;
                if(share <= 0) return 0;
                h = -0.5f;
            }
            var r = round / (2 * MathF.PI) * RoundWide;
            int h0 = (int)MathF.Floor(h), r0 = (int)MathF.Floor(r);
            float One(int a, int b) => far[Math.Clamp(a, 0, RoundHigh - 1) * RoundWide + ((b % RoundWide) + RoundWide) % RoundWide];
            float fh = h - h0, fr = r - r0;
            float a = One(h0, r0), b = One(h0, r0 + 1), c = One(h0 + 1, r0), d = One(h0 + 1, r0 + 1);
            float wa = (1 - fr) * (1 - fh), wb = fr * (1 - fh), wc = (1 - fr) * fh, wd = fr * fh;
            var has = (a > 0 ? wa : 0) + (b > 0 ? wb : 0) + (c > 0 ? wc : 0) + (d > 0 ? wd : 0);
            return MathF.Max(0, a * wa + b * wb + c * wc + d * wd + clear * has) * share;
        }
        /// <summary>How deep under your skin (over 0).</summary>
        public float Deep(Vector3 p) => MathF.Max(DeepTrunk(p), -OffLegs(p));
    }

    // (your legs' joints - hip, knee, ankle - left then right)
    private static readonly string[] LegJoints = { "j_asi_a_l", "j_asi_b_l", "j_asi_d_l", "j_asi_a_r", "j_asi_b_r", "j_asi_d_r" };

    /// <summary>Which of your legs' four bars a bone's skin is on: the thigh then the lower leg, left then right (-1: none).</summary>
    private static int LegBar(string bone) =>
        bone.Length == 9 && bone.StartsWith("j_asi_", StringComparison.Ordinal) && bone[7] == '_' && bone[6] is >= 'a' and <= 'c' && bone[8] is 'l' or 'r'
            ? (bone[8] == 'l' ? 0 : 2) + (bone[6] == 'a' ? 0 : 1) : -1;

    private unsafe bool BodyRoundNow(nint actor, Body body, hkaPose* pose, int side, float[]? known, out BodyRound round) {
        round = default;
        if(!Read(pose, BoneIndex(body, pose, "j_kosi"), out var hips, out _) || !Read(pose, BoneIndex(body, pose, "j_kubi"), out var neck, out _) ||
           !Read(pose, BoneIndex(body, pose, "j_ude_a_l"), out var left, out _) || !Read(pose, BoneIndex(body, pose, "j_ude_a_r"), out var right, out _) ||
           !Root(actor, out _, out _, out var scale)) return false;
        round.Foot = hips;
        round.Up = SafeNormal(neck - hips, Vector3.UnitY);
        var toLeft = left - right;
        toLeft = SafeNormal(toLeft - round.Up * Vector3.Dot(toLeft, round.Up), Vector3.UnitX);
        round.Front = Vector3.Cross(toLeft, round.Up);
        round.Out = side == 0 ? toLeft : -toLeft;
        round.Unit = MathF.Max(scale.Y, 0.01f);
        Span<Vector3> joints = stackalloc Vector3[LegJoints.Length];
        var legs = true;
        for(var j = 0; j < joints.Length && legs; j++) legs = Read(pose, BoneIndex(body, pose, LegJoints[j]), out joints[j], out _);
        // (after the cells: the top row with skin in it, and how high the skin goes over it - in rows; then each leg bar's
        // width at its top and at its end)
        const int Tops = RoundHigh * RoundWide, Wides = Tops + 2;
        static void Bars(ref BodyRound round, float[] far, ReadOnlySpan<Vector3> joints) {
            BodyRound.Bar One(int bar, ReadOnlySpan<Vector3> joints) => new() { Top = joints[bar / 2 * 3 + bar % 2], End = joints[bar / 2 * 3 + bar % 2 + 1], WideTop = far[Wides + bar * 2], WideEnd = far[Wides + bar * 2 + 1] };
            (round.Leg0, round.Leg1, round.Leg2, round.Leg3, round.Legs) = (One(0, joints), One(1, joints), One(2, joints), One(3, joints), 4);
        }
        if(known != null) {
            round.Far = known;
            if(legs && known.Length >= Wides + 8) Bars(ref round, known, joints);
            return true;
        }
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done) return false;
        var far = round.Far = new float[Wides + 8];
        float top = 0, crown = 0;
        Span<float> wideSum = stackalloc float[8];
        Span<int> wideCount = stackalloc int[8];
        var skinBody = BodyFor(actor);
        var points = RowOf(cloud);
        foreach(var (point, bar) in points.Round) {
            if(!RowAt(skinBody, pose, cloud, points, point, out var at)) continue;
            // (a leg's own skin: how far it is from the line joint to joint - the half nearer the top, and the half nearer the end.
            // None of it's the outline's but your hip - a thigh's skin above its joint: sat down, your knees and feet are up
            // in front of you, and they stood there as a wall 22 cm out)
            if(legs && bar != SkinFlat.OffLeg) {
                if(bar < 0) continue;   // (a foot)
                Vector3 from = joints[bar / 2 * 3 + bar % 2], along = joints[bar / 2 * 3 + bar % 2 + 1] - from;
                var t = Vector3.Dot(at - from, along) / MathF.Max(along.LengthSquared(), 1e-8f);
                if(t is > 0 and < 1) {
                    var half = bar * 2 + (t < 0.5f ? 0 : 1);
                    wideSum[half] += Vector3.Distance(at, from + along * t);
                    wideCount[half]++;
                }
                if(t > 0 || bar % 2 == 1) continue;
            }
            var (high, off, way) = round.Of(at);
            var row = (high * round.Unit - RoundLow) / RoundTall;
            var h = (int)MathF.Floor(row);
            if(h < 0 || !float.IsFinite(off) || !float.IsFinite(row)) continue;
            crown = MathF.Max(crown, row - 0.5f);
            if(h >= RoundHigh) continue;
            top = MathF.Max(top, h);
            var cell = h * RoundWide + (((int)MathF.Round(way / (2 * MathF.PI) * RoundWide) % RoundWide) + RoundWide) % RoundWide;
            far[cell] = MathF.Max(far[cell], MathF.Min(off, RoundFarthest / round.Unit));
        }
        (far[Tops], far[Tops + 1]) = (top, MathF.Max(crown, top));
        if(legs) {
            for(var bar = 0; bar < 4; bar++) {
                // (too few points on one - hidden under what you wear: a leg's usual width. The halves' middles are a quarter and
                // three quarters along: on to the ends from those)
                float one = wideCount[bar * 2] >= 4 ? wideSum[bar * 2] / wideCount[bar * 2] : (bar % 2 == 0 ? 0.085f : 0.055f) / round.Unit;
                float two = wideCount[bar * 2 + 1] >= 4 ? wideSum[bar * 2 + 1] / wideCount[bar * 2 + 1] : (bar % 2 == 0 ? 0.065f : 0.04f) / round.Unit;
                far[Wides + bar * 2] = Math.Clamp(one - (two - one) / 2, LegWideLeast / round.Unit, LegWideMost / round.Unit);
                far[Wides + bar * 2 + 1] = Math.Clamp(two + (two - one) / 2, LegWideLeast / round.Unit, LegWideMost / round.Unit);
            }
            // (a knee's one width - the thigh's there: a calf's bulge, followed up to the knee, made it 9 cm)
            for(var leg = 0; leg < 2; leg++) far[Wides + leg * 4 + 2] = MathF.Min(far[Wides + leg * 4 + 2], far[Wides + leg * 4 + 1]);
            Bars(ref round, far, joints);
        }
        // a row has no gaps: one with skin either side of it - the crease where a thigh set back meets your belly, a cell the
        // points missed - is closed straight across, if you're between the two. (Open, there was nothing there to keep a hand
        // out of: the knuckles went 6 cm into your belly on the way over, measured 2026-12-21)
        const float Cell = 2 * MathF.PI / RoundWide;
        for(var h = 0; h < RoundHigh; h++) {
            var row = h * RoundWide;
            var first = 0;
            while(first < RoundWide && far[row + first] <= 0) first++;
            for(int a = first, done = 0; first < RoundWide && done < RoundWide;) {
                var gap = 1;   // (cells on to the next one with skin in it)
                while(gap < RoundWide && far[row + (a + gap) % RoundWide] <= 0) gap++;
                var b = (a + gap) % RoundWide;
                if(gap > 1 && gap < RoundWide / 2) {
                    float ra = far[row + a], rb = far[row + b], span = gap * Cell;
                    for(var k = 1; k < gap; k++)
                        far[row + (a + k) % RoundWide] = ra * rb * MathF.Sin(span) / (ra * MathF.Sin(k * Cell) + rb * MathF.Sin(span - k * Cell));
                }
                done += gap;
                a = b;
            }
        }
        return true;
    }

    /// <summary>Which way round you the wrist is, followed along the arm from the shoulder: an arm doesn't go through you, so the
    /// way between two arms followed like that doesn't either.</summary>
    private static (float High, float Off, float Round) WristRound(in BodyRound round, Vector3 shoulder, Vector3 elbow, Vector3 wrist) {
        var way = MathF.PI / 2;
        (float High, float Off, float Round) last = default;
        for(var k = 0; k <= 16; k++) {
            last = round.Of(k <= 8 ? Vector3.Lerp(shoulder, elbow, k / 8f) : Vector3.Lerp(elbow, wrist, (k - 8) / 8f));
            if(last.Off * round.Unit > 0.02f) way += MathF.IEEERemainder(last.Round - way, 2 * MathF.PI);
        }
        return (last.High, last.Off, way);
    }

    /// <summary>Whether the straight way from one spot on you to another goes through you.</summary>
    private unsafe bool ThroughYou(nint actor, Body body, hkaPose* pose, int side, Vector3 from, Vector3 to) {
        if(Vector3.DistanceSquared(from, to) < 0.0025f || !BodyRoundNow(actor, body, pose, side, null, out var round)) return false;
        for(var k = 1; k <= 3; k++) if(round.Deep(Vector3.Lerp(from, to, k / 4f)) * round.Unit > SolidDeep) return true;
        return false;
    }

    /// <summary>A spot gliding straight over from the last one, kept out of your skin: over a rounded part (the top of your head,
    /// a thigh) the straight way's under it half way. (The skin points round the hand; none of it once it's there.)</summary>
    private Vector3 GlideOnSkin(Vector3 spot, Vector3 lands, HandHold hold, float dt) {
        var left = Vector3.Distance(spot, lands);
        if(surfaceOn && contactBoxesOk) {
            // (by the smooth surface: by the nearest skin point alone it stepped whenever that became another one, a
            // centimetre and more in a frame. Deeper than the skin's read at all: not pushed - less and less from three
            // quarters of that on, not all at once)
            var push = Vector3.Zero;
            if(left >= 1e-4f) {
                var gap = PointsGap(spot, out var skinOut);   // (the smooth one: by the drawn skin every ear and brow on the way over was a jolt)
                if(gap < 0 && gap > -SkinTrust) push = -skinOut * gap * SmoothStep(Math.Clamp(left / GlideFull, 0, 1)) * SmoothStep(Math.Clamp((SkinTrust + gap) / (SkinTrust * 0.25f), 0, 1));
            }
            // (...and that push only so fast: over a dip the skin's points leave a hole in - the shelf of a hip - a spot
            // read well off the skin one frame and 2 cm in it the next, and was out by as much at once)
            var more = push - hold.GlidePush;
            var most = GlidePushMost * Math.Clamp(dt, 0, 0.1f);
            hold.GlidePush = more.LengthSquared() > most * most ? hold.GlidePush + more * (most / more.Length()) : push;
            return spot + hold.GlidePush;
        }
        if(left < 1e-4f) return spot;
        ContactsAll();
        var (at, facing) = NearestSkin(spot);
        var off = spot - at;
        if(off.LengthSquared() > SkinTrust * SkinTrust) return spot;
        var under = -Vector3.Dot(off, facing);
        return under <= 0 ? spot : spot + facing * under * SmoothStep(Math.Clamp(left / GlideFull, 0, 1));
    }

    private unsafe bool ArmPoints(Body body, hkaPose* pose, int side, Dictionary<int, hkQsTransformf>? arm, out (Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Knuckle) points) {
        bool Point(string name, out Vector3 at) {
            var index = BoneIndex(body, pose, $"{name}_{SideName[side]}");
            if(arm != null && arm.TryGetValue(index, out var put)) { at = ToVector(put.Translation); return float.IsFinite(at.X); }
            return Read(pose, index, out at, out _);
        }
        points = default;
        if(!Point("j_ude_a", out points.Shoulder) || !Point("j_ude_b", out points.Elbow) || !Point("j_te", out points.Wrist)) return false;
        if(!Point("j_naka_a", out points.Knuckle)) points.Knuckle = points.Wrist;
        return true;
    }

    /// <summary>A person's reach: slow off, quickest half way, slow on to it - the least jerk (Flash and Hogan, 1985).</summary>
    private static float LeastJerk(float x) => x * x * x * (10 + x * (6 * x - 15));

    /// <summary>The way's band of points as one smooth line, <paramref name="w"/> of its length along. (By its length, not by
    /// its points: they're closer together where it bends round you, and the hand slowed and sped up from one to the next.)</summary>
    private static Vector3 WayAt(Vector3[] way, float w) {
        var last = way.Length - 1;
        Span<float> lengths = stackalloc float[last];
        var whole = 0f;
        for(var k = 0; k < last; k++) whole += lengths[k] = Vector3.Distance(way[k], way[k + 1]);
        if(whole < 1e-5f) return way[w < 0.5f ? 0 : last];
        var along = Math.Clamp(w, 0, 1) * whole;
        var i = 0;
        while(i < last - 1 && along > lengths[i]) along -= lengths[i++];
        var length = MathF.Max(lengths[i], 1e-6f);
        // (the line's heading at a point: from the one before it to the one after, a metre of way long)
        var straight = (way[i + 1] - way[i]) / length;
        var heading = i > 0 ? (way[i + 1] - way[i - 1]) / MathF.Max(lengths[i - 1] + lengths[i], 1e-6f) : straight;
        var headingNext = i + 1 < last ? (way[i + 2] - way[i]) / MathF.Max(lengths[i] + lengths[i + 1], 1e-6f) : straight;
        float t = Math.Clamp(along / length, 0, 1), t2 = t * t, t3 = t2 * t;
        return way[i] * (2 * t3 - 3 * t2 + 1) + heading * (length * (t3 - 2 * t2 + t)) + way[i + 1] * (3 * t2 - 2 * t3) + headingNext * (length * (t3 - t2));
    }

    /// <summary>The turn that aims a bone from one way to another, from frame to frame: as the two pass nearly opposite each other
    /// the shortest turn goes over to the other side, and the hand went half round with the forearm in one frame (172 degrees,
    /// measured, rubbing from your belly round to your side). Whatever it jumps by more than an arm turns is held back and let go of
    /// over the rest of the way.</summary>
    private static Quaternion AimedOn(ref (Quaternion Turn, float Over) kept, Vector3 from, Vector3 to, bool isNew, float left, float dt) {
        var turn = FromTo(from, to);
        if(isNew) { kept = (turn, 0); return turn; }
        var axis = SafeNormal(to, Vector3.UnitY);
        var off = Quaternion.Normalize(turn * Quaternion.Inverse(Quaternion.Normalize(FromTo(Vector3.Transform(from, kept.Turn), to) * kept.Turn)));
        var jump = 2 * MathF.Atan2(Vector3.Dot(new Vector3(off.X, off.Y, off.Z), axis), off.W);
        if(jump > MathF.PI) jump -= 2 * MathF.PI;
        if(jump < -MathF.PI) jump += 2 * MathF.PI;
        var most = WayKnuckleTurn * Math.Clamp(dt, 0, 0.1f);
        kept = (turn, (kept.Over - (jump - Math.Clamp(jump, -most, most))) * left);
        return kept.Over == 0 ? turn : Quaternion.Normalize(Quaternion.CreateFromAxisAngle(axis, kept.Over) * turn);
    }

    /// <summary>On the way from one arm to the other (<paramref name="w"/> of it done, the pose already that much between them):
    /// the wrist taken round your body, and the elbow swung out of it. The way's a band of points from the one wrist to the
    /// other, pulled tight each frame and kept off your outline: as straight as your body lets it be, on your skin's own height
    /// at either end. (Measured 2026-12-21, as it was - round your spine by angle, pushed out of the outline where the blend had
    /// it in: 2 ways in 5 stepped over 2 cm from one frame's move to the next, 1 in 2 sped up and slowed more than once, a
    /// second click went twice the straight way, and a way's end that moved on the way took the hand up to 28 cm with it.)</summary>
    private unsafe void GoRound(HandHold hold, nint actor, Body body, hkaPose* pose, int side, (Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Knuckle) from,
        (Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Knuckle) to, float w, float dt, HashSet<int> touched) {
        if(!BodyRoundNow(actor, body, pose, side, hold.RoundFar, out var round)) return;
        int upper = BoneIndex(body, pose, $"j_ude_a_{SideName[side]}"), fore = BoneIndex(body, pose, $"j_ude_b_{SideName[side]}"), hand = BoneIndex(body, pose, $"j_te_{SideName[side]}");
        if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) return;
        float upperLength = Vector3.Distance(shoulder, elbow), foreLength = Vector3.Distance(elbow, wrist);
        if(!ArmRange(upperLength, foreLength, 0.999f, out var near, out var most)) return;
        // (a new way, or not off yet - where it's going still being picked: laid out round your spine the way the arms are, each
        // followed along from its shoulder. After that it's only pulled on: it can't flip to your other side. Not off yet by
        // the clock this way goes by - coming back from out of reach the hold's weight is 0 all the way, and back in reach
        // half way "not off yet" was true again: the way laid anew under a hand half along it)
        var isNew = hold.RoundFar == null || hold.RoundBand == null || (hold.Waiting && w < LeastJerk(0.1f));
        hold.RoundFar = round.Far;
        var way = hold.RoundBand ??= new Vector3[WayPoints];
        Span<Vector3> otherSide = stackalloc Vector3[WayPoints];
        var twoSides = false;
        if(isNew) {
            var a = WristRound(round, from.Shoulder, from.Elbow, from.Wrist);
            var b = WristRound(round, to.Shoulder, to.Elbow, to.Wrist);
            var lastRound = b;
            if(MathF.Abs(b.Round - a.Round) > RoundMost) b.Round -= MathF.Sign(b.Round - a.Round) * 2 * MathF.PI;   // (by the crotch, near the spine, it read as most of the way round)
            // (...unless the straight way's through one leg and nothing else of you: then it's laid straight, and the leg
            // pushes it out the near way round. Laid round the spine, a hand going to the inside of its own side's thigh went
            // round the back of it: your legs aren't round your spine. Through both, it's across you - round, as the arms are)
            var straight = round.LegsThrough(from.Wrist, to.Wrist, SolidDeep / round.Unit, out var leg) == 1;
            // (nothing else of you: your trunk - under your hips, where it isn't in that leg. There the outline's rows are
            // your buttocks and what's between your legs, and the top of a thigh is under them, seen from the spine: counted
            // as through your trunk, a hand going to the other thigh's front was laid round the spine - round the back of
            // its own side's thigh, and in through your crotch from behind, 4 cm under the skin. Not counted under the hips
            // at all, a hand going behind your back to your other arm was laid straight through your hips, and came round
            // your front: the forearm 5.6 cm through you to get behind. Measured 2026-12-21)
            for(var k = 1; k < 8 && straight; k++) {
                var on = Vector3.Lerp(from.Wrist, to.Wrist, k / 8f);
                straight = (Vector3.Dot(on - round.Foot, round.Up) < 0 && round.OffLegs(on) < 0) || round.DeepTrunk(on) * round.Unit <= SolidDeep;
            }
            // (through the middle of a leg, which side of it the leg pushes it out is a hair's difference - a hand going from the
            // outside of one thigh to your crotch went round the front of it one frame and the back the next, and in through
            // you from behind. Laid to both sides of the leg - its front, or its top if you sit - and the shorter kept, further down)
            var legSide = Vector3.Zero;
            if(twoSides = straight) {
                var beside = SafeNormal(Vector3.Cross(to.Wrist - from.Wrist, leg), round.Front);
                if(Vector3.Dot(beside, round.Front + round.Up) < 0) beside = -beside;
                legSide = new Vector3(Vector3.Dot(beside, round.Front), Vector3.Dot(beside, round.Up), Vector3.Dot(beside, round.Out)) * (WayLegSide / round.Unit);
            }
            // (...and past its own shoulder joint, behind it or outside it - arm down to the back of your head or your neck,
            // to that side's shoulder, from behind your back to your head: by the front of the shoulder, as an arm folds.
            // Laid round your spine, and pushed off the joint the way it lay, the hand went up behind your shoulder blade,
            // the elbow 20 cm behind your back - no arm goes there: the game's own have the wrist behind the shoulders in
            // 5 frames of 106168. Round you to there from the end that's further from the joint, on straight to the other)
            Vector3 laidFirst = round.In(from.Wrist), laidLast = round.In(to.Wrist), laidJoint = round.In(shoulder), laid = laidLast - laidFirst;
            var nearLast = Math.Clamp(Vector3.Dot(laidJoint - laidFirst, laid) / MathF.Max(laid.LengthSquared(), 1e-8f), 0, 1);
            var past = laidFirst + laid * nearLast - laidJoint;
            var reach = (upperLength + foreLength) * WayFolded;
            // (not a hop from one spot behind the joint to the next: that needn't go round it at all)
            hold.RoundOver = !straight && Vector3.Dot(SafeNormal(laidFirst - laidJoint, Vector3.UnitX), SafeNormal(laidLast - laidJoint, Vector3.UnitX)) < WayOverTurn &&
                past.Length() < reach && MathF.Min(past.X, Vector3.Dot(past, OverSide)) < WayOverFront / round.Unit;
            var inFront = laidJoint + Vector3.Normalize(new Vector3(0.9f, 0.1f, 0.4f)) * (reach * 1.15f);
            var (further, nearer) = nearLast > 0.5f ? (a, laidLast) : (lastRound, laidFirst);
            Vector3 ByFront(float u) => u >= 0.5f ? Vector3.Lerp(inFront, nearer, u * 2 - 1) : round.In(round.At(further.High + (inFront.Y - further.High) * u * 2,
                further.Off + (MathF.Sqrt(inFront.X * inFront.X + inFront.Z * inFront.Z) - further.Off) * u * 2, further.Round + (MathF.Atan2(inFront.Z, inFront.X) - further.Round) * u * 2));
            for(var i = 0; i < WayPoints; i++) {
                var t = i / (WayPoints - 1f);
                way[i] = hold.RoundOver ? ByFront(nearLast > 0.5f ? t : 1 - t)
                    : straight ? laidFirst + laid * t + legSide * MathF.Sin(MathF.PI * t)
                    : round.In(round.At(a.High + (b.High - a.High) * t, a.Off + (b.Off - a.Off) * t, a.Round + (b.Round - a.Round) * t));
                otherSide[i] = laidFirst + laid * t - legSide * MathF.Sin(MathF.PI * t);
            }
        }
        Span<Vector3> wayWas = stackalloc Vector3[WayPoints];
        way.AsSpan().CopyTo(wayWas);
        Vector3 first = way[0] = round.In(from.Wrist), last = way[WayPoints - 1] = round.In(to.Wrist), joint = round.In(shoulder);
        Vector3 handFirst = round.In(from.Knuckle) - first, handLast = round.In(to.Knuckle) - last;
        float Over(Vector3 p) => MathF.Min(MathF.Sqrt(p.X * p.X + p.Z * p.Z) - round.Skin(p.Y, MathF.Atan2(p.Z, p.X)), round.OffLegs(round.From(p)));
        // (half way the wrist's RoundClear off your skin, and not folded up against its own shoulder; at either end as that arm
        // has them, if that's less. The knuckles are the hand's own to keep out, further down: kept out here, by where they'd
        // be if the hand turned evenly from the one end to the other, the wrist went 10 cm out round a hand it took to point
        // into you, and in again at the end in one corner - 1 way in 10 turned 50 degrees or more in a frame, measured)
        // (a short way: lifted less. Neither end further from the shoulder than that: no further half way)
        var apart = Vector3.Distance(first, last);
        float clear = RoundClear / round.Unit * Math.Clamp(apart * round.Unit / WayLong, WayLiftLeast, 1), knuckles = WayKnuckles / round.Unit;
        var folded = MathF.Min((upperLength + foreLength) * WayFolded, MathF.Max(Vector3.Distance(first, joint), Vector3.Distance(last, joint)));
        float clearFirst = MathF.Min(Over(first), clear), clearLast = MathF.Min(Over(last), clear);
        float knuckleFirst = MathF.Min(Over(first + handFirst), knuckles), knuckleLast = MathF.Min(Over(last + handLast), knuckles);
        float foldedFirst = MathF.Min(Vector3.Distance(first, joint), folded), foldedLast = MathF.Min(Vector3.Distance(last, joint), folded);
        float overFront = WayOverFront / round.Unit, overUnder = joint.Y - (upperLength + foreLength) * WayFolded;
        (float Front, float Side) OverAt(Vector3 p) => (p.X - joint.X, Vector3.Dot(p - joint, OverSide));
        var (overFirst, overLast) = (OverAt(first), OverAt(last));
        Vector3 OutOf(Vector3 p, float least) {
            var off = MathF.Sqrt(p.X * p.X + p.Z * p.Z);
            var push = round.Skin(p.Y, MathF.Atan2(p.Z, p.X), least) - off;
            if(push > 0) p += off > 1e-4f ? new Vector3(p.X, 0, p.Z) * (push / off) : new Vector3(push, 0, 0);
            return round.Legs > 0 ? round.In(round.OutOfLegs(round.From(p), least)) : p;
        }
        int Sweep(Span<Vector3> band, int sweeps, int pass) {
            for(; sweeps > 0; sweeps--, pass++)
                for(var n = 1; n < WayPoints - 1; n++) {
                    var i = (pass & 1) == 0 ? n : WayPoints - 1 - n;
                    var t = i / (WayPoints - 1f);
                    var mid = SmoothStep(Math.Clamp(MathF.Min(t, 1 - t) * 4, 0, 1));
                    float Least(float atFirst, float atLast, float half) { var ends = atFirst + (atLast - atFirst) * t; return ends + (half - ends) * mid; }
                    var p = (band[i - 1] + band[i + 1]) / 2;
                    if(hold.RoundOver) {
                        // (each end as it is itself, the four points next to it getting there)
                        float byFirst = 1 - SmoothStep(Math.Clamp(t / 0.4f, 0, 1)), byLast = SmoothStep(Math.Clamp((t - 0.6f) / 0.4f, 0, 1));
                        var wall = overFront - WayOverBelow * MathF.Max(0, overUnder - p.Y);
                        float Short(float one, float two, float now) => wall - MathF.Max(0, wall - one) * byFirst - MathF.Max(0, wall - two) * byLast - now;
                        var short_ = Short(overFirst.Side, overLast.Side, Vector3.Dot(p - joint, OverSide));
                        if(short_ > 0) p += OverSide * short_;
                        short_ = Short(overFirst.Front, overLast.Front, p.X - joint.X);
                        if(short_ > 0) p.X += short_;
                    }
                    p = OutOf(p, Least(clearFirst, clearLast, clear));
                    var away = p - joint;
                    float far = away.Length(), least = foldedFirst + (foldedLast - foldedFirst) * t;
                    least += (folded - least) * mid;
                    if(far < least) p = joint + (far > 1e-4f ? away / far : Vector3.UnitX) * least;
                    band[i] = p;
                }
            return pass;
        }
        // (as often a second at any frame rate: its ends move with your body, and at 30 frames a second it followed them half
        // as fast. What's left of a sweep is owed to the next frame - rounded each frame, 165 frames a second got one where
        // 144 got two - and each goes the other way along it than the last: one a frame, they all went the same way)
        if(isNew) (hold.RoundSweeps, hold.RoundPass, hold.RoundKnuckles, hold.RoundKnuckleWas) = (0.5f, 0, Quaternion.Identity, Quaternion.Identity);
        else hold.RoundSweeps = MathF.Min(hold.RoundSweeps + WaySweeps * dt * 60, WaySweeps * 4);
        var owed = isNew ? WaySweepsNew : (int)hold.RoundSweeps;
        if(!isNew) hold.RoundSweeps -= owed;
        hold.RoundPass = Sweep(way, owed, hold.RoundPass);
        // (...and no point of it further in a frame than its ends went themselves, but for WayPull. Pulled as far as it
        // would go every frame, a point that had come to lie between your thighs went out of the one leg and of the
        // other by turns, 3 to 8 cm a frame, and the wrist's step on it changed by 6.5 cm in one; held to this, by 1.3.
        // Over 228 ways it's 2.4 at most, and the elbow's is over 2 cm on 1 of them against 2. Measured)
        if(!isNew) {
            var pull = MathF.Max(Vector3.Distance(first, wayWas[0]), Vector3.Distance(last, wayWas[WayPoints - 1])) + WayPull * Math.Clamp(dt, 0, 0.1f) / round.Unit;
            for(var i = 1; i < WayPoints - 1; i++) {
                var moved = way[i] - wayWas[i];
                var far = moved.Length();
                if(far > pull) way[i] = wayWas[i] + moved * (pull / far);
            }
        }
        if(twoSides) {
            static float Long(ReadOnlySpan<Vector3> band) { var all = 0f; for(var i = 1; i < band.Length; i++) all += Vector3.Distance(band[i - 1], band[i]); return all; }
            (otherSide[0], otherSide[WayPoints - 1]) = (first, last);
            Sweep(otherSide, WaySweepsNew, 0);
            if(Long(otherSide) < Long(way) * WayLegBack) otherSide.CopyTo(way);
        }
        var wayLong = 0f;   // (m)
        for(var i = 1; i < WayPoints; i++) wayLong += Vector3.Distance(way[i - 1], way[i]) * round.Unit;
        // the arm with its wrist so far along the way: which way the elbow points is each end's own way, as an angle round the
        // line from the shoulder to the wrist, and from the one angle to the other as the way goes, the short way round. The
        // angle's counted from one line across the way, kept for the whole of it: the one the lines to the way stay furthest
        // from, so none of them comes near it. (Read off the pose as blended, the elbow against the line to the way: it went to nothing and
        // came back on the other side whenever the two were near each other - the elbow up to 30 cm over in one frame, 1 way
        // in 4. Each end's side carried to the way's line, and the angle between them there: that ran on as the line moved,
        // by 280 degrees thigh to head. Both arms as one turn each and the turn between: its line left the way's, the same.)
        Vector3 alongFirst = SafeNormal(from.Wrist - from.Shoulder, -Vector3.UnitY), alongLast = SafeNormal(to.Wrist - to.Shoulder, -Vector3.UnitY);
        if(isNew) {
            // (looked for all round: square to the two ends' lines isn't it - arm down to hand on head, they're near enough one
            // line, and the hand comes up in front; a hand by its own shoulder goes half round it)
            const int Lines = 64;
            Span<Vector3> lines = stackalloc Vector3[WayPoints];
            for(var i = 0; i < WayPoints; i++) lines[i] = SafeNormal(round.From(way[i]) - shoulder, alongFirst);
            var (square, nearest) = (round.Out, float.MaxValue);
            for(var c = 0; c < Lines; c++) {
                float high = 1 - (c + 0.5f) / Lines, wide = MathF.Sqrt(1 - high * high), about = c * 2.3999632f;
                var one = round.Front * (wide * MathF.Cos(about)) + round.Up * high + round.Out * (wide * MathF.Sin(about));
                var near_ = 0f;
                foreach(var line in lines) near_ = MathF.Max(near_, MathF.Abs(Vector3.Dot(one, line)));
                if(near_ < nearest) (square, nearest) = (one, near_);
            }
            hold.RoundAcross = Vector3.Normalize(new Vector3(Vector3.Dot(square, round.Front), Vector3.Dot(square, round.Up), Vector3.Dot(square, round.Out)));
        }
        var across = Vector3.Normalize(round.Front * hold.RoundAcross.X + round.Up * hold.RoundAcross.Y + round.Out * hold.RoundAcross.Z);
        Vector3 From(Vector3 dir) => SafeNormal(across - dir * Vector3.Dot(across, dir), SafeNormal(Vector3.Cross(dir, round.Front), round.Up));
        float Side((Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Knuckle) arm, Vector3 along) {
            var side = arm.Elbow - arm.Shoulder;
            side -= along * Vector3.Dot(side, along);
            if(side.LengthSquared() < upperLength * upperLength * 1e-4f) return float.NaN;   // (a straight arm's points nowhere)
            var from = From(along);
            return MathF.Atan2(Vector3.Dot(Vector3.Cross(from, side), along), Vector3.Dot(from, side));
        }
        float sideFirst = Side(from, alongFirst), sideLast = Side(to, alongLast);
        if(float.IsNaN(sideFirst)) sideFirst = float.IsNaN(sideLast) ? 0 : sideLast;
        if(float.IsNaN(sideLast)) sideLast = sideFirst;
        var turn = MathF.IEEERemainder(sideLast - sideFirst, 2 * MathF.PI);
        if(!isNew) turn = hold.RoundTurn + MathF.IEEERemainder(turn - hold.RoundTurn, 2 * MathF.PI);   // (...the way round it set off)
        void Aim(float along, float turn, out Vector3 dir, out Vector3 pole, out float out_, out float up, out Vector3 reached) {
            var goal = round.From(WayAt(way, along));
            dir = SafeNormal(goal - shoulder, -Vector3.UnitY);
            var d = Math.Clamp(Vector3.Distance(goal, shoulder), near, most);
            var cos = Math.Clamp((upperLength * upperLength + d * d - foreLength * foreLength) / (2 * upperLength * MathF.Max(d, 1e-4f)), -1, 1);
            (out_, up) = (upperLength * cos, upperLength * MathF.Sqrt(MathF.Max(0, 1 - cos * cos)));
            reached = shoulder + dir * d;
            pole = Vector3.Transform(From(dir), Quaternion.CreateFromAxisAngle(dir, sideFirst + turn * along));
        }
        Vector3 ElbowAt(Vector3 dir, Vector3 pole, float out_, float up, float swing) => shoulder + dir * out_ + Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(dir, swing)) * up;
        // the elbow swung out of you: worked out for the whole way at once, as it sets off - how far at each of a few steps along
        // it, the cheapest all told, and from one step to the next no more than the wrist goes itself - not for the wrist where
        // it is now alone. (That way it went to whichever swing was cheapest that frame: out and back in, or over to another
        // one half way - the elbow 2 cm or more from one frame's move to the next on 1 way in 4, up to 10.) As deep as the arms
        // at either end are themselves is no reason to swing: a forearm laid across your chest reads as in the outline. A
        // little way in for a few frames is none either: nobody sees that, and everybody sees the elbow dodge it.
        const int Stages = 8, Swings = Stages / 2, States = 2 * Swings + 1;
        const float SwingSmooth = 16f, SwingElbow = 1.2f, SwingStepLeast = 3 * MathF.PI / 180, SwingStepMost = 15 * MathF.PI / 180;
        const float TurnLongLeast = 135 * MathF.PI / 180, TurnLongPrice = 12f;
        var plan = hold.RoundSwings ??= new float[Stages + 1];
        if(isNew) {
            var thick = 0.035f / round.Unit;
            var swingStep = Math.Clamp(SwingElbow * wayLong / Stages / (upperLength * round.Unit), SwingStepLeast, SwingStepMost);
            Span<float> deepFirst = stackalloc float[7], deepLast = stackalloc float[7], steps = stackalloc float[Stages + 1];
            for(var n = 0; n < 7; n++) {
                var share = (n < 4 ? n + 1 : n - 1) / 5f;
                deepFirst[n] = MathF.Max(0, round.Deep(n < 4 ? Vector3.Lerp(from.Elbow, from.Wrist, share) : Vector3.Lerp(from.Shoulder, from.Elbow, share)) + thick);
                deepLast[n] = MathF.Max(0, round.Deep(n < 4 ? Vector3.Lerp(to.Elbow, to.Wrist, share) : Vector3.Lerp(to.Shoulder, to.Elbow, share)) + thick);
            }
            float Plan(float turn, ReadOnlySpan<float> deepFirst, ReadOnlySpan<float> deepLast, Span<float> steps) {
                Span<float> cost = stackalloc float[States], costNext = stackalloc float[States];
                Span<sbyte> cameBy = stackalloc sbyte[(Stages - 1) * States];
                cost.Fill(float.MaxValue);
                cost[Swings] = 0;
                var stepPrice = swingStep * swingStep * SwingSmooth;
                for(var j = 1; j < Stages; j++) {
                    var along = j / (float)Stages;
                    Aim(along, turn, out var dirThere, out var poleThere, out var outThere, out var upThere, out var reachedThere);
                    for(var k = 0; k < States; k++) {
                        var (least, by) = (float.MaxValue, Swings);
                        for(var b = Math.Max(k - 1, 0); b <= Math.Min(k + 1, States - 1); b++) {
                            if(cost[b] == float.MaxValue) continue;
                            var total = cost[b] + (k == b ? 0 : stepPrice);
                            if(total < least) (least, by) = (total, b);
                        }
                        costNext[k] = least;
                        cameBy[(j - 1) * States + k] = (sbyte)by;
                        if(least == float.MaxValue) continue;
                        var swing = (k - Swings) * swingStep;
                        var put = ElbowAt(dirThere, poleThere, outThere, upThere, swing);
                        var price = swing * swing * 0.15f;
                        for(var n = 0; n < 7; n++) {
                            var at = n < 4 ? Vector3.Lerp(put, reachedThere, (n + 1) / 5f) : Vector3.Lerp(shoulder, put, (n - 1) / 5f);
                            var deep = MathF.Max(0, round.Deep(at) + thick - (deepFirst[n] + (deepLast[n] - deepFirst[n]) * along)) * round.Unit * 100;   // (cm)
                            price += deep * deep;
                        }
                        costNext[k] += price;
                    }
                    costNext.CopyTo(cost);
                }
                var (leastAll, state) = (float.MaxValue, Swings);
                for(var b = Swings - 1; b <= Swings + 1; b++) {
                    var total = cost[b] + (b == Swings ? 0 : stepPrice);
                    if(total < leastAll) (leastAll, state) = (total, b);
                }
                for(var j = Stages - 1; j >= 1; j--) {
                    steps[j] = (state - Swings) * swingStep;
                    state = cameBy[(j - 1) * States + state];
                }
                steps[0] = steps[Stages] = 0;
                return leastAll;
            }
            // (from the one side to the other the short way round. Near half a turn there's little in it: then the other way,
            // if this one's through you and that one isn't)
            var price = Plan(turn, deepFirst, deepLast, steps);
            if(MathF.Abs(turn) > TurnLongLeast) {
                var turnLong = turn - MathF.Sign(turn) * 2 * MathF.PI;
                Span<float> stepsLong = stackalloc float[Stages + 1];
                if(Plan(turnLong, deepFirst, deepLast, stepsLong) + (MathF.Abs(turnLong) - MathF.Abs(turn)) * TurnLongPrice < price) {
                    turn = turnLong;
                    stepsLong.CopyTo(steps);
                }
            }
            steps.CopyTo(plan);
        }
        hold.RoundTurn = turn;
        if(hold.Waiting || hold.ReachFor <= 0) {
            // (as long as the part of the arm that goes furthest needs: the wrist, or the elbow if that has to go half round)
            var elbowLong = 0f;
            var before = from.Elbow;
            for(var j = 1; j <= Stages && isNew; j++) {
                Aim(j / (float)Stages, turn, out var dirThere, out var poleThere, out var outThere, out var upThere, out _);
                var put = ElbowAt(dirThere, poleThere, outThere, upThere, plan[j]);
                elbowLong += Vector3.Distance(before, put) * round.Unit;
                before = put;
            }
            hold.ReachFor = Math.Clamp(ReachTime + MathF.Max(wayLong, elbowLong) * ReachPerMetre, ReachTime, ReachTimeMost);
        }
        // (between the steps: one line with no corner in it, nor in how fast it turns)
        var x = Math.Clamp(w, 0, 1) * Stages;
        var i0 = Math.Min((int)x, Stages - 1);
        float Step(int i) => i < 0 ? -plan[-i] : i > Stages ? -plan[2 * Stages - i] : plan[i];
        float f = x - i0, f2 = f * f, f3 = f2 * f;
        hold.RoundSwing = ((1 - 3 * f + 3 * f2 - f3) * Step(i0 - 1) + (3 * f3 - 6 * f2 + 4) * Step(i0) + (-3 * f3 + 3 * f2 + 3 * f + 1) * Step(i0 + 1) + f3 * Step(i0 + 2)) / 6;
        Aim(w, turn, out var dir, out var pole, out var outNow, out var upNow, out var reached);
        var newElbow = ElbowAt(dir, pole, outNow, upNow, hold.RoundSwing);
        // (what a turn was held back is gone by the way's end)
        var along = isNew ? 0 : Math.Clamp((1 - w) / MathF.Max(1 - hold.RoundGone, 1e-4f), 0, 1);
        hold.RoundGone = w;
        RotateSubtree(body, pose, upper, shoulder, AimedOn(ref hold.RoundUpper, elbow - shoulder, newElbow - shoulder, isNew, along, dt), touched);
        if(!Read(pose, fore, out var elbowNow, out _) || !Read(pose, hand, out var wristNow, out _)) return;
        RotateSubtree(body, pose, fore, elbowNow, AimedOn(ref hold.RoundFore, wristNow - elbowNow, reached - elbowNow, isNew, along, dt), touched);
        // the hand: turned at the wrist till its knuckles are no deeper in you than the way keeps them. (The pose between two
        // hands on you can point one into you: the palm up to 6 cm in on the way over, 14 of 228, measured)
        var knuckle = BoneIndex(body, pose, $"j_naka_a_{SideName[side]}");
        if(knuckle < 0 || !Read(pose, hand, out var wristAt, out _) || !Read(pose, knuckle, out var knuckleAt, out _)) return;
        var gone = Math.Clamp(w, 0, 1);
        var knuckleLeast = knuckleFirst + (knuckleLast - knuckleFirst) * gone;
        knuckleLeast += (knuckles - knuckleLeast) * SmoothStep(Math.Clamp(MathF.Min(gone, 1 - gone) * 4, 0, 1));
        var knuckleIn = round.In(knuckleAt);
        var knuckleOut = OutOf(knuckleIn, knuckleLeast);
        // (...that turn gone with as it changes, but not over a step in it, and none of it left at the way's end. Over the
        // top of your head the outline's a step - nothing above it, your whole head under - and a knuckle that came in
        // under it was out at your head's side the same frame: the hand flung 60 degrees a frame for five, a hop of
        // 13 cm. A step's left out, and what the hand's then short of is made up no faster than a hand turns. All of the
        // turn held to that speed, the hand fell behind where there was no step, and was a centimetre or more further
        // under your outline on its way over on 18 ways of 228: as it is on 14, with no limit at all on 6. Measured)
        static float Apart(Quaternion a, Quaternion b) => 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(a, b)), 0, 1));
        var wanted = knuckleOut != knuckleIn ? FromTo(knuckleAt - wristAt, round.From(knuckleOut) - wristAt) : Quaternion.Identity;
        var time = Math.Clamp(dt, 0, 0.1f);
        var stepMost = WayKnuckleStep * time;
        var kept = Apart(hold.RoundKnuckleWas, wanted) <= stepMost ? Quaternion.Normalize(wanted * Quaternion.Inverse(hold.RoundKnuckleWas) * hold.RoundKnuckles) : hold.RoundKnuckles;
        hold.RoundKnuckleWas = wanted;
        var apartNow = Apart(kept, wanted);
        var step = WayKnuckleTurn * time;
        hold.RoundKnuckles = apartNow <= step ? wanted : Quaternion.Normalize(Quaternion.Slerp(kept, wanted, step / apartNow));
        var drawn = Quaternion.Slerp(Quaternion.Identity, hold.RoundKnuckles, SmoothStep(Math.Clamp((1 - gone) * 8, 0, 1)));
        if(!drawn.IsIdentity) RotateSubtree(body, pose, hand, wristAt, drawn, touched);
    }
}
