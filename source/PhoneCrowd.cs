using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace GrabbySlappy;

/// <summary>Someone in the list, and what you've given them for the shot.</summary>
internal sealed class CrowdOne {
    private volatile nint who;
    private readonly Body body = new();
    private volatile SignChoice sign = new();
    private volatile IdleFacePreset? worn;   // (what's on them: a copy of theirs to change)
    private Vector3 lipRest, tongueRest;     // (where theirs drips from - zero: by itself)
    private readonly ConcurrentDictionary<(Gesture Kind, int Side), SignEditData> edits = new();

    internal nint Who => who;
    internal string Name { get; private set; } = string.Empty;
    internal bool Pc { get; private set; }
    /// <summary>A grown person's body: a sign and a face can go on it.</summary>
    internal bool Poses { get; private set; }
    /// <summary>A Lalafell.</summary>
    internal bool Small { get; private set; }
    /// <summary>From you, m.</summary>
    internal float Far { get; private set; }
    /// <summary>Told to look at the camera.</summary>
    internal bool Look { get; private set; }

    internal SignChoice Sign => sign;
    /// <summary>The face you gave them, if they can wear it (a Lalafell: an everyday one).</summary>
    internal IdleFacePreset? Face => Poses && worn is { } its && (!Small || EverydayOnly(its)) ? its : null;
    /// <summary>...and which line of the list it came from.</summary>
    internal FacePick Picked { get; private set; }
    /// <summary>A sign or a face is set for them, whether they can have it or not.</summary>
    internal bool Given => worn != null || sign.Kind != Gesture.None;

    /// <summary>(UI) there, this far off.</summary>
    internal void Seen(nint actor, string name, bool pc, float far) {
        var rig = DrawnRace(actor, out _);
        who = actor;
        body.Actor = actor;
        Name = name;
        Pc = pc;
        Far = far;
        Poses = rig is >= 101 and <= 1801 && rig % 100 == 1;
        Small = DrawnLalafell(actor);
    }

    /// <summary>Where the list's arrow goes, just above their head.</summary>
    internal unsafe Vector3? AboveHead() {
        var actor = who;
        if(!Presence.Has(actor) || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return null;
        var pose = Skeletons.Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Read(pose, BoneIndex(body, pose, "j_kao"), out var head, out _)) return null;
        return rootAt + Vector3.Transform((head + Vector3.UnitY * .3f) * rootScale, rootTurn);
    }

    internal void TurnLook() => Look = !Look;
    internal void Raise(Gesture kind) => sign = sign with { Kind = kind };
    internal void Raise(SignChoice how) => sign = how;

    /// <summary>A line of the list put on them, as strong as yours is set.</summary>
    internal void Wear(FacePick pick, float strength) {
        var none = pick.Saved == null && pick.Id == 0;
        var strong = ClampIdleStrength(strength);
        Picked = pick;
        worn = none ? null : pick.Saved?.Copy() ?? new IdleFacePreset {
            Name = IdleLookFor(pick.Id)?.Style.Name ?? string.Empty, Face = pick.Id, Linked = true, Strength = strong, MouthStrength = strong, CheekStrength = strong, Tongue = pick.Id == 220
        };
        if(sign.Face != none) sign = sign with { Face = none };   // (a face of their own: not the sign's)
    }

    /// <summary>The same face, set otherwise.</summary>
    internal void Tune(IdleFacePreset how) => worn = how;

    internal Vector3 DripsFrom(bool tongue) => tongue ? tongueRest : lipRest;
    internal void DripFrom(bool tongue, Vector3 spot) { if(tongue) tongueRest = spot; else lipRest = spot; }

    /// <summary>Where you've put that hand of theirs, if you have.</summary>
    internal SignEditData? EditOf(Gesture kind, int side) => edits.TryGetValue((kind, side), out var own) ? own : null;
    internal void Edit(Gesture kind, int side, SignEditData how) => edits[(kind, side)] = how;
    internal bool Edited(Gesture kind) => edits.ContainsKey((kind, 0)) || edits.ContainsKey((kind, 1));
    internal void ForgetEdits(Gesture kind) {
        edits.TryRemove((kind, 0), out _);
        edits.TryRemove((kind, 1), out _);
    }
}

/// <summary>The people around, picked in the phone's own list (PhoneCrowdUi.cs) to look at its camera - and a hand sign and a face each, if you
/// give them one. On your screen only: nothing of it is sent, and it's gone with the phone.</summary>
internal sealed class PhoneCrowd(Settings mine, Func<nint, bool> isStandIn) {
    private const int Most = 24;
    internal const float Least = 1, Furthest = 25, Usual = 8;   // (how near you they have to be, as the slider goes)
    private readonly Dictionary<(ulong, int), CrowdOne> known = new();   // (UI) everyone listed since the phone came out
    private readonly List<CrowdOne> shown = new();                       // (UI) ...and who's in range now
    private volatile CrowdOne[] now = [];                                // (...of them, who's looking: for the bone update)
    private DateTime lookedFor;

    /// <summary>(UI) who's in range, the row each is on.</summary>
    internal IReadOnlyList<CrowdOne> Near => shown;
    /// <summary>Who's looking.</summary>
    internal ReadOnlySpan<CrowdOne> Looking => now;
    /// <summary>(UI) the list is open.</summary>
    internal bool Open { get; private set; }
    /// <summary>(UI) whose sign or face is open under their row, and whether it's the face.</summary>
    internal CrowdOne? Posing { get; private set; }
    internal bool PosingFace { get; private set; }

    internal CrowdOne? Of(nint who) {
        foreach(var one in now) if(one.Who == who) return one;
        return null;
    }

    internal bool Looks(nint who) => Of(who) != null;
    /// <summary>The sign you gave them, while they're looking.</summary>
    internal SignChoice? PoseOf(nint who) => Of(who) is { Poses: true, Sign: { Kind: not Gesture.None } sign } ? sign : null;
    /// <summary>The face you gave them, while they're looking.</summary>
    internal IdleFacePreset? FaceOf(nint who) => Of(who)?.Face;

    internal void Toggle() { Open = !Open; LookAgain(); }
    /// <summary>Who's listed has changed: looked for at once.</summary>
    internal void LookAgain() => lookedFor = default;
    internal void TurnLook(CrowdOne one) { one.TurnLook(); Share(); }

    /// <summary>Their signs or faces opened under their row - open already: shut.</summary>
    internal void Pose(CrowdOne one, bool face) {
        Posing = Posing == one && PosingFace == face ? null : one;
        PosingFace = face;
    }

    private void Lose() {
        if(now.Length > 0) now = [];
        shown.Clear();
    }

    /// <summary>(UI) the people nearest you, a few times a second.</summary>
    internal void Find(bool phoneOut) {
        if(!phoneOut) {
            Lose();
            known.Clear();
            Open = false;
            Posing = null;
            return;
        }
        if((DateTime.UtcNow - lookedFor).TotalSeconds < .3 || SelfActor() is not { } me) return;
        lookedFor = DateTime.UtcNow;
        var picked = false;
        foreach(var one in known.Values) picked |= one.Look;
        if(!picked && !Open) { Lose(); return; }
        var within = Math.Clamp(mine.PhoneCrowdWithin, Least, Furthest);
        var near = new List<CrowdOne>();
        foreach(var o in Objects) {
            if(o is not Dalamud.Game.ClientState.Objects.Types.ICharacter || o.Address == 0 || o.Address == me.Address) continue;
            var pc = o.ObjectKind == ObjectKind.Pc;
            if(pc ? !mine.PhoneCrowdPc : !mine.PhoneCrowdNpc) continue;
            var far = Vector3.Distance(o.Position, me.Position);
            if(far > within + 1 || isStandIn(o.Address) || !Drawn(o.Address)) continue;
            // (event NPCs can share an id - told apart by their place in the list)
            var key = (o.GameObjectId, o.ObjectKind is ObjectKind.Pc or ObjectKind.BattleNpc ? -1 : o.ObjectIndex);
            known.TryGetValue(key, out var one);
            // (one looking: a step over the line and they're still in it)
            if(far > within && (one == null || !one.Look || !shown.Contains(one))) continue;
            if(one == null) known[key] = one = new CrowdOne();
            one.Seen(o.Address, o.Name.TextValue is { Length: > 0 } name ? name : pc ? "Player" : "NPC", pc, far);
            near.Add(one);
        }
        near.Sort((a, b) => a.Far.CompareTo(b.Far));
        for(var i = near.Count - 1; i >= 0 && near.Count > Most; i--) if(!near[i].Look) near.RemoveAt(i);
        // (the list open: everyone stays on the row they're on, new ones under them - not shuffled about under the mouse)
        if(Open) {
            var order = new Dictionary<CrowdOne, int>();
            for(var i = 0; i < shown.Count; i++) order[shown[i]] = i;
            var kept = near.FindAll(order.ContainsKey);
            kept.Sort((a, b) => order[a].CompareTo(order[b]));
            kept.AddRange(near.FindAll(one => !order.ContainsKey(one)));
            near = kept;
        }
        shown.Clear();
        shown.AddRange(near);
        Share();
    }

    private void Share() {
        now = shown.FindAll(one => one.Look).ToArray();
        if(Posing is { } posing && (!shown.Contains(posing) || !posing.Look)) Posing = null;
    }

    /// <summary>Drawn, and with a person's bones to turn.</summary>
    private static unsafe bool Drawn(nint who) {
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->DrawObject;
        return draw != null && draw->IsVisible && Skeletons.Pose(who, out _) != null;
    }
}

/// <summary>Those looking, turned to the camera: as much of them as it takes - the eyes and head, then the back, then the hips over planted feet -
/// as you turn to it yourself.</summary>
internal sealed unsafe class CrowdLooks(PhoneCrowd crowd, Scene scene, CrowdLooks.Needs needs) {
    /// <summary>What's asked of somebody, and how they're turned: as whoever holds a phone is (PhoneTurn.cs).</summary>
    internal sealed class Needs {
        internal delegate bool HipsTurn(Body body, hkaPose* pose, int hips, float turn, HashSet<int> touched);
        internal delegate void FaceTurn(nint actor, Body body, hkaPose* pose, int neck, int head, Vector3 lens, Quaternion chest, HashSet<int> touched, float share);
        internal delegate void EyesTurn(nint actor, Vector3 at, float weight, PhonePose held, Quaternion skull, Quaternion restHead);
        /// <summary>Something else has their body.</summary>
        internal required Func<nint, bool> Busy { get; init; }
        /// <summary>Standing on legs of their own.</summary>
        internal required Func<nint, bool> HipsFree { get; init; }
        internal required HipsTurn TurnHips { get; init; }
        internal required FaceTurn TurnFace { get; init; }
        internal required EyesTurn TurnEyes { get; init; }
        /// <summary>They've been turned this frame.</summary>
        internal required Action<nint> Turned { get; init; }
        /// <summary>...or aren't any more: their face goes from where the game has it again.</summary>
        internal required Action<nint> Forget { get; init; }
    }

    private sealed class CrowdLook {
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
    private readonly Dictionary<nint, CrowdLook> turned = ByAddress.Map<CrowdLook>();
    private static readonly PhonePose Eyes = new() { EyesMost = 34 };

    /// <summary>How far they're on it, 0 to 1.</summary>
    internal float Weight(nint who) => turned.TryGetValue(who, out var look) ? look.Weight : 0;

    /// <summary>(Bone update, after the phones) the crowd turned.</summary>
    internal void Apply(bool phoneOut) {
        var now = crowd.Looking;
        if(now.Length == 0 && turned.Count == 0) return;
        if(!CameraPosition(out var camera)) return;
        if(phoneOut) foreach(var one in now) if(one.Who != 0 && !turned.ContainsKey(one.Who) && Presence.Has(one.Who)) turned[one.Who] = new CrowdLook(one.Who);
        var dt = Math.Clamp(lastDt, 0, .1f);
        List<nint>? gone = null;
        foreach(var (who, look) in turned)
            if(!Presence.Has(who) || needs.Busy(who) || !LookAtCamera(who, look, camera, phoneOut && crowd.Looks(who), dt)) (gone ??= new()).Add(who);
        if(gone != null) foreach(var who in gone) { turned.Remove(who); needs.Forget(who); }
    }

    /// <summary>Up on their legs: not sat (an NPC on a chair is only an animation - nothing else says so).</summary>
    private static bool OnTheirLegs(Body body, hkaPose* pose) {
        for(var side = 0; side < 2; side++) {
            var s = SideName[side];
            if(!Read(pose, BoneIndex(body, pose, $"j_asi_a_{s}"), out var thigh, out _) || !Read(pose, BoneIndex(body, pose, $"j_asi_c_{s}"), out var knee, out _) ||
               !Read(pose, BoneIndex(body, pose, $"j_asi_d_{s}"), out var foot, out _)) return false;
            if(thigh.Y - foot.Y < .78f * (Vector3.Distance(thigh, knee) + Vector3.Distance(knee, foot))) return false;
        }
        return true;
    }

    /// <summary>One of them turned to it. False: done with them.</summary>
    private bool LookAtCamera(nint who, CrowdLook look, Vector3 camera, bool wanted, float dt) {
        var pose = Skeletons.Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = look.Body;
        int hips = BoneIndex(body, pose, "n_hara"), spine = BoneIndex(body, pose, TwistJoints[0]), chest = BoneIndex(body, pose, "j_sebo_c"), neck = BoneIndex(body, pose, "j_kubi"), head = BoneIndex(body, pose, "j_kao");
        if(spine < 0 || chest < 0 || neck < 0 || head < 0) return false;
        // (hands posed on them already: the body's left alone - it'd take the hands off what they hold)
        var headOnly = scene.Posed.Has(who);
        // (not animated again since: as it was before our turn, not turned a second time)
        bool Still(int index) {
            if(index < 0 || !look.Written.TryGetValue(index, out var had)) return false;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            return bone != null && MathF.Abs(Quaternion.Dot(TurnOf(*bone), TurnOf(had.Result))) > 1 - 1e-7f
                && MathF.Abs(Quaternion.Dot(TurnOf(had.Base), TurnOf(had.Result))) < 1 - 1e-6f;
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
        var free = !headOnly && hips >= 0 && upright && look.Speed < .3f && needs.HipsFree(who) && OnTheirLegs(body, pose);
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
            needs.Forget(who);
            return wanted;
        }
        var w = SmoothStep(look.Weight);
        var touched = new HashSet<int>();
        if(MathF.Abs(look.Hips) >= little && (hips < 0 || !needs.TurnHips(body, pose, hips, look.Hips, touched))) look.Hips = 0;
        if(MathF.Abs(look.Back) >= little)
            for(var j = 0; j < TwistJoints.Length; j++) {
                var joint = BoneIndex(body, pose, TwistJoints[j]);
                if(joint >= 0 && Read(pose, joint, out var pivot, out _))
                    RotateSubtree(body, pose, joint, pivot, Quaternion.CreateFromAxisAngle(Vector3.UnitY, look.Back * HandPoser.TwistShare[j]), touched);
            }
        chestFull = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, look.Hips + look.Back) * chestFull);
        needs.TurnFace(who, body, pose, neck, head, lens, chestFull, touched, w);
        MoveHungSkeletons(who, pose, starts);
        if(Read(pose, head, out _, out var skull)) needs.TurnEyes(who, lens, w, Eyes, skull, RestTurn(pose, head));
        look.Written.Clear();
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) look.Written[index] = (starts[index], *bone);
        }
        needs.Turned(who);   // (a hand on them: put on them as they're turned - PhoneHands.cs)
        return true;
    }
}
