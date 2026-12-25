using System;
using System.Collections.Generic;
using System.Numerics;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// Sweeping it up: whoever does the /sweep emote - you, a pair, an actor of yours - clears the cum lying on the floor within
// a metre of them (not what's on anyone's body). On each screen that sees them sweep - nothing sent: a pair's sweeping is
// seen where they stand like any emote. A pair's puddle swept here isn't put back by what they send for a while.
public sealed partial class Plugin {
    private const float SweepReach = 1f;
    private const double SweptRemembered = 300;   // (s: a pair's puddle sent again in a spot swept - left off this long)
    private HashSet<uint>? sweepTimelines;
    private double sweepCheckedAt;
    private readonly List<(Vector3 At, double Until)> sweptSpots = new();
    private readonly Dictionary<nint, double> sweepingSince = ByAddress.Map<double>();
    private const double SweepStartsAfter = 1.2, SweepWidensFor = 1.5;   // (s: the broom's going first - then out from the feet to a metre)

    /// <summary>The sweep emote's animations (its start and its loop).</summary>
    private HashSet<uint> SweepTimelines() {
        if(sweepTimelines != null) return sweepTimelines;
        var set = new HashSet<uint>();
        try {
            foreach(var row in Data.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>())
                if(row.Key.ExtractText() is "emote_sp/sp32_loop" or "emote_sp/sp32_start") set.Add(row.RowId);
        } catch(Exception e) { Log.Warning($"[sweep] couldn't read the animation names: {e.Message}"); }
        return sweepTimelines = set;
    }

    /// <summary>Doing the sweep emote now.</summary>
    private unsafe bool Sweeping(nint who) {
        if(who == 0 || !ObjectAlive(who)) return false;
        var ids = SweepTimelines();
        if(ids.Count == 0) return false;
        var timeline = &((GameCharacter*)who)->Timeline;
        return ids.Contains(timeline->BaseOverride) || ids.Contains(timeline->TimelineSequencer.TimelineIds[0]);
    }

    /// <summary>(The bone update, with the kept cum) a few times a second: anyone sweeping - the floor round them cleared.</summary>
    private void UpdateSweeping(double now) {
        if(now - sweepCheckedAt < 0.25) return;
        sweepCheckedAt = now;
        sweptSpots.RemoveAll(s => now >= s.Until);
        var who = new HashSet<nint>();
        if(SelfActor() is { } self) who.Add(self.Address);
        foreach(var remote in remotes.Values) if(remote.Owner != 0) who.Add(remote.Owner);
        foreach(var actor in actorAddresses) who.Add(actor);
        foreach(var sweeper in who) {
            if(!Sweeping(sweeper) || !Root(sweeper, out var at, out _, out _)) { sweepingSince.Remove(sweeper); continue; }
            if(!sweepingSince.TryGetValue(sweeper, out var since)) sweepingSince[sweeper] = since = now;
            // (a moment in, once the broom's going: from round the feet out to a metre, as it's swept)
            var into = now - since - SweepStartsAfter;
            if(into < 0) continue;
            var reach = SweepReach * (float)Math.Clamp(0.25 + 0.75 * into / SweepWidensFor, 0, 1);
            if(SweepFloor(at, reach) && LoggingOn) Log.Warning($"[sweep] {sweeper:X} swept the floor at {at.X:0.0},{at.Z:0.0} ({reach:0.00} m round)");
            if(reach < SweepReach) continue;
            if(sweptSpots.Count > 32) sweptSpots.RemoveAt(0);
            sweptSpots.Add((at, now + SweptRemembered));
        }
        foreach(var gone in new List<nint>(sweepingSince.Keys)) if(!who.Contains(gone)) sweepingSince.Remove(gone);
    }

    /// <summary>The cum lying on the floor within <paramref name="reach"/> of here - gone (true: something was).</summary>
    private bool SweepFloor(Vector3 at, float reach) {
        bool Near(Vector3 p) => new Vector2(p.X - at.X, p.Z - at.Z).Length() <= reach && MathF.Abs(p.Y - at.Y) < 1.5f;
        var gone = new HashSet<object>();
        List<string>? empty = null;
        foreach(var (key, group) in keptGroups) {
            if(group.Owner != 0) continue;   // (on a body: not swept)
            foreach(var b in group.Blobs) if(Near(b.Centre)) gone.Add(b);
            foreach(var s in group.Strands) if(Array.Exists(s.P, p => p.State == 3 && Near(p.At))) gone.Add(s);
            group.Blobs.RemoveAll(b => gone.Contains(b));
            group.Strands.RemoveAll(s => gone.Contains(s));
            if(group.Blobs.Count == 0 && group.Strands.Count == 0) (empty ??= new()).Add(key);
        }
        if(empty != null) foreach(var key in empty) keptGroups.Remove(key);
        if(gone.Count > 0) keptOrder.RemoveAll(e => gone.Contains(e.Item));
        var flood = floodPools.RemoveAll(p => Near(p.At));
        return gone.Count > 0 || flood > 0;
    }

    /// <summary>Swept a little while ago (a pair's puddle sent for here: not put back).</summary>
    private bool SweptHere(Vector3 at) {
        foreach(var (spot, _) in sweptSpots)
            if(new Vector2(spot.X - at.X, spot.Z - at.Z).Length() <= SweepReach && MathF.Abs(spot.Y - at.Y) < 1.5f) return true;
        return false;
    }
}
