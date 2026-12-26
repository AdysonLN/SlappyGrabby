using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using CharacterModes = FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using FFXIVClientStructs.Havok.Animation.Rig;
using static GrabbySlappy.HoldPoseData;
using static GrabbySlappy.HoldPoses;

namespace GrabbySlappy;

// Walking hand in hand.
//  - Yours: while you hold someone's hand (anyone: a player, an NPC) and slow-walk, on your screen they come along -
//    drawn beside you where they were (a draw offset: their real spot doesn't change), facing your way, walking.
//    Let go, or run, and they blend back to where they really are.
//  - Theirs (a pair, with the plugin): when you walk off holding their hand, their game follows you for real (the
//    game's own /follow) - so they really walk with you, for everyone; the beside-you placement is still faked on top.
internal sealed partial class Leading(Settings config, Holds holds, HoldPoses holdPoses, Carrying carrying,
    Companions companions, HeldPlayers heldPlayers, LedAnimation ledAnimation, Perf perf,
    Dictionary<string, RemotePlayer> remotes, Dictionary<string, nint> byIdent, Leading.People people, Leading.HandActions grip,
    Leashes leashes, List<LeashLine> leashLines, Action RenumberLeashes, Action<Predicate<nint>> LeashesOffGone,
    Action<LeashLine> takeOff, Func<bool> placeNow) {
    internal sealed record People(Func<nint, RemotePlayer?> RemoteFor, Func<nint, bool> IsPair, Func<nint, bool> LocalOne,
        Func<nint, string> IdentOf, Func<nint, string> NameOf, Func<nint, Vector3?> LeaderReallyAt, Func<bool> StrangersTest,
        Func<nint, bool> WalkAgreedWith, Func<RemotePlayer, bool> WalkAgreed, Func<string, bool> LeashCrossed, Func<nint> Following);

    internal delegate bool LoosePoint(nint actor, ZoneDef zone, float t, out Vector3 at, out float length);
    internal delegate bool Reach(nint actor, int side, Vector3 world, out float reach, out float distance, Stance? stance = null);
    internal sealed record HandActions(Action<HandHold, Vector3> StartGrip, Func<nint, bool> ParkedOn, Action<nint> CancelKey,
        LoosePoint LoosePointWorld, Reach HandReaches, Func<TailDragOne?> Tail, Action<string> TailDragStop);

    private Holds.Slots hands => holds.ActingNow.Hands;

    /// <summary>
    /// Holding hands, you turn round (quickly - they're left where they were): they're on your other side now, so the
    /// hands swap - yours on their side lets go, the other takes their hand that's toward you (theirs swaps too) - instead
    /// of your arm reaching back across you. Walking together they then stay on that side.
    /// </summary>
    private void SwapHandsIfCrossed(nint me, Vector3 myAt, float myYaw, nint who, LedOne? l, Vector3 real, float theirYaw) {
        HandHold? h = null;
        foreach(var one in hands)
            if(one is { Releasing: false, Away: false } && one.Actor == who && ZoneDef.All[one.Zone].Kind == ZoneKind.Hand) { h = one; break; }
        if(h == null || holds.HoldsBoth(me, who)) return;   // (both hands: face to face - nothing to swap)
        var theirAt = l?.At ?? real;
        var toThem = Horizontal(theirAt - myAt);
        if(toThem.LengthSquared() < 0.01f) return;
        // (model +X is a character's left)
        var myLeft = Vector3.Transform(Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, myYaw));
        var lateral = Vector3.Dot(toThem, myLeft);
        if(MathF.Abs(lateral) < 0.12f) return;   // (in front / behind: not decided yet)
        var mySide = lateral > 0 ? 0 : 1;
        // their hand toward you
        // (led: they face your way - so you're on their other side: their hand toward you is the other one to yours.
        // Worked out from where they face only when they're not led - else it flipped while they were still turning)
        int theirSide;
        if(l != null && !l.Releasing) theirSide = 1 - mySide;
        else {
            var theirLeft = Vector3.Transform(Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, theirYaw));
            var theirLateral = Vector3.Dot(-toThem, theirLeft);
            theirSide = MathF.Abs(theirLateral) < 0.12f ? ZoneDef.HandSideOf(h.Zone) : theirLateral > 0 ? 0 : 1;
        }
        // (a leash: only which of your hands holds it matters - their hands are free)
        if(h.Leash) theirSide = ZoneDef.HandSideOf(h.Zone);
        if(mySide == h.Side && theirSide == ZoneDef.HandSideOf(h.Zone)) return;
        // the other hand busy with something else: it stays as it is
        if(mySide != h.Side && hands[mySide] is { Releasing: false } busy && !(busy.Actor == who && busy.Zone == ZoneDef.HandZone(theirSide))) return;
        companions.CloneSay($"turned round - swapping hands (your {SideName[h.Side]} -> {SideName[mySide]}, theirs {SideName[ZoneDef.HandSideOf(h.Zone)]} -> {SideName[theirSide]})");
        if(mySide != h.Side) h.LetGo(HandRelease.HandsParted);
        var hold = HandHold.RetakeHand(mySide, who, ZoneDef.HandZone(theirSide), h,
            weight: mySide == h.Side ? h.Weight : 0, leash: h.Leash);
        hands.Take(mySide, hold);
        grip.StartGrip(hold, hold.Part.SurfaceWorld);
        if(l != null) l.Side = mySide == 0 ? 1f : -1f;   // (walking together: they stay on this side now)
    }

    /// <summary>The key a pair is led under: their copy once it has taken over (else the real one).</summary>
    internal nint LedKey(nint actor) {
        var real = companions.PairOfCopy(actor) is var r and not 0 ? r : actor;
        var copy = companions.PairCopyOf(real);
        if(copy != 0 && led.ContainsKey(copy)) return copy;
        return real;
    }

    private bool selfJumping, selfRunning;
    private Vector3 selfVelocity;
    private Vector3 selfStep;   // how far you moved this frame (the offset written now shows next frame: aimed there)
    // dragged by the tail: how close they're ever kept (m - TailApart: how far they start, TailStretchOff: where it settles),
    // how close nothing pushes them off you, how far round from straight behind you (to the side of the hand with the tail)
    private const float TailKeepLeast = 0.55f, TailKeepOff = 0.4f, TailSpotAngle = 0.5f;
    private const float TailArmOut = 0.85f;   // (pulled along: your arm out this much of its length to their taut tail)
    // (how far off: the tail from their hips to the hand's spot - this much of it reaching back toward you - plus your arm
    // reaching back and down to it - this much of its length - and your shoulder off your middle (m); within these)
    private const float TailApartTail = 0.75f, TailApartArm = 0.6f, TailApartShoulder = 0.1f, TailApartLeast = 0.65f, TailApartMost = 1.2f;
    // (a hand on a tail behind you: still held only this far over to your other side - model m - not reaching across your back)
    // (measured to their hips; let go for that, taken again only this much further on the hand's side: no flickering at the edge)
    internal const float TailAcrossYou = 0.06f, TailAcrossBack = 0.04f;
    // (the ones you're dragging by the tail now - for the hands' posing (Hands.cs): a new set each frame, never changed)
    private volatile HashSet<nint> tailLedNow = new();
    private readonly HashSet<nint> leadPresent = new();   // (UpdateLead's: who's in the game this frame - filled again each time)
    private readonly Dictionary<nint, LedOne> led = new();
    private Vector3 lastSelfAt;
    private bool hadSelfAt;

    internal Vector3 OwnVelocity => selfVelocity;
    internal bool OwnJumping => selfJumping;
    internal bool ByTail(nint who) => tailLedNow.Contains(who);

    // HeldPlayers asks about the real character alone. An actor's offset stays off for their copy too.
    internal bool IsLed(nint who) => led.ContainsKey(who);
    internal bool Leads(nint who) => IsLed(LedKey(who));
    internal Vector3? SpotOf(nint who) => led.TryGetValue(LedKey(who), out var l) ? l.At : null;

    internal void LeadSpots(List<(nint Who, Vector3 At, bool FaceToFace)> spots) {
        foreach(var (who, l) in led) {
            if(l.Releasing || l.External) continue;   // (the one leading you, as a copy: not yours to lead)
            // (dragged by the tail: they face away from you - told as face to face, which turns them round from your way;
            // standing, not - they stay facing as they are)
            spots.Add((who, l.At, l.FaceToFace || (l.ByTail && l.TailPulled)));
        }
    }

    internal void YankStep(nint who, float by) {
        if(led.TryGetValue(LedKey(who), out var l)) l.YankPull = by;
    }

    internal void TurnLedTo(nint who, float facing) {
        if(led.TryGetValue(who, out var l)) l.Facing = facing;
    }

    internal void ForgetLed(nint who) => led.Remove(who);

    private void LetGo(nint who, nint real) {
        if(led.TryGetValue(who, out var l)) l.Releasing = true;
        // (not taken again by itself when you come back or dismount, even with the hold hands key toggled on)
        retakes.RemoveAll(r => r.Real == real);
        grip.CancelKey(real);
    }

    internal void LetGoLed() {
        foreach(var l in led.Values) if(!l.Watch) l.Releasing = true;
    }

    internal void LetGoLeader() {
        foreach(var l in led.Values) if(l.External && !l.Watch) l.Releasing = true;
    }

    /// <summary>Every frame (UI thread): the ones you lead by the hand. They're held by the hand, not glued to you: they
    /// keep about the distance they were at (pulled along when you go further, not swung round when you turn), face the
    /// way you do, and walk forward / back / sideways by how they actually move.</summary>
    internal void UpdateLead(float dt) {
        var self = Objects.LocalPlayer;
        dt = Math.Clamp(dt, 0.001f, 0.1f);
        var between = BetweenAreas;
        if(between) hadSelfAt = false;   // (no step across the teleport)
        companions.UpdateClones(dt, between);
        if(self == null || !config.LeadByHand || Client.IsGPosing) { foreach(var l in led.Values) l.Releasing = true; if(tailLedNow.Count > 0) tailLedNow = new(); StepLed(dt); return; }
        var lead = UpdateSelfMovement(self, dt);
        var present = ReleaseGone(self);
        LetGoOnMounts(self.Address);
        var (holding, following) = HeldAndFollowing(self);
        var tailLed = new HashSet<nint>();
        foreach(var who in holding) LeadOne(self, who, lead, tailLed);
        tailLedNow = tailLed;
        KeepLeashedApart(self, holding, dt);
        ReleaseUnheld(holding, following);
        BreakIfStuck(dt);
        RetakeHands();
        companions.ClearCopyTries(holding, following);
        UpdateHeldIdle(holding, present);
        StepLed(dt);
    }

    private unsafe LeadStep UpdateSelfMovement(IPlayerCharacter self, float dt) {
        var at = self.Position;
        var selfMoved = hadSelfAt ? Horizontal(at - lastSelfAt) : Vector3.Zero;
        selfStep = selfMoved.Length() < 0.6f ? selfMoved : Vector3.Zero;
        var speed = selfMoved.Length() / dt;
        lastSelfAt = at;
        hadSelfAt = true;
        selfJumping = ((CharacterStruct*)self.Address)->IsJumping();
        var control = Control.Instance();
        var moving = speed > 0.4f;
        UpdateSelfGround(at);
        selfVelocity = Vector3.Lerp(selfVelocity, selfMoved / dt, 1 - MathF.Exp(-dt * 10));
        // running when you are: moving with walking off (the game's own walk toggle - not guessed from speed)
        selfRunning = moving && control != null && !control->IsWalking;
        return new(at, selfMoved, selfVelocity, moving, dt);
    }

    private void UpdateSelfGround(Vector3 at) {
        // your own ground (and how far above it you are: jumping - the ones with you go up as much)
        using(perf.Time("lead: ground")) {
            if(!selfGroundKnown || Horizontal(at - selfGroundFrom).Length() > 0.03f || MathF.Abs(at.Y - selfGroundFrom.Y) > 0.05f) {
                selfGround = FloorUnder(at, at.Y) is { } mine && mine <= at.Y + 0.3f && mine > at.Y - 3f ? MathF.Min(mine, at.Y) : at.Y;
                selfGroundFrom = at;
                selfGroundKnown = true;
            }
        }
        selfAboveGround = Math.Clamp(at.Y - selfGround, 0, 4);
    }

    private HashSet<nint> ReleaseGone(IPlayerCharacter self) {
        // a held character gone from the game (out of range - a player, say): the hand lets go of it at once (nothing of
        // it is left to hold - and it mustn't be read any more)
        var present = leadPresent;
        present.Clear();
        foreach(var obj in Objects) present.Add(obj.Address);
        bool Gone(nint actor) => actor != self.Address && !present.Contains(actor) && !companions.IsCopy(actor);
        for(var i = 0; i < holds.Parked.Length; i++) if(holds.Parked[i] is { } aside && Gone(aside.Actor)) holds.ForgetParked(i);   // (one put aside for a grab too)
        for(var i = 0; i < hands.Length; i++)
            if(hands[i] is { } gone && Gone(gone.Actor)) {
                companions.CloneSay($"the one held by the hand is gone (out of range?) - letting go");
                holds.ForgetPartner(gone.Actor);
                led.Remove(gone.Actor);
                hands.Drop(i);
            }
        // (on someone drawn as a Lalafell or a child since: off)
        if(leashLines.RemoveAll(line => !line.Balloon && present.Contains(line.Actor) && DrawnLalafell(line.Actor)) > 0) RenumberLeashes();
        LeashesOffGone(Gone);
        return present;
    }

    private (HashSet<nint> Holding, HashSet<nint> Following) HeldAndFollowing(IPlayerCharacter self) {
        var holding = new HashSet<nint>();
        foreach(var h in hands)
            if(h is { Releasing: false } && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && h.Actor != self.Address) holding.Add(h.Actor);
        foreach(var p in holds.Parked) if(p != null && p.Actor != self.Address) holding.Add(p.Actor);   // (a hand put aside for a grab: still walking together)
        // (dragging someone by the tail - TailDrag.cs, never a plain hold on it: along behind you once you walk off - not
        // started on someone whose tail isn't drawn)
        // (out of reach for now: not - nobody's snapped back to you by a hand that isn't on them; each dragging the other:
        // nobody's dragged)
        foreach(var h in hands)
            if(TailLeadHold(h, self.Address) && !(people.RemoteFor(h!.Actor) is { } tailPair && DragsMyTail(tailPair, self.Address))) holding.Add(h.Actor);
        // (free mode: nobody on a leash is led - they go their own way, as you do)
        foreach(var line in leashLines) if(!leashes.FreeFor(line) && !IsCompanion(line.Actor)) holding.Add(LedKey(line.Actor));   // (a minion on the leash goes its own way)
        // (the pair you carry: at your feet, wherever you go - Carry.cs)
        carrying.CarryLed(holding);
        // a synced pair: led by you only while you lead (whoever pressed a movement key last - LeadSwap.cs) - following
        // them, they're placed by what they send; and one who holds your hand is led by you too, while you lead
        // (a pair: walking hand in hand only once it's agreed - HandConsent.cs)
        holding.RemoveWhere(who => people.IsPair(who) && !people.WalkAgreedWith(who));   // (a leash: once they accepted it - LeashConsent.cs)
        var following = holding.Where(who => people.IsPair(who) && !ILeadActor(who)).ToHashSet();
        holding.ExceptWith(following);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && HoldsMyHand(remote, self.Address) && people.WalkAgreed(remote) && ILead(remote)) holding.Add(LedKey(remote.Owner));
        holding.RemoveWhere(who => !ObjectAlive(who));   // (whatever they're here for: each is read below)
        return (holding, following);
    }

    private readonly record struct LeadStep(Vector3 At, Vector3 Moved, Vector3 Velocity, bool Moving, float Dt);

    private unsafe void LeadOne(IPlayerCharacter self, nint who, LeadStep lead, HashSet<nint> tailLed) {
        var (at, _, _, moving, _) = lead;
        var obj = (GameObjectStruct*)who;
        var real = (Vector3)obj->Position;
        // (swapped over in the window: walked round to the new side first - not swapped straight back for still being on the old one)
        if(!(HoldSwapping && holdSwapSide.ContainsKey(who)))
            SwapHandsIfCrossed(self.Address, at, self.Rotation, who, led.TryGetValue(who, out var crossing) ? crossing : null, real, obj->Rotation);
        var (closer, natural) = HandSpacing(self, who);
        // both their hands in yours, moving off: face to face (your left in their right, your right in their left) -
        // standing (an animation, say), the hands are just held where they are
        var onLeash = leashes.MyLeashOn(who);   // (on your leash: they walk behind you, off to the side - Leash.cs)
        // (carried by you: what's seen of them hangs on you - Carry.cs; their own character keeps just in front of
        // you, facing you: where they'll stand once put down, not inside you)
        var carrySlot = carrying.CarrySlotOf(who);
        var carriedNow = carrySlot >= 0;
        if(carriedNow) { natural = 0.75f; closer = 0.75f; }
        // (both hands picked just now - the window, /slappy cpose: face to face at once, standing too)
        var bothHeld = holds.HoldsBoth(self.Address, who) || holds.HoldsBoth(who, self.Address);
        if(!bothHeld) bothFaceNow.Remove(who);
        // (the further ways - by the neck, round the neck, on the shoulders - HoldPoses.cs: in place at once)
        var exactKind = !onLeash && !carriedNow && holdPoses.KindFor(self.Address, who, bothHeld) is var ek && ek >= 0 && HoldKinds[ek].Exact ? ek : -1;
        // (dragged by the tail - and nothing else of theirs: no hand held either way (that's walking hand in hand), not
        // dragging you too, not on your leash, carried, or in a hold pose)
        var tailHold = !onLeash && !carriedNow && exactKind < 0 && !IHoldHandOf(who) &&
            !(people.RemoteFor(who) is { } tailRemote && (HoldsMyHandOnly(tailRemote, self.Address) || DragsMyTail(tailRemote, self.Address))) ? MyTailDragOn(who) : null;
        var byTail = tailHold != null;
        var faceToFace = !onLeash && (carriedNow || (bothHeld && (exactKind >= 0 || moving || bothFaceNow.Contains(who) || (led.TryGetValue(who, out var already) && already.FaceToFace))));
        // an arm round each other (/slappy cpose - HoldPoses.cs): right at your side, standing too - no trailing, no
        // drag, no falling back and catching up (the walking sliders are for a hand held at arm's length)
        var tight = !onLeash && !faceToFace && natural < float.MaxValue && !holds.FacingPair(self.Address, who) && holdPoses.OnBody(self.Address, who);
        if(tight) closer = MathF.Min(closer, natural);
        // (the further ways - by the neck, round the neck, on the shoulders: no trailing or drag either, face to face too)
        var noDrag = tight || exactKind >= 0;
        if(faceToFace && hands[0] is { } leftHold && hands[1] is { } rightHold &&
           (leftHold.Zone != ZoneDef.HandZone(1) || rightHold.Zone != ZoneDef.HandZone(0))) {
            leftHold.Zone = ZoneDef.HandZone(1);
            rightHold.Zone = ZoneDef.HandZone(0);
            companions.CloneSay("holding both hands - face to face");
        }
        if(!led.TryGetValue(who, out var l)) {
            // (it starts when you move off - standing, they stay where they are; unless they should come closer, or
            // face you)
            // (an NPC still without its copy: taken in hand now - the copy made at once, not only once you walk off: till
            // then it was the real one held, carried, on the leash, and the copy taking over later left it behind)
            var copyNow = config.KeepNpcsInView && obj->ObjectKind != ObjectKind.Pc && !people.IsPair(who) && !IsPetKind(who) && !companions.IsCopy(who) && !companions.CopyTried(who);
            if(!copyNow && !moving && exactKind < 0 && !(onLeash && (placeNow() || leashes.LeashLineOf(who) is { Relocating: true })) && closer >= Horizontal(real - at).Length() - 0.05f &&
               (onLeash || byTail || carriedNow || (HoldNudgeFor(who, faceToFace) == Vector3.Zero && !HoldSwapping && !bothFaceNow.Contains(who)))) return;
            l = StartLeading(self, who, obj, real, at, carriedNow);
        }
        TakeLead(self, who, l, at, carriedNow, byTail);
        if(tailHold != null) {
            WalkByTail(self, who, l, lead, tailHold, tailLed);
            return;
        }
        if(onLeash) {
            WalkOnLeash(self, who, l, lead);
            return;
        }
        var targetApart = onLeash ? l.Apart : tight ? natural : MathF.Min(MathF.Min(l.BaseApart, natural), closer);
        WalkByHand(self, who, l, lead, exactKind,
            new(targetApart, tight, noDrag, faceToFace, carrySlot));
    }

    private (float Closer, float Natural) HandSpacing(IPlayerCharacter self, nint who) {
        // a big height gap: they stand closer (so the smaller one's arm goes up to the hand, not out sideways)
        var closer = float.MaxValue;
        var natural = float.MaxValue;   // (and however far they stood when you took their hand: comfortably close)
        foreach(var h in hands)
            if(h is { Releasing: false } && h.Actor == who && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand) {
                closer = CloserApart(self.Address, h.Side, who, ZoneDef.HandSideOf(h.Zone));
                natural = NaturalApart(self.Address, h.Side, who, ZoneDef.HandSideOf(h.Zone));
                break;
            }
        return (closer, natural);
    }

    private unsafe LedOne StartLeading(IPlayerCharacter self, nint who, GameObjectStruct* obj, Vector3 real, Vector3 at, bool carriedNow) {
        var startYaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, self.Rotation);
        var startSide = Vector3.Dot(Horizontal(real - at), Vector3.Transform(Vector3.UnitX, startYaw)) >= 0 ? 1f : -1f;
        var l = led[who] = new LedOne {
            Side = startSide,
            At = real, LastReal = real, Origin = real, StartRotation = obj->Rotation, Facing = obj->Rotation,
            // NPCs and players who aren't your pairs: moved on your screen (the game keeps drawing them however
            // far you take them); pairs really follow you, so they're only nudged (a drawing offset)
            // (another player who isn't your pair: drawn somewhere else instead - where the game puts them is
            // put back every frame from what the server says, so moving them only drags them about)
            // (an actor of your own: yours to move - really moved, and left where you let it go)
            UsePosition = !people.IsPair(who) && (obj->ObjectKind != ObjectKind.Pc || people.LocalOne(who)),
            Apart = Math.Clamp(Horizontal(real - at).Length(), 0.45f, 0.95f),
        };
        l.BaseApart = l.Apart;
        if(carriedNow) l.BaseApart = l.Apart = 0.75f;
        // an NPC: a copy of it on your screen takes over, so it can't vanish when you take it out of range
        companions.CloneSay($"leading object {obj->ObjectIndex} (kind {obj->ObjectKind}, moved on screen {l.UsePosition}, setting {config.KeepNpcsInView})");
        // (a pet drawn as a person: no copy - the real one held and placed by us, the game's own moving of it,
        // after its owner, swallowed: both writing each frame, it shook on the spot)
        if(IsHumanizedPet(who) && !companions.IsCopy(who) && heldPlayers.HoldReal(who)) l.UsePosition = true;
        else if(config.KeepNpcsInView && l.UsePosition && obj->ObjectKind != ObjectKind.Pc && !IsPetKind(who) && !companions.IsCopy(who)) companions.StartClone(who);
        // a synced pair: a copy of them walks with you on your screen (their mods on it too) - the real one, hidden,
        // really walks along underneath (what everyone else sees)
        // (or - real pairs - their real character, held on your screen and placed by us: no copy at all)
        else if(config.RealPairs && obj->ObjectKind == ObjectKind.Pc && people.IsPair(who) && !companions.IsCopy(who) && heldPlayers.HoldReal(who)) l.UsePosition = true;
        else if(config.PairCopies && obj->ObjectKind == ObjectKind.Pc && people.IsPair(who) && !companions.IsCopy(who)) companions.StartClone(who, true);
        // (test: another player who isn't synced - held and placed by us like a real pair, on your screen only)
        // (never one of our own characters: nobody real under it to hold in place - held so, it only went back to where
        // it stood when let go)
        else if(people.StrangersTest() && obj->ObjectKind == ObjectKind.Pc && !people.IsPair(who) && !people.LocalOne(who) && !companions.IsCopy(who) && heldPlayers.HoldReal(who)) l.UsePosition = true;
        return l;
    }

    private void TakeLead(IPlayerCharacter self, nint who, LedOne l, Vector3 at, bool carriedNow, bool byTail) {
        l.Releasing = false;   // (walking, running, sprinting: they keep up)
        if(HoldSwapping && holdSwapSide.TryGetValue(who, out var swappedTo)) l.Side = swappedTo;
        if(l.External) {
            // you took the lead from them: they stay on the side of you they're on now (their copy was placed by them,
            // on the side their hand is - keeping it there keeps the arms uncrossed)
            var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, self.Rotation);
            var lateral = Vector3.Dot(Horizontal(l.At - at), Vector3.Transform(Vector3.UnitX, yaw));
            if(MathF.Abs(lateral) > 0.05f) l.Side = lateral > 0 ? 1f : -1f;
            companions.CloneSay($"you took the lead - they stay on your {(l.Side > 0 ? "left" : "right")}");
        }
        l.External = false;    // (you lead them now - not placed by what they send)
        if(l.BaseApart <= 0) l.BaseApart = l.Apart;
        if(carriedNow) l.BaseApart = 0.75f;
        if(!byTail) { l.ByTail = false; l.TailPulled = false; }
    }

    private void WalkByTail(IPlayerCharacter self, nint who, LedOne l, LeadStep lead, HandHold tailHold, HashSet<nint> tailLed) {
        var (at, _, _, moving, dt) = lead;
        // dragged by the tail: they stay where they are - walking toward them, or round them, moves nobody; only once
        // you're further off than the hold keeps them are they dragged along after you by it - round behind you, on
        // the side of the hand with their tail, their back (and tail) to you, walking backwards
        var tailFrom = l.At;
        var yawNow = Quaternion.CreateFromAxisAngle(Vector3.UnitY, self.Rotation);
        var sideWay = Vector3.Transform(Vector3.UnitX, yawNow);   // (your left)
        var off = Horizontal(l.At - at);
        var reach = off.Length();
        // (kept as far off as their tail and your arm reaching back to it make: neither cramped nor stretched)
        if(!l.ByTail) { l.ByTail = true; l.TailPulled = false; l.TailKeep = TailApart(self.Address, tailHold); }
        tailLed.Add(who);
        // pulled: once you're past that - and it stays that way while you keep going (only once you stop, or come
        // well back toward them, does it end)
        if(!l.TailPulled && moving && reach > l.TailKeep + 0.03f) l.TailPulled = true;
        else if(l.TailPulled && (!moving || reach < l.TailKeep - 0.35f)) l.TailPulled = false;
        // (pulled: kept just where their tail's pulled taut to your hand with your arm out easily - its base as far
        // from your shoulder as the tail up to the hand, pulled straight, and TailArmOut of your arm. Measured on both
        // of you, not on the tail or the hand: nothing of their swing feeds back into it)
        if(l.TailPulled && TailStretchOff(self.Address, tailHold, out var stretchOff))
            l.TailKeep = Math.Clamp(l.TailKeep - stretchOff * MathF.Min(1f, dt * 3), TailKeepLeast, TailApartMost);
        var walked = PlaceByTail(l, lead, tailHold.Side, yawNow, sideWay, off, reach);
        l.At.Y = LedFeetY(l, dt);
        var tailStep = Horizontal(l.At - tailFrom) / dt;
        l.Moved = Vector3.Lerp(l.Moved, tailStep, 1 - MathF.Exp(-dt * 6));
        // facing: away from you - their tail to you (eased); standing, as they are
        var awayFromYou = Horizontal(l.At - at);
        if(walked && awayFromYou.LengthSquared() > 0.01f) l.Facing = TurnToward(l.Facing, MathF.Atan2(awayFromYou.X, awayFromYou.Z), 6f * dt);
        // (walking backwards while they're dragged along: StepLed's own pick - facing away from the way you go, that's
        // the walk back, its pace by how fast you go - not your animation at its own pace)
        l.MimicAnim = 0;
        l.FaceToFace = false;
        l.WasTrailing = false;
    }

    private static bool PlaceByTail(LedOne l, LeadStep lead, int side, Quaternion yawNow, Vector3 sideWay, Vector3 off, float reach) {
        var (at, _, selfVelocity, _, dt) = lead;
        var walked = false;
        if(l.TailPulled) {
            // dragged along at that distance - and on round behind you, quicker than you're going (so they get there;
            // further off than that, as when it starts: closing it at that pace too, not in one step)
            var most = (selfVelocity.Length() * 1.4f + 1.2f) * dt;
            var keepNow = MathF.Max(l.TailKeep, reach - most);
            var held = reach > keepNow ? new Vector3(at.X, l.At.Y, at.Z) + off / reach * keepNow : l.At;
            var back = Vector3.Transform(-Vector3.UnitZ, yawNow);
            var way = Vector3.Normalize(back * MathF.Cos(TailSpotAngle) + sideWay * (MathF.Sin(TailSpotAngle) * (side == 0 ? 1 : -1)));
            var toSpot = Horizontal(at + way * keepNow - held);
            var length = toSpot.Length();
            l.At = held + (length > most ? toSpot / length * most : toSpot);
            walked = true;
        }
        PushOffYou(l, at, selfVelocity, sideWay, TailKeepOff, side);
        return walked;
    }

    private enum LeashWalk { Relocate, PlaceNow, Free, Front, Behind }

    private void WalkOnLeash(IPlayerCharacter self, nint who, LedOne l, LeadStep lead) {
        var moving = lead.Moving;
        var dt = lead.Dt;
        // on your leash: they stay where they are - walking toward them, or round them, moves nobody; only
        // once you're further than the leash reaches are they pulled along after you (facing the way they're pulled).
        // Pulled along, they swing round to trail behind you off to the side of the hand with their leash - each one
        // in that hand further round than the one before - not right on your heels, or in each other
        var leashFrom = l.At;
        var leashLine = leashes.LeashLineOf(who);
        var yawNow = Quaternion.CreateFromAxisAngle(Vector3.UnitY, self.Rotation);
        var sideWay = Vector3.Transform(Vector3.UnitX, yawNow);   // (your left)
        int spotSide = leashLine?.Side ?? 1, spotSlot = leashLine?.Slot ?? 0;
        var isBalloon = leashLine is { Balloon: true };
        var wantWay = leashes.LeashSpotWay(self.Rotation, spotSide, spotSlot, isBalloon);
        var spotDistance = leashes.LeashSpot(spotSide, spotSlot, isBalloon).Distance * leashes.LeashBodyScaleKnown(who) * Math.Clamp(leashLine?.Length ?? 1, 0.3f, 1f);   // (smaller ones: a shorter leash, closer - free mode's goes shorter than a follow mode's does)
        if(leashLine is { Relocating: true } && (moving || placeNow())) leashLine.Relocating = false;   // (walking: the usual takes them there)
        var walk = leashLine is { Relocating: true } ? LeashWalk.Relocate : placeNow() ? LeashWalk.PlaceNow
            : leashes.FreeFor(leashLine) ? LeashWalk.Free : leashes.FrontFor(leashLine) ? LeashWalk.Front : LeashWalk.Behind;
        var (walked, relocating) = PlaceOnLeash(l, lead, walk, wantWay, spotDistance, sideWay, spotSide, config);
        if(walk == LeashWalk.Relocate && !relocating) leashLine!.Relocating = false;
        l.At.Y = LedFeetY(l, dt);
        var leashStep = Horizontal(l.At - leashFrom) / dt;
        l.Moved = Vector3.Lerp(l.Moved, leashStep, 1 - MathF.Exp(-dt * 6));
        // facing: the way they're going (eased - not every little nudge); standing on their spot (placed there), your way
        if(walked && l.Moved.LengthSquared() > 0.25f) l.Facing = TurnToward(l.Facing, MathF.Atan2(l.Moved.X, l.Moved.Z), 6f * dt);
        else if(placeNow() && !moving) l.Facing = TurnToward(l.Facing, self.Rotation, 4f * dt);
        // (walking only while they're really walked along - standing still they stand still)
        l.MimicAnim = !WalksLikePair(who) ? (ushort)0 : walked && moving ? ledAnimation.SelfMoveTimeline() : relocating ? WalkForward : (ushort)0;
        l.FaceToFace = false;
        l.WasTrailing = false;
    }

    private static (bool Walked, bool Relocating) PlaceOnLeash(LedOne l, LeadStep lead, LeashWalk walk,
        Vector3 wantWay, float spotDistance, Vector3 sideWay, int spotSide, Settings config) {
        var (at, _, selfVelocity, moving, dt) = lead;
        var off = Horizontal(l.At - at);
        var reach = off.Length();
        // pulled: once you're past the leash's length - and it stays that way while you keep going (only once you
        // stop, or come well back toward them, does it end: it flickered on and off every step before)
        if(!l.LeashPulled && moving && reach > spotDistance + 0.03f) l.LeashPulled = true;
        else if(l.LeashPulled && (!moving || reach < spotDistance - 0.35f)) l.LeashPulled = false;
        var walked = false;   // (they're walked along this frame)
        var relocating = false;
        if(walk == LeashWalk.Relocate) {
            // moved to another spot (the leashes window): they walk over to it, you standing
            var spotAt = at + wantWay * spotDistance;
            var toSpot = Horizontal(spotAt - l.At);
            var length = toSpot.Length();
            var most = 1.7f * dt;
            if(length <= most + 0.02f) l.At = new Vector3(spotAt.X, l.At.Y, spotAt.Z);
            else { l.At += toSpot / length * most; walked = relocating = true; }
        } else if(walk == LeashWalk.PlaceNow) {
            // (dev: straight onto their spot - standing too - to see the layout)
            var spotAt = at + wantWay * spotDistance;
            l.At = Vector3.Lerp(l.At, new Vector3(spotAt.X, l.At.Y, spotAt.Z), 1 - MathF.Exp(-dt * 6));
            walked = moving;
        } else if(walk == LeashWalk.Free) {
            // (free mode: nobody's led - whoever's still here from a follow mode stays put till let go)
            l.LeashPulled = false;
        } else if(walk == LeashWalk.Front) {
            // walked in front of you: as you walk they're kept out ahead on their spot (walking toward them walks
            // them on); standing, they stand where they are
            if(moving) {
                var spotAt = at + wantWay * spotDistance;
                var toSpot = Horizontal(spotAt - l.At);
                var most = (selfVelocity.Length() * 1.4f + 1.2f) * dt;
                var length = toSpot.Length();
                l.At += length > most ? toSpot / length * most : toSpot;
                walked = true;
            }
        } else if(l.LeashPulled) {
            // pulled: dragged along at the leash's length - and on round to their own spot, quicker than you're
            // going (so they really get there, not lag behind it)
            var held = reach > spotDistance ? new Vector3(at.X, l.At.Y, at.Z) + off / reach * spotDistance : l.At;
            var spotAt = at + wantWay * spotDistance;
            var toSpot = Horizontal(spotAt - held);
            var most = (selfVelocity.Length() * 1.4f + 1.2f) * dt;
            var length = toSpot.Length();
            l.At = held + (length > most ? toSpot / length * most : toSpot);
            walked = true;
        }
        // (yanked while you're walking: a quick step toward you, turning to you - standing, only their body jerks)
        if(l.YankPull > 0 && !moving) l.YankPull = 0;
        if(l.YankPull > 0) {
            var toYou = Horizontal(at - l.At);
            var gap = toYou.Length();
            var room = gap - config.LeashKeepApart - 0.05f;
            if(room <= 0 || gap < 0.001f) l.YankPull = 0;
            else {
                var yankStep = MathF.Min(MathF.Min(l.YankPull, dt * 3f), room);
                l.At += toYou / gap * yankStep;
                l.YankPull -= yankStep;
                l.Facing = TurnToward(l.Facing, MathF.Atan2(toYou.X, toYou.Z), 10f * dt);
            }
        }
        // (not in you: you walking into them moves them aside - out of your way, not shoved on ahead)
        PushOffYou(l, at, selfVelocity, sideWay, config.LeashKeepApart, spotSide);
        return (walked, relocating);
    }

    private readonly record struct HandWalk(float TargetApart, bool Tight, bool NoDrag, bool FaceToFace, int CarrySlot) {
        internal bool Carried => CarrySlot >= 0;
    }

    private void WalkByHand(IPlayerCharacter self, nint who, LedOne l, LeadStep lead, int exactKind, HandWalk hand) {
        var faceToFace = hand.FaceToFace;
        var dt = lead.Dt;
        // (holding hands: moved off where they'd stand by the window's sliders - left / forward of you)
        // (by the neck: walked in front of the one holding, off to the side of that hand - or, held, a step behind them)
        Vector3? placeOff = null;
        if(exactKind >= 0 && !faceToFace && HoldKinds[exactKind].Place != Vector3.Zero &&
           ShoulderNow(self.Address, 0, out _, out var myArmNow, out _) && ShoulderNow(who, 0, out _, out var theirArmNow, out _)) {
            var p = HoldKinds[exactKind].Place * MathF.Max(myArmNow, theirArmNow) / 0.4604f;
            var iHold = LeadOf(HoldKinds[exactKind], self.Address, myArmNow, who, theirArmNow);
            placeOff = new Vector3(l.Side * MathF.Abs(p.X), 0, iHold ? p.Z : -p.Z);
        }
        var holdNudge = hand.Carried ? Vector3.Zero : HoldNudgeFor(who, faceToFace);
        var nudgeStanding = !lead.Moving && !hand.Tight && !faceToFace && (holdNudge != Vector3.Zero || HoldSwapping);
        var before = l.At;
        PlaceByHand(l, lead, self.Rotation, hand, placeOff, holdNudge, nudgeStanding, config);
        l.At.Y = LedFeetY(l, dt);   // (on their own ground - stairs, ramps - and up with you when you jump)
        var step = Horizontal(l.At - before) / dt;
        l.Moved = Vector3.Lerp(l.Moved, step, 1 - MathF.Exp(-dt * 10));
        // facing: yours (turned toward it smoothly) - face to face: toward you
        l.Facing = TurnToward(l.Facing, faceToFace ? self.Rotation + MathF.PI + CarryAngle(hand.CarrySlot) : self.Rotation, 6f * dt);
        // a pair beside you, walking: your very movement - the animation you're playing (a diagonal strafe too) and
        // the way you face, exactly
        l.MimicAnim = !faceToFace && WalksLikePair(who) ? ledAnimation.SelfMoveTimeline() : (ushort)0;
        if(l.MimicAnim != 0) l.Facing = ledAnimation.SelfDrawnYaw(self.Rotation);   // (as your model's drawn - the game turns it into a diagonal strafe)
        // a copy that came through a teleport has no real one to go back to: let go, it stays where it is
        if(companions.FromTeleport(who)) { l.Origin = l.At; l.StartRotation = l.Facing; }
    }

    private static void PlaceByHand(LedOne l, LeadStep lead, float rotation, HandWalk hand, Vector3? placeOff,
        Vector3 holdNudge, bool nudgeStanding, Settings config) {
        var (at, selfMoved, selfVelocity, moving, dt) = lead;
        var (targetApart, tight, noDrag, faceToFace, carrySlot) = hand;
        Vector3 Beside(Quaternion yaw) => placeOff is { } po ? Vector3.Transform(po, yaw) : Vector3.Transform(Vector3.UnitX, yaw) * l.Side * l.Apart;
        l.Apart += (targetApart - l.Apart) * (1 - MathF.Exp(-dt * (tight ? 5 : 3)));
        // held by the hand: further than they were, they're pulled along (straight toward you) - closer is fine
        var toThem = Horizontal(l.At - at);
        var apart = toThem.Length();
        // drag: a little behind you, pulled along by the hand - more the quicker you go (the drag slider)
        // trail / drag over time: setting off, they're caught out - a lot (80%, or the sliders if more), easing to the
        // sliders over a couple of seconds as they speed up to match you; stopping, it settles slowly to next to
        // nothing (and they drift up beside you)
        var walkingOn = moving && !faceToFace;
        if(walkingOn) { l.WalkingFor += dt; l.StoppedFor = 0; } else { l.WalkingFor = 0; l.StoppedFor += dt; }
        // (the start held for the first 40% of the catch up time - so they really fall back that far, as the same
        // sliders held would - then eased to the sliders over the rest)
        var settleTime = MathF.Max(config.LeadSettle, 0.1f);
        var settle = Math.Clamp((l.WalkingFor - settleTime * 0.4f) / (settleTime * 0.6f), 0f, 1f);
        settle = settle * settle * (3 - 2 * settle);
        float Wanted(float cruise) => walkingOn ? cruise + (config.LeadStart - cruise) * (1 - settle) : MathF.Min(0.05f, cruise);
        float Ease(float now, float wanted) => now + (wanted - now) * (1 - MathF.Exp(-dt * (wanted > now ? 8f : walkingOn ? 1.2f : 1.5f)));
        l.TrailNow = noDrag ? 0 : Ease(l.TrailNow, Wanted(config.LeadTrail));
        l.DragNow = noDrag ? 0 : Ease(l.DragNow, Wanted(config.LeadDrag));
        // (how fast: up at once, down slowly - stopping, the trail fades as they come level)
        var goingNow = selfVelocity.Length();
        l.TrailSpeed += (goingNow - l.TrailSpeed) * (1 - MathF.Exp(-dt * (goingNow > l.TrailSpeed ? 8f : 1.2f)));
        // (behind: a base, more the quicker - walking hand in hand ~0.6 m at full, ~0.25 m at 40%; running more)
        var dragBack = !faceToFace ? l.TrailNow * Math.Clamp(l.TrailSpeed * 0.12f + MathF.Min(l.TrailSpeed, 1f) * 0.3f, 0f, 0.8f) : 0f;
        var keep = MathF.Sqrt(l.Apart * l.Apart + (dragBack + l.DragNow * 0.25f) * (dragBack + l.DragNow * 0.25f)) + 0.08f;
        if(apart > keep) l.At = new Vector3(at.X, l.At.Y, at.Z) + toThem / apart * keep;
        // walking together: they come to your side (the side they started on - it doesn't swap) and keep up;
        // turning on the spot, they stay where they are (no swinging round you)
        if(moving && !faceToFace) {
            // they move with you (your step this frame), and close what's left to your side - so they walk level with
            // you instead of trailing
            var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, rotation);
            var beside = at + Beside(yaw) - Vector3.Transform(Vector3.UnitZ, yaw) * dragBack + Vector3.Transform(holdNudge, yaw);
            // (with drag: they don't take all of your step at once - they lag a moment, getting going, and catch up)
            l.At += selfMoved * (1 - l.DragNow * 0.35f);
            l.At += Horizontal(beside - l.At) * (1 - MathF.Exp(-dt * (noDrag ? 14 : 6) * (1 - l.DragNow * 0.5f)));
        } else if(tight) {
            // (an arm round each other, standing: they come in to your side and turn with you)
            var yawTight = Quaternion.CreateFromAxisAngle(Vector3.UnitY, rotation);
            var besideTight = at + Beside(yawTight) + Vector3.Transform(holdNudge, yawTight);
            l.At += Horizontal(besideTight - l.At) * (1 - MathF.Exp(-dt * 4f));
        } else if(nudgeStanding && !l.WasTrailing) {
            // (moved off where they'd stand by the window's sliders: there, standing too)
            var yawNudge = Quaternion.CreateFromAxisAngle(Vector3.UnitY, rotation);
            var besideNudge = at + Beside(yawNudge) + Vector3.Transform(holdNudge, yawNudge);
            l.At += Horizontal(besideNudge - l.At) * (1 - MathF.Exp(-dt * 4f));
        } else if(!faceToFace && l.StoppedFor < 2f && l.WasTrailing) {
            // just stopped: they drift up beside you as the trail fades (not snapped level - and only a moment, so
            // turning on the spot later doesn't swing them round)
            var yawStop = Quaternion.CreateFromAxisAngle(Vector3.UnitY, rotation);
            var besideStop = at + Beside(yawStop) - Vector3.Transform(Vector3.UnitZ, yawStop) * dragBack + Vector3.Transform(holdNudge, yawStop);
            l.At += Horizontal(besideStop - l.At) * (1 - MathF.Exp(-dt * 2.5f));
        }
        if(walkingOn) l.WasTrailing = true; else if(l.StoppedFor >= 2f) l.WasTrailing = false;
        l.FaceToFace = faceToFace;
        if(faceToFace) {
            // in front of you, facing you (walking, they walk backwards with you)
            // (carried by you: each in their own place round you - Carry.cs)
            var yawFace = Quaternion.CreateFromAxisAngle(Vector3.UnitY, rotation + CarryAngle(carrySlot));
            var inFront = at + Vector3.Transform(Vector3.UnitZ, yawFace) * MathF.Min(l.Apart, 0.75f) + (hand.Carried ? Vector3.Zero : Vector3.Transform(holdNudge, yawFace));
            if(!moving) l.At += Horizontal(inFront - l.At) * (1 - MathF.Exp(-dt * 4));
            else { l.At += selfMoved; l.At += Horizontal(inFront - l.At) * (1 - MathF.Exp(-dt * (noDrag ? 14 : 6))); }
        }
    }

    private void KeepLeashedApart(IPlayerCharacter self, HashSet<nint> holding, float dt) {
        // the ones on your leashes: apart from each other - each pair pushed apart, half each (a while to settle, not
        // snapped - two in the very same spot go their own leash's way)
        if(leashLines.Count > 1) {
            var on = new List<(LedOne L, int Side)>();
            foreach(var line in leashLines)
                if(led.TryGetValue(LedKey(line.Actor), out var leashedOne) && holding.Contains(LedKey(line.Actor))) on.Add((leashedOne, line.Side));
            var leftWay = Vector3.Transform(Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, self.Rotation));
            var keep = config.LeashKeepApart;
            for(var round = 0; round < 2; round++)
                for(var i = 0; i < on.Count; i++)
                    for(var j = i + 1; j < on.Count; j++) {
                        var gap = Horizontal(on[i].L.At - on[j].L.At);
                        var d = gap.Length();
                        if(d >= keep) continue;
                        var away = d > 0.01f ? gap / d : leftWay * (on[i].Side <= on[j].Side ? 1 : -1);
                        var push = away * ((keep - d) * 0.5f * Math.Clamp(dt * 20, 0.2f, 1f));
                        on[i].L.At += push;
                        on[j].L.At -= push;
                    }
        }
    }

    private void ReleaseUnheld(HashSet<nint> holding, HashSet<nint> following) {
        foreach(var (who, l) in led)
            if(!holding.Contains(who) && !l.External) {
                // (they took the lead: their copy stays as it is - now placed by what they send - not let go of)
                if(following.Contains(who)) { l.External = true; l.Releasing = false; }
                else l.Releasing = true;
            }
    }

    // held but not led (standing): they stand idle too - or swim, with you
    private unsafe void UpdateHeldIdle(HashSet<nint> holding, HashSet<nint> present) {
        foreach(var who in new List<nint>(idled.Keys))
            if(!holding.Contains(who) || led.ContainsKey(who) || !present.Contains(who)) { if(present.Contains(who)) ledAnimation.EndHeldIdle(who, idled[who]); idled.Remove(who); }
        foreach(var who in holding)
            if(!led.ContainsKey(who) && ((GameObjectStruct*)who)->ObjectKind != ObjectKind.Pc) ledAnimation.HeldIdle(who, idled);   // (NPCs: a player keeps their own animation)
    }

    /// <summary>Dragged by the tail: how far off you they're kept (m) - their tail from their hips to the hand's spot on it,
    /// and your arm reaching back to it: close enough that it holds, far enough that it isn't cramped against your back.</summary>
    /// <summary>Dragged by the tail: how much further (m, + too far) their tail's base is from your shoulder than its taut
    /// length up to the hand and an arm out easily make.</summary>
    private bool TailStretchOff(nint self, HandHold hold, out float off) {
        off = 0;
        var s = SideName[hold.Side];
        var body = HandBody(self);
        if(!grip.LoosePointWorld(hold.Actor, ZoneDef.All[hold.Zone], 0, out var tailBase, out var length) ||
           !ModelPoint(self, body, $"j_ude_a_{s}", out var shoulder) || !ModelPoint(self, body, $"j_ude_b_{s}", out var elbow) ||
           !ModelPoint(self, body, $"j_te_{s}", out var wrist) || !Root(self, out var at, out var turn, out var scale)) return false;
        var shoulderWorld = at + Vector3.Transform(shoulder * scale, turn);
        var arm = (Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist)) * scale.Y;
        off = Vector3.Distance(shoulderWorld, tailBase) - (length * hold.Grip.GripT + arm * TailArmOut);
        return float.IsFinite(off);
    }

    private float TailApart(nint self, HandHold hold) {
        grip.HandReaches(self, hold.Side, hold.Grip.GripPointWorld, out var armReach, out _);
        var scale = Root(self, out _, out _, out var selfScale) ? selfScale.Y : 1f;
        var tail = hold.Loose ? hold.Grip.ShaftLength * hold.Grip.GripT * TailApartTail : 0.35f;
        var arm = armReach > 0 ? armReach * scale * TailApartArm : 0.35f;
        return Math.Clamp(tail + arm + TailApartShoulder, TailApartLeast, TailApartMost);
    }

    /// <summary>(On your leash, held by the tail) Not in you: you walking into them moves them aside - out of your way, not
    /// shoved on ahead. <paramref name="side"/>: the hand they're on (0 left, 1 right), for which way when they're dead ahead.</summary>
    private static void PushOffYou(LedOne l, Vector3 at, Vector3 selfVelocity, Vector3 sideWay, float keepOff, int side) {
        var fromYou = Horizontal(l.At - at);
        var near = fromYou.Length();
        if(near >= keepOff) return;
        var going = Horizontal(selfVelocity);
        var away = near > 0.001f ? fromYou / near : -sideWay;
        if(going.LengthSquared() > 0.04f) {
            var ahead = Vector3.Normalize(going);
            if(Vector3.Dot(away, ahead) > 0) {
                // (in front of where you're going: to whichever side of your path they're on)
                var across = Vector3.Cross(Vector3.UnitY, ahead);
                var sideOf = Vector3.Dot(fromYou, across);
                if(MathF.Abs(sideOf) < 0.02f) sideOf = side == 0 ? Vector3.Dot(sideWay, across) : -Vector3.Dot(sideWay, across);
                away = Vector3.Normalize(across * MathF.Sign(sideOf) + away * 0.3f);
            }
        }
        l.At += away * (keepOff - near);
    }

    // ---------------------------------------------------------------- you on a mount

    /// <summary>You on a mount.</summary>
    internal static unsafe bool SelfRiding() =>
        Objects.LocalPlayer is { } me && ((CharacterStruct*)me.Address)->Mount.MountId != 0;

    // ---------------------------------------------------------------- held: standing idle (or swimming with you)

    private readonly Dictionary<nint, LedOne> idled = ByAddress.Map<LedOne>();

    // ---- the ground: everyone led stands on their own (stairs, ramps) - not at your height
    private float selfGround, selfAboveGround;
    private Vector3 selfGroundFrom;
    private bool selfGroundKnown;

    /// <summary>The ground under a spot: the game's collision, straight down from a little above <paramref name="near"/>
    /// (a stair or two up) - null: none (a drop, a hole).</summary>
    internal static unsafe float? FloorUnder(Vector3 spot, float near) {
        var origin = new Vector3(spot.X, near + 1.6f, spot.Z);
        if(!FFXIVClientStructs.FFXIV.Common.Component.BGCollision.BGCollisionModule.RaycastMaterialFilter(origin, new Vector3(0, -1, 0), out var hit, 6f)) return null;
        return float.IsFinite(hit.Point.Y) ? hit.Point.Y : null;
    }

    /// <summary>Where a led one's feet go: on the ground under them (looked up again once they've moved a little), eased
    /// up and down steps - plus however far you're off the ground (a jump). No ground there: yours.</summary>
    private float LedFeetY(LedOne l, float dt) {
        var spot = new Vector2(l.At.X, l.At.Z);
        if(!l.GroundKnown || Vector2.Distance(spot, l.GroundFrom) > 0.03f) {
            using(perf.Time("lead: ground")) {
                var from = l.GroundKnown ? MathF.Max(l.GroundY, selfGround) : selfGround;
                var ground = FloorUnder(l.At, from);
                l.GroundY = ground is { } y && MathF.Abs(y - selfGround) < 3f ? y : selfGround;
            }
            l.GroundFrom = spot;
            l.GroundKnown = true;
        }
        if(float.IsNaN(l.FootY) || MathF.Abs(l.FootY - l.GroundY) > 3f) l.FootY = l.GroundY;
        l.FootY += (l.GroundY - l.FootY) * (1 - MathF.Exp(-dt * 14));
        return l.FootY + selfAboveGround;
    }

    /// <summary>Walked along with your own walking animation: a pair - or (test) a player who isn't, held by us.</summary>
    private bool WalksLikePair(nint actor) => people.IsPair(actor) || people.LocalOne(actor) || (people.StrangersTest() && heldPlayers.Holds(actor)) || (IsHumanizedPet(actor) && LedByUs(actor));

    /// <summary>We're leading it - placed by us, or held standing.</summary>
    private bool LedByUs(nint actor) => heldPlayers.Holds(actor) || idled.ContainsKey(actor);

    /// <summary>Draws each led one where they're led (or blending back to where they are), walking the right way.</summary>
    private unsafe void StepLed(float dt) {
        if(led.Count == 0) return;
        var alive = new HashSet<nint>();
        foreach(var obj in Objects) alive.Add(obj.Address);
        companions.AddLiveCopies(alive);
        List<nint>? done = null;
        foreach(var (who, l) in led) {
            if(!alive.Contains(who)) { (done ??= new()).Add(who); continue; }
            var obj = (GameObjectStruct*)who;
            var character = (CharacterStruct*)who;
            companions.HideBehindCopy(who, l.At, ref l.Origin);
            // (a held real one: where the server has them is what they go back to)
            if(heldPlayers.TrueSpot(who) is { } theirs) l.Origin = theirs;
            // (an actor of your own, let go of: it stays where it is, facing as it does - nowhere to go back to)
            if(people.LocalOne(who) && l.Releasing && l.UsePosition) { l.Origin = l.At; l.StartRotation = l.Facing; }
            var real = l.UsePosition ? l.Origin : (Vector3)obj->Position;
            // a copy let go far from where the real one stands: it just goes (the real one shows again, where it is)
            if(l.Releasing && Horizontal(l.At - real).Length() > 3 && companions.IsCopy(who)) { (done ??= new()).Add(who); continue; }
            // really moving themselves (a pair following you): their own walk and turn - only the spot is nudged
            l.RealDelta = Horizontal(real - l.LastReal);
            if(l.RealDelta.Length() > 0.6f) l.RealDelta = Vector3.Zero;   // (a jump in what the server says: not a step)
            l.RealStep = l.RealDelta.Length();
            var reallyMoving = !l.UsePosition && !people.IsPair(who) && l.RealStep / dt > 0.3f;
            l.LastReal = real;
            if(l.Releasing && l.Hidden) { obj->EnableDraw(); l.Hidden = false; }
            if(l.Releasing || (!l.UsePosition && Vector3.Distance(l.At, real) > 60)) {
                l.At = Vector3.Lerp(l.At, real, 1 - MathF.Exp(-dt * 5));
                l.Moved = Vector3.Zero;
                // (turning back to how they faced, as they go back - a pair turns themselves)
                if(!people.IsPair(who)) { l.Facing = TurnToward(l.Facing, l.StartRotation, 6f * dt); obj->SetRotation(l.Facing); }
                if(Vector3.Distance(l.At, real) < 0.05f || (!l.UsePosition && Vector3.Distance(l.At, real) > 60)) {
                    if(l.UsePosition) obj->SetPosition(l.Origin.X, l.Origin.Y, l.Origin.Z);
                    obj->SetDrawOffset(0, 0, 0);
                    character->Timeline.BaseOverride = 0;
                    character->Timeline.TimelineSequencer.SetSlotSpeed((uint)l.SpeedSlot, 1f);
                    UnlockAnim(character, l);
                    if(!people.IsPair(who)) obj->SetRotation(l.StartRotation);   // (another player too: back as they really face)
                    (done ??= new()).Add(who);
                    continue;
                }
            }
            // you on a mount: an NPC (or its copy) is gone till you get off; another player's hand is let go of
            // (a pair rides along themselves)
            if(!l.Releasing && !people.IsPair(who) && SelfRiding()) {
                if(obj->ObjectKind == ObjectKind.Pc) {
                    for(var i = 0; i < hands.Length; i++) if(hands[i] is { } h && h.Actor == who) h.LetGo(HandRelease.HandsParted);
                    l.Releasing = true;
                    companions.CloneSay($"on a mount - letting go of player object {obj->ObjectIndex}");
                    continue;
                }
                // (kept by you meanwhile, so they're there when you get off)
                if(Objects.LocalPlayer is { } rider) {
                    var yawRide = Quaternion.CreateFromAxisAngle(Vector3.UnitY, rider.Rotation);
                    l.At = rider.Position + Vector3.Transform(Vector3.UnitX, yawRide) * l.Side * l.Apart;
                    l.Facing = rider.Rotation;
                }
                l.Riding = true;
                if(!l.Hidden) { obj->DisableDraw(); l.Hidden = true; }
                continue;
            }
            if(l.Hidden) { obj->EnableDraw(); l.Hidden = false; }
            if(l.Riding) {
                // off the mount: down beside you
                l.Riding = false;
                if(Objects.LocalPlayer is { } off) {
                    var yawOff = Quaternion.CreateFromAxisAngle(Vector3.UnitY, off.Rotation);
                    l.At = off.Position + Vector3.Transform(Vector3.UnitX, yawOff) * l.Side * l.Apart;
                }
                l.Anim = 0;
                character->Timeline.BaseOverride = 0;
            }
            // (a pair walking with you for real is still all faked on your screen, like an NPC: placed beside you,
            // your walk / turn / jump borrowed - only their real spot underneath follows yours)
            PlaceLed(who, obj, l, real, dt);
            // jumping with you: taking off, in the air, landing
            if(!l.Releasing) {
                if(selfJumping) { if(l.JumpPhase is 0 or 3) { l.JumpPhase = 1; l.JumpTime = 0; } }
                else if(l.JumpPhase is 1 or 2) { l.JumpPhase = 3; l.JumpTime = 0; }
            } else l.JumpPhase = 0;
            l.JumpTime += dt;
            if(l.JumpPhase == 1 && l.JumpTime > 0.25f) l.JumpPhase = 2;
            if(l.JumpPhase == 3 && l.JumpTime > 0.45f) { l.JumpPhase = 0; l.MovingFor = l.StillFor = 0; }
            if(l.JumpPhase != 0) {
                var jump = l.JumpPhase == 1 ? JumpStart : l.JumpPhase == 2 ? JumpFalling : JumpLanding;
                if(l.Anim != jump) {
                    LockAnim(character, l);
                    character->Timeline.BaseOverride = jump;
                    if(obj->ObjectKind == ObjectKind.Pc) character->Timeline.TimelineSequencer.PlayTimeline(jump);
                    l.Anim = jump;
                    character->Timeline.TimelineSequencer.SetSlotSpeed((uint)l.SpeedSlot, 1f);
                }
                obj->SetRotation(l.Facing);
                continue;
            }
            if(reallyMoving) {
                if(l.Anim != 0) { character->Timeline.BaseOverride = 0; l.Anim = 0; character->Timeline.TimelineSequencer.SetSlotSpeed((uint)l.SpeedSlot, 1f); }
                UnlockAnim(character, l);
                continue;
            }
            // walking or not (with a little patience, so it doesn't flicker), and which way against their facing
            var speed = l.Moved.Length();
            if(speed > 0.35f) { l.MovingFor += dt; l.StillFor = 0; } else if(speed < 0.15f) { l.StillFor += dt; l.MovingFor = 0; }
            var walkingNow = l.Anim != 0 ? l.StillFor < 0.2f : l.MovingFor > 0.08f;
            ushort anim = 0;
            if(walkingNow) {
                var facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, l.Facing);
                // which way: the way you're going (theirs wobbles while they catch up to your side), against their facing
                var going = selfVelocity.LengthSquared() > 0.04f ? selfVelocity : l.Moved;
                var local = Vector3.Transform(going, Quaternion.Inverse(facing));   // +Z ahead, +X their left
                l.Local = local;
                // which way: forward / back or sideways - switching only when the other clearly wins (no flicker)
                var sideways = l.Anim is WalkLeft or WalkRight or RunLeft or RunRight
                    ? MathF.Abs(local.Z) < MathF.Abs(local.X) * 1.3f
                    : MathF.Abs(local.X) > MathF.Abs(local.Z) * 1.3f;
                // walking or running (sprinting too) by how fast; backwards there's only the walk (as for you)
                var running = selfRunning && !l.NoRun;
                var wanted = sideways ? (local.X >= 0 ? (running ? RunLeft : WalkLeft) : (running ? RunRight : WalkRight))
                    : local.Z >= 0 ? (running ? RunForward : WalkForward) : WalkBack;
                anim = speed > 0.15f || l.Anim == 0 ? wanted : l.Anim;
                // (moving as the one leading does: their own animation - whatever the game plays for them)
                if(l.MimicAnim != 0) anim = l.MimicAnim;
            }
            // in the water with you: they swim as you do (your own swimming animation); standing, held by the hand: the
            // idle, if they were doing something else (an emote, a pose, work)
            if(!l.Locked) l.OwnIdle = ledAnimation.StandingIdle(character);
            var swimming = !l.Releasing ? ledAnimation.SelfSwim() : (ushort)0;
            if(swimming != 0) anim = swimming;
            // you turning on the spot: they turn with you, the same way (not slid round)
            else if(!walkingNow && !l.Releasing && ledAnimation.SelfTurning() is var turning && turning != 0) anim = turning;
            // a pair's copy, standing: what the real one (hidden) is doing - their idle pose, an emote - played on it
            var mirrored = false;
            if(anim == 0 && !walkingNow && !l.Releasing && companions.LivePair(who) is { } mirrorOf) {
                var realOne = (CharacterStruct*)mirrorOf.Original;
                var baseNow = realOne->Timeline.TimelineSequencer.GetSlotTimeline(0);
                // (a walk / run / turn / jump there is them moving - or it's stale: hidden, their animation may stop where
                // it was - standing with you, it's the idle)
                anim = baseNow != 0 && !ledAnimation.MovementTimeline(baseNow) ? baseNow : Idle;
                // (the plain idle where they stood in their idle pose before: still that pose - theirs just wasn't
                // started again)
                if(anim == Idle && mirrorOf.StandingBase != 0 && !mirrorOf.Silenced && realOne->Mode == CharacterModes.Normal) anim = mirrorOf.StandingBase;
                mirrored = true;
                // (their other layers - an upper-body emote, say - started on the copy as they start)
                for(uint layer = 1; layer < 14; layer++) {
                    var t = realOne->Timeline.TimelineSequencer.GetSlotTimeline(layer);
                    if(t == l.MirrorLayers[layer]) continue;
                    l.MirrorLayers[layer] = t;
                    if(t != 0) character->Timeline.TimelineSequencer.PlayTimeline(t);
                }
            } else Array.Clear(l.MirrorLayers);
            if(mirrored) { }
            else if(anim == 0 && !l.Releasing && !l.OwnIdle && obj->ObjectKind != ObjectKind.Pc) anim = Idle;   // (NPCs: a player keeps their own animation)
            // moving: their own animation (a pose, an emote) set aside - the game's animation lock, so the walk replaces it
            // instead of being blended into it; standing: back to their own
            var wasLocked = l.Locked;
            if(anim != 0) LockAnim(character, l); else UnlockAnim(character, l);
            if(anim != l.Anim) {
                character->Timeline.BaseOverride = anim;
                // (a player's base animation isn't picked up again on its own - it only changed after a jump: so the
                // new one is started once, now)
                if(anim != 0 && obj->ObjectKind == ObjectKind.Pc) character->Timeline.TimelineSequencer.PlayTimeline(anim);
                l.Anim = anim;
                l.RunMissingFor = 0;
            } else if(anim != 0 && !wasLocked && l.Locked && obj->ObjectKind == ObjectKind.Pc)
                character->Timeline.TimelineSequencer.PlayTimeline(anim);
            // a run that doesn't play (their model hasn't got one): walk instead, quicker
            if(anim is RunForward or RunLeft or RunRight) {
                // (in whichever slot it went to - the animation lock doesn't use the usual one)
                // (players always have one)
                if(obj->ObjectKind != ObjectKind.Pc && SlotOf(character, anim) < 0) {
                    l.RunMissingFor += dt;
                    if(l.RunMissingFor > 0.6f) l.NoRun = true;
                } else l.RunMissingFor = 0;
            }
            // the legs as quick as you're going (sprinting: quicker than a run; a walk standing in for a run: much quicker)
            var yourSpeed = selfVelocity.Length();
            var natural = anim is RunForward or RunLeft or RunRight ? 6f : 2.4f;
            var pace = mirrored || (anim == l.MimicAnim && anim != 0) || anim == 0 || anim == Idle || anim == swimming || anim == ledAnimation.LastTurn ? 1f : Math.Clamp(yourSpeed / natural, 0.6f, l.NoRun ? 3f : 1.6f);
            var slot = anim == 0 ? 0 : SlotOf(character, anim);
            character->Timeline.TimelineSequencer.SetSlotSpeed((uint)Math.Max(slot, 0), pace);
            l.SpeedSlot = Math.Max(slot, 0);
            obj->SetRotation(l.Facing);
        }
        if(done != null)
            foreach(var who in done) {
                led.Remove(who);
                companions.ReleaseCopy(who);
            }
    }

    /// <summary>Draws them at their led spot: by a drawing offset (turned the way it shows up), or - if that does nothing
    /// for them - by moving them on your screen.</summary>
    /// <summary>Swimming, the game draws you lower than where you are (in the water to your shoulders) - but not the ones
    /// you lead (it doesn't know they're swimming): they're lowered so their shoulders are where yours are.</summary>
    private unsafe float SwimDropFor(nint who) {
        if(ledAnimation.SelfSwim() == 0 || Objects.LocalPlayer is not { } self) return 0;
        var me = (GameObjectStruct*)self.Address;
        if(me->DrawObject == null) return 0;
        var myDrop = me->DrawObject->Object.Position.Y - me->Position.Y;
        if(myDrop > -0.005f || myDrop < -3) return 0;
        if(!ShoulderNow(self.Address, 0, out var myShoulder, out _, out _) || !ShoulderNow(who, 0, out var theirShoulder, out _, out _) ||
            !Root(self.Address, out var myRoot, out _, out _) || !Root(who, out var theirRoot, out _, out _)) return myDrop;
        // the water comes to a swimmer's shoulders: theirs go where yours are (they're put at your height, so a taller
        // one sinks by the difference too)
        var mine = myShoulder.Y - myRoot.Y;
        var theirs = theirShoulder.Y - theirRoot.Y;
        if(mine < 0.2f || theirs < 0.2f) return myDrop;
        return Math.Clamp(myDrop + mine - theirs, -2f, 0.5f);
    }

    private unsafe void PlaceLed(nint who, GameObjectStruct* obj, LedOne l, Vector3 real, float dt) {
        l.SwimDrop += ((l.Releasing ? 0 : SwimDropFor(who)) - l.SwimDrop) * (1 - MathF.Exp(-dt * 4));
        if(MathF.Abs(l.SwimDrop) < 0.002f) l.SwimDrop = 0;
        if(l.UsePosition) {
            obj->SetDrawOffset(0, l.SwimDrop + (l.SwimDrop != 0 ? 0 : l.Lift), 0);
            obj->SetPosition(l.At.X, l.At.Y, l.At.Z);
            return;
        }
        // where last frame's offset put them: learn which way an offset comes out (and whether it does anything)
        if(Root(who, out var drawnAt, out _, out _)) {
            var shown = Horizontal(drawnAt - real);
            var written = Horizontal(l.Written);
            if(written.Length() > 0.1f) {
                if(l.RealStep > 0.02f) {
                    // (their real spot moving under it: what's drawn and what's real don't line up this frame - nothing learned)
                } else if(shown.Length() < written.Length() * 0.2f) {
                    l.NoShowFor += dt;
                    // (a player: their position is the server's - never moved instead)
                    if(l.NoShowFor > 0.4f && obj->ObjectKind != ObjectKind.Pc) { l.UsePosition = true; PlaceLed(who, obj, l, real, dt); return; }
                } else if(l.Mode == 0) {
                    l.NoShowFor = 0;
                    var angle = WrapPi(MathF.Atan2(shown.X, shown.Z) - MathF.Atan2(written.X, written.Z));
                    l.MapAngle = l.MapKnown ? l.MapAngle + WrapPi(angle - l.MapAngle) * 0.3f : angle;
                    l.MapKnown = true;
                    // which it is: plain world directions, or turned with their facing (then it's followed exactly as
                    // they turn, not learned behind it)
                    if(l.Mode == 0) {
                        var vote = MathF.Abs(angle) < 0.35f ? 1 : MathF.Abs(WrapPi(angle - l.WrittenFacing)) < 0.35f ? 2 : 0;
                        if(vote != 0 && ++l.ModeVotes >= 3) l.Mode = vote;
                    }
                }
            }
        }
        // (what's written now is drawn next frame - by then they've moved on (a pair really walking with you) and so
        // have you: aimed where both will be, or they jitter by a frame's step)
        var wanted = (l.At + selfStep) - (real + l.RealDelta);
        var turnBack = l.Mode == 1 ? 0 : l.Mode == 2 ? l.Facing : l.MapAngle;
        var write = Vector3.Transform(Horizontal(wanted), Quaternion.CreateFromAxisAngle(Vector3.UnitY, -turnBack));
        l.WrittenFacing = l.Facing;
        write.Y = wanted.Y + l.SwimDrop;
        obj->SetDrawOffset(write.X, write.Y, write.Z);
        l.Written = write;
    }

    /// <summary>Debug (with the hand debug on): what each led one is doing.</summary>
    internal unsafe void DrawLeadDebug() {
        if(!config.HandDebug) return;
        var draw = Dalamud.Bindings.ImGui.ImGui.GetForegroundDrawList();
        companions.DrawCopyDebug(draw);
        foreach(var (who, l) in led) {
            if(!GameGui.WorldToScreen(l.At + Vector3.UnitY * 2.1f, out var at)) continue;
            var name = l.Anim switch { WalkForward => "walk", WalkBack => "walk back", WalkLeft => "walk left", WalkRight => "walk right",
                RunForward => "run", RunLeft => "run left", RunRight => "run right", JumpStart => "jump", JumpFalling => "air", JumpLanding => "land", 0 => "idle", _ => l.Anim.ToString() };
            var text = $"{name} | ahead {l.Local.Z:0.0} left {l.Local.X:0.0} | facing {l.Facing * 180 / MathF.PI:0} you {(Objects.LocalPlayer?.Rotation ?? 0) * 180 / MathF.PI:0} | {(l.UsePosition ? "moved" : $"offset m{l.Mode}")}{(l.NoRun ? " | no run: quick walk" : "")} | playing {(ObjectAlive(who) ? LedAnimation.Playing((CharacterStruct*)who) : "gone")}";
            draw.AddText(at, 0xFF66FFFF, text);
        }
    }

    /// <summary>Everyone led or held standing put back as they were, all at once - their copies gone. (Not actors of your own
    /// and the test copy: whoever calls this takes those away too.)</summary>
    internal void EndLed() {
        foreach(var (who, st) in idled) { try { if(ObjectAlive(who)) ledAnimation.EndHeldIdle(who, st); } catch { } }
        idled.Clear();
        foreach(var l in led.Values) l.Releasing = true;
        for(var i = 0; i < 200 && led.Count > 0; i++) StepLed(1f);
        companions.StopCopies();
    }

    internal static bool BetweenAreas =>
        Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas] ||
        Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51];

    internal (Vector3 At, float Facing, float Side, float Apart, bool Releasing)? LedAt(nint actor) =>
        led.TryGetValue(actor, out var l) ? (l.At, l.Facing, l.Side, l.Apart, l.Releasing) : null;

    internal void SetCopyLift(nint copy, float lift) {
        if(led.TryGetValue(copy, out var l)) l.Lift = lift;
    }

    internal unsafe void ReleaseOriginal(nint actor, bool pair) {
        var l = led[actor];
        var original = (GameObjectStruct*)actor;
        var originalCharacter = (CharacterStruct*)actor;
        UnlockAnim(originalCharacter, l);
        originalCharacter->Timeline.BaseOverride = 0;
        originalCharacter->Timeline.TimelineSequencer.SetSlotSpeed((uint)l.SpeedSlot, 1f);
        original->SetDrawOffset(0, 0, 0);
        if(pair) return;
        // the real one: back where it really stands, as it was - and hidden
        original->SetPosition(l.Origin.X, l.Origin.Y, l.Origin.Z);
        original->SetRotation(l.StartRotation);
        original->DisableDraw();
    }

    internal unsafe void LeadCopy(nint from, nint to, float? lift) {
        var l = led[from];
        // the copy takes over, where the real one was being drawn
        l.Anim = 0;
        l.SpeedSlot = 0;
        l.Locked = false;
        l.UsePosition = true;
        if(lift is { } height) {
            l.Origin = ((GameObjectStruct*)from)->Position;
            l.Lift = height;
        }
        led.Remove(from);
        led[to] = l;
    }

    internal void CopyArrived(nint copy, Vector3 spot, float rotation,
        (float Side, float Apart, int HandSide, int HandZone) trip) {
        led[copy] = new LedOne {
            Side = trip.Side, Apart = trip.Apart, UsePosition = true,
            At = spot, LastReal = spot, Origin = spot, StartRotation = rotation, Facing = rotation,
        };
        // your hand takes its hand again (unless that hand's busy with something else now: then it just stands there)
        if(hands[trip.HandSide] is null or { Releasing: true }) {
            var hold = HandHold.TakeHand(trip.HandSide, copy, spot, trip.HandZone);
            hands.Take(trip.HandSide, hold);
            grip.StartGrip(hold, hold.Part.SurfaceWorld);
        }
    }
}

internal sealed class LedOne {
    public Vector3 At;              // where they're drawn (world)
    public Vector3 Moved;           // how they move (world, per second; eased)
    public float Apart;             // how far from you they stay (as when it started - closer with a big height gap)
    public float BaseApart;         // (as when it started)
    public float Facing, StartRotation;
    public ushort Anim;             // the walk playing (0: none)
    public float MovingFor, StillFor;
    public bool Releasing;
    public Vector3 LastReal;
    public Vector3 Origin;          // where they really stood when it started
    // how a drawing offset shows up (it may come out turned with the character): learned from where they're drawn
    public Vector3 Written;
    public float MapAngle, NoShowFor;
    public bool MapKnown, UsePosition;   // (the offset does nothing for them: their position itself, on your screen)
    public int Mode, ModeVotes;          // the offset: 0 not known yet, 1 in world directions, 2 turned with them
    public float WrittenFacing;
    public float Side;
    public int JumpPhase;                // jumping with you: 1 taking off, 2 in the air, 3 landing
    public float JumpTime;
    public Vector3 Local;               // (debug: how they move against their facing)
    public bool NoRun;
    public bool LeashPulled;
    public bool ByTail;                 // dragged by the tail (TailDrag.cs): along behind you by it, walking backwards
    public float TailKeep;              // (...this far from you - where their tail's taut to your hand, your arm out easily)
    public bool TailPulled;             // (...being pulled along now - kept on till you stop, like the leash's)
    public float YankPull;              // (yanked on your leash: how much further they're pulled toward you)            // (on your leash: being pulled along now - kept on till you stop, no flicker)
    public int SpeedSlot;
    public float SwimDrop;              // swimming with you: drawn this much lower (as the game draws you lower), eased
    public float FootY = float.NaN;     // (their feet's height: on their own ground - eased up / down steps)
    public float GroundY;               // (the ground under them, last looked up...)
    public Vector2 GroundFrom;          // (...here)
    public bool GroundKnown;
    public float Lift;                  // (a pair's copy: drawn this much higher - as their heels have the real one)
    public bool Hidden;                 // you on a mount with no seat for them: not drawn till you get off
    public bool FaceToFace;             // led by both hands: in front of you, facing you
    public float RealStep;              // how far their real spot moved this frame (learning the offset only while it's still)
    public readonly ushort[] MirrorLayers = new ushort[14];
    public ushort MimicAnim;
    public float WalkingFor, StoppedFor, TrailNow, DragNow, TrailSpeed;
    public float StuckFor;              // (a pair this far from where they should be this long: let go - PairBreak.cs)   // (trail / drag over time: a lot setting off, easing as they keep up)
    public bool WasTrailing;            // (a pair walking beside the one leading: that one's own movement animation, played as is)   // (a pair's copy: their animation layers as last copied onto it)
    public bool Watch;                  // (watching: a pair walking someone else by the hand - both shown as copies; Watchers.cs)
    public Vector3? WatchEased;         // (where it's eased to, watching)
    public DateTime WatchRetryAt;
    public bool External;               // (you're the one led: the one leading you, shown as a copy - kept by WalkWithPair, not your hands)
    public Vector3 RealDelta;           // (and which way - the offset written now shows next frame, when they've moved on as much)
    public bool Riding;                 // on the seat behind you
    public bool OwnIdle = true;         // their own animation (before ours): just standing (else, held: the idle replaces it)
    public bool Locked;                 // in the animation lock (by us), and what they were in before
    public CharacterModes WasMode;
    public byte WasParam;                  // their model has no run (some NPCs): a quicker walk instead
    public float RunMissingFor;                   // which side of you they walk on (+1 / -1), from where they were
}

internal sealed class LedAnimation(Action<string> say) {
    // ActionTimeline: normal/walk, walk_b, walk_l, walk_r
    internal const ushort JumpStart = 31, JumpFalling = 32, JumpLanding = 33;   // normal/jump_start, _falling, _landing
    internal const ushort RunForward = 22, RunLeft = 23, RunRight = 24;          // normal/run, run_l, run_r
    internal const ushort WalkForward = 13, WalkBack = 16, WalkLeft = 14, WalkRight = 15;
    internal const ushort Idle = 3;   // normal/idle
    private Dictionary<uint, string>? timelineKeys;
    private ushort lastSwim;

    internal IReadOnlyDictionary<uint, string> TimelineNames() {
        if(timelineKeys == null) {
            timelineKeys = new Dictionary<uint, string>();
            try {
                foreach(var row in Data.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>())
                    timelineKeys[row.RowId] = row.Key.ExtractText();
            } catch(Exception e) { Log.Warning($"[lead] couldn't read the animation names: {e}"); }
        }
        return timelineKeys;
    }

    /// <summary>An animation's name (its ActionTimeline key, e.g. "normal/idle").</summary>
    internal string TimelineKey(uint id) => TimelineNames().TryGetValue(id, out var key) ? key : string.Empty;

    /// <summary>Whether a character is just standing (its own animation: none, or an idle - no emote, no pose).</summary>
    internal unsafe bool StandingIdle(CharacterStruct* character) {
        if(character->Mode is not CharacterModes.Normal) return false;
        var playing = character->Timeline.TimelineSequencer.GetSlotTimeline(0);
        if(playing == 0) return true;
        var key = TimelineKey(playing);
        return key.Length == 0 || key.Contains("idle", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>You swimming (or diving): the animation you're in, for those you hold to swim with you (0: not).</summary>
    internal unsafe ushort SelfSwim() {
        if(Objects.LocalPlayer is not { } self) return 0;
        var playing = ((CharacterStruct*)self.Address)->Timeline.TimelineSequencer.GetSlotTimeline(0);
        if(playing == 0) return 0;
        var key = TimelineKey(playing);
        var swim = key.StartsWith("swim", StringComparison.OrdinalIgnoreCase) || key.Contains("/swim", StringComparison.OrdinalIgnoreCase) ||
            key.StartsWith("dive", StringComparison.OrdinalIgnoreCase) || key.Contains("/dive", StringComparison.OrdinalIgnoreCase);
        // (an action in the water - sprint, an emote: still swimming, they keep the last swim; only a plain movement
        // animation that isn't a swim ends it)
        if(!swim && lastSwim != 0 && !key.StartsWith("normal/", StringComparison.OrdinalIgnoreCase)) return lastSwim;
        var result = swim ? (ushort)playing : (ushort)0;
        if(result != lastSwim) {
            if(result != 0 && lastSwim == 0) say($"you're swimming ({key}) - those you hold swim with you");
            else if(result == 0) say($"you stopped swimming (now {key})");
            lastSwim = result;
        }
        return result;
    }

    private ushort lastTurn;
    internal ushort LastTurn => lastTurn;

    /// <summary>You turning on the spot: the animation you turn in (0: not).</summary>
    internal unsafe ushort SelfTurning() {
        if(Objects.LocalPlayer is not { } self) return 0;
        var playing = ((CharacterStruct*)self.Address)->Timeline.TimelineSequencer.GetSlotTimeline(0);
        if(playing == 0) return 0;
        var key = TimelineKey(playing);
        var turning = key.StartsWith("normal/", StringComparison.OrdinalIgnoreCase) && key.Contains("turn", StringComparison.OrdinalIgnoreCase);
        var result = turning ? (ushort)playing : (ushort)0;
        if(result != lastTurn) { if(result != 0) say($"you're turning on the spot ({key}) - they turn with you"); lastTurn = result; }
        return result;
    }

    /// <summary>Held by your hand, standing (not led): into the idle if they're doing something else (an emote, a pose,
    /// work), or swimming as you are.</summary>
    internal unsafe void HeldIdle(nint who, Dictionary<nint, LedOne> idled) {
        var character = (CharacterStruct*)who;
        if(!idled.TryGetValue(who, out var st)) idled[who] = st = new LedOne();
        if(!st.Locked) st.OwnIdle = StandingIdle(character);
        var swim = SelfSwim();
        var want = swim != 0 ? swim : st.OwnIdle ? (ushort)0 : Idle;
        if(want == 0) { EndHeldIdle(who, st); return; }
        LockAnim(character, st);
        if(!st.Locked) return;   // (in a state that can't be locked: left alone)
        if(st.Anim != want) {
            character->Timeline.BaseOverride = want;
            if(DrivesOwnTimeline(who)) character->Timeline.TimelineSequencer.PlayTimeline(want);
            st.Anim = want;
        }
    }

    internal unsafe void EndHeldIdle(nint who, LedOne st) {
        if(st.Anim == 0 && !st.Locked) return;
        var character = (CharacterStruct*)who;
        character->Timeline.BaseOverride = 0;
        st.Anim = 0;
        UnlockAnim(character, st);
    }

    internal static unsafe string Playing(CharacterStruct* character) {
        var list = new List<string>();
        for(uint i = 0; i < 14; i++) { var t = character->Timeline.TimelineSequencer.GetSlotTimeline(i); if(t != 0) list.Add($"{i}:{t}"); }
        return string.Join(" ", list);
    }

    /// <summary>Which way your model is drawn facing (the game turns it from your facing in a diagonal strafe).</summary>
    internal unsafe float SelfDrawnYaw(float fallback) {
        if(Objects.LocalPlayer is not { } me) return fallback;
        var obj = (GameObjectStruct*)me.Address;
        if(obj->DrawObject == null) return fallback;
        var ahead = Vector3.Transform(Vector3.UnitZ, obj->DrawObject->Object.Rotation);
        return ahead.X * ahead.X + ahead.Z * ahead.Z > 1e-4f ? MathF.Atan2(ahead.X, ahead.Z) : fallback;
    }

    /// <summary>Your own movement animation now (a walk, run, strafe - 0: standing, or something else).</summary>
    internal unsafe ushort SelfMoveTimeline() {
        if(Objects.LocalPlayer is not { } me) return 0;
        var t = ((CharacterStruct*)me.Address)->Timeline.TimelineSequencer.GetSlotTimeline(0);
        return t != 0 && MovementTimeline(t) && !TimelineKey(t).Contains("jump", StringComparison.OrdinalIgnoreCase) ? t : (ushort)0;
    }

    /// <summary>A walk, run, turn, jump or swim (moving about - not an idle, pose or emote).</summary>
    internal bool MovementTimeline(ushort timeline) {
        if(timeline is >= WalkForward and <= 40) return true;   // (the basic walk / run / jump ones)
        var key = TimelineKey(timeline);
        return key.Contains("walk", StringComparison.OrdinalIgnoreCase) || key.Contains("run", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("turn", StringComparison.OrdinalIgnoreCase) || key.Contains("jump", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("move", StringComparison.OrdinalIgnoreCase) || key.Contains("swim", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The animation slot playing that timeline (-1: none).</summary>
    internal static unsafe int SlotOf(CharacterStruct* character, ushort timeline) {
        for(uint i = 0; i < 14; i++) if(character->Timeline.TimelineSequencer.GetSlotTimeline(i) == timeline) return (int)i;
        return -1;
    }

    internal static unsafe void LockAnim(CharacterStruct* character, LedOne l) {
        if(l.Locked) return;
        l.WasMode = character->Mode;
        l.WasParam = character->ModeParam;
        // (a pet drawn as a person is mostly following or fighting: locked anyway, or its own animations play over ours)
        if(l.WasMode is not (CharacterModes.Normal or CharacterModes.EmoteLoop or CharacterModes.InPositionLoop or CharacterModes.AnimLock) && !IsHumanizedPet((nint)character)) return;
        character->SetMode(CharacterModes.AnimLock, 0);
        l.Locked = true;
    }

    internal static unsafe void UnlockAnim(CharacterStruct* character, LedOne l) {
        if(!l.Locked) return;
        l.Locked = false;
        character->Timeline.BaseOverride = 0;
        if(character->Mode == CharacterModes.AnimLock) character->SetMode(l.WasMode, l.WasParam);
    }
}

public sealed partial class Plugin {
    /// <summary>A paired player (sync) - they follow you for real.</summary>
    private bool IsPair(nint actor) {
        if(companions.PairOfCopy(actor) is var real and not 0) actor = real;   // (a pair's copy: who it's a copy of)
        foreach(var (uid, peer) in syncPeers)
            if(byIdent.TryGetValue(peer.Ident, out var here) && here == actor && TryGetAuthorizedOwner(uid, out _)) return true;
        return false;
    }

    private void StopLead() {
        leading.EndLed();
        standIns.KindsBack();   // (the game takes them away by their kind)
        foreach(var own in ownObjects.All) ownObjects.LetGo(own);
    }

    private void CopyGone(nint copy, bool dropHands) {
        if(dropHands) {
            for(var i = 0; i < hands.Length; i++) if(hands[i]?.Actor == copy) hands.Drop(i);
            holds.ForgetPartner(copy);
        }
        leading.ForgetLed(copy);
        handBodies.Remove(copy);
        ForgetSkin(copy);
        Unfollow(copy);
    }

    /// <summary>Your hand (not letting go) holding this one's hand: which of yours, and which of theirs.</summary>
    private bool HeldByMe(nint actor, out int side, out int zone) {
        foreach(var h in hands)
            if(h is { Releasing: false } && h.Actor == actor && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand) { side = h.Side; zone = h.Zone; return true; }
        side = zone = -1;
        return false;
    }

    /// <summary>Hands on one character moved onto another (the NPC and its copy): the spot found again on the new one.</summary>
    private void Retarget(nint from, nint to) {
        carrying.CarryRetarget(from, to);
        foreach(var h in hands)
            if(h != null && h.Actor == from) {
                h.Actor = to;
                h.Spot.ClickedVertex = -1;
                h.Spot.ClickedCloud = null;
                h.Spot.ClickedHit = default;
                h.Spot.SurfMesh = null;
                h.Spot.SurfCloud = null;
                h.Spot.SurfNear = null;
                h.Spot.Anchor = h.Spot.Near = null;
                h.Spot.AnchorCloud = null;
                h.Spot.AnchorSign = h.Spot.NearSign = null;
                h.Spot.Preset = null;
                h.Spot.PresetVertex = -2;
                (h.Spot.Way, h.Spot.RoundWayWas) = (default, default);
            }
        holds.RetargetPartner(from, to);
        // (your leashes on them too - the copy's on the leash now, or the real one again)
        foreach(var line in leashLines) if(line.Actor == from) line.Actor = to;
        // (a balloon: the copy floats on where the real one was - the real one isn't let go of, floating off)
        BalloonRetarget(from, to);
    }

    // ---------------------------------------------------------------- being led (a pair holds your hand and walks off)

    private nint followingLeader;
    private DateTime followAskedAt;
    private readonly Dictionary<string, Vector3> leadFrom = new();

    /// <summary>Every frame (UI thread): a pair holding your hand walks off - your game follows them (/follow).</summary>
    private unsafe void UpdateBeingLed() {
        var self = Objects.LocalPlayer;
        // (walking with them by the game's movement input instead: no /follow)
        if(self == null || !config.FollowWhenLed || Client.IsGPosing || NoFollowHere || VanillaFollowOn || (config.WalkWithPair && walker.IsOn)) { leadFrom.Clear(); followingLeader = 0; if(self != null && (!config.WalkWithPair || !walker.IsOn)) PutTargetBack(); return; }
        var stillHeld = false;
        foreach(var (uid, remote) in remotes) {
            if(remote.Owner == 0) { leadFrom.Remove(uid); continue; }
            var holdsMine = false;
            foreach(var h in remote.Hands)
                if(h is { Releasing: false } && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && h.Actor == self.Address) holdsMine = true;
            if(!holdsMine || !WalkAgreed(remote)) { leadFrom.Remove(uid); continue; }   // (only one you accepted - like walking with them)
            var leader = ObjectAt(remote.Owner);
            if(leader == null) { leadFrom.Remove(uid); continue; }
            stillHeld = true;
            var leaderAt = (Vector3)leader->Position;
            if(!leadFrom.TryGetValue(uid, out var from)) { leadFrom[uid] = leaderAt; continue; }
            // they walked off (a metre or more): follow them - once (it lasts till you move yourself)
            if(Vector3.Distance(leaderAt, from) > 1f && followingLeader != remote.Owner && (DateTime.UtcNow - followAskedAt).TotalSeconds > 3) {
                // (/follow follows the target: theirs for a moment - yours back after, unless you've picked another since)
                if(gameFollowTargetBack == null) gameFollowTargetBack = (Targets.Target, remote.Owner, DateTime.UtcNow);
                foreach(var obj in Objects)
                    if(obj.Address == remote.Owner) { Targets.Target = obj; break; }
                GameCommand("/follow");
                followingLeader = remote.Owner;
                followAskedAt = DateTime.UtcNow;
            }
        }
        if(!stillHeld) followingLeader = 0;
        PutTargetBack();
    }

    /// <summary>Runs a game text command (as if typed in the chat box).</summary>
    internal static unsafe void GameCommand(string command) {
        var ui = UIModule.Instance();
        if(ui == null) return;
        var text = Utf8String.FromString(command);
        ui->ProcessChatBoxEntry(text);
        text->Dtor(true);
    }
}
