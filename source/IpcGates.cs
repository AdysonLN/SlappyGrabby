using System;
using System.Collections.Generic;
using Dalamud.Plugin.Ipc;

namespace GrabbySlappy;

/// <summary>What other plugins can call: each gate registered here, and taken back with us. What goes wrong in a call never gets
/// to the caller: it's logged, and the safe answer given. That's the answer from another thread than the game's too, nothing done - but for a
/// gate that's asked from <c>anyThread</c>: what it reads can be read from there, or it looks at the thread itself.</summary>
/// <remarks>Some are called every frame: nothing is made anew for a call.</remarks>
internal sealed class IpcGates {
    private const string Ours = "GrabbySlappy.";
    private readonly List<(string Name, Action Off)> there = new();

    private static bool Here => Framework.IsInFrameworkUpdateThread;

    internal void Add<T>(string name, Func<T> answer, T otherwise, bool anyThread = false) {
        var gate = Interface.GetIpcProvider<T>(Ours + name);
        gate.RegisterFunc(() => { try { return anyThread || Here ? answer() : otherwise; } catch(Exception ex) { Failed(name, ex); return otherwise; } });
        there.Add((name, gate.UnregisterFunc));
    }
    internal void Add<A, T>(string name, Func<A, T> answer, T otherwise, bool anyThread = false) {
        var gate = Interface.GetIpcProvider<A, T>(Ours + name);
        gate.RegisterFunc(a => { try { return anyThread || Here ? answer(a) : otherwise; } catch(Exception ex) { Failed(name, ex); return otherwise; } });
        there.Add((name, gate.UnregisterFunc));
    }
    internal void Add<A, B, T>(string name, Func<A, B, T> answer, T otherwise, bool anyThread = false) {
        var gate = Interface.GetIpcProvider<A, B, T>(Ours + name);
        gate.RegisterFunc((a, b) => { try { return anyThread || Here ? answer(a, b) : otherwise; } catch(Exception ex) { Failed(name, ex); return otherwise; } });
        there.Add((name, gate.UnregisterFunc));
    }
    internal void Add<A, B, C, T>(string name, Func<A, B, C, T> answer, T otherwise, bool anyThread = false) {
        var gate = Interface.GetIpcProvider<A, B, C, T>(Ours + name);
        gate.RegisterFunc((a, b, c) => { try { return anyThread || Here ? answer(a, b, c) : otherwise; } catch(Exception ex) { Failed(name, ex); return otherwise; } });
        there.Add((name, gate.UnregisterFunc));
    }
    internal void Add<A, B, C, D, T>(string name, Func<A, B, C, D, T> answer, T otherwise, bool anyThread = false) {
        var gate = Interface.GetIpcProvider<A, B, C, D, T>(Ours + name);
        gate.RegisterFunc((a, b, c, d) => { try { return anyThread || Here ? answer(a, b, c, d) : otherwise; } catch(Exception ex) { Failed(name, ex); return otherwise; } });
        there.Add((name, gate.UnregisterFunc));
    }

    /// <summary>One that answers with a list - otherwise an empty one, the caller's own each time: it's handed over as it is.</summary>
    internal void AddList<T>(string name, Func<List<T>> answer, bool anyThread = false) {
        var gate = Interface.GetIpcProvider<List<T>>(Ours + name);
        gate.RegisterFunc(() => { try { return anyThread || Here ? answer() : new(); } catch(Exception ex) { Failed(name, ex); return new(); } });
        there.Add((name, gate.UnregisterFunc));
    }

    // (ones with no answer: from another thread, or something wrong - nothing's done)
    internal void AddAction(string name, Action act) {
        var gate = Interface.GetIpcProvider<object>(Ours + name);
        gate.RegisterAction(() => { try { if(Here) act(); } catch(Exception ex) { Failed(name, ex); } });
        there.Add((name, gate.UnregisterAction));
    }
    internal void AddAction<A>(string name, Action<A> act) {
        var gate = Interface.GetIpcProvider<A, object>(Ours + name);
        gate.RegisterAction(a => { try { if(Here) act(a); } catch(Exception ex) { Failed(name, ex); } });
        there.Add((name, gate.UnregisterAction));
    }
    internal void AddAction<A, B>(string name, Action<A, B> act) {
        var gate = Interface.GetIpcProvider<A, B, object>(Ours + name);
        gate.RegisterAction((a, b) => { try { if(Here) act(a, b); } catch(Exception ex) { Failed(name, ex); } });
        there.Add((name, gate.UnregisterAction));
    }

    // (ones the others listen to: nothing answers there, so nothing's to be taken back)
    internal static ICallGateProvider<object> Event(string name) => Interface.GetIpcProvider<object>(Ours + name);
    internal static ICallGateProvider<A, B, C, D, E, object> Event<A, B, C, D, E>(string name) => Interface.GetIpcProvider<A, B, C, D, E, object>(Ours + name);

    internal static void Failed(string name, Exception ex) => Log.Warning(ex, $"[ipc] {new OurText(name)}: {ex}");

    /// <summary>All of them taken back, the last first - each on its own: one that fails doesn't leave the others registered.</summary>
    internal void Stop() {
        for(var i = there.Count - 1; i >= 0; i--)
            try { there[i].Off(); } catch(Exception ex) { Log.Warning($"[ipc] {new OurText(there[i].Name)} couldn't be taken back: {ex}"); }
        there.Clear();
    }
}
