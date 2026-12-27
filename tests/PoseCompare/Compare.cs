using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy.Tests;

// Two recordings of the same scene (source/PoseFile.cs), bone by bone. Over a recording's frames each bone has a middle and a
// shake (how far from the middle it ever gets): either one being different is a difference, so an arm that has begun to flicker
// round the same place is found too. The scene has to hold still (GPose, the animation stopped, a second after the last change).
internal static class Compare {
    /// <summary>How much two bones may differ. Mm, degrees, and scale as a share.</summary>
    internal readonly record struct Apart(double Mm, double Degrees, double Scale) {
        internal bool Over(Apart limit) => Mm > limit.Mm || Degrees > limit.Degrees || Scale > limit.Scale;
        internal double Times(Apart limit) => Math.Max(Mm / limit.Mm, Math.Max(Degrees / limit.Degrees, Scale / limit.Scale));
        internal static Apart Most(Apart a, Apart b) => new(Math.Max(a.Mm, b.Mm), Math.Max(a.Degrees, b.Degrees), Math.Max(a.Scale, b.Scale));
    }

    internal static readonly Apart Limit = new(0.5, 0.1, 0.005);
    private const double AboveNoise = 1.5;

    /// <summary>One bone in both. Only: it's in one of them alone.</summary>
    internal sealed record Row(string Actor, string Bone, int Stage, Apart Middle, Apart Shake, string? Only = null) {
        internal Apart Worst => Apart.Most(Middle, Shake);
        internal (string, string, int) Key => (Actor, Bone, Stage);
    }

    internal sealed record Result(List<Row> Rows, List<string> Notes) {
        /// <summary>What's over its limit, the worst first. With a second recording of the first build, each bone's limit is above what that build differs from itself.</summary>
        internal List<(Row Row, Apart Limit)> Different(Result? noise = null) {
            var own = noise?.Rows.Where(r => r.Only == null).ToDictionary(r => r.Key, r => r.Worst);
            return Rows.Select(r => (Row: r, Limit: own != null && own.TryGetValue(r.Key, out var n) ? Apart.Most(Limit, new(n.Mm * AboveNoise, n.Degrees * AboveNoise, n.Scale * AboveNoise)) : Limit))
                .Where(r => r.Row.Only != null || r.Row.Worst.Over(r.Limit))
                .OrderByDescending(r => r.Row.Only != null ? double.MaxValue : r.Row.Worst.Times(r.Limit)).ToList();
        }
    }

    private const string Stands = "(where it stands)";

    internal static Result Of(PoseFile before, PoseFile after) {
        var rows = new List<Row>();
        var notes = new List<string>();
        if(before.Actors.Length == 0 || after.Actors.Length == 0 || before.Frames.Count == 0 || after.Frames.Count == 0)
            return new(rows, notes) { Rows = { new Row("-", "-", 0, default, default, "a recording with nothing in it") } };
        var pairs = Pairs(before, after, rows, notes);
        foreach(var (a, b) in pairs) {
            var actor = before.Actors[a].Key;
            for(var stage = 0; stage < PoseFile.Stages; stage++) {
                Bone? one = Standing(before, stage, a), other = Standing(after, stage, b);
                Add(rows, actor, Stands, stage, one, other);
                Seen(before, stage, a, "first");
                Seen(after, stage, b, "second");
                int asked = 0, unread = 0;
                Dictionary<string, int> here = Places(before.Actors[a]), there = Places(after.Actors[b]);
                foreach(var (bone, at) in here) {
                    if(!there.TryGetValue(bone, out var otherAt)) { if(stage == 0) rows.Add(new(actor, bone, stage, default, default, "only in the first")); continue; }
                    Bone? mine = Over(before, before.At(stage, a) + at), theirs = Over(after, after.At(stage, b) + otherAt);
                    Add(rows, actor, bone, stage, mine, theirs);
                    asked++;
                    if(mine == null && theirs == null) unread++;
                }
                // (never read in both isn't the same in both: said - and with nothing read at all, there was nothing to compare)
                if(unread == asked) rows.Add(new(actor, "-", stage, default, default, "no bone read in either"));
                else if(unread > 0) notes.Add($"{actor}, {(stage == PoseFile.Before ? "before the hands" : "as drawn")}: {unread} of {asked} bones never read in either, not compared");
                if(stage == 0) foreach(var bone in there.Keys) if(!here.ContainsKey(bone)) rows.Add(new(actor, bone, stage, default, default, "only in the second"));
            }
        }
        return new(rows, notes);

        // (drawn anew or gone while it was recorded: a middle of a few frames says little)
        void Seen(PoseFile file, int stage, int actor, string which) {
            var read = file.Frames.Count(f => Taken(f, file.At(stage, actor)) != null);
            if(read * 2 < file.Frames.Count) rows.Add(new(file.Actors[actor].Key, "-", stage, default, default, $"there in only {read} of {file.Frames.Count} frames of the {which}"));
        }
    }

    private static void Add(List<Row> rows, string actor, string bone, int stage, Bone? one, Bone? other) {
        if(one is { } a && other is { } b) rows.Add(new(actor, bone, stage, Between(a, b), new(Math.Abs(a.Shake.Mm - b.Shake.Mm), Math.Abs(a.Shake.Degrees - b.Shake.Degrees), Math.Abs(a.Shake.Scale - b.Shake.Scale))));
        else if(one != null || other != null) rows.Add(new(actor, bone, stage, default, default, one != null ? "never read in the second" : "never read in the first"));
    }

    /// <summary>The same character in both: by key - and who's left over, in order, if they've the same bones (their place in the game's list isn't the same each time).</summary>
    private static List<(int Before, int After)> Pairs(PoseFile before, PoseFile after, List<Row> rows, List<string> notes) {
        var pairs = new List<(int, int)>();
        var left = Enumerable.Range(0, after.Actors.Length).ToList();
        var alone = new List<int>();
        for(var a = 0; a < before.Actors.Length; a++) {
            var b = left.FindIndex(i => after.Actors[i].Key == before.Actors[a].Key && Same(before.Actors[a], after.Actors[i]));
            if(b < 0) { alone.Add(a); continue; }
            pairs.Add((a, left[b]));
            left.RemoveAt(b);
        }
        foreach(var a in alone) {
            var key = before.Actors[a].Key;
            var b = left.FindIndex(i => Same(before.Actors[a], after.Actors[i]));
            // (another skeleton under the same key: compared by the bones both have)
            if(b < 0) b = left.FindIndex(i => after.Actors[i].Key == key);
            if(b < 0) { rows.Add(new(key, "-", 0, default, default, "a character only in the first")); continue; }
            notes.Add($"{key} of the first taken for {after.Actors[left[b]].Key} of the second");
            pairs.Add((a, left[b]));
            left.RemoveAt(b);
        }
        foreach(var b in left) rows.Add(new(after.Actors[b].Key, "-", 0, default, default, "a character only in the second"));
        return pairs;
    }

    private static bool Same(PoseFile.Actor a, PoseFile.Actor b) => a.Parts.Length == b.Parts.Length && a.Parts.Zip(b.Parts).All(p => p.First.SequenceEqual(p.Second));

    /// <summary>Each bone by its part and name (a name twice in a part: numbered), and where in a stage it is.</summary>
    private static Dictionary<string, int> Places(PoseFile.Actor actor) {
        var places = new Dictionary<string, int>();
        var at = PoseFile.Floats;
        for(var p = 0; p < actor.Parts.Length; p++)
            foreach(var bone in actor.Parts[p]) {
                var name = $"{p}:{bone}";
                for(var n = 2; !places.TryAdd(name, at); n++) name = $"{p}:{bone}~{n}";
                at += PoseFile.Floats;
            }
        return places;
    }

    // ---------------------------------------------------------------- one bone over a recording

    private readonly record struct Bone(Vector3 At, Quaternion Turn, Vector3 Scale, Apart Shake);

    private static Apart Between(in Bone a, in Bone b) => Between(a.At, a.Turn, a.Scale, b.At, b.Turn, b.Scale);

    private static Apart Between(Vector3 at, Quaternion turn, Vector3 scale, Vector3 at2, Quaternion turn2, Vector3 scale2) {
        // (by the chord between them: the arc cosine of a number next to 1 has no tenths of a degree left)
        if(Quaternion.Dot(turn, turn2) < 0) turn2 = Quaternion.Negate(turn2);
        var degrees = 4 * Math.Asin(Math.Min(1, (turn - turn2).Length() / 2.0)) * 180 / Math.PI;
        var grown = Vector3.Abs(scale - scale2);
        return new((at - at2).Length() * 1000.0, degrees, Math.Max(grown.X, Math.Max(grown.Y, grown.Z)));
    }

    /// <summary>Null: never read.</summary>
    private static Bone? Over(PoseFile file, int at) => Over(file.Frames.Select(f => Taken(f, at)));

    /// <summary>Where a character stands: against the first one recorded - not in the world, the scene can be set up somewhere else.</summary>
    private static Bone? Standing(PoseFile file, int stage, int actor) {
        int own = file.At(stage, actor), first = file.At(stage, 0);
        return Over(file.Frames.Select(f => {
            if(Taken(f, own) is not { } mine || Taken(f, first) is not { } from) return ((Vector3, Quaternion, Vector3)?)null;
            var back = Quaternion.Inverse(from.Turn);
            return (Vector3.Transform(mine.At - from.At, back), back * mine.Turn, mine.Scale);
        }));
    }

    private static (Vector3 At, Quaternion Turn, Vector3 Scale)? Taken(float[] f, int at) {
        for(var i = 0; i < PoseFile.Floats; i++) if(!float.IsFinite(f[at + i])) return null;
        var turn = new Quaternion(f[at + 3], f[at + 4], f[at + 5], f[at + 6]);
        if(turn.LengthSquared() < 1e-6f) return null;
        return (new(f[at], f[at + 1], f[at + 2]), Quaternion.Normalize(turn), new(f[at + 7], f[at + 8], f[at + 9]));
    }

    private static Bone? Over(IEnumerable<(Vector3 At, Quaternion Turn, Vector3 Scale)?> frames) {
        var read = frames.Where(f => f != null).Select(f => f!.Value).ToList();
        if(read.Count == 0) return null;
        double x = 0, y = 0, z = 0, sx = 0, sy = 0, sz = 0, qx = 0, qy = 0, qz = 0, qw = 0;
        foreach(var (at, turn, scale) in read) {
            x += at.X; y += at.Y; z += at.Z;
            sx += scale.X; sy += scale.Y; sz += scale.Z;
            var way = Quaternion.Dot(turn, read[0].Turn) < 0 ? -1 : 1;
            qx += way * turn.X; qy += way * turn.Y; qz += way * turn.Z; qw += way * turn.W;
        }
        double n = read.Count;
        var middle = new Vector3((float)(x / n), (float)(y / n), (float)(z / n));
        var size = new Vector3((float)(sx / n), (float)(sy / n), (float)(sz / n));
        var way0 = Quaternion.Normalize(new((float)(qx / n), (float)(qy / n), (float)(qz / n), (float)(qw / n)));
        var shake = read.Aggregate(default(Apart), (most, f) => Apart.Most(most, Between(middle, way0, size, f.At, f.Turn, f.Scale)));
        return new(middle, way0, size, shake);
    }
}
