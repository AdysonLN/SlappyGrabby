using System;

namespace GrabbySlappy;

// Space held with the phone out: a photo.
public sealed partial class Plugin {
    private const double PhotoHold = 1;                    // (seconds Space is held for a photo)
    private const double PhotoTap = .3;                    // (let go sooner than this: a jump, as ever)
    private double photoKeyAt = -1;                        // (since when Space is held; -1: it isn't)
    private bool photoKeyWas, photoKeySpent;
    private volatile float photoHeld;                      // (how far into the hold: 0 to 1)

    /// <summary>Every game tick, before the game reads its keys: Space with the phone out. Held a second: a photo. A tap
    /// still jumps - as it's let go, or you'd be in the air on every photo. (Swimming, mounted: the game's as well.)</summary>
    private unsafe void PhotoKeyTick() {
        const Dalamud.Game.ClientState.Keys.VirtualKey space = Dalamud.Game.ClientState.Keys.VirtualKey.SPACE;
        var ours = phoneUp && config.Enabled && !typingNow && CapturingKey == 0 && !FightActive && GameInFront() && ModsDown() == 0;
        if(ours) foreach(var combo in combosSet) if(SplitCombo(combo).Key == space) { ours = false; break; }   // (a key of yours already)
        var down = (GetAsyncKeyState((int)space) & 0x8000) != 0;
        if(!ours) { photoKeyAt = -1; photoHeld = 0; photoKeyWas = down; return; }
        var now = PhoneClock;
        if(down && !photoKeyWas) { photoKeyAt = now; photoKeySpent = false; }
        var kept = SelfSwim() == 0 && !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.Mounted] && !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InFlight];
        if(photoKeyAt >= 0) {
            var held = now - photoKeyAt;
            if(down) {
                if(kept && Keys.IsVirtualKeyValid(space) && Keys[space]) Keys[space] = false;
                if(!photoKeySpent && held >= PhotoHold) { photoKeySpent = true; photoAsked = true; }
            } else {
                if(kept && !photoKeySpent && held < PhotoTap)
                    FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Instance()->UseAction(FFXIVClientStructs.FFXIV.Client.Game.ActionType.GeneralAction, 2);   // (Jump)
                photoKeyAt = -1;
            }
            photoHeld = photoKeyAt < 0 || photoKeySpent ? 0 : (float)Math.Clamp((held - PhotoTap) / (PhotoHold - PhotoTap), 0, 1);
        }
        photoKeyWas = down;
    }
}
