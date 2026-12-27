using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// Leashing minions: a chain / thin chain / leather / retractable leash put on anywhere on a minion's body - as the nipple
// chain's clamps: Ctrl over a minion in reach while carrying one of those, a dot on its skin under the mouse; click, it's
// clipped on there (hold and drag on it after to move it). The spot is a point of the minion's own model, so it moves
// with whatever bone moves that part of it. The minion isn't walked about - it goes where it goes (yours follows you).
// (Their models aren't people's: read on their own - CreatureSkins.cs.)
internal sealed partial class LeashMouse {
    private LeashLine? minionDragging;

    /// <summary>Ctrl over a minion: carrying a chain / leather / retractable leash - one in reach, the dot where it'd
    /// go, a click clips it on there; one already on your leash - click / drag to move it. True: the mouse is this's.</summary>
    private unsafe bool UpdateMinionSpot(bool grabOverlayUp) {
        var lines = spotLines;
        lines.Clear();
        foreach(var line in leashes.Mine) if(IsCompanion(line.Actor) && ObjectAlive(line.Actor)) lines.Add(line);
        var carried = leashes.Carrying && Leashes.ThroatType(TypePart(leashes.CarrySkin)) && (leashes.Reaching == 0 || leashes.ReachClipped);
        var io = ImGui.GetIO();
        var ctrl = io.KeyCtrl || (GetAsyncKeyState(0x11) & 0x8000) != 0;
        if(minionDragging != null && (!down || !ctrl || !lines.Contains(minionDragging))) {
            if(lines.Contains(minionDragging) && minionDragging.MinionRest is { } placed && leashPoints.MinionSpotNow(minionDragging.Actor, placed, out var at, out _, leashes.MyTune))
                soundPlayer.Play("clip_click", at, 0.6f, 0.75f);
            minionDragging = null;
            return down;
        }
        if((lines.Count == 0 && !carried) || !ctrl || keys.Typing || Client.IsGPosing || Objects.LocalPlayer is not { } self) return false;
        if(io.WantCaptureMouse && !grabOverlayUp) return false;
        if(!CameraPosition(out var camera)) return false;
        var mouse = ImGui.GetMousePos();
        var who = SpotTargets();
        if(carried && minionDragging == null)
            foreach(var obj in Objects) {
                if(!IsCompanion(obj.Address) || !MyMinion(self.Address, obj.Address) || leashes.LeashLineOf(obj.Address) != null) continue;   // (only your own minion)
                if(Horizontal(obj.Position - self.Position).Length() > config.LeashReach + 0.5f) continue;
                who.Add((obj.Address, null));
            }
        var pick = spots.Pick(SkinSpotPicker.Part.Minion, who, minionDragging, mouse, camera, UiScale);
        if(pick is not { } hit) return minionDragging != null;
        if(hit.Line != null) {
            if(pressed) minionDragging = hit.Line;
            if(minionDragging == hit.Line) Leashes.PlaceMinionClip(hit.Line, hit.Rest);
        } else if(pressed) {
            leashReach.StartLeashReach(hit.Actor, new(Minion: hit.Rest));
            return true;
        }
        DrawClipDot(hit.Dot);
        return pressed || minionDragging != null;
    }
}
