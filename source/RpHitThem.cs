using System;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using SlappyProps;
using static GrabbySlappy.Tumbling;

namespace GrabbySlappy;

internal sealed partial class Consents {
    // (Touch is between whoever threw it and whoever it hit, even when you're watching two pairs)
    bool IPropConsent.MayHit(nint who, bool player, (string Uid, nint Owner)? from) {
        if(from is not { } pair) {
            if(player && !roster.IsPair(who) && !around.DevKey.StrangersTest && !around.LocalOne(who)) return false;
            return !TouchRefused(who);
        }
        if(SelfActor() is { } me && me.Address == who) return PairTouchAllowed(pair.Uid);
        return pairs.For(who) is not { } them || pairs.IdentOf(pair.Owner) is not { Length: > 0 } by || !them.Consent.Refuses(by);
    }
}

// Thrown at somebody. Whoever you may grab or slap: your pairs, NPCs, your test copy - never anyone who's turned your touch off. It hits them where
// you pointed, bounces off (glass goes to pieces there), and they're knocked back as by a yank on a leash (Leash.cs), away from where it came.
// Whoever threw it says whom it hit and when; everybody's screen plays the rest by itself.
internal sealed partial class Throwing {
    /// <summary>Whether something may be thrown at them.</summary>
    private bool RpMayHit(IGameObject obj) {
        if(obj is not ICharacter || IsMinion(obj.Address) || companions.HiddenForClone(obj.Address) || !ObjectAlive(obj.Address) || RpFighting) return false;
        return consent.MayHit(obj.Address, obj is IPlayerCharacter);
    }

    /// <summary>The first of them a line comes to.</summary>
    private static (Vector3 At, Vector3 Normal, Vector3 Inside)? RpOnParts(Tumble.Leg[] parts, Vector3 from, Vector3 way, float far) {
        for(var s = 0f; s <= far; s += .02f) {
            var p = from + way * s;
            foreach(var part in parts) {
                var ab = part.B - part.A; var on = part.A + ab * Math.Clamp(Vector3.Dot(p - part.A, ab) / MathF.Max(ab.LengthSquared(), 1e-6f), 0, 1);
                if(Vector3.DistanceSquared(p, on) < part.R * part.R) return (p, SafeNormal(p - on, -way), on);
            }
        }
        return null;
    }

    /// <summary>Whoever's under the mouse, nearer than what's behind them; where on them.</summary>
    private (nint Hit, nint PassTo, Vector3 At, Tumble.Leg[]? Parts) RpPersonUnder(nint me, Vector3 eye, Vector3 way, float far, bool ball, bool shift) {
        (nint Who, bool MayHit, Vector3 At, Tumble.Leg[]? Parts) best = default;
        foreach(var obj in Objects) {
            if(obj is not ICharacter || obj.Address == me || Client.IsGPosing && obj.ObjectIndex < 200) continue;
            // (nowhere near that line: not looked at any closer)
            var off = obj.Position + Vector3.UnitY * .9f - eye; var along = Vector3.Dot(off, way);
            if(along < .2f || along > far + 1.5f || (off - way * along).LengthSquared() > 2.2f * 2.2f) continue;
            var mayHit = RpMayHit(obj);
            if(!mayHit && (!ball || participants.Pairs.For(obj.Address) == null)) continue;
            if(RpBodyParts(obj.Address, default) is not { } parts) continue;
            var from = MathF.Max(0, along - 2.4f);
            if(RpOnParts(parts, eye + way * from, way, MathF.Min(far - from, 4.8f)) is not { } hit) continue;
            (best, far) = ((obj.Address, mayHit, hit.Inside, parts), Vector3.Distance(eye, hit.At));
        }
        // (a pair may still catch the ball when they can't be hit, even with Shift held)
        var passTo = ball && (!shift || !best.MayHit) && RpCanCatch(best.Who) ? best.Who : 0;
        return (best.MayHit ? best.Who : 0, passTo, best.At, best.Parts);
    }

    /// <summary>(On its way out of the hand) they may be walking: after them.</summary>
    private void RpFollowThem(RpSwing s, float dt) {
        if(!ObjectAlive(s.At) || !Root(s.At, out var at, out _, out _)) { s.At = 0; return; }
        var speed = s.AtGoes.Seen && dt > 1e-4f ? (at - s.AtGoes.Was) / dt : Vector3.Zero; if(speed.Length() > 9) speed = Vector3.Zero;
        s.AtGoes = (at, s.AtGoes.Seen ? Vector3.Lerp(s.AtGoes.Speed, speed, 1 - MathF.Exp(-dt * 22)) : Vector3.Zero, true);
        s.To = at + s.AtSpot;
    }
}

internal sealed partial class Tumbling {
    /// <summary>(In a real fight nobody's to be staggered about, not even to look at.)</summary>
    internal static bool RpFighting => Conditions is { } now && now[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat];

    /// <summary>Somebody's body, roughly, as it is now: trunk, head, legs. Null: not there.</summary>
    internal static unsafe Tumble.Leg[]? RpBodyParts(nint who, Vector3 speed) {
        if(who == 0 || !ObjectAlive(who) || !Root(who, out var at, out var turn, out var scale)) return null;
        var pose = Pose(who, out _); var big = Math.Clamp(scale.Y, .2f, 3);
        Vector3 hips = at + Vector3.UnitY * .95f * big, neck = at + Vector3.UnitY * 1.38f * big, head = at + Vector3.UnitY * 1.50f * big, feet = at + Vector3.UnitY * .08f * big;
        if(pose != null && pose->Skeleton != null) {
            var body = HandBody(who);
            void Bone(string name, ref Vector3 into) { if(BoneIndex(body, pose, name) is >= 0 and var i && Read(pose, i, out var p, out _) && float.IsFinite(p.LengthSquared())) into = at + Vector3.Transform(p * scale, turn); }
            Bone("j_kosi", ref hips); Bone("j_kubi", ref neck); Bone("j_kao", ref head);
            Vector3 left = feet, right = feet; Bone("j_asi_d_l", ref left); Bone("j_asi_d_r", ref right); feet = (left + right) / 2;
        }
        // (as wide as they're tall: a Lalafell's not hit half a metre beside)
        var size = Math.Clamp(Vector3.Distance(hips, neck) / .43f, .35f, 2.5f); var up = SafeNormal(head - neck, Vector3.UnitY);
        return new[] { new Tumble.Leg(hips, neck, .145f * size, speed), new Tumble.Leg(head, head + up * (.09f * size), .105f * size, speed), new Tumble.Leg(feet, hips, .12f * size, speed) };
    }

    /// <summary>Whom a pair's throw hits and how, if that one's fine with being touched by them.</summary>
    private (nint Who, TumbleRun.Met? How) RpHitsWhom(RpItem item, string? said) {
        if(said == null || said.Length <= TumbleWords.Hit || !TumbleWords.ReadHit(said.AsSpan(0, TumbleWords.Hit), out var how)) return default;
        if(!pairs.ByIdent.TryGetValue(said[TumbleWords.Hit..], out var who) || !ObjectAlive(who) || !consent.MayHit(who, from: (item.From, (nint)item.P.Owner))) return default;
        return (who, how);
    }

    /// <summary>It's hit them: knocked back the way it was going, as by a yank. The harder and the heavier, the further.</summary>
    private unsafe void RpStruck(nint who, TumbleRun.Met how, float mass) {
        if(who == 0 || !ObjectAlive(who) || PassedOut.Is(who) || !Root(who, out var at, out _, out var scale)) return;
        if(leashYanks.YankedRecently(who)) return;
        var away = SafeNormal(how.Speed with { Y = 0 }, Vector3.UnitZ);
        leashYanks.KnockBack(who, at + (Vector3.UnitY * 1.1f + away * 2) * MathF.Max(scale.Y, .1f), RpStruckBend(how.Hard, mass));
        // (the stagger: standing. Sat down, riding, only their body goes back)
        if(config.LeashYankAnimOn && !RpFighting && !Seated(who) && !Mounted(who) && leashYanks.YankAnimId() is var anim and not 0 && ObjectAt(who) is var them && them != null) ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)them)->Timeline.TimelineSequencer.PlayTimeline(anim);
    }
    private static float RpStruckBend(float hard, float mass) => Math.Clamp(14 + hard * MathF.Sqrt(Math.Clamp(mass, .02f, 2)) * 3.2f, 18, 44);
}
