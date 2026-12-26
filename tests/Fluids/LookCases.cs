using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>Whose look a liquid has, and which stand-ins it's on (source/CumStyle.cs, CumLooks.cs, FluidSlots.cs).</summary>
internal static class LookCases {
    private const int Pairs = 9;
    private static Headless h = null!;
    /// <summary>You, then your pairs.</summary>
    private static nint[] who = [];

    private static void Run() {
        var people = Enumerable.Range(0, Pairs + 1).Select(i => Headless.Someone(i == 0 ? "Testa Probe" : $"Proba {(char)('A' + i)}", i * 2, new(100 + i, 5, 80))).ToArray();
        Headless.Around(people);
        who = people.Select(p => p.Address).ToArray();
        h = Headless.Start();
        var remotes = Enumerable.Range(1, Pairs).SelectMany(i => new object?[] { $"TESTAPAL{i}", Headless.New("RemotePlayer", ("Uid", $"TESTAPAL{i}"), ("Owner", who[i])) }).ToArray();
        h.Put("remotes", remotes);
        Numbers();
        Whose();
        Live();
    }

    /// <summary>That pair's own way of coming, as sent.</summary>
    private static void Theirs(int pair, float amount, Vector3 colour, bool splats = false) =>
        Headless.Set(((System.Collections.IDictionary)h.Get("remotes")!)[$"TESTAPAL{pair}"]!, "CumStyle", Headless.New("CumStyle", ("Amount", amount), ("Color", colour), ("Splats", splats)));
    private static string Look(nint from) => (string)h.Call("fluidLooks.LookOf", from)!;
    private static float Most(params nint[] coming) => (float)h.Call("fluidLooks.AmountMost", coming.ToList())!;

    private static void Whose() {
        (h["CumColor"], h["CumSplats"], h["CumAmount"]) = (new Vector3(1, .5f, 0), false, 1f);
        Theirs(1, 2.5f, new(0, 0, 1), splats: true);
        Theirs(2, .5f, new(0, 1, 0));
        Check("your look: as you've set it, whoever nobody is said to be you", Look(who[0]) == "cumshot/silver|ff8000" && Look(0) == Look(who[0]), Look(who[0]));
        Check("...a pair's: as they've set it", Look(who[1]) == "cumsplat/silver|0000ff" && Look(who[2]) == "cumshot/silver|00ff00", $"{Look(who[1])} {Look(who[2])}");
        Check("...a pair's who sent none: yours", Look(who[3]) == Look(who[0]), Look(who[3]));
        Check("how much there may be: yours while nobody else comes", Most() == 1);
        Check("...with others the most any of you wants", Most(who[2]) == 1 && Most(who[2], who[1]) == 2.5f && Most(who[3]) == 1, $"{Most(who[2])} {Most(who[2], who[1])}");
        h["CumAmount"] = 9f;
        Check("...and never more than three times as much", Most(who[1]) == 3);
        h["CumAmount"] = 1f;
        h.Put("otherClimaxes", Headless.New("OtherClimax", ("Actor", who[1])));
        var shots = h.Get("shots")!;
        Check("...asked with those coming now", (int)shots.GetType().GetProperty("ShotPiecesUsed", Headless.Any)!.GetValue(shots)! == 80 && (int)shots.GetType().GetProperty("StrandsUsed", Headless.Any)!.GetValue(shots)! == 15);
        h.Put("otherClimaxes");
    }

    /// <summary>What's flying and on which stand-ins, over a run of frames: looks coming, going, more of them than there are stand-ins,
    /// and one that needs two. Worked out as at 59338f06 beside it.</summary>
    private static void Live() {
        var (pieces, strands) = ((Array)h.Get("shots.shotPieces")!, (Array)h.Get("shots.cumStrands")!);
        var (random, was) = (new Random(6), new AsItWas());
        Vector3[] colours = [new(1, .5f, 0), new(0, 0, 1), new(0, 1, 0), new(1, 0, 0), new(0, 1, 1), new(1, 0, 1), new(1, 1, 0), new(1, 1, 1), new(.2f, .2f, .2f)];
        for(var i = 1; i <= Pairs; i++) Theirs(i, 1, colours[i % colours.Length], splats: i % 4 == 0);
        var (wrong, first, most, twice, noRoom, newWhileFull) = (0, "", 0, 0, 0, 0);
        for(var frame = 0; frame < 600; frame++) {
            // (a few at a time change: one shoots a lot of what's free, some is gone, now and then somebody sets another colour)
            var now = who[random.Next(who.Length)];
            for(var n = random.Next(0, frame % 40 == 0 ? 200 : 12); n > 0; n--) Piece(random.Next(pieces.Length), random.Next(0, 7), random.Next(3) == 0 && now == who[0] ? 0 : now);
            for(var n = random.Next(0, 4); n > 0; n--) Strand(random.Next(strands.Length), random.Next(3) == 0, now);
            if(frame % 60 == 30) for(var i = 0; i < pieces.Length; i++) Piece(i, 0, 0);
            if(frame % 50 == 49) Theirs(random.Next(1, Pairs + 1), 1, colours[random.Next(colours.Length)]);
            if(frame % 90 == 89) h["CumColor"] = colours[random.Next(colours.Length)];
            var asked = who.Append(0).ToDictionary(w => w, w => Look(w));
            var want = was.Frame(who[0], asked, pieces, strands, out var full);
            var saw = Said();
            if(saw != want && wrong++ == 0) first = $"frame {frame}: {saw}, not {want}";
            var looks = want.Split('\n').Length;
            most = Math.Max(most, looks);
            if(want.Contains("40 41") || want.Contains("39 40") || want.Contains("8 9")) twice++;
            if(full) noRoom++;
            else if(looks > 4) newWhileFull++;
        }
        Check("each look on the stand-ins it had, with what's in it, 600 frames long", wrong == 0, $"{wrong} other, {first}");
        Check("...and it was put to the test: many looks at once, some on two, some with no stand-in left", most >= 7 && twice > 20 && noRoom > 20 && newWhileFull > 20, $"{most} looks, {twice}, {noRoom}, {newWhileFull}");

        // (asking for a look makes its name, asking by name an array: neither is Live's)
        for(var i = 0; i < pieces.Length; i++) Piece(i, i % 6, who[i % who.Length]);
        var its = h.Get("fluidLooks")!;
        var live = its.GetType().GetMethod("Live", Headless.Any)!;
        var nothing = typeof(LookCases).GetMethod(nameof(Nothing), Headless.Any)!;
        var look = its.GetType().GetMethod("LookOf", Headless.Any)!.CreateDelegate<Func<nint, string>>(its);
        object?[] given = [who[0], pieces, strands];
        var (all, names, asking) = (Leaves(() => live.Invoke(its, given)), Leaves(() => { foreach(var w in who) look(w); }), Leaves(() => nothing.Invoke(null, given)));
        Check("...and leaves nothing but the looks' names", all <= names + asking, $"{all} bytes, {names} of them the names, {asking} the asking");
    }
    private static object? Nothing(nint me, object pieces, object strands) => null;
    private static long Leaves(Action run) {
        long left = 0;
        for(var i = 0; i < 200; i++) { var from = GC.GetAllocatedBytesForCurrentThread(); run(); left = GC.GetAllocatedBytesForCurrentThread() - from; }
        return left;
    }

    private static void Piece(int i, int stage, nint from) { var p = ((Array)h.Get("shots.shotPieces")!).GetValue(i)!; Headless.Set(p, "Stage", stage); Headless.Set(p, "From", from); }
    private static void Strand(int i, bool on, nint from) { var s = ((Array)h.Get("shots.cumStrands")!).GetValue(i)!; Headless.Set(s, "On", on); Headless.Set(s, "From", from); }
    private static T Of<T>(object one, string what) => (T)Headless.Field(one.GetType(), what)!.GetValue(one)!;

    /// <summary>A look a line: its name, its stand-ins, which pieces and which strands.</summary>
    private static string Line(string look, IEnumerable<nint> slots, IEnumerable<object> blobs, IEnumerable<object> strands) =>
        $"{look} | {string.Join(" ", slots)} | {string.Join(" ", blobs.Select(b => Array.IndexOf((Array)h.Get("shots.shotPieces")!, b)))} | {string.Join(" ", strands.Select(s => Array.IndexOf((Array)h.Get("shots.cumStrands")!, s)))}";
    private static string Said() {
        object On(object one, string what) => one.GetType().GetProperty(what, Headless.Any)!.GetValue(one)!;
        var all = (System.Collections.IEnumerable)h.Call("fluidLooks.Live", who[0], h.Get("shots.shotPieces"), h.Get("shots.cumStrands"))!;
        return string.Join("\n", all.Cast<object>().Select(o => Line((string)On(o, "Look"), (List<nint>)On(o, "Slots"), ((System.Collections.IEnumerable)On(o, "Blobs")).Cast<object>(), ((System.Collections.IEnumerable)On(o, "Strands")).Cast<object>())));
    }

    /// <summary>LiveLookGroups, LiveSlotsFor and ReleaseLiveSlots of 59338f06.</summary>
    private sealed class AsItWas {
        private readonly Dictionary<string, List<nint>> liveLookSlots = new();
        internal string Frame(nint me, Dictionary<nint, string> looks, Array pieces, Array strands, out bool full) {
            var mine = looks[me];
            var groups = new Dictionary<string, (List<object> Blobs, List<object> Strands)> { [mine] = (new(), new()) };
            (List<object> Blobs, List<object> Strands) Group(object one) {
                var from = Of<nint>(one, "From");
                var look = looks[from == 0 ? me : from];
                return groups.TryGetValue(look, out var g) ? g : groups[look] = (new(), new());
            }
            foreach(var p in pieces) if(Of<int>(p, "Stage") is >= 1 and <= 5) Group(p).Blobs.Add(p);
            foreach(var s in strands) if(Of<bool>(s, "On")) Group(s).Strands.Add(s);
            var list = new List<(string Look, List<object> Blobs, List<object> Strands, bool Mine)> { (mine, groups[mine].Blobs, groups[mine].Strands, true) };
            foreach(var (look, g) in groups.OrderBy(x => x.Key, StringComparer.Ordinal)) if(look != mine) list.Add((look, g.Blobs, g.Strands, false));
            var (used, lines) = (new HashSet<nint>(), new List<string>());
            full = false;
            foreach(var (look, blobs, ropes, yours) in list) {
                var need = Math.Max(Math.Max((blobs.Count + 127) / 128, (ropes.Count + 23) / 24), yours ? 1 : 0);
                var slots = SlotsFor(look, yours, need);
                full |= !yours && slots.Count < need;
                used.UnionWith(slots);
                lines.Add(Line(look, slots, blobs, ropes));
            }
            foreach(var look in liveLookSlots.Keys.ToList()) {
                liveLookSlots[look].RemoveAll(x => !used.Contains(x));
                if(liveLookSlots[look].Count == 0) liveLookSlots.Remove(look);
            }
            return string.Join("\n", lines);
        }
        private List<nint> SlotsFor(string look, bool mine, int need) {
            if(mine) return new nint[] { 8, 9 }.Take(Math.Clamp(need, 1, 2)).ToList();
            if(!liveLookSlots.TryGetValue(look, out var slots)) liveLookSlots[look] = slots = new List<nint>();
            while(slots.Count > need) slots.RemoveAt(slots.Count - 1);
            while(slots.Count < need) {
                var free = Array.Find(new nint[] { 39, 40, 41, 42, 43, 44 }, x => !liveLookSlots.Values.Any(l => l.Contains(x)));
                if(free == 0) break;
                slots.Add(free);
            }
            return slots;
        }
    }

    /// <summary>The stand-ins' numbers, as they were at 59338f06: kept in the made ones' keys.</summary>
    private static void Numbers() {
        var of = Headless.Dll.GetType("GrabbySlappy.FluidSlots", true)!;
        var named = of.GetFields(Headless.Any).ToDictionary(f => f.Name, f => f.GetValue(null) switch { nint[] some => string.Join(" ", some), var one => $"{one}" });
        var were = new Dictionary<string, string> {
            ["Drip"] = "7", ["Shots"] = "8 9", ["Kept"] = "20 21 22 23 24 25", ["FloodStreams"] = "34 35", ["FloodPool"] = "36", ["StringDrip"] = "37", ["PullRope"] = "38",
            ["OthersShots"] = "39 40 41 42 43 44", ["Squirt"] = "45", ["Milk"] = "46", ["Drool"] = "47",
        };
        Check("each liquid's stand-ins have the numbers they had", were.Count == named.Count && were.All(w => named.GetValueOrDefault(w.Key) == w.Value), string.Join(", ", named));
        nint[] Those(Func<nint, bool> which) => Enumerable.Range(-2, 300).Select(n => (nint)n).Where(which).ToArray();
        var all = were.Values.SelectMany(w => w.Split(' ')).Select(nint.Parse).ToArray();
        Check("...no two the same", all.Distinct().Count() == all.Length);
        bool Asks(string what, nint slot) => (bool)of.GetMethod(what, Headless.Any)!.Invoke(null, [slot])!;
        Check("...each known for a liquid's, no other number is", Those(n => Asks("Any", n)).SequenceEqual(all.Order()));
        Check("...what's kept, the flood and the strings: lying there", string.Join(" ", Those(n => Asks("Lying", n))) == "20 21 22 23 24 25 34 35 36 37");
        // (the phone 1, the test toy 2, the selfie stick 3, the remote's toys 50 to 53, toys in the hands 56 and 57, the props' from 100 on)
        nint[] others = [1, 2, 3, 50, 51, 52, 53, 56, 57, .. Enumerable.Range(100, 64).Select(n => (nint)n), 170, .. Enumerable.Range(200, 24).Select(n => (nint)n)];
        Check("a stand-in that's a thing, not a leash on somebody: these and the others'", Those(n => (bool)h.Call("standIns.IsThing", n)!).SequenceEqual(all.Concat(others).Order()));
    }
}
