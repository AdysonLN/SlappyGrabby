using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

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
        chain = Array.Empty<int>();
        which = 0;
        var pose = Pose(actor, out _);
        if(pose == null) return false;
        var body = HandBody(actor);
        foreach(var def in ZoneDef.All) {
            if(def.Kind != ZoneKind.Penis || def.Chains == null) continue;
            for(var c = 0; c < def.Chains.Length; c++) {
                var names = def.Chains[c];
                var found = new List<int>();
                foreach(var name in names) { var index = BoneIndex(body, pose, name); if(index >= 0) found.Add(index); }
                if(found.Count < 3) continue;
                if(PeekModel(pose, found[0], out var first) && MathF.Abs(first.Scale.X) < 0.2f) continue;   // (not the one showing)
                chain = found.ToArray();
                which = c;
                return true;
            }
        }
        return false;
    }

    // ---------------------------------------------------------------- the bend (render)

    internal void Apply() {
        var list = scene.Dps;
        if(list.Count == 0) return;
        foreach(var (from, on, which, hole) in list) {
            if(from == 0 || on == 0 || DpsHand(which)) continue;   // (a hand: held and stroked - HandDps.cs)
            if(!Presence.Has(from) || !Presence.Has(on)) continue;   // (the list's the last frame's: gone since)
            // (a mouth on her pussy: no shaft to bend into it - Oral.cs; its ease starts from nothing if it turns to a bob)
            if(which == 2 && others.Licked(from, on)) {
                // (its ease keyed by the one licked: theirs into someone else at the same time - a shaft in a mouth while
                // they're rimmed - keeps its own; taken away every frame, that shaft never got into the mouth)
                var shaftElsewhere = false;
                foreach(var (f, o, w, _) in list) if(f == from && (o != on || w != which) && !DpsHand(w) && !(w == 2 && others.Licked(f, o))) { shaftElsewhere = true; break; }
                if(!shaftElsewhere) weights.Remove(from);
                continue;
            }
            // (one shaft between several pairs of breasts: bent into the first one's - the first to start)
            if(which == DpsTits && !others.BreastsTurn(from, on)) continue;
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

    private unsafe void Bend(nint from, nint on, int which, DpsHole hole) {
        var pose = Pose(from, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(from, out var rootAt, out var rootTurn, out var rootScale)) return;
        // (far from the camera: left as the game has it - like the jiggle and dangling)
        if(CameraPosition(out var camera) && Vector3.Distance(camera, rootAt) >= others.LooseWithin) return;
        if(!DpsChain(from, out var chain, out var whichChain) || !spots.World(on, which, hole, out var holeAt, out _, out var holeMid, out var holeInside)) return;
        var body = HandBody(from);
        // from what the game (and the bounce) left - not from last frame's bend
        using var lent1 = Spare.Map(out Dictionary<int, hkQsTransformf> starts);
        // (moved already this frame with the body - a crouch, a kiss's legs: from there, as it is now. What that noted
        // as "before" is before the crouch - started from that, the shaft stayed where the body isn't any more)
        foreach(var index in Subtree(body, pose, chain[0])) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            var start = StartOf(body, index, *bone);
            *bone = start;
            starts[index] = start;
        }
        var log = recording.Of(from, on);
        // the spot in this body's own space
        var size = MathF.Max(rootScale.Y, 0.01f);
        var undo = Quaternion.Inverse(rootTurn);
        var entry = Vector3.Transform(holeAt - rootAt, undo) / size;
        var between = Vector3.Transform(holeMid - rootAt, undo) / size;
        var deepest = Vector3.Transform(holeInside - rootAt, undo) / size;
        // the shaft: each joint's place along it
        var count = chain.Length;
        // What's done to the joints after us (Customize+ & co, where they come after) is known, joint by joint: so the
        // bend is worked out on the joints as they'll be drawn, and what's written is what gets drawn so
        var model = after.Known(from, count);
        // (only while it tells where the joints are drawn: one that's out by centimetres - a big Customize+ profile it hasn't
        // got the measure of, or never will - isn't gone by; the bend's made on the joints as the game has them, steady)
        var modelOff = false;
        if(model != null)
            for(var i = 0; i < count; i++) {
                var wrong = i > 0 && model.Carried[i] ? model.ErrCarried[i] : model.ErrOwn[i];
                if(wrong <= 0.03f && (model.Carried[i] || model.Shift[i].Length() <= 1f) && float.IsFinite(wrong)) continue;
                model = null; modelOff = true;
                break;
            }
        using var lentStartAt = Spare.Array(count, out Vector3[] startAt);
        using var lentStartTurn = Spare.Array(count, out Quaternion[] startTurn);
        for(var i = 0; i < count; i++) {
            if(!starts.TryGetValue(chain[i], out var joint)) return;
            startAt[i] = ToVector(joint.Translation);
            startTurn[i] = TurnOf(joint);
        }
        using var lentPlaces = Spare.Array(count, out Vector3[] places);
        using var lentTurns = Spare.Array(count, out Quaternion[] turns);
        ShaftAfter.Drawn(model, startAt, startTurn, places, turns);
        for(var i = 0; i < count; i++) if(!float.IsFinite(places[i].X + places[i].Y + places[i].Z) || !float.IsFinite(turns[i].W)) return;
        using var lentAlong = Spare.Array(count, out float[] along);
        for(var i = 1; i < count; i++) along[i] = along[i - 1] + Vector3.Distance(places[i], places[i - 1]);
        var tip = count > 1 ? along[count - 1] - along[count - 2] : 0.03f;
        // (the skin goes on past the last joint - the glans: as far as this body's own model does, where that's known)
        // (measured: as that has it - MeasuredSpots.cs)
        var skinPast = others.TipPast(from, whichChain) ?? TipPast(from, whichChain);
        if(skinPast > 0) tip = MathF.Max(tip, skinPast * along[count - 1]);
        var length = along[count - 1] + tip;
        if(length < 0.01f || !float.IsFinite(length)) return;
        // (how long it is, m - for the head bobbing on it: Oral.cs)
        ByAddress.MakeRoom(metresNow, 64, from);
        ByAddress.MakeRoom(metresRaw, 64, from);
        ByAddress.MakeRoom(metresAt, 64, from);
        var metres = length * size;
        metresRaw[from] = metres;
        // (eased: the measure moves about from frame to frame - with how deep it is, the shaft's own bounce, Customize+ -
        // and a head bobbing on it (Oral.cs) went back and forth with it each frame. Never jumped to: only a shaft not
        // measured for a moment starts from what it measures)
        var recent = metresAt.TryGetValue(from, out var seenAt) && seenAt >= renderFrame - 60;
        metresNow[from] = recent && metresNow.TryGetValue(from, out var easedWas) && easedWas > 0.01f && float.IsFinite(easedWas)
            ? easedWas + (metres - easedWas) * MathF.Min(1f, Math.Clamp(lastDt, 0f, 0.1f) / MetresEase) : metres;
        metresAt[from] = renderFrame;
        var baseAt = places[0];
        var toEntry = entry - baseAt;
        var far = toEntry.Length();
        if(!float.IsFinite(far) || far < 1e-4f) return;
        // (out of reach: not bent at all; coming closer: it points at the spot more and more; in reach: all the way)
        var reach = Math.Clamp((2.2f * length - far) / (0.95f * length), 0f, 1f);
        weights.TryGetValue(from, out var eased);
        eased = Math.Clamp(eased + (reach > 0 ? 1 : -1) * Math.Clamp(lastDt, 0f, 0.1f) / 0.35f, 0f, 1f);
        weights[from] = eased;
        var weight = SmoothStep(reach) * SmoothStep(eased);
        others.Demo(from, on, which, far * size, length * size, weight, holeAt);
        if(which != DpsTits) notes.Jiggle(from, on, which, far * size, length * size, weight, Vector3.Transform(toEntry, rootTurn), holeAt, (Vector3.Distance(entry, between) + Vector3.Distance(between, deepest)) * size);
        var thin = 1f;   // (the mouth: how thick it's kept in it, across, against as it is)
        {
            // (the mouth: the face goes with it - MouthFace.cs; the others: they open round it - HoleOpen.cs. How thick
            // it is: the shaft's middle as scaled, across)
            // (against the body's own hips, as HoleOpen sizes a body: a body's size (Root's scale) isn't in its bones'
            // scales - against that, a scaled-up one read thinner than it is)
            var mid = chain[chain.Length / 2];
            var girth = 1f;
            if(mid >= 0 && mid < pose->ModelPose.Length) {
                var sc = pose->ModelPose[mid].Scale;
                var hips = BoneIndex(body, pose, "j_kosi");
                var against = 1f;
                if(hips >= 0 && hips < pose->ModelPose.Length) {
                    var hs = pose->ModelPose[hips].Scale;
                    var mean = (MathF.Abs(hs.X) + MathF.Abs(hs.Y) + MathF.Abs(hs.Z)) / 3f;
                    if(mean > 0.05f && float.IsFinite(mean)) against = mean;
                }
                girth = Math.Clamp((MathF.Abs(sc.X) + MathF.Abs(sc.Y) + MathF.Abs(sc.Z) - MathF.Max(MathF.Abs(sc.X), MathF.Max(MathF.Abs(sc.Y), MathF.Abs(sc.Z)))) / 2f / against, 0.3f, 4f);
            }
            // (how thick it really is there - as its model was measured, as its bones scale it, as big as its body is - m,
            // half across; 0: not measured yet)
            var radius = 0f;
            if(MeasuredRadius(from) is var measured and > 0f && mid >= 0 && mid < pose->ModelPose.Length) {
                var ms = pose->ModelPose[mid].Scale;
                var crossNow = (MathF.Abs(ms.X) + MathF.Abs(ms.Y) + MathF.Abs(ms.Z) - MathF.Max(MathF.Abs(ms.X), MathF.Max(MathF.Abs(ms.Y), MathF.Abs(ms.Z)))) / 2f;
                // (...and as much thicker as what comes after us (Customize+) draws it - not seen in the bones here)
                crossNow *= after.Across(from);
                radius = measured * crossNow * size;
            }
            if(which == 2) {
                // (the mouth: it goes in thin enough to fit the mouth it's in - its real thickness against how much room
                // that face has inside (OpenMouths); not measured yet: a usual one a fifth thinner, a thick one up to two
                // fifths. Eased: the bones' scale bounces. The mouth opens no wider round it than that)
                var mouthRoom = radius > 0.002f && float.IsFinite(radius) ? others.MouthRoom(on) : 0f;
                var want = mouthRoom > 0f ? Math.Clamp(mouthRoom / radius, MouthThinLeast, 1f) : MouthThinUsual - MouthThinThick * Math.Clamp(girth - 1f, 0f, 1f);
                thin = mouthThin.TryGetValue(from, out var thinWas) && float.IsFinite(thinWas) ? thinWas + (want - thinWas) * 0.2f : want;
                ByAddress.MakeRoom(mouthThin, 64, from);
                mouthThin[from] = thin;
                log?.Append("  mouth: shaft ").Append(LogN(radius * 200f)).Append(" cm across, room ").Append(LogN(mouthRoom * 200f)).Append(" cm, thin ").Append(LogN(thin)).Append('\n');
                notes.Mouth(on, (length - far) * size, weight, girth * thin);
            } else {
                notes.Hole(on, which, (length - far) * size, weight, girth);
                // (the opening's made to fit how thick it really is - HoleFit.cs)
                if(radius > 0f && weight > 0.5f && length - far > 0f) others.Fit(on, which, radius);
            }
        }
        using var lentKept = Spare.Array(count, out float[] keptAll);
        Array.Fill(keptAll, 1f);
        if(log != null) {
            log.Append("R f=").Append(renderFrame).Append(" dt=").Append(LogN(lastDt)).Append(" spot=").Append(which).Append(" joints=").Append(count)
                .Append(" w=").Append(LogN(weight)).Append(" reach=").Append(LogN(reach)).Append(" far=").Append(LogN(far)).Append(" len=").Append(LogN(length)).Append(" tip=").Append(LogN(tip))
                .Append(" size=").Append(LogN(size)).Append(" base=").Append(LogV(baseAt)).Append(" start=").Append(LogV(entry)).Append(" mid=").Append(LogV(between)).Append(" end=").Append(LogV(deepest)).Append('\n');
            if(model == null) log.Append(modelOff ? "  after: not gone by (out by too much)\n" : "  after: none\n");
            else for(var i = 0; i < count; i++)
                log.Append("  after j").Append(i).Append(model.Carried[i] ? " carried" : " own").Append(" shift=").Append(LogV(model.Shift[i])).Append(" turn=").Append(LogQ(model.Turn[i]))
                    .Append(" grow=").Append(LogN(model.Grow[i])).Append(" lean=").Append(LogQ(model.Lean[i])).Append(" cturn=").Append(LogQ(model.CarriedTurn[i]))
                    .Append(" errOwn=").Append(LogN(model.ErrOwn[i] * 1000)).Append(" errCarried=").Append(LogN(model.ErrCarried[i] * 1000)).Append('\n');
        }
        if(weight <= 0.001f) { after.LeftAs(from, pose, chain); return; }
        ByAddress.MakeRoom(lastBent, 64, from);
        lastBent[from] = renderFrame;
        // the line it follows: straight to the spot, then on along the way in
        using var lentLine = Spare.Array(4, out Vector3[] line);
        (line[0], line[1], line[2], line[3]) = (baseAt, entry, between, deepest);
        Vector3 Path(float s) => DpsPath(line, length * 0.22f, s);
        // as deep as it goes: the point between the spot and the inside point. What's past it is pushed into itself -
        // only that part: the joints past the point bunched up at it and shrunk away (the tip with them), the rest of
        // the shaft left as it is
        var room = far + Vector3.Distance(between, entry);
        float Pushed(float s) => s <= room ? s : s + (room + (s - room) * DpsPastStop - s) * weight;
        // (a knot: held at the opening a moment - the shaft before it squeezed up - then it pops in)
        var (knotAt, knotHold, knotCreep) = others.Knot(from, on, far, size, weight);
        float Knot(float s) {
            if(knotHold <= 0f || knotAt <= 1e-4f) return s;
            var held = far + knotCreep;
            var mapped = s <= knotAt ? s * held / knotAt : s - knotAt + held;
            return s + (mapped - s) * knotHold;
        }
        float Placed(float s) => Pushed(Knot(s));
        using var lentBentAt = Spare.Array(count, out Vector3[] bentAt);
        using var lentBentTurn = Spare.Array(count, out Quaternion[] bentTurn);
        places.CopyTo(bentAt, 0);
        turns.CopyTo(bentTurn, 0);
        using var lentShrunk = Spare.Array(count, out float[] shrunk);
        Array.Fill(shrunk, 1f);
        for(var i = 0; i < count; i++) {
            var at = bentAt[i];
            Vector3 now, want;
            if(i < count - 1) {
                now = bentAt[i + 1] - at;
                want = Path(Placed(along[i + 1])) - at;
            } else {
                // (the last joint: on the way the one before it points, toward where the tip belongs)
                now = at - bentAt[i - 1];
                want = Path(Placed(along[i] + tip)) - at;
            }
            if(now.LengthSquared() < 1e-10f || want.LengthSquared() < 1e-10f) continue;
            // (this joint and all past it, round it)
            var round = Quaternion.Slerp(Quaternion.Identity, FromTo(now, want), weight);
            for(var k = i; k < count; k++) {
                bentAt[k] = at + Vector3.Transform(bentAt[k] - at, round);
                bentTurn[k] = Quaternion.Normalize(round * bentTurn[k]);
            }
            // (pushed in: the next joint slid back along this one, as much as its stretch of the shaft is past the point -
            // and this joint's own skin shrunk by as much)
            var end = i < count - 1 ? along[i + 1] : along[i] + tip;
            var span = end - along[i];
            if(span < 1e-5f) continue;
            var spanNow = Placed(end) - Placed(along[i]);
            if(MathF.Abs(spanNow - span) < 1e-6f) continue;
            var kept = Math.Clamp(spanNow / span, 0.02f, 1f);
            keptAll[i] = kept;
            if(i < count - 1) {
                var by = (bentAt[i + 1] - at) * (kept - 1);
                for(var k = i + 1; k < count; k++) bentAt[k] += by;
            }
            // (its skin: shrunk only by what's pushed into itself past the point - a knot's squeeze shortens, it doesn't thin)
            var knotSpan = Knot(end) - Knot(along[i]);
            if(end > room && knotSpan > 1e-6f) shrunk[i] = MathF.Max(Math.Clamp((Pushed(Knot(end)) - Pushed(Knot(along[i]))) / knotSpan, 0.02f, 1f), DpsSmallest);
        }
        // (the mouth: each joint thinned across - not along - as far as its skin's in (the middle of its stretch of the
        // shaft: the last's, of the glans): from a little before the lips, all of it just past them. Which way is along:
        // toward the next joint, in this one's own axes. Never under what's shrunk all the way past the point)
        using var lentAcross = Spare.Array(count, out Vector3[] thinned);
        Vector3[]? across = null;
        if(thin < 0.999f && count > 1) {
            across = thinned;
            for(var i = 0; i < count; i++) {
                var inside = (Placed(0.5f * (along[i] + (i < count - 1 ? along[i + 1] : along[i] + tip))) - far) * size;
                var by = 1f + (thin - 1f) * weight * SmoothStep(Math.Clamp((inside + MouthThinBefore) / (MouthThinBefore + MouthThinPast), 0f, 1f));
                by = MathF.Max(by, MathF.Min(1f, DpsSmallest / MathF.Max(shrunk[i], 1e-3f)));
                var to = Vector3.Abs(Vector3.Transform(i < count - 1 ? startAt[i + 1] - startAt[i] : startAt[i] - startAt[i - 1], Quaternion.Inverse(startTurn[i])));
                across[i] = to.X >= to.Y && to.X >= to.Z ? new Vector3(1f, by, by) : to.Y >= to.Z ? new Vector3(by, 1f, by) : new Vector3(by, by, 1f);
                if(!float.IsFinite(across[i].X + across[i].Y + across[i].Z)) across[i] = Vector3.One;
            }
        }
        // as to be written: what comes after us taken back off
        using var lentLeftAt = Spare.Array(count, out Vector3[] leftAt);
        using var lentLeftTurn = Spare.Array(count, out Quaternion[] leftTurn);
        ShaftAfter.Undrawn(model, bentAt, bentTurn, leftAt, leftTurn);
        for(var i = 0; i < count; i++)
            if(!float.IsFinite(leftAt[i].X + leftAt[i].Y + leftAt[i].Z) || !float.IsFinite(leftTurn[i].W)) { after.LeftAs(from, pose, chain); return; }
        // written: the joints so; whatever else hangs off one goes with it
        using var lent2 = Spare.Map(out Dictionary<int, int> jointOf);
        for(var i = 0; i < count; i++) jointOf[chain[i]] = i;
        var parents = pose->Skeleton->ParentIndices;
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var result = start;
            Vector3 at;
            Quaternion turn;
            if(jointOf.TryGetValue(index, out var self)) {
                at = leftAt[self];
                turn = leftTurn[self];
                result.Scale.X *= shrunk[self]; result.Scale.Y *= shrunk[self]; result.Scale.Z *= shrunk[self];
                if(across != null) { result.Scale.X *= across[self].X; result.Scale.Y *= across[self].Y; result.Scale.Z *= across[self].Z; }
            } else {
                var above = index;
                var joint = -1;
                for(var step = 0; step < 64 && above >= 0 && above < parents.Length; step++) {
                    above = parents[above];
                    if(jointOf.TryGetValue(above, out joint)) break;
                    joint = -1;
                }
                if(joint < 0) continue;
                var carry = Quaternion.Normalize(leftTurn[joint] * Quaternion.Inverse(startTurn[joint]));
                at = leftAt[joint] + Vector3.Transform(ToVector(start.Translation) - startAt[joint], carry);
                turn = Quaternion.Normalize(carry * TurnOf(start));
            }
            result.Translation.X = at.X; result.Translation.Y = at.Y; result.Translation.Z = at.Z;
            result.Rotation.X = turn.X; result.Rotation.Y = turn.Y; result.Rotation.Z = turn.Z; result.Rotation.W = turn.W;
            *bone = result;
            body.Last[index] = new Written { Valid = true, Base = start, Result = result };
        }
        if(log != null) {
            log.Append("  room=").Append(LogN(room)).Append('\n');
            for(var i = 0; i < count; i++)
                log.Append("  j").Append(i).Append(" along=").Append(LogN(along[i])).Append(" pushed=").Append(LogN(Pushed(along[i]))).Append(" kept=").Append(LogN(keptAll[i]))
                    .Append(" game=").Append(LogV(startAt[i])).Append(LogQ(startTurn[i])).Append(" was=").Append(LogV(places[i])).Append(" bent=").Append(LogV(bentAt[i])).Append(LogQ(bentTurn[i]))
                    .Append(" left=").Append(LogV(leftAt[i])).Append(LogQ(leftTurn[i])).Append(" shrunk=").Append(LogN(shrunk[i])).Append('\n');
        }
        after.LeftAs(from, pose, chain);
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

/// <summary>The line a shaft follows into a spot, and what becomes of what's too long for it: a body's, the test toy's, a pair's vibrator.</summary>
internal static class ShaftPath {
    internal const float DpsPastStop = 0.08f;   // (what's past the point keeps this much of its length: bunched up just behind it)
    internal const float DpsSmallest = 0.2f;    // (and a joint all the way past it shrinks to this)

    /// <summary>The line a shaft follows: through its points one after the other (its base, the spot, the point
    /// between, the point inside) and straight on past the last - each corner rounded off (a curve, not a kink).
    /// <paramref name="s"/>: how far along it.</summary>
    internal static Vector3 DpsPath(Vector3[] p, float round, float s) {
        var n = p.Length;
        if(n < 2) return n == 1 ? p[0] : default;
        using var lentAt = Spare.Array(n, out float[] at);   // (how far along each point is)
        using var lentLen = Spare.Array(n, out float[] len);
        for(var i = 0; i < n - 1; i++) { len[i] = Vector3.Distance(p[i + 1], p[i]); at[i + 1] = at[i] + len[i]; }
        Vector3 Way(int i) => len[i] > 1e-6f ? (p[i + 1] - p[i]) / len[i] : i > 0 ? Way(i - 1) : Vector3.UnitZ;
        // a corner: rounded within its reach either side (never more than a good part of the lines it joins)
        for(var i = 1; i < n - 1; i++) {
            var r = MathF.Min(round, MathF.Min(len[i - 1], len[i]) * 0.45f);
            if(r < 1e-4f || MathF.Abs(s - at[i]) >= r) continue;
            var t = (s - (at[i] - r)) / (2 * r);
            Vector3 a = p[i] - Way(i - 1) * r, c = p[i] + Way(i) * r;
            return Vector3.Lerp(Vector3.Lerp(a, p[i], t), Vector3.Lerp(p[i], c, t), t);
        }
        if(s <= 0) return p[0] + Way(0) * s;
        for(var i = 0; i < n - 1; i++) if(s < at[i + 1]) return p[i] + Way(i) * (s - at[i]);
        return p[n - 1] + Way(n - 2) * (s - at[n - 1]);
    }
}

/// <summary>What's done to a shaft's joints after us - Customize+ and the like - learnt from how they're drawn against how we left them: so that the
/// bend is made on the joints as they'll be drawn, and what's written is what gets drawn so.</summary>
internal sealed class ShaftAfter(DpsRecording recording) {
    /// <summary>...as measured. Each joint either on its own (moved and turned
    /// by a fixed amount in its own space, whatever the one before it got) or carried by the one before it (what that
    /// one got goes on to it: its stretch from it grown and leant by a fixed amount, then its own turn). Which of the
    /// two a joint is shows in which one keeps telling where it's drawn.</summary>
    internal sealed class Change {
        public readonly Vector3[] Shift;
        public readonly Quaternion[] Turn, Lean, CarriedTurn;
        public readonly float[] Grow, ErrOwn, ErrCarried;
        public readonly bool[] Carried;
        public Change(int count) {
            Shift = new Vector3[count];
            Turn = new Quaternion[count]; Lean = new Quaternion[count]; CarriedTurn = new Quaternion[count];
            Grow = new float[count]; ErrOwn = new float[count]; ErrCarried = new float[count];
            Carried = new bool[count];
            for(var i = 0; i < count; i++) { Turn[i] = Lean[i] = CarriedTurn[i] = Quaternion.Identity; Grow[i] = 1f; }
        }
    }

    /// <summary>The joints as they'll be drawn, from the joints as written.</summary>
    internal static void Drawn(Change? m, Vector3[] at, Quaternion[] turn, Vector3[] drawnAt, Quaternion[] drawnTurn) {
        for(var i = 0; i < at.Length; i++) {
            if(m == null) { drawnAt[i] = at[i]; drawnTurn[i] = turn[i]; continue; }
            if(i == 0 || !m.Carried[i]) {
                drawnAt[i] = at[i] + Vector3.Transform(m.Shift[i], turn[i]);
                drawnTurn[i] = Quaternion.Normalize(turn[i] * m.Turn[i]);
                continue;
            }
            var local = Vector3.Transform(at[i] - at[i - 1], Quaternion.Inverse(turn[i - 1]));
            drawnAt[i] = drawnAt[i - 1] + Vector3.Transform(Vector3.Transform(local, m.Lean[i]) * m.Grow[i], drawnTurn[i - 1]);
            var carry = drawnTurn[i - 1] * Quaternion.Inverse(turn[i - 1]);
            drawnTurn[i] = Quaternion.Normalize(carry * turn[i] * m.CarriedTurn[i]);
        }
    }

    /// <summary>The joints to write, for them to be drawn as given.</summary>
    internal static void Undrawn(Change? m, Vector3[] drawnAt, Quaternion[] drawnTurn, Vector3[] at, Quaternion[] turn) {
        for(var i = 0; i < at.Length; i++) {
            if(m == null) { at[i] = drawnAt[i]; turn[i] = drawnTurn[i]; continue; }
            if(i == 0 || !m.Carried[i]) {
                turn[i] = Quaternion.Normalize(drawnTurn[i] * Quaternion.Inverse(m.Turn[i]));
                at[i] = drawnAt[i] - Vector3.Transform(m.Shift[i], turn[i]);
                continue;
            }
            var carry = drawnTurn[i - 1] * Quaternion.Inverse(turn[i - 1]);
            turn[i] = Quaternion.Normalize(Quaternion.Inverse(carry) * drawnTurn[i] * Quaternion.Inverse(m.CarriedTurn[i]));
            var local = Vector3.Transform(drawnAt[i] - drawnAt[i - 1], Quaternion.Inverse(drawnTurn[i - 1]));
            at[i] = at[i - 1] + Vector3.Transform(Vector3.Transform(local, Quaternion.Inverse(m.Lean[i])) / MathF.Max(m.Grow[i], 0.05f), turn[i - 1]);
        }
    }

    internal static float Angle(Quaternion a, Quaternion b) => 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(a, b)), 0f, 1f));

    // by character: its shaft's joints as we left them this frame - and what's done to them after that, as measured
    private readonly Dictionary<nint, (int Frame, hkQsTransformf[] Joints)> left = ByAddress.Map<(int Frame, hkQsTransformf[] Joints)>();
    private readonly Dictionary<nint, Change> after = ByAddress.Map<Change>();

    /// <summary>(Bone update) Bent: as its joints are now, that's how we left them.</summary>
    internal unsafe void LeftAs(nint from, hkaPose* pose, int[] chain) {
        var joints = new hkQsTransformf[chain.Length];
        for(var i = 0; i < chain.Length; i++) {
            var bone = BoneAt(pose, chain[i], hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            joints[i] = *bone;
        }
        ByAddress.MakeRoom(left, 64, from);
        left[from] = (renderFrame, joints);
    }

    // by character: how much thicker across its shaft's middle is drawn than we left it (Customize+), eased
    private readonly Dictionary<nint, float> across = ByAddress.Map<float>();

    /// <summary>(UI) How much thicker across the shaft's middle joint is drawn than we left it: its scale drawn against
    /// as written, on the two axes that aren't the way to the next joint.</summary>
    private void AcrossLearn(nint actor, Vector3[] at, Quaternion[] turn, hkQsTransformf[] joints, Vector3[] drawnScale) {
        var count = at.Length;
        if(count < 2) return;
        var mid = count / 2;
        var next = mid + 1 < count ? mid + 1 : mid - 1;
        var to = Vector3.Abs(Vector3.Transform(at[next] - at[mid], Quaternion.Inverse(turn[mid])));
        var along = to.X >= to.Y && to.X >= to.Z ? 0 : to.Y >= to.Z ? 1 : 2;
        var ls = ToVector(joints[mid].Scale);
        var ds = drawnScale[mid];
        float Ratio(int k) {
            var l = MathF.Abs(k == 0 ? ls.X : k == 1 ? ls.Y : ls.Z);
            return l > 1e-3f ? MathF.Abs(k == 0 ? ds.X : k == 1 ? ds.Y : ds.Z) / l : 1f;
        }
        var now = 0f;
        for(var k = 0; k < 3; k++) if(k != along) now += Ratio(k) * 0.5f;
        if(!float.IsFinite(now)) return;
        now = Math.Clamp(now, 0.3f, 5f);
        ByAddress.MakeRoom(across, 64, actor);
        across[actor] = across.TryGetValue(actor, out var was) ? was + (now - was) * 0.2f : now;
    }

    /// <summary>(UI) The shaft as it's drawn against how we left it: what came after us.</summary>
    internal unsafe void Measure(nint actor) {
        try {
            if(!left.TryGetValue(actor, out var ours) || renderFrame - ours.Frame > 2) { after.Remove(actor); return; }
            var pose = Pose(actor, out _);
            if(pose == null || pose->ModelInSync == 0 || !DpsChain(actor, out var chain) || chain.Length != ours.Joints.Length || chain.Length < 2) return;
            var count = chain.Length;
            var at = new Vector3[count];
            var turn = new Quaternion[count];
            var drawnAt = new Vector3[count];
            var drawnTurn = new Quaternion[count];
            var drawnScale = new Vector3[count];
            var any = false;
            for(var i = 0; i < count; i++) {
                if(!PeekModel(pose, chain[i], out var drawn)) return;
                at[i] = ToVector(ours.Joints[i].Translation);
                turn[i] = TurnOf(ours.Joints[i]);
                drawnAt[i] = ToVector(drawn.Translation);
                drawnTurn[i] = TurnOf(drawn);
                drawnScale[i] = ToVector(drawn.Scale);
                if(i == count - 1) AcrossLearn(actor, at, turn, ours.Joints, drawnScale);
                // (drawn metres from where it was left: nothing to learn from - and what was learnt so far put it there: forgotten,
                // or it's never measured again and stays as it is)
                if(!float.IsFinite(drawnAt[i].X + drawnAt[i].Y + drawnAt[i].Z) || !float.IsFinite(drawnTurn[i].W) || Vector3.Distance(drawnAt[i], at[i]) > 3f) { after.Remove(actor); return; }
                any |= Vector3.Distance(drawnAt[i], at[i]) > 0.0005f || Angle(turn[i], drawnTurn[i]) > 0.01f;
            }
            if(recording.Of(actor) is { } log) {
                log.Append("U f=").Append(renderFrame).Append(" left f=").Append(ours.Frame).Append('\n');
                for(var i = 0; i < count; i++)
                    log.Append("  j").Append(i).Append(" drawn=").Append(LogV(drawnAt[i])).Append(LogQ(drawnTurn[i])).Append(" scale=").Append(LogV(drawnScale[i]))
                        .Append(" left=").Append(LogV(at[i])).Append(LogQ(turn[i])).Append(" scale=").Append(LogV(ToVector(ours.Joints[i].Scale))).Append('\n');
            }
            // (nothing came after: as it is)
            if(!any) { after.Remove(actor); return; }
            after.TryGetValue(actor, out var old);
            if(old != null && old.Shift.Length != count) old = null;
            var m = new Change(count);
            for(var i = 0; i < count; i++) {
                // on its own: how far it was moved and how it was turned, in its own space as we left it
                var back = Quaternion.Inverse(turn[i]);
                var shift = Vector3.Transform(drawnAt[i] - at[i], back);
                var own = Quaternion.Normalize(back * drawnTurn[i]);
                // carried: its stretch from the joint before it, in that one's space - as left and as drawn
                var grow = old?.Grow[i] ?? 1f;
                var lean = old?.Lean[i] ?? Quaternion.Identity;
                var carriedTurn = Quaternion.Identity;
                float errOwn = 0, errCarried = 0;
                if(i > 0) {
                    var local = Vector3.Transform(at[i] - at[i - 1], Quaternion.Inverse(turn[i - 1]));
                    var localDrawn = Vector3.Transform(drawnAt[i] - drawnAt[i - 1], Quaternion.Inverse(drawnTurn[i - 1]));
                    if(local.Length() > 1e-4f && localDrawn.Length() > 1e-5f) {
                        grow = Math.Clamp(localDrawn.Length() / local.Length(), 0.05f, 20f);
                        lean = FromTo(local, localDrawn);
                    }
                    var carry = drawnTurn[i - 1] * Quaternion.Inverse(turn[i - 1]);
                    carriedTurn = Quaternion.Normalize(Quaternion.Inverse(carry * turn[i]) * drawnTurn[i]);
                    // (how well each way told where this one's drawn, from what was known before)
                    if(old != null) {
                        var span = MathF.Max(localDrawn.Length(), 0.01f);
                        errOwn = Vector3.Distance(drawnAt[i], at[i] + Vector3.Transform(old.Shift[i], turn[i])) + span * Angle(old.Turn[i], own);
                        errCarried = Vector3.Distance(drawnAt[i], drawnAt[i - 1] + Vector3.Transform(Vector3.Transform(local, old.Lean[i]) * old.Grow[i], drawnTurn[i - 1]))
                                     + span * Angle(old.CarriedTurn[i], carriedTurn);
                    }
                }
                if(!float.IsFinite(shift.X + shift.Y + shift.Z) || !float.IsFinite(own.W) || !float.IsFinite(carriedTurn.W) || !float.IsFinite(lean.W) || !float.IsFinite(grow)) return;
                if(old != null) {
                    static Quaternion Ease(Quaternion before, Quaternion measured) => Quaternion.Normalize(Quaternion.Slerp(before, Quaternion.Dot(before, measured) < 0 ? Quaternion.Negate(measured) : measured, 0.5f));
                    shift = Vector3.Lerp(old.Shift[i], shift, 0.5f);
                    own = Ease(old.Turn[i], own);
                    carriedTurn = Ease(old.CarriedTurn[i], carriedTurn);
                    lean = Ease(old.Lean[i], lean);
                    grow = old.Grow[i] + (grow - old.Grow[i]) * 0.5f;
                    m.ErrOwn[i] = old.ErrOwn[i] * 0.8f + errOwn * 0.2f;
                    m.ErrCarried[i] = old.ErrCarried[i] * 0.8f + errCarried * 0.2f;
                    // (the other way only when it's clearly the one that tells it)
                    m.Carried[i] = old.Carried[i];
                    if(i > 0 && !m.Carried[i] && m.ErrCarried[i] < 0.5f * m.ErrOwn[i] - 0.0003f) m.Carried[i] = true;
                    else if(m.Carried[i] && m.ErrOwn[i] < 0.5f * m.ErrCarried[i] - 0.0003f) m.Carried[i] = false;
                }
                m.Shift[i] = shift; m.Turn[i] = own; m.Grow[i] = grow; m.Lean[i] = lean; m.CarriedTurn[i] = carriedTurn;
            }
            ByAddress.MakeRoom(after, 64, actor);
            after[actor] = m;
        } catch(Exception ex) { Log.Warning($"[dps] measure: {ex}"); }
    }

    /// <summary>What's known to come after us, of a shaft with so many joints. Null: nothing, or nothing to go by.</summary>
    internal Change? Known(nint shaft, int count) => after.TryGetValue(shaft, out var known) && known.Shift.Length == count ? known : null;

    /// <summary>How much thicker across it's drawn than we leave it.</summary>
    internal float Across(nint shaft) => across.TryGetValue(shaft, out var now) && now is > 0.2f and < 5f ? now : 1f;

    /// <summary>The ones not going any more: forgotten.</summary>
    internal void KeepOnly(HashSet<nint> going) {
        foreach(var key in left.Keys) if(!going.Contains(key)) { left.Remove(key); after.Remove(key); across.Remove(key); }
    }
}

/// <summary>What the bend does, frame by frame, for a few seconds (/slappy dps log): off unless asked for.</summary>
internal sealed class DpsRecording(Scene scene) {
    private System.Text.StringBuilder? log;
    private long until;
    private nint who;   // (0: everyone)

    /// <summary>To write into, of the two of them. Null: they're not recorded.</summary>
    internal System.Text.StringBuilder? Of(nint from, nint on) => log is { Length: < 2_000_000 } && (who == 0 || from == who || on == who) ? log : null;

    /// <summary>...of whoever has a shaft: theirs is in the one that's recorded, or they are that one.</summary>
    internal System.Text.StringBuilder? Of(nint from) {
        if(log is not { Length: < 2_000_000 }) return null;
        if(who == 0) return log;
        foreach(var d in scene.Dps) if(d.From == from && d.Has(who)) return log;
        return null;
    }

    /// <summary>(/slappy dps log [seconds]) Begun - with your target
    /// (or everyone it's going on with, without one): into a file and onto the clipboard.</summary>
    internal void Start(float seconds) {
        if(log != null) { Say("[Slappy & Grabby] DPS: already recording."); return; }
        if(scene.Dps.Count == 0) { Say("[Slappy & Grabby] DPS: nothing's going on to record - start it first."); return; }
        seconds = float.IsFinite(seconds) ? Math.Clamp(seconds, 0.5f, 10f) : 3f;
        who = Targets.Target?.Address ?? 0;
        if(who != 0 && !scene.Dps.Has(who)) who = 0;
        log = new System.Text.StringBuilder();
        log.Append("dps log ").Append(typeof(Plugin).Assembly.GetName().Version).Append(" - R: the bend (render), then each joint as it was / as left; U: the same joints as drawn (after everything else)\n");
        until = Environment.TickCount64 + (long)(seconds * 1000);
        Say($"[Slappy & Grabby] DPS: recording for {seconds:0.#} s{(who != 0 ? " (your target's)" : string.Empty)}...");
    }

    internal void Tick() {
        if(log == null || Environment.TickCount64 < until) return;
        var text = log.ToString();
        log = null;
        try {
            var path = System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), "dps_log.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, text);
            ImGui.SetClipboardText(text.Length > 400_000 ? text[..400_000] : text);
            Say($"[Slappy & Grabby] DPS: recorded ({text.Length / 1024} KB) - on the clipboard, and in {path}");
        } catch(Exception ex) { Say($"[Slappy & Grabby] DPS: the recording couldn't be saved - {ex.Message}"); }
    }
}
