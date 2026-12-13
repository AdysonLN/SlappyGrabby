using System;
using System.Collections.Generic;
using System.Numerics;
using OralSet = (bool Bob, float BobSpeed, float BobFrom, float BobTo, bool Lick, float LickSpeed, float LickLength, bool Tongue, float LickVolume);

namespace GrabbySlappy;

// DPS into the mouth, the mouth's own part of it - as the one whose mouth it is has it set (their settings, sent to their
// pairs). On a penis (one showing): the head bobs back and forth along it by itself, between two depths - the bend
// (Dps.cs) and the mouth (MouthFace.cs) make the rest from how deep it goes: the sucks, gags, moans, the throat. No penis
// showing: the mouth goes to the pussy, leant in on her clit, and the head nods the lips up and down across it, tongue
// out - a wet sound now and then, moans from the one licked. Leant as a kiss is (KissLean), where a kiss is in the
// frame. On every screen, for everyone's mouth: the speeds and depths are synced - where each one is in its bob or lick isn't (each screen runs its own).
public sealed partial class Plugin {
    // ---- the settings: yours, a pair's as sent

    /// <summary>One's settings for it, each in range.</summary>
    private static OralSet OralSettingsOf(Settings c) =>
        OralClamped((c.OralBob, c.OralBobSpeed, c.OralBobFrom, c.OralBobTo, c.OralLick, c.OralLickSpeed, c.OralLickLength, c.OralTongue, c.OralLickVolume));

    private static OralSet OralClamped(OralSet o) {
        static float In(float v, float low, float high, float otherwise) => float.IsFinite(v) ? Math.Clamp(v, low, high) : otherwise;
        // (the depths: from 2% of it in to 95% - the deepest at least 2% past the shallowest)
        var from = In(o.BobFrom, 0.02f, 0.93f, 0.15f);
        return (o.Bob, In(o.BobSpeed, 10f, 120f, 40f), from, MathF.Max(In(o.BobTo, 0.02f, 0.95f, 0.6f), from + 0.02f),
            o.Lick, In(o.LickSpeed, 10f, 150f, 50f), In(o.LickLength, 0.01f, 0.1f, 0.04f), o.Tongue, In(o.LickVolume, 0f, 2f, 1f));
    }

    /// <summary>Whose settings move a mouth: yours for yours; a pair's as they sent them (an older version sends none:
    /// none of it for them); anyone else's (an NPC, your test copy, a GPose actor) as you have it.</summary>
    private OralSet OralSetOf(nint actor) {
        if(SelfActor() is { } me && me.Address == actor) return OralSettingsOf(config);
        if(RemoteFor(actor) is { } remote) return remote.Oral ?? default;
        return OralSettingsOf(config);
    }

    /// <summary>The mouth on this one is on a pussy, not a shaft: no shaft bones at all - or a woman with no penis drawn
    /// (the bones alone aren't one - IVCS has them always; not known yet: a pussy still). A man with the bones: a shaft,
    /// shown or not (dressed, it's hidden). Being measured again (a second or so after an outfit change): as last measured.</summary>
    private bool OralLickOf(nint from) {
        if(from == 0) return false;
        if(!DpsChain(from, out _)) return true;
        var shown = PenisShown(from);
        if(shown is { } now) { if(oralPenisWas.Count > 64) oralPenisWas.Clear(); oralPenisWas[from] = now; }
        else if(oralPenisWas.TryGetValue(from, out var was)) shown = was;
        return DrawnFemale(from) && shown != true;
    }

    // (each one's last measure, kept through a re-measure - a futa's shaft doesn't drop out of the mouth meanwhile; only
    // ever on the UI's side - UpdateOral, lining up, the wording - so a plain Dictionary)
    private readonly Dictionary<nint, bool> oralPenisWas = new();

    // ---- every frame (UI): who's bobbing, who's licking - and how, as the mouth's owner has it

    // (made on the UI's side, read by the bone update - never changed once made)
    internal (nint From, nint On, bool Lick, DpsHole MouthHole, OralSet Set)[] oralNow = Array.Empty<(nint, nint, bool, DpsHole, OralSet)>();
    // (every mouth on a pussy, licking or not: no shaft bent into it - IVCS has the bones always; Dps.cs)
    private (nint From, nint On)[] oralOnPussy = Array.Empty<(nint, nint)>();
    private bool oralLickingMe;

    /// <summary>Your mouth's on a pussy right now (the settings' lit dropdown) - whether it licks or not.</summary>
    internal bool LickingNow() => oralLickingMe;

    private void UpdateOral() {
        var self = SelfActor()?.Address ?? 0;
        List<(nint, nint, bool, DpsHole, OralSet)>? now = null;
        List<(nint, nint)>? onPussy = null;
        var licking = false;
        foreach(var (from, on, which, hole) in dpsNow) {
            if(which != 2 || from == 0 || on == 0 || from == on) continue;
            var lick = OralLickOf(from);
            if(lick) (onPussy ??= new()).Add((from, on));
            if(lick && on == self && self != 0) licking = true;
            var set = OralSetOf(on);
            if(lick ? !set.Lick : !set.Bob) continue;   // (that one's off)
            (now ??= new()).Add((from, on, lick, hole, set));
        }
        oralLickingMe = licking;
        if(now != null) oralNow = now.ToArray();
        else if(oralNow.Length > 0) oralNow = Array.Empty<(nint, nint, bool, DpsHole, OralSet)>();
        if(onPussy != null) oralOnPussy = onPussy.ToArray();
        else if(oralOnPussy.Length > 0) oralOnPussy = Array.Empty<(nint, nint)>();
    }

    /// <summary>(Render) this mouth is on her pussy, not a shaft: as last made on the UI's side.</summary>
    private bool OralOnPussy(nint from, nint on) {
        foreach(var p in oralOnPussy) if(p.From == from && p.On == on) return true;
        return false;
    }

    // ---- the bone update

    private sealed class OralRun {
        public float Phase;           // (where in its bob / lick it is, radians - this screen's own)
        public float Weight;          // (how far into it: eased in, and out once it's over)
        public bool Lick;
        public DpsHole MouthHole = null!;
        public OralSet Set;
        public int Frame;             // (the last frame it was going)
    }
    private readonly Dictionary<(nint From, nint On), OralRun> oralRuns = new();
    private readonly List<(nint From, nint On)> oralScratch = new();
    private readonly HashSet<nint> oralPosedOn = new();
    // (whose legs a bob or lick has - the frame, and how far into it: the hands, earlier in the frame, leave them to it - HandsLegs)
    private readonly Dictionary<nint, (int Frame, float W)> oralLegs = new();

    private const float OralEase = 0.4f;     // (s to ease in, and out)
    private const float OralLickEase = 1.0f; // (...a lick: its lean's a whole body's - on knees already down it's that alone that paces it, in and out)
    // (a lick's clit: drawn up her and down this much either way - for a lick this long, m of hers, at most so far - this far
    // behind the lips, radians; and pressed in at most so far, m of hers)
    private const float OralClitDragPerMetre = 0.075f, OralClitDragMost = 0.005f, OralClitLag = 0.5f, OralClitPress = 0.0015f;

    /// <summary>(Render, in the kiss's place - before the shafts are bent: they bend to where the mouth's gone.) Each
    /// mouth's bob or lick, leant to.</summary>
    private void ApplyOral() {
        var list = oralNow;
        if(list.Length == 0 && oralRuns.Count == 0) return;
        var dt = Math.Clamp(lastDt, 0f, 0.1f);
        // (the ones going: their latest - a new one, or one turned from a bob to a lick or back, starts from nothing)
        foreach(var o in list) {
            if(o.From == 0 || o.On == 0 || o.From == o.On) continue;
            if(!oralRuns.TryGetValue((o.From, o.On), out var run) || run.Lick != o.Lick) {
                if(oralRuns.Count > 32) oralRuns.Clear();
                oralRuns[(o.From, o.On)] = run = new OralRun();
            }
            run.Lick = o.Lick; run.MouthHole = o.MouthHole; run.Set = o.Set; run.Frame = renderFrame;
        }
        oralScratch.Clear();
        foreach(var key in oralRuns.Keys) oralScratch.Add(key);
        oralPosedOn.Clear();
        foreach(var key in oralScratch) {
            var run = oralRuns[key];
            var (from, on) = key;
            var going = run.Frame == renderFrame;
            if(!ObjectAlive(from) || !ObjectAlive(on)) { oralRuns.Remove(key); continue; }
            // (kissing: the kiss has the head; a Lalafell: none of it; one mouth, one at a time - the first)
            if(kissWeight.ContainsKey(on) || DrawnLalafell(on) || DrawnLalafell(from) || oralPosedOn.Contains(on)) {
                // (let go meanwhile: eased back in after, not snapped back at full - a lick from nothing again, its lean's
                // reach for her and all: it isn't posed meanwhile anyway)
                run.Weight = run.Lick ? 0f : MathF.Max(0f, run.Weight - dt / OralEase);
                if(!going) oralRuns.Remove(key);
                continue;
            }
            try {
                // where it is in it: on by as many a minute as set - the top of each lick (halfway round) passed, heard
                var speed = run.Lick ? run.Set.LickSpeed : run.Set.BobSpeed;
                var before = run.Phase / (2f * MathF.PI);
                var after = before + dt * Math.Clamp(speed, 1f, 200f) / 60f;
                var topped = MathF.Floor(after - 0.5f) > MathF.Floor(before - 0.5f);
                after -= MathF.Floor(after);
                run.Phase = float.IsFinite(after) ? after * 2f * MathF.PI : 0f;
                // where the mouth goes
                Vector3 goal, facing = Vector3.Zero;
                bool found, inReach = true;
                // (licking: the lips held on her clit - the head's nod moves them, a flick up her and back down each lick
                // (a sine: 0 the bottom, 1 the top), a quarter of the lick's length from end to end, centred on it; the
                // body rocks a little with it - KissLickLean)
                var nod = Vector3.Zero;
                var along = Vector3.Zero;
                var sway = 0f;
                if(run.Lick) {
                    var s = 0.5f - 0.5f * MathF.Cos(run.Phase);
                    found = OralLickGoal(from, run, out goal, out facing, out along);
                    nod = along * ((s - 0.5f) * 0.25f * run.Set.LickLength);
                    sway = (2f * s - 1f) * MathF.Min(KissLickSwayPerMetre * run.Set.LickLength, KissLickSwayMost);
                } else found = OralBobGoal(from, on, run, out goal, out inReach);
                // (eased in while it's going and in reach - out once it's over, or out of reach)
                var want = going && found && inReach;
                var fresh = run.Weight <= 0f;   // (eased in again from nothing - a lick's reach for her too: KissLean)
                run.Weight = Math.Clamp(run.Weight + (want ? 1f : -1f) * dt / (run.Lick ? OralLickEase : OralEase), 0f, 1f);
                if(run.Weight <= 0f && !going) { oralRuns.Remove(key); continue; }
                if(!found || run.Weight <= 0.001f) continue;
                var w = SmoothStep(run.Weight);
                oralPosedOn.Add(on);
                // (the legs: licking, always down to it as a kiss gets down - standing, she can't be licked without
                // kneeling; still down on the knees from a kiss: kept there and leant from, not knelt again on top of the
                // lean after)
                var legs = run.Lick || kissStances.ContainsKey(on);
                // (too far to lean to: nothing this frame - no tongue, no licks heard; eased in again from nothing once near)
                bool leant;
                try {
                    kissLegsLick = run.Lick;   // (a lick: the knees slid in, the body leant in the lick's shape - KissLickLean)
                    kissLegsAt = run.Lick ? goal : null;
                    kissLickNod = nod;
                    kissLickSway = sway;
                    kissLickFresh = run.Lick && fresh;
                    leant = KissLean(on, goal, facing, w, Vector2.Zero, 1f, legs);
                } finally { kissLegsLick = false; kissLegsAt = null; kissLickNod = Vector3.Zero; kissLickSway = 0f; kissLickFresh = false; }
                if(!leant) { run.Weight = 0f; continue; }
                if(legs) {
                    if(oralLegs.Count > 64) oralLegs.Clear();
                    oralLegs[on] = (renderFrame, w);
                }
                if(!run.Lick) continue;
                // the mouth: ajar, the tongue out the whole lick - waved down and up with each (MouthFace.cs)
                if(!mouthStates.TryGetValue(on, out var m)) {
                    if(mouthStates.Count > 16) mouthStates.Clear();
                    mouthStates[on] = m = new MouthState();
                }
                m.Want = 0.4f * w;   // (the lips about 2.4 cm apart, as a lick animation has them)
                m.Deep = 0f;
                m.Throat = 0f;
                m.Tongue = (run.Set.Tongue ? 1f : 0f) * w;
                m.TonguePhase = run.Phase;
                m.Pull = 0f;      // (nothing pulled out of it: no cheeks drawn in from a shaft before)
                m.Girth = 0f;     // (...nor its lips' ring left as wide as a thick one had it)
                m.LastIn = -1f;
                m.Seen = clock.Elapsed.TotalSeconds;
                // her clit: drawn a little up her and back down with each lick, a beat behind the lips, and pressed in a
                // little each time the tongue goes over it (HoleOpen.cs: ApplyClits)
                var lagged = run.Phase - OralClitLag;
                var drag = -MathF.Cos(lagged) * MathF.Min(OralClitDragPerMetre * run.Set.LickLength, OralClitDragMost);
                var press = MathF.Sin(lagged);
                ClitNote(from, (along * drag - SafeNormal(facing, Vector3.UnitZ) * (press * press * OralClitPress * along.Length())) * w);
                // (inside NaN: a lick - MouthFace.cs)
                if(topped && w > 0.5f) mouthStrokes.Enqueue((from, on, Math.Clamp(run.Set.LickSpeed / 100f, 0.2f, 1.5f), float.NaN));
            } catch(Exception ex) { Log.Warning($"[oral] {ex.Message}"); }
        }
    }

    /// <summary>Bobbing: where the lips go for the mouth to be as far down the shaft as the bob has it now - along the
    /// line from the shaft's base to the mouth. <paramref name="inReach"/>: the mouth near enough the shaft (as the bend
    /// has it).</summary>
    private unsafe bool OralBobGoal(nint from, nint on, OralRun run, out Vector3 goal, out bool inReach) {
        goal = default;
        inReach = false;
        // (how long it is: as the bend last measured it - not bent yet, not known)
        if(!dpsShaftMetres.TryGetValue(from, out var length) || !(length > 0.01f) || !float.IsFinite(length)) return false;
        var pose = Pose(from, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(from, out var rootAt, out var rootTurn, out var rootScale)) return false;
        // the shaft's base: as the game has it (not the last bend)
        if(!DpsChain(from, out var chain) || chain.Length == 0 || !PeekModel(pose, chain[0], out var bone)) return false;
        var model = ToVector(StartOf(HandBody(from), chain[0], bone).Translation);
        var baseAt = rootAt + Vector3.Transform(model * rootScale, rootTurn);
        // the mouth now: where the shaft goes in, and where a lean puts the lips
        if(!DpsHoleWorld(on, 2, run.MouthHole, out var entry, out var way) || !KissMouthWorld(on, out var lips)) return false;
        var toEntry = entry - baseAt;
        var far = toEntry.Length();
        if(!float.IsFinite(far)) return false;
        inReach = far <= 2.2f * length;   // (as far as the bend reaches)
        var along = far > 0.02f ? toEntry / far : SafeNormal(way, Vector3.UnitZ);
        // (as deep as it is now: between the two depths, eased at each end)
        var depth = length * (run.Set.BobFrom + (run.Set.BobTo - run.Set.BobFrom) * (0.5f - 0.5f * MathF.Cos(run.Phase)));
        var wanted = baseAt + along * (length - depth);
        goal = lips + (wanted - entry);
        return float.IsFinite(goal.X) && float.IsFinite(goal.Y) && float.IsFinite(goal.Z);
    }

    // (the skin over her pussy faces her front, tipped this far down her legs - degrees; as the clit rub's palm has it)
    private const float OralLickTilt = 24.8f;
    // (the lips off her skin, cm - the tongue out: close enough that its tip, 1 to 1.8 cm past the lips, touches and
    // presses in a little; without it: all but on her)
    private const float OralLickNear = 1f, OralLickNearBare = 0.4f;

    /// <summary>Licking: where the lips go - on her clit as it's drawn (in her hips' own frame, j_kosi, as fingering
    /// places the hand: where the clit rub's fingertip is), held off the skin about as far as the tongue reaches - the same
    /// all the lick long: the head's nod moves them (KissLickLean); which way the skin there faces (the lean's own shape
    /// turns the face - this only presses the lips in); and <paramref name="along"/>: up her body along the skin, toward
    /// her belly (world - a metre of hers).</summary>
    private unsafe bool OralLickGoal(nint from, OralRun run, out Vector3 goal, out Vector3 facing, out Vector3 along) {
        goal = facing = along = default;
        var pose = Pose(from, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(from, out var herAt, out var herTurn, out var herScale)) return false;
        var body = HandBody(from);
        if(!Read(pose, BoneIndex(body, pose, "j_kosi"), out var kosiAt, out var kosiTurn)) return false;
        // her race's size against the body the rub was posed on
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        var herUnit = KissUnit(body, pose, count);
        var raceScale = herUnit > 0 && FingerShapeUnit > 0 ? herUnit / FingerShapeUnit : 1f;
        // (her kosi frame - cm, hers: x down her legs, -y her front, z her left. The middle: the rub's fingertip, on her
        // middle line; the skin's way out; up her, across that)
        var tip = FingerRubbing.Tip;
        var middle = new Vector3(tip.X, tip.Y, 0f);
        const float tilt = OralLickTilt * MathF.PI / 180f;
        var outward = new Vector3(MathF.Sin(tilt), -MathF.Cos(tilt), 0f);
        var up = new Vector3(outward.Y, -outward.X, 0f);
        if(up.X > 0f) up = -up;
        var cm = middle + outward * (run.Set.Tongue ? OralLickNear : OralLickNearBare);
        var hers = kosiAt + Vector3.Transform(cm * (raceScale / 100f), kosiTurn);
        goal = herAt + Vector3.Transform(hers * herScale, herTurn);
        facing = Vector3.Transform(Vector3.Transform(outward, kosiTurn), herTurn);
        // (the lick's length goes by her height - not her race's, as fingering's nudge)
        along = Vector3.Transform(Vector3.Transform(up, kosiTurn) * herScale, herTurn);
        return float.IsFinite(goal.X) && float.IsFinite(goal.Y) && float.IsFinite(goal.Z) && float.IsFinite(facing.X) && facing.LengthSquared() > 1e-6f &&
            float.IsFinite(along.X) && float.IsFinite(along.Y) && float.IsFinite(along.Z);
    }
}
