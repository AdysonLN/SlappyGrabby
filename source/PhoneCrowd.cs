using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace GrabbySlappy;

// The people around, picked in the phone's own list (PhoneCrowdUi.cs), looking at its camera: as much of them as it takes -
// the eyes and head, then the back, then the hips over planted feet - as you turn to it yourself. A hand
// sign and a face each, if you give them one. On your screen only - nothing of it is sent, and it's gone with the phone.
public sealed partial class Plugin {
    /// <summary>Someone in the list, and what you've given them.</summary>
    internal sealed class CrowdOne {
        public volatile nint Who;
        public string Name = string.Empty;
        public bool Pc, Poses, Small;       // (Poses: a grown person's body - a sign and a face can go on it. Small: a Lalafell)
        public float Far;
        public bool Look;
        public volatile SignChoice Sign = new();
        public volatile IdleFacePreset? Worn;   // (what's on them: a copy of theirs to change)
        public FacePick Picked;             // (...and which line of the list it came from)
        public Vector3 LipRest, TongueRest; // (where theirs drips from - zero: by itself)
        public readonly ConcurrentDictionary<(Gesture Kind, int Side), SignEditData> Edits = new();
        public readonly Body Body = new();
    }
    internal sealed class CrowdLook {
        public readonly Body Body;
        public readonly float Quick;        // (how fast they turn)
        public float Wait;                  // (seconds till they notice)
        public float Weight, Round;
        public float Hips, Back;            // (turned toward it so far, radians)
        public float Speed;
        public Vector3? At;
        public bool Looks;
        public Vector3 Lens;                // (what they look at - or did last, looking away again)
        public readonly Dictionary<int, (hkQsTransformf Base, hkQsTransformf Result)> Written = new();
        public CrowdLook(nint actor) {
            Body = new Body { Actor = actor };
            var own = new Random(HashCode.Combine(actor));
            Quick = 1.6f + 1.8f * own.NextSingle();
            Wait = .5f * own.NextSingle();
        }
    }
    private const int CrowdMost = 24;
    private const float CrowdLeast = 1, CrowdFurthest = 25, CrowdUsual = 8;   // (how near you they have to be, as the slider goes)
    private readonly Dictionary<nint, CrowdLook> crowd = ByAddress.Map<CrowdLook>();
    private readonly Dictionary<(ulong, int), CrowdOne> crowdKnown = new();   // (UI) everyone listed since the phone came out
    private readonly List<CrowdOne> crowdShown = new();                       // (UI) ...and who's in range now
    private volatile CrowdOne[] crowdNow = Array.Empty<CrowdOne>();           // (...of them, who's looking: for the bone update)
    private DateTime crowdLookedFor;
    private readonly PhonePose crowdEyes = new() { EyesMost = 34 };

    private CrowdOne? CrowdOf(nint who) {
        foreach(var one in crowdNow) if(one.Who == who) return one;
        return null;
    }

    private void LoseCrowd() {
        if(crowdNow.Length > 0) crowdNow = Array.Empty<CrowdOne>();
        crowdShown.Clear();
    }

    /// <summary>(UI) the people nearest you, a few times a second.</summary>
    private unsafe void FindCrowd() {
        if(!phoneUp) {
            LoseCrowd();
            crowdKnown.Clear();
            crowdOpen = false;
            crowdPosing = null;
            return;
        }
        if((DateTime.UtcNow - crowdLookedFor).TotalSeconds < .3 || SelfActor() is not { } me) return;
        crowdLookedFor = DateTime.UtcNow;
        var picked = false;
        foreach(var one in crowdKnown.Values) picked |= one.Look;
        if(!picked && !crowdOpen) { LoseCrowd(); return; }
        var within = Math.Clamp(config.PhoneCrowdWithin, CrowdLeast, CrowdFurthest);
        var near = new List<CrowdOne>();
        foreach(var o in Objects) {
            if(o is not Dalamud.Game.ClientState.Objects.Types.ICharacter || o.Address == 0 || o.Address == me.Address) continue;
            var pc = o.ObjectKind == ObjectKind.Pc;
            if(pc ? !config.PhoneCrowdPc : !config.PhoneCrowdNpc) continue;
            var far = Vector3.Distance(o.Position, me.Position);
            if(far > within + 1 || IsStandIn(o.Address) || !CrowdBody(o.Address)) continue;
            // (event NPCs can share an id - told apart by their place in the list)
            var key = (o.GameObjectId, o.ObjectKind is ObjectKind.Pc or ObjectKind.BattleNpc ? -1 : o.ObjectIndex);
            crowdKnown.TryGetValue(key, out var one);
            // (one looking: a step over the line and they're still in it)
            if(far > within && (one == null || !one.Look || !crowdShown.Contains(one))) continue;
            if(one == null) crowdKnown[key] = one = new CrowdOne();
            var rig = DrawnRace(o.Address, out _);
            one.Who = o.Address;
            one.Body.Actor = o.Address;
            one.Name = o.Name.TextValue is { Length: > 0 } name ? name : pc ? "Player" : "NPC";
            one.Pc = pc;
            one.Far = far;
            one.Poses = rig is >= 101 and <= 1801 && rig % 100 == 1;
            one.Small = DrawnLalafell(o.Address);
            near.Add(one);
        }
        near.Sort((a, b) => a.Far.CompareTo(b.Far));
        for(var i = near.Count - 1; i >= 0 && near.Count > CrowdMost; i--) if(!near[i].Look) near.RemoveAt(i);
        // (the list open: everyone stays on the row they're on, new ones under them - not shuffled about under the mouse)
        if(crowdOpen) {
            var order = new Dictionary<CrowdOne, int>();
            for(var i = 0; i < crowdShown.Count; i++) order[crowdShown[i]] = i;
            var kept = near.FindAll(order.ContainsKey);
            kept.Sort((a, b) => order[a].CompareTo(order[b]));
            kept.AddRange(near.FindAll(one => !order.ContainsKey(one)));
            near = kept;
        }
        crowdShown.Clear();
        crowdShown.AddRange(near);
        ShareCrowd();
    }

    private void ShareCrowd() {
        crowdNow = crowdShown.FindAll(one => one.Look).ToArray();
        if(crowdPosing is { } posing && (!crowdShown.Contains(posing) || !posing.Look)) crowdPosing = null;
    }

    /// <summary>Drawn, and with a person's bones to turn.</summary>
    internal static unsafe bool CrowdBody(nint who) {
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->DrawObject;
        return draw != null && draw->IsVisible && Pose(who, out _) != null;
    }

    /// <summary>...crouched: the crouch key's legs don't count.</summary>
    private bool CrowdBusy(nint who, bool crouched = false, bool handsToo = true) {
        if(phoneWeight.ContainsKey(who) || kissWeight.ContainsKey(who) || !crouched && kissStances.ContainsKey(who) || carryPosed.Contains(who) || carryCarriers.Contains(who)) return true;
        foreach(var (from, on, which, _) in dpsNow) if((from == who || on == who) && (handsToo || !DpsHand(which))) return true;
        foreach(var o in oralNow) if(o.On == who || o.From == who) return true;
        return false;
    }

    /// <summary>The sign you gave them, while they're looking.</summary>
    private SignChoice? CrowdSign(nint who) =>
        CrowdOf(who) is { Poses: true, Sign: { Kind: not Gesture.None } sign } && !CrowdBusy(who) ? sign : null;

    /// <summary>The face you gave them, while they're looking (a Lalafell: an everyday one).</summary>
    internal static IdleFacePreset? CrowdFace(CrowdOne? one) => one is { Poses: true, Worn: { } worn } && (!one.Small || EverydayOnly(worn)) ? worn : null;

    /// <summary>(Bone update, after the phones) the crowd turned.</summary>
    private void ApplyCrowd() {
        var now = crowdNow;
        if(now.Length == 0 && crowd.Count == 0) return;
        if(!CameraPosition(out var camera)) return;
        if(phoneUp) foreach(var one in now) if(one.Who != 0 && !crowd.ContainsKey(one.Who) && ObjectAlive(one.Who)) crowd[one.Who] = new CrowdLook(one.Who);
        var dt = Math.Clamp(lastDt, 0, .1f);
        List<nint>? gone = null;
        foreach(var (who, look) in crowd)
            if(!ObjectAlive(who) || CrowdBusy(who) || !LookAtCamera(who, look, camera, phoneUp && CrowdOf(who) != null, dt)) (gone ??= new()).Add(who);
        if(gone != null) foreach(var who in gone) { crowd.Remove(who); phoneFace.Remove(who); }
    }

    /// <summary>Up on their legs: not sat (an NPC on a chair is only an animation - nothing else says so).</summary>
    internal static unsafe bool OnTheirLegs(Body body, hkaPose* pose) {
        for(var side = 0; side < 2; side++) {
            var s = SideName[side];
            if(!Read(pose, BoneIndex(body, pose, $"j_asi_a_{s}"), out var thigh, out _) || !Read(pose, BoneIndex(body, pose, $"j_asi_c_{s}"), out var knee, out _) ||
               !Read(pose, BoneIndex(body, pose, $"j_asi_d_{s}"), out var foot, out _)) return false;
            if(thigh.Y - foot.Y < .78f * (Vector3.Distance(thigh, knee) + Vector3.Distance(knee, foot))) return false;
        }
        return true;
    }

    /// <summary>One of them turned to it. False: done with them.</summary>
    private unsafe bool LookAtCamera(nint who, CrowdLook look, Vector3 camera, bool wanted, float dt) {
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = look.Body;
        int hips = BoneIndex(body, pose, "n_hara"), spine = BoneIndex(body, pose, TwistJoints[0]), chest = BoneIndex(body, pose, "j_sebo_c"), neck = BoneIndex(body, pose, "j_kubi"), head = BoneIndex(body, pose, "j_kao");
        if(spine < 0 || chest < 0 || neck < 0 || head < 0) return false;
        // (hands posed on them already: the body's left alone - it'd take the hands off what they hold)
        var headOnly = handsPosedNow.ContainsKey(who);
        // (not animated again since: as it was before our turn, not turned a second time)
        bool Still(int index) {
            if(index < 0 || !look.Written.TryGetValue(index, out var had)) return false;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            return bone != null && MathF.Abs(Quaternion.Dot(Q(bone->Rotation), Q(had.Result.Rotation))) > 1 - 1e-7f
                && MathF.Abs(Quaternion.Dot(Q(had.Base.Rotation), Q(had.Result.Rotation))) < 1 - 1e-6f;
        }
        if(Still(neck) || Still(hips) || Still(spine))
            foreach(var (index, was) in look.Written) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone != null) *bone = was.Base;
            }
        var tree = Subtree(body, pose, headOnly ? neck : hips >= 0 ? hips : spine);
        var starts = new Dictionary<int, hkQsTransformf>(tree.Length);
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            starts[index] = *bone;
        }
        if(!Read(pose, chest, out var chestAt, out var chestTurn) || !Read(pose, head, out _, out _)) return false;
        var chestFull = Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTurn(pose, chest)));
        var ahead = Vector3.Transform(Vector3.UnitZ, chestFull);
        var upright = Vector3.Transform(Vector3.UnitY, chestFull).Y > .57f && ahead.X * ahead.X + ahead.Z * ahead.Z > .05f;
        if(wanted) look.Lens = camera;
        var lens = Vector3.Transform(look.Lens - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
        var off = lens - chestAt;
        if(upright && off.X * off.X + off.Z * off.Z > .01f) look.Round = RoundFrom(look.Round, MathF.Atan2(off.X, off.Z) - MathF.Atan2(ahead.X, ahead.Z));
        // (walking by: the legs are the walk's)
        if(look.At is { } wasAt && dt > 1e-4f) look.Speed += (MathF.Min(Vector3.Distance(wasAt, rootAt) / dt, 10) - look.Speed) * (1 - MathF.Exp(-dt * 6));
        look.At = rootAt;
        var free = !headOnly && hips >= 0 && upright && look.Speed < .3f && PhoneHipsFree(who) && OnTheirLegs(body, pose);
        // (standing: there's nowhere they can't turn to. Sat: as far round as a back and a neck go - one looking already
        // gives up a little further round)
        const float degree = MathF.PI / 180;
        var most = (free ? 999 : headOnly ? 95 : 135) + (look.Looks ? 15 : 0);
        look.Looks = wanted && upright && MathF.Abs(look.Round) < most * degree;
        if(look.Looks && look.Wait > 0) look.Wait -= dt;
        var on = look.Looks && look.Wait <= 0;
        look.Weight = Math.Clamp(look.Weight + (on ? dt : -dt) * look.Quick, 0, 1);
        // as much of the body as it takes: the head has the first of it, then the back and the hips - the feet stay put
        var (hipsGo, backGo) = on && !headOnly ? PhoneHeadSolver.Body(look.Round, free) : (0f, 0f);
        float Toward(float now, float goal) => now + Math.Clamp((goal - now) * (1 - MathF.Exp(-dt * look.Quick * 1.8f)), -3 * dt, 3 * dt);
        if(headOnly) look.Hips = look.Back = 0;
        else { look.Hips = Toward(look.Hips, hipsGo); look.Back = Toward(look.Back, backGo); }
        const float little = .002f;
        if(look.Weight <= 0 && MathF.Abs(look.Hips) < little && MathF.Abs(look.Back) < little) {
            look.Hips = look.Back = 0;
            look.Written.Clear();
            phoneFace.Remove(who);
            return wanted;
        }
        var w = SmoothStep(look.Weight);
        var touched = new HashSet<int>();
        if(hips >= 0 && MathF.Abs(look.Hips) >= little) TurnHips(body, pose, hips, look.Hips, touched);
        if(MathF.Abs(look.Back) >= little)
            for(var j = 0; j < TwistJoints.Length; j++) {
                var joint = BoneIndex(body, pose, TwistJoints[j]);
                if(joint >= 0 && Read(pose, joint, out var pivot, out _))
                    RotateSubtree(body, pose, joint, pivot, Quaternion.CreateFromAxisAngle(Vector3.UnitY, look.Back * TwistShare[j]), touched);
            }
        chestFull = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, look.Hips + look.Back) * chestFull);
        FaceLens(who, body, pose, neck, head, lens, chestFull, touched, w);
        MoveHungSkeletons(who, pose, starts);
        if(Read(pose, head, out _, out var skull)) LookEyesAt(who, lens, w, crowdEyes, skull, RestTurn(pose, head));
        look.Written.Clear();
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) look.Written[index] = (starts[index], *bone);
        }
        phoneTurnedAt[who] = renderFrame;   // (a hand on them: put on them as they're turned - PhoneHands.cs)
        return true;
    }

    // (each face's head and eye bones, by its skeleton: looked for once - every name read each frame, for a crowd, is a lot)
    private readonly Dictionary<nint, (int Head, int Left, int Right)> eyeBonesOf = new();
    private unsafe (int Head, int Left, int Right) EyeBonesIn(hkaSkeleton* skeleton) {
        if(eyeBonesOf.TryGetValue((nint)skeleton, out var known) && known.Head < skeleton->Bones.Length && known.Left < skeleton->Bones.Length && known.Right < skeleton->Bones.Length) return known;
        var found = (Head: -1, Left: -1, Right: -1);
        var bones = skeleton->Bones;
        for(var i = 0; i < bones.Length; i++)
            switch(bones[i].Name.String) { case "j_kao": found.Head = i; break; case "j_f_eye_l": found.Left = i; break; case "j_f_eye_r": found.Right = i; break; }
        if(eyeBonesOf.Count > 256) eyeBonesOf.Clear();
        return eyeBonesOf[(nint)skeleton] = found;
    }
}
