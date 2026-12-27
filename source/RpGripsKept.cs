using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using SlappyProps;

namespace GrabbySlappy;

// How a hand holds something is looked for - a pack, a cigarette between the fingertips: thousands of ways the fingers could
// be, ten thousandths of a second each. Once for a hand and a thing, on another thread; kept from then on.
// (atOnce: a test's, no other thread - each is worked out where it's asked for.)
internal sealed class Grips(bool atOnce = false) {
    private sealed class Kept {
        public RpHow How;
        public required RpHandForm Hand;
        public float Palm, Size, Spot;
        public volatile RpGripped? Grip;
        public long Used;
        public void Make(System.Threading.CancellationToken _) => Grip ??= Made(How, Hand, Palm, Size, Spot);
        public bool For(in RpHow how, RpHandForm hand, float palm, float size, float spot) => How == how && MathF.Abs(Size - size) < .005f * size &&
            MathF.Abs(Palm - palm) <= .01f * palm && MathF.Abs(Spot - spot) < 1e-5f && (ReferenceEquals(Hand, hand) || Hand.Like(hand));
    }

    private const int Most = 160;                          // (kept at once: those of a good dozen hands)
    private readonly List<Kept> all = new();               // (the lock too)
    private Task work = Task.CompletedTask;                // (one after another: never a burst of them)
    private long used;

    private Kept? Known(in RpHow how, RpHandForm hand, float palm, float size, float spot) {
        lock(all) {
            foreach(var kept in all) if(kept.For(how, hand, palm, size, spot)) { kept.Used = ++used; return kept; }
            return null;
        }
    }

    private Kept Add(in RpHow how, RpHandForm hand, float palm, float size, float spot) {
        lock(all) {
            if(all.Count >= Most) {
                var oldest = 0;
                for(var i = 1; i < all.Count; i++) if(all[i].Used < all[oldest].Used) oldest = i;
                all.RemoveAt(oldest);
            }
            var kept = new Kept { How = how, Hand = hand, Palm = palm, Size = size, Spot = spot, Used = ++used };
            all.Add(kept);
            return kept;
        }
    }

    /// <summary>How that hand holds that: as kept - or worked out here and now.</summary>
    internal RpGripped For(in RpHow how, RpHandForm hand, float palm, float size, float spot) {
        palm = MathF.Max(palm, .01f);
        var kept = Known(how, hand, palm, size, spot);
        if(kept?.Grip is { } known) return known;
        kept ??= Add(how, hand, palm, size, spot);
        return kept.Grip = Made(how, hand, palm, size, spot);
    }

    /// <summary>Worked out - or a plain one, where that goes wrong: it'd go wrong again, the same way.</summary>
    private static RpGripped Made(in RpHow how, RpHandForm hand, float palm, float size, float spot) {
        try {
            if(RpGripWork(how, hand, palm, size, spot) is { } found) return found;   // (null: no way was any good - a hand that can't be measured)
            Log.Warning($"[props] no grip found ({how.Kind}): a plain one");
        } catch(Exception ex) { Log.Warning(ex, $"[props] a grip couldn't be worked out ({how.Kind}): a plain one"); }
        // (never none: what's to be held would wait for it for good. A hand even that doesn't go with: as on any other)
        try { return Plain(how, hand, palm, size, spot); } catch(Exception) { return Plain(how, new RpHandForm(), palm, size, spot); }
    }

    /// <summary>A hold with nothing looked for: what's held from under lies on the open palm, round all else the hand's half closed.</summary>
    private static RpGripped Plain(in RpHow how, RpHandForm hand, float palm, float size, float spot) {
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
    internal bool Ready(RpHow how, RpHandForm hand, float palm, float size, float spot) => atOnce || WhenReady(how, hand, palm, size, spot) != null;

    /// <summary>The grip itself, without a second lookup or a solve in the frame. Null: ask again next frame.</summary>
    internal RpGripped? WhenReady(RpHow how, RpHandForm hand, float palm, float size, float spot) {
        if(atOnce) return For(how, hand, palm, size, spot);
        palm = MathF.Max(palm, .01f);
        if(Known(how, hand, palm, size, spot) is { } kept) return kept.Grip;
        kept = Add(how, hand, palm, size, spot);
        lock(all) work = Background.Run("grips", kept.Make, work);
        return null;
    }

    /// <summary>The one after <paramref name="now"/>. Null: it isn't there yet, go on with that. Worked out in the frame only for a hand with nothing to go on with.</summary>
    internal RpGripped? Next(RpGripped? now, in RpHow how, RpHandForm hand, float palm, float size, float spot) => now == null ? For(how, hand, palm, size, spot) : WhenReady(how, hand, palm, size, spot);

    /// <summary>The ways a prop's held that are needed now. A cigarette's in every pose come along: held another way, that's there too.</summary>
    /// <param name="arm">how long that hand's arm is (metres, as its palm)</param>
    /// <param name="held">it's in the hand by now</param>
    internal bool Ready(Prop p, RpHandForm hand, float palm, float arm, bool held) {
        var spot = p.Rig.Anchor.Z;
        bool Has(RpHow how) => Ready(how, hand, palm, p.Size, spot);
        if(p.Rig.Kind != "smoke") {
            var round = p.Grasp > 0 || p.Pose > 0 ? RpHowOf(p.Type, p.Rig) : RpHowOf(p);
            var all = Has(RpHowOf(p)) & Has(round) & Has(RpNearNeck(p, round, arm).How);
            // (by its top: there too, once it's in the hand)
            if(all && held && p.Rig.Kind == "drink" && p.AsGripped == null && TopHold.Of(p.Type, p.Rig) != null) for(var pose = 1; pose < 3; pose++) if(pose != p.Grasp) Has(RpTopHow(p) with { Pose = pose });
            // (still in its six: by its neck first)
            if(p.Pack != null && RpNeckHow(p) is { } neck) all &= Has(neck);
            return all;
        }
        var plain = RpHowOf(p.Type, p.Rig);
        var ready = p.Out == 0 || Has(RpOutHow(p));
        void Pose(int pose) {
            var how = pose is 2 or 4 ? plain with { Kind = RpHoldKind.Dart, Pose = pose } : plain with { Pose = pose };
            var (carried, lips) = RpSmokeHolds(how, pose);
            var both = Has(carried) & Has(lips);
            if(pose == p.Pose) ready &= both;
        }
        Pose(p.Pose);
        if(p.Pack != null || p.Goal != null) ready &= Has(RpPluckOf(plain));
        // (the rest once it's in the hand)
        if(ready && held) for(var pose = 0; pose < PropScene.SmokePoses; pose++) if(pose != p.Pose) Pose(pose);
        if(ready && held) Has(RpOutHow(p));      // (and to be handed over)
        return ready;
    }
}
