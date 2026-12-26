using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// /slappy test floor: what you're standing on, as the cum sees it - drawn round you while it's on (again: off). Your dot
// (where the game has you - green), the world's own floor under it (blue), the furniture nearest under you, how high
// your body's drawn over the dot (heels), and where cum from your hips would land and why (pink - the dot it went by).
internal sealed class FloorDebug(WatchPeople people, Func<Vector3, float, float?> floorUnder, FloorDebug.Landing cumFloor, Func<float> uiScale) {
    internal delegate float Landing(Vector3 spot, nint who, out string why);

    private bool floorDebugOn;
    // (while it's on: each piece of cum as it lands on the floor - what, where, the floor it was given)
    private readonly System.Collections.Concurrent.ConcurrentQueue<(string What, Vector3 At, float Floor)> floorLandings = new();
    private readonly System.Collections.Generic.HashSet<string> floorLandSaid = new();
    private double floorLandSaidAt;
    private double floorDebugSaidAt;

    internal void Landed(string what, Vector3 at, float floor) {
        if(floorDebugOn) floorLandings.Enqueue((what, at, floor));
    }

    internal void FloorDebugToggle() {
        floorDebugOn = !floorDebugOn;
        Chat.Print(floorDebugOn ? "[Slappy & Grabby] floor debug on - green: where the game has you standing, blue: the world's floor, pink: where cum lands. /slappy test floor again: off" : "[Slappy & Grabby] floor debug off");
        if(floorDebugOn) floorDebugSaidAt = 0;
    }

    /// <summary>(Every frame, UI) the floor debug drawn - and said in chat every few seconds.</summary>
    internal unsafe void DrawFloorDebug() {
        if(!floorDebugOn || people.SelfActor() is not { } self) { if(!floorLandings.IsEmpty) floorLandings.Clear(); return; }
        // (each kind once a climax: where it really came down)
        if(clock.Elapsed.TotalSeconds - floorLandSaidAt > 8) floorLandSaid.Clear();
        while(floorLandings.TryDequeue(out var landed)) {
            if(!floorLandSaid.Add(landed.What)) continue;
            floorLandSaidAt = clock.Elapsed.TotalSeconds;
            Chat.Print($"[floor] a {landed.What} came down at {landed.At.Y:0.00} (the floor it was given: {landed.Floor:0.00}; you stand at {((Vector3)((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)self.Address)->Position).Y:0.00})");
        }
        var me = self.Address;
        var obj = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)me;
        var dot = (Vector3)obj->Position;
        var drawnY = obj->DrawObject != null ? obj->DrawObject->Object.Position.Y : dot.Y;
        var world = floorUnder(dot, dot.Y);
        // (cum from your hips: where it'd land)
        var hips = dot + new Vector3(0, 0.9f, 0);
        if(Root(me, out var rootAt, out var rootTurn, out var rootScale) && ModelPoint(me, BodyFor(me), "j_kosi", out var kosi))
            hips = rootAt + Vector3.Transform(kosi * rootScale, rootTurn);
        var land = cumFloor(hips, me, out var why); nint by = 0;
        // (the furniture nearest round you - its own origin, not its top)
        string furniture = "none near";
        var best = 1.5f;
        foreach(var o in Objects) {
            if(o.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.HousingEventObject) continue;
            var flat = new Vector2(o.Position.X - dot.X, o.Position.Z - dot.Z).Length();
            if(flat < best) { best = flat; furniture = $"{o.Name.TextValue} (base {o.Position.Y:0.00}, {flat:0.0} m)"; }
        }
        var draw = ImGui.GetForegroundDrawList();
        void Mark(Vector3 at, uint color, string text) {
            if(!GameGui.WorldToScreen(at, out var p)) return;
            draw.AddCircleFilled(p, 5f * uiScale(), color, 16);
            draw.AddCircle(p, 8f * uiScale(), 0xFFFFFFFF, 20, 1.5f);
            draw.AddText(p + new Vector2(11, -7) * uiScale(), 0xFF000000, text);
            draw.AddText(p + new Vector2(10, -8) * uiScale(), color, text);
        }
        Mark(dot, 0xFF55DD55, $"you stand at {dot.Y:0.00}");
        if(world is { } w) Mark(new Vector3(dot.X + 0.25f, w, dot.Z), 0xFFDDAA33, $"world floor {w:0.00}");
        Mark(new Vector3(hips.X, land, hips.Z), 0xFFB469FF, $"cum lands {land:0.00}");
        if(by != 0 && by != me && Presence.Has(by)) Mark((Vector3)((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)by)->Position, 0xFFB469FF, "its dot");
        var now = clock.Elapsed.TotalSeconds;
        if(now - floorDebugSaidAt < 3) return;
        floorDebugSaidAt = now;
        var whose = by == 0 ? "" : by == me ? " - yours" : $" - {people.NameOf(by)}'s";
        Chat.Print($"[floor] you stand at {dot.Y:0.00} (drawn {drawnY - dot.Y:+0.00;-0.00} m off it), world floor {(world is { } ww ? ww.ToString("0.00") : "none")}, furniture: {furniture}. Cum lands {land:0.00}: {why}{whose}.");
    }
}
