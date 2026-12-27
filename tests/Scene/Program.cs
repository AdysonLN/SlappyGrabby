global using static GrabbySlappy.Plugin;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy {
    /// <summary>(The settings' own, in Dps.cs: here only told apart.)</summary>
    public sealed class DpsHole;

    /// <summary>(Carry.cs' own, as far as it's asked about.)</summary>
    internal static class Plugin {
        internal readonly record struct CarryPair(nint Carrier, nint Carried, float Weight);
        internal sealed class KissStance { public float W; }
    }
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
            HandStrokes();
            Kissed();
            Oral();
            Carried();
            Published();
            OthersPublished();
            UnderWay();
            AllOver();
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

        // ---- the others

        private static readonly (nint One, nint Other)[] Two = People.SelectMany(a => People.Select(b => (a, b))).ToArray();

        /// <summary>Scenes of up to five of them, some empty.</summary>
        private static List<T[]> Made<T>(int seed, Func<Random, T> one) {
            var random = new Random(seed);
            return Enumerable.Range(0, 400).Select(i => Enumerable.Range(0, i % 6).Select(_ => one(random)).ToArray()).ToList();
        }
        private static nint Somebody(Random random) => People[random.Next(People.Length)];

        private static void HandStrokes() {
            var scenes = Made(52, r => (From: Somebody(r), On: Somebody(r), Which: r.Next(3, 5), Finger: r.Next(2) == 0))
                .Select(now => (Now: now, Is: Strokes.Of(Strokes.None, now.Select(s => new Stroke(s.From, s.On, s.Which, s.Finger)).ToList()))).ToList();
            Ask("strokes: that hand fingers", scenes, s => Two.SelectMany(p => new[] { 3, 4 }.Select(which => {
                foreach(var o in s.Now) if(o.Finger && o.From == p.One && o.On == p.Other && o.Which == which) return (true, s.Is.Fingers(p.One, p.Other, which));
                return (false, s.Is.Fingers(p.One, p.Other, which));
            })));
            Ask("strokes: fingers in them", scenes, s => People.Select(me => {
                foreach(var (from, _, _, finger) in s.Now) if(from == me && finger) return (true, s.Is.Fingered(me));
                return (false, s.Is.Fingered(me));
            }));
            Ask("strokes: strokes themselves", scenes, s => People.Select(me => {
                foreach(var (from, on, _, finger) in s.Now) if(from == me && on == me && !finger) return (true, s.Is.OnSelf(me, finger: false));
                return (false, s.Is.OnSelf(me, finger: false));
            }));
            Ask("strokes: fingers themselves", scenes, s => People.Select(me => {
                foreach(var (from, on, _, finger) in s.Now) if(from == me && on == me && finger) return (true, s.Is.OnSelf(me, finger: true));
                return (false, s.Is.OnSelf(me, finger: true));
            }));
        }

        private static void Kissed() {
            // (their lips, and some points of skin)
            var scenes = Made(53, r => (Kisser: Somebody(r), Target: Somebody(r), Vertex: r.Next(2) == 0 ? -2 : r.Next(3), Tilt: new Vector2(r.NextSingle(), 0), Sounds: r.Next(3)))
                .Select(now => (Now: now, Is: Kisses.Of(Kisses.None, now.Select(k => new KissLink(k.Kisser, k.Target, k.Vertex, k.Tilt, k.Sounds)).ToList()))).ToList();
            Ask("kisses: kisses somebody", scenes, s => People.Select(who => {
                foreach(var k in s.Now) if(k.Kisser == who) return (true, s.Is.By(who));
                return (false, s.Is.By(who));
            }));
            Ask("kisses: their lips are in one", scenes, s => People.Select(actor => {
                foreach(var k in s.Now) if(k.Kisser == actor || (k.Target == actor && k.Vertex == -2)) return (true, s.Is.Lips(actor));
                return (false, s.Is.Lips(actor));
            }));
        }

        private static void Oral() {
            var scenes = Made(54, r => (From: Somebody(r), On: Somebody(r), Lick: r.Next(2) == 0, Hole: Holes[r.Next(2)]))
                .Select(now => (Now: now, Is: Mouths.Of(Mouths.None, now.Select(o => new OralLink(o.From, o.On, o.Lick, o.Hole, default)).ToList()))).ToList();
            Ask("mouths: theirs is one", scenes, s => People.Select(who => {
                foreach(var o in s.Now) if(o.On == who) return (true, s.Is.By(who));
                return (false, s.Is.By(who));
            }));
            Ask("mouths: in one, on either side", scenes, s => People.Select(who => {
                foreach(var o in s.Now) if(o.On == who || o.From == who) return (true, s.Is.Has(who));
                return (false, s.Is.Has(who));
            }));
            Ask("mouths: this one's on that one, and whether it licks", scenes, s => Two.Select(p => {
                var (moved, licks) = (false, false);
                foreach(var oral in s.Now) if(oral.From == p.One && oral.On == p.Other) { moved = true; licks = oral.Lick; break; }
                var now = s.Is.Between(p.One, p.Other);
                return ((moved, licks), (now != null, now?.Lick ?? false));
            }));
        }

        private static void Carried() {
            float[] weights = [0f, .0005f, .001f, .002f, 1f];
            var scenes = Made(55, r => new CarryPair(Somebody(r), Somebody(r), weights[r.Next(weights.Length)])).Select(now => (Now: now, Is: Carries.Of(Carries.None, now.ToList()))).ToList();
            Ask("carried: in one", scenes, s => People.Select(who => {
                foreach(var c in s.Now) if(c.Carrier == who || c.Carried == who) return (true, s.Is.Has(who));
                return (false, s.Is.Has(who));
            }));
            Ask("carried: in one that moves them", scenes, s => People.Select(who => {
                foreach(var c in s.Now) if(c.Weight > .001f && (c.Carrier == who || c.Carried == who)) return (true, s.Is.Moves(who));
                return (false, s.Is.Moves(who));
            }));
        }

        /// <summary>Each of the others as the DPS (Published): the same stays, something else about one doesn't, no list and an empty one are none.</summary>
        private static void OthersPublished() {
            var scene = new Scene(new(), new());
            void One<TFact, T>(string what, TFact none, Func<TFact, List<T>?, TFact> of, Func<TFact> now, Action<TFact> publish, T first, T second, params T[] others) where TFact : Fact<T> where T : IEquatable<T> {
                Check($"{what}: none at first", ReferenceEquals(now(), none) && none.Count == 0);
                List<T> going = [first, second];
                publish(of(now(), going));
                var was = now();
                publish(of(now(), [first, second]));
                Check($"{what}: the same ones again, the same facts", ReferenceEquals(now(), was) && was.Count == 2);
                Check($"{what}: something else about one, other facts", others.All(o => !ReferenceEquals(of(was, [first, o]), was)) && !ReferenceEquals(of(was, [second, first]), was) && !ReferenceEquals(of(was, [first]), was));
                var seen = new List<T>();
                foreach(var o in was) seen.Add(o);
                Check($"{what}: gone through in their order", seen.SequenceEqual(going));
                long Left() {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    for(var i = 0; i < 100; i++) { publish(of(now(), going)); foreach(var o in now()) if(!o.Equals(first) && !o.Equals(second)) throw new InvalidOperationException(); }
                    return GC.GetAllocatedBytesForCurrentThread() - before;
                }
                Left();
                var left = Left();
                Check($"{what}: a hundred frames of the same, nothing left for the garbage collector", left == 0, $"{left} bytes");
                publish(of(now(), null));
                Check($"{what}: no list, none", ReferenceEquals(now(), none));
                Check($"{what}: an empty one, none", ReferenceEquals(of(was, []), none));
            }
            One("strokes", Strokes.None, Strokes.Of, () => scene.Strokes, scene.Publish, new Stroke(1, 2, 3, false), new Stroke(3, 2, 4, true), new Stroke(3, 2, 4, false), new Stroke(3, 2, 3, true));
            One("kisses", Kisses.None, Kisses.Of, () => scene.Kisses, scene.Publish, new KissLink(1, 2, -2, default, 0), new KissLink(3, 2, 7, new(.5f, 0), 1),
                new KissLink(3, 2, 8, new(.5f, 0), 1), new KissLink(3, 2, 7, new(.6f, 0), 1), new KissLink(3, 2, 7, new(.5f, 0), 2));
            One("mouths", Mouths.None, Mouths.Of, () => scene.Mouths, scene.Publish, new OralLink(1, 2, false, Holes[0], default), new OralLink(3, 2, true, Holes[1], (true, 0, 0, 0, true, 2, 0, false, 0)),
                new OralLink(3, 2, false, Holes[1], (true, 0, 0, 0, true, 2, 0, false, 0)), new OralLink(3, 2, true, Holes[0], (true, 0, 0, 0, true, 2, 0, false, 0)), new OralLink(3, 2, true, Holes[1], (true, 0, 0, 0, true, 3, 0, false, 0)));
            One("carried", Carries.None, Carries.Of, () => scene.Carries, scene.Publish, new CarryPair(1, 2, 1f), new CarryPair(3, 4, .5f), new CarryPair(3, 4, .6f));
        }

        /// <summary>Turned off, logged out: none of each. What the makers keep themselves stays theirs.</summary>
        private static void AllOver() {
            Dictionary<nint, KissStance> kissStances = new() { [1] = new() };
            var scene = new Scene(kissStances, new() { [1] = [2] });
            scene.Publish(DpsLinks.Of(scene.Dps, [new(1, 2, 0, Holes[0])]));
            scene.Publish(Strokes.Of(scene.Strokes, [new(1, 2, 3, false)]));
            scene.Publish(Kisses.Of(scene.Kisses, [new(1, 2, -2, default, 0)]));
            scene.Publish(Mouths.Of(scene.Mouths, [new(1, 2, false, Holes[0], default)]));
            scene.Publish(Carries.Of(scene.Carries, [new(1, 2, 1f)]));
            var (dps, kisses) = (scene.Dps, scene.Kisses);
            Check("(one of each going)", scene.Dps.Count + scene.Strokes.Count + scene.Kisses.Count + scene.Mouths.Count + scene.Carries.Count == 5);
            scene.Over();
            Check("over: none of each", scene.Dps == DpsLinks.None && scene.Strokes == Strokes.None && scene.Kisses == Kisses.None && scene.Mouths == Mouths.None && scene.Carries == Carries.None);
            Check("...whoever's reading on in one still has it, the makers what's theirs", dps.Has(1) && kisses.By(1) && scene.Stances.Has(1) && scene.Posed.Has(1, 2));
        }

        /// <summary>What changes while the bones are posed: each question as it is at that moment, not as it was when somebody last looked.</summary>
        private static void UnderWay() {
            var random = new Random(56);
            Dictionary<nint, KissStance> kissStances = new();
            Dictionary<nint, HashSet<int>> handsPosedNow = new();
            var scene = new Scene(kissStances, handsPosedNow);
            var (stances, posed) = (scene.Stances, scene.Posed);   // (kept by whoever asked: no older for it)
            var (wrong, asked, had) = (new List<string>(), 0, 0);
            void Same<T>(string what, T was, T now) { asked++; if(!EqualityComparer<T>.Default.Equals(was, now)) wrong.Add(what); }
            for(var i = 0; i < 2000; i++) {
                var who = Somebody(random);
                switch(random.Next(5)) {
                    case 0: kissStances[who] = new() { W = random.NextSingle() }; break;
                    case 1: kissStances.Remove(who); break;
                    case 2: case 3:
                        if(!handsPosedNow.TryGetValue(who, out var bones)) handsPosedNow[who] = bones = new();
                        bones.Add(random.Next(4));
                        break;
                    default: if(random.Next(4) == 0) handsPosedNow.Clear(); break;
                }
                Same("how many stances", kissStances.Count, stances.Count);
                Same("who's posed", string.Join(' ', handsPosedNow.Keys), string.Join(' ', posed.Who));
                foreach(var one in People) {
                    Same("has a stance", kissStances.ContainsKey(one), stances.Has(one));
                    Same("the stance", kissStances.TryGetValue(one, out var stance) ? stance : null, stances.Of(one));
                    Same("posed", handsPosedNow.ContainsKey(one), posed.Has(one));
                    if(kissStances.ContainsKey(one)) had++;
                    for(var bone = 0; bone < 4; bone++) Same("that bone posed", handsPosedNow.TryGetValue(one, out var set) && set.Contains(bone), posed.Has(one, bone));
                }
            }
            Check($"legs held and bones posed, asked while they change ({asked} asked)", wrong.Count == 0 && had > 100, string.Join(", ", wrong.Distinct()));
            long Left() {
                var before = GC.GetAllocatedBytesForCurrentThread();
                for(var i = 0; i < 100; i++) foreach(var one in scene.Posed.Who) if(scene.Stances.Has(one) && scene.Stances.Of(one) != null && scene.Posed.Has(one, 1)) had++;
                return GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Left();
            var left = Left();
            Check("...nothing left for the garbage collector", left == 0, $"{left} bytes");
        }

        // ---- put in place

        private static void Published() {
            var scene = new Scene(new(), new());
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
