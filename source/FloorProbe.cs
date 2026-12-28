using System;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

/// <summary>What's under a character, as the game keeps it in the movement part of one (seen walking in and out of water): in shallow
/// water 0x598 goes 7004 -> 3C0D, 0x5A8 is the water's surface height and 0x5AC is 1. Nobody names these, so they're written on the game
/// version they're known for only: on another one they may be something else.</summary>
internal static class FloorWords {
    private static readonly int[] Offsets = { 0x598, 0x5A8, 0x5AC };
    // (which one they were found on wasn't written down: this is the one of the day this check was made, on which they lie in the
    // character's MoveController still. After an update: walk a copy into shallow water, its steps splash - then the new one goes here)
    internal const string KnownOn = "2026.11.25.0000.0000";
    private static bool? known;

    /// <summary>Whether this is that version: asked once, and told in the log if it isn't.</summary>
    internal static bool Known(Func<string> version) {
        if(known is { } asked) return asked;
        var now = "one that can't be read";
        try { now = version(); } catch(Exception) { }
        known = now == KnownOn;
        if(known == false) Log.Warning($"[floor] the game is {now}, what's under a character is known for {KnownOn}: copies keep the footsteps of where they were made");
        return known.Value;
    }

    internal static unsafe void Copy(nint from, nint to) {
        foreach(var offset in Offsets) *(uint*)(to + offset) = *(uint*)(from + offset);
    }
}

// What a copy stands on (road / shallow water: the footstep sound), given to it from the real one.
internal sealed partial class Companions {
    // A copy has no movement of its own, so it kept what it had where it was made (road footsteps in water) - given the real one's every frame.
    internal unsafe void CopyFloorToCopies() {
        var self = Objects.LocalPlayer;
        foreach(var c in npcClones) {
            if(!c.Own.There || !FloorWords.Known(() => Data.GameData.Repositories["ffxiv"].Version)) continue;
            // beside you (walking together): from you - it steps in when you do (the real one, another player, is drawn
            // where the server last said - a second or so behind); further off: from the real one, if there is one
            var copyAt = ((GameObjectStruct*)c.Clone)->Position;
            var besideYou = self != null && MathF.Sqrt(MathF.Pow(copyAt.X - self.Position.X, 2) + MathF.Pow(copyAt.Z - self.Position.Z, 2)) < 2f;
            var from = besideYou ? self!.Address : c.Pair && c.Original != 0 && OriginalAlive(c) ? c.Original : self?.Address ?? 0;
            if(from == 0) continue;
            FloorWords.Copy(from, c.Clone);
        }
    }
}
