using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Ipc;

namespace GrabbySlappy;

// What an actor's look and animation ask of the three plugins that can give it one, each plugin's in one place. A call is made when it's asked for,
// on the thread it's asked on: the game's. What a plugin throws - it isn't there, or not that version - is for whoever asked, unless it says so here.

/// <summary>Another plugin, as somebody who asks it things knows it: that it fails is said once, and then not till it has started again.</summary>
internal abstract class ActorPlugin(string name) {
    private bool said;

    internal void StartedAgain() => said = false;

    /// <param name="what">What came of it, in our own words.</param>
    internal void Failed(string what, Exception ex) {
        if(said) return;
        said = true;
        Log.Warning($"[actor] {new OurText(name)}: {new OurText(what)}: {ex}");
    }
}

// Object calls stay on the tick. ResolvePaths only reads a collection's cache.
internal sealed partial class ModPaths {
    internal static Dictionary<string, HashSet<string>>? Files(ushort index) =>
        Interface.GetIpcSubscriber<ushort[], Dictionary<string, HashSet<string>>?[]>(ResourcePaths).InvokeFunc([index]) is [var files, ..] ? files : null;

    internal static Source Drawing(nint actor, nint draw) {
        try {
            var enabled = Interface.GetIpcSubscriber<bool>("Penumbra.GetEnabledState");
            if(!enabled.HasFunction || !enabled.InvokeFunc()) return default;
        } catch(Exception) { return default; }
        try {
            var (owner, (id, _)) = Interface.GetIpcSubscriber<nint, (nint, (Guid, string))>("Penumbra.GetDrawObjectInfo.V5").InvokeFunc(draw);
            return Source.Of(actor, owner, id);
        } catch(Exception) { return new(true, Guid.Empty); }   // (the tree still goes by the character)
    }

    internal static (int, string[], string[][]) ResolvePaths(Guid id, string[] games, string[] files) =>
        Interface.GetIpcSubscriber<Guid, string[], string[], (int, string[], string[][])>("Penumbra.ResolvePaths").InvokeFunc(id, games, files);

    internal static Func<string, string> ResolveFor(ushort index) {
        ICallGateSubscriber<string, int, string>? call = null;
        return game => (call ??= Interface.GetIpcSubscriber<string, int, string>(ResolveGameObjectPath)).InvokeFunc(game, index);
    }
}

/// <summary>Penumbra: which files somebody's drawn with.</summary>
internal sealed class ActorPenumbra() : ActorPlugin("Penumbra") {
    internal const string LookTag = "SlappyActor";   // (the mod an actor's own collection holds its files in)
    private ICallGateSubscriber<nint, string, string, object?>? loading;
    private Action<nint, string, string>? told;

    /// <summary>Each file one is drawn with now, with the game paths it's for. Null: it doesn't say.</summary>
    internal Dictionary<string, HashSet<string>>? Files(ushort index) => ModPaths.Files(index);

    /// <summary>Your mods' other changes, its own text.</summary>
    internal string Manipulations() => Interface.GetIpcSubscriber<string>("Penumbra.GetPlayerMetaManipulations").InvokeFunc() ?? string.Empty;

    /// <summary>What a game path is with your mods: either name it's had for that.</summary>
    internal string? Yours(string gamePath) {
        try { return Resolve("Penumbra.ResolvePlayerPath"); } catch(Exception) { }
        try { return Resolve("Penumbra.ResolvePlayerPath.V5"); } catch(Exception ex) { Failed("what your mods make of a path couldn't be asked", ex); }
        return null;
        string? Resolve(string label) => Interface.GetIpcSubscriber<string, string>(label).InvokeFunc(gamePath);
    }

    /// <summary>A collection made that's nobody's yet. Made isn't 0: it wasn't.</summary>
    internal (int Made, Guid Collection) Make(string forName) => PenumbraFunc<string, string, (int, Guid)>("Penumbra.CreateTemporaryCollection.V6", "GrabbySlappy", forName);
    internal int Add(string tag, Guid to, Dictionary<string, string> files, string manipulations, int priority) =>
        PenumbraFunc<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5", tag, to, files, manipulations, priority);
    internal int Remove(string tag, Guid from, int priority) => PenumbraFunc<string, Guid, int, int>("Penumbra.RemoveTemporaryMod.V5", tag, from, priority);
    internal int Give(Guid collection, int index) => PenumbraFunc<Guid, int, bool, int>("Penumbra.AssignTemporaryCollection.V5", collection, index, true);
    /// <summary>The collection somebody has.</summary>
    internal (bool Valid, Guid Id) Has(int index) {
        var (valid, _, (id, _)) = Interface.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(index);
        return (valid, id);
    }
    internal Dictionary<Guid, string> Collections() => Interface.GetIpcSubscriber<Dictionary<Guid, string>>("Penumbra.GetCollections.V5").InvokeFunc();

    /// <summary>What's assigned to an actor's name itself (null: nothing), and whether Penumbra could say.</summary>
    internal (bool Known, Guid? Collection) AssignedTo(int index) {
        var (valid, individual, (id, _)) = Interface.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(index);
        return (valid, valid && individual ? id : null);
    }

    /// <summary>A collection assigned to the name of the one at this index, for good (Penumbra saves it). Null: none.</summary>
    internal int Assign(int index, Guid? collection) =>
        Interface.GetIpcSubscriber<int, Guid?, bool, bool, (int, (Guid, string)?)>("Penumbra.SetCollectionForObject.V5").InvokeFunc(index, collection, true, true).Item1;

    /// <summary>Whether Penumbra goes by this one itself, not by another character it's a copy of.</summary>
    internal bool IsOwn(int index) {
        var parent = Interface.GetIpcSubscriber<int, int>("Penumbra.GetCutsceneParentIndex.V5").InvokeFunc(index);
        return parent == -1 || parent == index;
    }

    /// <summary>The other changes of the mods one is drawn with, its own text.</summary>
    internal string ManipulationsOf(int index) => Interface.GetIpcSubscriber<int, string>("Penumbra.GetMetaManipulations.V5").InvokeFunc(index) ?? string.Empty;

    internal void Redraw(int index) => Interface.GetIpcSubscriber<int, int, object?>("Penumbra.RedrawObject.V5").InvokeAction(index, 0);

    /// <summary>One of ours gone, with the mods in it. None: nothing's asked.</summary>
    internal void Delete(Guid collection) {
        if(collection == Guid.Empty) return;
        try { PenumbraFunc<Guid, int>("Penumbra.DeleteTemporaryCollection.V5", collection); } catch(Exception ex) { Failed("a collection of ours couldn't be deleted", ex); }
    }

    /// <summary>Told of each file anybody loads - who, its game path, what it is - on whatever thread loads it, if it's there, now or later.</summary>
    internal void Listen(Action<nint, string, string> to) {
        try {
            (loading, told) = (Interface.GetIpcSubscriber<nint, string, string, object?>("Penumbra.GameObjectResourcePathResolved"), to);
            loading.Subscribe(to);
        } catch(Exception ex) { loading = null; Failed("loading can't be listened to", ex); }
    }

    internal void Unlisten() {
        try { if(told != null) loading?.Unsubscribe(told); } catch(Exception) { }   // (it's gone: nobody tells us any more either)
        (loading, told) = (null, null);
    }
}

/// <summary>Glamourer: what somebody wears, and their body.</summary>
internal sealed class ActorGlamourer() : ActorPlugin("Glamourer") {
    private const ulong Both = 6;   // (what it wears and its body - not locked, not "once": Glamourer keeps it on through a redraw)

    /// <summary>What one wears and their body, its own text. None: it doesn't say.</summary>
    internal string State(ushort index) {
        var (code, state) = Interface.GetIpcSubscriber<int, uint, (int, string?)>("Glamourer.GetStateBase64").InvokeFunc(index, 0u);
        return code == 0 && state != null ? state : string.Empty;
    }

    internal int Put(string state, ushort index) => Interface.GetIpcSubscriber<object, int, uint, ulong, int>("Glamourer.ApplyState").InvokeFunc(state, index, 0u, Both);

    internal Dictionary<Guid, string> Designs() => Interface.GetIpcSubscriber<Dictionary<Guid, string>>("Glamourer.GetDesignList.V2").InvokeFunc();

    /// <summary>A saved design put on one. False: it wasn't taken.</summary>
    internal bool PutDesign(Guid design, ushort index) {
        try {
            var answer = Interface.GetIpcSubscriber<Guid, int, uint, ulong, int>("Glamourer.ApplyDesign").InvokeFunc(design, index, 0u, Both);
            if(answer is 0 or 1) return true;
            Log.Warning($"[actor] Glamourer answered {answer} to the design");
        } catch(Exception ex) { Log.Warning($"[actor] Glamourer: {ex}"); }
        return false;
    }

    /// <summary>What it keeps for a name of ours forgotten: an actor given that name later doesn't come up in it.</summary>
    internal void Forget(string name) {
        if(name.Length == 0) return;
        try {
            var answer = Interface.GetIpcSubscriber<string, ushort, uint, int>("Glamourer.DeletePlayerState").InvokeFunc(name, ushort.MaxValue, 0u);
            Log.Event("actor", $"Glamourer told to forget \"{name}\": {answer}");
        } catch(Exception ex) { Failed("it couldn't be told to forget a name", ex); }
    }
}

/// <summary>Customize+: somebody's sizes.</summary>
internal sealed class ActorCustomize() : ActorPlugin("Customize+") {
    /// <summary>The profile somebody has on.</summary>
    internal (int Code, Guid? Profile) Of(ushort index) => Interface.GetIpcSubscriber<ushort, (int, Guid?)>("CustomizePlus.Profile.GetActiveProfileIdOnCharacter").InvokeFunc(index);

    /// <summary>...in its own text. None: they have none on, or it doesn't say.</summary>
    internal string Sizes(ushort index) {
        if(Of(index) is not (0, { } profile)) return string.Empty;
        var (code, sizes) = Interface.GetIpcSubscriber<Guid, (int, string?)>("CustomizePlus.Profile.GetByUniqueId").InvokeFunc(profile);
        return code == 0 && sizes != null ? sizes : string.Empty;
    }

    internal IEnumerable<(Guid Id, string Name)> Profiles() =>
        Interface.GetIpcSubscriber<IList<(Guid, string, string, List<(string, ushort, byte, ushort)>, int, bool)>>("CustomizePlus.Profile.GetList").InvokeFunc().Select(p => (p.Item1, p.Item2));

    /// <summary>A saved profile's own text. None: it's gone, or it doesn't say.</summary>
    internal string Text(Guid profile) {
        var (code, text) = Interface.GetIpcSubscriber<Guid, (int, string?)>("CustomizePlus.Profile.GetByUniqueId").InvokeFunc(profile);
        return code == 0 ? text ?? string.Empty : string.Empty;
    }

    internal (int Code, Guid? Profile) Put(string sizes, ushort index) =>
        Interface.GetIpcSubscriber<ushort, string, (int, Guid?)>("CustomizePlus.Profile.SetTemporaryProfileOnCharacter").InvokeFunc(index, sizes);

    /// <summary>One of ours gone. None: nothing's asked.</summary>
    internal void Delete(Guid profile) {
        if(profile == Guid.Empty) return;
        try { Interface.GetIpcSubscriber<Guid, int>("CustomizePlus.Profile.DeleteTemporaryProfileByUniqueId").InvokeFunc(profile); } catch(Exception ex) { Failed("sizes of ours couldn't be deleted", ex); }
    }
}
