using System;
using System.Collections;
using System.Linq;
using System.Numerics;
using System.Reflection;

namespace GrabbySlappy.Tests;

/// <summary>A drink's colour on the glass that's there: what's kept of it, by the prop's number, and that it goes with the prop.</summary>
internal static class Colour {
    internal static void Look(Headless h, nint me, Func<int, nint> model, Action<bool, string> check) {
        var colour = h.Get("drinkColour")!;
        var known = (IDictionary)Headless.Field(colour.GetType(), "known")!.GetValue(colour)!;
        var loose = (IDictionary)Of(h.Get("looseModels")!, "loose")!;
        void Do(string what, params object[] with) => colour.GetType().GetMethod(what, Headless.Any)!.Invoke(colour, with);
        object Taken(string type) {
            object?[] a = [me, -1, type, 1f, null, (nint)Convert.ToInt64(h.Call("propBench.RpTestFree"))];
            return h.Its("props").GetType().GetMethod("Equip", Headless.Any)!.Invoke(h.Its("props"), a) ?? throw new InvalidOperationException($"{type}: {a[4]}");
        }
        void Arrives(object item) => loose[Activator.CreateInstance(typeof(ValueTuple<nint, nint>), me, Of(item, "Slot"))!] =
            Headless.New("LooseModels+Loose", ("Look", "glass"), ("Now", Headless.New("LooseModels+LooseModel", ("Model", model(16)), ("Look", "glass"))));
        string LookOf(object item) => (string)Of(item, "Look")!;

        var glass = Taken("rp_highball");
        var p = Of(glass, "P")!;
        var id = Of(p, "Id")!;
        var first = LookOf(glass);
        Headless.Set(glass, "Shown", true);
        Do("Step", glass, false);
        Headless.Set(p, "Liquid", new Vector3(.01f, .2f, .7f));
        Do("Look", glass, 1.0);
        var second = LookOf(glass);
        check(known.Count == 0 && first.Length > 0 && second != first, "a glass that has no model yet: nothing's kept of it, and it gets the look of what's in it now");
        Arrives(glass);
        Do("Step", glass, false);
        var its = known[id];
        check(its != null && known.Count == 1 && (bool)Of(its, "Can")!, "its model there: it can be changed on that");
        Headless.Set(p, "Liquid", new Vector3(.7f, .1f, .01f));
        Do("Look", glass, 2.0);
        check(LookOf(glass) == second, "...so another colour is no other look, and no other model");
        // (what's no model of ours has no tables, and never gets any)
        Headless.Set(its!, "From", -100.0);
        Headless.Set(its!, "At", -100.0);
        Do("Step", glass, false);
        Do("Look", glass, 3.0);
        check(!(bool)Of(its!, "Can")! && LookOf(glass) != second, "it couldn't be changed there for a while: a new look then");
        // (no tables on the stand-in: count the attempts by when it was last painted)
        var clock = Of(colour, "<clock>P")!;
        var failed = (double)Of(its!, "At")!;
        var now = failed + 1;
        Headless.Set(colour, "<clock>P", (Func<double>)(() => now));
        var other = Taken("rp_highball");
        var otherProp = Of(other, "P")!;
        var otherId = Of(otherProp, "Id")!;
        Headless.Set(otherProp, "Liquid", new Vector3(.7f, .1f, .01f));
        Arrives(other);
        Do("Step", other, true);
        Do("Step", glass, false);
        check(known[otherId] is { } fresh && (double)Of(fresh, "At")! == now && (double)Of(its!, "At")! == failed, "only the glass that failed waits");
        now = failed + 5;
        Do("Step", glass, false);
        check((double)Of(its!, "At")! == now, "the same glass is tried again after five seconds");
        Headless.Set(colour, "<clock>P", clock);
        h.Call("props.Remove", otherId);
        h.Call("props.Remove", id);
        check(known.Count == 0, "put away: nothing's kept of it");
        foreach(var type in new[] { "rp_rocks", "rp_purse_baguette", "rp_can_cola" }.Where(t => ((IDictionary)h.Get("propPack.rigs")!).Contains(t))) {
            var item = Taken(type);
            Headless.Set(item, "Shown", true);
            Arrives(item);
            Do("Step", item, false);
        }
        var kept = known.Count;
        h.Call("props.Forget", me);
        check(kept > 0 && known.Count == 0, "whoever has them gone: nothing's kept of theirs");
        var last = Taken("rp_rocks");
        Headless.Set(last, "Shown", true);
        Arrives(last);
        Do("Step", last, false);
        kept = known.Count;
        h.Call("props.Clear");
        check(kept == 1 && known.Count == 0, "all put away: nothing's kept");
        loose.Clear();
    }

    private static object? Of(object on, string name) => Headless.Field(on.GetType(), name)!.GetValue(on);
}
