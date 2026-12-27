using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// Your legs posed by hand, where you've stepped up to something (SurfaceBody.cs): a foot taken hold of as a sign's hand is, moved over the
// floor, lifted, turned; a knee swung round as an elbow is. Only there, and gone as you walk off. Pairs see them so.
public sealed partial class Plugin {
    /// <summary>A leg as it's been put: the foot off where it'd stand (the way they face; of a body that size, metres), turned out, toes down
    /// (degrees), the knee swung round (radians, outward).</summary>
    internal sealed record LegPose(Vector3 Foot, float Yaw = 0, float Pitch = 0, float Knee = 0) {
        internal static readonly LegPose None = new(Vector3.Zero);
        internal bool Any => Foot != Vector3.Zero || Yaw != 0 || Pitch != 0 || Knee != 0;
        internal LegPose Toward(LegPose to, float k) {
            var now = new LegPose(Vector3.Lerp(Foot, to.Foot, k), Yaw + (to.Yaw - Yaw) * k, Pitch + (to.Pitch - Pitch) * k, SwingBetween(Knee, to.Knee, k));
            return Vector3.DistanceSquared(now.Foot, to.Foot) < 1e-7f && MathF.Abs(now.Yaw - to.Yaw) + MathF.Abs(now.Pitch - to.Pitch) < .05f && MathF.Abs(SwingWrap(now.Knee - to.Knee)) < .001f ? to : now;
        }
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
        /// <summary>How much higher the ankle is, the foot tilted on the floor: on its toes, on its heel.</summary>
        internal float Rises => Pitch > 0 ? .13f * MathF.Sin(Pitch * MathF.PI / 180) : .05f * MathF.Sin(-Pitch * MathF.PI / 180);
        internal Quaternion Turns => Quaternion.CreateFromAxisAngle(Vector3.UnitY, Yaw * MathF.PI / 180) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, Pitch * MathF.PI / 180);
    }
    internal const float LegReach = .62f, LegLift = .85f;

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
        return ViewRay((mouse - view.Pos) / view.Size, camera, now, out way);
    }
    internal static bool FootLooksAway(Vector3 eye, Matrix4x4 through, Vector3 eyeNow, Matrix4x4 now) {
        static Vector3 Ahead(Matrix4x4 m) => SafeNormal(new Vector3(m.M14, m.M24, m.M34), Vector3.UnitZ);
        return Vector3.Distance(eye, eyeNow) > .6f || Vector3.Dot(Ahead(through), Ahead(now)) < .93f;
    }

    private LegPose LegWanted(nint who, int side) => RemoteFor(who) is { } pair ? pair.Standing.Legs?[side] ?? LegPose.None : legPoses[side];
    private bool FootDragged() => mouseOwner.Dragging == MouseOwner.Kind.Foot;
    private void LegsBack() { legPoses[0] = legPoses[1] = LegPose.None; mouseOwner.End(MouseOwner.Kind.Foot); }

    /// <summary>(The UI, with the other handles) your feet and knees, while you're stood at something.</summary>
    private unsafe void DrawLegHandles() {
        if(SelfActor() is not { } me || !(standing.On(me.Address) || standing.There(me.Address))) { if(legPoses[0].Any || legPoses[1].Any || FootDragged()) LegsBack(); return; }
        // (the grab key held, the mouse on a hand that lies there: lit, it can be taken hold of)
        if(LeanSide() < 0 && leanOnHand >= 0 && Environment.TickCount64 - leanOnHandAt < 120 && handleGhost.HandleReady(me.Address, leanOnHand, PosePart.Hand)) handleGhost.LightHandle(me.Address, leanOnHand, PosePart.Hand, 0, true, false);
        // (the grab key held: it's a grab that's meant)
        if(GameGui.GameUiHidden || !config.UseHands || LeanSide() >= 0 || grabbing.GrabPressed || keys.Down(config.Key) && !FootDragged() || standing.Faces(me.Address) is not var (turned, unit)) {
            mouseOwner.End(MouseOwner.Kind.Foot);
            return;
        }
        var pose = Pose(me.Address, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale)) return;
        var bones = HandBody(me.Address);
        var facing = Quaternion.Normalize(rootTurn * turned);
        var size = MathF.Max(rootScale.Y, .05f) * unit;
        for(var side = 0; side < 2; side++) LeanHandHandles(me.Address, side);
        for(var side = 0; side < 2; side++) {
            var s = SideName[side];
            if(!Joint("j_asi_a_", out var hip) || !Joint("j_asi_b_", out var knee) || !Joint("j_asi_d_", out var ankle)) continue;
            var toe = Joint("j_asi_e_", out var end) ? end : ankle + Vector3.Transform(new Vector3(0, -.07f, .13f) * size, facing);
            FootHandle(me.Address, side, hip, knee, ankle, toe, facing, size);
            var joints = new ArmJoints(Model(hip), Model(knee), Model(ankle), default, renderFrame, standing.LegOf(me.Address, side)!.Knee, null);
            var had = legPoses[side];
            if(FootDragged()) continue;
            if(grabbing.ElbowHandle("leg", me.Address, side, joints, had.Knee, true, out var swing, PosePart.Knee)) SetLeg(side, had = swing == 0 ? had with { Knee = 0, Pitch = 0 } : had with { Knee = swing });

            bool Joint(string name, out Vector3 at) { var ok = Read(pose, BoneIndex(bones, pose, name + s), out at, out _); at = rootAt + Vector3.Transform(at * rootScale, rootTurn); return ok; }
            Vector3 Model(Vector3 world) => Vector3.Transform(world - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
        }
    }

    /// <summary>A hand of yours on something, and its elbow: the hand slid along what it's on, the elbow swung about it.</summary>
    private void LeanHandHandles(nint who, int side) {
        if(!leans.TryGetValue((who, side), out var lean) || lean.Going || propHands.RpArmOf(who, side) is not { } arm || renderFrame - arm.Joints.Frame > 3 || FootDragged()) return;
        if(mouseOwner.Dragging == null && lean.Bar == 0) LeanHandHandle(who, side, lean, arm);
        if(LeanSide() >= 0) return;
        if(grabbing.ElbowHandle("lean", who, side, arm.Joints with { Swing = lean.Elbow != 0 ? lean.Elbow : lean.Swing, Room = null }, lean.Elbow, false, out var swing)) lean.Elbow = swing;
    }

    private void LeanHandHandle(nint who, int side, LeanHand lean, in RpArmView arm) {
        if(mouseOwner.BlocksGrab) return;
        var world = arm.WristWorld + arm.FingersWorld * (.5f * arm.HandLength * arm.WorldScale);
        if(!GameGui.WorldToScreen(world, out var at)) return;
        var io = ImGui.GetIO();
        var scale = UiScale;
        var radius = 20 * scale;
        var off = Vector2.Distance(io.MousePos, at) - radius;
        var lit = handleGhost.HandleReady(who, side, PosePart.Hand) && handleGhost.MouseOffHand(who, side, io.MousePos, out off);
        var circle = !lit || !handleGhost.HandleSeen(who, side, PosePart.Hand);
        var over = off <= 3 * scale;
        if(off > 50 * scale) return;
        if(lit) {
            handleGhost.LightHandle(who, side, PosePart.Hand, off, over, false);
            if(!over && !circle) return;
        }
        ImGui.SetNextWindowPos((lit && over ? io.MousePos : at) - new Vector2(radius), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(radius * 2), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var hovered = false;
        if(ImGui.Begin($"##leanhand{side}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse)) {
            ImGui.InvisibleButton("##handle", new Vector2(radius * 2), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
            hovered = ImGui.IsItemHovered();
            if(hovered) {
                mouseOwner.BlockGrab();
                PluginTip.Show("Hand", "It stays on what it's touching.", ("Slide", "LMB + drag"), ("Turn while sliding", "Wheel"), ("Take it off", "RMB"));
                if(ImGui.IsMouseClicked(ImGuiMouseButton.Right)) lean.Going = true;
                // (from here on by UpdateLeans, as with the grab key: as it lies, by as much as the mouse goes)
                else if(ImGui.IsMouseClicked(ImGuiMouseButton.Left) && mouseOwner.TryTake(new(MouseOwner.Kind.Lean, who, side))) LeanGlideFrom(lean.At);
            }
        }
        ImGui.End();
        ImGui.PopStyleVar();
        if(circle) {
            var draw = ImGui.GetForegroundDrawList();
            draw.AddCircleFilled(at, radius, hovered ? 0x50FFFFFFu : 0x30FFFFFFu);
            draw.AddCircle(at, radius, hovered ? 0xFF40B0FFu : 0xE0FFFFFFu, 0, 2.5f * scale);
        }
    }

    private void LeanGlideFrom(Vector3 at) {
        leanTries = -1;
        (leanAt, leanMouse, leanMoved, leanTurned) = (at, ImGui.GetMousePos(), 0, false);
        leanWish = null;
    }

    private void SetLeg(int side, LegPose to) {
        legPoses[side] = to = to.Within;
        if(ImGui.GetIO().KeyCtrl) legPoses[1 - side] = to.Mirrored;
    }

    private void FootHandle(nint who, int side, Vector3 hip, Vector3 knee, Vector3 ankle, Vector3 toe, Quaternion facing, float size) {
        var handle = new MouseOwner.Handle(MouseOwner.Kind.Foot, who, side);
        if(!mouseOwner.AllowsHover(handle)) return;
        var mine = mouseOwner.Owns(handle);
        Vector2? Screen(Vector3 world) => GameGui.WorldToScreen(world, out var at) || handleScreen.PhoneHandleProjection(world, out at, out _, out _) ? at : null;
        if(Screen(ankle) is not { } at) return;
        var io = ImGui.GetIO();
        var scale = UiScale;
        var radius = 17 * scale;
        // (a toe's length on from its joint, a hand's breadth up the shin)
        var off = Vector2.Distance(io.MousePos, at) - radius;
        var lit = handleGhost.HandleReady(who, side, PosePart.Foot) && handleScreen.ScreenWays(ankle, out var ways, out _);
        if(lit && Screen(toe + (toe - ankle) * .45f) is { } tip && Screen(Vector3.Lerp(ankle, knee, FootBand)) is { } shin && handleScreen.ScreenWays(ankle, out ways, out _))
            off = MathF.Min(DistanceToSegment(io.MousePos, at, tip), DistanceToSegment(io.MousePos, at, shin)) - ways.Length() * .055f * size;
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
            if(ImGui.IsItemActivated() && mouseOwner.TryTake(handle, right: !ImGui.IsMouseClicked(ImGuiMouseButton.Left))) mine = true;
            held = ImGui.IsItemActive() && mine;
            if(hovered || held) {
                mouseOwner.BlockGrab();
                PluginTip.Show("Foot", null, ("Move", "LMB + drag"), ("Lift", "Wheel"), ("Turn", "RMB + drag"), ("Back to automatic", "Double-click"), ("Mirror other leg", "Ctrl"));
                var had = legPoses[side];
                if(hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) SetLeg(side, had with { Foot = Vector3.Zero, Yaw = 0, Pitch = 0 });
                else if(held && mouseOwner.Right) {
                    // (flat on the floor, round itself only)
                    if(io.MouseDelta.X != 0) SetLeg(side, had with { Yaw = had.Yaw + io.MouseDelta.X * .45f });
                } else if(held && FootRay(handle, io.MousePos, out var camera, out var way, out var looked)) {
                    // (to where the mouse is on the floor, held by the bit of it that was taken: not so much on from where it's got to by now)
                    var shown = standing.LegOf(who, side) ?? had;
                    if(mouseOwner.TakeFirstMove(handle)) {
                        footStood = ankle - Vector3.Transform(shown.Foot + Vector3.UnitY * shown.Rises, facing) * size;
                        footOff = ankle - FootUnder(ankle.Y, ankle, camera, way);
                    } else if(looked) footOff = ankle - FootUnder(ankle.Y, ankle, camera, way);   // (from there on as it's seen now)
                    else if(io.MouseDelta != Vector2.Zero) SetLeg(side, had with { Foot = FootFor(footStood, footOff, footStood.Y + (had.Foot.Y + had.Rises) * size, camera, way, facing, size) with { Y = had.Foot.Y } });
                }
                if(io.MouseWheel != 0) {
                    had = legPoses[side];
                    SetLeg(side, had with { Foot = had.Foot + Vector3.UnitY * (io.MouseWheel * .025f) });
                    // (straight up: held from there on)
                    var up = legPoses[side];
                    if(held && mouseOwner.HasMoved(handle) && FootRay(handle, io.MousePos, out var eye, out var there, out _) && footStood + Vector3.Transform(up.Foot + Vector3.UnitY * up.Rises, facing) * size is var now) footOff = now - FootUnder(now.Y, now, eye, there);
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

    /// <summary>A foot for where the mouse is, as a leg's put (off where it'd stand, the way they face; of a body that size).</summary>
    internal static Vector3 FootFor(Vector3 stood, Vector3 off, float height, Vector3 camera, Vector3 way, Quaternion facing, float size) {
        var to = FootUnder(height, stood, camera, way) + off - stood;
        to.Y = 0;
        return Vector3.Transform(to, Quaternion.Inverse(facing)) / size;
    }

    // ---- what's lit: the foot, a band round the knee - of whatever's worn there, or the skin

    private const float FootBand = .22f, KneeBand = .26f;        // (up the shin from the ankle; each way from the knee)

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

    // ---- told ("hsl"): each leg that's been put, if any

    private string LegsState() {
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
