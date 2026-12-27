using System;
using System.Runtime.InteropServices;

namespace GrabbySlappy;

// Space held with the phone out: a photo.
/// <param name="ours">Space is the phone's: it's out, and nothing else of yours wants the key.</param>
/// <param name="mayKeep">Kept from the game, it's a jump that's kept (not swimming, mounted).</param>
internal sealed class PhotoKey(Func<bool> ours, Func<bool> mayKeep, Action photo) {
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    internal const Dalamud.Game.ClientState.Keys.VirtualKey Space = Dalamud.Game.ClientState.Keys.VirtualKey.SPACE;
    private const double Hold = 1;                     // (seconds Space is held for a photo)
    private const double Tap = .3;                     // (let go sooner than this: a jump, as ever)
    private double since = -1;                         // (since when Space is held; -1: it isn't)
    private bool was, spent;
    private volatile float held;                       // (how far into the hold: 0 to 1)

    internal float Held => held;

    /// <summary>Every game tick, before the game reads its keys: Space with the phone out. Held a second: a photo. A tap
    /// still jumps - as it's let go, or you'd be in the air on every photo. (Swimming, mounted: the game's as well.)</summary>
    internal void Tick() => Tick((GetAsyncKeyState((int)Space) & 0x8000) != 0, System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);

    private unsafe void Tick(bool down, double now) {
        if(!ours()) { since = -1; held = 0; was = down; return; }
        if(down && !was) { since = now; spent = false; }
        if(since >= 0) {
            var kept = mayKeep();
            var lasted = now - since;
            if(down) {
                if(kept && Services.Keys.IsVirtualKeyValid(Space) && Services.Keys[Space]) Services.Keys[Space] = false;
                if(!spent && lasted >= Hold) { spent = true; photo(); }
            } else {
                if(kept && !spent && lasted < Tap)
                    FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Instance()->UseAction(FFXIVClientStructs.FFXIV.Client.Game.ActionType.GeneralAction, 2);   // (Jump)
                since = -1;
            }
            held = since < 0 || spent ? 0 : (float)Math.Clamp((lasted - Tap) / (Hold - Tap), 0, 1);
        }
        was = down;
    }
}
