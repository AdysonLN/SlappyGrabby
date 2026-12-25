using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Hard and soft: a shaft firms up as it's touched - each stroke and slap (yours or anyone's hand on it), in someone,
// stroked; and as its owner's turned on (their holes or mouth used, their hand on someone else) - and once hard stays that way a good while (4 to 7 minutes) left alone, then goes soft again, slowly. After
// coming it goes soft, and only firms again after 30 to 60 s more of it. /slappy soft, /slappy hard set yours. The
// balls throb as it shoots (Climax.cs' throbs) and draw in after, back over 3 minutes (or a new zone). Yours is worked
// out here and sent (how soft it is now): the others show yours as you have it. Someone without the plugin: worked out
// here from what's seen.
public sealed partial class Plugin {
    private const float SoftenFor = 25f;         // (s: soft after coming, over this long)
    private const float BallsBackAfter = 180f;   // (s: the balls back as they were)
    private const float RestsOver = 90f;         // (s: then soft, over this long)
    // (each ball's bones - both, whichever the body has: the penis models weight the balls to iv_kougan, some bodies to
    // the physics one)
    private static readonly string[][] BallBoneNames = { new[] { "iv_kougan_l", "iv_kintama_phys_l" }, new[] { "iv_kougan_r", "iv_kintama_phys_r" } };

    internal sealed class SoftState {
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
        public float Long;                          // (Eve's: how much longer it's drawn than its model, and how thick round each joint, Customize+ and all - 0: not measured yet)
        public readonly float[] WideAt = new float[ErectBones.Length];
        public readonly int[] BallIndex = { -1, -1, -1, -1 };   // (...and each ball bone (BallBoneNames, side by side): its scale as we left it, how much bigger it's drawn)
        public readonly float[] BallLeft = new float[4], BallAfter = new float[4];
        public readonly Quaternion[] BallTurn = { Quaternion.Identity, Quaternion.Identity };   // (each ball's swing as last put on: turned, moved - model)
        public readonly Vector3[] BallMove = new Vector3[2];
        public float Shape, Across = 1f;   // (Eve's: how long for its width it's drawn, against its model - 0: not measured yet; how thick it is now, against hard - PenisSoftEve.cs)
        public bool Stroked;         // (stroked since it came)
        public bool Spent, Held;     // (came: firms up only after a while more of it - /slappy soft: kept soft)
        public readonly Vector3[] Dir = new Vector3[5], Spin = new Vector3[5];   // (the soft shaft: each stretch's way, and how fast it's turning - the body's own space)
        public bool ChainOn, Seen;
        public Vector3 BendWay;   // (bent off someone's body, as one piece: which way its tip goes, by how far - radians, the body's own space)
        // (bent off someone's body: each joint's own bend - the body's own space; and what that comes to at each stretch, this frame and last)
        public readonly Quaternion[] Bend = { Quaternion.Identity, Quaternion.Identity, Quaternion.Identity, Quaternion.Identity, Quaternion.Identity };
        public readonly Quaternion[] BendNow = { Quaternion.Identity, Quaternion.Identity, Quaternion.Identity, Quaternion.Identity, Quaternion.Identity };
        public readonly Quaternion[] BendWas = { Quaternion.Identity, Quaternion.Identity, Quaternion.Identity, Quaternion.Identity, Quaternion.Identity };
    }
    private SoftState? mySoft;   // (yours: kept through zone changes)
    private volatile nint[] softNearby = Array.Empty<nint>();   // (the players near the camera - the UI's, a second old at most)
    private DateTime softNearbyAt;

    /// <summary>(UI) The players near the camera, now and then: their shafts soft unless touched.</summary>
    private void SoftNearbyUpdate() {
        if((DateTime.UtcNow - softNearbyAt).TotalSeconds < 1) return;
        softNearbyAt = DateTime.UtcNow;
        if(!config.Enabled || (!config.PenisRests && !Client.IsGPosing) || !CameraPosition(out var camera)) { softNearby = Array.Empty<nint>(); return; }
        var found = new List<(nint, float)>();
        foreach(var obj in Objects) {
            if(obj.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc || obj.Address == 0) continue;
            if(Client.IsGPosing && (obj.ObjectIndex < 200 || IsStandIn(obj.Address))) continue;   // (GPose: the actors posed there - not the world's hidden behind it)
            var far = Vector3.Distance(camera, obj.Position);
            if(far < PosedWithin) found.Add((obj.Address, far));
        }
        softNearby = found.OrderBy(f => f.Item2).Take(16).Select(f => f.Item1).ToArray();
    }
    private const float ArouseBreast = 0.03f;   // (...a hand on a breast or a cheek of theirs: each - both held, as a hole in use)
    private const float ArouseSlap = 0.09f, ArouseSlapping = 0.03f;   // (a slap on a breast or a cheek: at once - whose it is, and whose hand)
    private const float ArouseTouching = 0.012f;   // (...and the one whose hand it is, on someone else's breast, cheek or shaft: slower)
    private const float ArouseToy = 0.1f;        // (...a toy in them or buzzing on them: a second's worth)
    private const float ArouseTaking = 0.06f, ArouseGiving = 0.035f;   // (turned on: a hole / the mouth used, a hand on someone - a second's worth)
    private const float FirmByStrokes = 0.1f, FirmBySlaps = 0.7f;   // (how fast it firms: strokes and holding it, slaps - against as first made)
    private const float SoftLoose = 2f;          // (soft: how loose it hangs and swings)
    private const float SoftGap = 0.02f;         // (m: kept this far off the balls and legs)
    private const float SoftLength = 0.55f;      // (soft all the way: this long, against hard)
    private double softLoggedAt;
    private volatile bool penisHeldSoft;         // (/slappy soft: yours kept soft - till /slappy hard)
    private int penisHardCount;                  // (/slappy hard: sent)
    private volatile float penisSoftSent = -1f;  // (yours: how soft it's going - sent, -1 not known yet)
    private readonly System.Collections.Concurrent.ConcurrentQueue<nint> softHard = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<nint> softSnapHard = new();   // (hard at once - no easing: lining up for a hole)
    private readonly HashSet<nint> softInHoleWas = new();   // (last frame: who had theirs in a hole's DPS)
    private readonly Dictionary<nint, SoftState> softStates = new();   // (the bone update's)
    private readonly System.Collections.Concurrent.ConcurrentQueue<nint> softCame = new();
    private readonly HashSet<int> softTouched = new();
    private readonly Dictionary<HandHold, (float GripT, bool Slapped)> softHands = new();   // (each hand on a shaft: where it was along it, its slap counted)

    /// <summary>An actor with settings of its own (GPose's, or one of yours out of it) kept soft by them.</summary>
    private bool ActorPermaSoft(nint actor) => SceneMode && gposeSettings.TryGetValue(actor, out var own) && own.PenisPermaSoft;

    private (bool Softens, bool Shrinks) PenisSoftOf(nint actor) {
        if(MineFor(actor)) return (config.PenisSoftens, config.BallsShrink);
        if(StyleFor(actor)?.PenisSoft is { } theirs) return theirs;
        if(PairSentNone(actor)) return (false, false);
        return (config.PenisSoftens, config.BallsShrink);
    }

    /// <summary>/slappy soft: yours goes soft now (touched, it firms up again as ever).</summary>
    // (once: soft now - not kept soft; touched or turned on, it firms up again as ever)
    internal void PenisGoSoft() { penisHeldSoft = false; if(SelfActor() is { } me) softSoft.Enqueue(me.Address); }
    private readonly System.Collections.Concurrent.ConcurrentQueue<nint> softSoft = new();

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
                    if(key != keep && key != actor && RemoteFor(key) == null) softStates.Remove(key);
            }
            // (first seen: soft - firms up once touched)
            softStates[actor] = s = new SoftState { TouchedAt = now };
            if(actor == (SelfActor()?.Address ?? 0) && !GposePuppetOn) mySoft = s;
        }
        return s;
    }

    /// <summary>(Render, before the climax's throbs.) Everyone's shaft: how hard - touched, left alone, come.</summary>
    private unsafe void ApplyPenisSoft() {
        // (a new zone: everyone's as they were)
        // (a new zone: the others' started over - yours kept as it was, hard or soft, and sent on)
        var now = clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        var me = SelfActor()?.Address ?? 0;
        var phase = Time("soft: 1 who, touches");
        if(Client.TerritoryType != softTerritory) {
            softTerritory = Client.TerritoryType;
            softStates.Clear();
            softHands.Clear();
        }
        // (GPose with someone targeted: "you" is whoever's targeted - yours not handed on to each of them in turn)
        if(me != 0 && mySoft != null && !GposePuppetOn && (!softStates.TryGetValue(me, out var mine) || mine != mySoft)) {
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
            if(++s.Cums >= Math.Clamp(SettingsFor(who).PenisSoftAfterCums, 1, 10)) {
                s.Cums = 0; s.SpentAt = now; s.Stim = 0f; s.Spent = true;
                s.FirmAfter = 10f + random.NextSingle() * 10f;
                s.Stroked = false;
            }
        }
        // (a hole's DPS - mouth, anus, pussy - starting with theirs, or lining up for one: hard at once, as it'll be
        // lined up and go in by its hard shape. A hand's starts as it is)
        var inHoleNow = new HashSet<nint>();
        foreach(var (from, on, which, _) in dpsNow) if(!DpsHand(which) && !OralLicked(from, on, which)) inHoleNow.Add(from);   // (licked: no shaft there)
        foreach(var a in inHoleNow) if(!softInHoleWas.Contains(a)) softSnapHard.Enqueue(a);
        softInHoleWas.Clear(); softInHoleWas.UnionWith(inHoleNow);
        while(softSnapHard.TryDequeue(out var snap)) {
            var f = SoftStateOf(snap, now);
            f.Hard = 1f; f.Soft = 0f; f.Spent = false; f.Stroked = false; f.Stim = 0f; f.Held = false; f.TouchedAt = now;
        }
        while(softHard.TryDequeue(out var firm)) {
            var f = SoftStateOf(firm, now);
            f.Hard = 1f; f.Spent = false; f.TouchedAt = now; f.Held = false;
            if(LoggingOn) Log.Warning("[soft] /slappy hard: hard");
        }
        while(softSet.TryDequeue(out var setTo)) {
            var f = SoftStateOf(setTo.Actor, now);
            f.Hard = setTo.Hard; f.Spent = false; f.Held = false; f.TouchedAt = now;
        }
        while(softSoft.TryDequeue(out var limp)) {
            var f = SoftStateOf(limp, now);
            f.Hard = 0f; f.Spent = false; f.Held = false; f.Cums = 0;
            if(LoggingOn) Log.Warning($"[soft] /slappy soft: held soft (dynamic penis {(SettingsFor(limp).PenisRests ? "on" : "off")}, shaft {PenisModeOf(limp)} - 0 erect, 1 flaccid, -1 none)");
        }
        // (yours and your pairs': always kept track of - the rest once touched or come)
        if(me != 0) SoftStateOf(me, now).Held = penisHeldSoft;
        foreach(var remote in remotes.Values) if(remote.Owner != 0 && remote.Owner != me) SoftStateOf(remote.Owner, now);
        // (nobody else's touched outside GPose - a pair's is as they have it set up, sent; in GPose, the actors you pose:
        // as you've set them)
        if(Client.IsGPosing) { foreach(var near in softNearby) if(softStates.Count < 24 && near != me && GposePenisOn(near)) SoftStateOf(near, now); }
        // (...and, out of it, actors of your own - Actors.cs: as you've set each)
        // (never crowded out by the pairs about: a handful at most)
        else foreach(var actor in actorAddresses) if(GposePenisOn(actor) || ActorPermaSoft(actor)) SoftStateOf(actor, now);
        // (each hand on a shaft - yours or anyone's: a stroke's worth of sliding along it, or a slap, makes it harder)
        var touches = new Dictionary<nint, float>();
        void Hand(HandHold? hold) {
            if(hold == null || hold.Releasing || hold.Finger || hold.Pat || hold.Zone < 0 || hold.Zone >= ZoneDef.All.Length || ZoneDef.All[hold.Zone].Kind != ZoneKind.Penis) return;
            softHands.TryGetValue(hold, out var was);
            var gain = 0.03f * dt * FirmByStrokes;   // (just held: slowly)
            if(hold.Slap) { if(!was.Slapped) gain += 0.12f * FirmBySlaps; }
            else if(was.GripT > 0f) gain += MathF.Min(MathF.Abs(hold.GripT - was.GripT), 0.2f) * 0.35f * FirmByStrokes;   // (a stroke - base to tip and back, ~0.8 along)
            softHands[hold] = (hold.GripT, hold.Slap || was.Slapped);
            touches[hold.Actor] = (touches.TryGetValue(hold.Actor, out var t) ? t : 0f) + gain;
        }
        foreach(var h in hands) Hand(h);
        foreach(var remote in remotes.Values) foreach(var h in remote.Hands) Hand(h);
        foreach(var set in gposeHands.Values) foreach(var h in set) Hand(h);
        if(softHands.Count > 16) foreach(var old in softHands.Keys.Where(k => k.Releasing).ToList()) softHands.Remove(old);
        if(softHands.Count > 48) softHands.Clear();
        foreach(var (_, on, _, finger) in handStrokesNow) if(!finger) touches[on] = (touches.TryGetValue(on, out var t) ? t : 0f) + 0.05f * dt * FirmByStrokes;
        // (turned on: their own holes or mouth in use, or their hand on someone else - it firms up too, a bit slower than touched)
        var aroused = new Dictionary<nint, float>();
        void Arouse(nint a, float rate) { if(a != 0) aroused[a] = (aroused.TryGetValue(a, out var t) ? t : 0f) + rate * dt; }
        foreach(var (from, on, which, _) in dpsNow) {
            if(from == on) continue;
            if(DpsHand(which)) Arouse(on, ArouseGiving);                                       // (their hand on a shaft)
            else if(OralLicked(from, on, which)) { Arouse(from, ArouseTaking); Arouse(on, ArouseGiving); }   // (licked / licking)
            else Arouse(on, ArouseTaking);                                                     // (a hole or the mouth in use)
        }
        foreach(var (from, on, _, _) in handStrokesNow) if(from != on) Arouse(from, ArouseGiving);   // (stroking, fingering someone)
        // (a toy: in them, or the wand on them anywhere - turned on; on the shaft or the balls - touched. A remote's toys buzzing on them: turned on)
        foreach(var (toyOn, toySpot) in ToyboxTaken()) {
            if(toySpot == ToySpotShaft) touches[toyOn] = (touches.TryGetValue(toyOn, out var hadToy) ? hadToy : 0f) + ArouseToy * dt;
            else Arouse(toyOn, ArouseToy);
        }
        foreach(var run in toyRuns) if(run.Active && run.Most > 0.03f) Arouse(run.Receiver, ArouseToy * Math.Clamp(run.Most * 1.5f, 0.3f, 1f));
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
                    softHands[hold] = (hold.GripT, true);
                    if(hold.Actor != 0) aroused[hold.Actor] = (aroused.TryGetValue(hold.Actor, out var had) ? had : 0f) + ArouseSlap;
                    if(whose != 0 && whose != hold.Actor) aroused[whose] = (aroused.TryGetValue(whose, out var gave) ? gave : 0f) + ArouseSlapping;
                }
                return;
            }
            if(kind is ZoneKind.Breasts or ZoneKind.Butt or ZoneKind.Balls) Arouse(hold.Actor, ArouseBreast);
            if(kind is ZoneKind.Breasts or ZoneKind.Butt or ZoneKind.Balls or ZoneKind.Penis && whose != 0 && whose != hold.Actor) Arouse(whose, ArouseTouching);
        }
        foreach(var h in hands) Breast(h, me);
        foreach(var remote in remotes.Values) foreach(var h in remote.Hands) Breast(h, remote.Owner);
        foreach(var (holder, set) in gposeHands) foreach(var h in set) Breast(h, holder);
        List<nint>? gone = null;
        Phase(ref phase, "soft: 2 each shaft");
        foreach(var (actor, s) in softStates) {
            if(!ObjectAlive(actor) || DrawnLalafell(actor)) { (gone ??= new()).Add(actor); continue; }
            // (GPose: an actor's only while it has it on - its own, or yours on your own character there)
            // (...and an actor of your own, out of it: the same)
            if((Client.IsGPosing || IsActor(actor)) && actor != me && RemoteFor(actor) == null && !GposePenisOn(actor) && !ActorPermaSoft(actor)) { (gone ??= new()).Add(actor); continue; }
            var (softens, shrinks) = PenisSoftOf(actor);
            var after = (float)(now - s.CameAt - ClimaxLength);
            var spentFor = (float)(now - s.SpentAt - ClimaxLength);
            var inside = false;
            var inUse = false;
            foreach(var (from, on, which, _) in dpsNow)
                if(from == actor) {
                    inUse = true;
                    if(which == 2 || (holeStates.TryGetValue((on, which), out var h) && now - h.Seen < 0.2 && h.Want > 0.05f)) inside = true;
                }
            var direct = (touches.TryGetValue(actor, out var tt) ? tt : 0f) + (inUse ? 0.08f * dt : 0f);
            var touch = direct + (aroused.TryGetValue(actor, out var ta) ? ta : 0f);
            if(touch > 0f) s.TouchedAt = now;
            // (/slappy soft: kept soft - till /slappy hard, or a hand on it / it going in somewhere; being turned on isn't enough)
            if(actor == me && s.Held && direct > 0f) {
                penisHeldSoft = false; s.Held = false; if(!inUse) s.Hard = 0f;
                if(LoggingOn) Log.Warning($"[soft] yours let go of soft: {(inUse ? "it went in somewhere" : "a hand on it")}");
            }
            // (yours, now and then: how hard, and why)
            if(actor == me && LoggingOn && now - softLoggedAt > 2) {
                softLoggedAt = now;
                Log.Warning($"[soft] yours: hard {s.Hard:0.00}, shown soft {s.Soft:0.00}, held soft {s.Held}, spent {s.Spent}, touched {direct / dt:0.000}/s, turned on {(touch - direct) / dt:0.000}/s, in use {inUse}, dynamic {SettingsFor(actor).PenisRests}, shaft {PenisModeOf(actor)}, Eve's {WornParts(actor).EveShaft}, drawn long for its width x{s.Shape:0.00}, soft x{s.Across:0.00} as thick");
            }
            if(LoggingOn && IsActor(actor) && now - s.Logged > 2) {
                s.Logged = now;
                var set = SettingsFor(actor);
                Log.Warning($"[soft] actor {actor:X}: hard {s.Hard:0.00}, shown soft {s.Soft:0.00}, in use {inUse}, own settings {gposeSettings.ContainsKey(actor)}, dynamic {set.PenisRests}, physics {set.PenisPhysicsOn}, perma {ActorPermaSoft(actor)}, shaft {PenisModeOf(actor)} (0 erect, 1 flaccid, -1 none), skin read {(skins.TryGetValue(actor, out var cl) && cl.Done)}");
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
                s.Hard = SettingsFor(actor).PenisRests ? MathF.Min(1f, s.Hard + touch) : 1f;   // (not dynamic: hard but for coming)
                // (left alone a good while: goes soft, slowly)
                var idle = (float)(now - s.TouchedAt);
                if(SettingsFor(actor).PenisRests && idle > Math.Clamp(SettingsFor(actor).PenisStaysHard, 0.5f, 60f) * 60f) s.Hard = MathF.Max(0f, s.Hard - dt / RestsOver);
            }
            // (perma soft: soft whatever - yours, or an actor's with settings of its own)
            // (an actor of yours: dynamic turned on for it - soft there and then; turned off - hard at once, come or not)
            var ownActor = IsActor(actor);
            if(ownActor) {
                var rests = SettingsFor(actor).PenisRests;
                if(s.RestsWas is { } was && was != rests) {
                    if(rests) { if(!inUse) { s.Hard = 0f; s.Soft = 1f; } }
                    else { s.Hard = 1f; s.Spent = false; s.Cums = 0; s.Soft = 0f; }
                }
                s.RestsWas = rests;
            }
            var permaSoft = MineFor(actor) ? mainConfig.PenisPermaSoft : ActorPermaSoft(actor);
            var want = s.Held || permaSoft ? 1f : 1f - s.Hard;
            // (tapped - a hand picked to tap it: with dynamic or perma soft on, it goes all soft for it and stays so)
            if(PatTapped(actor) && (permaSoft || SettingsFor(actor).PenisRests)) { want = 1f; s.Hard = 0f; }
            // (...and first seen - just made: as it is from the start, not easing over from hard)
            if(ownActor && !s.Seen) s.Soft = want;
            if(actor == me) penisSoftSent = want;
            // (a pair's own, sent: shown as they have it)
            else if(RemoteFor(actor) is { PenisSoftNow: { } theirs }) {
                want = theirs;
                if(!s.Seen) s.Soft = theirs;   // (first seen - a new zone: as they have it, not easing over from hard)
            }
            // (anyone else - a pair whose plugin doesn't send it, someone who's no pair: left as their model has it)
            else if(!Client.IsGPosing && !IsActor(actor)) want = 0f;
            s.Seen = true;
            s.Soft += (want - s.Soft) * (1 - MathF.Exp(-dt * (want < s.Soft ? 1.2f : 1.5f)));
            // (in someone: the shaft goes where it's put - the droop eased off, not snapped)
            s.InBlend += ((inside ? 1f : 0f) - s.InBlend) * (1 - MathF.Exp(-dt * 6f));
            var shrinkWant = !shrinks || after < 0f ? 0f : after < 10f ? after / 10f : MathF.Max(0f, 1f - (after - 10f) / (BallsBackAfter - 10f));
            s.Shrink += (shrinkWant - s.Shrink) * (1 - MathF.Exp(-dt * 0.6f));
            // (far off, off the screen - or no penis on them at all: nothing to pose)
            if(FarFromCamera(actor) || PenisModeOf(actor) == PenisNone) { s.HipsOn = false; continue; }
            HipsAccel(actor, s, dt);
            try { SoftPose(actor, s, s.Soft * (1f - s.InBlend), s.Shrink, dt, 1f - s.InBlend); if(s.Soft > 0.01f) SoftGrips(actor); }
            catch(Exception ex) { Log.Warning($"[soft] {ex.Message}"); (gone ??= new()).Add(actor); }
            try { BallSwing(actor, s, dt); }
            catch(Exception ex) { Log.Warning($"[soft] {ex.Message}"); (gone ??= new()).Add(actor); }
        }
        if(gone != null) foreach(var who in gone) softStates.Remove(who);
        PhaseEnd(ref phase);
    }

    private readonly List<Vector3> softGripPoints = new();

    /// <summary>Hands on a soft shaft: where they hold it taken from it as it hangs now (this frame, before the hands are
    /// put) - so a stroke runs along it, not along where it'd be hard.</summary>
    private unsafe void SoftGrips(nint actor) {
        if(PenisModeOf(actor) != PenisErect || PropShaftOf(actor) != null || !Root(actor, out var at, out var turn, out var scale)) return;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var body = HandBody(actor);
        softGripPoints.Clear();
        foreach(var name in ErectBones) {
            var i = BoneIndex(body, pose, name);
            if(i < 0 || !Read(pose, i, out var p, out _)) return;
            softGripPoints.Add(at + Vector3.Transform(p * scale, turn));
        }
        var total = 0f;
        for(var i = 1; i < softGripPoints.Count; i++) total += Vector3.Distance(softGripPoints[i - 1], softGripPoints[i]);
        if(total < 1e-4f) return;
        void Fit(HandHold? hold) {
            if(hold == null || hold.Actor != actor || hold.Finger || hold.Zone < 0 || hold.Zone >= ZoneDef.All.Length || ZoneDef.All[hold.Zone].Kind != ZoneKind.Penis) return;
            if(!ShaftCurveAt(softGripPoints, hold.GripT, out var gripAt, out var gripDir)) return;
            hold.GripPointWorld = gripAt;
            hold.ShaftDirWorld = gripDir;
            hold.ChainBase = softGripPoints[0];
            hold.ChainTip = softGripPoints[^1];
            hold.ShaftLength = total;
            hold.RestDirWorld = SafeNormal(softGripPoints[^1] - softGripPoints[0], gripDir);
            hold.HasChain = true;
        }
        foreach(var h in hands) Fit(h);
        foreach(var remote in remotes.Values) foreach(var h in remote.Hands) Fit(h);
        foreach(var set in gposeHands.Values) foreach(var h in set) Fit(h);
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
        if(PenisModeOf(actor) == PenisErect) {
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
            // (hard or soft, it moves - hard: a little, stiffly - eased off while it's in someone)
            var physics = PenisPhysicsOf(actor);
            if(free >= 0.01f && (physics || eased > 0.002f || CollideAnyNear(actor))) SoftSwing(actor, body, pose, state, eased, dt, free, physics);
            else state.ChainOn = false;   // (not swung: started over from where it is, next time)
            var thin = 1f - 0.08f * soft;
            if(WornParts(actor).EveShaft) SoftThinEve(body, pose, state, soft >= 0.002f ? eased : 0f, soft >= 0.002f ? length : 1f, free);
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
    private readonly List<(Vector3 A, Vector3 B, float R, float R2)> softObstacles = new();   // (a rounded stick: as thick as R at A, R2 at B)

    /// <summary>A pair's soft shaft: how far up and down it may swing off where it'd point hard (deg), how loose it is,
    /// and the gap kept from balls and legs (m) - none kept: off. Yours as set.</summary>
    private (float Up, float Down, float Loose, float Gap, bool Clear, float Side, float Out, float Raise) PenisSwingOf(nint actor) {
        if(!MineFor(actor)) {
            if(StyleFor(actor) is { PenisSwing: { } sw }) return (sw.Up, sw.Down, SoftLoose, SoftGap, true, sw.Side, sw.Out, sw.Raise);
        }
        return (Math.Clamp(config.PenisSwingUp, 0f, 180f), Math.Clamp(config.PenisSwingDown, 0f, 180f), SoftLoose, SoftGap, true, Math.Clamp(config.PenisSwingSides, 0f, 180f), Math.Clamp(config.PenisSoftOut, -5f, 5f), Math.Clamp(config.PenisSoftUp, -5f, 5f));
    }

    private readonly Vector3[] swingPosed = new Vector3[6], swingAt = new Vector3[6];
    private readonly int[] swingBones = new int[6];

    /// <summary>The soft shaft: each stretch of it a damped spring toward where it hangs - pointing that much of the way
    /// to the ground from where it'd point hard - nudged a little as the body speeds up or slows (only that, and capped:
    /// walking about doesn't fling it). Kept within how far it may go toward the upper body and down the legs off where
    /// it'd point hard (the body's own up and down - standing or lying), and off the balls and legs.</summary>
    private const float HardInertia = 0.1f, HardRatio = 0.3f;   // (hard: swung this little by the body speeding up, settling this quickly)

    /// <summary>Whether this one's shaft has its physics on (theirs as they've set it).</summary>
    private bool PenisPhysicsOf(nint actor) =>
        MineFor(actor) ? config.PenisPhysicsOn : StyleFor(actor) is { PenisPhysicsOn: { } theirs } ? theirs : !PairSentNone(actor) && config.PenisPhysicsOn;

    private unsafe void SoftSwing(nint actor, Body body, hkaPose* pose, SoftState s, float eased, float dt, float free, bool physics = true) {
        if(!Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return;
        var size = MathF.Max(rootScale.Y, 0.01f);
        var toModel = Quaternion.Inverse(rootTurn);
        for(var j = 0; j < 6; j++) {
            swingBones[j] = BoneIndex(body, pose, ErectBones[j]);
            if(swingBones[j] < 0 || !Read(pose, swingBones[j], out swingPosed[j], out _)) { s.ChainOn = false; return; }
        }
        // (the body's own up: hips to chest, as posed now)
        int hips = BoneIndex(body, pose, "j_kosi"), chest = BoneIndex(body, pose, "j_sebo_b");
        var bodyUp = Vector3.UnitY;
        if(hips >= 0 && chest >= 0 && Read(pose, hips, out var hipsAt, out _) && Read(pose, chest, out var chestAt, out _)) bodyUp = SafeNormal(chestAt - hipsAt, Vector3.UnitY);
        var ground = Vector3.Transform(-Vector3.UnitY, toModel);
        var (upMost, downMost, loose, gap, clear, sideMost, _, _) = PenisSwingOf(actor);
        float up = upMost * MathF.PI / 180f, low = downMost * MathF.PI / 180f, side = sideMost * MathF.PI / 180f;
        dt = Math.Clamp(dt, 0.001f, 1f / 20f);
        if(!s.ChainOn) {
            for(var k = 0; k < 5; k++) { s.Dir[k] = SafeNormal(swingPosed[k + 1] - swingPosed[k], Vector3.UnitZ); s.Spin[k] = Vector3.Zero; }
            s.ChainOn = true;
            for(var k = 0; k < 5; k++) s.Bend[k] = s.BendNow[k] = s.BendWas[k] = Quaternion.Identity;
            s.BendWay = Vector3.Zero;
        }
        var profile = Swing;
        var hang = eased * profile.Hang;
        var stiff = 400f + (profile.Stiff - 400f) * eased;
        var dampBy = 2f * (HardRatio + (profile.Ratio - HardRatio) * eased) * MathF.Sqrt(stiff);
        // (the body speeding up or slowing: swung the other way - as far as that would tip a weight hanging, scaled)
        var shove = -Vector3.Transform(s.Accel, toModel) * ((HardInertia + (profile.Inertia - HardInertia) * eased) * stiff / LimpGravity);
        var under = clear && eased > 0.3f && ShaftUnder(actor, body, pose, s, swingPosed[0]);   // (Eve's: what's under it, as her model has it - PenisSoftEve.cs)
        if(clear && eased > 0.3f) SoftObstacles(body, pose, ground, !under); else softObstacles.Clear();   // (hard: where the animation puts it)
        var ownObstacles = softObstacles.Count;
        var shaftAcross = CollideShaftRadius(actor) is var measuredShaft and > 0.002f ? measuredShaft : ShaftRadius;
        // (where it lay last: its joints, as bent then)
        collideChain[0] = swingPosed[0];
        for(var k = 0; k < 5; k++) collideChain[k + 1] = collideChain[k] + Vector3.Transform(swingPosed[k + 1] - swingPosed[k], s.BendNow[k]);
        CollideObstacles(actor, rootAt, toModel, size, collideChain);   // (and whoever's near: bent off them - ShaftCollide.cs)
        // (off someone's body: bent as one piece, about its base mostly - the least bend that clears what's in its way,
        // looked for round it and out to the most it gives; up before down before sideways, and the way it's already
        // gone before another. Lying clear, it only eases back as far as stays clear: still on a body that's still)
        var bodies = softObstacles.Count > ownObstacles;
        var baseShare = 0.8f - 0.6f * eased;           // (how much of a bend its base takes)
        var hardMost = Math.Clamp(config.PenisBendMost, 5f, 120f) * MathF.PI / 180f;
        var bendMost = hardMost + (2.1f - hardMost) * eased;
        const float CollideIn = 0.0005f;   // (metres into a body that's let be)
        var along = SafeNormal(swingPosed[5] - swingPosed[0], Vector3.UnitZ);
        var upWay = bodyUp - along * Vector3.Dot(bodyUp, along);
        if(upWay.LengthSquared() < 1e-4f) { upWay = Vector3.UnitY - along * along.Y; if(upWay.LengthSquared() < 1e-4f) upWay = Vector3.UnitX - along * along.X; }
        upWay = Vector3.Normalize(upWay);
        var sideWay = Vector3.Cross(along, upWay);
        var logPoses = 0;
        // (bent this way - which way its tip goes, by how far in radians: each joint's share of it)
        void Lay(Vector3 way) {
            var by = way.Length();
            if(by < 1e-5f) { for(var k = 0; k < 5; k++) s.Bend[k] = Quaternion.Identity; return; }
            var axis = Vector3.Cross(along, way / by);
            if(axis.LengthSquared() < 1e-8f) { for(var k = 0; k < 5; k++) s.Bend[k] = Quaternion.Identity; return; }
            axis = Vector3.Normalize(axis);
            for(var k = 0; k < 5; k++) s.Bend[k] = Quaternion.CreateFromAxisAngle(axis, by * (k == 0 ? baseShare : (1f - baseShare) * (5 - k) / 10f));
        }
        // (how far into a body it is, bent that way - right at its base it may be in one a little: it's on a body itself)
        float In(Vector3 way) {
            Lay(way);
            logPoses++;
            var deep = 0f;
            var at = swingPosed[0];
            var turn = Quaternion.Identity;
            for(var k = 0; k < 5; k++) {
                turn = Quaternion.Normalize(s.Bend[k] * turn);
                var end = at + Vector3.Transform(swingPosed[k + 1] - swingPosed[k], turn);
                var let = k == 0 ? 0.02f : k == 1 ? 0.008f : 0f;
                for(var o = ownObstacles; o < softObstacles.Count; o++) {
                    var (a, b, r, r2) = softObstacles[o];
                    var ab = b - a;
                    var t = ab.LengthSquared() < 1e-10f ? 0f : Math.Clamp(Vector3.Dot(end - a, ab) / ab.LengthSquared(), 0f, 1f);
                    var need = r + (r2 - r) * t + shaftAcross - let;
                    var far2 = Vector3.DistanceSquared(end, a + ab * t);
                    if(far2 >= need * need) continue;
                    deep = MathF.Max(deep, need - MathF.Sqrt(far2));
                }
                at = end;
            }
            return deep;
        }
        for(var k = 0; k < 5; k++) s.BendWas[k] = k == 0 ? s.Bend[0] : Quaternion.Normalize(s.Bend[k] * s.BendWas[k - 1]);
        var was = s.BendWay - along * Vector3.Dot(s.BendWay, along);
        if(!float.IsFinite(was.X + was.Y + was.Z)) was = Vector3.Zero;
        if(was.Length() > bendMost) was = Vector3.Normalize(was) * bendMost;
        var logging = bendLog != null && bendLog.Length < 2_000_000;
        float logIn = 0f, logLeft = 0f; var logFound = -1;
        if(!bodies) was *= MathF.Exp(-dt * 9f);
        else {
            var inWas = In(was);
            logIn = inWas;
            if(inWas <= CollideIn) {
                // (clear as it lies: back toward straight, as far as that stays clear)
                var bent = was.Length();
                if(bent > 1e-4f) {
                    var straighter = was * (1f - MathF.Min(1f, 3f * dt / bent + dt * 3f));
                    if(In(straighter) <= CollideIn) was = straighter;
                }
            } else {
                // (in a body: the least bend that's out of it, each way round - and the cheapest of those)
                var found = false; var best = was; var bestCost = float.MaxValue; var leastIn = inWas; var leastWay = was;
                void Try(float round) {
                    var way = upWay * MathF.Cos(round) + sideWay * MathF.Sin(round);
                    const int steps = 8;
                    float low = 0f, high = -1f;
                    for(var j = 0; j <= steps; j++) {
                        var by = bendMost * j / steps;
                        var deep = In(way * by);
                        if(deep <= CollideIn) { high = by; break; }
                        if(j == steps && deep < leastIn - 0.003f) { leastIn = deep; leastWay = way * by; }
                        low = by;
                    }
                    if(high < 0f) return;
                    for(var j = 0; j < 4 && high > low; j++) { var mid = (low + high) * 0.5f; if(In(way * mid) <= CollideIn) high = mid; else low = mid; }
                    var one = way * high;
                    // (up: as it is; down: dearer; sideways: dearer still - and far from how it lies: dearer the further)
                    var cost = high + 0.3f * MathF.Sin(round) * MathF.Sin(round) + 0.075f * (1f - MathF.Cos(round)) + 0.5f * (one - was).LengthSquared();
                    if(cost < bestCost) { bestCost = cost; best = one; found = true; logFound = (int)(round * 180f / MathF.PI); }
                }
                const int ways = 12;
                var bestRound = 0f;
                for(var i = 0; i < ways; i++) { var before = bestCost; Try(i * MathF.Tau / ways); if(bestCost < before) bestRound = i * MathF.Tau / ways; }
                if(found) {
                    // (and between those: a little either side of the best, twice)
                    for(var half = MathF.Tau / ways / 2f; half > MathF.Tau / ways / 5f; half /= 2f) {
                        var middle = bestRound;
                        for(var sign = -1; sign <= 1; sign += 2) { var round = middle + sign * half; var before = bestCost; Try(round); if(bestCost < before) bestRound = round; }
                    }
                }
                var to = found ? best : leastWay;
                // (there over a few frames, not at once)
                var move = to - was;
                var far = move.Length();
                if(far > 1e-5f) was += move * MathF.Min(1f, 14f * dt / far);
            }
        }
        s.BendWay = was;
        Lay(was);
        if(logging && bodies) { var poses = logPoses; logLeft = In(was); logPoses = poses; Lay(was); }
        int logPasses = logPoses, logFirst = logFound, logLast = -1, logClamps = 0; var logFirstDeep = logIn;
        // (every stretch goes with how it's bent now against last frame, at once - none left behind to catch up)
        var bendNow = Quaternion.Identity;
        var pivoted = false;
        for(var k = 0; k < 5; k++) {
            bendNow = Quaternion.Normalize(s.Bend[k] * bendNow);
            s.BendNow[k] = bendNow;
            if(MathF.Abs(bendNow.W) < 0.999999f) pivoted = true;
            var turnedBy = Quaternion.Normalize(bendNow * Quaternion.Inverse(s.BendWas[k]));
            if(MathF.Abs(turnedBy.W) < 0.9999999f && float.IsFinite(turnedBy.W) && float.IsFinite(turnedBy.X)) {
                s.Dir[k] = SafeNormal(Vector3.Transform(s.Dir[k], turnedBy), s.Dir[k]);
                s.Spin[k] = Vector3.Transform(s.Spin[k], turnedBy);
            }
        }
        swingAt[0] = swingPosed[0];
        var arced = false;   // (Eve's: one even curve over what's under it - PenisSoftEve.cs)
        if(under) {
            for(var k = 0; k < 5; k++) {
                var hard = swingPosed[k + 1] - swingPosed[k];
                if(pivoted) hard = Vector3.Transform(hard, s.BendNow[k]);
                arcHard[k] = SafeNormal(hard, Vector3.UnitZ);
                arcLength[k] = hard.Length();
            }
            // (its root forward and down, the curve bending on from there, its end as far toward the ground as it hangs, off
            // its root's way so the same side of it. On her mesh the last joints carry most of it as one piece, so its end
            // straight down showed as a turn past it)
            var freeLast = SwingLimit(Slerp(arcHard[0], ground, hang, bodyUp), arcHard[4], bodyUp, up, low, side);
            ShaftBody(bodyUp, hips >= 0 && Read(pose, hips, out var hipsNow, out _) ? swingPosed[0] - hipsNow : Vector3.Zero);
            ShaftHardRoom(swingAt[0]);
            arced = ShaftArc(swingAt[0], freeLast, ground, up, eased, ref s.ArcStart);
        }
        if(!arced) s.ArcStart = float.NaN;
        for(var k = 0; k < 5; k++) {
            var hard = swingPosed[k + 1] - swingPosed[k];
            if(pivoted) hard = Vector3.Transform(hard, s.BendNow[k]);
            var length = hard.Length();
            var e = SafeNormal(hard, Vector3.UnitZ);
            var want = SwingLimit(arced ? shaftArc[k] : Slerp(e, ground, hang * (0.8f + 0.05f * k), bodyUp), e, bodyUp, up, low, side);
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
            var kept = SwingLimit(d, e, bodyUp, up, low, side);
            if(kept != d) { spin *= 0.3f; softLogLimits++; }   // (at the limit: stopped there, not bounced off it)
            d = kept;
            // (off the balls and legs: pushed out to the gap)
            // (someone else's body: bent off it already, above)
            for(var o = 0; o < ownObstacles; o++) {
                var (a, b, r, r2) = softObstacles[o];
                var tip = swingAt[k] + d * length;
                var ab = b - a;
                var t = ab.LengthSquared() < 1e-10f ? 0f : Math.Clamp(Vector3.Dot(tip - a, ab) / ab.LengthSquared(), 0f, 1f);
                var near = a + ab * t;
                // (its own balls and legs: off them by the gap, as ever; someone else's body: right up against it, the
                // shaft as thick as it's really drawn)
                var need = o < ownObstacles ? r + ShaftRadius + gap : r + (r2 - r) * t + shaftAcross;
                var off = tip - near;
                if(off.LengthSquared() < need * need && off.LengthSquared() > 1e-10f) { softLogPushes++; d = SafeNormal(near + Vector3.Normalize(off) * need - swingAt[k], d); spin *= 0.3f; }
            }
            if(under) ShaftOffUnder(k, swingAt[k], length, ref d, ref spin);
            if(!float.IsFinite(d.X + d.Y + d.Z + spin.X + spin.Y + spin.Z)) { d = e; spin = Vector3.Zero; }
            s.Dir[k] = d;
            s.Spin[k] = spin;
            swingAt[k + 1] = swingAt[k] + d * length;
        }
        if(softLog != null) SoftLogLine(actor, s, eased, dt, free, physics, ownObstacles, shove, hang, stiff);
        if(logging) BendLogLine(actor, dt, eased, physics, ownObstacles, rootAt, s, logPasses, logFirst, logFirstDeep, logLast, logLeft, logClamps);
        // (the bones turned, base first, so each points at where the next one's swung to)
        for(var k = 0; k < 5; k++) {
            if(!Read(pose, swingBones[k], out var from, out _) || !Read(pose, swingBones[k + 1], out var next, out _)) break;
            var now = next - from;
            var want = swingAt[k + 1] - swingAt[k];
            if(now.LengthSquared() < 1e-10f || want.LengthSquared() < 1e-10f) continue;
            var turnBy = FromTo(Vector3.Normalize(now), Vector3.Normalize(want));
            if(free < 0.999f) turnBy = Quaternion.Slerp(Quaternion.Identity, turnBy, free);
            RotateSubtree(body, pose, swingBones[k], from, turnBy, softTouched);
        }
    }

    /// <summary>Unit a turned toward unit b by this much of the way (0..1) - straight opposite: over toward <paramref name="over"/>.</summary>
    internal static Vector3 Slerp(Vector3 a, Vector3 b, float t, Vector3 over) {
        t = Math.Clamp(t, 0f, 1f);
        var dot = Math.Clamp(Vector3.Dot(a, b), -1f, 1f);
        var angle = MathF.Acos(dot);
        if(angle < 1e-4f) return a;
        if(angle > MathF.PI - 1e-3f) {
            // (straight opposite: turned over toward the upper body)
            var perp = Vector3.Cross(a, over);
            if(perp.LengthSquared() < 1e-6f) perp = MathF.Abs(a.X) < 0.9f ? Vector3.Cross(a, Vector3.UnitX) : Vector3.Cross(a, Vector3.UnitZ);
            var turned = Vector3.Transform(a, Quaternion.CreateFromAxisAngle(Vector3.Normalize(perp), angle * t));
            if(Vector3.Dot(turned, over) < 0f) turned = Vector3.Transform(a, Quaternion.CreateFromAxisAngle(Vector3.Normalize(perp), -angle * t));
            return Vector3.Normalize(turned);
        }
        var sin = MathF.Sin(angle);
        return Vector3.Normalize(a * (MathF.Sin((1 - t) * angle) / sin) + b * (MathF.Sin(t * angle) / sin));
    }

    /// <summary>A way the soft shaft and the balls move: how stiff (1/s²), how quickly it settles (0 bouncy - 1 no
    /// bounce), how much the body speeding up swings it, how far it hangs; the balls the same, and how far they go (m).</summary>
    internal readonly record struct SwingProfile(string Name, float Stiff, float Ratio, float Inertia, float Hang, float BallStiff, float BallRatio, float BallInertia, float BallMost);
    private static SwingProfile Swing => SwingProfiles[2];   // (bouncy: for everyone, for now)
    /// <summary>Someone's balls: on, how far toward the ground (0..1), the most off where they'd hang (deg), how much
    /// lower when soft (m) - a pair's as they've set it, yours as you have.</summary>
    private (bool On, float Droop, float Most, float Lower) BallsOf(nint actor) {
        if(!MineFor(actor) && StyleFor(actor)?.Balls is { } theirs) return theirs;
        if(!MineFor(actor) && PairSentNone(actor)) return (false, 0f, 0f, 0f);
        return (config.BallPhysics, Math.Clamp(config.BallDroop, 0f, 100f) / 100f, Math.Clamp(config.BallDroopMost, 0f, 120f), Math.Clamp(config.BallLower, 0f, 3f) / 100f);
    }
    internal static readonly SwingProfile[] SwingProfiles = {
        new("Natural", 90f, 0.45f, 0.35f, 1.0f, 120f, 0.3f, 0.5f, 0.02f),
        new("Heavy", 60f, 0.6f, 0.5f, 1.0f, 80f, 0.45f, 0.7f, 0.025f),
        new("Bouncy", 160f, 0.18f, 0.45f, 0.9f, 180f, 0.12f, 0.6f, 0.02f),
        new("Tight", 260f, 0.7f, 0.15f, 0.75f, 300f, 0.6f, 0.25f, 0.01f),
        new("Floppy", 45f, 0.3f, 0.7f, 1.0f, 60f, 0.25f, 0.8f, 0.03f),
        new("Old (floaty)", 22.5f, 0.55f, 0.25f, 1.0f, 120f, 0.3f, 0.5f, 0.02f),
    };

    /// <summary>How the hips are speeding up (world, smoothed and capped - a jump: started over), for the swings.</summary>
    private unsafe void HipsAccel(nint actor, SoftState s, float dt) {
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
        if(toyTrembleAt.TryGetValue(actor, out var trembled) && clock.Elapsed.TotalSeconds - trembled < 0.4) accel *= 0.15f;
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
            foreach(var name in BallBoneNames[side]) {
                var ball = BoneIndex(body, pose, name);
                if(ball < 0 || !Read(pose, ball, out var ballAt, out _)) continue;
                if(turnBy != Quaternion.Identity) RotateSubtree(body, pose, ball, ballAt, turnBy, softTouched);
                if(lower > 1e-5f) MoveSubtree(body, pose, ball, d * lower, softTouched);
            }
        }
    }

    /// <summary>A direction kept within how far it may go off <paramref name="e"/> (where it'd point hard): toward the
    /// upper body (<paramref name="upWay"/>) at most <paramref name="up"/>, down at most <paramref name="down"/> (past straight down
    /// if that's over 90°), to either side at most <paramref name="side"/> (radians).</summary>
    internal static Vector3 SwingLimit(Vector3 dir, Vector3 e, Vector3 upWay, float up, float down, float side) {
        var upPerp = upWay - e * Vector3.Dot(upWay, e);
        if(upPerp.LengthSquared() < 1e-6f) upPerp = MathF.Abs(e.X) < 0.9f ? Vector3.Cross(e, Vector3.UnitX) : Vector3.Cross(e, Vector3.UnitZ);
        upPerp = Vector3.Normalize(upPerp);
        var right = Vector3.Normalize(Vector3.Cross(e, upPerp));
        float x = Vector3.Dot(dir, e), y = Vector3.Dot(dir, upPerp), z = Vector3.Dot(dir, right);
        var yaw = MathF.Asin(Math.Clamp(z, -1f, 1f));
        var pitch = MathF.Atan2(y, x);
        var yawKept = Math.Clamp(yaw, -side, side);
        var pitchKept = Math.Clamp(pitch, -down, up);
        if(yawKept == yaw && pitchKept == pitch) return dir;
        var c = MathF.Cos(yawKept);
        return Vector3.Normalize(c * (MathF.Cos(pitchKept) * e + MathF.Sin(pitchKept) * upPerp) + MathF.Sin(yawKept) * right);
    }

    /// <summary>What the shaft mustn't droop into, this frame: both balls, both upper legs.</summary>
    private unsafe void SoftObstacles(Body body, hkaPose* pose, Vector3 down, bool balls = true) {
        softObstacles.Clear();
        for(var side = 0; side < 2; side++) {
            var ball = BoneIndex(body, pose, BallBoneNames[side][0]);
            if(ball < 0) ball = BoneIndex(body, pose, BallBoneNames[side][1]);
            // (measured: off the ball it is, by the shaft as thick as it is - what's kept off everything here (ShaftRadius, SoftGap)
            // is for the usual ones, and taken off again)
            if(balls && MeasuredPosedBall(body, pose, side, out var its, out var shaft)) {
                var off = shaft > 0f ? its.Radius + shaft + SoftOnBall - ShaftRadius - SoftGap : its.Radius;
                softObstacles.Add((its.At, its.At, off, off));
            } else if(balls && ball >= 0 && Read(pose, ball, out var at, out _)) {
                var centre = at + down * 0.022f;
                softObstacles.Add((centre, centre, BallRadius, BallRadius));
            }
            int hip = BoneIndex(body, pose, side == 0 ? "j_asi_a_l" : "j_asi_a_r"), knee = BoneIndex(body, pose, side == 0 ? "j_asi_b_l" : "j_asi_b_r");
            if(hip >= 0 && knee >= 0 && Read(pose, hip, out var hipAt, out _) && Read(pose, knee, out var kneeAt, out _))
                softObstacles.Add((hipAt, kneeAt, ThighRadius, ThighRadius));
        }
    }

    internal static float ToSegment(Vector3 p, Vector3 a, Vector3 b) {
        var ab = b - a;
        var len = ab.LengthSquared();
        var t = len < 1e-10f ? 0f : Math.Clamp(Vector3.Dot(p - a, ab) / len, 0f, 1f);
        return Vector3.Distance(p, a + ab * t);
    }

    private readonly Dictionary<(nint Skeleton, int K), int> softAxes = new();

    /// <summary>Which of a shaft bone's own axes runs along the shaft (to the next one) - as the skeleton rests.</summary>
    private unsafe int SoftAlongAxis(Body body, hkaPose* pose, int k) {
        var key = ((nint)pose->Skeleton, k);
        if(softAxes.TryGetValue(key, out var axis)) return axis;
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
        if(softAxes.Count > 2048) softAxes.Clear();
        return softAxes[key] = axis;
    }

    /// <summary>Both balls made bigger or smaller (round where each hangs from) - with all that hangs off them.</summary>
    internal static unsafe void ScaleBalls(Body body, hkaPose* pose, float by) {
        if(MathF.Abs(by - 1f) < 1e-4f || !float.IsFinite(by)) return;
        foreach(var names in BallBoneNames)
            foreach(var name in names) {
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

    private string PenisSoftState() => FormattableString.Invariant($",\"pb\":[{(config.BallPhysics ? 1 : 0)},{Math.Clamp(config.BallDroop, 0f, 100f):0},{Math.Clamp(config.BallDroopMost, 0f, 120f):0},{Math.Clamp(config.BallLower, 0f, 3f):0.##}],\"pp\":{(config.PenisPhysicsOn ? 1 : 0)}") + (penisSoftSent >= 0f ? FormattableString.Invariant($",\"ps\":{MathF.Round(penisSoftSent * 20f) / 20f:0.##}") : string.Empty) + FormattableString.Invariant($",\"pd\":[{(config.PenisSoftens ? 1 : 0)},{(config.BallsShrink ? 1 : 0)},{(penisHeldSoft ? 1 : 0)},{penisHardCount},0,1,{Math.Clamp(config.PenisSwingUp, 0f, 180f):0},{Math.Clamp(config.PenisSwingDown, 0f, 180f):0},1,{Math.Clamp(config.PenisSwingSides, 0f, 180f):0},{Math.Clamp(config.PenisSoftOut, -5f, 5f):0.##},{Math.Clamp(config.PenisSoftUp, -5f, 5f):0.##}]");

    internal static void ReceivePenisSoft(RemotePlayer remote, JsonElement d) {
        var ok = d.TryGetProperty("pd", out var p) && p.ValueKind == JsonValueKind.Array && p.GetArrayLength() >= 2 && p.EnumerateArray().All(v => v.ValueKind == JsonValueKind.Number);
        remote.PenisSoft = ok && p[0].TryGetInt32(out var a) && p[1].TryGetInt32(out var b) ? (a != 0, b != 0) : null;
        remote.PenisHeldSoft = ok && p.GetArrayLength() >= 4 && p[2].TryGetInt32(out var held) && held != 0;
        if(ok && p.GetArrayLength() >= 4 && p[3].TryGetInt32(out var hard)) remote.PenisHardCount = hard;
        remote.PenisSoftNow = d.TryGetProperty("ps", out var sn) && sn.ValueKind == JsonValueKind.Number && sn.TryGetSingle(out var soft) && float.IsFinite(soft) ? Math.Clamp(soft, 0f, 1f) : null;
        remote.Balls = d.TryGetProperty("pb", out var pb) && pb.ValueKind == JsonValueKind.Array && pb.GetArrayLength() == 4 && pb.EnumerateArray().All(v => v.ValueKind == JsonValueKind.Number) &&
                       pb[0].TryGetInt32(out var bOn) && pb[1].TryGetSingle(out var bDroop) && pb[2].TryGetSingle(out var bMost) && pb[3].TryGetSingle(out var bLower) && float.IsFinite(bDroop + bMost + bLower)
            ? (bOn != 0, Math.Clamp(bDroop, 0f, 100f) / 100f, Math.Clamp(bMost, 0f, 120f), Math.Clamp(bLower, 0f, 3f) / 100f) : null;
        remote.PenisPhysicsOn = d.TryGetProperty("pp", out var pp) && pp.ValueKind == JsonValueKind.Number && pp.TryGetInt32(out var ppOn) ? ppOn != 0 : null;
        remote.PenisSwing = null;
        if(ok && p.GetArrayLength() >= 9 && p[4].TryGetSingle(out var gap) && p[5].TryGetInt32(out var keep) && p[6].TryGetSingle(out var up) &&
           p[7].TryGetSingle(out var down) && p[8].TryGetSingle(out var loose) && float.IsFinite(gap + up + down + loose)) {
            var lean = p.GetArrayLength() >= 10 && p[9].TryGetSingle(out var l) && float.IsFinite(l) ? Math.Clamp(l, 0f, 180f) : 35f;
            var outCm = p.GetArrayLength() >= 12 && p[10].TryGetSingle(out var o) && float.IsFinite(o) ? Math.Clamp(o, -5f, 5f) : 0f;
            var raiseCm = p.GetArrayLength() >= 12 && p[11].TryGetSingle(out var r) && float.IsFinite(r) ? Math.Clamp(r, -5f, 5f) : 0f;
            remote.PenisSwing = (Math.Clamp(up, 0f, 180f), Math.Clamp(down, 0f, 180f), Math.Clamp(loose, 0.1f, 2f), lean, outCm, raiseCm);
        }
    }
}
