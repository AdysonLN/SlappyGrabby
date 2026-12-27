using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

internal sealed partial class Holds {
    private readonly Dictionary<nint, Slots> gposeHands = ByAddress.Map<Slots>();   // (the others' grabs, kept while you work on someone else)
    internal View<nint, Slots> Others => new(gposeHands);
    internal void ForgetOther(nint who) => gposeHands.Remove(who);
    internal void ClearOthers() => gposeHands.Clear();

    internal Slots KeepFor(nint owner) {
        if(!gposeHands.TryGetValue(owner, out var set)) gposeHands[owner] = set = new();
        return set;
    }

    internal void LeaveTarget(nint was) {
        var hands = ActingNow.Hands;
        if(was != 0 && (hands[0] != null || hands[1] != null)) gposeHands[was] = hands.Copy();
        else if(was != 0) gposeHands.Remove(was);
    }

    internal void TakeTarget(nint now) {
        var hands = ActingNow.Hands;
        if(now != 0 && gposeHands.Remove(now, out var theirs)) hands.CopyFrom(theirs);
        else hands.Clear();
    }

    // ---- holding hands going in: the hands you hold (and the ones holding yours) taken over onto the GPose actors, and
    // put back as they were coming out
    private readonly HandHold?[] preGposeHands = new HandHold?[2];
    internal HandHold? BeforeGPose(int side) => preGposeHands[side];

    internal void IntoGpose() {
        var hands = ActingNow.Hands;
        // (a hand resting on someone in a DPS: not taken in - rested again after, as the DPS goes on: DpsRestHands.cs)
        for(var s = 0; s < 2; s++) { preGposeHands[s] = hands[s] is { DpsRest: true } ? null : hands[s]; hands.Drop(s); }
    }

    internal void OutOfGpose() {
        var hands = ActingNow.Hands;
        for(var s = 0; s < 2; s++) {
            hands.Take(s, preGposeHands[s] is { } h && Presence.Has(h.Actor) ? h : null);
            preGposeHands[s] = null;
            // (a drag by the tail's hand - nothing keeps it now, no mouse holds it: let go, not left stuck on the tail)
            if(hands[s] is { TailDrag: true } dragged) {
                dragged.TailDrag = false;
                if(!dragged.Releasing) dragged.LetGo(HandRelease.TailDragEnded);
            }
        }
    }

    // ---------------------------------------------------------------- a hand held

    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Giver, nint Receiver)> gposeHandAsks = new();

    /// <summary>The giver's hand - the one toward them - takes the receiver's, whose arm comes to meet it (kept, as any
    /// grab in GPose, till it's let go of).</summary>
    internal void GposeHandHold(nint giver, nint receiver) {
        if(giver == 0 || receiver == 0 || giver == receiver) return;
        gposeHandAsks.Enqueue((giver, receiver));
    }

    // (a hand just asked for counts already, though it's taken at the next bone update)
    internal List<(nint Giver, nint Receiver)> GposeHandPairs() =>
        GposeHandHolds().Select(h => (h.Giver, h.Receiver)).Concat(gposeHandAsks).Distinct().ToList();

    internal void GposeHandLetGo(nint giver, nint receiver) {
        for(var n = gposeHandAsks.Count; n > 0 && gposeHandAsks.TryDequeue(out var ask); n--)
            if(ask != (giver, receiver)) gposeHandAsks.Enqueue(ask);
        foreach(var hand in GposeHandHolds())
            if(hand.Giver == giver && hand.Receiver == receiver) hand.Hold.LetGo(HandRelease.GPose);
    }

    /// <summary>(With the hands, each frame.) The hands asked for: taken.</summary>
    internal unsafe void GposeHandAsksRun() {
        if(gposeHandAsks.IsEmpty) return;
        while(gposeHandAsks.TryDequeue(out var ask)) {
            var (giver, receiver) = ask;
            if(!Client.IsGPosing || !ObjectAlive(giver) || !ObjectAlive(receiver) || Pose(giver, out _) == null || Pose(receiver, out _) == null) continue;
            var set = giver == (SelfActor()?.Address ?? 0) ? ActingNow.Hands : KeepFor(giver);
            var from = (GameObjectStruct*)giver;
            var to = (GameObjectStruct*)receiver;
            var side = HoldHandsKey.SideToward(from->Position, from->Rotation, to->Position);
            var hold = HandHold.TakeHand(side, receiver, (Vector3)to->Position);
            set.Take(side, hold);
            startGrip(hold);
        }
    }

    /// <summary>The hands held between GPose's actors, for the rows: whose hand, whose it holds.</summary>
    internal List<(nint Giver, nint Receiver, HandHold Hold)> GposeHandHolds() {
        var found = new List<(nint, nint, HandHold)>();
        if(!Client.IsGPosing) return found;
        void From(nint owner, Slots set) {
            foreach(var h in set)
                if(h is { Releasing: false, Partner: false, Leash: false } && h.Actor != owner && h.Zone >= 0 && h.Zone < ZoneDef.All.Length && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand)
                    found.Add((owner, h.Actor, h));
        }
        try {
            if(SelfActor() is { } self) From(self.Address, Own);
            foreach(var (who, set) in Others) From(who, set);
        } catch(InvalidOperationException) { }   // (changed under us this frame: next frame)
        return found;
    }
}

internal sealed partial class Leashes {
    /// <summary>A leash from the giver's right hand to the receiver - or, a balloon: the receiver floating on it.</summary>
    internal void GposeLeashAdd(nint holder, nint leashed, bool balloon) {
        if(!Client.IsGPosing || holder == 0 || leashed == 0 || holder == leashed) return;
        if(!balloon && (DrawnLalafell(holder) || DrawnLalafell(leashed))) return;
        PoseLeashAdd(holder, leashed, balloon);
    }
}

// GPose: your GPose target is the one who grabs and kisses (their hands, their lips) - switch target and the last one's
// grabs stay where they are, so a scene can be built up one actor at a time. Export: an actor's pose as it's drawn now
// (our grab / kiss in it) saved as a .pose file a posing tool (Brio, Anamnesis) can load and carry on from.
/// <summary>Manages entering and leaving GPose, switching puppet targets, and transferring grabs, kisses, and DPS scenes.</summary>
internal sealed partial class GposeSession(SettingsStore store, ActorSettings actorSettings, Actors ownActors, OwnObjects ownObjects,
    StandIns standIns, Companions companions, Dictionary<string, RemotePlayer> remotes, Holds holds, HoldPoses holdPoses, Carrying carrying,
    Lips lips, Kissing kissing, PoseExport poseExport, DpsSession dps, PosedDps posedDps, AnimationSync animationSync,
    Stances stances, StandingBody standing, Oral oral,
    Grabbing grabbing, TailDrag tailDrag, GposeSession.Windows windows, GposeSession.HandLock handLock, Func<nint, string> nameOf,
    KeptFluid keptFluid, Drips drips, Action save) {
    internal sealed record Windows(Action Enter, Action Leave, Action Close);
    internal sealed record HandLock(Func<bool> On, Action<bool> Set);

    private static nint gposePuppet;                                // (who your hands are, in GPose: 0 - your GPose copy)
    internal static bool GposePuppetOn => gposePuppet != 0 && Client.IsGPosing;   // (GPose: someone targeted is "you" there)
    private bool wasGposing;
    internal static nint Puppet => gposePuppet;
    internal bool WasGposing => wasGposing;

    private double gposePairsAt = -10;

    /// <summary>(GPose, now and then) which actors there are your pairs'.</summary>
    internal void GposePairsFind() {
        var now = clock.Elapsed.TotalSeconds;
        if(now - gposePairsAt < 0.5) return;
        gposePairsAt = now;
        var pairs = new List<(Dalamud.Game.ClientState.Objects.Types.IGameObject Who, RemotePlayer Remote)>();
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && Presence.At(companions.PairOfCopy(remote.Owner) is var real and not 0 ? real : remote.Owner) is { } who) pairs.Add((who, remote));
        var found = new Dictionary<nint, RemotePlayer>();
        var mine = pairs.Count > 0 ? actorSettings.GposeSelfCopy()?.Address ?? 0 : 0;
        if(pairs.Count > 0)
            foreach(var obj in Objects) {
                if(obj.ObjectIndex < 200 || obj is not Dalamud.Game.ClientState.Objects.Types.ICharacter || obj.Address == mine || ownActors.Is(obj.Address)) continue;
                foreach(var (who, remote) in pairs) if(Presence.IsCopyOf(obj, who)) { found[obj.Address] = remote; break; }
            }
        actorSettings.PairsFound(found);
    }

    /// <summary>(Every frame, UI) in and out of GPose: the actors' settings.</summary>
    internal void UpdateGposeProfiles() {
        var posing = Client.IsGPosing;
        if(posing != actorSettings.WasPosing) {
            if(posing) actorSettings.Enter();
            // (going in: the stand-ins showed up as nameless actors. Coming out: the fluid isn't where it was)
            keptFluid.AskCleanAll();
            drips.ForgetFills();
        }
        actorSettings.Update(posing);
        if(posing) GposePairsFind();
        else if(actorSettings.WasPosing || actorSettings.HasSnapshot) actorSettings.Leave(save);
    }

    /// <summary>(Every frame, UI.) In and out of GPose; whose hands yours are.</summary>
    internal void GposeTick() {
        var gposing = Client.IsGPosing;
        GposeStanceTick();   // (everyone's legs as they were, onto their actors there - GposeStance.cs)
        if(gposing != wasGposing) {
            wasGposing = gposing;
            if(gposing) GposeEnter();
            else GposeLeave();
        }
        if(!gposing) return;
        GposeSceneTick();   // (a DPS going as you went in: onto the actors here - GposeScene.cs)
        actorSettings.FollowGposeTarget();   // (whose settings are edited: the actor targeted - whichever window's open)
        actorSettings.GposeSelfMirror(store.Changes);
        // (the hands you held going in: onto the GPose actors - they turn up a moment after going in, so tried for a while)
        if(gposeTakeFor > 0) {
            gposeTakeFor -= Math.Clamp(ImGui.GetIO().DeltaTime, 0, 0.1f);
            if(GposeTakeHands() || gposeTakeFor <= 0) gposeTakeFor = 0;
        }
        GposeTargetTick();
    }

    private void GposeEnter() {
        windows.Enter();
        gposeLockWas = handLock.On();
        tailDrag.Stop("GPose - you let go of their tail.");   // (not taken in: its hand lets go - TailDrag.cs)
        handLock.Set(true);   // (grabs stay where they're put)
        GposeSaveHands();
        GposeSceneEnter();
    }

    private void GposeLeave() {
        windows.Leave();
        carrying.ClearScene();
        holdPoses.ClearScene();
        windows.Close();
        GposeClear();
        handLock.Set(gposeLockWas);
        GposeGiveHandsBack();
        GposeSceneLeave();
    }

    private void GposeTargetTick() {
        // (your GPose target, if it's someone - else your own GPose copy. Never a stand-in of ours, picked in another plugin's
        // list: as "you" it got liquids of its own and yours were let go of, over and over - the next one made in its slot
        // was the target again)
        nint want = 0;
        if(Targets.GPoseTarget is ICharacter target && target.ObjectIndex >= 200 && !standIns.IsOne(target.Address) && !ownObjects.ObjectGoing(target.Address)) want = target.Address;
        if(want == gposePuppet) return;
        var was = SelfActor()?.Address ?? 0;
        holds.LeaveTarget(was);
        gposePuppet = want;
        var now = SelfActor()?.Address ?? 0;
        holds.TakeTarget(now);
        grabbing.ForgetGrabPress();
        if(now != was) lips.End();   // (the same one still - your own actor, named as the target: its kiss stays)
        Log.Trace("gpose", $"your hands are {(now == 0 ? "nobody's" : nameOf(now))} now");
    }

    /// <summary>The GPose actor standing in for this character - 0: none.</summary>
    internal static nint GposeCopyOf(nint actor) {
        if(Presence.At(actor) is not { } who) return 0;
        return who.ObjectIndex >= 200 ? actor : Presence.CopyOf(who)?.Address ?? 0;
    }

    // (both hands ask, each way round. Without Penumbra that's a search by name)
    private static readonly Dictionary<nint, nint> originals = ByAddress.Map<nint>();
    private static int originalsAsOf = -1;

    /// <summary>The character a GPose actor stands in for (itself if it's not one).</summary>
    internal static nint GposeOriginalOf(nint actor) {
        if(Presence.At(actor) is not { ObjectIndex: >= 200 } copy) return actor;
        if(originalsAsOf != Presence.AsOf) { originals.Clear(); originalsAsOf = Presence.AsOf; }
        if(originals.TryGetValue(actor, out var original) && (original == actor || Presence.Place(original) >= 0)) return original;
        return originals[actor] = Presence.OriginalOf(copy)?.Address ?? actor;
    }

    private float gposeTakeFor;   // (s left to try taking the hands over)

    private readonly Lips preGposeLips = new();
    private bool gposeKissTaken;
    private readonly bool[] gposeHandTaken = new bool[2];
    private readonly HashSet<(nint Owner, int Side)> gposeOthersTaken = new();
    private readonly List<(HandHold Hold, nint Was)> gposeRetargeted = new();   // (an actor's hand on you: on your actor there - and back)

    private void GposeSaveHands() {
        holds.IntoGpose();
        Array.Clear(gposeHandTaken);
        preGposeLips.CopyFrom(lips);
        gposeKissTaken = false;
        grabbing.GposeSaveElbows();
        gposeOthersTaken.Clear();
        gposeRetargeted.Clear();
        // (every grab, hand held and kiss going - yours, your pairs', your actors': taken in, tried for a while)
        gposeTakeFor = 4f;
    }

    /// <summary>What's going as you go in - your grabs and the hands you hold, the kiss you're in, your pairs' hands, your
    /// actors' hands on you - put onto the actors there, each as it was. True: done (everyone found there).</summary>
    private bool GposeTakeHands() {
        if(Objects.LocalPlayer is not { } self) return true;
        // (your own actor there turns up a moment after going in)
        if(actorSettings.GposeSelfCopy() is not { } me || SelfActor() is not { ObjectIndex: >= 200 } posedAs) return false;
        var missing = false;
        nint There(nint who) {
            if(who == 0) return 0;
            if(who == self.Address) return me.Address;
            if(ownActors.Is(who)) return ObjectAlive(who) ? who : 0;
            var copy = GposeCopyOf(companions.PairOfCopy(who) is var r and not 0 ? r : who);
            if(copy == 0) missing = true;
            return copy;
        }
        // (whose hands are "the hands" there: the one you pose as - anyone else's are kept beside)
        Holds.Slots SetOf(nint owner) => owner == posedAs.Address ? holds.ActingNow.Hands : holds.KeepFor(owner);
        HandHold? Taken(HandHold h, nint onto) {
            var copy = h.Copy();
            copy.Actor = onto;
            copy.TakeBack();
            copy.TailDrag = false;   // (a drag by the tail isn't taken into GPose: a plain hold there)
            copy.Wrap.PairHolds = false;  // (nothing says they still have it there: let go of by reach, as ever)
            return copy;
        }
        // yours
        var mine = SetOf(me.Address);
        for(var s = 0; s < 2; s++) {
            if(gposeHandTaken[s] || holds.BeforeGPose(s) is not { Releasing: false, Leash: false, Slap: false } h) continue;
            var onto = There(h.Actor);
            if(onto == 0) continue;
            gposeHandTaken[s] = true;
            if(mine[s] == null) mine.Take(s, Taken(h, onto));
            kissing.SetGposeCrouch(true);   // (as it was going: the legs down to it there too - Crouch to reach)
        }
        // your pairs'
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0) continue;
            for(var s = 0; s < 2; s++) {
                if(remote.Hands[s] is not { Releasing: false, Leash: false, Slap: false } h || gposeOthersTaken.Contains((remote.Owner, s))) continue;
                var owner = There(remote.Owner);
                var onto = There(h.Actor);
                if(owner == 0 || onto == 0) continue;
                gposeOthersTaken.Add((remote.Owner, s));
                var set = SetOf(owner);
                if(set[s] == null) set.Take(s, Taken(h, onto));
            }
        }
        // your actors' hands on you: on your actor there
        foreach(var a in ownActors.Shown)
            for(var s = 0; s < 2; s++)
                if(a.Hands[s] is { Releasing: false } h && h.Actor == self.Address) { gposeRetargeted.Add((h, h.Actor)); h.Actor = me.Address; }
        // the kiss
        if(!gposeKissTaken && preGposeLips.Spot is { } kiss) {
            var onto = There(kiss.Actor);
            if(onto != 0 && posedAs.Address != me.Address) missing = true;   // (posed as someone else just now: once it's you again)
            else if(onto != 0) {
                gposeKissTaken = true;
                lips.CopyFrom(preGposeLips, onto);
                kissing.SetGposeCrouch(true);
            }
        }
        if(!missing) Log.Event("gpose", "grabs, hands held and kisses going: taken into GPose");
        return !missing;
    }

    private bool gposeLockWas;

    private void GposeGiveHandsBack() {
        holds.OutOfGpose();
        foreach(var (hold, was) in gposeRetargeted) if(ObjectAlive(was)) hold.Actor = was;
        gposeRetargeted.Clear();
        grabbing.GposeGiveElbowsBack();
        // (the kiss you were in: back in it)
        if(preGposeLips.Spot is { } kiss && ObjectAlive(kiss.Actor)) lips.CopyFrom(preGposeLips);
        preGposeLips.ForgetSpot();
    }

    private void GposeClear() {
        gposePuppet = 0;
        holds.ClearOthers();
        poseExport.Clear();
        holds.ActingNow.Hands.Clear();
        grabbing.ForgetGrabPress();
    }
}

/// <summary>Serializes a GPose or local actor's settings into a style snapshot so body physics and fluids match pair sync.</summary>
internal sealed class GposeStyles(JiggleSync jiggleSync, DpsSpeeds dpsSpeeds, Shafts shafts, Names names, Action settingsTouched) {
    /// <summary>That actor's settings, put in the form a pair's come in - what the bodies go by.</summary>
    internal bool RebuildStyle(ActorSettings actorSettings, nint actor, bool mirror = false) {
        if(!mirror) settingsTouched();
        if(actorSettings.Own(actor) is not { } own) { actorSettings.SetStyle(actor, null); return false; }
        var text = new StringBuilder("{\"v\":1").Append(DangleState(own));
        jiggleSync.JiggleState(text, own);
        JiggleSync.ReactState(text, own);
        Plaps.State(text, own);
        text.Append(Knots.KnotState(own));
        ShaftTips.TipState(text, own);
        text.Append(Voices.State(own));
        text.Append(FaceMoodState(own));
        text.Append(dpsSpeeds.State(own));
        FluidLooks.State(text, own);
        shafts.PenisSoftState(text, own);
        var json = text.Append(KissControls.LipsState(own)).Append('}').ToString();
        // (your own, mirrored: built again only when something's changed - what's going on it (how soft, how full) is kept)
        if(mirror && actorSettings.KeepMirror(actor, json)) return true;
        try {
            using var doc = JsonDocument.Parse(json);
            var d = doc.RootElement;
            var style = RemotePlayer.ForStyle(actor);
            ReceiveDangle(style, d);
            JiggleSync.ReceiveJiggle(style, d);
            JiggleSync.ReceiveReact(style, d);
            Plaps.Receive(style, d);
            Knots.ReceiveKnot(style, d);
            ShaftTips.ReceiveTip(style, d);
            Voices.Receive(style, d);
            ReceiveFaceMood(style, d);
            DpsSpeeds.Receive(style, d);
            FluidLooks.Receive(style, d);
            Shafts.ReceivePenisSoft(style, d);
            KissControls.ReceiveLips(style, d);
            // (yours, not settings: not theirs)
            style.Body.BellyFill = 0f;
            style.Soft.PenisSoftNow = null;
            style.Soft.PenisHeldSoft = false;
            style.Soft.PenisHardCount = 0;
            style.Soft.PenisHardSeen = -1;
            actorSettings.SetStyle(actor, style, mirror ? json : null);
            return true;
        } catch(Exception ex) { Log.Warning($"[gpose settings] {names.Who(actor)}: {ex}"); return false; }
    }
}

/// <summary>Poses and refreshes kept grabs belonging to non-active GPose actors and local spawned actors.</summary>
internal sealed class GposeHandPoser(Holds holds, Actors ownActors, HandPoser handPoser, LiveHands liveHands, HandGrips handGrips) {
    /// <summary>The other actors' kept grabs, posed.</summary>
    internal void ApplyGposeHands(List<nint> followed) {
        if(holds.Others.Count == 0) return;
        List<nint>? done = null;
        foreach(var (who, set) in holds.Others) {
            if(!ObjectAlive(who) || (set[0] == null && set[1] == null)) { (done ??= new()).Add(who); continue; }
            // (the actor whose hands the mouse has - Actor Hands: posed as yours are, as its own)
            if(who == ownActors.HandsShown && ownActors.HandsObject is { } asActor && asActor.Address == who) {
                if(liveHands.WaitForKiss(who, set, true)) continue;
                handPoser.ApplyActorHands(who, new(set, asActor), followed, afterKiss: false);
                continue;
            }
            // (anyone else's kept there - an actor's of yours, let go of the mouse: the body still leans and turns to the reach)
            handPoser.ApplyHandSet(who, set, false, followed, true);
        }
        if(done != null) foreach(var who in done) holds.ForgetOther(who);
    }

    internal void RefreshGposeHands() {
        foreach(var set in holds.Others.Values) foreach(var hold in set) handGrips.RefreshHold(hold);
    }
}

// /slappy gpose - the window (it opens on going into GPose).
// (a plain window, not a ZoomWindow: resizing it gives what's in it more or less room - text and buttons keep Dalamud's size)
internal sealed class GposeWindow : Window {
    private readonly Settings config;
    private readonly StandIns standIns;
    private readonly Holds holds;
    private readonly Kissing kissing;
    private readonly KissControls kissControls;
    private readonly PoseExport poseExport;
    private readonly DpsActors dpsActors;
    private readonly Func<nint, string> nameOf;
    private readonly Func<bool> lockOn;
    private readonly Action<bool> setLock, setAutoOpen;
    private readonly Action toggleDps;

    internal GposeWindow(Settings config, StandIns standIns, Holds holds, Kissing kissing, KissControls kissControls, PoseExport poseExport,
        DpsActors dpsActors, Func<nint, string> nameOf, Func<bool> lockOn, Action<bool> setLock, Action<bool> setAutoOpen, Action toggleDps)
        : base("Slappy & Grabby - GPose###GrabbySlappyGpose", ImGuiWindowFlags.NoCollapse) {
        this.config = config;
        this.standIns = standIns;
        this.holds = holds;
        this.kissing = kissing;
        this.kissControls = kissControls;
        this.poseExport = poseExport;
        this.dpsActors = dpsActors;
        this.nameOf = nameOf;
        this.lockOn = lockOn;
        this.setLock = setLock;
        this.setAutoOpen = setAutoOpen;
        this.toggleDps = toggleDps;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(380, 200), MaximumSize = new Vector2(4000, 4000) };
        Size = new Vector2(480, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    /// <summary>/slappy test gpose: whose DPS settings are whose, said in chat - each actor, the one being edited, a few
    /// of each one's settings (and which settings object - the same number twice: the same settings).</summary>
    internal void GposeSettingsDebug(ActorSettings actorSettings) {
        if(!Client.IsGPosing) { Chat.Print("[Slappy & Grabby] not in GPose"); return; }
        static string Of(Settings s) =>
            $"#{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(s) % 10000} moans {(s.MoanOn ? "on" : "off")} v{s.MoanVoice}, plap {s.PlapSound}, cum ({s.CumColor.X:0.00},{s.CumColor.Y:0.00},{s.CumColor.Z:0.00}), dyn.penis {(s.PenisRests ? "on" : "off")}, jiggle {string.Join("", Array.ConvertAll(s.JiggleOn ?? Array.Empty<bool>(), b => b ? "1" : "0"))}";
        var target = Targets.GPoseTarget?.Address ?? 0;
        var self = SelfActor()?.Address;   // (only the one the plugin goes by as you - every other actor, a clone of you too, is one of its own)
        Chat.Print($"[gpose] you: {Of(config)}");
        Chat.Print($"[gpose] editing: {(actorSettings.EditedActor == 0 ? "you" : dpsActors.GposeActorName(actorSettings.EditedActor))}, GPose target: {(target == 0 ? "none" : dpsActors.GposeActorName(target))}");
        foreach(var o in Objects) {
            if(o.ObjectIndex < 200 || o is not Dalamud.Game.ClientState.Objects.Types.ICharacter) continue;
            var a = o.Address;
            var own = actorSettings.Own(a) is { } s ? Of(s) : "no settings of its own (yours / none)";
            Chat.Print($"[gpose] {o.ObjectIndex} {dpsActors.GposeRowName(o)}{(a == self ? " (you)" : "")}{(a == actorSettings.EditedActor ? " [editing]" : "")}: {own}{(actorSettings.HasStyle(a) ? "" : (actorSettings.HasOwn(a) ? " - NOT APPLIED" : ""))}");
        }
    }

    private bool gposeDrawerOpen, gposeOpenedDps, gposeHeartWas;

    internal void OpenGposeDrawer() => gposeDrawerOpen = true;

    // (up before: still up coming out. Brought up for GPose: away again)
    internal void GposeWindowsEnter(Window dpsWindow, ClimaxHearts hearts, ActorsPanel actorsPanel) {
        gposeOpenedDps = !dpsWindow.IsOpen;
        gposeHeartWas = hearts.HeartForced;
        if(config.GposeAutoOpen) dpsWindow.IsOpen = true;
        OpenGposeDrawer();
        actorsPanel.Open();
    }

    internal void GposeWindowsLeave(Window dpsWindow, ClimaxHearts hearts) {
        if(gposeOpenedDps) dpsWindow.IsOpen = false;
        gposeOpenedDps = false;
        hearts.Force(gposeHeartWas);
    }

    /// <summary>(The DPS window, GPose) a third tab at its side - a cogwheel, under the actors': GPose's own settings (the
    /// hand lock, crouching to reach, letting go, exporting a pose) - for the actor you pose as. Out by itself going in.</summary>
    internal void DrawGposeDrawer(Vector2 windowAt, Vector2 windowSize, bool alignShowing, float actorsBottom) {
        if(!Client.IsGPosing) return;
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var tab = 16f * scale;
        var tabHeight = 40f * scale;
        var wide = 390f * scale;
        var view = ImGui.GetMainViewport();
        var right = windowAt.X - (tab + wide) < view.Pos.X;
        var tabTop = windowAt.Y + ImGui.GetFontSize() + style.FramePadding.Y * 2 + 4f * scale + (ActorsPanel.ActorTabDown + 44f) * scale;
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        if(gposeDrawerOpen) {
            // (under whichever of the other two panels is out)
            var alignBottom = alignShowing ? windowAt.Y + ImGui.GetFontSize() + style.FramePadding.Y * 2 + 4f * scale + 8f * scale * 2 + ImGui.GetFrameHeight() * 5 + style.ItemSpacing.Y * 4 : 0f;
            var top = MathF.Max(tabTop, MathF.Max(alignBottom, actorsBottom) + 4f * scale);
            ImGui.SetNextWindowPos(new Vector2(right ? windowAt.X + windowSize.X + tab : windowAt.X - tab - wide, top), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(wide, 0f), ImGuiCond.Always);
            if(ImGui.Begin("##dpsgposedrawer", flags)) {
                ImGui.TextColored(new Vector4(1f, 0.6f, 0.85f, 1f), "GPose");
                // (as the DPS window itself: rounded, the tiles' colours)
                Look.DpsComboStyle(true);
                try { GrabKiss(); } finally { Look.DpsComboStyle(false); }
            }
            ImGui.End();
        }
        // the tab: a cogwheel
        ImGui.SetNextWindowPos(new Vector2(right ? windowAt.X + windowSize.X : windowAt.X - tab, tabTop), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(tab, tabHeight), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0, 0, 0, 0));
        var shown = ImGui.Begin("##dpsgposetab", flags | ImGuiWindowFlags.NoScrollWithMouse);
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(3);
        if(shown) {
            var draw = ImGui.GetWindowDrawList();
            var at = ImGui.GetWindowPos();
            var size = new Vector2(tab, tabHeight);
            ImGui.SetCursorScreenPos(at);
            if(ImGui.InvisibleButton("##gposedrawertab", size)) gposeDrawerOpen = !gposeDrawerOpen;
            var hovered = ImGui.IsItemHovered();
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(hovered ? ImGuiCol.ButtonHovered : ImGuiCol.Button), style.WindowRounding, right ? ImDrawFlags.RoundCornersRight : ImDrawFlags.RoundCornersLeft);
            Look.IconText(draw, at + size / 2, Dalamud.Interface.FontAwesomeIcon.Cog, style.Colors[(int)ImGuiCol.Text], 0.75f);
            if(hovered) PluginTip.Text(gposeDrawerOpen ? "Put the GPose settings away" : "GPose settings: hand lock, crouch to reach, letting go, exporting a pose");
        }
        ImGui.End();
    }

    // (fields as wide as before, not stretched with the window)
    public override void Draw() {
        ImGui.PushItemWidth(ImGui.GetFontSize() * 16f);
        try { DrawBody(); } finally { ImGui.PopItemWidth(); }
    }

    private void DrawBody() {
        if(!Client.IsGPosing) { ImGui.TextDisabled("Only in GPose."); return; }
        // which actor: picked here, they're your GPose target (who grabs and kisses)
        var current = Targets.GPoseTarget is ICharacter t && t.ObjectIndex >= 200 ? t : null;
        ImGui.SetNextItemWidth(240 * UiScale);
        if(ImGui.BeginCombo("Actor##gposeactor", current != null ? dpsActors.GposeActorName(current.Address) : "-")) {
            foreach(var obj in Objects) {
                if(obj.ObjectIndex < 200 || obj is not ICharacter || standIns.IsOne(obj.Address)) continue;   // (our own stand-ins - fluid, leashes: not actors)
                var label = $"{dpsActors.GposeRowName(obj)}##gposeactor{obj.ObjectIndex}";
                if(ImGui.Selectable(label, current != null && current.Address == obj.Address)) {
                    try { Targets.GPoseTarget = obj; } catch(Exception) { }
                }
            }
            ImGui.EndCombo();
        }
        // (the DPS: its own window - the same one as out of GPose, with the actors' panel beside it)
        ImGui.SameLine();
        if(ImGui.Button("DPS window##gposedps")) toggleDps();
        if(ImGui.IsItemHovered()) PluginTip.Text("DPS settings, each actor's own - and, in its pink panel, who gives and receives here.");
        if(!ImGui.BeginTabBar("##gposetabs")) return;
        if(ImGui.BeginTabItem("Grab & Kiss")) { GrabKiss(); ImGui.EndTabItem(); }
        ImGui.EndTabBar();
    }

    private void GrabKiss() {
        var me = SelfActor();
        var locked = lockOn();
        if(UiToggle("Hand lock##gposelock", ref locked)) setLock(locked);
        if(config.HandLockKey != 0) { ImGui.SameLine(); ImGui.TextDisabled($"({ComboLabel(config.HandLockKey)})"); }
        // (GPose only: the legs take them down to a grab or a kiss - off, anyone down gets back up)
        var crouch = kissing.GposeCrouch;
        if(UiToggle("Crouch to reach##gposecrouch", ref crouch)) kissing.SetGposeCrouch(crouch);
        // (off: the DPS window isn't brought up going into GPose - up already, it stays; /slappy dps still brings it up)
        var autoOpen = config.GposeAutoOpen;
        if(UiToggle("Auto Open in GPose##gposeautoopen", ref autoOpen)) setAutoOpen(autoOpen);
        // letting go: each hand, the kiss, or all of it
        var hands = holds.ActingNow.Hands;
        if(ImGui.Button("Let go: left hand##gposeletl")) hands[0]?.LetGo(HandRelease.GPose);
        ImGui.SameLine();
        if(ImGui.Button("Right hand##gposeletr")) hands[1]?.LetGo(HandRelease.GPose);
        ImGui.SameLine();
        if(ImGui.Button("Kiss##gposeletk")) kissControls.Mine.End(keepTilt: true);
        ImGui.SameLine();
        if(ImGui.Button("All##gposeleta")) {
            foreach(var h in hands) h?.LetGo(HandRelease.GPose);
            kissControls.Mine.End(keepTilt: true);
        }
        ImGui.Separator();
        ImGui.TextUnformatted(me != null ? $"Grabbing and kissing as: {nameOf(me.Address)}" : "Target someone in GPose.");
        if(me != null) {
            if(ImGui.Button("Export pose##gposeexportme")) poseExport.Ask(me.Address);
        }
        // everyone else with grabs kept
        var others = holds.Others.Keys.Where(a => me == null || a != me.Address).ToList();
        if(others.Count > 0) {
            ImGui.Separator();
            foreach(var who in others) {
                if(!ObjectAlive(who)) continue;
                ImGui.TextUnformatted(nameOf(who));
                ImGui.SameLine();
                if(ImGui.SmallButton($"Export pose##gposeexport{who}")) poseExport.Ask(who);
                ImGui.SameLine();
                if(ImGui.SmallButton($"Let go##gposeletgo{who}") && holds.Others.TryGetValue(who, out var set))
                    foreach(var h in set) h?.LetGo(HandRelease.GPose);
            }
        }
        ImGui.Separator();
        if(poseExport.Said is { Length: > 0 } said) ImGui.TextDisabled(said);
        if(ImGui.SmallButton("Open the poses folder##gposefolder")) PoseExport.OpenFolder();
    }
}

// The pose as it's drawn at the end of a frame (everything we did in it), every skeleton's bones by
// name in model space - as Brio's .pose files have them
internal sealed class PoseExport(FilesAhead filesAhead) {
    private readonly HashSet<nint> exportAsked = ByAddress.Set();
    private readonly ConcurrentQueue<string> finished = new();

    internal void Ask(nint actor) => exportAsked.Add(actor);
    internal void Clear() => exportAsked.Clear();
    internal string Said { get; private set; } = string.Empty;

    internal static string PosesFolder => System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), "Poses");

    /// <summary>(Render, last.) Exports asked for: the pose taken now, its file written off the game's thread.</summary>
    internal void Frame() {
        if(exportAsked.Count > 0) Capture();
        while(finished.TryDequeue(out var result)) Said = result;
    }

    private void Capture() {
        var asked = exportAsked.ToList();
        exportAsked.Clear();
        foreach(var who in asked) {
            try {
                if(!ObjectAlive(who)) { finished.Enqueue("They're gone."); continue; }
                var json = PoseJson(who);
                if(json == null) { finished.Enqueue("Couldn't read their skeleton."); continue; }
                var folder = PosesFolder;
                var stamp = $"pose_{DateTime.Now:yyyyMMdd_HHmmss}";
                filesAhead.Surely(() => finished.Enqueue(PoseWrite(folder, stamp, json)));
            } catch(Exception ex) { finished.Enqueue(PoseNotSaved(ex)); }
        }
    }

    /// <summary>(Off the game's thread, one after another.)</summary>
    private static string PoseWrite(string folder, string stamp, string json) {
        try {
            System.IO.Directory.CreateDirectory(folder);
            // (two in the same second - both asked at once: _2, _3, not one written over the other)
            var file = System.IO.Path.Combine(folder, $"{stamp}.pose");
            for(var n = 2; System.IO.File.Exists(file); n++) file = System.IO.Path.Combine(folder, $"{stamp}_{n}.pose");
            System.IO.File.WriteAllText(file, json);
            Log.Information($"[gpose] pose saved: {file}");
            return $"Saved {System.IO.Path.GetFileName(file)}";
        } catch(Exception ex) { return PoseNotSaved(ex); }
    }

    private static string PoseNotSaved(Exception ex) {
        Log.Warning($"[gpose] pose export failed: {ex}");
        return $"Couldn't save it ({ex.GetType().Name}).";
    }

    private static string F3(Vector3 v) => FormattableString.Invariant($"{v.X}, {v.Y}, {v.Z}");
    private static string Q4(Quaternion q) => FormattableString.Invariant($"{q.X}, {q.Y}, {q.Z}, {q.W}");
    internal static string BoneJson(Vector3 at, Quaternion turn, Vector3 scale) =>
        $"{{\"Position\":\"{F3(at)}\",\"Rotation\":\"{Q4(turn)}\",\"Scale\":\"{F3(scale)}\"}}";

    /// <summary>A Brio .pose file of this actor as drawn now (null: no skeleton).</summary>
    private static unsafe string? PoseJson(nint actor) {
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return null;
        var skeleton = ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return null;
        var bones = new System.Text.StringBuilder();
        var seen = new HashSet<string>();
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
            var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(pose == null || pose->Skeleton == null) continue;
            var names = pose->Skeleton->Bones;
            var count = Math.Min(names.Length, pose->ModelPose.Length);
            // (each further skeleton's first bone is the one it hangs on - the body's own: left to it)
            for(var i = p == 0 ? 0 : 1; i < count; i++) {
                var name = names[i].Name.String;
                if(string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                var t = pose->ModelPose[i];
                if(bones.Length > 0) bones.Append(',');
                bones.Append('"').Append(name).Append("\":").Append(BoneJson(
                    new Vector3(t.Translation.X, t.Translation.Y, t.Translation.Z),
                    new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W),
                    new Vector3(t.Scale.X, t.Scale.Y, t.Scale.Z)));
            }
        }
        if(bones.Length == 0) return null;
        Root(actor, out var at, out var turn, out var scale);
        var none = BoneJson(Vector3.Zero, Quaternion.Identity, Vector3.Zero);
        var model = BoneJson(at, turn, scale);
        return "{\"FileExtension\":\".pose\",\"FileVersion\":3,\"TypeName\":\"Brio Pose\",\"ModelId\":0," +
            $"\"ModelDifference\":{none},\"ModelAbsoluteValues\":{model}," +
            $"\"Bones\":{{{bones}}},\"MainHand\":{{}},\"OffHand\":{{}},\"Prop\":{{}},\"Ornament\":{{}}," +
            $"\"Position\":\"{F3(at)}\",\"Rotation\":\"{Q4(turn)}\",\"Scale\":\"{F3(scale)}\"}}";
    }

    internal static void OpenFolder() {
        try {
            System.IO.Directory.CreateDirectory(PosesFolder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = PosesFolder, UseShellExecute = true });
        } catch(Exception) { }
    }
}
