using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy.Tests;

/// <summary>A sign that touches, the head and the body moving: where its pad is from the hand's own joints, and the wrist for that on its spot. The arm's twists after it.</summary>
internal sealed class SignSpots : FingerReplay {
    private const int InAndOut = 14, MouthStroke = 15, LipTease = 16, LipV = 17, Salute = 18, CallMe = 25, Shush = 26, Thinking = 27, ChefKiss = 29, Watching = 36, Framing = 37, CheekHook = 42;
    private static readonly Dictionary<int, Vector3> Tips = new() {
        [Salute] = new(1.97f, .05f, -.2f), [Shush] = new(1.96f, .07f, -.25f), [Thinking] = new(1.87f, .36f, -.36f), [CheekHook] = new(1.55f, .63f, -.25f), [CallMe] = new(.47f, .31f, -1.34f),
        [ChefKiss] = new(1.38f, .76f, -.1f), [Watching] = new(1.93f, .1f, -.13f), [Framing] = Vector3.Zero, [28] = new(.8f, .15f, 0), [31] = new(1.55f, .13f, 0),
    };
    private object[] arms = [];
    private float wrists, pads;

    protected override void Begin() {
        var kinds = Tips.Keys.Concat([InAndOut, MouthStroke, LipTease, LipV]).ToArray();
        var gesture = Headless.Kind("Gesture")!;
        if(new[] { (InAndOut, "InAndOut"), (Salute, "Salute"), (CallMe, "CallMe"), (ChefKiss, "ChefKiss"), (Framing, "Frame"), (CheekHook, "CheekHook"), (28, "Facepalm"), (31, "BlowKiss") }
           .Any(k => Enum.GetName(gesture, k.Item1) != k.Item2)) throw new InvalidDataException("the gestures have other numbers now");
        arms = kinds.Select(k => Activator.CreateInstance(Headless.Kind("SignArm")!, Headless.Any, null,
            [side, Headless.New("SignChoice", ("Kind", Enum.ToObject(gesture, k)), ("Sides", 1 << side), ("Animate", true), ("Face", true), ("Tongue", true))], null)!).ToArray();
    }

    protected override void Ask(float t, HashSet<int> touched) {
        var head = Quaternion.CreateFromYawPitchRoll(.8f * MathF.Sin(3 * t), .5f * MathF.Cos(2 * t), .4f * MathF.Sin(5 * t));
        var chest = Quaternion.CreateFromYawPitchRoll(.5f * MathF.Cos(2 * t), .4f * MathF.Sin(3 * t), .2f);
        var lips = new Vector3(.05f * MathF.Sin(t), 1.5f, .1f);
        void Near(Vector3 now, Vector3 before, ref float worst, string what) {
            var off = Vector3.Distance(now, before) * 1000;
            if(!(off < .05f)) throw new InvalidDataException($"{what} at {t}: {now} was {before}");
            worst = MathF.Max(worst, off);
        }
        foreach(var arm in arms) {
            var kind = Convert.ToInt32(Its(Its(arm, "Choice"), "Kind"));
            var place = Its(arm, "Place");
            foreach(var (what, by) in new[] { ("Side", .3f), ("Up", .2f), ("Dist", .1f), ("Tilt", 40f), ("Turn", 60f) })
                Headless.Field(place.GetType(), what)!.SetValue(place, by * MathF.Sin(4 * t + kind));
            if(Tips.TryGetValue(kind, out var tip)) {
                Vector3? digit = null;
                if(kind is Salute or Shush or Thinking or CallMe or CheekHook && was.Index(kind == CallMe ? "j_oya_a" : "j_hito_a") >= 0) {
                    var measured = (Vector3?)h.Call("signs.ContactDigit", body, Raw, arm, was.At[was.Index("j_te")], was.Frame().Palm);
                    tip = was.ContactDigit((float[])Its(arm, "Shape"), kind == CallMe, kind == CheekHook);
                    Near((measured ?? throw new InvalidDataException("no pad")) * palm, tip * palm, ref pads, $"{kind}'s pad");
                    digit = measured;
                }
                var (wrist, fingers, facing, at) = ((Vector3, Vector3, Vector3, Vector3))Called("SocialContact", arm, palm, lips, head, null, digit);
                Near(wrist, FingersWas.WristFor(side, fingers, facing, palm, tip, at), ref wrists, $"{kind}'s wrist");
            } else {
                var travel = (float)Its(arm, "Travel");
                tip = kind switch {
                    InAndOut when side == 0 => new(1.01f, .385f, -.239f),
                    InAndOut => new(1.83f - .37f * travel + (float)Its(place, "Side"), .04f, -.232f),
                    MouthStroke => new(.89f, .32f, .10f), LipV => new(1.56f, .067f, -.12f), _ => new(1.98f, .18f, -.28f),
                };
                var (wrist, fingers, facing, at) = ((Vector3, Vector3, Vector3, Vector3))Called("CloseSignGoal", arm, 5 * palm, palm, new Vector3(0, 1.25f, 0), chest, lips, head, false);
                Near(wrist, FingersWas.WristFor(side, fingers, facing, palm, tip, at), ref wrists, $"{kind}'s wrist");
            }
        }
        // (the flex, eased in, past half a turn and back)
        var (upper, fore) = (-42 * MathF.Sin(4 * t), 200 * MathF.Sin(2.5f * t));
        h.Call("TwistArm", body, view, side, upper, fore, touched);
        was.Twist(upper, fore);
        if(!touched.Contains(was.Index("j_ude_a")) && upper != 0) throw new InvalidDataException("an upper arm turned and not told");
    }

    protected override string Said() => $"pads {pads:G2} mm, wrists {wrists:G2} mm off";

    private static object Its(object of, string name) => (of.GetType().GetProperty(name, Headless.Any) is { } p ? p.GetValue(of) : Headless.Field(of.GetType(), name)!.GetValue(of))!;
    private static object Called(string what, params object?[] args) => Headless.Kind("Signs")!.GetMethod(what, Headless.Any)!.Invoke(null, args)!;
}
