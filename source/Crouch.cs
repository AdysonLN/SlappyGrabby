using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Crouching by hand: the crouch key held, the mouse wheel takes you down a notch at a time - squatting, then down on
// both knees, then sat back on the heels, then folded over - and back up. The same legs as a kiss's (KissLegs.cs), put where the wheel has
// them, glided to; walked off: up again (the key held: kept down while moving, and the wheel takes you up and down as you
// go). Pairs see it (how far down you are is sent).
/// <param name="people">Who there is.</param>
/// <param name="legs">Puts somebody's legs that far down, in the bone update. The last: every bone put back as the game had it first.</param>
/// <param name="clock">Seconds.</param>
internal sealed class Crouching(Crouching.People people, Action<nint, float, bool> legs, Func<double> clock) {
    /// <param name="You">Your own character, not a copy.</param>
    /// <param name="Acting">Who you are now: in GPose, who you pose as.</param>
    /// <param name="Actors">Actors of your own.</param>
    /// <param name="PairOf">Whose hands and legs somebody's are, if a pair's. A copy's: theirs.</param>
    internal readonly record struct People(Func<nint> You, Func<nint> Acting, Func<bool> GPosing, Func<ActorOne[]> Actors, Dictionary<string, RemotePlayer> Pairs, Func<nint, RemotePlayer?> PairOf);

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
        var gposing = people.GPosing();
        // (GPose, another actor picked: the one before stays down as it was - the wheel has this one's, from where it is)
        if(gposing) {
            // (just in: your actors as far down as their panel had them - GPose's wheel has them from there)
            if(!crouchWasGposing) foreach(var a in people.Actors()) if(a.Crouch > 0.001f) gposeCrouchLevels[a.Address] = a.Crouch;
            // (...and you, a moment in, become your own actor there: as far down as you were)
            if(crouchWasGposing && who != 0 && crouchFor != 0 && who != crouchFor && crouchFor != self) {
                if(crouchLevel > 0.001f) gposeCrouchLevels[crouchFor] = crouchLevel; else gposeCrouchLevels.TryRemove(crouchFor, out _);
                crouchLevel = gposeCrouchLevels.TryRemove(who, out var had) ? had : 0f;
            }
            foreach(var actor in gposeCrouchLevels.Keys) if(!Presence.Has(actor)) gposeCrouchLevels.TryRemove(actor, out _);
            if(copy != 0) crouchSelfCopy = copy;
        } else {
            // (out again: your actors as GPose left them)
            if(crouchWasGposing) foreach(var a in people.Actors()) a.Crouch = gposeCrouchLevels.TryGetValue(a.Address, out var left) ? left : crouchFor == a.Address ? crouchLevel : 0f;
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
        !people.GPosing() || crouchFor == 0 || crouchFor == people.You() ? people.Acting() : crouchFor;

    private ActorOne? CrouchActor(nint who) { foreach(var a in people.Actors()) if(a.Address == who) return a; return null; }

    /// <summary>How far down somebody is by hand: you, a pair, an actor of yours, anyone posed in GPose.</summary>
    internal float CrouchLevelOf(nint actor) =>
        actor != 0 && CrouchWheelFor() == actor ? crouchLevel : people.GPosing() && gposeCrouchLevels.TryGetValue(actor, out var posed) ? posed :
        actor == 0 ? 0f : CrouchActor(actor) is { } mine ? mine.Crouch : people.PairOf(actor)?.Crouch ?? 0f;

    /// <summary>How far down an actor of yours is - in GPose, as GPose has it (posed as: the wheel's own).</summary>
    internal float CrouchOfActor(ActorOne a) =>
        !people.GPosing() ? a.Crouch : CrouchWheelFor() == a.Address ? crouchLevel : gposeCrouchLevels.TryGetValue(a.Address, out var posed) ? posed : 0f;

    /// <summary>In GPose, how far down one there is that the wheel doesn't have now. Null: standing.</summary>
    internal float? CrouchGposeLevel(nint actor) => gposeCrouchLevels.TryGetValue(actor, out var posed) ? posed : null;

    /// <summary>Put this far down: you, an actor of yours, in GPose anyone there. The one the wheel has: the wheel's own.</summary>
    internal void CrouchPut(nint who, float level) {
        if(CrouchActor(who) is { } mine) {
            mine.Crouch = level;
            if(!people.GPosing()) return;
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
        var me = people.Acting();
        if(me != 0 && !crouchedEarly.Contains(me)) CrouchOne(me, crouchLevel);
        foreach(var remote in people.Pairs.Values)
            if(remote.Owner != 0 && Presence.Has(remote.Owner) && !crouchedEarly.Contains(remote.Owner)) CrouchOne(remote.Owner, remote.Crouch);
        var gposing = people.GPosing();
        if(gposing)
            foreach(var (actor, level) in gposeCrouchLevels)
                if(Presence.Has(actor) && !crouchedEarly.Contains(actor) && me != actor) CrouchOne(actor, level);
        // (actors of your own: as far down as their panel has them - GPose's wheel, there, if it's moved them)
        foreach(var a in people.Actors())
            if(Presence.Has(a.Address) && !crouchedEarly.Contains(a.Address) && !(gposing && gposeCrouchLevels.ContainsKey(a.Address))) CrouchOne(a.Address, a.Crouch);
        ByAddress.MakeRoom(crouchSeen, 64);
    }

    private void CrouchOne(nint who, float level, bool fromStart = false) {
        var now = clock();
        if(level > 0.001f) crouchSeen[who] = now;
        else if(!crouchSeen.TryGetValue(who, out var last)) return;
        else if(now - last > 2.0) { crouchSeen.Remove(who); return; }
        legs(who, level, fromStart);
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

    /// <summary>A point of theirs (model space) moved as the last crouch moved that part of them, and turned: the game's pose
    /// has them standing. Not crouched: as it is.</summary>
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
}
