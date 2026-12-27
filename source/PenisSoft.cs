using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Ape;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

internal sealed partial class Holds {
    private const float ArouseBreast = 0.03f;   // (...a hand on a breast or a cheek of theirs: each - both held, as a hole in use)
    private const float ArouseSlap = 0.09f, ArouseSlapping = 0.03f;   // (a slap on a breast or a cheek: at once - whose it is, and whose hand)
    private const float ArouseTouching = 0.012f;   // (...and the one whose hand it is, on someone else's breast, cheek or shaft: slower)
    private const float FirmByStrokes = 0.1f, FirmBySlaps = 0.7f;   // (how fast it firms: strokes and holding it, slaps - against as first made)
    private readonly Dictionary<HandHold, (float GripT, bool Slapped)> softHands = new();   // (each hand on a shaft: where it was along it, its slap counted)

    internal void ForgetSoftTouches() => softHands.Clear();

    internal void ShaftTouches(Scene scene, float dt, Dictionary<nint, float> touches) {
        // (each hand on a shaft - yours or anyone's: a stroke's worth of sliding along it, or a slap, makes it harder)
        void Hand(HandHold? hold) {
            if(hold == null || hold.Releasing || hold.Finger || hold.Pat || hold.Zone < 0 || hold.Zone >= ZoneDef.All.Length || ZoneDef.All[hold.Zone].Kind != ZoneKind.Penis) return;
            softHands.TryGetValue(hold, out var was);
            var gain = 0.03f * dt * FirmByStrokes;   // (just held: slowly)
            if(hold.Slap) { if(!was.Slapped) gain += 0.12f * FirmBySlaps; }
            else if(was.GripT > 0f) gain += MathF.Min(MathF.Abs(hold.Grip.GripT - was.GripT), 0.2f) * 0.35f * FirmByStrokes;   // (a stroke - base to tip and back, ~0.8 along)
            softHands[hold] = (hold.Grip.GripT, hold.Slap || was.Slapped);
            touches[hold.Actor] = (touches.TryGetValue(hold.Actor, out var t) ? t : 0f) + gain;
        }
        foreach(var h in ActingNow.Hands) Hand(h);
        foreach(var remote in pairs) foreach(var h in remote.Hands) Hand(h);
        foreach(var set in Others.Values) foreach(var h in set) Hand(h);
        if(softHands.Count > 16) foreach(var old in softHands.Keys) if(old.Releasing) softHands.Remove(old);
        if(softHands.Count > 48) softHands.Clear();
        foreach(var (_, on, _, finger) in scene.Strokes) if(!finger) touches[on] = (touches.TryGetValue(on, out var t) ? t : 0f) + 0.05f * dt * FirmByStrokes;
    }

    internal void BodyTouches(nint me, float dt, Dictionary<nint, float> aroused) {
        void Arouse(nint a, float rate) { if(a != 0) aroused[a] = (aroused.TryGetValue(a, out var t) ? t : 0f) + rate * dt; }
        // (a hand on their breasts - a grab, Grab Tits; anyone's hand, their own too: turned on by it, each breast held)
        // (...their butt the same; and whoever's hand it is - on someone else's breasts, butt or shaft: turned on too, slower)
        void Breast(HandHold? hold, nint whose) {
            if(hold == null || hold.Releasing || hold.Away || hold.Zone < 0 || hold.Zone >= ZoneDef.All.Length) return;
            var kind = ZoneDef.All[hold.Zone].Kind;
            // (a slap on a breast or a cheek: a good deal at once, each slap - the one slapping a little too)
            if(hold.Slap) {
                if(kind is not (ZoneKind.Breasts or ZoneKind.Butt or ZoneKind.Balls)) return;
                softHands.TryGetValue(hold, out var was);
                if(!was.Slapped) {
                    softHands[hold] = (hold.Grip.GripT, true);
                    if(hold.Actor != 0) aroused[hold.Actor] = (aroused.TryGetValue(hold.Actor, out var had) ? had : 0f) + ArouseSlap;
                    if(whose != 0 && whose != hold.Actor) aroused[whose] = (aroused.TryGetValue(whose, out var gave) ? gave : 0f) + ArouseSlapping;
                }
                return;
            }
            if(kind is ZoneKind.Breasts or ZoneKind.Butt or ZoneKind.Balls) Arouse(hold.Actor, ArouseBreast);
            if(kind is ZoneKind.Breasts or ZoneKind.Butt or ZoneKind.Balls or ZoneKind.Penis && whose != 0 && whose != hold.Actor) Arouse(whose, ArouseTouching);
        }
        foreach(var h in ActingNow.Hands) Breast(h, me);
        foreach(var remote in pairs) foreach(var h in remote.Hands) Breast(h, remote.Owner);
        foreach(var (holder, set) in Others) foreach(var h in set) Breast(h, holder);
    }

    /// <summary>Whether a hand's tapping this one's penis now (yours, a pair's, a GPose one).</summary>
    internal bool PatTapped(nint actor) {
        if(actor == 0) return false;
        foreach(var h in ActingNow.Hands) if(h is { Pat: true, Releasing: false } && h.Actor == actor) return true;
        foreach(var remote in pairs) foreach(var h in remote.Hands) if(h is { Pat: true, Releasing: false } && h.Actor == actor) return true;
        foreach(var set in Others.Values) foreach(var h in set) if(h is { Pat: true, Releasing: false } && h.Actor == actor) return true;
        return false;
    }

    internal void FitSoftGrips(nint actor, Vector3[] joints, float total) {
        void Fit(HandHold? hold) {
            if(hold == null || hold.Actor != actor || hold.Finger || hold.Zone < 0 || hold.Zone >= ZoneDef.All.Length || ZoneDef.All[hold.Zone].Kind != ZoneKind.Penis) return;
            if(!ShaftCurve.At(joints, hold.Grip.GripT, out var gripAt, out var gripDir)) return;
            hold.Grip.GripPointWorld = gripAt;
            hold.Grip.ShaftDirWorld = gripDir;
            hold.Grip.ChainBase = joints[0];
            hold.Grip.ChainTip = joints[^1];
            hold.Grip.ShaftLength = total;
            hold.Grip.RestDirWorld = SafeNormal(joints[^1] - joints[0], gripDir);
            hold.Grip.HasChain = true;
        }
        foreach(var h in ActingNow.Hands) Fit(h);
        foreach(var remote in pairs) foreach(var h in remote.Hands) Fit(h);
        foreach(var set in Others.Values) foreach(var h in set) Fit(h);
    }
}

// Hard and soft: a shaft firms up as it's touched - each stroke and slap (yours or anyone's hand on it), in someone,
// stroked; and as its owner's turned on (their holes or mouth used, their hand on someone else) - and once hard stays that way a good while (4 to 7 minutes) left alone, then goes soft again, slowly. After
// coming it goes soft, and only firms again after 30 to 60 s more of it. /slappy soft, /slappy hard set yours. The
// balls throb as it shoots (Climax.cs' throbs) and draw in after, back over 3 minutes (or a new zone). Yours is worked
// out here and sent (how soft it is now): the others show yours as you have it. Someone without the plugin: worked out
// here from what's seen.
internal sealed partial class Shafts(Settings mainConfig, ActorSettings actorSettings, Scene scene, Holds holds, PenisModes penisModes,
    TestToy testToy, OpenHoles openHoles, Voices voices, ShaftWear wear, Perf perf, Dictionary<string, RemotePlayer>.ValueCollection pairs,
    Shafts.Others others) {
    internal sealed record Others(Func<nint, RemotePlayer?> RemoteFor, Func<nint, nint, int, bool> OralLicked, PatHands.BodyFrame BodyFrameNow,
        Func<bool> GposePuppetOn, Func<bool> SpacingAllowed, Func<ToyRemote.Reading> ReadRuns);

    private const float SoftenFor = 25f;         // (s: soft after coming, over this long)
    private const float BallsBackAfter = 180f;   // (s: the balls back as they were)
    private const float RestsOver = 90f;         // (s: then soft, over this long)

    private sealed class SoftState {
        public double CameAt = -1e5, SpentAt = -1e5, TouchedAt, Logged = -10;
        public bool? RestsWas;       // (an actor of yours: dynamic on or off as it was last - changed: shown at once)
        public float ArcStart = float.NaN;   // (Eve's soft one: where its even curve's root was last - PenisSoftEve.cs)
        public int Cums;             // (come since it was last soft - so many and it goes soft)
        public readonly Vector3[] BallDir = new Vector3[2], BallSpin = new Vector3[2];   // (each ball: which way it hangs, and how fast it's swinging - model)
        public bool BallOn;
        public Vector3 HipsWas, HipsSpeed;   // (the hips: where they were, how fast - world: the body speeding up swings it all)
        public bool HipsOn;
        public float HipsTook;   // (how long a frame's been taking, eased)
        public Vector3 Accel;                // (the hips speeding up this frame - world, capped)
        public float Soft = 1f, Hard, Stim, FirmAfter, Shrink, InBlend;   // (starts soft: hard once touched)
        public readonly float[] WideAt = new float[ErectBones.Length];   // (Eve's: how thick it's drawn round each joint, Customize+ and all - 0: not measured yet)
        public readonly int[] DrawnBones = new int[ErectBones.Length], DrawnAxes = new int[ErectBones.Length];
        public readonly int[] BallIndex = { -1, -1, -1, -1 };   // (...and each ball bone (BallBoneNames, side by side): its scale as we left it, how much bigger it's drawn)
        public readonly float[] BallLeft = new float[4], BallAfter = new float[4];
        public readonly Quaternion[] BallTurn = { Quaternion.Identity, Quaternion.Identity };   // (each ball's swing as last put on: turned, moved - model)
        public readonly Vector3[] BallMove = new Vector3[2];
        public float Shape, Across = 1f;   // (Eve's: how long for its width it's drawn, against its model - 0: not measured yet; how thick it is now, against hard - PenisSoftEve.cs)
        public bool Stroked;         // (stroked since it came)
        public bool Spent, Held;     // (came: firms up only after a while more of it - /slappy soft: kept soft)
        public readonly Vector3[] Dir = new Vector3[5], Spin = new Vector3[5];   // (the soft shaft: each stretch's way, and how fast it's turning - the body's own space)
        public bool ChainOn, Seen;
    }
    private SoftState? mySoft;   // (yours: kept through zone changes)
    private volatile nint[] softNearby = Array.Empty<nint>();   // (the players near the camera - the UI's, a second old at most)
    private DateTime softNearbyAt;

    /// <summary>(UI) The players near the camera, now and then: their shafts soft unless touched.</summary>
    internal void SoftNearbyUpdate(StandIns standIns) {
        if((DateTime.UtcNow - softNearbyAt).TotalSeconds < 1) return;
        softNearbyAt = DateTime.UtcNow;
        if(!mainConfig.Enabled || (!mainConfig.PenisRests && !Client.IsGPosing) || !CameraPosition(out var camera)) { softNearby = Array.Empty<nint>(); return; }
        var found = new List<(nint, float)>();
        foreach(var obj in Objects) {
            if(obj.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc || obj.Address == 0) continue;
            if(Client.IsGPosing && (obj.ObjectIndex < 200 || standIns.IsOne(obj.Address))) continue;   // (GPose: the actors posed there - not the world's hidden behind it)
            var far = Vector3.Distance(camera, obj.Position);
            if(far < PosedWithin) found.Add((obj.Address, far));
        }
        softNearby = found.OrderBy(f => f.Item2).Take(16).Select(f => f.Item1).ToArray();
    }
    private const float ArouseToy = 0.1f;        // (...a toy in them or buzzing on them: a second's worth)
    private const float ArouseTaking = 0.06f, ArouseGiving = 0.035f;   // (turned on: a hole / the mouth used, a hand on someone - a second's worth)
    private const float SoftLoose = 2f;          // (soft: how loose it hangs and swings)
    private const float SoftGap = 0.02f;         // (m: kept this far off the balls and legs)
    private const float SoftLength = 0.55f;      // (soft all the way: this long, against hard)
    private double softLoggedAt;
    private volatile bool penisHeldSoft;         // (/slappy soft: yours kept soft - till /slappy hard)
    private int penisHardCount;                  // (/slappy hard: sent)
    private volatile float penisSoftSent = -1f;  // (yours: how soft it's going - sent, -1 not known yet)
    private readonly System.Collections.Concurrent.ConcurrentQueue<nint> softHard = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<nint> softSnapHard = new();   // (hard at once - no easing: lining up for a hole)
    private readonly HashSet<nint> softInHoleWas = ByAddress.Set();   // (last frame: who had theirs in a hole's DPS)
    private readonly Dictionary<nint, SoftState> softStates = ByAddress.Map<SoftState>();   // (the bone update's)
    private readonly System.Collections.Concurrent.ConcurrentQueue<nint> softCame = new();
    private readonly HashSet<int> softTouched = new();

    internal int Tracked => softStates.Count;

    // (its length hard - as drawn, Customize+ and all: a soft one's shortened, so taken back out of that)
    internal float RestLength(nint actor, float length) {
        if(softStates.TryGetValue(actor, out var softNow) && softNow.Soft * (1f - softNow.InBlend) >= 0.002f)
            return length / (1f - (1f - SoftLength) * SmoothStep(Math.Clamp(softNow.Soft * (1f - softNow.InBlend), 0f, 1f)));
        return length;
    }

    /// <summary>An actor with settings of its own (GPose's, or one of yours out of it) kept soft by them.</summary>
    private bool ActorPermaSoft(nint actor) => actorSettings.SceneMode && actorSettings.Own(actor) is { } own && own.PenisPermaSoft;

    private (bool Softens, bool Shrinks) PenisSoftOf(nint actor) {
        if(actorSettings.Mine(actor)) return (mainConfig.PenisSoftens, mainConfig.BallsShrink);
        if(actorSettings.StyleOf(actor)?.Soft.PenisSoft is { } theirs) return theirs;
        if(actorSettings.SentNone(actor)) return (false, false);
        return (mainConfig.PenisSoftens, mainConfig.BallsShrink);
    }

    /// <summary>/slappy soft: yours goes soft now (touched, it firms up again as ever).</summary>
    // (once: soft now - not kept soft; touched or turned on, it firms up again as ever)
    internal void PenisGoSoft() { penisHeldSoft = false; if(SelfActor() is { } me) softSoft.Enqueue(me.Address); }
    private readonly System.Collections.Concurrent.ConcurrentQueue<nint> softSoft = new();

    /// <summary>Theirs hard at once, no easing: it's lined up and goes in by its hard shape.</summary>
    internal void HardAtOnce(nint actor) => softSnapHard.Enqueue(actor);

    /// <summary>/slappy penis X: yours this hard now (0 soft - 1 hard) - touched, left alone, it goes on from there.</summary>
    internal void PenisSetHard(float hard) { penisHeldSoft = false; if(SelfActor() is { } me) softSet.Enqueue((me.Address, Math.Clamp(hard, 0f, 1f))); }
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Actor, float Hard)> softSet = new();

    /// <summary>/slappy hard: yours firms up now.</summary>
    internal void PenisGoHard() {
        penisHeldSoft = false;
        penisHardCount++;
        if(SelfActor() is { } me) softHard.Enqueue(me.Address);
    }

    /// <summary>Someone came (you too): their shaft softens after, their balls draw in.</summary>
    internal void PenisCame(nint actor) { if(actor != 0) softCame.Enqueue(actor); }

    private uint softTerritory;

    private SoftState SoftStateOf(nint actor, double now) {
        if(!softStates.TryGetValue(actor, out var s)) {
            // (too many kept: the ones that are neither you nor a pair let go of - never all at once: with a crowd of pairs
            // around, clearing the lot every frame dropped yours too, and it showed as its model has it - hard)
            if(softStates.Count > 96) {
                var keep = SelfActor()?.Address ?? 0;
                foreach(var key in softStates.Keys.ToList())
                    if(key != keep && key != actor && others.RemoteFor(key) == null) softStates.Remove(key);
            }
            // (first seen: soft - firms up once touched)
            softStates[actor] = s = new SoftState { TouchedAt = now };
            if(actor == (SelfActor()?.Address ?? 0) && !others.GposePuppetOn()) mySoft = s;
        }
        return s;
    }

    /// <summary>(Render, before the climax's throbs.) Everyone's shaft: how hard - touched, left alone, come.</summary>
    internal void ApplyPenisSoft(ReadOnlySpan<(nint Actor, int Spot)> taken, ToysOnBodies toysOnBodies) {
        var now = clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        var me = SelfActor()?.Address ?? 0;
        var phase = perf.Time("soft: 1 who, touches");
        SoftActors(me, now);
        using var lent2 = Spare.Map(out Dictionary<nint, float> touches);
        holds.ShaftTouches(scene, dt, touches);
        // (turned on: their own holes or mouth in use, or their hand on someone else - it firms up too, a bit slower than touched)
        using var lent3 = Spare.Map(out Dictionary<nint, float> aroused);
        SoftArousal(dt, touches, aroused, taken);
        holds.BodyTouches(me, dt, aroused);
        List<nint>? gone = null;
        perf.Phase(ref phase, "soft: 2 each shaft");
        foreach(var (actor, s) in softStates) {
            if(!ObjectAlive(actor) || DrawnLalafell(actor)) { (gone ??= new()).Add(actor); continue; }
            // (GPose: an actor's only while it has it on - its own, or yours on your own character there)
            // (...and an actor of your own, out of it: the same)
            if((Client.IsGPosing || scene.IsActor(actor)) && actor != me && others.RemoteFor(actor) == null && !actorSettings.GposePenisOn(actor) && !ActorPermaSoft(actor)) { (gone ??= new()).Add(actor); continue; }
            SoftFirm(actor, s, me, now, dt, touches, aroused);
            // (far off, off the screen - or no penis on them at all: nothing to pose)
            if(FarFromCamera(actor) || penisModes.PenisModeOf(actor) == PenisNone) { s.HipsOn = false; continue; }
            HipsAccel(actor, s, dt, toysOnBodies);
            try { SoftPose(actor, s, s.Soft * (1f - s.InBlend), s.Shrink, dt, 1f - s.InBlend); if(s.Soft > 0.01f) SoftGrips(actor); }
            catch(Exception ex) { Log.Warning($"[soft] {ex}"); (gone ??= new()).Add(actor); }
            try { BallSwing(actor, s, dt); }
            catch(Exception ex) { Log.Warning($"[soft] {ex}"); (gone ??= new()).Add(actor); }
        }
        if(gone != null) foreach(var who in gone) softStates.Remove(who);
        PhaseEnd(ref phase);
    }

    private void SoftActors(nint me, double now) {
        // (a new zone: everyone's as they were)
        // (a new zone: the others' started over - yours kept as it was, hard or soft, and sent on)
        if(Client.TerritoryType != softTerritory) {
            softTerritory = Client.TerritoryType;
            softStates.Clear();
            holds.ForgetSoftTouches();
        }
        // (GPose with someone targeted: "you" is whoever's targeted - yours not handed on to each of them in turn)
        if(me != 0 && mySoft != null && !others.GposePuppetOn() && (!softStates.TryGetValue(me, out var mine) || mine != mySoft)) {
            mySoft.ChainOn = false; mySoft.HipsOn = false;
            // (into GPose: you outside it are still there, hidden, and went by this one too - your two bodies took turns
            // on one swing every frame, the way from one's hips to the other's taken for them moving: it wobbled in a
            // paused pose. Only who's you now has it)
            foreach(var had in softStates.Where(p => p.Value == mySoft).Select(p => p.Key).ToList()) softStates.Remove(had);
            softStates[me] = mySoft;
        }
        while(softCame.TryDequeue(out var who)) {
            var s = SoftStateOf(who, now);
            s.CameAt = now;
            // (come so many times: goes soft - firms up again after a while more of it)
            if(++s.Cums >= Math.Clamp(actorSettings.Of(who).PenisSoftAfterCums, 1, 10)) {
                s.Cums = 0; s.SpentAt = now; s.Stim = 0f; s.Spent = true;
                s.FirmAfter = 10f + random.NextSingle() * 10f;
                s.Stroked = false;
            }
        }
        // (a hole's DPS - mouth, anus, pussy - starting with theirs, or lining up for one: hard at once, as it'll be
        // lined up and go in by its hard shape. A hand's starts as it is)
        using var lent1 = Spare.Set(out HashSet<nint> inHoleNow);
        foreach(var (from, on, which, _) in scene.Dps) if(!DpsLink.Hand(which) && !others.OralLicked(from, on, which)) inHoleNow.Add(from);   // (licked: no shaft there)
        foreach(var a in inHoleNow) if(!softInHoleWas.Contains(a)) HardAtOnce(a);
        softInHoleWas.Clear(); softInHoleWas.UnionWith(inHoleNow);
        while(softSnapHard.TryDequeue(out var snap)) {
            var f = SoftStateOf(snap, now);
            f.Hard = 1f; f.Soft = 0f; f.Spent = false; f.Stroked = false; f.Stim = 0f; f.Held = false; f.TouchedAt = now;
        }
        while(softHard.TryDequeue(out var firm)) {
            var f = SoftStateOf(firm, now);
            f.Hard = 1f; f.Spent = false; f.TouchedAt = now; f.Held = false;
            Log.Event("soft", "/slappy hard: hard");
        }
        while(softSet.TryDequeue(out var setTo)) {
            var f = SoftStateOf(setTo.Actor, now);
            f.Hard = setTo.Hard; f.Spent = false; f.Held = false; f.TouchedAt = now;
        }
        while(softSoft.TryDequeue(out var limp)) {
            var f = SoftStateOf(limp, now);
            f.Hard = 0f; f.Spent = false; f.Held = false; f.Cums = 0;
            Log.Event("soft", $"/slappy soft: held soft (dynamic penis {(actorSettings.Of(limp).PenisRests ? "on" : "off")}, shaft {penisModes.PenisModeOf(limp)} - 0 erect, 1 flaccid, -1 none)");
        }
        // (yours and your pairs': always kept track of - the rest once touched or come)
        if(me != 0) SoftStateOf(me, now).Held = penisHeldSoft;
        foreach(var remote in pairs) if(remote.Owner != 0 && remote.Owner != me) SoftStateOf(remote.Owner, now);
        // (nobody else's touched outside GPose - a pair's is as they have it set up, sent; in GPose, the actors you pose:
        // as you've set them)
        if(Client.IsGPosing) { foreach(var near in softNearby) if(softStates.Count < 24 && near != me && actorSettings.GposePenisOn(near)) SoftStateOf(near, now); }
        // (...and, out of it, actors of your own - Actors.cs: as you've set each)
        // (never crowded out by the pairs about: a handful at most)
        else foreach(var actor in scene.Actors) if(actorSettings.GposePenisOn(actor) || ActorPermaSoft(actor)) SoftStateOf(actor, now);
    }

    private void SoftArousal(float dt, Dictionary<nint, float> touches, Dictionary<nint, float> aroused, ReadOnlySpan<(nint Actor, int Spot)> taken) {
        void Arouse(nint a, float rate) { if(a != 0) aroused[a] = (aroused.TryGetValue(a, out var t) ? t : 0f) + rate * dt; }
        foreach(var (from, on, which, _) in scene.Dps) {
            if(from == on) continue;
            if(DpsLink.Hand(which)) Arouse(on, ArouseGiving);                                       // (their hand on a shaft)
            else if(others.OralLicked(from, on, which)) { Arouse(from, ArouseTaking); Arouse(on, ArouseGiving); }   // (licked / licking)
            else Arouse(on, ArouseTaking);                                                     // (a hole or the mouth in use)
        }
        foreach(var (from, on, _, _) in scene.Strokes) if(from != on) Arouse(from, ArouseGiving);   // (stroking, fingering someone)
        // (a toy: in them, or the wand on them anywhere - turned on; on the shaft or the balls - touched. A remote's toys buzzing on them: turned on)
        foreach(var (toyOn, toySpot) in taken) {
            if(toySpot == ToySpotShaft) touches[toyOn] = (touches.TryGetValue(toyOn, out var hadToy) ? hadToy : 0f) + ArouseToy * dt;
            else Arouse(toyOn, ArouseToy);
        }
        using(var read = others.ReadRuns()) foreach(var run in read.Runs) if(run.Active && run.Most > 0.03f) Arouse(run.Receiver, ArouseToy * Math.Clamp(run.Most * 1.5f, 0.3f, 1f));
    }

    private void SoftFirm(nint actor, SoftState s, nint me, double now, float dt, Dictionary<nint, float> touches, Dictionary<nint, float> aroused) {
        var (softens, shrinks) = PenisSoftOf(actor);
        var after = (float)(now - s.CameAt - ClimaxLength);
        var spentFor = (float)(now - s.SpentAt - ClimaxLength);
        var inside = false;
        var inUse = false;
        foreach(var (from, on, which, _) in scene.Dps)
            if(from == actor) {
                inUse = true;
                if(which == 2 || openHoles.InUse(on, which)) inside = true;
            }
        var direct = (touches.TryGetValue(actor, out var tt) ? tt : 0f) + (inUse ? 0.08f * dt : 0f);
        var touch = direct + (aroused.TryGetValue(actor, out var ta) ? ta : 0f);
        if(touch > 0f) s.TouchedAt = now;
        // (/slappy soft: kept soft - till /slappy hard, or a hand on it / it going in somewhere; being turned on isn't enough)
        if(actor == me && s.Held && direct > 0f) {
            penisHeldSoft = false; s.Held = false; if(!inUse) s.Hard = 0f;
            Log.Event("soft", $"yours let go of soft: {(inUse ? "it went in somewhere" : "a hand on it")}");
        }
        // (yours, now and then: how hard, and why)
        if(actor == me && LoggingOn && now - softLoggedAt > 2) {
            softLoggedAt = now;
            Log.Trace("soft", $"yours: hard {s.Hard:0.00}, shown soft {s.Soft:0.00}, held soft {s.Held}, spent {s.Spent}, touched {direct / dt:0.000}/s, turned on {(touch - direct) / dt:0.000}/s, in use {inUse}, dynamic {actorSettings.Of(actor).PenisRests}, shaft {penisModes.PenisModeOf(actor)}, Eve's {wear.Of(actor).EveShaft}, drawn long for its width x{s.Shape:0.00}, soft x{s.Across:0.00} as thick");
        }
        if(LoggingOn && scene.IsActor(actor) && now - s.Logged > 2) {
            s.Logged = now;
            var set = actorSettings.Of(actor);
            Log.Trace("soft", $"actor {actor:X}: hard {s.Hard:0.00}, shown soft {s.Soft:0.00}, in use {inUse}, own settings {actorSettings.HasOwn(actor)}, dynamic {set.PenisRests}, physics {set.PenisPhysicsOn}, perma {ActorPermaSoft(actor)}, shaft {penisModes.PenisModeOf(actor)} (0 erect, 1 flaccid, -1 none), skin read {Skin(actor) != null}");
        }
        if(s.Spent && !softens) s.Spent = false;
        if(s.Spent) {
            // (just came: soft whatever happens - firms up again only after a while more of it)
            // (just came: it goes soft - still stroked, not past half way: it stays there, and after a few seconds
            // more it firms up again; let go of, it stays as it is till it's been left alone long enough)
            var decay = spentFor < 0f ? 1f : MathF.Max(0f, 1f - spentFor / SoftenFor);
            if(touch > 0f && spentFor > 0f) {
                s.Hard = MathF.Max(MathF.Min(s.Hard, decay), MathF.Min(s.Hard, 0.5f));
                // (the wait to firm up again: only once it's down to half - then 10 to 20 s more of it)
                if(s.Hard <= 0.5f + 1e-3f) s.Stim += dt;
                s.Stroked = true;
                if(s.Stim >= s.FirmAfter) s.Spent = false;
            } else if(s.Stroked) s.Spent = false;
            else s.Hard = MathF.Min(s.Hard, decay);
        } else {
            s.Hard = actorSettings.Of(actor).PenisRests ? MathF.Min(1f, s.Hard + touch) : 1f;   // (not dynamic: hard but for coming)
            // (left alone a good while: goes soft, slowly)
            var idle = (float)(now - s.TouchedAt);
            if(actorSettings.Of(actor).PenisRests && idle > Math.Clamp(actorSettings.Of(actor).PenisStaysHard, 0.5f, 60f) * 60f) s.Hard = MathF.Max(0f, s.Hard - dt / RestsOver);
        }
        // (perma soft: soft whatever - yours, or an actor's with settings of its own)
        // (an actor of yours: dynamic turned on for it - soft there and then; turned off - hard at once, come or not)
        var ownActor = scene.IsActor(actor);
        if(ownActor) {
            var rests = actorSettings.Of(actor).PenisRests;
            if(s.RestsWas is { } was && was != rests) {
                if(rests) { if(!inUse) { s.Hard = 0f; s.Soft = 1f; } }
                else { s.Hard = 1f; s.Spent = false; s.Cums = 0; s.Soft = 0f; }
            }
            s.RestsWas = rests;
        }
        var permaSoft = actorSettings.Mine(actor) ? mainConfig.PenisPermaSoft : ActorPermaSoft(actor);
        var want = s.Held || permaSoft ? 1f : 1f - s.Hard;
        // (tapped - a hand picked to tap it: with dynamic or perma soft on, it goes all soft for it and stays so)
        if(holds.PatTapped(actor) && (permaSoft || actorSettings.Of(actor).PenisRests)) { want = 1f; s.Hard = 0f; }
        // (...and first seen - just made: as it is from the start, not easing over from hard)
        if(ownActor && !s.Seen) s.Soft = want;
        if(actor == me) penisSoftSent = want;
        // (a pair's own, sent: shown as they have it)
        else if(others.RemoteFor(actor) is { Soft.PenisSoftNow: { } theirs }) {
            want = theirs;
            if(!s.Seen) s.Soft = theirs;   // (first seen - a new zone: as they have it, not easing over from hard)
        }
        // (anyone else - a pair whose plugin doesn't send it, someone who's no pair: left as their model has it)
        else if(!Client.IsGPosing && !scene.IsActor(actor)) want = 0f;
        s.Seen = true;
        s.Soft += (want - s.Soft) * (1 - MathF.Exp(-dt * (want < s.Soft ? 1.2f : 1.5f)));
        // (in someone: the shaft goes where it's put - the droop eased off, not snapped)
        s.InBlend += ((inside ? 1f : 0f) - s.InBlend) * (1 - MathF.Exp(-dt * 6f));
        var shrinkWant = !shrinks || after < 0f ? 0f : after < 10f ? after / 10f : MathF.Max(0f, 1f - (after - 10f) / (BallsBackAfter - 10f));
        s.Shrink += (shrinkWant - s.Shrink) * (1 - MathF.Exp(-dt * 0.6f));
    }

    // ---- as it'll be drawn: Customize+ changes the bones after us (ShaftsDrawn.cs)

    private readonly ShaftsDrawn shaftsDrawn = new();
    // Both chains fit in the longer one's space. A partial skeleton can stop at any joint.
    private readonly Vector3[][] shaftPoints = Enumerable.Range(0, ErectBones.Length + 1).Select(static n => new Vector3[n]).ToArray();

    /// <summary>A shaft's joints as they'll be drawn (world), from the pose as it is now: as many of <paramref name="names"/> as its skeleton has, in
    /// order. Null: fewer than two. Borrowed until the next call, only in the bone update.</summary>
    internal unsafe Vector3[]? ShaftJoints(nint actor, int chain, string[] names, Body body, hkaPose* pose, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale) {
        Span<Quaternion> turns = stackalloc Quaternion[names.Length];
        if(ShaftPosed(body, pose, names, turns) is not { } joints) return null;
        shaftsDrawn.Of(actor, chain, Skeletons.Of(pose), joints.Length).AsDrawn(joints, turns);
        for(var i = 0; i < joints.Length; i++) joints[i] = rootAt + Vector3.Transform(joints[i] * rootScale, rootTurn);
        return joints;
    }

    /// <summary>...as the pose has them (model space), and how each bone's turned.</summary>
    private unsafe Vector3[]? ShaftPosed(Body body, hkaPose* pose, string[] names, Span<Quaternion> turns) {
        var joints = shaftPoints[names.Length];
        var n = 0;
        for(; n < names.Length && Read(pose, BoneIndex(body, pose, names[n]), out joints[n], out var its); n++)
            if(!turns.IsEmpty) turns[n] = its.LengthSquared() is > 0.99f and < 1.01f ? Quaternion.Normalize(its) : Quaternion.Identity;
        if(n < 2) return null;
        if(n != names.Length) joints.AsSpan(0, n).CopyTo(shaftPoints[n]);
        return shaftPoints[n];
    }

    /// <summary>(The bone update, once all of it is posed) the shafts asked for as we leave them...</summary>
    internal void ShaftsLeft() => EachShaft(drawn: false);

    /// <summary>...and, every plugin done with the bones, as they're drawn.</summary>
    internal void ShaftsAsDrawn() {
        EachShaft(drawn: true);
        ForgetShaftsAsked();
    }

    internal void ForgetShaftsAsked() => shaftsDrawn.Over();

    // ---- its bones moved apart by Customize+: kept so when soft (SoftSpacing.cs)

    private unsafe SoftSpacing? softSpacing;
    private unsafe SoftSpacing Spacing => softSpacing ??= new(new(ErectBones, CustomizeVersion, static of => {
        var (code, id) = Interface.GetIpcSubscriber<ushort, (int, Guid?)>("CustomizePlus.Profile.GetActiveProfileIdOnCharacter").InvokeFunc((ushort)of);
        return code == 0 ? id : null;
    }, static id => {
        var (code, text) = Interface.GetIpcSubscriber<Guid, (int, string?)>("CustomizePlus.Profile.GetByUniqueId").InvokeFunc(id);
        return code == 0 && text is { Length: > 0 } ? text : null;
    }), ErectBones, static actor => Pose(actor, out _), HandBody, static () => Environment.TickCount64);

    private static int? CustomizeVersion() {
        var asked = Interface.GetIpcSubscriber<(int, int)>("CustomizePlus.General.GetApiVersion");
        return asked.HasFunction ? asked.InvokeFunc().Item1 : null;
    }

    /// <summary>(The setting's line) what's come of your profile.</summary>
    internal string SoftSpacingSaid => Spacing.Mine.Said;

    internal void SoftProfileUpdate() =>
        Spacing.Mine.Look(mainConfig.PenisSoftTransfer, Objects.LocalPlayer?.ObjectIndex, Client.IsGPosing ? () => actorSettings.GposeSelfCopy()?.ObjectIndex : null, Environment.TickCount64);

    /// <summary>("pst") your pairs keep the spacing of yours too: they see how far Customize+ moves your bones, not whether to.</summary>
    internal string SoftSpacingState() => mainConfig.PenisSoftTransfer && Spacing.Mine.Moves != null ? ",\"pst\":1" : string.Empty;

    private unsafe void SoftSpacingPut(nint actor, hkaPose* pose, float length, float eased) {
        // (Customize+ before us: it's in the pose already. And never put on while the part that takes it off again is left out)
        if(!others.SpacingAllowed()) return;
        if(mainConfig.PenisSoftTransfer && Spacing.Mine is { Moves: { } mine, Shown: >= 0 and var me } && Objects[me]?.Address == actor) Spacing.Put(actor, pose, mine, null, length, eased, renderFrame);
        else if(!actorSettings.Mine(actor) && actorSettings.StyleOf(actor) is { Soft.PenisSoftTransfer: true, Owner: not 0, Uid.Length: > 0 } pair) Spacing.Put(actor, pose, null, pair.Uid, length, eased, renderFrame);
    }

    internal void SoftSpacingTakeOff() => Spacing.TakeOff();
    internal void SoftSpacingAsDrawn() => Spacing.AsDrawn(renderFrame);
    internal void SoftSpacingOver() => Spacing.Over();

    private unsafe void EachShaft(bool drawn) {
        if(shaftsDrawn.Now.Count == 0 || PenisZone < 0 || ZoneDef.All[PenisZone].Chains is not { } chains) return;
        var count = 0;
        if(!drawn) foreach(var chain in chains) count = Math.Max(count, chain.Length);
        Span<Quaternion> turns = stackalloc Quaternion[count];
        foreach(var shaft in shaftsDrawn.Now) {
            var pose = Pose(shaft.Actor, out _);
            if(pose == null || pose->ModelInSync == 0 || Skeletons.Of(pose) != shaft.Rig) continue;
            if(ShaftPosed(HandBody(shaft.Actor), pose, chains[shaft.Chain], turns) is not { } joints || joints.Length != shaft.Joints) continue;
            if(drawn) shaft.Draw(joints);
            else shaft.Leave(joints, turns[..joints.Length]);
        }
    }

    /// <summary>Hands on a soft shaft: where they hold it taken from it as it hangs now (this frame, before the hands are
    /// put) - so a stroke runs along it, not along where it'd be hard.</summary>
    private unsafe void SoftGrips(nint actor) {
        if(penisModes.PenisModeOf(actor) != PenisErect || testToy.ShaftOf(actor) != null || !Root(actor, out var at, out var turn, out var scale)) return;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        if(ShaftJoints(actor, 0, ErectBones, HandBody(actor), pose, at, turn, scale) is not { } joints || joints.Length < ErectBones.Length) return;
        var total = 0f;
        for(var i = 1; i < joints.Length; i++) total += Vector3.Distance(joints[i - 1], joints[i]);
        if(total < 1e-4f) return;
        holds.FitSoftGrips(actor, joints, total);
    }

    private unsafe void SoftPose(nint actor, SoftState state, float soft, float shrink, float dt, float free) {
        if(free < 0.01f) state.ChainOn = false;
        state.Across = 1f;
        if(soft < 0.002f && shrink < 0.002f && free < 0.01f) return;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(actor);
        // (the shaft: drooping toward the ground - most at the base - and a little thinner. The erect one only: a flaccid
        // one hangs as it is)
        if(penisModes.PenisModeOf(actor) == PenisErect) {
            var eased = SmoothStep(Math.Clamp(soft, 0f, 1f));
            softTouched.Clear();
            // (shorter: each bone pulled back toward the one before it - the base where it is, the tip coming in - and
            // each one's own stretch of the shaft squashed along it, so what hangs between them comes in too)
            var length = 1f - (1f - SoftLength) * eased;
            // (soft: the whole of it moved by the offset sliders - out from / into the body, up / down - as soft as it is)
            var (_, _, _, _, _, _, outCm, raiseCm) = PenisSwingOf(actor);
            if(soft >= 0.002f && MathF.Abs(outCm) + MathF.Abs(raiseCm) > 0.01f) {
                int baseBone = BoneIndex(body, pose, ErectBones[0]), hipsBone = BoneIndex(body, pose, "j_kosi"), chestBone = BoneIndex(body, pose, "j_sebo_b");
                var bodyUp = Vector3.UnitY;
                if(hipsBone >= 0 && chestBone >= 0 && Read(pose, hipsBone, out var hipsAt, out _) && Read(pose, chestBone, out var chestAt, out _)) bodyUp = SafeNormal(chestAt - hipsAt, Vector3.UnitY);
                var fwd = SafeNormal(Vector3.UnitZ - bodyUp * Vector3.Dot(bodyUp, Vector3.UnitZ), Vector3.UnitZ);
                if(baseBone >= 0) MoveSubtree(body, pose, baseBone, (fwd * outCm + bodyUp * raiseCm) * 0.01f * eased, softTouched);
            }
            for(var k = 1; k < ErectBones.Length && soft >= 0.002f; k++) {
                int before = BoneIndex(body, pose, ErectBones[k - 1]), b = BoneIndex(body, pose, ErectBones[k]);
                if(before < 0 || b < 0 || !Read(pose, before, out var beforeAt, out _) || !Read(pose, b, out var at, out _)) break;
                MoveSubtree(body, pose, b, (beforeAt - at) * (1f - length), softTouched);
            }
            for(var k = 0; k + 1 < ErectBones.Length && soft >= 0.002f; k++) {
                var b = BoneIndex(body, pose, ErectBones[k]);
                var axis = SoftAlongAxis(body, pose, k);
                var bone = b >= 0 ? BoneAt(pose, b, hkaPose.PropagateOrNot.DontPropagate) : null;
                if(bone == null || axis < 0) continue;
                if(axis == 0) bone->Scale.X *= length; else if(axis == 1) bone->Scale.Y *= length; else bone->Scale.Z *= length;
            }
            // (before it swings: so it's kept off the legs with them on)
            if(soft >= 0.002f) SoftSpacingPut(actor, pose, length, eased);
            // (hard or soft, it moves - hard: a little, stiffly - eased off while it's in someone)
            var physics = PenisPhysicsOf(actor);
            if(free >= 0.01f && (physics || eased > 0.002f)) { if(Root(actor, out _, out var rootTurn, out _)) SoftSwing(actor, body, pose, state, eased, dt, free, rootTurn, physics); }
            else state.ChainOn = false;   // (not swung: started over from where it is, next time)
            var thin = 1f - 0.08f * soft;
            if(wear.Of(actor).EveShaft) SoftThinEve(body, pose, state, soft >= 0.002f ? eased : 0f, soft >= 0.002f ? length : 1f, free);
            else if(soft >= 0.002f) foreach(var name in ErectBones) {
                var bone = BoneAt(pose, BoneIndex(body, pose, name), hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                bone->Scale.X *= thin; bone->Scale.Y *= thin; bone->Scale.Z *= thin;
            }
        }
        if(shrink >= 0.002f) ScaleBalls(body, pose, 1f - 0.2f * SmoothStep(Math.Clamp(shrink, 0f, 1f)));
    }

    private const float ShaftRadius = 0.012f;   // (m, model: how thick the shaft is round its bones - on the thin side)
    private const float BallRadius = 0.018f;    // (each ball - round a point a little below its bone)
    private const float ThighRadius = 0.045f;   // (the upper leg, hip to knee)
    private const float SoftOnBall = 0.003f;    // (measured balls and shaft: its skin this far off theirs - about what the usual ones come to)

    /// <summary>A pair's soft shaft: how far up and down it may swing off where it'd point hard (deg), how loose it is,
    /// and the gap kept from balls and legs (m) - none kept: off. Yours as set.</summary>
    private (float Up, float Down, float Loose, float Gap, bool Clear, float Side, float Out, float Raise) PenisSwingOf(nint actor) {
        if(!actorSettings.Mine(actor)) {
            if(actorSettings.StyleOf(actor) is { Soft.PenisSwing: { } sw }) return (sw.Up, sw.Down, SoftLoose, SoftGap, true, sw.Side, sw.Out, sw.Raise);
        }
        return (Math.Clamp(mainConfig.PenisSwingUp, 0f, 180f), Math.Clamp(mainConfig.PenisSwingDown, 0f, 180f), SoftLoose, SoftGap, true, Math.Clamp(mainConfig.PenisSwingSides, 0f, 180f), Math.Clamp(mainConfig.PenisSoftOut, -5f, 5f), Math.Clamp(mainConfig.PenisSoftUp, -5f, 5f));
    }

    private readonly Vector3[] swingPosed = new Vector3[6], swingAt = new Vector3[6];

    /// <summary>The soft shaft: each stretch of it a damped spring toward where it hangs - pointing that much of the way
    /// to the ground from where it'd point hard - nudged a little as the body speeds up or slows (only that, and capped:
    /// walking about doesn't fling it). Kept within how far it may go toward the upper body and down the legs off where
    /// it'd point hard (the body's own up and down - standing or lying), and off the balls and legs.</summary>
    private const float HardInertia = 0.1f, HardRatio = 0.3f;   // (hard: swung this little by the body speeding up, settling this quickly)

    /// <summary>Whether this one's shaft has its physics on (theirs as they've set it).</summary>
    private bool PenisPhysicsOf(nint actor) =>
        actorSettings.Mine(actor) ? mainConfig.PenisPhysicsOn : actorSettings.StyleOf(actor) is { Soft.PenisPhysicsOn: { } theirs } ? theirs : !actorSettings.SentNone(actor) && mainConfig.PenisPhysicsOn;

    private unsafe void SoftSwing(nint actor, Body body, hkaPose* pose, SoftState s, float eased, float dt, float free, Quaternion rootTurn, bool physics) {
        var toModel = Quaternion.Inverse(rootTurn);
        Span<int> swingBones = stackalloc int[6];
        for(var j = 0; j < 6; j++) {
            swingBones[j] = BoneIndex(body, pose, ErectBones[j]);
            if(swingBones[j] < 0 || !Read(pose, swingBones[j], out swingPosed[j], out _)) { s.ChainOn = false; return; }
        }
        // (as long as it'll be drawn, Customize+ and all: kept off the legs at its model's length, one made longer went through them)
        var longer = shaftsDrawn.Of(actor, 0, Skeletons.Of(pose), swingPosed.Length).Longer;
        // (the body's own up: hips to chest, as posed now)
        int hips = BoneIndex(body, pose, "j_kosi"), chest = BoneIndex(body, pose, "j_sebo_b");
        var bodyUp = Vector3.UnitY;
        if(hips >= 0 && chest >= 0 && Read(pose, hips, out var hipsAt, out _) && Read(pose, chest, out var chestAt, out _)) bodyUp = SafeNormal(chestAt - hipsAt, Vector3.UnitY);
        var ground = Vector3.Transform(-Vector3.UnitY, toModel);
        var (upMost, downMost, _, gap, clear, sideMost, _, _) = PenisSwingOf(actor);
        var range = new JointLimit(default, new(-downMost, upMost), new(-sideMost, sideMost));
        Span<Vector3> hard = stackalloc Vector3[5];
        Span<float> lengths = stackalloc float[5];
        for(var k = 0; k < hard.Length; k++) {
            var link = swingPosed[k + 1] - swingPosed[k];
            hard[k] = SafeNormal(link, Vector3.UnitZ);
            lengths[k] = link.Length() * longer[k];
        }
        dt = Math.Clamp(dt, 0.001f, 1f / 20f);
        if(!s.ChainOn) {
            hard.CopyTo(s.Dir);
            Array.Clear(s.Spin);
            s.ChainOn = true;
        }
        var profile = Swing;
        var hang = eased * profile.Hang;
        var stiff = 400f + (profile.Stiff - 400f) * eased;
        var dampBy = 2f * (HardRatio + (profile.Ratio - HardRatio) * eased) * MathF.Sqrt(stiff);
        // (the body speeding up or slowing: swung the other way - as far as that would tip a weight hanging, scaled)
        var shove = -Vector3.Transform(s.Accel, toModel) * ((HardInertia + (profile.Inertia - HardInertia) * eased) * stiff / LimpGravity);
        var avoid = clear && eased > 0.3f;   // (hard: where the animation puts it)
        var under = avoid ? ShaftUnder(actor, body, pose, s) : default;
        Span<Sweep> obstacles = stackalloc Sweep[4];
        var count = avoid ? SoftObstacles(body, pose, ground, under.IsEmpty, gap, obstacles) : 0;
        var hardAt = swingAt[0] = swingPosed[0];
        Span<Vector3> arc = stackalloc Vector3[6];
        var arced = false;   // (Eve's: one even curve over what's under it - PenisSoftEve.cs)
        if(!under.IsEmpty) {
            // (its root forward and down, the curve bending on from there, its end as far toward the ground as it hangs, off
            // its root's way so the same side of it. On her mesh the last joints carry most of it as one piece, so its end
            // straight down showed as a turn past it)
            var freeLast = SwingLimit(Slerp(hard[0], ground, hang, bodyUp), hard[^1], bodyUp, range);
            ShaftBody(bodyUp, hips >= 0 && Read(pose, hips, out var hipsNow, out _) ? swingPosed[0] - hipsNow : Vector3.Zero);
            // Even when nothing clears, use the highest curve. Keep its root angle for the next search.
            var bend = new ArcBend(ground, upMost * MathF.PI / 180f, ArcRootDown, ArcRootLean, eased, bodyUp, shaftBodyFront);
            arced = PinSolver.ClearArc(swingPosed, lengths, shaftUnderNeed, under, freeLast, ShaftsDrawn.Most,
                arc, bend, ArcAlong, shaftUnderUp, ref s.ArcStart, out _);
        }
        if(!arced) s.ArcStart = float.NaN;
        for(var k = 0; k < 5; k++) {
            var length = lengths[k];
            var e = hard[k];
            var target = arced ? SafeNormal(arc[k + 1] - arc[k], e) : Slerp(e, ground, hang * (0.8f + 0.05f * k), bodyUp);
            var want = SwingLimit(target, e, bodyUp, range);
            var d = s.Dir[k];
            var spin = s.Spin[k];
            if(physics) {
                // (in short steps, however long the frame took: the same swing at any frame rate, none of it shaky at a low one)
                var steps = Math.Clamp((int)MathF.Ceiling(dt * 90f), 1, 6);
                var step = dt / steps;
                for(var i = 0; i < steps; i++) {
                    var pull = (want - d) * stiff - spin * dampBy + (shove - d * Vector3.Dot(shove, d));
                    spin += pull * step;
                    if(spin.Length() > 25f) spin = Vector3.Normalize(spin) * 25f;
                    d = SafeNormal(d + spin * step, want);
                }
            } else {
                // (no physics: it just hangs where it would - eased there, no swing)
                spin = Vector3.Zero;
                d = Slerp(d, want, 1f - MathF.Exp(-dt * 10f), want);
            }
            var kept = SwingLimit(d, e, bodyUp, range);
            if(kept != d) { spin *= 0.3f; softLogLimits++; }   // (at the limit: stopped there, not bounced off it)
            d = kept;
            // (off the balls and legs: pushed out to the gap)
            foreach(ref readonly var obstacle in obstacles[..count]) {
                var tip = swingAt[k] + d * length;
                var push = Clearance.Separate(obstacle, Sweep.Ball(tip), d, obstacle.RadiusA, ambiguous: 0);
                if(push == default || ReachCapsules.Distance(tip, obstacle.A, obstacle.B) <= 1e-5f) continue;
                softLogPushes++;
                d = SafeNormal(tip + push - swingAt[k], d);
                spin *= 0.3f;
            }
            if(!under.IsEmpty) {
                ShaftOffUnder(under, k, swingAt[k], length, hardAt, e, ref d, ref spin);
                hardAt += e * length;
            }
            if(!float.IsFinite(d.X + d.Y + d.Z + spin.X + spin.Y + spin.Z)) { d = e; spin = Vector3.Zero; }
            s.Dir[k] = d;
            s.Spin[k] = spin;
            swingAt[k + 1] = swingAt[k] + d * length;
        }
        if(softLog != null) SoftLogLine(actor, s, eased, dt, free, physics, count, shove, hang, stiff);
        // (the bones turned, base first, so each points at where the next one's swung to)
        for(var k = 0; k < 5; k++) {
            if(!Read(pose, swingBones[k], out var from, out _) || !Read(pose, swingBones[k + 1], out var next, out _)) break;
            var now = next - from;
            var want = swingAt[k + 1] - swingAt[k];
            if(now.LengthSquared() < 1e-10f || want.LengthSquared() < 1e-10f) continue;
            if(Vector3.Dot(Vector3.Normalize(now), Vector3.Normalize(want)) > .99999f) continue;
            var turnBy = TwoBone.Between(now, want);
            if(free < 0.999f) turnBy = Quaternion.Slerp(Quaternion.Identity, turnBy, free);
            RotateSubtree(body, pose, swingBones[k], from, turnBy, softTouched);
        }
    }

    /// <summary>A way the soft shaft and the balls move: how stiff (1/s²), how quickly it settles (0 bouncy - 1 no
    /// bounce), how much the body speeding up swings it, how far it hangs; the balls the same, and how far they go (m).</summary>
    private readonly record struct SwingProfile(float Stiff, float Ratio, float Inertia, float Hang, float BallStiff, float BallRatio, float BallInertia, float BallMost);
    private static readonly SwingProfile Swing = new(160f, 0.18f, 0.45f, 0.9f, 180f, 0.12f, 0.6f, 0.02f);   // (bouncy)
    /// <summary>Someone's balls: on, how far toward the ground (0..1), the most off where they'd hang (deg), how much
    /// lower when soft (m) - a pair's as they've set it, yours as you have.</summary>
    private (bool On, float Droop, float Most, float Lower) BallsOf(nint actor) {
        if(!actorSettings.Mine(actor) && actorSettings.StyleOf(actor)?.Soft.Balls is { } theirs) return theirs;
        if(!actorSettings.Mine(actor) && actorSettings.SentNone(actor)) return (false, 0f, 0f, 0f);
        return (mainConfig.BallPhysics, Math.Clamp(mainConfig.BallDroop, 0f, 100f) / 100f, Math.Clamp(mainConfig.BallDroopMost, 0f, 120f), Math.Clamp(mainConfig.BallLower, 0f, 3f) / 100f);
    }

    /// <summary>How the hips are speeding up (world, smoothed and capped - a jump: started over), for the swings.</summary>
    private unsafe void HipsAccel(nint actor, SoftState s, float dt, ToysOnBodies toysOnBodies) {
        s.Accel = Vector3.Zero;
        if(!Root(actor, out var at, out var turn, out var scale)) return;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var hips = BoneIndex(HandBody(actor), pose, "j_kosi");
        if(hips < 0 || !Read(pose, hips, out var model, out _)) return;
        var world = at + Vector3.Transform(model * scale, turn);
        if(!s.HipsOn || Vector3.Distance(world, s.HipsWas) > 0.5f || !float.IsFinite(s.HipsSpeed.X)) {
            s.HipsWas = world; s.HipsSpeed = Vector3.Zero; s.HipsOn = true;
            return;
        }
        // (by how long the frame really took - a slow one's not counted short, or how fast they go comes out too high and
        // jumps about with the frame rate; a frame much longer than those before it - a hitch: no push made of it)
        var took = Math.Clamp(lastDtReal, 0.001f, 0.5f);
        var hitch = s.HipsTook > 0f && took > s.HipsTook * 1.8f + 0.004f;
        s.HipsTook = s.HipsTook <= 0f ? took : s.HipsTook + (took - s.HipsTook) * 0.2f;
        dt = took;
        var speed = (world - s.HipsWas) / dt;
        var eased = s.HipsSpeed + (speed - s.HipsSpeed) * (1 - MathF.Exp(-dt * 12f));
        var accel = hitch ? Vector3.Zero : (eased - s.HipsSpeed) / dt;
        // (trembling with a toy - quick little tilts of the hips: not what swings it about)
        if(toysOnBodies.Trembles(actor, clock.Elapsed.TotalSeconds)) accel *= 0.15f;
        if(accel.Length() > 12f) accel = Vector3.Normalize(accel) * 12f;
        s.HipsSpeed = eased;
        s.HipsWas = world;
        s.Accel = float.IsFinite(accel.X + accel.Y + accel.Z) ? accel : Vector3.Zero;
    }

    /// <summary>The balls: each one a weight hanging off where its bone is - falling toward the ground as the body lies or
    /// bends (not past a limit off where it'd hang), swinging as the body speeds up or slows, bouncing back; a little
    /// lower when soft.</summary>
    private unsafe void BallSwing(nint actor, SoftState s, float dt) {
        var profile = Swing;
        var (ballsOn, droop, droopMost, lowerBy) = BallsOf(actor);
        if(!ballsOn) { s.BallOn = false; return; }
        if(!Root(actor, out _, out var turn, out var scale)) return;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(actor);
        var hips = BoneIndex(body, pose, "j_kosi");
        if(hips < 0 || !Read(pose, hips, out _, out var hipsTurn)) return;
        var size = MathF.Max(scale.Y, 0.01f);
        var toModel = Quaternion.Inverse(turn);
        dt = Math.Clamp(dt, 0.001f, 1f / 20f);
        // (where they'd hang as the body's posed: the hips' own down, as the skeleton stands - and the ground's way)
        var rest = RestTransform(pose, hips);
        var hang = SafeNormal(Vector3.Transform(Vector3.Transform(-Vector3.UnitY, Quaternion.Inverse(rest.Turn)), hipsTurn), -Vector3.UnitY);
        var ground = Vector3.Transform(-Vector3.UnitY, toModel);
        var most = droopMost * MathF.PI / 180f;
        var want = Slerp(hang, ground, droop, hang);
        var off = MathF.Acos(Math.Clamp(Vector3.Dot(want, hang), -1f, 1f));
        if(off > most) want = Slerp(hang, want, most / off, hang);
        var stiff = profile.BallStiff;
        var damp = 2f * profile.BallRatio * MathF.Sqrt(stiff);
        var shove = -Vector3.Transform(s.Accel, toModel) * (profile.BallInertia * stiff / LimpGravity);
        if(!s.BallOn) { s.BallDir[0] = s.BallDir[1] = want; s.BallSpin[0] = s.BallSpin[1] = Vector3.Zero; s.BallOn = true; }
        softTouched.Clear();
        for(var side = 0; side < 2; side++) {
            var d = s.BallDir[side];
            var spin = s.BallSpin[side];
            // (the two a little out of step)
            var push = shove * (side == 0 ? 1f : 0.85f);
            spin += ((want - d) * stiff - spin * damp + (push - d * Vector3.Dot(push, d))) * dt;
            if(spin.Length() > 30f) spin = Vector3.Normalize(spin) * 30f;
            d = SafeNormal(d + spin * dt, want);
            var swung = MathF.Acos(Math.Clamp(Vector3.Dot(d, hang), -1f, 1f));
            if(swung > most + 0.35f) { d = Slerp(hang, d, (most + 0.35f) / swung, hang); spin *= 0.3f; }
            if(!float.IsFinite(d.X + d.Y + d.Z + spin.X + spin.Y + spin.Z)) { d = want; spin = Vector3.Zero; }
            s.BallDir[side] = d;
            s.BallSpin[side] = spin;
            var turnBy = FromTo(hang, d);
            var lower = lowerBy * Math.Clamp(s.Soft, 0f, 1f) / size;
            s.BallTurn[side] = turnBy;
            s.BallMove[side] = lower > 1e-5f ? d * lower : Vector3.Zero;
            foreach(var name in BallBonesFor(side)) {
                var ball = BoneIndex(body, pose, name);
                if(ball < 0 || !Read(pose, ball, out var ballAt, out _)) continue;
                if(turnBy != Quaternion.Identity) RotateSubtree(body, pose, ball, ballAt, turnBy, softTouched);
                if(lower > 1e-5f) MoveSubtree(body, pose, ball, d * lower, softTouched);
            }
        }
    }

    /// <summary>Model direction relative to the hard one. Pitch (swing Y) can go past straight down.
    /// The sideways angle (swing Z) is measured out of that plane. Both ranges in degrees.</summary>
    private static Vector3 SwingLimit(Vector3 dir, Vector3 e, Vector3 upWay, JointLimit range) {
        var upPerp = upWay - e * Vector3.Dot(upWay, e);
        if(upPerp.LengthSquared() < 1e-6f) upPerp = MathF.Abs(e.X) < 0.9f ? Vector3.Cross(e, Vector3.UnitX) : Vector3.Cross(e, Vector3.UnitZ);
        upPerp = Vector3.Normalize(upPerp);
        var right = Vector3.Normalize(Vector3.Cross(e, upPerp));
        float x = Vector3.Dot(dir, e), y = Vector3.Dot(dir, upPerp), z = Vector3.Dot(dir, right);
        var pitch = MathF.Atan2(y, x);
        var yaw = MathF.Asin(Math.Clamp(z, -1f, 1f));
        var swing = new Vector3(0, pitch, yaw) * (180f / MathF.PI);
        var kept = JointLimits.Clamp(range, swing, default);
        if(kept == swing) return dir;
        if(kept.Y != swing.Y) pitch = kept.Y * MathF.PI / 180f;
        if(kept.Z != swing.Z) yaw = kept.Z * MathF.PI / 180f;
        return Vector3.Normalize(MathF.Cos(yaw) * (MathF.Cos(pitch) * e + MathF.Sin(pitch) * upPerp) + MathF.Sin(yaw) * right);
    }

    /// <summary>Both balls and both upper legs, in model metres. The radii include the room for the shaft.</summary>
    private unsafe int SoftObstacles(Body body, hkaPose* pose, Vector3 down, bool balls, float gap, Span<Sweep> obstacles) {
        var count = 0;
        for(var side = 0; side < 2; side++) {
            var ball = BoneIndex(body, pose, BallBonesFor(side)[0]);
            if(ball < 0) ball = BoneIndex(body, pose, BallBonesFor(side)[1]);
            // (measured: off the ball it is, by the shaft as thick as it is)
            if(balls && MeasuredPosedBall(body, pose, side, out var its, out var shaft)) {
                var off = shaft > 0f ? its.Radius + shaft + SoftOnBall : its.Radius + ShaftRadius + gap;
                obstacles[count++] = Sweep.Ball(its.At, off);
            } else if(balls && ball >= 0 && Read(pose, ball, out var at, out _)) {
                var centre = at + down * 0.022f;
                obstacles[count++] = Sweep.Ball(centre, BallRadius + ShaftRadius + gap);
            }
            int hip = BoneIndex(body, pose, side == 0 ? "j_asi_a_l" : "j_asi_a_r"), knee = BoneIndex(body, pose, side == 0 ? "j_asi_b_l" : "j_asi_b_r");
            if(hip >= 0 && knee >= 0 && Read(pose, hip, out var hipAt, out _) && Read(pose, knee, out var kneeAt, out _))
                obstacles[count++] = new(hipAt, kneeAt, ThighRadius + ShaftRadius + gap, ThighRadius + ShaftRadius + gap);
        }
        return count;
    }

    /// <summary>Which of a shaft bone's own axes runs along the shaft (to the next one) - as the skeleton rests.</summary>
    private unsafe int SoftAlongAxis(Body body, hkaPose* pose, int k) {
        var kept = Skeletons.Of(pose).SoftAxes;
        if(kept.TryGetValue(k, out var axis)) return axis;
        axis = -1;
        int b = BoneIndex(body, pose, ErectBones[k]), next = BoneIndex(body, pose, ErectBones[k + 1]);
        if(b >= 0 && next >= 0) {
            var rest = RestTransform(pose, b);
            var restNext = RestTransform(pose, next);
            var along = restNext.At - rest.At;
            if(along.LengthSquared() > 1e-10f) {
                var local = Vector3.Abs(Vector3.Transform(Vector3.Normalize(along), Quaternion.Inverse(rest.Turn)));
                axis = local.X >= local.Y && local.X >= local.Z ? 0 : local.Y >= local.Z ? 1 : 2;
            }
        }
        return kept[k] = axis;
    }

    /// <summary>Both balls made bigger or smaller (round where each hangs from) - with all that hangs off them.</summary>
    internal static unsafe void ScaleBalls(Body body, hkaPose* pose, float by) {
        if(MathF.Abs(by - 1f) < 1e-4f || !float.IsFinite(by)) return;
        for(var side = 0; side < 2; side++)
            foreach(var name in BallBonesFor(side)) {
                var i = BoneIndex(body, pose, name);
                if(i < 0 || i >= pose->ModelPose.Length) continue;
                var root = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(root == null) continue;
                var pivot = ToVector(root->Translation);
                foreach(var index in Subtree(body, pose, i)) {
                    var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                    if(bone == null) continue;
                    var at = pivot + (ToVector(bone->Translation) - pivot) * by;
                    bone->Translation.X = at.X; bone->Translation.Y = at.Y; bone->Translation.Z = at.Z;
                    bone->Scale.X *= by; bone->Scale.Y *= by; bone->Scale.Z *= by;
                }
            }
    }

    internal void PenisSoftState(StringBuilder text, Settings config) {
        text.Append(CultureInfo.InvariantCulture, $",\"pb\":[{(config.BallPhysics ? 1 : 0)},{Math.Clamp(config.BallDroop, 0f, 100f):0},{Math.Clamp(config.BallDroopMost, 0f, 120f):0},{Math.Clamp(config.BallLower, 0f, 3f):0.##}],\"pp\":{(config.PenisPhysicsOn ? 1 : 0)}");
        if(penisSoftSent >= 0f) text.Append(CultureInfo.InvariantCulture, $",\"ps\":{MathF.Round(penisSoftSent * 20f) / 20f:0.##}");
        text.Append(CultureInfo.InvariantCulture, $",\"pd\":[{(config.PenisSoftens ? 1 : 0)},{(config.BallsShrink ? 1 : 0)},{(penisHeldSoft ? 1 : 0)},{penisHardCount},0,1,{Math.Clamp(config.PenisSwingUp, 0f, 180f):0},{Math.Clamp(config.PenisSwingDown, 0f, 180f):0},1,{Math.Clamp(config.PenisSwingSides, 0f, 180f):0},{Math.Clamp(config.PenisSoftOut, -5f, 5f):0.##},{Math.Clamp(config.PenisSoftUp, -5f, 5f):0.##}]");
    }

    internal static void ReceivePenisSoft(RemotePlayer remote, JsonElement d) {
        var ok = d.TryGetProperty("pd", out var p) && p.ValueKind == JsonValueKind.Array && p.GetArrayLength() >= 2 && p.EnumerateArray().All(v => v.ValueKind == JsonValueKind.Number);
        remote.Soft.PenisSoft = ok && p[0].TryGetInt32(out var a) && p[1].TryGetInt32(out var b) ? (a != 0, b != 0) : null;
        remote.Soft.PenisHeldSoft = ok && p.GetArrayLength() >= 4 && p[2].TryGetInt32(out var held) && held != 0;
        if(ok && p.GetArrayLength() >= 4 && p[3].TryGetInt32(out var hard)) remote.Soft.PenisHardCount = hard;
        remote.Soft.PenisSoftNow = d.TryGetProperty("ps", out var sn) && sn.ValueKind == JsonValueKind.Number && sn.TryGetSingle(out var soft) && float.IsFinite(soft) ? Math.Clamp(soft, 0f, 1f) : null;
        remote.Soft.PenisSoftTransfer = ok && remote.Soft.PenisSoftNow != null && d.TryGetProperty("pst", out var spacing) && spacing.ValueKind == JsonValueKind.Number && spacing.TryGetInt32(out var keeps) && keeps == 1;
        remote.Soft.Balls = d.TryGetProperty("pb", out var pb) && pb.ValueKind == JsonValueKind.Array && pb.GetArrayLength() == 4 && pb.EnumerateArray().All(v => v.ValueKind == JsonValueKind.Number) &&
                       pb[0].TryGetInt32(out var bOn) && pb[1].TryGetSingle(out var bDroop) && pb[2].TryGetSingle(out var bMost) && pb[3].TryGetSingle(out var bLower) && float.IsFinite(bDroop + bMost + bLower)
            ? (bOn != 0, Math.Clamp(bDroop, 0f, 100f) / 100f, Math.Clamp(bMost, 0f, 120f), Math.Clamp(bLower, 0f, 3f) / 100f) : null;
        remote.Soft.PenisPhysicsOn = d.TryGetProperty("pp", out var pp) && pp.ValueKind == JsonValueKind.Number && pp.TryGetInt32(out var ppOn) ? ppOn != 0 : null;
        remote.Soft.PenisSwing = null;
        if(ok && p.GetArrayLength() >= 9 && p[4].TryGetSingle(out var gap) && p[5].TryGetInt32(out var keep) && p[6].TryGetSingle(out var up) &&
           p[7].TryGetSingle(out var down) && p[8].TryGetSingle(out var loose) && float.IsFinite(gap + up + down + loose)) {
            var lean = p.GetArrayLength() >= 10 && p[9].TryGetSingle(out var l) && float.IsFinite(l) ? Math.Clamp(l, 0f, 180f) : 35f;
            var outCm = p.GetArrayLength() >= 12 && p[10].TryGetSingle(out var o) && float.IsFinite(o) ? Math.Clamp(o, -5f, 5f) : 0f;
            var raiseCm = p.GetArrayLength() >= 12 && p[11].TryGetSingle(out var r) && float.IsFinite(r) ? Math.Clamp(r, -5f, 5f) : 0f;
            remote.Soft.PenisSwing = (Math.Clamp(up, 0f, 180f), Math.Clamp(down, 0f, 180f), Math.Clamp(loose, 0.1f, 2f), lean, outCm, raiseCm);
        }
    }
}

internal sealed partial class Rig {
    internal readonly Dictionary<int, int> SoftAxes = new();                // (SoftAlongAxis)
}
