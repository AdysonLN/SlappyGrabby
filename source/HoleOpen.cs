using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// DPS into the butthole or the pussy: it opens round the shaft - as hand-made shapes of each have it (open part of the
// way round a usual one, all the way round a thick one), its bones moved and grown against the hip bone, eased in as
// it goes in and out again once it's out. The one receiving's own settings decide (DPS settings: Butthole, Pussy).
internal sealed class OpenHoles(ActorSettings whose, Scene scene, HoleFits fits) {
    // (the hip bone's children where they rest - against it, in its own directions as the shapes were made)
    private static readonly (string Bone, Vector3 At)[] HoleMarks = {
        ("j_asi_a_l", new(-0.00000f, 0.10529f, -0.08023f)),
        ("j_asi_a_r", new(0.00000f, 0.10530f, 0.08023f)),
        ("iv_koumon", new(0.05280f, 0.12973f, -0.00115f)),
        ("iv_koumon_l", new(0.05280f, 0.12973f, -0.00115f)),
        ("iv_koumon_r", new(0.05280f, 0.12973f, -0.00115f)),
        ("iv_omanko", new(0.03278f, 0.13808f, -0.00016f)),
        ("iv_kuritto", new(-0.00012f, 0.14560f, -0.00000f)),
        ("iv_inshin_l", new(0.02827f, 0.14283f, -0.00639f)),
        ("iv_inshin_r", new(0.02827f, 0.14283f, 0.00639f)),
        ("iv_shiri_l", new(0.06240f, 0.10577f, -0.06624f)),
        ("iv_shiri_r", new(0.06240f, 0.10577f, 0.06623f)),
        ("n_sippo_a", new(0.10068f, 0.05839f, -0.00000f)),
    };
    // (each bone: moved - in the hip bone's directions - and grown, open all the way (big) and part of the way (small))
    private static readonly (string Bone, Vector3 BigMove, float BigScale, Vector3 SmallMove, float SmallScale)[] ButtholeShape = {
        ("iv_koumon", new(0.06371f, -0.04869f, -0.00862f), 1.0841f, new(0.04855f, -0.03370f, -0.00441f), 0.8243f),
        ("iv_koumon_l", new(0.00324f, 0.02232f, -0.08516f), 1.6704f, new(0.00258f, 0.02029f, -0.06260f), 1.2701f),
        ("iv_koumon_r", new(-0.01780f, 0.01941f, 0.08560f), 1.6704f, new(-0.01342f, 0.01807f, 0.06723f), 1.2701f),
    };
    // (each bone: moved - in the hip bone's directions - and grown, open all the way (big) and part of the way (small))
    private static readonly (string Bone, Vector3 BigMove, float BigScale, Vector3 SmallMove, float SmallScale)[] PussyShape = {
        ("iv_omanko", new(0.01235f, -0.02132f, -0.01402f), 1.0000f, new(-0.01225f, -0.02301f, -0.01155f), 1.0000f),
        ("iv_inshin_l", new(0.14895f, -0.07327f, -0.11156f), 5.6318f, new(0.12783f, -0.10646f, -0.09180f), 5.6318f),
        ("iv_inshin_r", new(0.14895f, -0.07327f, 0.11156f), 5.6318f, new(0.12784f, -0.10645f, 0.09180f), 5.6318f),
        ("iv_kuritto", new(-0.01537f, -0.00697f, 0.00258f), 1.2281f, new(-0.00602f, -0.00865f, -0.00109f), 1.2281f),
    };

    private sealed class HoleState {
        public float Want, Open;     // (how open it wants to be as of the last bend - and as it is, eased)
        public float Inside;         // (how far in, as of the last bend - m)
        public float Girth = 1f;     // (how thick it is, against a usual one)
        public float Fit = 1f;       // (how much more or less than set it's opened, to fit what's in it - eased back after)
        public double Seen;
        public bool WasIn, Filled;   // (in it as of the last we knew - come in, this time)
        public float Used;           // (s it's been used, this time)
        public double GapeAt = -1;   // (left open after: since when - -1 not)
        public float GapeSize, GapeClose, GapeSeed;
    }
    private const float GapeAfterUse = 120f;    // (s used: it stays open a while after)
    private const float GapeFlutter = 8f;       // (s: open, clenching now and then - then it closes, slowly)
    // (someone came - inside whatever they're in: it stays open after)
    private readonly System.Collections.Concurrent.ConcurrentQueue<nint> cameIn = new();
    internal void CameIn(nint from) => cameIn.Enqueue(from);
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint, int)> gapeTest = new();

    /// <summary>/slappy test gape: your pussy (0) or butthole (1) left open as after being used.</summary>
    internal void GapeTest(int which) { if(SelfActor() is { } me) gapeTest.Enqueue((me.Address, which)); }
    private readonly Dictionary<(nint Actor, int Which), HoleState> states = ByAddress.Map<(nint Actor, int Which), HoleState>(k => k.Actor);

    /// <summary>(From the shaft's bend) how far into a pussy (0) or butthole (1) it is now.</summary>
    internal void Note(nint on, int which, float inside, float weight, float girth) {
        if(which is not (0 or 1) || !float.IsFinite(inside)) return;
        if(!states.TryGetValue((on, which), out var h)) {
            ByAddress.MakeRoom(states, 128, (on, which));
            states[(on, which)] = h = new HoleState();
        }
        // (open as soon as it's in - all the way a little way in)
        h.Want = Math.Clamp(MathF.Max(inside, 0f) / 0.02f, 0f, 1f) * Math.Clamp(weight, 0f, 1f);
        h.Girth += (girth - h.Girth) * 0.2f;
        h.Inside = MathF.Max(inside, 0f);
        h.Seen = clock.Elapsed.TotalSeconds;
    }

    /// <summary>How far in something is, or was last (m). Null: nothing's been in it lately.</summary>
    internal float? Inside(nint on, int which) => states.TryGetValue((on, which), out var h) ? h.Inside : null;

    /// <summary>Something's in it now.</summary>
    internal bool InUse(nint on, int which) => states.TryGetValue((on, which), out var h) && InUse(h) && h.Want > 0.05f;
    private static bool InUse(HoleState h) => clock.Elapsed.TotalSeconds - h.Seen < 0.2;

    /// <summary>Each that's in use now, and how far in it is (m).</summary>
    internal IEnumerable<(nint On, float Inside)> AllInUse() => states.Where(s => InUse(s.Value)).Select(s => (s.Key.Actor, s.Value.Inside));

    private (bool On, float Strength) SettingsOf(nint actor, int which) {
        if(whose.Mine(actor)) return Yours();
        if(whose.StyleOf(actor)?.Body.Holes is { } theirs) return which == 0 ? (theirs.PussyOn, theirs.Pussy) : (theirs.ButtOn, theirs.Butt);
        return whose.SentNone(actor) ? (false, 0f) : Yours();
        (bool, float) Yours() => whose.Yours() is var set && which == 0 ? (set.PussyOpens, set.PussyStrength) : (set.ButtholeOpens, set.ButtholeStrength);
    }

    /// <summary>Whether that hole of theirs stays open a while after (their own setting).</summary>
    private bool GapesOf(nint actor, int which) {
        if(whose.Mine(actor)) return Yours();
        if(whose.StyleOf(actor)?.Body.Gapes is { } theirs) return which == 0 ? theirs.Pussy : theirs.Butt;
        return !whose.SentNone(actor) && Yours();
        bool Yours() => which == 0 ? whose.Yours().PussyGapes : whose.Yours().ButtholeGapes;
    }

    /// <summary>How open it's left, t s after it came out: open (clenching now and then), then closing slowly.</summary>
    private static float GapeOpen(HoleState h, float t) {
        if(t < 0f) return 0f;
        if(t < GapeFlutter) {
            // (clenches: a few, uneven, fading - each one a quick squeeze and let go)
            var beat = MathF.Sin(t * (5.2f + 1.3f * MathF.Sin(t * 0.9f + h.GapeSeed)) + h.GapeSeed * 3f);
            var squeeze = MathF.Pow(MathF.Max(beat, 0f), 6f) * (1f - t / GapeFlutter * 0.6f);
            return h.GapeSize * (1f - 0.55f * squeeze);
        }
        var c = Math.Clamp((t - GapeFlutter) / MathF.Max(h.GapeClose, 1f), 0f, 1f);
        return h.GapeSize * (1f - c * c * (3f - 2f * c)) * (1f - 0.1f * MathF.Pow(MathF.Max(MathF.Sin(t * 1.7f + h.GapeSeed), 0f), 8f) * (1f - c));
    }

    /// <summary>(Render, after the shafts are bent.) Each one with something in it - or just out - opened.</summary>
    internal void Apply() {
        if(states.Count == 0) return;
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        var now = clock.Elapsed.TotalSeconds;
        List<(nint, int)>? gone = null;
        // (someone came: the hole they're in now is filled - it'll stay open after)
        // (/slappy test gape: yours left open as if it was just used - came in, pulled out)
        while(gapeTest.TryDequeue(out var test)) {
            if(!states.TryGetValue(test, out var t)) {
                ByAddress.MakeRoom(states, 128, test);
                states[test] = t = new HoleState();
            }
            t.WasIn = false; t.Want = 0f; t.Seen = now - 1;
            t.Open = MathF.Max(t.Open, 0.9f);
            t.GapeAt = now;
            t.GapeSize = 0.6f;
            t.GapeClose = 40f + random.NextSingle() * 20f;
            t.GapeSeed = random.NextSingle() * 6.283f;
        }
        while(cameIn.TryDequeue(out var came))
            foreach(var (from, on, which, _) in scene.Dps)
                if(from == came && which is 0 or 1 && states.TryGetValue((on, which), out var filled) && now - filled.Seen < 1.0) filled.Filled = true;
        foreach(var (key, h) in states) {
            var inUse = InUse(h);
            var want = inUse ? h.Want : 0f;
            if(inUse) {
                if(h.Want > 0.2f) { h.Used += dt; h.WasIn = true; h.GapeAt = -1; }
            } else if(h.WasIn) {
                // (just out: used long enough, or come in - it stays open a while)
                h.WasIn = false;
                if((h.Filled || h.Used >= GapeAfterUse) && GapesOf(key.Actor, key.Which)) {
                    h.GapeAt = now;
                    h.GapeSize = Math.Clamp(0.45f + 0.15f * Math.Clamp((h.Girth - 1f) / 0.8f, 0f, 1f) + (h.Filled && h.Used >= GapeAfterUse ? 0.1f : 0f), 0.4f, 0.75f);
                    h.GapeClose = 40f + random.NextSingle() * 20f;
                    h.GapeSeed = random.NextSingle() * 6.283f;
                    if(LoggingOn) Log.Debug($"[hole] {(key.Which == 0 ? "pussy" : "anus")} left open ({(h.Filled ? "came in" : "used")} {h.Used:0} s) - closes over {GapeFlutter + h.GapeClose:0} s");
                    h.Used = 0f;
                    h.Filled = false;
                }
            }
            var gaping = false;
            if(h.GapeAt >= 0) {
                var g = GapeOpen(h, (float)(now - h.GapeAt));
                if(now - h.GapeAt > GapeFlutter + h.GapeClose || !GapesOf(key.Actor, key.Which)) h.GapeAt = -1;
                else if(g > want) { want = g; gaping = true; }
            }
            h.Open += (want - h.Open) * (1 - MathF.Exp(-dt * (want > h.Open ? 10f : gaping ? 9f : 4f)));
            if(!inUse && want <= 0f && h.Open < 0.003f) { (gone ??= new()).Add(key); continue; }
            if(!Presence.Has(key.Actor)) { (gone ??= new()).Add(key); continue; }
            var (on, strength) = SettingsOf(key.Actor, key.Which);
            if(!on || strength <= 0.001f || FarFromCamera(key.Actor)) continue;
            // (nothing in it any more: back to as set as it closes - not at once)
            h.Fit = inUse ? fits.Of(key, h.Open) : h.Fit + (1f - h.Fit) * (1 - MathF.Exp(-dt * 4f));
            var set = SmoothStep(Math.Clamp(h.Open, 0f, 1f)) * Math.Clamp(strength, 0f, 2f);
            try { PoseHole(key.Actor, key.Which, set * h.Fit, set * MathF.Min(h.Fit, HoleFits.MostGrown), Math.Clamp((h.Girth - 1.2f) / 0.8f, 0f, 1f)); }
            catch(Exception ex) { Log.Warning($"[hole] {ex}"); }
        }
        if(gone != null) foreach(var key in gone) states.Remove(key);
    }

    private unsafe void PoseHole(nint actor, int which, float amount, float grown, float thick) {
        if(amount < 0.002f) return;
        MeasuredBodies.Opened(actor);   // (its measured spot stays as it was closed)
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(actor);
        var hip = BoneIndex(body, pose, "j_kosi");
        if(hip < 0 || hip >= pose->ModelPose.Length) return;
        var rig = Skeletons.Of(pose);
        if(!rig.HolesLooked) (rig.HoleFit, rig.HolesLooked) = (FitOf(body, pose, hip), true);
        if(rig.HoleFit is not { } fit) return;
        var o = fit.Turn;
        var hipNow = pose->ModelPose[hip];
        var hipTurn = Quaternion.Normalize(new Quaternion(hipNow.Rotation.X, hipNow.Rotation.Y, hipNow.Rotation.Z, hipNow.Rotation.W));
        var hipScale = ToVector(hipNow.Scale);
        var parents = pose->Skeleton->ParentIndices;
        var count = Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length);
        foreach(var (name, bigMove, bigScale, smallMove, smallScale) in which == 0 ? PussyShape : ButtholeShape) {
            var i = BoneIndex(body, pose, name);
            if(i < 0 || i >= count || !PosedBones.PutBack(pose, i, out var s)) continue;
            // (the shape: part of the way round a usual one, all the way round a thick one - as much as it's open)
            var move = Vector3.Lerp(smallMove, bigMove, thick) * amount;
            var grow = 1f + (smallScale + (bigScale - smallScale) * thick - 1f) * grown;
            var local = new Vector3((float)(o[0, 0] * move.X + o[0, 1] * move.Y + o[0, 2] * move.Z), (float)(o[1, 0] * move.X + o[1, 1] * move.Y + o[1, 2] * move.Z),
                (float)(o[2, 0] * move.X + o[2, 1] * move.Y + o[2, 2] * move.Z)) * fit.Big;
            var by = Vector3.Transform(local * hipScale, hipTurn);
            // (licked meanwhile: her clit drawn along with the lick too, on top of its opening - ApplyClits leaves it be)
            if(which == 0 && name == "iv_kuritto") {
                if(clits.TryGetValue(actor, out var nudge) && nudge.Frame == renderFrame) by += nudge.By;
                clitPosed.Add(actor);
                MeasuredBodies.ClitMoved(actor);
            }
            var r = s;
            r.Translation.X += by.X; r.Translation.Y += by.Y; r.Translation.Z += by.Z;
            r.Scale.X *= grow; r.Scale.Y *= grow; r.Scale.Z *= grow;
            PosedBones.Write(pose, i, s, r);
            // (what hangs on it: carried and grown with it)
            for(var c = 0; c < count; c++) {
                if(c >= parents.Length || parents[c] != i || !PosedBones.PutBack(pose, c, out var cs)) continue;
                var at = ToVector(r.Translation) + (ToVector(cs.Translation) - ToVector(s.Translation)) * grow;
                var cr = cs;
                cr.Translation.X = at.X; cr.Translation.Y = at.Y; cr.Translation.Z = at.Z;
                cr.Scale.X *= grow; cr.Scale.Y *= grow; cr.Scale.Z *= grow;
                PosedBones.Write(pose, c, cs, cr);
            }
        }
    }

    // (licking: each one's clit drawn along with the lick - how far, model space, and the frame it's for: Oral.cs; and
    // whose was moved with her pussy's opening already this frame: PoseHole)
    private readonly Dictionary<nint, (Vector3 By, int Frame)> clits = ByAddress.Map<(Vector3 By, int Frame)>();
    private readonly HashSet<nint> clitPosed = ByAddress.Set();

    /// <summary>(From a lick) how far her clit is drawn this frame - world, metres. Part of the lick, whatever her
    /// pussy's opening is set to (that's for something in it).</summary>
    internal void LickClit(nint actor, Vector3 byWorld) {
        if(!Root(actor, out _, out var turn, out var scale) || !(MathF.Min(scale.X, MathF.Min(scale.Y, scale.Z)) > 1e-4f)) return;
        var by = Vector3.Transform(byWorld, Quaternion.Inverse(turn)) / scale;
        if(!float.IsFinite(by.X) || !float.IsFinite(by.Y) || !float.IsFinite(by.Z)) return;
        // (licked by two at once - one easing out as another comes in: the bigger)
        if(clits.TryGetValue(actor, out var had) && had.Frame == renderFrame && had.By.LengthSquared() >= by.LengthSquared()) return;
        ByAddress.MakeRoom(clits, 16, actor);
        clits[actor] = (by, renderFrame);
    }

    private readonly List<nint> clitGone = new();

    /// <summary>(Render, after the holes.) Each one being licked: her clit drawn along with the lick - what hangs on it
    /// carried with it.</summary>
    internal unsafe void ApplyClits() {
        if(clits.Count == 0) { clitPosed.Clear(); return; }
        clitGone.Clear();
        foreach(var (actor, nudge) in clits) {
            // (no lick on it this frame - stopped at once, not eased out: put back where it was, once - a paused pose
            // isn't redrawn by the game; her pussy's opening had it this frame: that put it back itself)
            var stale = nudge.Frame != renderFrame;
            if(!Presence.Has(actor)) { clitGone.Add(actor); continue; }   // (gone, or there's been another zone since: nothing to put back)
            if(stale) clitGone.Add(actor);
            if((!stale && FarFromCamera(actor)) || clitPosed.Contains(actor)) continue;
            try {
                var pose = Pose(actor, out _);
                if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) continue;
                var i = BoneIndex(HandBody(actor), pose, "iv_kuritto");
                var parents = pose->Skeleton->ParentIndices;
                var count = Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length);
                if(stale) {
                    if(i < 0 || i >= count) continue;
                    PosedBones.PutBack(pose, i, out _);
                    for(var c = 0; c < count; c++) if(c < parents.Length && parents[c] == i) PosedBones.PutBack(pose, c, out _);
                    continue;
                }
                if(i < 0 || i >= count || !PosedBones.PutBack(pose, i, out var s)) continue;
                MeasuredBodies.ClitMoved(actor);   // (its measured clit stays where it was before)
                var r = s;
                r.Translation.X += nudge.By.X; r.Translation.Y += nudge.By.Y; r.Translation.Z += nudge.By.Z;
                PosedBones.Write(pose, i, s, r);
                for(var c = 0; c < count; c++) {
                    if(c >= parents.Length || parents[c] != i || !PosedBones.PutBack(pose, c, out var cs)) continue;
                    var cr = cs;
                    cr.Translation.X += nudge.By.X; cr.Translation.Y += nudge.By.Y; cr.Translation.Z += nudge.By.Z;
                    PosedBones.Write(pose, c, cs, cr);
                }
            } catch(Exception ex) { Log.Warning($"[clit] {ex}"); }
        }
        foreach(var actor in clitGone) clits.Remove(actor);
        clitPosed.Clear();
    }

    /// <summary>The hip bone's directions as the shapes were made, against this skeleton's own (from where its
    /// children rest against it) - and how big it is.</summary>
    private static unsafe (M3 Turn, float Big)? FitOf(Body body, hkaPose* pose, int hip) {
        var parents = pose->Skeleton->ParentIndices;
        var reference = pose->Skeleton->ReferencePose;
        var fit = new List<(Vector3 Here, Vector3 There)>();
        foreach(var (name, there) in HoleMarks) {
            var i = BoneIndex(body, pose, name);
            if(i < 0 || i >= reference.Length || i >= parents.Length || parents[i] != hip) continue;
            var t = reference[i].Translation;
            fit.Add((new Vector3(t.X, t.Y, t.Z), there));
        }
        if(!MouthFit(fit, out var o, out var big, out _)) return null;
        return (o, big);
    }
}

internal sealed partial class Rig {
    // (the hip bone's directions as the shapes have them, against its own - and how big; none: it hasn't the bones)
    internal (FaceMath.M3 Turn, float Big)? HoleFit;
    internal bool HolesLooked;
}
