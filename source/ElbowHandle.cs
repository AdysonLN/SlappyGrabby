using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// A sign's or a toy's elbow taken hold of: a band round it lit up as the hand is (HandleGhost.cs), dragged round the line from
// the shoulder to the hand - the hand stays. Kept as an angle on top of where the elbow goes by itself, so it still follows the
// hand moved after. Pairs are told the angle; an older plugin, about where that has the elbow.
internal sealed partial class Arms {
    /// <summary>What an older plugin's told: a pull strong enough to have the elbow about there (it only knows pulls) - in steps,
    /// not another word of it for every sway of the arm.</summary>
    internal static Vector3 ElbowPull(Vector3 way) {
        var steps = new Vector3(MathF.Round(way.X * 8), MathF.Round(way.Y * 8), MathF.Round(way.Z * 8));
        return SafeNormal(steps, -Vector3.UnitY) * 2.9f;
    }
}

internal sealed partial class Grabbing {
    internal delegate void ShowTip(string title, string detail, params (string Label, string Key)[] actions);

    private readonly ElbowPulls elbowPulls = new();

    /// <summary>Where the camera is in somebody's own axes.</summary>
    private static Vector3? EyeIn(Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale) =>
        CameraPosition(out var eye) ? Vector3.Transform(eye - rootAt, Quaternion.Inverse(rootTurn)) / rootScale : null;

    /// <summary>The angle an elbow's dragged to now, seen by the game's camera - the phone's lens too, while the picture's that. It isn't there: as it was.</summary>
    private static float ElbowPulled(ElbowPulls pulls, in ArmJoints arm, float swing, Vector2 mouse, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, float scale, float dt) {
        if(!ScreenProjection.TryGet(out var view)) return swing;
        var toClip = Matrix4x4.CreateScale(rootScale) * Matrix4x4.CreateFromQuaternion(rootTurn) * Matrix4x4.CreateTranslation(rootAt) * view.Matrix;
        return pulls.Pulled(arm, mouse - view.Origin, (toClip, view.HalfSize * 2), EyeIn(rootAt, rootTurn, rootScale), scale, dt);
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
        var ready = handleGhost.HandleReady(who, side, part);
        // (a knee: by its band, each way the same, or its circle)
        var arms = part == PosePart.Elbow;
        if(!arms && !ready) return true;
        if(!handleScreen.ScreenWays(elbow, out var ways, out _) ||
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
    internal bool ElbowHandle(string of, nint who, int side, in ArmJoints arm, float swing, bool mirrors, out float now, PosePart part = PosePart.Elbow) {
        now = swing;
        var handle = new MouseOwner.Handle(MouseOwner.Kind.Elbow, who, side, of);
        var mine = mouseOwner.Owns(handle);
        if(renderFrame - arm.Frame > 3 || !mouseOwner.AllowsHover(handle)) return false;
        if(!Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        Vector3 World(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
        Vector2? Screen(Vector3 world) => GameGui.WorldToScreen(world, out var at) || handleScreen.PhoneHandleProjection(world, out at, out _, out _) ? at : null;
        Vector3 shoulderW = World(arm.Shoulder), elbowW = World(arm.Elbow), wristW = World(arm.Wrist);
        var io = ImGui.GetIO();
        var scale = uiScale();
        var radius = 17 * scale;
        if(!MouseOffElbow(who, side, shoulderW, elbowW, wristW, io.MousePos, radius, Screen, out var screen, out var off, out var lit, out var along, part)) return false;
        var circle = !lit || !handleGhost.HandleSeen(who, side, part);
        var over = off <= 0;
        if(!mine && off > 50 * scale) return false;
        if(lit) {
            handleGhost.LightHandle(who, side, part, off, over, mine);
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
            if(ImGui.IsItemActivated() && mouseOwner.TryTake(handle)) {
                elbowPulls.Take(arm, side, along, io.MousePos - (Screen(Vector3.Lerp(elbowW, wristW, along)) ?? screen));
                mine = true;
            }
            held = ImGui.IsItemActive() && mine;
            if(hovered || held) {
                mouseOwner.BlockGrab();
                if(part == PosePart.Knee) showTip("Knee", "The foot stays.", ("Swing", "LMB + drag"), ("Reset to automatic", "Double-click"), ("Mirror other leg", "Ctrl"));
                else if(mirrors) showTip("Elbow", "Keeps the hand in place.", ("Swing", "LMB + drag"), ("Reset to automatic", "Double-click"), ("Mirror other elbow", "Ctrl"));
                else showTip("Elbow", "Keeps the hand in place.", ("Swing", "LMB + drag"), ("Reset to automatic", "Double-click"));
            }
            if(hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) { changed = swing != 0 || part == PosePart.Knee; now = 0; }
            else if(held && elbowPulls.Goes(io.MouseDelta != Vector2.Zero)) {
                now = ElbowPulled(elbowPulls, arm, swing, io.MousePos, rootAt, rootTurn, rootScale, scale, io.DeltaTime);
                // (0 is "by itself": swung right back to it, a hair off)
                if(now == 0 && swing != 0) now = 1e-3f;
                changed = now != swing;
            }
        }
        ImGui.End();
        ImGui.PopStyleVar();
        if(mine && !held) mouseOwner.End(handle);
        if(circle) {
            var draw = ImGui.GetForegroundDrawList();
            draw.AddCircleFilled(screen, radius, held ? 0x7040B0FFu : hovered ? 0x50FFFFFFu : 0x30FFFFFFu);
            draw.AddCircle(screen, radius, held || hovered ? 0xFF40B0FFu : 0xE0FFFFFFu, 0, 2.5f * scale);
        }
        return changed;
    }
}

/// <summary>Extracts hand, elbow, leg, and handle meshes from character skins and prepares GPU ghost skinning data.</summary>
internal static partial class GhostSkins {
    // ---- the band: the piece of whatever's worn there, or of the skin, round the elbow

    internal const float ElbowBand = .3f, ForeBand = .6f;   // (from the elbow, of the way to the shoulder / the wrist)

    internal static bool ElbowBone(string bone, string side) => bone.EndsWith("_" + side, StringComparison.Ordinal) &&
        (bone.StartsWith("j_ude_", StringComparison.Ordinal) || bone.StartsWith("n_hhiji", StringComparison.Ordinal) || bone.StartsWith("iv_nitoukin", StringComparison.Ordinal));
    internal static bool ElbowBone(string bone) => ElbowBone(bone, "l") || ElbowBone(bone, "r");

    internal static GhostHandMesh? CollectGhostElbow(SkinCloud cloud, SkinMesh mesh, int side, bool reshape) {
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
}

internal sealed partial class Arms {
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
