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
internal sealed class PhoneCollision {
    private const string Signature = "E8 ?? ?? ?? ?? 84 C0 0F 84 ?? ?? ?? ?? F3 0F 10 44 24 ?? 41 B7 01";
    private static readonly byte[] Through = { 0x30, 0xC0, 0x90, 0x90, 0x90 };   // (xor al, al: nothing in the way)
    private nint at;                 // (where the game asks; 0: not looked for yet, or not found)
    private byte[]? asGame;          // (what's there as the game has it)
    private volatile bool looked;    // (set last: what was found is there then)
    private bool ours;

    /// <summary>The whole game gone through, 20 ms and more: as we load, beside the frames (Warm.cs) - by the first phone only if that hasn't been.</summary>
    internal void Find() {
        if(looked) return;
        try {
            var found = Scanner.ScanModule(Signature);
            // (as the game has it: off Dalamud's copy of the game, made as it started - in the game itself Cammy may have
            // changed it already)
            var kept = new byte[Through.Length];
            Marshal.Copy(Scanner.SearchBase + (found - Scanner.Module.BaseAddress), kept, 0, kept.Length);
            if(kept[0] != 0xE8) throw new InvalidOperationException("not the call it should be");
            asGame = kept;
            at = found;
        } catch(Exception ex) {
            Log.Warning($"[phone] the camera's collision wasn't found - it stays on ({ex})");
        }
        looked = true;
    }

    private bool Is(byte[] bytes) {
        var now = new byte[bytes.Length];
        Marshal.Copy(at, now, 0, now.Length);
        return now.AsSpan().SequenceEqual(bytes);
    }

    internal void Off() => Set(false);

    /// <summary>Every frame (UI): the camera's collision off while the phone's out, on again after.</summary>
    internal void Set(bool through) {
        if(!through && !ours) return;
        Find();
        if(at == 0 || asGame == null) return;
        try {
            if(through) {
                // (off already - Cammy's: nothing to do. Cammy's switched back on meanwhile: off again, ours now. Anything
                // else there: not ours to touch)
                if(!Is(asGame)) return;
                if(Dalamud.SafeMemory.WriteBytes(at, Through)) ours = true;
                return;
            }
            ours = false;
            if(!Is(Through) || CammyHasItOff()) return;   // (Cammy wants it off by now: its own from here on)
            Dalamud.SafeMemory.WriteBytes(at, asGame);
        } catch(Exception ex) {
            Log.Warning($"[phone] camera collision: {ex}");
        }
    }

    /// <summary>Whether Cammy has the camera's collision off now (its setting, or its free cam). One loaded while ours was
    /// off took that for how the game has it, and would put that back: it's told what's really there.</summary>
    private bool CammyHasItOff() {
        if(!Interface.InstalledPlugins.Any(p => p.InternalName == "Cammy" && p.IsLoaded)) return false;
        const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        var off = false;
        foreach(var cammy in AssemblyLoadContext.All.SelectMany(c => c.Assemblies).Where(a => a.GetName().Name == "Cammy").ToList())
            try {
                var patch = cammy.GetType("Cammy.Game")?.GetField("cameraNoClippyReplacer", any)?.GetValue(null);
                if(patch == null) continue;
                if(patch.GetType().GetProperty("OldBytes", any)?.GetValue(patch) is byte[] old && old.AsSpan().SequenceEqual(Through))
                    asGame!.CopyTo(old, 0);
                off |= patch.GetType().GetProperty("IsEnabled", any)?.GetValue(patch) is true;
            } catch(Exception ex) { Log.Warning($"[cammy] its camera collision couldn't be read ({ex})"); }
        return off;
    }
}
