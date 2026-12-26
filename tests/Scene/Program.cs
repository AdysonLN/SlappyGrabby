using System;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy {
    /// <summary>(The settings' own, in Dps.cs: here only told apart.)</summary>
    public sealed class DpsHole;
}

namespace GrabbySlappy.Tests {
    // What's going on (source/Scene.cs), asked every way there is, on made-up scenes: each question against the loop its readers had before
    // there was a Scene, word for word but for the names.
    internal static class Program {
        private static int failed;
        private static void Check(string what, bool ok, object? saw = null) {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok ? "" : $": {saw}")}");
            if(!ok) failed++;
        }

        private const int DpsLeftHand = 3, DpsRightHand = 4, DpsTits = 5;
        private static bool DpsHand(int which) => which is DpsLeftHand or DpsRightHand;

        // (few people, so that they meet often. 0: nobody's address, never one that's asked about)
        private static readonly nint[] People = [1, 2, 3, 4];
        private static readonly DpsHole[] Holes = [new(), new()];

        private static int Main() {
            Dps();
            Published();
            Console.WriteLine(failed == 0 ? "all ok" : $"{failed} FAILED");
            return failed == 0 ? 0 : 1;
        }

        /// <summary>A question on many scenes: how it was asked and how it is, the same each time - and not always the same answer.</summary>
        private static void Ask<TScene, T>(string what, IEnumerable<TScene> scenes, Func<TScene, IEnumerable<(T Was, T Is)>> asked) {
            var (all, wrong, answers) = (0, 0, new HashSet<T>());
            foreach(var scene in scenes) foreach(var (was, now) in asked(scene)) {
                all++;
                answers.Add(was);
                if(!EqualityComparer<T>.Default.Equals(was, now)) wrong++;
            }
            Check($"{what} ({all} asked)", wrong == 0 && answers.Count > 1, $"{wrong} answered otherwise, {answers.Count} different answers");
        }

        // ---- the DPS

        private sealed record DpsScene((nint From, nint On, int Which, DpsHole Hole)[] Now, HashSet<(nint, nint, int)> Anal, HashSet<(nint, nint, int)> Finger, DpsLinks Is);

        private static List<DpsScene> DpsScenes() {
            var random = new Random(51);
            var all = new List<DpsScene>();
            for(var i = 0; i < 400; i++) {
                var now = new List<(nint From, nint On, int Which, DpsHole Hole)>();
                HashSet<(nint, nint, int)> anal = new(), finger = new();
                for(var n = i % 6; n > 0; n--) {
                    // (one with themselves, and the same one twice with another hole: both happen)
                    var one = (From: People[random.Next(4)], On: People[random.Next(4)], Which: random.Next(6), Hole: Holes[random.Next(2)]);
                    if(!now.Contains(one)) now.Add(one);
                    if(random.Next(3) == 0) anal.Add((one.From, one.On, one.Which));
                    if(random.Next(3) == 0) finger.Add((one.From, one.On, one.Which));
                }
                // (as UpdateDps puts it together)
                all.Add(new(now.ToArray(), anal, finger, DpsLinks.Of(DpsLinks.None, now.Select(d =>
                    new DpsLink(d.From, d.On, d.Which, d.Hole, anal.Contains((d.From, d.On, d.Which)), finger.Contains((d.From, d.On, d.Which)))).ToList())));
            }
            return all;
        }

        private static void Dps() {
            var scenes = DpsScenes();
            IEnumerable<(nint One, nint Other)> two = People.SelectMany(a => People.Select(b => (a, b)));
            IEnumerable<(nint Who, int Which)> spots = People.SelectMany(a => Enumerable.Range(0, 6).Select(w => (a, w)));

            Ask<DpsScene, int>("DPS: how many, in their order", scenes, s => {
                var seen = new List<(nint, nint, int, DpsHole)>();
                foreach(var (from, on, which, hole) in s.Is) seen.Add((from, on, which, hole));
                return [(s.Now.Length, s.Is.Count), (1000 + s.Now.Length, seen.SequenceEqual(s.Now) ? 1000 + seen.Count : -1)];
            });
            Ask("DPS: in one", scenes, s => People.Select(who => {
                foreach(var d in s.Now) if(d.From == who || d.On == who) return (true, s.Is.Has(who));
                return (false, s.Is.Has(who));
            }));
            Ask("DPS: in one, but not into a hand", scenes, s => People.SelectMany(who => new[] { true, false }.Select(handsToo => {
                foreach(var (from, on, which, _) in s.Now) if((from == who || on == who) && (handsToo || !DpsHand(which))) return (true, s.Is.Has(who, handsToo));
                return (false, s.Is.Has(who, handsToo));
            })));
            Ask("DPS: with somebody else at all", scenes, s => People.Select(actor => {
                foreach(var d in s.Now) if((d.From == actor || d.On == actor) && d.From != d.On) return (true, s.Is.HasOther(actor, actor));
                return (false, s.Is.HasOther(actor, actor));
            }));
            Ask("DPS: with another than this one", scenes, s => two.Select(p => {
                foreach(var (from, on, _, _) in s.Now) if((from == p.One && on != p.Other) || (on == p.One && from != p.Other)) return (true, s.Is.HasOther(p.One, p.Other));
                return (false, s.Is.HasOther(p.One, p.Other));
            }));
            Ask("DPS: these two with each other", scenes, s => two.Select(p => {
                foreach(var (from, on, _, _) in s.Now) if((from == p.One && on == p.Other) || (from == p.Other && on == p.One)) return (true, s.Is.Between(p.One, p.Other));
                return (false, s.Is.Between(p.One, p.Other));
            }));
            Ask("DPS: with whom, the first", scenes, s => People.Select(who => {
                foreach(var (from, on, _, _) in s.Now) { if(from == who) return (on, s.Is.With(who)); if(on == who) return (from, s.Is.With(who)); }
                return ((nint)0, s.Is.With(who));
            }));
            Ask("DPS: gives", scenes, s => People.Select(who => {
                foreach(var d in s.Now) if(d.From == who) return (true, s.Is.Gives(who));
                return (false, s.Is.Gives(who));
            }));
            Ask("DPS: gives into that spot", scenes, s => spots.Select(p => (s.Now.Any(a => a.From == p.Who && a.Which == p.Which), s.Is.Gives(p.Who, p.Which))));
            Ask("DPS: takes in that spot", scenes, s => spots.Select(p => (s.Now.Any(a => a.On == p.Who && a.Which == p.Which), s.Is.Takes(p.Who, p.Which))));
            Ask("DPS: any into that spot", scenes, s => Enumerable.Range(0, 6).Select(which => (s.Now.Any(d => d.Which == which), s.Is.Into(which))));
            IEnumerable<(nint From, nint On, int Which)> each = two.SelectMany(p => Enumerable.Range(0, 6).Select(w => (p.One, p.Other, w)));
            Ask("DPS: on the butthole", scenes, s => each.Select(e => (s.Anal.Contains(e), s.Is.Anal(e.From, e.On, e.Which))));
            Ask("DPS: said to finger", scenes, s => each.Select(e => (s.Finger.Contains(e), s.Is.Finger(e.From, e.On, e.Which))));
            Ask("DPS: a hand's", scenes, s => {
                var seen = new List<(bool, bool)>();
                foreach(var d in s.Is) seen.Add((DpsHand(d.Which), d.ByHand));
                return seen;
            });
            Ask<DpsScene, int>("DPS: one of them ended", scenes.Where(s => s.Now.Length > 0), s => {
                var gone = s.Now[^1];
                DpsLink? last = null;
                foreach(var d in s.Is) last = d;
                var left = new List<(nint, nint, int, DpsHole)>();
                foreach(var (from, on, which, hole) in s.Is.Without(last!.Value)) left.Add((from, on, which, hole));
                var was = s.Now.Where(d => d != gone).ToArray();
                return [(was.Length, left.SequenceEqual(was) ? left.Count : -1), (100 + s.Now.Length, 100 + s.Is.Count)];
            });
        }

        // ---- put in place

        private static void Published() {
            var scene = new Scene();
            Check("nothing going: none", scene.Dps == DpsLinks.None && scene.Dps.Count == 0 && !scene.Dps.Has(1));
            var going = new List<DpsLink> { new(1, 2, 0, Holes[0]), new(3, 2, 2, Holes[1], Anal: true) };
            scene.Publish(DpsLinks.Of(scene.Dps, going));
            var first = scene.Dps;
            scene.Publish(DpsLinks.Of(scene.Dps, new(going)));
            Check("the same ones again: the same facts", ReferenceEquals(scene.Dps, first));
            foreach(var (what, other) in new (string, DpsLink)[] { ("the mouth on something else", new(3, 2, 2, Holes[1])), ("a hand that fingers now", new(3, 2, 2, Holes[1], Anal: true, Finger: true)), ("another hole", new(3, 2, 2, Holes[0], Anal: true)) }) {
                scene.Publish(DpsLinks.Of(first, [going[0], other]));
                Check($"{what}: other facts", !ReferenceEquals(scene.Dps, first) && scene.Dps.Count == 2);
            }
            Check("...the ones from before as they were", first.Count == 2 && first.Anal(3, 2, 2) && !first.Finger(3, 2, 2));
            going.Clear();
            Check("...whatever the maker does with its list", first.Count == 2);
            scene.Publish(DpsLinks.Of(scene.Dps, going));
            Check("all over: none", ReferenceEquals(scene.Dps, DpsLinks.None));

            going = [new(1, 2, 0, Holes[0]), new(3, 2, 5, Holes[1])];
            scene.Publish(DpsLinks.Of(scene.Dps, going));
            var found = 0;
            long Left() {
                var before = GC.GetAllocatedBytesForCurrentThread();
                for(var i = 0; i < 100; i++) {
                    scene.Publish(DpsLinks.Of(scene.Dps, going));
                    foreach(var (from, _, _, _) in scene.Dps) found += (int)from;
                    if(scene.Dps.Has(2) && scene.Dps.HasOther(2, 1) && scene.Dps.Takes(2, DpsTits) && !scene.Dps.Anal(1, 2, 0) && scene.Dps.With(2) == 1) found++;
                }
                return GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Left();
            var left = Left();
            Check("a hundred frames of the same, asked and gone through: nothing left for the garbage collector", left == 0 && found == 1000, $"{left} bytes, {found}");
        }
    }
}
