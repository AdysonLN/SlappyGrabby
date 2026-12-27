using System;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// The hold hands key: held (or on toggle: pressed once on, once off), you hold hands with your target (a pair, or an
// NPC) within 5 m - your target only. You slow-walk at once; a pair comes over to your side by themselves (their plugin walks
// them - told where, like being led), and the hands join as soon as they're there. Let go of the key: the hands part.
internal sealed class HoldHandsKey(Settings config, Keys keys, Holds holds, Leading leading, Leading.People people,
    Leashes leashes, LeashReach leashReach, Companions companions, Names names, Func<RemotePlayer, bool> handsAgreed,
    Action<nint> releaseHandsOn, Action<HandHold, Vector3> startGrip) {
    private Holds.Slots hands => holds.ActingNow.Hands;
    private const float HoldHandsRange = 5f, HoldHandsGrab = 1.0f, HoldHandsBeside = 0.7f;
    private readonly KeyMode holdHandsMode = new();
    private bool holdHandsDown;          // the key held now
    private nint holdHandsWith;          // who (the real one)
    private bool holdHandsSaid;
    private bool holdHandsCommand;   // (/slappy hold: like the key on toggle - on till /slappy hold again, or let go of all)

    internal bool Down => holdHandsDown;
    internal nint With => holdHandsWith;

    internal bool Stop(nint who) {
        if(holdHandsWith != who) return false;
        holdHandsMode.On = false;
        holdHandsWith = 0;
        return true;
    }

    // The window leaves the partner for the next key tick to let go of.
    internal void Off() {
        holdHandsMode.On = false;
        holdHandsCommand = false;
    }

    internal void Stop() {
        Off();
        holdHandsWith = 0;
    }

    /// <summary>/slappy hold: hold hands with your target - again: let go.</summary>
    internal void Command() {
        holdHandsCommand = true;
        holdHandsPress = true;
    }

    private bool holdHandsPress;    // (/slappy hold: a press of the key on toggle, this frame)
    private bool holdHandsKeyWas;   // (on toggle: the key down last frame - each press is one)

    /// <summary>On toggle: a press. Your target's hand already held (or being reached for): let go of them. Someone else
    /// targeted: their hand taken too - whoever's hand you hold already kept. Nobody targeted: let go of everyone.</summary>
    private void HoldHandsTogglePress(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter self) {
        var target = PickHoldHands(self);
        if(target != 0 && (leading.IHoldHandOf(target) || target == holdHandsWith)) {
            if(!leashes.MyLeashOn(target)) releaseHandsOn(target);
            leashes.CancelReach(target);
            if(target == holdHandsWith) { holdHandsWith = 0; holdHandsDown = false; holdHandsJoined = false; }
            if(!AnyHandHeld()) { holdHandsMode.On = false; holdHandsCommand = false; }
            Log.Trace("hold hands", $"toggle: let go of {names.Who(target)}");
            return;
        }
        if(target != 0) {
            // (the one called over before, not joined yet: given up - the new one's called instead)
            if(holdHandsWith != 0 && !leading.IHoldHandOf(holdHandsWith) && leashes.Reaching != holdHandsWith) holdHandsWith = 0;
            holdHandsDown = false;   // (started below, as a key going down)
            holdHandsMode.On = true;
            return;
        }
        if(AnyHandHeld()) {
            foreach(var h in hands) if(h is { Releasing: false, Leash: false } && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand) h.LetGo(HandRelease.HandsParted);
            Log.Trace("hold hands", "toggle: nobody targeted - let go of everyone");
        } else Say("[Slappy & Grabby] target someone within 5 m to hold hands with.");
        holdHandsMode.On = false;
        holdHandsCommand = false;
    }

    internal bool AnyHandHeld() {
        foreach(var h in hands) if(h is { Releasing: false, Leash: false } && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand) return true;
        return false;
    }

    private float holdHandsLostFor;   // (on toggle: how long there's been nobody to hold hands with)
    private bool holdHandsJoined;     // (the hands joined since it went on - parted after that, on toggle: off)

    internal unsafe void Tick() {
        var toggled = true;
        bool on;
        if(toggled) {
            var keyDown = config.HoldHandsKey != 0 && keys.Capturing == 0 && keys.Down(config.HoldHandsKey);
            var pressed = (keyDown && !holdHandsKeyWas) || holdHandsPress;
            holdHandsKeyWas = keyDown;
            holdHandsPress = false;
            if(pressed && config.Enabled && !Client.IsGPosing && Objects.LocalPlayer is { } presser) HoldHandsTogglePress(presser);
            on = holdHandsMode.On;
        } else on = keys.KeyOn(holdHandsMode, config.HoldHandsKey, false);
        // (GPose: left as it is - the hand held going in is held there, and still held coming out)
        if(Client.IsGPosing) return;
        var down = config.Enabled && on;
        if(!down) {
            if(holdHandsDown && holdHandsWith != 0) {
                leashes.CancelReach(holdHandsWith);
                // (clipped on: they stay on the leash - let go of everything unclips)
                if(!leashes.MyLeashOn(holdHandsWith)) releaseHandsOn(holdHandsWith);
                Log.Trace("hold hands", "key let go - hands part");
            }
            holdHandsDown = false;
            holdHandsWith = 0;
            holdHandsSaid = false;
            holdHandsJoined = false;
            return;
        }
        if(Objects.LocalPlayer is not { } self) return;
        if(!holdHandsDown) {
            var pick = PickHoldHands(self);
            // (on toggle, with nobody in range: it doesn't go on at all)
            if(pick == 0) {
                Say("[Slappy & Grabby] target someone within 5 m to hold hands with.");
                holdHandsCommand = false;
                holdHandsMode.On = false;
                Log.Trace("hold hands", "toggle: nobody to hold hands with in 5 m - stays off");
                return;
            }
            holdHandsDown = true;
            holdHandsWith = pick;
            holdHandsLostFor = 0;
            holdHandsJoined = false;
            // (the leash carried: the key clips it on them instead - let go of the key, it's unclipped, back in your hands)
            if(leashes.Carrying && pick != 0 && !leashes.MyLeashOn(pick)) { leashReach.StartLeashReach(pick); return; }
            if(pick != 0 && people.RemoteFor(pick) is { } askedPair && !handsAgreed(askedPair))
                Say($"[Slappy & Grabby] asked {people.NameOf(pick)} to hold hands - waiting for them to accept.");
            if(holdHandsWith == 0) Log.Trace("hold hands", "key held - nobody to hold hands with in 5 m");
            else Log.Trace("hold hands", $"key held - holding hands with {names.Who(holdHandsWith)}");
        }
        // (on toggle: nobody to hold hands with - gone, out of range - for 5 s: it goes off)
        var lost = holdHandsWith == 0 || !ObjectAlive(holdHandsWith) ||
            (!leading.IHoldHandOf(holdHandsWith) && Horizontal((Vector3)((GameObjectStruct*)holdHandsWith)->Position - self.Position).Length() > HoldHandsRange + 1);
        holdHandsLostFor = lost ? holdHandsLostFor + Math.Clamp(Dalamud.Bindings.ImGui.ImGui.GetIO().DeltaTime, 0, 0.1f) : 0;
        // (on toggle: the hands were holding and have parted - walked too far apart, let go some other way: off at once)
        if(holdHandsWith != 0 && leading.IHoldHandOf(holdHandsWith)) holdHandsJoined = true;
        else if(toggled && holdHandsJoined && !leashes.MyLeashOn(holdHandsWith) && leashes.Reaching != holdHandsWith) {
            holdHandsCommand = false;
            holdHandsMode.On = false;
            Log.Trace("hold hands", "toggle: the hands parted - off");
            return;
        }
        if(toggled && holdHandsLostFor > 5) {
            holdHandsCommand = false;
            holdHandsMode.On = false;
            Log.Trace("hold hands", "toggle: nobody to hold hands with for 5 s - off");
            return;
        }
        if(holdHandsWith == 0 || !ObjectAlive(holdHandsWith)) { holdHandsWith = 0; return; }
        if(leashes.Reaching == holdHandsWith) return;   // (the leash going on them - not their hand)
        if(leading.IHoldHandOf(holdHandsWith) || leashes.LeashedBy(holdHandsWith) || leashes.MyLeashOn(holdHandsWith)) return;
        var theirAt = (Vector3)((GameObjectStruct*)holdHandsWith)->Position;
        var off = Horizontal(theirAt - self.Position);
        if(off.Length() > HoldHandsRange + 1) return;
        if(off.Length() > HoldHandsGrab) {
            if(!holdHandsSaid) { holdHandsSaid = true; Log.Trace("hold hands", $"waiting for them to come over ({off.Length():0.0} m)"); }
            return;
        }
        // here: the hand toward them takes theirs (their hand toward you - side by side, facing the same way)
        var mySide = SideToward(self.Position, self.Rotation, theirAt);
        if(hands[mySide] is { Releasing: false } busy && busy.Actor != holdHandsWith) return;
        var hold = HandHold.TakeHand(mySide, holdHandsWith, theirAt);
        hands.Take(mySide, hold);
        startGrip(hold, hold.Part.SurfaceWorld);
        Log.Trace("hold hands", "holding hands");
    }

    /// <summary>0: they're on your left (your left hand toward them), 1: your right.</summary>
    internal static int SideToward(Vector3 me, float myYaw, Vector3 them) {
        var myLeft = Vector3.Transform(Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, myYaw));
        return Vector3.Dot(Horizontal(them - me), myLeft) >= 0 ? 0 : 1;
    }

    /// <summary>Your target (a pair, or an NPC) in 5 m - nobody else (0: none).</summary>
    internal nint PickHoldHands(IPlayerCharacter self) {
        if(Targets.Target is not ICharacter target || target.Address == self.Address) return 0;
        var real = companions.PairOfCopy(target.Address) is var r and not 0 ? r : target.Address;
        unsafe { if(IsMinion(real) || Pose(real, out _) == null) return 0; }   // (a minion, a creature: no hand like ours to hold)
        if(leashes.Carrying && leashes.MyLeashOn(real)) return 0;   // (on your leash already)
        var near = Vector3.Distance(target.Position, self.Position) <= HoldHandsRange;
        // (another player: only a pair - a clone (a copy, no real player behind it) is fine, like an NPC)
        var clone = target.EntityId == 0xE0000000 || target.ObjectIndex >= 200;
        return near && (target is not IPlayerCharacter || clone || people.IsPair(real)) ? real : 0;
    }

    /// <summary>(Your hands' state:) the pair you're calling over with the key - where to come to, beside you.</summary>
    internal Vector3? CallSpot(nint who) {
        if(!holdHandsDown || holdHandsWith == 0 || Objects.LocalPlayer is not { } self) return null;
        var real = companions.PairOfCopy(who) is var r and not 0 ? r : who;
        if(real != holdHandsWith || leading.IHoldHandOf(holdHandsWith) || !people.IsPair(real)) return null;
        unsafe {
            var theirAt = (Vector3)((GameObjectStruct*)real)->Position;
            var side = SideToward(self.Position, self.Rotation, theirAt);
            var myLeft = Vector3.Transform(Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, self.Rotation));
            return self.Position + myLeft * (side == 0 ? HoldHandsBeside : -HoldHandsBeside);
        }
    }
}

internal sealed partial class LeashCommands {
    /// <summary>/slappy yank: a yank on your target's leash - or, no target on one, the first one on your leash.</summary>
    internal void YankCommand(LeashYanks leashYanks) {
        if(Objects.LocalPlayer is not { } self) return;
        if(leashes.Count == 0) { Say("[Slappy & Grabby] nobody's on your leash."); return; }
        var who = leashes.Mine[0].Actor;
        if(Targets.Target is { } target) {
            var real = companions.PairOfCopy(target.Address) is var r and not 0 ? r : target.Address;
            if(leashes.LeashLineOf(real) != null) who = real;
        }
        leashYanks.TriggerYank(self.Address, who);
    }
}
