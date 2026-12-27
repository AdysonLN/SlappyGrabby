using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using Framework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;
using GameControl = FFXIVClientStructs.FFXIV.Client.Game.Control.Control;

namespace GrabbySlappy.Tests;

/// <summary>Ten seconds of all that smokes, steams, burns, bubbles and pours at once, chance beginning the same each time: every half second as it was
/// before (smoke.txt, written by the build of ec566ae). dotnet run --project tests/PropTake -- smoke: writes it anew.</summary>
internal static unsafe class Smoke {
    private static Headless h = null!;
    private static nint me;
    private static object scene = null!;
    private static readonly Dictionary<string, object> items = new();
    private static readonly Vector3 There = new(100, 6, 80);

    // ---- where the build has it

    /// <summary>One of the effects' own, by whose field it is and its name.</summary>
    private static object Its(string whose, string field) => Of(Of(h.Get("propEffects")!, whose)!, field)!;
    private static void Do(object on, string what, params object[] with) => on.GetType().GetMethod(what, Headless.Any)!.Invoke(on, with);
    private static void Step() { Do(h.Get("propEffects")!, "Hear", scene); Do(h.Get("propEffects")!, "Step", scene, 1 / 60f); }

    // ----

    private static object? Of(object on, string name) => Named(on, name).GetValue(on);
    /// <summary>A field, or what a class was given and has kept.</summary>
    private static FieldInfo Named(object on, string name) => Headless.Field(on.GetType(), name) ?? Headless.Field(on.GetType(), $"<{name}>P") ?? throw new MissingFieldException(on.GetType().Name, name);
    private static object P(string item) => Of(items[item], "P")!;
    [UnmanagedCallersOnly] private static nint Nothing(nint a, nint b, nint c, nint d) => 0;

    private static object Item(string name, string type, Vector3 at, float fill = 1) {
        object?[] a = [me, -1, type, fill, null, (nint)Convert.ToInt64(h.Call("propBench.RpTestFree"))];
        var item = h.Its("props").GetType().GetMethod("Equip", Headless.Any)!.Invoke(h.Its("props"), a) ?? throw new InvalidOperationException($"{type}: {a[4]}");
        Headless.Set(item, "Shown", true);
        Headless.Set(item, "DrawnAt", at);
        return items[name] = item;
    }

    private static void Raise(string what, params object[] with) => ((Delegate)Of(scene, what)!).DynamicInvoke(with);

    /// <summary>Everything there is to see each half second, as a line of numbers.</summary>
    private static List<string> Run() {
        // (nothing there to come up against)
        var game = NativeMemory.AllocZeroed(0x40000);
        Headless.Asked(typeof(Framework), "Instance", (nint)game);
        ((Framework*)game)->BGCollisionModule = (BGCollisionModule*)NativeMemory.AllocZeroed(0x1000);
        Headless.Asked(typeof(BGCollisionModule), "RaycastMaterialFilter", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint>)&Nothing);
        // (a camera that has all of it before it)
        var control = (GameControl*)NativeMemory.AllocZeroed((nuint)sizeof(GameControl));
        control->ViewProjectionMatrix = Matrix4x4.CreateLookAt(There + new Vector3(0, .6f, -4), There, Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(1, 1.6f, .1f, 500);
        Headless.Asked(typeof(GameControl), "Instance", (nint)control);
        // (what's shown is to be found where it's shown)
        h["frameLists"] = RuntimeHelpers.GetUninitializedObject(Headless.PluginType.GetNestedType("FrameLists", Headless.Any)!);
        var overlay = h.Get("overlay")!;
        var hooks = Headless.Field(overlay.GetType(), "hooks")!;
        hooks.SetValue(overlay, RuntimeHelpers.GetUninitializedObject(hooks.FieldType));
        h["viewSize"] = new Vector2(2560, 1440);
        h.Call("propHands.RpTrack", me, false);
        scene = h.Call("props.SceneNow")!;

        Item("cigarette", "rp_cigarette", There);
        Headless.Set(P("cigarette"), "Lit", true);
        Item("cigar", "rp_cigar", There + new Vector3(.8f, 0, 0));
        Headless.Set(P("cigar"), "Lit", true);
        // (a floor under it, a metre down)
        var under = (Dictionary<(int, int), (float, int)>)Of(Of(items["cigar"], "Ground")!, "known")!;
        for(var x = -12; x <= 12; x++) for(var z = -12; z <= 12; z++) under[((int)MathF.Floor((There.X + .8f) / .06f) + x, (int)MathF.Floor(There.Z / .06f) + z)] = (There.Y - 1, int.MaxValue);
        Item("lighter", "rp_lighter", There + new Vector3(-.4f, 0, .2f));
        Item("torch", "rp_torch", There + new Vector3(-.8f, 0, .2f));
        Item("cup", "rp_cup", There + new Vector3(.3f, -.2f, .1f));
        Headless.Set(P("cup"), "Heat", 1f);
        Item("pot", "rp_teapot", There + new Vector3(.5f, -.2f, .1f));
        Headless.Set(P("pot"), "Heat", .8f);
        Item("fizzy", "rp_highball", There + new Vector3(-.2f, -.2f, .1f));
        Headless.Set(P("fizzy"), "Fizzy", true);
        Item("soap", "rp_bubbles", There + new Vector3(0, 0, .5f));
        Headless.Set(P("soap"), "Busy", true);
        Headless.Set(P("soap"), "WandOut", true);
        Item("bottle", "rp_whiskey", There + new Vector3(1.1f, .3f, 0));
        Headless.Set(items["bottle"], "DrawnTurn", Quaternion.CreateFromAxisAngle(Vector3.UnitX, 2.2f));
        Item("glass", "rp_rocks", There + new Vector3(1.1f, 0, -.1f), .3f);
        Item("far bottle", "rp_whiskey", There + new Vector3(0, .3f, 9));
        Item("far glass", "rp_rocks", There + new Vector3(0, 0, 9), .3f);
        Item("spilt", "rp_wine", There + new Vector3(1.6f, 0, 0));
        Headless.Set(items["spilt"], "DrawnTurn", Quaternion.CreateFromAxisAngle(Vector3.UnitX, 2.6f));
        var id = (string of) => Convert.ToInt64(Of(P(of), "Id"));

        // (the air's chance is what's heard of them's too)
        var chance = new Random(7);
        foreach(var whose in new[] { "air", "sounds" }) { var on = Of(h.Get("propEffects")!, whose)!; Named(on, "chance").SetValue(on, chance); }
        var soap = Its("soap", "bubbles");
        Headless.Field(soap.GetType(), "by")!.SetValue(soap, new Random(11));

        var (faces, pours, heard) = ((IList)Of(scene, "faces")!, (IList)Of(scene, "running")!, (IList)Of(scene, "heard")!);
        var (face, pour, sound) = (faces.GetType().GetGenericArguments()[0], pours.GetType().GetGenericArguments()[0], heard.GetType().GetGenericArguments()[0]);
        object Made(Type of, params (string Name, object Value)[] with) {
            var by = of.GetConstructors().MaxBy(c => c.GetParameters().Length)!;
            return by.Invoke(by.GetParameters().Select(p => with.FirstOrDefault(w => w.Name == p.Name) is { Name: not null } given ? given.Value : p.HasDefaultValue && p.DefaultValue != null ? p.DefaultValue : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray());
        }
        var said = (IEnumerable)Of(h.Get("soundPlayer")!, "asked")!;
        var slots = Of(overlay, "slots")!;
        var shown = (Array)Of(slots, "shown")!;
        var lines = new List<string>();
        for(var i = 0; i < 600; i++) {
            var t = i / 60f;
            h["renderFrame"] = 1000 + i;
            h["lastDt"] = 1 / 60f;
            // (the cigarette still at first, then taken along, then still again)
            var gone = Math.Clamp(t - 3, 0, 2) * .8f;
            Headless.Set(items["cigarette"], "DrawnAt", There + new Vector3(gone, .05f * MathF.Sin(t * 3), 0));
            Headless.Set(items["cup"], "DrawnAt", There + new Vector3(.3f, -.2f + .1f * MathF.Sin(t), .1f));
            foreach(var burns in new[] { "lighter", "torch" }) {
                var on = t % 3 is > 1 and < 2.5f;
                Headless.Set(P(burns), "Action", on ? 1f : 0f);
                Headless.Set(P(burns), "Flame", on ? .9f : 0f);
            }
            Headless.Set(P("soap"), "Blows", t < 6 ? .8f : 0f);
            Headless.Set(items["spilt"], "Spilling", t is > 5 and < 6.5f);
            faces.Clear(); pours.Clear(); heard.Clear();
            if(t % 4 is > 2 and < 3) faces.Add(Made(face, ("Actor", (long)me), ("Exhale", .9f)));
            if(t is > 1 and < 4) { pours.Add(Made(pour, ("From", id("bottle")), ("To", id("glass")), ("Rate", 40f))); pours.Add(Made(pour, ("From", id("far bottle")), ("To", id("far glass")), ("Rate", 40f))); }
            if(i % 100 == 50) foreach(var (what, of) in new[] { ("strike", ""), ("breath", ""), ("bite", "rp_cookie"), ("put", "rp_togo"), ("put", "rp_wine") }) heard.Add(Made(sound, ("Actor", (long)me), ("What", what), ("At", There), ("Of", of)));
            if(i % 150 == 149) Raise("Fell_", P("cigar"), .7f);
            if(i is 400 or 430) Raise("Knocked", P("cigarette"), There, i == 400 ? 0f : 2f);
            if(i == 450) Do(Of(h.Get("propEffects")!, "Sparks")!, "Glitter", There, Vector3.UnitY, 4f, 1f);
            Step();
            if(i % 30 != 29) continue;
            var line = new List<string> { i.ToString() };
            void Say(double v) => line.Add(v.ToString("0.###", CultureInfo.InvariantCulture));
            void All(IEnumerable all, params string[] what) {
                var n = 0;
                var sums = new double[what.Length];
                foreach(var one in all) {
                    n++;
                    for(var k = 0; k < what.Length; k++) sums[k] += Of(one, what[k]) switch { Vector3 v => Vector3.Dot(what[k] == "At" && v.X > 50 ? v - There : v, new(1, 2, 3)), var v => Convert.ToDouble(v) };
                }
                Say(n);
                foreach(var sum in sums) Say(sum);
            }
            All((IEnumerable)Its("air", "puffs"), "At", "Go", "Age", "Life", "To", "Turn", "Tile");
            All(((IDictionary)Its("pours", "runs")).Values.Cast<object>().Select(r => Of(r, "Stream")!), "count", "dropCount");
            foreach(var slot in new[] { 4, 5 }) {   // (OverlayLayer.Smoke, Pour)
                if(shown.GetValue(slot) is not { } frame) { Say(0); continue; }
                var count = (int)Of(frame, "Count")!;
                if(slot == 4) All(((Array)Of(frame, "Puffs")!).Cast<object>().Take(count), "At", "Size", "Thick", "Turn", "Tile", "Stretch", "Hot"); else Say(count);
            }
            var queue = said.Cast<ITuple>().ToArray();
            Say(queue.Length);
            Say(queue.Sum(q => (float)q[2]!));
            Say(((IDictionary)Its("sounds", "going")).Count);
            lines.Add(string.Join(' ', line));
        }
        h.Call("props.Clear");
        lines.Add($"let go of: {((ICollection)Its("air", "puffs")).Count} {((ICollection)Its("pours", "runs")).Count} {shown.Cast<object?>().Count(f => f != null)}");
        return lines;
    }

    /// <summary>What's let go of when: smoke turned off, a prop put away.</summary>
    private static void Ends(Action<bool, string> check) {
        h.Call("propHands.RpTrack", me, false);
        Item("soda", "rp_highball", There);
        Headless.Set(P("soda"), "Fizzy", true);
        Item("tea", "rp_cup", There);
        Headless.Set(P("tea"), "Heat", 1f);
        Item("wand", "rp_bubbles", There + new Vector3(0, 0, .5f));
        Headless.Set(P("wand"), "Busy", true);
        Headless.Set(P("wand"), "WandOut", true);
        Headless.Set(P("wand"), "Blows", .8f);
        Item("spilt", "rp_wine", There);
        Headless.Set(items["spilt"], "DrawnTurn", Quaternion.CreateFromAxisAngle(Vector3.UnitX, 2.6f));
        Headless.Set(items["spilt"], "Spilling", true);
        int Many(string whose, string field) => ((ICollection)Its(whose, field)).Count;
        int Soap() => ((ICollection)Of(Its("soap", "bubbles"), "All")!).Count;
        void Steps(int n) { for(var i = 0; i < n; i++) Step(); }
        Steps(150);
        var was = (Many("smoke", "smokers"), Many("steam", "cups"));
        foreach(var item in new[] { "soda", "tea" }) h.Call("props.Remove", Of(P(item), "Id")!);
        Steps(1);
        check(was == (1, 1) && Many("smoke", "smokers") + Many("steam", "cups") == 0, "a drink put away: nothing's kept of its bubbles or its steam");
        object? Pour() => ((IDictionary)Its("pours", "runs")).Values.Cast<object>().SingleOrDefault();
        var (floating, falling) = (Soap(), Pour());
        var config = h.Call("get_config")!;
        Headless.Set(config, "RpSmoke", false);
        Steps(1);
        check(floating > 0 && falling != null && Soap() == 0 && Pour() == falling, "smoke turned off: soap bubbles gone with it, even with nothing lit; a pour goes on as it was");
        Headless.Set(config, "RpSmoke", true);
        h.Call("props.Clear");
    }

    internal static void Look(Headless from, nint who, bool write, Action<bool, string> check) {
        (h, me) = (from, who);
        var now = Run();
        var file = Path.Combine(Headless.Meta("Here"), "smoke.txt");
        if(write) { File.WriteAllLines(file, now); Console.WriteLine($"written: {file}"); return; }
        var was = File.ReadAllLines(file);
        bool Same(string a, string b) {
            var (x, y) = (a.Split(' '), b.Split(' '));
            return x.Length == y.Length && x.Zip(y).All(p => p.First == p.Second || double.TryParse(p.First, CultureInfo.InvariantCulture, out var m) && double.TryParse(p.Second, CultureInfo.InvariantCulture, out var n) && Math.Abs(m - n) <= .02 + 1e-4 * Math.Abs(n));
        }
        var off = Enumerable.Range(0, Math.Max(was.Length, now.Count)).FirstOrDefault(i => i >= was.Length || i >= now.Count || !Same(was[i], now[i]), -1);
        check(off < 0, $"ten seconds of smoke, steam, flames, bubbles, pours and what's heard of them: as before{(off < 0 ? "" : $"\n     line {off + 1} was {was.ElementAtOrDefault(off)}\n     and is     {now.ElementAtOrDefault(off)}")}");
        check(now.Count == 21 && now.Take(20).All(l => l.Split(' ') is { Length: > 20 } n && int.Parse(n[1]) > 50), "...and there's something of it all along");
        Ends(check);
    }
}
