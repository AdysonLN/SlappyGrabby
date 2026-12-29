using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace GrabbySlappy;

// While a click or grab takes over from following, leave the toggle as it was.
internal enum WalkPace { Keep, Restore, Walk, Run }

/// <summary>Movement command specifying target position, facing, pace, and leash or carry lock flags for Walker.</summary>
internal readonly record struct WalkOrder(Vector3? Target, float Facing, WalkPace Pace, DateTime? FollowingSince,
    bool OnLeash, bool LeashLocked, bool CarryLocked);

/// <summary>Hooks game movement input to steer, jump, click-to-move, or lock the player while following, leashed, or carried.</summary>
internal sealed partial class Walker(Settings mainConfig, Action save, Walker.Input input, Func<ushort> selfSwim, Action<string> say) {
    internal readonly record struct Input(Func<Settings> Settings, Func<bool> Approaching, Action ClaimLead);

    // the game's movement input: summed left / forward / turn (what the keys / stick give), worked out each frame
    private unsafe delegate void RmiWalkDelegate(void* self, float* sumLeft, float* sumForward, float* sumTurnLeft, byte* haveBackwardOrStrafe, byte* a6, byte bAdditiveUnk);
    private unsafe delegate byte RmiWalkIsInputEnabled(void* self);
    private const string RmiWalkSignature = "E8 ?? ?? ?? ?? 80 7B 3E 00 48 8D 3D";
    private const string RmiInputEnabled1Signature = "E8 ?? ?? ?? ?? 84 C0 75 10 38 43 3C";
    private const string RmiInputEnabled2Signature = "E8 ?? ?? ?? ?? 84 C0 75 03 88 47 3F";
    private readonly GameHook<RmiWalkDelegate> walkHook = new("the movement input");
    private RmiWalkIsInputEnabled? walkInput1, walkInput2;
    private readonly Retry walkRetry = new();   // (our part of it failed: left out for a while, your movement yours)

    internal delegate bool Has(ref float left, ref float forward, ref float turn, bool additive);
    /// <summary>A game you're at that has your keys for now (TableGame.cs). False: they're for walking.</summary>
    private Has takes = static (ref float _, ref float _, ref float _, bool _) => false;
    internal void Also(Has asked) => takes = asked;

    internal bool IsOn => walkHook.IsOn;
    internal void StopHook() => walkHook.Off();
    internal string Problem => !walkHook.IsOn ? "Couldn't find the game's movement input (a game update may have moved it) - walking with a pair is off."
        : walkRetry.Rests(clock.Elapsed.TotalSeconds) ? "Walking with a pair failed - tried again in a moment. See /xllog." : string.Empty;

    private Vector3? walkTarget;        // where to walk to now (world) - null: nothing to do
    private DateTime? walkFollowingSince;   // keys held before this don't count
    private float walkFacing = float.NaN;   // keep facing this way while walking (strafing / backpedalling) - NaN: turn to run as usual
    private DateTime facingSaidAt;
    internal DateTime MovedAt { get; private set; }
    internal bool Arrived { get; private set; }
    internal bool Pressing => userInputWas || additiveWas;
    internal bool CarryLocked => carriedLocked;
    internal bool OnLeash => onPairLeash || leashedByPair;
    /// <summary>It's us who have you walk or stay just now, not your keys.</summary>
    internal bool HasYou => walkTarget != null || OnLeash || carriedLocked;
    internal void ResetArrival() => Arrived = false;
    private bool steerSaid, blockedSaid, userInputWas;
    private DateTime userInputFrom;
    private bool heldSaid, mouseWalk, autoRunning;
    private DateTime additiveSaidAt, additiveLastAt, additiveFrom;
    private bool additiveWas;
    private DateTime approachWhyAt;
    private volatile bool carriedLocked;   // (carried by a pair: your keys don't move you - whatever way you'd follow them)
    private volatile bool leashedByPair;   // (you're on a pair's leash - accepted: they move you, you don't)
    private volatile bool onPairLeash;     // (on a pair's leash at all - with the game's /follow your keys still work, but don't take the lead)
    private bool leashedSaid;
    private volatile int gameFollowStopFrames;
    internal void GameFollowStep(bool needed) => gameFollowStopFrames = needed ? 1 : 0;

    /// <summary>As we're loaded, and every frame while it isn't on: one that failed is tried again after a while.</summary>
    internal unsafe void StartHook() {
        var now = clock.Elapsed.TotalSeconds;
        if(!walkHook.Settled(now)) walkHook.Ready(now, () => {
            walkInput1 = Marshal.GetDelegateForFunctionPointer<RmiWalkIsInputEnabled>(Scanner.ScanText(RmiInputEnabled1Signature));
            walkInput2 = Marshal.GetDelegateForFunctionPointer<RmiWalkIsInputEnabled>(Scanner.ScanText(RmiInputEnabled2Signature));
            return Scanner.ScanText(RmiWalkSignature);
        }, WalkDetour);
    }

    private unsafe void WalkDetour(void* self, float* sumLeft, float* sumForward, float* sumTurnLeft, byte* haveBackwardOrStrafe, byte* a6, byte bAdditiveUnk) {
        Presence.OnThread("the movement input");
        // (the second, "additive" pass: what it adds - your both-mouse-buttons walk, it seems - is seen against what it had before)
        float preLeft = *sumLeft, preForward = *sumForward, preTurn = *sumTurnLeft;
        walkHook.Original?.Invoke(self, sumLeft, sumForward, sumTurnLeft, haveBackwardOrStrafe, a6, bAdditiveUnk);
        if(!input.Settings().Enabled) return;
        // (passed out: nobody walks, whatever it is they press)
        if(PassedOut.Me) { *sumLeft = 0; *sumForward = 0; *sumTurnLeft = 0; return; }
        // (in a kart it's what you drive; sat at a table you stay there)
        if(takes(ref *sumLeft, ref *sumForward, ref *sumTurnLeft, bAdditiveUnk != 0)) return;
        if(walkRetry.Rests(clock.Elapsed.TotalSeconds)) return;
        try {
            var since = walkFollowingSince;
            if(bAdditiveUnk != 0) {
                AdditivePass(sumLeft, sumForward, sumTurnLeft, preLeft, preForward, preTurn, since);
                return;
            }
            // yours first: any key / stick of yours takes over
            var userInput = ReadWalkInput(sumLeft, sumForward, sumTurnLeft, out var approaching);
            ApplyWalkLock(ref userInput, sumLeft, sumForward, sumTurnLeft);
            NotePress(userInput, since, sumLeft, sumForward, sumTurnLeft);
            if(StepToStopFollow(userInput, sumForward)) return;
            if(userInput) {
                // following a pair, with keys / auto-run held from before they took the lead: let go of - you walk after them
                if(since is { } began && userInputFrom < began) {
                    *sumLeft = 0; *sumForward = 0; *sumTurnLeft = 0;
                    if(!heldSaid) { heldSaid = true; Log.Information("[lead] they took the lead - your held movement is let go of (press again to lead)"); }
                }
                else { MovedAt = DateTime.UtcNow; return; }
            }
            else heldSaid = false;
            Steer(self, sumLeft, sumForward, sumTurnLeft, haveBackwardOrStrafe, approaching);
        } catch(Exception ex) {
            Log.Error(ex, $"Walking with a pair failed - left out for {walkRetry.Failed(clock.Elapsed.TotalSeconds):0} s.");
            walkTarget = null;
            leashedByPair = false;
        }
    }

    private unsafe void AdditivePass(float* sumLeft, float* sumForward, float* sumTurnLeft, float preLeft, float preForward, float preTurn, DateTime? since) {
        // (on a pair's leash: you don't move yourself - auto-run / the mouse walk's pass undone too)
        if(leashedByPair || carriedLocked) { *sumLeft = preLeft; *sumForward = preForward; *sumTurnLeft = preTurn; return; }
        var added = *sumLeft != preLeft || *sumForward != preForward || *sumTurnLeft != preTurn;
        if(added && (DateTime.UtcNow - additiveSaidAt).TotalSeconds > 2) {
            additiveSaidAt = DateTime.UtcNow;
            Log.Information($"[walk] additive pass: before (forward {preForward:0.00} left {preLeft:0.00} turn {preTurn:0.00}) after (forward {*sumForward:0.00} left {*sumLeft:0.00} turn {*sumTurnLeft:0.00}) - mouse walk {mouseWalk}, auto-run {autoRunning}");
        }
        // what this pass adds is yours too (auto-run comes through here - the game's own "is auto-running" didn't
        // say so): turned on - you take the lead; on from before they took the lead - let go of while you follow
        var addsNow = MathF.Abs(*sumLeft - preLeft) > 0.01f || MathF.Abs(*sumForward - preForward) > 0.01f || MathF.Abs(*sumTurnLeft - preTurn) > 0.01f;
        if(addsNow) additiveLastAt = DateTime.UtcNow;
        // (on: added in the last half second - it needn't add every frame)
        var addingOn = (DateTime.UtcNow - additiveLastAt).TotalSeconds < 0.5;
        if(addingOn && !additiveWas) {
            additiveFrom = DateTime.UtcNow;
            if(!onPairLeash) input.ClaimLead();
            if(since != null) Log.Information($"[lead] you started moving (auto-run / mouse: forward {*sumForward - preForward:0.00}) - you take the lead");
        }
        additiveWas = addingOn;
        var letGo = since is { } start && ((addingOn && additiveFrom < start) || (userInputWas && userInputFrom < start));
        if(since != null && addsNow && (DateTime.UtcNow - additiveSaidAt).TotalSeconds > 1) {
            additiveSaidAt = DateTime.UtcNow;
            Log.Information($"[walk] following - the additive pass adds (forward {*sumForward - preForward:0.00} left {*sumLeft - preLeft:0.00}) - {(letGo ? "let go of" : "kept")}");
        }
        if(addsNow && letGo) { *sumLeft = preLeft; *sumForward = preForward; *sumTurnLeft = preTurn; }
    }

    private unsafe bool ReadWalkInput(float* sumLeft, float* sumForward, float* sumTurnLeft, out bool approaching) {
        // (keys, auto-run, a stick: the game's own movement input, in the main pass)
        // (both mouse buttons held in the game: the game's own walk forward - read straight from the mouse, as it may
        // only come through in the additive pass)
        mouseWalk = (GetAsyncKeyState(0x01) & 0x8000) != 0 && (GetAsyncKeyState(0x02) & 0x8000) != 0 && GameInFront();
        // (auto-run on: yours too - it comes through the additive pass, so it's asked of the game straight)
        autoRunning = FFXIVClientStructs.FFXIV.Client.Game.Control.InputManager.IsAutoRunning();
        // (walking over to grab someone: the mouse held down and dragged turns you / the camera - that isn't you moving
        // yourself; only walking keys / stick / auto-run are)
        // Interaction runs after the walk order, so a grab can have started or ended since.
        approaching = input.Approaching();
        return *sumLeft != 0 || *sumForward != 0 || (*sumTurnLeft != 0 && !approaching) || (mouseWalk && !approaching) || autoRunning;
    }

    private unsafe void ApplyWalkLock(ref bool userInput, float* sumLeft, float* sumForward, float* sumTurnLeft) {
        // on a pair's leash: your keys / stick / auto-run don't move you (they lead - let go of all frees you)
        if(leashedByPair || carriedLocked) {
            if(userInput && !leashedSaid) { leashedSaid = true; Log.Information("[leash] on a pair's leash - your movement is theirs (let go of all to slip off)"); }
            *sumLeft = 0; *sumForward = 0; *sumTurnLeft = 0;
            userInput = false;
        } else leashedSaid = false;
    }

    private unsafe void NotePress(bool userInput, DateTime? since, float* sumLeft, float* sumForward, float* sumTurnLeft) {
        if(userInput && !userInputWas) {   // (a press: you take the lead - not on a leash)
            userInputFrom = DateTime.UtcNow;
            if(!onPairLeash) input.ClaimLead();
            if(since != null) Log.Information($"[lead] you pressed (forward {*sumForward:0.00} left {*sumLeft:0.00} turn {*sumTurnLeft:0.00}, both mouse buttons {mouseWalk}, auto-run {autoRunning}) - you take the lead");
        }
        userInputWas = userInput;
    }

    private unsafe bool StepToStopFollow(bool userInput, float* sumForward) {
        if(userInput) gameFollowStopFrames = 0;   // (you moved yourself: that stopped it anyway)
        else if(gameFollowStopFrames > 0) {
            gameFollowStopFrames--;
            *sumForward = 1f;
            if(gameFollowStopFrames == 0) Log.Information("[walk] a step taken - that stops the game's /follow");
            return true;
        }
        return false;
    }

    private unsafe void Steer(void* self, float* sumLeft, float* sumForward, float* sumTurnLeft, byte* haveBackwardOrStrafe, bool approaching) {
        // (your keys / stick just now: a moment before steering again - short, so after getting yourself unstuck you
        // set off with them at once)
        if(walkTarget is not { } target || (DateTime.UtcNow - MovedAt).TotalSeconds < 0.5) {
            if(approaching && (DateTime.UtcNow - approachWhyAt).TotalSeconds > 1) { approachWhyAt = DateTime.UtcNow; Log.Information($"[hands] walking over: not steering ({(walkTarget == null ? "no target" : "you moved just now")})"); }
            return;
        }
        // (only where the game itself would read movement input now)
        if(walkInput1 == null || walkInput2 == null || walkInput1(self) == 0 || walkInput2(self) == 0) {
            if(!blockedSaid || (approaching && (DateTime.UtcNow - approachWhyAt).TotalSeconds > 1)) { blockedSaid = true; approachWhyAt = DateTime.UtcNow; Log.Information("[walk] the game isn't taking movement input now"); }
            return;
        }
        blockedSaid = false;
        if(Objects.LocalPlayer is not { } me) return;
        var facing = walkFacing;
        float arriveWithin = 0.15f, leaveBeyond = 0.45f;
        var to = target - me.Position;
        to.Y = 0;
        var distance = to.Length();
        // there (and staying put till it's a bit further again - no stop-start shuffling on the spot)
        if(distance < arriveWithin) Arrived = true;
        else if(distance > leaveBeyond) Arrived = false;
        if(Arrived || distance < arriveWithin) {
            // standing: only turning (they turn on the spot - you turn with them)
            if(!float.IsNaN(facing)) {
                var stand = WrapPi(facing - me.Rotation);
                if(MathF.Abs(stand) > 0.05f) {
                    *sumTurnLeft = Math.Clamp(stand * 3f, -1f, 1f);
                    if((DateTime.UtcNow - facingSaidAt).TotalSeconds > 1) {
                        facingSaidAt = DateTime.UtcNow;
                        Log.Information($"[walk] turning on the spot: face {facing * 57.3f:0} now {me.Rotation * 57.3f:0} (turn {*sumTurnLeft:0.00})");
                    }
                }
            }
            return;
        }
        // the way to go, against the way you face (or, with "legacy" movement, the way the camera looks)
        var heading = MathF.Atan2(to.X, to.Z);
        var reference = me.Rotation;
        if((LegacyMovement() || GameCamera.FirstPerson()) && (GameCamera.LookYaw() ?? cameraWay.Yaw(me.Position)) is { } cameraYaw) reference = cameraYaw;
        var relative = heading - reference;
        // (walking pace: half the stick; running, or catching up from further off: all of it)
        var amount = 1f;   // (walk / run: the game's own walk toggle, matched to theirs)
        // a jump to get up something - the short hop up, not the running long jump past it: stand still a moment,
        // then jump with just a tap forward (~0.12 s) and no more input till landed
        if(softJump) {
            if(softJumpAt != null || (DateTime.UtcNow - lastJumpAt).TotalSeconds > 0.12) { lastSteeredAt = DateTime.UtcNow; return; }
            amount = 1f;
        }
        *sumLeft = MathF.Sin(relative) * amount;
        *sumForward = MathF.Cos(relative) * amount;
        // keeping a facing: the game told it's a backpedal / strafe (it doesn't turn you to run), and turned toward the facing -
        // unless the way to go is well behind that facing and not close: a backpedal / sidestep is slow, and fell further and
        // further behind (they turned round and walked off) - then just turn and go, facing again once caught up
        var offFacing = float.IsNaN(facing) ? 0 : MathF.Abs(WrapPi(heading - facing));
        if(!float.IsNaN(facing) && offFacing > 1.75f && distance > 1.2f) {
            if((DateTime.UtcNow - facingSaidAt).TotalSeconds > 1) {
                facingSaidAt = DateTime.UtcNow;
                Log.Information($"[walk] {distance:0.0} m to go, {offFacing * 57.3f:0} off the facing - turning to go (not backpedalling)");
            }
        } else if(!float.IsNaN(facing)) {
            var turn = WrapPi(facing - me.Rotation);
            // (first person: you face where the camera looks - it's the camera that's turned instead, below)
            *sumTurnLeft = GameCamera.FirstPerson() ? 0 : MathF.Abs(turn) > 0.03f ? Math.Clamp(turn * 3f, -1f, 1f) : 0;
            if(MathF.Cos(relative) < 0.95f) *haveBackwardOrStrafe = 1;
            if((DateTime.UtcNow - facingSaidAt).TotalSeconds > 1) {
                facingSaidAt = DateTime.UtcNow;
                Log.Information($"[walk] keep facing: face {facing * 57.3f:0} now {me.Rotation * 57.3f:0} (turn {*sumTurnLeft:0.00}), going {relative * 57.3f:0} off it, " +
                    $"left {*sumLeft:0.00} forward {*sumForward:0.00} strafe/back {*haveBackwardOrStrafe}");
            }
        }
        lastSteeredAt = DateTime.UtcNow;
        if(!steerSaid) { steerSaid = true; Log.Information($"[walk] steering: {distance:0.0} m to go, left {*sumLeft:0.00} forward {*sumForward:0.00} (legacy {LegacyMovement()})"); }
    }

    private readonly CameraWay cameraWay = new();

    // ---- first person, following: you face where the camera looks, so to face the way the one leading you does, the
    // camera is turned there (gently - and not while you move it or yourself)
    private int firstPersonWay, firstPersonWayVote, firstPersonWayVotes;

    internal unsafe void TurnFirstPersonCamera() {
        if(!walkFollowingSince.HasValue || walkTarget == null || float.IsNaN(walkFacing) || !GameCamera.FirstPerson()) return;
        if((DateTime.UtcNow - MovedAt).TotalSeconds < 0.5) return;
        if((GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0) return;   // (you're turning it)
        var gameCamera = GameCamera.Active();
        if(gameCamera == null || GameCamera.LookYaw() is not { } look) return;
        // (which way round the camera's turn goes, here in first person: seen from where it looks)
        var match = 0;
        for(var way = 1; way <= 4; way++) if(MathF.Abs(WrapPi(CameraWay.Facing(way, gameCamera->DirH) - look)) < 0.1f) { match = way; break; }
        if(match != 0) {
            if(match == firstPersonWayVote) firstPersonWayVotes++; else { firstPersonWayVote = match; firstPersonWayVotes = 1; }
            if(firstPersonWayVotes >= 5) firstPersonWay = match;
        }
        if(firstPersonWay == 0) return;
        var dt = Math.Clamp(Dalamud.Bindings.ImGui.ImGui.GetIO().DeltaTime, 0.001f, 0.1f);
        var off = WrapPi(walkFacing - look);
        if(MathF.Abs(off) < 0.02f) return;
        var want = WrapPi(look + off * (1 - MathF.Exp(-dt * 6)));
        gameCamera->DirH = firstPersonWay switch {
            1 => WrapPi(want - MathF.PI), 2 => WrapPi(MathF.PI - want), 3 => want, _ => WrapPi(-want),
        };
    }

    // ---- "legacy" movement: standard for the while (StandardMovement.cs)
    private StandardMovement? standardMovement;
    private StandardMovement Movement => standardMovement ??= new(mainConfig, save, Mine,
        MoveMode, mode => GameConfig.UiControl.Set("MoveMode", mode), line => Log.Warning($"{new OurText(line)}"));

    // ---- ...and the camera not swinging round after you (StillCamera.cs)
    private StillCamera? stillCamera;
    private StillCamera Camera => stillCamera ??= new(mainConfig, save, Mine,
        new(() => GameConfig.UiConfig.TryGet("PadMode", out bool pad) && pad, () => GameConfig.UiControl.TryGet(StillCamera.Name, out uint how) ? how : null, how => GameConfig.UiControl.Set(StillCamera.Name, how)));

    /// <summary>On your way out: the game is about to save its settings, so yours go back first. Your character's still there.</summary>
    private static bool Leaving => Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.LoggingOut];
    private static ulong Mine() => WorldSteady() || Leaving ? LocalCharacterId() : 0;

    /// <param name="moved">You're moved, or walk with somebody: the camera keeps still for it.</param>
    internal void GameSettingsTick(StandardWhy why, bool moved) {
        if(Leaving) { GameSettingsBack(); return; }
        Movement.Tick(clock.Elapsed.TotalSeconds, why);
        Camera.Tick(clock.Elapsed.TotalSeconds, moved);
    }
    internal void GameSettingsOff() => GameSettingsTick(StandardWhy.None, false);
    internal void GameSettingsBack() {
        try { Movement.GiveBack(); } finally { Camera.GiveBack(); }
    }

    private static uint? MoveMode() => GameConfig.UiControl.TryGet("MoveMode", out uint mode) ? mode : null;

    /// <summary>The game's "legacy" movement setting (keys move you the way the camera looks).</summary>
    private static bool LegacyMovement() {
        try { return MoveMode() == StandardMovement.Legacy; } catch { return false; }
    }

    // ---- the game's walk toggle: on while holding hands (leading), matched to the leader's while following - and
    // yours, as it was before any of it, put back once it's all over (one remembered toggle for both: with two, going
    // from leading to following remembered the forced walk as "yours" and left you walking after)
    private bool? walkToggleWas;

    internal static unsafe bool WalkToggleOn() {
        var control = FFXIVClientStructs.FFXIV.Client.Game.Control.Control.Instance();
        return control != null && control->IsWalking;
    }

    private unsafe void SetWalkToggle(bool walk) {
        var control = FFXIVClientStructs.FFXIV.Client.Game.Control.Control.Instance();
        if(control == null) return;
        walkToggleWas ??= control->IsWalking;
        if(control->IsWalking != walk) control->IsWalking = walk;
    }

    internal unsafe void RestoreWalkToggle() {
        var control = FFXIVClientStructs.FFXIV.Client.Game.Control.Control.Instance();
        if(control == null || walkToggleWas is not { } was) return;
        control->IsWalking = was;
        walkToggleWas = null;
    }

    internal void SetOrder(WalkOrder order) {
        carriedLocked = order.CarryLocked;
        leashedByPair = order.LeashLocked;
        onPairLeash = order.OnLeash;
        walkFollowingSince = order.FollowingSince;
        walkTarget = order.Target;
        walkFacing = order.Facing;
        if(order.Pace == WalkPace.Restore) RestoreWalkToggle();
        else if(order.Pace != WalkPace.Keep) SetWalkToggle(order.Pace == WalkPace.Walk);
    }

    internal void Unlock() {
        leashedByPair = false;
        onPairLeash = false;
    }

    internal void Stop() {
        Unlock();
        carriedLocked = false;
        walkTarget = null;
        walkFacing = float.NaN;
        walkFollowingSince = null;
    }

    internal void End() {
        Stop();
        softJump = false;
        softJumpAt = null;
        gameFollowStopFrames = 0;
    }
}
