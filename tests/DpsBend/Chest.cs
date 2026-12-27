using System;
using System.Collections;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy.Tests;

internal static unsafe partial class Program {
    private static void ChestLevel() {
        var (y, z, rest) = (Vector3.UnitY, Vector3.UnitZ, Quaternion.Identity);
        // A body at .8 of the usual size, drawn at 1.25. Hip height 1 m, thigh .4 m.
        var mine = new Skel(new("n_root", -1, default, rest), new("n_hara", 0, .76f * y, rest),
            new("j_sebo_c", 1, 1.1f * y, Round(z, 90)), new("j_asi_a_l", 1, .8f * y, rest), new("j_asi_b_l", 3, .48f * y, rest));
        var theirs = Body(curve: 0);
        Scene(mine, theirs);
        mine.Stand(default, rest, 1.25f);
        const float length = .2f;
        Metres[Pal] = length;
        var spot = Spot(Me, 5, Tits);
        var levelWith = spot[1] - spot[4] * length * .5f * (.12f + .55f) - T(theirs[theirs.Index("iv_ochinko_a")]).Y;
        void Drop(float down, float expected) {
            theirs.Stand((levelWith - down) * y, rest, 1);
            NextFrame();
            var got = h.Call("tits.TitsCrouchLevel", Pal, Me);
            Check($"a chest drop of {down} m asks for level {expected}", got is float level && MathF.Abs(level - expected) < Near, got);
        }
        Drop(.02f, 0);
        Drop(.14f, .2f);
        const float upright = 1f - .055f - .4f, between = (.28f + upright) * .5f;
        Drop(between - .001f, .4f);
        Drop(between + .001f, .41f);
        Drop(upright + .4f * (1 - MathF.Cos(34f * MathF.PI / 180f)), .41f + .59f * .5f);
        Drop(upright + .4f, 1f);
        mine[4] = mine[3];
        Drop(upright, .4f);
    }

    private static void ChestSkin(Vector3 middle, Vector3 up, Vector3 front) {
        var cloud = Headless.New("SkinCloud", ("Done", true));
        ((IList)In(cloud, "BoneNames")!).Add("n_root");
        ((IDictionary)In(cloud, "Rest")!)["n_root"] = (Vector3.Zero, Quaternion.Identity, Vector3.One);
        var points = (IList)In(cloud, "Vertices")!;
        var kind = Enum.Parse(Of("ZoneKind"), "Breasts");
        void Add(Vector3 at) => points.Add(Headless.New("SkinVertex", ("Rest", at), ("Kind", kind),
            ("Bones", new[] { 0 }), ("Weights", new[] { 1f })));
        foreach(var side in new[] { Vector3.UnitX, -Vector3.UnitX }) {
            var centre = middle + .08f * side;
            for(var i = -4; i < 4; i++) Add(centre + i * .004f * up + .03f * front);
            Add(centre + .06f * side + .02f * front);   // within the grab's band in model Y
            Add(centre + .05f * side + .10f * front);   // further ahead, level with the tilted chest
            Add(centre + .10f * side + .08f * up);      // too high for either
        }
        ((IDictionary)Its("skins.there"))[Pal] = cloud;
        void Start() {
            h.Going("Dps", "dpsNow", [new object[] { Me, Pal, 5, Tits }]);
            h.Call("breastShape.UpdateTitsCleavage");
        }
        bool Side(int side) => (bool)h.Call("breastShape.SideFromSkin", Pal, side, null)!;
        Start();
        Check("both sides are known before the middle is", Side(0) && Side(1) && !(bool)h.Call("breastShape.TitsFromSkin", Pal, null)!);
        h.Going("Dps", "dpsNow");
        h.Call("breastShape.UpdateTitsCleavage");
        Check("ending the hold forgets both sides even without a middle", !Side(0) && !Side(1));

        for(var i = 0; i < 10; i++) Add(middle + (i - 5) * .006f * up + (.02f + .01f * i) * front);
        Add(middle - .18f * up + .02f * front);
        Start();
        var spot = Spot(Pal, 5, Tits);
        var expected = middle + (.04f + .10f) * .5f * front + (-.03f + .01f) * up;
        Check("the chest landmark leaves out the low point", Vector3.Distance(new(spot[0], spot[1], spot[2]), expected) < Near);
        for(var side = 0; side < 2; side++) {
            object?[] args = [Pal, side, null, null];
            Check($"the grab on side {side} keeps the vertex at hand height",
                (bool)h.Call("breastShape.TitsSideVertex", args)! && (int)args[3]! == side * 11 + 8, args[3]);
        }
    }

    private static void ChestGrip() {
        var (x, y, z) = (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        var chest = Round(x, 30) * Round(z, 90);
        var middle = 1.2f * y + .09f * z;
        var shoulder = middle + new Vector3(.19f, .21f, -.08f);
        var elbow = middle + new Vector3(.34f, -.03f, .12f);
        var wrist = middle + new Vector3(.18f, -.04f, .04f);
        // Start in the given pose so only the reach and the palm's turn move the fingers.
        var pose = ((string Bone, string Against, Quaternion Turn)[])Headless.Field(Of("TitsData"), "Pose")!.GetValue(null)!;
        var fore = Quaternion.Normalize(pose.First(p => p.Bone == "j_ude_b_l").Turn);
        var hand = Quaternion.Normalize(fore * pose.First(p => p.Bone == "j_te_l").Turn);
        var theirs = new Skel(new("n_root", -1, default, Quaternion.Identity), new("j_sebo_c", 0, 1.2f * y, chest),
            new("j_mune_l", 1, middle + .08f * x, Quaternion.Identity), new("j_mune_r", 1, middle - .08f * x, Round(z, 180)),
            new("j_ude_a_l", 1, shoulder, Quaternion.Identity), new("j_ude_b_l", 4, elbow, fore), new("j_te_l", 5, wrist, hand),
            new("j_naka_a_l", 6, wrist + .06f * z, hand), new("j_hito_a_l", 6, wrist + .055f * z + .02f * y, hand),
            new("j_ko_a_l", 6, wrist + .055f * z - .02f * y, hand));
        Scene(Body(), theirs);
        var way = Vector3.Normalize(Vector3.Transform((Vector3)In(Tits, "Way")!, chest));
        var up = Vector3.Normalize(way - x * way.X);
        var front = Vector3.Cross(x, up);
        ChestSkin(middle, up, front);
        var outside = .13f * x + .10f * front;
        Vector3 Facing() => Vector3.Normalize(Vector3.Cross(T(theirs[7]) - T(theirs[6]), T(theirs[8]) - T(theirs[9])));
        foreach(var (stroke, weight) in new[] { (1f, .5f), (-1f, 1f) }) {
            theirs.Animate();
            NextFrame();
            h.Call("tits.TitsArms", Pal, weight, stroke, .04f);
            var shift = way * (-stroke * weight * .04f);
            var goal = wrist + (middle + shift + outside - (wrist + .6f * .06f * z)) * weight;
            // The old elbow projected into the new plane, then the palm turned inward at the wrist.
            var a = Vector3.Distance(shoulder, elbow);
            var b = Vector3.Distance(elbow, wrist);
            var line = goal - shoulder;
            var dir = Vector3.Normalize(line);
            var pole = elbow - shoulder;
            var bend = Vector3.Normalize(pole - dir * Vector3.Dot(dir, pole));
            var cos = (a * a + line.LengthSquared() - b * b) / (2 * a * line.Length());
            var bent = shoulder + a * (dir * cos + bend * MathF.Sqrt(1 - cos * cos));
            Check($"the wrist follows the chest at weight {weight}", Vector3.Distance(T(theirs[6]), goal) < Near && Vector3.Distance(T(theirs[5]), bent) < Near);
            var first = Between(pole, bent - shoulder);
            var second = Between(Vector3.Transform(wrist - elbow, first), goal - bent);
            var palm = Vector3.Transform(-x, second * first);
            var turn = Quaternion.Slerp(Quaternion.Identity, Between(palm, -outside), .8f * weight);
            Check($"the palm turns onto the chest at weight {weight}", Vector3.Distance(Facing(), Vector3.Transform(palm, turn)) < Near);
        }

        // Already touching. At half a degree the hand takes up 80% of the turn. At a tenth it stays put.
        foreach(var degrees in new[] { .5f, .1f }) {
            theirs.Animate();
            var tilt = Round(up, degrees) * Between(x, outside);
            var held = middle + outside - Vector3.Transform(.036f * z, tilt);
            for(var i = 6; i <= 9; i++) theirs[i] = At(held + Vector3.Transform(T(theirs[i]) - wrist, tilt), hand, 1);
            NextFrame();
            h.Call("tits.TitsArms", Pal, 1f, 0f, .04f);
            var expected = Vector3.Transform(Vector3.Normalize(-outside), Round(up, .1f));
            Check($"the palm starts {degrees} degrees out and ends a tenth out", Vector3.Distance(Facing(), expected) < Near);
        }

        static Quaternion Between(Vector3 a, Vector3 b) {
            a = Vector3.Normalize(a);
            b = Vector3.Normalize(b);
            return Quaternion.Normalize(new Quaternion(Vector3.Cross(a, b), 1 + Vector3.Dot(a, b)));
        }
    }
}
