using System;

namespace GrabbySlappy;

/// <summary>Crouching, frame by frame: the key and the wheel, who has to be down before the hands reach, and the rest after the kisses. How far down
/// somebody is: Crouching.</summary>
internal sealed class CrouchFrame(Settings config, Keys keys, Crouching crouching, Stances stances, StandingBody standing, ActorSettings actorSettings, Actors ownActors,
    Holds holds, Pairs pairs, PhoneMouse phoneMouse, PhonePoser phonePoser, GposeSession gposeSession) {
    /// <summary>Every frame (UI): the crouch key and the wheel - yours, an actor's whose hands the mouse has, or how far you're bent over something.</summary>
    internal void Update() {
        if(Objects.LocalPlayer is not { } self || !config.Enabled || InPvPMatch) { crouching.Stand(); phoneMouse.WheelForCrouch(false); return; }
        var who = SelfActor()?.Address ?? 0;
        crouching.Whose(self.Address, who, Client.IsGPosing ? actorSettings.GposeSelfCopy()?.Address ?? 0 : 0);
        // (the wheel: taken from the game's window itself while the key's held - never the camera's then)
        var held = keys.Capturing == 0 && config.CrouchKey != 0 && keys.Down(config.CrouchKey);
        phoneMouse.WheelForCrouch(held);
        var notches = phoneMouse.TakeCrouchWheel();
        if(!held) notches = 0f;
        // (Actor Controls: the wheel has the actor you control - yours stays as it is)
        if(notches != 0f && ownActors.Controlled is { } controlled) {
            if(!ownActors.Led(controlled.Address)) Crouching.TurnActor(controlled, notches);
            return;
        }
        // (a hand on a counter, a wall: how far you're bent over it - SurfaceBody.cs)
        if(standing.Wheel(who, notches)) return;
        if(notches != 0f) crouching.Turn(notches);
        // (walked off: up, and standing once they stop - the key still held: kept down, moving or not)
        if(!held && crouching.Yours > 0f && stances.WalkedOff(self.Address)) crouching.Stand();
    }

    /// <summary>(The bone update, before the hands) whoever strokes with a hand (a hand DPS) is crouched first - so the
    /// hand reaches for the shaft where the crouch has put it, not where it was standing. So is whoever has hair, an ear or a tail in
    /// a hand, whose it is, whoever's drunk, and whoever has a phone out.</summary>
    internal void BeforeHands() {
        crouching.Begin();
        stances.BeginStances();   // (whose legs are posed this frame: listed again as they are - KissLegs.cs)
        gposeSession.StanceMovesRun();   // (into GPose / out: the legs as they were, onto the actors - GposeStance.cs)
        static bool Stroking(Holds.Slots? set) { if(set != null) foreach(var h in set) if(h is { Stroking: true, Releasing: false }) return true; return false; }
        var you = SelfActor()?.Address ?? 0;
        var hands = holds.ActingNow.Hands;
        if(you != 0 && Stroking(hands)) crouching.First(you, crouching.Yours);
        // (hair, an ear, the tail in a hand - yours, a pair's, GPose's: the one it's on, and the one holding it, crouched now
        // too - the hand takes it where the crouch has it, not where it'd be standing)
        void LooseHeld(nint holder, Holds.Slots? set) {
            if(set == null) return;
            foreach(var h in set)
                if(h is { Loose: true, Releasing: false }) { crouching.FirstIfDown(h.Actor); crouching.FirstIfDown(holder); }
        }
        if(you != 0) LooseHeld(you, hands);
        foreach(var remote in pairs.All) if(remote.Owner != 0) LooseHeld(remote.Owner, remote.Hands);
        if(Client.IsGPosing) foreach(var (actor, held) in holds.Others) LooseHeld(actor, held);
        foreach(var remote in pairs.All)
            if(remote.Owner != 0 && ObjectAlive(remote.Owner) && Stroking(remote.Hands)) crouching.First(remote.Owner, remote.Crouching.Crouch);
        if(Client.IsGPosing)
            foreach(var (actor, held) in holds.Others)
                if(Stroking(held) && ObjectAlive(actor) && crouching.GposeLevel(actor) is { } level) crouching.First(actor, level);
        standing.CrouchFirst();   // (drunk: down first, then swaying from there - RpTipsyBody.cs)
        phonePoser.LowerPhoneHolders();   // (a phone out: held from where the crouch has them - PhoneCrouch.cs)
    }

    /// <summary>(The bone update, after the kisses) everybody else who's down by hand.</summary>
    internal void AfterKisses() {
        crouching.ApplyYou();
        foreach(var remote in pairs.All) crouching.ApplyPair(remote.Owner, remote.Crouching.Crouch);
        crouching.ApplyOthers();
    }
}
