using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// Aimed: the heart's Cum has a second button - click it, then click where it's to go (on someone's skin, yours, the
// floor): you come, and every shot's thrown to land there. A pair gets the spot with the start.
internal sealed class CumAim(Scene scene, KeptOwners keptOwners, CumAim.Needs needs) {
    internal sealed class Needs {
        internal required Func<bool> ClimaxOn { get; init; }
        internal required Func<nint[]> ShotTargets { get; init; }
        internal required Func<List<(nint Address, string Name)>> PoseActors { get; init; }
        internal required Func<nint, SkinCloud, List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)>, bool> SkinPoints { get; init; }
        internal required Func<nint, bool> LocalOrPair { get; init; }
        internal required Func<nint> HeartActor { get; init; }
        internal required double BuildFor { get; init; }
        internal required Action<nint> Other { get; init; }
        internal required Action<nint, double> Solo { get; init; }
    }

    internal const float CumAimSpread = 0.5f;   // (aimed: how much of the Spread setting's scatter the shots keep - round where you clicked)
    private bool cumAiming;
    private bool cumAimMouseWas = true;
    // (each shooter's aim: yours as you clicked; a pair's as they sent it)
    private sealed class CumAimed { public Vector3 At, Local; public nint Actor; public double From, Until; public float Speed = 3f; }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, CumAimed> cumAims = ByAddress.Shared<CumAimed>();
    private int climaxAimCount = -1;                       // (which of your climaxes the aim's for - sent with it)
    private Vector3 climaxAimSentAt, climaxAimSentLocal;
    private uint climaxAimSentOn;
    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> cumAimSkin = new();

    internal void CumAimBegin() { cumAiming = true; cumAimMouseWas = true; }

    /// <summary>Picking where it goes: the skin under the mouse - or the floor. A click: you come, aimed there. True: the mouse is this's.</summary>
    internal bool UpdateCumAim() {
        if(!cumAiming) { cumAimMouseWas = true; return false; }
        var down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        var pressed = down && !cumAimMouseWas;
        cumAimMouseWas = down;
        if(SelfActor() is not { } self || KeyDown(VirtualKey.ESCAPE) || (GetAsyncKeyState(0x02) & 0x8000) != 0 || needs.ClimaxOn()) { cumAiming = false; return false; }
        var me = self.Address;
        var draw = ImGui.GetForegroundDrawList();
        var mouse = ImGui.GetMousePos();
        const string hint = "Click where to aim (Esc: cancel)";
        draw.AddText(mouse + new Vector2(19, 9), 0xE0000000, hint);
        draw.AddText(mouse + new Vector2(18, 8), 0xFFFFFFFF, hint);
        draw.AddCircle(mouse, 9 * UiScale, 0xFFFFFFFF, 24, 1.5f);
        draw.AddLine(mouse - new Vector2(13 * UiScale, 0), mouse + new Vector2(13 * UiScale, 0), 0xFFFFFFFF, 1.2f);
        draw.AddLine(mouse - new Vector2(0, 13 * UiScale), mouse + new Vector2(0, 13 * UiScale), 0xFFFFFFFF, 1.2f);
        // (a see-through window over the whole screen while it's aimed: the click is ours - never the game's too (in GPose
        // it'd target whoever's clicked on). The mouse on another window of ours over it: that window's)
        var viewport = Dalamud.Interface.Utility.ImGuiHelpers.MainViewport;
        ImGui.SetNextWindowPos(viewport.Pos);
        ImGui.SetNextWindowSize(viewport.Size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var overlay = ImGui.Begin("##GrabbySlappyAimOverlay", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNav);
        ImGui.PopStyleVar();
        var onIt = overlay && ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
        ImGui.End();
        if(!onIt) return true;
        // (the skin under the mouse - the nearest of it to the camera: whoever it could land on, and you)
        var found = false;
        var hit = Vector3.Zero;
        nint onActor = 0;
        var local = Vector3.Zero;
        if(CameraPosition(out var camera)) {
            var best = float.MaxValue;
            var within = 12f * UiScale;
            using var lent = Spare.List(needs.ShotTargets(), out var bodies);
            if(!bodies.Contains(me)) bodies.Add(me);
            // (GPose: any actor there - yourself too, whoever you pose as; an actor of yours controlled: you)
            if(Client.IsGPosing) { foreach(var (address, _) in needs.PoseActors()) if(!bodies.Contains(address)) bodies.Add(address); }
            else if(Objects.LocalPlayer is { } real && !bodies.Contains(real.Address)) bodies.Add(real.Address);
            foreach(var body in bodies) {
                if(body == 0 || !Presence.Has(body) || !Root(body, out var rootAt, out var rootTurn, out var rootScale)) continue;
                if(Vector3.Distance(rootAt, camera) > 12f) continue;
                RequestSkin(body);
                if(Skin(body) is not { } cloud || !needs.SkinPoints(body, cloud, cumAimSkin)) continue;
                foreach(var p in cumAimSkin) {
                    var world = rootAt + Vector3.Transform(p.Model * rootScale, rootTurn);
                    var far = Vector3.Distance(world, camera);
                    if(far >= best || !GameGui.WorldToScreen(world, out var screen) || Vector2.Distance(screen, mouse) > within) continue;
                    best = far; hit = world; onActor = body; local = p.Model; found = true;
                }
            }
        }
        if(!found && GameGui.ScreenToWorld(mouse, out var floor, 30f)) { hit = floor; found = true; }
        if(!found) return true;
        if(GameGui.WorldToScreen(hit, out var dot)) { draw.AddCircleFilled(dot, 4 * UiScale, 0xE0FFFFFF); draw.AddCircle(dot, 4 * UiScale, 0xC0000000, 16, 1.5f); }
        if(pressed) {
            var now = clock.Elapsed.TotalSeconds;
            ByAddress.MakeRoom(cumAims, 32);
            // (an actor of yours controlled: its own, aimed there - nothing of yours, nothing sent)
            if(!Client.IsGPosing && needs.HeartActor() is var shooter and not 0 && shooter != me) {
                cumAims[shooter] = new CumAimed { At = hit, Local = local, Actor = onActor, From = now, Until = now + needs.BuildFor + ClimaxLength + 1.5 };
                cumAiming = false;
                needs.Other(shooter);
                return true;
            }
            cumAims[me] = new CumAimed { At = hit, Local = local, Actor = onActor, From = now, Until = now + needs.BuildFor + ClimaxLength + 1.5 };
            climaxAimSentAt = hit; climaxAimSentLocal = local;
            climaxAimSentOn = onActor != 0 ? keptOwners.KeptOwnerOf(onActor) : 0;
            cumAiming = false;
            needs.Solo(me, now);
        }
        return true;
    }

    /// <summary>(ClimaxStart) you come, aimed: which climax of yours the aim's for - sent with it.</summary>
    internal void CumAimStarted(nint me, int climaxStartCount) {
        var now = clock.Elapsed.TotalSeconds;
        if(cumAims.TryGetValue(me, out var aim) && now < aim.Until) { climaxAimCount = climaxStartCount; aim.Until = now + ClimaxLength + 1.2; }
    }

    internal string CumAimState(int climaxStartCount) => climaxAimCount != climaxStartCount || climaxStartCount == 0 ? string.Empty : FormattableString.Invariant(
        $",\"cla\":[{climaxStartCount},{climaxAimSentAt.X:0.###},{climaxAimSentAt.Y:0.###},{climaxAimSentAt.Z:0.###},{climaxAimSentOn},{climaxAimSentLocal.X:0.####},{climaxAimSentLocal.Y:0.####},{climaxAimSentLocal.Z:0.####}]");

    /// <summary>A pair's aim, as sent: kept with which of their climaxes it's for.</summary>
    internal static void ReceiveCumAim(RemotePlayer remote, System.Text.Json.JsonElement d) {
        remote.Climax.ClimaxAim = null;
        if(!d.TryGetProperty("cla", out var a) || a.ValueKind != System.Text.Json.JsonValueKind.Array || a.GetArrayLength() != 8) return;
        var v = new float[8];
        for(var i = 0; i < 8; i++) { if(a[i].ValueKind != System.Text.Json.JsonValueKind.Number || !a[i].TryGetDouble(out var x) || !double.IsFinite(x)) return; v[i] = (float)x; }
        if(!a[0].TryGetInt32(out var count) || !a[4].TryGetUInt32(out var on)) return;
        var local = new Vector3(v[5], v[6], v[7]);
        if(local.Length() > 4f) return;
        remote.Climax.ClimaxAim = (count, new Vector3(v[1], v[2], v[3]), on, local);
    }

    /// <summary>(UI) a pair came, aimed: theirs taken on - whose skin it's for found by their game id (not around: the spot as sent).</summary>
    internal void CumAimFor(RemotePlayer remote) {
        if(remote.Owner == 0 || remote.Climax.ClimaxAim is not { } sent || sent.Count != remote.Climax.ClimaxStarts) return;
        if(!Root(remote.Owner, out var theirAt, out _, out _) || Vector3.Distance(theirAt, sent.At) > 15f) return;   // (nowhere near them: not taken)
        nint on = 0;
        if(sent.On != 0 && sent.On != 0xE0000000)
            foreach(var obj in Objects) if(obj.EntityId == sent.On) { on = obj.Address; break; }
        // (only you, yours or a pair - as ShotTargets lands on - and never a Lalafell: anyone else's skin isn't read)
        if(on != 0 && (DrawnLalafell(on) || !(on == Objects.LocalPlayer?.Address || on == SelfActor()?.Address || needs.LocalOrPair(on)))) on = 0;
        var now = clock.Elapsed.TotalSeconds;
        ByAddress.MakeRoom(cumAims, 32, remote.Owner);
        cumAims[remote.Owner] = new CumAimed { At = sent.At, Local = sent.Local, Actor = on, From = now, Until = now + ClimaxLength + 1.2 };
        if(on != 0) RequestSkin(on);
    }

    internal bool AimedAt(nint shooter, nint actor) => cumAims.TryGetValue(shooter, out var aim) && aim.Actor == actor;
    internal bool Aiming(nint actor) => cumAims.TryGetValue(actor, out var aim) && aim.Until > clock.Elapsed.TotalSeconds;

    internal void AddTargets(List<nint> list) {
        if(!cumAims.IsEmpty)
            foreach(var aim in cumAims.Values)
                if(aim.Actor != 0 && !list.Contains(aim.Actor) && Presence.Has(aim.Actor) && needs.LocalOrPair(aim.Actor)) list.Add(aim.Actor);
    }

    /// <summary>Where a shooter's aim is now (world): on someone's skin - with them, as they move.</summary>
    private bool CumAimTarget(nint shooter, out Vector3 target, out CumAimed aim) {
        target = default;
        if(!cumAims.TryGetValue(shooter, out aim!) || clock.Elapsed.TotalSeconds > aim.Until) return false;
        target = aim.At;
        if(aim.Actor != 0 && Presence.Has(aim.Actor) && Root(aim.Actor, out var rootAt, out var rootTurn, out var rootScale))
            target = rootAt + Vector3.Transform(aim.Local * rootScale, rootTurn);
        return float.IsFinite(target.X + target.Y + target.Z);
    }

    /// <summary>(The bone update) a shot, aimed: thrown from the tip to land where its shooter clicked - which way, and
    /// how fast (faster than asked, if it wouldn't get there). False: not aimed - as the tip points.</summary>
    internal bool CumAimWay(nint from, nint me, Vector3 tip, ref float speed, out Vector3 way) {
        way = default;
        var shooter = from != 0 ? from : me;
        if(cumAims.IsEmpty || !CumAimTarget(shooter, out var target, out _)) return false;
        var to = target - tip;
        if(!float.IsFinite(to.X + to.Y + to.Z)) return false;
        var flat = new Vector3(to.X, 0, to.Z);
        float d = flat.Length(), h = to.Y;
        const float g = 9.8f;
        if(d < 0.02f) { way = SafeNormal(to, Vector3.UnitY); return true; }
        var v = MathF.Max(speed, 0.3f);
        var least = g * (h + MathF.Sqrt(h * h + d * d)) * 1.03f;   // (the least it takes to get there at all)
        if(v * v < least) v = MathF.Sqrt(MathF.Max(least, 0.01f));
        var under = v * v * v * v - g * (g * d * d + 2f * h * v * v);
        var tan = (v * v - MathF.Sqrt(MathF.Max(under, 0f))) / (g * d);   // (the flatter of the two arcs)
        way = SafeNormal(flat / d + Vector3.UnitY * tan, flat / d);
        speed = v;
        return float.IsFinite(way.X + way.Y + way.Z);
    }

    private readonly HashSet<int> cumAimTouched = new();

    /// <summary>(The bone update, before the hands) a shaft aimed: turned at its base to point the way its shots are
    /// thrown - a hand on it holds it there. Not while it's in a hole, a mouth, between breasts: that has it.</summary>
    internal unsafe void ApplyCumAimShafts() {
        if(cumAims.IsEmpty) return;
        var now = clock.Elapsed.TotalSeconds;
        foreach(var (shooter, aim) in cumAims) {
            if(now > aim.Until) { cumAims.TryRemove(shooter, out _); continue; }
            try {
                if(!Presence.Has(shooter) || !CumAimTarget(shooter, out _, out _)) continue;
                var busy = false;
                foreach(var (from, _, which, _) in scene.Dps) if(from == shooter && !DpsLink.Hand(which)) { busy = true; break; }
                if(busy) continue;
                var pose = Pose(shooter, out _);
                if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(shooter, out var rootAt, out var rootTurn, out var rootScale)) continue;
                if(!DpsChain(shooter, out var chain) || chain.Length < 2) continue;
                if(!Read(pose, chain[0], out var baseAt, out _) || !Read(pose, chain[^1], out var endAt, out _)) continue;
                var along = endAt - baseAt;
                if(along.LengthSquared() < 1e-6f) continue;
                var tip = rootAt + Vector3.Transform(endAt * rootScale, rootTurn);
                var speed = aim.Speed;
                if(!CumAimWay(shooter, shooter, tip, ref speed, out var wayWorld)) continue;
                var wanted = Vector3.Transform(wayWorld, Quaternion.Inverse(rootTurn));
                // (eased in as it's aimed, out again once it's done)
                var w = SmoothStep((float)Math.Clamp((now - aim.From) / 0.35, 0, 1)) * SmoothStep((float)Math.Clamp((aim.Until - now) / 0.7, 0, 1));
                var turn = Quaternion.Slerp(Quaternion.Identity, FromTo(Vector3.Normalize(along), wanted), w);
                if(!float.IsFinite(turn.W) || !float.IsFinite(turn.X)) continue;
                cumAimTouched.Clear();
                RotateSubtree(HandBody(shooter), pose, chain[0], baseAt, turn, cumAimTouched);
            } catch(Exception ex) { Log.Warning($"[aim] {ex}"); }
        }
    }
}
