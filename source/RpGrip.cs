using System;
using System.Numerics;
using Ape.Posing;
using SlappyProps;

namespace GrabbySlappy;

// How a hand holds each prop, for the hand that holds it - its own fingers' lengths, whatever the race or body. Here: what goes where on a thing,
// how thick it is, what looks easy. How the fingers bend for that: APE (HandShapes).
// Everything's in the hand's frame, in palm lengths (wrist to middle knuckle): x along the fingers, y out of the palm, z to
// the thumb's side. Round things (a glass, a microphone) and things cupped from under their flat end (a lipstick, a box): the
// grip tables, as the toys. Thin ones (a stem, a vape, a rose): the thumb's pad on one side, the index's and middle's on the
// other - each put there. A cigarette: in the gap there really is between the index and the middle.
internal enum RpHoldKind { Wrap, Cup, Pinch, Between, Palm, Dart, Strike, Shield, Box, Slab, Rings, Cradle, Clutch, Pistol, Fan, Top, Book, Tips, Ball, Tip }

/// <summary>A prop's hold: how thick it is where it's held (metres, half); FromEnd: how far the held spot is from its flat
/// end (a cup). Faces: it's to face as the scene has it (a camera, a mirror) - else the hand goes round it, any
/// way round being as good. Flat: it turns with the hand, its front under the thumb.
/// Not round: how it's turned in a left hand (degrees about its own up, from the hold's side), and how far its middle is off
/// where a round one's is (that side's way, then a quarter turn on; metres) - looked for on hands as they're drawn.</summary>
internal readonly record struct RpHow(RpHoldKind Kind, float Radius, bool Faces = false, bool Along = false, bool Second = false, bool Flat = false, int Pose = 0, float? Turned = null, float OverX = 0, float OverY = 0, bool Barred = false, float Cone = 0, bool Points = false, bool Upended = false, bool Front = false, bool Open = false, float Above = 0, float Low = 0, float Lean = 0);   // (Lean: across the palm, over from the way of the thumb to the way of the fingers by that much, radians. Front: by its near end, the rest of it out ahead of the palm. Open: between the thumb and the fingers by its two sides, its -Y - what's on it - up out of the hand)
  // (Upended: its top is by the little finger. Points: its front, -Y, is to be ahead of the fingers. Barred: held by a bar that goes across it, along its X. Cone: how much thinner it gets going up)

/// <summary>A hand at rest: each finger's knuckle (thumb, index, middle, ring, little) and how long its three parts are.</summary>
internal sealed class RpHandForm {
    public readonly Vector3[] Root = new Vector3[5];
    public readonly float[,] Part = new float[5, 3];
    public Vector3 ThumbWay = new(.6f, .2f, .75f);
    public bool Three;                                  // (the fingers' last joints are bones of their own)
    public bool Like(RpHandForm other) {
        if(Three != other.Three) return false;
        for(var f = 0; f < 5; f++) {
            if(Vector3.DistanceSquared(Root[f], other.Root[f]) > 1e-4f) return false;
            for(var p = 0; p < 3; p++) if(MathF.Abs(Part[f, p] - other.Part[f, p]) > .01f) return false;
        }
        return true;
    }
    /// <summary>A finger as APE measures it.</summary>
    public FingerMeasure this[int finger] => new(Root[finger], new(Part[finger, 0], Part[finger, 1], Part[finger, 2]), ThumbWay, Three);
    public FingerMeasure[] Measured() => [this[0], this[1], this[2], this[3], this[4]];
    public const float Skin = .085f;                    // (from a finger's middle to its skin)
}

/// <summary>A hold worked out: the fingers' shape (none: the grip tables'), where the held spot is, the prop's own up (+Z)
/// and which way round the hand is to that.</summary>
internal sealed record RpGripped(RpHow How, float[]? Shape, Vector3 At, Vector3 Axis, Vector3 Side) {
    public Vector3 Press { get; init; }                // (between two pads: from the thumb's to the finger's)
    public float[]? After { get; init; }               // (a lighter's: the thumb once it's struck)
    /// <summary>The hand for a held spot and the prop's up, turned round that as near this way as it goes.</summary>
    public (Vector3 Wrist, Vector3 Fingers, Vector3 Palm) Hand(Vector3 spot, Vector3 up, Vector3 side, float palm) {
        up = SafeNormal(up, Vector3.UnitY);
        side = SafeNormal(side - up * Vector3.Dot(side, up), SafeNormal(Vector3.Cross(up, Vector3.UnitX), Vector3.UnitZ));
        // (the hand's own frame is left-handed: z = palm x fingers)
        var third = Vector3.Cross(side, up);
        var thirdHand = Vector3.Cross(Axis, Side);
        Vector3 Out(Vector3 v) => up * Vector3.Dot(v, Axis) + side * Vector3.Dot(v, Side) + third * Vector3.Dot(v, thirdHand);
        return (spot - Out(At) * palm, Out(Vector3.UnitX), Out(Vector3.UnitY));
    }
}

internal static partial class GripWork {
    private static readonly RpHow RpShakeHow = new(RpHoldKind.Cradle, .0405f);                // (a shaker being shaken: a hand on either side)
    internal static readonly RpHow RpSecondHow = RpShakeHow with { Second = true };            // (a shaker's other side)

    private static readonly RpHow RpCapHow = new(RpHoldKind.Cup, .0165f, Second: true);        // (a bottle's cap, from above)

    /// <summary>The other hand on something held in the first: a can's ring, a box's lid, a straw, what's put on a drink.</summary>
    internal static RpHow RpOnHow(string? how) => how switch {
        "page" => new(RpHoldKind.Pinch, .0008f, Second: true), "wand" => new(RpHoldKind.Cup, .0146f, Second: true), "tab" => new(RpHoldKind.Pinch, .0012f, Second: true), "lid" => new(RpHoldKind.Pinch, .0040f, Second: true), "straw" => new(RpHoldKind.Pinch, .0030f, Second: true), "handle" => new(RpHoldKind.Wrap, .0165f, Second: true), "lens" => new(RpHoldKind.Wrap, .0440f, Second: true), "top" => new(RpHoldKind.Pinch, .0045f, Second: true), _ => RpCapHow,
    };

    internal static readonly RpHow RpShieldHow = new(RpHoldKind.Shield, 0, Second: true);         // (round a flame)

    /// <summary>A cigarette as it's posed.</summary>
    internal static RpHow RpHowOf(Prop p) {
        if(p.AsGripped != null) return RpCupHow(p);
        if(p.OtherWay != null) return RpShakeHow;
        if(p.Rig.Kind == "ball") return new(p.Pose == 2 && !p.Busy && p.Wind <= 0 ? RpHoldKind.Tip : RpHoldKind.Ball, p.Rig.Ball[0], true);
        // (shut, it\'s a stick)
        if(p.Rig.Kind == "book") return RpBookHow(p);
        if(p.Rig.Kind == "fan" && PropScene.FanShuts(p)) return new(RpHoldKind.Wrap, .0100f, true);
        if(RpNeckHow(p) is { } neck && p.ByTop) return neck;
        if(p.Grasp > 0) return RpTopHow(p);
        if(p.Offered) return new(RpHoldKind.Slab, .0150f, true, OverX: .072f);
        var how = RpHowOf(p.Type, p.Rig);
        // (a clutch over the shoulder: by its loop)
        if(p.Rig.Kind == "purse" && p.Pose >= PropScene.OverShoulder && !p.Busy && how.Kind == RpHoldKind.Clutch) return new(RpHoldKind.Wrap, .0056f, Barred: true);
        return p.Rig.Kind != "smoke" ? how : p.Pose is 2 or 4 ? how with { Kind = RpHoldKind.Dart, Pose = p.Pose } : how with { Pose = p.Pose };
    }

    /// <summary>A bottle that's long for the arm that has it - a Lalafell's, and the syrup's for anyone's: drunk from, it's held nearer its neck, by so much (the world's
    /// metres). Held as low as in the hand, no wrist that short of an arm had it over at the lips.</summary>
    internal static (RpHow How, float Up) RpNearNeck(Prop p, in RpHow how, float arm) {
        if(p.Rig.Kind != "drink" || p.Rig.Cap.Length == 0 || p.Rig.Inner.Length == 0 || p.ByStraw || how.Kind != RpHoldKind.Wrap || arm < .01f || p.Type != "rp_syrup" && p.Size * .46f < arm * 1.15f) return (how, 0);
        var along = (p.Rig.Rim[2] - p.Rig.Anchor.Z) * p.Size;
        var up = Math.Clamp(along - (p.Type == "rp_syrup" ? .28f : RpNeckReach) * arm, 0, MathF.Max(0, along - .05f));
        if(up < .004f) return (how, 0);
        return (how with { Radius = MathF.Max(.012f, how.Radius * RpRound(p, p.Rig.Anchor.Z + up / p.Size) / RpRound(p)) }, up);
    }
    private const float RpNeckReach = .36f;                // (of the arm: from the hand to the lips)

    /// <summary>A bottle that stands in a six: pinched by its neck from over it, the rest of it down ahead of the fingers. Null: not one of those.</summary>
    internal static RpHow? RpNeckHow(Prop p) => p.Rig.Kind == "drink" && p.Rig.Cap.Length > 0 && TopHold.Of(p.Type, p.Rig) is { } t ? new(RpHoldKind.Pinch, t.Radius, Front: true, Above: t.Above) : null;
    // (how it's carried from then on, whatever has it for the moment)
    internal static RpHow RpKeptHow(Prop p) => !p.ByTop ? RpHowOf(p) : p.Grasp > 0 ? RpTopHow(p) : RpHowOf(p.Type, p.Rig);
    internal static string RpKeptType(Prop p) => !p.ByTop ? RpHoldType(p) : p.Grasp > 0 ? $"{p.Type}.{p.Grasp}" : p.Type;
    /// <summary>How thick it is where it's held (half), as a hand can be closed round.</summary>
    internal static float RpRound(Prop p) => RpRound(p, p.Rig.Anchor.Z);
    internal static float RpRound(Prop p, float z) {
        var inner = p.Rig.Inner;
        var r = inner.Length == 0 ? .02f : inner[^1][1];
        for(var i = 1; i < inner.Length; i++) if(z <= inner[i][0]) { r = inner[i - 1][1] + (inner[i][1] - inner[i - 1][1]) * Math.Clamp((z - inner[i - 1][0]) / MathF.Max(inner[i][0] - inner[i - 1][0], 1e-6f), 0, 1); break; }
        return Math.Clamp((r + p.Rig.Shell) * p.Size, .006f, .048f);
    }

    internal static RpHow RpCupHow(Prop p) => new(RpHoldKind.Wrap, LeanRoundHow(RpRound(p)).Radius / p.Size);
    internal static string RpHoldType(Prop p) => p.Offered ? p.Type + ".show" : p.Rig.Kind == "purse" ? RpCrooked(p) ? p.Type + ".1" : p.Arm != null && p.Pose >= PropScene.OverShoulder ? $"{p.Type}.{p.Pose}" : p.Type : p.AsGripped != null ? p.Like + ".cup" : p.OtherWay != null ? p.Like + ".shake" : p.Rig.Kind == "drink" ? p.ByTop && RpNeckHow(p) != null ? p.Type + ".neck" : p.Grasp == 0 ? p.Type : $"{p.Type}.{p.Grasp}" : p.Pose == 0 ? p.Like : $"{p.Like}.{p.Pose}";

    internal static RpHow RpHowOf(string type, PropRig rig) => PropScene.LikeOf(type) switch {
        "rp_rocks" => new(RpHoldKind.Wrap, .0374f), "rp_highball" => new(RpHoldKind.Wrap, .0303f), "rp_shot" => new(RpHoldKind.Pinch, .0180f),
        "rp_decanter" => new(RpHoldKind.Wrap, .0472f), "rp_shaker" => new(RpHoldKind.Wrap, .0353f), "rp_bottle" => new(RpHoldKind.Wrap, .0368f), "rp_syrup" => new(RpHoldKind.Wrap, .0324f), "rp_juice" => new(RpHoldKind.Wrap, .0407f),
        "rp_vodka" => new(RpHoldKind.Wrap, .0386f), "rp_sake" => new(RpHoldKind.Wrap, .0383f), "rp_whiskey" => new(RpHoldKind.Wrap, .0440f, Turned: 220, OverX: -.002f, OverY: .004f), "rp_liqueur" => new(RpHoldKind.Wrap, .0400f, Turned: 180, OverX: .008f, OverY: .004f),
        "rp_winebottle" => new(RpHoldKind.Wrap, .0366f), "rp_champagne" => new(RpHoldKind.Wrap, .0417f), "rp_water" => new(RpHoldKind.Wrap, .0319f),
        "rp_can_energy" => new(RpHoldKind.Wrap, .0268f), "rp_can_citrus" or "rp_can_cola" => new(RpHoldKind.Wrap, .0325f),
        "rp_wine" or "rp_martini" or "rp_coupe" => new(RpHoldKind.Tips, .0045f, Along: true),
        // (by the handle: the hand closes on that, and the cup's so far off it)
        "rp_mug" => new(RpHoldKind.Wrap, .0045f, Turned: 82, OverX: .0654f, OverY: -.0089f),
        "rp_latte" => new(RpHoldKind.Wrap, .0036f, Turned: 82, OverX: .0550f, OverY: -.0075f),
        "rp_coffeepot" => new(RpHoldKind.Wrap, .0058f, Turned: 82, OverX: .0902f, OverY: -.0124f),
        "rp_teapot" => new(RpHoldKind.Wrap, .0046f, Turned: 82, OverX: .0882f, OverY: -.0120f),
        "rp_milkjug" => new(RpHoldKind.Wrap, .0036f, Turned: 82, OverX: .0604f, OverY: -.0083f),
        "rp_cup" => new(RpHoldKind.Pinch, .0037f, Turned: 114, OverX: .0604f, OverY: .0267f),
        "rp_espresso" => new(RpHoldKind.Pinch, .0030f, Turned: 114, OverX: .0380f, OverY: .0168f),
        "rp_teacup" => new(RpHoldKind.Pinch, .0027f, Turned: 114, OverX: .0581f, OverY: .0256f),
        "rp_soda" => new(RpHoldKind.Wrap, .0325f), "rp_shake" => new(RpHoldKind.Wrap, .0316f), "rp_iced" => new(RpHoldKind.Wrap, .0362f), "rp_togo" => new(RpHoldKind.Wrap, .0362f),
        // (a beer round its body, six of them by the handle; a box, an ashtray on the open hand)
        "rp_beer_amber" => new(RpHoldKind.Wrap, .0302f), "rp_beer_lager" => new(RpHoldKind.Wrap, .0318f), "rp_can_dry" or "rp_can_stout" => new(RpHoldKind.Wrap, .0330f),
        "rp_six_amber" or "rp_six_lager" => new(RpHoldKind.Wrap, .0050f, Barred: true), "rp_six_dry" or "rp_six_stout" => new(RpHoldKind.Wrap, .0050f, Barred: true),
        "rp_cigar" => new(RpHoldKind.Between, .0092f), "rp_cigarbox" => new(RpHoldKind.Palm, .0760f), "rp_pizzabox" => new(RpHoldKind.Palm, .1780f), "rp_ashtray" or "rp_ashtray_big" => new(RpHoldKind.Palm, .0560f),
        "rp_cutter" => new(RpHoldKind.Rings, .0102f, true), "rp_matchbox" => new(RpHoldKind.Slab, .0070f, true), "rp_match" => new(RpHoldKind.Tips, .0012f),
        "rp_torch" => new(RpHoldKind.Wrap, .0168f, true, Points: true),
        "rp_sparkler" => new(RpHoldKind.Wrap, .0036f, Lean: .65f),
        "rp_spoon" => new(RpHoldKind.Tips, .0022f), "rp_lolly" => new(RpHoldKind.Tips, .0021f),
        // (food: its near end between the thumb and two fingers, or the hand round it)
        "rp_sandwich" => new(RpHoldKind.Slab, .0245f, true, Points: true, Front: true), "rp_burger" => new(RpHoldKind.Slab, .0255f, true, Points: true, Front: true), "rp_pizza" => new(RpHoldKind.Slab, .0100f, true, Points: true, Front: true), "rp_donut" => new(RpHoldKind.Slab, .0165f, true, Points: true, Front: true),
        "rp_cookie" => new(RpHoldKind.Slab, .0055f, true, Points: true, Front: true), "rp_onigiri" => new(RpHoldKind.Slab, .0165f, true, Points: true, Front: true), "rp_chocolate" => new(RpHoldKind.Slab, .0062f, true, Points: true, Front: true), "rp_crisp" => new(RpHoldKind.Slab, .0010f, true, Points: true, Front: true),
        "rp_popcorn_bit" => new(RpHoldKind.Pinch, .0075f, Front: true), "rp_fry" => new(RpHoldKind.Pinch, .0038f, Front: true), "rp_hotdog" => new(RpHoldKind.Slab, .0275f, true, Front: true, Open: true), "rp_taco" => new(RpHoldKind.Slab, .0270f, true, Front: true, Open: true), "rp_icecream" => new(RpHoldKind.Wrap, .0150f), "rp_apple" => new(RpHoldKind.Wrap, .0370f),
        "rp_crisps" => new(RpHoldKind.Slab, .0285f, true, OverX: .045f), "rp_popcorn" => new(RpHoldKind.Wrap, .0465f, true), "rp_fries" => new(RpHoldKind.Slab, .0145f, true, OverX: .015f),
        "rp_vape" => new(RpHoldKind.Pinch, .0091f, Flat: true), "rp_vapepen" => new(RpHoldKind.Pinch, .0087f, Flat: true),
        "rp_lipstick" => new(RpHoldKind.Pinch, .0110f),
        "rp_joint" => new(RpHoldKind.Between, .0046f), "rp_cigarette" => new(RpHoldKind.Between, .0039f),
        "rp_lighter" => new(RpHoldKind.Strike, .0072f), "rp_pack" => new(RpHoldKind.Box, .0278f),
        "rp_newscam" => new(RpHoldKind.Wrap, .0215f, true),
        "rp_mic" or "rp_pressmic" => new(RpHoldKind.Wrap, .0134f),
        // (a bag by its strap, by its handle; a flat one along the fingers)
        "rp_basketball" => new(RpHoldKind.Ball, .1195f, true), "rp_volleyball" => new(RpHoldKind.Ball, .1055f, true), "rp_dart" => new(RpHoldKind.Pinch, .0036f, Upended: true),
        "rp_pistol" => new(RpHoldKind.Pistol, .0149f, true, Points: true),
        "rp_bubbles" => new(RpHoldKind.Wrap, .0178f),
        "rp_dumbbell" => new(RpHoldKind.Wrap, .0155f), "rp_fan" => new(RpHoldKind.Fan, .0042f, true), "rp_towel" => new(RpHoldKind.Wrap, .0150f),
        _ => new(RpHoldKind.Wrap, .0140f),
    };

    /// <summary>How one's held, and how it's held at the lips.</summary>
    internal static (RpHow Held, RpHow Lips) RpSmokeHolds(RpHow how, int pose) {
        var held = pose < 2 ? how with { Pose = 5 + pose } : how;
        // (deep between them: easy as it's only held, the hand flat to the face once it's there)
        if(pose == 3) return (how with { Pose = 9 }, held);
        return (held, pose is < 2 or 4 ? how with { Pose = pose == 4 ? 7 : 4 } : held);
    }
    internal static RpHow RpPluckOf(RpHow how) => how with { Kind = RpHoldKind.Dart, Pose = 8 };

    internal static Vector3 RpAcross(Vector3 axis, Vector3 way, Vector3 other) {
        var flat = way - axis * Vector3.Dot(way, axis);
        return flat.LengthSquared() > .04f ? Vector3.Normalize(flat) : SafeNormal(other - axis * Vector3.Dot(other, axis), Vector3.UnitX);
    }

    /// <summary>A prop's hold in this hand. <paramref name="palm"/>: the palm's length, metres; <paramref name="spot"/>: how far
    /// the held spot is up from the prop's flat end.</summary>
    internal static RpGripped RpGripWork(in RpHow how, RpHandForm hand, float palm, float size, float spot) {
        palm = MathF.Max(palm, .01f);
        var radius = how.Radius * size / palm;
        const float rad = MathF.PI / 180;
        switch(how.Kind) {
            case RpHoldKind.Cup: return RpCup(how, hand, radius, spot * size / palm);
            case RpHoldKind.Ball: return RpBallHand(how, hand, radius);
            case RpHoldKind.Tip: return RpBallTip(how, hand, radius);
            case RpHoldKind.Book: return RpBookHand(how, hand, size / palm);
            case RpHoldKind.Fan: return RpFanHold(how, hand, size / palm);
            case RpHoldKind.Top: return RpFromTop(how, hand, radius, size / palm);
            case RpHoldKind.Palm: return RpOnPalm(how, hand, spot * size / palm);
            case RpHoldKind.Between: return RpBetween(how, hand, radius);
            case RpHoldKind.Pinch: return RpOver(how, RpAhead(how, RpEnd(how, RpPinch(how, hand, radius)), size / palm), size / palm);
            // (pinched, and the same pinch with it the other way round in it: its lit end down past the other fingers. Rolled on between
            // the pads a little - just turned about, a drag had the elbow up at the shoulder)
            case RpHoldKind.Dart: {
                if(how.Pose is not (4 or 7)) return RpPinch(how, hand, radius);
                var pinch = RpPads(how, hand, radius, size / palm);
                if(how.Pose != 7) return pinch;
                // (for a drag it's rolled on a little between the pads: straight out of the lips then)
                var pads = pinch.Press;
                var about = Vector3.Transform(pinch.Axis, Quaternion.CreateFromAxisAngle(pads, RpBackRoll * rad));
                var by = RpBackIn * size / palm;             // (about where they have it)
                return pinch with { At = pinch.At + (pinch.Axis - about) * by, Axis = about, Side = RpAcross(about, Vector3.UnitX, Vector3.UnitZ) };
            }
            case RpHoldKind.Tips: return RpTips(how, hand, radius, size / palm);
            case RpHoldKind.Strike: return RpStrike(how, hand, size / palm);
            case RpHoldKind.Box: return RpBox(how, hand, radius);
            // (something flat, across its thin way: the thumb on the front of it, two fingers behind)
            case RpHoldKind.Slab: { var held = RpAhead(how, RpPinch(how, hand, radius)); if(how.Open) { RpSetFinger(held.Shape, hand, 3, 58, 52, 34, -1); RpSetFinger(held.Shape, hand, 4, 68, 66, 44, -3); } var press = Vector3.Normalize(RpPress - held.Axis * Vector3.Dot(RpPress, held.Axis)); return RpOver(how, held with { Side = how.Open ? press : Vector3.Cross(held.Axis, press) }, size / palm); }
            case RpHoldKind.Rings: return RpInRings(how, hand, size / palm);
            case RpHoldKind.Clutch: return RpClutched(how, hand, size / palm);
            case RpHoldKind.Pistol: return RpPistolHold(how, hand, size / palm);
            case RpHoldKind.Shield: return RpShield(how, size / palm);
            case RpHoldKind.Cradle: return RpCradle(how, hand, size / palm, spot);
            default: {
                var held = RpWrap(how, hand, radius);
                // (had lower down than what's its middle to everything else: round the foot of it)
                if(how.Low != 0) held = held with { At = held.At + held.Axis * (how.Low * size / palm) };
                return RpOver(how, how.Upended ? held with { Axis = -held.Axis } : held, size / palm);
            }
        }
    }

    // A biscuit, a slice: by its near end, all the rest of it out ahead of the palm.
    private static RpGripped RpAhead(in RpHow how, RpGripped held, float metre = 1) {
        if(!how.Front) return held;
        var ahead = Vector3.Normalize(Vector3.UnitY - RpPress * Vector3.Dot(Vector3.UnitY, RpPress));
        // (by its neck: its up is back at the hand, and what it goes by else is that far on)
        if(how.Above != 0) return held with { Axis = -ahead, At = held.At + ahead * (how.Above * metre), Side = RpAcross(-ahead, Vector3.UnitX, Vector3.UnitZ) };
        return held with { Axis = ahead, Side = RpAcross(ahead, Vector3.UnitX, Vector3.UnitZ) };
    }

    /// <summary>One that's held off its middle.</summary>
    internal static RpGripped RpOver(in RpHow how, RpGripped held, float metre) {
        if(how.OverX == 0 && how.OverY == 0) return held;
        var side = RpAcross(held.Axis, held.Side, Vector3.UnitX);
        return held with { At = held.At + (side * how.OverX + Vector3.Cross(side, held.Axis) * how.OverY) * metre };
    }

    // ---- the fingers

    internal static void RpSetJoint(float[] shape, int joint, Vector3 way, Vector3 across) {
        way = Vector3.Normalize(way);
        across = SafeNormal(across - way * Vector3.Dot(way, across), Vector3.UnitZ);
        // (the shapes' z goes the other way: from the thumb)
        (shape[joint * 6], shape[joint * 6 + 1], shape[joint * 6 + 2]) = (way.X, way.Y, -way.Z);
        (shape[joint * 6 + 3], shape[joint * 6 + 4], shape[joint * 6 + 5]) = (across.X, across.Y, -across.Z);
    }

    /// <summary>A finger (1 index to 4 little) bent so: its knuckle, middle and last joint, each from straight.</summary>
    internal static void RpSetFinger(float[] shape, RpHandForm hand, int finger, float a, float b, float c, float swing) => RpSetFinger(shape, hand, finger, new FingerBend(new(a, b, c), swing));

    internal static void RpSetFinger(float[] shape, RpHandForm hand, int finger, FingerBend bend) {
        // (no last joint of its own: the one before it bent between the two)
        var on = hand[finger].Fold(bend).Degrees;
        var first = 2 + (finger - 1) * 3;
        RpSetJoint(shape, first, FingerBend.Way(on.X, bend.SpreadDegrees), bend.Across);
        RpSetJoint(shape, first + 1, FingerBend.Way(on.Y, bend.SpreadDegrees), bend.Across);
        RpSetJoint(shape, first + 2, FingerBend.Way(bend.Degrees.Z, bend.SpreadDegrees), bend.Across);
    }

    internal static void RpSetThumb(float[] shape, in ThumbReach thumb) {
        RpSetJoint(shape, 0, thumb.First, thumb.Across);
        RpSetJoint(shape, 1, thumb.Second, thumb.SecondAcross);
    }

    /// <summary>The thumb's two parts that way, its pad toward that as far as a thumb rolls.</summary>
    internal static void RpSetThumb(float[] shape, RpHandForm hand, Vector3 first, Vector3 second, Vector3 pad) => RpSetThumb(shape, HandShapes.Roll(hand.ThumbWay, first, second, pad));

    /// <summary>Where a finger's joints are, bent so (0 the knuckle to 3 the tip).</summary>
    internal static Vector3 RpFingerAt(RpHandForm hand, int finger, float a, float b, float c, float swing, int joint) => hand[finger].At(new(new(a, b, c), swing), joint);

    /// <summary>The way a thumb and the fingers across from it press on something: from the thumb.</summary>
    internal static readonly Vector3 RpPress = Vector3.Normalize(new Vector3(.86f, -.38f, 0));

    // (the way it goes through the fingertips as it's pulled out of a pack; how much further in than the index the others are)
    private static readonly Vector3 RpPluck = Vector3.Normalize(new Vector3(.574f, .819f, -1.2f));
    private static readonly Vector2 RpTuck = new(40, 30);

    /// <summary>A stem: between the thumb's pad and the index's and middle's; the others curled in by themselves.</summary>
    internal static RpGripped RpPinch(in RpHow how, RpHandForm hand, float radius) {
        var index = hand.Root[1];
        const float skin = RpHandForm.Skin;
        var dart = how.Kind == RpHoldKind.Dart;
        var pluck = how.Pose == 8;                          // (pulled up out of a pack: the fingertips down round its end, the others tucked away)
        // (where a thumb and an index meet, for this hand: before the index's knuckle)
        Span<Vector3> spots = stackalloc Vector3[70];
        var many = 0;
        for(var kx = dart ? -4 : 0; kx < 6; kx++) for(var ky = 0; ky < 7; ky++) spots[many++] = new Vector3(index.X + .10f + .09f * kx, .34f + .09f * ky, index.Z * .55f);
        // (a stem stands up out of the hand; a cigarette held like a dart goes out past its back)
        var up = Vector3.Normalize(pluck ? RpPluck : dart ? new Vector3(.34f, -.62f, .70f) : new Vector3(.16f, .10f, 1));
        // (the way they press: the fingers from ahead and above, the thumb from behind)
        var press = Vector3.Normalize(RpPress - up * Vector3.Dot(RpPress, up));
        // (a fingertip's thinner than the rest of it, an index's the thinnest: by a finger's thickness at its root they stopped short)
        float gap = radius + (dart ? .024f : skin * .86f), nearer = dart ? radius + .002f : gap, thumbs = dart ? radius + .034f : gap;
        Span<FingerBend> two = stackalloc FingerBend[2];
        var found = HandShapes.Meet(hand.Measured(), [new(HandFinger.Index, press * nearer + up * (pluck ? .02f : .10f), 3), new(HandFinger.Middle, press * gap - up * .12f, pluck ? 0 : 2)],
            new(HandFinger.Thumb, up * .02f - press * thumbs, 4), press, spots[..many], [], new() { Stretch = new(.84f, .12f), Middle = new(72, .0009f) }, two);
        if(!found.Found) return null!;                      // (a hand that can't be measured)
        var spot = spots[found.Centre];
        var (first, second) = (two[0].Degrees, two[1].Degrees);
        var shape = new float[84];
        RpSetThumb(shape, found.Thumb);
        RpSetFinger(shape, hand, 1, two[0]);
        RpSetFinger(shape, hand, 2, two[1]);
        if(pluck) {
            RpSetFinger(shape, hand, 2, first.X + RpTuck.X, first.Y + RpTuck.Y, first.Z + RpTuck.Y, -1);
            RpSetFinger(shape, hand, 3, first.X + RpTuck.X * 1.4f, first.Y + RpTuck.Y * 1.25f, first.Z + RpTuck.Y * 1.3f, -2);
            RpSetFinger(shape, hand, 4, first.X + RpTuck.X * 1.6f, first.Y + RpTuck.Y * 1.35f, first.Z + RpTuck.Y * 1.4f, -5);
            return new(how, shape, spot, up, RpAcross(up, Vector3.UnitZ, Vector3.UnitY));
        }
        if(!dart && radius > .15f) {
            // (a small glass: beside the other two on it, as far round as they are)
            var (ring, _) = HandShapes.Reach(hand[3], spot + press * gap - up * .32f);
            RpSetFinger(shape, hand, 3, ring);
            RpSetFinger(shape, hand, 4, ring.Degrees.X + 4, ring.Degrees.Y + 14, ring.Degrees.Z + 16, -5);
            return new(how, shape, spot, up, RpAcross(up, Vector3.UnitY, Vector3.UnitX));
        }
        // (the others: with them round a stem - easy and open off a cigarette)
        RpSetFinger(shape, hand, 3, dart ? second.X - 6 : MathF.Min(second.X + 9, 80), dart ? second.Y - 20 : second.Y + 16, dart ? second.Z - 26 : second.Z + 20, -2);
        RpSetFinger(shape, hand, 4, dart ? second.X - 14 : MathF.Min(second.X + 15, 84), dart ? second.Y - 36 : second.Y + 24, dart ? second.Z - 46 : second.Z + 30, -6);
        return new(how, shape, spot, up, dart ? RpAcross(up, Vector3.UnitX, Vector3.UnitZ) : RpAcross(up, Vector3.UnitY, Vector3.UnitX));
    }

    // A finger as it's drawn: the skin has one rigid part past its middle joint, whatever bones there are in it. So long and so deep to
    // its pad, of its first part and of the palm (measured on the game's hands: the same for every race; a thumb's by its own first part)
    private const float RpPadIndex = .80f, RpPadIndexDeep = .092f, RpPadThumb = .27f, RpPadThumbDeep = .108f, RpTipLong = 1.22f;   // (...a long nail's end)
    private const float RpBackRoll = -15;                   // (rolled on between them for a drag)
    private const float RpBackIn = .0120f;                  // (held nearer its middle than its end: at the lips the fingers were in the face)

    /// <summary>A cigarette the other way round, its lit end down past the other fingers: between the thumb's pad and the index's,
    /// the two right over each other, the other three a little raised off it.</summary>
    internal static RpGripped RpPads(in RpHow how, RpHandForm hand, float radius, float metre) {
        // (a Lalafell's: shorter in the thumb, and stubbier past the middle joint)
        var stubby = Math.Clamp((.76f - hand.Part[0, 0]) / .06f, 0, 1);
        var pads = HandShapes.Oppose(hand[1], hand[0], radius, RpPadIndex + (.52f - RpPadIndex) * stubby, RpPadIndexDeep, RpPadThumb, RpPadThumbDeep + .02f * stubby, baseDegrees: 40, middleDegrees: 48, spreadDegrees: 2);
        var (spot, press) = (pads.Point, pads.Press);
        var up = new Vector3(-.47f, .15f, -.87f);
        up = Vector3.Normalize(up - press * Vector3.Dot(up, press));
        var shape = new float[84];
        RpSetThumb(shape, pads.Thumb);
        RpSetFinger(shape, hand, 1, pads.Finger);
        // (one a little further up than the next, no nail of theirs by it or its lit end - nor as it's rolled on for a drag)
        var drag = Vector3.Transform(up, Quaternion.CreateFromAxisAngle(press, RpBackRoll * MathF.PI / 180));
        Ape.Sweep Lies(Vector3 way) => new(spot - way * (.030f * metre), spot + way * (.050f * metre), radius, radius);
        ReadOnlySpan<Ape.Sweep> lies = [Lies(up), Lies(drag)];
        var index = pads.Finger.Degrees;
        for(var f = 2; f < 5; f++) {
            var b = index.Y - 9 - 11 * (f - 1);
            RpSetFinger(shape, hand, f, HandShapes.Lift(hand[f], new(new(index.X - 7 * (f - 1), b, b), f == 2 ? -1 : f == 3 ? -2 : -5), new(-2.5f, -5, -5), 12, RpTipLong, lies, .185f));
        }
        return new(how, shape, spot - up * (RpBackIn * metre), up, RpAcross(up, Vector3.UnitX, Vector3.UnitZ)) { Press = press };
    }

    /// <summary>Something thin that stands up out of the fingertips: between the thumb's pad and the index's, right over each other, the middle beside that one,
    /// the other two easy. (With all four round it, a match, a rose, a glass's stem was had like the handle of a hammer.)</summary>
    private static RpGripped RpTips(in RpHow how, RpHandForm hand, float radius, float metre) {
        var pinch = RpPads(how, hand, radius, metre);
        var press = pinch.Press;
        // (a glass: its up as the arms that carry one have it)
        var up = Vector3.Normalize(new Vector3(.16f, .10f, 1));
        if(!how.Along) up = Vector3.Normalize(up - press * Vector3.Dot(up, press));
        var spot = pinch.At + pinch.Axis * (RpBackIn * metre);
        var shape = (float[])pinch.Shape!.Clone();
        var (beside, _) = HandShapes.Reach(hand[2], spot + press * (radius + RpHandForm.Skin * .92f) - up * .17f);
        RpSetFinger(shape, hand, 2, beside);
        // (the thumb against it as it stands now, not as it was between the two of them to begin with - as far up or down it as a thumb gets to it best)
        if(how.Along) RpSetThumb(shape, HandShapes.ThumbAlong(hand[0], spot - press * (radius + RpHandForm.Skin * .55f), up * .06f, 5, press));
        // (the others easy: with it a little round a glass's stem, opened off anything else)
        var open = how.Along ? .35f : 1;
        var middle = beside.Degrees;
        RpSetFinger(shape, hand, 3, middle.X - 6 * open, middle.Y - 20 * open, middle.Z - 26 * open, -3);
        RpSetFinger(shape, hand, 4, middle.X - 14 * open, middle.Y - 38 * open, middle.Z - 48 * open, -8);
        return pinch with { Shape = shape, At = spot, Axis = up, Side = RpAcross(up, Vector3.UnitY, Vector3.UnitX) };
    }
    /// <summary>Round a bar: in the palm where the grip tables have one its size, each finger closed on it part by part till its
    /// skin's on it, and the thumb round the other side as far as it goes (or along it).</summary>
    internal static RpGripped RpWrap(in RpHow how, RpHandForm hand, float radius) {
        const float rad = MathF.PI / 180;
        var p = GripPlaceAt(false, Math.Clamp(2 * radius / 2.11f, .03f, 4f));
        var axis = Vector3.Normalize(new Vector3(MathF.Sin(p[3] * rad), MathF.Sin(p[4] * rad), MathF.Cos(p[3] * rad) * MathF.Cos(p[4] * rad)));
        if(how.Lean != 0) axis = Vector3.Normalize(axis * MathF.Cos(how.Lean) + Vector3.UnitX * MathF.Sin(how.Lean));
        var at = new Vector3(p[0], p[1] + radius, 0);
        var bar = new AxialSurface(at, axis, radius, how.Cone, float.PositiveInfinity, float.PositiveInfinity, float.NegativeInfinity, float.PositiveInfinity) { MinimumRadius = radius * .5f };
        const float skin = RpHandForm.Skin;
        var shape = new float[84];
        // (a thin bar: a fist's fingers don't close on nothing)
        for(var f = 1; f < 5; f++) RpSetFinger(shape, hand, f, HandShapes.Wrap(hand[f], f == 1 ? 1.5f : f == 4 ? -2.5f : 0, new(-8, 3, 3), new(84, 104, 62), skin * new Vector3(.94f, .94f, .84f), Matrix4x4.Identity, bar));
        // the thumb: as far round as its pad reaches with neither part of it through the bar
        var outAway = Vector3.Normalize(new Vector3(-1, 0, 0) - axis * Vector3.Dot(new Vector3(-1, 0, 0), axis));   // (the bar's side to the wrist)
        var front = Vector3.Normalize(Vector3.UnitY - axis * axis.Y - outAway * Vector3.Dot(Vector3.UnitY, outAway));  // (...its side away from the palm)
        var height = Vector3.Dot(hand.Root[0] - at, axis);
        RpSetThumb(shape, HandShapes.ThumbAround(hand[0], new(at, axis, outAway, front) {
            Degrees = new(-20, 200, 6), Heights = new(height - .11f, .11f), Count = 6, Skins = skin * new Vector3(.80f, .74f, .96f), Distance = radius + skin * .96f,
            EasyAngle = new(how.Along ? 60 : 128, .0026f), EasyHeight = new(height, .02f / .11f), MostBend = new(55, .02f), MostSwing = new(48, .012f), Along = how.Along ? 1.2f : 0,
        }, bar));
        return new(how, shape, at, axis, RpAcross(axis, Vector3.UnitY, Vector3.UnitX));
    }

    // (a shaker, up from its bottom: how wide it is there - metres)
    private static readonly Vector2[] RpShakerWide = { new(0, .0300f), new(.150f, .0418f), new(.170f, .0430f), new(.180f, .0407f), new(.190f, .0350f), new(.200f, .0272f), new(.210f, .0227f), new(.245f, .0190f) };

    private const float RpCradleUp = .112f, RpCradleSlant = 34;   // (how far up it the hand is; how far off straight across it lies in the palm, degrees)

    /// <summary>A shaker lying in the hand: across the palm at a slant, the fingers round it toward its bottom - each bent till its
    /// middle and its pad are on it - and the thumb beside the index, as easy as a thumb is, its pad on it as well.</summary>
    internal static RpGripped RpCradle(in RpHow how, RpHandForm hand, float metre, float spot) {
        var p = GripPlaceAt(false, Math.Clamp(2 * how.Radius * metre / 2.11f, .03f, 4f));
        var (sin, cos) = MathF.SinCos(RpCradleSlant * MathF.PI / 180);
        // (it widens toward its top: its side flat on the palm, its middle's that much further off up there)
        var axis = Vector3.Normalize(new Vector3(-sin, .078f, cos));
        Span<Vector2> wide = stackalloc Vector2[RpShakerWide.Length];
        for(var i = 0; i < wide.Length; i++) wide[i] = (RpShakerWide[i] - new Vector2(RpCradleUp, 0)) * metre;
        var at = new Vector3(p[0], p[1] + new ProfileSurface(default, axis, wide).Radius(0), 0);
        var shaker = new ProfileSurface(at, axis, wide);
        const float skin = RpHandForm.Skin;
        var shape = new float[84];
        // (its bottom end's no place for a fingertip)
        var lay = new FingerLay(skin * new Vector3(1.02f, 1.02f, .98f)) { Pad = new(.65f, skin * 1.02f, 2.2f), Link = new(.5f, skin * 1.06f, 1), Easy = new(38, .0045f), End = new(axis, (RpCradleUp - .012f) * metre - Vector3.Dot(at, axis)), EndWeight = 20 / metre };
        FingerBend index = default;
        for(var f = 1; f < 5; f++) {
            var bend = HandShapes.Lay(hand[f], 7 - 4 * f, lay, shaker);
            if(f == 1) index = bend;
            RpSetFinger(shape, hand, f, bend);
        }
        var outAway = RpAcross(axis, -Vector3.UnitX, -Vector3.UnitZ);
        var front = SafeNormal(Vector3.Cross(axis, outAway), Vector3.UnitY);
        if(front.Y < 0) front = -front;
        // (under it, on its own side: past that is the other hand's thumb. Not through the index's first part. A thumb's thicker than a finger)
        RpSetThumb(shape, HandShapes.ThumbAround(hand[0], new(at, axis, outAway, front) {
            Degrees = new(-110, -38, 4), Heights = new Vector2(-.010f, .008f) * metre, Count = 10, Skins = skin * new Vector3(1, 1.38f, 1.50f),
            EasyBend = new(24, 8, .016f), MostBend = new(46, .05f), MostSwing = new(14, .010f), Beside = (hand.Root[1], hand[1].At(index, 1), .17f, 5), TipOff = new(skin * 1.7f, 2),
        }, shaker));
        return new(how, shape, at + axis * ((spot - RpCradleUp) * metre), axis, RpAcross(axis, Vector3.UnitY, Vector3.UnitX));
    }

    /// <summary>A small thing cupped from its bottom end: the thumb's, the index's and the middle's pads round it just above
    /// the end, the ring's under it - standing out of the hand.</summary>
    internal static RpGripped RpCup(in RpHow how, RpHandForm hand, float radius, float spot) {
        var axis = Vector3.Normalize(new Vector3(.34f, .92f, .18f));
        var ahead = RpAcross(axis, Vector3.UnitX, Vector3.UnitZ);
        var across = Vector3.Normalize(Vector3.UnitZ - axis * axis.Z - ahead * Vector3.Dot(Vector3.UnitZ, ahead));
        var gap = radius + RpHandForm.Skin * .84f;
        // (its bottom end's middle)
        Span<Vector3> ends = stackalloc Vector3[49];
        for(var kx = 0; kx < 7; kx++) for(var ky = 0; ky < 7; ky++) ends[kx * 7 + ky] = new Vector3(hand.Root[1].X + .06f + .08f * kx, .26f + .08f * ky, hand.Root[1].Z * .42f);
        var held = axis * .13f;
        Vector3 one = Vector3.Normalize(ahead * .80f + across * .60f), two = Vector3.Normalize(ahead * .86f - across * .52f), from = Vector3.Normalize(-ahead + across * .10f);
        Span<FingerBend> three = stackalloc FingerBend[3];
        var found = HandShapes.Meet(hand.Measured(), [new(HandFinger.Index, held + one * gap, 3), new(HandFinger.Middle, held + two * gap, 3), new(HandFinger.Ring, ahead * .02f - across * .10f - axis * (RpHandForm.Skin * .95f), 1.2f)],
            new(HandFinger.Thumb, held + from * gap, 4), -from, ends, [], new() { Stretch = new(.84f, .15f), StretchAt = held }, three);
        if(!found.Found) return null!;                      // (a hand that can't be measured)
        var shape = new float[84];
        RpSetThumb(shape, found.Thumb);
        for(var f = 1; f < 4; f++) RpSetFinger(shape, hand, f, three[f - 1]);
        var ring = three[2].Degrees;
        RpSetFinger(shape, hand, 4, MathF.Min(ring.X + 6, 84), ring.Y + 10, ring.Z + 14, -5);
        return new(how, shape, ends[found.Centre] + axis * spot, axis, ahead);
    }

    /// <summary>A hand about to take hold of something.</summary>
    internal static readonly float[] RpOpened = RpOpenShape();
    internal static float[] RpOpenShape() {
        var shape = new float[84];
        var hand = new RpHandForm { Three = true };
        RpSetFinger(shape, hand, 1, 14, 34, 46, 5);
        RpSetFinger(shape, hand, 2, 16, 38, 50, 1);
        RpSetFinger(shape, hand, 3, 18, 42, 56, -3);
        RpSetFinger(shape, hand, 4, 22, 46, 62, -8);
        RpSetThumb(shape, hand, Vector3.Normalize(new Vector3(.62f, .34f, .70f)), Vector3.Normalize(new Vector3(.82f, .34f, .44f)), Vector3.Normalize(new Vector3(.4f, .5f, -.75f)));
        return shape;
    }

    /// <summary>A box on the open hand.</summary>
    internal static RpGripped RpOnPalm(in RpHow how, RpHandForm hand, float spot) {
        var shape = new float[84];
        RpSetFinger(shape, hand, 1, 4, 11, 16, 5);
        RpSetFinger(shape, hand, 2, 3, 10, 15, 1);
        RpSetFinger(shape, hand, 3, 4, 12, 18, -3);
        RpSetFinger(shape, hand, 4, 6, 16, 23, -8);
        RpSetThumb(shape, hand, Vector3.Normalize(new Vector3(.55f, -.24f, .80f)), Vector3.Normalize(new Vector3(.76f, -.10f, .64f)), Vector3.Normalize(new Vector3(.2f, .85f, -.4f)));
        var axis = Vector3.UnitY;
        return new(how, shape, new Vector3(how.Radius > .05f ? 1.24f : 1.18f, (how.Radius > .05f ? .37f : .155f) + spot, .02f), axis, Vector3.UnitX);
    }

    /// <summary>A cigarette: between the index and the middle, just past their middle joints - the two opened just so far.</summary>
    internal static RpGripped RpBetween(in RpHow how, RpHandForm hand, float radius) {
        // (easy; raised - the fingers hooked over it; cupped - deep between them, the hand flat to the face)
        var (ia, ib, ic, ma, mb, mc, along) = how.Pose switch { 1 => (26f, 66f, 92f, 32f, 70f, 94f, .22f), 3 => (12f, 26f, 36f, 14f, 30f, 42f, -.30f),
            // (the easy and the raised hold as they're carried, and both of them for a drag: the two fingers straighter, it further out between them)
            4 => (7f, 13f, 18f, 9f, 17f, 23f, .80f), 9 => (22f, 50f, 68f, 28f, 60f, 80f, -.30f), 5 => (14f, 34f, 48f, 17f, 40f, 56f, .80f), 6 => (26f, 58f, 78f, 32f, 62f, 82f, .80f), _ => (14f, 34f, 48f, 17f, 40f, 56f, .34f) };
        var want = 2 * (RpHandForm.Skin * .80f) + 2 * radius;
        var (swing, p1, p2) = HandShapes.Separate(hand[1], hand[2], new(ia, ib, ic), new(ma, mb, mc), along, want);
        var shape = new float[84];
        RpSetFinger(shape, hand, 1, ia, ib, ic, swing);
        RpSetFinger(shape, hand, 2, ma, mb, mc, -swing * .5f);
        var (ra, rb, rc, la, lb, lc) = how.Pose switch { 1 => (42f, 82f, 106f, 52f, 94f, 118f), 3 => (18f, 38f, 52f, 24f, 46f, 62f), 9 => (34f, 80f, 108f, 42f, 92f, 122f), 4 => (22f, 48f, 64f, 30f, 60f, 80f), _ => (30f, 74f, 100f, 36f, 84f, 112f) };
        RpSetFinger(shape, hand, 3, ra, rb, rc, -3);
        RpSetFinger(shape, hand, 4, la, lb, lc, -7);
        // (the thumb easy, beside the index - out under the chin, cupped)
        if(how.Pose == 3) RpSetThumb(shape, hand, Vector3.Normalize(new Vector3(.55f, .42f, .72f)), Vector3.Normalize(new Vector3(.72f, .46f, .52f)), Vector3.Normalize(new Vector3(.2f, .6f, -.75f)));
        else if(how.Pose == 9) RpSetThumb(shape, hand, Vector3.Normalize(new Vector3(.82f, .36f, .45f)), Vector3.Normalize(new Vector3(.95f, .28f, .14f)), Vector3.Normalize(new Vector3(.1f, .3f, -.95f)));
        else RpSetThumb(shape, hand, Vector3.Normalize(new Vector3(.72f, .30f, .62f)), Vector3.Normalize(new Vector3(.92f, .30f, .24f)), Vector3.Normalize(new Vector3(.1f, .3f, -.95f)));
        var fingers = SafeNormal(FingerBend.Way(along < 0 ? (ia + ma) / 2 : (ib + mb) / 2, 0), Vector3.UnitX);
        var gap = SafeNormal(p1 - p2, Vector3.UnitZ);
        // (its lit end out of the back of the hand, a little toward the fingertips)
        var axis = SafeNormal(Vector3.Cross(gap, fingers), -Vector3.UnitY);
        if(axis.Y > 0) axis = -axis;
        axis = Vector3.Normalize(axis + fingers * (how.Pose == 1 ? .30f : how.Pose is 3 or 9 ? .06f : .16f));
        return new(how, shape, (p1 + p2) / 2, axis, RpAcross(axis, Vector3.UnitX, Vector3.UnitZ));
    }

    /// <summary>A flat box stood in the hand: the thumb along one of its narrow sides, the four fingers down the other, its back to
    /// the palm.</summary>
    internal static RpGripped RpBox(in RpHow how, RpHandForm hand, float half) {
        var up = Vector3.Normalize(new Vector3(.10f, .06f, 1));
        var press = Vector3.Normalize(RpPress - up * Vector3.Dot(RpPress, up));
        var deep = half * .42f;                             // (half as thick as it is)
        Span<Vector3> spots = stackalloc Vector3[56];
        for(var kx = 0; kx < 8; kx++) for(var ky = 0; ky < 7; ky++) spots[kx * 7 + ky] = new Vector3(hand.Root[1].X + .06f * (kx - 2), deep + .10f + .07f * ky, -.06f);
        Span<PadGoal> pads = stackalloc PadGoal[4];
        for(var f = 1; f < 5; f++) pads[f - 1] = new((HandFinger)f, press * (half + (f == 4 ? .080f : .045f)) + up * (.26f - .19f * (f - 1)), f < 3 ? 2.5f : 1.4f);   // (a little finger lies flatter on it)
        Span<FingerBend> fingers = stackalloc FingerBend[4];
        var found = HandShapes.Meet(hand.Measured(), pads, new(HandFinger.Thumb, up * .20f - press * (half + .050f), 3.5f), press, spots, [], new() { Middle = new(60, .10f / 60) }, fingers);
        if(!found.Found) return null!;                      // (a hand that can't be measured)
        var shape = new float[84];
        RpSetThumb(shape, found.Thumb);
        for(var f = 1; f < 5; f++) RpSetFinger(shape, hand, f, fingers[f - 1]);
        return new(how, shape, spots[found.Centre], up, press);
    }

    /// <summary>A cigar cutter: the thumb through one ring, the index through the other, both the way the cigar goes - and closed.</summary>
    internal static RpGripped RpInRings(in RpHow how, RpHandForm hand, float metre) {
        const float open = .0510f, shut = .0384f;
        Span<Vector3> spots = stackalloc Vector3[147];
        for(var kx = 0; kx < 7; kx++) for(var ky = 0; ky < 7; ky++) for(var kz = 0; kz < 3; kz++) spots[(kx * 7 + ky) * 3 + kz] = new Vector3(hand.Root[1].X * .72f + .11f * kx, .34f + .11f * ky, .02f + .12f * kz);
        Span<Quaternion> turns = stackalloc Quaternion[18];
        for(var turn = 0; turn < 6; turn++) for(var up = 0; up < 3; up++) {
            var (s, c) = MathF.SinCos((-12 + 16 * turn) * MathF.PI / 180);
            turns[turn * 3 + up] = FromTo(Vector3.UnitX, new Vector3(c, s * .9f - .1f, -.10f - .16f * up));   // (from the thumb to the finger)
        }
        Span<FingerBend> index = stackalloc FingerBend[1];
        var ring = Vector3.UnitX * (open * metre);
        var found = HandShapes.Meet(hand.Measured(), [new(HandFinger.Index, ring, 4)], new(HandFinger.Thumb, -ring, 5), Vector3.UnitX, spots, turns,
            new() { Parallel = .55f, Base = new(38, .002f), ThumbSwing = new(.45f, .4f) }, index);
        if(!found.Found) return null!;                      // (a hand that can't be measured)
        var mid = spots[found.Centre];
        var across = Vector3.Transform(Vector3.UnitX, turns[found.Turn]);
        float[] Shaped(in FingerBend finger, in ThumbReach thumb) {
            var f = finger.Degrees;
            var shape = new float[84];
            RpSetThumb(shape, thumb);
            RpSetFinger(shape, hand, 1, finger);
            RpSetFinger(shape, hand, 2, f.X + 6, f.Y + 14, f.Z + 18, 0);
            RpSetFinger(shape, hand, 3, f.X + 14, f.Y + 26, f.Z + 34, -2);
            RpSetFinger(shape, hand, 4, f.X + 20, f.Y + 34, f.Z + 44, -5);
            return shape;
        }
        var way = SafeNormal(FingerBend.Way(index[0].Degrees.Z, index[0].SpreadDegrees) + found.Thumb.Second, Vector3.UnitY);
        way = RpAcross(across, way, Vector3.UnitY);
        var closed = across * (shut * metre);
        return new(how, Shaped(index[0], found.Thumb), mid, Vector3.Normalize(Vector3.Cross(across, way)), across) {
            Press = across, After = Shaped(HandShapes.Reach(hand[1], mid + closed).Bend, HandShapes.ThumbTo(hand[0], mid - closed, across)),
        };
    }

    /// <summary>A lighter: its flat side in the palm, the fingers round it, the thumb up on its wheel - and off it, down its side,
    /// once that's struck. Its long way's along the fingers, its hinge ahead.</summary>
    internal static RpGripped RpStrike(in RpHow how, RpHandForm hand, float metre) {
        var axis = Vector3.Normalize(new Vector3(.10f, .10f, 1));
        var ahead = RpAcross(axis, Vector3.UnitX, Vector3.UnitY);
        // (out along the fingers, hooked in them: deep in the palm the wheel's nearer the thumb's root than any thumb bends)
        var at = new Vector3(hand.Root[1].X + .10f, RpHandForm.Skin + .0066f * metre, .13f);
        var shape = new float[84];
        for(var f = 1; f < 5; f++) RpSetFinger(shape, hand, f, 4 + 5 * f, 80 + 7 * f, 124 + 6 * f, f == 1 ? 2 : f == 4 ? -4 : 0);
        // (from where it's held, .0165 up: the wheel .0432 up and .0098 back)
        var wheel = at + axis * (.0300f * metre + RpHandForm.Skin * .62f) - ahead * (.0105f * metre);
        var press = Vector3.Normalize(-axis * .80f + ahead * .52f);
        RpSetThumb(shape, HandShapes.ThumbTo(hand[0], wheel, press));
        var after = (float[])shape.Clone();
        var down = at + axis * (.0120f * metre) - ahead * (.0186f * metre + RpHandForm.Skin * .80f) + Vector3.UnitY * (.006f * metre);
        RpSetThumb(after, HandShapes.ThumbTo(hand[0], down, ahead));
        return new(how, shape, at, axis, ahead) { After = after };
    }

    /// <summary>An open hand bent round a flame, the thumb up beside it.</summary>
    internal static RpGripped RpShield(in RpHow how, float metre) {
        var shape = new float[84];
        void Finger(int f, float a, float b, float c, float swing) {
            var (ss, cs) = MathF.SinCos(swing * MathF.PI / 180);
            var first = 2 + (f - 1) * 3;
            RpSetJoint(shape, first, FingerBend.Way(a, swing), new Vector3(-ss, 0, cs));
            RpSetJoint(shape, first + 1, FingerBend.Way(b, swing), new Vector3(-ss, 0, cs));
            RpSetJoint(shape, first + 2, FingerBend.Way(c, swing), new Vector3(-ss, 0, cs));
        }
        Finger(1, 24, 52, 70, 1);
        Finger(2, 26, 54, 72, 0);
        Finger(3, 28, 58, 76, -1);
        Finger(4, 32, 64, 84, -3);
        RpSetJoint(shape, 0, new Vector3(.62f, .30f, .66f), new Vector3(-.5f, -.2f, .6f));
        RpSetJoint(shape, 1, new Vector3(.80f, .40f, .40f), new Vector3(-.5f, -.2f, .6f));
        // (the flame: a little over four centimetres off the palm, by the middle of the fingers)
        return new(how, shape, new Vector3(1.16f, .13f + .043f * metre, .16f), Vector3.UnitZ, Vector3.UnitY);
    }

    // ---- a real hand's

    internal static RpHandForm? RpFormFrom(Func<string, Vector3?> at) {
        var form = new RpHandForm { Three = at("iv_naka_c") != null };
        for(var f = 0; f < 5; f++) {
            var name = f == 0 ? "oya" : ToyFingers[f - 1];
            if(at($"j_{name}_a") is not { } a || at($"j_{name}_b") is not { } b) return null;
            var finger = FingerMeasure.From((HandFinger)f, a, b, form.Three && f > 0 ? at($"iv_{name}_c") : null);   // (past the last bone: as long as fingers go on)
            if(finger.Lengths.X is not (>= .02f and <= 2)) return null;
            form.Root[f] = a;
            for(var part = 0; part < 3; part++) form.Part[f, part] = finger.Lengths[part];
            if(f == 0) form.ThumbWay = finger.Rest;
        }
        return form;
    }
}

internal sealed partial class Rig {
    internal readonly RpHandForm?[] HandForms = new RpHandForm?[2];
}
