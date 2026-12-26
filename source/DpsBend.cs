using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using FFXIVClientStructs.Havok.Common.Base.Math.Vector;

namespace GrabbySlappy;

/// <summary>What a shaft in someone tells the rest: the jiggle and its sounds, the opening round it, the mouth. A body's, the test toy's.</summary>
internal sealed record ShaftNotes(ShaftNotes.Thrust Jiggle, Action<nint, int, float, float, float> Hole, Action<nint, float, float, float> Mouth) {
    internal delegate void Thrust(nint from, nint on, int which, float far, float length, float weight, Vector3 thrust, Vector3 holeAt, float channel);
}

/// <summary>DPS: the shaft's bones bent into the spot it's in, each frame (Dps.cs has who's with whom), and what's learnt of the shaft for it: how
/// long it is, and how far its skin goes past its last joint.</summary>
internal sealed class DpsBender(Scene scene, HoleSpots spots, DpsRecording recording, ShaftNotes notes, DpsBender.Others others) {
    /// <summary>What it asks others, and tells only them.</summary>
    /// <param name="Licked">A mouth on her pussy: no shaft to bend into it.</param>
    /// <param name="BreastsTurn">One shaft between several pairs of breasts, once a frame: it's these ones it's bent into.</param>
    /// <param name="Carried">Posed as they're carried, this frame.</param>
    /// <param name="LooseWithin">Further from the camera than this it's left as the game has it, m.</param>
    /// <param name="TipPast">How far a measured shaft's skin goes past its last joint, by its chain.</param>
    /// <param name="MouthRoom">The room in a mouth, half across, m. 0: not known.</param>
    /// <param name="Demo">The same as the notes, for the thrust sound being picked.</param>
    /// <param name="Fit">How thick it is, half across: the opening's made to fit.</param>
    internal sealed record Others(Func<nint, nint, bool> Licked, Func<nint, nint, bool> BreastsTurn, Func<nint, bool> Carried, float LooseWithin, Func<nint, int, float?> TipPast, Func<nint, float> MouthRoom,
        KnotOf Knot, Action<nint, nint, int, float, float, float, Vector3> Demo, Action<nint, int, float> Fit);
    internal delegate (float At, float Hold, float Creep) KnotOf(nint from, nint on, float far, float size, float weight);

    private readonly ShaftAfter after = new(recording);
    private readonly ConcurrentDictionary<nint, int> lastBent = ByAddress.Shared<int>();       // (each shaft: the last frame it was bent)
    private readonly Dictionary<nint, float> weights = ByAddress.Map<float>();
    private readonly Dictionary<nint, float> metresNow = ByAddress.Map<float>();   // (render: each shaft's length as last bent, m - eased)
    private readonly Dictionary<nint, float> metresRaw = ByAddress.Map<float>();      // (...as measured, not eased - debug logging)
    private readonly Dictionary<nint, int> metresAt = ByAddress.Map<int>();       // (...the frame it was last measured)
    private const float MetresEase = 2f;   // (s to make up most of a change in it)

    /// <summary>How long a shaft was when it was last bent, m - eased.</summary>
    internal bool Metres(nint shaft, out float metres) => metresNow.TryGetValue(shaft, out metres);
    /// <summary>...as measured, not eased.</summary>
    internal bool MetresRaw(nint shaft, out float metres) => metresRaw.TryGetValue(shaft, out metres);

    /// <summary>Bent this frame, or the one or two before.</summary>
    internal bool BentLately(nint shaft) => lastBent.TryGetValue(shaft, out var frame) && frame >= renderFrame - 2;

    /// <summary>(UI) A shaft that's in someone: what's to be learnt of it as it's drawn.</summary>
    internal void Learn(nint shaft) { LearnTip(shaft); after.Measure(shaft); }

    /// <summary>(UI) The ones not going any more: forgotten.</summary>
    internal void KeepOnly(HashSet<nint> going) {
        after.KeepOnly(going);
        foreach(var key in weights.Keys) if(!going.Contains(key)) weights.Remove(key);
    }

    /// <summary>The shaft's bones, base to tip - the erect ones, unless they're shrunk away (then the soft ones).</summary>
    internal static bool DpsChain(nint actor, out int[] chain) => DpsChain(actor, out chain, out _);

    internal static unsafe bool DpsChain(nint actor, out int[] chain, out int which) {
        chain = [];
        which = 0;
        var pose = Pose(actor, out _);
        if(pose == null) return false;
        var names = BoneNames(HandBody(actor), pose);
        var rig = Skeletons.Of(pose);
        var chains = rig.ShaftChains ??= ShaftNames.Select(c => c.Where(names.ContainsKey).Select(n => names[n]).ToArray()).ToArray();
        for(var c = 0; c < chains.Length; c++) {
            if(chains[c].Length < 3) continue;
            if(PeekModel(pose, chains[c][0], out var first) && MathF.Abs(first.Scale.X) < 0.2f) continue;   // (not the one showing)
            (chain, which) = (chains[c], c);
            return true;
        }
        return false;
    }
    private static readonly string[][] ShaftNames = ZoneDef.All.First(z => z.Kind == ZoneKind.Penis).Chains!;

    // ---------------------------------------------------------------- the bend (render)

    internal void Apply() {
        var list = scene.Dps;
        if(list.Count == 0) return;
        foreach(var (from, on, which, hole) in list) {
            if(from == 0 || on == 0 || which is DpsLink.LeftHand or DpsLink.RightHand) continue;   // (a hand: held and stroked - HandDps.cs)
            if(!Presence.Has(from) || !Presence.Has(on)) continue;   // (the list's the last frame's: gone since)
            // (a mouth on her pussy: no shaft to bend into it - Oral.cs; its ease starts from nothing if it turns to a bob)
            if(which == 2 && others.Licked(from, on)) {
                // (its ease keyed by the one licked: theirs into someone else at the same time - a shaft in a mouth while
                // they're rimmed - keeps its own; taken away every frame, that shaft never got into the mouth)
                var shaftElsewhere = false;
                foreach(var (f, o, w, _) in list) if(f == from && (o != on || w != which) && w is not (DpsLink.LeftHand or DpsLink.RightHand) && !(w == 2 && others.Licked(f, o))) { shaftElsewhere = true; break; }
                if(!shaftElsewhere) weights.Remove(from);
                continue;
            }
            // (one shaft between several pairs of breasts: bent into the first one's - the first to start)
            if(which == DpsLink.Tits && !others.BreastsTurn(from, on)) continue;
            if(BothUnseen(from, on)) continue;   // (both far off or off the screen: not bent)
            try { Bend(from, on, which, hole); }
            catch(Exception ex) { Log.Warning($"[dps] {ex}"); }
        }
    }

    /// <summary>A shaft's bone to start from: as StartOf has it - but moved already this frame with the body (a crouch, a
    /// kiss's legs), as it is now: what that noted as "before" is before the body moved.</summary>
    // (...carried: the whole body's been put where it's carried this frame, from how the game had it - the shaft with
    // it: from there, or it stays behind where the body was)
    internal hkQsTransformf StartOf(Body body, int index, hkQsTransformf current) =>
        others.Carried(body.Actor) && body.Last.TryGetValue(index, out var carried) && carried.Valid && Same(current, carried.Result) ? current :
        BodyFor(body.Actor).KissPosedFrame == renderFrame && body.Last.TryGetValue(index, out var noted) && noted.Valid && Same(current, noted.Result) ? current : Skeletons.StartOf(body, index, current);

    /// <summary>The shaft that's being bent: its joints, base to tip, in its body's own space. One at a time, so the same one for all.</summary>
    private sealed class Shaft {
        public nint From;
        public Body Body = null!;
        public int[] Chain = [];
        public float Size, Tip, Length;                    // (how big its body is; its skin past the last joint; all of it - in the body's own measure)
        public ShaftAfter.Change? After;                   // (what comes after us, as gone by)
        public bool AfterOff;                              // (...known, but not gone by)
        public readonly Dictionary<int, hkQsTransformf> Starts = new();   // (every bone that hangs on it, as it was before the bend)
        public Vector3[] StartAt = [], DrawnAt = [], BentAt = [], LeftAt = [];   // (as it was, as that would be drawn, bent as it's to be drawn, as written for that)
        public Quaternion[] StartTurn = [], DrawnTurn = [], BentTurn = [], LeftTurn = [];
        public float[] Along = [], Shrunk = [], Kept = [];   // (how far along each joint is; how much of its skin's size, of its stretch, is left)
        public Vector3[] Across = [];                      // (in a mouth: thinner across, by its axes)
        public bool Thinned;
        public int Count => Chain.Length;

        public void Is(nint from, Body body, int[] chain, float size) {
            (From, Body, Chain, Size) = (from, body, chain, size);
            Starts.Clear();
            Thinned = false;
            var count = chain.Length;
            if(StartAt.Length != count) {
                (StartAt, DrawnAt, BentAt, LeftAt, Across) = (new Vector3[count], new Vector3[count], new Vector3[count], new Vector3[count], new Vector3[count]);
                (StartTurn, DrawnTurn, BentTurn, LeftTurn) = (new Quaternion[count], new Quaternion[count], new Quaternion[count], new Quaternion[count]);
                (Along, Shrunk, Kept) = (new float[count], new float[count], new float[count]);
            }
            Array.Fill(Shrunk, 1f);
            Array.Fill(Kept, 1f);
        }

        /// <summary>The end of the stretch that begins at a joint: the next one, or the tip.</summary>
        public float End(int joint) => joint < Count - 1 ? Along[joint + 1] : Along[joint] + Tip;
    }
    private readonly Shaft shaft = new();

    private unsafe void Bend(nint from, nint on, int which, DpsHole hole) {
        var pose = Pose(from, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(from, out var rootAt, out var rootTurn, out var rootScale)) return;
        // (far from the camera: left as the game has it - like the jiggle and dangling)
        if(CameraPosition(out var camera) && Vector3.Distance(camera, rootAt) >= others.LooseWithin) return;
        if(!DpsChain(from, out var chain, out var whichChain) || !spots.World(on, which, hole, out var holeAt, out _, out var holeMid, out var holeInside)) return;
        var size = MathF.Max(rootScale.Y, 0.01f);
        shaft.Is(from, HandBody(from), chain, size);
        if(!Begin(pose) || !Joints() || !Lengths(whichChain)) return;
        KeepLength(from, shaft.Length * size);
        // the spot in this body's own space
        var undo = Quaternion.Inverse(rootTurn);
        using var lentLine = Spare.Array(4, out Vector3[] line);
        line[0] = shaft.DrawnAt[0];
        line[1] = Vector3.Transform(holeAt - rootAt, undo) / size;
        line[2] = Vector3.Transform(holeMid - rootAt, undo) / size;
        line[3] = Vector3.Transform(holeInside - rootAt, undo) / size;
        var toEntry = line[1] - line[0];
        var far = toEntry.Length();
        if(!float.IsFinite(far) || far < 1e-4f) return;
        // (out of reach: not bent at all; coming closer: it points at the spot more and more; in reach: all the way)
        var reach = Math.Clamp((2.2f * shaft.Length - far) / (0.95f * shaft.Length), 0f, 1f);
        var weight = SmoothStep(reach) * SmoothStep(Ease(from, reach > 0));
        others.Demo(from, on, which, far * size, shaft.Length * size, weight, holeAt);
        if(which != DpsLink.Tits) notes.Jiggle(from, on, which, far * size, shaft.Length * size, weight, Vector3.Transform(toEntry, rootTurn), holeAt, (Vector3.Distance(line[1], line[2]) + Vector3.Distance(line[2], line[3])) * size);
        var thin = InIt(pose, on, which, far, weight);
        LogStart(on, which, line, weight, reach, far);
        if(weight <= 0.001f) { after.LeftAs(from, pose, chain); return; }
        ByAddress.MakeRoom(lastBent, 64, from);
        lastBent[from] = renderFrame;
        // the line it follows: straight to the spot, then on along the way in - as deep as it goes: the point between the spot and the inside
        // point. (A knot: held at the opening a moment - the shaft before it squeezed up - then it pops in)
        var way = new ShaftRoute(line, shaft.Length * 0.22f, far, far + Vector3.Distance(line[2], line[1]), weight, others.Knot(from, on, far, size, weight));
        shaft.DrawnAt.CopyTo(shaft.BentAt, 0);
        shaft.DrawnTurn.CopyTo(shaft.BentTurn, 0);
        // (its tip: straight on from the last joint, the way the one before it points)
        var last = shaft.Count - 1;
        var tipAt = shaft.DrawnAt[last] + SafeNormal(shaft.DrawnAt[last] - shaft.DrawnAt[last - 1], Vector3.Zero) * shaft.Tip;
        ShaftPath.Follow(way, shaft.BentAt, shaft.BentTurn, ref tipAt, shaft.Along, shaft.Tip, shaft.Shrunk, shaft.Kept);
        if(thin < 0.999f) Thin(way, thin);
        // as to be written: what comes after us taken back off
        ShaftAfter.Undrawn(shaft.After, shaft.BentAt, shaft.BentTurn, shaft.LeftAt, shaft.LeftTurn);
        if(Finite(shaft.LeftAt, shaft.LeftTurn)) {
            Write(pose);
            LogEnd(on, way);
        }
        after.LeftAs(from, pose, chain);
    }

    private static bool Finite(Vector3[] at, Quaternion[] turn) {
        for(var i = 0; i < at.Length; i++) if(!float.IsFinite(at[i].X + at[i].Y + at[i].Z) || !float.IsFinite(turn[i].W)) return false;
        return true;
    }

    /// <summary>From what the game (and the bounce) left - not from last frame's bend.</summary>
    private unsafe bool Begin(hkaPose* pose) {
        // (moved already this frame with the body - a crouch, a kiss's legs: from there, as it is now. What that noted
        // as "before" is before the crouch - started from that, the shaft stayed where the body isn't any more)
        foreach(var index in Subtree(shaft.Body, pose, shaft.Chain[0])) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            var start = StartOf(shaft.Body, index, *bone);
            *bone = start;
            shaft.Starts[index] = start;
        }
        return true;
    }

    /// <summary>Its joints as they are, and as they'd be drawn so.</summary>
    private bool Joints() {
        // What's done to the joints after us (Customize+ & co, where they come after) is known, joint by joint: so the
        // bend is worked out on the joints as they'll be drawn, and what's written is what gets drawn so
        var known = after.Known(shaft.From, shaft.Count);
        shaft.After = known is { Told: true } ? known : null;
        shaft.AfterOff = known != null && shaft.After == null;
        for(var i = 0; i < shaft.Count; i++) {
            if(!shaft.Starts.TryGetValue(shaft.Chain[i], out var joint)) return false;
            shaft.StartAt[i] = ToVector(joint.Translation);
            shaft.StartTurn[i] = TurnOf(joint);
        }
        ShaftAfter.Drawn(shaft.After, shaft.StartAt, shaft.StartTurn, shaft.DrawnAt, shaft.DrawnTurn);
        return Finite(shaft.DrawnAt, shaft.DrawnTurn);
    }

    /// <summary>Each joint's place along it, and how long it is.</summary>
    private bool Lengths(int whichChain) {
        var along = shaft.Along;
        var last = shaft.Count - 1;
        for(var i = 1; i <= last; i++) along[i] = along[i - 1] + Vector3.Distance(shaft.DrawnAt[i], shaft.DrawnAt[i - 1]);
        var tip = last > 0 ? along[last] - along[last - 1] : 0.03f;
        // (the skin goes on past the last joint - the glans: as far as this body's own model does, where that's known)
        // (measured: as that has it - MeasuredSpots.cs)
        var skinPast = others.TipPast(shaft.From, whichChain) ?? TipPast(shaft.From, whichChain);
        if(skinPast > 0) tip = MathF.Max(tip, skinPast * along[last]);
        (shaft.Tip, shaft.Length) = (tip, along[last] + tip);
        return shaft.Length >= 0.01f && float.IsFinite(shaft.Length);
    }

    /// <summary>How long it is, m - for the head bobbing on it: Oral.cs.</summary>
    private void KeepLength(nint from, float metres) {
        ByAddress.MakeRoom(metresNow, 64, from);
        ByAddress.MakeRoom(metresRaw, 64, from);
        ByAddress.MakeRoom(metresAt, 64, from);
        metresRaw[from] = metres;
        // (eased: the measure moves about from frame to frame - with how deep it is, the shaft's own bounce, Customize+ -
        // and a head bobbing on it (Oral.cs) went back and forth with it each frame. Never jumped to: only a shaft not
        // measured for a moment starts from what it measures)
        var recent = metresAt.TryGetValue(from, out var seenAt) && seenAt >= renderFrame - 60;
        metresNow[from] = recent && metresNow.TryGetValue(from, out var easedWas) && easedWas > 0.01f && float.IsFinite(easedWas)
            ? easedWas + (metres - easedWas) * MathF.Min(1f, Math.Clamp(lastDt, 0f, 0.1f) / MetresEase) : metres;
        metresAt[from] = renderFrame;
    }

    /// <summary>How far it's come round to the spot by now, 0 to 1: it eases there while it's in reach, and back.</summary>
    private float Ease(nint from, bool inReach) {
        weights.TryGetValue(from, out var eased);
        return weights[from] = Math.Clamp(eased + (inReach ? 1 : -1) * Math.Clamp(lastDt, 0f, 0.1f) / 0.35f, 0f, 1f);
    }

    /// <summary>What it's in is told: the mouth - the face goes with it (MouthFace.cs) - or the opening round it (HoleOpen.cs). Given back: how
    /// thick it's kept in a mouth, across, against as it is.</summary>
    private unsafe float InIt(hkaPose* pose, nint on, int which, float far, float weight) {
        // (how thick it is: the shaft's middle as scaled, across)
        var mid = shaft.Chain[shaft.Count / 2];
        var seen = mid >= 0 && mid < pose->ModelPose.Length;
        var across = seen ? AcrossOf(pose->ModelPose[mid].Scale) : 0f;
        var girth = seen ? Math.Clamp(across / HipsSize(pose), 0.3f, 4f) : 1f;
        // (how thick it really is there - as its model was measured, as its bones scale it, as big as its body is - m,
        // half across; 0: not measured yet. ...and as much thicker as what comes after us (Customize+) draws it - not seen in the bones here)
        var radius = seen && MeasuredRadius(shaft.From) is var measured and > 0f ? measured * (across * after.Across(shaft.From)) * shaft.Size : 0f;
        var inside = shaft.Length - far;
        if(which == 2) {
            var thin = ThinIn(on, radius, girth);
            notes.Mouth(on, inside * shaft.Size, weight, girth * thin);
            return thin;
        }
        notes.Hole(on, which, inside * shaft.Size, weight, girth);
        // (the opening's made to fit how thick it really is - HoleFit.cs)
        if(radius > 0f && weight > 0.5f && inside > 0f) others.Fit(on, which, radius);
        return 1f;
    }

    /// <summary>The size of the two axes that aren't the longest.</summary>
    private static float AcrossOf(in hkVector4f scale) {
        float x = MathF.Abs(scale.X), y = MathF.Abs(scale.Y), z = MathF.Abs(scale.Z);
        return (x + y + z - MathF.Max(x, MathF.Max(y, z))) / 2f;
    }

    /// <summary>Against the body's own hips, as HoleOpen sizes a body: a body's size (Root's scale) isn't in its bones' scales - against that, a
    /// scaled-up one read thinner than it is.</summary>
    private unsafe float HipsSize(hkaPose* pose) {
        var hips = BoneIndex(shaft.Body, pose, "j_kosi");
        if(hips < 0 || hips >= pose->ModelPose.Length) return 1f;
        var scale = pose->ModelPose[hips].Scale;
        var mean = (MathF.Abs(scale.X) + MathF.Abs(scale.Y) + MathF.Abs(scale.Z)) / 3f;
        return mean > 0.05f && float.IsFinite(mean) ? mean : 1f;
    }

    /// <summary>The mouth: it goes in thin enough to fit the mouth it's in - its real thickness against how much room that face has inside
    /// (MouthRoom); not measured yet: a usual one a fifth thinner, a thick one up to two fifths. Eased: the bones' scale bounces. The mouth opens
    /// no wider round it than that.</summary>
    private float ThinIn(nint mouth, float radius, float girth) {
        var room = radius > 0.002f && float.IsFinite(radius) ? others.MouthRoom(mouth) : 0f;
        var want = room > 0f ? Math.Clamp(room / radius, MouthThinLeast, 1f) : MouthThinUsual - MouthThinThick * Math.Clamp(girth - 1f, 0f, 1f);
        var thin = mouthThin.TryGetValue(shaft.From, out var thinWas) && float.IsFinite(thinWas) ? thinWas + (want - thinWas) * 0.2f : want;
        ByAddress.MakeRoom(mouthThin, 64, shaft.From);
        mouthThin[shaft.From] = thin;
        recording.Of(shaft.From, mouth)?.Append("  mouth: shaft ").Append(LogN(radius * 200f)).Append(" cm across, room ").Append(LogN(room * 200f)).Append(" cm, thin ").Append(LogN(thin)).Append('\n');
        return thin;
    }

    /// <summary>The mouth: each joint thinned across - not along - as far as its skin's in (the middle of its stretch of the shaft: the last's, of
    /// the glans): from a little before the lips, all of it just past them. Which way is along: toward the next joint, in this one's own axes.
    /// Never under what's shrunk all the way past the point.</summary>
    private void Thin(in ShaftRoute way, float thin) {
        shaft.Thinned = true;
        var startAt = shaft.StartAt;
        for(var i = 0; i < shaft.Count; i++) {
            var inside = (way.Placed(0.5f * (shaft.Along[i] + shaft.End(i))) - way.Far) * shaft.Size;
            var by = 1f + (thin - 1f) * way.Weight * SmoothStep(Math.Clamp((inside + MouthThinBefore) / (MouthThinBefore + MouthThinPast), 0f, 1f));
            by = MathF.Max(by, MathF.Min(1f, DpsSmallest / MathF.Max(shaft.Shrunk[i], 1e-3f)));
            var to = Vector3.Abs(Vector3.Transform(i < shaft.Count - 1 ? startAt[i + 1] - startAt[i] : startAt[i] - startAt[i - 1], Quaternion.Inverse(shaft.StartTurn[i])));
            var across = to.X >= to.Y && to.X >= to.Z ? new Vector3(1f, by, by) : to.Y >= to.Z ? new Vector3(by, 1f, by) : new Vector3(by, by, 1f);
            shaft.Across[i] = float.IsFinite(across.X + across.Y + across.Z) ? across : Vector3.One;
        }
    }

    /// <summary>Written: the joints as they're to be left; whatever else hangs off one goes with it.</summary>
    private unsafe void Write(hkaPose* pose) {
        using var lent = Spare.Map(out Dictionary<int, int> jointOf);
        for(var i = 0; i < shaft.Count; i++) jointOf[shaft.Chain[i]] = i;
        var parents = pose->Skeleton->ParentIndices;
        foreach(var (index, start) in shaft.Starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var result = start;
            Vector3 at;
            Quaternion turn;
            if(jointOf.TryGetValue(index, out var self)) {
                at = shaft.LeftAt[self];
                turn = shaft.LeftTurn[self];
                var shrunk = shaft.Shrunk[self];
                result.Scale.X *= shrunk; result.Scale.Y *= shrunk; result.Scale.Z *= shrunk;
                if(shaft.Thinned) { var across = shaft.Across[self]; result.Scale.X *= across.X; result.Scale.Y *= across.Y; result.Scale.Z *= across.Z; }
            } else {
                var above = index;
                var joint = -1;
                for(var step = 0; step < 64 && above >= 0 && above < parents.Length; step++) {
                    above = parents[above];
                    if(jointOf.TryGetValue(above, out joint)) break;
                    joint = -1;
                }
                if(joint < 0) continue;
                var carry = Quaternion.Normalize(shaft.LeftTurn[joint] * Quaternion.Inverse(shaft.StartTurn[joint]));
                at = shaft.LeftAt[joint] + Vector3.Transform(ToVector(start.Translation) - shaft.StartAt[joint], carry);
                turn = Quaternion.Normalize(carry * TurnOf(start));
            }
            result.Translation.X = at.X; result.Translation.Y = at.Y; result.Translation.Z = at.Z;
            result.Rotation.X = turn.X; result.Rotation.Y = turn.Y; result.Rotation.Z = turn.Z; result.Rotation.W = turn.W;
            *bone = result;
            shaft.Body.Last[index] = new Written { Valid = true, Base = start, Result = result };
        }
    }

    private void LogStart(nint on, int which, Vector3[] line, float weight, float reach, float far) {
        if(recording.Of(shaft.From, on) is not { } log) return;
        log.Append("R f=").Append(renderFrame).Append(" dt=").Append(LogN(lastDt)).Append(" spot=").Append(which).Append(" joints=").Append(shaft.Count)
            .Append(" w=").Append(LogN(weight)).Append(" reach=").Append(LogN(reach)).Append(" far=").Append(LogN(far)).Append(" len=").Append(LogN(shaft.Length)).Append(" tip=").Append(LogN(shaft.Tip))
            .Append(" size=").Append(LogN(shaft.Size)).Append(" base=").Append(LogV(line[0])).Append(" start=").Append(LogV(line[1])).Append(" mid=").Append(LogV(line[2])).Append(" end=").Append(LogV(line[3])).Append('\n');
        if(shaft.After is not { } model) log.Append(shaft.AfterOff ? "  after: not gone by (out by too much)\n" : "  after: none\n");
        else for(var i = 0; i < shaft.Count; i++)
            log.Append("  after j").Append(i).Append(model.Carried[i] ? " carried" : " own").Append(" shift=").Append(LogV(model.Shift[i])).Append(" turn=").Append(LogQ(model.Turn[i]))
                .Append(" grow=").Append(LogN(model.Grow[i])).Append(" lean=").Append(LogQ(model.Lean[i])).Append(" cturn=").Append(LogQ(model.CarriedTurn[i]))
                .Append(" errOwn=").Append(LogN(model.ErrOwn[i] * 1000)).Append(" errCarried=").Append(LogN(model.ErrCarried[i] * 1000)).Append('\n');
    }

    private void LogEnd(nint on, in ShaftRoute way) {
        if(recording.Of(shaft.From, on) is not { } log) return;
        log.Append("  room=").Append(LogN(way.Room)).Append('\n');
        for(var i = 0; i < shaft.Count; i++)
            log.Append("  j").Append(i).Append(" along=").Append(LogN(shaft.Along[i])).Append(" pushed=").Append(LogN(way.Pushed(shaft.Along[i]))).Append(" kept=").Append(LogN(shaft.Kept[i]))
                .Append(" game=").Append(LogV(shaft.StartAt[i])).Append(LogQ(shaft.StartTurn[i])).Append(" was=").Append(LogV(shaft.DrawnAt[i])).Append(" bent=").Append(LogV(shaft.BentAt[i])).Append(LogQ(shaft.BentTurn[i]))
                .Append(" left=").Append(LogV(shaft.LeftAt[i])).Append(LogQ(shaft.LeftTurn[i])).Append(" shrunk=").Append(LogN(shaft.Shrunk[i])).Append('\n');
    }

    // by character: how far its shaft's skin goes on past the last joint, as a share of the shaft's length - per chain
    // (and which reading of its skin that's from)
    private readonly Dictionary<nint, (SkinCloud Cloud, float[] Past)> tips = ByAddress.Map<(SkinCloud Cloud, float[] Past)>();

    /// <summary>(UI) A character's shaft measured, once for each time its skin's read (another outfit or body: again):
    /// where its skin ends past the last joint (from its own model). While it's being read: as it was.</summary>
    internal void LearnTip(nint actor) {
        if(actor == 0) return;
        RequestSkin(actor);
        // (nothing read at all: caught in the middle of being redrawn - not a body without one)
        if(Skin(actor) is not { } cloud || cloud.Vertices.Count == 0 || (tips.TryGetValue(actor, out var known) && known.Cloud == cloud)) return;
        var past = new float[2];
        foreach(var v in cloud.Vertices)
            if(v.Kind == ZoneKind.Penis && v.Chain is >= 0 and < 2 && float.IsFinite(v.T) && v.T - 1 > past[v.Chain]) past[v.Chain] = MathF.Min(v.T - 1, 0.6f);
        ByAddress.MakeRoom(tips, 64, actor);
        tips[actor] = (cloud, past);
    }

    /// <summary>How far its skin goes on past the last joint of its erect shaft (0) or its soft one (1), as a share of its length. 0: not known.</summary>
    internal float TipPast(nint actor, int chain) => tips.TryGetValue(actor, out var known) && chain < known.Past.Length ? known.Past[chain] : 0f;

    /// <summary>Its skin's gone: read again.</summary>
    internal void ForgetTip(nint actor) => tips.Remove(actor);

    // (in a mouth: as thick across as it's kept - a usual one, and less by this much more for each time as thick again, up
    // to twice; thinned from this far before the lips to this far past them, m - long enough to span a few joints, so it
    // tapers rather than steps, and most of the way there at the lips)
    private const float MouthThinUsual = 0.82f, MouthThinThick = 0.22f;
    private const float MouthThinBefore = 0.06f, MouthThinPast = 0.02f;
    private const float MouthThinLeast = 0.45f;   // (fitted to the mouth: never thinner across than this)
    private readonly Dictionary<nint, float> mouthThin = ByAddress.Map<float>();   // (by shaft owner: as thin as it's kept in a mouth, eased)
}

internal sealed partial class Rig {
    internal int[][]? ShaftChains;                    // (DpsBender.DpsChain: the shaft's bones, the erect one's and the soft one's)
}
