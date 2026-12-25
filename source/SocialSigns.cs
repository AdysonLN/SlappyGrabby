using System;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

public sealed partial class Plugin
{
    internal static float[]? AccentShape(Gesture kind, int side) => kind switch
    {
        Gesture.Beckon => GestureShape(Gesture.Hook, side),
        Gesture.Money => GestureShape(Gesture.Rub, side),
        Gesture.ChefKiss or Gesture.CatPaws => GestureShape(Gesture.Wave, side),
        Gesture.Catch => GestureShape(Gesture.Salute, side),
        _ => null
    };

    internal static SignTarget SocialTarget(SignChoice s, float time, float sway)
    {
        float Beat(float period, float rise, float hold, float fall)
        {
            if (!s.Animate) return 0;
            var t = time % period;
            return SmoothStep(Math.Clamp((t - .85f) / rise, 0, 1)) *
                (1 - SmoothStep(Math.Clamp((t - .85f - rise - hold) / fall, 0, 1)));
        }
        var snap = Beat(3.8f, .14f, .07f, .45f);
        var extend = Beat(5.1f, .72f, 1.05f, .94f);
        var rub = s.Animate ? .5f - .5f * MathF.Cos(10 * time) : 0f;
        // Wrist positions from shoulder in arm lengths. The face contacts
        // below use the lips as origin and palm lengths as the unit.
        SignTarget t = s.Kind switch
        {
            Gesture.FingerGuns => new(new(.02f, -.06f + .05f * snap, .8f - .06f * snap), -6, -90, 76 - 23 * snap),
            Gesture.Point => new(new(-.05f, -.04f, .92f), 0, -62, 86),
            Gesture.Okay => new(new(.21f, .17f, .41f), -9 + 2 * sway, -70, 5),
            Gesture.CrossedFingers => new(new(.09f, .12f, .46f), -7, -11, 6),
            Gesture.ThumbsDown => new(new(.06f, -.08f - .04f * snap, .76f), 0, 90, 80 + 3 * sway),
            Gesture.FingerHeart => new(new(.04f, .13f, .54f), -13 + 3 * sway, 8, -12),
            Gesture.Beckon => new(new(.13f, .04f, .64f), -8, -171, 20 - 10 * rub, rub),
            Gesture.PinkyPromise => new(new(.08f, .08f, .58f), 7, -154, 12),
            Gesture.CrossedArms => new(new(-.47f, -.27f, .32f), -87, -180, 0),
            Gesture.CatPaws => new(new(.018f, .11f + .03f * sway, .49f), -10, 0, 46 + 8 * sway, .15f + .13f * sway),
            Gesture.BunnyEars => new(new(-.08f, .64f + .02f * sway, .22f), -10 + 3 * sway, 1, 4),
            Gesture.Shrug => new(new(.61f, .02f + .06f * sway, .26f), 62, -90, 15),
            Gesture.Tiny => new(new(.11f, .19f, .44f), 15, -88, 5),
            Gesture.Money => new(new(.1f, .02f, .55f), -23, -117, 21, rub),
            Gesture.Salute => new(new(.9f, .98f, -.14f), -57, -94, -4),
            Gesture.CallMe => new(new(1.15f, .39f, -1.08f), -35, -116, 17),
            Gesture.Shush => new(new(0, .13f, .10f), -8, -99, -6),
            Gesture.Thinking => new(new(.24f, -.31f, .035f), -52, -128, -12),
            Gesture.CheekHook => new(new(.32f, 0, 0), -11, -140, 11, s.Animate ? .32f + .68f * extend : .88f),
            Gesture.Facepalm => new(new(.05f, .48f, .3f), -10, 180, -8),
            Gesture.ChefKiss => new(new(.10f + .84f * extend, .08f + .59f * extend, .23f + 2.35f * extend), -8 + 30 * extend, 180 - 100 * extend, -28 + 38 * extend, extend),
            Gesture.BlowKiss => new(new(.08f + .48f * extend, .06f, .22f + 3.9f * extend), -9, 180, -13 + 79 * extend, extend),
            Gesture.Watching => new(new(.2f, .56f, .48f + 4.1f * extend), -8, -85, -24 + 90 * extend, extend),
            Gesture.Frame => new(new(1.24f, 0, 1.91f), 0, 0, 3),
            Gesture.Gasp => new(new(.14f, .06f, .28f), -39, 180, -14),
            _ => default
        };
        return t with { Offset = t.Offset + new Vector3(s.Width, s.Height, s.Reach) * .01f, Tilt = t.Tilt + s.Tilt };
    }

    internal static bool AtFace(Gesture g) => g is Gesture.Salute or Gesture.CallMe or Gesture.Shush or Gesture.Thinking
        or Gesture.Facepalm or Gesture.ChefKiss or Gesture.BlowKiss or Gesture.Watching or Gesture.Frame or Gesture.Gasp or Gesture.CheekHook;

    internal static (Vector3 Wrist, Vector3 Fingers, Vector3 Palm, Vector3 Contact) SocialContact(
        SignArm arm, float hand, Vector3 lips, Quaternion head, Vector3? landmark = null, Vector3? digit = null)
    {
        var g = arm.Choice.Kind;
        float side = arm.Side == 0 ? 1 : -1;
        var p = arm.Place;
        // (the finger frame: tipped a little as a whole and turned out a little - square on, no wrist gets there)
        var framing = g == Gesture.Frame;
        var tipped = framing ? Degrees(Vector3.UnitZ, -8) : Quaternion.Identity;
        var lateral = p.Side + (arm.Choice.ActiveSides == 3 && !PairedSign(g) && p.Side < .4f ? .5f : 0);
        var off = framing ? Vector3.Transform(new Vector3(lateral, 1.34f, 0) * side, tipped) + new Vector3(0, .5f, p.Dist) : new Vector3(side * lateral, p.Up, p.Dist);
        var target = landmark ?? lips + Vector3.Transform(off * hand, head);
        if (g == Gesture.CheekHook && landmark == null)
            target += Vector3.Transform(new Vector3(side * .012f, -.004f, .004f) * arm.Travel * arm.FaceWeight, head);
        var frame = head * tipped * Degrees(Vector3.UnitZ, framing ? side > 0 ? 90 : 0 : -side * p.Tilt)
            * Degrees(Vector3.UnitX, arm.Pitch);
        var fingers = Vector3.Transform(Vector3.UnitY, frame);
        var palm = Vector3.Transform(Vector3.UnitZ, frame * Degrees(Vector3.UnitY, framing ? 10 : side * p.Turn));
        var across = -side * Vector3.Cross(palm, fingers);
        var tip = digit ?? g switch
        {
            Gesture.Salute => new Vector3(1.97f, .05f, -.2f),
            Gesture.Shush => new Vector3(1.96f, .07f, -.25f),
            Gesture.Thinking => new Vector3(1.87f, .36f, -.36f),
            Gesture.CheekHook => new Vector3(1.55f, .63f, -.25f),
            Gesture.CallMe => new Vector3(.47f, .31f, -1.34f),
            Gesture.ChefKiss => new Vector3(1.38f, .76f, -.1f),
            Gesture.Watching => new Vector3(1.93f, .1f, -.13f),
            Gesture.Frame => Vector3.Zero,
            Gesture.Facepalm => new Vector3(.8f, .15f, 0),
            _ => new Vector3(1.55f, .13f, 0)
        };
        return (target - hand * (tip.X * fingers + tip.Y * palm + tip.Z * across), fingers, palm, target);
    }

    private int pointMode;
    private Vector3? pointSpot;
    private bool pickPoint;
    private Vector3? PointAim()
    {
        if (pointMode == 2) return pointSpot;
        if (pointMode == 1 && Targets.Target is { } target && target.Address != SelfActor()?.Address)
            return target.Position + Vector3.UnitY * 1.15f;
        return null;
    }
    private string PointState(SignChoice s) => s.Kind == Gesture.Point && PointAim() is { } v && float.IsFinite(v.LengthSquared())
        ? FormattableString.Invariant($",\"hspa\":[{v.X:0.###},{v.Y:0.###},{v.Z:0.###}]") : "";
    internal static Vector3? ReadPoint(JsonElement d)
    {
        if (d.TryGetProperty("hspa", out var a) && a.ValueKind == JsonValueKind.Array && a.GetArrayLength() == 3 &&
            a[0].NumSingle(out var x) && a[1].NumSingle(out var y) && a[2].NumSingle(out var z))
        {
            var v = new Vector3(x, y, z);
            if (float.IsFinite(v.LengthSquared()) && v.LengthSquared() < 1e9f) return v;
        }
        return null;
    }
    private void DrawPointMode()
    {
        if (ImGui.RadioButton("Ahead", pointMode == 0)) { pointMode = 0; pickPoint = false; }
        ImGui.SameLine();
        if (ImGui.RadioButton("Target", pointMode == 1)) { pointMode = 1; pickPoint = false; }
        ImGui.SameLine();
        if (ImGui.Button(pickPoint ? "Cancel pick" : "Pick spot")) pickPoint = !pickPoint;
        if (pickPoint)
        {
            ImGui.TextWrapped("Click the ground to aim. Right-click cancels.");
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Right)) pickPoint = false;
            if (!ImGui.GetIO().WantCaptureMouse && ImGui.IsMouseClicked(ImGuiMouseButton.Left) &&
                GameGui.ScreenToWorld(ImGui.GetMousePos(), out var at, 100))
            {
                pointSpot = at; pointMode = 2; pickPoint = false;
            }
        }
        else if (pointMode == 1 && PointAim() == null) ImGui.TextDisabled("Select a game target to aim.");
        else if (pointMode == 2) ImGui.TextDisabled("Aiming at the picked spot.");
    }

    private int MatchingLook(nint actor)
    {
        for (int i = 0; i < 2; i++)
        {
            if (!signArms.TryGetValue((actor, i), out var arm) || !arm.Posed || arm.FaceWeight < .1f) continue;
            if (arm.Choice.Duo is { } duo) return duo.Expression;
            return GestureLook(arm.Choice.Kind);
        }
        return 0;
    }

    internal static int GestureLook(Gesture kind) => kind switch
    {
        Gesture.Salute => 106,
        Gesture.FingerGuns => 205,
        Gesture.Point => 101,
        Gesture.Okay or Gesture.HighFive => 122,
        Gesture.CrossedFingers => 210,
        Gesture.ThumbsDown => 214,
        Gesture.FingerHeart or Gesture.Heart or Gesture.BlowKiss => 221,
        Gesture.CallMe => 122,
        Gesture.Shush or Gesture.ChefKiss => 115,
        Gesture.Thinking => 200,
        Gesture.Facepalm => 120,
        Gesture.Beckon or Gesture.MiddleFinger => 204,
        Gesture.PinkyPromise => 121,
        Gesture.CrossedArms => 201,
        Gesture.CatPaws => 104,
        Gesture.BunnyEars => 112,
        Gesture.Watching => 203,
        Gesture.Frame => 106,
        Gesture.Shrug => 107,
        Gesture.Tiny => 200,
        Gesture.Money => 205,
        Gesture.Gasp => 133,
        _ => 0
    };
}
