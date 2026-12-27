using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Keys;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private int CapturingKey => keys.Capturing;

    private int? GrabPhoneHand => phoneUp ? PhoneHandSide : null;

    private (bool Left, bool RightClicked, bool Slide) UpdateHandButtons() {
        var slide = CapturingKey == 0 && keys.Down(config.SlideKey);
        var left = CapturingKey == 0 && keys.Down(config.LeftHandKey);
        var right = CapturingKey == 0 && keys.Down(config.RightHandKey);
        return grabbing.MapHandButtons(left, right, slide);
    }

    /// <summary>Whether anyone's grabbed or slapped at all now, whatever's pressed.</summary>
    private bool GrabAllowed() => config.Enabled && HandsRunning && Client.IsLoggedIn &&
        !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat] && !InPvPMatch &&   // never in combat / PvP
        (config.InGpose || !Client.IsGPosing) && (config.InDuty || !InDuty || InCutscene);

    private void UpdateInteraction(Acting acting, Lips mouth) {
        using var scope = acting.Begin();
        var now = clock.Elapsed.TotalSeconds;
        handModes.UpdateHandLock();
        handModes.UpdateUpDownMirror();
        var buttons = UpdateHandButtons();
        grabbing.SlapsWaitingTick(now);
        handPreview.DropUnusedNativeGhost();
        grabbing.UpdateGrabOverlay(acting, now, GrabKeys(acting, mouth, buttons), out grabOverlayUp);
    }

    private Grabbing.GrabInput? GrabKeys(Acting acting, Lips mouth, (bool Left, bool RightClicked, bool Slide) buttons) {
        var group = CapturingKey == 0 && keys.Down(config.GroupKey);
        var grabOn = keys.Down(config.Key);
        var kissKey = CapturingKey == 0 && config.KissKey != 0 && keys.Down(config.KissKey);
        kissControls.KissKeyPress(mouth, keys.Pressed(KeyList.Kiss));
        var held = GrabAllowed() && CapturingKey == 0 && (grabOn || group || kissKey) && !(SelfLalafell && kissKey);
        // (the kiss key held - or, kissing on, the group key: the mouse is the lips'; the grab key still grabs)
        {
            var lips = held && (kissKey || (kissControls.KissMode && group));
            if(lips || !(grabOn || group)) held = false;
            kissControls.UpdateKissInput(acting, mouth, lips, handModes.Locked, buttons.RightClicked, buttons.Left, buttons.Slide);
        }
        return held ? new Grabbing.GrabInput(group, grabOn, GrabPhoneHand, PickHandNow, handModes.Mirror) : null;
    }

    private void SayGrabKeyUp() =>
        Log.Trace("hands", $"let go: the grab key's off / not allowed now (enabled {config.Enabled}, hands running {HandsRunning}, combat {Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat]}, duty {InDuty})");

    private bool SkinHidesCircle(nint actor, ZoneKind kind) => SkinCovers(actor, kind) || SkinLacks(actor, kind);

    private void AimAtSurface(Vector2 mouse, bool grabOn) {
        // The group key alone can still put a prop down.
        if(!RpPlaceByGrab(mouse) && grabOn) LeanHover(mouse);
    }

    private bool MayPickPlayer(nint actor) => pairRoster.IsPair(actor) || StrangersTest || ownActors.IsLocal(actor);   // (test: anyone; your test copy)

    private void DropUnusedGrabBody(nint actor, Body body) {
        // nothing touched it: don't keep it - unless it's still in use: Customize+ measured on it (your own, while
        // your hands hold someone else - dropped, its measuring was lost every frame the key was held, and your
        // profile's arm turns came back)
        foreach(var spring in body.Springs) if(spring != null) return;
        if(grabbing.PressedPart?.Actor != actor && hands[0]?.Actor != actor && hands[1]?.Actor != actor && !RemoteHolds(actor) &&
            !Follows(actor) && body.Pre == null) bodies.Remove(actor);
    }
}
