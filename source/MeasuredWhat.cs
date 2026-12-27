using System;
using System.Linq;
using System.Numerics;
using Ape;

namespace GrabbySlappy;

// What's kept of a measured body (MeasuredBodies): of the one who has it, of what's worn, and of its bones as they are now.
/// <summary>Cached body measurements, outfit data, openings, and per-frame bone snapshots for one measured character.</summary>
internal sealed class Measured(nint draw, ushort index, uint entity, uint number, int rank) {
    public readonly nint Draw = draw;           // (what's drawn for it, and its place among the objects: someone else
    public readonly ushort Index = index;       // at the same address has others - MeasuredSame)
    public readonly uint Entity = entity;       // (whose it is)
    public readonly uint Number = number;       // (copies can share an entity id)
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
    public long OpenedAt;                       // (when we last posed an opening of it: HoleOpen.cs)
    public int ClitMoved = -10;                 // (the last frame we moved her clit: HoleOpen.cs)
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
/// so nothing in here is ever for another surface. The UI prepares the arrays, only the bone update poses hits in them.</summary>
internal sealed class MeasuredNeeds {
    public readonly WornLooks.Generation Draw;
    public readonly BodyMeasures Of;
    public readonly int Own;                  // (how many are the outfit's: a place in its Needs is the same place in All)
    public readonly int[] All;
    public readonly HitSurface? Hits;
    public readonly int[] ForHits = [];       // (the surface's bones: their places in All)
    public readonly bool[] Take = [];         // (which of the surface's Parts are landed on)
    private PosedHits? scratch;

    public MeasuredNeeds(WornLooks.Generation draw, BodyMeasures of, int[] own, HitSurface? hits) {
        (Draw, Of, Own, All, Hits) = (draw, of, own.Length, own, hits);
        if(hits == null) return;
        var all = All = own.Concat(hits.Bones).Distinct().ToArray();   // (own's are each there once, so they stay where they are)
        ForHits = Array.ConvertAll(hits.Bones, b => Array.IndexOf(all, b));
        Take = hits.Where(part => ShotTakes(of, part));
    }

    // The first Set makes all the arrays for this surface. Do it before the bone update.
    internal void PrepareHits(Matrix4x4[] seen) {
        if(Hits == null || scratch != null) return;
        var made = new PosedHits();
        if(made.Set(Hits, seen)) scratch = made;
    }

    internal bool PoseHits(Matrix4x4[] bones, out PosedHits? posed) {
        posed = scratch;
        return posed != null && Hits != null && posed.Set(Hits, bones);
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
    public readonly float? TipPast;         // (how far its shaft's skin goes on past the last joint, as a share of its joints' length: DpsBender.TipPast...)
    public readonly float ShaftJoints;      // (...and that length, as a share of how far the skin goes)
    public readonly Vector3? LipsBy;        // (SpotShifts: the lips' middle from where their joints have it, against the head's bone...)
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
            // (4 mm in front of their joints: as Leaning.LipsBase has the lips)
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
