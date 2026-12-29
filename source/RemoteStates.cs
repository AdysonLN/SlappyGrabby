using System.Collections.Generic;
using System.Text.Json;

namespace GrabbySlappy;

/// <summary>Pairs come with their first state and go again: whoever keeps something of theirs lets go of it here.</summary>
internal sealed class RemoteStates(Pairs pairs, StateIn stateIn, Consents consents, KeptFluidSync keptFluidSync, Following following, Props props, PropWords propWords, Holds holds) {
    /// <summary>What a pair says of themselves (<paramref name="d"/>: the state in their message).</summary>
    internal void Take(string uid, nint owner, JsonElement d) {
        if(pairs.ByCode.TryGetValue(uid, out var previous) && previous.BoundActor != 0 && previous.BoundActor != owner)
            Drop(uid);
        var back = !pairs.ByCode.TryGetValue(uid, out var remote);
        if(back) pairs.ByCode[uid] = remote = new RemotePlayer { Uid = uid };
        remote!.BoundActor = owner;
        remote.Ident = pairs.IdentOf(owner);
        if(back) consents.OnceAgain(uid, remote);   // (gone for a moment only: ConsentRules.cs)
        stateIn.Read(remote, d);
    }

    /// <summary>They've started again: they have nothing of yours any more, the props neither.</summary>
    internal void Restarted(string uid) => propWords.NewSession(uid);

    /// <summary>A pair left, unpaired or went elsewhere: their hands let go.</summary>
    internal void Drop(string uid) {
        if(!pairs.ByCode.Remove(uid, out var remote)) return;
        Log.Event("sync", $"{APair(uid)} dropped: their holds let go");
        consents.DropConsent(uid, remote);
        remote.Soft.PenisSoftTransfer = false;   // (their copy in GPose still goes by this one)
        keptFluidSync.Forget(uid);   // (gone and back between two sends - a reconnect, a new body: new to you all the same - CumKeepSync.cs)
        following.Forget(uid);
        foreach(var item in props.All) item.Refused?.Remove(uid);
        LetGo(remote);
    }

    internal void DropAll() {
        foreach(var uid in new List<string>(pairs.ByCode.Keys)) Drop(uid);
    }

    internal void LetGo(RemotePlayer remote) {
        foreach(var hold in remote.Hands) LetGo(hold);
        remote.ClearOwner();
    }

    internal void LetGo(HandHold? hold) {
        if(hold == null || hold.Releasing) return;
        // (a part you're still pulling doesn't spring back with their hand)
        hold.LetGo(hold.Away || holds.HandOn(holds.ActingNow.Hands, hold.Actor, hold.Zone) != null ? HandRelease.SharedPart : HandRelease.LastHand);
    }
}
