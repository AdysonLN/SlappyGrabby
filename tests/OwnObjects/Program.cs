using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using ClientObjects = FFXIVClientStructs.FFXIV.Client.Game.Object.ClientObjectManager;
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
        public void Make(ushort slot, nint who) { In[slot] = who; Own.Made(slot, who); }
    }

    private static void Characters() {
        var s = new Slots(); s.Make(10, 1);
        s.Own.LetGo(10, 1, 5, false);
        Check("a copy let go of: hidden, there a moment still", s.Hidden.SequenceEqual([1]) && s.Deleted.Count == 0 && s.Own.Going(1) && s.Own.Count == 0);
        s.Own.Step(5.2, false);
        var waited = s.Deleted.Count == 0;
        s.Own.Step(5.31, false);
        Check("...then deleted", waited && s.Deleted.SequenceEqual([1]) && !s.Own.Going(1));

        s = new(); s.Make(10, 1);
        s.Own.LetGo(10, 1, 5, false); s.Own.LetGo(10, 1, 5.2, false);
        s.Own.Step(6, false);
        Check("let go of twice: hidden and deleted once", s.Hidden.Count == 1 && s.Deleted.Count == 1);

        s = new(); s.Make(10, 1); s.In[10] = 2;
        s.Own.LetGo(10, 1, 5, false); s.Own.Step(6, false); s.Own.LetGo(10, 1, 7, true);
        Check("its slot taken by another: that one neither hidden nor deleted", s.Hidden.Count == 0 && s.Deleted.Count == 0 && !s.Own.There(10, 1) && s.Own.Count == 0);

        s = new(); s.Make(10, 1);
        s.Own.LetGo(10, 1, 5, false); s.In[10] = 2; s.Own.Step(6, false);
        Check("...taken while it waited: left alone", s.Deleted.Count == 0);

        s = new(); s.Make(10, 1);
        s.Own.LetGo(10, 1, 5, false); s.In.Remove(10); s.Own.Step(5.1, false); s.In[10] = 1; s.Own.Step(6, false);
        Check("...gone while it waited, another made in the same place: left alone", s.Deleted.Count == 0);

        s = new(); s.Make(10, 1);
        s.Own.LetGo(10, 1, 5, false); s.In.Remove(10); s.Make(10, 1); s.Own.Step(6, false);
        Check("...or a new one of ours, before anyone looked: it stays", s.Deleted.Count == 0 && s.Own.Count == 1);

        s = new(); s.Make(10, 1); s.In[10] = 2; s.Own.Made(10, 2); s.Own.Forget(10, 1);
        Check("the old one in a slot forgotten: the new one of ours there isn't", s.Own.All.SequenceEqual([((ushort)10, (nint)2)]));

        s = new(); s.Make(10, 1); s.Make(11, 2); s.Make(12, 3);
        s.Own.LetGo(10, 1, 5, false); s.In[12] = 9;
        foreach(var (index, address) in s.Own.All) s.Own.LetGo(index, address, 5, true);
        s.Own.Step(5, true);
        Check("unloading: all of ours at once, those waiting too, nobody else's", s.Deleted.Order().SequenceEqual([1, 2]) && s.In.Values.SequenceEqual([9]));

        s = new(); for(ushort i = 10; i < 40; i++) s.Make(i, i);
        for(ushort i = 10; i < 40; i++) s.Own.LetGo(i, i, 5 + i * .01, false);
        for(var t = 5.0; t < 7; t += .016) s.Own.Step(t, false);
        Check("thirty made and removed: thirty deleted, nothing left", s.Deleted.Distinct().Count() == 30 && s.Deleted.Count == 30 && s.In.Count == 0 && s.Own.Count == 0);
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
    private static int Count(Headless h, string field) => ((ICollection)h.Get(field)!).Count;
    private static void Made(Headless h, ushort index, nint address) { var own = Headless.Field(h.Get("ownObjects")!.GetType(), "ownCharacters")!.GetValue(h.Get("ownObjects"))!; own.GetType().GetMethod("Made", Headless.Any)!.Invoke(own, [index, address]); }

    internal static unsafe void Run() {
        Asked(typeof(ClientObjects), "GetObjectByIndex", (nint)(delegate* unmanaged<nint, ushort, nint>)&ByIndex);
        Asked(typeof(ClientObjects), "DeleteObjectByIndex", (nint)(delegate* unmanaged<nint, ushort, byte, void>)&Delete);

        void ActorAndCopy(Headless h) {
            var actor = Headless.New("ActorOne", ("Address", Ours), ("Index", (ushort)10), ("Drawn", true));
            h.Put("actors", actor);
            h["actorsShown"] = new[] { actor };
            (h["testClone"], h["testCloneIndex"]) = (OursToo, (ushort)11);
            Made(h, 10, Ours); Made(h, 11, OursToo);
        }
        Case("turned off with an actor and the test copy out: both taken away", h => {
            ActorAndCopy(h);
            (inSlot[10], inSlot[11]) = (Ours, OursToo);
            h.Call("TurnOffEverything");
            return deleted.Order().SequenceEqual([10, 11]) && Count(h, "actors") == 0 && Count(h, "actorsShown") == 0 && (nint)h.Get("testClone")! == 0;
        });
        Case("...somebody else in the actor's slot by then: left alone", h => {
            ActorAndCopy(h);
            (inSlot[10], inSlot[11]) = (Theirs, OursToo);
            h.Call("TurnOffEverything");
            return deleted.SequenceEqual([11]) && Count(h, "actors") == 0;
        });
        Case("logged out with those and a leash's stand-in out: all taken away", h => {
            ActorAndCopy(h);
            Made(h, 12, Theirs);
            h.Put("leashActors", new object[] { Ours, 0 }, Headless.New("LeashActor", ("Address", Theirs), ("Index", (ushort)12), ("Stage", 2)));
            (inSlot[10], inSlot[11], inSlot[12]) = (Ours, OursToo, Theirs);
            h.Call("OnLogout", 0, 0);
            return deleted.Order().SequenceEqual([10, 11, 12]) && Count(h, "actors") == 0 && Count(h, "leashActors") == 0 && (nint)h.Get("testClone")! == 0;
        });
        Case("unloading: every copy of ours there still is, nobody else's", h => {
            Made(h, 10, Ours); Made(h, 11, OursToo); Made(h, 12, Gone);
            (inSlot[10], inSlot[11]) = (Ours, Theirs);
            h.Call("StopLead");
            return deleted.SequenceEqual([10]);
        });
        Case("a copy whose slot somebody else has: gone, not followed, and they're not deleted", h => {
            var copy = Headless.New("NpcClone", ("Clone", Gone), ("Index", (ushort)10));
            h.Put("npcClones", copy);
            Made(h, 10, Gone);
            inSlot[10] = Theirs;
            var there = (bool)h.Call("CloneAlive", copy)!;
            h.Call("ForgetClone", copy, true);
            return !there && (nint)Headless.Field(copy.GetType(), "Clone")!.GetValue(copy)! == Gone && deleted.Count == 0 && Count(h, "npcClones") == 0;
        });
        Case("a stand-in whose slot somebody else has: forgotten, and they're not deleted", h => {
            h.Put("leashActors", new object[] { Ours, 0 }, Headless.New("LeashActor", ("Address", Gone), ("Index", (ushort)10), ("Stage", 2)));
            Made(h, 10, Gone);
            inSlot[10] = Theirs;
            h.Call("UpdateLeashActors");
            return Count(h, "leashActors") == 0 && deleted.Count == 0;
        });
        Case("loose models, and no world any more: let go of without a look at them", h => {
            Asked(typeof(World), "Instance", (nint)NativeMemory.AllocZeroed(0x1000));   // (where it's kept: nothing)
            var body = h.Call("LooseBody")!;
            var one = Headless.New("Loose", ("Body", body), ("Now", Headless.New("LooseModel", ("Model", Gone))), ("Next", Headless.New("LooseModel", ("Model", Gone + 8))), ("Before", Headless.New("LooseModel", ("Model", Gone + 16))));
            h.Put("loose", new object[] { Ours, 1 }, one);
            Headless.Answer("IObjectTable.LocalPlayer", _ => null);   // (logged out)
            h.Call("UpdateLoose");
            var retired = h.Get("looseRetired")!;
            return Count(h, "loose") == 0 && (int)retired.GetType().GetProperty("Count", Headless.Any)!.GetValue(retired)! == 0;
        });
    }
}
