using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// /slappy hand demo (dev): a small window to try other ways of placing a hand that rests on the skin, side by side with
// the usual one - how the skin under the mouse is picked, its thumb, how fast it turns (its fingers' way: HandWay.cs, no
// choice here - upstream's six ways went by its own aim, which this one's replaced). Only on this
// client and only while the plugin's loaded (nothing saved, nothing sent): a pair sees the usual way.
internal sealed class HandDemo {
    /// <summary>One way of placing them.</summary>
    /// <param name="Pick">The skin under the mouse (HandDemoWindow's list).</param>
    /// <param name="Shapes">The areas' own finger poses.</param>
    /// <param name="SteadyOwn">Your own body: the elbow kept steady whatever the setting.</param>
    /// <param name="Thumb">The open hand's thumb: laid level with the palm, then onto the skin.</param>
    /// <param name="ThumbSpread">Degrees out from the fingers' way.</param>
    internal sealed record Way(int Pick, float TurnEase, bool Shapes, bool SteadyOwn, bool Thumb, float ThumbSpread) {
        /// <summary>What everyone gets: the straight wrist, facing + wall picking, the thumb laid by the palm, your own elbow steady, the quicker
        /// turn - picked in game against the others.</summary>
        internal static Way Usual { get; } = new(3, 32f, true, true, true, 32f);

        /// <summary>How it was before.</summary>
        internal static Way Classic { get; } = new(0, HandPoser.HandTurnEase, true, true, false, 40f);
    }

    /// <summary>The one in use. It never changes, only another takes its place: the hands are posed on another thread than the window's.</summary>
    internal Way Now { get; private set; } = Way.Usual;
    internal void Try(Way way) => Now = way;

    /// <summary>The picking wall: through the torso, along it (hips to neck - lying down, it lies down too), turned round
    /// that line to face the camera. Its middle, the way it faces, and its two ways along itself (world).</summary>
    internal static bool HandDemoWall(nint who, Vector3 at, Quaternion turn, Vector3 scale, Vector3 camera, out Vector3 middle, out Vector3 facing, out Vector3 along, out Vector3 across) {
        middle = facing = along = across = default;
        var body = BodyFor(who);
        if(!ModelPoint(who, body, "j_kosi", out var hipsModel) || !ModelPoint(who, body, "j_kubi", out var neckModel)) return false;
        var hips = at + Vector3.Transform(hipsModel * scale, turn);
        var neck = at + Vector3.Transform(neckModel * scale, turn);
        if(Vector3.DistanceSquared(hips, neck) < 1e-6f) return false;
        along = Vector3.Normalize(neck - hips);
        middle = (hips + neck) / 2;
        var toCamera = camera - middle;
        toCamera -= along * Vector3.Dot(toCamera, along);
        if(toCamera.LengthSquared() < 1e-6f) return false;   // (looked at straight along the body: no side to tell)
        facing = Vector3.Normalize(toCamera);
        across = Vector3.Cross(along, facing);
        return true;
    }
}

/// <summary>Dev window for testing skin-picking modes, area finger poses, thumb placement, and hand turn speed.</summary>
internal sealed class HandDemoWindow(HandDemo demo, Holds holds)
    : ZoomWindow("Hand Demo###GrabbySlappyHandDemo", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse) {
    private static readonly (string Name, string What)[] HandDemoPicks = {
        ("Classic", "Skin facing away from the camera is never picked."),
        ("Depth only", "Only skin hidden by nearer skin right by it is left out (as before 0.1.1645)."),
        ("Camera wall", "Only skin on the camera's side of a wall through the torso (hips to neck - it lies down when you do), turned to the camera. Drawn on you while this window is open."),
        ("Facing + wall (default)", "Both."),
    };

    /// <summary>The wall drawn on your own character (the demo window open, a wall in use).</summary>
    internal void DrawHandDemoWall() {
        if(demo.Now.Pick < 2 || !IsOpen || holds.ActingNow.Self is not { } me) return;
        if(!CameraPosition(out var camera) || !Root(me.Address, out var at, out var turn, out var scale)) return;
        if(!HandDemo.HandDemoWall(me.Address, at, turn, scale, camera, out var middle, out _, out var along, out var across)) return;
        var size = MathF.Max(scale.Y, 0.3f);
        float tall = 1.1f * size, wide = 0.6f * size;
        Span<Vector2> corner = stackalloc Vector2[4];
        for(var i = 0; i < 4; i++) {
            var world = middle + along * (i is 0 or 1 ? tall : -tall) + across * (i is 0 or 3 ? wide : -wide);
            if(!GameGui.WorldToScreen(world, out corner[i])) return;
        }
        var draw = ImGui.GetBackgroundDrawList();
        draw.AddQuadFilled(corner[0], corner[1], corner[2], corner[3], 0x3040C0FFu);
        draw.AddQuad(corner[0], corner[1], corner[2], corner[3], 0xC040C0FFu, 2f);
        // (the torso's line through it)
        if(GameGui.WorldToScreen(middle + along * tall, out var top) && GameGui.WorldToScreen(middle - along * tall, out var bottom)) draw.AddLine(top, bottom, 0xC040C0FFu, 1.5f);
    }

    protected override void DrawBody() {
        var now = demo.Now;
        ImGui.TextColored(Look.Soft, "Skin under the mouse");
        for(var i = 0; i < HandDemoPicks.Length; i++) {
            if(ImGui.RadioButton($"{i}. {HandDemoPicks[i].Name}##hdp{i}", now.Pick == i)) now = now with { Pick = i };
            if(ImGui.IsItemHovered()) PluginTip.Text(HandDemoPicks[i].What);
        }
        ImGui.Separator();
        var shapes = now.Shapes;
        if(UiToggle("Area finger poses##hdshapes", ref shapes)) now = now with { Shapes = shapes };
        if(ImGui.IsItemHovered()) PluginTip.Text("Off: the open hand everywhere, its fingers only laid on the skin.");
        var steadyOwn = now.SteadyOwn;
        if(UiToggle("Steady elbow on your own body##hdsteady", ref steadyOwn)) now = now with { SteadyOwn = steadyOwn };
        if(ImGui.IsItemHovered()) PluginTip.Text("On (default): kept steady even with Steady elbows off in the settings. Off: as that setting says.");
        var thumb = now.Thumb;
        if(UiToggle("Thumb laid by the palm##hdthumb", ref thumb)) now = now with { Thumb = thumb };
        if(ImGui.IsItemHovered()) PluginTip.Text("The open hand's thumb: set level with the palm, then dropped onto the skin, its tip bending over it. Only with no area finger pose.");
        var thumbSpread = now.ThumbSpread;
        if(now.Thumb && ImGui.SliderFloat("Thumb spread##hdthumbspread", ref thumbSpread, 0f, 80f, "%.0f")) now = now with { ThumbSpread = thumbSpread };
        var turnEase = now.TurnEase;
        if(ImGui.SliderFloat("Turn speed##hdturn", ref turnEase, 2f, 40f, "%.0f")) now = now with { TurnEase = turnEase };
        if(ImGui.IsItemHovered()) PluginTip.Text($"How quickly the hand turns to a new way. Default {HandDemo.Way.Usual.TurnEase:0}, classic {HandDemo.Way.Classic.TurnEase:0}.");
        if(ImGui.Button("Defaults##hdreset")) now = HandDemo.Way.Usual;
        ImGui.SameLine();
        if(ImGui.Button("Classic##hdclassic")) now = HandDemo.Way.Classic;
        demo.Try(now);
        if(ImGui.IsItemHovered()) PluginTip.Text("All of it as it was before.");
        ImGui.Separator();
        for(var side = 0; side < 2; side++) {
            var hold = holds.ActingNow.Hands[side];
            var name = side == 0 ? "Left" : "Right";
            if(hold == null || hold.Releasing) { ImGui.TextColored(Look.Muted, $"{name}: -"); continue; }
            if(hold.Zone != ZoneDef.SkinZone) { ImGui.TextColored(Look.Muted, $"{name}: {ZoneDef.All[hold.Zone].Kind}"); continue; }
            ImGui.TextColored(Look.Muted, $"{name}: {hold.Spot.Preset?.Name ?? "no area"}");
        }
    }
}
