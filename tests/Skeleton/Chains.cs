using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using CharacterBase = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy.Tests;

internal static unsafe partial class Program {
    private static void ChainConstraints() {
        var x = Vector3.UnitX;
        var y = Vector3.UnitY;
        var z = Vector3.UnitZ;
        const float rad = MathF.PI / 180;
        Case("a dangling knee stops just past straight and keeps the shin's length", () => {
            var p = new Place(2).Make(new("hip", -1, y, Round(0)), new("knee", 0, default, Round(0)));
            Phase();
            var swung = new Vector3(.3f, -.2f, .1f);
            var bent = Of("DangleJoints").GetMethod("KneeHinge", Headless.Any)!.Invoke(null,
                [BodyOf(), Ptr(p), "hip", 2, Vector3.Zero, -y, swung]);
            var plane = -y * MathF.Cos(-3 * rad) - z * MathF.Sin(-3 * rad);
            var old = Vector3.Normalize(plane * MathF.Sqrt(1 - .12f * .12f) + x * .12f) * swung.Length();
            return (bent is Vector3 v && Vector3.Distance(v, old) < 1e-6f, bent);
        });
        Case("a loose finger bends about its rest axes with five degrees spare, none on a locked axis", () => {
            var parent = Quaternion.CreateFromAxisAngle(y, .7f);
            var rest = Quaternion.CreateFromAxisAngle(x, -.3f);
            var p = new Place(2).Make(new("a", -1, default, parent), new("b", 0, y, rest));
            Phase();
            var off = new Vector3(15, 0, 62);
            p.Pose->ModelPose.Data[1] = At(y, parent * rest * Quaternion.CreateFromAxisAngle(Vector3.Normalize(off), off.Length() * rad));
            var changed = Of("DangleJoints").GetMethod("LimitJoint", Headless.Any)!.Invoke(null,
                [BodyOf(), Ptr(p), 1, 2, y, (-90 * z, 15 * z), new HashSet<int>()]);
            var q = p.Pose->ModelPose.Data[1].Rotation;
            return (changed is true && Same(new(q.X, q.Y, q.Z, q.W), parent * rest * Round(20)), q.W);
        });
        Case("the bend keeps twist and caps each swing separately", () => {
            var dir = Vector3.Normalize(new Vector3(1, 2, 3));
            var pitch = Vector3.Normalize(Vector3.Cross(dir, y));
            var side = Vector3.Normalize(Vector3.Cross(pitch, dir));
            object?[] args = [pitch * 2 + side * 2 + dir * .4f, dir, y];
            var cut = Of("GrabRules").GetMethod("ClampBend", Headless.Any)!.Invoke(null, args);
            var old = pitch * (70 * rad) + side * (100 * rad) + dir * .4f;
            return (cut is true && Vector3.Distance((Vector3)args[0]!, old) < 1e-5f, args[0]);
        });
        Case("a dragged lock corrects the already bent line once per frame", () => Drag("Hair", "j_ex_hair_", 70));
        Case("a dragged tail bends, then points at the shoulder when taut", () => Drag("Tail", "n_sippo_", 240));

        (bool, object?) Drag(string name, string prefix, float degrees) {
            var p = new Place(2).Make(new("j_kosi", -1, default, Round(0)), new("j_ude_a_l", 0, y, Round(0)));
            // Pin needs a fixed parent to recover the first link's rest turn between frames.
            var chain = new Place(3).Make(new("n_root", -1, default, Round(0)),
                new(prefix + "a", 0, default, Round(0)), new(prefix + "b", 1, z * .1f, Round(0)));
            var who = Drawn(p, chain, 0, self: true);
            var stood = ((CharacterBase*)((GameObject*)who)->DrawObject)->Skeleton;
            stood->Transform.Rotation = Quaternion.Identity;
            stood->Transform.Scale = Vector3.One;
            Phase();
            var zone = (int)Of("LooseChains").GetProperty(name + "Zone", Headless.Any)!.GetValue(null)!;
            var def = ((Array)Headless.Field(Of("ZoneDef"), "All")!.GetValue(null)!).GetValue(zone)!;
            var driver = Headless.New("BoneSpring", ("zone", def));
            var hands = (Array)h.Get(Headless.OwnHands)!;
            var was = hands.GetValue(0);
            var key = (who, name);
            try {
                hands.SetValue(Headless.New("HandHold", ("Actor", who), ("Zone", zone), ("Weight", 1f), ("GripT", .75f)), 0);
                Call("looseChains.Drag", key, .75f, y * .2f, false);
                Call("looseChains.Bend", who, driver, .01f);
                var sim = ((IDictionary)h.Get("looseChains.looseSims")!)[key]!;
                var reach = Headless.Field(sim.GetType(), "Reach")!;
                var first = -.14f * MathF.PI / 2;
                var firstPull = (Vector3)reach.GetValue(sim)!;
                if(!(Vector3.Distance(firstPull, x * first) < 1e-5f)) return (false, ("first pull", firstPull));
                var half = degrees * rad * MathF.Tanh(first / (degrees * rad)) / 2;
                var spot = Vector3.Transform(.1f * z, Quaternion.CreateFromAxisAngle(x, half)) +
                    Vector3.Transform(.02f * z, Quaternion.CreateFromAxisAngle(x, 2 * half));
                var old = first - .14f * MathF.Acos(Vector3.Dot(Vector3.Normalize(spot), y));
                Call("looseChains.Bend", who, driver, .01f);
                var pull = (Vector3)reach.GetValue(sim)!;
                var right = Vector3.Distance(pull, x * old) < 1e-5f;
                if(name == "Hair") return (right, pull);
                Call("looseChains.EndDrag", key);
                Call("looseChains.Bend", who, driver, .01f);
                var tip = SpotOf(chain, 2);
                return (right && Vector3.Distance(tip, y * .1f) < 1e-5f, (pull, tip));
            } finally {
                Call("looseChains.EndDrag", key);
                hands.SetValue(was, 0);
                Headless.Around(Me);
            }
        }
    }
}
