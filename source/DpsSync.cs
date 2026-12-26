using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace GrabbySlappy;

/// <summary>Which spots and links a pair sees, including what was refused and what's still being asked.</summary>
internal sealed class DpsSync(Dictionary<string, RemotePlayer> remotes, Consents consents, Func<nint, string> identOf, DpsSession dps) {
    internal void State(StringBuilder text, Settings config) {
        if(config.DpsOn && !SelfLalafell && config.DpsHoles is { Length: 3 } holes && Array.Exists(holes, static h => h is { Set: true })) {
            text.Append(",\"dph\":[");
            for(var i = 0; i < 3; i++) {
                if(i > 0) text.Append(',');
                var h = holes[i];
                if(h is not { Set: true }) { text.Append('0'); continue; }
                text.Append('[').Number(h.At.X).Append(',').Number(h.At.Y).Append(',').Number(h.At.Z).Append(',')
                    .Number(h.Way.X).Append(',').Number(h.Way.Y).Append(',').Number(h.Way.Z).Append(',')
                    .Number(h.InOut).Append(',').Number(h.Tilt).Append(',').Number(h.Turn).Append(',')
                    .Number(h.Inside.X).Append(',').Number(h.Inside.Y).Append(',').Number(h.Inside.Z).Append(',')
                    .Number(h.MidAlong).Append(',').Number(h.Mid.X).Append(',').Number(h.Mid.Y).Append(',').Number(h.Mid.Z).Append(']');
            }
            text.Append(']');
        }
        // (each spot's start nudged - on its own, so a pair on an older version still takes the rest)
        if(config.DpsOn && !SelfLalafell && config.DpsHoles is { Length: 3 } nudged && Array.Exists(nudged, static h => h is { Set: true } && h.StartBy != Vector3.Zero)) {
            text.Append(",\"dps2\":[");
            for(var i = 0; i < 3; i++) {
                var by = nudged[i] is { Set: true } h ? h.StartBy : Vector3.Zero;
                text.Append(i > 0 ? ",[" : "[").Number(by.X).Append(',').Number(by.Y).Append(',').Number(by.Z).Append(']');
            }
            text.Append(']');
        }
        // (yours going: the first as it always went - and all of them, for those on this version)
        if(dps.FirstSent is var first and >= 0) {
            One(text.Append(",\"dp\":"), dps.RequestAt(first));
            var all = new StateList(text, "dpm");
            for(var i = first; i < dps.Count; i++) if(dps.RequestAt(i) is { To.Length: > 0 } m) One(all.Next(), m);
            all.End();
            // (of those: on the butthole - on its own, so a pair on an older version still takes the rest)
            var anal = new StateList(text, "dpa");
            for(var i = first; i < dps.Count; i++) if(dps.RequestAt(i) is { To.Length: > 0, Anal: true } m) One(anal.Next(), m);
            anal.End();
        }
        static void One(StringBuilder text, (string To, int Hole, bool Bottom, bool Anal) m) => text.Append("[\"").Append(m.To).Append("\",").Append(m.Hole).Append(',').Append(m.Bottom ? 1 : 0).Append(']');
        // (pairs' links with you someone else is in the way of - in that spot of yours, or with your shaft: turned away,
        // their game ends it, saying so; with nothing else of theirs going with you, told no as well - a game on an older
        // version ends the ask)
        var me = Presence.MyIdent();
        bool AllAway(RemotePlayer remote) {
            var with = false;
            foreach(var (to, hole, bottom) in remote.Dps.Links) {
                if(to != me) continue;
                if(!dps.TurnedAway(remote, hole, bottom)) return false;
                with = true;
            }
            return with;
        }
        // (whom you've just said no to - or turned away: their game ends the ask)
        var no = new StateList(text, "dpn");
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && DpsAsksMe(remote, me) && (consents.DpsToldNo(remote.Uid) || AllAway(remote)) && identOf(remote.Owner) is { Length: > 0 } ident)
                no.Name(ident);
        no.End();
        // (whom you've said yes to, of those asking now)
        var yes = new StateList(text, "dpk");
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && DpsAsksMe(remote, me, true) && !AllAway(remote) && identOf(remote.Owner) is { Length: > 0 } ident) yes.Name(ident);
        yes.End();
        // (...and what of theirs you're still being asked about)
        var waits = new StateList(text, "dpw");
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || !DpsAsksMe(remote, me, true) || AllAway(remote) || identOf(remote.Owner) is not { Length: > 0 } ident) continue;
            foreach(var (to, hole, bottom) in remote.Dps.Links) if(to == me && !consents.DpsAcceptedFor(remote, hole, bottom)) Spot(waits.Next(), ident, hole, bottom);
        }
        waits.End();
        var away = new StateList(text, "dpt");
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || !DpsAsksMe(remote, me) || identOf(remote.Owner) is not { Length: > 0 } ident) continue;
            foreach(var (to, hole, bottom) in remote.Dps.Links) if(to == me && dps.TurnedAway(remote, hole, bottom)) Spot(away.Next(), ident, hole, bottom);
        }
        away.End();
        static void Spot(StringBuilder text, string ident, int hole, bool bottom) => text.Append("[\"").Append(ident).Append("\",").Append(hole).Append(bottom ? ",1]" : "]");
    }

    /// <summary>Something of theirs is with you.</summary>
    /// <param name="accepted">...that you've said yes to.</param>
    private bool DpsAsksMe(RemotePlayer remote, string me, bool accepted = false) {
        foreach(var (to, hole, bottom) in remote.Dps.Links) if(to == me && (!accepted || consents.DpsAcceptedFor(remote, hole, bottom))) return true;
        return false;
    }

    internal static void Receive(RemotePlayer remote, JsonElement d) {
        var side = remote.Dps;
        side.Links.Clear();
        side.Accepts.Clear();
        side.Denies.Clear();
        side.Taken.Clear();
        side.Waits.Clear();
        for(var i = 0; i < 3; i++) side.Holes[i] = null;
        if(d.TryGetProperty("dph", out var holes) && holes.ValueKind == JsonValueKind.Array && holes.GetArrayLength() == 3)
            for(var i = 0; i < 3; i++) {
                var h = holes[i];
                if(h.ValueKind != JsonValueKind.Array || h.GetArrayLength() != 16 || Vec(h, 0, 16) is not { } at || Vec(h, 3, 16) is not { } way || Vec(h, 9, 16) is not { } insideBy ||
                   Vec(h, 13, 16) is not { } midBy || Finite(h[12]) is not { } midAlong) continue;
                if(Finite(h[6]) is not { } inOut || Finite(h[7]) is not { } tilt || Finite(h[8]) is not { } turn) continue;
                // (every number from a pair: in range, or the spot isn't taken)
                if(at.Length() > 1.5f || way.LengthSquared() < 0.25f || way.LengthSquared() > 4f) continue;
                side.Holes[i] = new DpsHole { Set = true, At = at, Way = Vector3.Normalize(way), InOut = Math.Clamp(inOut, -0.1f, 0.1f), Tilt = Math.Clamp(tilt, -60f, 60f), Turn = Math.Clamp(turn, -60f, 60f),
                    Inside = Vector3.Clamp(insideBy, new Vector3(-0.3f), new Vector3(0.3f)),
                    MidAlong = Math.Clamp(midAlong, 0.05f, 0.95f), Mid = Vector3.Clamp(midBy, new Vector3(-0.3f), new Vector3(0.3f)) };
            }
        if(d.TryGetProperty("dps2", out var starts) && starts.ValueKind == JsonValueKind.Array && starts.GetArrayLength() == 3)
            for(var i = 0; i < 3; i++)
                if(side.Holes[i] is { } h && starts[i].ValueKind == JsonValueKind.Array && starts[i].GetArrayLength() == 3 && Vec(starts[i], 0, 3) is { } by)
                    h.StartBy = Vector3.Clamp(by, new Vector3(-0.1f), new Vector3(0.1f));
        static bool Link(JsonElement dp, out (string To, int Hole, bool Bottom) link) {
            link = default;
            if(dp.ValueKind != JsonValueKind.Array || dp.GetArrayLength() is not (2 or 3) || dp[0].ValueKind != JsonValueKind.String ||
               dp[1].ValueKind != JsonValueKind.Number || !dp[1].TryGetInt32(out var which) || which is < 0 or > 5 || dp[0].GetString() is not { Length: > 0 and <= 96 } to) return false;
            link = (to, which, dp.GetArrayLength() == 3 && dp[2].ValueKind == JsonValueKind.Number && dp[2].TryGetInt32(out var role) && role == 1);
            return true;
        }
        if(d.TryGetProperty("dpm", out var many) && many.ValueKind == JsonValueKind.Array) {
            foreach(var one in many.EnumerateArray()) if(side.Links.Count < 6 && Link(one, out var link) && !side.Links.Contains(link)) side.Links.Add(link);
        } else if(d.TryGetProperty("dp", out var dp) && Link(dp, out var link)) side.Links.Add(link);
        side.Anal.Clear();
        if(d.TryGetProperty("dpa", out var anal) && anal.ValueKind == JsonValueKind.Array)
            foreach(var one in anal.EnumerateArray()) if(side.Anal.Count < 6 && Link(one, out var analLink) && side.Links.Contains(analLink)) side.Anal.Add(analLink);
        if(!side.Links.Any(l => l.To == Presence.MyIdent())) side.Said.Clear();
        if(d.TryGetProperty("dpn", out var no) && no.ValueKind == JsonValueKind.Array)
            foreach(var one in no.EnumerateArray())
                if(one.ValueKind == JsonValueKind.String && one.GetString() is { Length: > 0 and <= 96 } ident && side.Denies.Count < 8) side.Denies.Add(ident);
        if(d.TryGetProperty("dpk", out var ok) && ok.ValueKind == JsonValueKind.Array)
            foreach(var one in ok.EnumerateArray())
                if(one.ValueKind == JsonValueKind.String && one.GetString() is { Length: > 0 and <= 96 } ident && side.Accepts.Count < 8) side.Accepts.Add(ident);
        if(d.TryGetProperty("dpw", out var waiting) && waiting.ValueKind == JsonValueKind.Array)
            foreach(var one in waiting.EnumerateArray()) if(side.Waits.Count < 32 && Link(one, out var still)) side.Waits.Add(still);
        if(d.TryGetProperty("dpt", out var turned) && turned.ValueKind == JsonValueKind.Array)
            foreach(var one in turned.EnumerateArray())
                if(one.ValueKind == JsonValueKind.Array && one.GetArrayLength() is 2 or 3 && one[0].ValueKind == JsonValueKind.String && one[0].GetString() is { Length: > 0 and <= 96 } awayWho &&
                   one[1].ValueKind == JsonValueKind.Number && one[1].TryGetInt32(out var awayHole) && awayHole is >= 0 and <= 5 && side.Taken.Count < 8)
                    side.Taken.Add((awayWho, awayHole, one.GetArrayLength() == 3 && one[2].ValueKind == JsonValueKind.Number && one[2].TryGetInt32(out var role) && role == 1));
    }
}
