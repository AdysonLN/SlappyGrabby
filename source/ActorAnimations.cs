using System;
using System.Collections.Generic;
using System.Linq;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

/// <summary>Actors locked into the animation you were in: your animation mods' files, remembered as your character loads them, lent to an actor whose
/// mods aren't yours.</summary>
/// <param name="actors">Every actor out: the list itself, kept by whoever makes them (Actors.cs).</param>
internal sealed class ActorAnimations(IReadOnlyList<ActorOne> actors, ActorPenumbra penumbra) {
    /// <summary>(Every frame, UI, before anything else of the actors) who you are now: whose loading is remembered.</summary>
    internal void You(nint self) => you = self;

    /// <summary>(No actor out) nobody's loading is listened to.</summary>
    internal void NobodyOut() { if(listened.Length > 0) listened = Array.Empty<nint>(); }

    /// <summary>(Logged out) what it learned about this character: gone.</summary>
    internal void Forget() { yours.Clear(); missed.Clear(); }

    /// <summary>Your animation mods' files, as far as they've been loaded, where there's none for that path yet.</summary>
    internal void AddYours(Dictionary<string, string> to) { foreach(var (gamePath, file) in yours) to.TryAdd(gamePath, file); }

    /// <summary>The animation files of your mods that one has loaded right now, remembered with the rest - the ones loaded
    /// before anything was listening (the plugin started since, GPose's own of you).</summary>
    private unsafe void LoadedNow(nint who) {
        var found = 0;
        try {
            var index = ((GameObjectStruct*)who)->ObjectIndex;
            if(penumbra.Files(index) is not { } paths) return;
            foreach(var (actual, gamePaths) in paths) {
                var bar = actual.LastIndexOf('|');
                var file = bar >= 0 ? actual[(bar + 1)..] : actual;
                if(!OnDisk(file)) continue;
                foreach(var gamePath in gamePaths)
                    if(AnimFile(gamePath) && (yours.Count < 6000 || yours.ContainsKey(gamePath))) { yours[gamePath] = file; found++; }
            }
        } catch(Exception ex) { penumbra.Failed("what's loaded now couldn't be asked", ex); }
        Log.Event("actor", $"set anim: {found} modded animation files loaded on you now, {yours.Count} known in all");
    }

    /// <summary>The actor locked into the animation you're in now - it stays in it whatever you do after, till it's let go.</summary>
    internal unsafe void Copy(ActorOne actor, nint self) {
        if(self == 0 || !Presence.Has(actor.Address)) return;
        var mine = ((CharacterStruct*)self)->Timeline.TimelineSequencer.GetSlotTimeline(0);
        if(mine == 0) mine = ((CharacterStruct*)self)->Timeline.BaseOverride;   // (set there by a posing tool: that one)
        if(mine == 0) { actor.Note = "No animation of yours to copy."; return; }
        var chara = (CharacterStruct*)actor.Address;
        // (a look of its own: its own mods - yours for this animation lent to it first, so it's loaded as yours is)
        actor.AnimLent.Clear();
        actor.AnimAsked.Clear();
        actor.AnimRestarts = 0;
        LoadedNow(self);
        OwnCollection(actor);
        LendKnown(actor);
        Lend(actor);
        actor.Anim = mine;
        // (started over, whatever it was in: loaded again, by its mods as they are now)
        StartOver(actor);
        Watch();
    }

    /// <summary>A collection of the actor's own (the files it's drawn with now), before anything temporary goes on it: a
    /// preset's collection is the user's - maybe on the user too.</summary>
    private unsafe void OwnCollection(ActorOne actor) {
        if(actor.Look is not { Preset: not null } look || look.Collection != Guid.Empty || actor.Name.Length == 0) return;
        var obj = ObjectAt(actor.Address);
        if(obj == null) return;
        var index = obj->ObjectIndex;
        try {
            if(penumbra.Files(index) is not { } paths) return;
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach(var (actual, gamePaths) in paths) {
                var file = actual[(actual.LastIndexOf('|') + 1)..];
                if(!OnDisk(file)) continue;
                foreach(var gamePath in gamePaths) files[gamePath] = file;
            }
            var changes = penumbra.ManipulationsOf(index);
            var (made, collection) = penumbra.Make(actor.Name);
            if(made != 0 || collection == Guid.Empty) return;
            var added = penumbra.Add(ActorPenumbra.LookTag, collection, files, changes, 0);
            var assigned = penumbra.Give(collection, index);
            if(added is not (0 or 1) || assigned != 0) {
                penumbra.Delete(collection);
                Log.Warning($"[actor] no collection of its own for {AnActor(actor)} ({added}/{assigned})");
            } else look.Collection = collection;
        } catch(Exception ex) { Log.Warning($"[actor] no collection of its own for {AnActor(actor)}: {ex}"); }
    }

    private const string LentTag = "SlappyActorAnim";
    private const int LentPriority = 5;
    // (your animation mods as your character's loaded them since the plugin started: game path - your mod's file)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> yours = new(StringComparer.OrdinalIgnoreCase);
    // (what an actor locked into your animation asked the game for and got unmodded: looked up among yours)
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Actor, string GamePath)> missed = new();
    private volatile nint you;                                  // (you - for the listener, on whatever thread)
    private volatile nint[] listened = Array.Empty<nint>();       // (the actors whose loading is listened to)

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
            var mine = who == you;
            if(!mine && Array.IndexOf(listened, who) < 0) return;
            if(!AnimFile(gamePath)) return;
            var bar = resolved?.LastIndexOf('|') ?? -1;
            var file = resolved == null ? string.Empty : bar >= 0 ? resolved[(bar + 1)..] : resolved;
            var modded = OnDisk(file);
            if(mine) {
                if(!modded) yours.TryRemove(gamePath, out _);
                else if(yours.Count < 6000 || yours.ContainsKey(gamePath)) yours[gamePath] = file;
            } else if(!modded && missed.Count < 512) missed.Enqueue((who, gamePath));
        } catch(Exception) { }
    }

    /// <summary>(The plugin starting) what characters load listened to - Penumbra tells, if it's there (now or later).</summary>
    internal void Listen() => penumbra.Listen(OnPathResolved);

    internal void Off() => penumbra.Unlisten();

    internal void Watch() {
        var watched = actors.Where(a => a.Anim != 0 && a.Look is { } look && look.Collection != Guid.Empty).Select(a => a.Address).ToArray();
        if(!watched.AsSpan().SequenceEqual(listened)) listened = watched;
    }

    /// <summary>A body animation's path for another race ("c0801" - yours, or the actor's); not a body's: as it is.</summary>
    internal static string AnimPathFor(string gamePath, string code) => BodyAnim(gamePath) ? "chara/human/" + code + gamePath[17..] : gamePath;

    /// <summary>A body's own file ("chara/human/c0801/..."): kept by race.</summary>
    internal static bool BodyAnim(string gamePath) => gamePath.Length > 18 && gamePath[17] == '/' && gamePath.StartsWith("chara/human/c", StringComparison.OrdinalIgnoreCase);

    private static readonly string[] HumanCodes = { "c0101", "c0201", "c0301", "c0401", "c0501", "c0601", "c0701", "c0801", "c0901", "c1001", "c1101", "c1201", "c1301", "c1401", "c1501", "c1601", "c1701", "c1801" };

    /// <summary>An actor with a look of its own has mods of its own - not your animation mods: every animation file of a
    /// mod of yours your character has loaded, lent to it - a body's for every race's path (yours is asked for by your
    /// race, the actor asks by its own). A clone of you has your mods already.</summary>
    private void LendKnown(ActorOne actor) {
        if(actor.Look is not { } look || look.Collection == Guid.Empty) return;
        foreach(var (gamePath, file) in yours) {
            actor.AnimLent[gamePath] = file;
            if(BodyAnim(gamePath)) foreach(var code in HumanCodes) actor.AnimLent.TryAdd(AnimPathFor(gamePath, code), file);
        }
    }

    /// <summary>(Its look has a new collection) locked into your animation already - made you again: your animation mods on that one too.</summary>
    internal void CollectionMade(ActorOne actor) {
        actor.AnimsLent = false;
        if(actor.Anim != 0) { Lend(actor); Watch(); }
    }

    /// <summary>What's lent put on the actor's collection, over its own mods (none lent: none put).</summary>
    private void Lend(ActorOne actor) {
        if(actor.Look is not { } look || look.Collection == Guid.Empty) return;
        try {
            if(actor.AnimsLent) penumbra.Remove(LentTag, look.Collection, LentPriority);
            actor.AnimsLent = false;
            if(actor.AnimLent.Count == 0) return;
            var added = penumbra.Add(LentTag, look.Collection, new Dictionary<string, string>(actor.AnimLent), string.Empty, LentPriority);
            actor.AnimsLent = added == 0;
            Log.Warning($"[actor] {actor.AnimLent.Count} animation paths of yours lent to {AnActor(actor)}: {added} (0: taken)");
        } catch(Exception ex) { penumbra.Failed("your animation mods couldn't be lent", ex); }
    }

    /// <summary>Your own collection's file for a game path - none: no mod of yours changes it.</summary>
    private string? MineOnDisk(string gamePath) => penumbra.Yours(gamePath) is { } file && OnDisk(file) ? file : null;

    /// <summary>(Every frame, UI) what the actors locked into your animation asked for and got unmodded: yours for it - by
    /// its own path, or your race's - lent too, and the animation started over to load it. (The ones your character
    /// hadn't loaded since the plugin started - or a modded animation that asks for files of its own.)</summary>
    internal unsafe void Update() {
        if(missed.IsEmpty) return;
        var mine = Objects.LocalPlayer is { } self ? $"c{DrawnRace(self.Address, out _):0000}" : string.Empty;
        HashSet<ActorOne>? more = null;
        while(missed.TryDequeue(out var asked)) {
            if(actors.FirstOrDefault(a => a.Address == asked.Actor) is not { Anim: not 0, Look: not null } actor) continue;
            if(actor.AnimLent.ContainsKey(asked.GamePath) || actor.AnimAsked.Count >= 512 || !actor.AnimAsked.Add(asked.GamePath)) continue;
            string? file = null;
            var asMine = mine.Length == 5 ? AnimPathFor(asked.GamePath, mine) : asked.GamePath;
            if(asMine != asked.GamePath) file = yours.TryGetValue(asMine, out var known) ? known : MineOnDisk(asMine);
            file ??= yours.TryGetValue(asked.GamePath, out var same) ? same : MineOnDisk(asked.GamePath);
            // (...or whichever race's yours was loaded by: some go by another race's)
            if(file == null && BodyAnim(asked.GamePath))
                foreach(var code in HumanCodes) if(yours.TryGetValue(AnimPathFor(asked.GamePath, code), out var other)) { file = other; break; }
            if(LoggingOn) Log.Trace("actor", $"{AnActor(actor)} got {asked.GamePath} unmodded - yours: {(file == null ? "none" : "found")}");
            if(file == null) continue;
            actor.AnimLent[asked.GamePath] = file;
            (more ??= new()).Add(actor);
        }
        if(more == null) return;
        foreach(var actor in more) {
            Lend(actor);
            // (started over, to load what it has now - a few times at most: a modded animation may ask for more files)
            if(actor.AnimRestarts++ < 4) StartOver(actor);
        }
    }

    /// <summary>The actor's animation started over: out of it for a moment (standing), then - UpdateActors - played anew.</summary>
    private unsafe void StartOver(ActorOne actor) {
        if(!Presence.Has(actor.Address)) return;   // (UpdateActors forgets it, a moment later)
        var chara = (CharacterStruct*)actor.Address;
        chara->Timeline.BaseOverride = 0;
        if(chara->Timeline.TimelineSequencer.GetSlotTimeline(0) == actor.Anim) chara->Timeline.TimelineSequencer.PlayTimeline(Idle);
        actor.AnimHold = 3;
    }
    private const ushort Idle = 3;   // (the game's plain standing)

    /// <summary>(Every frame, UI) one that's locked into an animation kept in it.</summary>
    internal unsafe void Keep(ActorOne a, CharacterStruct* chara) {
        if(a.Anim == 0) return;
        // (being started over: a frame or two out of it first - then played anew, loaded by its mods as they are now)
        if(a.AnimHold > 0) {
            if(--a.AnimHold == 0) { chara->Timeline.BaseOverride = a.Anim; chara->Timeline.TimelineSequencer.PlayTimeline(a.Anim); }
        } else {
            if(chara->Timeline.BaseOverride != a.Anim) chara->Timeline.BaseOverride = a.Anim;
            if(chara->Timeline.TimelineSequencer.GetSlotTimeline(0) != a.Anim) chara->Timeline.TimelineSequencer.PlayTimeline(a.Anim);
        }
    }

    /// <summary>The actor let go of the animation it's locked into, and what's lent of yours taken back. (In none: the same, nothing's lent.)</summary>
    internal unsafe void Free(ActorOne actor) {
        if(actor.AnimsLent && actor.Look is { } look && look.Collection != Guid.Empty) {
            try { penumbra.Remove(LentTag, look.Collection, LentPriority); } catch(Exception ex) { penumbra.Failed("your animation mods couldn't be taken back", ex); }
        }
        actor.AnimsLent = false;
        actor.AnimLent.Clear();
        actor.AnimAsked.Clear();
        actor.Anim = 0;
        actor.AnimHold = 0;
        if(Presence.Has(actor.Address)) ((CharacterStruct*)actor.Address)->Timeline.BaseOverride = 0;
        Watch();
    }
}
