using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using Ape;
using Ape.Game;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// A character's body as APE measures it (its breasts, butt, waist, limbs...), with its bones as they are now, for any
// part of Slappy that asks (MeasuredFor). Behind Settings.MeasuredSpots: the breasts' and butt's circles, the front of a
// breast and the nipples go by it, and so do its parts: a pussy's / butthole's spot left as it comes and how wide it is, the
// shaft's thickness, the balls, a held tail and ear, and what goes on them (milk, a plug, a wand, a collar's ring, a lick, drool). Never of a Lalafell's or a child's body. Not there (yet), or the setting off:
// nothing, and whoever asked does it the old way.
//  - a body is read and measured in the background, once for each thing worn, one after another (you, your target and who you
//    hold or have on a leash first) and only what was measured is kept: everyone about can have theirs. Let go of when not
//    asked for a while, in another area and with the setting off;
//  - its spots are in the rest pose, and go with its bones: model space, as everything read off the pose here is;
//  - it's for a crowd: only the bones a spot goes with are worked out, for whoever was asked about lately, and nothing's
//    made anew from frame to frame.
public sealed partial class Plugin {
    private const int MeasuredMost = 64;            // (characters at once)
    private const long MeasuredKeptMs = 10_000;     // (not asked for this long: let go of)
    private const long MeasuredLatelyMs = 500;      // (not asked for this long: its bones aren't looked at)
    private const int MeasuredWait = 5;             // (frames with bones not in sync: as last seen, no longer)
    private const int MeasuredClosedMs = 250;       // (an opening not posed by us for this long is closed)
    private const float MeasuredNear = 0.02f;       // (m, at rest: a skin point this near a measured spot is that spot)

    internal sealed class Measured(nint draw, ushort index, uint entity, int rank) {
        public readonly nint Draw = draw;           // (what's drawn for it, and its place among the objects: someone else
        public readonly ushort Index = index;       // at the same address has others - MeasuredSame)
        public readonly uint Entity = entity;       // (whose it is)
        public int Rank = rank;                     // (MeasuredRank, a moment ago)
        public bool Here = true;                    // (not let go of)
        public long AskedAt;
        public int Waited;
        public int PosedFrame = -1;                 // (the last measuredFrame its bones were looked at)
        public bool Good;                           // (its bones were as they should be then)
        public BodyMeasures? Body;                  // (what was measured...)
        public MeasuredOutfit? Outfit;              // (...and what's made from it: there whenever Body is)
        public BodyShape? Shape => Body?.Shape;
        public BodyParts? Parts => Body?.Parts;
        public OpeningPlace?[] Openings = new OpeningPlace?[2];   // (its pussy's and butthole's places: MeasuredOpenings - kept while it's measured again)
        public MouthPlace? Mouth;                                 // (its mouth's: kept likewise)
        public MeasuredRests? Rests;                              // (its points on one bone: kept likewise)
        public long OpenedAt;                       // (when we last posed an opening of it: HolePose)
        public int ClitMoved = -10;                 // (the last frame we moved her clit: HolePose, ApplyClits)
        public Matrix4x4?[] ClitOnHip = [];         // (as Outfit's Clit: its own bones against the hip's as last drawn when we hadn't - none: not seen yet)
        public MeasuredNeeds? Needs;                // (which of its bones are kept up: there once they've been looked at)
        public Matrix4x4[] Seen = Array.Empty<Matrix4x4>();    // (as last drawn: only the ones in Needs.All are kept up)
        public SkinCloud? FrontCloud;               // (the skin and the body MeasuredFrontVertex looked at last...)
        public BodyMeasures? FrontBody;
        public readonly int[] Front = new int[2];   // (...and what it found: -1 none, -2 not looked)
        // (the bone update's: MeasuredBones)
        public Matrix4x4[] Bones = Array.Empty<Matrix4x4>();
        public MeasuredBone[] Now = Array.Empty<MeasuredBone>();   // (as NowNeeds.All, on this skeleton)
        public MeasuredNeeds? NowNeeds;                            // (the bones Now was made for)
        public Rig? Rig;                                       // (...and that skeleton)
        public int Recorded = -10, RecordedBefore = -10;       // (the last two frames RecordPre took its bones)
        public int OwnRecorded = -10;                          // (...and the last MeasuredRecord did)
    }

    /// <summary>One of a measured body's bones for the bone update: where it is in the skeleton, and what's done to it after us
    /// (Customize+) where nobody else takes that down - frames: last asked for, taken as we left it, compared with as drawn.</summary>
    internal struct MeasuredBone {
        public int At, Asked, Recorded, Changed;
        public int Hidden;   // (last taken with your head hidden in first person: from Changed on, Change has that in it - DrawnBone)
        public Matrix4x4 Before, Change;
    }

    /// <summary>The bones looked at for one person: the outfit's, and at the end what the surface to hit needs beside them, while
    /// there is one (ShotHits.cs). Made again whenever the surface is another object - a better one can come for the same measures -
    /// so nothing in here is ever for another surface. Never changed once made: the UI makes it, the bone update reads it.</summary>
    internal sealed class MeasuredNeeds {
        public readonly BodyMeasures Of;
        public readonly int Own;                  // (how many are the outfit's: a place in its Needs is the same place in All)
        public readonly int[] All;
        public readonly HitSurface? Hits;
        public readonly int[] ForHits = [];       // (the surface's bones: their places in All)
        public readonly bool[] Take = [];         // (which of the surface's Parts are landed on)

        public MeasuredNeeds(BodyMeasures of, int[] own, HitSurface? hits) {
            (Of, Own, All, Hits) = (of, own.Length, own, hits);
            if(hits == null) return;
            var all = All = own.Concat(hits.Bones).Distinct().ToArray();   // (own's are each there once, so they stay where they are)
            ForHits = Array.ConvertAll(hits.Bones, b => Array.IndexOf(all, b));
            Take = hits.Where(part => ShotTakes(of, part));
        }
    }

    /// <summary>Where an opening's skin is, in the hip bone's own space: at rest and as last drawn closed. Start: the StartBy a
    /// spot comes with, there (it's At and StartBy together that sit on the opening). Canal: the way its canal runs in from
    /// there, as last drawn closed (none: this body has none that tells). Into: the way in there whatever it has - along that
    /// canal, else straight in through the skin about it. Clit: a pussy's, there as last drawn - but not as far as we moved it, a
    /// lick pulling it along (none: this body has none that tells).</summary>
    internal sealed class OpeningPlace(Vector3 rest, Vector3 now, Vector3 start, Vector3 canal, Vector3 into) {
        public readonly Vector3 Rest = rest, Start = start;
        public Vector3 Now = now, Canal = canal, Into = into, Clit;
    }

    /// <summary>Where a mouth is, in the head bone's own space: the middle of the lips at rest (shut) and as last drawn, and the
    /// back of it. Size: how big the head's drawn.</summary>
    internal sealed class MouthPlace(Vector3 rest, Vector3 now, Vector3 back) {
        public readonly Vector3 Rest = rest, Back = back;
        public Vector3 Now = now;
        public float Size = 1f;
    }

    /// <summary>Points of a body at rest, each in the own space of a bone that's read anyway: for where the usual body's fixed
    /// point stood, on the pose as it is just then. Never changed once made (the bone update reads it too). Null: not
    /// measured.</summary>
    internal sealed class MeasuredRests {
        public readonly Vector3? Tip;           // (its shaft's very end: against TipBone's...)
        public readonly bool TipSoft;           // (...of the flaccid one)
        public readonly float? TipPast;         // (how far its shaft's skin goes on past the last joint, as a share of its joints' length: dpsTips...)
        public readonly float ShaftJoints;      // (...and that length, as a share of how far the skin goes)
        public readonly Vector3? LipsBy;        // (LineUpShift: the lips' middle from where their joints have it, against the head's bone...)
        public readonly Vector3? BreastsBy;     // (...and the breasts' from where TitsBreasts has the usual one's, against the chest's)
        public readonly Vector3? Tongue;        // (its tongue's very end, against its last bone's: DroolAnchor)

        public MeasuredRests(BodyMeasures body) {
            bool Rest(string name, out Matrix4x4 bone, out Matrix4x4 undo) {
                bone = undo = default;
                if(body.BoneNamed(name) is not (>= 0 and var at)) return false;
                bone = body.Bones[at].Reference;
                return Matrix4x4.Invert(bone, out undo);
            }
            static bool Near(Vector3 v, float most) => float.IsFinite(v.X + v.Y + v.Z) && v.Length() < most;   // (a point that could be that part's)
            if(body.Parts.Shaft is { } shaft) {
                TipSoft = body.Parts.ShaftSoft;
                if(Rest(TipBone(TipSoft ? PenisFlaccid : PenisErect), out _, out var undo) && Vector3.Transform(shaft.Tip.Rest, undo) is var tip && Near(tip, TipPointMost)) Tip = tip;
                var chain = TipSoft ? FlaccidBones : ErectBones;
                var joints = 0f;
                for(var i = 1; i < chain.Length; i++) joints += Rest(chain[i - 1], out var one, out _) && Rest(chain[i], out var next, out _) ? Vector3.Distance(one.Translation, next.Translation) : float.NaN;
                if(shaft.Bones.Length == chain.Length && joints > 0.01f && shaft.Run > 0.01f) (TipPast, ShaftJoints) = (Math.Clamp(shaft.Run / joints - 1f, 0f, 0.6f), joints / shaft.Run);
            }
            if(body.Parts.Tongue is { Bones.Length: > 0 } tongue && body.Bones[tongue.Bones[^1]].Name == TongueEnd && Rest(TongueEnd, out _, out var ofTongue) &&
               Vector3.Transform(tongue.Tip.Rest, ofTongue) is var end && Near(end, 0.05f)) Tongue = end;
            if(body.Parts.Lips is { } lips && Rest(DpsBone(2), out _, out var ofHead)) {
                var joints = Vector3.Zero;
                var found = 0;
                foreach(var name in LineUpLips) if(Rest(name, out var joint, out _)) { joints += joint.Translation; found++; }
                // (4 mm in front of their joints: as KissLipsBase has the lips)
                if(found == LineUpLips.Length && Vector3.TransformNormal(lips.Middle.Rest - (joints / found + new Vector3(0f, 0f, 0.004f)), ofHead) is var by && Near(by, 0.1f)) LipsBy = by;
            }
            if(body.Shape.Breast(true) is not { } left || body.Shape.Breast(false) is not { } right ||
               !Rest("j_mune_l", out var leftBone, out var ofLeft) || !Rest("j_mune_r", out var rightBone, out var ofRight)) return;
            if(!Near(Vector3.Transform(left.Middle.Rest, ofLeft), 0.3f) || !Near(Vector3.Transform(right.Middle.Rest, ofRight), 0.3f) || !(left.Radius + right.Radius is > 0.02f and < 0.6f)) return;
            var usual = (Vector3.Transform(TitsFrontL * (TitsBreastLength * 0.5f), leftBone) + Vector3.Transform(TitsFrontR * (TitsBreastLength * 0.5f), rightBone)) * 0.5f;
            if(Rest(DpsBone(DpsTits), out _, out var ofChest) && Vector3.TransformNormal((left.Middle.Rest + right.Middle.Rest) * 0.5f - usual, ofChest) is var off && Near(off, 0.1f)) BreastsBy = off;
        }
    }

    /// <summary>What's worked out once from what was measured, for everyone who wears the same. A spot's bones: their places in
    /// Needs.</summary>
    internal sealed class MeasuredOutfit {
        public readonly int[] Needs;                            // (the bones all the spots asked for here go with, the hip too)
        public readonly int[][] Balls = new int[4][], Fronts = new int[2][], Holes = new int[2][];   // (breasts, then butt: left, right)
        public readonly int[][] Nipples = new int[2][], Testicles = new int[2][];   // (left, right)
        public readonly int[] Neck;                             // (the cut a collar goes round)
        public readonly (int Bone, Matrix4x4? OnHip)[] Clit = [];   // (these are places in the body's bones - and its own bones as they rest against the hip's)
        public readonly int[] Hip = new int[2];                 // (each opening's bone)
        public readonly int[] HipOnly;                          // (the butthole's, as MeasuredBones takes it - the pussy's is the same one)
        public readonly int[] Shaft;                            // (its shaft's rings, root and tip)
        public readonly BodyRing[] ShaftCuts;                   // (what goes round it: MeasuredShaftRing)
        public readonly OpeningPlace?[] Rest = new OpeningPlace?[2];
        public readonly MouthPlace? Mouth;
        public readonly int Head;                               // (the mouth's bone)
        public readonly (string? Bone, Vector3 Tip)[] Ears = new (string?, Vector3)[2];   // (one-bone or not: its first bone, the tip in that one's space)
        public readonly TailFit?[] Fits = new TailFit?[3];      // (made from Parts' tail and ears - TailFit.cs)
        public readonly MeasuredRests Rests;

        public MeasuredOutfit(BodyMeasures body) {
            Rests = new(body);
            BodyBall?[] balls = [body.Shape.Breast(true), body.Shape.Breast(false), body.Shape.Butt(true), body.Shape.Butt(false)];
            BodyOpening?[] holes = [body.Parts.Front, body.Parts.Rear];
            static int[] Of(BodySpot[] spots) => BodyMeasures.NeededBy(spots);
            for(var i = 0; i < 4; i++) Balls[i] = balls[i] is { } b ? Of([b.Middle, b.Front]) : [];
            for(var i = 0; i < 2; i++) {
                Fronts[i] = balls[i] is { } b ? Of([b.Front]) : [];
                Nipples[i] = body.Shape.Nipple(i == 0) is { } nipple ? Of([nipple]) : [];
                Testicles[i] = body.Parts.Testicle(i == 0) is { } testicle ? Of([testicle.Middle, testicle.Front]) : [];
                Holes[i] = holes[i] is { } h ? Of([h.Spot, .. h.Left, .. h.Right, h.Inner ?? h.Spot]) : [];
                Hip[i] = body.BoneNamed(DpsBone(i));
            }
            // (from its root on, where there's one: the first ring after it is still open to the body on a side - up to 11 mm off
            // the shaft's middle, toward its closed side - and left out)
            ShaftCuts = body.Parts.Shaft is not { } round ? [] : round.Root is { } root ? [root, .. round.Rings.Skip(1)] : round.Rings;
            Shaft = body.Parts.Shaft is { } shaft ? Of([.. shaft.Rings.Concat(ShaftCuts).Select(r => r.Middle), shaft.Tip]) : [];
            Neck = body.Shape.Neck is { } neck ? Of([neck.Front, neck.Back, neck.Left, neck.Right]) : [];
            if(body.Parts.Clit is { } clit && Hip[0] >= 0 && Matrix4x4.Invert(body.Bones[Hip[0]].Reference, out var offHip))
                Clit = Array.ConvertAll(Of([clit]), b => (b, body.Bones[b] is var bone && (bone.Name.StartsWith("iv_kuritto", StringComparison.Ordinal) || bone.Name.StartsWith("nf_clit", StringComparison.Ordinal)) ? bone.Reference * offHip : (Matrix4x4?)null));
            Head = body.BoneNamed(DpsBone(2));
            if(body.Parts.Lips is { Back: { } inmost } lips && Head >= 0 &&
               Matrix4x4.Decompose(body.Bones[Head].Reference, out _, out var headTurn, out var head)) {
                var undo = Quaternion.Inverse(headTurn);
                var at = Vector3.Transform(lips.Middle.Rest - head, undo);
                Mouth = new(at, at, Vector3.Transform(inmost.Rest - head, undo));
            }
            var mouth = Mouth != null ? Of([body.Parts.Lips!.Middle]).Append(Head) : [];
            Needs = Balls.Concat(Fronts).Concat(Holes).Concat(Nipples).Concat(Testicles).SelectMany(b => b).Concat(Shaft).Concat(Neck).Concat(Clit.Select(b => b.Bone)).Concat(Hip).Concat(mouth).Where(b => b >= 0).Distinct().Order().ToArray();
            foreach(var part in new[] { Balls, Fronts, Holes, Nipples, Testicles })
                for(var i = 0; i < part.Length; i++) part[i] = Array.ConvertAll(part[i], b => Array.IndexOf(Needs, b));
            Shaft = Array.ConvertAll(Shaft, b => Array.IndexOf(Needs, b));
            Neck = Array.ConvertAll(Neck, b => Array.IndexOf(Needs, b));
            HipOnly = Hip[1] >= 0 ? [Array.IndexOf(Needs, Hip[1])] : [];
            var still = Array.ConvertAll(body.Bones, b => b.Reference);
            for(var i = 0; i < 2; i++) {
                if(holes[i] is { } h && Hip[i] >= 0 && Matrix4x4.Decompose(body.Bones[Hip[i]].Reference, out _, out var turn, out var bone)) {
                    var undo = Quaternion.Inverse(turn);
                    var at = Vector3.Transform(h.Spot.Rest - bone, undo);
                    if(float.IsFinite(at.X + at.Y + at.Z)) Rest[i] = new(at, at, Vector3.Transform(DpsDefault(i).StartBy, undo),
                        h.Inner is { } inner ? Vector3.Transform(Vector3.Normalize(inner.Rest - h.Spot.Rest), undo) : default,
                        SafeNormal(Vector3.Transform(h.Into(still), undo), default)) { Clit = i == 0 && body.Parts.Clit is { } button ? Vector3.Transform(button.Rest - bone, undo) : default };
                }
                if(body.Parts.Ear(i == 0) is { Bones.Length: > 0 } ear && Matrix4x4.Invert(body.Bones[ear.Bones[0]].Reference, out var back))
                    Ears[i] = (body.Bones[ear.Bones[0]].Name, Vector3.Transform(ear.Tip.Rest, back));
            }
        }
    }

    internal static readonly ConcurrentDictionary<nint, Measured> measured = new();
    internal static readonly ConditionalWeakTable<BodyMeasures, MeasuredOutfit> measuredOutfits = new();
    internal static KeyValuePair<nint, Measured>[] measuredNow = [];   // (measured as a list, made again when someone came or went)
    internal static bool measuredChanged;                              // (someone did since)
    internal static readonly nint[] measuredOrder = new nint[MeasuredMost];
    internal static LiveCrowd? measuredCrowd;
    internal static CharacterCapture? measuredCapture;
    internal static uint measuredArea;
    internal static int measuredFrame;
    internal static nint measuredSelf, measuredTarget;
    internal static nint[] measuredShot = [];   // (who a shot could land on now, or in a moment: MeasuredAskShot - a new array each time)

    /// <summary>That character's measured body, asked for by this: null while there's none (being read, too many others, not
    /// allowed, the setting off). Its Shape and Parts are there when it is. <paramref name="ask"/> false: only if it's there
    /// already (for what's asked about everyone near: a crowd would take the places there are).</summary>
    internal static Measured? MeasuredFor(nint actor, bool ask = true) =>
        MeasuredAsk(actor, ask) is { Good: true, Body: not null } m ? m : null;

    /// <summary>The same, there or not yet.</summary>
    internal static unsafe Measured? MeasuredAsk(nint actor, bool ask = true) {
        if(!measuredTold.Wanted() || actor == 0 || !MeasuredAllowed(actor)) return null;
        Measured? before = null;
        if(measured.TryGetValue(actor, out var m) && !MeasuredSame(actor, m)) { MeasuredLetGo(actor, m); before = m; m = null; }
        if(!ask) return m;
        if(m == null) {
            var rank = MeasuredRank(actor);
            if(measured.Count >= MeasuredMost && !MeasuredMakeRoom(rank)) return null;
            var obj = &((GameCharacter*)actor)->GameObject;
            m = measured.GetOrAdd(actor, new Measured((nint)obj->DrawObject, obj->ObjectIndex, obj->EntityId, rank));
            measuredChanged = true;
            if(before != null && before.Entity == m.Entity) (m.Openings, m.Mouth, m.Rests) = (before.Openings, before.Mouth, before.Rests);   // (drawn anew: till it's measured)
        }
        m.AskedAt = Environment.TickCount64;
        return m;
    }

    /// <summary>Still who was measured, and there: at the same place among the objects, drawn by the same object.</summary>
    internal static unsafe bool MeasuredSame(nint actor, Measured m) =>
        Objects.GetObjectAddress(m.Index) == actor && (nint)((GameCharacter*)actor)->GameObject.DrawObject == m.Draw;

    internal static void MeasuredLetGo(nint actor, Measured m) {
        m.Here = false;
        measured.TryRemove(actor, out _);
        measuredChanged = true;
    }

    /// <summary>All places taken: whoever comes after this one, or wasn't asked for lately, and was asked for longest ago is let
    /// go of. False: there's nobody like that.</summary>
    internal static bool MeasuredMakeRoom(int rank) {
        var askedAt = long.MaxValue;
        KeyValuePair<nint, Measured> oldest = default;
        var lately = Environment.TickCount64 - MeasuredLatelyMs;
        foreach(var one in measuredNow)
            if(one.Value.Here && one.Value.AskedAt < askedAt && (one.Value.Rank > rank || one.Value.AskedAt < lately)) { oldest = one; askedAt = one.Value.AskedAt; }
        if(oldest.Value == null) return false;
        MeasuredLetGo(oldest.Key, oldest.Value);
        return true;
    }

    private const int MeasuredShot = 4, MeasuredAnyone = 5, MeasuredIdle = 6;

    /// <summary>Who comes first: you, your target, who you hold (or carry), who's on a leash of yours (GPose: on any there), who
    /// a shot could land on - then anyone, those not asked for lately last. (Of those asked for, only ever one further down is let go of for another:
    /// two that want the same place don't take turns.)</summary>
    internal static int MeasuredRank(nint actor) {
        if(actor == measuredSelf) return 0;
        if(actor == measuredTarget) return 1;
        return measuredTold.Tied(actor) switch {
            MeasuredTie.Held => 2,
            MeasuredTie.Leashed => 3,
            _ => Array.IndexOf(measuredShot, actor) >= 0 ? MeasuredShot : MeasuredAnyone,
        };
    }

    /// <summary>(UI) whoever a shot in the air could land on, and everyone in a DPS with you (before the first one): measured,
    /// and their skin read - also of whoever joined since it began.</summary>
    internal static void MeasuredAskShot() {
        measuredShot = measuredTold.ShotAt();
        foreach(var actor in measuredShot) { MeasuredAsk(actor); RequestSkin(actor); }
    }

    /// <summary>(RecordPre) its bones taken this frame as we leave them: what Customize+ does to them is known the next.</summary>
    internal static void MeasuredRecorded(nint actor) {
        if(!measuredTold.Wanted() || !measured.TryGetValue(actor, out var m) || m.Recorded == renderFrame) return;
        m.RecordedBefore = m.Recorded;
        m.Recorded = renderFrame;
    }

    /// <summary>(The bone update) what RecordPre does, for someone only their measured spots are looked at: just the bones asked
    /// for lately. RecordPre and its comparing go over the whole skeleton - too much for everyone who has clamps on.</summary>
    internal static unsafe void MeasuredRecord(nint actor) {
        if(!measured.TryGetValue(actor, out var m) || m.NowNeeds == null || m.NowNeeds.Of != m.Body || !MeasuredSame(actor, m)) return;
        var pose = Pose(actor, out _);
        if(pose == null || Skeletons.Of(pose) != m.Rig) return;
        var model = pose->GetSyncedPoseModelSpace();
        if(model == null) return;
        m.OwnRecorded = renderFrame;
        foreach(ref var bone in m.Now.AsSpan()) {
            if(bone.At < 0 || bone.At >= model->Length || renderFrame - bone.Asked > MeasuredWait) continue;
            var t = (*model)[bone.At];
            bone.Before = ToMatrix(ToVector(t.Translation), new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W), ToVector(t.Scale));
            bone.Recorded = renderFrame;
            if(PovHidden(pose, bone.At)) bone.Hidden = renderFrame;
        }
    }

    /// <summary>A person, drawn - no Lalafell (nor you one: LalaGuard), and no child (NPCs' bodies: 0104, 0204...).</summary>
    internal static unsafe bool MeasuredAllowed(nint actor) {
        if(Pose(actor, out _) == null || LalaGuard(actor)) return false;
        return ((CharacterBase*)((GameCharacter*)actor)->GameObject.DrawObject)->GetModelType() == CharacterBase.ModelType.Human;
    }

    /// <summary>(Every frame, UI, before anything asks) the measured bodies kept up: read, measured, their bones as drawn now.</summary>
    internal static void UpdateMeasured() {
        if(!measuredTold.Ready()) return;   // (loading: its code's still being compiled - Warm.cs)
        if(!measuredTold.On() || !measuredTold.Wanted()) { MeasuredDrop(); measuredCapture = null; return; }
        // (between areas, or in another one: an address could be someone else's now)
        var area = (uint)Client.TerritoryType;
        var steady = WorldSteady();
        if(!steady || area != measuredArea) MeasuredDrop();
        measuredArea = area;
        if(!steady) return;
        measuredFrame++;
        // (yours and your target's: there before they're grabbed - of players, only those you could)
        var target = Client.IsGPosing ? Targets.GPoseTarget : Targets.Target;
        (measuredSelf, measuredTarget) = (SelfActor()?.Address ?? 0, target?.Address ?? 0);
        if(measuredSelf != 0) MeasuredAsk(measuredSelf);
        if(target is ICharacter && (target is not IPlayerCharacter || Client.IsGPosing || measuredTold.MayGrab(measuredTarget))) MeasuredAsk(measuredTarget);
        MeasuredAskShot();
        if(measuredChanged) {
            measuredChanged = false;
            measuredNow = measured.ToArray();
        }
        var now = Environment.TickCount64;
        foreach(var (actor, m) in measuredNow) {
            if(now - m.AskedAt > MeasuredKeptMs || !MeasuredSame(actor, m)) MeasuredLetGo(actor, m);
            else if((measuredFrame + m.Index) % 16 == 0) m.Rank = MeasuredRank(actor);   // (now and then, not all in the same frame)
        }
        var count = 0;
        for(var rank = 0; rank <= MeasuredIdle; rank++)
            foreach(var (actor, m) in measuredNow)
                if(m.Here && (now - m.AskedAt > MeasuredLatelyMs ? MeasuredIdle : m.Rank) == rank && count < measuredOrder.Length) measuredOrder[count++] = actor;
        measuredCrowd ??= new LiveCrowd(measuredCapture ??= new CharacterCapture(Interface, Data, RawLog));
        measuredCrowd.Update(measuredOrder.AsSpan(0, count));
        foreach(var actor in measuredShot) measuredCrowd.WantHits(actor);
        foreach(var (actor, m) in measuredNow) if(m.Here && now - m.AskedAt <= MeasuredLatelyMs) MeasuredPose(actor, m);
    }

    /// <summary>(UI, once a frame for whoever's asked about) its bones as drawn now - and what was measured, when that's new.</summary>
    internal static void MeasuredPose(nint actor, Measured m) {
        m.PosedFrame = measuredFrame;
        // (APE asks for the bones in sync, and from the UI that must not change them - see UpdateDelta: only when they are)
        if(!BonesInSync(actor)) {
            if(++m.Waited > MeasuredWait) m.Good = false;
            return;
        }
        m.Waited = 0;
        if(measuredCrowd?.Find(actor) is not { Measures: { } body } person) { m.Good = false; return; }
        if(body != m.Body) {
            m.Outfit = measuredOutfits.GetValue(body, static b => new MeasuredOutfit(b));
            m.Openings = MeasuredOpenings(m.Outfit, m.Openings);
            m.Mouth = m.Outfit.Mouth is { } mouth ? new(mouth.Rest, m.Mouth is { } was ? mouth.Rest + was.Now - was.Rest : mouth.Rest, mouth.Back) { Size = m.Mouth?.Size ?? 1f } : null;
            m.Rests = m.Outfit.Rests;
            m.ClitOnHip = new Matrix4x4?[m.Outfit.Clit.Length];
            m.Body = body;
            Log.Event("measured", $"{measuredTold.Who(actor)}: {(body.Shape.Missing.Length + body.Parts.Missing.Length == 0 ? "all there" : string.Join(" ", body.Shape.Missing) + " " + string.Join(" ", body.Parts.Missing))}");
        }
        // (its surface to hit came, was let go of or is a better one: another list of bones)
        var needs = m.Needs is { } had && had.Of == body && had.Hits == person.Hits ? had : new MeasuredNeeds(body, m.Outfit!.Needs, person.Hits);
        m.Good = measuredCrowd.Pose(actor, needs.All) != null && (m.Seen = person.Pose.Bones).Length >= body.Bones.Length;
        if(!m.Good) return;
        if(m.Needs != needs) {
            m.Needs = needs;   // (only now that Seen has them all)
            if(LoggingOn && needs.Hits is { } surface) Log.Trace("measured", $"{measuredTold.Who(actor)}: a surface to hit, {surface.Bones.Length} bones ({needs.All.Length - needs.Own} more), {needs.Take.Count(t => t)} of {surface.Parts.Length} parts landed on");
        }
        // (one opened by us: with its bones put back as they'd be closed - so its place keeps up with the legs under a plug that's
        // worn on and on)
        if(Environment.TickCount64 - m.OpenedAt > MeasuredClosedMs) MeasuredOpeningsNow(m, m.Seen);
        else if(MeasuredClosed(actor, m)) MeasuredOpeningsNow(m, measuredClosed);
        MeasuredMouthNow(m);
        MeasuredClitNow(m);
        // (as UpdateDelta: what's drawn against what we left, eased a little - in the bone's own space, so it's the same however
        // the body has moved by the next frame)
        if(m.OwnRecorded != renderFrame || m.NowNeeds != needs) return;
        for(var k = 0; k < needs.All.Length; k++) {
            ref var bone = ref m.Now[k];
            if(bone.Recorded != renderFrame) continue;
            var change = Matrix4x4.Invert(bone.Before, out var undo) ? m.Seen[needs.All[k]] * undo : Matrix4x4.Identity;
            if(!float.IsFinite(change.M11) || !float.IsFinite(change.M41)) change = Matrix4x4.Identity;
            bone.Change = DrawnBone.Eased(bone.Change, change, renderFrame - bone.Changed <= MeasuredWait, DrawnBone.WasHidden(bone.Hidden, bone.Changed));
            bone.Changed = renderFrame;
        }
    }

    internal static void MeasuredDrop() {
        if(measuredCrowd == null && !measuredChanged) return;
        measured.Clear();
        measuredNow = [];
        measuredChanged = false;
        measuredCrowd?.Dispose();
        measuredCrowd = null;
    }

    /// <summary>All of its skeletons (the hair's and face's too): in sync, so that reading them changes nothing.</summary>
    internal static unsafe bool BonesInSync(nint actor) {
        if(Pose(actor, out var skeleton) == null) return true;   // (none to change)
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
            var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(pose != null && pose->ModelInSync == 0) return false;
        }
        return true;
    }

    /// <summary>Its bones in the measured body's order (model space), for the At of the spots those bones are for (Outfit's
    /// lists; the others hold anything): as drawn - in the bone update, as they'll be drawn from the pose as it is just then, as
    /// SkinBoneNow has it. <paramref name="forHits"/>: only is this one's ForHits - and the face's bones and the like are where
    /// they'll be drawn too, not where they last were. <paramref name="posed"/>: for what we push or go after ourselves - always
    /// this frame's pose with nothing but Customize+'s change on it (MeasuredRecord's: call for it, measuredUsed), never last
    /// frame's bones or RecordPre's change, which have our own of last frame in them. Null then if one's not in this skeleton.</summary>
    internal static unsafe Matrix4x4[]? MeasuredBones(nint actor, Measured m, int[] only, MeasuredNeeds? forHits = null, bool posed = false) {
        if(!OnBoneThread) {
            if(m.PosedFrame != measuredFrame) MeasuredPose(actor, m);   // (not asked about for a while: not looked at yet)
            return m.Good ? m.Seen : null;
        }
        var pose = Pose(actor, out _);
        var needs = forHits ?? m.Needs;
        if(pose == null || m.Body is not { } measuredBody || needs == null || needs.Of != measuredBody || m.Seen.Length < measuredBody.Bones.Length) return null;
        bodies.TryGetValue(actor, out var body);
        if(m.NowNeeds != needs || m.Rig != Skeletons.Of(pose)) MeasuredMap(m, needs, pose, body ?? new Body { Actor = actor });
        // (posed by a kiss, after this: as drawn last frame)
        var drawn = !posed && body != null && body.KissPosedFrame >= renderFrame - 2 && Skin(actor)?.ClimaxPosedFrame != renderFrame ? body.Drawn : null;
        // (what Customize+ does: only as measured on the last frame's bones - left from longer ago, it has the change of
        // pose since then in it too)
        var customized = !posed && body != null && (m.Recorded == renderFrame ? m.RecordedBefore : m.Recorded) == renderFrame - 1;
        // (the breasts bounced already: Delta has last frame's bounce in it - what MeasuredRecord took at the end hasn't)
        var jiggled = jiggledFrame == renderFrame;
        foreach(var k in only) {
            ref var one = ref m.Now[k];
            var b = needs.All[k];
            one.Asked = renderFrame;
            if(one.At < 0 && posed) return null;
            // (the face's, the hair's...: as last drawn)
            if(one.At < 0) { m.Bones[b] = forHits != null && HungBoneNow(body ?? BodyFor(actor), pose, measuredBody.Bones[b].Name, out var hung) ? hung : m.Seen[b]; continue; }
            // (hits go by your head at its own size, hidden in first person or not: as posed this frame, before it's hidden again)
            var hidden = forHits != null && (DrawnBone.WasHidden(one.Hidden, one.Changed) || PovHidden(pose, one.At));
            var asDrawn = !hidden && drawn != null && one.At < drawn.Length;
            var bone = asDrawn ? drawn![one.At] : default;
            if(!asDrawn && (pose->ModelInSync == 0 || !PeekModel(pose, one.At, out bone))) {
                var there = BoneAt(pose, one.At, hkaPose.PropagateOrNot.DontPropagate);
                if(there == null) return null;
                bone = *there;
            }
            if(hidden) bone = PovUnhidden(pose, one.At, bone);   // (not posed again by the game since: still shrunk)
            var now = ToMatrix(ToVector(bone.Translation), new Quaternion(bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W), ToVector(bone.Scale));
            m.Bones[b] = asDrawn ? now : DrawnBone.Now(now, hidden, renderFrame - one.Changed <= MeasuredWait && (jiggled || !customized) ? one.Change : null, customized ? DeltaOf(body!, one.At) : null);
        }
        return m.Bones;
    }

    /// <summary>Where the bones it needs are in its skeleton (looked up once for a list of them and a skeleton).</summary>
    internal static unsafe void MeasuredMap(Measured m, MeasuredNeeds needs, hkaPose* pose, Body body) {
        var of = needs.Of;
        var now = Array.ConvertAll(needs.All, b => new MeasuredBone { At = BoneIndex(body, pose, of.Bones[b].Name), Asked = -10, Recorded = -10, Changed = -10, Hidden = -20 });
        // (only its surface came or went: what's known of Customize+ on the outfit's own bones stays)
        if(m.NowNeeds?.Of == of && m.Rig == Skeletons.Of(pose)) Array.Copy(m.Now, now, needs.Own);
        m.Now = now;
        if(m.Bones.Length != of.Bones.Length) m.Bones = new Matrix4x4[of.Bones.Length];
        (m.NowNeeds, m.Rig) = (needs, Skeletons.Of(pose));
    }

    // ---------------------------------------------------------------- what goes by it

    /// <summary>A breast, a cheek or one of the balls as measured: the ball it is (its middle and size) and its front on the skin, now (model space).</summary>
    internal static bool MeasuredBall(nint actor, ZoneDef zone, out (Vector3 At, float Radius) ball, out Vector3 front) {
        ball = default;
        front = default;
        if(MeasuredFor(actor) is not { } m) return false;
        var left = zone.Bone.EndsWith("_l", StringComparison.Ordinal);
        var side = left ? 0 : 1;
        var (its, goesWith) = zone.Kind switch {
            ZoneKind.Balls => (m.Parts!.Testicle(left), m.Outfit!.Testicles[side]),
            ZoneKind.Breasts => (m.Shape!.Breast(left), m.Outfit!.Balls[side]),
            _ => (m.Shape!.Butt(left), m.Outfit!.Balls[2 + side]),
        };
        if(its is not { } part || MeasuredBones(actor, m, goesWith) is not { } bones) return false;
        ball = part.At(bones);
        front = part.Front.At(bones).At;
        return float.IsFinite(ball.At.X + ball.At.Y + ball.At.Z + front.X + front.Y + front.Z) && ball.Radius is > 0.005f and < 1f;
    }

    /// <summary>Both breasts as the balls they were measured as, now (model space): their middles, and how big across. In the bone
    /// update on their bones as pushed this frame: a titjob's own push goes by them. False: not measured.</summary>
    internal static bool MeasuredBreasts(nint actor, out Vector3 left, out Vector3 right, out float size) {
        left = right = default;
        size = 0f;
        if(MeasuredFor(actor) is not { } m || m.Shape!.Breast(true) is not { } its || m.Shape.Breast(false) is not { } other) return false;
        if(OnBoneThread) measuredUsed.Add(actor);
        if(MeasuredBones(actor, m, m.Outfit!.Balls[0], posed: true) is not { } bones) return false;
        var ball = its.At(bones);
        if(MeasuredBones(actor, m, m.Outfit.Balls[1], posed: true) is not { } more) return false;
        var second = other.At(more);
        (left, right, size) = (ball.At, second.At, ball.Radius + second.Radius);
        return float.IsFinite(left.X + left.Y + left.Z + right.X + right.Y + right.Z) && size is > 0.02f and < 2f;
    }

    /// <summary>(The bone update) the hip bone of a measured body as this frame's pose will be drawn (model space), Customize+'s
    /// change of it in: what the places in its space were measured against. False: not measured, or not the bone update.</summary>
    internal static bool MeasuredHip(nint actor, out Vector3 at, out Quaternion turn) {
        (at, turn) = (default, Quaternion.Identity);
        if(!OnBoneThread || MeasuredFor(actor) is not { } m || m.Outfit!.HipOnly is not { Length: 1 } hip) return false;
        measuredUsed.Add(actor);
        return MeasuredBones(actor, m, hip, posed: true) is { } bones && Matrix4x4.Decompose(bones[m.Outfit.Hip[1]], out _, out turn, out at) && float.IsFinite(at.X + at.Y + at.Z + turn.W);
    }

    /// <summary>A nipple as measured (world: 0 left, 1 right), that far out of the skin, and the way the skin faces there. None
    /// that tells (cloth over it, the game's own men): the breast's front. <paramref name="front"/>: that one anyway - for what
    /// somebody nudged off it by hand.</summary>
    internal static bool MeasuredNipple(nint actor, int side, float outBy, out Vector3 point, out Vector3 outWay, bool front = false) {
        point = outWay = default;
        if(MeasuredFor(actor) is not { } m) return false;
        var nipple = front ? null : m.Shape!.Nipple(side == 0);
        if((nipple ?? m.Shape!.Breast(side == 0)?.Front) is not { } spot || MeasuredBones(actor, m, (nipple != null ? m.Outfit!.Nipples : m.Outfit!.Fronts)[side == 0 ? 0 : 1]) is not { } bones ||
           !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var (at, facing) = spot.At(bones);
        point = rootAt + Vector3.Transform((at + facing * outBy) * rootScale, rootTurn);
        outWay = SafeNormal(Vector3.Transform(facing, rootTurn), Vector3.UnitZ);
        return float.IsFinite(point.X + point.Y + point.Z + outWay.X + outWay.Y + outWay.Z);
    }

    // (the bone update: whose spots MeasuredBones was asked for this frame by something that comes and goes - milk, a wand, a
    // plug: what Customize+ does to them is taken down at its end, FluidRecordPre)
    internal static readonly HashSet<nint> measuredUsed = new();
    internal static int jiggledFrame = -10;   // (the last frame ApplyJiggle has been through)

    /// <summary>(The bone update) how far a point (world) is off a breast's skin (0 the left), by the ball it was measured as.
    /// <paramref name="testicle"/>: off one of the balls'. False: not measured.</summary>
    internal static bool MeasuredBreastGap(nint actor, int side, Vector3 point, out float gap, bool testicle = false) {
        gap = float.MaxValue;
        if(MeasuredFor(actor) is not { } m || (testicle ? m.Parts!.Testicle(side == 0) : m.Shape!.Breast(side == 0)) is not { } ball ||
           MeasuredBones(actor, m, (testicle ? m.Outfit!.Testicles : m.Outfit!.Balls)[side]) is not { } bones || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        measuredUsed.Add(actor);
        var (middle, radius) = ball.At(bones);
        gap = (Vector3.Distance(Vector3.Transform(point - rootAt, Quaternion.Inverse(rootTurn)) / rootScale, middle) - radius) * MathF.Max(rootScale.Y, 0.3f);
        return float.IsFinite(gap);
    }

    internal static Matrix4x4[] measuredPosed = Array.Empty<Matrix4x4>();   // (the bone update: MeasuredPosedBall's)

    /// <summary>(The bone update) one of the balls as measured (0 the left), on the pose as it is just then (model space): without
    /// what Customize+ does to it after, for what's worked out on that pose too (the soft shaft - with it, they'd jump against each other).
    /// Shaft: half across its shaft (0: none measured). False: not measured, or a bone of it isn't in this skeleton.</summary>
    internal static unsafe bool MeasuredPosedBall(Body body, hkaPose* pose, int side, out (Vector3 At, float Radius) ball, out float shaft) {
        (ball, shaft) = (default, 0f);
        if(MeasuredFor(body.Actor) is not { } m || m.Parts!.Testicle(side == 0) is not { } testicle) return false;
        var of = m.Body!.Bones;
        if(measuredPosed.Length < of.Length) measuredPosed = new Matrix4x4[of.Length];
        for(var i = 0; i < testicle.Middle.BoneCount; i++) {
            var b = testicle.Middle.BoneAt(i);
            if(b < 0) return false;
            var bone =BoneAt(pose, BoneIndex(body, pose, of[b].Name), hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            measuredPosed[b] = ToMatrix(ToVector(bone->Translation), new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W), ToVector(bone->Scale));
        }
        ball = testicle.At(measuredPosed);
        shaft = m.Parts.Shaft?.Radius ?? 0f;
        return float.IsFinite(ball.At.X + ball.At.Y + ball.At.Z) && ball.Radius is > 0.005f and < 0.3f;
    }

    /// <summary>Where a collar's ring sits on a measured neck (world): on the skin, where the cut round it goes that way
    /// (<paramref name="toward"/>, model space - none: its front). False: not measured, or no bare neck.</summary>
    internal static bool MeasuredCollar(nint actor, Vector3 toward, out Vector3 point) {
        point = default;
        if(MeasuredFor(actor) is not { Shape.Neck: { } neck } m || MeasuredBones(actor, m, m.Outfit!.Neck) is not { } bones || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        if(OnBoneThread) measuredUsed.Add(actor);
        Vector3 front = neck.Front.At(bones).At, back = neck.Back.At(bones).At, left = neck.Left.At(bones).At, right = neck.Right.At(bones).At;
        var at = front;
        if(toward != default) {
            // (round it: a quarter of an oval between each two of the four)
            var middle = (front + back + left + right) / 4f;
            var ahead = SafeNormal(front - back, Vector3.UnitZ);
            var across = SafeNormal(left - right - ahead * Vector3.Dot(left - right, ahead), Vector3.UnitX);
            float x = Vector3.Dot(toward, across), z = Vector3.Dot(toward, ahead);
            float wide = Vector3.Dot((x < 0f ? right : left) - middle, x < 0f ? -across : across), deep = Vector3.Dot((z < 0f ? back : front) - middle, z < 0f ? -ahead : ahead);
            if(!(wide > 0.01f && deep > 0.01f)) return false;
            at = middle + (across * x + ahead * z) / MathF.Sqrt(x * x / (wide * wide) + z * z / (deep * deep));
        }
        point = rootAt + Vector3.Transform(at * rootScale, rootTurn);
        return float.IsFinite(point.X + point.Y + point.Z);
    }

    /// <summary>The skin point nearest the measured front of a breast (0 the left). Both are in the rest pose - but Slappy's
    /// skin can be some way off there (men's models): none near, none. (Looked for once for a skin and a body.)</summary>
    internal static bool MeasuredFrontVertex(nint actor, int breast, out SkinCloud? cloud, out int vertex) {
        cloud = null;
        vertex = -1;
        if(MeasuredFor(actor) is not { } m || m.Shape!.Breast(breast == 0) is not { } ball || (cloud = Skin(actor)!) == null) return false;
        if(m.FrontCloud != cloud || m.FrontBody != m.Body) (m.FrontCloud, m.FrontBody, m.Front[0], m.Front[1]) = (cloud, m.Body, -2, -2);
        ref var known = ref m.Front[breast == 0 ? 0 : 1];
        if(known == -2) {
            var front = ball.Front;
            var side = breast == 0 ? "_l" : "_r";
            var nearest = MeasuredNear * MeasuredNear;
            known = -1;
            foreach(var v in cloud.Vertices) {
                if(v.Kind != ZoneKind.Breasts || !v.PartBone.EndsWith(side, StringComparison.Ordinal) || Vector3.Dot(v.RestNormal, front.RestFacing) <= 0) continue;
                var off = Vector3.DistanceSquared(v.Rest, front.Rest);
                if(off < nearest) { nearest = off; known = v.Index; }
            }
        }
        vertex = known;
        return vertex >= 0;
    }

    /// <summary>Its pussy's (0) or butthole's (1) opening as measured. Null: not measured, or its skin doesn't tell.</summary>
    internal static BodyOpening? MeasuredOpening(nint actor, int which, out Measured? m) {
        m = which is 0 or 1 ? MeasuredFor(actor) : null;
        return which == 0 ? m?.Parts!.Front : m?.Parts!.Rear;
    }

    /// <summary>A pussy's or butthole's spot left as it comes: its place is DpsDefault's (a pair's come rounded to 1 mm). How
    /// deep, the way in and where it heads for can be tuned and it's still left alone.</summary>
    private bool HoleLeftAlone(DpsHole hole, int which) =>
        which is 0 or 1 && Vector3.Distance(hole.At, dpsDefaults[which].At) < 0.001f && Vector3.Distance(hole.Way, dpsDefaults[which].Way) < 0.002f &&
        Vector3.Distance(hole.StartBy, dpsDefaults[which].StartBy) < 0.001f && MathF.Abs(hole.InOut - dpsDefaults[which].InOut) < 0.001f;

    /// <summary>A spot's place in its bone's own space: as set - but one left as it comes, on a measured body, where its
    /// opening is. (One that's been picked or moved, a preset, a pair's or an actor's own stays where it's put.) <paramref name="atRest"/>: on the skin as it rests, not as drawn.</summary>
    internal Vector3 HoleAt(nint actor, int which, DpsHole hole, bool atRest = false) {
        if(!config.MeasuredSpots || !HoleLeftAlone(hole, which)) return hole.At;
        // (a body being measured again - other clothes on: where it was till then)
        return MeasuredAsk(actor)?.Openings[which] is { } at ? (atRest ? at.Rest : at.Now) - at.Start : hole.At;
    }

    private bool MidLeftAlone(DpsHole hole, int which) =>
        MathF.Abs(hole.MidAlong - dpsDefaults[which].MidAlong) < 0.001f && Vector3.Distance(hole.Mid, dpsDefaults[which].Mid) < 0.001f;

    private bool InsideLeftAlone(DpsHole hole, int which) => Vector3.Distance(hole.Inside, dpsDefaults[which].Inside) < 0.001f;

    /// <summary>The way the canal runs in from a spot left as it comes, on a measured body, in the hip bone's own space - for a
    /// middle point left as it comes too. False: one set by hand, or no canal that tells.</summary>
    private bool MeasuredCanal(nint actor, int which, DpsHole hole, out Vector3 way) {
        way = default;
        if(!config.MeasuredSpots || !HoleLeftAlone(hole, which) || !MidLeftAlone(hole, which) || MeasuredAsk(actor)?.Openings[which] is not { } place) return false;
        way = place.Canal;
        return way != default;
    }

    /// <summary>How far a spot's middle point is moved off the line, and its inside point off its bone, as they are on that body
    /// now: as set, or onto its canal, into its mouth.</summary>
    internal (Vector3 Mid, Vector3 Inside) HoleInner(nint actor, int which, DpsHole hole) =>
        DpsHoleWorld(actor, which, hole, out _, out _, out _, out _, out var mid, out var inside) ? (mid, inside) : (hole.Mid, hole.Inside);

    /// <summary>A mouth as measured. A mouth's spot has no place of its own, only how far it's nudged off the middle of the lips:
    /// so on a measured face it's always theirs. Null: not measured, or the setting off.</summary>
    internal static MouthPlace? MeasuredMouth(nint actor) => MeasuredAsk(actor)?.Mouth;

    /// <summary>The lips as drawn now, open or shut.</summary>
    internal static void MeasuredMouthNow(Measured m) {
        if(m.Mouth is not { } place || m.Parts!.Lips is not { } lips || !Matrix4x4.Decompose(m.Seen[m.Outfit!.Head], out var size, out var turn, out var bone)) return;
        var at = Vector3.Transform(lips.Middle.At(m.Seen).At - bone, Quaternion.Inverse(turn));
        if(!float.IsFinite(at.X + at.Y + at.Z)) return;
        place.Now = at;
        place.Size = Math.Clamp((size.X + size.Y + size.Z) / 3f, 0.3f, 3f);
    }

    /// <summary>(UI) her clit as drawn now, in the hip bone's own space - while we move its own bones (a lick draws them along, and
    /// would go after itself; her pussy opened) with those on the hip as they were drawn before that. Not seen so yet: as they
    /// rest.</summary>
    internal static void MeasuredClitNow(Measured m) {
        if(m.Openings[0] is not { } place || m.Parts!.Clit is not { } clit || m.Outfit!.Clit is not { Length: > 0 } goesWith) return;
        var hip = m.Seen[m.Outfit.Hip[0]];
        if(!Matrix4x4.Decompose(hip, out _, out var turn, out var bone)) return;
        if(measuredClosed.Length < m.Seen.Length) measuredClosed = new Matrix4x4[m.Seen.Length];
        // (one frame more: a lick stopped at once is put back the frame after)
        var before = renderFrame - m.ClitMoved > 2 && Matrix4x4.Invert(hip, out var offHip) ? offHip : (Matrix4x4?)null;
        for(var i = 0; i < goesWith.Length; i++) {
            var (b, atRest) = goesWith[i];
            measuredClosed[b] = m.Seen[b];
            if(atRest is not { } rest) continue;
            if(before is { } undo && m.Seen[b] * undo is var now && float.IsFinite(now.M11 + now.M41)) m.ClitOnHip[i] = now;
            measuredClosed[b] = (m.ClitOnHip[i] ?? rest) * hip;
        }
        var at = Vector3.Transform(clit.At(measuredClosed).At - bone, Quaternion.Inverse(turn));
        if(float.IsFinite(at.X + at.Y + at.Z)) place.Clit = at;
    }

    /// <summary>Where a body's openings are. They go with the hip bone alone, as the spots do: the opening's own bones are moved
    /// by what goes in (HolePose), and where that goes would follow them. (Measured again: as far off its rest as it was till now.)</summary>
    internal static OpeningPlace?[] MeasuredOpenings(MeasuredOutfit outfit, OpeningPlace?[] before) {
        var found = new OpeningPlace?[2];
        for(var which = 0; which < 2; which++)
            if(outfit.Rest[which] is { } at) found[which] = new(at.Rest, before[which] is { } was ? at.Rest + was.Now - was.Rest : at.Rest, at.Start, at.Canal, at.Into) { Clit = at.Clit };
        return found;
    }

    internal static Matrix4x4[] measuredClosed = Array.Empty<Matrix4x4>();   // (UI: MeasuredClosed's, and MeasuredClitNow's after it)

    /// <summary>(UI) its bones as drawn now, but the openings' as they'd be if we hadn't opened them (HolePose) - into
    /// measuredClosed. False: none of them's as we left it.</summary>
    internal static unsafe bool MeasuredClosed(nint actor, Measured m) {
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0) return false;
        if(measuredClosed.Length < m.Seen.Length) measuredClosed = new Matrix4x4[m.Seen.Length];
        m.Seen.CopyTo(measuredClosed, 0);
        var body = HandBody(actor);
        var any = false;
        foreach(var holes in m.Outfit!.Holes)
            foreach(var k in holes) {
                var b = m.Outfit.Needs[k];
                var i = BoneIndex(body, pose, m.Body!.Bones[b].Name);
                if(i < 0 || i >= pose->ModelPose.Length || !mouthDrawn.TryGetValue(pose, i, out var drawn) || !SameBone(pose->ModelPose[i], drawn) ||
                   !mouthWritten.TryGetValue(pose, i, out var ours) || !Matrix4x4.Invert(BoneMatrix(ours.Result), out var undo)) continue;
                // (what Customize+ did to it since: kept)
                measuredClosed[b] = m.Seen[b] * undo * BoneMatrix(ours.Base);
                any = true;
            }
        return any;
        static Matrix4x4 BoneMatrix(in FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf t) =>
            ToMatrix(ToVector(t.Translation), new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W), ToVector(t.Scale));
    }

    /// <summary>The openings' places as drawn now, closed: Customize+ and the legs move their skin against the hip bone too.</summary>
    internal static void MeasuredOpeningsNow(Measured m, Matrix4x4[] bones) {
        for(var which = 0; which < 2; which++) {
            if(m.Openings[which] is not { } place || (which == 0 ? m.Parts!.Front : m.Parts!.Rear) is not { } opening ||
               !Matrix4x4.Decompose(bones[m.Outfit!.Hip[which]], out _, out var turn, out var bone)) continue;
            var undo = Quaternion.Inverse(turn);
            var at = Vector3.Transform(opening.Spot.At(bones).At - bone, undo);
            if(!float.IsFinite(at.X + at.Y + at.Z)) continue;
            if(Vector3.DistanceSquared(at, place.Now) > 1e-8f) place.Now = at;
            if(opening.Inner is { } inner) place.Canal = SafeNormal(Vector3.Transform(inner.At(bones).At - bone, undo) - at, place.Canal);
            place.Into = SafeNormal(Vector3.Transform(opening.Into(bones), undo), place.Into);
        }
    }

    private const float TipOut = 0.002f;   // (m: the cum and the drip start this far out of a measured tip)

    /// <summary>The very end of its shaft as measured, now (world) - for one whose tip nobody set up (TipLeftAlone): the cum and
    /// the drip start right out of it then, without the way off it that was made for the usual one. False: not measured, set up
    /// by hand, another shaft than the one measured, or in a cage.</summary>
    private unsafe bool MeasuredTip(nint actor, TipSettings? tips, out Vector3 at) {
        at = default;
        if(!config.MeasuredSpots) return false;
        var mode = PenisModeOf(actor);
        if(mode == PenisNone || !TipLeftAlone(tips, mode == PenisFlaccid) || CageOf(actor) != null ||
           MeasuredAsk(actor)?.Rests is not { Tip: { } tip } rests || rests.TipSoft != (mode == PenisFlaccid)) return false;
        // (as ClickedTipWorld - but only looked at: this is asked from the UI too, in sync or not)
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale) || !PeekModel(pose, BoneIndex(HandBody(actor), pose, TipBone(mode)), out var bone)) return false;
        var turn = new Quaternion(bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W);
        at = rootAt + Vector3.Transform((ToVector(bone.Translation) + Vector3.Transform(tip * ToVector(bone.Scale), turn)) * rootScale, rootTurn);
        if(OnBoneThread && tipFixes.TryGetValue(actor, out var fix)) at += Vector3.Transform(fix.Delta * rootScale, rootTurn);
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    /// <summary>(UI) What the tip's settings would have to be for a measured tip that's left alone to stay where it's shown: the
    /// clicked tip, and how far off it the drip and the cum start (cm: along, up, to the side). Null: as set.</summary>
    internal (Vector3 Tip, Vector3 Drip, Vector3 Cum)? MeasuredTipAsSet(nint actor, Settings of) {
        if(actor == 0 || !MeasuredTip(actor, TipSettingsFrom(of), out var tip) || MeasuredAsk(actor)?.Rests?.Tip is not { } local) return null;
        var right = new Vector3(TipOut * 100f, 0f, 0f);
        if(PenisModeOf(actor) == PenisFlaccid) return (local, right, right);
        // (the erect one's cum starts from its last joint, not from the clicked tip: PenisTipWorld)
        if(!PenisTipWorld(actor, false, out var end, out var way, bare: true) || !ShaftEndDrawn(actor, out _, out var length) || !Root(actor, out _, out var rootTurn, out _)) return null;
        var up = Vector3.Transform(Vector3.UnitY, rootTurn);
        up = SafeNormal(up - way * Vector3.Dot(up, way), Vector3.UnitY);
        var off = (tip + way * TipOut - (end + way * (length * 0.1f))) * 100f;
        return (local, right, new(Vector3.Dot(off, way), Vector3.Dot(off, up), Vector3.Dot(off, Vector3.Cross(way, up))));
    }

    /// <summary>How far its shaft's skin goes on past the last joint as measured, as a share of its joints' length - for the shaft on
    /// those joints (0 the erect one's, 1 the flaccid one's). Null: not measured, the other one was, or in a cage.</summary>
    private float? MeasuredTipPast(nint actor, int chain) =>
        MeasuredAsk(actor)?.Rests is { TipPast: { } past } rests && rests.TipSoft == (chain == 1) && CageOf(actor) == null ? past : null;

    /// <summary>Its shaft as measured. Null: not measured, or none found (one that isn't skin, a strap-on's say, isn't).</summary>
    internal static BodyTube? MeasuredShaft(nint actor, bool ask) => MeasuredFor(actor, ask)?.Parts!.Shaft;

    private const float MeasuredShaftHand = 0.03f;   // (m: half a hand's width - the taper's taken over that much either side)
    private const int MeasuredRingsMost = 64;

    /// <summary>How thick its shaft's skin is at the place on it nearest this point (world), from its rings as posed now:
    /// between the two rings either side, past the ends as the end one. Radius: half across (world, m). Slope: how much
    /// thicker it gets toward the tip, m a metre, over a hand's width round there (a ridge a few mm long isn't carried across
    /// the whole hand). Least / Most: the thinnest and thickest it is anywhere (world, m). False: not measured, or no rings.</summary>
    internal static bool MeasuredShaftAt(nint actor, Vector3 world, out float radius, out float slope, out float least, out float most) {
        radius = slope = least = most = 0f;
        if(MeasuredFor(actor) is not { Parts.Shaft: { Rings.Length: >= 2 and <= MeasuredRingsMost } shaft } m || MeasuredBones(actor, m, m.Outfit!.Shaft) is not { } bones ||
           !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var count = shaft.Rings.Length;
        Span<Vector3> middle = stackalloc Vector3[count];
        Span<float> round = stackalloc float[count], run = stackalloc float[count];
        (least, most) = (float.MaxValue, 0f);
        for(var i = 0; i < count; i++) {
            (middle[i], round[i]) = shaft.Rings[i].At(bones);
            run[i] = i == 0 ? 0f : run[i - 1] + Vector3.Distance(middle[i - 1], middle[i]);
            (least, most) = (MathF.Min(least, round[i]), MathF.Max(most, round[i]));
        }
        // (how far along the middles the point is: at its nearest place on them)
        var p = Vector3.Transform(world - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
        var (best, along) = (float.MaxValue, 0f);
        for(var i = 1; i < count; i++) {
            var piece = middle[i] - middle[i - 1];
            var length = run[i] - run[i - 1];
            if(length < 1e-5f) continue;
            var on = Math.Clamp(Vector3.Dot(p - middle[i - 1], piece) / (length * length), 0f, 1f);
            var off = Vector3.DistanceSquared(p, middle[i - 1] + piece * on);
            if(off < best) (best, along) = (off, run[i - 1] + length * on);
        }
        if(best == float.MaxValue || run[count - 1] < 1e-4f) return false;
        float At(float s, ReadOnlySpan<float> rounds, ReadOnlySpan<float> runs) {
            if(s <= runs[0]) return rounds[0];
            for(var i = 1; i < runs.Length; i++)
                if(s <= runs[i]) return runs[i] - runs[i - 1] < 1e-5f ? rounds[i] : rounds[i - 1] + (rounds[i] - rounds[i - 1]) * (s - runs[i - 1]) / (runs[i] - runs[i - 1]);
            return rounds[^1];
        }
        var hand = MeasuredShaftHand / MathF.Max(rootScale.Y, 0.01f);
        radius = At(along, round, run) * rootScale.Y;
        slope = Math.Clamp((At(along + hand, round, run) - At(along - hand, round, run)) / (2 * hand), -1f, 1f);
        (least, most) = (least * rootScale.Y, most * rootScale.Y);
        return radius is > 0.002f and < 0.1f && float.IsFinite(slope + least + most);
    }

    /// <summary>Its shaft as measured and posed now, for a hand round it (HandGrasp.cs): its rings into <paramref name="tube"/>, root
    /// to tip, with the round end at the tip as GraspTube.Set has it - in the arm's space (metres round <paramref name="commonAt"/>,
    /// turned as <paramref name="commonTurn"/>), the radii times <paramref name="fit"/> and <paramref name="more"/> (m) on.
    /// Share: how far along it the point (world) is, at its nearest place on the middles. False: not measured, or no tube.</summary>
    internal static bool MeasuredShaftTube(nint actor, GraspTube tube, Vector3 commonAt, Quaternion commonTurn, float fit, float more, Vector3 world, out float share) {
        share = 0f;
        tube.Clear();
        if(MeasuredFor(actor) is not { Parts.Shaft: { Rings.Length: >= 2 and <= MeasuredRingsMost } shaft } m || MeasuredBones(actor, m, m.Outfit!.Shaft) is not { } bones ||
           !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var undo = Quaternion.Inverse(commonTurn);
        Vector3 Common(Vector3 model) => Vector3.Transform(rootAt + Vector3.Transform(model * rootScale, rootTurn) - commonAt, undo);
        Span<Vector3> line = stackalloc Vector3[MeasuredRingsMost + 1];
        var count = 0;
        foreach(var ring in shaft.Rings) {
            var (at, radius) = ring.At(bones);
            var middle = Common(at);
            tube.Add(middle, MathF.Max(0.002f, radius * rootScale.Y * fit + more));
            line[count++] = middle;
        }
        if(tube.Count < 2) return false;
        var (last, _, end) = tube.At(1f);
        var tip = Common(shaft.Tip.At(bones).At);
        var far = Vector3.Distance(last, tip);
        if(far > end) {
            line[count++] = tip - (tip - last) / far * end;
            tube.Add(line[count - 1], end);
        }
        // (how far along: on the middles, the round end counted in as the tube does)
        var p = Vector3.Transform(world - commonAt, undo);
        var (best, along, run) = (float.MaxValue, 0f, 0f);
        for(var i = 1; i < count; i++) {
            var piece = line[i] - line[i - 1];
            var length = piece.Length();
            if(length < 1e-5f) continue;
            var on = Math.Clamp(Vector3.Dot(p - line[i - 1], piece) / (length * length), 0f, 1f);
            if(Vector3.DistanceSquared(p, line[i - 1] + piece * on) is var off && off < best) (best, along) = (off, run + length * on);
            run += length;
        }
        share = Math.Clamp(along / MathF.Max(tube.Length, 1e-3f), 0f, 1f);
        return best < float.MaxValue && float.IsFinite(tube.Length);
    }

    /// <summary>Its shaft's cross-section as measured and posed now, <paramref name="along"/> its joints (0 base, 1 the last one) but
    /// no nearer the body than where it leaves it: its middle, the way along the shaft there, how thick (world) - for what goes round
    /// it. False: not measured, or the other one was (<paramref name="soft"/>: the flaccid one's asked for).</summary>
    internal static bool MeasuredShaftRing(nint actor, float along, bool soft, out Vector3 centre, out Vector3 way, out float radius) {
        centre = way = default;
        radius = 0f;
        if(MeasuredFor(actor) is not { Outfit: { ShaftCuts: { Length: >= 2 } cuts, Rests: { ShaftJoints: > 0f } rests } outfit } m || rests.TipSoft != soft ||
           MeasuredBones(actor, m, outfit.Shaft) is not { } bones || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        if(OnBoneThread) measuredUsed.Add(actor);
        var at = Math.Clamp(along * rests.ShaftJoints, cuts[0].Along, cuts[^1].Along);
        var i = 1;
        while(i < cuts.Length - 1 && cuts[i].Along < at) i++;
        var share = (at - cuts[i - 1].Along) / MathF.Max(cuts[i].Along - cuts[i - 1].Along, 1e-4f);
        var ((a, thick), (b, on)) = (cuts[i - 1].At(bones), cuts[i].At(bones));
        centre = rootAt + Vector3.Transform(Vector3.Lerp(a, b, share) * rootScale, rootTurn);
        way = SafeNormal(Vector3.Transform((b - a) * rootScale, rootTurn), default);
        radius = (thick + (on - thick) * share) * rootScale.Y;
        return way != default && radius is > 0.002f and < 0.15f && float.IsFinite(centre.X + centre.Y + centre.Z);
    }

    /// <summary>Its pussy's (0) or butthole's (1) opening as measured and posed now, for fingers into it (HandGrasp.cs), in the
    /// arm's space as MeasuredShaftTube has it. False: not measured.</summary>
    internal static bool MeasuredGraspOpening(nint actor, int which, Vector3 commonAt, Quaternion commonTurn, out GraspOpening opening) {
        opening = default;
        if(MeasuredOpening(actor, which, out var m) is not { } hole || MeasuredBones(actor, m!, m!.Outfit!.Holes[which]) is not { } bones ||
           !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var undo = Quaternion.Inverse(commonTurn);
        var toCommon = Matrix4x4.CreateScale(rootScale) * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(undo * rootTurn)) *
            Matrix4x4.CreateTranslation(Vector3.Transform(rootAt - commonAt, undo));
        opening = GraspOpening.From(hole, bones, toCommon);
        return float.IsFinite(opening.Entry.X + opening.Entry.Y + opening.Entry.Z + opening.In.X + opening.In.Y + opening.In.Z + opening.HalfWidth);
    }

    /// <summary>A pussy's (0) or butthole's (1) opening as measured, where a spot's At is put to sit on it (in its hip
    /// bone's space, as HoleAt has it). False: not measured, or the setting off.</summary>
    internal static bool MeasuredOpeningAt(nint actor, int which, out Vector3 at) {
        at = default;
        if(!measuredTold.Wanted() || which is not (0 or 1) || MeasuredAsk(actor)?.Openings[which] is not { } place) return false;
        at = place.Now - place.Start;
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    /// <summary>How far a measured pussy is from where the fingers' shapes were made for (m, in the hip bone's space). None: not
    /// measured.</summary>
    private Vector3 MeasuredOpeningShift(nint actor, float raceScale) =>
        MeasuredOpeningAt(actor, 0, out var at) ? at - dpsDefaults[0].At * raceScale : Vector3.Zero;

    /// <summary>Where a plug sits on a measured body (world): in its butthole - where its owner put that spot, or as measured -
    /// and the way in there: along its canal, or where it has none that tells, straight in through the skin about it (none: a
    /// spot put by hand). False: not measured.</summary>
    private unsafe bool MeasuredPlug(nint actor, out Vector3 point, out Vector3 into) {
        point = into = default;
        if(!MeasuredOpeningAt(actor, 1, out _)) return false;
        var hole = DpsHoleFor(actor, 1) is { Set: true } set ? set : DpsDefault(1);
        var deep = MeasuredCanal(actor, 1, hole, out var way);
        var canal = deep;
        if(!deep && HoleLeftAlone(hole, 1) && MeasuredAsk(actor)?.Openings[1] is { } shallow && shallow.Into != default) (canal, way) = (true, shallow.Into);
        // (in the bone update: on the hip bone as it'll be drawn - Customize+ can have it moved by a cm, and the plug's not on it)
        if(OnBoneThread && HoleLeftAlone(hole, 1) && MeasuredFor(actor) is { } m && m.Openings[1] is { } place && m.Outfit!.HipOnly is { Length: 1 } hip &&
           MeasuredBones(actor, m, hip) is { } bones && Matrix4x4.Decompose(bones[m.Outfit.Hip[1]], out _, out var hipTurn, out var hipAt) &&
           Root(actor, out var rootAt, out var rootTurn, out var rootScale)) {
            measuredUsed.Add(actor);
            point = rootAt + Vector3.Transform((hipAt + Vector3.Transform(place.Now, hipTurn)) * rootScale, rootTurn);
            if(canal) into = SafeNormal(Vector3.Transform(Vector3.Transform(way, hipTurn), rootTurn), default);
            return float.IsFinite(point.X + point.Y + point.Z + into.X + into.Y + into.Z);
        }
        if(!DpsHoleWorld(actor, 1, hole, out point, out _, out var mid, out _)) return false;
        if(deep) into = SafeNormal(mid - point, default);
        else if(canal) {
            // (no canal of its own: DPS's middle point isn't on this way, so from the hip bone as it's drawn)
            var pose = Pose(actor, out _);
            if(pose != null && Read(pose, BoneIndex(HandBody(actor), pose, DpsBone(1)), out _, out var hipNow) && Root(actor, out _, out var turn, out _))
                into = SafeNormal(Vector3.Transform(Vector3.Transform(way, hipNow), turn), default);
        }
        return true;
    }

    /// <summary>How far an opening's sides stand off its way in now (m, half across, its body's size): NaN when not measured.</summary>
    private float MeasuredOpeningHalf(nint actor, int which) =>
        MeasuredOpening(actor, which, out var m) is { } opening && MeasuredBones(actor, m!, m!.Outfit!.Holes[which]) is { } bones && HoleLine(actor, which, out var from, out var into, out var big) &&
        opening.HalfWidth(bones, from, into) is > 0f and var wide ? wide * big : float.NaN;

    /// <summary>The tip of an ear that's all on one bone, as measured, with that bone there (model space). Not asked for by
    /// this: it's looked for on everyone near.</summary>
    internal static unsafe bool MeasuredEarTip(nint actor, hkaPose* pose, int bone, Matrix4x4 there, out Vector3 tip) {
        tip = default;
        if(MeasuredFor(actor, ask: false) is not { } m) return false;
        foreach(var ear in m.Outfit!.Ears) {
            if(ear.Bone == null || !BoneNameIs(pose, bone, ear.Bone)) continue;
            tip = Vector3.Transform(ear.Tip, there);
            return Vector3.Distance(tip, there.Translation) is > 0.01f and < 1f;
        }
        return false;
    }

    /// <summary>Whether that's a bone's name - without making a string of it.</summary>
    internal static unsafe bool BoneNameIs(hkaPose* pose, int bone, string name) {
        var at = (byte*)((nint)pose->Skeleton->Bones[bone].Name.StringAndFlag & ~1);   // (the lowest bit's a flag)
        if(at == null) return false;
        for(var i = 0; i < name.Length; i++) if(at[i] != name[i]) return false;   // (its end is a 0: no further than that)
        return at[name.Length] == 0;
    }

    /// <summary>(The body view) how it's going with yours.</summary>
    internal static string MeasuredNote {
        get {
            if(!measuredTold.Wanted() || SelfActor() is not { } me) return string.Empty;
            if(!measured.TryGetValue(me.Address, out var m)) return "You: not measured";
            var person = measuredCrowd?.Find(me.Address);
            if(person?.Failure is { } failure) return $"You: couldn't be read: {failure}";
            if(m.Waited > MeasuredWait) return "You: waiting, bones not in sync";
            if(!m.Good || m.Shape is not { } shape) return person is { Measures: null } ? "You: being measured" : "You: not measured";
            return $"You: measured{(shape.Missing.Length == 0 ? string.Empty : ". " + string.Join(" ", shape.Missing))}";
        }
    }

    /// <summary>Held or carried by you, or on a leash of yours (GPose: on any there).</summary>
    private MeasuredTie MeasuredTied(nint actor) {
        if(press?.Target.Actor == actor || hands[0]?.Actor == actor || hands[1]?.Actor == actor || CarryOf(actor) != null) return MeasuredTie.Held;
        foreach(var (_, line) in poseLeashesNow) if(line.Actor == actor) return MeasuredTie.Leashed;
        return LeashLineOf(actor) != null ? MeasuredTie.Leashed : MeasuredTie.None;
    }

    /// <summary>(UI) whoever a shot in the air could land on, and everyone in a DPS with you (before the first one).</summary>
    private nint[] MeasuredShotAt() {
        var shot = shotPeople;
        if(shot.Length == 0 && dpsNow.Length == 0) return [];
        var group = DpsSpeedGroup();
        if(group.Count > 0) group.Add(SelfActor()?.Address ?? 0);
        return shot.Concat(group).Distinct().Where(a => a != 0 && ObjectAlive(a)).ToArray();
    }
}
