using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy.Tests;

internal static unsafe partial class Program {
    private static void StrokeGrips() {
        var (x, y, z) = (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        var mine = new Skel([.. Body(curve: 0).Bones, new("j_te_l", 0, default, Quaternion.Identity), new("j_te_r", 0, default, Quaternion.Identity)]);
        var pivot = T(mine[mine.Index("iv_ochinko_a")]);
        var last = mine.Index("iv_ochinko_f");
        var length = Vector3.Distance(pivot, T(mine[last]));
        var wrist = pivot + .6f * length * z + new Vector3(.02f, .012f, -.028f);
        var turn = Round(y, 35);
        var other = new Skel(new("n_root", -1, default, Quaternion.Identity),
            new("j_ude_a_l", 0, wrist + new Vector3(.18f, .31f, -.02f), Quaternion.Identity),
            new("j_ude_b_l", 1, wrist + new Vector3(.18f, .1f, -.13f), Quaternion.Identity),
            new("j_te_l", 2, wrist, turn), new("j_hito_a_l", 3, wrist + Vector3.Transform(.05f * z, turn), turn));
        Scene(mine, other);
        h.Put("climaxes.climaxMoved", Me);
        void Grip(nint who, int side, float t, Vector3 at, Quaternion hand, float weight, bool byGrasp) {
            var hold = Headless.New("HandHold", ("Actor", Me), ("Side", side), ("Stroking", true));
            var link = Activator.CreateInstance(Of("StrokeFollow+StrokeLink"), hold, who, side, Me, 0, t, pivot + t * length * z, z, at, hand, weight, byGrasp);
            h.Call("strokeFollow.Add", link);
        }

        // Straight ahead, lifted about -X: only the upward pull counts. Both grips keep their full leverage.
        float torque = 0, leverage = 0, lever = .35f * length;
        foreach(var (side, t, up, pitch, weight) in new[] { (0, .2f, .024f, .22f, .35f), (1, .8f, .01f, -.06f, .85f) }) {
            var radius = t * length;
            var at = pivot + radius * z + (side == 0 ? .02f : -.02f) * x;
            Grip(Me, side, t, at, Quaternion.Identity, weight, byGrasp: side == 0);
            mine[mine.Index(side == 0 ? "j_te_l" : "j_te_r")] = At(at + up * y, Quaternion.CreateFromAxisAngle(-x, pitch), 1);
            torque += (radius * up + lever * lever * MathF.Sin(pitch)) * weight;
            leverage += radius * radius + lever * lever;
        }
        var soft = .24f * length;
        var angle = Math.Clamp(.8f * torque / (leverage + soft * soft), 0, 16 * MathF.PI / 180);
        var lift = Quaternion.CreateFromAxisAngle(-x, angle);
        h.Going("Dps", "dpsNow", [new object[] { Me, Pal, 0, Default(0) }]);
        h.Call("strokeFollow.LiftHeldShafts", Its("climaxes"));
        Check("a shaft already bent into a spot keeps its aim", Vector3.Distance(T(mine[last]), pivot + length * z) < Near);

        h.Going("Dps", "dpsNow");
        Grip(Pal, 0, .6f, wrist, turn, .6f, byGrasp: false);
        h.Call("strokeFollow.LiftHeldShafts", Its("climaxes"));
        Check("two grips lift together, the other person's hand adds no leverage",
            Vector3.Distance(T(mine[last]), pivot + Vector3.Transform(length * z, lift)) < Near);

        h.Call("strokeFollow.FollowStrokeGrips", Its("climaxes"));
        var wanted = Vector3.Lerp(wrist, pivot + Vector3.Transform(wrist - pivot, lift), .6f);
        var facing = Quaternion.Slerp(turn, lift * turn, .6f);
        Check("the placed hand follows the lift at its weight, fingers still turned with the wrist",
            Vector3.Distance(T(other[3]), wanted) < Near && Vector3.Distance(T(other[4]), wanted + Vector3.Transform(.05f * z, facing)) < Near);

        NextFrame();
        other.Animate();
        h.Call("strokeFollow.Clear");
        h.Put("climaxes.climaxMoved", Pal);
        Grip(Pal, 0, .6f, wrist, turn, .6f, byGrasp: true);
        var body = h.Call("HandBody", Pal)!;
        ((HashSet<int>)h.Call("handFrame.Claim", Pal)!).Add(3);
        var under = At(wrist + .1f * x, turn, 1);
        ((IDictionary)In(body, "Last")!)[3] = Headless.New("Written", ("Valid", true), ("Base", under), ("Result", other[3]));
        other.Lean(1, Round(z, 8));
        var (elbow, hand, finger) = (T(other[2]), T(other[3]), T(other[4]));
        h.Call("strokeFollow.FollowStrokeGrips", Its("climaxes"));
        Check("the measured arm goes with the recoil without a second bend", T(other[2]) == elbow && T(other[3]) == hand && T(other[4]) == finger);
        Check("a paused wrist still goes back to the animation under the grasp", T((hkQsTransformf)h.Call("StartOf", body, 3, other[3])!) == T(under));
    }

    private static void RoundedRoute() {
        var (y, z) = (Vector3.UnitY, Vector3.UnitZ);
        var corner = .1f * z;
        var radius = .45f * .1f;
        var middle = Vector3.Lerp(Vector3.Lerp(corner - radius * z, corner, .5f), Vector3.Lerp(corner, corner + radius * y, .5f), .5f);
        foreach(var room in new[] { .3f, .24f, .2f }) {
            // The knot takes the first stretch from .125 m to .1 m. Only what's past the stop thins the skin.
            Vector3[] line = [default, corner, corner + (room - .1f) * y, corner + .4f * y];
            var route = Activator.CreateInstance(Of("ShaftRoute"), line, .06f, .1f, room, 1f, (.125f, 1f, 0f));
            Vector3[] at = [default, .125f * z, .225f * z];
            Quaternion[] turns = [Quaternion.Identity, Quaternion.Identity, Quaternion.Identity];
            float[] shrunk = [1, 1, 1], kept = [1, 1, 1];
            object?[] args = [route, at, turns, .325f * z, new float[] { 0, .125f, .225f }, .1f, shrunk, kept];
            Of("ShaftPath").GetMethod("Follow", Headless.Any)!.Invoke(null, args);
            var tip = (Vector3)args[3]!;
            var placed = room + (.3f - room) * .08f;
            var left = (placed - .2f) / .1f;
            Check($"held at a rounded corner with {room} m of room", Vector3.Distance(at[1], .1f * Vector3.Normalize(middle)) < Near &&
                MathF.Abs(kept[0] - .8f) < Near && shrunk[0] == 1 && MathF.Abs(kept[2] - left) < Near &&
                MathF.Abs(Vector3.Distance(at[2], tip) - .1f * left) < Near && MathF.Abs(shrunk[2] - MathF.Max(.2f, left)) < Near);
        }

        // Half released, the knot adds .01 m. The stretch stays full even as the skin thins.
        Vector3[] straight = [default, .12f * z, .125f * z, .2f * z];
        var easing = Activator.CreateInstance(Of("ShaftRoute"), straight, 0f, .12f, .125f, .5f, (.1f, .5f, 0f));
        float[] skin = [1, 1], stretch = [1, 1];
        Of("ShaftPath").GetMethod("Follow", Headless.Any)!.Invoke(null, [easing, new Vector3[] { default, .128f * z },
            new[] { Quaternion.Identity, Quaternion.Identity }, .2f * z, new float[] { 0, .128f }, .072f, skin, stretch]);
        var pushed = .138f + (.125f + .013f * .08f - .138f) * .5f;
        Check("skin past the stop as the knot lets go", stretch[0] == 1 && MathF.Abs(skin[0] - pushed / .138f) < Near);
    }

    private static void DrawnChain() {
        var (x, y, z) = (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        var change = Activator.CreateInstance(Of("ShaftAfter+Change"), 2)!;
        ((Vector3[])In(change, "Shift")!)[0] = .01f * z;
        ((Quaternion[])In(change, "Turn")!)[0] = Round(x, 20);
        ((bool[])In(change, "Carried")!)[1] = true;
        ((float[])In(change, "Grow")!)[1] = 1.3f;
        ((Quaternion[])In(change, "Lean")!)[1] = Round(y, 15);
        ((Quaternion[])In(change, "CarriedTurn")!)[1] = Round(z, 12);
        Vector3[] at = [y, y + .08f * z], drawn = new Vector3[2], back = new Vector3[2];
        Quaternion[] turn = [Round(y, 35), Round(x, 10)], facing = new Quaternion[2], restored = new Quaternion[2];
        var apply = Of("ShaftAfter").GetMethod("Apply", Headless.Any)!;
        apply.Invoke(null, [change, at, turn, drawn, facing, false]);
        var first = at[0] + Vector3.Transform(.01f * z, turn[0]);
        var parent = Quaternion.Normalize(turn[0] * Round(x, 20));
        var local = Vector3.Transform(at[1] - at[0], Quaternion.Inverse(turn[0]));
        var end = first + Vector3.Transform(Vector3.Transform(local, Round(y, 15)) * 1.3f, parent);
        var carried = Quaternion.Normalize(parent * Quaternion.Inverse(turn[0]) * turn[1] * Round(z, 12));
        Check("the second joint leans and grows in the first one's space", Vector3.Distance(drawn[1], end) < Near && (facing[1] - carried).Length() < Near);
        apply.Invoke(null, [change, drawn, facing, back, restored, true]);
        for(var i = 0; i < 2; i++) Check($"undo the drawn change at joint {i}",
            Vector3.Distance(back[i], at[i]) < Near && (restored[i] - turn[i]).Length() < Near);
    }
}
