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
    /// <param name="Acting">Who you are now: in GPose, who you pose as.</param>
    /// <param name="Actors">Actors of your own.</param>
    /// <param name="Pair">How far down a pair is, as they send it. A copy of one: as they are. Anybody else: 0.</param>
    internal readonly record struct People(Func<nint> Acting, Func<ActorOne[]> Actors, Func<nint, float> Pair);

    // (0 to Squat: squatting, the feet flat - straight down, the knees bending, right down into a deep squat; to
    // Sat: down on the knees - as low as the squat left them, sat back onto the heels from there; to Most:
    // folded forward over the knees)
    internal const float Squat = 1f, Sat = 1.4f, Most = 2f;
    // (past Most: on the knees, risen - come back up from kneeling, they stay on their knees and straighten up on
    // them, as high as a squat this much above the deepest one; higher than that, back onto the feet. Risen + (1 -
    // the squat level as high): the same number on every screen)
    internal const float KneelUp = 0.25f, Risen = Most + 0.01f, Top = Risen + KneelUp;

    /// <summary>The wheel turned: down by this much (up: below 0) from a level. Down: squatting all the way, then onto the
    /// knees; up from the knees: risen on them first, then onto the feet.</summary>
    internal static float Wheel(float level, float down) {
        if(level > Most) {
            var high = Squat - (level - Risen) + down;   // (as high as the squat at this level)
            if(high > Squat + 1e-4f) return MathF.Min(high, Most);
            if(high < Squat - KneelUp - 1e-4f) return MathF.Max(high, 0f);
            return Risen + (Squat - high);
        }
        // (kept on the wheel's own notches: added up notch by notch, the deepest squat came out a hair past it - on the knees
        // already, and up from there straight back onto the feet)
        var next = MathF.Round((level + down) / Step) * Step;
        level = MathF.Round(level / Step) * Step;
        if(down < 0f && level > Squat + 1e-4f && next < Squat + 1e-4f) return Risen + Math.Clamp(Squat - next, 0f, KneelUp);
        return Math.Clamp(next, 0f, Most);
    }
    internal const float Step = 0.05f;    // (a notch of the wheel: 40 of them from standing to right down - 20 squatting)
    internal const float SquatDrop = 0.55f;   // (squatting all the way: the hips this far down, size 1 - a deep squat)
    // (...on the knees from there: sat back as far as puts the hips as low as the deep squat had them (worked out on the
    // body - KissLegs.cs), on to sat on the heels: this far back, degrees)
    internal const float KneelSitMost = 68f;
    internal const float BowMost = 80f * MathF.PI / 180f;   // (folded forward all the way: over at the hips by that)

    // ---- how far down each one is

    private float yours;                 // (0: standing - 1: sat right back on the heels)
    // (GPose: each actor posed there keeps how far down it was put - the one you've picked is the one the wheel moves)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, float> gposeLevels = new();
    private nint self, wheelFor;     // (your own character, not a copy; and whose the wheel is)
    private bool wasGposing;
    private nint selfCopy;      // (GPose: your own copy there - its crouch is yours again on the way out)
    // (how far down your legs are when it isn't the crouch key that has them, as a level of its wheel - KissLegs.cs)
    private volatile float legsLevel;
    private volatile int legsLevelFrame = -10;

    /// <summary>How far down the wheel has you - in GPose, the one you pose as.</summary>
    internal float Yours => yours;
    /// <summary>Up: the wheel's one.</summary>
    internal void Stand() => yours = 0f;

    /// <summary>(Every frame, the UI's, before the wheel) who it has: into GPose and out again, another one picked there. Each keeps how far down they are.</summary>
    /// <param name="self">Your own character, <paramref name="who"/>: who you pose as (0: nobody). <paramref name="copy"/>: your own copy in GPose, 0 while it isn't there.</param>
    internal void Whose(nint self, nint who, nint copy) {
        this.self = self;
        var gposing = Client.IsGPosing;
        // (GPose, another actor picked: the one before stays down as it was - the wheel has this one's, from where it is)
        if(gposing) {
            // (just in: your actors as far down as their panel had them - GPose's wheel has them from there)
            if(!wasGposing) foreach(var a in people.Actors()) if(a.Crouch > 0.001f) gposeLevels[a.Address] = a.Crouch;
            // (...and you, a moment in, become your own actor there: as far down as you were)
            if(wasGposing && who != 0 && wheelFor != 0 && who != wheelFor && wheelFor != self) {
                if(yours > 0.001f) gposeLevels[wheelFor] = yours; else gposeLevels.TryRemove(wheelFor, out _);
                yours = gposeLevels.TryRemove(who, out var had) ? had : 0f;
            }
            foreach(var actor in gposeLevels.Keys) if(!Presence.Has(actor)) gposeLevels.TryRemove(actor, out _);
            if(copy != 0) selfCopy = copy;
        } else {
            // (out again: your actors as GPose left them)
            if(wasGposing) foreach(var a in people.Actors()) a.Crouch = gposeLevels.TryGetValue(a.Address, out var left) ? left : wheelFor == a.Address ? yours : 0f;
            // (...and you as your own copy there had you - not whoever else you were posing as last)
            if(wasGposing && wheelFor != selfCopy) yours = gposeLevels.TryGetValue(selfCopy, out var mine) ? mine : 0f;
            selfCopy = 0;
            if(!gposeLevels.IsEmpty) gposeLevels.Clear();
        }
        if(who != 0) wheelFor = who;
        wasGposing = gposing;
    }

    /// <summary>The wheel turned by so many notches, up above 0.</summary>
    internal void Turn(float notches) {
        // (down already - a kiss, a mouth's DPS, a grab got you there: the wheel goes on from as low as that)
        if(yours <= 0.001f && legsLevelFrame >= renderFrame - 2 && legsLevel > 0.02f)
            yours = legsLevel > Most ? Risen + MathF.Round((legsLevel - Risen) / Step) * Step : MathF.Round(legsLevel / Step) * Step;
        yours = Wheel(yours, -notches * Step);   // (down: down - moving or not)
    }

    // (an actor's own level outside GPose - the one the panel and Actor Controls share)
    internal static void TurnActor(ActorOne actor, float notches) => actor.Crouch = Wheel(actor.Crouch, -notches * Step);
    internal static void StandActor(ActorOne actor) => actor.Crouch = 0f;

    /// <summary>(The bone update) a kiss, a mouth's DPS or a grab has your legs: as low as this, on the wheel.</summary>
    internal void LegsAt(float level) {
        legsLevel = level;
        legsLevelFrame = renderFrame;
    }

    /// <summary>Whose the wheel's level is: yours - in GPose, who you pose as (picked only just: still the one before's, till
    /// the crouch key's next looked at; just in: yours, going on as your own actor's).</summary>
    private nint WheelFor() =>
        !Client.IsGPosing || wheelFor == 0 || wheelFor == self ? people.Acting() : wheelFor;

    private ActorOne? ActorAt(nint who) { foreach(var a in people.Actors()) if(a.Address == who) return a; return null; }

    /// <summary>How far down somebody is by hand: you, a pair, an actor of yours, anyone posed in GPose.</summary>
    internal float Level(nint actor) =>
        actor != 0 && WheelFor() == actor ? yours : Client.IsGPosing && gposeLevels.TryGetValue(actor, out var posed) ? posed :
        actor == 0 ? 0f : ActorAt(actor) is { } mine ? mine.Crouch : people.Pair(actor);

    /// <summary>How far down an actor of yours is - in GPose, as GPose has it (posed as: the wheel's own).</summary>
    internal float LevelOf(ActorOne a) =>
        !Client.IsGPosing ? a.Crouch : WheelFor() == a.Address ? yours : gposeLevels.TryGetValue(a.Address, out var posed) ? posed : 0f;

    /// <summary>In GPose, how far down one there is that the wheel doesn't have now. Null: standing.</summary>
    internal float? GposeLevel(nint actor) => gposeLevels.TryGetValue(actor, out var posed) ? posed : null;

    /// <summary>Put this far down: you, an actor of yours, in GPose anyone there. The one the wheel has: the wheel's own.</summary>
    internal void Set(nint who, float level) {
        if(ActorAt(who) is { } mine) {
            mine.Crouch = level;
            if(!Client.IsGPosing) return;
        }
        if(WheelFor() == who) yours = level;
        else if(level > 0.001f) gposeLevels[who] = level;
        else gposeLevels.TryRemove(who, out _);
    }

    /// <summary>(GPose) who's down, and how far. The wheel's in with the rest: another actor targeted, nothing's changed.</summary>
    internal List<(nint Actor, float Level)> All() {
        var all = new List<(nint Actor, float Level)>();
        foreach(var (actor, level) in gposeLevels) all.Add((actor, level));
        if(yours > 0.001f) all.Add((WheelFor(), yours));
        return all;
    }

    /// <summary>Turned off: standing, in GPose too.</summary>
    internal void Over() {
        yours = 0;
        gposeLevels.Clear();
    }

    internal string State() => yours > 0.001f ? FormattableString.Invariant($",\"cr\":{yours:0.##}") : string.Empty;

    /// <summary>How far down a pair says they are.</summary>
    internal static float Read(JsonElement d) =>
        d.TryGetProperty("cr", out var level) && level.ValueKind == JsonValueKind.Number && level.TryGetSingle(out var down) && float.IsFinite(down) ? Math.Clamp(down, 0f, Top) : 0f;

    /// <summary>How far down, as legs: squatting lower and lower (the feet flat, the body straight down - not leant, not
    /// moved back) right down into a deep squat - then on both knees, as low as that, and sat back on the heels.</summary>
    internal static KissLegs Legs(float level) {
        level = Math.Clamp(level, 0f, Top);
        // (risen on the knees: as high as the squat that far above the deepest - worked out on the body, KissLegs.cs)
        if(level > Most) return new KissLegs { Ok = true, Kneel = true, Straight = true, Rise = Math.Clamp(Squat - (level - Risen), Squat - KneelUp, Squat) };
        if(level <= Squat + 0.001f) {
            level = MathF.Min(level, Squat);
            var squat = level / Squat;
            return new KissLegs { Ok = true, Drop = SquatDrop * squat, Straight = true };
        }
        // (past sat on the heels: folded forward over the knees, little by little - right down, the face by the floor)
        var sat = MathF.Min(level, Sat);
        var along = (sat - Squat) / (Sat - Squat);
        return new KissLegs { Ok = true, Kneel = true, Straight = true, KneelT = along, Bow = MathF.Max(level - Sat, 0f) / (Most - Sat) * BowMost };
    }

    // ---- the bone update: everyone who's down by hand - you, your pairs - unless a kiss or a grab has their legs this
    // frame; scrolled back up: seen up to standing

    private readonly Dictionary<nint, double> seen = ByAddress.Map<double>();   // (when each one was last down by hand: seen up again from there)
    private readonly HashSet<nint> early = new();

    /// <summary>(Before the hands) a new frame: nobody's been seen to yet.</summary>
    internal void Begin() => early.Clear();

    /// <summary>(Before the hands) crouched first, so that a hand reaches from and to where the crouch has them, not where they were standing. Up already: put
    /// back as the game had them, and seen to all the same.</summary>
    internal void First(nint who, float level) {
        if(early.Contains(who)) return;
        One(who, level, true);
        early.Add(who);
    }

    /// <summary>...only if they're down, or on their way up.</summary>
    internal void FirstIfDown(nint who) {
        if(who == 0 || early.Contains(who) || !Presence.Has(who)) return;
        var level = Level(who);
        if(level > 0.001f || seen.ContainsKey(who)) First(who, level);
    }

    /// <summary>Seen to this frame already, before the rest.</summary>
    internal bool PosedEarly(nint who) => early.Contains(who);

    /// <summary>(In the middle of it) down by hand: crouched now, for what comes next to measure them so.</summary>
    internal void Down(nint who) {
        var level = Level(who);
        if(level > 0.001f) One(who, level);
    }

    /// <summary>...once a frame: not again with everybody.</summary>
    internal void DownOnce(nint who) {
        if(early.Contains(who) || Level(who) <= 0.001f) return;
        Down(who);
        early.Add(who);
    }

    /// <summary>(After the kisses) you, if you haven't been seen to yet. The pairs next, then the others.</summary>
    internal void ApplyYou() {
        var me = people.Acting();
        if(me != 0 && !early.Contains(me)) One(me, yours);
    }

    /// <summary>...a pair.</summary>
    internal void ApplyPair(nint who, float level) {
        if(who != 0 && Presence.Has(who) && !early.Contains(who)) One(who, level);
    }

    /// <summary>...and whoever GPose or an actor's panel has down.</summary>
    internal void ApplyOthers() {
        var me = people.Acting();
        var gposing = Client.IsGPosing;
        if(gposing)
            foreach(var (actor, level) in gposeLevels)
                if(Presence.Has(actor) && !early.Contains(actor) && me != actor) One(actor, level);
        // (actors of your own: as far down as their panel has them - GPose's wheel, there, if it's moved them)
        foreach(var a in people.Actors())
            if(Presence.Has(a.Address) && !early.Contains(a.Address) && !(gposing && gposeLevels.ContainsKey(a.Address))) One(a.Address, a.Crouch);
        ByAddress.MakeRoom(seen, 64);
    }

    private void One(nint who, float level, bool fromStart = false) {
        var now = clock();
        if(level > 0.001f) seen[who] = now;
        else if(!seen.TryGetValue(who, out var last)) return;
        else if(now - last > 2.0) { seen.Remove(who); return; }
        legs(who, level, fromStart);
    }

    /// <summary>Down by hand a moment ago: now, or on their way up.</summary>
    internal bool SeenDown(nint who) => seen.ContainsKey(who);
    /// <summary>Something else has taken their legs over from the crouch: not seen up from it.</summary>
    internal void Forget(nint who) => seen.Remove(who);

    // ---- what it did to them

    // (each one put back as the game had them and crouched from there, before the hands this frame - the hands start from
    // the bones as they are then: put back again "as the game had them" - by the crouch's own record - the arm went back
    // to standing height on a crouched body. And which bones the crouch moved: their record's under them)
    private readonly Dictionary<nint, (int Frame, HashSet<int> Bones)> posedBones = ByAddress.Map<(int Frame, HashSet<int> Bones)>();

    /// <summary>(Before the hands) put back and posed, by the crouch or whoever else has their legs.</summary>
    /// <param name="moved">Which bones: null, none.</param>
    /// <param name="more">On top of what it's been already this frame.</param>
    internal void NotePosed(nint who, HashSet<int>? moved, bool more = false) {
        if(!posedBones.TryGetValue(who, out var had)) {
            ByAddress.MakeRoom(posedBones, 32, who);
            had = (0, new HashSet<int>());
        }
        if(!more || had.Frame != renderFrame) had.Bones.Clear();
        if(moved != null) had.Bones.UnionWith(moved);
        posedBones[who] = (renderFrame, had.Bones);
    }

    /// <summary>(The hands) whether this one was put back and crouched just now, before them - and the bones the crouch
    /// moved (none: put back only). Null: not.</summary>
    internal HashSet<int>? PosedNow(nint who) => posedBones.TryGetValue(who, out var had) && had.Frame == renderFrame ? had.Bones : null;

    // (how the crouch moved each one's head, chest and hips this frame: the game's pose, then crouched - for what's read off
    // the bone update, which sees the game's pose: hair, ears and the tail where they're drawn, not where they'd stand)
    private readonly Dictionary<nint, (int Frame, hkQsTransformf[] Before, hkQsTransformf[] After)> shifts = ByAddress.Map<(int Frame, hkQsTransformf[] Before, hkQsTransformf[] After)>();
    internal static readonly string[] ShiftBones = { "j_kao", "j_sebo_c", "j_kosi" };
    internal const int ShiftHead = 0, ShiftChest = 1, ShiftHips = 2;

    /// <summary>The crouch has moved them: each of ShiftBones as the game had it, and as it is now.</summary>
    internal void Shifted(nint who, ReadOnlySpan<hkQsTransformf> before, ReadOnlySpan<hkQsTransformf> after) {
        if(!shifts.TryGetValue(who, out var s)) {
            ByAddress.MakeRoom(shifts, 32, who);
            s = (0, new hkQsTransformf[3], new hkQsTransformf[3]);
        }
        before.CopyTo(s.Before);
        after.CopyTo(s.After);
        shifts[who] = (renderFrame, s.Before, s.After);
    }
    /// <summary>They're where the game has them.</summary>
    internal void NotShifted(nint who) => shifts.Remove(who);

    /// <summary>A crouch has moved them, this frame or in the last few.</summary>
    internal bool Shifts(nint who) => shifts.TryGetValue(who, out var s) && renderFrame - s.Frame <= 3;

    /// <summary>A point of theirs (model space) moved as the last crouch moved that part of them, and turned: the game's pose
    /// has them standing. Not crouched: as it is.</summary>
    internal Vector3 Moved(nint actor, Vector3 model, int part, out Quaternion turn) {
        turn = Quaternion.Identity;
        if(!Shifts(actor)) return model;
        var (_, befores, afters) = shifts[actor];
        var before = befores[part];
        var after = afters[part];
        var turned = Quaternion.Normalize(TurnOf(after) * Quaternion.Conjugate(TurnOf(before)));
        var moved = ToVector(after.Translation) + Vector3.Transform(model - ToVector(before.Translation), turned);
        if(!float.IsFinite(moved.X + moved.Y + moved.Z)) return model;
        turn = turned;
        return moved;
    }

    /// <summary>What it did to that bone of another of their skeletons - the hair's, the face's: moved with their head, a tail's with their hips.</summary>
    internal Matrix4x4 Hung(nint actor, string bone) {
        if(!Shifts(actor)) return Matrix4x4.Identity;
        var (_, befores, afters) = shifts[actor];
        var part = bone.Contains("sippo", StringComparison.Ordinal) ? ShiftHips : ShiftHead;
        var before = befores[part];
        var after = afters[part];
        var turn = Quaternion.Normalize(TurnOf(after) * Quaternion.Conjugate(TurnOf(before)));
        return Matrix4x4.CreateTranslation(-ToVector(before.Translation)) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(ToVector(after.Translation));
    }
}
