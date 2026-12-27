using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;

namespace GrabbySlappy;

// The very end of your penis, clicked on your own model (the Penis dropdown's Tip opening): where the drips after cumming
// come out of. Kept against the shaft's last bone - the erect one's and the flaccid one's apart - so it goes where that
// bone goes: bent, soft, Customize+ and all. Not set: worked out from how far the skin goes past the last bone.
/// <summary>Resolves clicked shaft tip positions, Customize+ tip offsets, and synced tip settings for erect and flaccid shafts.</summary>
internal sealed partial class ShaftTips {
    /// <summary>Your clicked tip, now (world) - false: not set for the penis you wear, or its bone's not there.</summary>
    internal unsafe bool ClickedTipWorld(nint me, TipSettings tips, out Vector3 at) {
        at = default;
        var mode = modes.PenisModeOf(me);
        var (set, local) = mode == PenisFlaccid ? (tips.SetF, tips.TipF) : (tips.Set, tips.Tip);
        if(!set || !Root(me, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var pose = Pose(me, out _);
        if(pose == null || pose->ModelInSync == 0) return false;
        var bone = BoneIndex(HandBody(me), pose, TipBone(mode));
        if(bone < 0 || !Read(pose, bone, out var boneAt, out var boneTurn)) return false;
        var b = BoneAt(pose, bone, FFXIVClientStructs.Havok.Animation.Rig.hkaPose.PropagateOrNot.DontPropagate);
        var grow = b != null ? new Vector3(b->Scale.X, b->Scale.Y, b->Scale.Z) : Vector3.One;
        var model = boneAt + Vector3.Transform(local * grow, boneTurn);
        at = rootAt + Vector3.Transform(model * rootScale, rootTurn);
        // (the bone update's read is from before Customize+ moved the shaft: moved as it's really drawn)
        if(OnBoneThread && Fix(me) is { } fix) at += Vector3.Transform(fix.Delta * rootScale, rootTurn);
        return float.IsFinite(at.X + at.Y + at.Z);
    }
}

/// <summary>Handles interactive mouse picking of a character's shaft tip vertex and draws its preview marker while settings are open.</summary>
internal sealed class ShaftTipPick(ActorSettings actorSettings, PenisModes modes, ShaftTips shaftTips, MeasuredTips measuredTips,
    Strings.TipWorld penisTipWorld, Func<nint, SkinCloud, List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)>, bool> skinPoints,
    Action<nint> tipChanged) {
    private long penisSettingsSeenAt;
    private bool penisTipPicking;
    private nint penisTipFor;   // (0: yours - else the actor's whose settings were shown as it was asked for)
    private bool penisTipMouseWas = true;
    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> tipScratch = new();

    internal bool SettingsSeen => Environment.TickCount64 - penisSettingsSeenAt < 300;
    internal void SettingsShown() => penisSettingsSeenAt = Environment.TickCount64;
    internal bool Picking => penisTipPicking;

    internal void Toggle(nint actor) {
        penisTipPicking = !penisTipPicking;
        penisTipFor = actor;
    }

    /// <summary>Picking your tip: the penis skin under the mouse marked, a click keeps it. True: the mouse is this's.</summary>
    internal unsafe bool UpdatePenisTipPick() {
        if(!penisTipPicking) { penisTipMouseWas = true; return false; }
        var down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        var pressed = down && !penisTipMouseWas;
        penisTipMouseWas = down;
        // (whose: yours - or the actor's whose DPS settings are shown, picked when it was asked for: on its own shaft, into its own settings)
        Settings? theirs = null;
        var forActor = penisTipFor != 0 && actorSettings.SceneMode && ObjectAlive(penisTipFor) && (theirs = actorSettings.Own(penisTipFor)) != null;
        if(SelfActor() is not { } self || KeyDown(VirtualKey.ESCAPE) || (!forActor && (Client.IsGPosing || SelfLalafell))) { penisTipPicking = false; return false; }
        var me = forActor ? penisTipFor : self.Address;
        var draw = ImGui.GetForegroundDrawList();
        var mouse = ImGui.GetMousePos();
        var hint = forActor ? "Click the very tip of the actor's penis (Esc: cancel)" : "Click the very tip of your penis (Esc: cancel)";
        draw.AddText(mouse + new Vector2(19, 9), 0xE0000000, hint);
        draw.AddText(mouse + new Vector2(18, 8), 0xFFFFFFFF, hint);
        if(ImGui.GetIO().WantCaptureMouse) return true;
        var mode = modes.PenisModeOf(me);
        if(mode == PenisNone) return true;
        var pose = Pose(me, out _);
        if(pose == null || !Root(me, out var rootAt, out var rootTurn, out var rootScale) || !CameraPosition(out var camera)) return true;
        var bone = BoneIndex(HandBody(me), pose, TipBone(mode));
        if(bone < 0 || !Read(pose, bone, out var boneAt, out var boneTurn)) return true;
        Vector3 ToWorld(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
        RequestSkin(me);
        if(Skin(me) is not { } cloud || !skinPoints(me, cloud, tipScratch)) return true;
        // (the penis skin under the mouse - the layer nearest the camera, the point nearest the mouse)
        var wide = 22 * UiScale;
        var nearest = float.MaxValue;
        var candidates = new List<(int Index, float Depth, float Distance)>();
        for(var i = 0; i < tipScratch.Count; i++) {
            var world = ToWorld(tipScratch[i].Model);
            if(!GameGui.WorldToScreen(world, out var screen)) continue;
            var distance = Vector2.Distance(mouse, screen);
            if(distance >= wide) continue;
            var depth = Vector3.Distance(camera, world);
            nearest = MathF.Min(nearest, depth);
            candidates.Add((i, depth, distance));
        }
        Vector3? pick = null;
        var best = float.MaxValue;
        foreach(var c in candidates)
            if(c.Depth <= nearest + 0.02f && c.Distance < best) { best = c.Distance; pick = tipScratch[c.Index].Model; }
        if(pick is not { } hit) return true;
        if(GameGui.WorldToScreen(ToWorld(hit), out var dot)) {
            draw.AddCircleFilled(dot, 4 * UiScale, 0xE0FFFFFF);
            draw.AddCircle(dot, 4 * UiScale, 0xC0000000, 16, 1.5f);
        }
        if(pressed) {
            // (kept against the shaft's last bone - its own size taken out, so it grows and shrinks with it)
            var b = BoneAt(pose, bone, FFXIVClientStructs.Havok.Animation.Rig.hkaPose.PropagateOrNot.DontPropagate);
            var grow = b != null ? new Vector3(MathF.Max(b->Scale.X, 1e-3f), MathF.Max(b->Scale.Y, 1e-3f), MathF.Max(b->Scale.Z, 1e-3f)) : Vector3.One;
            var local = Vector3.Transform(hit - boneAt, Quaternion.Inverse(boneTurn)) / grow;
            var into = forActor && theirs != null ? theirs : actorSettings.Yours();
            if(mode == PenisFlaccid) { into.PenisTipF = local; into.PenisTipSetF = true; }
            else { into.PenisTip = local; into.PenisTipSet = true; }
            tipChanged(forActor ? penisTipFor : 0);
            penisTipPicking = false;
            Say(forActor ? "[Slappy & Grabby] the actor's penis tip is set - the drips come out there." : "[Slappy & Grabby] your penis tip is set - the drips come out there.");
        }
        return true;
    }

    /// <summary>(The Tip opening dropdown open) your clicked tip shown: a blue dot.</summary>
    internal void DrawClickedTip() {
        // (an actor's settings shown: on its shaft, not yours)
        var whose = actorSettings.EditingAnActor ? actorSettings.EditedActor : SelfActor()?.Address ?? 0;
        if(whose == 0 || !penisTipWorld(whose, true, out var tip, out var way, skinTip: true)) return;
        var outward = SafeNormal(way, -Vector3.UnitY);
        var up = Root(whose, out _, out var turn, out _) ? Vector3.Transform(Vector3.UnitY, turn) : Vector3.UnitY;
        up = SafeNormal(up - outward * Vector3.Dot(up, outward), Vector3.UnitY);
        var set = actorSettings.Editing;
        var at = measuredTips.At(whose, shaftTips.TipSettingsOf(whose), out _) ? tip + outward * MeasuredTips.TipOut :
            tip + outward * (set.DripTipAlong / 100f) + up * (set.DripTipUp / 100f) + Vector3.Cross(outward, up) * (set.DripTipSide / 100f);
        if(!GameGui.WorldToScreen(at, out var screen)) return;
        var draw = ImGui.GetForegroundDrawList();
        draw.AddCircleFilled(screen, 4f * UiScale, 0xFFFFB040, 16);
        draw.AddCircle(screen, 6.5f * UiScale, 0xFFFFFFFF, 20, 1.2f);
    }
}
