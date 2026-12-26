using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// Actors of your own (the DPS window's pink tab): characters beside you, on your screen only - each a clone of you, or a
// look somebody saved to an MCDF file (its mods through a Penumbra collection of its own, its outfit and body through
// Glamourer, its sizes through Customize+). Several at once. Each is one of our own client characters, as the test copy
// is - so everything that takes a copy takes them: grabbed, held by the hand, leashed, carried - walked along with you
// then, and left where you let go - and a DPS: with you (Give / Receive on one targeted), or between any of you (the
// panel's Scene: who gives, who receives, where - as GPose's list). Each can have DPS settings and holes of its own
// (picked above the presets), be put into your animation (Set Anim), have you targeted (its head follows you), and be
// moved a little from where it stands, crouched (Actor Offset - gone again once it's led anywhere).
public sealed partial class Plugin {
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

    internal sealed class ActorOne {
        public Own Own = Own.None;
        public nint Address => Own.Address;
        public ushort Index => Own.Index;
        public bool Drawn, Failed, SaidUntargetable, AnimsLent;
        public bool GameTargets = true;                // (the game lets it be targeted - as it said last)
        public string GameSays = string.Empty;         // (...and what it goes by: shown while it doesn't)
        public string Name = string.Empty;    // (a name of its own - a look from a file; none: a clone of you, yours to the other plugins)
        public string Label = string.Empty;   // (what it's called in the lists)
        public string Note = string.Empty;
        public Vector3 Offset;                // (moved: cm - its left, up, forward, as it faces)
        public float Turn;                    // (turned: degrees)
        public ushort Anim;                   // (the animation it's locked into - 0: its own)
        public float Crouch;                  // (down as the crouch key has you: 0 standing - CrouchMost)
        // (Actor Hands: the mouse's grabs, slaps and kisses are this one's - its own hands, its own kiss, what the mouse
        // was doing with them last; none of it is yours, none of it is sent)
        public bool HandsOn;
        public readonly HandHold?[] Hands = new HandHold?[2];
        public Press? Press;
        public (nint Actor, int Vertex)? KissMine;
        public Vector2 KissTilt, KissPressMouse;
        public bool KissLocked, KissHeldDown;
        public float Lift;                    // (a clone of you: drawn this much above where it stands - as your heels had you when it was made, m)
        public int AnimHold;                  // (frames left out of it: started over once they're up)
        public int AnimRestarts;
        public readonly Dictionary<string, string> AnimLent = new(StringComparer.OrdinalIgnoreCase);   // (your animation mods' files lent to its collection: game path - file)
        public readonly HashSet<string> AnimAsked = new(StringComparer.OrdinalIgnoreCase);             // (what it asked for that was looked up already)
        public bool TargetsYou;
        public ActorLook? Look;
    }

    private const int ActorsMost = 6;
    // (each with a look of its own needs a name of its own: who it is to Penumbra, Glamourer and Customize+)
    private static readonly string[] ActorNames = { "Slappy Actor", "Slappy Doll", "Slappy Muse", "Slappy Mate", "Slappy Friend", "Slappy Guest" };
    private const string ActorModTag = "SlappyActor";
    private readonly List<ActorOne> actors = new();                       // (the UI's)
    private volatile nint[] actorAddresses = Array.Empty<nint>();         // (...who they are, for anything on any thread)
    private volatile ActorOne[] actorsShown = Array.Empty<ActorOne>();    // (...and for the bone update: their offsets)
    private readonly FileDialogManager actorFiles = new();
    internal bool actorDrawerOpen;
    internal float actorDrawerShown;
    private string actorSaid = string.Empty;   // (the last thing to say about spawning one, when there's none to say it on)

    internal bool IsActor(nint who) {
        if(who == 0) return false;
        foreach(var a in actorAddresses) if(a == who) return true;
        return false;
    }

    /// <summary>One of our own client characters standing in for a person: an actor - or the test copy.</summary>
    internal bool LocalOne(nint who) => who != 0 && (who == testClone || IsActor(who));

    /// <summary>Actors about (or GPose): each can have DPS settings of its own - picked above the presets, kept only while
    /// it's there (save them as a preset) - and who's in whom is picked by hand (the Scene), as GPose's actors are.</summary>
    internal bool SceneMode => Client.IsGPosing || actorAddresses.Length > 0;

    private ActorOne? ActorOfMine(nint who) { foreach(var a in actors) if(a.Address == who) return a; return null; }

    /// <summary>How far down an actor of yours is - in GPose, as GPose has it (posed as: the wheel's own).</summary>
    private float ActorCrouchNow(ActorOne a) =>
        !Client.IsGPosing ? a.Crouch : CrouchWheelFor() == a.Address ? crouchLevel : gposeCrouchLevels.TryGetValue(a.Address, out var posed) ? posed : 0f;

    private void ActorCrouchPut(ActorOne a, float level) {
        a.Crouch = level;
        if(Client.IsGPosing) GposeCrouchPut(a.Address, level);
    }

    /// <summary>(GPose) An actor there put this far down - the one the wheel has: the wheel's own.</summary>
    private void GposeCrouchPut(nint actor, float level) {
        if(CrouchWheelFor() == actor) crouchLevel = level;
        else if(level > 0.001f) gposeCrouchLevels[actor] = level;
        else gposeCrouchLevels.TryRemove(actor, out _);
    }

    /// <summary>How far down an actor of yours is crouched (any thread) - not one of yours: none.</summary>
    private float ActorCrouchOf(nint who) { foreach(var a in actorsShown) if(a.Address == who) return a.Crouch; return 0f; }

    // (Actor Hands - for the bone update: whose, and the game's object for it)
    private volatile nint actorHandsShown;
    private volatile Dalamud.Game.ClientState.Objects.Types.IGameObject? actorHandsObject;
    private ActorOne? actorHandsLast;   // (whose they were last frame: no longer - let go of, unless the hand lock's on)

    /// <summary>The actor whose hands the mouse has now: the one picked, Actor Hands ticked - not in GPose (there, your
    /// GPose target's are).</summary>
    private ActorOne? ActorHandsNow() => !Client.IsGPosing && ActorPicked() is { HandsOn: true, Drawn: true } a ? a : null;

    /// <summary>(Every frame, UI) the mouse's grabs, slaps and kisses worked out - for you, or, Actor Hands on, for the
    /// actor picked: "you" and "your hands" are the actor and its own for just that long (on this thread), and what the
    /// mouse was doing - the grab held, the kiss - is kept apart for each. Yours stay as they are meanwhile, and are all
    /// your pairs are ever sent.</summary>
    private void UpdateInteractionAs() {
        var a = ActorHandsNow();
        Dalamud.Game.ClientState.Objects.Types.IGameObject? obj = null;
        if(a != null) foreach(var o in Objects) if(o.Address == a.Address && o is Dalamud.Game.ClientState.Objects.Types.ICharacter) { obj = o; break; }
        if(obj == null) a = null;
        if(actorHandsLast != null && actorHandsLast != a) { if(!handLock) ActorHandsDrop(actorHandsLast); actorHandsLast = null; }
        if(a == null || obj == null) {
            if(actorHandsShown != 0) { actorHandsShown = 0; actorHandsObject = null; }
            UpdateInteraction();
            return;
        }
        actorHandsObject = obj;
        actorHandsShown = a.Address;
        actorHandsLast = a;
        void Swap() {
            (press, a.Press) = (a.Press, press);
            (kissMine, a.KissMine) = (a.KissMine, kissMine);
            (kissTilt, a.KissTilt) = (a.KissTilt, kissTilt);
            (kissPressMouse, a.KissPressMouse) = (a.KissPressMouse, kissPressMouse);
            (kissLocked, a.KissLocked) = (a.KissLocked, kissLocked);
            (kissHeldDown, a.KissHeldDown) = (a.KissHeldDown, kissHeldDown);
        }
        Swap();
        ActorHandsTogether(a);
        handsScoped = a.Hands;
        selfScoped = obj;
        try { UpdateInteraction(); }
        finally {
            handsScoped = null;
            selfScoped = null;
            Swap();
            // (its hands: kept with the other kept grabs - seen by everything that looks at whose hand is where, and posed)
            if(a.Hands[0] != null || a.Hands[1] != null) gposeHands[a.Address] = a.Hands;
        }
    }

    /// <summary>What's kept for it already (a hand DPS's, begun before the mouse took hold of anything with it) is in its own hands from now on:
    /// the mouse's first grab put its own in place of those, and that hand was lost.</summary>
    private void ActorHandsTogether(ActorOne a) {
        if(!gposeHands.TryGetValue(a.Address, out var kept) || kept == a.Hands) return;
        for(var s = 0; s < 2; s++) a.Hands[s] ??= kept[s];
        gposeHands[a.Address] = a.Hands;
    }

    /// <summary>An actor's own hands and kiss let go of (Actor Hands unticked with the hand lock off, the actor gone). Not a hand DPS's: it ends by itself.</summary>
    private void ActorHandsDrop(ActorOne a) {
        for(var s = 0; s < 2; s++) if(a.Hands[s] is { Releasing: false } hold && !DpsHolds(hold)) hold.Releasing = true;
        a.Press = null;
        a.KissMine = null; a.KissLocked = a.KissHeldDown = false; a.KissTilt = default;
    }

    /// <summary>What an actor of yours is called in the lists - not one of yours: none.</summary>
    private string? ActorLabelOf(nint who) { foreach(var a in actorsShown) if(a.Address == who) return a.Label.Length > 0 ? a.Label : null; return null; }

    /// <summary>The actor picked in the panel (its row clicked - clicked again: none; a new one: picked as it's made).</summary>
    private ActorOne? ActorPicked() => ActorOfMine(Client.IsGPosing ? Targets.GPoseTarget?.Address ?? 0 : actorClicked);   // (GPose: the one you pose as there)

    /// <summary>An actor's controlled now - Actor Controls out of GPose; in GPose, someone other than yourself posed as.</summary>
    internal bool ActorControlOn => Client.IsGPosing ? gposePuppet != 0 && gposePuppet != (GposeSelfCopy()?.Address ?? 0) : ActorHandsNow() != null;
    internal float actorPanelBottom;   // (the screen's Y its panel ends at - 0: put away; the GPose settings' panel goes under it)
    private nint actorClicked;   // (the row last clicked in the panel: the one picked, whether or not the game took it as your target)

    /// <summary>An actor made your target where the usual way didn't take it.</summary>
    private unsafe void ActorTargetStraight(nint actor) {
        var system = FFXIVClientStructs.FFXIV.Client.Game.Control.TargetSystem.Instance();
        if(system == null || !ObjectAlive(actor) || (nint)system->Target == actor) return;
        system->Target = (GameObjectStruct*)actor;
    }

    private void ActorsChanged() {
        // (the same name twice in the lists: numbered)
        var seen = new Dictionary<string, int>();
        foreach(var a in actors) {
            var name = a.Look is { FromYou: false } look ? (look.Read?.Description is { Length: > 0 and <= 28 } about ? about : Path.GetFileNameWithoutExtension(look.File)) : "Clone of you";
            name = name.Replace('#', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim();   // (nothing the lists would take for an id)
            if(name.Length > 28) name = name[..28];
            if(name.Length == 0) name = "Actor";
            seen[name] = seen.TryGetValue(name, out var n) ? n + 1 : 1;
            a.Label = seen[name] > 1 ? $"{name} ({seen[name]})" : name;
        }
        actorAddresses = actors.Select(a => a.Address).ToArray();
        actorsShown = actors.ToArray();
        SparringStillThere();
        ActorAnimWatch();
    }

    /// <summary>The actor's busy with you - hand in hand, on your leash, carried, or being walked along: where it is is
    /// yours then, not its offset's.</summary>
    private bool ActorLed(nint who) {
        if(who == 0) return false;
        if(IHoldHandOf(who) || MyLeashOn(who) || led.ContainsKey(LedKey(who))) return true;
        foreach(var c in carries) if(c.On && c.Target == who) return true;
        return false;
    }

    /// <summary>A new actor: one of our own client characters, made from you - a clone of you (yours to the other plugins:
    /// your mods, your outfit, your sizes) or, for a look of its own, nobody's: named, and no longer a copy of anyone.</summary>
    private unsafe ActorOne? ActorSpawn(bool ownLook) {
        if(Objects.LocalPlayer is not { } self) { actorSaid = "No character."; return null; }
        if(actors.Count >= ActorsMost) { actorSaid = $"{ActorsMost} actors at most."; return null; }
        if(ownObjects.Make(out var made) is not { } own) { actorSaid = "No free slot for an actor."; return null; }
        var source = (CharacterStruct*)self.Address;
        var copy = (GameObjectStruct*)made;
        made->CharacterSetup.CopyFromCharacter(source, CharacterSetupContainer.CopyFlags.Position);
        var actor = new ActorOne { Own = own };
        if(ownLook) {
            // (copied once more, from itself: whoever keeps track of whose copy a character is - Penumbra, Glamourer,
            // Customize+ each do - has it down as nobody's now. Still a copy of you, what's put on it lands on you)
            // (...what the game goes by to let it be targeted kept across that)
            var targetable = copy->TargetableStatus;
            var kind = copy->ObjectKind;
            var subKind = copy->SubKind;
            made->CharacterSetup.CopyFromCharacter(made, CharacterSetupContainer.CopyFlags.None);
            if(copy->TargetableStatus != targetable || copy->ObjectKind != kind || copy->SubKind != subKind) {
                Log.Event("actor", $"copied from itself: targetable 0x{(byte)targetable:X2} > 0x{(byte)copy->TargetableStatus:X2}, kind {kind}/{subKind} > {copy->ObjectKind}/{copy->SubKind} - put back");
                copy->TargetableStatus = targetable;
                copy->ObjectKind = kind;
                copy->SubKind = subKind;
            }
            Unparent(copy->ObjectIndex);
            var name = ActorNames.FirstOrDefault(n => actors.All(a => a.Name != n)) ?? string.Empty;
            if(name.Length > 0 && NameActor(actor.Address, name)) {
                actor.Name = name;
                // (a name used before - by an actor gone, or one from before the plugin restarted: what Glamourer kept for it
                // forgotten, or that look comes back on this one)
                GlamourerForget(name);
            }
        } else LinkCopy(copy->ObjectIndex, ((GameObjectStruct*)self.Address)->ObjectIndex);   // (your mods on it too)
        ApplyLook(made, LookOf(source));
        // (in front of you, facing you - each new one a step further to a side)
        var turn = self.Rotation;
        var forward = new Vector3(MathF.Sin(turn), 0, MathF.Cos(turn));
        var left = new Vector3(forward.Z, 0, -forward.X);
        var aside = (actors.Count % 2 == 0 ? 1f : -1f) * ((actors.Count + 1) / 2) * 0.7f;
        var at = self.Position + forward * 0.8f + left * aside;
        copy->SetPosition(at.X, at.Y, at.Z);
        copy->SetRotation(turn + MathF.PI);
        actors.Add(actor);
        ActorsChanged();
        actorSaid = string.Empty;
        // (settings of its own from the start - a copy of yours: its sounds, its shaft, all of it go by them at once - and
        // the DPS settings turned to it: what's changed there now is this actor's)
        GposeEditActor(actor.Address);
        actorClicked = actor.Address;
        Log.Event("actor", $"made: slot {own.Index}, object {copy->ObjectIndex}, kind {copy->ObjectKind}/{copy->SubKind}, targetable 0x{(byte)copy->TargetableStatus:X2}, {(ownLook ? $"its own (\"{actor.Name}\")" : "a clone of you")}");
        return actor;
    }

    /// <summary>A clone of you: you as you are now, kept - a look of its own (your mods' files, what you wear, your body,
    /// your sizes, as they are this moment), so what you change on yourself after doesn't change it. (Penumbra not
    /// telling what you're drawn with: a plain copy of you instead - that one does follow your look.)</summary>
    internal void SpawnActorClone() {
        if(LookOfYou() is not { } yours) {
            if(ActorSpawn(false) is { } linked) { linked.Lift = LiftOfYou(); linked.Note = "A clone of you - it follows your look (Penumbra didn't say what you're drawn with)."; }
            return;
        }
        if(ActorSpawn(true) is not { } actor) return;
        actor.Lift = LiftOfYou();
        actor.Look = new ActorLook { FromYou = true, Stage = 1, Since = clock.Elapsed.TotalSeconds, Reading = Task.FromResult(yours) };
        ActorsChanged();
    }

    /// <summary>How high you're drawn above where you stand right now (a heels plugin's offset for your shoes): a clone of
    /// you is drawn as high. Not while you're swimming or lined up for a DPS (that's moved you too).</summary>
    private unsafe float LiftOfYou() {
        if(Objects.LocalPlayer is not { } self || SelfSwim() != 0 || lineUp != null || linedUpFor != null) return 0f;
        var me = (GameObjectStruct*)self.Address;
        if(me->DrawObject == null) return 0f;
        var lift = me->DrawObject->Object.Position.Y - me->Position.Y;
        return float.IsFinite(lift) && MathF.Abs(lift) > 0.002f ? Math.Clamp(lift, -0.1f, 0.6f) : 0f;
    }

    /// <summary>A clone of you made you again, as you are now.</summary>
    private unsafe void ActorLookRenew(ActorOne actor) {
        if(actor.Look is not { FromYou: true } || Objects.LocalPlayer is not { } self || !ObjectAlive(actor.Address)) return;
        if(LookOfYou() is not { } yours) { actor.Note = "Penumbra didn't say what you're drawn with - left as it is."; return; }
        // (off, what it had taken off - its collection, its sizes - and on again from the start, as a new one's is)
        ActorLookDrop(actor);
        actor.AnimsLent = false;
        var obj = (GameObjectStruct*)actor.Address;
        obj->DisableDraw();
        actor.Drawn = false;
        ApplyLook((CharacterStruct*)actor.Address, LookOf((CharacterStruct*)self.Address));
        actor.Lift = LiftOfYou();
        actor.Look = new ActorLook { FromYou = true, Stage = 1, Since = clock.Elapsed.TotalSeconds, Reading = Task.FromResult(yours) };
        actor.Note = string.Empty;
        ActorsChanged();
    }

    /// <summary>You, as you're drawn now, as a look: each file a mod of yours puts in the game's place (and your
    /// animation mods' files, as far as they've been loaded), your mods' other changes, what you wear and your body
    /// (Glamourer's own text), your sizes (your Customize+ profile). None: Penumbra didn't say.</summary>
    private unsafe McdfLook? LookOfYou() {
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
        foreach(var (gamePath, file) in animsMine) look.Redirects.TryAdd(gamePath, file);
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

    internal void SpawnActorFromFile(string path) {
        if(string.IsNullOrWhiteSpace(path) || !File.Exists(path)) { actorSaid = "That file isn't there."; return; }
        if(ActorSpawn(true) is not { } actor) return;
        var folder = Path.Combine(Path.GetTempPath(), "GrabbySlappy", $"actor_{Environment.ProcessId}_{Guid.NewGuid():N}");
        var keep = actors.Where(a => a.Look != null).Select(a => a.Look!.Folder).Append(folder).ToArray();
        var look = new ActorLook { File = path, Folder = folder, Stage = 1, Since = clock.Elapsed.TotalSeconds };
        look.Reading = Background.Run("actor's look read", stopping => { McdfReader.SweepOld(Path.GetDirectoryName(folder)!, keep); return McdfReader.Load(path, folder, stopping); });
        actor.Look = look;
        actor.Note = "Reading the file...";
        ActorsChanged();
    }

    /// <summary>A name of its own (and your home world) on an actor of ours: who it is to Penumbra, Glamourer and
    /// Customize+. False: it couldn't be given one - or it would be yours.</summary>
    private unsafe bool NameActor(nint actor, string name) {
        if(actor == 0 || Objects.LocalPlayer is not { } self || string.Equals(self.Name.TextValue, name, StringComparison.OrdinalIgnoreCase)) return false;
        try {
            var bytes = Encoding.UTF8.GetBytes(name);
            var into = ((GameObjectStruct*)actor)->Name;
            if(bytes.Length == 0 || bytes.Length >= into.Length) return false;
            into.Clear();
            bytes.AsSpan().CopyTo(into);
            ((CharacterStruct*)actor)->HomeWorld = ((CharacterStruct*)self.Address)->HomeWorld;
            return true;
        } catch(Exception ex) { Log.Warning($"[actor] no name for it: {ex}"); return false; }
    }

    /// <summary>An actor's look from a file taken off again: its sizes gone - and, once an actor let go of before this is gone too, its
    /// collection and its files.</summary>
    private void ActorLookDrop(ActorOne actor) {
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
    private void GlamourerForget(string name) {
        if(name.Length == 0) return;
        try {
            var answer = Interface.GetIpcSubscriber<string, ushort, uint, int>("Glamourer.DeletePlayerState").InvokeFunc(name, ushort.MaxValue, 0u);
            Log.Event("actor", $"Glamourer told to forget \"{name}\": {answer}");
        } catch(Exception) {
            // (no Glamourer: nothing kept)
        }
    }

    internal void ActorRemove(nint who) {
        if(ActorOfMine(who) is not { } actor) return;
        ActorHandsDrop(actor);
        gposeHands.Remove(actor.Address);
        othersSwing.TryRemove(actor.Address, out _);
        ownObjects.LetGo(actor.Own);
        ActorLookDrop(actor);
        GlamourerForget(actor.Name);
        actors.Remove(actor);
        ActorsChanged();
    }

    /// <summary>(The plugin going or turned off, logged out) every actor gone, and what their looks took with them.</summary>
    private void ActorsRemoveAll() {
        foreach(var actor in actors.ToArray()) { ownObjects.LetGo(actor.Own); ActorLookDrop(actor); GlamourerForget(actor.Name); }
        actors.Clear();
        ActorsChanged();
    }

    /// <summary>(Every frame, UI) each actor: gone (a zone change, the game cleared it) - forgotten; its look from a file on
    /// its way; drawn once it's ready; you targeted or not; its offset gone while it's led; kept in its locked animation.</summary>
    private unsafe void UpdateActors() {
        animSelf = (Client.IsGPosing ? GposeSelfCopy()?.Address : Objects.LocalPlayer?.Address) ?? 0;   // (your animation mods, as they're loaded: remembered - Copy Anim)
        ActorLooksAgain(PluginStarts.Glamourer(), PluginStarts.Customize());
        if(actors.Count == 0) { if(animWatched.Length > 0) animWatched = Array.Empty<nint>(); return; }
        UpdateActorAnims();
        var changed = false;
        for(var i = actors.Count - 1; i >= 0; i--) {
            var a = actors[i];
            if(!a.Own.There) { ActorLookDrop(a); actors.RemoveAt(i); changed = true; continue; }
            var waits = UpdateActorLook(a);
            if(a.Failed) { actorSaid = a.Note; ownObjects.LetGo(a.Own); ActorLookDrop(a); actors.RemoveAt(i); changed = true; continue; }
            var obj = (GameObjectStruct*)a.Address;
            var chara = (CharacterStruct*)a.Address;
            if(!a.Drawn && !waits) { obj->EnableDraw(); a.Drawn = true; }
            // (yours to target - whatever the copying left it as)
            if(a.Drawn) {
                var flagsWere = (byte)obj->TargetableStatus;
                if((obj->TargetableStatus & ObjectTargetableFlags.IsTargetable) == 0) obj->TargetableStatus |= ObjectTargetableFlags.IsTargetable;
                // (...and what the game says of it after that - shown on its row while it says no)
                a.GameTargets = obj->GetIsTargetable();
                a.GameSays = $"T{flagsWere:X2} R{(int)obj->RenderFlags:X} K{(int)obj->ObjectKind}/{obj->SubKind}";
                if(LoggingOn && !a.SaidUntargetable && (!a.GameTargets || (flagsWere & (byte)ObjectTargetableFlags.IsTargetable) == 0)) {
                    a.SaidUntargetable = true;
                    Log.Event("actor", $"{AnActor(a)}: {(a.GameTargets ? "made targetable" : "the game won't target it")} ({new OurText(a.GameSays)})");
                }
            }
            // (it has you targeted, or not: its head turns to its target by itself)
            // (GPose: you there - your actor in it)
            if((Client.IsGPosing ? GposeSelfCopy() : Objects.LocalPlayer) is { } self) {
                var wanted = a.TargetsYou ? self.GameObjectId : 0xE0000000UL;
                if((ulong)chara->TargetId != wanted) chara->TargetId = wanted;
            }
            // (hand in hand, leashed, carried: where it is is yours - its own offset gone)
            var walked = led.ContainsKey(LedKey(a.Address));
            if((a.Offset != Vector3.Zero || a.Turn != 0f || a.Crouch != 0f) && ActorLed(a.Address)) { a.Offset = Vector3.Zero; a.Turn = 0f; a.Crouch = 0f; }
            // (locked into an animation: kept in it - but walked along, its walk)
            if(a.Anim != 0 && !walked) {
                // (being started over: a frame or two out of it first - then played anew, loaded by its mods as they are now)
                if(a.AnimHold > 0) {
                    if(--a.AnimHold == 0) { chara->Timeline.BaseOverride = a.Anim; chara->Timeline.TimelineSequencer.PlayTimeline(a.Anim); }
                } else {
                    if(chara->Timeline.BaseOverride != a.Anim) chara->Timeline.BaseOverride = a.Anim;
                    if(chara->Timeline.TimelineSequencer.GetSlotTimeline(0) != a.Anim) chara->Timeline.TimelineSequencer.PlayTimeline(a.Anim);
                }
            }
        }
        if(changed) ActorsChanged();
    }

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
    private unsafe void ActorCopyAnim(ActorOne actor) {
        // (GPose: the one you're in there - your own character as posed, not the one left outside)
        if((Client.IsGPosing ? GposeSelfCopy() : Objects.LocalPlayer) is not { } self || !ObjectAlive(actor.Address)) return;
        var mine = ((CharacterStruct*)self.Address)->Timeline.TimelineSequencer.GetSlotTimeline(0);
        if(mine == 0) mine = ((CharacterStruct*)self.Address)->Timeline.BaseOverride;   // (set there by a posing tool: that one)
        if(mine == 0) { actor.Note = "No animation of yours to copy."; return; }
        var chara = (CharacterStruct*)actor.Address;
        // (a look of its own: its own mods - yours for this animation lent to it first, so it's loaded as yours is)
        actor.AnimLent.Clear();
        actor.AnimAsked.Clear();
        actor.AnimRestarts = 0;
        AnimsOfNow(self.Address);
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
    private void ActorAnimsListen() {
        try {
            animListener = Interface.GetIpcSubscriber<nint, string, string, object?>("Penumbra.GameObjectResourcePathResolved");
            animListener.Subscribe(OnPathResolved);
        } catch(Exception ex) { animListener = null; Log.Warning($"[actor] loading can't be listened to: {ex}"); }
    }

    private void ActorAnimsUnlisten() {
        try { animListener?.Unsubscribe(OnPathResolved); } catch(Exception) { }
        animListener = null;
    }

    private void ActorAnimWatch() {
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
    private void ActorLendApply(ActorOne actor) {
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
    private unsafe void UpdateActorAnims() {
        if(animsAsked.IsEmpty) return;
        var mine = Objects.LocalPlayer is { } self ? $"c{DrawnRace(self.Address, out _):0000}" : string.Empty;
        HashSet<ActorOne>? more = null;
        while(animsAsked.TryDequeue(out var asked)) {
            if(ActorOfMine(asked.Actor) is not { Anim: not 0, Look: not null } actor) continue;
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
        if(!ObjectAlive(actor.Address)) return;   // (UpdateActors forgets it, a moment later)
        var chara = (CharacterStruct*)actor.Address;
        chara->Timeline.BaseOverride = 0;
        if(chara->Timeline.TimelineSequencer.GetSlotTimeline(0) == actor.Anim) chara->Timeline.TimelineSequencer.PlayTimeline(ActorIdle);
        actor.AnimHold = 3;
    }
    private const ushort ActorIdle = 3;   // (the game's plain standing)

    private unsafe void ActorFreeAnim(ActorOne actor) {
        if(actor.AnimsLent && actor.Look is { } look && look.Collection != Guid.Empty) {
            try { PenumbraFunc<string, Guid, int, int>("Penumbra.RemoveTemporaryMod.V5", ActorAnimTag, look.Collection, ActorAnimPriority); } catch(Exception) { }
        }
        actor.AnimsLent = false;
        actor.AnimLent.Clear();
        actor.AnimAsked.Clear();
        actor.Anim = 0;
        actor.AnimHold = 0;
        if(ObjectAlive(actor.Address)) ((CharacterStruct*)actor.Address)->Timeline.BaseOverride = 0;
        ActorAnimWatch();
    }

    /// <summary>(The bone update, first) each actor moved off where it stands by its offset: its whole model, round its feet.</summary>
    private unsafe void LayActors() {
        var shown = actorsShown;
        if(shown.Length == 0) return;
        foreach(var a in shown) {
            if(!a.Drawn || (a.Offset == Vector3.Zero && a.Turn == 0f && a.Lift == 0f) || !IsActor(a.Address)) continue;
            var copy = ObjectAt(a.Address);   // (ours by the list, but the game may have taken it since: another zone, the plugin off a while)
            if(copy == null) continue;
            var draw = copy->DrawObject;
            if(draw == null) continue;
            var pose = Pose(a.Address, out var skeleton);
            if(pose == null || skeleton == null) continue;
            var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, copy->Rotation);
            var turn = Quaternion.Normalize(yaw * Quaternion.CreateFromAxisAngle(Vector3.UnitY, a.Turn * MathF.PI / 180f));
            var at = (Vector3)copy->Position + Vector3.Transform(a.Offset / 100f, yaw) + new Vector3(0f, a.Lift, 0f);
            if(!float.IsFinite(at.X + at.Y + at.Z) || !float.IsFinite(turn.W)) continue;
            draw->Object.Position = at;
            draw->Object.Rotation = turn;
            skeleton->Transform.Position = at;
            skeleton->Transform.Rotation = turn;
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
    private unsafe bool UpdateActorLook(ActorOne actor) {
        if(actor.Look is not { } look) return false;
        var now = clock.Elapsed.TotalSeconds;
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
            ActorsChanged();   // (its description: its name in the lists)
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
                    if(actor.Anim != 0) { ActorLendApply(actor); ActorAnimWatch(); }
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
            Log.Event("actor", $"look on: object {index}, named \"{Who(actor.Address)}\"");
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
    private void ActorModsAgain() {
        foreach(var actor in actors) {
            if(actor.Name.Length == 0 || actor.Look is not { Stage: > 1 } look) continue;
            // (made in the new one already, in the moment before it said so: not left in it)
            DropLeashCollection(look.Collection);
            look.Collection = Guid.Empty;
            look.OthersCollection = false;
            look.Stage = 1;
            look.Checks = 0;
            Log.Information($"[actor] Penumbra started again - {AnActor(actor)} is given its look again");
        }
    }

    /// <summary>(Glamourer or Customize+ started again: they keep what we gave them only while they run) what an actor wears and its body put on
    /// once more, and its sizes if those are gone.</summary>
    private void ActorLooksAgain(bool worn, bool sizes) {
        if(!worn && !sizes) return;
        foreach(var actor in actors) {
            if(actor.Name.Length == 0 || actor.Look is not { } look) continue;
            if(sizes) look.Sizes = Guid.Empty;
            if(look.Stage != 3) continue;   // (on its way: they come yet)
            look.Stage = 2;
            if(look.Checks > 1) look.Checks = 1;   // (looked at again once: Penumbra's as it was, a collection somebody gave it since is left on it)
            look.Since = clock.Elapsed.TotalSeconds;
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
        look.Since = clock.Elapsed.TotalSeconds;
    }

    // ---------------------------------------------------------------- the drawer (the DPS window's pink tab)

    private const float ActorTabDown = 44f;   // (under the align nudge's own tab)
    private bool actorOffsetOpen, actorSceneOpen;
    private nint sceneGiver, sceneReceiver;
    private int sceneSpot;
    private static readonly int[] SceneSpots = { 0, 2, 1, DpsTits, DpsLeftHand, DpsRightHand };

    /// <summary>(The DPS window) a second tab under the align nudge's - pink, a white person: the actors' drawer.</summary>
    internal unsafe void DrawActorDrawer(Vector2 windowAt, Vector2 windowSize) {
        actorFiles.Draw();
        var posing = Client.IsGPosing;   // (GPose: the same panel - its DPS Scene is who gives and receives there, among every actor)
        var scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.1f);
        actorDrawerShown = Math.Clamp(actorDrawerShown + (actorDrawerOpen ? dt : -dt) / 0.18f, 0f, 1f);
        var t = actorDrawerShown * actorDrawerShown * (3f - 2f * actorDrawerShown);
        var pad = 8f * scale;
        var row = ImGui.GetFrameHeight();
        var gap = style.ItemSpacing.Y;
        var sliderWidth = 120f * scale;
        var panel = pad + 310f * scale + pad;
        var me = Objects.LocalPlayer?.Address ?? 0;
        var picked = ActorPicked();
        var said = picked?.Note is { Length: > 0 } note ? note : actorSaid;
        // (as tall as what's in it: the title, the spawn row, each actor, what's said, the buttons, the two dropdowns)
        var rows = 2 + actors.Count + (said.Length > 0 ? 2 : 0) + (picked != null ? 2 + (picked is { Look.FromYou: true } ? 1 : 0) + (actorOffsetOpen ? 5 : 0) : 0) +
            (picked != null && !Client.IsGPosing ? 1 + (actorSceneOpen ? 5 + dpsPose.Count : 0) : 0);
        var height = pad + row * rows + gap * (rows - 1) + pad;
        var tab = 16f * scale;
        var tabHeight = 40f * scale;
        var width = tab + panel * t;
        // (under the align nudge's tab - under its whole panel while that's out)
        var alignOut = alignDrawerShown > 0.01f ? pad + row * 5 + gap * 4 + pad + 4f * scale : 0f;
        var top = windowAt.Y + ImGui.GetFontSize() + style.FramePadding.Y * 2 + 4f * scale + MathF.Max(ActorTabDown * scale, alignOut);
        var view = ImGui.GetMainViewport();
        var right = windowAt.X - (tab + panel) < view.Pos.X;
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollWithMouse;
        // (the panel: its own window, beside the tab's strip - only while it's out)
        var panelOn = t > 0.01f;
        var shown = false;
        if(panelOn) {
            ImGui.SetNextWindowPos(new Vector2(right ? windowAt.X + windowSize.X + tab : windowAt.X - width, top), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(MathF.Max(panel * t, 1f), MathF.Max(height, tabHeight)), ImGuiCond.Always);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
            ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0, 0, 0, 0));
            shown = ImGui.Begin("##dpsactordrawer", flags);
            ImGui.PopStyleColor();
            ImGui.PopStyleVar(3);
        }
        ImDrawListPtr draw = default;
        var at = Vector2.Zero;
        if(shown) { draw = ImGui.GetWindowDrawList(); at = ImGui.GetWindowPos(); }
        var rounding = style.WindowRounding;
        var outerCorners = right ? ImDrawFlags.RoundCornersRight : ImDrawFlags.RoundCornersLeft;
        var pink = new Vector4(0.86f, 0.36f, 0.63f, 1f);
        // (as the DPS window itself: rounded, the tiles' colours)
        if(shown) SettingsWindow.DpsComboStyle(true);
        try {
        if(shown) {
            var panelAt = at;
            var panelEnd = panelAt + new Vector2(panel * t, MathF.Max(height, tabHeight));
            draw.AddRectFilled(panelAt, panelEnd, ImGui.GetColorU32(ImGuiCol.WindowBg), rounding, outerCorners);
            if(style.WindowBorderSize > 0) draw.AddRect(panelAt, panelEnd, ImGui.GetColorU32(ImGuiCol.Border), rounding, outerCorners, style.WindowBorderSize);
            var x = pad - panel * (1f - t);
            var inner = panel - pad * 2;
            ImGui.SetCursorPos(new Vector2(x, pad));
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.85f, 1f), "Actors");
            if(ActorControlOn) { ImGui.SameLine(); ImGui.TextColored(new Vector4(1f, 0.25f, 0.25f, 1f), "CONTROLLING ACTOR!"); }
            if(ImGui.IsItemHovered()) PluginTip.Text("Characters beside you, on your screen only.\nGrab one, hold its hand, leash or carry it - it walks along with you.");
            // (Spawn actor: not made yet - what it's to be picked first)
            ImGui.SetCursorPosX(x);
            ImGui.BeginDisabled(actors.Count >= ActorsMost);
            if(ImGui.Button("Spawn actor##actor", new Vector2(inner, 0))) ImGui.OpenPopup("##actorpick");
            ImGui.EndDisabled();
            if(PluginTip.BeginPopup("##actorpick")) {
                if(ImGui.Selectable("A clone of you")) SpawnActorClone();
                if(ImGui.Selectable("From an MCDF file..."))
                    actorFiles.OpenFileDialog("Pick an MCDF file", "MCDF{.mcdf}", (ok, path) => { if(ok && !string.IsNullOrEmpty(path)) SpawnActorFromFile(path); });
                PluginTip.EndPopup();
            }
            // (each one: clicked - targeted; the x: gone)
            nint gone = 0;
            var closeWidth = ImGui.CalcTextSize("x").X + style.FramePadding.X * 2;
            // (GPose: every actor there - the one clicked is your GPose target: the one you pose as, whose grabs and
            // kisses the mouse's are, whose settings show - as the GPose window's own list was)
            if(posing) {
                var posedAs = Targets.GPoseTarget?.Address ?? 0;
                var yourself = GposeSelfCopy();
                foreach(var (address, name) in DpsPoseActors()) {
                    var ours = ActorOfMine(address);
                    if(ours == null) continue;   // (your own actors only - anyone else there is still in the giver / receiver lists)
                    ImGui.SetCursorPosX(x);
                    var chosen = address == posedAs;
                    if(chosen) ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.6f, 0.85f, 1f));
                    if(ImGui.Selectable($"{name}##actorrowg{address}", chosen, ImGuiSelectableFlags.None, new Vector2(inner - closeWidth - style.ItemSpacing.X, row))) {
                        // (clicked again: yourself again)
                        if(chosen) { try { if(yourself != null) Targets.GPoseTarget = yourself; } catch(Exception) { } }
                        else {
                            try { foreach(var obj in Objects) if(obj.Address == address) { Targets.GPoseTarget = obj; break; } } catch(Exception) { }
                            actorClicked = address;
                        }
                    }
                    if(chosen) ImGui.PopStyleColor();
                    if(ImGui.IsItemHovered()) PluginTip.Show(null, chosen ? "Use this actor for poses, grabs, kisses and settings." : null, (chosen ? "Return to yourself" : "Pose as this actor", "LMB"));
                    if(ours != null) {
                        ImGui.SameLine(x + inner - closeWidth);
                        if(ImGui.Button($"x##actorgoneg{address}")) gone = address;
                    }
                }
            } else
            foreach(var a in actors.ToArray()) {
                ImGui.SetCursorPosX(x);
                var isPicked = picked == a;
                if(isPicked) ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.6f, 0.85f, 1f));
                var label = a.Look is { Stage: 1, FromYou: false } ? $"{a.Label} (reading...)" : a.Label;
                if(ImGui.Selectable($"{label}##actorrow{a.Address}", isPicked, ImGuiSelectableFlags.None, new Vector2(inner - closeWidth - style.ItemSpacing.X, row)))
                {
                    if(isPicked) {
                        // (clicked again: let go of - the DPS settings yours again)
                        actorClicked = 0;
                        if(gposeEditing == a.Address) GposeEditActor(0);
                    } else {
                        actorClicked = a.Address;
                        GposeEditActor(a.Address);   // (...and the DPS settings its own)
                        try { foreach(var obj in Objects) if(obj.Address == a.Address) { Targets.Target = obj; break; } } catch(Exception) { }
                        // (not taken that way: put there as it is)
                        try { ActorTargetStraight(a.Address); } catch(Exception) { }
                    }
                }
                if(isPicked) ImGui.PopStyleColor();
                if(ImGui.IsItemHovered()) PluginTip.Show(null, isPicked ? null : a.GameTargets || !a.Drawn ? "Settings appear below."
                    : $"Settings appear below. The game won't target this actor ({a.GameSays}).", (isPicked ? "Release actor" : a.GameTargets || !a.Drawn ? "Select and target" : "Select actor", "LMB"));
                ImGui.SameLine(x + inner - closeWidth);
                if(ImGui.Button($"x##actorgone{a.Address}")) gone = a.Address;
            }
            if(gone != 0) ActorRemove(gone);
            if(said.Length > 0) {
                ImGui.SetCursorPosX(x);
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + inner);
                ImGui.TextDisabled(Clip(said, inner));
                ImGui.PopTextWrapPos();
            }
            var hasPicked = picked != null && actors.Contains(picked);
            if(hasPicked) {
              {
                // (the one targeted: your animation, as you are now - kept till it's let go; you targeted - its head on you)
                ImGui.SetCursorPosX(x);
                ImGui.BeginDisabled(picked == null);
                var copying = picked is { Anim: not 0 };
                if(ImGui.Button(copying ? "Free Anim##actor" : "Set Anim##actor") && picked != null) { if(copying) ActorFreeAnim(picked); else ActorCopyAnim(picked); }
                if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
                    if(picked == null) PluginTip.Text("Select an actor above first.");
                    else PluginTip.Action(copying ? "Restore original animation" : "Keep actor in your current animation");
                }
                ImGui.SameLine();
                var looking = picked is { TargetsYou: true };
                if(ImGui.Button(looking ? "Untarget you##actor" : "Target you##actor") && picked != null) picked.TargetsYou = !looking;
                if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
                    if(picked == null) PluginTip.Text("Select an actor above first.");
                    else PluginTip.Action(looking ? "Stop tracking you" : "Follow you with head and eyes");
                }
                // (the mouse's grabs, slaps and kisses: this actor's, while it's picked - off unless ticked)
                if(picked != null && !posing) {   // (GPose: the one clicked above is the one controlled - nothing to tick)
                    ImGui.SameLine();
                    var theirHands = picked.HandsOn;
                    if(UiToggle("Actor Controls##actor", ref theirHands)) {
                        picked.HandsOn = theirHands;
                        if(!theirHands && !handLock) ActorHandsDrop(picked);
                    }
                    if(ImGui.IsItemHovered()) PluginTip.Text("Grabs, slaps and kisses with the mouse are this actor's, not yours, while it's picked - and the\nclimax heart is its own: Cum, Aimed cum, Clean up, Push out.\nYour own hands stay as they are. On your screen only - your pairs never see it.");
                }
                ImGui.EndDisabled();
                // (a clone of you stays as you were when it was made - made you again, as you are now, only when asked)
                if(picked is { Look.FromYou: true }) {
                    ImGui.SetCursorPosX(x);
                    ImGui.BeginDisabled(picked.Look.Stage != 3);
                    if(ImGui.Button("Update Look##actor")) ActorLookRenew(picked);
                    ImGui.EndDisabled();
                    if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("Your look as it is now put on this clone.\nOtherwise it stays as you were when it was made.");
                }
                // (moved a little from where it stands - not while it's led: that puts it back)
                ImGui.SetCursorPosX(x);
                ImGui.SetNextItemOpen(actorOffsetOpen);
                actorOffsetOpen = ImGui.TreeNodeEx("Actor Offset##actoroffset", ImGuiTreeNodeFlags.NoTreePushOnOpen);
                if(ImGui.IsItemHovered()) PluginTip.Text("Moves and crouches the one picked where it stands.\nHeld by the hand, leashed or carried, it goes back to none.");
                if(actorOffsetOpen) {
                    var ledNow = picked == null || ActorLed(picked.Address);
                    ImGui.BeginDisabled(ledNow);
                    var by = picked?.Offset ?? Vector3.Zero;
                    var turn = picked?.Turn ?? 0f;
                    void Row(string label, string id, ref float value, float speed, string format) {
                        ImGui.SetCursorPosX(x);
                        ImGui.SetNextItemWidth(sliderWidth);
                        ImGui.DragFloat($"{label}##{id}", ref value, speed, 0f, 0f, format);
                        if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) value = 0f;
                    }
                    Row("Down / up", "actory", ref by.Y, 0.1f, "%.1f cm");
                    Row("Back / forward", "actorz", ref by.Z, 0.1f, "%.1f cm");
                    Row("Left / right", "actorx", ref by.X, 0.1f, "%.1f cm");
                    Row("Turn", "actorturn", ref turn, 0.2f, "%.1f deg");
                    // (how far down - as the crouch key and wheel take you: knees bent, on the knees, sat back on the heels)
                    var down = (picked != null ? ActorCrouchNow(picked) : 0f) / CrouchMost * 100f;
                    ImGui.SetCursorPosX(x);
                    ImGui.SetNextItemWidth(sliderWidth);
                    // (only when moved here: risen on the knees - the wheel's - is past the slider's end, and stays as it is)
                    var crouchMoved = ImGui.SliderFloat("Crouch##actorcrouch", ref down, 0f, 100f, "%.0f%%");
                    if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { down = 0f; crouchMoved = true; }
                    if(ImGui.IsItemHovered()) PluginTip.Action("Return to standing", "RMB");
                    if(crouchMoved && !ledNow && picked != null) ActorCrouchPut(picked, Math.Clamp(down, 0f, 100f) / 100f * CrouchMost);
                    if(!ledNow && picked != null) {
                        picked.Offset = Vector3.Clamp(by, new Vector3(-300f), new Vector3(300f));
                        picked.Turn = WrapDegrees(turn);
                    }
                    ImGui.EndDisabled();
                }
              }
              // (GPose: who gives and receives is in the DPS window itself there)
              if(!posing) {
                // (who's in whom: picked by hand - you and every actor - as GPose's list)
                ImGui.SetCursorPosX(x);
                ImGui.SetNextItemOpen(actorSceneOpen);
                actorSceneOpen = ImGui.TreeNodeEx("DPS Scene##actorscene", ImGuiTreeNodeFlags.NoTreePushOnOpen);
                if(ImGui.IsItemHovered()) PluginTip.Text("Who gives, who receives, and where - between you and your actors.");
                if(actorSceneOpen) {
                    var cast = new List<(nint Address, string Name)>();
                    // (GPose: every actor there - you among them, by name)
                    if(posing) { cast.AddRange(DpsPoseActors()); me = GposeSelfCopy()?.Address ?? 0; }
                    else {
                        if(me != 0) cast.Add((me, "You"));
                        foreach(var a in actors) cast.Add((a.Address, a.Label));
                    }
                    string CastName(nint who) { foreach(var (address, name) in cast) if(address == who) return name; return "..."; }
                    string ShownName(nint who) => CastName(who) is var known && known != "..." ? known : GposeActorName(who);   // (someone with no actor there - a pair brought in: by name)
                    if(CastName(sceneGiver) == "...") sceneGiver = me;
                    if(CastName(sceneReceiver) == "...") sceneReceiver = cast.FirstOrDefault(c => c.Address != sceneGiver).Address;
                    void Pick(string label, ref nint who) {
                        ImGui.SetCursorPosX(x);
                        ImGui.SetNextItemWidth(inner - ImGui.CalcTextSize("Receiver").X - style.ItemInnerSpacing.X);
                        if(!ImGui.BeginCombo(label, CastName(who))) return;
                        foreach(var (address, name) in cast) if(ImGui.Selectable($"{name}##{label}{address}", address == who)) who = address;
                        ImGui.EndCombo();
                    }
                    Pick("Giver##actorscene", ref sceneGiver);
                    Pick("Receiver##actorscene", ref sceneReceiver);
                    ImGui.SetCursorPosX(x);
                    ImGui.SetNextItemWidth(inner - ImGui.CalcTextSize("Receiver").X - style.ItemInnerSpacing.X);
                    if(ImGui.BeginCombo("Spot##actorscene", DpsNames[Math.Clamp(sceneSpot, 0, DpsNames.Length - 1)])) {
                        foreach(var i in SceneSpots) if(ImGui.Selectable(DpsNames[i], i == sceneSpot)) sceneSpot = i;
                        ImGui.EndCombo();
                    }
                    ImGui.SetCursorPosX(x);
                    var ok = sceneGiver != 0 && sceneReceiver != 0 && (sceneGiver != sceneReceiver || DpsHand(sceneSpot));
                    ImGui.BeginDisabled(!ok);
                    if(ImGui.Button("Add##actorscene", new Vector2(70 * scale, 0))) { if(!config.DpsOn) { config.DpsOn = true; Save(); } DpsPoseAdd(sceneGiver, sceneReceiver, sceneSpot); }
                    ImGui.EndDisabled();
                    if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("The giver's goes into the receiver's spot.\nA hand: the receiver's hand on the giver's.");
                    ImGui.SameLine();
                    if(ImGui.Button("Clear all##actorscene")) dpsPose.Clear();
                    // (added with it on: the giver's put there - turned as the receiver faces, its shaft's bone on the spot's)
                    ImGui.SetCursorPosX(x);
                    var auto = config.AutoAlign;
                    if(UiToggle("Auto align##actorscene", ref auto)) { config.AutoAlign = auto; Save(); }
                    if(ImGui.IsItemHovered()) PluginTip.Text("A pussy or a butthole added: the giver is moved and turned onto it (it can't be - it's you, out of GPose: the receiver).\nThe align nudge moves it from there, in GPose.");
                    var remove = -1;
                    for(var i = 0; i < dpsPose.Count; i++) {
                        var (giver, receiver, spot) = dpsPose[i];
                        ImGui.SetCursorPosX(x);
                        if(ImGui.SmallButton($"x##actorscenex{i}")) remove = i;
                        ImGui.SameLine();
                        ImGui.TextUnformatted(Clip($"{ShownName(giver)} > {ShownName(receiver)}: {DpsNames[Math.Clamp(spot, 0, DpsNames.Length - 1)]}", (inner - 30 * scale) / 2f));
                    }
                    if(remove >= 0 && remove < dpsPose.Count) dpsPose.RemoveAt(remove);
                }
            }
        }
            }
        } finally { if(shown) SettingsWindow.DpsComboStyle(false); }
        if(panelOn) ImGui.End();
        actorPanelBottom = shown ? top + MathF.Max(height, tabHeight) : 0f;
        // the tab: pink, a white person - a window of its own, always where it is (the panel goes down under the align
        // nudge's while that's out; the tab doesn't)
        var tabSize = new Vector2(tab, tabHeight);
        var tabTop = windowAt.Y + ImGui.GetFontSize() + style.FramePadding.Y * 2 + 4f * scale + ActorTabDown * scale;
        ImGui.SetNextWindowPos(new Vector2(right ? windowAt.X + windowSize.X : windowAt.X - tab, tabTop), ImGuiCond.Always);
        ImGui.SetNextWindowSize(tabSize, ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0, 0, 0, 0));
        var tabShown = ImGui.Begin("##dpsactortab", flags);
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(3);
        if(!tabShown) { ImGui.End(); return; }
        draw = ImGui.GetWindowDrawList();
        var tabAt = ImGui.GetWindowPos();
        ImGui.SetCursorScreenPos(tabAt);
        if(ImGui.InvisibleButton("##actordrawertab", tabSize)) actorDrawerOpen = !actorDrawerOpen;
        var hovered = ImGui.IsItemHovered();
        draw.AddRectFilled(tabAt, tabAt + tabSize, ImGui.GetColorU32(hovered ? new Vector4(0.95f, 0.45f, 0.72f, 1f) : pink), rounding, outerCorners);
        SettingsWindow.IconText(draw, tabAt + tabSize / 2, Dalamud.Interface.FontAwesomeIcon.User, Vector4.One, 0.75f);   // (a person: the actors)
        if(hovered) PluginTip.Text(actorDrawerOpen ? "Put the actors' panel away" : "Actors: clones of you, or looks from MCDF files, beside you");
        ImGui.End();
    }

    internal static string Clip(string text, float width) {
        if(ImGui.CalcTextSize(text).X <= width * 2f) return text;
        while(text.Length > 8 && ImGui.CalcTextSize(text + "...").X > width * 2f) text = text[..^4];
        return text + "...";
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
