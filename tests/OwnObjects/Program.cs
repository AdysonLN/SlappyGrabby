using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using ClientObjects = FFXIVClientStructs.FFXIV.Client.Game.Object.ClientObjectManager;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using SceneDraw = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;
using SceneObjectType = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType;
using Weapon = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Weapon;
using World = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.World;

namespace GrabbySlappy.Tests;

// What's ours in the world: taken away late enough, once, and only while it's ours. First its bookkeeping alone, on a made-up game; then the
// built plugin with it, outside the game - there everything that's gone is at an address nothing can be read at: a read ends this program.
//   dotnet run            today's Debug build
//   dotnet run -- <dll>   another one
internal static class Program {
    private static int failed;
    internal static void Check(string what, bool right) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}");
        if(!right) failed++;
    }

    // ---- loose models
    private sealed class Models {
        public readonly HashSet<nint> World = new(), Loaded = new();
        public bool NoWorld;
        public readonly List<nint> Hidden = new(), Destroyed = new();
        public readonly RetiredModels Retired;
        public Models(params nint[] there) {
            World.UnionWith(there);
            Retired = new(set => { set.UnionWith(World); return !NoWorld; }, m => World.Contains(m) ? Loaded.Contains(m) : throw new Exception("read what's gone"),
                m => { if(!World.Contains(m)) throw new Exception("hid what's gone"); Hidden.Add(m); },
                m => { if(!World.Remove(m)) throw new Exception("destroyed what's gone"); Destroyed.Add(m); });
        }
    }

    private static void Loose() {
        var m = new Models(1); m.Loaded.Add(1);
        m.Retired.Add(1, 0, 10, null);
        m.Retired.Step(10);
        Check("let go of: hidden in the same tick, not destroyed yet", m.Hidden.SequenceEqual([1]) && m.Destroyed.Count == 0);
        m.Retired.Step(10.29);
        Check("...nor just before its time", m.Destroyed.Count == 0);
        m.Retired.Step(10.31);
        Check("...then destroyed, hidden only once", m.Destroyed.SequenceEqual([1]) && m.Hidden.Count == 1 && m.Retired.Count == 0);

        m = new Models(1); var ended = 0;
        m.Retired.Add(1, 10, 10.1, () => ended++);
        for(var t = 10.1; t < 12; t += .1) m.Retired.Step(t);
        Check("dropped while loading: hidden, waited for, its weapon still taken", m.Hidden.Count == 1 && m.Destroyed.Count == 0 && ended == 0);
        m.Loaded.Add(1);
        m.Retired.Step(12);
        Check("...loaded: destroyed, its weapon free", m.Destroyed.Count == 1 && ended == 1);

        m = new Models(1); ended = 0;
        m.Retired.Add(1, 10, 10, () => ended++); m.Loaded.Add(1);
        m.Retired.Step(10.1);
        Check("loaded before its time's up: its weapon free already, the model not destroyed", ended == 1 && m.Destroyed.Count == 0);
        m.Retired.Step(10.5);
        Check("...said once", ended == 1 && m.Destroyed.Count == 1);

        m = new Models(1); ended = 0;
        m.Retired.Add(1, 10, 11, () => ended++);
        m.Retired.Step(15.9);
        var waited = m.Destroyed.Count == 0;
        m.Retired.Step(16);
        Check("one that never loads: destroyed when it's 6 s old", waited && m.Destroyed.Count == 1 && ended == 1);

        m = new Models(1); m.Loaded.Add(1);
        m.Retired.Add(1, 0, 10, null); m.Retired.Add(1, 0, 10.2, null); m.Retired.Add(0, 0, 10, null);
        for(var t = 10.0; t < 12; t += .1) m.Retired.Step(t);
        Check("dropped twice: destroyed once", m.Destroyed.SequenceEqual([1]) && m.Retired.Count == 0);

        m = new Models(2); ended = 0;
        m.Retired.Add(1, 10, 10, () => ended++);
        Check("not in the world: forgotten, neither read, hidden nor destroyed", m.Retired.Step(10) == 1 && m.Hidden.Count == 0 && m.Destroyed.Count == 0 && m.Retired.Count == 0 && ended == 1);

        m = new Models(1); m.Loaded.Add(1);
        m.Retired.Add(1, 0, 10, null); m.Retired.Step(10);
        m.World.Clear(); m.Retired.Step(10.1); m.World.Add(1);   // (something new where it was)
        m.Retired.Step(11);
        Check("freed by the game while it waited, something else made there: that one's left alone", m.Destroyed.Count == 0 && m.Hidden.Count == 1);

        m = new Models(1); m.Loaded.Add(1); ended = 0;
        m.Retired.Add(1, 0, 10, () => ended++); m.Retired.Made(1);   // (freed and made again between two looks: the world never lacked it)
        m.Retired.Step(11);
        Check("...or a new one of ours, before anyone looked: it stays, the old one's weapon is free", m.Destroyed.Count == 0 && m.Hidden.Count == 0 && m.Retired.Count == 0 && ended == 1);
        m.Retired.Add(1, 0, 12, null); m.Retired.Step(12); m.Retired.Step(13);
        Check("...and goes when it's let go of itself", m.Destroyed.SequenceEqual([1]));

        m = new Models(1, 2) { NoWorld = true };
        m.Retired.Add(1, 0, 10, null); m.Retired.Add(2, 0, 10, null);
        Check("no world: all forgotten", m.Retired.Step(20) == 2 && m.Destroyed.Count == 0 && m.Retired.Count == 0);

        m = new Models(1, 2); ended = 0;
        m.Retired.Add(1, 10, 10, () => ended++); m.Retired.Add(2, 10, 10, null); m.Retired.Add(3, 10, 10, null);
        var gone = m.Retired.Step(10, all: true);
        Check("unloading: at once, still loading or not - but for what the world hasn't", m.Destroyed.Count == 2 && gone == 1 && ended == 1 && m.Retired.Count == 0);

        m = new Models(1, 2); var fails = new RetiredModels(set => { set.UnionWith(m.World); return true; }, _ => true, _ => { }, x => { m.Destroyed.Add(x); throw new Exception("invented"); });
        fails.Add(1, 0, 0, null); fails.Add(2, 0, 0, null);
        for(var i = 0; i < 4; i++) try { fails.Step(1 + i); } catch(Exception) { }
        Check("destroying one fails: not tried again, the other still goes", m.Destroyed.Order().SequenceEqual([1, 2]) && fails.Count == 0);
    }

    // ---- characters
    private sealed class Slots {
        public readonly Dictionary<ushort, nint> In = new();
        public readonly List<nint> Hidden = new(), Deleted = new();
        public readonly OwnCharacters Own;
        public Slots() => Own = new(i => In.GetValueOrDefault(i), i => Hidden.Add(In[i]), i => { Deleted.Add(In[i]); In.Remove(i); });
        public Own Make(ushort slot, nint who) { In[slot] = who; return Own.Made(slot, who); }
    }

    private static void Characters() {
        var s = new Slots(); var one = s.Make(10, 1);
        Check("one made: there", one is { Is: OwnIs.There, There: true, Index: 10, Address: 1 } && s.Own.Count == 1);
        s.Own.LetGo(one, 5, false);
        Check("a copy let go of: hidden, there a moment still", s.Hidden.SequenceEqual([1]) && s.Deleted.Count == 0 && one is { Is: OwnIs.Going, There: false } && s.Own.Going(1) && s.Own.Count == 0);
        s.Own.Step(5.2, false);
        var waited = s.Deleted.Count == 0;
        s.Own.Step(5.31, false);
        Check("...then deleted", waited && s.Deleted.SequenceEqual([1]) && one.Is == OwnIs.Gone && !s.Own.Going(1));

        s = new(); s.Make(10, 1); s.Make(11, 2); s.Make(12, 3); s.In.Remove(12);
        Check("one drawn, one waiting, one gone: one place kept", s.Own.WaitingForDraw(who => who == 1) == 1);

        s = new(); one = s.Make(10, 1);
        s.Own.LetGo(one, 5, false); s.Own.LetGo(one, 5.2, false);
        s.Own.Step(5.31, false);
        Check("let go of twice: hidden and deleted once, as long after the first", s.Hidden.Count == 1 && s.Deleted.Count == 1);

        s = new(); one = s.Make(10, 1); s.In[10] = 2;
        s.Own.LetGo(one, 5, false); s.Own.Step(6, false); s.Own.LetGo(one, 7, true);
        Check("its slot taken by another: gone, that one neither hidden nor deleted", s.Hidden.Count == 0 && s.Deleted.Count == 0 && one.Is == OwnIs.Gone && s.Own.Count == 0);

        s = new(); one = s.Make(10, 1);
        s.In[10] = 2; var moved = one.Is; s.In[10] = 1;
        Check("...and gone for good, whoever's at its address after", moved == OwnIs.Gone && one.Is == OwnIs.Gone);

        s = new(); one = s.Make(10, 1);
        s.Own.LetGo(one, 5, false); s.In[10] = 2; s.Own.Step(6, false);
        Check("...taken while it waited: left alone", s.Deleted.Count == 0);

        s = new(); one = s.Make(10, 1);
        s.Own.LetGo(one, 5, false); s.In.Remove(10); s.Own.Step(5.1, false); s.In[10] = 1; s.Own.Step(6, false);
        Check("...gone while it waited, another made in the same place: left alone", s.Deleted.Count == 0);

        s = new(); one = s.Make(10, 1);
        s.In.Remove(10); s.Own.Step(5, false); s.In[10] = 1;
        s.Own.LetGo(one, 6, false); s.Own.Step(7, false);
        Check("gone without anyone asking after it, another made in the same place: the bone update saw it, left alone", one.Is == OwnIs.Gone && s.Hidden.Count == 0 && s.Deleted.Count == 0 && s.Own.Count == 0);

        s = new(); one = s.Make(10, 1);
        s.Own.LetGo(one, 5, false); s.In.Remove(10); var next = s.Make(10, 1); s.Own.Step(6, false);
        Check("...or a new one of ours, before anyone looked: it stays, the old one's gone", s.Deleted.Count == 0 && s.Own.Count == 1 && next.There && one.Is == OwnIs.Gone);

        s = new(); one = s.Make(10, 1); s.In.Remove(10); next = s.Make(10, 1);
        s.Own.LetGo(one, 5, true);
        Check("the old one let go of after that: the new one in its place isn't touched", s.Hidden.Count == 0 && s.Deleted.Count == 0 && next.There && s.Own.All.SequenceEqual([next]));

        s = new(); one = s.Make(10, 1); s.Make(11, 2); s.Make(12, 3);
        s.Own.LetGo(one, 5, false); s.In[12] = 9;
        foreach(var own in s.Own.All) s.Own.LetGo(own, 5, true);
        s.Own.Step(5, true);
        Check("unloading: all of ours at once, those waiting too, nobody else's", s.Deleted.Order().SequenceEqual([1, 2]) && s.In.Values.SequenceEqual([9]));

        s = new(); var many = Enumerable.Range(10, 30).Select(i => s.Make((ushort)i, i)).ToArray();
        foreach(var own in many) s.Own.LetGo(own, 5 + own.Index * .01, false);
        for(var t = 5.0; t < 7; t += .016) s.Own.Step(t, false);
        Check("thirty made and removed: thirty deleted, nothing left", s.Deleted.Distinct().Count() == 30 && s.Deleted.Count == 30 && s.In.Count == 0 && s.Own.Count == 0);

        s = new(); one = s.Make(10, 1); var told = new List<string>();
        s.Own.OnceGone(() => told.Add("nobody going"));
        s.Own.LetGo(one, 5, false); s.Own.OnceGone(() => told.Add($"{s.Deleted.Count} deleted"));
        next = s.Make(11, 2); s.Own.LetGo(next, 5.2, false);
        s.Own.Step(5.2, false); var early = told.Count;
        s.Own.Step(5.31, false); s.Own.Step(5.6, false);
        Check("its collection: gone after it, not before, once, and not kept for one let go of later", early == 1 && told.SequenceEqual(["nobody going", "1 deleted"]));

        s = new(); one = s.Make(10, 1); next = s.Make(11, 2); told.Clear();
        s.Own.LetGo(one, 5, false); s.Own.LetGo(next, 5.2, false); s.Own.OnceGone(() => told.Add($"{s.Deleted.Count}"));
        s.In.Remove(11); s.Own.Step(5.25, false); early = told.Count; s.Own.Step(5.31, false);
        Check("...waits for all of them, one that went by itself too", early == 0 && told.SequenceEqual(["1"]));

        s = new(); one = s.Make(10, 1); told.Clear();
        s.Own.LetGo(one, 5, true); s.Own.OnceGone(() => told.Add("at once"));
        one = s.Make(10, 1); s.Own.LetGo(one, 6, false); s.Own.OnceGone(() => { told.Add("fails"); throw new Exception("invented"); }); s.Own.OnceGone(() => told.Add("still waiting"));
        for(var i = 0; i < 3; i++) try { s.Own.Step(6, true); } catch(Exception) { }
        Check("...unloading: at once, or with those still waiting. One that fails: not again, the next still done", told.SequenceEqual(["at once", "fails", "still waiting"]));

        s = new(); s.Own.LetGo(Own.None, 5, false); s.Own.LetGo(Own.None, 5, true);
        Check("none made: gone, and nothing's done", Own.None is { Is: OwnIs.Gone, Address: 0 } && s.Hidden.Count == 0 && s.Deleted.Count == 0);

        var tries = 0; s = new(); one = s.Make(10, 1); next = s.Make(11, 2);
        var fails = new OwnCharacters(i => s.In.GetValueOrDefault(i), _ => { }, _ => { tries++; throw new Exception("invented"); });
        one = fails.Made(10, 1); next = fails.Made(11, 2);
        fails.LetGo(one, 5, false); fails.LetGo(next, 5, false);
        for(var i = 0; i < 4; i++) try { fails.Step(6 + i, false); } catch(Exception) { }
        Check("deleting one fails: not tried again, the other still goes", tries == 2 && one.Is == OwnIs.Gone && next.Is == OwnIs.Gone);
    }

    private static void Job() {
        var ran = 0;
        var job = new LastJob(() => ran++);
        Check("the last job, called off before it began: does nothing when its turn comes", job.CallOff() && Run(job) == 0);
        job = new LastJob(() => ran++);
        Check("...begun: too late to call off, and done once", Run(job) == 1 && !job.CallOff() && Run(job) == 1);
        int Run(LastJob it) { it.Run(); return ran; }
    }

    private static int Main(string[] args) {
        Loose();
        Characters();
        Job();
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        Headless.Older = args.Length > 0;   // (what an older one hasn't got is left out)
        BuiltPlugin.Run();
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }
}

/// <summary>(A class of its own: the game's types are only known once Headless has loaded them.)</summary>
internal static class BuiltPlugin {
    private static readonly nint[] inSlot = new nint[240];
    private static readonly List<int> deleted = new();
    private unsafe delegate object? MakeCharacter(out Character* made, out string? crowded);
    private static int creations;
    [UnmanagedCallersOnly] private static uint Create(nint manager, uint slot, byte how) { creations++; inSlot[slot] = Ours; return slot; }
    [UnmanagedCallersOnly] private static nint CreateWeapon(nint info) { creations++; return InWorld(LightType - 1); }
    [UnmanagedCallersOnly] private static nint ByIndex(nint manager, ushort index) => index < inSlot.Length ? inSlot[index] : 0;
    [UnmanagedCallersOnly] private static void Delete(nint manager, ushort index, byte how) { deleted.Add(index); inSlot[index] = 0; }
    private static void Asked(Type of, string what, nint answer) => ((InteropGenerator.Runtime.Address)of.GetNestedType("Addresses", Headless.Any)!.GetField(what, Headless.Any)!.GetValue(null)!).Value = answer;

    private static readonly nint Gone = 0x10;
    private static readonly nint Ours = Headless.Someone("Proba Prima", 210, new(100, 5, 80)).Address, OursToo = Headless.Someone("Proba Tertia", 211, new(100, 5, 80)).Address,
        Theirs = Headless.Someone("Aliena Quarta", 212, new(100, 5, 80)).Address;

    private static void Case(string what, Func<Headless, bool> right) {
        Console.WriteLine($"     {what}");
        Console.Out.Flush();
        Array.Clear(inSlot);
        deleted.Clear();
        Headless.Around(Headless.Someone("Testa Probe", 0, new(100, 5, 80)));
        var h = Headless.Start();
        string? why = null;
        try { if(!right(h)) why = $"it isn't so (deleted: {string.Join(", ", deleted)})"; } catch(Exception ex) { why = (ex.InnerException ?? ex).ToString(); }
        Program.Check(what + (why == null ? "" : ": " + why), why == null);
    }
    // (something in the world: what kind it is it says itself; what it's drawn with taken away, and itself, is noted)
    private const uint LightType = (uint)SceneObjectType.Light;
    private static readonly List<nint> gone = new();
    [UnmanagedCallersOnly] private static uint IsLight(nint one) => LightType;
    [UnmanagedCallersOnly] private static uint IsNone(nint one) => LightType - 1;
    [UnmanagedCallersOnly] private static nint Noted(nint one) { gone.Add(one); return 0; }
    private static unsafe nint InWorld(uint type) {
        var one = (SceneObject*)NativeMemory.AllocZeroed(0x200);
        var table = (SceneObject.ObjectVirtualTable*)NativeMemory.AllocZeroed(0x200);
        (*(nint*)&table->GetObjectType, *(nint*)&table->CleanupRender, *(nint*)&table->Dtor) =
            (type == LightType ? (nint)(delegate* unmanaged<nint, uint>)&IsLight : (nint)(delegate* unmanaged<nint, uint>)&IsNone, (nint)(delegate* unmanaged<nint, nint>)&Noted, (nint)(delegate* unmanaged<nint, nint>)&Noted);
        one->VirtualTable = table;
        return (nint)one;
    }
    private static int Count(Headless h, string field) => ((ICollection)h.Get(field)!).Count;
    /// <summary>One of ours in that slot, as the plugin's own owner gives it out.</summary>
    private static object Made(Headless h, ushort index, nint address) {
        var own = Headless.Field(h.Get("ownObjects")!.GetType(), "characters")!.GetValue(h.Get("ownObjects"))!;
        return own.GetType().GetMethod("Made", Headless.Any)!.Invoke(own, [index, address])!;
    }

    internal static unsafe void Run() {
        Headless.AnswersSlots = true;
        Asked(typeof(ClientObjects), "GetObjectByIndex", (nint)(delegate* unmanaged<nint, ushort, nint>)&ByIndex);
        Asked(typeof(ClientObjects), "DeleteObjectByIndex", (nint)(delegate* unmanaged<nint, ushort, byte, void>)&Delete);

        bool HandsGone(Headless h, Action remove, bool failed = false) {
            inSlot[10] = Ours;
            var actor = Headless.New("ActorOne", ("Own", Made(h, 10, Ours)), ("Failed", failed));
            h.Put("actors", actor);
            h["actorHandsLast"] = actor;
            h["actorHandsShown"] = Ours;
            var grab = Headless.New("HandHold", ("Actor", OursToo));
            Headless.HandItems(actor).SetValue(grab, 0);
            h.Call("holds.KeepActorHands", Ours, Headless.Field(actor.GetType(), "Hands")!.GetValue(actor));
            h.Call("holds.KeepFor", OursToo);
            var hands = (IDictionary)h.Get("holds.gposeHands")!;
            var swing = (IDictionary)h.Get("othersSwing|grabbing.othersSwing")!;
            swing[Ours] = new float[] { 1, 0 };
            swing[OursToo] = new float[] { 0, 1 };
            remove();
            return Count(h, "actors") == 0 && h.Get("actorHandsLast") == null && (nint)h.Get("actorHandsShown")! == 0 &&
                Headless.HandValue(grab, "Releasing") is true && !hands.Contains(Ours) && !swing.Contains(Ours) && hands.Contains(OursToo) && swing.Contains(OursToo);
        }
        Case("an actor sent away takes its grabs and elbow swing with it", h => HandsGone(h, () => h.Call("ownActors.Remove|ActorRemove", Ours)));
        Case("...all sent away", h => HandsGone(h, () => h.Call("ActorsRemoveAll")));
        Case("...its look failed", h => HandsGone(h, () => h.Call("UpdateActors"), failed: true) && deleted.SequenceEqual([10]));
        Case("...somebody else in its slot, left alone", h => HandsGone(h, () => { inSlot[10] = Theirs; h.Call("UpdateActors"); }) && deleted.Count == 0);

        void ActorAndCopy(Headless h) {
            var actor = Headless.New("ActorOne", ("Own", Made(h, 10, Ours)), ("Drawn", true));
            h.Put("actors", actor);
            h["actorsShown"] = new[] { actor };
            Headless.Set(h.Get("copyForTests")!, "character", Made(h, 11, OursToo));
        }
        Case("turned off with an actor and the test copy out: both taken away", h => {
            ActorAndCopy(h);
            (inSlot[10], inSlot[11]) = (Ours, OursToo);
            h.Call("endings.TurnOffEverything");
            return deleted.Order().SequenceEqual([10, 11]) && Count(h, "actors") == 0 && Count(h, "actorsShown") == 0 && h.TestCopy == 0;
        });
        Case("...somebody else in the actor's slot by then: left alone", h => {
            ActorAndCopy(h);
            (inSlot[10], inSlot[11]) = (Theirs, OursToo);
            h.Call("endings.TurnOffEverything");
            return deleted.SequenceEqual([11]) && Count(h, "actors") == 0;
        });
        Case("logged out with those and a leash's stand-in out: all taken away", h => {
            ActorAndCopy(h);
            h.Put("standIns.ours", new object[] { Ours, 0 }, Headless.New("StandIns+StandIn", ("Own", Made(h, 12, Theirs)), ("Stage", 2)));
            (inSlot[10], inSlot[11], inSlot[12]) = (Ours, OursToo, Theirs);
            h.Call("endings.OnLogout", 0, 0);
            return deleted.Order().SequenceEqual([10, 11, 12]) && Count(h, "actors") == 0 && Count(h, "standIns.ours") == 0 && h.TestCopy == 0;
        });
        Case("unloading: every copy of ours there still is, nobody else's", h => {
            Made(h, 10, Ours); Made(h, 11, OursToo); Made(h, 12, Gone);
            (inSlot[10], inSlot[11]) = (Ours, Theirs);
            foreach(var stop in (Array)h.Call("Stops", Enum.Parse(Headless.Dll.GetType("GrabbySlappy.LeftWhy", true)!, "Unloaded"))!)
                if(stop!.GetType().GetProperty("Name")!.GetValue(stop) is "led and copies") ((Action)stop.GetType().GetProperty("Do")!.GetValue(stop)!)();
            return deleted.SequenceEqual([10]);
        });
        void Penumbra(List<string> deletes) => Headless.Plugins(new() {
            ["DeleteTemporaryCollection"] = args => { deletes.Add($"{((Guid)args[0]!).ToString()[..1]} with {string.Join(",", deleted)} deleted"); return 0; } });
        object Collections(Headless h) {
            var look = Headless.New("ActorLook", ("Collection", new Guid(0x10000000, 0, 0, new byte[8])));
            var actor = Headless.New("ActorOne", ("Own", Made(h, 10, Ours)), ("Look", look), ("Drawn", true));
            h.Put("actors", actor);
            h.Put("standIns.ours", new object[] { Ours, 0 }, Headless.New("StandIns+StandIn", ("Own", Made(h, 12, Theirs)), ("Stage", 2)));
            h["standInLooks.ownCollection"] = new Guid(0x20000000, 0, 0, new byte[8]);
            h.Put("standInLooks.collections", "classic", new Guid(0x20000000, 0, 0, new byte[8]), "gold", new Guid(0x30000000, 0, 0, new byte[8]));
            (inSlot[10], inSlot[12]) = (Ours, Theirs);
            return Headless.Field(h.Get("ownObjects")!.GetType(), "characters")!.GetValue(h.Get("ownObjects"))!;
        }
        Case("no bone update: characters go at once, their Penumbra collections right after each", h => {
            var deletes = new List<string>(); Penumbra(deletes);
            try {
                Collections(h);
                h.Call("ownActors.Remove|ActorRemove", Ours);
                h.Call("standIns.RemoveAll");
                return deletes.Order().SequenceEqual(["1 with 10 deleted", "2 with 10,12 deleted", "3 with 10,12 deleted"]);
            } finally { Headless.Plugins(null); }
        });
        Case("one still going: the collections wait for it, and go with it", h => {
            var deletes = new List<string>(); Penumbra(deletes);
            try {
                var own = Collections(h);
                // (one let go of while there was a bone update)
                inSlot[11] = OursToo;
                own.GetType().GetMethod("LetGo", Headless.Any)!.Invoke(own, [Made(h, 11, OursToo), 0d, false]);
                h.Call("ownActors.Remove|ActorRemove", Ours);
                h.Call("standIns.RemoveAll");
                var before = deletes.Count;
                own.GetType().GetMethod("Step", Headless.Any)!.Invoke(own, [1d, false]);
                return before == 0 && deletes.Order().SequenceEqual(["1 with 10,12,11 deleted", "2 with 10,12,11 deleted", "3 with 10,12,11 deleted"]);
            } finally { Headless.Plugins(null); }
        });
        Case("a copy whose slot somebody else has: gone, not followed, and they're not deleted", h => {
            var own = Made(h, 10, Gone);
            var copy = Headless.New("NpcClone", ("Own", own));
            h.Put("npcClones|companions.npcClones", copy);
            inSlot[10] = Theirs;
            var there = (bool)h.Call("CloneAlive|companions.CloneAlive", copy)!;
            h.Call("ForgetClone|companions.ForgetClone", copy, true);
            return !there && (nint)Headless.Field(own.GetType(), "Address")!.GetValue(own)! == Gone && deleted.Count == 0 && Count(h, "npcClones|companions.npcClones") == 0;
        });
        // (what's under a character: read and written at offsets nobody names)
        var words = Headless.Dll.GetType("GrabbySlappy.FloorWords", true)!;
        bool Known(string version) {
            words.GetField("known", Headless.Any)!.SetValue(null, null);
            return (bool)words.GetMethod("Known", Headless.Any)!.Invoke(null, [(Func<string>)(() => version.Length > 0 ? version : throw new Exception("invented"))])!;
        }
        var measured = (string)words.GetField("KnownOn", Headless.Any)!.GetValue(null)!;
        Case("what's under you: known on the version it was seen on, on no other", _ => Known(measured) && !Known("2027.01.01.0000.0000") && !Known(""));
        static uint Under(nint who, int offset) => *(uint*)(who + offset);
        bool Floor(Headless h, bool there, string version) {
            var me = Headless.Someone("Testa Probe", 0, new(100, 5, 80));
            Headless.Around(me);
            (*(uint*)(me.Address + 0x598), *(uint*)(me.Address + 0x5A8), *(uint*)(me.Address + 0x5AC)) = (0x3C0D, 7, 1);
            foreach(var offset in new[] { 0x598, 0x5A8, 0x5AC }) *(uint*)(Ours + offset) = 0;
            h.Put("npcClones|companions.npcClones", Headless.New("NpcClone", ("Own", Made(h, 10, there ? Ours : Gone))));
            inSlot[10] = Ours;
            Known(version);
            h.Call("CopyFloorToCopies|companions.CopyFloorToCopies");
            return Under(Ours, 0x598) == 0x3C0D && Under(Ours, 0x5A8) == 7 && Under(Ours, 0x5AC) == 1;
        }
        Case("...given to a copy that's there", h => Floor(h, true, measured));
        Case("...not on another version", h => !Floor(h, true, "2027.01.01.0000.0000"));
        Case("...and a copy that's gone isn't written to", h => !Floor(h, false, measured));
        Case("a stand-in whose slot somebody else has: forgotten, and they're not deleted", h => {
            h.Put("standIns.ours", new object[] { Ours, 0 }, Headless.New("StandIns+StandIn", ("Own", Made(h, 10, Gone)), ("Stage", 2)));
            inSlot[10] = Theirs;
            h.Call("standInsFrame.Update");
            return Count(h, "standIns.ours") == 0 && deleted.Count == 0;
        });
        Case("loose models, and no world any more: let go of without a look at them", h => {
            Asked(typeof(World), "Instance", (nint)NativeMemory.AllocZeroed(0x1000));   // (where it's kept: nothing)
            var models = h.Get("looseModels")!;
            object? Call(string method, params object?[] args) => models.GetType().GetMethod(method, Headless.Any)!.Invoke(models, args);
            var loose = (IDictionary)Headless.Field(models.GetType(), "loose")!.GetValue(models)!;
            var one = Headless.New("LooseModels+Loose", ("Body", Call("LooseBody")), ("Now", Headless.New("LooseModels+LooseModel", ("Model", Gone))), ("Next", Headless.New("LooseModels+LooseModel", ("Model", Gone + 8))), ("Before", Headless.New("LooseModels+LooseModel", ("Model", Gone + 16))));
            loose.Add((Ours, (nint)1), one);
            Headless.Answer("IObjectTable.LocalPlayer", _ => null);   // (logged out)
            Call("UpdateLoose");
            return loose.Count == 0 && Retired(h) == 0;
        });

        Case("a weapon lent for a look: its own again a moment after the last one's come, never while one loads", _ => {
            var of = Headless.Dll.GetType("GrabbySlappy.LooseModels", true)!;
            bool Done(bool lent, int loading, string model, double used, double filed, double now) => (bool)of.GetMethod("LooseDone", Headless.Any)!.Invoke(null,
                [Headless.New("LooseModels+LooseSlot", ("Weapon", (ushort)1951), ("Lent", lent), ("Loading", loading), ("Model", model), ("UsedAt", used), ("FiledAt", filed)), now])!;
            return Done(true, 0, "", 10, 9, 10.7) && !Done(true, 0, "", 10, 9, 10.5) && !Done(true, 0, "", 9, 10, 10.5) && !Done(true, 1, "", 10, 9, 99) && !Done(false, 0, "", 10, 9, 99)
                && !Done(true, 0, "asked", 10, 9, 12.9) && Done(true, 0, "asked", 10, 9, 13.1);
        });
        Case("skeletons: no room for one more of ours from 1900 on, those that load counted in", _ => {
            bool Room(int there, int coming) => (bool)Headless.Dll.GetType("GrabbySlappy.OwnObjects", true)!.GetMethod("SkeletonRoom", Headless.Any)!.Invoke(null, [there, coming])!;
            return Room(1899, 0) && !Room(1900, 0) && Room(1890, 9) && !Room(1890, 10);
        });
        Case("skeletons: a full world, told once. A copy and a weapon take the next two places between them", h => {
            Asked(typeof(ClientObjects), "CreateBattleCharacter", (nint)(delegate* unmanaged<nint, uint, byte, uint>)&Create);
            Asked(typeof(Weapon), "Create", (nint)(delegate* unmanaged<nint, nint>)&CreateWeapon);
            var own = h.Get("ownObjects")!;
            var make = own.GetType().GetMethod("Make", Headless.Any)!.CreateDelegate<MakeCharacter>(own);
            nint? Model() => (nint?)h.Call("ownObjects.MakeWeapon", (ushort)1951);
            var told = 0;
            Headless.Answer("IChatGui.Print", _ => { told++; return null; });
            try {
                h["ownObjects.skeletonsNow"] = 1900;
                Tick(h);   // (no body of our own drawn: the last count stands)
                if(make(out var copy, out var why) != null || copy != null || why == null || Model() != null) return false;
                if(make(out _, out _) != null || told != 1 || creations != 0 || Count(h, "ownObjects.characters.made") != 0) return false;
                h["ownObjects.skeletonsNow"] = 1899;
                if(make(out copy, out why) == null || (nint)copy != Ours || why != null || Model() != null) return false;
                Tick(h);
                if(Model() != null) return false;
                h["ownObjects.skeletonsNow"] = 1898;
                return Model() is { } model && model != 0 && make(out _, out _) == null && creations == 2;
            } finally { StandIn.Answers.TryRemove("IChatGui.Print", out _); }
        });
        Case("a loose model's body: there for its skeleton, not given as somebody", h => {
            var model = InWorld(LightType - 1);
            ((SceneDraw*)model)->Flags = 1;
            var models = h.Get("looseModels")!;
            object? Call(string method, params object?[] args) => models.GetType().GetMethod(method, Headless.Any)!.Invoke(models, args);
            var one = Headless.New("LooseModels+Loose", ("Body", Call("LooseBody")), ("Look", "chain"), ("Now", Headless.New("LooseModels+LooseModel", ("Model", model), ("Look", "chain"))));
            var body = (nint)Headless.Field(one.GetType(), "Body")!.GetValue(one)!;
            ((GameObject*)body)->DrawObject = (SceneDraw*)model;
            ((IDictionary)Headless.Field(models.GetType(), "loose")!.GetValue(models)!).Add((Ours, (nint)1), one);
            var me = Headless.Someone("Testa Probe", 0, new(100, 5, 80));
            Headless.Around(me);
            nint At(nint who) => (nint)System.Reflection.Pointer.Unbox(h.Call("ObjectAt", who, "the test")!);
            var known = (bool)h.Call("ObjectAlive", body)! && (nint)h.Call("propModels.Of", Ours, (nint)1)! == body;
            // (who has to hide it asks its owner)
            h.Call("propModels.Hide", Ours, (nint)1);
            return known && At(body) == 0 && At(me.Address) == me.Address && (((SceneDraw*)model)->Flags & 1) == 0;
        });

        Case("the one on your leash gone: it's back in your hands, the same leash", h => {
            h.Put("leashLines|leashes.leashLines", Headless.New("LeashLine", ("Actor", Ours), ("Skin", "gold")), Headless.New("LeashLine", ("Actor", Theirs), ("Skin", "silver")));
            h["leashCarrySkin|leashes.leashCarrySkin"] = "classic";
            h.Call("LeashesOffGone|leashes.LeashesOffGone", (Predicate<nint>)(who => who == Ours));
            return Count(h, "leashLines|leashes.leashLines") == 1 && (bool)h.Get("leashCarry|leashes.leashCarry")! && (string)h.Get("leashCarrySkin|leashes.leashCarrySkin")! == "gold";
        });

        // ---- the phone's light, in a made-up world
        static int Retired(Headless h) => (int)h.Get("ownObjects")!.GetType().GetProperty("Retired", Headless.Any)!.GetValue(h.Get("ownObjects"))!;
        static void Lit(Headless h, nint light) { var phone = h.Get("phoneLight")!; Headless.Field(phone.GetType(), "made")!.SetValue(phone, light); }
        static void Tick(Headless h) { var models = h.Get("looseModels")!; models.GetType().GetMethod("UpdateLoose", Headless.Any)!.Invoke(models, []); }
        var there = Headless.Dll.GetType("GrabbySlappy.OwnObjects", true)!.GetMethod("LightThere", Headless.Any)!;
        bool There(nint light) => (bool)there.Invoke(null, [light])!;
        var kept = (nint*)NativeMemory.AllocZeroed((nuint)sizeof(nint));
        Asked(typeof(World), "Instance", (nint)kept);
        *kept = (nint)NativeMemory.AllocZeroed((nuint)sizeof(World));
        var (light, thing) = (InWorld(LightType), InWorld(LightType - 1));
        void Holds(params nint[] of) {
            ((World*)*kept)->ChildObject = of.Length == 0 ? null : (SceneObject*)of[0];
            for(var i = 0; i < of.Length; i++) ((SceneObject*)of[i])->NextSiblingObject = (SceneObject*)of[(i + 1) % of.Length];
            gone.Clear();
        }
        Holds(thing, light);
        Program.Check("the light's there while it's in the world, and only a light", There(light) && !There(thing) && !There(0));
        Holds(thing);
        Program.Check("...not in it any more: not there, and not looked at", !There(light) && !There(Gone));
        Case("the light turned off: hidden in the next tick, destroyed a moment later, once", h => {
            Holds(thing, light);
            ((SceneDraw*)light)->Flags = 1;
            Lit(h, light);
            h.Call("phoneLight.Off");
            var atOnce = gone.Count == 0 && (nint)h.Get("phoneLight.made")! == 0 && ((SceneDraw*)light)->Flags == 1;
            Tick(h);
            var hidden = gone.Count == 0 && (((SceneDraw*)light)->Flags & 1) == 0 && Retired(h) == 1;
            System.Threading.Thread.Sleep(400);
            Tick(h);
            Tick(h);
            return atOnce && hidden && gone.SequenceEqual([light, light]) && Retired(h) == 0;   // (what it's drawn with, then itself)
        });
        Case("...the game took it first: forgotten, never looked at", h => {
            Holds(thing);
            Lit(h, Gone);
            h.Call("phoneLight.Off");
            Tick(h);
            return gone.Count == 0 && Retired(h) == 0;
        });
        Case("unloading: the light goes at once, and none's made any more", h => {
            Holds(light, thing);
            Lit(h, light);
            h.Call("phoneLight.Off");
            var own = h.Get("ownObjects")!;
            own.GetType().GetMethod("AllGo", Headless.Any)!.Invoke(own, []);
            own.GetType().GetMethod("StepRetired", Headless.Any)!.Invoke(own, [true]);
            return gone.SequenceEqual([light, light]) && Retired(h) == 0 && !(bool)h.Call("phoneLight.Make")!;
        });
        Case("...nor a loose model, or a stand-in in its place", h => {
            object own = h.Get("ownObjects")!, models = h.Get("looseModels")!;
            int Wanted() => ((ICollection)Headless.Field(models.GetType(), "loose")!.GetValue(models)!).Count;
            h["RpLoose"] = true;
            h.Call("propModels.Want", Ours, (nint)1, "chain");
            var before = Wanted();
            own.GetType().GetMethod("AllGo", Headless.Any)!.Invoke(own, []);
            h.Call("propModels.Want", Ours, (nint)2, "chain");
            return before == 1 && Wanted() == 1 && Count(h, "standIns.wants") == 0;
        });
    }
}
