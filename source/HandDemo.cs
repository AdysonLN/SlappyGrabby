using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

// /slappy hand demo (dev): a small window to try other ways of placing a hand that rests on the skin, side by side with
// the usual one - which way its fingers point, how the skin under the mouse is picked, how fast it turns. Only on this
// client and only while the plugin's loaded (nothing saved, nothing sent): a pair sees the usual way.
public sealed partial class Plugin {
    // (what everyone gets: the straight wrist, facing + wall picking, the thumb laid by the palm, your own elbow steady, the quicker turn - picked
    // in game against the others. "Classic": how it was before - each of them at 0 / the old values)
    private const int HandWayUsual = 3, HandPickUsual = 3;
    private const float HandTurnUsual = 32f, HandThumbSpreadUsual = 32f;
    private static int handDemoWay = HandWayUsual;       // the fingers' way (HandDemoWays)
    private static int handDemoPick = HandPickUsual;     // the skin under the mouse (HandDemoPicks)
    private static float handDemoTurnEase = HandTurnUsual;
    private static bool handDemoShapes = true;           // the areas' own finger poses
    private static bool handDemoSteadyOwn = true;        // your own body: the elbow kept steady whatever the setting
    private static bool handDemoThumb = true;            // the open hand's thumb: laid level with the palm, then onto the skin
    private static float handDemoThumbSpread = HandThumbSpreadUsual;   // (degrees out from the fingers' way)

    private static readonly (string Name, string What)[] HandDemoWays = {
        ("Classic", "Each area of the body has its own way for the fingers; mixed across the borders between them."),
        ("Areas, no mixing", "Each area's own way, switched at the border (as before 0.1.1644)."),
        ("Follow the arm", "The fingers carry on the way the arm reaches from the shoulder, laid on the skin. No areas."),
        ("Straight wrist (default)", "The fingers carry on from the forearm as it was last frame, laid on the skin: the wrist stays straight."),
        ("Kept from landing", "The way it had where it first landed, carried along the skin as it slides: never chosen again."),
        ("By height", "Above your chest the fingers point up, below it down; leaning the way the arm reaches (as on a partner)."),
    };

    private static readonly (string Name, string What)[] HandDemoPicks = {
        ("Classic", "Skin facing away from the camera is never picked."),
        ("Depth only", "Only skin hidden by nearer skin right by it is left out (as before 0.1.1645)."),
        ("Camera wall", "Only skin on the camera's side of a wall through the torso (hips to neck - it lies down when you do), turned to the camera. Drawn on you while this window is open."),
        ("Facing + wall (default)", "Both."),
    };

    internal Window handDemoWindow = null!;

    /// <summary>The picking wall: through the torso, along it (hips to neck - lying down, it lies down too), turned round
    /// that line to face the camera. Its middle, the way it faces, and its two ways along itself (world).</summary>
    private bool HandDemoWall(nint who, Vector3 at, Quaternion turn, Vector3 scale, Vector3 camera, out Vector3 middle, out Vector3 facing, out Vector3 along, out Vector3 across) {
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

    /// <summary>The wall drawn on your own character (the demo window open, a wall in use).</summary>
    private void DrawHandDemoWall() {
        if(handDemoPick < 2 || handDemoWindow == null || !handDemoWindow.IsOpen || SelfActor() is not { } me) return;
        if(!CameraPosition(out var camera) || !Root(me.Address, out var at, out var turn, out var scale)) return;
        if(!HandDemoWall(me.Address, at, turn, scale, camera, out var middle, out _, out var along, out var across)) return;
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

    private sealed class HandDemoWindow : ZoomWindow {
        public HandDemoWindow(Plugin plugin) : base(plugin, "Hand Demo###GrabbySlappyHandDemo", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse) {
        }

        protected override void DrawBody() {
            ImGui.TextColored(SettingsWindow.Soft, "Fingers' way (a hand resting on the skin)");
            for(var i = 0; i < HandDemoWays.Length; i++) {
                if(ImGui.RadioButton($"{i}. {HandDemoWays[i].Name}##hdw{i}", handDemoWay == i)) handDemoWay = i;
                if(ImGui.IsItemHovered()) PluginTip.Text(HandDemoWays[i].What);
            }
            ImGui.Separator();
            ImGui.TextColored(SettingsWindow.Soft, "Skin under the mouse");
            for(var i = 0; i < HandDemoPicks.Length; i++) {
                if(ImGui.RadioButton($"{i}. {HandDemoPicks[i].Name}##hdp{i}", handDemoPick == i)) handDemoPick = i;
                if(ImGui.IsItemHovered()) PluginTip.Text(HandDemoPicks[i].What);
            }
            ImGui.Separator();
            ImGui.Checkbox("Area finger poses##hdshapes", ref handDemoShapes);
            if(ImGui.IsItemHovered()) PluginTip.Text("Off: the open hand everywhere, its fingers only laid on the skin.");
            ImGui.Checkbox("Steady elbow on your own body##hdsteady", ref handDemoSteadyOwn);
            if(ImGui.IsItemHovered()) PluginTip.Text("On (default): kept steady even with Steady elbows off in the settings. Off: as that setting says.");
            ImGui.Checkbox("Thumb laid by the palm##hdthumb", ref handDemoThumb);
            if(ImGui.IsItemHovered()) PluginTip.Text("The open hand's thumb: set level with the palm, then dropped onto the skin, its tip bending over it. Only with no area finger pose.");
            if(handDemoThumb) ImGui.SliderFloat("Thumb spread##hdthumbspread", ref handDemoThumbSpread, 0f, 80f, "%.0f");
            ImGui.SliderFloat("Turn speed##hdturn", ref handDemoTurnEase, 2f, 40f, "%.0f");
            if(ImGui.IsItemHovered()) PluginTip.Text($"How quickly the hand turns to a new way. Default {HandTurnUsual:0}, classic {HandTurnEase:0}.");
            if(ImGui.Button("Defaults##hdreset")) {
                handDemoWay = HandWayUsual;
                handDemoPick = HandPickUsual;
                handDemoTurnEase = HandTurnUsual;
                handDemoShapes = handDemoThumb = handDemoSteadyOwn = true;
                handDemoThumbSpread = HandThumbSpreadUsual;
            }
            ImGui.SameLine();
            if(ImGui.Button("Classic##hdclassic")) {
                handDemoWay = handDemoPick = 0;
                handDemoTurnEase = HandTurnEase;
                handDemoShapes = handDemoSteadyOwn = true;
                handDemoThumb = false;
                handDemoThumbSpread = 40f;
            }
            if(ImGui.IsItemHovered()) PluginTip.Text("All of it as it was before.");
            ImGui.Separator();
            for(var side = 0; side < 2; side++) {
                var hold = plugin.hands[side];
                var name = side == 0 ? "Left" : "Right";
                if(hold == null || hold.Releasing) { ImGui.TextColored(SettingsWindow.Muted, $"{name}: -"); continue; }
                if(hold.Zone != ZoneDef.SkinZone) { ImGui.TextColored(SettingsWindow.Muted, $"{name}: {ZoneDef.All[hold.Zone].Kind}"); continue; }
                ImGui.TextColored(SettingsWindow.Muted, $"{name}: {hold.Preset?.Name ?? "no area"}  (areas {hold.PresetShare * 100:0}%)");
            }
        }
    }
}
