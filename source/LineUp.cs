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
/// <summary>You put where the two meet, before a DPS: what's asked of SimpleHeels, both held still meanwhile, and your nudge on top. And
/// everyone in a DPS started over together. Settings are handed in, none kept.</summary>
/// <param name="dps">Yours, going (Dps.cs).</param>
/// <param name="by">What of somebody's animation is the other plugin's.</param>
/// <param name="who">Somebody, for the chat and the log.</param>
internal sealed class LineUps(Scene scene, DpsSpeeds speeds, SpotShifts shifts, IReadOnlyList<MyDps> dps, LineUps.Actions then, Func<nint, AnimBy> by, Func<nint, Someone> who) {
    /// <summary>What it has done to the DPS and the shaft.</summary>
    /// <param name="Begin">The DPS with that one, whose ident it is, into that spot, theirs into yours.</param>
    /// <param name="MakeWay">Those of yours over that this one would end: with that one, into that spot, theirs into yours.</param>
    /// <param name="HardAtOnce">That one's shaft.</param>
    internal sealed record Actions(Action<nint, string, int, bool> Begin, Action<nint, int, bool> MakeWay, Action<nint> HardAtOnce);

    private sealed class Job {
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

    private Job? running;
    private (nint Partner, int Which, bool Bottom)? linedUpFor;   // (the offset in place for this DPS - left as it is when it ends)
    private bool heelsMissingSaid;
    // (what the render hook saw last: your bone and theirs, and which way each faces)
    private readonly object gate = new();
    private (long Frame, bool Ok, Vector3 From, Vector3 To, float MyYaw, float TheirYaw, float MyRotation) seenLast;
    private readonly Dictionary<nint, float> frozen = new();   // (animation controls held still: their speed before)
    private readonly HashSet<nint> frozenActors = ByAddress.Set();       // (whose they are - let go of once it's over)

    // (a DPS with you that's just kicked in: both your animations started over together, on your screen - theirs does the same)
    // (each DPS pair, when last seen: gone a moment - redrawn, a frame unresolved - isn't new when it's back)
    private readonly Dictionary<(nint From, nint On), double> wereOn = new();
    // (each one in a DPS: their model, last seen - a new one is a redraw (Mare, Glamourer: on your screen only), their
    // animation started again with it; their chain started over together a moment later, once it's drawn)
    private readonly Dictionary<nint, (nint Draw, double Seen)> draws = new();
    private readonly Dictionary<nint, double> redrawSyncAt = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint A, nint B)> syncs = new();

    /// <summary>You: an actor of yours, while its hands are yours.</summary>
    private static nint You => SelfActor()?.Address ?? 0;

    /// <summary>You're being lined up.</summary>
    internal bool Going => running != null;
    /// <summary>With whom. 0: you aren't.</summary>
    internal nint Partner => running?.Partner ?? 0;
    internal bool GoingFor(int which, bool bottom) => running is { } going && going.Which == which && going.Bottom == bottom;
    /// <summary>Drawn off where you stand by it: being lined up, or you were, for a DPS that goes on.</summary>
    internal bool Placed => running != null || linedUpFor != null;

    /// <summary>The DPS going now forgotten: one there after this has just begun.</summary>
    internal void ForgetWatch() {
        wereOn.Clear();
        draws.Clear();
        redrawSyncAt.Clear();
        syncs.Clear();
    }

    /// <summary>These two started over together, in the next bone update.</summary>
    internal void SyncSoon(nint actor, nint with = 0) => syncs.Enqueue((actor, with));

    /// <summary>(Timing just given to the other plugin) starting over, asked for and not done yet: not done.</summary>
    internal void ForgetTimed() {
        for(var n = syncs.Count; n > 0 && syncs.TryDequeue(out var sync); n--) if(!by(sync.A).Timed && !by(sync.B).Timed) syncs.Enqueue(sync);
    }

    // Every DPS chain on your screen kept in step: a chain started, someone new in it, or one come into view - all of it
    // (only that chain: any other going near it left as it is) started over together. A pair switching spot isn't new.
    private void WatchDpsStarts(Settings mine, HashSet<nint>? sequenced) {
        var me = You;
        // (by the two of them, whichever spot)
        var now = new HashSet<(nint, nint)>();
        var fresh = new List<nint>();
        var alignOpen = false;
        var at = clock.Elapsed.TotalSeconds;
        foreach(var (from, on, which, _) in scene.Dps) {
            if(!now.Add((from, on))) continue;
            var seen = wereOn.TryGetValue((from, on), out var last) && at - last < 2;
            wereOn[(from, on)] = at;
            if(seen) continue;
            fresh.Add(from);
            // (one with you begun - whoever started it: the align nudge out. Not for a hand: the arm reaches)
            alignOpen |= from != on && (from == me || on == me) && !DpsLink.Hand(which);
            // (theirs into your mouth, just started: your target dropped - your head stays as the animation has it)
            if(which == 2 && on == me && Objects.LocalPlayer?.Address == me) Targets.Target = null;
        }
        foreach(var gone in wereOn.Where(e => at - e.Value >= 2).Select(e => e.Key).ToList()) wereOn.Remove(gone);
        // (redrawn: their chain started over half a second on - the new model playing by then)
        // This runs before UpdateDps. Either actor from the previous frame may already be gone.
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
                if(draws.TryGetValue(actor, out var was) && was.Draw != draw && at - was.Seen < 2) {
                    redrawSyncAt[actor] = at + 0.5;
                    Log.Event("animsync", $"{who(actor)} redrawn - their DPS chain started over in a moment");
                }
                draws[actor] = (draw, at);
            }
        }
        foreach(var actor in redrawSyncAt.Where(e => at >= e.Value).Select(e => e.Key).ToList()) {
            redrawSyncAt.Remove(actor);
            if(Presence.Has(actor)) fresh.Add(actor);
        }
        foreach(var gone in draws.Where(e => at - e.Value.Seen >= 2).Select(e => e.Key).ToList()) draws.Remove(gone);
        if(alignOpen && mine.AutoAlign && running == null && !by(me).Held) DrawerOpen = true;   // (another plugin places you: nothing to nudge)
        if(fresh.Count == 0 || running != null || !mine.AutoAlign) return;
        // (a chain the climax sequence is playing: left to it)
        var synced = new HashSet<nint>();
        foreach(var start in fresh) {
            if(synced.Contains(start)) continue;
            var chain = DpsSpeeds.ChainOf(scene, start, withSelf: true);
            if(sequenced != null && chain.Exists(sequenced.Contains)) { synced.UnionWith(chain); continue; }
            // (a GPose pair another plugin put there - IPC: its timing is that plugin's, not started over here)
            var started = 0;
            foreach(var actor in chain) {
                if(!synced.Add(actor)) continue;
                if(by(actor) is { Posed: true } or { Timed: true }) continue;
                SyncSoon(actor);
                started++;
            }
            if(started > 0) Log.Event("animsync", $"a DPS chain of {chain.Count} started over together");
        }
    }

    /// <summary>(/slappy sync) everyone in a DPS around you: their animations started over together - on your screen.</summary>
    internal void SyncAll() {
        var all = new HashSet<nint>();
        foreach(var (from, on, _, _) in scene.Dps) { all.Add(from); all.Add(on); }
        if(all.Count == 0) { Say("[Slappy & Grabby] nobody around you is in a DPS."); return; }
        all.RemoveWhere(actor => by(actor).Timed);
        if(all.Count == 0) { Say("[Slappy & Grabby] not synced: another plugin plays their animations now."); return; }
        foreach(var actor in all) SyncSoon(actor);
        Say($"[Slappy & Grabby] synced: {all.Count} in a DPS started over together.");
    }

    private const int SettleFrames = 3;
    private const float Tolerance = 0.001f;
    /// <summary>One of the two being lined up.</summary>
    internal bool Has(nint actor) => running is { } going && (actor == going.Partner || actor == (Objects.LocalPlayer?.Address ?? 0));

    private static string HeelsSet(Vector3 offset, float degrees) => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"/heels temp set height {offset.Y:0.#####} forward {offset.Z:0.#####} left {offset.X:0.#####} rotate {degrees:0.###} silent");
    private const string HeelsReset = "/heels temp reset";

    private static bool Heels(string command) {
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
        Nudge = Vector3.Zero;
        NudgeTurn = 0f;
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
    internal void Begin(Settings mine, nint partner, string ident, int which, bool bottom) {
        Cancel(false);
        // (auto align off - or already in a DPS with someone else, lined up for them: straight to it, the offset left as it is)
        var me = Objects.LocalPlayer?.Address ?? 0;
        var another = scene.Dps.HasOther(me, partner);
        // (a hand: the arm reaches it - nothing to line up; the mouth, the breasts: the body goes to it itself - the head
        // leans in, you crouch to it - so neither's moved)
        // (another plugin's animation on either of you: placed by it - AnimSync.cs)
        if(!mine.AutoAlign || another || DpsLink.Hand(which) || which is DpsLink.Mouth or DpsLink.Tits || by(me).Held || by(partner).Held) {
            if(which == 2 && bottom) Targets.Target = null;
            then.Begin(partner, ident, which, bottom);
            return;
        }
        // (it in your mouth: no target - a target turns the head to it, and the lips with it)
        if(which == 2 && bottom) Targets.Target = null;
        ResetOffset();
        if(!HeelsOff()) {
            if(!heelsMissingSaid) { heelsMissingSaid = true; Say("[Slappy & Grabby] SimpleHeels isn't installed or enabled - the DPS starts without lining you up."); }
            then.Begin(partner, ident, which, bottom);
            return;
        }
        // (what would bend the shaft or the spot meanwhile: off - the DPS that'd be ended anyway)
        then.MakeWay(partner, which, bottom);
        // (yours going in: hard at once - it's lined up by its hard shape)
        if(!bottom && me != 0) then.HardAtOnce(You is var you and not 0 ? you : me);
        running = new Job { Partner = partner, Ident = ident, Which = which, Bottom = bottom, Started = clock.Elapsed.TotalSeconds, ReadyFrame = renderFrame + SettleFrames };
        Say($"[Slappy & Grabby] lining you up with {who(partner).Name}...");
    }

    /// <summary>A line-up going on: stopped (the offset back to none).</summary>
    internal void Cancel(bool say = true) {
        if(running == null) return;
        running = null;
        HeelsOff();
        if(say) Say("[Slappy & Grabby] lining up stopped.");
    }

    /// <summary>(Unloading) it's over, and both play on.</summary>
    internal void Over() {
        running = null;
        if(frozen.Count > 0) Release();
    }

    /// <summary>The DPS you were lined up for goes on in another spot: still that one's.</summary>
    internal void Switched(nint partner, int which, bool bottom, int to) {
        if(linedUpFor == (partner, which, bottom)) linedUpFor = (partner, to, bottom);
    }

    /// <summary>The line-up's offset off, if there's one.</summary>
    internal void ResetOffset() {
        alignBase = null;
        alignNudgeOwn = false;
        if(linedUpFor == null) return;
        linedUpFor = null;
        HeelsOff();
    }

    // The DPS window's align drawer (DpsWindows.cs): your own nudge on top of where the line-up put you - moved and
    // turned by SimpleHeels as the line-up does. Each line-up starts it at none.
    private (Vector3 Auto, float Rotation)? alignBase;   // (where the line-up put you - none: not lined up now)
    /// <summary>cm: +X your left, +Y up, +Z forward.</summary>
    internal Vector3 Nudge { get; private set; }
    /// <summary>Degrees.</summary>
    internal float NudgeTurn { get; private set; }
    internal bool DrawerOpen { get; private set; }
    internal void Drawer(bool open) => DrawerOpen = open;
    private bool alignNudgeOwn;   // (a nudge put on with no line-up under it - auto align off: taken off again as the DPS ends)
    private bool alignInDpsWas;
    private (Vector3 Auto, float Rotation)? alignLeft;   // (not lined up now, but still where an earlier line-up or nudge put you: on from there)
    private double alignDpsSeenAt = double.MinValue;     // (a DPS with you last seen - yours, or one someone else started)
    // (usable in any DPS with you in it, whoever started it: on top of the line-up's offset - or, none, from where you are)
    internal bool NudgeReady => running == null && (linedUpFor != null || InDps) && !by(Objects.LocalPlayer?.Address ?? 0).Held;
    private bool InDps => dps.Count > 0 || clock.Elapsed.TotalSeconds - alignDpsSeenAt < 2;   // (gone a moment isn't over)

    /// <summary>You nudged by this, on top of the line-up's offset (none: from nothing).</summary>
    internal void Put(Vector3 nudge, float turn) {
        (Nudge, NudgeTurn) = (nudge, turn);
        if(!NudgeReady) return;
        (Vector3 Auto, float Rotation) b = linedUpFor != null && alignBase is { } lined ? lined : alignLeft ?? (Vector3.Zero, 0f);
        if(linedUpFor == null) alignNudgeOwn = nudge != Vector3.Zero || MathF.Abs(turn) > 0.001f;
        if(alignNudgeOwn || linedUpFor != null || alignLeft != null) HeelsPut(b.Auto + nudge / 100f, WrapDegrees(b.Rotation + turn));
        else HeelsOff();
    }

    /// <summary>(Every frame) a DPS of yours begun: the nudge from none; all over: the nudge forgotten (you stay where you are).</summary>
    private void WatchAlignNudge() {
        if(Client.IsGPosing) return;   // (left as it is, for after)
        var me = You;
        if(me != 0 && scene.Dps.Has(me)) alignDpsSeenAt = clock.Elapsed.TotalSeconds;
        var inDps = InDps || running != null;
        if(inDps && !alignInDpsWas && linedUpFor == null) { Nudge = Vector3.Zero; NudgeTurn = 0f; alignLeft = HeelsLeft(); }
        if(!inDps && alignInDpsWas) {
            alignNudgeOwn = false;
            Nudge = Vector3.Zero;
            NudgeTurn = 0f;
            alignLeft = null;
            DrawerOpen = false;
        }
        alignInDpsWas = inDps;
    }

    /// <summary>(The render hook, before anything of ours) the two held at their first frame - and their bones read.</summary>
    internal unsafe void Render() {
        while(syncs.TryDequeue(out var pair)) { RestartAnimations(pair.A); RestartAnimations(pair.B); }
        var going = running;
        var me = Objects.LocalPlayer?.Address ?? 0;
        if(going == null || me == 0) { if(frozen.Count > 0) Release(); return; }
        Hold(me);
        Hold(going.Partner);
        if(!Presence.Has(going.Partner)) { lock(gate) seenLast = (renderFrame, false, default, default, 0, 0, 0); return; }
        var ok = BonesCenter(me, going.Bottom ? LineUpHole(going.Which) : LineUpShaft(going.Which), out var from, out var myYaw) &
                 BonesCenter(going.Partner, going.Bottom ? LineUpShaft(going.Which) : LineUpHole(going.Which), out var to, out var theirYaw);
        var rotation = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)me)->Rotation;
        lock(gate) seenLast = (renderFrame, ok, from, to, myYaw, theirYaw, rotation);
    }

    /// <summary>Every animation on them held at its start.</summary>
    private unsafe void Hold(nint actor) {
        if(actor == 0 || !Presence.Has(actor)) return;
        frozenActors.Add(actor);
        foreach(var pointer in AnimationControls(actor)) {
            var control = (hkaDefaultAnimationControl*)pointer;
            if(!frozen.ContainsKey(pointer)) {
                if(!float.IsFinite(control->PlaybackSpeed)) continue;
                frozen[pointer] = speeds.OwnSpeed(pointer, control->PlaybackSpeed);
            }
            control->hkaAnimationControl.LocalTime = 0f;
            control->PlaybackSpeed = 0f;
        }
    }

    /// <summary>Let go: playing on from the start, together (only what's still the same animation, still held by us).</summary>
    private unsafe void Release() {
        var live = new HashSet<nint>();
        foreach(var actor in frozenActors) if(Presence.Has(actor)) live.UnionWith(AnimationControls(actor, includeEasedOut: true));
        frozenActors.Clear();
        foreach(var (pointer, speed) in frozen) {
            if(!live.Contains(pointer)) continue;
            var control = (hkaDefaultAnimationControl*)pointer;
            if(control->PlaybackSpeed == 0f) control->PlaybackSpeed = speed;
        }
        frozen.Clear();
    }

    /// <summary>(Every frame) the line-up, a step on: turned to face as they do, then moved till the bones meet.</summary>
    /// <param name="sequenced">Whom the climax sequence plays (null: it's not on): left to it.</param>
    /// <param name="steady">You're in, and not on your way to another area.</param>
    /// <param name="mayPlace">You may be moved here: no duty.</param>
    internal void Update(Settings mine, HashSet<nint>? sequenced, bool steady, bool mayPlace) {
        // (the DPS it was for: over - the offset goes)
        if(steady) WatchDpsStarts(mine, sequenced);
        WatchAlignNudge();
        // (the DPS it was for, over: you stay where it put you - the offset's left as it is, only no longer ours to nudge)
        if(running == null && linedUpFor is { } done && !dps.Any(m => m.Target == done.Partner && m.Hole == done.Which && m.Bottom == done.Bottom)) {
            // (another still going: nudged on from there)
            alignLeft = alignBase;
            linedUpFor = null;
            alignBase = null;
            alignNudgeOwn = false;
        }
        if(running is not { } job) return;
        var me = Objects.LocalPlayer;
        if(me == null || !Presence.Has(job.Partner) || Client.IsGPosing || !mayPlace) { Fail("they're gone."); return; }
        if(clock.Elapsed.TotalSeconds - job.Started > 20) { Fail("it took too long."); return; }
        (long Frame, bool Ok, Vector3 From, Vector3 To, float MyYaw, float TheirYaw, float MyRotation) seen;
        lock(gate) seen = seenLast;
        if(seen.Frame < job.ReadyFrame) return;
        if(!seen.Ok) {
            var (them, spot) = (who(job.Partner).Name, DpsNames[job.Which]);
            Fail(job.Bottom ? $"{them}'s body has no shaft bones - or yours has no {spot} bone." : $"your body has no shaft bones - or {them}'s has no {spot} bone.");
            return;
        }
        if(!job.Zeroed) { job.Zeroed = true; job.ReadyFrame = seen.Frame + SettleFrames; return; }
        // (a measured body: the spot's side moved as far as its own is off the usual one - MeasuredSpots.At, MeasuredRests)
        if(job.Bottom) seen.From += shifts.Of(me.Address, job.Which);
        else seen.To += shifts.Of(job.Partner, job.Which);

        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, seen.TheirYaw);
        var target = job.Which == DpsLink.Tits ? (job.Bottom ? seen.To + Vector3.Transform(TitsData.LineUpOffset, turn) : seen.To - Vector3.Transform(TitsData.LineUpOffset, turn))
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
            if(++job.SettleTries <= 15) { job.ReadyFrame = seen.Frame + SettleFrames; return; }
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
        if(delta.Length() > Tolerance) {
            job.MoveSample = (delta, seen.From);
            job.Auto += delta;
            Send(job, seen.Frame);
            return;
        }
        Finish(job);

        void Send(Job j, long frame) {
            if(!HeelsPut(j.Auto, j.AutoRotation)) { Fail("SimpleHeels didn't take it."); return; }
            j.ReadyFrame = frame + SettleFrames;
        }
        void Fail(string why) {
            var failed = running;
            running = null;
            HeelsOff();
            Say($"[Slappy & Grabby] couldn't line you up: {why} The DPS starts as you are.");
            if(failed != null && Presence.Has(failed.Partner)) then.Begin(failed.Partner, failed.Ident, failed.Which, failed.Bottom);
        }
        void Finish(Job j) {
            running = null;
            alignLeft = null;
            HeelsPut(j.Auto, j.AutoRotation);
            linedUpFor = (j.Partner, j.Which, j.Bottom);
            // (lined up: the drawer out to set it just so - a fresh nudge)
            alignBase = (j.Auto, j.AutoRotation);
            Nudge = Vector3.Zero;
            NudgeTurn = 0f;
            DrawerOpen = true;
            if(LoggingOn) Log.Debug($"[lineup] done: offset {j.Auto} rotate {j.AutoRotation:0.00} in {j.Passes} passes");
            then.Begin(j.Partner, j.Ident, j.Which, j.Bottom);
        }
    }
}
