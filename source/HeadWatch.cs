using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

namespace GrabbySlappy;

// (Debug logging on) the head shaking while sucking or licking: the mouth's owner's head watched frame to frame, as we
// leave it. A buzz (back the way it came, frame after frame) or a jump (a frame's move far off the one before) is logged
// with the frames round it written out: the head after each part of the bone update ("=" where a part didn't move it),
// the root, and the oral's own state - which part moves it, and what it was going after.
public sealed partial class Plugin {
    internal sealed class HeadTrack {
        public Vector3 Last, Move;        // (the head, world: as left last frame, and its move then)
        public Vector3 Head;              // (this frame's so far, model space)
        public Vector3 EndModel;          // (as left last frame, model space - the start the same: the game didn't pose it again)
        public bool Known, HasMove;
        public int Streak, Frames, Buzzes, Jumps, Seen;
        public float Worst;
        public double Time;
        public readonly StringBuilder Line = new();
        public readonly Queue<string> Recent = new();
        public int TraceLeft;
        public DateTime SaidAt;
    }

    private readonly Dictionary<nint, HeadTrack> headTracks = ByAddress.Map<HeadTrack>();
    private readonly List<nint> headWatched = new();
    private DateTime headTracksSummedAt = DateTime.UtcNow;
    // (a buzz: this many reversals running, each move over this (m); a jump: a frame's move this far off the one before
    // (m) - more at a low frame rate: this many m/s² of a change)
    private const int HeadBuzzRun = 3;
    private const float HeadBuzzMove = 0.0005f, HeadJump = 0.012f, HeadJumpAccel = 40f;

    internal static string Mm(Vector3 v) => FormattableString.Invariant($"{v.X * 1000f:0.0},{v.Y * 1000f:0.0},{v.Z * 1000f:0.0}");

    /// <summary>(Debug logging on) the watched heads after a part of the bone update: written down - "=" where it didn't move.</summary>
    private unsafe void HeadTrace(string stage) {
        if(!LoggingOn) {
            if(headTracks.Count > 0 || headWatched.Count > 0) { headTracks.Clear(); headWatched.Clear(); }
            return;
        }
        if(stage == "start") {
            headWatched.Clear();
            foreach(var (key, run) in oralRuns)
                if((run.Weight > 0f || run.Frame >= renderFrame - 2) && !headWatched.Contains(key.On)) headWatched.Add(key.On);
        }
        if(headWatched.Count == 0) return;
        foreach(var actor in headWatched) {
            try {
                if(!ObjectAlive(actor)) continue;
                var pose = Pose(actor, out _);
                if(pose == null) continue;
                var body = HandBody(actor);
                if(!Read(pose, BoneIndex(body, pose, "j_kao"), out var head, out _)) continue;
                if(!headTracks.TryGetValue(actor, out var track)) headTracks[actor] = track = new HeadTrack();
                if(stage == "start") {
                    track.Line.Clear();
                    track.Line.Append("start ").Append(Mm(head));
                    if(track.Known && track.Seen == renderFrame - 1 && Vector3.DistanceSquared(head, track.EndModel) < 1e-12f) track.Line.Append(" (as left last frame - not posed again)");
                } else if(track.Line.Length > 0) {
                    var moved = Vector3.Distance(head, track.Head);
                    track.Line.Append(" | ").Append(stage).Append(moved < 0.00005f ? " =" : FormattableString.Invariant($" {Mm(head)} ({moved * 1000f:0.0})"));
                }
                track.Head = head;
            } catch(Exception ex) { Log.Warning($"[head] {ex.Message}"); }
        }
    }

    /// <summary>(Debug logging on) end of the bone update: each watched head's move this frame - a buzz or a jump logged.</summary>
    private void HeadWatchEnd(int frozen, int frozenAfter) {
        if(!LoggingOn) return;
        var now = clock.Elapsed.TotalSeconds;
        foreach(var actor in headWatched) {
            try {
                if(!headTracks.TryGetValue(actor, out var track) || track.Line.Length == 0) continue;
                if(!ObjectAlive(actor) || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) { track.Line.Clear(); continue; }
                // (not watched last frame: from nothing again - not a jump from where it was a while ago)
                if(track.Seen != renderFrame - 1) { track.Known = false; track.HasMove = false; track.Streak = 0; track.Move = Vector3.Zero; track.Recent.Clear(); }
                track.Seen = renderFrame;
                var world = rootAt + Vector3.Transform(track.Head * rootScale, rootTurn);
                var dt = track.Time > 0 ? (float)(now - track.Time) : 0f;
                track.Time = now;
                track.Frames++;
                string? what = null;
                if(track.Known) {
                    var move = world - track.Last;
                    if(move.Length() > HeadBuzzMove && track.Move.Length() > HeadBuzzMove && Vector3.Dot(move, track.Move) < 0) {
                        if(++track.Streak == HeadBuzzRun) {
                            track.Buzzes++;
                            what = FormattableString.Invariant($"buzz: back and forth {HeadBuzzRun + 1} frames running, {move.Length() * 1000f:0.0} mm this frame");
                        }
                    } else track.Streak = 0;
                    var change = (move - track.Move).Length();
                    if(track.HasMove && change > MathF.Max(HeadJump, HeadJumpAccel * dt * dt)) {
                        track.Jumps++;
                        track.Worst = MathF.Max(track.Worst, change);
                        what ??= FormattableString.Invariant($"jump: {move.Length() * 1000f:0.0} mm this frame, {track.Move.Length() * 1000f:0.0} the one before");
                    }
                    track.Move = move;
                    track.HasMove = true;
                }
                track.Last = world;
                track.Known = true;
                track.EndModel = track.Head;
                var line = FormattableString.Invariant($"frame {renderFrame} dt {dt * 1000f:0.0} ms, root {Mm(rootAt)}; {HeadOralState(actor, rootAt)}; frozen starts {frozen} ({frozenAfter} after others) || {track.Line}");
                track.Line.Clear();
                if(what != null && (DateTime.UtcNow - track.SaidAt).TotalSeconds >= 1) {
                    track.SaidAt = DateTime.UtcNow;
                    Log.Warning($"[head] {what} - {NameOf(actor)}, posed by: {HeadPosedBy(actor)}");
                    foreach(var before in track.Recent) Log.Warning($"[head]   {before}");
                    track.Recent.Clear();
                    Log.Warning($"[head] > {line}");
                    track.TraceLeft = 4;
                } else if(track.TraceLeft > 0) {
                    track.TraceLeft--;
                    Log.Warning($"[head]   {line}");
                } else {
                    track.Recent.Enqueue(line);
                    while(track.Recent.Count > 3) track.Recent.Dequeue();
                }
            } catch(Exception ex) { Log.Warning($"[head] {ex.Message}"); }
        }
        if((DateTime.UtcNow - headTracksSummedAt).TotalSeconds < 3) return;
        headTracksSummedAt = DateTime.UtcNow;
        foreach(var actor in new List<nint>(headTracks.Keys)) {
            var track = headTracks[actor];
            if(track.Buzzes + track.Jumps > 0)
                Log.Warning(FormattableString.Invariant($"[head] the last 3 s on {NameOf(actor)}: {track.Buzzes} buzzes, {track.Jumps} jumps (the worst {track.Worst * 1000f:0.0} mm off) in {track.Frames} frames"));
            track.Frames = track.Buzzes = track.Jumps = 0;
            track.Worst = 0f;
            if(!headWatched.Contains(actor)) headTracks.Remove(actor);
        }
    }

    private string HeadOralState(nint actor, Vector3 rootAt) {
        var said = new StringBuilder();
        foreach(var (key, run) in oralRuns) {
            if(key.On != actor) continue;
            said.Append(FormattableString.Invariant($"{(run.Lick ? run.Rim ? "rim" : "lick" : "bob")} of {NameOf(key.From)}: w {run.Weight:0.00} phase {run.Phase:0.00}"));
            if(run.Frame != renderFrame) said.Append(" (not going)");
            if(run.Kneel) said.Append(" knelt");
            if(MathF.Abs(run.Pace - 1f) > 0.005f) said.Append(FormattableString.Invariant($" pace {run.Pace:0.00}"));
            if(run.Come > 0f) said.Append(FormattableString.Invariant($" coming {run.Come:0.00}"));
            said.Append(FormattableString.Invariant($" found {run.Found} reach {run.InReach} leant {run.Leant}"));
            if(run.Note.Length > 0) said.Append(' ').Append(run.Note);
            said.Append(" goal ").Append(Mm(run.Goal - rootAt));
            if(!run.Lick) said.Append(" base ").Append(Mm(run.Base - rootAt)).Append(" entry ").Append(Mm(run.Entry - rootAt))
                .Append(FormattableString.Invariant($" fix {run.DepthFix * 1000f:0.0} settled {run.Settled:0.0}"))
                .Append(FormattableString.Invariant($" shaft {(dpsShaftMetres.TryGetValue(key.From, out var eased) ? eased * 1000f : -1f):0.0} (measured {(dpsShaftRaw.TryGetValue(key.From, out var raw) ? raw * 1000f : -1f):0.0})"));
            said.Append("; ");
        }
        if(kissLipsSteady.TryGetValue(actor, out var lips) && lips.Frame == renderFrame) said.Append("lips ").Append(Mm(lips.Local)).Append(" (read ").Append(Mm(lips.Raw)).Append("); ");
        if(mouthStates.TryGetValue(actor, out var m)) said.Append(FormattableString.Invariant($"mouth open {m.Open:0.00} (wants {m.Want:0.00}), in {m.LastIn * 100f:0.0} cm; "));
        if(kissStances.TryGetValue(actor, out var stance)) said.Append(FormattableString.Invariant($"legs w {stance.W:0.00} knelt {stance.KneelShown:0.00}; "));
        said.Append(FormattableString.Invariant($"crouch {CrouchLevelOf(actor):0.00}"));
        return said.ToString();
    }

    private string HeadPosedBy(nint actor) {
        var dps = 0;
        foreach(var d in dpsNow) if(d.From == actor || d.On == actor) dps++;
        return ((handsPosedNow.ContainsKey(actor) ? "hands " : "") + (kissWeight.ContainsKey(actor) ? "kissing " : "") + (kissStances.ContainsKey(actor) ? "legs-stance " : "") +
            (carryWeight.ContainsKey(actor) ? "carrying " : "") + (carryPosed.Contains(actor) ? "carried " : "") + (CrouchLevelOf(actor) > 0.001f ? "crouch-key " : "") +
            (phoneWeight.ContainsKey(actor) ? "phone " : "") + (Seated(actor) ? "sat " : "") + (BodyFor(actor).LocalDelta != null ? "C+ " : "") +
            (dps > 0 ? $"dps x{dps} " : "")).Trim();
    }
}
