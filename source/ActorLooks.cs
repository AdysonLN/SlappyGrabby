using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// (a look from a file: read in the background, then put on - Penumbra first, then, once it's drawn, the rest)
internal sealed class ActorLook {
    public string File = string.Empty, Folder = string.Empty;
    public Task<McdfLook>? Reading;
    public McdfLook? Read;
    public Guid Collection;
    public Guid Sizes;         // (its Customize+ profile, as put on it - taken off with it)
    public bool FromYou;       // (not from a file: you, as you were when it was made - a clone of you)
    public int Stage;          // (1 being read - not drawn yet; 2 its mods on, waiting to be drawn; 3 all on)
    public int Checks;         // (looked at again after it's all on: whether it kept it)
    public bool OthersCollection;   // (given another collection by someone else - Brio, by hand: theirs, left alone)
    public double Since;
}

/// <summary>What an actor is drawn with that isn't yours: a look put on it, made sure of, given again once another plugin has started again, and taken
/// off it. Its mods by Penumbra, what it wears and its body by Glamourer, its sizes by Customize+.</summary>
/// <param name="actors">Every actor out: the list itself, kept by whoever makes them (Actors.cs).</param>
/// <param name="clock">Seconds.</param>
/// <param name="changed">Told when what they're called in the lists may be another.</param>
internal sealed class ActorLooks(IReadOnlyList<ActorOne> actors, ActorAnimations animations, OwnObjects ownObjects, Func<double> clock, Action changed) {
    private const string ActorModTag = "SlappyActor";

    /// <summary>A clone of you made you again, as you are now.</summary>
    internal unsafe void ActorLookRenew(ActorOne actor, float lift) {
        if(actor.Look is not { FromYou: true } || Objects.LocalPlayer is not { } self || !Presence.Has(actor.Address)) return;
        if(LookOfYou() is not { } yours) { actor.Note = "Penumbra didn't say what you're drawn with - left as it is."; return; }
        // (off, what it had taken off - its collection, its sizes - and on again from the start, as a new one's is)
        ActorLookDrop(actor);
        actor.AnimsLent = false;
        var obj = (GameObjectStruct*)actor.Address;
        obj->DisableDraw();
        actor.Drawn = false;
        ApplyLook((CharacterStruct*)actor.Address, LookOf((CharacterStruct*)self.Address));
        actor.Lift = lift;
        actor.Look = new ActorLook { FromYou = true, Stage = 1, Since = clock(), Reading = Task.FromResult(yours) };
        actor.Note = string.Empty;
        changed();
    }

    /// <summary>You, as you're drawn now, as a look: each file a mod of yours puts in the game's place (and your
    /// animation mods' files, as far as they've been loaded), your mods' other changes, what you wear and your body
    /// (Glamourer's own text), your sizes (your Customize+ profile). None: Penumbra didn't say.</summary>
    internal unsafe McdfLook? LookOfYou() {
        if(Objects.LocalPlayer is not { } self) return null;
        var index = ((GameObjectStruct*)self.Address)->ObjectIndex;
        var look = new McdfLook { Description = "Clone of you" };
        try {
            var all = Interface.GetIpcSubscriber<ushort[], Dictionary<string, HashSet<string>>?[]>("Penumbra.GetGameObjectResourcePaths.V5").InvokeFunc(new[] { index });
            if(all is not { Length: > 0 } || all[0] is not { } paths) return null;
            foreach(var (actual, gamePaths) in paths) {
                var bar = actual.LastIndexOf('|');
                var file = bar >= 0 ? actual[(bar + 1)..] : actual;
                if(file.Length == 0) continue;
                foreach(var gamePath in gamePaths)
                    if(!string.Equals(file.Replace('\\', '/'), gamePath, StringComparison.OrdinalIgnoreCase)) look.Redirects[gamePath] = file;
            }
        } catch(Exception ex) { Log.Warning($"[actor] what you're drawn with couldn't be asked: {ex}"); return null; }
        animations.AddMine(look.Redirects);
        try { look.Manipulations = Interface.GetIpcSubscriber<string>("Penumbra.GetPlayerMetaManipulations").InvokeFunc() ?? string.Empty; }
        catch(Exception ex) { Log.Warning($"[actor] your mods' other changes couldn't be asked: {ex}"); }
        try {
            var (code, state) = Interface.GetIpcSubscriber<int, uint, (int, string?)>("Glamourer.GetStateBase64").InvokeFunc(index, 0u);
            if(code == 0 && !string.IsNullOrEmpty(state)) look.Glamourer = state;
        } catch(Exception ex) { Log.Warning($"[actor] Glamourer: {ex}"); }
        try {
            var (code, id) = Interface.GetIpcSubscriber<ushort, (int, Guid?)>("CustomizePlus.Profile.GetActiveProfileIdOnCharacter").InvokeFunc(index);
            if(code == 0 && id is { } profile) {
                var (got, sizes) = Interface.GetIpcSubscriber<Guid, (int, string?)>("CustomizePlus.Profile.GetByUniqueId").InvokeFunc(profile);
                if(got == 0 && !string.IsNullOrEmpty(sizes)) look.CustomizePlus = sizes;
            }
        } catch(Exception ex) { Log.Warning($"[actor] Customize+: {ex}"); }
        Log.Event("actor", $"you, as a look: {look.Redirects.Count} files, other changes {(look.Manipulations.Length > 0 ? "yes" : "none")}, Glamourer {(look.Glamourer.Length > 0 ? "yes" : "none")}, sizes {(look.CustomizePlus.Length > 0 ? "yes" : "none")}");
        return look;
    }

    /// <summary>An actor's look from a file taken off again: its sizes gone - and, once an actor let go of before this is gone too, its
    /// collection and its files.</summary>
    internal void ActorLookDrop(ActorOne actor) {
        if(actor.Look is not { } look) return;
        actor.Look = null;
        if(look.Sizes != Guid.Empty)
            try { Interface.GetIpcSubscriber<Guid, int>("CustomizePlus.Profile.DeleteTemporaryProfileByUniqueId").InvokeFunc(look.Sizes); } catch(Exception) { }
        ownObjects.OnceGone(() => {
            if(look.Collection != Guid.Empty)
                try { PenumbraFunc<Guid, int>("Penumbra.DeleteTemporaryCollection.V5", look.Collection); } catch(Exception) { }
            Background.Surely("actor's look deleted", () => McdfReader.DeleteFolder(look.Folder), look.Reading);
        });
    }

    /// <summary>What Glamourer keeps for a name of ours forgotten: an actor given that name later doesn't come up in it.</summary>
    internal void GlamourerForget(string name) {
        if(name.Length == 0) return;
        try {
            var answer = Interface.GetIpcSubscriber<string, ushort, uint, int>("Glamourer.DeletePlayerState").InvokeFunc(name, ushort.MaxValue, 0u);
            Log.Event("actor", $"Glamourer told to forget \"{name}\": {answer}");
        } catch(Exception) {
            // (no Glamourer: nothing kept)
        }
    }

    /// <summary>How long each call to another plugin took, and how much of it was compiling: the first look after the game's start holds a frame
    /// up in them, on the only thread they can be made on.</summary>
    private sealed class CallTimes {
        private long from = Stopwatch.GetTimestamp();
        private TimeSpan compiling = JitInfo.GetCompilationTime(currentThread: true);
        public string Said = string.Empty;

        public void Done(string what) {
            var (now, jit) = (Stopwatch.GetTimestamp(), JitInfo.GetCompilationTime(currentThread: true));
            Said += FormattableString.Invariant($"; {what} {Stopwatch.GetElapsedTime(from, now).TotalMilliseconds:0.0} ms, {(jit - compiling).TotalMilliseconds:0.0} compiling");
            (from, compiling) = (now, jit);
        }
    }

    /// <summary>(Every frame, before an actor's drawn) its look from a file on its way: read - its mods given to Penumbra
    /// for this actor alone - then, drawn, what it wears and its body through Glamourer, its sizes through Customize+.
    /// True: not to be drawn yet.</summary>
    internal unsafe bool UpdateActorLook(ActorOne actor) {
        if(actor.Look is not { } look) return false;
        var now = clock();
        var index = ((GameObjectStruct*)actor.Address)->ObjectIndex;
        if(look.Stage == 1) {
            if(look.Reading is not { IsCompleted: true } reading) return true;
            if(reading.IsFaulted || reading.IsCanceled) {
                var why = reading.Exception?.GetBaseException().Message ?? "it couldn't be read";
                Log.Warning($"[actor] the look file couldn't be read: {why}");
                actor.Note = $"That file couldn't be read: {why}";
                actor.Failed = true;
                return false;
            }
            look.Read = reading.Result;
            changed();   // (its description: its name in the lists)
            // (no name of its own: nothing put on it - it'd land on you)
            if(actor.Name.Length == 0) {
                Log.Warning("[actor] the actor has no name of its own - the look left off");
                look.Stage = 3;
                actor.Note = "Couldn't set it up for a look of its own - shown as you.";
                return false;
            }
            // (its mods: a collection of its own in Penumbra, this actor's alone)
            actor.Note = string.Empty;
            try {
                var took = new CallTimes();
                var (made, collection) = PenumbraFunc<string, string, (int, Guid)>("Penumbra.CreateTemporaryCollection.V6", "GrabbySlappy", actor.Name);
                took.Done("collection");
                if(made == 0 && collection != Guid.Empty) {
                    look.Collection = collection;
                    var added = PenumbraFunc<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5", ActorModTag, collection, look.Read.Redirects, look.Read.Manipulations, 0);
                    took.Done("mod");
                    var assigned = PenumbraFunc<Guid, int, bool, int>("Penumbra.AssignTemporaryCollection.V5", collection, index, true);
                    took.Done("given to it");
                    Log.Warning($"[actor] {look.Read.Redirects.Count} files of the look given to Penumbra: mod {added}, collection {collection} {assigned} (0: taken){new OurText(took.Said)}");
                    if(added != 0 || assigned != 0) actor.Note = $"Penumbra didn't take its mods ({added}/{assigned}).";
                    // (locked into your animation already - made you again: your animation mods on its new collection too)
                    actor.AnimsLent = false;
                    if(actor.Anim != 0) { animations.ActorLendApply(actor); animations.ActorAnimWatch(); }
                    // (drawn already - Penumbra started again: once more, to load them)
                    if(actor.Drawn) Interface.GetIpcSubscriber<int, int, object?>("Penumbra.RedrawObject.V5").InvokeAction(index, 0);
                } else Log.Warning($"[actor] Penumbra made no collection for the look ({made})");
            } catch(Exception ex) {
                Log.Warning($"[actor] Penumbra couldn't take the look's mods: {ex}");
                actor.Note = "Penumbra isn't there - shown without the file's mods.";
            }
            look.Stage = 2;
            look.Since = now;
            return false;
        }
        if(look.Stage == 2) {
            // (drawn, and a moment after: what it wears, its body - then its sizes)
            if(((GameObjectStruct*)actor.Address)->DrawObject == null || now - look.Since < 0.4) return false;
            var said = new List<string>();
            if(look.Read is { Glamourer.Length: > 0 } read)
                try {
                    // (what it wears and its body both - not locked, not "once": Glamourer keeps it on through a redraw)
                    var took = new CallTimes();
                    var answer = Interface.GetIpcSubscriber<object, int, uint, ulong, int>("Glamourer.ApplyState").InvokeFunc(read.Glamourer, index, 0u, 6ul);
                    took.Done("its look");
                    Log.Warning($"[actor] Glamourer answered {answer} to the look (0: taken){new OurText(took.Said)}");
                    if(answer != 0) said.Add($"Glamourer wouldn't take its look ({answer})");
                } catch(Exception ex) { said.Add("Glamourer isn't there"); Log.Warning($"[actor] Glamourer: {ex}"); }
            if(look.Sizes == Guid.Empty && look.Read is { CustomizePlus.Length: > 0 } sized && Objects.LocalPlayer is { } self)
                try {
                    var (code, profile) = Interface.GetIpcSubscriber<ushort, string, (int, Guid?)>("CustomizePlus.Profile.SetTemporaryProfileOnCharacter").InvokeFunc((ushort)index, sized.CustomizePlus);
                    if(code == 0 && profile is { } put) {
                        // (taken for you after all, and put on you instead: off again at once - never left on you)
                        var (_, mine) = Interface.GetIpcSubscriber<ushort, (int, Guid?)>("CustomizePlus.Profile.GetActiveProfileIdOnCharacter").InvokeFunc(((GameObjectStruct*)self.Address)->ObjectIndex);
                        if(mine == put) {
                            Interface.GetIpcSubscriber<Guid, int>("CustomizePlus.Profile.DeleteTemporaryProfileByUniqueId").InvokeFunc(put);
                            said.Add("Customize+ took it for you - its sizes left off");
                            Log.Warning("[actor] Customize+ put the look's sizes on you, not the actor - taken off again");
                        } else look.Sizes = put;
                    } else Log.Warning($"[actor] Customize+ answered {code} to the look's sizes");
                } catch(Exception ex) { Log.Warning($"[actor] Customize+: {ex}"); }
            look.Stage = 3;
            look.Since = now;
            Log.Event("actor", $"look on: object {index}, named \"{new Someone(actor.Name, AnActor(actor).As)}\"");
            if(said.Count > 0) actor.Note = string.Join(", ", said) + ".";
            return false;
        }
        // (all on: looked at again a second, then three, after - whether it kept it; what it lost put back)
        if(look.Stage == 3 && look.Checks < 2 && now - look.Since >= (look.Checks == 0 ? 1.0 : 3.0)) {
            look.Checks++;
            ActorLookCheck(actor, look, index);
        }
        return false;
    }

    /// <summary>(Penumbra started again: none of what was made in it is there) every look begun again from its mods, read as it is - those made
    /// while Penumbra wasn't there too. Another collection given to one since is gone as ours is, unless it was given for good: under ours, as
    /// it was.</summary>
    internal void ActorModsAgain() {
        foreach(var actor in actors) {
            if(actor.Name.Length == 0 || actor.Look is not { Stage: > 1 } look) continue;
            // (made in the new one already, in the moment before it said so: not left in it)
            if(look.Collection != Guid.Empty)
                try { PenumbraFunc<Guid, int>("Penumbra.DeleteTemporaryCollection.V5", look.Collection); } catch(Exception) { }
            look.Collection = Guid.Empty;
            look.OthersCollection = false;
            look.Stage = 1;
            look.Checks = 0;
            Log.Information($"[actor] Penumbra started again - {AnActor(actor)} is given its look again");
        }
    }

    /// <summary>(Glamourer or Customize+ started again: they keep what we gave them only while they run) what an actor wears and its body put on
    /// once more, and its sizes if those are gone.</summary>
    internal void ActorLooksAgain(bool worn, bool sizes) {
        if(!worn && !sizes) return;
        foreach(var actor in actors) {
            if(actor.Name.Length == 0 || actor.Look is not { } look) continue;
            if(sizes) look.Sizes = Guid.Empty;
            if(look.Stage != 3) continue;   // (on its way: they come yet)
            look.Stage = 2;
            if(look.Checks > 1) look.Checks = 1;   // (looked at again once: Penumbra's as it was, a collection somebody gave it since is left on it)
            look.Since = clock();
            Log.Information($"[actor] {(sizes ? "Customize+" : "Glamourer")} started again - {AnActor(actor)} is given its look again");
        }
    }

    /// <summary>The look made sure of: Penumbra still giving it its own mods (not, or no more: given again, and drawn
    /// again to load them), and what it wears and its body put on again through Glamourer - whatever Glamourer had kept
    /// for that name, or a redraw, may have put over it.</summary>
    private unsafe void ActorLookCheck(ActorOne actor, ActorLook look, ushort index) {
        if(((GameObjectStruct*)actor.Address)->DrawObject == null || look.Read is not { } read) return;
        var redrawn = false;
        // (its own collection given again only at the first look - just made, a redraw may have lost it. Later, another
        // collection on it is someone's choice (Brio, by hand - other mods, animations): left alone. Given ours back each
        // time, the two took turns drawing it again, on and on)
        if(look.Collection != Guid.Empty && !look.OthersCollection)
            try {
                var (valid, _, (id, _)) = Interface.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(index);
                if(valid && id != look.Collection && look.Checks > 1) {
                    look.OthersCollection = true;
                    Log.Warning($"[actor] {AnActor(actor)} was given another collection - left on it");
                } else if(valid && id != look.Collection) {
                    var assigned = PenumbraFunc<Guid, int, bool, int>("Penumbra.AssignTemporaryCollection.V5", look.Collection, index, true);
                    Interface.GetIpcSubscriber<int, int, object?>("Penumbra.RedrawObject.V5").InvokeAction(index, 0);
                    redrawn = true;
                    Log.Warning($"[actor] {AnActor(actor)} wasn't drawn with its own mods - given them again ({assigned}) and drawn again");
                }
            } catch(Exception ex) { Log.Warning($"[actor] Penumbra couldn't be asked about it: {ex}"); }
        if(read.Glamourer.Length > 0)
            try {
                var answer = Interface.GetIpcSubscriber<object, int, uint, ulong, int>("Glamourer.ApplyState").InvokeFunc(read.Glamourer, index, 0u, 6ul);
                Log.Warning($"[actor] {AnActor(actor)}: its look put on again ({answer}){(redrawn ? ", after drawing it again" : string.Empty)}");
            } catch(Exception) { }
        look.Since = clock();
    }
}

/// <summary>A look read from an MCDF file: what it wears and its body (Glamourer's own text), its sizes (a Customize+
/// profile), its mods' manipulations (Penumbra's own text) - and each game path it changes, with the file to show for it.</summary>
internal sealed class McdfLook {
    public string Description = string.Empty, Glamourer = string.Empty, CustomizePlus = string.Empty, Manipulations = string.Empty;
    public readonly Dictionary<string, string> Redirects = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Reading MCDF files - the files character sync plugins save a character's look into. The file: one stream,
/// packed in chunks (each: a few small numbers - packed or not, how long unpacked, how long packed - then its bytes, LZ4
/// blocks); unpacked: "MCDF", a version byte, how long the description is, the description (JSON: the look, and its files
/// by game path and length), then every file's bytes one after another, in the description's order.</summary>
internal static class McdfReader {
    private const long MostBytes = 4L << 30;
    private const int MostFiles = 20000, MostDescription = 64 << 20, MostChunk = 64 << 20;

    public static McdfLook Load(string path, string folder, CancellationToken stopping) {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        var stream = new Chunks(file);
        var start = new byte[9];
        if(!stream.Fill(start, 9) || start[0] != 'M' || start[1] != 'C' || start[2] != 'D' || start[3] != 'F') throw new InvalidDataException("not an MCDF file");
        if(start[4] != 1) throw new InvalidDataException($"a newer kind of MCDF file ({start[4]})");
        var length = BitConverter.ToInt32(start, 5);
        if(length < 2 || length > MostDescription) throw new InvalidDataException("the file's damaged");
        var json = new byte[length];
        if(!stream.Fill(json, length)) throw new InvalidDataException("the file's cut short");
        var look = new McdfLook();
        var files = new List<(List<string> Paths, long Length)>();
        using(var document = JsonDocument.Parse(json)) {
            var root = document.RootElement;
            if(root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("the file's damaged");
            look.Description = Text(root, "Description");
            look.Glamourer = Text(root, "GlamourerData");
            look.Manipulations = Text(root, "ManipulationData");
            // (the sizes: the profile's own text, kept as base64 in the file)
            var sizes = Text(root, "CustomizePlusData");
            if(sizes.Length > 0)
                try { look.CustomizePlus = Encoding.UTF8.GetString(Convert.FromBase64String(sizes)); } catch(FormatException) { look.CustomizePlus = sizes.TrimStart().StartsWith('{') ? sizes : string.Empty; }
            long total = 0;
            if(root.TryGetProperty("Files", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach(var one in list.EnumerateArray()) {
                    if(one.ValueKind != JsonValueKind.Object || !one.TryGetProperty("Length", out var size) || !size.TryGetInt64(out var bytes) || bytes < 0) throw new InvalidDataException("the file's damaged");
                    // (checked before adding: a huge length would wrap the total round to below the cap)
                    if(bytes > MostBytes - total) throw new InvalidDataException("the file's too big");
                    total += bytes;
                    files.Add((Paths(one), bytes));
                    if(files.Count > MostFiles) throw new InvalidDataException("the file's too big");
                }
            if(root.TryGetProperty("FileSwaps", out var swaps) && swaps.ValueKind == JsonValueKind.Array)
                foreach(var one in swaps.EnumerateArray()) {
                    if(one.ValueKind != JsonValueKind.Object) continue;
                    var to = Text(one, "FileSwapPath");
                    if(!GamePath(to)) continue;
                    foreach(var from in Paths(one)) look.Redirects[from] = to;
                }
        }
        Directory.CreateDirectory(folder);
        var buffer = new byte[1 << 16];
        for(var i = 0; i < files.Count; i++) {
            var (paths, left) = files[i];
            // (kept under a number of its own - never a name from the file - but with what kind of file it is: a model's
            // read off the disk by its ending, here and by others)
            var target = paths.Count > 0 ? Path.Combine(folder, $"{i}{Ending(paths[0])}") : null;
            using(var output = target != null ? new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16) : null)
                while(left > 0) {
                    stopping.ThrowIfCancellationRequested();
                    var read = stream.Read(buffer, (int)Math.Min(buffer.Length, left));
                    if(read <= 0) throw new InvalidDataException("the file's cut short");
                    output?.Write(buffer, 0, read);
                    left -= read;
                }
            if(target != null) foreach(var gamePath in paths) look.Redirects[gamePath] = target;
        }
        return look;
    }

    /// <summary>What kind of file a game path is (".mdl", ".tex"...) - nothing sensible: ".tmp".</summary>
    private static string Ending(string gamePath) {
        var ending = Path.GetExtension(gamePath).ToLowerInvariant();
        if(ending.Length is < 3 or > 6) return ".tmp";
        for(var i = 1; i < ending.Length; i++) if(!char.IsAsciiLetterOrDigit(ending[i])) return ".tmp";
        return ending;
    }

    private static string Text(JsonElement at, string name) => at.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static List<string> Paths(JsonElement at) {
        var paths = new List<string>();
        if(at.TryGetProperty("GamePaths", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach(var one in list.EnumerateArray())
                if(one.ValueKind == JsonValueKind.String && one.GetString() is { } path && GamePath(path)) paths.Add(path);
        return paths;
    }

    /// <summary>A path inside the game's own files: folders by "/", nothing leading out of them, no drive.</summary>
    private static bool GamePath(string path) =>
        path.Length is > 2 and <= 260 && path.Contains('/') && !path.StartsWith('/') && !path.Contains("..", StringComparison.Ordinal) && !path.Contains(':') && !path.Contains('\\');

    /// <summary>A look's folder deleted - only one of ours: "actor_..." in the plugin's own folder in the temp folder.</summary>
    public static void DeleteFolder(string folder) {
        try {
            if(string.IsNullOrEmpty(folder) || !Path.GetFileName(folder).StartsWith("actor_", StringComparison.Ordinal) || Path.GetFileName(Path.GetDirectoryName(folder)) != "GrabbySlappy") return;
            if(Directory.Exists(folder)) Directory.Delete(folder, true);
        } catch(Exception) { }
    }

    /// <summary>A look's folder ("actor_<its game's process id>_...") another game that's running now has out.</summary>
    private static bool OtherGames(string folder) {
        var parts = Path.GetFileName(folder).Split('_');
        if(parts.Length != 3 || !int.TryParse(parts[1], out var id) || id == Environment.ProcessId) return false;
        try {
            using var other = System.Diagnostics.Process.GetProcessById(id);
            using var mine = System.Diagnostics.Process.GetCurrentProcess();
            return other.ProcessName == mine.ProcessName;
        } catch(Exception) { return false; }   // (not running any more)
    }

    /// <summary>What earlier sessions left behind: every look's folder but the ones in use, more than a minute old.</summary>
    public static void SweepOld(string parent, string[] keep) {
        try {
            if(!Directory.Exists(parent)) return;
            foreach(var folder in Directory.GetDirectories(parent, "actor_*"))
                if(Array.FindIndex(keep, k => string.Equals(k, folder, StringComparison.OrdinalIgnoreCase)) < 0 && (DateTime.UtcNow - Directory.GetCreationTimeUtc(folder)).TotalMinutes > 1 && !OtherGames(folder)) DeleteFolder(folder);
        } catch(Exception) { }
    }

    /// <summary>The packed stream, read back chunk by chunk.</summary>
    private sealed class Chunks {
        private readonly Stream raw;
        private byte[] chunk = Array.Empty<byte>(), packed = Array.Empty<byte>();
        private int length, offset;

        public Chunks(Stream raw) { this.raw = raw; }

        public bool Fill(byte[] into, int count) {
            var done = 0;
            while(done < count) {
                var read = Read(into, count - done, done);
                if(read <= 0) return false;
                done += read;
            }
            return true;
        }

        public int Read(byte[] into, int count, int at = 0) {
            if(offset >= length && !Next()) return 0;
            var take = Math.Min(count, length - offset);
            Buffer.BlockCopy(chunk, offset, into, at, take);
            offset += take;
            return take;
        }

        private bool Next() {
            if(!Number(out var flags)) return false;   // (the end)
            if((flags >> 2) != 0) throw new InvalidDataException("not an MCDF file");
            if(!Number(out var original) || original == 0 || original > MostChunk) throw new InvalidDataException("the file's damaged");
            var isPacked = (flags & 1) != 0;
            ulong packedLength = original;
            if(isPacked && (!Number(out packedLength) || packedLength == 0 || packedLength > original)) throw new InvalidDataException("the file's damaged");
            if(chunk.Length < (int)original) chunk = new byte[(int)original];
            if(!isPacked) Exactly(chunk, (int)original);
            else {
                if(packed.Length < (int)packedLength) packed = new byte[(int)packedLength];
                Exactly(packed, (int)packedLength);
                Unpack(packed, (int)packedLength, chunk, (int)original);
            }
            length = (int)original;
            offset = 0;
            return true;
        }

        private void Exactly(byte[] into, int count) {
            var done = 0;
            while(done < count) {
                var read = raw.Read(into, done, count - done);
                if(read <= 0) throw new InvalidDataException("the file's cut short");
                done += read;
            }
        }

        // (a number: seven bits a byte, lowest first, the top bit saying more follow)
        private bool Number(out ulong value) {
            value = 0;
            for(var shift = 0; shift < 64; shift += 7) {
                var b = raw.ReadByte();
                if(b < 0) { if(shift == 0) return false; throw new InvalidDataException("the file's cut short"); }
                value |= (ulong)(b & 0x7F) << shift;
                if((b & 0x80) == 0) return true;
            }
            throw new InvalidDataException("the file's damaged");
        }

        /// <summary>One LZ4 block: runs of bytes as they are, and copies of what came before (how far back, how long).</summary>
        private static void Unpack(byte[] from, int fromLength, byte[] to, int toLength) {
            int s = 0, d = 0;
            try {
                while(s < fromLength) {
                    int token = from[s++];
                    var plain = token >> 4;
                    if(plain == 15) { int more; do { more = from[s++]; plain += more; } while(more == 255); }
                    if(plain > 0) {
                        if(s + plain > fromLength || d + plain > toLength) throw new InvalidDataException("the file's damaged");
                        Buffer.BlockCopy(from, s, to, d, plain);
                        s += plain; d += plain;
                    }
                    if(s >= fromLength) break;   // (the last run: nothing copied after it)
                    var back = from[s] | (from[s + 1] << 8);
                    s += 2;
                    var copy = token & 15;
                    if(copy == 15) { int more; do { more = from[s++]; copy += more; } while(more == 255); }
                    copy += 4;
                    if(back == 0 || back > d || d + copy > toLength) throw new InvalidDataException("the file's damaged");
                    var m = d - back;
                    for(var i = 0; i < copy; i++) to[d++] = to[m++];
                }
            } catch(IndexOutOfRangeException) { throw new InvalidDataException("the file's damaged"); }
            if(d != toLength) throw new InvalidDataException("the file's damaged");
        }
    }
}
