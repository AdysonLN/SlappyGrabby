using System;

namespace GrabbySlappy;

internal sealed partial class Consents {
    internal record struct PairChoices {
        public Settings.EmotePolicy? PairEmotes, AnimSync;
        public bool? Muted;
        public bool Paused, Hands, Leash, Carry, Lewd, Kiss, Undress, Dps, Touch, Throws, Fluids;
    }

    internal PairChoices ReadChoices(SyncPair? pair, AutoPairPref? pref) => new() {
        PairEmotes = pair != null ? pair.PairEmotes : pref?.PairEmotes,
        AnimSync = pair != null ? pair.AnimSync : pref?.AnimSync,
        Paused = pair?.Paused ?? pref?.Paused ?? false,
        Hands = pair?.HandsOk ?? pref?.HandsOk ?? config.DefHandsOk,
        Leash = pair?.LeashOk ?? pref?.LeashOk ?? config.DefLeashOk,
        Carry = pair?.CarryOk ?? pref?.CarryOk ?? config.DefCarryOk,
        Lewd = pair?.LewdOk ?? pref?.LewdOk ?? false,
        Kiss = pair?.KissOk ?? pref?.KissOk ?? config.DefKissOk,
        Undress = pair?.UndressOk ?? pref?.UndressOk ?? config.DefUndressOk,
        Dps = pair?.DpsOk ?? pref?.DpsOk ?? config.DefDpsOk,
        Touch = pair?.TouchOk ?? pref?.TouchOk ?? config.DefTouchOk,
        Throws = pair?.Throws ?? pref?.Throws ?? config.DefThrows,
        Fluids = pair?.Fluids ?? pref?.Fluids ?? config.DefFluids,
    };

    /// <summary>For an auto pair, return the saved choices so sync can pause the same pair. What's shown may be a copy for a new code.</summary>
    internal AutoPairPref? SetPermissions(SyncPair? pair, string ident, string name, PairChoices value) {
        if(pair != null) {
            if(pair.HandsOk && !value.Hands) HandsUnticked(pair.Uid);
            if(pair.LewdOk && !value.Lewd) LewdUnticked(pair.Uid);
            pair.HandsOk = value.Hands;
            pair.LeashOk = value.Leash;
            pair.CarryOk = value.Carry;
            pair.KissOk = value.Kiss;
            pair.PairEmotes = value.PairEmotes;
            pair.AnimSync = value.AnimSync;
            pair.UndressOk = value.Undress;
            pair.DpsOk = value.Dps;
            pair.TouchOk = value.Touch;
            pair.Throws = value.Throws;
            pair.Fluids = value.Fluids;
            pair.LewdOk = value.Lewd;
            SaidPermissions(APair(pair.Uid), value);
            return null;
        }

        var pref = pairList.AutoPrefMake(ident, name);
        if(pref.LewdOk && !value.Lewd) LewdUnticked(pref.Uid);
        // (what you've changed here is theirs from now on, whatever the Consent tab says later)
        pref.Own = Math.Max(pref.Own, 0) | (pref.HandsOk != value.Hands ? OwnHands : 0) | (pref.LeashOk != value.Leash ? OwnLeash : 0) | (pref.CarryOk != value.Carry ? OwnCarry : 0) |
            (pref.KissOk != value.Kiss ? OwnKiss : 0) | (pref.UndressOk != value.Undress ? OwnUndress : 0) | (pref.DpsOk != value.Dps ? OwnDps : 0) | (pref.TouchOk != value.Touch ? OwnTouch : 0) |
            (pref.Throws != value.Throws ? OwnThrows : 0) | (pref.Fluids != value.Fluids ? OwnFluids : 0);
        pref.HandsOk = value.Hands;
        pref.LeashOk = value.Leash;
        pref.CarryOk = value.Carry;
        pref.KissOk = value.Kiss;
        pref.PairEmotes = value.PairEmotes;
        pref.AnimSync = value.AnimSync;
        pref.UndressOk = value.Undress;
        pref.DpsOk = value.Dps;
        pref.TouchOk = value.Touch;
        pref.Throws = value.Throws;
        pref.Fluids = value.Fluids;
        pref.LewdOk = value.Lewd;
        SaidPermissions(new("an auto-pair", "an auto-pair"), value);
        return pref;
    }

    // (what was ticked: a bug report about one pair often comes down to one of these)
    private static void SaidPermissions(Someone who, PairChoices v) =>
        Log.Act("consent", $"{who} permissions: hands {v.Hands}, leash {v.Leash}, carry {v.Carry}, lewd {v.Lewd}, kiss {v.Kiss}, undress {v.Undress}, DPS {v.Dps}, touch {v.Touch}, thrown items {v.Throws}, fluids {v.Fluids}, emotes {new OurText(v.PairEmotes?.ToString() ?? "default")}, anim sync {new OurText(v.AnimSync?.ToString() ?? "default")}");
}
