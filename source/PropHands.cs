using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using SlappyProps;

namespace GrabbySlappy;

// The arms that hold a prop: the arm to it, the fingers round it, the hand as it ends up. Which props there are: RpProps.cs.
internal sealed partial class PropHands(Props props, PropFaces propFaces, PropEffects propEffects, Faces faces, Leaning leaning, Tipsiness tipsiness,
    Grips grips, HandPoser handPoser, PlacedHands placedHands, ToyPosing toyPosing, Func<StandingBody> bodyNow, Func<Settings> settings,
    PropHands.Surfaces surfaces, PropHands.Things things, PropHands.Others others) {
    private Settings config => settings();
    private StandingBody standing => bodyNow();

    // A hand on a surface (6.4n).
    internal delegate (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward)? ArmForLean(nint who, int side, in RpArmView arm);
    internal delegate (RpGripped Hold, Vector3 Spot, Vector3 Wrist, Vector3 Fingers, Vector3 Palm, bool Anew) AimForLean(nint who, int side,
        LeanHand lean, RpHandForm form, float length, float handLength, (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) body, Vector3? drawnOff);
    internal sealed record Surfaces(Func<bool> Any, Func<nint, int, LeanHand?> On, Action<HashSet<nint>> Owners, Action<nint, int> Forget, Action Reached,
        ArmForLean Arm, Func<float, RpHandForm, float, bool> RoundReady, AimForLean Aim, Func<nint, int, float, Vector3, Vector3, Vector3, float, Vector3> Elbow);

    // What has a hold of its own (6.4u), or is thrown (6.4r).
    internal delegate void BookDown(RpArm arm, RpItem item, in SlappyProps.Pose lies, float scale, float outward);
    internal delegate bool CrookAt(nint who, int side, ArmJoints joints, Prop p, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, out Vector3 at, out Quaternion turn);
    internal sealed record Things(Action<RpArm, RpItem, ArmAt, float, float> GymHand, BookDown Book, Action<RpArm, RpItem, float, float> CrookHand, CrookAt Crook,
        Func<nint, int, Prop, Vector3, float, float, float, Vector3, Vector3> PurseClear, Action<nint, SkinCloud> PurseRoom, Action<nint, SkinCloud> Torso,
        Func<nint, int, RpSwing?> Follows, Action<RpArm, nint, int, RpSwing> ThrowPast, Action<RpArm, RpItem?, ArmAt, float, float, float> ThrowHand);

    internal delegate bool TransformNow(nint actor, Body body, string name, out Vector3 at, out Quaternion turn, out Vector3 scale);
    internal sealed record Others(Func<nint, int, bool> Stowed, Func<RpItem, Vector3> DraggedBy, Func<nint, int, bool> PhoneIn, Action<nint, int> CarryPhone,
        Func<Body, nint, int, hkQsTransformf, hkQsTransformf> StartAfterPhone, Action<Body, nint, int, hkQsTransformf, hkQsTransformf, bool> RememberAfterPhone,
        Func<nint, int, bool> HandsPosed, Action<Body, PoseView, int, float[], HashSet<int>> PoseSignFingers, TransformNow CurrentTransform,
        Func<nint, SkinCloud, List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)>, Func<SkinVertex, bool>, bool> SkinPoints);

    /// <summary>One arm holding one, as it's posed: kept till it's down again.</summary>
    internal sealed class RpArm {
        public ArmAt? ThrowsFrom; public SlappyProps.Pose? ThrowsIn; public bool Throwing;   // (about to throw: the arm as it was before that, what's in it as it was in it - RpThrow.cs)
        public int BarIs = 1;                              // (a bar in the fist: which way along it the thumb is)
        public float Turns;                                // (what's in it is being let turn round: how far open the fingers are for that)
        public readonly PlacedHand Placed = new();
        public readonly PutArm Put = new();
        public readonly Dictionary<int, hkQsTransformf> Starts = new();
        public EvenRise? Rise;                             // (its bones on the way up or down: RpEven.cs)
        public readonly HashSet<int> Touched = new();
        public float Weight;
        public int Frame = -100;                           // (its bones put back as the game had them, this frame)
        public bool Has;
        public Vector3 Shoulder;                           // (model space)
        public Quaternion Heading = Quaternion.Identity;
        public float Length, HandLength, WorldScale = 1, Missed;   // (Missed: seconds nobody looked)
        public Vector3 WristOwn, Fingers = Vector3.UnitZ, Palm = -Vector3.UnitX;   // (the chest's frame; the wrist off the shoulder, arm lengths)
        public RpGripped? Hold;                            // (how it's held, worked out for this hand)
        public (float Size, float Scale, RpHandForm? Form) HoldFor;
        public RpHandForm? Form;
        public float HoldPalm;
        // (the hand as posed - before Customize+'s turns are undone on the bones, which leaves them set so that it's drawn there)
        public Vector3 HandAt;
        public Quaternion HandTurn = Quaternion.Identity;
        public int HandFrame = -100;
        // (and as it was drawn, from there: a little off, bigger; its own fingers' lengths)
        public Vector3 DrawnOff;
        public Quaternion DrawnBy = Quaternion.Identity;
        public float DrawnPalm;
        public RpHandForm? DrawnForm;
        public RpCarry? Carry;                             // (a cigarette, a glass: the arm on its own path - RpCarry.cs)
        public PlacedPose? Carried;                        // (...worked out this frame)
        public Quaternion? CollarShown;
        public int CollarFrame = -100;
        public Vector3 ShoulderWorld;
        public Quaternion FrameWorld = Quaternion.Identity;
        public float WasAway, RollBy;
        public bool WasBusy, Brought;
        public Vector3 BarWay = Vector3.UnitX, HeldBar;
        public float HeldFace = 1;
        public readonly RpBringing Over = new();                // (on its way to where something's done)
        public Quaternion HeldTurn = Quaternion.Identity;
        public EvenHand? Even;                             // (its way through all it's told: RpEven.cs)
        public bool Exact;                                 // (...no less than that, this moment: at the lips)
        public Vector3 Out, OutWay;                        // (its elbow as it's shown, off the line from the shoulder to the hand)
        public float OutGo;
        public int OutFrame = -100;
        public float Rising;                               // (how fast its weight goes, a second)
        public Vector3 ElbowShown;
        public int ElbowFrame = -100;
        public Vector3 SwayMid, Sway;                      // (...how that swings as they walk: RpPurseHold.cs)
        public Vector3 AnimHand;                           // (the hand as the game's animation has it: off the shoulder, chest's frame, arm lengths)
        public Vector3 Miss;                               // (how far off the drawn one came out, last frame: chest's frame, the world's metres)
        public float RollShown, HoldRoll;
        public float Roll;                                 // (the hand turned round the prop from there, to where it's easiest: held; at what it's doing)
        public SignEditData RollEdit = SignEditData.None;
        public float FaceSide = 1;                         // (one that's to face a way: which side of it the palm's on)
        public int RollFrame;
        public Vector3 RollGrip, RollAxis;
        public Vector3 NaturalFingers, NaturalPalm;        // (how a hand is at such a place: eased; its own side +X)
        public float[]? ShapeNow;
        public readonly float[] ShapeMade = new float[84];
        public float Ahead;                                // (a book held close: how much further off them)
        public float Beside;                               // (hanging down with something: how much further out to the side)
        public Vector3 GripWorld, Off;                     // (the held spot asked for; how far the last ones came out from it, made up for)
        public bool Second;                                // (the other hand on something held in the first)
        public Vector3 WristWorld, FingersWorld, PalmWorld;   // (the hand it was worked out for)
        public ArmJoints Joints;
        public Vector3 GizmoAt;
        public bool Gym, GymBusy; public Vector3 MidShoulder;   // (its whole arm the scene\'s: RpGymHold.cs. Its shoulder, off the middle of the two)
        public string Type = string.Empty;

        internal RpArmView View => new(Weight, Length, HandLength, WorldScale, Shoulder, Heading, MidShoulder, Joints, GizmoAt,
            ShoulderWorld, FrameWorld, WristWorld, FingersWorld, PalmWorld, NaturalFingers, NaturalPalm, Form, Type);
    }

    /// <summary>The arm as it was when asked for. The hand's form is kept until there's a new one.</summary>
    internal readonly record struct RpArmView(float Weight, float Length, float HandLength, float WorldScale, Vector3 Shoulder, Quaternion Heading,
        Vector3 MidShoulder, ArmJoints Joints, Vector3 GizmoAt, Vector3 ShoulderWorld, Quaternion FrameWorld, Vector3 WristWorld, Vector3 FingersWorld,
        Vector3 PalmWorld, Vector3 NaturalFingers, Vector3 NaturalPalm, RpHandForm? Form, string Type);

    private readonly Dictionary<(nint Who, int Side), RpArm> rpArms = new();

    internal RpArmView? RpArmOf(nint who, int side) => rpArms.TryGetValue((who, side), out var arm) ? arm.View : null;

    internal RpGripped? RpArmGrip(nint who, int side, string type) =>
        rpArms.TryGetValue((who, side), out var arm) && arm.Type == type ? arm.Hold : null;

    internal hkQsTransformf? RpHandStart(nint who, int side, int hand) =>
        rpArms.TryGetValue((who, side), out var arm) && arm.Starts.TryGetValue(hand, out var start) ? start : null;

    internal ReadOnlySpan<float> RpArmAngles(nint who, int side, bool carried) {
        var arm = rpArms[(who, side)];
        return carried && arm.Carry is { } c ? c.Motion.Now : arm.Placed.Arm.Now;
    }

    internal float RpGripCost(nint who, int side, Vector3 at, Vector3 fingers, Vector3 palm, float atMost) =>
        rpArms[(who, side)].Placed.Arm.Try(at, fingers, palm, atMost);

    internal void RpArmsClear() => rpArms.Clear();

    internal void RpForgetArms(nint who) {
        for(var side = 0; side < 2; side++) rpArms.Remove((who, side));
    }

    /// <summary>Arms that are down with nothing to do, let go of: known for where they'd get to (a hand looked for on a table asks each frame), never
    /// posed. (Each was worked out from nothing, every frame, to be put on at a weight of 0 - 8 ms for two.)</summary>
    internal void RpArmsIdle() {
        if(rpArms.Count == 0) return;
        using var lent = Spare.List(rpArms, out var now);
        foreach(var (key, arm) in now)
            if(arm.Weight <= 0 && surfaces.On(key.Who, key.Side) == null && props.Held(key.Who, key.Side) == null && RpHelped(key.Who, key.Side, true) == null) rpArms.Remove(key);
    }

    internal bool RpArmsAny => rpArms.Count > 0 || surfaces.Any();

    /// <summary>How far up that hand is with what it has, 0 to 1. Null: it isn't one of these.</summary>
    internal float? RpArmWeight(nint who, int side) => rpArms.TryGetValue((who, side), out var arm) ? arm.Weight : null;

    internal (float Weight, Vector3 WristOwn, Vector3 Fingers, Vector3 Palm)? RpHandForToy(nint actor, int side) =>
        rpArms.TryGetValue((actor, side), out var had) && had.Frame >= renderFrame - 2 && had.Hold != null
            ? (had.Weight, had.WristOwn, had.Fingers, had.Palm) : null;

    internal void RpArmOwners(HashSet<nint> owners) {
        foreach(var key in rpArms.Keys) owners.Add(key.Who);
        surfaces.Owners(owners);
    }

    /// <summary>Something went wrong with one's props: their arms are the game's again.</summary>
    internal void RpArmsBack(nint who) {
        for(var side = 0; side < 2; side++) {
            // (made ready to be posed already: not left straight out to the side)
            if(rpArms.TryGetValue((who, side), out var arm)) try { RpArmBack(who, arm); } catch(Exception) { }
            surfaces.Forget(who, side);
        }
    }

    /// <summary>How the pairs have moved and turned what they hold, a moment on.</summary>
    internal void RpEditsStep() {
        foreach(var edit in rpEditsTheirs.Values) edit.Step(lastDt);
    }

    /// <summary>(The bone update, the scene a moment on) every arm of these.</summary>
    /// <param name="posed">Who's had one posed.</param>
    internal void RpPoseArms(PropScene scene, PropSight sight, List<nint> posed) {
        // (a hand over what stands there: down to it with them)
        foreach(var to in scene.Reaches) {
            standing.Reaches((nint)to.Actor, RpSide(to.Side), to.Wrist);
            if(SelfActor()?.Address == (nint)to.Actor) surfaces.Reached();
        }
        using var lent3 = Spare.List(rpArms, out var now3);
        foreach(var (key, arm) in now3) try {
            if(!rpArms.ContainsKey(key)) continue;         // (their other one failed: put away)
            RpPoseWish(key, arm, RpWishFor(scene, sight, key), posed);
        } catch(Exception ex) { props.PutOff(key.Who, ex); }
    }

    private RpHandWish RpWishFor(PropScene scene, PropSight sight, (nint Who, int Side) key) {
        var item = props.Held(key.Who, key.Side);
        // (that hand's on someone now: what it had is out of the way, and there again after)
        var stowed = item is { Going: false, P.Mouth: false } && others.Stowed(key.Who, key.Side);
        if(stowed && item!.P.Busy) scene.Break(item.P.Id);
        // (round a flame, whatever's its own; else its own; else on what's in the other)
        var helps = RpHelped(key.Who, key.Side, item == null);
        var lean = item == null && helps == null ? surfaces.On(key.Who, key.Side) : null;
        var unseen = sight.Unseen(key.Who);
        var past = item == null && helps == null && lean == null && !unseen ? things.Follows(key.Who, key.Side) : null;
        return new(item, helps, lean, past, stowed, unseen);
    }

    private void RpPoseWish((nint Who, int Side) key, RpArm arm, in RpHandWish wish, List<nint> posed) {
        var item = wish.Item;
        var helps = wish.Help;
        var lean = wish.Lean;
        var past = wish.Past;
        var unseen = wish.Unseen;
        // (how it's held still being worked out: a hand that's down waits for it, one that's up stays as it is)
        var ready = unseen || arm.Length < .01f || arm.Form is not { } its || (helps is { } other ? grips.Ready(other.How, its, arm.HandLength * arm.WorldScale, other.Size, other.Spot)
            : item == null || grips.Ready(item.P, its, arm.HandLength * arm.WorldScale, arm.Length * arm.WorldScale, arm.Weight >= 1));
        // (a toy just put away for it: on from where that has the hand)
        if(ready && item is { Going: false } && arm.Weight <= 0 && toyPosing.Leaving(key.Who, key.Side) is { } rise) RpFromToy(key.Who, key.Side, arm, rise);
        if(!ready && arm.Weight <= 0) { RpArmBack(key.Who, arm); return; }
        if(unseen) arm.Missed = MathF.Min(arm.Missed + Math.Clamp(lastDt, 0, .1f), 2);
        if(ready && !unseen && wish.HasProp) RpAim(key.Who, key.Side, arm, item, helps);
        else if(past != null) things.ThrowPast(arm, key.Who, key.Side, past);
        // (round a bar: how, still being worked out)
        if(lean is { Thick: > 0 } round && arm.Form is { } theirHand && !surfaces.RoundReady(round.Thick, theirHand, arm.HandLength * arm.WorldScale)) { if(arm.Weight <= 0) RpArmBack(key.Who, arm); return; }
        if(!unseen && lean != null) RpLean(key.Who, key.Side, arm, lean);
        // (what's shaken, what's at the lips: right where that has it. Not seen: from where it's to be, when they are again)
        arm.Exact = item is { P: { Busy: true, AtLips: true } or { Wind: > 0 } } && helps == null;
        if(!unseen) RpEvenHand(arm, lastDt, lean != null || past != null || ready && wish.HasProp, arm.Exact || item is { P: { Busy: true, Rig.Kind: "shaker" } });
        else arm.Even?.Forget();
        var phone = !wish.Stowed && past == null && lean == null && (item == null || item.Going) && others.PhoneIn(key.Who, key.Side);
        var toGo = lean == null ? 0 : standing.ToGo(key.Who);
        RpRise(arm, lastDt, wish.Rate(arm.Weight, arm.Type, phone, toGo));
        if(wish.Stowed && arm.Weight <= 0) { RpArmBack(key.Who, arm); return; }
        if(arm.Frame != renderFrame) { if(!wish.HasProp && lean == null) rpArms.Remove(key); return; }
        if(RpPoseArm(key.Who, key.Side, arm, helps == null ? item : null)) {
            if(!posed.Contains(key.Who)) posed.Add(key.Who);
            others.CarryPhone(key.Who, key.Side);
        } else RpArmBack(key.Who, arm);
        if(!wish.HasProp && (lean == null || lean.Going) && arm.Weight <= 0) rpArms.Remove(key);
    }

    private readonly record struct RpHandWish(RpItem? Item, RpOn? Help, LeanHand? Lean, RpSwing? Past, bool Stowed, bool Unseen) {
        internal bool HasProp => Item != null || Help != null;

        /// <summary>How fast the arm goes up or down, a second.</summary>
        internal float Rate(float weight, string last, bool phone, float toGo) {
            if(Stowed) return -7f;
            if(Past is { } past) return past.Since < .46f ? 2 : -1.9f;
            if(Lean is { } lean) {
                if(lean.Going) return -1.9f;
                return weight < .3f && toGo > .20f ? -.4f : 1.9f;
            }
            if(phone) return -4f;
            if(Item is { Going: true }) return -1.6f;
            if(Help is { Type: "lid" }) return 1.35f;
            if(Item is { } item) {
                var p = item.P;
                if(Help == null) {
                    if(p.Brought) return p.Busy && !p.Leaving ? 2.4f : -1.35f;
                    if(p.Pack != null) return p.Reaching ? 1.2f : -1.6f;
                    if(p.Goal != null) return 1.2f;
                    if(p.Mouth && p.AtLips) return 1.25f;
                }
                return p.Busy ? 2.6f : 1.55f;
            }
            if(Help is { } on) return on.Type switch { "cap" or "crown" => 1.25f, "flame" => 1.75f, _ => 1.6f };
            return last is "cap" or "crown" ? -1.05f : -1.5f;
        }
    }

    /// <summary>(All of them done, what's in the hands too) kept as they are now.</summary>
    internal static void RpArmsPosed(List<nint> posed) {
        foreach(var who in posed) { RecordPre(who); Follow(who); }
    }

    /// <summary>Where someone is, for the scene: their lips, their shoulders, where each hand holds a thing by itself.
    /// <paramref name="posing"/>: the arms that hold one put back as the game had them, to be posed from there.</summary>
    internal unsafe bool RpTrack(nint who, bool posing = false) {
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(who);
        RpNewBody(who, body, pose);
        int chest = BoneIndex(body, pose, "j_sebo_c"), head = BoneIndex(body, pose, "j_kao");
        if(!Read(pose, chest, out _, out var chestTurn) || !Read(pose, head, out var headAt, out var headTurn)) return false;
        var heading = Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTurn(pose, chest)));
        var drawn = new PropMouths.Drawn(rootAt, rootTurn, rootScale);
        Span<Vector3> grips = stackalloc Vector3[2], shoulders = stackalloc Vector3[2];
        var reach = 0f;
        for(var side = 0; side < 2; side++) {
            var s = SideName[side];
            int upper = BoneIndex(body, pose, $"j_ude_a_{s}"), fore = BoneIndex(body, pose, $"j_ude_b_{s}"), hand = BoneIndex(body, pose, $"j_te_{s}");
            if(upper < 0 || fore < 0 || hand < 0) return false;
            var held = props.Held(who, side);
            if(!rpArms.TryGetValue((who, side), out var arm)) {
                arm = new RpArm();
                if(held != null || !posing || RpHelped(who, side, true) != null || surfaces.On(who, side) != null) rpArms[(who, side)] = arm;
            }
            arm.Has = held != null;
            // (a hand doing something else - a sign, a grab, the phone: the prop stays in it, the arm's theirs)
            if(posing && rpArms.ContainsKey((who, side)) && !others.HandsPosed(who, hand) && !others.HandsPosed(who, fore))
                RpStartArm(who, side, arm, body, pose, upper, fore, hand, heading);
            if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) return false;
            arm.Shoulder = shoulder;
            arm.WorldScale = MathF.Max(rootScale.Y, .05f);
            arm.Heading = heading;
            arm.Length = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
            // (as it's drawn, once that's been seen: a hand made bigger is that much further to its fingers)
            arm.HandLength = arm.DrawnPalm > 0 ? arm.DrawnPalm : handPoser.PalmNormal(body, pose, side, out _, out var fingers, out _) ? Math.Clamp(fingers.Length(), .03f, .2f) : .085f;
            arm.Form = arm.DrawnForm ?? RpFormOf(body, pose, side) ?? arm.Form;
            arm.MidShoulder = Vector3.Transform(shoulder - RpMidShoulders(body, pose, shoulder), Quaternion.Inverse(heading));
            var rest = RpHandRest(who, side, arm, held, posing, rootScale.Y);
            if(held is { Resize: true }) (held.P.Size, held.Resize) = (RpSizeBy(who, rootScale.Y * arm.Length, held.P.Rig.Kind == "purse") * RpTypeSize(held.P.Type), false);
            // (one in the lips: in neither hand, but as big)
            if(side == 0) foreach(var item in props.All) if(item.Resize && item.P.Owner == who && item.P is { Mouth: true, Side: null }) (item.P.Size, item.Resize) = (RpSizeBy(who, rootScale.Y * arm.Length) * RpTypeSize(item.P.Type), false);
            shoulders[side] = drawn.World(shoulder);
            grips[side] = drawn.World(shoulder + Vector3.Transform(rest, heading) * arm.Length);
            reach = MathF.Max(reach, arm.Length * 1.14f * rootScale.Y);
        }
        Span<Vector3> pockets = stackalloc Vector3[2];
        var hips = RpPockets(body, pose, drawn, pockets);
        var mouth = RpMeasureMouth(who, posing, body, pose, head, headAt, headTurn, drawn, out var corner);
        try {
            props.SceneNow().Track(who, new ActorPose(mouth.Lips, grips[1], grips[0], shoulders[1], shoulders[0], Math.Clamp(reach, .05f, 9f), Quaternion.Normalize(rootTurn * heading),
                pockets[1], pockets[0], hips, mouth.Seam ?? default, mouth.Hang, corner, RpRoomFor(who), rootScale.Y));
        } catch(ArgumentException) { return false; }
        return true;
    }

    private unsafe void RpStartArm(nint who, int side, RpArm arm, Body body, hkaPose* pose, int upper, int fore, int hand, Quaternion heading) {
        if(ArmBonesOf(body, pose, side) == null) return;
        arm.Starts.Clear();
        arm.Touched.Clear();
        foreach(var index in Subtree(body, pose, handPoser.ArmTop(body, pose, side, upper))) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var start = others.StartAfterPhone(body, who, index, *bone);
            *bone = start;
            arm.Starts[index] = start;
        }
        if(Read(pose, upper, out var animUpper, out _) && Read(pose, fore, out var animFore, out _) && Read(pose, hand, out var animHand, out _))
            arm.AnimHand = Vector3.Transform(animHand - animUpper, Quaternion.Inverse(heading)) / MathF.Max(.05f, Vector3.Distance(animUpper, animFore) + Vector3.Distance(animFore, animHand));
        ResetToReference(body, pose, upper, arm.Touched);
        arm.Frame = renderFrame;
    }

    private Vector3 RpHandRest(nint who, int side, RpArm arm, RpItem? held, bool posing, float scale) {
        var outward = side == 0 ? 1f : -1f;
        // (held in front of the chest; a balloon out to the side, clear of the face)
        var rest = held?.P.Rig.Kind switch { "rope" => new Vector3(outward * .34f, -.42f, .52f), "gift" or "box" or "ashtray" => new Vector3(outward * .10f, -.62f, .52f), "crate" => new Vector3(outward * .12f, -.93f, .13f), "hookah" => new Vector3(outward * .04f, -.42f, .66f), _ => new Vector3(outward * .06f, -.46f, .68f) };
        if(held?.P is { Rig.Kind: "smoke" } smoke) rest = smoke.Pose switch { 1 => new Vector3(outward * .31f, .24f, .50f), 2 => new Vector3(outward * .02f, -.34f, .66f), 4 => new Vector3(outward * -.114f, .116f, .449f), 3 => new Vector3(outward * .06f, -.44f, .60f), _ => new Vector3(outward * .08f, -.48f, .64f) };
        else if(held?.P.Rig.Kind == "lighter") rest = new Vector3(outward * .02f, -.36f, .64f);
        if(held != null && SlappyProps.PropScene.IdleOf(held.P) is { } put) rest = put with { X = put.X * outward };
        if(held != null && props.Scene is { } sees) rest = sees.Beside(held.P, rest, outward, posing ? Math.Clamp(lastDt, 0, .1f) : 0);
        if(held?.P is { Rig.Kind: "purse" } purse) rest = PlacedHands.OwnSide(RpPurseRest(purse, posing ? RpPurseSway(arm, outward, Math.Clamp(lastDt, 0, .1f)) : arm.Sway), outward);
        if(held != null) rest = RpHeldClear(who, side, held.P, rest, outward, arm.Length, scale, arm.MidShoulder);
        if(held != null) rest += RpEditOf(held).Move;
        if(held?.P is { Rig.Kind: "pistol" } pistol) rest = PlacedHands.OwnSide(PropScene.PistolPoses[pistol.Pose].At + (posing ? RpPurseSway(arm, outward, Math.Clamp(lastDt, 0, .1f)) : arm.Sway) * (pistol.Pose == 0 ? .30f : .05f), outward) + RpEditOf(held).Move;
        if(posing && held?.P is { } swings && PropScene.Gym(swings)) RpPurseSway(arm, outward, Math.Clamp(lastDt, 0, .1f));
        var most = held?.P is { Rig.Kind: "purse" } hangs && !RpCrooked(hangs) || held?.P.Rig.Kind == "pistol" ? RpPurseReach : .98f;   // (what's in the hand, not the wrist)
        if(rest.Length() > most) rest = Vector3.Normalize(rest) * most;
        return rest;
    }

    // (their front pockets: just out of the hip, as wide as they are at the shoulders)
    private static unsafe Quaternion RpPockets(Body body, hkaPose* pose, in PropMouths.Drawn drawn, Span<Vector3> pockets) {
        var hips = default(Quaternion);
        if(BoneIndex(body, pose, "j_kosi") is >= 0 and var pelvis && Read(pose, pelvis, out _, out var pelvisTurn)) {
            var hipWay = Quaternion.Normalize(pelvisTurn * Quaternion.Inverse(RestTurn(pose, pelvis)));
            for(var side = 0; side < 2; side++) {
                int leg = BoneIndex(body, pose, $"j_asi_a_{SideName[side]}"), upper = BoneIndex(body, pose, $"j_ude_a_{SideName[side]}");
                if(leg < 0 || upper < 0 || !Read(pose, leg, out var hip, out _)) continue;
                Vector3 legRest = RestTransform(pose, leg).At, armRest = RestTransform(pose, upper).At;
                var wide = MathF.Abs(armRest.X);
                var outward = side == 0 ? 1f : -1f;
                pockets[side] = drawn.World(hip + Vector3.Transform(new Vector3(outward * (wide * 1.12f - MathF.Abs(legRest.X)), .055f * MathF.Abs(armRest.Y - legRest.Y), wide * .58f), hipWay));
                hips = Quaternion.Normalize(drawn.Turn * hipWay);
            }
            if(pockets[0] == default || pockets[1] == default) (pockets[0], pockets[1], hips) = (default, default, default);
        }
        return hips;
    }

    private unsafe (SlappyProps.Pose Lips, Vector3? Seam, float Hang) RpMeasureMouth(nint who, bool posing, Body body, hkaPose* pose,
        int head, Vector3 headAt, Quaternion headTurn, in PropMouths.Drawn drawn, out Vector3 corner) {
        var headRest = RestTurn(pose, head);
        var face = Quaternion.Normalize(headTurn * Quaternion.Inverse(headRest));
        var lips = headAt + Vector3.Transform(leaning.LipsOf(who, pose, head, headRest, KissUnit(body, pose, pose->Skeleton->ReferencePose.Length)), face);
        // (where the lips meet, if this face's been read)
        Vector3? seam = null;
        var hang = .24f;
        corner = Vector3.Zero;
        if(propFaces.Mouths.ShapeOf(who) is { } shape) {
            var unit = KissUnit(body, pose, pose->Skeleton->ReferencePose.Length);
            seam = headAt + Vector3.Transform(leaning.LipsBase(who, pose, head, headRest, unit) - new Vector3(0, 0, .004f * unit) + shape.Off, face);
            hang = propFaces.Mouths.HangOf(who, props.SmokeThick(who), drawn.Scale.Y);
            if(shape.Side is { } side) corner = side * drawn.Scale.Y;
        }
        // (as it's drawn: Customize+ may have it bigger, or elsewhere. Known all along, not only while there's a face on it:
        // found out as a puff's face began, the hand went for where the mouth wasn't, and snapped over just before it)
        // (measured on the head itself, the frame before: what was measured for the arms isn't gone on with while they're down -
        // one between the lips then stayed where the head had been)
        var measured = RpHeadShiftNow(who, pose, head);
        if(posing) RpHeadIs(who, pose, head);
        var shift = measured ?? DeltaOf(BodyFor(who), head);
        if(measured == null && shift.IsIdentity) shift = faces.HeadShift(who);
        if(!float.IsFinite(shift.M11) || !float.IsFinite(shift.M41) || shift.Translation.Length() > .3f || Vector3.Distance(Vector3.Transform(lips, shift), lips) > .15f) shift = Matrix4x4.Identity;
        return propFaces.Mouths.Measured(who, lips, seam, hang, face, shift, measured != null, drawn, lastDt);
    }

    /// <summary>How you've moved and turned the hand that holds one (yours: kept per prop and hand; a pair's: as sent).</summary>
    internal SignEditData RpEditOf(RpItem item) => others.DraggedBy(item) is var by && by != Vector3.Zero ? RpEditKept(item) is var kept ? kept with { Move = kept.Move + by } : kept : RpEditKept(item);
    private SignEditData RpEditKept(RpItem item) {
        if(item.P.Side is not { } hand) return SignEditData.None;
        if(item.From.Length > 0) return rpEditsTheirs.TryGetValue(item.P.Id, out var theirs) ? theirs.Shown : SignEditData.None;
        return config.RpEdits != null && config.RpEdits.TryGetValue($"{RpHoldType(item.P)}:{RpSide(hand)}", out var kept) && SignEditRead(kept) is { } e ? e : SignEditData.None;
    }

    private readonly Dictionary<long, RpEditSeen> rpEditsTheirs = new();

    internal void RpForgetEdit(long id) => rpEditsTheirs.Remove(id);

    /// <summary>A new hold starts where they have it. After that the hand follows their changes.</summary>
    internal void RpEditFrom(long id, SignEditData edit) {
        if(rpEditsTheirs.TryGetValue(id, out var seen)) seen.Goal = edit;
        else rpEditsTheirs[id] = new RpEditSeen(edit);
    }

    private const float RpRollStep = 10 * MathF.PI / 180;
    private const float RpTucked = 28 * MathF.PI / 180;

    /// <summary>The hand turned round what it holds to where the arm has it easiest: a step either way from where it is, and now
    /// and then all the way round - taken only if it's clearly better, so it doesn't go back and forth.</summary>
    internal static float RpRollFor(HandPlaceArm arm, RpGripped hold, Vector3 grip, Vector3 axis, Vector3 side, float knuckles, float toTable, float roll, bool allRound) {
        axis = SafeNormal(axis, Vector3.UnitY);
        // (atMost: a way that costs as much or more isn't taken - how much more needn't be known)
        float Cost(float r, float atMost = 1e30f) {
            var (w, f, n) = hold.Hand(grip, axis, Vector3.Transform(side, Quaternion.CreateFromAxisAngle(axis, r)), knuckles);
            return arm.Try(PlacedHands.GripOf(HandPlace.Shoulder + w * toTable, f, n), f, n, atMost);
        }
        var best = roll;
        var least = Cost(roll);
        if(allRound) for(var k = -5; k <= 6; k++) { var r = k * MathF.PI / 6; var c = Cost(r, least * .75f - 1); if(c < least * .75f - 1) { least = c; best = r; } }
        for(var way = -1; way <= 1; way += 2) { var c = Cost(best + way * RpRollStep, least - .15f); if(c < least - .15f) { least = c; best += way * RpRollStep; break; } }
        return best;
    }

    /// <summary>Which way round the hand is to a prop's up, by how a hand is there by itself.</summary>
    internal static Vector3 RpSideWay(RpGripped hold, Vector3 fingers, Vector3 palm) {
        var thumb = Vector3.Cross(palm, fingers);
        return fingers * hold.Side.X + palm * hold.Side.Y + thumb * hold.Side.Z;
    }

    /// <summary>Something for a hand to be on that isn't held in it.</summary>
    internal readonly record struct RpOn(Vector3 At, Vector3 Axis, RpHow How, string Type, float Size, Vector3? Toward, bool Theirs, float Open = 0) {
        /// <summary>How far up it its hold is, as that's worked out.</summary>
        internal float Spot => How.Kind == RpHoldKind.Cradle ? PropScene.ShakeSecond : 0;
    }

    /// <summary>A flame to be round; or (an empty hand) what's held in the other that this one's on too.</summary>
    private RpOn? RpHelped(nint who, int side, bool empty) {
        if(props.Scene is not { } scene || others.PhoneIn(who, side)) return null;   // (the phone's in that hand)
        // (what somebody holds out to them)
        if(empty && scene.TakingOf(who, RpHand(side)) is { } takes && props.Find(takes.Item, out var out_)) return RpTakes(out_, takes);
        if(scene.AssistOf(who, RpHand(side)) is { } flame) return new RpOn(flame.At, flame.Up, RpShieldHow, "flame", 1, flame.Toward, false);
        // (a bottle's cap: where that's drawn)
        if(scene.CapOf(who, RpHand(side)) is { } cap && props.Find(cap.Item, out var bottle))
            return new RpOn(bottle.Shown ? bottle.DrawnAt + Vector3.Transform(((cap.Local ?? new Vector3(bottle.P.Rig.Cap) + new Vector3(0, 0, .014f + bottle.P.CapUp)) - bottle.P.Rig.Anchor) * bottle.P.Size, bottle.DrawnTurn) : cap.At, cap.Axis, RpOnHow(cap.How), cap.How ?? "cap", cap.Size, cap.Toward, false, cap.Open);
        if(!empty || props.Held(who, 1 - side) is not { P: { Second: true } p } both) return null;
        // (where the one that has it really has it, on its way or as far as that goes: this one's never beside it)
        var by = both.Shown && both.WasFor is { } told ? Quaternion.Normalize(both.DrawnTurn * Quaternion.Inverse(told.Turn)) : Quaternion.Identity;
        var at = p.World(new Vector3(0, 0, PropScene.ShakeSecond));
        if(both.Shown && both.WasFor is { } was) at = both.DrawnAt + p.Grip.At - was.At + Vector3.Transform(at - p.Grip.At, by);
        return new RpOn(at, Vector3.Transform(p.Grip.Axis(Vector3.UnitZ), by), RpSecondHow, p.Type + "+", p.Size, p.OtherWay is { } way ? Vector3.Transform(way, by) : null, true);
    }

    /// <summary>Where the hand goes for a prop as the scene has it now. <paramref name="on"/>: on that, instead.</summary>
    private unsafe void RpAim(nint who, int side, RpArm arm, RpItem? held, RpOn? on) {
        var second = on != null;
        if(arm.Length < .01f || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return;
        var scale = MathF.Max(rootScale.Y, .05f);
        var frame = Quaternion.Normalize(rootTurn * arm.Heading);
        var back = Quaternion.Inverse(frame);
        var outward = side == 0 ? 1f : -1f;
        var item = held!;                                  // (only looked at when it's not on something else)
        var p = second ? null! : item.P;
        var shoulder = rootAt + Vector3.Transform(arm.Shoulder * rootScale, rootTurn);
        Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), outward);
        Vector3 World(Vector3 way) => Vector3.Transform(PlacedHands.OwnSide(way, outward), frame);
        (arm.ShoulderWorld, arm.FrameWorld) = (shoulder, frame);
        if(!second && arm.Form != null && p.Wind > 0 && p.Arm is { } throws) { if(arm.Gym) arm.Gym = false; arm.Throwing = p.Swung > 0; things.ThrowHand(arm, item, throws, p.Wind, scale, outward); return; }
        (arm.ThrowsFrom, arm.Throwing) = (null, false);
        if(!second && arm.Form != null && RpCrooked(p)) { things.CrookHand(arm, item, scale, outward); return; }
        if(!second && arm.Form != null && p.Arm is { } gymArm) { things.GymHand(arm, item, gymArm, scale, outward); return; }
        if(!second && p.Rig.Kind == "book" && p.ToBe is { } lies && arm is { Gym: true, Hold: not null, Over.Known: true }) { things.Book(arm, item, lies, scale, outward); return; }
        if(arm.Gym) { arm.Gym = false; if(!second) arm.Type = string.Empty; }
        var carrying = held != null && arm.Form != null && RpCarries(held.P) && propFaces.Mouths.LipsOf(who) != null;
        if(carrying) {
            RpCarryOn(who, arm, held!, scale, outward);
            if(!second && !p.Placing) { RpCarriedHand(arm, item, scale, outward); return; }
        }
        arm.Carried = null;
        if(!second) RpAimOffset(arm, item, frame, scale);
        var past = on == null ? arm.Off : Vector3.Zero;
        // (brought somewhere: the hand as it's to be there, and the arm goes over to that by its joints)
        var brought = !second && p.ToBe != null && RpFrom(arm, p, carrying, outward, scale);
        var to = second ? default : brought ? p.ToBe!.Value : p.Grip;
        arm.GripWorld = (on?.At ?? to.At) + past;
        var grip = Own(arm.GripWorld - shoulder);
        // (how a hand is there by itself - eased: from one part of the tables to another it can turn a good way)
        var (fingers, palm) = arm.Placed.Arm.Natural(HandPlace.Shoulder + grip * (HandPlace.Arm / (arm.Length * scale)));
        var type = on?.Type ?? RpArmType(p);
        var size = on?.Size ?? p.Size;
        var moved = arm.Weight > .2f && arm.Hold != null && (arm.Type != type || !second && p.Brought && p.Busy && !arm.WasBusy);   // (or a pack out of a pocket, by a hand that's still up from something)
        if(moved && !second && p.Rig.Kind == "purse" && item.Shown) item.Way.Start();
        var k = arm.Type != type || arm.NaturalPalm == Vector3.Zero ? 1 : 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 9);
        // (brought somewhere: which way round it is there was looked for from how a hand was then. Gone on easing, that took the hand round with it, half folded)
        if(brought && arm.Brought && k < 1) k = 0;
        arm.NaturalFingers = SafeNormal(Vector3.Lerp(arm.NaturalFingers, fingers, k), fingers);
        arm.NaturalPalm = SafeNormal(Vector3.Lerp(arm.NaturalPalm, palm, k), palm);
        if(!second) item.Idle = Math.Clamp(item.Idle + Math.Clamp(lastDt, 0, .1f) * (p.Busy ? -4 : 4), 0, 1);
        if(!second && !carrying && !brought && item.Idle > 0) {
            var idle = SmoothStep(item.Idle);
            // (a cigarette just held: out of the back of the hand as that hangs there)
            if(p.Rig.Kind == "smoke" && p.Pose is 0 or 3) p.Grip = p.Grip with { Turn = Quaternion.Slerp(p.Grip.Turn, RpSmokeRest(World(-arm.NaturalPalm)), idle) };
            // (turned as you've set it, while it's only held)
            var edit = RpEditOf(item);
            if(edit.Turn.X != 0 || edit.Turn.Y != 0 || edit.Turn.Z != 0)
                p.Grip = p.Grip with { Turn = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(frame * edit.Turn * back), idle) * p.Grip.Turn) };
            to = p.Grip;
        }
        var again = arm.Type != type || arm.Hold == null || arm.HoldFor != (size, scale, arm.Form) || MathF.Abs(arm.HoldPalm - arm.HandLength) > .01f * arm.HandLength;
        if(arm.Form == null) return;
        if(again) { arm.Hold = grips.For(on?.How ?? RpOutHow(p), arm.Form, arm.HandLength * scale, size, second ? on!.Value.Spot : p.Rig.Anchor.Z); arm.HoldFor = (size, scale, arm.Form); arm.HoldPalm = arm.HandLength; }
        var hold = arm.Hold!;
        arm.Type = type;
        arm.Second = second;
        var axis = SafeNormal(Own(on?.Axis ?? to.Axis(hold.How.Barred ? Vector3.UnitX : Vector3.UnitZ)), Vector3.UnitY);
        var knuckles = arm.HandLength * scale;
        var toTable = HandPlace.Arm / (arm.Length * scale);
        if(!second && hold.How.Barred) TurnBar();
        // (looked for only while it's on the move, sixty times a second at most)
        // (one that's to face a way: the hand on the side of it that a hand is there)
        var sideWay = RpSideWay(hold, arm.NaturalFingers, arm.NaturalPalm);
        // (what's carried: the way round it's carried, gone along with it as it's tipped. Against how a hand is there by itself it
        // flipped over as the one passed the other)
        if(carrying && !second) sideWay = Vector3.Transform(arm.Carry!.Side, FromTo(arm.Carry.Up, axis));
        if(hold.How.Faces) sideWay = Facing();
        if(on?.Toward is { } toward) sideWay = Own(toward);
        RollHand();
        var (wrist, f, n) = hold.Hand(grip, axis, sideWay, knuckles);
        var first = brought && !arm.Brought;
        if(!second) { if(brought && !arm.Brought) arm.Over.Sets(HandPlace.Shoulder + wrist * toTable, f, n); arm.Brought = brought; }
        if(!second) TurnProp();
        if(brought) BringHand();
        else arm.Turns = 0;
        if(!second && p.Pack == null) p.Grip = to;
        if(!second) arm.HeldTurn = to.Turn;
        if(!second && !brought) arm.Over.Known = p.Pack == null && !p.Busy;
        arm.WristOwn = PlacedHands.OwnSide(wrist, outward) / (arm.Length * scale);
        arm.Fingers = PlacedHands.OwnSide(f, outward);
        arm.Palm = PlacedHands.OwnSide(n, outward);
        arm.ShapeNow = RpShapeNow(arm, hold, second ? 0 : p.Action, on?.Open ?? MathF.Max(p.HoldOpen, arm.Turns));
        (arm.WristWorld, arm.FingersWorld, arm.PalmWorld) = (shoulder + World(wrist), World(f), World(n));

        void TurnBar() {
            // (a bar: the hand either way round on it. Chosen as it's picked up, and as it's brought somewhere; kept in between)
            if(again || brought && !arm.Brought || p.Rig.Kind == "purse" && arm.Weight < .15f) {
                float One(Vector3 along) { var by = p.HandWay is { } there ? Own(there) : Vector3.Zero;
                    if(brought && by != Vector3.Zero) return RpBringing.Hard(hold, grip, along, RpAcross(along, by, Vector3.UnitY), knuckles, toTable);
                    if(!brought) arm.Over.Nowhere();
                    arm.Over.Round(hold, grip, along, RpSideWay(hold, arm.NaturalFingers, arm.NaturalPalm), knuckles, toTable, out var least, true); return least; }
                // (brought somewhere: the way round it's held already, unless that's a good deal harder - else it was let spin round in the fist)
                var (one, other) = (One(axis), One(-axis));
                if(brought) { if(arm.BarIs < 0) one += 45; else other += 45; }
                arm.BarWay = other < one ? -axis : axis;
            }
            // (brought back: the way round it was held before)
            if(!brought && arm.Brought && arm.HeldBar != Vector3.Zero) arm.BarWay = arm.HeldBar;
            if(Vector3.Dot(axis, arm.BarWay) < 0) axis = -axis;
            arm.BarWay = axis;
            if(!brought) (arm.HeldBar, arm.BarIs) = (axis, Vector3.Dot(axis, Own(to.Axis(Vector3.UnitX))) < 0 ? -1 : 1);
        }

        Vector3 Facing() {
            var across = Own(to.Axis(Vector3.UnitX));
            if(again) arm.FaceSide = RpBringing.Hard(hold, grip, axis, -across, knuckles, toTable) < RpBringing.Hard(hold, grip, axis, across, knuckles, toTable) ? -1 : 1;
            if(brought) arm.FaceSide = p.HandWay is { } facing ? Vector3.Dot(across, Own(facing)) < 0 ? -1 : 1 : arm.Brought ? arm.FaceSide : RpBringing.Hard(hold, grip, axis, -across, knuckles, toTable) - RpBringing.Hard(hold, grip, axis, across, knuckles, toTable) < (arm.HeldFace > 0 ? -45 : arm.HeldFace < 0 ? 45 : 0) ? -1 : 1;   // (the side it's on already, unless that's a good deal harder)
            else if(arm.Brought) arm.FaceSide = arm.HeldFace;
            else arm.HeldFace = arm.FaceSide;
            if(hold.How.Points) arm.FaceSide = Vector3.Dot(hold.Hand(grip, axis, across, knuckles).Fingers, Own(-to.Axis(Vector3.UnitY))) < 0 == p.Above ? 1 : -1;   // (had from over it, off something flat: the other way round)
            // (what's on it up, by the thumb's side of the hand)
            if(hold.How.Open) { var (_, ahead, out_) = hold.Hand(grip, axis, across, knuckles); arm.FaceSide = Vector3.Dot(Vector3.Cross(out_, ahead), Own(-to.Axis(Vector3.UnitY))) < 0 ? -1 : 1; }
            return across * arm.FaceSide;
        }

        void RollHand() {
            // (chosen as it's picked up, or moved by its handle; again only on the way to what's done with it. Never by itself: a hand
            // that went on looking turned with every step)
            var away = second || brought ? 1 : p.Away;
            var from = arm.HoldRoll;
            if(carrying && !second) {
                from = 0;                                      // (that's where it's carried)
                // (from the way it's carried, step by step to what's easier: never all the way round to look)
                if(arm.WasAway <= 0) { arm.Roll = arm.RollShown = from; arm.RollBy = 0; (arm.RollGrip, arm.RollAxis) = (grip, axis); }
            }
            var going = !second && p.Busy && (away > arm.WasAway + 1e-5f && away < .98f || p.Placing && p.Reaching && arm.Weight < .85f) && !brought;   // (or on its way to one that's in something)
            var set = !second && !p.Busy && RpEditOf(item) != arm.RollEdit;
            // (done: the way round it had for that's not how it's held. Broken off half way: over to that, not there at once)
            if(!second && arm.WasBusy && !p.Busy) {
                arm.Roll = arm.RollShown = arm.HoldRoll;
                arm.RollBy = 0;
            }
            if(!second) arm.WasBusy = p.Busy;
            // (told which way the hand's to be there: that)
            if(!second && p.HandWay is { } handWay) {
                Vector3 a = RpAcross(axis, sideWay, Vector3.UnitY), b = RpAcross(axis, Own(handWay), Vector3.UnitY);
                if(arm.WasAway <= 0) arm.RollBy = 0;
                arm.Roll = arm.RollShown = MathF.Atan2(Vector3.Dot(axis, Vector3.Cross(a, b)), Vector3.Dot(a, b));
                going = false;
            }
            if(hold.How.Faces || on?.Toward != null) arm.Roll = arm.RollShown = arm.HoldRoll = 0;
            else if(k == 1 && !(carrying && !second)) { arm.RollBy = 0; arm.Roll = arm.RollShown = arm.HoldRoll = RpRollFor(arm.Placed.Arm, hold, grip, axis, sideWay, knuckles, toTable, 0, true); (arm.RollGrip, arm.RollAxis) = (grip, axis); }
            else if(brought) {
                // (looked for once, all the way round: the one that's nearest to how the arm is)
                if(!arm.Brought) { arm.Roll = arm.Over.Round(hold, grip, axis, sideWay, knuckles, toTable); arm.RollBy = 0; }
                arm.RollShown = arm.Roll;
            }
            else if(placedHands.tick60 && (second || going || set) && (set || Vector3.DistanceSquared(grip, arm.RollGrip) > 1e-6f || Vector3.Dot(axis, arm.RollAxis) < .99995f)) {
                if(going && arm.WasAway <= 0 && !carrying) { arm.Roll = arm.RollShown = arm.HoldRoll; arm.RollBy = 0; }
                arm.Roll = RpRollFor(arm.Placed.Arm, hold, grip, axis, sideWay, knuckles, toTable, arm.Roll, ++arm.RollFrame % 8 == 0 && !(carrying && !second));
                (arm.RollGrip, arm.RollAxis) = (grip, axis);
            }
            arm.RollShown = SwingBetween(arm.RollShown, arm.Roll, 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 10));
            if(!second) { if(!p.Busy) arm.HoldRoll = arm.RollShown; (arm.WasAway, arm.RollEdit) = (away, RpEditOf(item)); }
            // (how far round from there it goes: followed on, past half way round too - not the other way all at once)
            arm.RollBy += SwingWrap(arm.RollShown - from - arm.RollBy);
            sideWay = Vector3.Transform(sideWay, Quaternion.CreateFromAxisAngle(axis, second ? arm.RollShown : from + arm.RollBy * away));
            // (a cigarette at the lips: the fingers up over the face, leaning in - never the hand on its head)
            if(!second && !carrying && p.Rig.Kind == "smoke" && item.Idle < 1)
                sideWay = SafeNormal(Vector3.Lerp(RpAcross(axis, sideWay, Vector3.UnitY), RpAcross(axis, new Vector3(-PropScene.DragLean(p.Pose), 1, 0), Vector3.UnitY), 1 - SmoothStep(item.Idle)), sideWay);
        }

        void TurnProp() {
            // (poured from: it turns with the hand)
            if(carrying && props.Scene?.Doing(p.Id) is { Action: Use.Pour }) to = to with { Turn = arm.Carry!.With(World(axis), World(sideWay)) };
            if(hold.How.Flat) {
                // (its front's -Y: under the thumb)
                var up = to.Axis(Vector3.UnitZ);
                var back_ = SafeNormal(World(f * RpPress.X + n * RpPress.Y) - up * Vector3.Dot(World(f * RpPress.X + n * RpPress.Y), up), Vector3.UnitX);
                to = to with { Turn = Basis(Vector3.Cross(back_, up), back_, up) };
            }
            if(hold.How.Kind == RpHoldKind.Strike) {
                // (its long way along the fingers, the hinge ahead of them)
                var up = to.Axis(Vector3.UnitZ);
                var ahead = World(f);
                ahead = SafeNormal(ahead - up * Vector3.Dot(ahead, up), Vector3.UnitX);
                to = to with { Turn = Basis(ahead, Vector3.Cross(up, ahead), up) };
            }
            if(hold.How.Kind == RpHoldKind.Box) {
                // (its narrow sides between the thumb and the fingers, its front out of the palm)
                var up = to.Axis(Vector3.UnitZ);
                var across = World(RpAcross(axis, sideWay, Vector3.UnitX));
                if(Vector3.Dot(Vector3.Cross(up, across), World(n)) > 0) across = -across;
                to = to with { Turn = Basis(across, Vector3.Cross(up, across), up) };
            }
        }

        void BringHand() {
            // (as it is in the hand: from how it's carried to how it's there)
            var there = RpFrame(World(f), World(n));
            var inHand = new SlappyProps.Pose(Vector3.Transform(World(grip - wrist), Quaternion.Inverse(there)), Quaternion.Normalize(Quaternion.Inverse(there) * to.Turn));
            // (it's the same both ways round, and held the other way from how it's to be had there: turned round itself instead)
            arm.Over.Follows = props.Scene?.FedTo(p.Id) is > 0;
            if(first && !arm.Over.Follows && (hold.How.Faces || hold.How.Barred) && !hold.How.Points && arm.Over.Turned(inHand) > 1.75f) p.Round = !p.Round;
            var (w, h, own) = arm.Over.There(HandPlace.Shoulder + wrist * toTable, f, n, p.Away, lastDt, outward, inHand);
            (wrist, f, n) = ((w - HandPlace.Shoulder) / toTable, h.Fingers, h.Palm);
            // (one had by its end that's to be had by its other one: let turn round in the hand on the way, its middle past the fingers - not out in the air and back)
            if(hold.How.Faces && hold.How.OverX > .03f && !hold.How.Points && arm.Over.Turned(inHand) > 1.75f) {
                var slid = 1 - MathF.Abs(MathF.Cos(MathF.PI * p.Away));
                own = own with { At = own.At - Vector3.Transform(World(RpAcross(axis, sideWay, Vector3.UnitX)) * (hold.How.OverX * size * .62f * slid), Quaternion.Inverse(there)) };
                arm.Turns = MathF.Sin(MathF.PI * Math.Clamp(p.Away, 0, 1));
            }
            arm.GripWorld = shoulder + World(wrist) + Vector3.Transform(own.At, RpFrame(World(f), World(n)));
            to = new SlappyProps.Pose(arm.GripWorld, Quaternion.Normalize(RpFrame(World(f), World(n)) * own.Turn));
            // (out of its six, from its neck over to round its body: the hand goes about it, it stands as it stood)
            if(p.Rig.Kind == "drink" && p.Pack == null && props.Scene?.Doing(p.Id) is { Action: Use.TakeFrom }) to = to with { Turn = Quaternion.Normalize(FromTo(to.Axis(Vector3.UnitZ), p.ToBe!.Value.Axis(Vector3.UnitZ)) * to.Turn) };
            arm.Carried = new PlacedPose(Vector3.Transform(PlacedHands.OwnSide(arm.Over.Elbow, outward), arm.Heading), arm.Over.Collar, Vector3.Zero);
            arm.Placed.Arm.Reset();
            arm.Placed.Solved = false;
        }
    }

    // (the last ones out by a little - a wrist that doesn't go so far, an arm too short: made up for while it's at something)
    private void RpAimOffset(RpArm arm, RpItem item, Quaternion frame, float scale) {
        var p = item.P;
        var out_ = p.Busy && !p.Mouth && item.Shown && item.Way.Over >= 1 && arm.Weight >= 1 ? Vector3.Transform(arm.Miss, frame) : Vector3.Zero;
        var ease = 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * (p.Busy ? 5 : 8));
        arm.Off = p.Busy ? arm.Off + out_ * ease : arm.Off * (1 - ease);
        var most = .07f * scale;
        if(!float.IsFinite(arm.Off.LengthSquared())) arm.Off = Vector3.Zero;
        else if(arm.Off.Length() > most) arm.Off = Vector3.Normalize(arm.Off) * most;
    }

    /// <summary>Where a hand that's to bring something somewhere sets off from. False: nobody knows (it's only just been taken).</summary>
    internal bool RpFrom(RpArm arm, Prop p, bool carrying, float outward, float scale) {
        if(arm.Form == null) return false;
        Vector3 Own(Vector3 v) => PlacedHands.OwnSide(v, outward);
        if(carrying) {
            var c = arm.Carry!;
            var frame = arm.FrameWorld;
            Vector3 World(Vector3 way) => Vector3.Transform(Own(way), frame);
            var back = Quaternion.Inverse(RpFrame(World(c.Fingers), World(c.Palm)));
            var toTable = HandPlace.Arm / (arm.Length * scale);
            arm.Over.From(c.Motion.Now, c.Wrist, c.Fingers, c.Palm, new SlappyProps.Pose(Vector3.Transform(World(c.Spot - c.Wrist) / toTable, back), Quaternion.Normalize(back * (frame * c.Prop(outward, toTable).Turn))));
            return true;
        }
        if(arm.Brought) return true;
        if(p.Away >= 1 && p.Pack != null) { arm.Over.Known = false; arm.Over.Nowhere(); return true; }   // (in there already: the hand comes to it)
        if(!arm.Over.Known) return false;
        var hand = Quaternion.Inverse(RpFrame(arm.FingersWorld, arm.PalmWorld));
        arm.Over.From(arm.Placed.Arm.Now, HandPlace.Shoulder + Own(arm.WristOwn) * HandPlace.Arm, Own(arm.Fingers), Own(arm.Palm),
            new SlappyProps.Pose(Vector3.Transform(arm.GripWorld - arm.WristWorld, hand), Quaternion.Normalize(hand * arm.HeldTurn)), true);
        return true;
    }

    /// <summary>How near something they hold is to their lips, 0 to 1: the head stays with it then.</summary>
    internal float RpAtLips(nint who) {
        var near = 0f;
        foreach(var item in props.All) if(item.P.Owner == who && item.P.Side != null && !item.P.Placed) near = MathF.Max(near, item.P.Near);
        return Math.Clamp(near, 0, 1);
    }

    /// <summary>What's carried a moment on, and the prop as its hand has it then (unless the scene moves it, or it's in the lips).</summary>
    private void RpCarryOn(nint who, RpArm arm, RpItem item, float scale, float outward) {
        var p = item.P;
        var toTable = HandPlace.Arm / (arm.Length * scale);
        var theirs = item.From.Length > 0;
        arm.Carry ??= new RpCarry(grips);
        arm.Carry.Shakes = tipsiness.Shakes(who, p.Side == Hand.Left);
        // (had up for a sip: from where it stood, as long as that's anywhere near an arm's length)
        var stand = p.GoesBack && PropScene.Resting(p.Rig, p.Size, p.PutAt, p.PutYaw) is var rests && Vector3.Distance(rests.At, arm.ShoulderWorld) < 1.35f * arm.Length * scale ? rests : (SlappyProps.Pose?)null;
        var lips = propFaces.Mouths.LipsOf(who)!.Value.Lips;                // (nothing's carried before they're known)
        // (back in sight: on to where it'd be by now)
        for(; arm.Missed > 0; arm.Missed -= .1f) arm.Carry.Step(.1f, p, RpEditOf(item), arm.Form!, arm.HandLength * scale, (uint)(theirs ? item.Theirs : (int)p.Id), 0,
            new RpBodyNow(arm.ShoulderWorld, arm.FrameWorld, outward, toTable, propFaces.Mouths.LipsFor(who, p, lips), PlacedHands.OwnSide(arm.AnimHand, outward) * HandPlace.Arm, RpClock, stand));
        arm.Missed = 0;
        arm.Carry.Step(lastDt, p, RpEditOf(item), arm.Form!, arm.HandLength * scale, (uint)(theirs ? item.Theirs : (int)p.Id), theirs ? item.Life : config.RpLife,
            new RpBodyNow(arm.ShoulderWorld, arm.FrameWorld, outward, toTable, propFaces.Mouths.LipsFor(who, p, lips), PlacedHands.OwnSide(arm.AnimHand, outward) * HandPlace.Arm, RpClock, stand));
        var held = arm.Carry.Prop(outward, toTable);
        p.Held = held;
        // (how it really is, as it's drawn: a drink goes by that)
        p.Near = arm.Carry.Travel;
        p.Tipped = MathF.Acos(Math.Clamp(Vector3.Transform(Vector3.UnitZ, Quaternion.Normalize(arm.FrameWorld * held.Turn)).Y, -1, 1));
        p.Leant = propFaces.Heads.Leant(props.Scene?.FedTo(p.Id) is > 0 and var fed ? (nint)fed : who);
        if(!p.Mouth && !p.Placing && p.Pack == null) p.Grip = new SlappyProps.Pose(arm.ShoulderWorld + Vector3.Transform(held.At, arm.FrameWorld), Quaternion.Normalize(arm.FrameWorld * held.Turn));
    }

    // (the same for everyone: what a hand does by itself goes by it)
    internal static double RpClock => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds % 8640000;

    /// <summary>The hand of what's carried.</summary>
    private void RpCarriedHand(RpArm arm, RpItem item, float scale, float outward) {
        var (p, carry) = (item.P, arm.Carry!);
        var frame = arm.FrameWorld;
        Vector3 World(Vector3 way) => Vector3.Transform(PlacedHands.OwnSide(way, outward), frame);
        var type = RpKeptType(p);
        arm.Brought = false;
        arm.HeldTurn = p.Grip.Turn;
        // (at the lips: what the drawn hand's off by made up for)
        var dt = Math.Clamp(lastDt, 0, .1f);
        if(carry.Travel > .9f && !p.Mouth && p.Pack == null && item.Shown && item.Way.Over >= 1 && arm.Weight >= 1) arm.Off += Vector3.Transform(arm.Miss, frame) * (1 - MathF.Exp(-dt * 7));
        else arm.Off *= MathF.Exp(-dt * 6);
        if(!float.IsFinite(arm.Off.LengthSquared())) arm.Off = Vector3.Zero;
        else if(arm.Off.Length() > .05f * scale) arm.Off = Vector3.Normalize(arm.Off) * (.05f * scale);
        var toWorld = arm.Length * scale / HandPlace.Arm;
        var wrist = World(carry.Wrist - HandPlace.Shoulder) * toWorld + arm.Off;
        arm.GripWorld = arm.ShoulderWorld + World(carry.Spot - HandPlace.Shoulder) * toWorld + arm.Off;
        (arm.WristWorld, arm.FingersWorld, arm.PalmWorld) = (arm.ShoulderWorld + wrist, World(carry.Fingers), World(carry.Palm));
        arm.WristOwn = Vector3.Transform(wrist, Quaternion.Inverse(frame)) / (arm.Length * scale);
        (arm.Fingers, arm.Palm) = (PlacedHands.OwnSide(carry.Fingers, outward), PlacedHands.OwnSide(carry.Palm, outward));
        (arm.Type, arm.Second, arm.Hold) = (type, false, carry.HeldBy);
        (arm.HoldFor, arm.HoldPalm) = ((p.Size, scale, arm.Form), arm.HandLength);
        arm.ShapeNow = carry.Shape();
        // (the elbow as it's worked out; whatever comes after starts from there)
        arm.Carried = new PlacedPose(Vector3.Transform(PlacedHands.OwnSide(carry.Elbow, outward), arm.Heading), carry.Collar, Vector3.Zero);
        arm.Placed.Arm.Reset();
        arm.Placed.Solved = false;
        arm.NaturalPalm = Vector3.Zero;
        arm.WasAway = 0;
        item.Idle = 1;
    }

    /// <summary>The elbow's way as it's shown: a little behind (no step of the solver's shows), never faster than an elbow goes.
    /// Kept as the chest has it: a body that turns takes it along.</summary>
    private PlacedPose RpElbowEased(RpArm arm, PlacedPose to) {
        var way = Vector3.Transform(to.Elbow, Quaternion.Inverse(arm.Heading));
        if(renderFrame - arm.ElbowFrame <= 5 && arm.ElbowShown != Vector3.Zero) {
            var dt = Math.Clamp(lastDt, .0005f, .1f);
            var off = MathF.Acos(Math.Clamp(Vector3.Dot(arm.ElbowShown, way), -1, 1));
            var share = arm.Throwing ? 1 : MathF.Min(1 - MathF.Exp(-dt * 24), 7 * dt / MathF.Max(off, 1e-6f));
            if(off > 1e-4f) way = TurnToward(arm.ElbowShown, way, share, Vector3.UnitZ);
        }
        (arm.ElbowShown, arm.ElbowFrame) = (way, renderFrame);
        return to with { Elbow = Vector3.Transform(way, arm.Heading) };
    }

    /// <summary>The fingers as they are now: a lighter's thumb where it's got to, one hold on its way to another.</summary>
    internal static float[]? RpShapeNow(RpArm arm, RpGripped hold, float struck, float open = 0) {
        if(hold.Shape is not { } shape) return null;
        var after = hold.After is { } other && struck > .001f ? other : null;
        if(after == null && open <= .001f) return shape;
        var now = arm.ShapeMade;
        if(after != null) EvenFingers(shape, after, struck, now); else shape.AsSpan(0, 84).CopyTo(now);
        // (on its way to it, or letting go: opened as far as it's to)
        if(open > .001f) EvenFingers(now, RpOpened, .80f * open, now, .55f * open);
        return now;
    }

    /// <summary>A cigarette's turn with its lit end that way.</summary>
    internal static Quaternion RpSmokeRest(Vector3 way) => FromTo(Vector3.UnitZ, way);

    /// <summary>The hand on a surface, or coming off it as they turn away.</summary>
    private void RpLean(nint who, int side, RpArm arm, LeanHand lean) {
        if(arm.Form is not { } form || surfaces.Arm(who, side, arm.View) is not { } b) return;
        (arm.ShoulderWorld, arm.FrameWorld, arm.Carried) = (b.Shoulder, b.Frame, null);
        if(!lean.Going) lean.ForgetLift();
        if(lean.Going && lean.Shown && arm.Hold != null && arm.Type.StartsWith("lean", StringComparison.Ordinal)) {
            var size = arm.Length * b.Scale;
            arm.WristOwn = lean.Lifted(arm.WristOwn, b.Frame, arm.Weight, arm.Length);
            arm.ShapeNow = RpShapeNow(arm, arm.Hold, 0);
            (arm.WristWorld, arm.FingersWorld, arm.PalmWorld) = (b.Shoulder + Vector3.Transform(arm.WristOwn, b.Frame) * size, Vector3.Transform(arm.Fingers, b.Frame), Vector3.Transform(arm.Palm, b.Frame));
            return;
        }

        Vector3? off = arm.HandFrame >= renderFrame - 2 && arm.DrawnOff.Length() is > .0005f and < .06f
            ? Vector3.Transform(arm.DrawnOff, RpFrame(arm.Fingers, arm.Palm)) : null;
        var (hold, spot, wrist, f, n, anew) = surfaces.Aim(who, side, lean, form, arm.Length, arm.HandLength, b, off);
        var type = lean.Thick > 0 ? "lean round" : "lean";
        // (put somewhere anew while it still comes off where it was: over there from here, too)
        if(arm.Type != type || anew && arm.Weight > .05f) {
            arm.Placed.Arm.Reset();
            arm.Placed.Solved = false;
            (arm.NaturalPalm, arm.WasAway, arm.Off) = (Vector3.Zero, 0, Vector3.Zero);
        }
        (arm.Type, arm.Second, arm.Hold, arm.HoldFor, arm.HoldPalm) = (type, true, hold, (1, b.Scale, form), arm.HandLength);
        Vector3 World(Vector3 way) => Vector3.Transform(PlacedHands.OwnSide(way, b.Outward), b.Frame);
        arm.WristOwn = PlacedHands.OwnSide(wrist, b.Outward) / (arm.Length * b.Scale);
        arm.Fingers = PlacedHands.OwnSide(f, b.Outward);
        arm.Palm = PlacedHands.OwnSide(n, b.Outward);
        arm.ShapeNow = RpShapeNow(arm, hold, 0);
        arm.GripWorld = spot;
        (arm.WristWorld, arm.FingersWorld, arm.PalmWorld) = (b.Shoulder + World(wrist), World(f), World(n));
    }

    /// <summary>The hand as a toy just had it: on from there.</summary>
    private unsafe void RpFromToy(nint who, int side, RpArm arm, float up) {
        var pose = Pose(who, out _);
        if(pose == null || arm.Length < .01f) return;
        var body = HandBody(who);
        if(!Read(pose, BoneIndex(body, pose, $"j_te_{SideName[side]}"), out var wrist, out _) || !handPoser.PalmNormal(body, pose, side, out var palm, out var fingers, out _)) return;
        var back = Quaternion.Inverse(arm.Heading);
        arm.Weight = up;
        (arm.Even ??= new EvenHand()).From(Vector3.Transform(wrist - arm.Shoulder, back) / arm.Length, RpFrame(Vector3.Transform(fingers, back), Vector3.Transform(palm, back)));
    }

    /// <summary>An arm that isn't posed after all: as it was before it was made ready for that. (Left as it is then, straight
    /// out to the side, it stood like that for as long as a grip took to work out.)</summary>
    private unsafe void RpArmBack(nint who, RpArm arm) {
        if(arm.Frame != renderFrame) return;
        var pose = Pose(who, out _);
        if(pose == null) return;
        var body = HandBody(who);
        foreach(var (index, start) in arm.Starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            *bone = start;
            others.RememberAfterPhone(body, who, index, start, start, false);
        }
    }

    /// <summary>The arm to the prop as the scene has it, the fingers round it - and the prop then where the hand really is.</summary>
    private unsafe bool RpPoseArm(nint who, int side, RpArm arm, RpItem? item) {
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(who);
        var s = SideName[side];
        int upper = BoneIndex(body, pose, $"j_ude_a_{s}"), fore = BoneIndex(body, pose, $"j_ude_b_{s}"), hand = BoneIndex(body, pose, $"j_te_{s}");
        var top = handPoser.ArmTop(body, pose, side, upper);
        var outward = side == 0 ? 1f : -1f;
        var touched = arm.Touched;
        var mine = SelfActor()?.Address == who;
        var scale = MathF.Max(rootScale.Y, .05f);
        // (a number gone wrong never gets to the bones)
        if(arm.Length < .01f || !float.IsFinite(arm.WristOwn.LengthSquared() + arm.Fingers.LengthSquared() + arm.Palm.LengthSquared() + arm.Shoulder.LengthSquared())) return false;
        var shoulder = arm.Shoulder;
        var reach = arm.WristOwn;
        if(reach.Length() > .985f) reach = Vector3.Normalize(reach) * .985f;
        var spot = shoulder + Vector3.Transform(reach, arm.Heading) * arm.Length;
        Vector3 fingersWay = Vector3.Transform(arm.Fingers, arm.Heading), palmWay = Vector3.Transform(arm.Palm, arm.Heading);
        // (what the arm's own way was in is what the next one starts from: the chest's frame)
        var goes = arm.Carried is { } carried ? carried : placedHands.PlaceHand(arm.Placed, shoulder, spot, fingersWay, palmWay, arm.Heading, arm.Length, outward, mine);
        // (on a hand that's palm up: the elbow in by the side - out where it usually is, no wrist turns that far)
        if(goes is { } flat && arm.Carried == null && arm.Hold?.How.Kind is RpHoldKind.Palm or RpHoldKind.Cup)
            goes = flat with { Elbow = Vector3.Transform(flat.Elbow, Quaternion.CreateFromAxisAngle(SafeNormal(spot - shoulder, Vector3.UnitZ), -outward * RpTucked)) };
        if(goes is { } worked) {
            var eased = RpElbowEased(arm, worked);
            // (one path taking over from the other: from the elbow as it is - the chest's way, a right arm's as if it was a left one, as
            // PlaceHand has it. As the model has it, every right arm twitched as something was done)
            if(arm.Carried != null) (arm.Placed.Elbow, arm.Placed.ElbowFrame) = (PlacedHands.OwnSide(Vector3.Transform(eased.Elbow, Quaternion.Inverse(arm.Heading)), outward), renderFrame);
            arm.CollarShown = arm.CollarShown is { } was && arm.CollarFrame >= renderFrame - 5 ? Quaternion.Normalize(Quaternion.Slerp(was, eased.Collar, 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 18))) : eased.Collar;
            arm.CollarFrame = renderFrame;
            goes = eased with { Collar = arm.CollarShown.Value };
        }
        if(top != upper && Read(pose, top, out var collar, out _)) {
            var swing = goes is { } lifts ? lifts.Collar : SignShoulder(reach.Y, reach.Z, outward, false);
            RotateSubtree(body, pose, top, collar, arm.Heading * swing * Quaternion.Inverse(arm.Heading), touched);
        }
        if(Read(pose, upper, out var lifted, out _)) shoulder = lifted;
        var pole = goes is { } bends ? bends.Elbow : Vector3.Transform(new Vector3(outward * .6f, -1, -.18f), arm.Heading);
        if(!arm.Type.StartsWith("lean", StringComparison.Ordinal)) pole = RpElbowOut(arm, shoulder, spot, pole);
        else if(item == null) pole = surfaces.Elbow(who, side, arm.Length, shoulder, spot, pole, outward);
        // (thrown: it goes as fast as the throw has it, not as an elbow's let go by itself)
        if(arm.Throwing) arm.Put.Reset();
        var swung = handPoser.PlaceArm(body, pose, side, spot, fingersWay, palmWay, pole, item != null ? RpEditOf(item).Swing : 0, arm.Put, touched);
        // (round it by its thickness, from the grip tables - a cigarette between the fingers, a box on the open hand: as curled)
        if((arm.ShapeNow ?? arm.Hold?.Shape) is { } shape) others.PoseSignFingers(body, pose, side, shape, touched);
        else if(arm.Hold is { } hold) handPoser.TableGrip(who, body, pose, side, touched, 2 * hold.How.Radius * arm.HoldFor.Size / scale, hold.How.Kind == RpHoldKind.Cup, lastDt, hold.How.Along);
        // (up and down as every other arm here goes: the shoulder first, the wrist and the fingers after it)
        var rise = arm.Rise ??= new EvenRise();
        if(arm.HandFrame < renderFrame - 5) rise.Forget();
        if(arm.Weight < 1 || rise.Off) {
            var dt = Math.Clamp(lastDt, .0005f, .1f);
            BlendArmRise(pose, Subtree(body, pose, top), fore, hand, arm.Starts, touched, arm.Weight, (index, turn) => index == upper ? rise.Step(0, turn, dt, arm.Rising < 0 ? arm.Weight : 1) : index == fore ? rise.Step(1, turn, dt, arm.Rising < 0 ? arm.Weight : 1) : index == hand ? rise.Step(2, turn, dt, arm.Rising < 0 ? arm.Weight : 1) : turn);
        } else rise.Forget();
        arm.Joints = ArmJointsOf(pose, upper, fore, hand, arm.Heading, swung);
        arm.GizmoAt = Read(pose, hand, out var at, out _) ? at : spot;
        if(handPoser.PalmNormal(body, pose, side, out var palmPosed, out var fingersPosed, out _) && Read(pose, hand, out var wristPosed, out _))
            (arm.HandAt, arm.HandTurn, arm.HandFrame) = (wristPosed, RpFrame(fingersPosed, palmPosed), renderFrame);
        if(config.CancelArmChanges && BodyFor(who).LocalDelta != null && CancelAfterUs(BodyFor(who), body, pose, upper, hand, out _, fingers: false, share: SmoothStep(arm.Weight)))
            foreach(var index in Subtree(body, pose, upper)) touched.Add(index);
        foreach(var (index, start) in arm.Starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) others.RememberAfterPhone(body, who, index, start, *bone, touched.Contains(index));
        }
        placedHands.NotePlaced(who, body, pose, top, touched, false);
        return true;
    }

    /// <summary>A frame from the fingers' way and the palm's.</summary>
    internal static Quaternion RpFrame(Vector3 fingers, Vector3 palm) {
        var y = SafeNormal(palm, Vector3.UnitY);
        var z = SafeNormal(fingers - y * Vector3.Dot(fingers, y), SafeNormal(Vector3.Cross(y, Vector3.UnitX), Vector3.UnitZ));
        return Basis(Vector3.Cross(y, z), y, z);
    }

    /// <summary>(After the frame's bones are all done, Customize+ and all) each hand holding one as it's drawn: how far from where
    /// it was posed, how big, how long its fingers - for the next frame.</summary>
    internal unsafe void RecordRpHands() {
        foreach(var (key, arm) in rpArms) {
            if(arm.HandFrame != renderFrame || !Presence.Has(key.Who)) continue;
            var pose = Pose(key.Who, out _);
            if(pose == null || pose->ModelInSync == 0) continue;
            var body = HandBody(key.Who);
            if(!handPoser.GripFrame(body, pose, key.Side, false, out var wrist, out var x, out var y, out var z, out var palm) || !handPoser.PalmNormal(body, pose, key.Side, out var facing, out var fingers, out _)) continue;
            RpDrawn(arm, wrist, RpFrame(fingers, facing), palm, name => {
                var index = BoneIndex(body, pose, $"{name}_{SideName[key.Side]}");
                if(index < 0 || !Read(pose, index, out var at, out _)) return null;
                var off = at - wrist;
                return new Vector3(Vector3.Dot(off, x), Vector3.Dot(off, y), Vector3.Dot(off, z)) / palm;
            }, RpFormOf(body, pose, key.Side));
        }
    }

    /// <summary>This hand's own form, from its skeleton at rest.</summary>
    internal unsafe RpHandForm? RpFormOf(Body body, PoseView pose, int side) {
        if(pose.None || pose.Skeleton == null) return null;
        var rig = Skeletons.Of(pose);
        if(rig.HandForms[side] is { } had) return had;
        // (which way out of the palm is, is learned from it posed)
        if(!handPoser.GripFrame(body, pose, side, false, out _, out _, out _, out _, out _) || !handPoser.GripFrame(body, pose, side, true, out var wrist, out var x, out var y, out var z, out var palm)) return null;
        var s = SideName[side];
        Vector3? At(string name) {
            var index = BoneIndex(body, pose, $"{name}_{s}");
            if(index < 0) return null;
            var off = RestTransform(pose, index).At - wrist;
            return new Vector3(Vector3.Dot(off, x), Vector3.Dot(off, y), Vector3.Dot(off, z)) / palm;
        }
        var form = RpFormFrom(At);
        if(form == null) return null;
        return rig.HandForms[side] = form;
    }

    /// <summary>The hand as it'll be drawn, from as it's posed.</summary>
    internal static (Vector3 Wrist, Quaternion Turn) RpHandDrawn(RpArm arm) =>
        (arm.HandAt + Vector3.Transform(arm.DrawnOff, arm.HandTurn), Quaternion.Normalize(arm.HandTurn * arm.DrawnBy));

    /// <summary>What's held, in a hand that's there: as it was to the hand it was worked out for.</summary>
    internal static (Vector3 At, Quaternion Turn) RpInHand(RpArm arm, Vector3 wrist, Quaternion hand, Quaternion prop) {
        var by = Quaternion.Normalize(hand * Quaternion.Inverse(RpFrame(arm.FingersWorld, arm.PalmWorld)));
        return (wrist + Vector3.Transform(arm.GripWorld - arm.WristWorld, by), Quaternion.Normalize(by * prop));
    }

    internal static void RpDrawn(RpArm arm, Vector3 wrist, Quaternion turn, float palm, Func<string, Vector3?> joint, RpHandForm? rest) {
        var back = Quaternion.Inverse(arm.HandTurn);
        var off = Vector3.Transform(wrist - arm.HandAt, back);
        var by = Quaternion.Normalize(back * turn);
        if(!float.IsFinite(off.LengthSquared() + by.LengthSquared() + palm) || off.Length() > .25f || palm is < .02f or > .3f) return;
        var first = arm.DrawnPalm <= 0;
        arm.DrawnOff = first ? off : Vector3.Lerp(arm.DrawnOff, off, .4f);
        arm.DrawnBy = first ? by : Quaternion.Normalize(Quaternion.Slerp(arm.DrawnBy, by, .4f));
        if(first || MathF.Abs(palm - arm.DrawnPalm) > .004f * palm) arm.DrawnPalm = palm;
        // (its fingers: worked out again only if they've changed)
        if(RpFormFrom(joint) is not { } form) return;
        if(rest != null) form.ThumbWay = rest.ThumbWay;
        if(arm.DrawnForm is not { } had || !had.Like(form)) arm.DrawnForm = form;
    }

    /// <summary>One that's in a hand, as that's ended up. False: its arm isn't worked out yet.</summary>
    internal unsafe bool RpAtHand(RpItem item) {
        var (p, who) = (item.P, (nint)item.P.Owner);
        if(p.Side is not { } heldIn || !rpArms.TryGetValue((who, RpSide(heldIn)), out var arm)) return true;
        var side = RpSide(heldIn);
        var pose = Pose(who, out _);
        if(pose == null || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(who);
        if(arm.Type != RpArmType(p) || arm.Hold == null) return false;   // (its arm not worked out yet)
        // (from the hand as it's been posed - never from the bones after: those are set over for Customize+'s turns on the
        // whole arm, and move with the elbow)
        Vector3 wrist;
        Quaternion hand;
        if(arm.HandFrame == renderFrame) (wrist, hand) = RpHandDrawn(arm);
        else if(Read(pose, BoneIndex(body, pose, $"j_te_{SideName[side]}"), out wrist, out _) && handPoser.PalmNormal(body, pose, side, out var palm, out var fingers, out _)) hand = RpFrame(fingers, palm);
        else return false;
        // (from the hand it was worked out for to the hand there is)
        if(!RpCrooked(p)) {
            (item.At, item.Turn) = RpInHand(arm, rootAt + Vector3.Transform(wrist * rootScale, rootTurn), Quaternion.Normalize(rootTurn * hand), p.Grip.Turn);
            RpMissed(who, arm, item, RpSide(heldIn) == 0 ? 1f : -1f);
        } else if(!things.Crook(who, side, arm.Joints, p, rootAt, rootTurn, rootScale, out item.At, out item.Turn)) return false;
        RpEvenProp(item, arm, rootAt + Vector3.Transform(wrist * rootScale, rootTurn), Quaternion.Normalize(rootTurn * hand), lastDt);
        RpRegrips(item, rootAt + Vector3.Transform(wrist * rootScale, rootTurn), Quaternion.Normalize(rootTurn * hand), lastDt);
        return true;
    }

    /// <summary>How far off it's come out, for the next frame: what's at the lips by its mouth end, anything else by where it's held.</summary>
    private void RpMissed(nint who, RpArm arm, RpItem item, float outward) {
        var p = item.P;
        var back = Quaternion.Inverse(arm.FrameWorld);
        var off = Vector3.Transform(p.Grip.At - item.At, back);
        if(arm.Carried != null && arm.Carry is { } carry && carry.Travel > .5f && propFaces.Mouths.LipsOf(who) is { } mouth && Root(who, out _, out _, out var rootScale)) {
            var toTable = HandPlace.Arm / (arm.Length * MathF.Max(rootScale.Y, .05f));
            Vector3 Place(Vector3 world) => HandPlace.Shoulder + PlacedHands.OwnSide(Vector3.Transform(world - arm.ShoulderWorld, back), outward) * toTable;
            Vector3 Way(Vector3 world) => PlacedHands.OwnSide(Vector3.Transform(world, back), outward);
            var lips = Place(propFaces.Mouths.LipsFor(who, p, mouth.Lips).At);
            off = PlacedHands.OwnSide(carry.MouthOf(carry.Spot, carry.Up, lips) - carry.MouthOf(Place(item.At), Way(Vector3.Transform(Vector3.UnitZ, item.Turn)), lips), outward) / toTable;
        }
        // (a hand still on its way isn't off)
        arm.Miss = float.IsFinite(off.LengthSquared()) && arm.Even is not ({ At.Off: true } or { Turn.Off: true }) ? off : Vector3.Zero;
    }
}
