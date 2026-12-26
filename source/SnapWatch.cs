using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;

namespace GrabbySlappy;

internal sealed record WatchPeople(Func<IGameObject?> SelfActor, Func<nint, Someone> Who, Func<nint, string> NameOf);

// (what actually posed somebody, including the easing out after a kiss or a carry has ended)
internal sealed record WatchPoses(IReadOnlyDictionary<nint, float> Kiss, IReadOnlyDictionary<nint, float> Carry,
    IReadOnlySet<nint> Carried, IReadOnlyDictionary<nint, float> Phone);

// Debug only (logging on): your head and hands watched as the bone update leaves them - a jump in a single frame,
// far more than the frames round it moved, is logged with what the kiss, the crouch and the hands were doing then.
internal sealed class SnapWatch(Scene scene, WatchPeople people, WatchPoses poses, IReadOnlyDictionary<nint, float> handsBow,
    Func<nint> kissTarget, Func<HandHold?[]> held, Func<bool> locked) {
    private static readonly string[] SnapBones = { "j_kao", "j_te_l", "j_te_r" };
    private readonly Vector3[] snapLast = new Vector3[3];
    private readonly float[] snapMoved = new float[3];
    private readonly Quaternion[] snapTurnLast = new Quaternion[3];
    private readonly float[] snapTurned = new float[3];
    private int snapFrame = -1;
    private DateTime snapLoggedAt;
    private int snapLogged;

    internal unsafe void WatchSnaps() {
        if(!LoggingOn || people.SelfActor() is not { } me) { snapFrame = -1; return; }
        var pose = Pose(me.Address, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) { snapFrame = -1; return; }
        var body = HandBody(me.Address);
        var fresh = snapFrame != renderFrame - 1;
        snapFrame = renderFrame;
        for(var k = 0; k < SnapBones.Length; k++) {
            var index = BoneIndex(body, pose, SnapBones[k]);
            if(index < 0 || !Read(pose, index, out var at, out var turnNow)) continue;
            var moved = fresh ? 0f : Vector3.Distance(snapLast[k], at);
            // (how far it turned this frame, degrees)
            var turned = fresh ? 0f : 2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(snapTurnLast[k]), Quaternion.Normalize(turnNow))), 0f, 1f)) * 180f / MathF.PI;
            // (a jump: over 3 cm or 8 degrees, and well over what it moved / turned the frame before)
            if(!fresh && ((moved > 0.03f && moved > snapMoved[k] * 4f) || (turned > 8f && turned > snapTurned[k] * 4f))) {
                var now = DateTime.UtcNow;
                if((now - snapLoggedAt).TotalSeconds > 1) { snapLoggedAt = now; snapLogged = 0; }
                if(snapLogged++ < 8) {
                    var mine = poses.Kiss.TryGetValue(me.Address, out var w) ? w : 0f;
                    var whom = kissTarget();
                    var theirs = whom != 0 && poses.Kiss.TryGetValue(whom, out var tw) ? tw : 0f;
                    var stance = scene.Stances.Of(me.Address) is { } st
                        ? FormattableString.Invariant($"W {st.W:0.00} held {st.Held} kissed {renderFrame - st.KissedFrame}f ago, legs worked out again {renderFrame - st.SolvedFrame}f ago (drop {st.Before.Drop:0.00}->{st.To.Drop:0.00}, lean {st.Before.Lean:0.00}->{st.To.Lean:0.00}, step {st.Before.Step:0.00}->{st.To.Step:0.00}, kneel {st.Before.Kneel}->{st.To.Kneel}, yaw {st.Before.Yaw * 57.3f:0}->{st.To.Yaw * 57.3f:0}), hips shown {st.HaraShown.Y * 100:0.0} cm up, bow to hands {(handsBow.TryGetValue(me.Address, out var hb) ? hb : -1f):0.00}")
                        : "none";
                    var theirStance = whom != 0 && scene.Stances.Of(whom) is { } ts ? $"W {ts.W:0.00} held {ts.Held}" : "none";
                    var holdsNow = 0;
                    foreach(var h in held()) if(h != null) holdsNow++;
                    Log.Warning($"[snap] {SnapBones[k]} jumped {moved * 100:0.0} cm / turned {turned:0} deg in one frame (frame before {snapMoved[k] * 100:0.0} cm / {snapTurned[k]:0} deg, dt {lastDt * 1000:0} ms); kiss: yours {mine:0.00}, theirs {theirs:0.00}, on {(whom != 0 ? people.NameOf(whom) : "nobody")}; your stance {stance}; theirs {theirStance}; hands {holdsNow}, lock {locked()}; kiss-posed {renderFrame - BodyFor(me.Address).KissPosedFrame}f ago, them {(whom != 0 ? renderFrame - BodyFor(whom).KissPosedFrame : -1)}f ago");
                }
            }
            snapMoved[k] = moved;
            snapLast[k] = at;
            snapTurned[k] = turned;
            snapTurnLast[k] = turnNow;
        }
    }
}
