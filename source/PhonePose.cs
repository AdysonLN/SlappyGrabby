using System;

namespace GrabbySlappy;

/// <summary>How the phone's held - one of these for each mode (Selfie, Back, Me), set apart: the arm, the hand, the phone
/// in it, the head and eyes. Seen is the pose sent to pairs during a selfie.</summary>
[Serializable]
public sealed class PhonePose {
    // where it's held: Me - the spot (from the head), brought in / out by Distance; Selfie - out from the face point
    // (HoldUp / HoldForward), as far as the arm reaches stretched as set. Back uses BackOut for the reach.
    public float MeX = 0.133f, MeY = 0.157f, MeZ = 0.301f, Distance = 0.82f;
    public float HoldUp, HoldForward, Reach = 0.29f, ArmStretch = 0.89f, BackOut = 0.35f;
    // "Others see" only: the phone moved this much from where your selfie has it (side: + your left)
    public float ShiftX, ShiftY, ShiftZ;
    // the phone in the hand
    public float PalmOut = 0.069f, Along = 0.026f, Across = 0.015f, Pitch = 5f, Yaw = 18f, Roll = 68f;
    // the hand and arm
    public float HandTilt = 33f, HandRoll = -102f, WristBack = -0.1f, ElbowOut = 2f, ElbowDown = 2f, ElbowBack = 2f;
    public float FingerBend = 3f, ThumbBend = 1.1f, ThumbAcross = -1f, ShoulderShare = 0.3f, ShoulderMost = 31f;
    // the wrist alone: the hand (fingers, phone) turned at the wrist - the arm left exactly where it is
    public float WristBend, WristSide, WristTwist;
    // the upper arm / forearm twisted round its own length - that bone alone (its skin): what's below it stays put
    public float UpperTwist, ForeTwist;
    // the head and eyes
    public bool Look = true, Eyes = true;
    public float ChestShare = 0.12f, NeckShare = 0.5f, LookMost = 93f, EyesUp = -0.05f, EyesForward = -0.05f, EyesMost = 28f;

    public PhonePose Copy() => (PhonePose)MemberwiseClone();

    // (sent to pairs: they pose your arm as you set "Me" - not with their own settings. The order only ever grows at the
    // end: an older plugin reads what it knows)
    public float[] ToSync() => new[] {
        HoldUp, HoldForward, Reach, ArmStretch, PalmOut, Along, Across, Pitch, Yaw, Roll,
        HandTilt, HandRoll, WristBack, ElbowOut, ElbowDown, ElbowBack, FingerBend, ThumbBend, ThumbAcross, ShoulderShare, ShoulderMost,
        Look ? 1 : 0, Eyes ? 1 : 0, ChestShare, NeckShare, LookMost, EyesUp, EyesForward, EyesMost,
        WristBend, WristSide, WristTwist, UpperTwist, ForeTwist,
    };

    public static PhonePose FromSync(float[] v, PhonePose fallback) {
        var p = fallback.Copy();
        float At(int i, float was, float low, float high) => i < v.Length && float.IsFinite(v[i]) ? Math.Clamp(v[i], low, high) : was;
        p.HoldUp = At(0, p.HoldUp, -1, 1); p.HoldForward = At(1, p.HoldForward, -1, 1); p.Reach = At(2, p.Reach, 0, 2);
        p.ArmStretch = At(3, p.ArmStretch, 0, 1.5f); p.PalmOut = At(4, p.PalmOut, -0.5f, 0.5f); p.Along = At(5, p.Along, -0.5f, 0.5f);
        p.Across = At(6, p.Across, -0.5f, 0.5f); p.Pitch = At(7, p.Pitch, -180, 180); p.Yaw = At(8, p.Yaw, -180, 180); p.Roll = At(9, p.Roll, -180, 180);
        p.HandTilt = At(10, p.HandTilt, -180, 180); p.HandRoll = At(11, p.HandRoll, -180, 180); p.WristBack = At(12, p.WristBack, -2, 2);
        p.ElbowOut = At(13, p.ElbowOut, -10, 10); p.ElbowDown = At(14, p.ElbowDown, -10, 10); p.ElbowBack = At(15, p.ElbowBack, -10, 10);
        p.FingerBend = At(16, p.FingerBend, -10, 10); p.ThumbBend = At(17, p.ThumbBend, -10, 10); p.ThumbAcross = At(18, p.ThumbAcross, -10, 10);
        p.ShoulderShare = At(19, p.ShoulderShare, 0, 1); p.ShoulderMost = At(20, p.ShoulderMost, 0, 90);
        p.Look = At(21, p.Look ? 1 : 0, 0, 1) > 0.5f; p.Eyes = At(22, p.Eyes ? 1 : 0, 0, 1) > 0.5f;
        p.ChestShare = At(23, p.ChestShare, 0, 1); p.NeckShare = At(24, p.NeckShare, 0, 1); p.LookMost = At(25, p.LookMost, 0, 180);
        p.EyesUp = At(26, p.EyesUp, -1, 1); p.EyesForward = At(27, p.EyesForward, -1, 1); p.EyesMost = At(28, p.EyesMost, 0, 90);
        p.WristBend = At(29, 0, -180, 180); p.WristSide = At(30, 0, -180, 180); p.WristTwist = At(31, 0, -180, 180);
        p.UpperTwist = At(32, 0, -180, 180); p.ForeTwist = At(33, 0, -180, 180);   // (an older plugin: not sent - none)
        return p;
    }

    // each mode's defaults (as they were tuned)
    // Keep the original packet baselines. Older clients reconstruct a sparse
    // packet against these values, even after the local presets change.
    internal static PhonePose WireMe() => new() {
        MeX = 0.315f, MeY = -0.138f, MeZ = 0.558f, Distance = 0.63f, HoldUp = 0f, HoldForward = -0.072f, Reach = 0.29f,
        ArmStretch = 0.89f, BackOut = 0.03f, PalmOut = 0.033f, Along = 0.037f, Across = 0.017f, Pitch = -20f, Yaw = 1f,
        Roll = 72f, HandTilt = 12f, HandRoll = -80f, WristBack = 0.05f, ElbowOut = 5f, ElbowDown = 0.72f,
        ElbowBack = 1.74f, FingerBend = 3f, ThumbBend = 1.1f, ThumbAcross = -1f, ShoulderShare = 0.29f,
        ShoulderMost = 31f, Look = false, Eyes = false, ChestShare = 0.12f, NeckShare = 0.5f, LookMost = 93f,
        EyesUp = -0.05f, EyesForward = -0.05f, EyesMost = 28f,
    };

    // "Others see" - how pairs see the phone held from a selfie
    internal static PhonePose WireSeen() => new() {
        MeX = 0.133f, MeY = 0.157f, MeZ = 0.301f, Distance = 0.82f, HoldUp = 0.053f, HoldForward = 0f, Reach = 0.29f,
        ArmStretch = 0.66f, BackOut = 0.03f, PalmOut = 0.032f, Along = 0.026f, Across = 0.015f, Pitch = 6f, Yaw = 18f,
        Roll = 68f, HandTilt = -10f, HandRoll = -35f, WristBack = 0.004f, ElbowOut = 5f, ElbowDown = 2f,
        ElbowBack = 2f, FingerBend = 3f, ThumbBend = 1.1f, ThumbAcross = -1f, ShoulderShare = 0.3f, ShoulderMost = 30f,
        WristBend = -16f, WristSide = -64f, WristTwist = 27f, UpperTwist = -34f, ForeTwist = -51f,
        Look = true, Eyes = true, ChestShare = 0.2f, NeckShare = 0.5f, LookMost = 93f, EyesUp = -0.05f,
        EyesForward = -0.05f, EyesMost = 28f,
    };

    private static PhonePose OldSelfie() => new() {
        MeX = 0.133f, MeY = 0.157f, MeZ = 0.301f, Distance = 0.82f, HoldUp = 0.053f, HoldForward = 0f, Reach = 0.29f,
        ArmStretch = 0.9f, BackOut = 0.03f, PalmOut = 0.037f, Along = 0.026f, Across = 0.015f, Pitch = 6f, Yaw = 18f,
        Roll = 68f, HandTilt = -34f, HandRoll = -180f, WristBack = 0.182f, ElbowOut = 5f, ElbowDown = 2f,
        ElbowBack = 2f, FingerBend = 3f, ThumbBend = 1.1f, ThumbAcross = -1f, ShoulderShare = 0.3f, ShoulderMost = 30f,
        Look = true, Eyes = true, ChestShare = 0.2f, NeckShare = 0.5f, LookMost = 93f, EyesUp = -0.05f,
        EyesForward = -0.05f, EyesMost = 28f,
    };

    // the toy remote's (RemoteToy.cs): held low in front of the chest, the screen up toward the face, looked at - as you'd
    // hold a phone you're using
    public static PhonePose RemoteDefault() => new() {
        MeX = 0.10f, MeY = -0.36f, MeZ = 0.30f, Distance = 1f, HoldUp = 0f, HoldForward = 0.05f, Reach = 0.29f,
        ArmStretch = 0.89f, BackOut = 0.03f, PalmOut = 0.033f, Along = 0.037f, Across = 0.017f, Pitch = -20f, Yaw = 1f,
        Roll = 72f, HandTilt = 12f, HandRoll = -80f, WristBack = 0.05f, ElbowOut = 1f, ElbowDown = 3f,
        ElbowBack = 1f, FingerBend = 3f, ThumbBend = 1.1f, ThumbAcross = -1f, ShoulderShare = 0.1f,
        ShoulderMost = 20f, Look = true, Eyes = true, ChestShare = 0.12f, NeckShare = 0.6f, LookMost = 93f,
        EyesUp = -0.05f, EyesForward = -0.05f, EyesMost = 28f,
    };

    private static PhonePose OldBack() => new() {
        MeX = 0.133f, MeY = 0.157f, MeZ = 0.301f, Distance = 0.82f, HoldUp = 0f, HoldForward = 0.4f, Reach = 0.29f,
        ArmStretch = 0.9f, BackOut = 0.35f, PalmOut = 0.084f, Along = 0.053f, Across = -0.002f, Pitch = 35f, Yaw = 34f,
        Roll = 68f, HandTilt = -7f, HandRoll = -1f, WristBack = 0.088f, ElbowOut = 0.29f, ElbowDown = 0.17f,
        ElbowBack = 0.12f, FingerBend = 3f, ThumbBend = 3.07f, ThumbAcross = -1f, ShoulderShare = 0.49f,
        ShoulderMost = 31f, Look = false, Eyes = false, ChestShare = 0.12f, NeckShare = 0.5f, LookMost = 93f,
        EyesUp = -0.05f, EyesForward = -0.05f, EyesMost = 28f,
    };

    // Fingers run diagonally across the back. Counter-roll the case to keep
    // the screen upright, and leave the wrist and forearm free for the IK.
    private static PhonePose Portrait(bool selfie) => new() {
        MeX = .18f, MeY = -.11f, MeZ = .37f, Distance = 1,
        HoldUp = selfie ? .054f : 0, HoldForward = .078f, ArmStretch = .88f, BackOut = .37f,
        PalmOut = .016f, Along = .034f, Across = .005f, Pitch = 0, Yaw = 0, Roll = 38,
        HandTilt = 0, HandRoll = -38, WristBack = 0, ElbowOut = .58f, ElbowDown = 1,
        ElbowBack = .15f, FingerBend = 1, ThumbBend = 1, ThumbAcross = 0,
        ShoulderShare = selfie ? .34f : .38f, ShoulderMost = selfie ? 22 : 34, Look = selfie, Eyes = selfie,
        ChestShare = selfie ? .16f : .07f, NeckShare = selfie ? .49f : .32f, LookMost = selfie ? 58 : 48, EyesUp = .055f,
        EyesForward = .078f, EyesMost = selfie ? 48 : 26
    };
    internal static void UpgradeShoulder(PhonePose p) {
        if(p.ShoulderShare != .59f || p.ShoulderMost != 43) return;   // (set by hand: left as set)
        var defaults = SelfieDefault();
        p.ShoulderShare = defaults.ShoulderShare;
        p.ShoulderMost = defaults.ShoulderMost;
    }
    internal static void UpgradeTracking(PhonePose p) {
        var defaults = SelfieDefault();
        if(p.ShoulderShare == .38f && p.ShoulderMost == 34) {
            p.ShoulderShare = defaults.ShoulderShare;
            p.ShoulderMost = defaults.ShoulderMost;
        }
        if(p.ChestShare == .07f && p.NeckShare == .32f && p.LookMost == 48) {
            p.ChestShare = defaults.ChestShare;
            p.NeckShare = defaults.NeckShare;
            p.LookMost = defaults.LookMost;
        }
        if(p.EyesMost == 26) p.EyesMost = defaults.EyesMost;
    }
    public static PhonePose SelfieDefault() => Portrait(true);
    public static PhonePose SeenDefault() => Portrait(true);
    public static PhonePose MeDefault() => Portrait(false);
    public static PhonePose BackDefault() => Portrait(false);

    internal static void Upgrade(Settings c) {
        // Keep custom holds intact, including their grip calibration.
        static PhonePose Replace(PhonePose current, PhonePose old, PhonePose next) {
            if(!current.ToSync().AsSpan().SequenceEqual(old.ToSync())) return current;
            if(current.MeX != old.MeX || current.MeY != old.MeY || current.MeZ != old.MeZ || current.Distance != old.Distance) {
                next.MeX = current.MeX; next.MeY = current.MeY; next.MeZ = current.MeZ; next.Distance = current.Distance;
            }
            if(current.BackOut != old.BackOut) next.BackOut = current.BackOut;
            next.ShiftX = current.ShiftX; next.ShiftY = current.ShiftY; next.ShiftZ = current.ShiftZ;
            return next;
        }
        c.PhoneMe = Replace(c.PhoneMe, WireMe(), MeDefault());
        c.PhoneSeen = Replace(c.PhoneSeen, WireSeen(), SeenDefault());
        c.PhoneSelfie = Replace(c.PhoneSelfie, OldSelfie(), SelfieDefault());
        c.PhoneBack = Replace(c.PhoneBack, OldBack(), BackDefault());
        if(c.PhoneCamUp == .297f && c.PhoneCamHeight == -.274f) c.PhoneCamUp = c.PhoneCamHeight = 0;
        if(c.PhoneCamSide == -.138f) c.PhoneCamSide = 0;
        if(c.PhoneSitDown == .2f) c.PhoneSitDown = 0;
        if(c.PhoneSelfieUp == 74) c.PhoneSelfieUp = 84;
        if(c.PhoneSelfieDown == 60) c.PhoneSelfieDown = 82;
        if(c.PhoneSelfieRight == 15) c.PhoneSelfieRight = 42;
        if(c.PhoneFovMost == .78f) c.PhoneFovMost = 1.35f;
        if(c.PhoneFovStart == .78f) c.PhoneFovStart = .92f;
    }

    /// <summary>(Settings from before the modes had their own) the one set there was.</summary>
    public static PhonePose FromOld(Settings c) => new() {
        MeX = c.PhoneMeX, MeY = c.PhoneMeY, MeZ = c.PhoneMeZ, Distance = c.PhoneDistance,
        HoldUp = c.PhoneHoldUp, HoldForward = c.PhoneHoldForward, Reach = c.PhoneReach, ArmStretch = c.PhoneArmStretch, BackOut = c.PhoneBackOut,
        PalmOut = c.PhonePalmOut, Along = c.PhoneAlong, Across = c.PhoneAcross, Pitch = c.PhonePitch, Yaw = c.PhoneYaw, Roll = c.PhoneRoll,
        HandTilt = c.PhoneHandTilt, HandRoll = c.PhoneHandRoll, WristBack = c.PhoneWristBack,
        ElbowOut = c.PhoneElbowOut, ElbowDown = c.PhoneElbowDown, ElbowBack = c.PhoneElbowBack,
        FingerBend = c.PhoneFingerBend, ThumbBend = c.PhoneThumbBend, ThumbAcross = c.PhoneThumbAcross,
        ShoulderShare = c.PhoneShoulderShare, ShoulderMost = c.PhoneShoulderMost,
        Look = c.PhoneLook, Eyes = c.PhoneEyes, ChestShare = c.PhoneChestShare, NeckShare = c.PhoneNeckShare, LookMost = c.PhoneLookMost,
        EyesUp = c.PhoneEyesUp, EyesForward = c.PhoneEyesForward, EyesMost = c.PhoneEyesMost,
    };
}
