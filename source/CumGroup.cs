using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace GrabbySlappy;

// A group without a DPS: pairs you've added (or who added you) - nothing in anything, just together: each one's shots
// land on the others, however far (within sight), each one's climax shown to the others. Till it's cleared, or you
// leave the area. Sent: who you added.
/// <param name="mine">Yours, always.</param>
internal sealed class CumGroup(Settings mine, Dictionary<string, RemotePlayer> remotes, CumGroup.Needs needs) {
    /// <summary>What's asked of somebody, and of where you are.</summary>
    internal sealed class Needs {
        /// <summary>The pair somebody is, or is a copy of.</summary>
        internal required Func<nint, RemotePlayer?> Pair { get; init; }
        /// <summary>They have Touch off for you.</summary>
        internal required Func<nint, bool> Refused { get; init; }
        /// <summary>You have it on for them.</summary>
        internal required Func<string, bool> Allowed { get; init; }
        internal required Func<nint, string> Ident { get; init; }
        internal required Func<nint, string> Name { get; init; }
        /// <summary>In a duty.</summary>
        internal required Func<bool> NotHere { get; init; }
    }

    private const float Within = 30f;
    private readonly HashSet<string> added = new();   // (the pairs you added: by who they are)
    private volatile nint[] around = [];              // (everyone grouped with you who's around now - the UI's, read by the bone update)
    private ushort territory;

    /// <summary>How many you've added, there or not.</summary>
    internal int Added => added.Count;
    /// <summary>Everyone grouped with you who's around now.</summary>
    internal nint[] Around => around;
    internal bool Has(nint actor) => actor != 0 && Array.IndexOf(around, actor) >= 0;

    /// <summary>Your target into the group - or out of it again.</summary>
    internal void Toggle() {
        if(SelfLalafell || needs.NotHere()) { Say("[Slappy & Grabby] not here."); return; }
        if(Targets.Target is not { } target || needs.Pair(target.Address) is not { } remote || remote.Owner == 0) { Say("[Slappy & Grabby] target a pair first."); return; }
        if(DrawnLalafell(remote.Owner)) return;
        var ident = needs.Ident(remote.Owner);
        if(ident.Length == 0) return;
        if(added.Remove(ident)) Say($"[Slappy & Grabby] {needs.Name(remote.Owner)} is out of your group.");
        else if(needs.Refused(remote.Owner)) Say($"[Slappy & Grabby] {needs.Name(remote.Owner)} has Touch off for you - nothing of yours lands on them.");
        else { added.Add(ident); Say($"[Slappy & Grabby] {needs.Name(remote.Owner)} is in your group - no DPS needed: you can come on each other."); }
    }

    internal void Clear() {
        if(added.Count == 0) return;
        added.Clear();
        Say("[Slappy & Grabby] your group's cleared.");
    }

    /// <summary>(Every frame, UI) who's grouped with you and around: the ones you added, the ones who added you.</summary>
    internal void Update() {
        var here = (ushort)Client.TerritoryType;
        if(here != territory) { territory = here; added.Clear(); }
        if(SelfActor() is not { } self || SelfLalafell || !mine.Enabled || !Root(self.Address, out var you, out _, out _)) { around = []; return; }
        using var lent = Spare.List(out List<nint> now);
        var me = Presence.MyIdent();
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || !Presence.Has(remote.Owner)) continue;
            if(needs.Refused(remote.Owner) || !needs.Allowed(remote.Uid)) continue;   // (Touch off, either way: not together)
            // (yours are kept by who they are - the remotes by their sync id: looked up by theirs, it never matched, and only
            // the ones who'd added you were in it)
            var yours = added.Count > 0 && added.Contains(needs.Ident(remote.Owner));
            if(!yours && !(me.Length > 0 && remote.Climax.CumGroup is { } theirs && Array.IndexOf(theirs, me) >= 0)) continue;
            if(DrawnLalafell(remote.Owner) || !Root(remote.Owner, out var at, out _, out _) || Vector3.Distance(you, at) > Within) continue;
            now.Add(remote.Owner);
        }
        around = Spare.Same(around, now);
    }

    internal string State() {
        if(added.Count == 0 || SelfLalafell) return string.Empty;
        var safe = added.Where(i => i.Length is > 0 and <= 128 && i.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '+' or '/' or '=')).Take(16).ToArray();
        // ("cgr": "cg" is the cage's too - a group of 8 or 9 read as a cage threw, and the rest of the message was lost)
        return safe.Length == 0 ? string.Empty : ",\"cgr\":[" + string.Join(",", safe.Select(i => "\"" + i + "\"")) + "]";
    }

    internal static void Receive(RemotePlayer remote, JsonElement d) {
        remote.Climax.CumGroup = null;
        // (an older version sends it as "cg" - a cage's numbers there aren't names, and are passed over)
        if(!(d.TryGetProperty("cgr", out var cg) || d.TryGetProperty("cg", out cg)) || cg.ValueKind != JsonValueKind.Array || cg.GetArrayLength() is 0 or > 16) return;
        var list = new List<string>();
        foreach(var one in cg.EnumerateArray()) if(one.ValueKind == JsonValueKind.String && one.GetString() is { Length: > 0 and <= 128 } s) list.Add(s);
        if(list.Count > 0) remote.Climax.CumGroup = list.ToArray();
    }
}
