using System;

namespace GrabbySlappy;

public sealed partial class Plugin {
    // Sample the hand that actually got posed. A selection can still be
    // waiting for an arm to become free or for a previous sign to lower.
    private SignExpression SignFaceFor(nint actor) {
        if(signArms.Count == 0) return default;
        signArms.TryGetValue((actor, 0), out var left);
        signArms.TryGetValue((actor, 1), out var right);
        if(left?.Posed != true) left = null;
        if(right?.Posed != true) right = null;
        var arm = (left?.FaceWeight ?? 0) > (right?.FaceWeight ?? 0) ? left : right;
        if(arm == null || arm.FaceWeight <= 0 || !SignAllowed(actor, arm.Choice.Kind)) return default;
        if(PairedSign(arm.Choice.Kind) && (left?.Choice.Kind != arm.Choice.Kind || right?.Choice.Kind != arm.Choice.Kind))
            return default;
        var expression = SignExpression.Sample(arm);
        if(arm.Choice.Kind == Gesture.CheekHook) {
            static float Pull(SignArm? a) => a is { Posed: true, Choice.Kind: Gesture.CheekHook }
                ? a.Travel * SmoothStep(a.FaceWeight) : 0;
            expression = expression with { PullLeft = Pull(left), PullRight = Pull(right) };
        }
        return expression;
    }

    internal readonly record struct SignExpression(Gesture Kind, float Weight, float Yaw, float Up,
        float Lids, float Smile, float Open, float Clearance, float Reach, float Curl, float Side) {
        public float PullLeft { get; init; }
        public float PullRight { get; init; }
        // (a prop's: RpFaces.cs)
        public bool Prop { get; init; }
        public float Pucker { get; init; }
        public float Hollow { get; init; }
        public float Swallow { get; init; }
        public float Wide { get; init; }                   // (eyes wide open; a lid down, each its own: RpJittery.cs)
        public float LidLeft { get; init; }
        public float LidRight { get; init; }
        public float Round { get; init; }                  // (the lips round something so thick - half of it, metres)
        public static SignExpression Sample(SignArm arm) {
            static float Ramp(float x) => SmoothStep(Math.Clamp(x, 0, 1));
            var kind = arm.Choice.Kind;
            var t = arm.Choice.Animate ? arm.Time : 0;
            var travel = arm.Travel;
            var drift = MathF.Sin(t * 1.36f);
            var glance = Ramp((MathF.Sin(t * 1.04f - .8f) - .32f) * 2f);
            // Open the lips before extending, withdraw before closing.
            SignExpression Pose(float yaw, float up, float lids, float smile, float open,
                float extend, float curl, float sway) {
                var progress = extend * arm.TongueWeight;
                var clearance = Ramp(progress / .42f);
                var reach = Ramp((progress - .45f) / .55f);
                var flex = reach * reach * reach;
                return new(kind, Ramp(arm.FaceWeight), yaw, up, lids, smile, open,
                    clearance, reach, flex * curl, flex * sway);
            }
            switch(kind) {
                case Gesture.CheekHook:
                    return Pose(.009f * drift, .012f * glance, .035f * travel, .18f,
                        .24f + .18f * travel, 0, 0, 0);
                case Gesture.MouthStroke:
                    var near = .5f - .5f * travel;
                    return Pose(.009f * drift, .012f * near - .018f * glance,
                        .025f + .06f * near, .12f, .32f + .59f * near,
                        .24f + .74f * near, .07f * travel, .052f * drift);
                case Gesture.LipV:
                    var lift = .5f + .5f * travel;
                    return Pose(.013f * drift, .014f * travel, .025f + .05f * lift,
                        .62f, .45f + .32f * lift, .73f + .27f * lift,
                        .11f * travel, .058f * drift);
                case Gesture.LipTease:
                    // Keep the jaw and fingertip steady while the expression softens.
                    return Pose(.009f * drift, -.009f * glance, .02f + .035f * glance,
                        .68f + .08f * travel, .17f + .025f * drift, .60f + .085f * travel,
                        .055f + .035f * drift, .022f * travel);
                case Gesture.InAndOut:
                    var beat = .5f + .5f * travel;
                    return Pose(.011f * drift, .01f * beat - .018f * glance, .02f + .045f * beat,
                        .72f + .28f * beat, .05f + .22f * beat,
                        (.55f + .36f * beat) * glance, .1f * beat, .085f * drift);
                default: return default;
            }
        }
    }

    internal static class SignFaceLayers {
        // Keep the game's gaze. Only the light lid accent and normal blinks
        // should move the eyelids, even at the strongest point in the gesture.
        private static FaceDelta[] Expression(FaceDelta[] pose) => Array.FindAll(pose,
            d => PreviewRegion(d.Bone) is FaceRegion.Brows or FaceRegion.Cheeks);
        public static readonly FaceDelta[] Relaxed = Expression(FaceGiverLidded);
        public static readonly FaceDelta[] Smirk = Expression(FaceSmirk);
        public static readonly FaceDelta[] Smile = IdleLips(.25f, .92f);
    }
}
