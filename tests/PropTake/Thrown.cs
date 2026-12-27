using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using Framework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace GrabbySlappy.Tests;

/// <summary>A can thrown into two of a pair's, with room for one more of your own: one of them is yours from then on, the other stays theirs.</summary>
internal static unsafe class Thrown {
    private const float Floor = 5;

    /// <summary>The game's own look along a line: a floor, nothing else.</summary>
    [UnmanagedCallersOnly] private static byte Down(nint module, RaycastHit* hit, Vector3* from, Vector3* way, float far, int layer, int* flags) {
        if(way->Y > -.01f || from->Y < Floor) return 0;
        var by = (from->Y - Floor) / -way->Y;
        if(by > far) return 0;
        var at = *from + *way * by;
        (hit->Point, hit->V1, hit->V2, hit->V3, hit->Distance) = (at, at, at + Vector3.UnitZ, at + Vector3.UnitX, by);
        return 1;
    }

    private static object Of(object on, string name) => Headless.Field(on.GetType(), name)!.GetValue(on)!;

    internal static void Look(Headless h, nint me, Action<bool, string> check) {
        float[]? Toss(string text) => (float[]?)Of(h.Call("propWords.RpReadMore", text)!, "Toss");
        check(Toss("j0:0:0:0") == null && Toss("j4e-23:0:0:0") == null, "a tossed cigarette: a turn too small to use is ignored");
        check(Toss("j0:0.707:0:0.707") is [0, .707f, 0, .707f] && Toss("j0:0:0:0:0:0:6") is [0, 0, 0, 0, 0, 0, 6], "...a rounded turn and a toss without speed or spin are both read");

        h.Call("props.Clear");
        // (where the game keeps itself: a place that says where)
        var game = (Framework*)NativeMemory.AllocZeroed((nuint)sizeof(Framework));
        game->BGCollisionModule = (BGCollisionModule*)NativeMemory.AllocZeroed((nuint)sizeof(BGCollisionModule));
        var place = (nint*)NativeMemory.AllocZeroed((nuint)sizeof(nint));
        *place = (nint)game;
        Headless.Asked(typeof(Framework), "Instance", (nint)place);
        Headless.Asked(typeof(BGCollisionModule), "RaycastMaterialFilter", (nint)(delegate* unmanaged<nint, RaycastHit*, Vector3*, Vector3*, float, int, int*, byte>)&Down);
        h.Call("propHands.RpTrack", me, false);
        var scene = h.Call("props.SceneNow")!;
        var put = scene.GetType().GetMethod("Put", [typeof(long), typeof(Vector3), typeof(float)])!;
        var take = h.Its("props").GetType().GetMethod("Equip", Headless.Any)!;
        object Item(Vector3 at, int side = -1, bool test = false) {
            object?[] a = [me, side, "rp_can_cola", 1f, null, test ? (nint)Convert.ToInt64(h.Call("propBench.RpTestFree")) : 0];
            var item = take.Invoke(h.Its("props"), a) ?? throw new InvalidOperationException($"no can: {a[4]}");
            if(side < 0) put.Invoke(scene, [Id(item), at, 0f]);
            return item;
        }
        long Id(object item) => Convert.ToInt64(Of(Of(item, "P"), "Id"));

        var stood = new Vector3(101, Floor, 80);
        for(var i = 0; i < 38; i++) Item(new Vector3(104 + i % 8 * .4f, Floor, 84 + i / 8 * .4f));
        var theirs = new List<object>();
        for(var i = 0; i < 2; i++) {
            var item = Item(stood + new Vector3(i * .075f, 0, 0), test: true);
            foreach(var (name, value) in new (string, object)[] { ("Test", false), ("From", "TESTPAL22"), ("Key", $"theirs{i}") }) Headless.Set(item, name, value);
            Headless.Set(Of(item, "P"), "Owner", 0x7777L);
            theirs.Add(item);
        }
        var mine = Item(default, 0);
        Headless.Set(mine, "Shown", true);
        Headless.Set(mine, "DrawnAt", stood + new Vector3(-.3f, .10f, 0));
        Headless.Set(mine, "DrawnTurn", Quaternion.Identity);
        h["propDoings.rpSaid"] = "";
        check(h.Call("tumbling.RpLetFly", mine, new Vector3(3.5f, .3f, 0), Vector3.Zero, (nint)0, null, false) is true, "a can's thrown at two of a pair's");
        check(h.Call("tumbling.RpTumbleWaits", mine) is true, "...nothing said till it's known where it ends");

        var (things, falls, items) = ((IDictionary)h.Get("tumbling.rpRun.Things")!, (IDictionary)h.Get("tumbling.rpFalls")!, (IDictionary)h.Get("props.items")!);
        var throwing = h.Its("throwing");
        var step = throwing.GetType().GetMethod("UpdateRpTumble", Headless.Any)!.CreateDelegate<Action>(throwing);
        object[] Theirs() => theirs.Where(t => ((string)Of(t, "From")).Length > 0).ToArray();
        var frames = 0;
        for(; frames < 600 && ((string)h.Get("propDoings.rpSaid")!).Length == 0; frames++) { h["lastDt"] = 1 / 60f; step(); }
        var left = Theirs();
        check(frames < 600 && left.Length == 1 && items.Count == 41, $"...one of them's yours then, for the other there's no room ({frames} frames, {left.Length} still theirs)");
        if(left.Length != 1) return;
        var id = Id(left[0]);
        check(!things.Contains(id) && !falls.Contains(id) && ((ICollection)h.Get("tumbling.rpRunGone")!).Count == 0, "...that one's forgotten in the same frame, not moved on once more");

        var fall = falls[Id(mine)]!;
        var until = Of(fall, "SaidTill");
        string Said() => (string)h.Call("propWords.RpSayMore", mine, 0L)!;
        Headless.Set(fall, "SaidTill", double.PositiveInfinity);
        var more = Said();
        var heard = h.Call("propWords.RpReadMore", more[1..])!;
        var lies = (string)Of(heard, "Lies");
        var flies = (string)Of(heard, "Flies");
        check(h.Call("tumbling.RpTumbleWaits", mine) is false && lies.Length == 7 && flies.Length == 31, "...a pair hears how yours lies and how it got there");
        Headless.Set(fall, "SaidTill", double.NegativeInfinity);
        var later = Said();
        check(later.EndsWith($";q{lies}", StringComparison.Ordinal) && more == later + $";v{flies}", "...later, only how it lies");
        Headless.Set(fall, "SaidTill", until);

        var resting = Item(stood, test: true);
        Headless.Set(resting, "From", "TESTPAL22");
        var other = Id(resting);
        check(h.Call("tumbling.RpTumbleHears", resting, stood, lies, "") is true && falls.Contains(other) && !things.Contains(other), "a pair's can already lying there, no flight seen");
        h.Call("props.Remove", other);
        check(!falls.Contains(other) && falls[Id(mine)] == fall, "...put away, only its own fall is forgotten");

        // (as the pair's word for it does each frame)
        var back = stood + new Vector3(theirs.IndexOf(left[0]) * .075f, 0, 0);
        check(h.Call("tumbling.RpTumbleHears", left[0], back, "", "") is false, "...the pair can put it straight back");
        put.Invoke(scene, [id, back, 0f]);
        for(var i = 0; i < 600 && h.Get("tumbling.rpRun.Idle") is false; i++) step();
        check(items.Contains(id) && Theirs().Length == 1 && items.Contains(Id(mine)) && h.Get("tumbling.rpRun.Idle") is true, "...and all of it comes to rest");

        var bodies = (IList)h.Get("tumbling.rpRun.T.All")!;
        bool Gone(long which) => !things.Contains(which) && !bodies.Cast<object>().Any(b => (long)Of(b, "Id") == which);
        var before = bodies.Count;
        h.Call("props.Remove", Id(mine));
        check(Gone(Id(mine)) && bodies.Count == before - 1, "...put away while all is still, it can't be hit by the next throw");

        h.Call("tumbling.RpRunSet");
        check(things.Contains(id) && h.Call("props.scene.PickUp", (long)me, id, h.Call("props.RpHand", 0)) is true, "...the other can is picked up");
        h.Call("tumbling.RpRunSet");
        check(items.Contains(id) && Gone(id), "...still in the hand, out of the way before the first step");
        h.Call("props.Clear");

        var last = Item(default, 0);
        check(h.Call("tumbling.RpLetFly", last, Vector3.UnitX, Vector3.Zero, (nint)0, null, false) is true && h.Get("tumbling.rpRun.Idle") is false, "one last throw");
        h.Call("props.Remove", Id(last));
        step();
        check(h.Get("tumbling.rpRun.Idle") is true && Gone(Id(last)), "...the last prop put away in mid-air, the run stops");
        h.Call("props.Clear");
    }
}
