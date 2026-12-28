using System;
using System.Numerics;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

internal sealed partial class Walker {
    private DateTime lastSteeredAt, stuckSince, lastJumpAt;
    private Vector3 stuckFrom;
    private int stuckJumps;
    private bool softJump;   // jumping to get up something (StuckJump): walking pace till landed
    private DateTime? softJumpAt;   // (slowed down to a walk first - then the jump)
    private string softJumpWhy = string.Empty;

    private enum JumpKind { None, Short, Long }
    private float longJumpReach = 3.5f;          // how far a running jump goes (measured as you jump, flat ones)
    private Vector3? jumpFrom;                   // (where the jump being measured took off)
    private bool jumpFromRunning;

    /// <summary>The ground height under a spot (the game's collision, straight down from above) - null: none near (a hole / a drop).</summary>
    private static unsafe float? GroundAt(Vector3 spot, float around) {
        var origin = new Vector3(spot.X, around + 3, spot.Z);
        if(!FFXIVClientStructs.FFXIV.Common.Component.BGCollision.BGCollisionModule.RaycastMaterialFilter(origin, new Vector3(0, -1, 0), out var hit, 8)) return null;
        return hit.Point.Y;
    }

    /// <summary>On the way to the point: a ledge right in front (a short hop up it) - or a gap with ground past it
    /// a running jump reaches (a long jump, from the edge)?</summary>
    private JumpKind PlanJump(Vector3 me, Vector3 target, out string why) {
        why = string.Empty;
        var way = target - me;
        way.Y = 0;
        var distance = way.Length();
        if(distance < 0.3f) return JumpKind.None;
        way /= distance;
        // a ledge right in front (~0.45 m - only once you're at the edge): a short hop up
        var near = GroundAt(me + way * MathF.Min(distance, 0.45f), me.Y);
        if(near is { } ground && ground - me.Y is > 0.5f and < 2.6f) { why = $"a ledge {ground - me.Y:0.0} m up right in front - short hop"; return JumpKind.Short; }
        // a gap: no ground (or far below) - and past it, ground again: jump from the edge, if a running jump gets there
        var gapStart = -1f;
        for(var d = 0.3f; d <= MathF.Min(distance + 0.6f, 6f); d += 0.3f) {
            var g = GroundAt(me + way * d, me.Y);
            var hole = g is not { } at || at < me.Y - 1.2f;
            if(gapStart < 0) {
                if(hole) gapStart = d;
                else if(d > 0.7f) return JumpKind.None;   // (solid ground right ahead: no gap here yet)
                continue;
            }
            if(hole || g!.Value - me.Y > 1.5f) continue;
            // ground again d ahead
            if(gapStart > 0.7f) return JumpKind.None;                  // (the edge isn't here yet: keep running)
            if(d > longJumpReach * 0.95f) { why = string.Empty; return JumpKind.None; }   // (too far to make it)
            why = $"a {d - gapStart:0.0} m gap - running jump to land {d:0.0} m ahead (reach {longJumpReach:0.0} m)";
            return JumpKind.Long;
        }
        return JumpKind.None;
    }

    /// <summary>A jump landed: how far a running one went (flat ones only) - so gaps are judged by your real reach.</summary>
    private unsafe void MeasureJump(Vector3 me, bool jumping) {
        if(jumpFrom is not { } from) return;
        if(jumping || (DateTime.UtcNow - lastJumpAt).TotalSeconds < 0.3) return;
        jumpFrom = null;
        if(!jumpFromRunning || MathF.Abs(me.Y - from.Y) > 0.5f) return;
        var went = FlatDistance(me, from);
        if(went is < 1f or > 8f) return;
        longJumpReach = longJumpReach * 0.6f + went * 0.4f;
        Log.Information($"[walk] running jump went {went:0.0} m - reach now {longJumpReach:0.0} m");
    }

    internal void CancelIdleJump() {
        // (not walking anywhere any more: no hop waiting)
        if((DateTime.UtcNow - lastSteeredAt).TotalSeconds > 0.5) { softJump = false; softJumpAt = null; }
    }

    /// <summary>Walking somewhere but not getting anywhere (a ledge, a fence): jump - the game's own Jump.</summary>
    internal unsafe void StuckJump(bool clickMove) {
        if(Objects.LocalPlayer is not { } me) return;
        var now = DateTime.UtcNow;
        // (landed: back to the usual pace)
        if(softJumpAt is { } jumpAt) {
            if(now >= jumpAt) { softJumpAt = null; Jump(softJumpWhy); }
            return;
        }
        var jumping = ((CharacterStruct*)me.Address)->IsJumping();
        MeasureJump(me.Position, jumping);
        if(softJump && (now - lastJumpAt).TotalSeconds > 0.3 && !jumping) softJump = false;
        // a ledge / a gap coming up: jump as you get there (not once stuck against it)
        if(!softJump && !jumping && (now - lastJumpAt).TotalSeconds > 1.2 && (now - lastSteeredAt).TotalSeconds < 0.2 && walkTarget is { } target)
            switch(PlanJump(me.Position, target, out var why)) {
                case JumpKind.Short:
                    softJump = true;   // (a moment's stop, then the hop with a tap forward)
                    softJumpWhy = why;
                    softJumpAt = now.AddSeconds(0.08);
                    return;
                case JumpKind.Long:
                    Jump(why);         // (running on: the long jump)
                    return;
            }
        var flat = me.Position - stuckFrom;
        flat.Y = 0;
        // (not steering just now - there, or the game isn't taking input - or getting somewhere: not stuck)
        if((now - lastSteeredAt).TotalSeconds > 0.2 || flat.Length() > 0.25f) {
            if(flat.Length() > 1f) stuckJumps = 0;
            stuckFrom = me.Position;
            stuckSince = now;
            return;
        }
        if((now - stuckSince).TotalSeconds < 0.5 || (now - lastJumpAt).TotalSeconds < 1.2) return;
        if(clickMove && stuckJumps >= 3) {
            clickQueue.Clear();
            walkTarget = null;
            say("click-to-move: stuck even jumping - gave up");
            return;
        }
        stuckJumps++;
        stuckSince = now;
        softJump = true;   // (slow down first: the jump goes off at a walk)
        softJumpWhy = $"stuck - jumping (try {stuckJumps})";
        softJumpAt = now.AddSeconds(0.2);
    }

    /// <summary>The game's Jump (general action 2) - what your jump key does.</summary>
    internal unsafe void Jump(string why) {
        if(Objects.LocalPlayer is not { } me || ((CharacterStruct*)me.Address)->IsJumping() || selfSwim() != 0) return;
        if((DateTime.UtcNow - lastJumpAt).TotalSeconds < 0.6) return;
        lastJumpAt = DateTime.UtcNow;
        jumpFrom = me.Position;
        jumpFromRunning = !softJump;
        var used = FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Instance()->UseAction(FFXIVClientStructs.FFXIV.Client.Game.ActionType.GeneralAction, 2);
        say(why + (used ? "" : " (the game said no)"));
    }
}
