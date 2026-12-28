using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>What Customize+ and others did to whoever we posed, measured after they're drawn (UpdateDelta).</summary>
internal sealed class DrawnDeltas {
    private readonly HashSet<nint> deltaAlive = new();

    // (the list is made on the render side: a character in it may have gone since - only ones still there are read,
    // reading a gone one's skeleton crashed the game)
    internal void Update() {
        if(Followed.Count == 0) return;
        var alive = deltaAlive;
        alive.Clear();
        foreach(var obj in Objects) alive.Add(obj.Address);
        foreach(var actor in Followed) if(alive.Contains(actor) && DeltaDue(actor)) UpdateDelta(actor);
    }

    /// <summary>Whether to measure what Customize+ & co did to this one this frame: not while they're far off or off the
    /// screen (nothing of theirs is posed by it then); otherwise every frame - measured every other frame, the bones
    /// "as drawn" were a frame old on the frames between, and a held arm some way off flicked between two poses.</summary>
    private static bool DeltaDue(nint actor) {
        if(Client.IsGPosing || actor == (SelfActor()?.Address ?? 0)) return true;
        return !FarFromCamera(actor, 25f);
    }
}
