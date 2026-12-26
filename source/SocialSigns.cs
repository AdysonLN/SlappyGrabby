using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

public sealed partial class Plugin
{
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
}
