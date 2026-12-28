using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace GrabbySlappy;

/// <summary>What everybody's drawn with. Two looks a frame, one per person in half a second. A copy for a reading
/// counts as a look too. On the game's thread, except for the files themselves (tests/SkinKeeper).</summary>
internal sealed class WornLooks {
    internal const long FreshMs = 500;
    internal const int AFrame = 2;

    [Flags]
    internal enum Need : byte { Skin = 1, Ghost = 2, Surface = 4 }

    private readonly Func<nint, ulong> look;
    private readonly Func<long> now;
    private readonly Func<nint, uint> number;
    private readonly Dictionary<nint, (Generation Draw, long At, uint Number)> known = ByAddress.Map<(Generation, long, uint)>();
    private readonly Dictionary<nint, (Need What, uint Number)> wanted = ByAddress.Map<(Need, uint)>();
    private readonly Queue<nint> late = new();   // (in a big crowd the same few had all the looks)
    private int left = AFrame;
    private long next;

    internal WornLooks(Func<nint, ulong> look, Func<long> now, Func<nint, uint> number) {
        (this.look, this.now, this.number) = (look, now, number);
        wanted.EnsureCapacity(Presence.ListSize);
    }

    /// <summary>In the bone update too. Several hands asking for the same body get one turn together.</summary>
    internal void Ask(nint who, Need what) {
        if(who == 0) return;
        var its = number(who);
        if(wanted.TryGetValue(who, out var old) && old.Number == its) what |= old.What;
        wanted[who] = (what, its);
    }

    internal bool Asked(nint who) => wanted.TryGetValue(who, out var one) && one.Number == number(who);

    internal void Take(Action<nint, Need> use) {
        foreach(var (who, one) in wanted) if(one.Number == number(who)) use(who, one.What);
        wanted.Clear();
    }

    internal void Forget(nint who) {
        if(known.Remove(who, out var last)) last.Draw.Invalidate();
        wanted.Remove(who);
    }

    internal void Clear() {
        foreach(var (_, last) in known) last.Draw.Invalidate();
        known.Clear();
        wanted.Clear();
        late.Clear();
    }

    internal void DropMeasures() {
        foreach(var (_, last) in known) last.Draw.DropMeasures();
    }

    // A measurement alone keeps the resolved slots, never the bound meshes. A later grab can bind those slots.
    internal sealed record Prepared(Ape.OutfitInput Input, ModPaths Paths, Ape.OutfitAnswer Measures);

    // Only the same draw can take a reading begun before. Even a change back gets a fresh turn.
    internal sealed class Generation(ulong signature, long turn, long since, int retries = 0) {
        internal const long RestMs = 15_000;   // (a reading that threw does it again: nothing's begun for that draw this long)
        internal const long RetryMs = 4_000;   // (a model's file is there but couldn't be opened: somebody writes it, say. Looked at again after this long)
        internal const int MostRetries = 3;    // (...this many times. Then it's broken)
        private Files? revisions;
        private volatile bool replaced;
        private string? failure;
        private long? failedAt, ghostFailedAt, retryAt;
        internal Prepared? Copy { get; private set; }
        internal Ape.OutfitVersion Version { get; private set; } = new(signature, 0);
        internal string Worn { get; private set; } = signature == 0 ? string.Empty : $"{signature:x}/{turn}";
        internal bool Changed => replaced || revisions is { Changed: true };
        internal void Invalidate() { replaced = true; DropMeasures(); }
        internal bool Matches(ulong signature) {
            if(signature != Version.Draw) Invalidate();
            return !Changed;
        }
        internal void Check() => revisions?.Check();
        internal bool Settled(long now) => now - since >= 100;   // (as in Crowd: a redraw loads one piece at a time)

        internal void DropMeasures() { Copy = null; failure = null; }
        internal void Failed(string reason, long now) => (failure, failedAt) = (reason, now);
        internal void GhostFailed(long now) => ghostFailedAt = now;
        internal bool Rests(long now, bool ghost = false) => now - (ghost ? ghostFailedAt : failedAt) < RestMs;

        /// <summary>Read without a model whose file is there: in use as it is, till the same draw is read again.</summary>
        internal void Incomplete(long now) { if(retries < MostRetries) retryAt ??= now + RetryMs; }
        internal Generation? Retry(long now, long turn) {
            if(!(now >= retryAt)) return null;
            Invalidate();
            return new(signature, turn, now, retries + 1);
        }

        internal Ape.OutfitAnswer Answer(Ape.Outfit? skin, bool hits) {
            if(Changed) return Ape.OutfitAnswer.Pending;
            if(skin != null) {
                var answer = Ape.OutfitAnswer.Ready(Version, skin);
                if(answer.Version == Version) return answer;
                Invalidate();
                return Ape.OutfitAnswer.Pending;
            }
            if(failure is { } why) {
                failure = null;   // (the crowd times the next try)
                return Ape.OutfitAnswer.Failed(Version, why);
            }
            return !hits && Copy != null ? Copy.Measures : Ape.OutfitAnswer.Pending;
        }

        // Keep only the version after eviction. A later binding must still describe the same input.
        internal bool Accept(Files files, Ape.OutfitVersion version, Prepared? copy = null) {
            if(Changed || files.Changed || version.Draw != Version.Draw || version.Files != files.Revision || version.Content == 0) return false;
            if(revisions != null && Version != version) { Invalidate(); return false; }
            if(revisions == null) {
                revisions = files;
                Version = version;
                Worn = version.Content.ToString("x16");
            }
            Copy = copy;
            failure = null;
            failedAt = null;
            return true;
        }
    }

    internal Generation? Known(nint who) =>
        Seen(who, out var last) && !last.Draw.Changed ? last.Draw : null;

    internal bool Current(nint who, Generation draw) => Known(who) == draw;

    // APE takes the previous answer in Update. Check the draw it was reading even inside the half second.
    internal Ape.OutfitVersion ForCrowd(nint who, Generation? reading) {
        if(Of(who) == null || Known(who) is not { } draw) return default;
        if(reading != null && (draw != reading || !draw.Matches(look(who)))) return default;
        return draw.Version;
    }

    /// <summary>Null until there's been a look. Somebody else at the address can't wear what the last one wore.</summary>
    internal string? Of(nint who) {
        var had = Seen(who, out var last) && !last.Draw.Changed;
        if(had && now() - last.At < FreshMs) return last.Draw.Worn;
        if(left > 0) return Look(who, look(who)).Worn;
        if(!late.Contains(who)) late.Enqueue(who);
        return had ? last.Draw.Worn : null;
    }

    private bool Seen(nint who, out (Generation Draw, long At, uint Number) last) {
        if(!known.TryGetValue(who, out last)) return false;
        var its = number(who);
        if(its == 0 || its == last.Number) return true;
        if(last.Number != 0) { last.Draw.Invalidate(); return false; }
        known[who] = last with { Number = its };   // (come since the phase began, as they were looked at)
        return true;
    }

    /// <summary>Use the signature from the copy itself when a reading begins.</summary>
    internal Generation Look(nint who, ulong signature) {
        left--;
        Generation draw;
        if(Seen(who, out var last) && last.Draw.Matches(signature)) {
            draw = last.Draw.Retry(now(), next + 1) ?? last.Draw;
            if(draw != last.Draw) next++;
            draw.Check();
        } else draw = new(signature, ++next, now());
        ByAddress.MakeRoom(known, 256, who);
        known[who] = (draw, now(), number(who));
        return draw;
    }

    internal void Frame() {
        left = AFrame;
        while(left == AFrame && late.TryDequeue(out var who))
            if(!Seen(who, out var last) || last.Draw.Changed || now() - last.At >= FreshMs) Look(who, look(who));
    }

    /// <summary>A mod can replace a file in place, without a redraw. Keep the same two numbers as the reader.
    /// Filled and checked on the reading worker before handing it to the frame. After that only Check's worker looks.</summary>
    internal sealed class Files : IThreadPoolWorkItem {
        private const string Job = "worn files";
        private readonly Dictionary<string, (FileInfo Info, long Length, long Written)> disk = new(StringComparer.OrdinalIgnoreCase);
        private volatile bool busy, changed;
        internal bool Changed => changed;
        internal ulong Revision { get; private set; }

        internal void Add(string? path) {
            if(path == null || !Path.IsPathRooted(path) || disk.ContainsKey(path)) return;
            var info = new FileInfo(path);
            var (length, written) = Stamp(info);
            disk.Add(path, (info, length, written));
            Revision = ((Revision ^ (ulong)length) * 1099511628211 ^ (ulong)written) * 1099511628211;
        }

        internal static (long, long) Stamp(FileInfo file) {
            file.Refresh();
            return file.Exists ? (file.Length, file.LastWriteTimeUtc.Ticks) : (-1, 0);
        }

        internal bool Still() {
            foreach(var (_, file) in disk)
                if(Stamp(file.Info) != (file.Length, file.Written)) return false;
            return true;
        }

        internal void Check() {
            if(busy || changed || disk.Count == 0) return;
            busy = true;
            if(!Background.Enter(Job, this)) busy = false;
        }

        void IThreadPoolWorkItem.Execute() {
            try { changed = !Still(); }
            catch(Exception) { changed = true; }
            finally { busy = false; Background.Leave(Job); }
        }
    }
}
