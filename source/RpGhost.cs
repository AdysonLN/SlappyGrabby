using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using SlappyProps;

namespace GrabbySlappy;

// A prop being put down: a ghost of it - the hand previews' own - where the mouse is, as it'll stand or lie there. On anything
// flat: a wall or a table's edge goes to what's under it. The wheel turns it, a click puts it down, a right-click doesn't.
internal sealed class PropGhost(Settings config, PropPack propPack, GhostPicture ghosts, Overlay overlay, SurfaceLook surfaceLook, LeanView leanView) {
    private readonly Dictionary<(string Type, bool Open), GhostKept.Shape> rpGhosts = new();
    private long rpGhostSince;

    internal void Drop() {
        rpGhostSince = 0;
        overlay.Hide(OverlayLayer.Prop);
        // (not while a hand's looking for something to take hold of: this comes by every frame with the window shut)
        if(Environment.TickCount64 - leanView.LastLook > 200) surfaceLook.Drop();
    }

    /// <summary>A prop's own shape as a ghost's - as it is shut and full, one bone to it.</summary>
    internal static unsafe GhostSkinMesh? RpGhostFrom(byte[] data, PropRig rig, float grow = .0008f, bool open = false) {
        int declarations = BitConverter.ToUInt16(data, 12), strings = 68 + 136 * declarations;
        var head = strings + 8 + BitConverter.ToInt32(data, strings + 4);
        var mesh = head + 56 + BitConverter.ToUInt16(data, head + 24) * 32 + 180;
        int vertices = BitConverter.ToInt32(data, 16), indices = BitConverter.ToInt32(data, 28);
        // (each mesh numbers its bones its own way: which they are is in its table)
        int U(int at) => BitConverter.ToUInt16(data, at);
        var tables = mesh + 36 * declarations + 16 * U(head + 8) + 4 * U(head + 10) + 4 * U(head + 12);
        var parts = new Part[16];
        rig.Sample(parts, 0, 1);
        if(rig.Kind == "book") parts = PropScene.BookParts(rig, open);   // (its model's made lying open)
        var many = rig.Kind is "drink" or "book";   // (its bones as they're numbered; the drink's own left as it's made)
        var points = new List<GhostSkinVertex>();
        var triangles = new List<int>();
        Vector3 least = new(float.MaxValue), most = new(float.MinValue);
        float F(int at) => BitConverter.ToSingle(data, at);
        for(var m = 0; m < declarations; m++, mesh += 36) {
            int count = BitConverter.ToUInt16(data, mesh), corners = BitConverter.ToInt32(data, mesh + 4), start = BitConverter.ToInt32(data, mesh + 16);
            int one = vertices + BitConverter.ToInt32(data, mesh + 20), two = vertices + BitConverter.ToInt32(data, mesh + 24);
            var from = points.Count;
            var table = tables + 4 * U(mesh + 14);
            table += 4 * U(table);
            for(var i = 0; i < count; i++) {
                var at = new Vector3(F(one + 28 * i), F(one + 28 * i + 4), F(one + 28 * i + 8));
                var sum = Vector3.Zero;
                for(var k = 0; k < 4; k++) {
                    int weight = data[one + 28 * i + 12 + k], bone = many ? U(table + 2 * data[one + 28 * i + 20 + k]) : data[one + 28 * i + 20 + k];
                    if(weight != 0) sum += (many ? bone < parts.Length && (bone != 14 || rig.Kind == "book") ? parts[bone] : Part.Identity : parts[bone switch { 14 => 0, 15 => 15, _ => Math.Min(bone + 1, 15) }]).Apply(at) * (weight / 255f);
                }
                sum += new Vector3(F(two + 28 * i), F(two + 28 * i + 4), F(two + 28 * i + 8)) * grow;
                var made = new GhostSkinVertex { RestA = sum, Opacity = 1 };
                made.WeightsA[0] = 1;
                points.Add(made);
                least = Vector3.Min(least, sum);
                most = Vector3.Max(most, sum);
            }
            // (a drink's skin goes up to the rim as it's made: left out, the glass is there)
            // (a pool table: its top alone - what's put about by the plugin lies in rows over it as it's made. A card table: the one it is of the two)
            var shows = rig.Kind == "cards" ? open ? CardTables.CardJackBone : CardTables.CardPokerBone : rig.Kind == "board" && open ? 2 : 1;
            bool Aside(int corner) => rig.Kind is "pool" or "cards" or "board" && U(table + 2 * data[one + 28 * BitConverter.ToUInt16(data, indices + 2 * (start + corner)) + 20]) != shows;
            for(var i = 0; i + 2 < corners; i += 3) if(!Aside(i)) for(var k = 0; k < 3; k++) triangles.Add(from + BitConverter.ToUInt16(data, indices + 2 * (start + i + k)));
        }
        if(triangles.Count == 0 || !float.IsFinite(least.LengthSquared() + most.LengthSquared())) return null;
        return new GhostSkinMesh { Bones = new[] { (0, "prop", Matrix4x4.Identity) }, BonesKnown = new[] { 1 },
            Vertices = points.ToArray(), Indices = triangles.ToArray() };
    }

    private GhostKept.Shape? RpGhostOf(string type, bool open = false) {
        var key = (type, open);
        if(!rpGhosts.TryGetValue(key, out var shape)) {
            if(propPack.Rigs is not { } rigs || !rigs.TryGetValue(type, out var rig)) return null;
            var file = Path.Combine(propPack.Folder, "assets", type, $"m8146b0001_{type}.mdl");
            var bookOpen = open;   // (capture only locals from here, so a kept shape needs no closure)
            rpGhosts[key] = shape = new GhostKept.Shape("prop's ghost", _ => RpGhostFrom(File.ReadAllBytes(file), rig, open: bookOpen));
        }
        return shape;
    }

    /// <summary>The ghost where the prop would be. False: it can't be drawn (yet) - a ring, then.</summary>
    internal bool Show(Prop p, Pose at, bool can) {
        var now = Environment.TickCount64;
        if(!(config.ShowPosePreview || config.ShowHandPreview) || !ghosts.GhostHostReady(now, PictureFor.Preview) || RpGhostOf(p.Type, p.Rig.Kind == "book" && p.Pose == 2 || p.Rig.Kind == "cards" && p.Pose == 1 && p.Type == "rp_cardtable" || p.Rig.Kind == "board" && p.Pose > 0) is not { } shape) return false;
        var bone = Matrix4x4.CreateTranslation(-p.Rig.Anchor + (p.Rig.Kind == "pool" && p.Pose == 1 ? new Vector3(0, 0, (float)(PoolTable.Thick - PoolTable.Bed)) : default)) * Matrix4x4.CreateScale(p.Size) * Matrix4x4.CreateFromQuaternion(at.Turn);
        if(shape.OnBone(bone) is not { } skin) return false;
        if(rpGhostSince == 0) rpGhostSince = now;
        var colour = can ? config.HandPreviewColor : new Vector3(1, .32f, .28f);
        ghosts.ShowGhost(OverlayLayer.Prop, new NativeGhostGeometry(-1, skin), at.At, new Vector4(colour, .62f), now, atOnce: true);
        return now - overlay.LastDraw < 300 || now - rpGhostSince < 300;
    }

    /// <summary>Under the mouse: a flat spot - the one there, or what's straight under it.</summary>
    internal static unsafe bool RpSpotUnder(Vector2 mouse, out Vector3 spot) {
        spot = default;
        if(!GameGui.ScreenToWorld(mouse, out var seen, 30f) || !CameraPosition(out var camera)) return false;
        spot = seen;
        var way = seen - camera;
        if(way.LengthSquared() < 1e-4f) return false;
        way = Vector3.Normalize(way);
        var overTable = CardTables.CardFlat(camera, way, 40f, out var onTable);
        if(BGCollisionModule.RaycastMaterialFilter(camera, way, out var hit, 40f)) {
            if(overTable && Vector3.Distance(camera, onTable) < Vector3.Distance(camera, hit.Point)) { spot = onTable; return true; }
            var normal = RpNormal(hit, way);
            spot = hit.Point;
            if(normal.Y > .93f) return true;
            // (a wall, a slope's side, an edge: down from just before it)
            var from = spot + SafeNormal(new Vector3(normal.X, 0, normal.Z), -way) * .07f + Vector3.UnitY * .05f;
            if(BGCollisionModule.RaycastMaterialFilter(from, -Vector3.UnitY, out var under, 6f)) { spot = under.Point; return RpNormal(under, -Vector3.UnitY).Y > .80f; }
            return normal.Y > .80f;
        }
        return true;
    }

    internal static Vector3 RpNormal(in RaycastHit hit, Vector3 way) {
        Vector3 a = hit.V1, b = hit.V2, c = hit.V3;
        var n = SafeNormal(Vector3.Cross(b - a, c - a), Vector3.UnitY);
        return Vector3.Dot(n, way) > 0 ? -n : n;
    }
}

/// <summary>Handles world-space mouse picking, placement previews, sliding, and context interactions for placed RP props.</summary>
internal sealed partial class PropHandles {
    /// <summary>The mouse while something's being put down: on the world and not on a window, its clicks kept from the game.</summary>
    internal static (bool Over, bool Click, bool Cancel, float Wheel) RpPlaceMouse() {
        // (asked of the windows, not WantCaptureMouse: that's what's set here)
        if(ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow | ImGuiHoveredFlags.AllowWhenBlockedByPopup | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)) return default;
        ImGui.SetNextFrameWantCaptureMouse(true);
        return (true, ImGui.IsMouseClicked(ImGuiMouseButton.Left), ImGui.IsMouseClicked(ImGuiMouseButton.Right), ImGui.GetIO().MouseWheel);
    }

    private void RpPlaceClick(nint me) {
        if(props.Scene is not { } scene || placedProps.PuttingDown(scene) is not { } p || p.Placed || p.Owner != me) { placedProps.StopPlacing(); propGhost.Drop(); return; }
        var io = ImGui.GetIO();
        var mouse = RpPlaceMouse();
        if(mouse.Cancel || ImGui.IsKeyPressed(ImGuiKey.Escape)) { placedProps.StopPlacing(); propDoings.Say(string.Empty); propGhost.Drop(); return; }
        if(!mouse.Over) { propGhost.Drop(); return; }
        if(io.KeyShift && throwing.RpThrowAim(me, p, mouse.Click)) return;   // (thrown there instead: RpTumble.cs)
        var rpPlaceYaw = placedProps.TurnBy(mouse.Wheel * 15 * MathF.PI / 180);
        mouseOwner.BlockGrab();
        if(!Root(me, out var rootAt, out _, out _)) return;
        var flat = surfaceLook.SpotFor(tipsyScreen.Mouse(io.MousePos), rootAt, p, false, out var spot, out var why);
        var near = Vector3.Distance(spot, rootAt) < PropScene.PutReach - .6f;
        // (its front to you, to begin with)
        var toMe = rootAt - spot;
        var yaw = MathF.Atan2(toMe.X, toMe.Z) + PropScene.LaidBy(p) + rpPlaceYaw;
        var can = flat && near && !p.Busy;
        if(near) propFaces.Heads.LookAt(me, spot, .25f);
        if(!propGhost.Show(p, PropScene.Resting(p.Rig, p.Size, spot, PropScene.PutWay(p, yaw)), can)) {
            var draw = ImGui.GetForegroundDrawList();
            Vector2? was = null;
            for(var i = 0; i <= 24; i++) {
                var a = i * MathF.Tau / 24;
                if(!GameGui.WorldToScreen(spot + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * .06f, out var on)) { was = null; continue; }
                if(was is { } from) draw.AddLine(from, on, can ? 0xFF80FF80u : 0xFF6060FFu, 2.5f * UiScale);
                was = on;
            }
        }
        if(!mouse.Click) return;
        if(!near) propDoings.Say("Too far away. Step closer.");
        else if(!flat) propDoings.Say(why);
        else if(!scene.Place(me, p.Id, spot, yaw)) propDoings.Say(scene.Reason);
        else { propDoings.Say(string.Empty); placedProps.StopPlacing(); propGhost.Drop(); }
    }
}
