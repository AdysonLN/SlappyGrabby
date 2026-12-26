using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// A sign's or a toy's elbow taken hold of: a band round it lit up as the hand is (HandleGhost.cs), dragged round the line from
// the shoulder to the hand - the hand stays. Kept as an angle on top of where the elbow goes by itself, so it still follows the
// hand moved after. Pairs are told the angle; an older plugin, about where that has the elbow.
public sealed partial class Plugin {
    /// <summary>An arm as posed (model space), and its elbow's way off the line from the shoulder to the wrist (the chest's frame).
    /// How far the elbow's swung by hand (radians, outward) and how far in and out it could be - an arm that's held to that.</summary>
    internal readonly record struct ArmJoints(Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Way, int Frame, float Swing, Vector2? Room);

    private (nint Who, int Side, string Of)? elbowDrag;   // (the one in hand: whose, which, the sign's or the toy's)
    private Vector2 elbowGrabbed;                         // (the mouse off the spot on the arm as it was taken)
    private float elbowAlong;                             // (that spot: how far down the forearm from the elbow)

    internal static float SwingWrap(float a) => float.IsFinite(a) ? a - MathF.Tau * MathF.Round(a / MathF.Tau) : 0;
    /// <summary>One angle on its way to another, the short way round.</summary>
    internal static float SwingBetween(float a, float b, float t) => SwingWrap(a + SwingWrap(b - a) * t);

    /// <summary>The elbow's way swung round the arm's line (the same angle: outward on either side).</summary>
    internal static Vector3 ElbowSwung(Vector3 pole, Vector3 reach, float swing, float outward) =>
        swing == 0 ? pole : Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(SafeNormal(reach, Vector3.UnitZ), swing * outward));

    internal static unsafe ArmJoints ArmJointsOf(hkaPose* pose, int upper, int fore, int hand, Quaternion heading, (float Swing, Vector2 Room)? swung = null) {
        if(!Read(pose, upper, out var a, out _) || !Read(pose, fore, out var b, out _) || !Read(pose, hand, out var c, out _)) return default;
        var dir = SafeNormal(c - a, Vector3.UnitZ);
        var off = b - a;
        return new ArmJoints(a, b, c, Vector3.Transform(SafeNormal(off - dir * Vector3.Dot(off, dir), -Vector3.UnitY), Quaternion.Inverse(heading)), renderFrame, swung?.Swing ?? 0, swung?.Room);
    }

    /// <summary>An elbow's angle as it's dragged: <paramref name="by"/> on from where it's got to, no further than the arm goes - else it ran on
    /// past the limit, and had to be dragged all the way back before the elbow moved again.</summary>
    internal static float ElbowDragged(in ArmJoints arm, float by) =>
        arm.Room is { } room ? Math.Clamp(SwingWrap(arm.Swing + by), room.X, room.Y) : SwingWrap(arm.Swing + by);

    /// <summary>What an older plugin's told: a pull strong enough to have the elbow about there (it only knows pulls) - in steps,
    /// not another word of it for every sway of the arm.</summary>
    internal static Vector3 ElbowPull(Vector3 way) {
        var steps = new Vector3(MathF.Round(way.X * 8), MathF.Round(way.Y * 8), MathF.Round(way.Z * 8));
        return SafeNormal(steps, -Vector3.UnitY) * 2.9f;
    }

    /// <summary>How far round the elbow (or a spot on the forearm) has to go to be nearest a spot on the screen: looked for near
    /// where it is, so it never jumps to the far side. (Radians, round the line from the shoulder to the wrist.)</summary>
    internal static float ElbowToward(Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector2 goal, Func<Vector3, Vector2?> toScreen) {
        var dir = SafeNormal(wrist - shoulder, Vector3.UnitZ);
        var middle = shoulder + dir * Vector3.Dot(elbow - shoulder, dir);
        var off = elbow - middle;
        if(off.LengthSquared() < 1e-6f) return 0;
        var across = Vector3.Cross(dir, off);
        float Miss(float a) => toScreen(middle + off * MathF.Cos(a) + across * MathF.Sin(a)) is { } at ? Vector2.DistanceSquared(at, goal) : float.MaxValue;
        const float step = 6 * MathF.PI / 180;
        float best = 0, least = Miss(0);
        for(var way = -1; way <= 1; way += 2) {
            // (downhill from here, one way and the other)
            var from = Miss(0);
            for(var k = 1; k <= 7; k++) {
                var miss = Miss(way * k * step);
                if(miss >= from) break;
                from = miss;
                if(miss < least) { least = miss; best = way * k * step; }
            }
        }
        for(var fine = step / 2; fine > .002f; fine /= 2)
            for(var way = -1; way <= 1; way += 2) {
                var miss = Miss(best + way * fine);
                if(miss >= least) continue;
                least = miss;
                best += way * fine;
                break;
            }
        return best;
    }

    /// <summary>How far the mouse is off an elbow and the forearm below it (pixels; 0 or less: on it) - the band round it if that can be
    /// lit, else its circle. <paramref name="along"/>: how far down the forearm it is.</summary>
    private bool MouseOffElbow(nint who, int side, Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector2 mouse, float radius, Func<Vector3, Vector2?> toScreen, out Vector2 screen, out float off, out bool lit, out float along, PosePart part = PosePart.Elbow) {
        screen = default;
        off = float.MaxValue;
        lit = false;
        along = 0;
        if(toScreen(elbow) is not { } at) return false;
        screen = at;
        off = Vector2.Distance(mouse, at) - radius;
        var ready = HandleReady(who, side, part);
        // (a knee: by its band, each way the same, or its circle)
        var arms = part == PosePart.Elbow;
        if(!arms && !ready) return true;
        if(!ScreenWays(elbow, out var ways, out _) ||
           toScreen(Vector3.Lerp(elbow, shoulder, ElbowBand)) is not { } above || toScreen(Vector3.Lerp(elbow, wrist, arms ? ForeBand : ElbowBand)) is not { } below) return true;
        // (the band that can't be lit - its skin still being read, the preview off: taken all along it the same, or by the circle)
        lit = ready;
        float up = DistanceToSegment(mouse, at, above), down = DistanceToSegment(mouse, at, below);
        var band = MathF.Min(up, down) - ways.Length() * .17f * Vector3.Distance(shoulder, elbow);
        off = lit ? band : MathF.Min(band, off);
        var fore = below - at;
        if(arms && down < up && fore.LengthSquared() > 1) along = ForeBand * Math.Clamp(Vector2.Dot(mouse - at, fore) / fore.LengthSquared(), 0, 1);
        return true;
    }

    /// <summary>An elbow's handle: lit under the mouse, dragged round - a double click: back to by itself. True: changed, the
    /// new angle out. A hand under the mouse has it first.</summary>
    private bool ElbowHandle(string of, nint who, int side, in ArmJoints arm, float swing, bool mirrors, out float now, PosePart part = PosePart.Elbow) {
        now = swing;
        var mine = elbowDrag == (who, side, of);
        if(renderFrame - arm.Frame > 3 || (signGizmoBusy || signGizmoDrag >= 0 || toyGizmoDrag >= 0 || elbowDrag != null) && !mine) return false;
        if(!Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        Vector3 World(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
        Vector2? Screen(Vector3 world) => GameGui.WorldToScreen(world, out var at) || PhoneHandleProjection(world, out at, out _, out _) ? at : null;
        Vector3 shoulderW = World(arm.Shoulder), elbowW = World(arm.Elbow), wristW = World(arm.Wrist);
        var io = ImGui.GetIO();
        var scale = UiScale;
        var radius = 17 * scale;
        if(!MouseOffElbow(who, side, shoulderW, elbowW, wristW, io.MousePos, radius, Screen, out var screen, out var off, out var lit, out var along, part)) return false;
        var circle = !lit || !HandleSeen(who, side, part);
        var over = off <= 0;
        if(!mine && off > 50 * scale) return false;
        if(lit) {
            LightHandle(who, side, part, off, over, mine);
            if(!mine && !over && !circle) return false;
        }
        ImGui.SetNextWindowPos((mine || over ? io.MousePos : screen) - new Vector2(radius), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(radius * 2), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        bool held = false, hovered = false, changed = false;
        if(ImGui.Begin($"##elbow{of}{side}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse)) {
            ImGui.InvisibleButton("##handle", new Vector2(radius * 2));
            hovered = ImGui.IsItemHovered();
            if(ImGui.IsItemActivated()) { elbowDrag = (who, side, of); elbowAlong = along; elbowGrabbed = io.MousePos - (Screen(Vector3.Lerp(elbowW, wristW, along)) ?? screen); mine = true; }
            held = ImGui.IsItemActive() && mine;
            if(hovered || held) {
                signGizmoBusy = true;
                if(part == PosePart.Knee) PluginTip.Show("Knee", "The foot stays.", ("Swing", "LMB + drag"), ("Back to automatic", "Double-click"), ("Mirror other leg", "Ctrl"));
                else if(mirrors) PluginTip.Show("Elbow", "The hand stays.", ("Swing", "LMB + drag"), ("Back to automatic", "Double-click"), ("Mirror other elbow", "Ctrl"));
                else PluginTip.Show("Elbow", "The hand stays.", ("Swing", "LMB + drag"), ("Back to automatic", "Double-click"));
            }
            if(hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) { changed = swing != 0 || part == PosePart.Knee; now = 0; }
            else if(held && io.MouseDelta != Vector2.Zero) {
                var by = ElbowToward(shoulderW, Vector3.Lerp(elbowW, wristW, elbowAlong), wristW, io.MousePos - elbowGrabbed, Screen);
                // (0 is "by itself": swung right back to it, a hair off)
                now = ElbowDragged(arm, by * (side == 0 ? 1 : -1));
                if(now == 0 && by != 0) now = 1e-3f;
                changed = now != swing;
            }
        }
        ImGui.End();
        ImGui.PopStyleVar();
        if(mine && !held) elbowDrag = null;
        if(circle) {
            var draw = ImGui.GetForegroundDrawList();
            draw.AddCircleFilled(screen, radius, held ? 0x7040B0FFu : hovered ? 0x50FFFFFFu : 0x30FFFFFFu);
            draw.AddCircle(screen, radius, held || hovered ? 0xFF40B0FFu : 0xE0FFFFFFu, 0, 2.5f * scale);
        }
        return changed;
    }

    // ---- the band: the piece of whatever's worn there, or of the skin, round the elbow

    private const float ElbowBand = .3f, ForeBand = .6f;   // (from the elbow, of the way to the shoulder / the wrist)

    internal static bool ElbowBone(string bone, string side) => bone.EndsWith("_" + side, StringComparison.Ordinal) &&
        (bone.StartsWith("j_ude_", StringComparison.Ordinal) || bone.StartsWith("n_hhiji", StringComparison.Ordinal) || bone.StartsWith("iv_nitoukin", StringComparison.Ordinal));
    internal static bool ElbowBone(string bone) => ElbowBone(bone, "l") || ElbowBone(bone, "r");

    internal static GhostHandMesh? CollectGhostElbow(SkinCloud cloud, MdlReader.MeshData mesh, int side, Func<string, RaceDeformer.Affine>? reshape) {
        var s = SideName[side];
        if(!cloud.Rest.TryGetValue($"j_ude_a_{s}", out var shoulder) || !cloud.Rest.TryGetValue($"j_ude_b_{s}", out var elbow) || !cloud.Rest.TryGetValue($"j_te_{s}", out var wrist)) return null;
        Vector3 up = shoulder.At - elbow.At, down = wrist.At - elbow.At;
        float upper = up.Length(), fore = down.Length();
        if(upper < .02f || fore < .02f) return null;
        up /= upper;
        down /= fore;
        float band = ElbowBand * MathF.Min(upper, fore), below = ForeBand * fore;
        // (off the arm as far as this - a cape, a loose hem hung on its bones - isn't round the elbow)
        var most = .6f * upper;
        return CollectGhostPart(cloud, mesh, bone => ElbowBone(bone, s), reshape, 1.5f, at => {
            var off = at - elbow.At;
            float a = Vector3.Dot(off, up), b = Vector3.Dot(off, down);
            var along = MathF.Max(a, b);
            return (off - (a > b ? up : down) * along).Length() > most ? float.NaN : a > b ? -a / band : b / below;
        }, band: true);
    }

    // ---- told

    /// <summary>Each hand's angle, if there's any (",\"key\":[left,right]").</summary>
    internal static void SwingState(StringBuilder text, string key, float left, float right) {
        if(left == 0 && right == 0) return;
        text.Append(",\"").Append(key).Append("\":[").Append(left.ToString("0.###", CultureInfo.InvariantCulture)).Append(',').Append(right.ToString("0.###", CultureInfo.InvariantCulture)).Append(']');
    }

    internal static (float Left, float Right) ReceiveSwing(JsonElement d, string key) {
        if(!d.TryGetProperty(key, out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 2 || !a[0].NumSingle(out var left) || !a[1].NumSingle(out var right)) return default;
        return (SwingWrap(left), SwingWrap(right));
    }
}
