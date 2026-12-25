using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace GrabbySlappy;

// The phone out: the camera goes through walls, floors and whatever else is in its way - it was pushed in at you by them.
// The one place in the game where its camera asks "is something between me and what I look at" is told "no", as Cammy's
// "Disable Camera Collision" does it - in the very same place, so the two keep out of each other's way: what Cammy has on
// is left alone (and left on), only our own is taken off again.
public sealed partial class Plugin {
    private const string CameraSweepSignature = "E8 ?? ?? ?? ?? 84 C0 0F 84 ?? ?? ?? ?? F3 0F 10 44 24 ?? 41 B7 01";
    private static readonly byte[] CameraSweepOff = { 0x30, 0xC0, 0x90, 0x90, 0x90 };   // (xor al, al: nothing in the way)
    private nint cameraSweepAt;                // (where the game asks; 0: not looked for yet, or not found)
    private byte[]? cameraSweepOn;             // (what's there as the game has it)
    private volatile bool cameraSweepLooked;   // (set last: what was found is there then)
    private bool cameraSweepOurs;

    /// <summary>The whole game gone through, 20 ms and more: as we load, beside the frames (Warm.cs) - by the first phone only if that hasn't been.</summary>
    private void FindCameraSweep() {
        if(cameraSweepLooked) return;
        try {
            var at = Scanner.ScanModule(CameraSweepSignature);
            // (as the game has it: off Dalamud's copy of the game, made as it started - in the game itself Cammy may have
            // changed it already)
            var kept = new byte[CameraSweepOff.Length];
            Marshal.Copy(Scanner.SearchBase + (at - Scanner.Module.BaseAddress), kept, 0, kept.Length);
            if(kept[0] != 0xE8) throw new InvalidOperationException("not the call it should be");
            cameraSweepOn = kept;
            cameraSweepAt = at;
        } catch(Exception ex) {
            Log.Warning($"[phone] the camera's collision wasn't found - it stays on ({ex.Message})");
        }
        cameraSweepLooked = true;
    }

    private bool CameraSweepIs(byte[] bytes) {
        var now = new byte[bytes.Length];
        Marshal.Copy(cameraSweepAt, now, 0, now.Length);
        return now.AsSpan().SequenceEqual(bytes);
    }

    /// <summary>Every frame (UI): the camera's collision off while the phone's out, on again after.</summary>
    private void PhoneCollision(bool off) {
        if(!off && !cameraSweepOurs) return;
        FindCameraSweep();
        if(cameraSweepAt == 0 || cameraSweepOn == null) return;
        try {
            if(off) {
                // (off already - Cammy's: nothing to do. Cammy's switched back on meanwhile: off again, ours now. Anything
                // else there: not ours to touch)
                if(!CameraSweepIs(cameraSweepOn)) return;
                if(Dalamud.SafeMemory.WriteBytes(cameraSweepAt, CameraSweepOff)) cameraSweepOurs = true;
                return;
            }
            cameraSweepOurs = false;
            if(!CameraSweepIs(CameraSweepOff) || CammyCollisionOff()) return;   // (Cammy wants it off by now: its own from here on)
            Dalamud.SafeMemory.WriteBytes(cameraSweepAt, cameraSweepOn);
        } catch(Exception ex) {
            Log.Warning($"[phone] camera collision: {ex.Message}");
        }
    }

    /// <summary>Whether Cammy has the camera's collision off now (its setting, or its free cam). One loaded while ours was
    /// off took that for how the game has it, and would put that back: it's told what's really there.</summary>
    private bool CammyCollisionOff() {
        if(!Interface.InstalledPlugins.Any(p => p.InternalName == "Cammy" && p.IsLoaded)) return false;
        const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        var off = false;
        foreach(var cammy in AssemblyLoadContext.All.SelectMany(c => c.Assemblies).Where(a => a.GetName().Name == "Cammy").ToList())
            try {
                var patch = cammy.GetType("Cammy.Game")?.GetField("cameraNoClippyReplacer", any)?.GetValue(null);
                if(patch == null) continue;
                if(patch.GetType().GetProperty("OldBytes", any)?.GetValue(patch) is byte[] old && old.AsSpan().SequenceEqual(CameraSweepOff))
                    cameraSweepOn!.CopyTo(old, 0);
                off |= patch.GetType().GetProperty("IsEnabled", any)?.GetValue(patch) is true;
            } catch(Exception ex) { Log.Warning($"[cammy] its camera collision couldn't be read ({ex.Message})"); }
        return off;
    }
}
