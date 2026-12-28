using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;

namespace GrabbySlappy;

/// <summary>What the phone's lists ask of picking the spot a face drools from.</summary>
internal sealed class DroolPicking {
    /// <summary>One's being picked.</summary>
    internal required Func<bool> On { get; init; }
    /// <summary>On their face, the tongue's or the lip's - someone's in your shot, or yours. Being picked already: given up.</summary>
    internal required Action<nint, bool, CrowdOne?> Pick { get; init; }
    internal required Action Drop { get; init; }
    /// <summary>The phone's bar is up: it goes on with its list shut.</summary>
    internal required Action Keep { get; init; }
}

internal sealed partial class Drool {
    private Vector3 DroolRestOf(nint actor, bool tongue) {
        if(crowdOf(actor) is { Face: not null } one) return one.DripsFrom(tongue);   // (one in your shot: their own)
        if(!whose.Mine(actor) && whose.StyleOf(actor) is { } remote)
            return tongue ? remote.Expression.FaceTongueRest : remote.Expression.FaceLipRest;
        return tongue ? mainConfig.FaceTongueRest : mainConfig.FaceLipRest;
    }

    private unsafe bool DroolAnchor(nint actor, bool extended, DroolPick? pick, out Vector3 at) {
        at = default;
        var pose = FacePose(actor, alternateJaw: true);
        if(pose == null || pose->Skeleton == null || !Root(actor, out var origin, out var turn, out var scale)) return false;
        var names = FaceBoneIndex(pose);
        // (the head as drawn - Customize+ may have moved it after we posed it: FaceWrite.DrawnShift)
        var shift = faces.HeadShift(actor);
        Vector3 World(Vector3 point) => origin + Vector3.Transform(Vector3.Transform(point, shift) * scale, turn);
        var tongue = pick?.Tongue ?? extended;
        var rest = DroolRestOf(actor, tongue);
        if(pick != null || ValidDroolRest(rest)) {
            RequestSkin(actor);
            if(Skin(actor) is { } cloud) {
                var surface = tongue ? cloud.Tongue : cloud.Lip;
                Vector3 Vertex(int i) => World(DroolVertex(actor, pose, names, surface.Points[i]));
                if(pick != null) {
                    var world = new Vector3[surface.Points.Count];
                    for(var i = 0; i < world.Length; i++) world[i] = Vertex(i);
                    pick.Frame = new DroolFrame(renderFrame, surface, world);
                    if(pick.Hover is { } hover && hover.Surface == surface) {
                        at = hover.Hit.Position(world);
                        return float.IsFinite(at.LengthSquared());
                    }
                }
                if(surface.Points.Count != 0 && ValidDroolRest(rest)) {
                    var hit = ResolveDroolHit(surface, rest);
                    at = Vertex(hit.A) * hit.Blend.X + Vertex(hit.B) * hit.Blend.Y + Vertex(hit.C) * hit.Blend.Z;
                    if(float.IsFinite(at.LengthSquared())) return true;
                }
            } else if(pick != null) pick.Frame = null;
        }

        // Automatic placement for unpicked faces and while the skin is loading.
        bool Point(string name, out Vector3 point) {
            point = default;
            if(!names.TryGetValue(name, out var i) || !PeekModel(pose, i, out var bone)) return false;
            point = ToVector(bone.Translation);
            return float.IsFinite(point.LengthSquared());
        }
        if(!Point("j_f_dlip_02_l", out var left) || !Point("j_f_dlip_02_r", out var right)) return false;
        var outer = Point("j_f_dmlip_02_l", out var l) ? l : left;
        var corner = Point("j_f_dslip_l", out var c) ? c : outer;
        var hasMiddle = Point("j_f_bero_02", out var middle);
        var hasTip = Point(TongueEnd, out var end) && hasMiddle && Vector3.DistanceSquared(end, middle) > 1e-8f;
        var forward = hasTip ? Vector3.Normalize(end - middle) : Vector3.UnitZ;
        var lip = Vector3.Lerp(Vector3.Lerp(left, outer, .42f), Vector3.Lerp(outer, corner, .48f), .44f) + .002f * forward;
        var tip = end + .8f * (end - middle);
        // (measured: its very end, on that bone as it's posed now - MeasuredBodies.cs. A spot picked, its skin still loading: as ever)
        if(tongue && hasTip && !ValidDroolRest(rest) && MeasuredAsk(actor)?.Rests?.Tongue is { } onEnd && PeekModel(pose, names[TongueEnd], out var last))
            tip = ToVector(last.Translation) + Vector3.Transform(onEnd * ToVector(last.Scale), new Quaternion(last.Rotation.X, last.Rotation.Y, last.Rotation.Z, last.Rotation.W));
        var reach = tongue && hasTip ? Math.Clamp(Vector3.Dot(tip - (left + right) * .5f - .002f * forward, forward) / .008f, 0f, 1f) : 0f;
        at = World(Vector3.Lerp(lip, tip, reach));
        return float.IsFinite(at.LengthSquared());
    }

    private sealed record DroolFrame(int Stamp, DroolSurface Surface, Vector3[] World);
    private sealed record DroolHover(DroolSurface Surface, DroolHit Hit);
    private sealed class DroolPick {
        public required nint Actor;
        public required bool Tongue;
        public bool Yours;   // (asked for where yours are shown, while an actor's are edited: on your own face)
        public bool Idle;   // (the idle face's drool - the Face window: a Lalafell's too)
        public bool OnPhone;   // (picked from the phone's faces - PhonePick.cs)
        public CrowdOne? One;  // (...someone else's in the shot)
        public volatile DroolFrame? Frame;
        public volatile DroolHover? Hover;
        public Vector3[] Screen = Array.Empty<Vector3>();
        public bool MouseWas = true;
        public DroolRun? Run;   // (the preview has its own, even while the live face goes away)
        public readonly FaceMood Preview = new() { In = true, Show = 1, Strength = 1, DroolWanted = true, BlinkAt = -10 };
    }
    private volatile DroolPick? droolPick;
    private int droolPickShown = -100;
    private DroolPick? posedDroolPick;

    internal bool Picking => droolPick != null;
    internal bool PickingOn(nint who) => droolPick?.Actor == who;
    internal bool PickingSpot(nint who, bool tongue) => droolPick is { } current && current.Tongue == tongue && current.Actor == who;
    internal void PickSpot(nint who, bool tongue, bool yours) => droolPick = new DroolPick { Actor = who, Tongue = tongue, Yours = yours };
    internal void StopPicking() => droolPick = null;
    internal void Shown() => droolPickShown = renderFrame;
    internal void PhonePickShown() { if(droolPick is { OnPhone: true }) Shown(); }

    internal void PickIdleDrool(nint who, bool tongue, bool yours) {
        droolPick = PickingOn(who) ? null : new DroolPick { Actor = who, Tongue = tongue, Yours = yours, Idle = true };
    }

    internal void PickPhoneDrool(nint who, bool tongue, CrowdOne? one) {
        droolPick = Picking || who == 0 ? null : new DroolPick { Actor = who, Tongue = tongue, Idle = true, One = one, OnPhone = true };
        Shown();
    }

    // Keep the temporary pose off the actor's live mood. Undo only bones that
    // still contain our last write, including when the game is paused in GPose.
    internal (nint Actor, FaceMood Preview, bool Tongue)? BeginDroolPickFrame() {
        var pick = droolPick;
        if(pick != null && (!mainConfig.Enabled || renderFrame - droolPickShown > 4 ||
           !Presence.Has(pick.Actor) || (!pick.Idle && LalaGuard(pick.Actor)))) pick = null;
        if(posedDroolPick is { } old && old != pick) faces.TakeOff(old.Actor);
        posedDroolPick = pick;
        if(pick != null) pick.Preview.FacePosed = false;
        return pick == null ? null : (pick.Actor, pick.Preview, pick.Tongue);
    }

    private DroolHover? PickDroolSurface(DroolPick pick, DroolFrame frame, Vector2 mouse) {
        if(!CameraPosition(out var camera)) return null;
        var world = frame.World;
        if(pick.Screen.Length != world.Length) pick.Screen = new Vector3[world.Length];
        var screen = pick.Screen;
        for(var i = 0; i < world.Length; i++)
            screen[i] = float.IsFinite(world[i].LengthSquared()) && GameGui.WorldToScreen(world[i], out var xy)
                ? new Vector3(xy, 0) : new Vector3(float.NaN);
        var hit = DroolUnderMouse(frame.Surface, world, screen, camera, CameraLookDirection(), new Vector3(mouse, 0), 5f * UiScale);
        return hit is { } h ? new DroolHover(frame.Surface, h) : null;
    }

    // Prefer the frontmost triangle. Allow a small snap at the silhouette and
    // on models where the reader could only recover individual vertices.
    private static DroolHit? DroolUnderMouse(DroolSurface surface, Vector3[] world, Vector3[] screen,
        Vector3 camera, Vector3 forward, Vector3 mouse, float radius) {
        DroolHit? hit = null;
        var nearest = float.MaxValue;
        foreach(var (a, b, c) in surface.Triangles) {
            if(!DroolWeights(mouse, screen[a], screen[b], screen[c], out var w)) continue;
            // Correct screen-space weights for perspective on angled surfaces.
            var depths = new Vector3(Vector3.Dot(world[a] - camera, forward), Vector3.Dot(world[b] - camera, forward),
                Vector3.Dot(world[c] - camera, forward));
            if(depths.X <= 0 || depths.Y <= 0 || depths.Z <= 0) continue;
            w /= depths;
            var sum = w.X + w.Y + w.Z;
            if(!(sum > 0) || !float.IsFinite(sum)) continue;
            var test = new DroolHit(a, b, c, w / sum);
            var depth = Vector3.DistanceSquared(camera, test.Position(world));
            if(depth < nearest) { nearest = depth; hit = test; }
        }
        if(hit != null) return hit;
        var best = radius * radius;
        for(var i = 0; i < screen.Length; i++) {
            var d = Vector3.DistanceSquared(screen[i], mouse);
            if(!(d <= best)) continue;
            var depth = Vector3.DistanceSquared(camera, world[i]);
            if(d == best && depth >= nearest) continue;
            best = d; nearest = depth;
            hit = new DroolHit(i, i, i, Vector3.UnitX);
        }
        return hit;
    }

    internal bool UpdateDroolPick() {
        if(droolPick is not { } pick) return false;
        var target = pick.Yours ? whose.Yours() : editingSettings();   // (yours - or the actor's being edited)
        var off = pick.One is { } theirs ? crowdOf(pick.Actor) != theirs || theirs.Face is not { Drool: true }
            : fluidPick.FluidPickWho(pick.Yours) != pick.Actor || (pick.Idle ? !mainConfig.IdleFaceDrool : !target.FacesOn || !target.FaceDrool);
        if(!mainConfig.Enabled || off || renderFrame - droolPickShown > 4 || !Presence.Has(pick.Actor) ||
           (!pick.Idle && LalaGuard(pick.Actor)) || KeyDown(VirtualKey.ESCAPE)) {
            droolPick = null;
            return true;
        }
        var down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        var clicked = down && !pick.MouseWas;
        pick.MouseWas = down;
        var draw = ImGui.GetForegroundDrawList();
        var mouse = ImGui.GetMousePos();
        var frame = pick.Frame;
        var part = pick.Tongue ? "tongue" : "lip";
        var hint = "Bring the face into view";
        DroolHover? hover = null;
        if(frame != null && renderFrame - frame.Stamp <= 3 &&
           Skin(pick.Actor) is { } cloud && (pick.Tongue ? cloud.Tongue : cloud.Lip) == frame.Surface) {
            hint = frame.World.Length == 0 ? $"No weighted {part} found" : $"Click the {part} to attach";
            if(!ImGui.GetIO().WantCaptureMouse || grabOverlayUp()) hover = PickDroolSurface(pick, frame, mouse);
        } else if(SkinBeingRead(pick.Actor)) hint = "Reading face mesh…";
        hint += "   Esc to cancel";
        draw.AddText(mouse + new Vector2(17, 15), 0xE0000000, hint);
        draw.AddText(mouse + new Vector2(16, 14), 0xFFFFFFFF, hint);
        pick.Hover = hover;
        if(hover == null || frame == null || !GameGui.WorldToScreen(hover.Hit.Position(frame.World), out var dot)) return true;
        draw.AddCircleFilled(dot, 3.5f * UiScale, 0xFFFFE040);
        draw.AddCircle(dot, 5f * UiScale, 0xEE000000, 16, 1.5f);
        if(clicked) {
            var rest = hover.Hit.Rest(hover.Surface);
            if(pick.One is { } one) {
                one.DripFrom(pick.Tongue, rest);
                droolPick = null;
                return true;
            }
            if(pick.Tongue) target.FaceTongueRest = rest;
            else target.FaceLipRest = rest;
            droolPick = null;
            saveSpot(pick.Actor, pick.Yours);
        }
        return true;
    }

    internal DroolPicking ForPhone() => new() {
        On = () => Picking,
        Pick = PickDroolSpot,
        Drop = StopPicking,
        Keep = PhonePickShown,
    };

    private void PickDroolSpot(nint who, bool tongue, CrowdOne? one) {
        PickPhoneDrool(who, tongue, one);
        if(Picking) ImGui.CloseCurrentPopup();   // (the list out of the way: the click's the face's)
    }
}
