using System;
using System.Collections.Generic;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// /slappy balloon: whoever's on your leash (your target - or all of them) floats like a balloon: drawn up above your hand
// on it (the retractable leash, in your colours), swaying with the breeze, lagging behind as you walk, turning slowly.
// Only how they're drawn: their character is where it always is, on the floor, walking after you. Sent with the leash:
// they and the others see it too.
public sealed partial class Plugin {
    private sealed class BalloonFloat {
        public Vector3 At, Speed;          // (their neck - where the leash is on - world, and how it's drifting)
        public float Yaw, Spin, Weight;    // (turned this far round, this fast; eased in and out 0..1)
        public float Pitch, PitchSpeed;    // (tumbling head over heels - onto the back, the belly, round and round)
        public float Phase;                // (its own breeze)
        public Vector3 LastRoot;
        public Quaternion LastTurn = Quaternion.Identity;
        public bool Started;
    }
    private readonly Dictionary<nint, BalloonFloat> balloons = new();
    private const float BalloonRope = 2.2f;     // (how far above the hand, m - the leash's length setting times this)
    private const float BalloonNeck = 1.45f;    // (feet to neck, m - times the body's size)
    private const float BalloonLift = 7f;       // (how hard it rises, m/s²)
    private const float BalloonDrag = 1.6f;     // (how thick the air is)
    private const float BalloonEase = 1.5f;     // (s: up off the floor - and back down)

    /// <summary>/slappy balloon: your target made your balloon - on your retractable leash at once, no reaching for them
    /// (already on your leash: up it goes - again: back down). No target: everyone on your leash up, or all back down.</summary>
    internal void BalloonCommand() {
        if(Client.IsGPosing) { Chat.Print("[Slappy & Grabby] balloon: not in GPose."); return; }
        var self = SelfActor()?.Address ?? 0;
        var target = Targets.Target is Dalamud.Game.ClientState.Objects.Types.ICharacter t && t.Address != self ? t.Address : 0;
        if(target != 0) {
            if(LeashLineOf(target) is { } line) {
                line.Balloon = !line.Balloon;
                if(line.Balloon) line.Skin = BalloonCord(line.Skin);
                Chat.Print($"[Slappy & Grabby] balloon: {NameOf(target)} {(line.Balloon ? "floats above your hand" : "comes back down")}.");
                return;
            }
            if(carries.Count > 0) { Chat.Print("[Slappy & Grabby] balloon: put who you carry down first."); return; }
            if(leashCarry) { HideMyLeashNow(); leashCarry = false; leashReachTo = 0; }
            AttachLeash(target, -1, BalloonCord(PickedLook()), true);
            if(LeashLineOf(target) is { Balloon: true }) Chat.Print($"[Slappy & Grabby] balloon: {NameOf(target)} on your leash - up they go. /slappy balloon again on them: back down.");
            return;
        }
        if(leashLines.Count == 0) { Chat.Print("[Slappy & Grabby] balloon: target someone first - they go on your leash and float above your hand."); return; }
        var anyUp = leashLines.Exists(l => l.Balloon);
        foreach(var line in leashLines) { line.Balloon = !anyUp; if(line.Balloon) line.Skin = BalloonCord(line.Skin); }
        Chat.Print(anyUp ? "[Slappy & Grabby] balloon: everyone on your leash comes back down." : "[Slappy & Grabby] balloon: everyone on your leash floats above your hand.");
    }

    /// <summary>A leash's look made a balloon's string: the retractable, in the same colours.</summary>
    private static string BalloonCord(string key) {
        if(TypePart(key) == "retract") return key;
        var slash = key.IndexOf('/');
        return "retract/" + (slash >= 0 ? key[(slash + 1)..] : key);
    }

    /// <summary>A leash's look as a balloon's: the retractable (a pair on an older plugin may send another).</summary>
    private string BalloonLeash(nint holder, nint leashed, string key) =>
        leashed == 0 || LeashLineFor(holder, leashed) is not { Balloon: true } ? key : BalloonCord(key);

    /// <summary>The balloons: everyone on a leash made one - yours, your pairs' (you too, on theirs) - with whose hand.</summary>
    private void BalloonLines(List<(nint Floating, nint Holder, int Side, float Length)> into) {
        into.Clear();
        if(SelfActor() is { } me)
            foreach(var line in leashLines)
                if(line.Balloon && line.Actor != 0 && (RemoteFor(line.Actor) == null || LeashAcceptedBy(line.Actor))) into.Add((line.Actor, me.Address, line.Side, line.Length));   // (a pair: once they've said yes)
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0) continue;
            foreach(var line in remote.LeashLines) if(line.Balloon && line.Actor != 0 && line.Actor != remote.Owner) into.Add((line.Actor, remote.Owner, line.Side, line.Length));
        }
    }
    private readonly List<(nint Floating, nint Holder, int Side, float Length)> balloonScratch = new();

    // (floating: arms, hands, legs, feet and head hang loose - the Floaty style, whatever their own loose limbs are)
    private const int BalloonLoose = LooseArms | LooseHands | LooseLegs | LooseFeet | LooseHead;
    private static readonly float[] BalloonLooseStrength = { 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f };
    private static int BalloonLooseStyle => Array.FindIndex(LooseStyles, s => s.Name == "Floaty");   // (asked when used: the styles are set up after this file's own)

    /// <summary>Up in the air (well off the floor): their limbs the balloon's - not their own loose limbs.</summary>
    private bool BalloonDangles(nint actor) => balloons.TryGetValue(actor, out var b) && b.Weight > 0.25f;

    /// <summary>(The bone update, first of all) the balloons drawn where they float: the whole body moved and turned -
    /// only as it's drawn - before anything else is posed on it, so the leash, hands, the rest go where it's drawn.</summary>
    private unsafe void ApplyBalloons() {
        if(Client.IsGPosing || !config.Enabled) { balloons.Clear(); return; }
        var dt = Math.Clamp(lastDt, 0.001f, 0.05f);
        var now = (float)clock.Elapsed.TotalSeconds;
        // (who floats now - and who's still coming back down)
        BalloonLines(balloonScratch);
        var floating = new List<nint>();
        foreach(var f in balloonScratch) if(!floating.Contains(f.Floating)) floating.Add(f.Floating);
        foreach(var key in balloons.Keys) if(!floating.Contains(key)) floating.Add(key);
        foreach(var actor in floating) {
            if(!ObjectAlive(actor)) { balloons.Remove(actor); continue; }
            var pose = Pose(actor, out var skeleton);
            var draw = ((GameObjectStruct*)actor)->DrawObject;
            if(pose == null || skeleton == null || draw == null) continue;
            // (where they really are - not the drawn spot, which is ours now: up and down slopes, stairs, it goes with them)
            var obj = (GameObjectStruct*)actor;
            var standAt = (Vector3)obj->Position;
            var standTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, obj->Rotation);
            var size = MathF.Max(((Vector3)skeleton->Transform.Scale).Y, 0.3f);
            // (feet to neck: their own - a Lalafell's is half a Roegadyn's)
            var neckUp = BalloonNeck * size;
            var neckBone = BoneIndex(HandBody(actor), pose, "j_kubi");
            if(neckBone >= 0 && Read(pose, neckBone, out var neckModel, out _) && neckModel.Y > 0.2f && neckModel.Y < 3f) neckUp = neckModel.Y * size;
            if(!balloons.TryGetValue(actor, out var b)) {
                if(balloons.Count > 16) balloons.Clear();
                balloons[actor] = b = new BalloonFloat { Phase = (actor.GetHashCode() & 0xFFFF) / 1000f };
            }
            // (on a leash, still floating: up - else back down, and gone once it's there)
            nint holder = 0; var side = 0; var length = 1f;
            var held = false;
            foreach(var f in balloonScratch) if(f.Floating == actor && ObjectAlive(f.Holder)) { holder = f.Holder; side = f.Side; length = f.Length; held = true; break; }
            Vector3 hand = default;
            if(held && !FistPoint(holder, side, out hand, out _)) held = false;
            b.Weight = Math.Clamp(b.Weight + (held ? dt : -dt) / BalloonEase, 0f, 1f);
            if(b.Weight <= 0f && !held) { balloons.Remove(actor); continue; }
            if(!b.Started) { b.At = standAt + Vector3.UnitY * neckUp; b.Speed = Vector3.Zero; b.Started = true; }
            if(held) {
                var rope = BalloonRope * Math.Clamp(length, 0.5f, 2f) * size;
                // (it rises, a breeze pushes it about, the air slows it)
                var t = now + b.Phase;
                var breeze = new Vector3(MathF.Sin(t * 0.7f) + 0.4f * MathF.Sin(t * 1.9f), 0.15f * MathF.Sin(t * 1.3f), MathF.Cos(t * 0.53f) + 0.4f * MathF.Cos(t * 1.7f)) * 0.9f;
                b.Speed += (Vector3.UnitY * BalloonLift + breeze - b.Speed * BalloonDrag) * dt;
                b.At += b.Speed * dt;
                // (the leash: no further from the hand than it's long - what was going further, gone)
                var off = b.At - hand;
                var far = off.Length();
                if(far > rope && far > 1e-4f) {
                    var way = off / far;
                    b.At = hand + way * rope;
                    var outward = Vector3.Dot(b.Speed, way);
                    if(outward > 0f) b.Speed -= way * outward;
                }
                // (never sunk below where you'd stand)
                var lowest = standAt.Y + neckUp;
                if(b.At.Y < lowest) { b.At.Y = lowest; if(b.Speed.Y < 0f) b.Speed.Y = 0f; }
                // (turning slowly round, now one way, now the other)
                b.Spin += (0.35f * MathF.Sin(t * 0.21f) - b.Spin) * MathF.Min(1f, dt * 0.6f);
                b.Yaw += b.Spin * dt;
                // (and tumbling: slowly over onto the back, round onto the belly - now one way, now the other)
                b.PitchSpeed += (0.9f * MathF.Sin(t * 0.13f + 1.7f) - b.PitchSpeed) * MathF.Min(1f, dt * 0.5f);
                b.Pitch += b.PitchSpeed * dt;
            }
            // the body: hung from the neck, leaning a little the way the leash pulls; eased up off the floor
            var ropeWay = held ? SafeNormal(b.At - hand, Vector3.UnitY) : Vector3.UnitY;
            var bodyUp = SafeNormal(Vector3.UnitY * 2.4f + ropeWay, Vector3.UnitY);
            var lean = FromTo(Vector3.UnitY, bodyUp);
            // (tumbling and rolling about their own side and front - round the neck, where the leash holds them)
            var roll = 0.6f * MathF.Sin((now + b.Phase) * 0.37f);
            var tumble = Quaternion.CreateFromAxisAngle(Vector3.UnitX, b.Pitch) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, roll);
            var turn = Quaternion.Normalize(lean * Quaternion.CreateFromAxisAngle(Vector3.UnitY, b.Yaw) * standTurn * tumble);
            var root = held ? b.At - Vector3.Transform(Vector3.UnitY * neckUp, turn) : b.LastRoot;
            if(held) { b.LastRoot = root; b.LastTurn = turn; } else turn = b.LastTurn;
            var w = b.Weight * b.Weight * (3f - 2f * b.Weight);
            var at = Vector3.Lerp(standAt, root, w);
            var facing = Quaternion.Slerp(standTurn, turn, w);
            if(!float.IsFinite(at.X + at.Y + at.Z) || !float.IsFinite(facing.W)) { balloons.Remove(actor); continue; }
            skeleton->Transform.Position = at;
            skeleton->Transform.Rotation = facing;
            draw->Object.Position = at;
            draw->Object.Rotation = facing;
        }
    }
}
