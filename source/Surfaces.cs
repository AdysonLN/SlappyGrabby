using System;
using System.Numerics;

namespace GrabbySlappy;

// Where the cum lands: the height the game has whoever it came from standing at - their dot, heels and animations not
// counted. Up on a bed, the bed; on the floor, the floor. Their dot not known: the world's floor under it.
/// <summary>Used by name alone (Globals.cs).</summary>
internal static class CumFloors {
    internal static float CumFloor(Vector3 spot, nint who) => CumFloor(spot, who, out _);

    /// <summary>The same - and why (for /slappy test floor).</summary>
    internal static unsafe float CumFloor(Vector3 spot, nint who, out string why) {
        if(who != 0 && Presence.Has(who)) {
            var dot = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->Position.Y;
            if(float.IsFinite(dot) && dot <= spot.Y + 0.05f) {
                why = $"where they stand ({dot:0.00})";
                if(LoggingOn) Log.Debug($"[cum floor] spot {spot.Y:0.00} -> their dot {dot:0.00}");
                return dot;
            }
        }
        var found = FloorUnder(spot, spot.Y - 1.55f) is { } y && y <= spot.Y + 0.01f ? y : spot.Y - 1f;
        why = $"no dot - the world's floor ({found:0.00})";
        return found;
    }
}
