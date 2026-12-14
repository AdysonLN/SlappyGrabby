using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// /slappy balloon: you float like a balloon - on a pair's leash (leather, whatever they picked), drawn up above their
// hand on it, swaying with the breeze, lagging behind as they walk, turning slowly. Only how you're drawn: your character
// is where it always is, on the floor, walking after them. Sent: pairs see you float too.
public sealed partial class Plugin {
    private volatile bool balloonOn;

    private sealed class BalloonFloat {
        public Vector3 At, Speed;          // (your neck - where the leash is on - world, and how it's drifting)
        public float Yaw, Spin, Weight;    // (turned this far round, this fast; eased in and out 0..1)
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

    internal void BalloonCommand() {
        balloonOn = !balloonOn;
        Chat.Print(balloonOn
            ? "[Slappy & Grabby] balloon: on - on a pair's leash you float above their hand (only how you're drawn). /slappy balloon again: off."
            : "[Slappy & Grabby] balloon: off.");
    }

    private string BalloonSyncState() => balloonOn ? ",\"bln\":1" : string.Empty;

    private static void ReceiveBalloon(RemotePlayer remote, JsonElement d) =>
        remote.Balloon = d.TryGetProperty("bln", out var b) && b.ValueKind == JsonValueKind.Number && b.TryGetInt32(out var v) && v == 1;

    /// <summary>This one floats when leashed: you (/slappy balloon) - or a pair who's said so.</summary>
    private bool IsBalloon(nint actor) =>
        actor != 0 && (actor == (SelfActor()?.Address ?? 0) ? balloonOn : RemoteFor(actor) is { Balloon: true });

    /// <summary>A leash's look on a balloon: the leather one (in the holder's colours).</summary>
    private string BalloonLeash(nint leashed, string key) {
        if(leashed == 0 || !IsBalloon(leashed) || TypePart(key) == "leather") return key;
        var slash = key.IndexOf('/');
        return "leather/" + (slash >= 0 ? key[(slash + 1)..] : key);
    }

    /// <summary>Who has this one on a leash - which hand, how long it's set.</summary>
    private bool BalloonHolder(nint actor, out nint holder, out int side, out float length) {
        holder = 0; side = 0; length = 1f;
        var me = SelfActor()?.Address ?? 0;
        if(actor != me && me != 0)
            foreach(var line in leashLines)
                if(line.Actor == actor) { holder = me; side = line.Side; length = line.Length; return true; }
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || remote.Owner == actor) continue;
            foreach(var line in remote.LeashLines)
                if(line.Actor == actor) { holder = remote.Owner; side = line.Side; length = line.Length; return true; }
        }
        return false;
    }

    /// <summary>(The bone update, first of all) the balloons drawn where they float: the whole body moved and turned -
    /// only as it's drawn - before anything else is posed on it, so the leash, hands, the rest go where it's drawn.</summary>
    private unsafe void ApplyBalloons() {
        if(Client.IsGPosing || !config.Enabled) { balloons.Clear(); return; }
        var dt = Math.Clamp(lastDt, 0.001f, 0.05f);
        var now = (float)clock.Elapsed.TotalSeconds;
        // (who floats now - and who's still coming back down)
        var floating = new List<nint>();
        if(balloonOn && SelfActor() is { } self) floating.Add(self.Address);
        foreach(var remote in remotes.Values) if(remote.Balloon && remote.Owner != 0) floating.Add(remote.Owner);
        foreach(var key in balloons.Keys) if(!floating.Contains(key)) floating.Add(key);
        foreach(var actor in floating) {
            if(!ObjectAlive(actor)) { balloons.Remove(actor); continue; }
            var pose = Pose(actor, out var skeleton);
            var draw = ((GameObjectStruct*)actor)->DrawObject;
            if(pose == null || skeleton == null || draw == null) continue;
            var standAt = (Vector3)skeleton->Transform.Position;
            Quaternion standTurn = skeleton->Transform.Rotation;
            var size = MathF.Max(((Vector3)skeleton->Transform.Scale).Y, 0.3f);
            var neckUp = BalloonNeck * size;
            if(!balloons.TryGetValue(actor, out var b)) {
                if(balloons.Count > 16) balloons.Clear();
                balloons[actor] = b = new BalloonFloat { Phase = (actor.GetHashCode() & 0xFFFF) / 1000f };
            }
            // (on a leash, still floating: up - else back down, and gone once it's there)
            nint holder = 0; var side = 0; var length = 1f;
            var held = IsBalloon(actor) && BalloonHolder(actor, out holder, out side, out length) && ObjectAlive(holder);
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
            }
            // the body: hung from the neck, leaning a little the way the leash pulls; eased up off the floor
            var ropeWay = held ? SafeNormal(b.At - hand, Vector3.UnitY) : Vector3.UnitY;
            var bodyUp = SafeNormal(Vector3.UnitY * 2.4f + ropeWay, Vector3.UnitY);
            var lean = FromTo(Vector3.UnitY, bodyUp);
            var turn = Quaternion.Normalize(lean * Quaternion.CreateFromAxisAngle(Vector3.UnitY, b.Yaw) * standTurn);
            var root = held ? b.At - Vector3.Transform(Vector3.UnitY * neckUp, lean) : b.LastRoot;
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
