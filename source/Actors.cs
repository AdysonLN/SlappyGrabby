using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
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
    private readonly List<ActorOne> actors = new();                       // (the UI's)
    private readonly ActorAnimations actorAnimations;
    private readonly ActorLooks actorLooks;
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
        actorAnimations.ActorAnimWatch();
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
                actorLooks.GlamourerForget(name);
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
        if(actorLooks.LookOfYou() is not { } yours) {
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

    internal void ActorRemove(nint who) {
        if(ActorOfMine(who) is not { } actor) return;
        ActorHandsDrop(actor);
        gposeHands.Remove(actor.Address);
        othersSwing.TryRemove(actor.Address, out _);
        ownObjects.LetGo(actor.Own);
        actorLooks.ActorLookDrop(actor);
        actorLooks.GlamourerForget(actor.Name);
        actors.Remove(actor);
        ActorsChanged();
    }

    /// <summary>(The plugin going or turned off, logged out) every actor gone, and what their looks took with them.</summary>
    private void ActorsRemoveAll() {
        foreach(var actor in actors.ToArray()) { ownObjects.LetGo(actor.Own); actorLooks.ActorLookDrop(actor); actorLooks.GlamourerForget(actor.Name); }
        actors.Clear();
        ActorsChanged();
    }

    /// <summary>You - in GPose the one you're in there: your own character as posed, not the one left outside.</summary>
    private nint YouNow() => (Client.IsGPosing ? GposeSelfCopy()?.Address : Objects.LocalPlayer?.Address) ?? 0;

    /// <summary>(Every frame, UI) each actor: gone (a zone change, the game cleared it) - forgotten; its look from a file on
    /// its way; drawn once it's ready; you targeted or not; its offset gone while it's led; kept in its locked animation.</summary>
    private unsafe void UpdateActors() {
        actorAnimations.You(YouNow());   // (your animation mods, as they're loaded: remembered - Copy Anim)
        actorLooks.ActorLooksAgain(PluginStarts.Glamourer(), PluginStarts.Customize());
        if(actors.Count == 0) { actorAnimations.NobodyOut(); return; }
        actorAnimations.UpdateActorAnims();
        var changed = false;
        for(var i = actors.Count - 1; i >= 0; i--) {
            var a = actors[i];
            if(!a.Own.There) { actorLooks.ActorLookDrop(a); actors.RemoveAt(i); changed = true; continue; }
            var waits = actorLooks.UpdateActorLook(a);
            if(a.Failed) { actorSaid = a.Note; ownObjects.LetGo(a.Own); actorLooks.ActorLookDrop(a); actors.RemoveAt(i); changed = true; continue; }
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
                if(ImGui.Button(copying ? "Free Anim##actor" : "Set Anim##actor") && picked != null) { if(copying) actorAnimations.ActorFreeAnim(picked); else actorAnimations.ActorCopyAnim(picked, YouNow()); }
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
                    if(ImGui.Button("Update Look##actor")) actorLooks.ActorLookRenew(picked, LiftOfYou());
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
