using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;

namespace GrabbySlappy;

// Where the fluids come out, clicked on your own skin (the DPS dev window's Pick): squirting - a spot at the pussy; milk -
// a spot on one breast (the other mirrored). Kept as the skin point's rest-pose place, so it stays on that bit of skin
// however the body moves. Not set: the pussy's hole (Configure Holes) / the breasts' tips.
internal sealed class FluidPick(SkinNow skinNow, ActorSettings whose, Action save, FluidPick.Points skinPoints) {
    internal delegate bool Points(nint actor, SkinCloud cloud, List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> output,
        ZoneKind? only = null, ZoneKind? also = null, List<SkinVertex>? which = null, Func<SkinVertex, bool>? keep = null);

    /// <summary>The actor whose own settings are edited, 0 none.</summary>
    internal nint Edited => whose.EditingAnActor ? whose.EditedActor : 0;
    private int fluidPicking;   // (0 not, 1 squirting, 2 milk)
    internal int Picking => fluidPicking;
    private bool fluidPickYours;   // (asked for from the general settings, which show yours while an actor's are edited)

    /// <summary>These are yours, shown while an actor's own are edited: their spots are on your own body.</summary>
    internal bool FluidYours(Settings shown) => ReferenceEquals(shown, whose.Yours()) && !ReferenceEquals(whose.Editing, whose.Yours());

    internal void PickFluid(int kind, Settings shown) {
        fluidPickYours = FluidYours(shown);
        fluidPicking = fluidPicking == kind ? 0 : kind;
    }
    private bool fluidPickMouseWas = true;
    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> fluidScratch = new();
    private readonly List<SkinVertex> fluidWhich = new();
    private readonly Dictionary<(nint Actor, Vector3 Spot), (SkinCloud Cloud, int Vertex)> fluidVertexCache = ByAddress.Map<(nint Actor, Vector3 Spot), (SkinCloud Cloud, int Vertex)>(k => k.Actor);

    /// <summary>The skin point nearest a kept spot (its rest place) - cached.</summary>
    private int FluidVertex(nint actor, Vector3 rest, out SkinCloud cloud) {
        cloud = null!;
        RequestSkin(actor);
        if(Skin(actor) is not { } c) return -1;
        cloud = c;
        if(fluidVertexCache.TryGetValue((actor, rest), out var known) && known.Cloud == c) return known.Vertex;
        var best = float.MaxValue;
        var found = -1;
        foreach(var v in c.Vertices) {
            if(v.Kind is ZoneKind.Hand or ZoneKind.Hair or ZoneKind.Penis or ZoneKind.Balls) continue;
            var d = Vector3.DistanceSquared(v.WireRest, rest);
            if(d < best) { best = d; found = v.Index; }
        }
        if(fluidVertexCache.Count > 32) fluidVertexCache.Clear();
        fluidVertexCache[(actor, rest)] = (c, found);
        return found;
    }

    /// <summary>A picked fluid spot now (world) and the skin's facing there - <paramref name="mirror"/>: the other side's.</summary>
    internal unsafe bool FluidSpotNow(nint actor, Vector3 rest, bool mirror, out Vector3 at, out Vector3 normal) {
        at = normal = default;
        var vertex = FluidVertex(actor, rest, out var cloud);
        if(vertex < 0) return false;
        if(mirror) vertex = MirroredVertex(cloud, vertex);
        if(vertex < 0 || vertex >= cloud.Vertices.Count) return false;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        if(!skinNow.SkinPointNow(BodyFor(actor), pose, cloud, cloud.Vertices[vertex], out var model, out var n)) return false;
        at = rootAt + Vector3.Transform(model * rootScale, rootTurn);
        normal = SafeNormal(Vector3.Transform(n, rootTurn), Vector3.UnitZ);
        return float.IsFinite(at.X + normal.X);
    }

    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> fluidDotScratch = new();

    /// <summary>(The UI) a picked spot's dot: worked out just as the picking did - the skin as it's drawn now - so it's
    /// where it was clicked.</summary>
    private bool FluidDotNow(nint actor, Vector3 rest, bool mirror, out Vector3 at) {
        at = default;
        var vertex = FluidVertex(actor, rest, out var cloud);
        if(vertex < 0) return false;
        if(mirror) vertex = MirroredVertex(cloud, vertex);
        if(vertex < 0 || vertex >= cloud.Vertices.Count || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var target = cloud.Vertices[vertex];
        if(!skinPoints(actor, cloud, fluidDotScratch, target.Kind, keep: v => ReferenceEquals(v, target)) || fluidDotScratch.Count == 0) return false;
        at = rootAt + Vector3.Transform(fluidDotScratch[0].Model * rootScale, rootTurn);
        return float.IsFinite(at.X);
    }

    /// <summary>Picking a fluid's spot: your skin under the mouse marked (milk: its mirror too), a click keeps it.</summary>
    internal unsafe bool UpdateFluidPick() {
        if(fluidPicking == 0) { fluidPickMouseWas = true; return false; }
        var down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        var pressed = down && !fluidPickMouseWas;
        fluidPickMouseWas = down;
        var me = FluidPickWho(fluidPickYours);
        if(me == 0 || KeyDown(VirtualKey.ESCAPE) || DrawnLalafell(me)) { fluidPicking = 0; return false; }
        var set = fluidPickYours ? whose.Yours() : whose.Editing;   // (yours - or the actor's being edited)
        var draw = ImGui.GetForegroundDrawList();
        var mouse = ImGui.GetMousePos();
        var hint = fluidPicking == 1 ? "Click where squirting comes out (Esc: cancel)" : "Click where milk comes out - a nipple (Esc: cancel)";
        draw.AddText(mouse + new Vector2(19, 9), 0xE0000000, hint);
        draw.AddText(mouse + new Vector2(18, 8), 0xFFFFFFFF, hint);
        if(ImGui.GetIO().WantCaptureMouse) return true;
        if(!Root(me, out var rootAt, out var rootTurn, out var rootScale) || !CameraPosition(out var camera)) return true;
        Vector3 ToWorld(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
        RequestSkin(me);
        if(Skin(me) is not { } cloud) return true;
        if(!skinPoints(me, cloud, fluidScratch, fluidPicking == 2 ? ZoneKind.Breasts : null, which: fluidWhich,
               keep: v => v.Kind is not (ZoneKind.Hand or ZoneKind.Hair or ZoneKind.Penis or ZoneKind.Balls or ZoneKind.Ears or ZoneKind.Tail))) return true;
        // (the skin under the mouse - the layer nearest the camera, the point nearest the mouse)
        var wide = 22 * UiScale;
        var nearest = float.MaxValue;
        var candidates = new List<(int Index, float Depth, float Distance)>();
        for(var i = 0; i < fluidScratch.Count; i++) {
            var world = ToWorld(fluidScratch[i].Model);
            if(!GameGui.WorldToScreen(world, out var screen)) continue;
            var distance = Vector2.Distance(mouse, screen);
            if(distance >= wide) continue;
            var depth = Vector3.Distance(camera, world);
            nearest = MathF.Min(nearest, depth);
            candidates.Add((i, depth, distance));
        }
        var pick = -1;
        var best = float.MaxValue;
        foreach(var c in candidates)
            if(c.Depth <= nearest + 0.02f && c.Distance < best) { best = c.Distance; pick = c.Index; }
        if(pick < 0 || pick >= fluidWhich.Count) return true;
        if(GameGui.WorldToScreen(ToWorld(fluidScratch[pick].Model), out var dot)) {
            draw.AddCircleFilled(dot, 4 * UiScale, 0xE0FFFFFF);
            draw.AddCircle(dot, 4 * UiScale, 0xC0000000, 16, 1.5f);
        }
        if(pressed) {
            var v = fluidWhich[pick];
            // (milk: kept on the left breast - picked on the right, its mirror kept; the right one mirrors it back)
            if(fluidPicking == 2 && v.PartBone.EndsWith("_r", StringComparison.Ordinal) && MirroredVertex(cloud, v.Index) is var m and >= 0 && m < cloud.Vertices.Count) v = cloud.Vertices[m];
            // (that very skin point, not the nearest by place: another one in the same spot can follow other bones)
            if(fluidVertexCache.Count > 32) fluidVertexCache.Clear();
            fluidVertexCache[(me, v.WireRest)] = (cloud, v.Index);
            if(fluidPicking == 1) { set.SquirtSpot = v.WireRest; set.SquirtSpotSet = true; }
            else { set.MilkSpot = v.WireRest; set.MilkSpotSet = true; }
            save();
            Say(fluidPicking == 1 ? "[Slappy & Grabby] squirting comes out there now." : "[Slappy & Grabby] milk comes out there now - and the same spot on the other breast.");
            fluidPicking = 0;
        }
        return true;
    }

    /// <summary>(The DPS dev window open) the picked spots shown: a cyan dot each.</summary>
    private volatile int fluidSpotsShownFrame = -100;
    internal bool SpotsShown => renderFrame - fluidSpotsShownFrame < 10;

    /// <summary>Whose spots are picked and shown: the actor being edited - or you.</summary>
    internal nint FluidPickWho() => Edited is var actor and not 0 ? actor : SelfActor()?.Address ?? 0;

    /// <summary>...or you, though an actor is: in GPose your own copy, not the one posed as you.</summary>
    internal nint FluidPickWho(bool yours) => !yours ? FluidPickWho() : Client.IsGPosing ? whose.GposeSelfCopy()?.Address ?? 0 : SelfActor()?.Address ?? 0;

    internal void DrawFluidSpots(Settings set) {
        fluidSpotsShownFrame = renderFrame;
        var who = FluidPickWho(FluidYours(set));
        if(who == 0) return;
        var draw = ImGui.GetForegroundDrawList();
        void Dot(Vector3 at) {
            if(!GameGui.WorldToScreen(at, out var screen)) return;
            draw.AddCircleFilled(screen, 4f * UiScale, 0xFFFFE040, 16);
            draw.AddCircle(screen, 6.5f * UiScale, 0xFFFFFFFF, 20, 1.2f);
        }
        if(set.SquirtSpotSet && FluidDotNow(who, set.SquirtSpot, false, out var s)) {
            Dot(s);
            // (where the liquid itself comes out, against the dot - off by much: said, now and then)
            if(LoggingOn && renderFrame % 120 == 0 && FluidSpotNow(who, set.SquirtSpot, false, out var source, out _))
                Log.Trace("fluids", $"squirt: the liquid comes out {Vector3.Distance(source, s) * 100:0.0} cm from the dot");
        }
        if(set.MilkSpotSet) {
            if(FluidDotNow(who, set.MilkSpot, false, out var l)) Dot(l);
            if(FluidDotNow(who, set.MilkSpot, true, out var r)) Dot(r);
        }
    }
}
