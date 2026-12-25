using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Playback.Control.Default;

namespace GrabbySlappy;

// DPS line-up: before a DPS starts, you're moved (SimpleHeels' temp offset and rotation) so the shaft's bone sits on the
// spot's - the pussy's, the butthole's, or the lips' middle. Both animations held at their first frame while it's
// measured, nothing of ours on the bones (no dangle, no DPS yet); then the DPS starts. Its end: the offset goes again.
public sealed partial class Plugin {
    internal sealed class LineUpJob {
        public nint Partner;
        public string Ident = string.Empty;
        public int Which;
        public bool Bottom;
        public double Started;
        public long ReadyFrame;
        public bool Zeroed;
        public Vector3 Auto;
        public float AutoRotation, Gain = 1f;
        public float? OffsetYaw, LastRotationError;
        public Vector3? LastDelta;
        public (float Command, float Error)? RotationSample;
        public (Vector3 Command, Vector3 Bone)? MoveSample;
        public (Vector3 Auto, float Rotation, float Error)? Best;
        public int Passes, SettleTries;
    }

    private LineUpJob? lineUp;
    private (nint Partner, int Which, bool Bottom)? linedUpFor;   // (the offset in place for this DPS - left as it is when it ends)
    private bool lineUpHeelsMissingSaid;
    // (what the render hook saw last: your bone and theirs, and which way each faces)
    private readonly object lineUpGate = new();
    private (long Frame, bool Ok, Vector3 From, Vector3 To, float MyYaw, float TheirYaw, float MyRotation) lineUpSeen;
    private readonly Dictionary<nint, float> lineUpFrozen = new();   // (animation controls held still: their speed before)
    private readonly HashSet<nint> lineUpFrozenActors = ByAddress.Set();       // (whose they are - let go of once it's over)

    // (a DPS with you that's just kicked in: both your animations started over together, on your screen - theirs does the same)
    // (each DPS pair, when last seen: gone a moment - redrawn, a frame unresolved - isn't new when it's back)
    private readonly Dictionary<(nint From, nint On), double> dpsWereOn = ByAddress.Map<(nint From, nint On), double>(k => k.From, k => k.On);
    // (each one in a DPS: their model, last seen - a new one is a redraw (Mare, Glamourer: on your screen only), their
    // animation started again with it; their chain started over together a moment later, once it's drawn)
    private readonly Dictionary<nint, (nint Draw, double Seen)> dpsDraws = ByAddress.Map<(nint Draw, double Seen)>();
    private readonly Dictionary<nint, double> dpsRedrawSyncAt = ByAddress.Map<double>();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint A, nint B)> animSyncs = new();

    private void ClearDpsWatch() {
        dpsNow = [];
        dpsWereOn.Clear();
        dpsDraws.Clear();
        dpsRedrawSyncAt.Clear();
        animSyncs.Clear();
    }

    // Every DPS chain on your screen kept in step: a chain started, someone new in it, or one come into view - all of it
    // (only that chain: any other going near it left as it is) started over together. A pair switching spot isn't new.
    private void WatchDpsStarts() {
        if(!WorldSteady()) return;
        var me = SelfActor()?.Address ?? 0;
        // (by the two of them, whichever spot)
        var now = new HashSet<(nint, nint)>();
        var fresh = new List<nint>();
        var alignOpen = false;
        var at = clock.Elapsed.TotalSeconds;
        foreach(var (from, on, which, _) in dpsNow) {
            if(!now.Add((from, on))) continue;
            var seen = dpsWereOn.TryGetValue((from, on), out var last) && at - last < 2;
            dpsWereOn[(from, on)] = at;
            if(seen) continue;
            fresh.Add(from);
            // (one with you begun - whoever started it: the align nudge out. Not for a hand: the arm reaches)
            alignOpen |= from != on && (from == me || on == me) && !DpsHand(which);
            // (theirs into your mouth, just started: your target dropped - your head stays as the animation has it)
            if(which == 2 && on == me && Objects.LocalPlayer?.Address == me) Targets.Target = null;
        }
        foreach(var gone in dpsWereOn.Where(e => at - e.Value >= 2).Select(e => e.Key).ToList()) dpsWereOn.Remove(gone);
        // (redrawn: their chain started over half a second on - the new model playing by then)
        // UpdateLineUp runs before UpdateDps. Either actor from the previous frame may already be gone.
        // Only read models from the current object table, once per actor even in a chain.
        if(now.Count > 0) {
            var actors = new HashSet<nint>();
            foreach(var (from, on) in now) { actors.Add(from); actors.Add(on); }
            foreach(var obj in Objects) {
                if(actors.Count == 0) break;
                var actor = obj.Address;
                if(!actors.Remove(actor)) continue;
                var draw = DrawOf(actor);
                if(draw == 0) continue;   // (mid redraw: the old one kept till the new one's there)
                if(dpsDraws.TryGetValue(actor, out var was) && was.Draw != draw && at - was.Seen < 2) {
                    dpsRedrawSyncAt[actor] = at + 0.5;
                    if(LoggingOn) Log.Warning($"[animsync] {NameOf(actor)} redrawn - their DPS chain started over in a moment");
                }
                dpsDraws[actor] = (draw, at);
            }
        }
        foreach(var actor in dpsRedrawSyncAt.Where(e => at >= e.Value).Select(e => e.Key).ToList()) {
            dpsRedrawSyncAt.Remove(actor);
            if(ObjectAlive(actor)) fresh.Add(actor);
        }
        foreach(var gone in dpsDraws.Where(e => at - e.Value.Seen >= 2).Select(e => e.Key).ToList()) dpsDraws.Remove(gone);
        if(alignOpen && config.AutoAlign && lineUp == null && !AnimHeld(me)) alignDrawerOpen = true;   // (another plugin places you: nothing to nudge)
        if(fresh.Count == 0 || lineUp != null || !config.AutoAlign) return;
        // (a chain the climax sequence is playing: left to it)
        var sequenced = SequenceOn ? new HashSet<nint>(TimelineGroup(SequenceLead())) : null;
        var synced = new HashSet<nint>();
        foreach(var start in fresh) {
            if(synced.Contains(start)) continue;
            var chain = DpsChainOf(start, withSelf: true);
            if(sequenced != null && chain.Exists(sequenced.Contains)) { synced.UnionWith(chain); continue; }
            // (a GPose pair another plugin put there - IPC: its timing is that plugin's, not started over here)
            var started = 0;
            foreach(var actor in chain) {
                if(!synced.Add(actor)) continue;
                if(dpsPoseByIpc.Any(k => k.Giver == actor || k.Receiver == actor) || TimedByIpc(actor)) continue;
                animSyncs.Enqueue((actor, 0));
                started++;
            }
            if(LoggingOn && started > 0) Log.Warning($"[animsync] a DPS chain of {chain.Count} started over together");
        }
    }

    /// <summary>Their model drawn now (0: none).</summary>
    internal static unsafe nint DrawOf(nint actor) => actor == 0 ? 0 : (nint)((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)actor)->DrawObject;

    /// <summary>(/slappy sync) everyone in a DPS around you: their animations started over together - on your screen.</summary>
    internal void AnimSyncCommand() {
        var who = new HashSet<nint>();
        foreach(var (from, on, _, _) in dpsNow) { who.Add(from); who.Add(on); }
        if(who.Count == 0) { Say("[Slappy & Grabby] nobody around you is in a DPS."); return; }
        who.RemoveWhere(TimedByIpc);
        if(who.Count == 0) { Say("[Slappy & Grabby] not synced: another plugin plays their animations now."); return; }
        foreach(var actor in who) animSyncs.Enqueue((actor, 0));
        Say($"[Slappy & Grabby] synced: {who.Count} in a DPS started over together.");
    }

    /// <summary>Every animation on them back to its start (what's fading out left as it is).</summary>
    private unsafe void RestartAnimations(nint actor) {
        if(actor == 0 || !ObjectAlive(actor)) return;
        foreach(var pointer in AnimationControls(actor)) {
            var control = (hkaDefaultAnimationControl*)pointer;
            if(control->EaseStatus == hkaDefaultAnimationControl.EaseStatusEnum.EasingOut || control->PlaybackSpeed <= 0) continue;
            control->hkaAnimationControl.LocalTime = 0f;
        }
    }

    private const int LineUpSettleFrames = 3;
    private const float LineUpTolerance = 0.001f;
    // (the mouth: the lips' middle this far from the shaft's tip - in the giver's facing axes, as made in Blender)
    private static readonly Vector3 LineUpMouthOffset = new(-0.00447f, -0.01078f, -0.00143f);
    private static readonly string[] LineUpLips = { "j_f_ulip_01_l", "j_f_ulip_01_r", "j_f_dlip_01_l", "j_f_dlip_01_r" };

    internal static string[] LineUpShaft(int which) => new[] { which == 2 ? "iv_ochinko_f" : "iv_ochinko_d" };
    internal static string[] LineUpHole(int which) => which switch { 0 => new[] { "iv_omanko" }, 1 => new[] { "iv_koumon" }, DpsTits => new[] { "j_mune_l", "j_mune_r" }, _ => LineUpLips };

    internal bool LineUpFor(nint actor) => lineUp is { } job && (actor == job.Partner || actor == (Objects.LocalPlayer?.Address ?? 0));

    internal static string HeelsSet(Vector3 offset, float degrees) => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"/heels temp set height {offset.Y:0.#####} forward {offset.Z:0.#####} left {offset.X:0.#####} rotate {degrees:0.###} silent");
    private const string HeelsReset = "/heels temp reset";

    internal static bool Heels(string command) {
        try { return Commands.ProcessCommand(command); } catch(Exception) { return false; }
    }

    private (Vector3 Offset, float Turn, Vector3 Stood)? heelsLast;   // (the offset we last put on you, and where you stood)

    private bool HeelsPut(Vector3 offset, float degrees) {
        heelsLast = (offset, degrees, Objects.LocalPlayer?.Position ?? default);
        return Heels(HeelsSet(offset, degrees));
    }

    private bool HeelsOff() {
        heelsLast = null;
        alignLeft = null;
        alignNudge = Vector3.Zero;
        alignNudgeTurn = 0f;
        return Heels(HeelsReset);
    }

    /// <summary>The offset an earlier DPS left you with, if you're still drawn off by it (none: it's been taken off since).</summary>
    private unsafe (Vector3 Auto, float Rotation)? HeelsLeft() {
        if(heelsLast is not { } last || Objects.LocalPlayer is not { } me) return null;
        var obj = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)me.Address;
        if(obj->DrawObject == null) return null;
        var off = (Vector3)obj->DrawObject->Object.Position - (Vector3)obj->Position;
        var wide = new Vector2(last.Offset.X, last.Offset.Z).Length();
        var there = wide >= 0.03f ? MathF.Abs(new Vector2(off.X, off.Z).Length() - wide) < 0.03f : Vector3.Distance(me.Position, last.Stood) < 1f;
        return there ? (last.Offset, last.Turn) : null;
    }

    /// <summary>(A Give / Receive) lined up first - then the DPS. Without SimpleHeels: straight to the DPS.</summary>
    private void LineUpThenDps(nint who, string ident, int which, bool bottom) {
        CancelLineUp(false);
        // (auto align off - or already in a DPS with someone else, lined up for them: straight to it, the offset left as it is)
        var me = Objects.LocalPlayer?.Address ?? 0;
        var another = false;
        foreach(var (from, on, _, _) in dpsNow) if((from == me && on != who) || (on == me && from != who)) { another = true; break; }
        // (a hand: the arm reaches it - nothing to line up; the mouth, the breasts: the body goes to it itself - the head
        // leans in, you crouch to it - so neither's moved)
        // (another plugin's animation on either of you: placed by it - AnimSync.cs)
        if(!config.AutoAlign || another || DpsHand(which) || which == 2 || which == DpsTits || AnimHeld(me) || AnimHeld(who)) {
            if(which == 2 && bottom) Targets.Target = null;
            DpsBegin(who, ident, which, bottom);
            return;
        }
        // (it in your mouth: no target - a target turns the head to it, and the lips with it)
        if(which == 2 && bottom) Targets.Target = null;
        ResetLineUpOffset();
        if(!HeelsOff()) {
            if(!lineUpHeelsMissingSaid) { lineUpHeelsMissingSaid = true; Say("[Slappy & Grabby] SimpleHeels isn't installed or enabled - the DPS starts without lining you up."); }
            DpsBegin(who, ident, which, bottom);
            return;
        }
        // (what would bend the shaft or the spot meanwhile: off - the DPS that'd be ended anyway)
        foreach(var old in myDps.ToArray())
            if((!bottom && !old.Bottom) || (bottom && old.Bottom && old.Hole == which) || old.Target == who) DpsStop(old, string.Empty);
        // (yours going in: hard at once - it's lined up by its hard shape)
        if(!bottom && me != 0) softSnapHard.Enqueue(SelfActor()?.Address ?? me);
        lineUp = new LineUpJob { Partner = who, Ident = ident, Which = which, Bottom = bottom, Started = clock.Elapsed.TotalSeconds, ReadyFrame = renderFrame + LineUpSettleFrames };
        Say($"[Slappy & Grabby] lining you up with {NameOf(who)}...");
    }

    /// <summary>A line-up going on: stopped (the offset back to none).</summary>
    internal void CancelLineUp(bool say = true) {
        if(lineUp == null) return;
        lineUp = null;
        HeelsOff();
        if(say) Say("[Slappy & Grabby] lining up stopped.");
    }

    private void ResetLineUpOffset() {
        alignBase = null;
        alignNudgeOwn = false;
        if(linedUpFor == null) return;
        linedUpFor = null;
        HeelsOff();
    }

    // The DPS window's align drawer (DpsWindows.cs): your own nudge on top of where the line-up put you - moved and
    // turned by SimpleHeels as the line-up does. Each line-up starts it at none.
    private (Vector3 Auto, float Rotation)? alignBase;   // (where the line-up put you - none: not lined up now)
    internal Vector3 alignNudge;                          // (cm: +X your left, +Y up, +Z forward)
    internal float alignNudgeTurn;                        // (degrees)
    internal bool alignDrawerOpen;
    private bool alignNudgeOwn;   // (a nudge put on with no line-up under it - auto align off: taken off again as the DPS ends)
    private bool alignInDpsWas;
    private (Vector3 Auto, float Rotation)? alignLeft;   // (not lined up now, but still where an earlier line-up or nudge put you: on from there)
    private double alignDpsSeenAt = double.MinValue;     // (a DPS with you last seen - yours, or one someone else started)
    // (usable in any DPS with you in it, whoever started it: on top of the line-up's offset - or, none, from where you are)
    internal bool AlignNudgeReady => lineUp == null && (linedUpFor != null || AlignInDps) && !AnimHeld(Objects.LocalPlayer?.Address ?? 0);
    private bool AlignInDps => myDps.Count > 0 || clock.Elapsed.TotalSeconds - alignDpsSeenAt < 2;   // (gone a moment isn't over)

    /// <summary>The nudge as set now, on top of the line-up's offset (none: from nothing).</summary>
    internal void AlignNudgeApply() {
        if(!AlignNudgeReady) return;
        (Vector3 Auto, float Rotation) b = linedUpFor != null && alignBase is { } lined ? lined : alignLeft ?? (Vector3.Zero, 0f);
        if(linedUpFor == null) alignNudgeOwn = alignNudge != Vector3.Zero || MathF.Abs(alignNudgeTurn) > 0.001f;
        if(alignNudgeOwn || linedUpFor != null || alignLeft != null) HeelsPut(b.Auto + alignNudge / 100f, WrapDegrees(b.Rotation + alignNudgeTurn));
        else HeelsOff();
    }

    /// <summary>(Every frame) a DPS of yours begun: the nudge from none; all over: the nudge forgotten (you stay where you are).</summary>
    private void WatchAlignNudge() {
        if(Client.IsGPosing) return;   // (left as it is, for after)
        var me = SelfActor()?.Address ?? 0;
        if(me != 0) foreach(var (from, on, _, _) in dpsNow) if(from == me || on == me) { alignDpsSeenAt = clock.Elapsed.TotalSeconds; break; }
        var inDps = AlignInDps || lineUp != null;
        if(inDps && !alignInDpsWas && linedUpFor == null) { alignNudge = Vector3.Zero; alignNudgeTurn = 0f; alignLeft = HeelsLeft(); }
        if(!inDps && alignInDpsWas) {
            alignNudgeOwn = false;
            alignNudge = Vector3.Zero;
            alignNudgeTurn = 0f;
            alignLeft = null;
            alignDrawerOpen = false;
        }
        alignInDpsWas = inDps;
    }

    /// <summary>(The render hook, before anything of ours) the two held at their first frame - and their bones read.</summary>
    private unsafe void LineUpRender() {
        while(animSyncs.TryDequeue(out var pair)) { RestartAnimations(pair.A); RestartAnimations(pair.B); }
        var job = lineUp;
        var me = Objects.LocalPlayer?.Address ?? 0;
        if(job == null || me == 0) { if(lineUpFrozen.Count > 0) LineUpRelease(); return; }
        LineUpHold(me);
        LineUpHold(job.Partner);
        if(!ObjectAlive(job.Partner)) { lock(lineUpGate) lineUpSeen = (renderFrame, false, default, default, 0, 0, 0); return; }
        var ok = BonesCenter(me, job.Bottom ? LineUpHole(job.Which) : LineUpShaft(job.Which), out var from, out var myYaw) &
                 BonesCenter(job.Partner, job.Bottom ? LineUpShaft(job.Which) : LineUpHole(job.Which), out var to, out var theirYaw);
        var rotation = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)me)->Rotation;
        lock(lineUpGate) lineUpSeen = (renderFrame, ok, from, to, myYaw, theirYaw, rotation);
    }

    /// <summary>Every animation on them held at its start.</summary>
    private unsafe void LineUpHold(nint actor) {
        if(actor == 0 || !ObjectAlive(actor)) return;
        lineUpFrozenActors.Add(actor);
        foreach(var pointer in AnimationControls(actor)) {
            var control = (hkaDefaultAnimationControl*)pointer;
            if(!lineUpFrozen.ContainsKey(pointer)) {
                if(!float.IsFinite(control->PlaybackSpeed)) continue;
                lineUpFrozen[pointer] = DpsOwnSpeed(pointer, control->PlaybackSpeed);
            }
            control->hkaAnimationControl.LocalTime = 0f;
            control->PlaybackSpeed = 0f;
        }
    }

    /// <summary>Let go: playing on from the start, together (only what's still the same animation, still held by us).</summary>
    private unsafe void LineUpRelease() {
        var live = new HashSet<nint>();
        foreach(var actor in lineUpFrozenActors) if(ObjectAlive(actor)) live.UnionWith(AnimationControls(actor, includeEasedOut: true));
        lineUpFrozenActors.Clear();
        foreach(var (pointer, speed) in lineUpFrozen) {
            if(!live.Contains(pointer)) continue;
            var control = (hkaDefaultAnimationControl*)pointer;
            if(control->PlaybackSpeed == 0f) control->PlaybackSpeed = speed;
        }
        lineUpFrozen.Clear();
    }

    internal static unsafe List<nint> AnimationControls(nint actor, bool includeEasedOut = false) {
        var result = new List<nint>();
        if(actor == 0) return result;
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return result;
        var skeleton = ((CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null || skeleton->PartialSkeletonCount > 64) return result;
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++)
            for(var bank = 0; bank < 2; bank++) {
                var animated = skeleton->PartialSkeletons[p].GetHavokAnimatedSkeleton(bank);
                if(animated == null) continue;
                for(var i = 0; i < animated->AnimationControls.Length; i++) {
                    var c = animated->AnimationControls[i].Value;
                    if(c == null || c->hkaAnimationControl.Binding.ptr == null || c->hkaAnimationControl.Binding.ptr->Animation.ptr == null) continue;
                    if(!includeEasedOut && c->EaseStatus == hkaDefaultAnimationControl.EaseStatusEnum.EasedOut) continue;
                    if(!result.Contains((nint)c)) result.Add((nint)c);
                }
            }
        return result;
    }

    /// <summary>The middle of these bones (world) - as the game posed them - and which way the character faces.</summary>
    internal static unsafe bool BonesCenter(nint actor, string[] names, out Vector3 center, out float yaw) {
        center = Vector3.Zero;
        yaw = 0;
        if(actor == 0) return false;
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return false;
        var skeleton = ((CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null || skeleton->PartialSkeletonCount > 64) return false;
        var transform = skeleton->Transform;
        Quaternion rotation = transform.Rotation;
        var forward = Vector3.Transform(Vector3.UnitZ, rotation);
        yaw = MathF.Atan2(forward.X, forward.Z);
        if(!float.IsFinite(yaw)) return false;
        foreach(var name in names) {
            var found = false;
            for(var p = 0; p < skeleton->PartialSkeletonCount && !found; p++) {
                var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
                if(pose == null || pose->Skeleton == null || pose->Skeleton->Bones.Length > 4096) continue;
                var bones = pose->Skeleton->Bones;
                for(var i = 0; i < bones.Length; i++) {
                    if(bones[i].Name.String != name) continue;
                    if(i >= pose->ModelPose.Length) return false;
                    var t = pose->ModelPose[i].Translation;
                    center += (Vector3)transform.Position + Vector3.Transform(new Vector3(t.X, t.Y, t.Z) * (Vector3)transform.Scale, rotation);
                    found = true;
                    break;
                }
            }
            if(!found) return false;
        }
        center /= names.Length;
        return names.Length > 0 && float.IsFinite(center.X) && float.IsFinite(center.Y) && float.IsFinite(center.Z);
    }

    /// <summary>(Every frame) the line-up, a step on: turned to face as they do, then moved till the bones meet.</summary>
    private void UpdateLineUp() {
        // (the DPS it was for: over - the offset goes)
        WatchDpsStarts();
        WatchAlignNudge();
        // (the DPS it was for, over: you stay where it put you - the offset's left as it is, only no longer ours to nudge)
        if(lineUp == null && linedUpFor is { } done && !myDps.Any(m => m.Target == done.Partner && m.Hole == done.Which && m.Bottom == done.Bottom)) {
            // (another still going: nudged on from there)
            alignLeft = alignBase;
            linedUpFor = null;
            alignBase = null;
            alignNudgeOwn = false;
        }
        if(lineUp is not { } job) return;
        var me = Objects.LocalPlayer;
        if(me == null || !ObjectAlive(job.Partner) || Client.IsGPosing || NoFollowHere) { Fail("they're gone."); return; }
        if(clock.Elapsed.TotalSeconds - job.Started > 20) { Fail("it took too long."); return; }
        (long Frame, bool Ok, Vector3 From, Vector3 To, float MyYaw, float TheirYaw, float MyRotation) seen;
        lock(lineUpGate) seen = lineUpSeen;
        if(seen.Frame < job.ReadyFrame) return;
        if(!seen.Ok) { Fail(job.Bottom ? $"{NameOf(job.Partner)}'s body has no shaft bones - or yours has no {DpsNames[job.Which]} bone." : $"your body has no shaft bones - or {NameOf(job.Partner)}'s has no {DpsNames[job.Which]} bone."); return; }
        if(!job.Zeroed) { job.Zeroed = true; job.ReadyFrame = seen.Frame + LineUpSettleFrames; return; }
        // (a measured body: the spot's side moved as far as its own is off the usual one - MeasuredBody.cs HoleAt, MeasuredRests)
        if(job.Bottom) seen.From += LineUpShift(me.Address, job.Which);
        else seen.To += LineUpShift(job.Partner, job.Which);

        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, seen.TheirYaw);
        var target = job.Which == DpsTits ? (job.Bottom ? seen.To + Vector3.Transform(TitsData.LineUpOffset, turn) : seen.To - Vector3.Transform(TitsData.LineUpOffset, turn))
            : job.Which != 2 ? seen.To
            : job.Bottom ? seen.To + Vector3.Transform(LineUpMouthOffset, turn)    // (your lips: by their tip)
            : seen.To - Vector3.Transform(LineUpMouthOffset, turn);               // (your tip: by their lips)
        var rotationError = AngleDelta(seen.TheirYaw, seen.MyYaw) * 180f / MathF.PI;
        if((target - seen.From).Length() > 4f) { Fail("you're too far apart - stand closer."); return; }
        // (two readings in a row that agree: it's stopped changing)
        var settle = target - seen.From;
        if(job.LastDelta is not { } lastDelta || Vector3.Distance(lastDelta, settle) > 0.0005f || job.LastRotationError is not { } lastRot || MathF.Abs(lastRot - rotationError) > 0.05f) {
            job.LastDelta = settle;
            job.LastRotationError = rotationError;
            if(++job.SettleTries <= 15) { job.ReadyFrame = seen.Frame + LineUpSettleFrames; return; }
        }
        job.LastDelta = null;
        job.LastRotationError = null;
        job.SettleTries = 0;
        if(++job.Passes > 10) {
            if(job.Best is { } best && best.Error < 0.05f) { job.Auto = best.Auto; job.AutoRotation = best.Rotation; Finish(job); }
            else Fail("one of you keeps moving.");
            return;
        }
        // (turned first - turning moves every bone; how much a turn really turns, learned)
        if(job.RotationSample is { } sample && MathF.Abs(job.AutoRotation - sample.Command) > 0.05f) {
            var gain = (sample.Error - rotationError) / (job.AutoRotation - sample.Command);
            if(float.IsFinite(gain) && MathF.Abs(gain) > 0.2f && MathF.Abs(gain) < 5f) job.Gain = gain;
        }
        if(MathF.Abs(rotationError) > 0.1f) {
            job.RotationSample = (job.AutoRotation, rotationError);
            job.AutoRotation = WrapDegrees(job.AutoRotation + rotationError / job.Gain);
            job.MoveSample = null;
            Send(job, seen.Frame);
            return;
        }
        // (which way SimpleHeels' forward / left really go: from how far the last move moved the bone)
        if(job.MoveSample is { } move) {
            var moved = seen.From - move.Bone;
            if(new Vector2(moved.X, moved.Z).Length() > 0.005f && new Vector2(move.Command.X, move.Command.Z).Length() > 0.005f)
                job.OffsetYaw = MathF.Atan2(moved.X, moved.Z) - MathF.Atan2(move.Command.X, move.Command.Z);
        }
        var yaw = job.OffsetYaw ?? seen.MyRotation;
        var delta = Vector3.Transform(target - seen.From, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -yaw));
        if(job.Best is not { } bestSoFar || delta.Length() < bestSoFar.Error) job.Best = (job.Auto, job.AutoRotation, delta.Length());
        if(delta.Length() > LineUpTolerance) {
            job.MoveSample = (delta, seen.From);
            job.Auto += delta;
            Send(job, seen.Frame);
            return;
        }
        Finish(job);

        void Send(LineUpJob j, long frame) {
            if(!HeelsPut(j.Auto, j.AutoRotation)) { Fail("SimpleHeels didn't take it."); return; }
            j.ReadyFrame = frame + LineUpSettleFrames;
        }
        void Fail(string why) {
            var failed = lineUp;
            lineUp = null;
            HeelsOff();
            Say($"[Slappy & Grabby] couldn't line you up: {why} The DPS starts as you are.");
            if(failed != null && ObjectAlive(failed.Partner)) DpsBegin(failed.Partner, failed.Ident, failed.Which, failed.Bottom);
        }
        void Finish(LineUpJob j) {
            lineUp = null;
            alignLeft = null;
            HeelsPut(j.Auto, j.AutoRotation);
            linedUpFor = (j.Partner, j.Which, j.Bottom);
            // (lined up: the drawer out to set it just so - a fresh nudge)
            alignBase = (j.Auto, j.AutoRotation);
            alignNudge = Vector3.Zero;
            alignNudgeTurn = 0f;
            alignDrawerOpen = true;
            if(LoggingOn) Log.Debug($"[lineup] done: offset {j.Auto} rotate {j.AutoRotation:0.00} in {j.Passes} passes");
            DpsBegin(j.Partner, j.Ident, j.Which, j.Bottom);
        }
    }

    /// <summary>How far (world) the bend's way into a pussy / butthole is from where it'd be on a body not measured: its spot
    /// left as it comes put on the measured opening (HoleAt). None for the other spots, a spot moved, or not measured.
    /// <paramref name="given"/>: that spot's, instead of the one it has.</summary>
    private Vector3 LineUpHoleShift(nint actor, int which, DpsHole? given = null) {
        if(!config.MeasuredSpots || which is not (0 or 1)) return Vector3.Zero;
        var hole = given ?? DpsHoleFor(actor, which);
        return LineUpTurned(actor, which, HoleAt(actor, which, hole) - hole.At);
    }

    /// <summary>The same for a mouth and breasts too: how far (world) the measured ones are from where the bones they're lined up
    /// by have them.</summary>
    private Vector3 LineUpShift(nint actor, int which) => which switch {
        0 or 1 => LineUpHoleShift(actor, which),
        2 => LineUpTurned(actor, which, MeasuredAsk(actor)?.Rests?.LipsBy ?? Vector3.Zero),
        DpsTits => LineUpTurned(actor, which, MeasuredAsk(actor)?.Rests?.BreastsBy ?? Vector3.Zero),
        _ => Vector3.Zero,
    };

    /// <summary>A way in the space of a spot's bone, as that bone's turned now (world) - none over 10 cm.</summary>
    private unsafe Vector3 LineUpTurned(nint actor, int which, Vector3 moved) {
        if(moved.LengthSquared() < 1e-8f) return Vector3.Zero;
        var pose = Pose(actor, out _);
        if(pose == null || !Read(pose, BoneIndex(HandBody(actor), pose, DpsBone(which)), out _, out var boneTurn) || !Root(actor, out _, out var rootTurn, out var rootScale)) return Vector3.Zero;
        var shift = Vector3.Transform(Vector3.Transform(moved, boneTurn) * rootScale, rootTurn);
        return float.IsFinite(shift.X + shift.Y + shift.Z) && shift.Length() < 0.1f ? shift : Vector3.Zero;
    }

    internal static float AngleDelta(float a, float b) {
        var delta = (a - b) % MathF.Tau;
        if(delta > MathF.PI) delta -= MathF.Tau;
        if(delta < -MathF.PI) delta += MathF.Tau;
        return delta;
    }

    internal static float WrapDegrees(float degrees) {
        var wrapped = (degrees + 180f) % 360f;
        if(wrapped < 0) wrapped += 360f;
        return wrapped - 180f;
    }
}
