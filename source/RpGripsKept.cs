using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using SlappyProps;

namespace GrabbySlappy;

// How a hand holds something is looked for - a pack, a cigarette between the fingertips: thousands of ways the fingers could
// be, ten thousandths of a second each. Once for a hand and a thing, on another thread; kept from then on.
public sealed partial class Plugin {
    internal sealed class RpGripKept {
        public RpHow How;
        public required RpHandForm Hand;
        public float Palm, Size, Spot;
        public volatile RpGripped? Grip;
        public long Used;
        public bool For(in RpHow how, RpHandForm hand, float palm, float size, float spot) => How == how && MathF.Abs(Size - size) < .005f * size &&
            MathF.Abs(Palm - palm) <= .01f * palm && MathF.Abs(Spot - spot) < 1e-5f && (ReferenceEquals(Hand, hand) || Hand.Like(hand));
    }

    private const int RpGripsMost = 160;                   // (kept at once: those of a good dozen hands)
    private static readonly List<RpGripKept> rpGripsKept = new();
    private static Task rpGripsWork = Task.CompletedTask;  // (one after another: never a burst of them)
    private static long rpGripsUsed;

    internal static RpGripKept? RpGripKnown(in RpHow how, RpHandForm hand, float palm, float size, float spot) {
        lock(rpGripsKept) {
            foreach(var kept in rpGripsKept) if(kept.For(how, hand, palm, size, spot)) { kept.Used = ++rpGripsUsed; return kept; }
            return null;
        }
    }

    internal static RpGripKept RpGripAdd(in RpHow how, RpHandForm hand, float palm, float size, float spot) {
        lock(rpGripsKept) {
            if(rpGripsKept.Count >= RpGripsMost) {
                var oldest = 0;
                for(var i = 1; i < rpGripsKept.Count; i++) if(rpGripsKept[i].Used < rpGripsKept[oldest].Used) oldest = i;
                rpGripsKept.RemoveAt(oldest);
            }
            var kept = new RpGripKept { How = how, Hand = hand, Palm = palm, Size = size, Spot = spot, Used = ++rpGripsUsed };
            rpGripsKept.Add(kept);
            return kept;
        }
    }

    /// <summary>How that hand holds that: as kept - or worked out here and now.</summary>
    internal static RpGripped RpGripFor(in RpHow how, RpHandForm hand, float palm, float size, float spot) {
        palm = MathF.Max(palm, .01f);
        var kept = RpGripKnown(how, hand, palm, size, spot);
        if(kept?.Grip is { } known) return known;
        kept ??= RpGripAdd(how, hand, palm, size, spot);
        return kept.Grip = RpGripMade(how, hand, palm, size, spot);
    }

    /// <summary>Worked out - or a plain one, where that goes wrong: it'd go wrong again, the same way.</summary>
    internal static RpGripped RpGripMade(in RpHow how, RpHandForm hand, float palm, float size, float spot) {
        try {
            if(RpGripWork(how, hand, palm, size, spot) is { } found) return found;   // (null: no way was any good - a hand that can't be measured)
            Log.Warning($"[props] no grip found ({how.Kind}): a plain one");
        } catch(Exception ex) { Log.Warning(ex, $"[props] a grip couldn't be worked out ({how.Kind}): a plain one"); }
        return RpGripPlain(how, hand, palm, size, spot);
    }

    /// <summary>A hold with nothing looked for: what's held from under lies on the open palm, round all else the hand's half closed.</summary>
    internal static RpGripped RpGripPlain(in RpHow how, RpHandForm hand, float palm, float size, float spot) {
        if(how.Kind is RpHoldKind.Cup or RpHoldKind.Palm or RpHoldKind.Cradle) return RpOnPalm(how, hand, spot * size / palm);
        var radius = how.Radius * size / palm;
        // (a ball, a book: against the open hand)
        if(how.Kind is RpHoldKind.Ball or RpHoldKind.Tip or RpHoldKind.Book) {
            var open = how is { Kind: RpHoldKind.Book, Pose: 2 };
            return RpOnPalm(how, hand, 0) with { At = new Vector3(.9f, .155f + radius, 0), Axis = open ? Vector3.UnitX : Vector3.UnitZ, Side = open ? Vector3.UnitZ : Vector3.UnitY };
        }
        var place = GripPlaceAt(false, Math.Clamp(2 * radius / 2.11f, .03f, 4f));   // (as RpWrap's)
        var axis = how.Upended ? -Vector3.UnitZ : Vector3.UnitZ;
        return RpShield(how, size / palm) with { At = new Vector3(place[0], place[1] + radius, 0), Axis = axis, Side = RpAcross(axis, Vector3.UnitY, Vector3.UnitX) };
    }

    /// <summary>Is it known by now? Not yet: it's being worked out.</summary>
    internal static bool RpGripReady(RpHow how, RpHandForm hand, float palm, float size, float spot) {
        palm = MathF.Max(palm, .01f);
        if(RpGripKnown(how, hand, palm, size, spot) is { } kept) return kept.Grip != null;
        kept = RpGripAdd(how, hand, palm, size, spot);
        lock(rpGripsKept) rpGripsWork = Background.Run("grips", _ => { kept.Grip ??= RpGripMade(how, hand, palm, size, spot); }, rpGripsWork);
        return false;
    }

    /// <summary>The other hand's hold on a thing (a cap, a ring, a lid, a flame), known by now? As RpAim asks for it.</summary>
    internal static bool RpHelpReady(in RpOn on, RpArm arm) =>
        rpGripsAtOnce || arm.Form is not { } form || RpGripReady(on.How, form, arm.HandLength * arm.WorldScale, on.Size, RpHelpSpot(on));
    internal static float RpHelpSpot(in RpOn on) => on.How.Kind == RpHoldKind.Cradle ? PropScene.ShakeSecond : 0;

    /// <summary>The ways a prop's held that are needed now. A cigarette's in every pose come along: held another way, that's there too.</summary>
    internal static bool RpGripsReady(RpItem item, RpArm arm, float scale) {
        if(rpGripsAtOnce || arm.Form is not { } form) return true;
        var p = item.P;
        var palm = arm.HandLength * scale;
        var spot = p.Rig.Anchor.Z;
        bool Has(RpHow how) => RpGripReady(how, form, palm, p.Size, spot);
        if(p.Rig.Kind != "smoke") {
            var round = p.Grasp > 0 || p.Pose > 0 ? RpHowOf(p.Type, p.Rig) : RpHowOf(p);
            var all = Has(RpHowOf(p)) & Has(round) & Has(RpNearNeck(p, round, arm.Length * scale).How);
            // (by its top: there too, once it's in the hand)
            if(all && arm.Weight >= 1 && p.Rig.Kind == "drink" && p.AsGripped == null && TopHold.Of(p.Type, p.Rig) != null) for(var pose = 1; pose < 3; pose++) if(pose != p.Grasp) Has(RpTopHow(p) with { Pose = pose });
            // (still in its six: by its neck first)
            if(p.Pack != null && RpNeckHow(p) is { } neck) all &= Has(neck);
            return all;
        }
        var plain = RpHowOf(p.Type, p.Rig);
        var ready = p.Out == 0 || Has(RpOutHow(p));
        void Pose(int pose) {
            var how = pose is 2 or 4 ? plain with { Kind = RpHoldKind.Dart, Pose = pose } : plain with { Pose = pose };
            var (held, lips) = RpSmokeHolds(how, pose);
            var both = Has(held) & Has(lips);
            if(pose == p.Pose) ready &= both;
        }
        Pose(p.Pose);
        if(p.Pack != null || p.Goal != null) ready &= Has(RpPluckOf(plain));
        // (the rest once it's in the hand)
        if(ready && arm.Weight >= 1) for(var pose = 0; pose < PropScene.SmokePoses; pose++) if(pose != p.Pose) Pose(pose);
        if(ready && arm.Weight >= 1) Has(RpOutHow(p));      // (and to be handed over)
        return ready;
    }

    private static bool rpGripsAtOnce;                     // (tests: no other thread)

    /// <summary>How one's held, and how it's held at the lips.</summary>
    internal static (RpHow Held, RpHow Lips) RpSmokeHolds(RpHow how, int pose) {
        var held = pose < 2 ? how with { Pose = 5 + pose } : how;
        // (deep between them: easy as it's only held, the hand flat to the face once it's there)
        if(pose == 3) return (how with { Pose = 9 }, held);
        return (held, pose is < 2 or 4 ? how with { Pose = pose == 4 ? 7 : 4 } : held);
    }
    internal static RpHow RpPluckOf(RpHow how) => how with { Kind = RpHoldKind.Dart, Pose = 8 };
}
