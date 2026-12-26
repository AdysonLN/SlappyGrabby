using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// The whole body taking a DPS impact, along with the jiggle: the hips jolt the way they're pushed (round the point
// between the hip joints - the legs and feet stay where they are, and the arms and hands too) and the upper body rocks with them, leaning and
// springing back, the neck and head looser on top - lagging and overshooting a little. The one entered is shoved on
// along the way in; the giver gets the knock back, less. Two springs each: angles round an axis in the body's own space.
internal sealed partial class Reactions(ActorSettings whose, float variation) {
    /// <summary>A lean as a turn vector (axis times angle, radians, body space) on a spring - the torso's, and the neck
    /// and head's on top, looser. As a vector, one knock coming in on top of another the other way just adds to it: no
    /// jump. Each knock is fed in over several frames, so it reads as a shove, not a snap.</summary>
    internal sealed class ReactSpring {
        public Vector3 Torso { get; private set; }
        public Vector3 Head { get; private set; }
        private Vector3 torsoSpeed, headSpeed;
        private readonly Vector3[] torsoIn = new Vector3[ReactSpreadFrames], headIn = new Vector3[ReactSpreadFrames];
        private int at;
        public bool Active { get; private set; }

        public void Kick(Vector3 torsoSpeed, Vector3 headSpeed) {
            for(var j = 0; j < ReactSpreadFrames; j++) {
                var share = ReactSpread[j];
                torsoIn[(at + j) % ReactSpreadFrames] += torsoSpeed * share;
                headIn[(at + j) % ReactSpreadFrames] += headSpeed * share;
            }
            Active = true;
        }

        public void Step(float dt) {
            if(!Active || dt <= 0) return;
            torsoSpeed += torsoIn[at]; headSpeed += headIn[at];
            torsoIn[at] = headIn[at] = Vector3.Zero;
            at = (at + 1) % ReactSpreadFrames;
            const float k = ReactStiff, kHead = ReactStiff * 0.55f;
            var steps = Math.Clamp((int)MathF.Ceiling(dt * 240f), 1, 24);
            var h = dt / steps;
            for(var i = 0; i < steps; i++) {
                torsoSpeed += (-k * Torso - 2f * 0.6f * MathF.Sqrt(k) * torsoSpeed) * h;
                Torso += torsoSpeed * h;
                headSpeed += (-kHead * Head - 2f * 0.45f * MathF.Sqrt(kHead) * headSpeed) * h;
                Head += headSpeed * h;
            }
            var pending = false;
            for(var j = 0; j < ReactSpreadFrames; j++) pending |= torsoIn[j] != Vector3.Zero || headIn[j] != Vector3.Zero;
            if(!float.IsFinite(Torso.X + Torso.Y + Torso.Z + torsoSpeed.X + torsoSpeed.Y + torsoSpeed.Z + Head.X + Head.Y + Head.Z + headSpeed.X + headSpeed.Y + headSpeed.Z) ||
               (!pending && Torso.Length() < 1e-4f && torsoSpeed.Length() < 1e-3f && Head.Length() < 1e-4f && headSpeed.Length() < 1e-3f)) {
                Reset();
            }
        }

        public void Reset() {
            Torso = torsoSpeed = Head = headSpeed = Vector3.Zero;
            Array.Clear(torsoIn); Array.Clear(headIn);
            Active = false;
        }
    }

    private const int ReactSpreadFrames = 6;
    private static readonly float[] ReactSpread = { 0.22f, 0.26f, 0.2f, 0.15f, 0.1f, 0.07f };
    private const float ReactWander = 40f;          // (each knock's way, off straight along the thrust: up to this, degrees)

    /// <summary>A turn vector as a turn (scaled by <paramref name="by"/>).</summary>
    internal static Quaternion ReactTurn(Vector3 v, float by) {
        var angle = v.Length() * by;
        return angle < 1e-7f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.Normalize(v), angle);
    }

    internal const float ReactStiff = 90f;           // (a jolt, settled in about a second and a half)
    private const float ReactDegrees = 5f;          // (how far, at 100% and an ordinary thrust)
    private const float ReactGiven = 0.5f;          // (the giver: this much of it)
    private const float ReactHipsShare = 0.7f, ReactUpperWithHips = 0.25f;
    private static readonly (string Bone, float Share, bool Head)[] ReactUpper = {
        ("j_sebo_b", 0.5f, false), ("j_sebo_c", 0.5f, false), ("j_kubi", 0.5f, true), ("j_kao", 0.5f, true),
    };
    private static readonly string[] ReactLegs = { "j_asi_a_l", "j_asi_a_r" };
    private static readonly string[] ReactArms = { "j_sako_l", "j_sako_r" };   // (the arms and hands stay as the animation has them too)

    private readonly WrittenOn<Written> reactWritten = new();
    private readonly Dictionary<int, hkQsTransformf> reactBefore = new();

    /// <summary>Your own: how strongly your body takes an impact (0: not at all).</summary>
    internal static float ReactSetting(Settings config) => config.ReactOn ? Math.Clamp(config.ReactStrength, 0f, 3f) : 0f;

    private float ReactSettingOf(nint actor) {
        if(whose.Mine(actor)) return ReactSetting(whose.Yours());
        return whose.React(actor) ?? ReactSetting(whose.Yours());
    }
}

internal sealed partial class JiggleSync {
    internal static void ReceiveReact(RemotePlayer remote, JsonElement d) =>
        remote.Jiggles.React = d.TryGetProperty("jgr", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var f) && float.IsFinite(f) ? Math.Clamp(f, 0f, 3f) : null;

    internal static void ReactState(StringBuilder text, Settings config) { if(!SelfLalafell) text.Append(CultureInfo.InvariantCulture, $",\"jgr\":{ReactSetting(config):0.##}"); }   // (DPS off too: as the jiggle - Jiggle.cs)
}

internal sealed partial class Reactions {
    /// <summary>An impact on a body: its hips knocked along <paramref name="push"/> (world), the upper body rocking.</summary>
    internal void ReactImpact(nint actor, ReactSpring hips, ReactSpring upper, bool taken, Vector3 push, float speed) {
        var setting = ReactSettingOf(actor);
        if(setting <= 0.001f || !Root(actor, out _, out var rootTurn, out _)) return;
        // (in the body's own space, level: it leans - forward, back, to a side - it doesn't twist)
        var flat = Vector3.Transform(push, Quaternion.Inverse(rootTurn));
        flat.Y = 0;
        if(flat.LengthSquared() < 1e-6f) return;
        // (a bit different each time: the way swung round to either side, the hips and the upper body each their own)
        Vector3 Wander(Vector3 way) => Vector3.Transform(way, Quaternion.CreateFromAxisAngle(Vector3.UnitY, (random.NextSingle() * 2 - 1) * ReactWander * MathF.PI / 180));
        var straight = Vector3.Normalize(flat);
        var hipsAxis = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, Wander(straight)));     // (round this: the top tips toward the push)
        var upperAxis = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, Wander(straight)));
        var size = Math.Clamp(speed * 1.6f / 0.8f, 0.3f, 2f) * (1f + variation * (random.NextSingle() * 2 - 1));
        var angle = ReactDegrees * setting * size * (taken ? 1f : ReactGiven) * MathF.PI / 180f;
        var k = MathF.Sqrt(ReactStiff);
        var kHead = MathF.Sqrt(ReactStiff * 0.55f);
        // (the hips go the way they're pushed - their bottom swings along with it; the upper body, lagging, leans back
        // against it a little - and flinches on top of that, the head whipping after)
        hips.Kick(-hipsAxis * angle * ReactHipsShare * k * 1.9f, Vector3.Zero);
        upper.Kick(-upperAxis * angle * (1f - ReactUpperWithHips) * k * 1.9f, -upperAxis * angle * 0.6f * kHead * 1.7f * (1f + variation * (random.NextSingle() * 2 - 1)));
    }

    /// <summary>Every frame, before the soft parts: the hips and upper body as their springs have them.</summary>
    internal unsafe void ReactOne(nint actor, ReactSpring hips, ReactSpring upper, float dt) {
        upper.Step(dt);
        hips.Step(dt);
        if(!upper.Active && !hips.Active) return;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(actor);
        var count = Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length);
        if(count <= 0 || count > 4096) return;
        var pelvis = BoneIndex(body, pose, "j_kosi");
        var spine = BoneIndex(body, pose, "j_sebo_a");
        if(pelvis < 0 || spine < 0 || pelvis >= count || spine >= count) return;
        // the bones that move: the pelvis's and the spine's (each with what hangs on it) - the legs' left out
        var moving = new HashSet<int>(Subtree(body, pose, pelvis));
        foreach(var i in Subtree(body, pose, spine)) moving.Add(i);
        var legs = new HashSet<int>();
        foreach(var name in ReactLegs) {
            var leg = BoneIndex(body, pose, name);
            if(leg >= 0 && leg < count) foreach(var i in Subtree(body, pose, leg)) legs.Add(i);
        }
        foreach(var name in ReactArms) {
            var arm = BoneIndex(body, pose, name);
            if(arm >= 0 && arm < count) foreach(var i in Subtree(body, pose, arm)) legs.Add(i);
        }
        moving.ExceptWith(legs);
        reactBefore.Clear();
        foreach(var i in moving) {
            if(i >= count) continue;
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            var start = reactWritten.TryGetValue(pose, i, out var last) && last.Valid && Near(*bone, last.Result) ? last.Base : *bone;
            reactBefore[i] = start;
            *bone = start;
        }
        var touched = new HashSet<int>();
        // the hips: round the point between the hip joints (so those hardly move), the legs left where they are -
        // and the upper body following 40% of that tilt
        if(hips.Active && hips.Torso.LengthSquared() > 1e-14f) {
            var pivot = ToVector(reactBefore[pelvis].Translation);
            int left = BoneIndex(body, pose, ReactLegs[0]), right = BoneIndex(body, pose, ReactLegs[1]);
            if(left >= 0 && right >= 0 && left < count && right < count &&
               BoneAt(pose, left, hkaPose.PropagateOrNot.DontPropagate) is var l && l != null && BoneAt(pose, right, hkaPose.PropagateOrNot.DontPropagate) is var r && r != null)
                pivot = (ToVector(l->Translation) + ToVector(r->Translation)) * 0.5f;
            var turn = ReactTurn(hips.Torso, 1f);
            TurnSome(pose, Subtree(body, pose, pelvis), legs, pivot, turn, touched);
            TurnSome(pose, Subtree(body, pose, spine), legs, pivot, ReactTurn(hips.Torso, 0.4f), touched);
        }
        // the upper body: each bone up the spine round where it is now, carrying all above it
        if(upper.Active) {
            foreach(var (name, share, head) in ReactUpper) {
                var index = BoneIndex(body, pose, name);
                if(index < 0 || index >= count) continue;
                var lean = (head ? upper.Torso * 0.3f + upper.Head : upper.Torso) * share;
                if(lean.LengthSquared() < 1e-14f) continue;
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                TurnSome(pose, Subtree(body, pose, index), legs, ToVector(bone->Translation), ReactTurn(lean, 1f), touched);
            }
        }
        foreach(var i in moving) {
            if(i >= count) continue;
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            reactWritten[pose, i] = new Written { Valid = true, Base = reactBefore[i], Result = *bone };
        }
        // (the face's, the hair's, a hat's skeleton: along with the bone each hangs on)
        if(touched.Count > 0) MoveHungSkeletons(actor, pose, reactBefore);
    }

    internal static unsafe void TurnSome(hkaPose* pose, int[] bones, HashSet<int> leftOut, Vector3 pivot, Quaternion turn, HashSet<int> touched) {
        if(!float.IsFinite(turn.W + turn.X)) return;
        foreach(var i in bones) {
            if(leftOut.Contains(i)) continue;
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            *bone = Moved(*bone, pivot, pivot, turn, 1f);
            touched.Add(i);
        }
    }
}
