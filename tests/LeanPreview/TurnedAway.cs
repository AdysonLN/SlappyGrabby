using System;
using System.Collections;
using System.Numerics;

namespace GrabbySlappy.Tests;

// A hand on a wall, and they turn their back to it, to either side.
internal static unsafe partial class Program {
    private static void TurnedAway() {
        var leans = (IDictionary)h.Get("leans.resting|leans")!;
        var bodies = (IDictionary)h.Get("standing.leanBodies")!;
        var dt = h.Get("lastDt");
        foreach(var fps in new[] { 30, 60, 144 }) for(var side = 0; side < 2; side++) {
            var wrist = Bone($"j_te_{(side == 0 ? "l" : "r")}");
            float fastest = 0, held = 0;
            var gone = 0;
            var where = "";
            // (a little to its own side, or to the other one: across them)
            foreach(var x in new[] { -.15f, .15f, .25f }) foreach(var way in new[] { 1, -1 }) {
                leans.Clear();
                Arms.Clear();
                bodies.Clear();
                h["lastDt"] = 1f / fps;
                float yaw = 0, letGo = -1;
                void Frame(bool turning) {
                    h.Call("leanFrame.UpdateLeans");
                    h.Call("standing.Update");
                    h["renderFrame"] = ++frame;
                    Body.Skeleton->Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
                    Body.Stand();
                    ((IDictionary)h.Get("handsPosedNow")!).Clear();
                    // (how long ago they turned is by the computer's clock: here by the frames')
                    if(bodies[me] is { } its) Headless.Field(its.GetType(), "TurnedAt")!.SetValue(its, turning ? Environment.TickCount64 : 0L);
                    h.Call("crouchFrame.BeforeHands");
                    h.Call("standing.PoseBeforeHands");
                    h.Call("propsFrame.Pose");
                }
                for(var i = 0; i < 5; i++) Frame(false);
                h.Call("propHands.RpTrack", me, false);
                leans[Key(side)] = h.Call("LeanPlan", me, side, h.Call("propHands.RpArmOf", me, side), Spot(new(100 + (side == 0 ? -x : x), 6.25f, 80.55f), -Vector3.UnitZ), 0f);
                for(var i = 0; i < 4 * fps; i++) Frame(false);
                Vector3 At() { var p = Body.Pose->ModelPose.Data[wrist].Translation; return Vector3.Transform(new(p.X, p.Y, p.Z), Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)); }
                var last = At();
                for(var i = 1; i <= 4 * fps; i++) {
                    var t = (float)i / fps;
                    yaw = way * MathF.Min(1, t) * MathF.PI;
                    Frame(t < 1.2f);
                    var on = leans[Key(side)] is { } lean && !(bool)Of(lean, "Going");
                    if(!on && letGo < 0) letGo = t;
                    var speed = Vector3.Distance(At(), last) * fps;
                    last = At();
                    if(on) held = MathF.Max(held, speed);
                    else if(speed > fastest) (fastest, where) = (speed, $"{x:0.00} m across, {(way > 0 ? "to the left" : "to the right")}, {t - letGo:0.00} s after");
                }
                if(letGo is > .4f and < 1.2f && !leans.Contains(Key(side)) && !Arms.Contains(Key(side))) gone++;
            }
            Check(gone == 6 && held < .7f && fastest < 2.6f, FormattableString.Invariant($"{(side == 0 ? "left" : "right")} hand on a wall, turned away from it at {fps} fps: stays till it's let go of, then down at {fastest:0.0} m/s at most ({where}), {gone} of 6 down again"));
        }
        Body.Skeleton->Transform.Rotation = Quaternion.Identity;
        h["lastDt"] = dt;
        leans.Clear();
        Arms.Clear();
        bodies.Clear();
        Body.Stand();
    }

    private static int Bone(string name) {
        for(var i = 0; i < Body.Pose->Skeleton->Bones.Length; i++) if(Body.Pose->Skeleton->Bones.Data[i].Name.String == name) return i;
        throw new ArgumentException(name);
    }
}
