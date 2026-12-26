using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

// A group without a DPS: pairs you've added (or who added you) - nothing in anything, just together: each one's shots
// land on the others, however far (within sight), each one's climax shown to the others. Till it's cleared, or you
// leave the area. Sent: who you added.
internal sealed class CumGroup(Settings config, Dictionary<string, RemotePlayer> remotes, Func<nint, RemotePlayer?> RemoteFor, Func<nint, bool> TouchRefused, Func<string, bool> PairTouchAllowed,
    Func<nint, string> IdentOf, Func<nint, string> NameOf, Func<nint, bool> ObjectAlive, Func<bool> notHere) {
    internal readonly HashSet<string> cumGroup = new();   // (the pairs you added: by who they are)
    internal volatile nint[] cumGroupActors = Array.Empty<nint>();   // (everyone grouped with you who's around now - the UI's, read by the bone update)
    private ushort cumGroupTerritory;
    private const float CumGroupWithin = 30f;

    internal int CumGroupCount => cumGroupActors.Length;
    internal bool CumGroupHas(nint actor) => actor != 0 && Array.IndexOf(cumGroupActors, actor) >= 0;

    /// <summary>Your target into the group - or out of it again.</summary>
    internal void CumGroupToggle() {
        if(SelfLalafell || notHere()) { Say("[Slappy & Grabby] not here."); return; }
        if(Targets.Target is not { } target || RemoteFor(target.Address) is not { } remote || remote.Owner == 0) { Say("[Slappy & Grabby] target a pair first."); return; }
        if(DrawnLalafell(remote.Owner)) return;
        var ident = IdentOf(remote.Owner);
        if(ident.Length == 0) return;
        if(cumGroup.Remove(ident)) Say($"[Slappy & Grabby] {NameOf(remote.Owner)} is out of your group.");
        else if(TouchRefused(remote.Owner)) Say($"[Slappy & Grabby] {NameOf(remote.Owner)} has Touch off for you - nothing of yours lands on them.");
        else { cumGroup.Add(ident); Say($"[Slappy & Grabby] {NameOf(remote.Owner)} is in your group - no DPS needed: you can come on each other."); }
    }

    internal void CumGroupClear() {
        if(cumGroup.Count == 0) return;
        cumGroup.Clear();
        Say("[Slappy & Grabby] your group's cleared.");
    }

    /// <summary>(Every frame, UI) who's grouped with you and around: the ones you added, the ones who added you.</summary>
    internal void UpdateCumGroup() {
        var territory = (ushort)Client.TerritoryType;
        if(territory != cumGroupTerritory) { cumGroupTerritory = territory; cumGroup.Clear(); }
        if(SelfActor() is not { } self || SelfLalafell || !config.Enabled || !Root(self.Address, out var mine, out _, out _)) { if(cumGroupActors.Length > 0) cumGroupActors = Array.Empty<nint>(); return; }
        List<nint>? now = null;
        var me = Presence.MyIdent();
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || !ObjectAlive(remote.Owner)) continue;
            if(TouchRefused(remote.Owner) || !PairTouchAllowed(remote.Uid)) continue;   // (Touch off, either way: not together)
            // (yours are kept by who they are - the remotes by their sync id: looked up by theirs, it never matched, and only
            // the ones who'd added you were in it)
            var added = cumGroup.Count > 0 && cumGroup.Contains(IdentOf(remote.Owner));
            if(!added && !(me.Length > 0 && remote.CumGroup is { } theirs && Array.IndexOf(theirs, me) >= 0)) continue;
            if(DrawnLalafell(remote.Owner) || !Root(remote.Owner, out var at, out _, out _) || Vector3.Distance(mine, at) > CumGroupWithin) continue;
            (now ??= new()).Add(remote.Owner);
        }
        if(now == null) { if(cumGroupActors.Length > 0) cumGroupActors = Array.Empty<nint>(); }
        else if(!now.SequenceEqual(cumGroupActors)) cumGroupActors = now.ToArray();
    }

    internal string CumGroupState() {
        if(cumGroup.Count == 0 || SelfLalafell) return string.Empty;
        var safe = cumGroup.Where(i => i.Length is > 0 and <= 128 && i.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '+' or '/' or '=')).Take(16).ToArray();
        // ("cgr": "cg" is the cage's too - a group of 8 or 9 read as a cage threw, and the rest of the message was lost)
        return safe.Length == 0 ? string.Empty : ",\"cgr\":[" + string.Join(",", safe.Select(i => "\"" + i + "\"")) + "]";
    }

    internal static void ReceiveCumGroup(RemotePlayer remote, System.Text.Json.JsonElement d) {
        remote.CumGroup = null;
        // (an older version sends it as "cg" - a cage's numbers there aren't names, and are passed over)
        if(!(d.TryGetProperty("cgr", out var cg) || d.TryGetProperty("cg", out cg)) || cg.ValueKind != System.Text.Json.JsonValueKind.Array || cg.GetArrayLength() is 0 or > 16) return;
        var list = new List<string>();
        foreach(var one in cg.EnumerateArray()) if(one.ValueKind == System.Text.Json.JsonValueKind.String && one.GetString() is { Length: > 0 and <= 128 } s) list.Add(s);
        if(list.Count > 0) remote.CumGroup = list.ToArray();
    }
}
