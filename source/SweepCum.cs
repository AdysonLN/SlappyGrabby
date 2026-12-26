using System;
using System.Collections.Generic;
using System.Numerics;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// Sweeping it up: whoever does the /sweep emote - you, a pair, an actor of yours - clears the cum lying on the floor within
// a metre of them (not what's on anyone's body). On each screen that sees them sweep - nothing sent: a pair's sweeping is
// seen where they stand like any emote. A pair's puddle swept here isn't put back by what they send for a while.
/// <param name="actors">Yours: whom you've made, and may have sweep.</param>
/// <param name="sweepFloor">What's lying within that far of there gone. False: nothing was.</param>
internal sealed class Sweeps(Dictionary<string, RemotePlayer> remotes, Func<nint[]> actors, Func<Vector3, float, bool> sweepFloor) {
    private const float SweepReach = 1f;
    private const double SweptRemembered = 300;   // (s: a pair's puddle sent again in a spot swept - left off this long)
    private HashSet<uint>? sweepTimelines;
    private double sweepCheckedAt;
    private readonly SweptSpots sweptSpots = new(SweepReach, SweptRemembered);
    private readonly Dictionary<nint, double> sweepingSince = ByAddress.Map<double>();
    private const double SweepStartsAfter = 1.2, SweepWidensFor = 1.5;   // (s: the broom's going first - then out from the feet to a metre)

    /// <summary>The sweep emote's animations (its start and its loop).</summary>
    internal HashSet<uint> SweepTimelines() {
        if(sweepTimelines != null) return sweepTimelines;
        var set = new HashSet<uint>();
        try {
            foreach(var row in Data.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>())
                if(row.Key.ExtractText() is "emote_sp/sp32_loop" or "emote_sp/sp32_start") set.Add(row.RowId);
        } catch(Exception e) { Log.Warning($"[sweep] couldn't read the animation names: {e}"); }
        return sweepTimelines = set;
    }

    /// <summary>Doing the sweep emote now.</summary>
    private unsafe bool Sweeping(nint who) {
        if(who == 0 || !Presence.Has(who)) return false;
        var ids = SweepTimelines();
        if(ids.Count == 0) return false;
        var timeline = &((GameCharacter*)who)->Timeline;
        return ids.Contains(timeline->BaseOverride) || ids.Contains(timeline->TimelineSequencer.TimelineIds[0]);
    }

    /// <summary>(The bone update, with the kept cum) a few times a second: anyone sweeping - the floor round them cleared.</summary>
    internal void UpdateSweeping(double now) {
        if(now - sweepCheckedAt < 0.25) return;
        sweepCheckedAt = now;
        using var lent = Spare.Set(out HashSet<nint> who);
        if(SelfActor() is { } self) who.Add(self.Address);
        foreach(var remote in remotes.Values) if(remote.Owner != 0) who.Add(remote.Owner);
        foreach(var actor in actors()) who.Add(actor);
        foreach(var sweeper in who) {
            if(!Sweeping(sweeper) || !Root(sweeper, out var at, out _, out _)) { sweepingSince.Remove(sweeper); continue; }
            if(!sweepingSince.TryGetValue(sweeper, out var since)) sweepingSince[sweeper] = since = now;
            // (a moment in, once the broom's going: from round the feet out to a metre, as it's swept)
            var into = now - since - SweepStartsAfter;
            if(into < 0) continue;
            var reach = SweepReach * (float)Math.Clamp(0.25 + 0.75 * into / SweepWidensFor, 0, 1);
            if(sweepFloor(at, reach) && LoggingOn) Log.Trace("sweep", $"{sweeper:X} swept the floor at {at.X:0.0},{at.Z:0.0} ({reach:0.00} m round)");
            if(reach < SweepReach) continue;
            sweptSpots.Add(at, now);
        }
        foreach(var gone in sweepingSince.Keys) if(!who.Contains(gone)) sweepingSince.Remove(gone);
    }

    /// <summary>Swept a little while ago (a pair's puddle sent for here: not put back).</summary>
    internal bool SweptHere(Vector3 at) => sweptSpots.Here(at, clock.Elapsed.TotalSeconds);
}
