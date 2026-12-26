using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// A pair whose props nobody sees now: too far off, or off the screen. What they're doing goes on - it's where it should be when
// they're back in sight - but no arm's posed for it, no finger, no drink's level, no smoke.
public sealed partial class Plugin {
    private readonly HashSet<nint> rpUnseen = new(), rpUnseenWas = new();
    private const float RpModelsWithin = 66, RpModelsUntil = 80;   // (m: a prop's model kept loaded)

    private bool RpUnseen(nint who) => rpUnseen.Contains(who);

    private void RpLookWho(HashSet<nint> owners) {
        // (further than hands are posed that hold nothing of these. Gone out of sight, they're back a little nearer)
        rpUnseenWas.Clear(); rpUnseenWas.UnionWith(rpUnseen); rpUnseen.Clear();
        foreach(var who in owners) if(FarFromCamera(who, rpUnseenWas.Contains(who) ? RpHandsWithin * .94f : RpHandsWithin)) rpUnseen.Add(who);
    }

    /// <summary>A prop out of sight: its stand-in not shown.</summary>
    private unsafe void RpHide(RpItem item) {
        item.P.Seen = null;                                 // (what goes by how it's drawn doesn't wait for that)
        if(!item.Shown && item.Hidden) return;
        var draw = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject*)RpModelOf((nint)item.P.Owner, item.Slot);
        if(draw == null) return;
        draw->IsVisible = false;
        (item.Shown, item.Hidden) = (false, true);
    }

    /// <summary>How much of the smoke there is, so far off: all of it near by, a third at the end of a room.</summary>
    internal static float RpSmokeShare(Vector3 at) => CameraPosition(out var camera) ? Math.Clamp(1 - (Vector3.Distance(camera, at) - 8) / 24, .3f, 1) : 1;
}
