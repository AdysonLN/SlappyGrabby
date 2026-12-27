using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace GrabbySlappy;

// Dragged along by the tail (/slappy tail on your target, the "Drag by Tail" tile, its key): a hand of yours takes their
// tail at a spot of its own - its D bone (n_sippo_d / j_sippo_d), whatever circle was clicked - and walking off, you drag
// them along behind you by it, their back and tail to you, walking backwards (LeadWalk.cs). Standing, nobody moves. A
// plain grab of a tail never moves anyone - only this.
//   - Pairs: asked as carrying is (their Carry tick, its prompt - "wants to drag you along by your tail": Carry.cs - a yes
//     once to it is its own, not one to being carried; no answer in 20 s: over); NPCs and your own copies: at once. One at a
//     time. Not in a duty, PvP or GPose (going in: over), not on a mount, nor while carrying or asking to (nor carrying
//     while dragging).
//   - A plain hold on their tail already: that hand's kept, slid to the D bone.
//   - That hand let go of (a click on their tail with its button, a grab of something else with it, the main window's x,
//     let go of everything), or /slappy tail on them again: over.
//   - Sent with the hand ("td", and its "g"): their screen knows it's a drag, not a plain hold - they're walked after you
//     (WalkWithPair.cs). An older client takes it as a plain hold on the tail: nobody walks.
internal sealed class TailDrag(Settings config, Holds holds, Carrying carrying, CarryPoser carryPoser, CarryPeople people,
    Leashes leashes, Leading leading, LooseChains looseChains, Grabbing grabbing, Leading.HandActions grip,
    TailDrag.FindTarget targetFor, Func<float> grabStretch, Func<nint, bool> touchRefused, Func<string, bool> tailDragAccepted) {
    internal delegate bool FindTarget(nint actor, int zone, out Target target);

    private Holds.Slots hands => holds.ActingNow.Hands;

    private sealed class TailDragOne {
        public HandHold Hold = null!;
        public nint Real;                    // (who - the real one, not a copy)
        public string Name = string.Empty;
        public float Along;                  // (where along the tail the hand stays - its D bone)
        public bool Pair, WasOn;             // (a pair: asked - WasOn: they'd said yes, their yes gone again is them pulling free)
        public double FarSince = -1;
        public double AskedAt;               // (a pair: when they were asked - no answer for a while: over)
    }

    private TailDragOne? tailDrag;
    private const float TailDragAlongElse = 0.6f;   // (a tail without a D bone: held this far along it)
    private const float TailDragFar = 20f;          // (m: further apart than this a couple of seconds - over, as carrying is)
    private const double TailDragAskFor = 20;       // (s: a pair that hasn't answered by then - over)

    internal (nint Real, string Name)? Dragged => tailDrag is { } drag ? (drag.Real, drag.Name) : null;
    internal bool Dragging(nint who) => tailDrag != null && tailDrag.Real == who;

    /// <summary>/slappy tail: your target's tail taken, to drag them along by it (a pair: asked first) - the one you drag
    /// targeted: let go. Nobody targeted: who you drag.</summary>
    internal void Command() {
        if(Objects.LocalPlayer is not { } self) return;
        var who = Targets.Target is { } target && target.Address != self.Address ? (people.PairOfCopy(target.Address) is var real and not 0 ? real : target.Address) : 0;
        if(who != 0 && Dragging(who)) { Stop("let go of their tail."); return; }
        if(who == 0) {
            if(tailDrag is { } dragging) Say($"[Slappy & Grabby] dragging {dragging.Name} by the tail{(dragging.Pair && !dragging.WasOn ? " (asked - waiting for them to accept)" : string.Empty)}. /slappy tail on them: let go.");
            else Say("[Slappy & Grabby] you aren't dragging anyone by the tail - target who to drag first.");
            return;
        }
        Start(self, who);
    }

    private void Start(IPlayerCharacter self, nint who) {
        if(tailDrag != null) { Say($"[Slappy & Grabby] you're dragging {tailDrag.Name} by the tail already - let go of them first (/slappy tail on them)."); return; }
        if(!config.Enabled) { Say("[Slappy & Grabby] the plugin is off."); return; }
        if(people.NoFollowHere() || Client.IsGPosing) { Say("[Slappy & Grabby] no dragging by the tail in a duty, PvP or GPose."); return; }
        if(people.SelfRiding()) { Say("[Slappy & Grabby] not from a mount."); return; }
        // (carrying, or asked to - your arms are the carry's - or carried; them on your leash, you on theirs: not this as well)
        if(carrying.CarryCount > 0) { Say("[Slappy & Grabby] not while you carry someone (or have asked to) - put them down first."); return; }
        if(carrying.CarriedBy != 0) { Say("[Slappy & Grabby] not while you're carried."); return; }
        if(leashes.MyLeashOn(who)) { Say($"[Slappy & Grabby] {people.NameOf(who)} is on your leash - take it off first."); return; }
        if(leashes.LeashedBy(who)) { Say($"[Slappy & Grabby] you're on {people.NameOf(who)}'s leash."); return; }
        unsafe { if(IsMinion(who) || Pose(who, out _) == null) { Say("[Slappy & Grabby] only someone with a body like yours can be dragged by the tail."); return; } }
        // (other players: only pairs - they're asked; an NPC, your own copy: nobody to ask)
        var pair = !people.LocalOne(who) && people.IsPlayer(who);
        if(pair && people.RemoteFor(who) is not { Owner: not 0 }) { Say("[Slappy & Grabby] other players: only your pairs can be dragged by the tail."); return; }
        if(touchRefused(who)) { Say($"[Slappy & Grabby] {people.NameOf(who)} has Touch off for you - no hand of yours lands on them."); return; }
        var shown = carryPoser.CarryShown(who);   // (the one drawn for them: a copy, if one stands in)
        if(!HasTailMesh(shown)) {
            // (their skin not read yet: nothing known of a tail - asked for just now)
            if(Skin(shown) == null && !tailKnown.ContainsKey(shown)) Say($"[Slappy & Grabby] can't see {people.NameOf(who)}'s tail yet - try again in a moment.");
            else Say($"[Slappy & Grabby] {people.NameOf(who)} has no tail to grab.");
            return;
        }
        if(LooseChains.TailZone < 0) return;
        var along = TailDragAlong(shown);
        // a hand on their tail already: that one, slid to its spot - else your free hand (the right one first), if it reaches
        HandHold? hold = null;
        foreach(var h in hands)
            if(h is { Releasing: false } && h.Zone == LooseChains.TailZone && (h.Actor == who || h.Actor == shown || people.PairOfCopy(h.Actor) == who)) hold = h;
        if(hold != null) {
            hold.Grip.GripGoal = along;
            // (the mouse still on it: it lets go of it - the hand's kept, but the tail bends to the hand now, not to where
            // the mouse dragged it)
            if(grabbing.PressedPart is { } p && p.Zone == LooseChains.TailZone && p.Actor == hold.Actor) grabbing.ForgetGrabPress();
            looseChains.EndDrag((hold.Actor, ZoneDef.All[LooseChains.TailZone].Name));
        } else {
            var anyFree = false;
            foreach(var side in new[] { 1, 0 }) {
                if(hands[side] is { Releasing: false }) continue;
                anyFree = true;
                if(!TailDragReaches(self.Address, side, shown, along, out var at)) continue;
                hold = HandHold.ForTail(side, shown, LooseChains.TailZone, at, hands[side]?.Weight ?? 0);
                if(targetFor(shown, LooseChains.TailZone, out var t)) {
                    hold.Part.OutwardWorld = Vector3.Normalize(Vector3.Transform(t.Outward, t.RootRotation));
                    hold.Part.UpWorld = Vector3.Normalize(Vector3.Transform(t.BodyUp, t.RootRotation));
                    hold.Part.Size = t.Size;
                }
                if(hands[side] is { } before) before.LetPartGo();
                hands.Take(side, hold);
                grip.StartGrip(hold, at);
                hold.Grip.GripT = hold.Grip.StartT = along;
                looseChains.GripFromPose(hold);
                break;
            }
            if(hold == null) {
                Say(anyFree ? "[Slappy & Grabby] too far away - stand right by them to take their tail." : "[Slappy & Grabby] both your hands are busy - let go of something first.");
                return;
            }
        }
        hold.TailDrag = true;
        tailDrag = new TailDragOne { Hold = hold, Real = who, Name = people.NameOf(who), Along = along, Pair = pair, AskedAt = clock.Elapsed.TotalSeconds };
        Log.Trace("tail drag", $"{(hold.Side == 0 ? "left" : "right")} hand on {tailDrag.Name}'s tail at {along:0.00} along it{(pair ? " - asked" : string.Empty)}");
        Say(pair ? $"[Slappy & Grabby] asked {tailDrag.Name} - once they accept, walking off drags them along by the tail. /slappy tail on them again: never mind."
                 : $"[Slappy & Grabby] you have {tailDrag.Name} by the tail - walk off and they're dragged along behind you. /slappy tail on them again: let go.");
    }

    /// <summary>Over: the hand lets go of their tail (if it still has it).</summary>
    internal void Stop(string why) {
        if(tailDrag is not { } drag) return;
        tailDrag = null;
        if(hands[drag.Hold.Side] == drag.Hold && !drag.Hold.Releasing) {
            drag.Hold.LetGo(HandRelease.TailDragEnded);
        }
        drag.Hold.TailDrag = false;
        if(why.Length > 0) Say($"[Slappy & Grabby] {drag.Name}: {why}");
    }

    /// <summary>(Interaction.cs) A click on the tail you drag them by, with that hand's button: let go. False: not that.</summary>
    internal bool Clicked(Target t, ImGuiMouseButton button) {
        if(tailDrag is not { } drag || t.Zone != LooseChains.TailZone || drag.Hold.Side != (button == ImGuiMouseButton.Right ? 1 : 0)) return false;
        if(t.Actor != drag.Hold.Actor && (people.PairOfCopy(t.Actor) is var real and not 0 ? real : t.Actor) != drag.Real) return false;
        Stop("let go of their tail.");
        return true;
    }

    /// <summary>Every frame: that hand still on their tail (else it's over), a pair's yes, far apart, the grip kept on its spot.</summary>
    internal void Tick() {
        if(tailDrag is not { } drag) return;
        var hold = drag.Hold;
        // (that hand let go of - a click, another grab with it, the x, let go of everything; or they're gone)
        if(hands[hold.Side] != hold || hold.Releasing || !ObjectAlive(hold.Actor)) {
            tailDrag = null;
            hold.TailDrag = false;
            Say($"[Slappy & Grabby] {drag.Name}: not dragged by the tail any more.");
            return;
        }
        if(Objects.LocalPlayer is not { } self) { Stop(string.Empty); return; }
        if(!config.Enabled || people.NoFollowHere()) { Stop("let go of their tail."); return; }
        if(carrying.CarryingNow) { Stop("you carry someone now - you let go of their tail."); return; }
        var now = clock.Elapsed.TotalSeconds;
        if(Root(self.Address, out var here, out _, out _) && Root(hold.Actor, out var there, out _, out _)) {
            if(Vector3.Distance(here, there) > TailDragFar) {
                if(drag.FarSince < 0) drag.FarSince = now;
                else if(now - drag.FarSince > 2) { Stop("too far apart - you let go of their tail."); return; }
            } else drag.FarSince = -1;
        }
        // a pair: dragged once they've said yes (their Carry tick, or the prompt) - their yes gone again: they pulled free
        if(drag.Pair) {
            if(people.RemoteFor(hold.Actor) is not { } theirs) { Stop("gone - you let go of their tail."); return; }
            var mine = Presence.MyIdent();
            if(theirs.Carry.Accepts.Contains(mine) && !theirs.Carry.CarryOnly.Contains(mine)) {
                if(!drag.WasOn) Say($"[Slappy & Grabby] {drag.Name} said yes - walk off and they're dragged along by the tail.");
                drag.WasOn = true;
            } else if(drag.WasOn) { Stop("pulled free - you let go of their tail."); return; }
            else if(theirs.Carry.Denies.Contains(mine)) { Stop("said no - you let go of their tail."); return; }
            else if(now - drag.AskedAt > TailDragAskFor) { Stop("didn't answer - you let go of their tail."); return; }
        }
        // (the grip: on its spot - slid back there if anything moved it; a middle-drag doesn't)
        if(float.IsNaN(hold.Grip.GripGoal) && MathF.Abs(hold.Grip.GripT - drag.Along) > 0.002f) hold.Grip.GripGoal = drag.Along;
    }

    /// <summary>Dragging by the tail agreed with this pair: yours on their tail and they said yes - or theirs on yours, and
    /// you did (both as carrying is).</summary>
    internal bool Agreed(RemotePlayer remote) {
        if(remote.Owner == 0 || Objects.LocalPlayer is not { } self) return false;
        if(leading.MyTailDragOn(remote.Owner, false) != null && remote.Carry.Accepts.Contains(Presence.MyIdent()) && !remote.Carry.CarryOnly.Contains(Presence.MyIdent())) return true;
        return DragsMyTail(remote, self.Address, false) && tailDragAccepted(remote.Uid);
    }

    /// <summary>How far along their tail its D bone is (0 base .. 1 tip, as the hand's grip counts it: along the chain's
    /// line to its tip) - a chain that stops short of it: TailDragAlongElse.</summary>
    private unsafe float TailDragAlong(nint actor) {
        if(LooseChains.TailZone < 0 || !looseChains.Chain(actor, ZoneDef.All[LooseChains.TailZone], out var pose, out var links, out _) || links.Count < 4) return TailDragAlongElse;
        var line = new List<Vector3>();
        if(!looseChains.ChainLine(actor, pose, links, ZoneKind.Tail, line) || line.Count < 5) return TailDragAlongElse;
        float toD = 0, total = 0;
        for(var i = 1; i < line.Count; i++) {
            var piece = Vector3.Distance(line[i - 1], line[i]);
            total += piece;
            if(i <= 3) toD += piece;   // (line[3]: the D bone's joint)
        }
        return total > 1e-5f ? Math.Clamp(toD / total, 0.1f, 0.95f) : TailDragAlongElse;
    }

    /// <summary>That hand reaches their tail's spot that far along it (as a grab of it is let reach - Hands.cs TryStartHands):
    /// the tail bends to meet the hand, so a bit out of reach is fine.</summary>
    private bool TailDragReaches(nint self, int side, nint actor, float along, out Vector3 at) {
        if(!looseChains.PointWorld(actor, ZoneDef.All[LooseChains.TailZone], along, out at, out var lineLength)) return false;
        grip.HandReaches(self, side, at, out var reach, out var distance);
        var takenAgain = reach * (1 + config.LetGoPast / 100f - 0.13f);
        return reach > 0 && (distance - lineLength * along * 0.8f <= MathF.Min(reach + 0.06f, takenAgain) || distance <= MathF.Min(reach * grabStretch() + 0.06f, takenAgain));
    }
}
