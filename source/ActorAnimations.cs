using System;
using System.Collections.Generic;
using System.Linq;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

/// <summary>Actors locked into the animation you were in: your animation mods' files, remembered as your character loads them, lent to an actor whose
/// mods aren't yours.</summary>
/// <param name="actors">Every actor out: the list itself, kept by whoever makes them (Actors.cs).</param>
internal sealed class ActorAnimations(IReadOnlyList<ActorOne> actors) {
    /// <summary>(Every frame, UI, before anything else of the actors) who you are now, for the listener.</summary>
    internal void You(nint self) => animSelf = self;

    /// <summary>(No actor out) nobody's loading is listened to.</summary>
    internal void NobodyOut() { if(animWatched.Length > 0) animWatched = Array.Empty<nint>(); }

    /// <summary>(Logged out) what it learned about this character: gone.</summary>
    internal void Forget() { animsMine.Clear(); animsAsked.Clear(); }

    /// <summary>Your animation mods' files, as far as they've been loaded, where there's none for that path yet.</summary>
    internal void AddMine(Dictionary<string, string> to) { foreach(var (gamePath, file) in animsMine) to.TryAdd(gamePath, file); }

    /// <summary>The animation files of your mods that one has loaded right now, remembered with the rest - the ones loaded
    /// before anything was listening (the plugin started since, GPose's own of you).</summary>
    private unsafe void AnimsOfNow(nint who) {
        var found = 0;
        try {
            var index = ((GameObjectStruct*)who)->ObjectIndex;
            var all = Interface.GetIpcSubscriber<ushort[], Dictionary<string, HashSet<string>>?[]>("Penumbra.GetGameObjectResourcePaths.V5").InvokeFunc(new[] { index });
            if(all is not { Length: > 0 } || all[0] is not { } paths) return;
            foreach(var (actual, gamePaths) in paths) {
                var bar = actual.LastIndexOf('|');
                var file = bar >= 0 ? actual[(bar + 1)..] : actual;
                if(!OnDisk(file)) continue;
                foreach(var gamePath in gamePaths)
                    if(AnimFile(gamePath) && (animsMine.Count < 6000 || animsMine.ContainsKey(gamePath))) { animsMine[gamePath] = file; found++; }
            }
        } catch(Exception ex) { Log.Warning($"[actor] what's loaded now couldn't be asked: {ex}"); }
        Log.Event("actor", $"set anim: {found} modded animation files loaded on you now, {animsMine.Count} known in all");
    }

    /// <summary>The actor locked into the animation you're in now - it stays in it whatever you do after, till it's let go.</summary>
    internal unsafe void ActorCopyAnim(ActorOne actor, nint self) {
        if(self == 0 || !Presence.Has(actor.Address)) return;
        var mine = ((CharacterStruct*)self)->Timeline.TimelineSequencer.GetSlotTimeline(0);
        if(mine == 0) mine = ((CharacterStruct*)self)->Timeline.BaseOverride;   // (set there by a posing tool: that one)
        if(mine == 0) { actor.Note = "No animation of yours to copy."; return; }
        var chara = (CharacterStruct*)actor.Address;
        // (a look of its own: its own mods - yours for this animation lent to it first, so it's loaded as yours is)
        actor.AnimLent.Clear();
        actor.AnimAsked.Clear();
        actor.AnimRestarts = 0;
        AnimsOfNow(self);
        ActorLendKnown(actor);
        ActorLendApply(actor);
        actor.Anim = mine;
        // (started over, whatever it was in: loaded again, by its mods as they are now)
        ActorAnimOver(actor);
        ActorAnimWatch();
    }

    private const string ActorAnimTag = "SlappyActorAnim";
    private const int ActorAnimPriority = 5;
    // (your animation mods as your character's loaded them since the plugin started: game path - your mod's file)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> animsMine = new(StringComparer.OrdinalIgnoreCase);
    // (what an actor locked into your animation asked the game for and got unmodded: looked up among yours)
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Actor, string GamePath)> animsAsked = new();
    private volatile nint animSelf;                                  // (you - for the listener, on whatever thread)
    private volatile nint[] animWatched = Array.Empty<nint>();       // (the actors whose loading is listened to)
    private Dalamud.Plugin.Ipc.ICallGateSubscriber<nint, string, string, object?>? animListener;

    internal static bool AnimFile(string path) {
        var dot = path.LastIndexOf('.');
        if(dot < 0 || path.Length - dot is < 4 or > 5) return false;
        var end = path.AsSpan(dot + 1);
        return end.Equals("pap", StringComparison.OrdinalIgnoreCase) || end.Equals("tmb", StringComparison.OrdinalIgnoreCase) || end.Equals("avfx", StringComparison.OrdinalIgnoreCase) ||
               end.Equals("atex", StringComparison.OrdinalIgnoreCase) || end.Equals("scd", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool OnDisk(string path) => path.Length > 3 && ((path[1] == ':' && (path[2] == '\\' || path[2] == '/')) || (path[0] == '\\' && path[1] == '\\'));

    /// <summary>(Penumbra's, on whatever thread loads a file - kept short) a file some character asked the game for, and
    /// what it got: yours - an animation of a mod of yours, remembered; an actor's locked into your animation - one it
    /// got unmodded, asked about.</summary>
    private void OnPathResolved(nint who, string gamePath, string resolved) {
        try {
            if(who == 0 || string.IsNullOrEmpty(gamePath)) return;
            var mine = who == animSelf;
            if(!mine && Array.IndexOf(animWatched, who) < 0) return;
            if(!AnimFile(gamePath)) return;
            var bar = resolved?.LastIndexOf('|') ?? -1;
            var file = resolved == null ? string.Empty : bar >= 0 ? resolved[(bar + 1)..] : resolved;
            var modded = OnDisk(file);
            if(mine) {
                if(!modded) animsMine.TryRemove(gamePath, out _);
                else if(animsMine.Count < 6000 || animsMine.ContainsKey(gamePath)) animsMine[gamePath] = file;
            } else if(!modded && animsAsked.Count < 512) animsAsked.Enqueue((who, gamePath));
        } catch(Exception) { }
    }

    /// <summary>(The plugin starting) what characters load listened to - Penumbra tells, if it's there (now or later).</summary>
    internal void ActorAnimsListen() {
        try {
            animListener = Interface.GetIpcSubscriber<nint, string, string, object?>("Penumbra.GameObjectResourcePathResolved");
            animListener.Subscribe(OnPathResolved);
        } catch(Exception ex) { animListener = null; Log.Warning($"[actor] loading can't be listened to: {ex}"); }
    }

    internal void ActorAnimsUnlisten() {
        try { animListener?.Unsubscribe(OnPathResolved); } catch(Exception) { }
        animListener = null;
    }

    internal void ActorAnimWatch() {
        var watched = actors.Where(a => a.Anim != 0 && a.Look is { } look && look.Collection != Guid.Empty).Select(a => a.Address).ToArray();
        if(!watched.AsSpan().SequenceEqual(animWatched)) animWatched = watched;
    }

    /// <summary>A body animation's path for another race ("c0801" - yours, or the actor's); not a body's: as it is.</summary>
    internal static string AnimPathFor(string gamePath, string code) => BodyAnim(gamePath) ? "chara/human/" + code + gamePath[17..] : gamePath;

    /// <summary>A body's own file ("chara/human/c0801/..."): kept by race.</summary>
    internal static bool BodyAnim(string gamePath) => gamePath.Length > 18 && gamePath[17] == '/' && gamePath.StartsWith("chara/human/c", StringComparison.OrdinalIgnoreCase);

    private static readonly string[] HumanCodes = { "c0101", "c0201", "c0301", "c0401", "c0501", "c0601", "c0701", "c0801", "c0901", "c1001", "c1101", "c1201", "c1301", "c1401", "c1501", "c1601", "c1701", "c1801" };

    /// <summary>An actor with a look of its own has mods of its own - not your animation mods: every animation file of a
    /// mod of yours your character has loaded, lent to it - a body's for every race's path (yours is asked for by your
    /// race, the actor asks by its own). A clone of you has your mods already.</summary>
    private void ActorLendKnown(ActorOne actor) {
        if(actor.Look is not { } look || look.Collection == Guid.Empty) return;
        foreach(var (gamePath, file) in animsMine) {
            actor.AnimLent[gamePath] = file;
            if(BodyAnim(gamePath)) foreach(var code in HumanCodes) actor.AnimLent.TryAdd(AnimPathFor(gamePath, code), file);
        }
    }

    /// <summary>What's lent put on the actor's collection, over its own mods (none lent: none put).</summary>
    internal void ActorLendApply(ActorOne actor) {
        if(actor.Look is not { } look || look.Collection == Guid.Empty) return;
        try {
            if(actor.AnimsLent) PenumbraFunc<string, Guid, int, int>("Penumbra.RemoveTemporaryMod.V5", ActorAnimTag, look.Collection, ActorAnimPriority);
            actor.AnimsLent = false;
            if(actor.AnimLent.Count == 0) return;
            var added = PenumbraFunc<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5", ActorAnimTag, look.Collection, new Dictionary<string, string>(actor.AnimLent), string.Empty, ActorAnimPriority);
            actor.AnimsLent = added == 0;
            Log.Warning($"[actor] {actor.AnimLent.Count} animation paths of yours lent to {AnActor(actor)}: {added} (0: taken)");
        } catch(Exception ex) { Log.Warning($"[actor] your animation mods couldn't be lent: {ex}"); }
    }

    /// <summary>Your own collection's file for a game path - none: no mod of yours changes it.</summary>
    internal static string? MineOnDisk(string gamePath) {
        foreach(var label in new[] { "Penumbra.ResolvePlayerPath", "Penumbra.ResolvePlayerPath.V5" }) {
            try {
                var file = Interface.GetIpcSubscriber<string, string>(label).InvokeFunc(gamePath);
                return file != null && OnDisk(file) ? file : null;
            } catch(Exception) {
                // (that name not there: the other)
            }
        }
        return null;
    }

    /// <summary>(Every frame, UI) what the actors locked into your animation asked for and got unmodded: yours for it - by
    /// its own path, or your race's - lent too, and the animation started over to load it. (The ones your character
    /// hadn't loaded since the plugin started - or a modded animation that asks for files of its own.)</summary>
    internal unsafe void UpdateActorAnims() {
        if(animsAsked.IsEmpty) return;
        var mine = Objects.LocalPlayer is { } self ? $"c{DrawnRace(self.Address, out _):0000}" : string.Empty;
        HashSet<ActorOne>? more = null;
        while(animsAsked.TryDequeue(out var asked)) {
            if(actors.FirstOrDefault(a => a.Address == asked.Actor) is not { Anim: not 0, Look: not null } actor) continue;
            if(actor.AnimLent.ContainsKey(asked.GamePath) || actor.AnimAsked.Count >= 512 || !actor.AnimAsked.Add(asked.GamePath)) continue;
            string? file = null;
            var asMine = mine.Length == 5 ? AnimPathFor(asked.GamePath, mine) : asked.GamePath;
            if(asMine != asked.GamePath) file = animsMine.TryGetValue(asMine, out var known) ? known : MineOnDisk(asMine);
            file ??= animsMine.TryGetValue(asked.GamePath, out var same) ? same : MineOnDisk(asked.GamePath);
            // (...or whichever race's yours was loaded by: some go by another race's)
            if(file == null && BodyAnim(asked.GamePath))
                foreach(var code in HumanCodes) if(animsMine.TryGetValue(AnimPathFor(asked.GamePath, code), out var other)) { file = other; break; }
            if(LoggingOn) Log.Trace("actor", $"{AnActor(actor)} got {asked.GamePath} unmodded - yours: {(file == null ? "none" : "found")}");
            if(file == null) continue;
            actor.AnimLent[asked.GamePath] = file;
            (more ??= new()).Add(actor);
        }
        if(more == null) return;
        foreach(var actor in more) {
            ActorLendApply(actor);
            // (started over, to load what it has now - a few times at most: a modded animation may ask for more files)
            if(actor.AnimRestarts++ < 4) ActorAnimOver(actor);
        }
    }

    /// <summary>The actor's animation started over: out of it for a moment (standing), then - UpdateActors - played anew.</summary>
    private unsafe void ActorAnimOver(ActorOne actor) {
        if(!Presence.Has(actor.Address)) return;   // (UpdateActors forgets it, a moment later)
        var chara = (CharacterStruct*)actor.Address;
        chara->Timeline.BaseOverride = 0;
        if(chara->Timeline.TimelineSequencer.GetSlotTimeline(0) == actor.Anim) chara->Timeline.TimelineSequencer.PlayTimeline(ActorIdle);
        actor.AnimHold = 3;
    }
    private const ushort ActorIdle = 3;   // (the game's plain standing)

    internal unsafe void ActorFreeAnim(ActorOne actor) {
        if(actor.AnimsLent && actor.Look is { } look && look.Collection != Guid.Empty) {
            try { PenumbraFunc<string, Guid, int, int>("Penumbra.RemoveTemporaryMod.V5", ActorAnimTag, look.Collection, ActorAnimPriority); } catch(Exception) { }
        }
        actor.AnimsLent = false;
        actor.AnimLent.Clear();
        actor.AnimAsked.Clear();
        actor.Anim = 0;
        actor.AnimHold = 0;
        if(Presence.Has(actor.Address)) ((CharacterStruct*)actor.Address)->Timeline.BaseOverride = 0;
        ActorAnimWatch();
    }
}
