using System;
using System.Collections.Generic;
using System.Numerics;
using OralSet = (bool Bob, float BobSpeed, float BobFrom, float BobTo, bool Lick, float LickSpeed, float LickLength, bool Tongue, float LickVolume);

namespace GrabbySlappy;

// The sequence makes a fresh group each time. Keep it with its pace until the bone update has finished with both.
internal sealed class OralPace(List<nint> group, float pace) {
    internal float? For(nint from, nint on) => group.Contains(from) || group.Contains(on) ? pace : null;
}

// What HeadWatch needs at the start and end of the bone update.
internal readonly record struct OralTrace(nint From, nint On, int Frame, float Weight, float Phase, bool Lick, bool Rim, bool Kneel,
    float Pace, float Come, bool Found, bool InReach, bool Leant, string Note, Vector3 Goal, Vector3 Base, Vector3 Entry, float DepthFix, float Settled);

// DPS into the mouth, the mouth's own part of it - as the one whose mouth it is has it set (their settings, sent to their
// pairs). On a penis (one showing): the head bobs back and forth along it by itself, between two depths - the bend
// (Dps.cs) and the mouth (MouthFace.cs) make the rest from how deep it goes: the sucks, gags, moans, the throat. No penis
// showing: the mouth goes to the pussy, leant in on her clit, and the head nods the lips up and down across it, tongue
// out - a wet sound now and then, moans from the one licked. Leant as a kiss is (Leaning), where a kiss is in the
// frame. On every screen, for everyone's mouth: the speeds and depths are synced - where each one is in its bob or lick isn't (each screen runs its own).
internal sealed class Oral(Scene scene, ActorSettings actorSettings, Kissing kissing, Crouching crouching, Leaning leaning,
    HoleSpots holeSpots, OpenMouths openMouths, OpenHoles openHoles, Perf perf, Vector3 rubbingTip, float fingerShapeUnit,
    Func<nint, RemotePlayer?> remoteFor, Func<Settings, OralSet> oralMine, Func<nint, bool> shaftComingInside) {
    // These ask the mouth about its legs, its partner or its settings in turn.
    internal readonly record struct Posing(OralPace? Sequence, Stances Stances, DpsBender Bender, MouthSounds Sounds);

    // ---- the settings: yours, a pair's as sent

    /// <summary>One's settings for it, each in range.</summary>
    internal static OralSet SettingsOf(Settings c) =>
        Clamped((c.OralBob, c.OralBobSpeed, c.OralBobFrom, c.OralBobTo, c.OralLick, c.OralLickSpeed, c.OralLickLength, c.OralTongue, c.OralLickVolume));

    internal static OralSet Clamped(OralSet o) {
        static float In(float v, float low, float high, float otherwise) => float.IsFinite(v) ? Math.Clamp(v, low, high) : otherwise;
        // (the depths: from 2% of it in to 95% - the deepest at least 2% past the shallowest)
        var from = In(o.BobFrom, 0.02f, 0.93f, 0.15f);
        return (o.Bob, In(o.BobSpeed, 10f, 120f, 40f), from, MathF.Max(In(o.BobTo, 0.02f, 0.95f, 0.6f), from + 0.02f),
            o.Lick, In(o.LickSpeed, 10f, 150f, 50f), In(o.LickLength, 0.01f, 0.1f, 0.04f), o.Tongue, In(o.LickVolume, 0f, 2f, 1f));
    }

    /// <summary>Whose settings move a mouth: yours for yours; a GPose actor with settings of its own, those (yours there
    /// too, if you gave yourself some); a pair's as they sent them (an older version sends none: none of it for them);
    /// anyone else's (an NPC, your test copy, a GPose actor with none) as you have it.</summary>
    internal OralSet SetOf(nint actor) {
        if(!actorSettings.Mine(actor)) {
            if(actorSettings.StyleOf(actor)?.Mouth.Oral is { } theirs) return theirs;
            if(actorSettings.SentNone(actor)) return default;
        }
        // (yours: the speeds as changed while it goes - the DPS window's rows, DpsRates.cs)
        return oralMine(actorSettings.Of(actor));
    }

    /// <summary>How much further off the skin (cm; under 0: closer in) this one's licking mouth keeps - on a pussy, or a
    /// rimjob: whose settings as SetOf.</summary>
    private float LickGapOf(nint actor, bool rim) {
        if(!actorSettings.Mine(actor)) {
            if(actorSettings.StyleOf(actor)?.Mouth.LickGap is { } theirs) return rim ? theirs.Rim : theirs.Pussy;
            if(actorSettings.SentNone(actor) || remoteFor(actor) != null) return 0f;
        }
        var set = actorSettings.Of(actor);
        var gap = rim ? set.OralRimGap : set.OralLickGap;
        return float.IsFinite(gap) ? Math.Clamp(gap, -20f, 20f) : 0f;
    }

    /// <summary>The mouth on this one is on a pussy, not a shaft: no shaft bones at all - or a woman with no penis drawn
    /// (the bones alone aren't one - IVCS has them always; not known yet: a pussy still). A man with the bones: a shaft,
    /// shown or not (dressed, it's hidden). Being measured again (a second or so after an outfit change): as last measured.</summary>
    internal bool LickOf(nint from) {
        if(from == 0) return false;
        if(!DpsChain(from, out _)) return true;
        var shown = PenisShown(from);
        if(shown is { } now) { ByAddress.MakeRoom(oralPenisWas, 64, from); oralPenisWas[from] = now; }
        else if(oralPenisWas.TryGetValue(from, out var was)) shown = was;
        return DrawnFemale(from) && shown != true;
    }

    // (each one's last measure, kept through a re-measure - a futa's shaft doesn't drop out of the mouth meanwhile; only
    // ever on the UI's side - UpdateOral, lining up, the wording - so a plain Dictionary)
    private readonly Dictionary<nint, bool> oralPenisWas = ByAddress.Map<bool>();
    internal void ForgetMeasured() => oralPenisWas.Clear();

    // ---- every frame (UI): who's bobbing, who's licking - and how, as the mouth's owner has it

    // (the mouths licking a butthole - made on the UI's side, read by the bone update)
    private (nint From, nint On)[] oralRims = Array.Empty<(nint, nint)>();

    // (every mouth on a pussy, licking or not: no shaft bent into it - IVCS has the bones always; Dps.cs)
    private (nint From, nint On)[] oralOnPussy = Array.Empty<(nint, nint)>();
    private bool oralLickingMe;

    /// <summary>Your mouth's on a pussy right now (the settings' lit dropdown) - whether it licks or not.</summary>
    internal bool LickingNow() => oralLickingMe;

    internal void UpdateOral(nint self) {
        List<OralLink>? now = null;
        List<(nint, nint)>? onPussy = null;
        var licking = false;
        List<(nint, nint)>? rims = null;
        foreach(var (from, on, which, hole) in scene.Dps) {
            if(which != 2 || from == 0 || on == 0 || from == on) continue;
            // (a rimjob: the butthole licked - whatever they have in front; as it was started)
            var rim = scene.Dps.Anal(from, on, 2);
            var lick = rim || LickOf(from);
            if(rim) (rims ??= new()).Add((from, on));
            if(lick) (onPussy ??= new()).Add((from, on));
            if(lick && on == self && self != 0) licking = true;
            var set = SetOf(on);
            if(lick ? !set.Lick : !set.Bob) continue;   // (that one's off)
            (now ??= new()).Add(new(from, on, lick, hole, set));
        }
        oralLickingMe = licking;
        scene.Publish(Mouths.Of(scene.Mouths, now));
        if(rims != null) oralRims = rims.ToArray();
        else if(oralRims.Length > 0) oralRims = Array.Empty<(nint, nint)>();
        if(onPussy != null) oralOnPussy = onPussy.ToArray();
        else if(oralOnPussy.Length > 0) oralOnPussy = Array.Empty<(nint, nint)>();
    }

    /// <summary>(Render) this mouth is on her pussy, not a shaft: as last made on the UI's side.</summary>
    internal bool OnPussy(nint from, nint on) {
        foreach(var p in oralOnPussy) if(p.From == from && p.On == on) return true;
        return false;
    }

    // ---- the bone update

    private sealed class OralRun {
        public float Phase;           // (where in its bob / lick it is, radians - this screen's own)
        public float Weight;          // (how far into it: eased in, and out once it's over)
        public bool Lick, Rim;
        public float Gap;             // (a lick: the mouth this much further off the skin, cm - the one licking's own setting)
        public DpsHole MouthHole = null!;
        public OralSet Set;
        public int Frame;             // (the last frame it was going)
        public bool Kneel;            // (a bob that got the one bobbing down on their knees to it - OralBobGoal: the whole bob long)
        // (a bob: where the mouth's meant to be now on the line, and which way the line goes (world); how far the lean's
        // middle is moved along the line to put right what the lean leaves it off by, m; how long it's been all the way
        // in, s; and how crouched and whether sat that was learnt for)
        public Vector3 Wanted, Along;
        public float DepthFix, Settled, FixLevel;
        public bool FixSat;
        // (debug logging on - HeadWatch.cs: this frame's goal found, in reach, leant to; the goal, the shaft's base and the
        // mouth spot it was worked out from (world); or why it was let be)
        public float Pace = 1f;       // (a bob: how much faster than set - the climax's sequence building up, eased)
        public float Come;            // (a bob: how far it's gone down to its deepest and held there - the shaft's owner coming in it, 0..1)
        public bool Found, InReach, Leant;
        public Vector3 Goal, Base, Entry;
        public string Note = string.Empty;
    }
    private readonly Dictionary<(nint From, nint On), OralRun> oralRuns = new();
    private readonly List<(nint From, nint On)> oralScratch = new();
    private readonly HashSet<nint> oralPosedOn = new();
    // (whose legs a bob or lick has - the frame, and how far into it: the hands, earlier in the frame, leave them to it - HandsLegs)
    private readonly Dictionary<nint, (int Frame, float W)> oralLegs = new();
    internal float? LegWeight(nint who, int since) => oralLegs.TryGetValue(who, out var legs) && legs.Frame >= since ? legs.W : null;

    internal bool PosedOn(nint who) => oralPosedOn.Contains(who);

    internal bool Any => oralRuns.Count > 0;

    // The phone and the head's turn wait through the easing out too.
    internal bool By(nint who) {
        foreach(var key in oralRuns.Keys) if(key.On == who) return true;
        return false;
    }

    internal bool Involves(nint who) {
        foreach(var key in oralRuns.Keys) if(key.From == who || key.On == who) return true;
        return false;
    }

    internal void Traces(List<OralTrace> traces) {
        traces.Clear();
        foreach(var (key, run) in oralRuns)
            traces.Add(new(key.From, key.On, run.Frame, run.Weight, run.Phase, run.Lick, run.Rim, run.Kneel, run.Pace, run.Come,
                run.Found, run.InReach, run.Leant, run.Note, run.Goal, run.Base, run.Entry, run.DepthFix, run.Settled));
    }

    internal IEnumerable<(nint From, nint On)> Pairs => oralRuns.Keys;

    internal void HandOverLegs(nint from, nint to) {
        if(oralLegs.Remove(from, out var legs)) oralLegs[to] = legs;
    }

    internal void HandOverRun((nint From, nint On) from, (nint From, nint On) to) {
        if(oralRuns.Remove(from, out var run) && !oralRuns.ContainsKey(to)) { run.Frame = renderFrame; oralRuns[to] = run; }
    }

    // (logging on: why a bob doesn't start - once a second at most)
    private string oralBobMiss = "";
    private const float KissLickSwayPerMetre = 37.5f, KissLickSwayMost = 2f;   // (how far a lick rocks the body, degrees: as long as it is - 1.5 for 4 cm, at most 2)
    private DateTime oralBobLogged;
    private void OralBobLog(string why) {
        if(!LoggingOn || (DateTime.UtcNow - oralBobLogged).TotalSeconds < 1) return;
        oralBobLogged = DateTime.UtcNow;
        Log.Trace("oral", $"bob not leant: {new OurText(why)}");
    }

    // (the shaft's owner coming in the mouth: down to the bob's deepest in this long (s), back up to bobbing in this long after)
    private const float OralComeDown = 0.4f, OralComeUp = 0.8f;
    // (how much of the climax's sequence's speeding up a bob takes: half - up to about 1.4 times as fast)
    private const float OralSeqShare = 0.5f;

    // (a bob starting with the mouth further off the shaft's base than this many of its lengths, and this far above it (m,
    // of their size): knelt down to it - stood no further off it than this (m, along the floor, of their size))
    private const float OralBobKneelFar = 1.5f, OralBobKneelAbove = 0.3f;
    internal const float KneelReach = 0.8f;
    // (a bob's depth put right: from this long after it's all the way in, s; at this pace (s to make up most of it); at most
    // this far either way, m)
    private const float OralBobFixAfter = 0.5f, OralBobFixTime = 2f, OralBobFixMost = 0.03f;

    /// <summary>A mouth that bobs, down by hand (the crouch key, yours or a pair's): crouched now, before the bob measures
    /// it against the shaft - not at standing height, out of reach, with the crouch laid only after (CrouchFrame.AfterKisses).</summary>
    private void OralCrouchFirst(nint on) => crouching.Down(on);

    /// <summary>The one with the shaft (or the one licked), down by hand: crouched now, before the mouth's goal is measured
    /// from their body - not from where they'd be standing up. Once a frame (not again after, CrouchFrame.AfterKisses).</summary>
    private void OralCrouchOwner(nint from, Stances stances) {
        // (still down on their knees from their own mouth's reach - a bob, a lick, a kiss: their legs put there now too)
        // (...their own mouth still going on someone: that has their legs - before this, or after: not both)
        var busy = false;
        foreach(var (key, run) in oralRuns) if(key.On == from && run.Frame == renderFrame) { busy = true; break; }
        if(!busy) stances.KissStanceHoldOne(from);
        crouching.DownOnce(from);
    }

    private const float OralEase = 0.4f;     // (s to ease in, and out)
    private const float OralLickEase = 1.0f; // (...a lick: its lean's a whole body's - on knees already down it's that alone that paces it, in and out)
    // (a lick's clit: drawn up her and down this much either way - for a lick this long, m of hers, at most so far - this far
    // behind the lips, radians; and pressed in at most so far, m of hers)
    private const float OralClitDragPerMetre = 0.075f, OralClitDragMost = 0.005f, OralClitLag = 0.5f, OralClitPress = 0.0015f;

    /// <summary>(Render, in the kiss's place - before the shafts are bent: they bend to where the mouth's gone.) Each
    /// mouth's bob or lick, leant to.</summary>
    internal void Apply(Posing posing) {
        var list = scene.Mouths;
        if(list.Count == 0 && oralRuns.Count == 0) return;
        var dt = Math.Clamp(lastDt, 0f, 0.1f);
        // (the ones going: their latest - a new one, or one turned from a bob to a lick or back, starts from nothing)
        foreach(var o in list) {
            if(o.From == 0 || o.On == 0 || o.From == o.On) continue;
            if(!oralRuns.TryGetValue((o.From, o.On), out var run) || run.Lick != o.Lick) {
                ByAddress.MakeRoom(oralRuns, 32, (o.From, o.On));
                oralRuns[(o.From, o.On)] = run = new OralRun();
            }
            run.Lick = o.Lick; run.MouthHole = o.MouthHole; run.Set = o.Set; run.Frame = renderFrame;
            var rim = false;
            foreach(var r in oralRims) if(r.From == o.From && r.On == o.On) { rim = true; break; }
            if(run.Rim != rim) { run.Rim = rim; run.Weight = 0f; }
            run.Gap = LickGapOf(o.On, rim);
        }
        oralScratch.Clear();
        foreach(var key in oralRuns.Keys) oralScratch.Add(key);
        // (one whose mouth is on someone while another's is on them: their own first - knelt to it before they're measured)
        if(oralScratch.Count > 1) {
            var owners = new HashSet<nint>();
            foreach(var key in oralScratch) owners.Add(key.From);
            oralScratch.Sort((a, b) => (owners.Contains(b.On) ? 1 : 0) - (owners.Contains(a.On) ? 1 : 0));
        }
        oralPosedOn.Clear();
        foreach(var key in oralScratch) {
            var run = oralRuns[key];
            var (from, on) = key;
            var going = run.Frame == renderFrame;
            if(!ObjectAlive(from) || !ObjectAlive(on)) { oralRuns.Remove(key); continue; }
            // (both far off or off the screen: not posed - picked up from nothing when they're seen again)
            if(BothUnseen(from, on)) { run.Weight = 0f; if(!going) oralRuns.Remove(key); continue; }
            // (kissing: the kiss has the head; a Lalafell: none of it; one mouth, one at a time - the first)
            run.Note = string.Empty;
            var inKiss = kissing.InPose(on);
            if(inKiss || DrawnLalafell(on) || DrawnLalafell(from) || oralPosedOn.Contains(on)) {
                run.Note = inKiss ? "(let be: kissing)" : oralPosedOn.Contains(on) ? "(let be: the mouth's on another this frame)" : "(let be)";
                // (let go meanwhile: eased back in after, not snapped back at full - a lick from nothing again, its lean's
                // reach for her and all: it isn't posed meanwhile anyway)
                run.Weight = run.Lick ? 0f : MathF.Max(0f, run.Weight - dt / (run.Kneel ? OralLickEase : OralEase));
                if(!going) oralRuns.Remove(key);
                continue;
            }
            try {
                PoseOral(key, run, going, dt, posing);
            } catch(Exception ex) { Log.Warning($"[oral] {ex}"); }
        }
    }

    private bool AdvanceOral(nint from, nint on, OralRun run, float dt, OralPace? sequence) {
        // where it is in it: on by as many a minute as set - the top of each lick (halfway round) passed, heard
        var speed = run.Lick ? run.Set.LickSpeed : run.Set.BobSpeed;
        // (a bob in the climax's sequence: a little faster as it builds up to coming - some of the speeding up the
        // rest of it does - and a little slower resting after)
        if(!run.Lick) {
            var wanted = sequence?.For(from, on) is { } pace ? 1f + (pace - 1f) * OralSeqShare : 1f;
            run.Pace += (wanted - run.Pace) * MathF.Min(1f, dt / 0.3f);
            if(float.IsFinite(run.Pace)) speed *= run.Pace; else run.Pace = 1f;
        }
        // (a bob: the shaft's owner coming in the mouth - down to as deep as it's set to go, and held there while
        // it lasts, the bob stopped; back to bobbing after)
        if(!run.Lick) run.Come = Math.Clamp(run.Come + (shaftComingInside(from) ? dt / OralComeDown : -dt / OralComeUp), 0f, 1f);
        var held = run.Lick ? 0f : SmoothStep(run.Come);
        var before = run.Phase / (2f * MathF.PI);
        var after = before + dt * Math.Clamp(speed, 1f, 200f) / 60f * (1f - held);
        var topped = MathF.Floor(after - 0.5f) > MathF.Floor(before - 0.5f);
        after -= MathF.Floor(after);
        run.Phase = float.IsFinite(after) ? after * 2f * MathF.PI : 0f;
        return topped;
    }

    private void PoseOral((nint From, nint On) key, OralRun run, bool going, float dt, Posing posing) {
        var (from, on) = key;
        var topped = AdvanceOral(from, on, run, dt, posing.Sequence);
        // where the mouth goes
        Vector3 goal, facing = Vector3.Zero;
        bool found, inReach = true;
        // (licking: the lips held on her clit - the head's nod moves them, a flick up her and back down each lick
        // (a sine: 0 the bottom, 1 the top), a quarter of the lick's length from end to end, centred on it; the
        // body rocks a little with it - Leaning.LickLean)
        var nod = Vector3.Zero;
        var along = Vector3.Zero;
        var legsAt = Vector3.Zero;
        var stroke = Vector3.Zero;
        var sway = 0f;
        var fresh = run.Weight <= 0f;   // (eased in again from nothing - a lick's reach for her too: Leaning)
        OralCrouchOwner(from, posing.Stances);
        if(run.Lick) {
            var s = 0.5f - 0.5f * MathF.Cos(run.Phase);
            found = run.Rim ? OralRimGoal(from, run, out goal, out facing, out along) : OralLickGoal(from, run, out goal, out facing, out along);
            nod = along * ((s - 0.5f) * 0.25f * run.Set.LickLength);
            sway = (2f * s - 1f) * MathF.Min(KissLickSwayPerMetre * run.Set.LickLength, KissLickSwayMost);
        } else {
            if(fresh) { run.DepthFix = 0f; run.Settled = 0f; }
            OralCrouchFirst(on);
            found = OralBobGoal(from, on, run, fresh, posing.Bender, out goal, out inReach, out legsAt, out stroke, out facing);
        }
        // (eased in while it's going and in reach - out once it's over, or out of reach)
        var want = going && found && inReach;
        run.Found = found; run.InReach = inReach; run.Goal = goal; run.Leant = false;
        if(!run.Lick && going && !(found && inReach)) OralBobLog(oralBobMiss);
        run.Weight = Math.Clamp(run.Weight + (want ? 1f : -1f) * dt / (run.Lick || run.Kneel ? OralLickEase : OralEase), 0f, 1f);
        if(run.Weight <= 0f && !going) { oralRuns.Remove(key); return; }
        if(!found || run.Weight <= 0.001f) return;
        var w = SmoothStep(run.Weight);
        oralPosedOn.Add(on);
        // (the legs: licking, always down to it as a kiss gets down - standing, she can't be licked without
        // kneeling; still down on the knees from a kiss: kept there and leant from, not knelt again on top of the
        // lean after)
        // (a bob knelt down to it: likewise - the legs set for the middle of the bob, not bobbing along with it)
        var legs = run.Lick || run.Kneel || scene.Stances.Has(on);
        // (too far to lean to: nothing this frame - no tongue, no licks heard; eased in again from nothing once near)
        // (a lick: the knees slid in, the body leant in the lick's shape; a bob: leant to its middle, the face down the shaft -
        // the body rocked for the stroke, the head not nodded)
        var leant = leaning.To(on, new(goal, facing, w, Legs: legs, Lick: run.Lick, LegsAt: run.Lick ? goal : run.Kneel ? legsAt : null, Paced: run.Lick || run.Kneel,
            Stroke: stroke, Nod: nod, Sway: sway, Fresh: run.Lick && fresh));
        run.Leant = leant;
        if(!leant) {
            if(!run.Lick && LoggingOn) OralBobLog($"the lean failed: {leaning.Miss}");
            run.Weight = 0f;
            return;
        }
        if(legs) {
            ByAddress.MakeRoom(oralLegs, 64, on);
            oralLegs[on] = (renderFrame, w);
        }
        if(!run.Lick) OralBobDepth(on, run, dt);
        else FinishOralLick(from, on, run, w, along, facing, topped, posing.Sounds);
    }

    private void OralBobDepth(nint on, OralRun run, float dt) {
        // (a bob: as deep as it's meant to be - the lean to its middle, the face turned down the shaft, leaves
        // the mouth a centimetre or so off it along the line: measured once it's been all the way in a moment,
        // and the middle moved along the line a little each frame to put it right - slowly: the stroke's own
        // wobble about the line evens out)
        // (measured where the shaft's bend will find it - not while the knees are still on the way down, and
        // from nothing again once crouched or sat otherwise: what was put right was for the body as it was)
        var level = crouching.Level(on);
        var sat = Seated(on);
        if(MathF.Abs(level - run.FixLevel) > 0.01f || sat != run.FixSat) { run.DepthFix = 0f; run.Settled = 0f; run.FixLevel = level; run.FixSat = sat; }
        var landed = scene.Stances.Of(on) is not { } stance || !stance.To.Kneel || stance.KneelShown * SmoothStep(Math.Clamp(stance.W, 0f, 1f)) >= 0.99f;
        run.Settled = run.Weight >= 1f && landed ? run.Settled + dt : 0f;
        if(run.Settled > OralBobFixAfter && holeSpots.World(on, 2, run.MouthHole, out var entryNow, out _)) {
            var off = Vector3.Dot(entryNow - run.Wanted, run.Along);
            if(float.IsFinite(off)) run.DepthFix = Math.Clamp(run.DepthFix - off * MathF.Min(1f, dt / OralBobFixTime), -OralBobFixMost, OralBobFixMost);
        }
    }

    private void FinishOralLick(nint from, nint on, OralRun run, float w, Vector3 along, Vector3 facing, bool topped, MouthSounds mouthSounds) {
        // the mouth: ajar, the tongue out the whole lick - waved down and up with each (MouthFace.cs)
        openMouths.Lick(on, w, run.Set.Tongue, run.Phase);
        // her clit: drawn a little up her and back down with each lick, a beat behind the lips, and pressed in a
        // little each time the tongue goes over it (HoleOpen.cs: ApplyClits)
        var lagged = run.Phase - OralClitLag;
        var drag = -MathF.Cos(lagged) * MathF.Min(OralClitDragPerMetre * run.Set.LickLength, OralClitDragMost);
        var press = MathF.Sin(lagged);
        if(!run.Rim)   // (a rimjob: the mouth's behind - her clit's left alone)
            openHoles.LickClit(from, (along * drag - SafeNormal(facing, Vector3.UnitZ) * (press * press * OralClitPress * along.Length())) * w);
        if(topped && w > 0.5f) mouthSounds.Lick(from, on, Math.Clamp(run.Set.LickSpeed / 100f, 0.2f, 1.5f));
    }

    /// <summary>Bobbing: where the lips go for the mouth to be halfway down the shaft between the bob's two depths - along
    /// the line from the shaft's base to the mouth; <paramref name="stroke"/>: how far off that the bob has them now (the
    /// body rocks for it, the head isn't nodded - Leaning.BobRock); <paramref name="facing"/>: back up that line, for the face to
    /// look down it. <paramref name="inReach"/>: the mouth near enough the shaft (as the bend has it).</summary>
    private unsafe bool OralBobGoal(nint from, nint on, OralRun run, bool fresh, DpsBender dpsBender, out Vector3 goal, out bool inReach, out Vector3 legsAt, out Vector3 stroke, out Vector3 facing) {
        goal = legsAt = stroke = facing = default;
        inReach = false;
        using var timing = perf.Time("oral: bob goal");
        // (how long it is: as the bend last measured it - not bent yet, not known)
        if(!dpsBender.Metres(from, out var length) || !(length > 0.01f) || !float.IsFinite(length)) { oralBobMiss = "the shaft not measured yet"; return false; }
        var pose = Pose(from, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(from, out var rootAt, out var rootTurn, out var rootScale)) { oralBobMiss = "the shaft's owner not posed"; return false; }
        // the shaft's base: as the game has it (not the last bend)
        if(!DpsChain(from, out var chain) || chain.Length == 0 || !PeekModel(pose, chain[0], out var bone)) { oralBobMiss = "no shaft base"; return false; }
        var model = ToVector(dpsBender.StartOf(HandBody(from), chain[0], bone).Translation);
        var baseAt = rootAt + Vector3.Transform(model * rootScale, rootTurn);
        // the mouth now: where the shaft goes in, and where a lean puts the lips
        if(!holeSpots.World(on, 2, run.MouthHole, out var entry, out var way)) { oralBobMiss = "no mouth spot"; return false; }
        if(!leaning.Mouth(on, out var lips)) { oralBobMiss = "no lips"; return false; }
        run.Base = baseAt; run.Entry = entry;
        var toEntry = entry - baseAt;
        var far = toEntry.Length();
        if(!float.IsFinite(far)) { oralBobMiss = "the mouth spot not finite"; return false; }
        if(!Root(on, out var themAt, out _, out var themScale)) { oralBobMiss = "the mouth's owner not posed"; return false; }
        // (a bob starting with the mouth stood up a long way off it - on their feet, the mouth well above it: not down low
        // already (an animation, the crouch key), not sat: down on the knees to it, kept the whole bob. Only to someone
        // stood up - lying down, it'd be beside them. Any of that changes meanwhile: eased out, and started again as it is)
        var free = crouching.Level(on) <= 0.001f && !Seated(on) && leaning.Mouth(from, out var theirMouth) && theirMouth.Y - baseAt.Y > 0.35f * rootScale.Y;
        if(fresh) run.Kneel = free && far > OralBobKneelFar * length && lips.Y - baseAt.Y > OralBobKneelAbove * themScale.Y;
        Vector3 along;
        if(run.Kneel) {
            // knelt down to it: the mouth level with its base, toward the one knelt - by where they stand, not where their
            // mouth is on the way down. How far it goes: as far as the knees and the lean take it (Leaning) - stood
            // further off than that, not at all
            var toThem = themAt - baseAt;
            toThem.Y = 0f;
            var off = toThem.Length();
            inReach = free && off <= KneelReach * themScale.Y;
            if(!inReach) oralBobMiss = !free ? "knelt to it no longer (crouched, sat, or they're lying down)" : LoggingOn ? $"too far off to kneel to: {off * 100f:0} cm, {KneelReach * themScale.Y * 100f:0} at most" : "too far off to kneel to";
            var ahead = Vector3.Transform(Vector3.UnitZ, rootTurn);
            ahead.Y = 0f;
            along = off > 0.05f ? toThem / off : SafeNormal(ahead, Vector3.UnitZ);
        } else {
            inReach = far <= 2.2f * length;   // (as far as the bend reaches)
            if(!inReach) oralBobMiss = LoggingOn ? $"out of reach: the mouth {far * 100f:0} cm from the shaft's base, {2.2f * length * 100f:0} at most" : "out of reach";
            along = far > 0.02f ? toEntry / far : SafeNormal(way, Vector3.UnitZ);
        }
        // (the middle of it: halfway between the two depths - the lean's, and the knees' when knelt for it. As deep as it
        // is now: between the two, eased at each end - the stroke, off that middle)
        var middle = length * 0.5f * (run.Set.BobFrom + run.Set.BobTo);
        var down = 0.5f - 0.5f * MathF.Cos(run.Phase);
        down += (1f - down) * SmoothStep(run.Come);   // (the shaft's owner coming: all the way down the bob, held)
        var depth = length * (run.Set.BobFrom + (run.Set.BobTo - run.Set.BobFrom) * down);
        goal = lips + (baseAt + along * (length - middle) - entry);
        stroke = -along * (depth - middle);
        facing = along;
        if(run.Kneel) legsAt = goal;   // (the knees: for the middle as worked out - not moved with what the lean's put right by)
        // (...where it's meant to be now, to measure the lean against after - and the middle moved by what that's found)
        run.Wanted = baseAt + along * (length - depth);
        run.Along = along;
        goal += along * run.DepthFix;
        if(!float.IsFinite(goal.X) || !float.IsFinite(goal.Y) || !float.IsFinite(goal.Z) || !float.IsFinite(stroke.X) || !float.IsFinite(stroke.Y) || !float.IsFinite(stroke.Z)) {
            oralBobMiss = "the goal not finite";
            return false;
        }
        return true;
    }

    // (the skin over her pussy faces her front, tipped this far down her legs - degrees; as the clit rub's palm has it)
    private const float OralLickTilt = 24.8f;
    // (the lips off her skin, cm - the tongue out: close enough that its tip, 1 to 1.8 cm past the lips, touches and
    // presses in a little; without it: all but on her)
    private const float OralLickNear = 1f, OralLickNearBare = 0.4f;

    /// <summary>Licking: where the lips go - on her clit as it's drawn (in her hips' own frame, j_kosi, as fingering
    /// places the hand: where the clit rub's fingertip is), held off the skin about as far as the tongue reaches - the same
    /// all the lick long: the head's nod moves them (Leaning.LickLean); which way the skin there faces (the lean's own shape
    /// turns the face - this only presses the lips in); and <paramref name="along"/>: up her body along the skin, toward
    /// her belly (world - a metre of hers).</summary>
    private unsafe bool OralLickGoal(nint from, OralRun run, out Vector3 goal, out Vector3 facing, out Vector3 along) {
        goal = facing = along = default;
        using var timing = perf.Time("oral: lick goal");
        var pose = Pose(from, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(from, out var herAt, out var herTurn, out var herScale)) return false;
        var body = HandBody(from);
        if(!Read(pose, BoneIndex(body, pose, "j_kosi"), out var kosiAt, out var kosiTurn)) return false;
        // her race's size against the body the rub was posed on
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        var herUnit = KissUnit(body, pose, count);
        var raceScale = herUnit > 0 && fingerShapeUnit > 0 ? herUnit / fingerShapeUnit : 1f;
        // (her kosi frame - cm, hers: x down her legs, -y her front, z her left. The middle: the rub's fingertip, on her
        // middle line; the skin's way out; up her, across that)
        var tip = rubbingTip;
        var middle = new Vector3(tip.X, tip.Y, 0f);
        const float tilt = OralLickTilt * MathF.PI / 180f;
        var outward = new Vector3(MathF.Sin(tilt), -MathF.Cos(tilt), 0f);
        var up = new Vector3(outward.Y, -outward.X, 0f);
        if(up.X > 0f) up = -up;
        var off = outward * ((run.Set.Tongue ? OralLickNear : OralLickNearBare) + run.Gap);
        Vector3 lips;
        var measured = true;
        // (her body measured: off her clit's own skin - MeasuredSpots.cs)
        if(MeasuredAsk(from)?.Openings[0] is { } its && its.Clit != default) lips = its.Clit + off * (raceScale / 100f);
        else {
            // (none that tells: along her skin to where her pussy really is, as the fingers are - not out of it: how far the
            // lips keep off her stays)
            var shift = MeasuredSpots.OpeningShift(from, raceScale);
            measured = shift != Vector3.Zero;
            shift -= outward * Vector3.Dot(shift, outward);
            lips = (middle + off) * (raceScale / 100f) + shift;
        }
        // (either was measured against her hips as they're drawn: from there too - Customize+ can have them moved by a cm)
        if(measured && MeasuredHip(from, out var hipAt, out var hipTurn)) (kosiAt, kosiTurn) = (hipAt, hipTurn);
        var hers = kosiAt + Vector3.Transform(lips, kosiTurn);
        goal = herAt + Vector3.Transform(hers * herScale, herTurn);
        facing = Vector3.Transform(Vector3.Transform(outward, kosiTurn), herTurn);
        // (the lick's length goes by her height - not her race's, as fingering's nudge)
        along = Vector3.Transform(Vector3.Transform(up, kosiTurn) * herScale, herTurn);
        return float.IsFinite(goal.X) && float.IsFinite(goal.Y) && float.IsFinite(goal.Z) && float.IsFinite(facing.X) && facing.LengthSquared() > 1e-6f &&
            float.IsFinite(along.X) && float.IsFinite(along.Y) && float.IsFinite(along.Z);
    }

    /// <summary>A rimjob: where the lips go - on their butthole as it's set up (its entrance), from behind: held off the skin
    /// about as far as the tongue reaches; the skin there faces out of them, back; <paramref name="along"/>: up their back,
    /// across the way in (world - a metre of theirs).</summary>
    private bool OralRimGoal(nint from, OralRun run, out Vector3 goal, out Vector3 facing, out Vector3 along) {
        goal = facing = along = default;
        if(!holeSpots.World(from, 1, holeSpots.For(from, 1), out var at, out var way) || !Root(from, out _, out var turn, out var scale)) return false;
        var outward = -SafeNormal(way, Vector3.UnitZ);
        var near = ((run.Set.Tongue ? OralLickNear : OralLickNearBare) + run.Gap) / 100f * scale.Y;
        goal = at + outward * near;
        facing = outward;
        // (up their back: their up, square to the way out)
        var up = Vector3.Transform(Vector3.UnitY, turn);
        along = SafeNormal(up - outward * Vector3.Dot(up, outward), up) * scale.Y;
        return float.IsFinite(goal.X) && float.IsFinite(goal.Y) && float.IsFinite(goal.Z) && float.IsFinite(along.X) && along.LengthSquared() > 1e-6f;
    }
}
