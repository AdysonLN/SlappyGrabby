using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Crouching by hand: the crouch key held, the mouse wheel takes you down a notch at a time - squatting, then down on
// both knees, then sat back on the heels, then folded over - and back up. The same legs as a kiss's (KissLegs.cs), put where the wheel has
// them, glided to; walked off: up again (the key held: kept down while moving, and the wheel takes you up and down as you
// go). Pairs see it (how far down you are is sent).
public sealed partial class Plugin {
    // (0 to CrouchSquat: squatting, the feet flat - straight down, the knees bending, right down into a deep squat; to
    // CrouchSat: down on the knees - as low as the squat left them, sat back onto the heels from there; to CrouchMost:
    // folded forward over the knees)
    internal const float CrouchSquat = 1f, CrouchSat = 1.4f, CrouchMost = 2f;
    // (past CrouchMost: on the knees, risen - come back up from kneeling, they stay on their knees and straighten up on
    // them, as high as a squat this much above the deepest one; higher than that, back onto the feet. CrouchRisen + (1 -
    // the squat level as high): the same number on every screen)
    internal const float CrouchKneelUp = 0.25f, CrouchRisen = CrouchMost + 0.01f, CrouchTop = CrouchRisen + CrouchKneelUp;

    /// <summary>The wheel turned: down by this much (up: below 0) from a level. Down: squatting all the way, then onto the
    /// knees; up from the knees: risen on them first, then onto the feet.</summary>
    internal static float CrouchWheel(float level, float down) {
        if(level > CrouchMost) {
            var high = CrouchSquat - (level - CrouchRisen) + down;   // (as high as the squat at this level)
            if(high > CrouchSquat + 1e-4f) return MathF.Min(high, CrouchMost);
            if(high < CrouchSquat - CrouchKneelUp - 1e-4f) return MathF.Max(high, 0f);
            return CrouchRisen + (CrouchSquat - high);
        }
        // (kept on the wheel's own notches: added up notch by notch, the deepest squat came out a hair past it - on the knees
        // already, and up from there straight back onto the feet)
        var next = MathF.Round((level + down) / CrouchStep) * CrouchStep;
        level = MathF.Round(level / CrouchStep) * CrouchStep;
        if(down < 0f && level > CrouchSquat + 1e-4f && next < CrouchSquat + 1e-4f) return CrouchRisen + Math.Clamp(CrouchSquat - next, 0f, CrouchKneelUp);
        return Math.Clamp(next, 0f, CrouchMost);
    }
    internal const float CrouchStep = 0.05f;    // (a notch of the wheel: 40 of them from standing to right down - 20 squatting)
    internal const float CrouchSquatDrop = 0.55f;   // (squatting all the way: the hips this far down, size 1 - a deep squat)
    // (...on the knees from there: sat back as far as puts the hips as low as the deep squat had them (worked out on the
    // body - KissLegs.cs), on to sat on the heels: this far back, degrees)
    internal const float CrouchKneelSitMost = 68f;
    internal const float CrouchBowMost = 80f * MathF.PI / 180f;   // (folded forward all the way: over at the hips by that)

    // ---- how far down each one is

    private float crouchLevel;                 // (0: standing - 1: sat right back on the heels)
    // (GPose: each actor posed there keeps how far down it was put - the one you've picked is the one the wheel moves)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, float> gposeCrouchLevels = new();
    private nint crouchFor;
    private bool crouchWasGposing;
    private nint crouchSelfCopy;      // (GPose: your own copy there - its crouch is yours again on the way out)
    // (how far down your legs are when it isn't the crouch key that has them, as a level of its wheel - KissLegs.cs)
    private volatile float selfLegsLevel;
    private volatile int selfLegsLevelFrame = -10;

    /// <summary>How far down the wheel has you - in GPose, the one you pose as.</summary>
    internal float CrouchYours => crouchLevel;
    /// <summary>Up: the wheel's one.</summary>
    internal void CrouchStand() => crouchLevel = 0f;

    /// <summary>(Every frame, the UI's, before the wheel) who it has: into GPose and out again, another one picked there. Each keeps how far down they are.</summary>
    /// <param name="self">Your own character, <paramref name="who"/>: who you pose as (0: nobody). <paramref name="copy"/>: your own copy in GPose, 0 while it isn't there.</param>
    internal void CrouchWhose(nint self, nint who, nint copy) {
        var gposing = Client.IsGPosing;
        // (GPose, another actor picked: the one before stays down as it was - the wheel has this one's, from where it is)
        if(gposing) {
            // (just in: your actors as far down as their panel had them - GPose's wheel has them from there)
            if(!crouchWasGposing) foreach(var a in actorsShown) if(a.Crouch > 0.001f) gposeCrouchLevels[a.Address] = a.Crouch;
            // (...and you, a moment in, become your own actor there: as far down as you were)
            if(crouchWasGposing && who != 0 && crouchFor != 0 && who != crouchFor && crouchFor != self) {
                if(crouchLevel > 0.001f) gposeCrouchLevels[crouchFor] = crouchLevel; else gposeCrouchLevels.TryRemove(crouchFor, out _);
                crouchLevel = gposeCrouchLevels.TryRemove(who, out var had) ? had : 0f;
            }
            foreach(var actor in gposeCrouchLevels.Keys) if(!Presence.Has(actor)) gposeCrouchLevels.TryRemove(actor, out _);
            if(copy != 0) crouchSelfCopy = copy;
        } else {
            // (out again: your actors as GPose left them)
            if(crouchWasGposing) foreach(var a in actorsShown) a.Crouch = gposeCrouchLevels.TryGetValue(a.Address, out var left) ? left : crouchFor == a.Address ? crouchLevel : 0f;
            // (...and you as your own copy there had you - not whoever else you were posing as last)
            if(crouchWasGposing && crouchFor != crouchSelfCopy) crouchLevel = gposeCrouchLevels.TryGetValue(crouchSelfCopy, out var mine) ? mine : 0f;
            crouchSelfCopy = 0;
            if(!gposeCrouchLevels.IsEmpty) gposeCrouchLevels.Clear();
        }
        if(who != 0) crouchFor = who;
        crouchWasGposing = gposing;
    }

    /// <summary>The wheel turned by so many notches, up above 0.</summary>
    internal void CrouchTurn(float notches) {
        // (down already - a kiss, a mouth's DPS, a grab got you there: the wheel goes on from as low as that)
        if(crouchLevel <= 0.001f && selfLegsLevelFrame >= renderFrame - 2 && selfLegsLevel > 0.02f)
            crouchLevel = selfLegsLevel > CrouchMost ? CrouchRisen + MathF.Round((selfLegsLevel - CrouchRisen) / CrouchStep) * CrouchStep : MathF.Round(selfLegsLevel / CrouchStep) * CrouchStep;
        crouchLevel = CrouchWheel(crouchLevel, -notches * CrouchStep);   // (down: down - moving or not)
    }

    /// <summary>(The bone update) a kiss, a mouth's DPS or a grab has your legs: as low as this, on the wheel.</summary>
    internal void CrouchLegsAt(float level) {
        selfLegsLevel = level;
        selfLegsLevelFrame = renderFrame;
    }

    /// <summary>Whose the wheel's level is: yours - in GPose, who you pose as (picked only just: still the one before's, till
    /// the crouch key's next looked at; just in: yours, going on as your own actor's).</summary>
    private nint CrouchWheelFor() =>
        !Client.IsGPosing || crouchFor == 0 || crouchFor == (Objects.LocalPlayer?.Address ?? 0) ? SelfActor()?.Address ?? 0 : crouchFor;

    private ActorOne? CrouchActor(nint who) { foreach(var a in actorsShown) if(a.Address == who) return a; return null; }

    /// <summary>How far down somebody is by hand: you, a pair, an actor of yours, anyone posed in GPose.</summary>
    internal float CrouchLevelOf(nint actor) =>
        actor != 0 && CrouchWheelFor() == actor ? crouchLevel : Client.IsGPosing && gposeCrouchLevels.TryGetValue(actor, out var posed) ? posed :
        actor == 0 ? 0f : CrouchActor(actor) is { } mine ? mine.Crouch : RemoteFor(actor)?.Crouch ?? 0f;

    /// <summary>How far down an actor of yours is - in GPose, as GPose has it (posed as: the wheel's own).</summary>
    internal float CrouchOfActor(ActorOne a) =>
        !Client.IsGPosing ? a.Crouch : CrouchWheelFor() == a.Address ? crouchLevel : gposeCrouchLevels.TryGetValue(a.Address, out var posed) ? posed : 0f;

    /// <summary>In GPose, how far down one there is that the wheel doesn't have now. Null: standing.</summary>
    internal float? CrouchGposeLevel(nint actor) => gposeCrouchLevels.TryGetValue(actor, out var posed) ? posed : null;

    /// <summary>Put this far down: you, an actor of yours, in GPose anyone there. The one the wheel has: the wheel's own.</summary>
    internal void CrouchPut(nint who, float level) {
        if(CrouchActor(who) is { } mine) {
            mine.Crouch = level;
            if(!Client.IsGPosing) return;
        }
        if(CrouchWheelFor() == who) crouchLevel = level;
        else if(level > 0.001f) gposeCrouchLevels[who] = level;
        else gposeCrouchLevels.TryRemove(who, out _);
    }

    /// <summary>(GPose) who's down, and how far. The wheel's in with the rest: another actor targeted, nothing's changed.</summary>
    internal List<(nint Actor, float Level)> CrouchAll() {
        var all = new List<(nint Actor, float Level)>();
        foreach(var (actor, level) in gposeCrouchLevels) all.Add((actor, level));
        if(crouchLevel > 0.001f) all.Add((CrouchWheelFor(), crouchLevel));
        return all;
    }

    /// <summary>Turned off: standing, in GPose too.</summary>
    internal void CrouchOver() {
        crouchLevel = 0;
        gposeCrouchLevels.Clear();
    }

    internal string CrouchState() => crouchLevel > 0.001f ? FormattableString.Invariant($",\"cr\":{crouchLevel:0.##}") : string.Empty;

    internal static void ReceiveCrouch(RemotePlayer remote, JsonElement d) {
        remote.Crouch = d.TryGetProperty("cr", out var level) && level.ValueKind == JsonValueKind.Number && level.TryGetSingle(out var down) && float.IsFinite(down) ? Math.Clamp(down, 0f, CrouchTop) : 0f;
    }

    /// <summary>How far down, as legs: squatting lower and lower (the feet flat, the body straight down - not leant, not
    /// moved back) right down into a deep squat - then on both knees, as low as that, and sat back on the heels.</summary>
    internal static KissLegs CrouchLegs(float level) {
        level = Math.Clamp(level, 0f, CrouchTop);
        // (risen on the knees: as high as the squat that far above the deepest - worked out on the body, KissLegs.cs)
        if(level > CrouchMost) return new KissLegs { Ok = true, Kneel = true, KneeZ = 0.12f, Straight = true, Rise = Math.Clamp(CrouchSquat - (level - CrouchRisen), CrouchSquat - CrouchKneelUp, CrouchSquat) };
        if(level <= CrouchSquat + 0.001f) {
            level = MathF.Min(level, CrouchSquat);
            var squat = level / CrouchSquat;
            return new KissLegs { Ok = true, Drop = CrouchSquatDrop * squat, Straight = true };
        }
        // (past sat on the heels: folded forward over the knees, little by little - right down, the face by the floor)
        var sat = MathF.Min(level, CrouchSat);
        var along = (sat - CrouchSquat) / (CrouchSat - CrouchSquat);
        return new KissLegs { Ok = true, Kneel = true, KneeZ = 0.12f, Straight = true, KneelT = along, Sit = (50f + along * (CrouchKneelSitMost - 50f)) * MathF.PI / 180f, Bow = MathF.Max(level - CrouchSat, 0f) / (CrouchMost - CrouchSat) * CrouchBowMost };
    }

    // ---- the bone update: everyone who's down by hand - you, your pairs - unless a kiss or a grab has their legs this
    // frame; scrolled back up: seen up to standing

    private readonly Dictionary<nint, double> crouchSeen = ByAddress.Map<double>();   // (when each one was last down by hand: seen up again from there)
    private readonly HashSet<nint> crouchedEarly = new();

    /// <summary>(Before the hands) a new frame: nobody's been seen to yet.</summary>
    internal void CrouchBegin() => crouchedEarly.Clear();

    /// <summary>(Before the hands) crouched first, so that a hand reaches from and to where the crouch has them, not where they were standing. Up already: put
    /// back as the game had them, and seen to all the same.</summary>
    internal void CrouchFirst(nint who, float level) {
        if(crouchedEarly.Contains(who)) return;
        CrouchOne(who, level, true);
        crouchedEarly.Add(who);
    }

    /// <summary>...only if they're down, or on their way up.</summary>
    internal void CrouchFirstIfDown(nint who) {
        if(who == 0 || crouchedEarly.Contains(who) || !Presence.Has(who)) return;
        var level = CrouchLevelOf(who);
        if(level > 0.001f || crouchSeen.ContainsKey(who)) CrouchFirst(who, level);
    }

    /// <summary>Seen to this frame already, before the rest.</summary>
    internal bool CrouchedEarly(nint who) => crouchedEarly.Contains(who);

    /// <summary>(In the middle of it) down by hand: crouched now, for what comes next to measure them so.</summary>
    internal void CrouchDown(nint who) {
        var level = CrouchLevelOf(who);
        if(level > 0.001f) CrouchOne(who, level);
    }

    /// <summary>...once a frame: not again with everybody.</summary>
    internal void CrouchDownOnce(nint who) {
        if(crouchedEarly.Contains(who) || CrouchLevelOf(who) <= 0.001f) return;
        CrouchDown(who);
        crouchedEarly.Add(who);
    }

    /// <summary>(After the kisses) everybody who hasn't been seen to yet.</summary>
    internal void ApplyCrouch() {
        var me = SelfActor()?.Address ?? 0;
        if(me != 0 && !crouchedEarly.Contains(me)) CrouchOne(me, crouchLevel);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && Presence.Has(remote.Owner) && !crouchedEarly.Contains(remote.Owner)) CrouchOne(remote.Owner, remote.Crouch);
        var gposing = Client.IsGPosing;
        if(gposing)
            foreach(var (actor, level) in gposeCrouchLevels)
                if(Presence.Has(actor) && !crouchedEarly.Contains(actor) && me != actor) CrouchOne(actor, level);
        // (actors of your own: as far down as their panel has them - GPose's wheel, there, if it's moved them)
        foreach(var a in actorsShown)
            if(Presence.Has(a.Address) && !crouchedEarly.Contains(a.Address) && !(gposing && gposeCrouchLevels.ContainsKey(a.Address))) CrouchOne(a.Address, a.Crouch);
        ByAddress.MakeRoom(crouchSeen, 64);
    }

    private void CrouchOne(nint who, float level, bool fromStart = false) {
        var now = clock.Elapsed.TotalSeconds;
        if(level > 0.001f) crouchSeen[who] = now;
        else if(!crouchSeen.TryGetValue(who, out var last)) return;
        else if(now - last > 2.0) { crouchSeen.Remove(who); return; }
        LegsByHand(who, level, fromStart);
    }

    /// <summary>Down by hand a moment ago: now, or on their way up.</summary>
    internal bool CrouchSeenDown(nint who) => crouchSeen.ContainsKey(who);
    /// <summary>Something else has taken their legs over from the crouch: not seen up from it.</summary>
    internal void CrouchForget(nint who) => crouchSeen.Remove(who);

    // ---- what it did to them

    // (each one put back as the game had them and crouched from there, before the hands this frame - the hands start from
    // the bones as they are then: put back again "as the game had them" - by the crouch's own record - the arm went back
    // to standing height on a crouched body. And which bones the crouch moved: their record's under them)
    private readonly Dictionary<nint, (int Frame, HashSet<int> Bones)> crouchPosed = ByAddress.Map<(int Frame, HashSet<int> Bones)>();

    /// <summary>(Before the hands) put back and posed, by the crouch or whoever else has their legs.</summary>
    /// <param name="moved">Which bones: null, none.</param>
    /// <param name="more">On top of what it's been already this frame.</param>
    internal void NoteCrouchPosed(nint who, HashSet<int>? moved, bool more = false) {
        if(!crouchPosed.TryGetValue(who, out var had)) {
            ByAddress.MakeRoom(crouchPosed, 32, who);
            had = (0, new HashSet<int>());
        }
        if(!more || had.Frame != renderFrame) had.Bones.Clear();
        if(moved != null) had.Bones.UnionWith(moved);
        crouchPosed[who] = (renderFrame, had.Bones);
    }

    /// <summary>(The hands) whether this one was put back and crouched just now, before them - and the bones the crouch
    /// moved (none: put back only). Null: not.</summary>
    internal HashSet<int>? CrouchedJustNow(nint who) => crouchPosed.TryGetValue(who, out var had) && had.Frame == renderFrame ? had.Bones : null;

    // (how the crouch moved each one's head, chest and hips this frame: the game's pose, then crouched - for what's read off
    // the bone update, which sees the game's pose: hair, ears and the tail where they're drawn, not where they'd stand)
    private readonly Dictionary<nint, (int Frame, hkQsTransformf[] Before, hkQsTransformf[] After)> crouchShift = ByAddress.Map<(int Frame, hkQsTransformf[] Before, hkQsTransformf[] After)>();
    internal static readonly string[] CrouchShiftBones = { "j_kao", "j_sebo_c", "j_kosi" };
    internal const int CrouchShiftHead = 0, CrouchShiftChest = 1, CrouchShiftHips = 2;

    /// <summary>The crouch has moved them: each of CrouchShiftBones as the game had it, and as it is now.</summary>
    internal void CrouchShifted(nint who, ReadOnlySpan<hkQsTransformf> before, ReadOnlySpan<hkQsTransformf> after) {
        if(!crouchShift.TryGetValue(who, out var s)) {
            ByAddress.MakeRoom(crouchShift, 32, who);
            s = (0, new hkQsTransformf[3], new hkQsTransformf[3]);
        }
        before.CopyTo(s.Before);
        after.CopyTo(s.After);
        crouchShift[who] = (renderFrame, s.Before, s.After);
    }
    /// <summary>They're where the game has them.</summary>
    internal void CrouchNotShifted(nint who) => crouchShift.Remove(who);

    /// <summary>A crouch has moved them, this frame or in the last few.</summary>
    internal bool CrouchShifts(nint who) => crouchShift.TryGetValue(who, out var s) && renderFrame - s.Frame <= 3;

    /// <summary>(Off the bone update) a point of theirs (model space) moved as the crouch moved that part of them this frame
    /// - the game's pose has them standing. Not crouched, or in the bone update: as it is.</summary>
    internal Vector3 CrouchShown(nint actor, Vector3 model, int part) => OnBoneThread ? model : CrouchMoved(actor, model, part, out _);

    /// <summary>...the same whichever thread it's asked on: moved as the last crouch moved it - and turned.</summary>
    internal Vector3 CrouchMoved(nint actor, Vector3 model, int part, out Quaternion turn) {
        turn = Quaternion.Identity;
        if(!CrouchShifts(actor)) return model;
        var (_, befores, afters) = crouchShift[actor];
        var before = befores[part];
        var after = afters[part];
        var turned = Quaternion.Normalize(TurnOf(after) * Quaternion.Conjugate(TurnOf(before)));
        var moved = ToVector(after.Translation) + Vector3.Transform(model - ToVector(before.Translation), turned);
        if(!float.IsFinite(moved.X + moved.Y + moved.Z)) return model;
        turn = turned;
        return moved;
    }

    /// <summary>What it did to that bone of another of their skeletons - the hair's, the face's: moved with their head, a tail's with their hips.</summary>
    internal Matrix4x4 CrouchedHung(nint actor, string bone) {
        if(!CrouchShifts(actor)) return Matrix4x4.Identity;
        var (_, befores, afters) = crouchShift[actor];
        var part = bone.Contains("sippo", StringComparison.Ordinal) ? CrouchShiftHips : CrouchShiftHead;
        var before = befores[part];
        var after = afters[part];
        var turn = Quaternion.Normalize(TurnOf(after) * Quaternion.Conjugate(TurnOf(before)));
        return Matrix4x4.CreateTranslation(-ToVector(before.Translation)) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(ToVector(after.Translation));
    }

    /// <summary>Every frame (UI): the crouch key and the wheel - yours, an actor's whose hands the mouse has, or how far you're bent over something.</summary>
    private void UpdateCrouch() {
        if(Objects.LocalPlayer is not { } self || !config.Enabled || InPvPMatch) { CrouchStand(); crouchWheelWanted = false; return; }
        var who = SelfActor()?.Address ?? 0;
        CrouchWhose(self.Address, who, Client.IsGPosing ? GposeSelfCopy()?.Address ?? 0 : 0);
        // (the wheel: taken from the game's window itself while the key's held - never the camera's then)
        var held = CapturingKey == 0 && config.CrouchKey != 0 && ComboDown(config.CrouchKey);
        crouchWheelWanted = held;
        var notches = System.Threading.Interlocked.Exchange(ref crouchWheel, 0) / 120f;
        if(!held) notches = 0f;
        // (Actor Controls: the wheel has the actor you control - yours stays as it is)
        if(notches != 0f && ActorHandsNow() is { } controlled) {
            if(!ActorLed(controlled.Address)) controlled.Crouch = CrouchWheel(controlled.Crouch, -notches * CrouchStep);
            return;
        }
        // (a hand on a counter, a wall: how far you're bent over it - SurfaceBody.cs)
        if(LeanWheel(who, notches)) return;
        if(notches != 0f) CrouchTurn(notches);
        // (walked off: up, and standing once they stop - the key still held: kept down, moving or not)
        if(!held && CrouchYours > 0f && kissMoves.TryGetValue(self.Address, out var move) && move.Moved > 0 && move.Moved >= renderFrame - 2) CrouchStand();
    }

    /// <summary>(The bone update, before the hands) whoever strokes with a hand (a hand DPS) is crouched first - so the
    /// hand reaches for the shaft where the crouch has put it, not where it was standing. So is whoever has hair, an ear or a tail in
    /// a hand, whose it is, whoever's drunk, and whoever has a phone out.</summary>
    private void CrouchBeforeHands() {
        CrouchBegin();
        legMeasure.Clear();   // (whose legs are posed this frame: listed again as they are - KissLegs.cs)
        if(!stanceMoves.IsEmpty) StanceMovesRun();   // (into GPose / out: the legs as they were, onto the actors - GposeStance.cs)
        static bool Stroking(HandHold?[]? set) { if(set != null) foreach(var h in set) if(h is { Stroking: true, Releasing: false }) return true; return false; }
        var you = SelfActor()?.Address ?? 0;
        if(you != 0 && Stroking(hands)) CrouchFirst(you, CrouchYours);
        // (hair, an ear, the tail in a hand - yours, a pair's, GPose's: the one it's on, and the one holding it, crouched now
        // too - the hand takes it where the crouch has it, not where it'd be standing)
        void LooseHeld(nint holder, HandHold?[]? set) {
            if(set == null) return;
            foreach(var h in set)
                if(h is { Loose: true, Releasing: false }) { CrouchFirstIfDown(h.Actor); CrouchFirstIfDown(holder); }
        }
        if(you != 0) LooseHeld(you, hands);
        foreach(var remote in remotes.Values) if(remote.Owner != 0) LooseHeld(remote.Owner, remote.Hands);
        if(Client.IsGPosing) foreach(var (actor, held) in gposeHands) LooseHeld(actor, held);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && ObjectAlive(remote.Owner) && Stroking(remote.Hands)) CrouchFirst(remote.Owner, remote.Crouch);
        if(Client.IsGPosing)
            foreach(var (actor, held) in gposeHands)
                if(Stroking(held) && ObjectAlive(actor) && CrouchGposeLevel(actor) is { } level) CrouchFirst(actor, level);
        foreach(var (who, t) in tipsies) if((t.Drunk > 0 || t.High > 0 || t.Top > 0) && !LeansOn(who)) CrouchFirstIfDown(who);   // (drunk: down first, then swaying from there - RpTipsyBody.cs)
        LowerPhoneHolders();   // (a phone out: held from where the crouch has them - PhoneCrouch.cs)
    }

    // ---- legs down by hand (Crouch.cs)

    /// <summary>Somebody's legs put as far down as the wheel, a pair or their panel has them.</summary>
    /// <param name="fromStart">(Before the hands) every bone put back as the game had it first - a pose the
    /// game didn't pose again (paused GPose) is last frame's crouch and hands, else, and the hands would start from those.</param>
    private unsafe void LegsByHand(nint who, float level, bool fromStart) {
        if(carryPosed.Contains(who) || carryCarriers.Contains(who)) return;
        if(kissStances.TryGetValue(who, out var stance) && stance.DoneFrame == renderFrame) {   // (theirs to change, below: not asked of the scene)
            // (the legs were put where they are already this frame - under a kiss, a grab: where the wheel has them, for the next)
            if(level > 0.001f) { stance.From = stance.To = CrouchLegs(level); stance.KissedFrame = renderFrame; stance.Held = false; }
            return;
        }
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(who);
        var head = BoneIndex(body, pose, "j_kao");
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(head < 0 || count <= 0 || count > 4096 || head >= count) return;
        var unit = KissUnit(body, pose, count);
        if(unit <= 0f) return;
        kissBefore.Clear();
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            kissBefore[i] = StartOf(body, i, *bone);
        }
        if(fromStart)
            for(var i = 0; i < count; i++) {
                var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(bone != null) *bone = kissBefore[i];
            }
        kissTouched.Clear();
        ArmsNote(body, pose, count);
        // (debug logging on: your left leg - as the game had it, as wanted, as left - written down now and then)
        var crouchLog = LoggingOn && level > 0.001f && SelfActor() is { } meLogging && meLogging.Address == who && clock.Elapsed.TotalSeconds - crouchLoggedAt > 1.0;
        Vector3 ankleGame = default, toeGame = default;
        if(crouchLog) { Read(pose, BoneIndex(body, pose, "j_asi_d_l"), out ankleGame, out _); Read(pose, BoneIndex(body, pose, "j_asi_e_l"), out toeGame, out _); }
        KissLegsApply(who, body, pose, count, unit, KissLipsOf(who, pose, head, RestTransform(pose, head).Turn, unit), default, default, 0f, true, out _, these: CrouchLegs(level));
        LegsShifted(who, body, pose, level);
        if(crouchLog) { crouchLoggedAt = clock.Elapsed.TotalSeconds; CrouchLog(who, body, pose, level, ankleGame, toeGame); }
        ArmsPutBack(body, pose, count, SelfActor() is { } mine && mine.Address == who ? hands : RemoteFor(who)?.Hands);
        if(kissTouched.Count > 0) KissDone(who, body, pose, count);
        if(fromStart) LegsPosed(who);
    }

    /// <summary>(Before the hands) their legs are put: told with which bones that moved - the hands start from those as they are now.</summary>
    private void LegsPosed(nint who, bool more = false) => NoteCrouchPosed(who, BodyFor(who).KissPosedFrame == renderFrame ? kissTouched : null, more);

    private unsafe void LegsShifted(nint who, Body body, hkaPose* pose, float level) {
        if(level <= 0.001f) { CrouchNotShifted(who); return; }
        Span<hkQsTransformf> befores = stackalloc hkQsTransformf[CrouchShiftBones.Length], afters = stackalloc hkQsTransformf[CrouchShiftBones.Length];
        for(var k = 0; k < CrouchShiftBones.Length; k++) {
            var index = BoneIndex(body, pose, CrouchShiftBones[k]);
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null || !kissBefore.TryGetValue(index, out var before)) { CrouchNotShifted(who); return; }
            befores[k] = before;
            afters[k] = *bone;
        }
        CrouchShifted(who, befores, afters);
    }

    private double crouchLoggedAt;

    /// <summary>(Debug logging on) your left leg crouched: where the game had the ankle and the toes, where the legs wanted
    /// the knee and the ankle, where they ended up - and, last frame, where they were left against where they were drawn
    /// (Customize+ & co after us). Model space, mm.</summary>
    private unsafe void CrouchLog(nint who, Body body, hkaPose* pose, float level, Vector3 ankleGame, Vector3 toeGame) {
        int hip = BoneIndex(body, pose, "j_asi_a_l"), knee = BoneIndex(body, pose, "j_asi_b_l"), ankle = BoneIndex(body, pose, "j_asi_d_l"), toe = BoneIndex(body, pose, "j_asi_e_l");
        if(!Read(pose, hip, out var hipAt, out _) || !Read(pose, knee, out var kneeAt, out _) || !Read(pose, ankle, out var ankleAt, out _) || !Read(pose, toe, out var toeAt, out _)) return;
        var legs = CrouchLegs(level);
        var line = new System.Text.StringBuilder(FormattableString.Invariant($"level {level:0.00} {(legs.Kneel ? "on the knees" : "squatting")} (drop {legs.Drop:0.000}), heels lift {HeelsLiftModel(who) * 1000f:0} mm"));
        if(scene.Stances.Of(who) is { } st)
            line.Append(FormattableString.Invariant($", put right for how it's drawn: down {st.CompShown * 1000f:0.0} mm (squat {st.CompSquat * 1000f:0.0}, knees {st.CompKneel * 1000f:0.0}; standing the feet are drawn {(legStandDrop.TryGetValue(who, out var sd) ? sd * 1000f : float.NaN):0.0})"));
        line.Append(" | left leg: hip ").Append(Mm(hipAt)).Append(" knee ").Append(Mm(kneeAt)).Append(" (wanted ").Append(Mm(kissLegKnee[0])).Append(')')
            .Append(" ankle ").Append(Mm(ankleAt)).Append(" (wanted ").Append(Mm(kissLegAnkle[0])).Append(", the game's ").Append(Mm(ankleGame)).Append(')')
            .Append(" toes ").Append(Mm(toeAt)).Append(" (the game's ").Append(Mm(toeGame)).Append(')');
        var measured = BodyFor(who).Legs;
        if(measured.Has(ankle) && measured.Has(toe) && measured.Has(knee)) {
            line.Append(" | last frame, left by us -> drawn: ankle ").Append(Mm(measured.LeftAt(ankle))).Append(" -> ").Append(Mm(measured.DrawnAt(ankle)))
                .Append(", toes ").Append(Mm(measured.LeftAt(toe))).Append(" -> ").Append(Mm(measured.DrawnAt(toe)))
                .Append(", knee ").Append(Mm(measured.LeftAt(knee))).Append(" -> ").Append(Mm(measured.DrawnAt(knee)));
        }
        else line.Append(" | as drawn: not measured yet");
        Log.Trace("crouch", line.ToString());
    }

    // (a heels plugin's lift taken off a body on its knees - only as much as shoes lift one: more is someone put up on
    // something on purpose (SimpleHeels' own offset onto a bed, a ledge) - left as it is)
    private const float HeelsDropMost = 0.2f;

    /// <summary>How high a body's drawn above where it stands, in its own (model) size - a heels plugin's lift for its shoes;
    /// none while you're lined up for a DPS or swimming (that's what's moved you), none past HeelsDropMost.</summary>
    private unsafe float HeelsLiftModel(nint actor) {
        if(actor == 0 || !Root(actor, out _, out _, out var scale)) return 0f;
        var obj = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)actor;
        if(obj->DrawObject == null) return 0f;
        if(SelfActor() is { } me && me.Address == actor && (SelfSwim() != 0 || lineUp != null || linedUpFor != null)) return 0f;
        var lift = obj->DrawObject->Object.Position.Y - obj->Position.Y;
        if(!float.IsFinite(lift) || lift <= 0.002f || lift > HeelsDropMost) return 0f;
        return lift / MathF.Max(scale.Y, 0.05f);
    }

    /// <summary>Sat down - on the ground or a chair (the game's sitting): their legs stay as they are - nothing crouches or
    /// kneels for a kiss or a grab; the back and the head still turn to it.</summary>
    internal static unsafe bool Seated(nint actor) =>
        actor != 0 && ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->Mode == FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.InPositionLoop;
}
