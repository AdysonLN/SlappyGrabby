using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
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
    private const float CrouchSquat = 1f, CrouchSat = 1.4f, CrouchMost = 2f;
    // (past CrouchMost: on the knees, risen - come back up from kneeling, they stay on their knees and straighten up on
    // them, as high as a squat this much above the deepest one; higher than that, back onto the feet. CrouchRisen + (1 -
    // the squat level as high): the same number on every screen)
    private const float CrouchKneelUp = 0.25f, CrouchRisen = CrouchMost + 0.01f, CrouchTop = CrouchRisen + CrouchKneelUp;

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
    private const float CrouchStep = 0.05f;    // (a notch of the wheel: 40 of them from standing to right down - 20 squatting)
    private const float CrouchSquatDrop = 0.55f;   // (squatting all the way: the hips this far down, size 1 - a deep squat)
    // (...on the knees from there: sat back as far as puts the hips as low as the deep squat had them (worked out on the
    // body - KissLegs.cs), on to sat on the heels: this far back, degrees)
    private const float CrouchKneelSitMost = 68f;
    private float crouchLevel;                 // (0: standing - 1: sat right back on the heels)
    private KissLegs? kissLegsManual;          // (the legs asked for next: just these - nothing worked out)
    // (GPose: each actor posed there keeps how far down it was put - the one you've picked is the one the wheel moves)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, float> gposeCrouchLevels = new();
    private nint crouchFor;
    private bool crouchWasGposing;
    private nint crouchSelfCopy;      // (GPose: your own copy there - its crouch is yours again on the way out)
    private readonly Dictionary<nint, DateTime> crouchSeen = ByAddress.Map<DateTime>();   // (when each one was last down by hand: seen up again from there)

    /// <summary>Every frame (UI): the crouch key and the wheel.</summary>
    private void UpdateCrouch() {
        if(Objects.LocalPlayer is not { } self || !config.Enabled || InPvPMatch) { crouchLevel = 0f; crouchWheelWanted = false; return; }
        // (GPose, another actor picked: the one before stays down as it was - the wheel has this one's, from where it is)
        var who = SelfActor()?.Address ?? 0;
        if(Client.IsGPosing) {
            // (just in: your actors as far down as their panel had them - GPose's wheel has them from there)
            if(!crouchWasGposing) foreach(var a in actorsShown) if(a.Crouch > 0.001f) gposeCrouchLevels[a.Address] = a.Crouch;
            // (...and you, a moment in, become your own actor there: as far down as you were)
            if(crouchWasGposing && who != 0 && crouchFor != 0 && who != crouchFor && crouchFor != self.Address) {
                if(crouchLevel > 0.001f) gposeCrouchLevels[crouchFor] = crouchLevel; else gposeCrouchLevels.TryRemove(crouchFor, out _);
                crouchLevel = gposeCrouchLevels.TryRemove(who, out var had) ? had : 0f;
            }
            foreach(var actor in gposeCrouchLevels.Keys) if(!ObjectAlive(actor)) gposeCrouchLevels.TryRemove(actor, out _);
            if(GposeSelfCopy() is { } yourCopy) crouchSelfCopy = yourCopy.Address;
        } else {
            // (out again: your actors as GPose left them)
            if(crouchWasGposing) foreach(var a in actorsShown) a.Crouch = gposeCrouchLevels.TryGetValue(a.Address, out var left) ? left : crouchFor == a.Address ? crouchLevel : 0f;
            // (...and you as your own copy there had you - not whoever else you were posing as last)
            if(crouchWasGposing && crouchFor != crouchSelfCopy) crouchLevel = gposeCrouchLevels.TryGetValue(crouchSelfCopy, out var yours) ? yours : 0f;
            crouchSelfCopy = 0;
            if(!gposeCrouchLevels.IsEmpty) gposeCrouchLevels.Clear();
        }
        if(who != 0) crouchFor = who;
        crouchWasGposing = Client.IsGPosing;
        // (the wheel: taken from the game's window itself while the key's held - never the camera's then)
        var held = CapturingKey == 0 && config.CrouchKey != 0 && ComboDown(config.CrouchKey);
        crouchWheelWanted = held;
        var notches = System.Threading.Interlocked.Exchange(ref crouchWheel, 0) / 120f;
        // (Actor Controls: the wheel has the actor you control - yours stays as it is)
        if(held && notches != 0f && ActorHandsNow() is { } controlled) {
            if(!ActorLed(controlled.Address)) controlled.Crouch = CrouchWheel(controlled.Crouch, -notches * CrouchStep);
            return;
        }
        // (a hand on a counter, a wall: how far you're bent over it - SurfaceBody.cs)
        if(LeanWheel(who, held ? notches : 0f)) return;
        // (down already - a kiss, a mouth's DPS, a grab got you there: the wheel goes on from as low as that)
        if(held && notches != 0f && crouchLevel <= 0.001f && selfLegsLevelFrame >= renderFrame - 2 && selfLegsLevel > 0.02f)
            crouchLevel = selfLegsLevel > CrouchMost ? CrouchRisen + MathF.Round((selfLegsLevel - CrouchRisen) / CrouchStep) * CrouchStep : MathF.Round(selfLegsLevel / CrouchStep) * CrouchStep;
        if(held && notches != 0f) crouchLevel = CrouchWheel(crouchLevel, -notches * CrouchStep);   // (down: down - moving or not)
        // (walked off: up, and standing once they stop - the key still held: kept down, moving or not)
        if(!held && crouchLevel > 0f && kissMoves.TryGetValue(self.Address, out var move) && move.Moved > 0 && move.Moved >= renderFrame - 2) crouchLevel = 0f;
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

    private double crouchLoggedAt;
    // (how far down your legs are when it isn't the crouch key that has them, as a level of its wheel - KissLegs.cs)
    private volatile float selfLegsLevel;
    private volatile int selfLegsLevelFrame = -10;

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

    /// <summary>Sat down - on the ground or a chair (the game's sitting): their legs stay as they are - nothing crouches or
    /// kneels for a kiss or a grab; the back and the head still turn to it.</summary>
    internal static unsafe bool Seated(nint actor) =>
        actor != 0 && ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->Mode == FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.InPositionLoop;

    /// <summary>Whose the wheel's level is: yours - in GPose, who you pose as (picked only just: still the one before's, till
    /// the crouch key's next looked at; just in: yours, going on as your own actor's).</summary>
    private nint CrouchWheelFor() =>
        !Client.IsGPosing || crouchFor == 0 || crouchFor == (Objects.LocalPlayer?.Address ?? 0) ? SelfActor()?.Address ?? 0 : crouchFor;

    private float CrouchLevelOf(nint actor) =>
        actor != 0 && CrouchWheelFor() == actor ? crouchLevel : Client.IsGPosing && gposeCrouchLevels.TryGetValue(actor, out var posed) ? posed :
        IsActor(actor) ? ActorCrouchOf(actor) : RemoteFor(actor)?.Crouch ?? 0f;

    private string CrouchState() => crouchLevel > 0.001f ? FormattableString.Invariant($",\"cr\":{crouchLevel:0.##}") : string.Empty;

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

    /// <summary>The bone update: everyone who's down by hand - you, your pairs - unless a kiss or a grab has their legs
    /// this frame; scrolled back up: seen up to standing.</summary>
    private readonly HashSet<nint> crouchedEarly = new();

    /// <summary>(The bone update, before the hands) whoever strokes with a hand (a hand DPS) is crouched first - so the
    /// hand reaches for the shaft where the crouch has put it, not where it was standing.</summary>
    private unsafe void CrouchBeforeHands() {
        crouchedEarly.Clear();
        legMeasure.Clear();   // (whose legs are posed this frame: listed again as they are - KissLegs.cs)
        if(!stanceMoves.IsEmpty) StanceMovesRun();   // (into GPose / out: the legs as they were, onto the actors - GposeStance.cs)
        var now = DateTime.UtcNow;
        static bool Stroking(HandHold?[]? set) { if(set != null) foreach(var h in set) if(h is { Stroking: true, Releasing: false }) return true; return false; }
        if(SelfActor() is { } self && Stroking(hands)) { NoteCrouchPosed(self.Address, CrouchOne(self.Address, crouchLevel, now, true)); crouchedEarly.Add(self.Address); }
        // (hair, an ear, the tail in a hand - yours, a pair's, GPose's: the one it's on, and the one holding it, crouched now
        // too - the hand takes it where the crouch has it, not where it'd be standing)
        void LooseEarly(nint who) {
            if(who == 0 || crouchedEarly.Contains(who) || !ObjectAlive(who)) return;
            var level = CrouchLevelOf(who);
            if(level <= 0.001f && !crouchSeen.ContainsKey(who)) return;
            NoteCrouchPosed(who, CrouchOne(who, level, now, true));
            crouchedEarly.Add(who);
        }
        void LooseHeld(nint holder, HandHold?[]? set) {
            if(set == null) return;
            foreach(var h in set)
                if(h is { Loose: true, Releasing: false }) { LooseEarly(h.Actor); LooseEarly(holder); }
        }
        if(SelfActor() is { } me) LooseHeld(me.Address, hands);
        foreach(var remote in remotes.Values) if(remote.Owner != 0) LooseHeld(remote.Owner, remote.Hands);
        if(Client.IsGPosing) foreach(var (actor, held) in gposeHands) LooseHeld(actor, held);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && ObjectAlive(remote.Owner) && Stroking(remote.Hands)) { NoteCrouchPosed(remote.Owner, CrouchOne(remote.Owner, remote.Crouch, now, true)); crouchedEarly.Add(remote.Owner); }
        if(Client.IsGPosing)
            foreach(var (actor, level) in gposeCrouchLevels)
                if(!crouchedEarly.Contains(actor) && ObjectAlive(actor) && gposeHands.TryGetValue(actor, out var held) && Stroking(held)) { NoteCrouchPosed(actor, CrouchOne(actor, level, now, true)); crouchedEarly.Add(actor); }
        foreach(var (who, t) in tipsies) if((t.Drunk > 0 || t.High > 0 || t.Top > 0) && !LeansOn(who)) LooseEarly(who);   // (drunk: down first, then swaying from there - RpTipsyBody.cs)
        LowerPhoneHolders(LooseEarly);   // (a phone out: held from where the crouch has them - PhoneCrouch.cs)
    }

    // (each one put back as the game had them and crouched from there, before the hands this frame - the hands start from
    // the bones as they are then: put back again "as the game had them" - by the crouch's own record - the arm went back
    // to standing height on a crouched body. And which bones the crouch moved: their record's under them)
    private readonly Dictionary<nint, (int Frame, HashSet<int> Bones)> crouchPosed = ByAddress.Map<(int Frame, HashSet<int> Bones)>();

    private void NoteCrouchPosed(nint who, bool posed, bool more = false) {   // (more: on top of what it's been already this frame)
        if(!posed) return;   // (nothing put back or crouched: the hands start as ever)
        if(!crouchPosed.TryGetValue(who, out var had)) {
            ByAddress.MakeRoom(crouchPosed, 32, who);
            had = (0, new HashSet<int>());
        }
        if(!more || had.Frame != renderFrame) had.Bones.Clear();
        if(BodyFor(who).KissPosedFrame == renderFrame) had.Bones.UnionWith(kissTouched);
        crouchPosed[who] = (renderFrame, had.Bones);
    }

    // (how the crouch moved each one's head, chest and hips this frame: the game's pose, then crouched - for what's read off
    // the bone update, which sees the game's pose: hair, ears and the tail where they're drawn, not where they'd stand)
    private readonly Dictionary<nint, (int Frame, hkQsTransformf[] Before, hkQsTransformf[] After)> crouchShift = ByAddress.Map<(int Frame, hkQsTransformf[] Before, hkQsTransformf[] After)>();
    private static readonly string[] CrouchShiftBones = { "j_kao", "j_sebo_c", "j_kosi" };
    internal const int CrouchShiftHead = 0, CrouchShiftChest = 1, CrouchShiftHips = 2;

    private unsafe void NoteCrouchShift(nint who, Body body, hkaPose* pose, float level) {
        if(level <= 0.001f) { crouchShift.Remove(who); return; }
        if(!crouchShift.TryGetValue(who, out var s)) {
            ByAddress.MakeRoom(crouchShift, 32, who);
            s = (0, new hkQsTransformf[3], new hkQsTransformf[3]);
        }
        for(var k = 0; k < 3; k++) {
            var index = BoneIndex(body, pose, CrouchShiftBones[k]);
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null || !kissBefore.TryGetValue(index, out var before)) { crouchShift.Remove(who); return; }
            s.Before[k] = before;
            s.After[k] = *bone;
        }
        crouchShift[who] = (renderFrame, s.Before, s.After);
    }

    /// <summary>Whether a crouch has moved them, in the last few frames.</summary>
    private bool CrouchedLately(nint who) => crouchShift.TryGetValue(who, out var s) && renderFrame - s.Frame <= 3;

    /// <summary>...what it did to that bone of another of their skeletons - the hair's, the face's: moved with their head, a tail's with their hips.</summary>
    private Matrix4x4 CrouchedHung(nint who, string bone) {
        if(!crouchShift.TryGetValue(who, out var s)) return Matrix4x4.Identity;
        var part = bone.Contains("sippo", StringComparison.Ordinal) ? CrouchShiftHips : CrouchShiftHead;
        var before = s.Before[part];
        var after = s.After[part];
        var turn = Quaternion.Normalize(TurnOf(after) * Quaternion.Conjugate(TurnOf(before)));
        return Matrix4x4.CreateTranslation(-ToVector(before.Translation)) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(ToVector(after.Translation));
    }

    /// <summary>(Off the bone update) a point of theirs (model space) moved as the crouch moved that part of them this frame
    /// - the game's pose has them standing. Not crouched, or in the bone update: as it is.</summary>
    private Vector3 CrouchShown(nint actor, Vector3 model, int part) => OnBoneThread ? model : CrouchMoved(actor, model, part, out _);

    /// <summary>...the same whichever thread it's asked on: moved as the last crouch moved it - and turned.</summary>
    private Vector3 CrouchMoved(nint actor, Vector3 model, int part, out Quaternion turn) {
        turn = Quaternion.Identity;
        if(!crouchShift.TryGetValue(actor, out var s) || renderFrame - s.Frame > 3) return model;
        var before = s.Before[part];
        var after = s.After[part];
        var turned = Quaternion.Normalize(TurnOf(after) * Quaternion.Conjugate(TurnOf(before)));
        var moved = ToVector(after.Translation) + Vector3.Transform(model - ToVector(before.Translation), turned);
        if(!float.IsFinite(moved.X + moved.Y + moved.Z)) return model;
        turn = turned;
        return moved;
    }

    /// <summary>(The hands) whether this one was put back and crouched just now, before them - and the bones the crouch
    /// moved (none: put back only). Null: not.</summary>
    private HashSet<int>? CrouchedJustNow(nint who) => crouchPosed.TryGetValue(who, out var had) && had.Frame == renderFrame ? had.Bones : null;

    private unsafe void ApplyCrouch() {
        var now = DateTime.UtcNow;
        if(SelfActor() is { } self && !crouchedEarly.Contains(self.Address)) CrouchOne(self.Address, crouchLevel, now);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && ObjectAlive(remote.Owner) && !crouchedEarly.Contains(remote.Owner)) CrouchOne(remote.Owner, remote.Crouch, now);
        if(Client.IsGPosing)
            foreach(var (actor, level) in gposeCrouchLevels)
                if(ObjectAlive(actor) && !crouchedEarly.Contains(actor) && SelfActor()?.Address != actor) CrouchOne(actor, level, now);
        // (actors of your own: as far down as their panel has them - GPose's wheel, there, if it's moved them)
        foreach(var a in actorsShown)
            if(ObjectAlive(a.Address) && !crouchedEarly.Contains(a.Address) && !(Client.IsGPosing && gposeCrouchLevels.ContainsKey(a.Address))) CrouchOne(a.Address, a.Crouch, now);
        ByAddress.MakeRoom(crouchSeen, 64);
    }

    /// <summary><paramref name="fromStart"/> (before the hands): every bone put back as the game had it first - a pose the
    /// game didn't pose again (paused GPose) is last frame's crouch and hands, else, and the hands would start from those.
    /// True: put back (and crouched).</summary>
    private unsafe bool CrouchOne(nint who, float level, DateTime now, bool fromStart = false) {
        if(level > 0.001f) crouchSeen[who] = now;
        else if(!crouchSeen.TryGetValue(who, out var last)) return false;
        else if((now - last).TotalSeconds > 2.0) { crouchSeen.Remove(who); return false; }
        if(carryPosed.Contains(who) || carryCarriers.Contains(who)) return false;
        if(kissStances.TryGetValue(who, out var stance) && stance.DoneFrame == renderFrame) {   // (theirs to change, below: not asked of the scene)
            // (the legs were put where they are already this frame - under a kiss, a grab: where the wheel has them, for the next)
            if(level > 0.001f) { stance.From = stance.To = CrouchLegs(level); stance.KissedFrame = renderFrame; stance.Held = false; }
            return false;
        }
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return false;
        var body = HandBody(who);
        var head = BoneIndex(body, pose, "j_kao");
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(head < 0 || count <= 0 || count > 4096 || head >= count) return false;
        var unit = KissUnit(body, pose, count);
        if(unit <= 0f) return false;
        kissBefore.Clear();
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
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
        kissLegsManual = CrouchLegs(level);
        try { KissLegsApply(who, body, pose, count, unit, KissLipsOf(who, pose, head, RestTransform(pose, head).Turn, unit), default, default, 0f, true, out _); }
        finally { kissLegsManual = null; }
        NoteCrouchShift(who, body, pose, level);
        if(crouchLog) { crouchLoggedAt = clock.Elapsed.TotalSeconds; CrouchLog(who, body, pose, level, ankleGame, toeGame); }
        ArmsPutBack(body, pose, count, SelfActor() is { } mine && mine.Address == who ? hands : RemoteFor(who)?.Hands);
        if(kissTouched.Count > 0) KissDone(who, body, pose, count);
        return fromStart;
    }
}
