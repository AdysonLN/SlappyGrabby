using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

/// <summary>A leg as it's been put: the foot off where it'd stand (the way they face; of a body that size, metres), turned out, toes down
/// (degrees), the knee swung round (radians, outward).</summary>
internal sealed record LegPose(Vector3 Foot, float Yaw = 0, float Pitch = 0, float Knee = 0) {
    private const float LegReach = .62f, LegLift = .85f;
    internal static readonly LegPose None = new(Vector3.Zero);
    internal bool Any => Foot != Vector3.Zero || Yaw != 0 || Pitch != 0 || Knee != 0;
    /// <summary>The same for the other leg.</summary>
    internal LegPose Mirrored => this with { Foot = Foot with { X = -Foot.X }, Yaw = -Yaw };
    /// <summary>As far as a leg goes. (Never under the floor: toes down, the heel's up.)</summary>
    internal LegPose Within {
        get {
            var flat = new Vector2(Foot.X, Foot.Z);
            if(flat.Length() > LegReach) flat *= LegReach / flat.Length();
            return new(new(flat.X, Math.Clamp(Foot.Y, 0, LegLift), flat.Y), Math.Clamp(Yaw, -100, 100), Math.Clamp(Pitch, -40, 70), SwingWrap(Knee));
        }
    }
}

// Your legs posed by hand, where you've stepped up to something (SurfaceBody.cs): a foot taken hold of as a sign's hand is, moved over the
// floor, lifted, turned; a knee swung round as an elbow is. Only there, and gone as you walk off. Pairs see them so.
internal sealed class LegHandles(MouseOwner mouseOwner, HandleScreen handleScreen, HandleGhost handleGhost, Grabbing grabbing,
    Func<nint, RemotePlayer?> RemoteFor, Func<float> uiScale, Action<string, string?, (string Label, string Key)[]> showTip) {
    private readonly LegPose[] legPoses = { LegPose.None, LegPose.None };   // (yours, as put)
    private Vector3 footStood, footOff;                          // (held: where it'd stand if it weren't put anywhere; how far off the mouse it was taken hold of)
    private (Vector3 Eye, Matrix4x4 Through) footView;           // (held: the camera as it was then)

    /// <summary>The mouse's way through the camera as it was when the foot was taken hold of. A camera that goes with your head goes with the foot,
    /// the hips over it: the place under the mouse went off with that, the foot after it, and round and round. moved: turned well away since, on purpose.</summary>
    private bool FootRay(MouseOwner.Handle handle, Vector2 mouse, out Vector3 camera, out Vector3 way, out bool moved) {
        (way, moved) = (default, false);
        if(!CameraPosition(out camera) || RpViewNow() is not { } now) return false;
        if(mouseOwner.HasMoved(handle)) { moved = FootLooksAway(footView.Eye, footView.Through, camera, now); if(!moved) (camera, now) = footView; }
        footView = (camera, now);
        var view = ImGui.GetMainViewport();
        return LeanSpots.ViewRay((mouse - view.Pos) / view.Size, camera, now, out way);
    }
    internal static bool FootLooksAway(Vector3 eye, Matrix4x4 through, Vector3 eyeNow, Matrix4x4 now) {
        static Vector3 Ahead(Matrix4x4 m) => SafeNormal(new Vector3(m.M14, m.M24, m.M34), Vector3.UnitZ);
        return Vector3.Distance(eye, eyeNow) > .6f || Vector3.Dot(Ahead(through), Ahead(now)) < .93f;
    }

    internal LegPose LegWanted(nint who, int side) => RemoteFor(who) is { } pair ? pair.Standing.Legs?[side] ?? LegPose.None : legPoses[side];
    internal bool FootDragged() => mouseOwner.Dragging == MouseOwner.Kind.Foot;
    internal void ResetPoses() => legPoses[0] = legPoses[1] = LegPose.None;
    internal void EndDrag() => mouseOwner.End(MouseOwner.Kind.Foot);
    internal void LegsBack() {
        if(legPoses[0].Any || legPoses[1].Any || FootDragged()) { ResetPoses(); EndDrag(); }
    }

    internal void Draw(nint who, int side, in StandingBody.LegHandlePose leg) {
        FootHandle(who, side, leg);
        if(FootDragged()) return;
        var had = legPoses[side];
        if(grabbing.ElbowHandle("leg", who, side, leg.Joints, had.Knee, true, out var swing, PosePart.Knee)) SetLeg(side, swing == 0 ? had with { Knee = 0, Pitch = 0 } : had with { Knee = swing });
    }

    private void SetLeg(int side, LegPose to) {
        legPoses[side] = to = to.Within;
        if(ImGui.GetIO().KeyCtrl) legPoses[1 - side] = to.Mirrored;
    }

    private void FootHandle(nint who, int side, in StandingBody.LegHandlePose leg) {
        var handle = new MouseOwner.Handle(MouseOwner.Kind.Foot, who, side);
        if(!mouseOwner.AllowsHover(handle)) return;
        var mine = mouseOwner.Owns(handle);
        var (ankle, toe) = (leg.Ankle, leg.Toe);
        Vector2? Screen(Vector3 world) => GameGui.WorldToScreen(world, out var at) || handleScreen.PhoneHandleProjection(world, out at, out _, out _) ? at : null;
        if(Screen(ankle) is not { } at) return;
        var io = ImGui.GetIO();
        var scale = uiScale();
        var radius = 17 * scale;
        // (a toe's length on from its joint, a hand's breadth up the shin)
        var off = Vector2.Distance(io.MousePos, at) - radius;
        var lit = handleGhost.HandleReady(who, side, PosePart.Foot) && handleScreen.ScreenWays(ankle, out var ways, out _);
        if(lit && Screen(toe + (toe - ankle) * .45f) is { } tip && Screen(Vector3.Lerp(ankle, leg.Knee, FootBand)) is { } shin && handleScreen.ScreenWays(ankle, out ways, out _))
            off = MathF.Min(DistanceToSegment(io.MousePos, at, tip), DistanceToSegment(io.MousePos, at, shin)) - ways.Length() * .055f * leg.Size;
        var circle = !lit || !handleGhost.HandleSeen(who, side, PosePart.Foot);
        var over = off <= 0;
        if(!mine && off > 50 * scale) return;
        if(lit) {
            handleGhost.LightHandle(who, side, PosePart.Foot, off, over, mine);
            if(!mine && !over && !circle) return;
        }
        ImGui.SetNextWindowPos((lit && (mine || over) ? io.MousePos : at) - new Vector2(radius), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(radius * 2), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        bool held = false, hovered = false;
        if(ImGui.Begin($"##foot{side}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse)) {
            ImGui.InvisibleButton("##handle", new Vector2(radius * 2), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
            hovered = ImGui.IsItemHovered();
            if(ImGui.IsItemActivated() && mouseOwner.TryTake(handle, ImGui.IsMouseDown(ImGuiMouseButton.Right))) mine = true;
            held = ImGui.IsItemActive() && mine;
            if(hovered || held) {
                mouseOwner.BlockGrab();
                showTip("Foot", null, [("Move", "LMB + drag"), ("Lift", "Wheel"), ("Turn", "RMB + drag"), ("Back to automatic", "Double-click"), ("Mirror other leg", "Ctrl")]);
                var had = legPoses[side];
                if(hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) SetLeg(side, had with { Foot = Vector3.Zero, Yaw = 0, Pitch = 0 });
                else if(held && mouseOwner.Right) {
                    // (flat on the floor, round itself only)
                    if(io.MouseDelta.X != 0) SetLeg(side, had with { Yaw = had.Yaw + io.MouseDelta.X * .45f });
                } else if(held && FootRay(handle, io.MousePos, out var camera, out var way, out var looked)) {
                    var first = mouseOwner.TakeFirstMove(handle);
                    if(first || looked) FootFrom(leg, camera, way, first);
                    else if(io.MouseDelta != Vector2.Zero) SetLeg(side, had with { Foot = FootFor(leg, had, camera, way) });
                }
                if(io.MouseWheel != 0) {
                    had = legPoses[side];
                    SetLeg(side, had with { Foot = had.Foot + Vector3.UnitY * (io.MouseWheel * .025f) });
                    // (straight up: held from there on)
                    var up = legPoses[side];
                    if(held && mouseOwner.HasMoved(handle) && FootRay(handle, io.MousePos, out var eye, out var there, out _) && footStood + Vector3.Transform(up.Foot + Vector3.UnitY * StandingBody.FootRise(up.Pitch), leg.Facing) * leg.Size is var now) footOff = now - FootUnder(now.Y, now, eye, there);
                }
            }
        }
        ImGui.End();
        ImGui.PopStyleVar();
        if(mine && !held) mouseOwner.End(handle);
        if(circle) {
            var draw = ImGui.GetForegroundDrawList();
            draw.AddCircleFilled(at, radius, held ? 0x7040B0FFu : hovered ? 0x50FFFFFFu : 0x30FFFFFFu);
            draw.AddCircle(at, radius, held || hovered ? 0xFF40B0FFu : 0xE0FFFFFFu, 0, 2.5f * scale);
        }
    }

    /// <summary>The place under the mouse, that high up. Looked at along the floor, or over the horizon: that way, a long way off.</summary>
    internal static Vector3 FootUnder(float height, Vector3 near, Vector3 camera, Vector3 way) {
        var most = Vector3.Distance(near, camera) + 1.5f;
        if(way.Y * (height - camera.Y) > 0 && (height - camera.Y) / way.Y is var far && far < most) return camera + way * far;
        var level = new Vector3(way.X, 0, way.Z);
        level = level.LengthSquared() < 1e-6f ? Vector3.Zero : Vector3.Normalize(level);
        return new Vector3(camera.X, height, camera.Z) + level * MathF.Sqrt(MathF.Max(0, most * most - (height - camera.Y) * (height - camera.Y)));
    }

    // The ankle can fall short of the mouse. Keep the step it started from, even when the camera turns.
    private void FootFrom(in StandingBody.LegHandlePose leg, Vector3 camera, Vector3 way, bool first) {
        if(first) footStood = leg.Stood;
        footOff = leg.Ankle - FootUnder(leg.Ankle.Y, leg.Ankle, camera, way);
    }

    /// <summary>A foot for where the mouse is, as a leg's put (off where it'd stand, the way they face; of a body that size).</summary>
    private Vector3 FootFor(in StandingBody.LegHandlePose leg, LegPose had, Vector3 camera, Vector3 way) {
        var height = footStood.Y + (had.Foot.Y + StandingBody.FootRise(had.Pitch)) * leg.Size;
        var to = FootUnder(height, footStood, camera, way) + footOff - footStood;
        to.Y = 0;
        var foot = Vector3.Transform(to, Quaternion.Inverse(leg.Facing)) / leg.Size;
        return foot with { Y = had.Foot.Y };
    }

    // ---- told ("hsl"): each leg that's been put, if any

    internal string LegsState() {
        if(!legPoses[0].Any && !legPoses[1].Any) return string.Empty;
        var text = new StringBuilder(",\"hsl\":[");
        for(var side = 0; side < 2; side++) {
            var leg = legPoses[side];
            if(side > 0) text.Append(',');
            text.Append(CultureInfo.InvariantCulture, $"[{leg.Foot.X:0.###},{leg.Foot.Y:0.###},{leg.Foot.Z:0.###},{leg.Yaw:0},{leg.Pitch:0},{leg.Knee:0.##}]");
        }
        return text.Append(']').ToString();
    }
    internal static LegPose[]? ReadLegs(JsonElement d) {
        if(!d.TryGetProperty("hsl", out var said) || said.ValueKind != JsonValueKind.Array || said.GetArrayLength() != 2) return null;
        var legs = new LegPose[2];
        for(var side = 0; side < 2; side++) {
            if(said[side].ValueKind != JsonValueKind.Array || said[side].GetArrayLength() < 6) return null;
            var v = new float[6];
            for(var i = 0; i < 6; i++) if(!said[side][i].NumSingle(out v[i]) || !float.IsFinite(v[i])) return null;
            legs[side] = new LegPose(new(v[0], v[1], v[2]), v[3], v[4], v[5]).Within;
        }
        return legs;
    }
}

internal static partial class GhostSkins {
    // ---- what's lit: the foot, a band round the knee - of whatever's worn there, or the skin

    internal const float FootBand = .22f, KneeBand = .26f;        // (up the shin from the ankle; each way from the knee)

    internal static bool LegBone(string bone, string side) => bone.EndsWith("_" + side, StringComparison.Ordinal) &&
        (bone.StartsWith("j_asi_", StringComparison.Ordinal) || bone.StartsWith("n_hizasoubi", StringComparison.Ordinal) || bone.StartsWith("iv_asi", StringComparison.Ordinal));
    internal static bool LegBone(string bone) => LegBone(bone, "l") || LegBone(bone, "r");

    internal static GhostHandMesh? CollectGhostLeg(SkinCloud cloud, MdlReader.MeshData mesh, int side, bool foot, Func<string, RaceDeformer.Affine>? reshape) {
        var s = SideName[side];
        if(!cloud.Rest.TryGetValue($"j_asi_a_{s}", out var hip) || !cloud.Rest.TryGetValue($"j_asi_b_{s}", out var knee) || !cloud.Rest.TryGetValue($"j_asi_d_{s}", out var ankle)) return null;
        Vector3 thigh = hip.At - knee.At, shin = knee.At - ankle.At;
        float upper = thigh.Length(), lower = shin.Length();
        if(upper < .02f || lower < .02f) return null;
        thigh /= upper;
        shin /= lower;
        if(foot) {
            var up = FootBand * lower;
            return CollectGhostPart(cloud, mesh, bone => LegBone(bone, s), reshape, 1.5f, at => {
                var off = at - ankle.At;
                var along = Vector3.Dot(off, shin);
                // (below the ankle all of it; a skirt's hem, a coat hung by the shin isn't)
                return off.Length() > .75f * lower || along > 0 && (off - shin * along).Length() > .4f * lower ? float.NaN : MathF.Max(along, 0) / up;
            }, band: true);
        }
        var band = KneeBand * MathF.Min(upper, lower);
        return CollectGhostPart(cloud, mesh, bone => LegBone(bone, s), reshape, 1.5f, at => {
            var off = at - knee.At;
            float a = Vector3.Dot(off, thigh), b = -Vector3.Dot(off, shin);
            var along = MathF.Max(a, b);
            return (off - (a > b ? thigh : -shin) * along).Length() > .4f * upper ? float.NaN : (a > b ? -a : b) / band;
        }, band: true);
    }
}
