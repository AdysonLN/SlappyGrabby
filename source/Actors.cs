using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

internal sealed partial class Holds {
    /// <summary>What's kept for it already (a hand DPS's, begun before the mouse took hold of anything with it) is in its own hands from now on:
    /// the mouse's first grab put its own in place of those, and that hand was lost.</summary>
    internal void ActorHandsTogether(nint who, HandSlots slots) {
        if(!gposeHands.TryGetValue(who, out var kept) || kept == slots) return;
        for(var s = 0; s < 2; s++) if(slots[s] == null) slots.Take(s, kept[s]);
        gposeHands[who] = slots;
    }

    internal void KeepActorHands(nint who, HandSlots slots) {
        // (its hands: kept with the other kept grabs - seen by everything that looks at whose hand is where, and posed)
        if(slots[0] != null || slots[1] != null) gposeHands[who] = slots;
    }

    internal void DropActorHands(HandSlots slots) {
        for(var s = 0; s < 2; s++) if(slots[s] is { Releasing: false } hold && !DpsHolds(hold)) hold.LetGo(HandRelease.ActorChanged);
    }
}

/// <summary>State, offsets, look, and hands for one client-side spawned actor in the Actors panel.</summary>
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
    public float Crouch;                  // (down as the crouch key has you: 0 standing - Crouching.Most)
    // (Actor Hands: the mouse's grabs, slaps and kisses are this one's - its own hands, its own kiss; none of it is
    // yours, none of it is sent)
    public bool HandsOn;
    public readonly HandSlots Hands = new();
    internal Lips Lips { get; } = new();
    public float Lift;                    // (a clone of you: drawn this much above where it stands - as your heels had you when it was made, m)
    public int AnimHold;                  // (frames left out of it: started over once they're up)
    public int AnimRestarts;
    public readonly Dictionary<string, string> AnimLent = new(StringComparer.OrdinalIgnoreCase);   // (your animation mods' files lent to its collection: game path - file)
    public readonly HashSet<string> AnimAsked = new(StringComparer.OrdinalIgnoreCase);             // (what it asked for that was looked up already)
    public bool TargetsYou;
    public ActorLook? Look;
}

// Actors of your own (the DPS window's pink tab): characters beside you, on your screen only - each a clone of you, or a
// look somebody saved to an MCDF file (its mods through a Penumbra collection of its own, its outfit and body through
// Glamourer, its sizes through Customize+). Several at once. Each is one of our own client characters, as the test copy
// is - so everything that takes a copy takes them: grabbed, held by the hand, leashed, carried - walked along with you
// then, and left where you let go - and a DPS: with you (Give / Receive on one targeted), or between any of you (the
// panel's Scene: who gives, who receives, where - as GPose's list). Each can have DPS settings and holes of its own
// (picked above the presets), be put into your animation (Set Anim), have you targeted (its head follows you), and be
// moved a little from where it stands, crouched (Actor Offset - gone again once it's led anywhere).
internal sealed class Actors(List<ActorOne> actorList, Scene scene, ActorSettings actorSettings, TestCopy copyForTests, OwnObjects ownObjects,
    Companions companions, Holds holds, Leading leading, Leashes leashes, Carrying carrying, LedAnimation ledAnimation, LineUps lineUps,
    ActorAnimations actorAnimations, ActorLooks actorLooks, ActorPresets presets, ActorNameCollections nameCollections, Action sparringStillThere, Func<Grabbing> grabbing, Func<nint> puppet,
    Action<Acting, Lips> updateInteraction) {
    private const int ActorsMost = 6;
    // (each with a look of its own needs a name of its own: who it is to Penumbra, Glamourer and Customize+)
    private static readonly string[] ActorNames = { "Slappy Actor", "Slappy Doll", "Slappy Muse", "Slappy Mate", "Slappy Friend", "Slappy Guest" };
    private readonly List<ActorOne> actors = actorList;                  // (the UI's)
    private volatile ActorOne[] actorsShown = Array.Empty<ActorOne>();    // (...and for the bone update: their offsets)
    private string actorSaid = string.Empty;   // (the last thing to say about spawning one, when there's none to say it on)

    internal IReadOnlyList<ActorOne> All => actors;
    internal ActorOne[] Shown => actorsShown;
    internal bool Full => actors.Count >= ActorsMost;
    internal string Said => actorSaid;
    internal bool Is(nint who) => scene.IsActor(who);
    /// <summary>Another plugin's, that take part as yours do.</summary>
    internal GuestActors Guests { get; } = new(scene, sparringStillThere);

    /// <summary>One of our own client characters standing in for a person: an actor - or the test copy.</summary>
    internal bool IsLocal(nint who) => who != 0 && (copyForTests.Is(who) || Is(who));

    /// <summary>Actors about (or GPose): each can have DPS settings of its own - picked above the presets, kept only while
    /// it's there (save them as a preset) - and who's in whom is picked by hand (the Scene), as GPose's actors are.</summary>
    internal bool InScene => actorSettings.SceneMode;

    internal ActorOne? OfMine(nint who) { foreach(var a in actors) if(a.Address == who) return a; return null; }

    // (Actor Hands - for the bone update: whose, and the game's object for it)
    private volatile nint actorHandsShown;
    private volatile Dalamud.Game.ClientState.Objects.Types.IGameObject? actorHandsObject;
    private ActorOne? actorHandsLast;   // (whose they were last frame: no longer - let go of, unless the hand lock's on)

    internal nint HandsShown => actorHandsShown;
    internal Dalamud.Game.ClientState.Objects.Types.IGameObject? HandsObject => actorHandsObject;

    /// <summary>The actor whose hands the mouse has now: the one picked, Actor Hands ticked - not in GPose (there, your
    /// GPose target's are).</summary>
    internal ActorOne? Controlled => !Client.IsGPosing && Picked() is { HandsOn: true, Drawn: true } a ? a : null;

    /// <summary>(Every frame, UI) the mouse's grabs, slaps and kisses worked out - for you, or, Actor Hands on, for the
    /// actor picked: "you" and "your hands" are the actor and its own for just that long (on this thread), and what the
    /// mouse was doing - the grab held, the kiss - is kept apart for each. Yours stay as they are meanwhile, and are all
    /// your pairs are ever sent.</summary>
    internal void UpdateInteractionAs(bool handLock, Lips mine) {
        var a = Controlled;
        Dalamud.Game.ClientState.Objects.Types.IGameObject? obj = null;
        if(a != null) foreach(var o in Objects) if(o.Address == a.Address && o is Dalamud.Game.ClientState.Objects.Types.ICharacter) { obj = o; break; }
        if(obj == null) a = null;
        if(actorHandsLast != null && actorHandsLast != a) {
            grabbing().ForgetActorPress();   // (the hand lock keeps its hands, not the mouse on it)
            if(!handLock) ActorHandsDrop(actorHandsLast);
            actorHandsLast = null;
        }
        if(a == null || obj == null) {
            if(actorHandsShown != 0) { actorHandsShown = 0; actorHandsObject = null; }
            updateInteraction(new(holds.Own), mine);
            return;
        }
        actorHandsObject = obj;
        actorHandsShown = a.Address;
        actorHandsLast = a;
        grabbing().SwapPress();
        holds.ActorHandsTogether(a.Address, a.Hands);
        try { updateInteraction(new(a.Hands, obj), a.Lips); }
        finally {
            grabbing().SwapPress();
            holds.KeepActorHands(a.Address, a.Hands);
        }
    }

    /// <summary>An actor's own hands and kiss let go of (Actor Hands unticked with the hand lock off, the actor gone). Not a hand DPS's: it ends by itself.</summary>
    private void ActorHandsDrop(ActorOne a) {
        holds.DropActorHands(a.Hands);
        if(a == actorHandsLast) grabbing().ForgetActorPress();
        a.Lips.End(releaseMouse: true);
    }

    /// <summary>What an actor of yours is called in the lists - not one of yours: none.</summary>
    internal string? LabelOf(nint who) { foreach(var a in actorsShown) if(a.Address == who) return a.Label.Length > 0 ? a.Label : null; return null; }

    /// <summary>The actor picked in the panel (its row clicked - clicked again: none; a new one: picked as it's made).</summary>
    internal ActorOne? Picked() => OfMine(Client.IsGPosing ? Targets.GPoseTarget?.Address ?? 0 : actorClicked);   // (GPose: the one you pose as there)

    /// <summary>An actor's controlled now - Actor Controls out of GPose; in GPose, someone other than yourself posed as.</summary>
    internal bool ControlOn => Client.IsGPosing ? puppet() != 0 && puppet() != (actorSettings.GposeSelfCopy()?.Address ?? 0) : Controlled != null;
    private nint actorClicked;   // (the row last clicked in the panel: the one picked, whether or not the game took it as your target)

    internal void Click(nint who, bool picked) {
        if(picked) {
            // (clicked again: let go of - the DPS settings yours again)
            actorClicked = 0;
            actorSettings.StopEditing(who);
            return;
        }
        actorClicked = who;
        actorSettings.Edit(who);   // (...and the DPS settings its own)
        try { foreach(var obj in Objects) if(obj.Address == who) { Targets.Target = obj; break; } } catch(Exception) { }
        // (not taken that way: put there as it is)
        try { ActorTargetStraight(who); } catch(Exception) { }
    }

    internal void ClickInGpose(nint who, bool picked) {
        if(picked) {
            // (clicked again: yourself again)
            var yourself = actorSettings.GposeSelfCopy();
            try { if(yourself != null) Targets.GPoseTarget = yourself; } catch(Exception) { }
            return;
        }
        try { foreach(var obj in Objects) if(obj.Address == who) { Targets.GPoseTarget = obj; break; } } catch(Exception) { }
        actorClicked = who;
    }

    /// <summary>An actor made your target where the usual way didn't take it.</summary>
    private unsafe void ActorTargetStraight(nint actor) {
        var system = FFXIVClientStructs.FFXIV.Client.Game.Control.TargetSystem.Instance();
        if(system == null || !ObjectAlive(actor) || (nint)system->Target == actor) return;
        system->Target = (GameObjectStruct*)actor;
    }

    internal void SetAnimation(ActorOne actor, bool copy) {
        if(copy) actorAnimations.Copy(actor, YouNow()); else actorAnimations.Free(actor);
    }

    internal void TargetYou(ActorOne actor, bool on) => actor.TargetsYou = on;

    internal void SetControls(ActorOne actor, bool on, bool handLock) {
        actor.HandsOn = on;
        if(!on && !handLock) ActorHandsDrop(actor);
    }

    internal void RenewLook(ActorOne actor) => actorLooks.Renew(actor, LiftOfYou());

    internal void SetOffset(ActorOne actor, Vector3 by, float turn) {
        actor.Offset = Vector3.Clamp(by, new Vector3(-300f), new Vector3(300f));
        actor.Turn = WrapDegrees(turn);
    }

    internal static void ClearOffset(ActorOne actor) { actor.Offset = Vector3.Zero; actor.Turn = 0f; }

    internal void ActorsChanged() {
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
        scene.PublishActors(actors.Select(a => a.Address).ToArray());
        actorsShown = actors.ToArray();
        sparringStillThere();
        actorAnimations.Watch();
    }

    /// <summary>The actor's busy with you - hand in hand, on your leash, carried, or being walked along: where it is is
    /// yours then, not its offset's.</summary>
    internal bool Led(nint who) {
        if(who == 0) return false;
        if(leading.IHoldHandOf(who) || leashes.MyLeashOn(who) || leading.Leads(who)) return true;
        return carrying.CarryTarget(who);
    }

    /// <summary>A new actor: one of our own client characters, made from you - a clone of you (yours to the other plugins:
    /// your mods, your outfit, your sizes) or, for a look of its own, nobody's: named, and no longer a copy of anyone.</summary>
    private unsafe ActorOne? ActorSpawn(bool ownLook, string? called = null) {
        if(Objects.LocalPlayer is not { } self) { actorSaid = "No character loaded."; return null; }
        if(actors.Count >= ActorsMost) { actorSaid = $"Maximum of {ActorsMost} actors reached."; return null; }
        if(ownObjects.Make(out var made, out var crowded) is not { } own) { actorSaid = crowded ?? "No free slot for an actor."; return null; }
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
            companions.Unparent(copy->ObjectIndex);
            var name = called ?? ActorNames.FirstOrDefault(n => actors.All(a => a.Name != n)) ?? string.Empty;
            if(name.Length > 0 && NameActor(actor.Address, name)) {
                // (assignments left by actors gone without being removed, or before a restart: taken back through this one)
                actor.Name = name;
                nameCollections.TakeBack(actor, NameActor);
                NameActor(actor.Address, name);
                // (a name used before - by an actor gone, or one from before the plugin restarted: what Glamourer kept for it
                // forgotten, or that look comes back on this one)
                actorLooks.Forget(name);
            }
        } else companions.LinkCopy(copy->ObjectIndex, ((GameObjectStruct*)self.Address)->ObjectIndex);   // (your mods on it too)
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
        actorSettings.Edit(actor.Address);
        actorClicked = actor.Address;
        Log.Event("actor", $"made: slot {own.Index}, object {copy->ObjectIndex}, kind {copy->ObjectKind}/{copy->SubKind}, targetable 0x{(byte)copy->TargetableStatus:X2}, {(ownLook ? $"its own (\"{actor.Name}\")" : "a clone of you")}");
        return actor;
    }

    /// <summary>A clone of you: you as you are now, kept - a look of its own (your mods' files, what you wear, your body,
    /// your sizes, as they are this moment), so what you change on yourself after doesn't change it. (Penumbra not
    /// telling what you're drawn with: a plain copy of you instead - that one does follow your look.)</summary>
    internal void SpawnActorClone() {
        if(actorLooks.LookOfYou() is not { } yours) {
            if(ActorSpawn(false) is { } linked) { linked.Lift = LiftOfYou(); linked.Note = "Clone follows your current appearance (couldn't read active mods from Penumbra)."; }
            return;
        }
        if(ActorSpawn(true) is not { } actor) return;
        actor.Lift = LiftOfYou();
        actorLooks.Put(actor, yours);
    }

    /// <summary>How high you're drawn above where you stand right now (a heels plugin's offset for your shoes): a clone of
    /// you is drawn as high. Not while you're swimming or lined up for a DPS (that's moved you too).</summary>
    private unsafe float LiftOfYou() {
        if(Objects.LocalPlayer is not { } self || ledAnimation.SelfSwim() != 0 || lineUps.Placed) return 0f;
        var me = (GameObjectStruct*)self.Address;
        if(me->DrawObject == null) return 0f;
        var lift = me->DrawObject->Object.Position.Y - me->Position.Y;
        return float.IsFinite(lift) && MathF.Abs(lift) > 0.002f ? Math.Clamp(lift, -0.1f, 0.6f) : 0f;
    }

    internal void SpawnActorFromFile(string path) {
        if(string.IsNullOrWhiteSpace(path) || !File.Exists(path)) { actorSaid = "File not found."; return; }
        if(ActorSpawn(true) is not { } actor) return;
        actorLooks.Put(actor, path);
    }

    internal void SpawnActorPreset(ActorPreset preset) {
        var name = preset.Name.Trim();
        if(presets.Problem(name, preset.Id) is { } why) { actorSaid = $"{name}: {why}"; return; }
        if(Objects.Any(o => string.Equals(o.Name.TextValue, name, StringComparison.OrdinalIgnoreCase))) { actorSaid = $"{name} is already here."; return; }
        var sizes = presets.ProfileText(preset.Profile);
        if(ActorSpawn(true, name) is not { } actor) return;
        var note = preset.Profile is { } profile && sizes.Length == 0 ? $"The profile \"{profile.Name}\" couldn't be read." : string.Empty;
        actorLooks.Put(actor, preset, sizes, note);
    }

    /// <summary>A preset changed or deleted: the actors made from it go, the next is made anew.</summary>
    internal void RemoveOfPreset(Guid id) {
        foreach(var actor in actors.Where(a => a.Look?.Preset?.Id == id).ToArray()) Remove(actor.Address);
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

    internal void Remove(nint who) {
        if(OfMine(who) is not { } actor) return;
        LetActorGo(actor);
        ActorsChanged();
    }

    // (the game can give the same address to the next actor, even when it took this one away itself)
    private void LetActorGo(ActorOne actor) {
        ActorHandsDrop(actor);
        if(actorHandsLast == actor) { actorHandsShown = 0; actorHandsObject = null; actorHandsLast = null; }
        holds.ForgetOther(actor.Address);
        grabbing().ForgetFreeSwing(actor.Address);
        nameCollections.TakeBack(actor, NameActor);
        ownObjects.LetGo(actor.Own);
        actorLooks.Off(actor);
        actors.Remove(actor);
    }

    /// <summary>(The plugin going or turned off, logged out) every actor gone, and what their looks took with them.</summary>
    internal void ActorsRemoveAll() {
        foreach(var actor in actors.ToArray()) LetActorGo(actor);
        ActorsChanged();
    }

    /// <summary>You - in GPose the one you're in there: your own character as posed, not the one left outside.</summary>
    private nint YouNow() => (Client.IsGPosing ? actorSettings.GposeSelfCopy()?.Address : Objects.LocalPlayer?.Address) ?? 0;

    /// <summary>(Every frame, UI) each actor: gone (a zone change, the game cleared it) - forgotten; its look from a file on
    /// its way; drawn once it's ready; you targeted or not; its offset gone while it's led; kept in its locked animation.</summary>
    internal unsafe void UpdateActors() {
        actorAnimations.You(YouNow());   // (your animation mods, as they're loaded: remembered - Copy Anim)
        if(actors.Count > 0 || nameCollections.Any) SeeToNames();
        actorLooks.OthersStarted(PluginStarts.Glamourer(), PluginStarts.Customize());
        if(actors.Count == 0) { actorAnimations.NobodyOut(); return; }
        actorAnimations.Update();
        var changed = false;
        for(var i = actors.Count - 1; i >= 0; i--) {
            var a = actors[i];
            if(!a.Own.There) { LetActorGo(a); changed = true; continue; }
            var waits = actorLooks.Update(a);
            if(a.Failed) { actorSaid = a.Note; LetActorGo(a); changed = true; continue; }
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
            if((Client.IsGPosing ? actorSettings.GposeSelfCopy() : Objects.LocalPlayer) is { } self) {
                var wanted = a.TargetsYou ? self.GameObjectId : 0xE0000000UL;
                if((ulong)chara->TargetId != wanted) chara->TargetId = wanted;
            }
            // (hand in hand, leashed, carried: where it is is yours - its own offset gone)
            var walked = leading.Leads(a.Address);
            if((a.Offset != Vector3.Zero || a.Turn != 0f || a.Crouch != 0f) && Led(a.Address)) { ClearOffset(a); Crouching.StandActor(a); }
            // (locked into an animation: kept in it - but walked along, its walk)
            if(!walked) actorAnimations.Keep(a, chara);
        }
        if(changed) ActorsChanged();
    }

    private void SeeToNames() {
        var leaving = Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.LoggingOut] || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]
            || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51];
        if(!leaving) nameCollections.TakeBackOwn();
        // (a zone change or logout: gone while they're still there, so what was assigned to their names can be taken back)
        else if(actors.Any(a => a.Look?.Preset != null)) ActorsRemoveAll();
    }

    /// <summary>(The bone update, first) each actor moved off where it stands by its offset: its whole model, round its feet.</summary>
    internal unsafe void LayActors() {
        var shown = actorsShown;
        if(shown.Length == 0) return;
        foreach(var a in shown) {
            if(!a.Drawn || (a.Offset == Vector3.Zero && a.Turn == 0f && a.Lift == 0f) || !Is(a.Address)) continue;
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
}
