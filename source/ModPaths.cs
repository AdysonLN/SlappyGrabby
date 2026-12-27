using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace GrabbySlappy;

/// <summary>What one draw's files stand for. The tree knows temporary collections too. Only the bare hands need
/// asking for by game path: they needn't be worn. The calls themselves are in ActorPlugins.cs.</summary>
internal sealed partial class ModPaths {
    internal const string ResourcePaths = "Penumbra.GetGameObjectResourcePaths.V5";
    internal const string ResolveGameObjectPath = "Penumbra.ResolveGameObjectPath";
    internal const string Human = "chara/xls/boneDeformer/human.pbd";

    // An unknown draw can give the last one's collection. An individual assignment can be hidden by a temporary one.
    internal readonly record struct Source(bool Enabled, Guid Id) {
        internal static Source Of(nint actor, nint owner, Guid id) => new(true, owner == actor ? id : Guid.Empty);
    }

    internal delegate (int Code, string[] InPlace, string[][] For) Collection(Guid id, string[] games, string[] files);
    internal enum Step { Later, Ready, Gone }

    private Source source;
    internal Source CollectionOfDraw => source;
    internal static ModPaths ForHands(Source collection) => new() { source = collection };
    private bool tried;
    private Dictionary<string, HashSet<string>>? listed;
    private readonly Dictionary<string, List<string>> models = new(StringComparer.OrdinalIgnoreCase);
    internal string? RaceFile { get; private set; }

    /// <summary>On the tick, one tree in all. During a redraw it can be empty: give it another turn.</summary>
    internal Step Ask(ref bool asked, Func<Source?> current, Func<Dictionary<string, HashSet<string>>?> tree, CancellationToken stopping) {
        if(stopping.IsCancellationRequested) return Step.Gone;
        if(asked) return Step.Later;
        if(current() is not { } now || tried && now != source) return Step.Gone;
        source = now;
        if(!source.Enabled) return Step.Ready;
        asked = true;
        try { listed = tree(); } catch(Exception) { listed = null; }
        if(stopping.IsCancellationRequested || !Still(current())) return Step.Gone;
        if(listed is { Count: > 0 } || tried) return Step.Ready;
        tried = true;
        return Step.Later;
    }

    internal bool Still(Source? now) => now == source;

    /// <summary>Off the game's thread. File swaps have game paths on both sides. A collection lookup walks all
    /// the mods, so ask once, only for what the tree didn't say, and only by the draw's own id.</summary>
    internal void Match(IReadOnlyList<string> files, Collection batch) {
        if(!source.Enabled) return;
        if(listed != null) {
            foreach(var (file, paths) in listed) {
                var key = Clean(file);
                foreach(var path in paths) {
                    var game = Clean(path);
                    if(game.Equals(Human, StringComparison.OrdinalIgnoreCase)) RaceFile = key;
                    else Add(key, game);
                }
            }
            listed = null;
        }
        if(source.Id == Guid.Empty) return;
        var missing = files.Where(f => !models.ContainsKey(Clean(f))).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string[] ask = RaceFile == null ? [Human] : [];
        if(ask.Length + missing.Length == 0 || Batch(ask, missing, batch) is not { } answer) return;
        if(ask.Length != 0 && !string.IsNullOrEmpty(answer.InPlace[0])) RaceFile = Clean(answer.InPlace[0]);
        for(var i = 0; i < missing.Length; i++)
            foreach(var game in answer.For[i]) Add(Clean(missing[i]), Clean(game));
    }

    private static string Clean(string path) => path[(path.LastIndexOf('|') + 1)..].Replace('\\', '/');

    private void Add(string file, string path) {
        if(!path.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)) return;
        if(!models.TryGetValue(file, out var names)) models.Add(file, names = []);
        names.Add(path);
    }

    private static readonly string[] gear = ["met", "top", "glv", "dwn", "sho", "ear", "nek", "wrs", "rir", "ril", "hir", "fac"];

    /// <summary>A single file can serve several slots. Among aliases prefer the slot, then the wearer's race.
    /// The order of Penumbra's set says nothing.</summary>
    internal string? GamePath(string file, int slot, ushort race) {
        if(!models.TryGetValue(Clean(file), out var names)) return null;
        if(names.Count == 1) return names[0];
        var suffix = (uint)slot < gear.Length ? $"_{gear[slot]}.mdl" : null;
        var own = $"c{race:D4}";
        string? best = null;
        var score = -1;
        foreach(var name in names) {
            var rank = suffix != null && name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? 2 : 0;
            if(name.AsSpan(name.LastIndexOf('/') + 1).StartsWith(own, StringComparison.OrdinalIgnoreCase)) rank++;
            if(rank > score || rank == score && string.CompareOrdinal(name, best) < 0) (score, best) = (rank, name);
        }
        return best;
    }

    // Only the two tables at the front of human.pbd. APE doesn't expose the chain of races to try for bare hands.
    internal static ushort[] Lineage(ushort race, byte[] bytes) {
        var count = bytes.Length < 4 ? 0 : BitConverter.ToInt32(bytes);
        if(count is < 1 or > 4096 || 4 + 20 * count > bytes.Length) return [race];
        var nodes = 4 + count * 12;
        var races = new List<ushort>();
        for(var i = 0; i < count; i++) {
            if(BitConverter.ToUInt16(bytes, 4 + i * 12) != race) continue;
            var at = i;
            while((uint)at < count && races.Count < 32) {
                var next = BitConverter.ToUInt16(bytes, 4 + at * 12);
                if(races.Contains(next)) break;
                races.Add(next);
                var node = BitConverter.ToInt16(bytes, 6 + at * 12);
                if((uint)node >= count) break;
                var parent = BitConverter.ToInt16(bytes, nodes + node * 8);
                if((uint)parent >= count) break;
                at = BitConverter.ToInt16(bytes, nodes + parent * 8 + 6);
            }
            return races.ToArray();
        }
        return [race];
    }

    /// <summary>On the tick, once the race file has given the lineage. Null: the draw changed between calls.</summary>
    internal string[]? Hands(string[] games, Func<bool> current, Func<string, string> resolve, CancellationToken stopping) {
        if(stopping.IsCancellationRequested) return null;
        if(!source.Enabled) return games;
        if(!current()) return null;
        var paths = new string[games.Length];
        for(var i = 0; i < games.Length; i++) {
            try { paths[i] = resolve(games[i]); } catch(Exception) { }   // (leave it for the batch)
            if(stopping.IsCancellationRequested || !current()) return null;
        }
        return paths;
    }

    /// <summary>Off the game's thread. The game's own path is an answer. Only a failed call needs the collection.</summary>
    internal string[] HandFiles(string[] games, string[] paths, Collection batch) {
        var fallback = Array.Exists(paths, string.IsNullOrEmpty) ? Batch(games, [], batch)?.InPlace : null;
        for(var i = 0; i < games.Length; i++) {
            var path = string.IsNullOrEmpty(paths[i]) ? fallback?[i] : paths[i];
            paths[i] = string.IsNullOrEmpty(path) ? games[i] : Clean(path);
        }
        return paths;
    }

    private (string[] InPlace, string[][] For)? Batch(string[] games, string[] files, Collection batch) {
        if(source.Id == Guid.Empty) return null;
        try {
            var (code, inPlace, stands) = batch(source.Id, games, files);
            if(code == 0 && inPlace.Length == games.Length && stands.Length == files.Length && Array.TrueForAll(stands, names => names != null))
                return (inPlace, stands);
        } catch(Exception) { }   // (Penumbra gone or changing collections)
        return null;
    }
}
