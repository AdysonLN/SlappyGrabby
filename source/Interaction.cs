using System;
using Dalamud.Game.ClientState.Conditions;

namespace GrabbySlappy;

/// <summary>The grab keys and the mouse: what they do now to whoever's near you - or to whoever's near the actor whose hands the mouse has.</summary>
/// <param name="handsRunning">Hands can be posed: we're on the bone update, and their part of it isn't left out for now.</param>
/// <param name="phoneHand">The hand the phone's in, while it's out.</param>
internal sealed class Interaction(Settings config, Keys keys, HandModes handModes, Grabbing grabbing, HandPreview handPreview, KissControls kissControls,
    Func<bool> handsRunning, Func<int?> phoneHand, Func<int> pickHandNow) {
    /// <summary>The grab keys held: our see-through window over the screen is up, the mouse on it - "over a window", but not one over it.</summary>
    internal bool OverlayUp => overlayUp;
    private bool overlayUp;

    private int CapturingKey => keys.Capturing;

    internal (bool Left, bool RightClicked, bool Slide) HandButtons() {
        var slide = CapturingKey == 0 && keys.Down(config.SlideKey);
        var left = CapturingKey == 0 && keys.Down(config.LeftHandKey);
        var right = CapturingKey == 0 && keys.Down(config.RightHandKey);
        return grabbing.MapHandButtons(left, right, slide);
    }

    /// <summary>Whether anyone's grabbed or slapped at all now, whatever's pressed.</summary>
    internal bool GrabAllowed() => config.Enabled && handsRunning() && Client.IsLoggedIn &&
        !Conditions[ConditionFlag.InCombat] && !InPvPMatch &&   // never in combat / PvP
        (config.InGpose || !Client.IsGPosing) && (config.InDuty || !InDuty || InCutscene);

    internal void Update(Acting acting, Lips mouth) {
        using var scope = acting.Begin();
        var now = clock.Elapsed.TotalSeconds;
        handModes.UpdateHandLock();
        handModes.UpdateUpDownMirror();
        var buttons = HandButtons();
        grabbing.SlapsWaitingTick(now);
        handPreview.DropUnusedNativeGhost();
        grabbing.UpdateGrabOverlay(acting, now, GrabKeys(acting, mouth, buttons), out overlayUp);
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
        return held ? new Grabbing.GrabInput(group, grabOn, phoneHand(), pickHandNow(), handModes.Mirror) : null;
    }

    internal void SayGrabKeyUp() =>
        Log.Trace("hands", $"let go: the grab key's off / not allowed now (enabled {config.Enabled}, hands running {handsRunning()}, combat {Conditions[ConditionFlag.InCombat]}, duty {InDuty})");
}
