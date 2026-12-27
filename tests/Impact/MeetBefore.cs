using System;
using System.Numerics;

namespace GrabbySlappy.Tests;

/// <summary>Where two hands meet (HandHolding.cs, HoldPoses.cs, PairEmoteMotion.cs), as Before.cs has a slap.</summary>
internal static class MeetBefore {
    /// <summary>HandMeet's and Meet's.</summary>
    public static Vector3 Side(Vector3 meet, Vector3 shoulderA, float armA, Vector3 shoulderB, float armB) {
        float reachA = armA * 0.96f, reachB = armB * 0.96f;
        var between = shoulderB - shoulderA;
        if(between.Length() >= reachA + reachB) meet = shoulderA + between * (reachA / (reachA + reachB));
        else
            for(var i = 0; i < 12; i++) {
                var fromA = meet - shoulderA;
                if(fromA.Length() > reachA) meet = shoulderA + fromA * (reachA / fromA.Length());
                var fromB = meet - shoulderB;
                if(fromB.Length() > reachB) meet = shoulderB + fromB * (reachB / fromB.Length());
                if(Vector3.Distance(meet, shoulderA) <= reachA * 1.001f && Vector3.Distance(meet, shoulderB) <= reachB * 1.001f) break;
            }
        return meet;
    }

    /// <summary>FaceMeet's.</summary>
    public static Vector3 Face(Vector3 meet, Vector3 myShoulder, float myArm, Vector3 otherShoulder, float otherArm) {
        float reachA = myArm * 0.96f, reachB = otherArm * 0.96f;
        for(var i = 0; i < 12; i++) {
            var fromA = meet - myShoulder;
            if(fromA.Length() > reachA) meet = myShoulder + fromA * (reachA / fromA.Length());
            var fromB = meet - otherShoulder;
            if(fromB.Length() > reachB) meet = otherShoulder + fromB * (reachB / fromB.Length());
        }
        return meet;
    }

    /// <summary>The kiss's: only the one who offers the hand.</summary>
    public static Vector3 Offer(Vector3 center, Vector3 chest, float arm) {
        var offer = center - chest;
        return offer.Length() > arm ? chest + Vector3.Normalize(offer) * arm : center;
    }

    /// <summary>HandInHand.HandMeet's palm, from both shoulders.</summary>
    public static Vector3 Palm(bool lead, Vector3 shoulderA, float armA, Vector3 forwardA, int leaderSide, Vector3 shoulderB, float armB) {
        var x = shoulderB - shoulderA;
        x.Y = 0;
        var apart = x.Length();
        var mirrored = leaderSide == 0;
        x = apart > 0.05f ? x / apart : SlapBefore.SafeNormal(Vector3.Cross(forwardA, Vector3.UnitY) * (mirrored ? -1 : 1), Vector3.UnitX);
        var forward = SlapBefore.SafeNormal(Vector3.Cross(Vector3.UnitY, x) * (mirrored ? -1 : 1), Vector3.UnitZ);
        var arm = (armA + armB) / 2;
        var meet = shoulderA + x * apart * 0.55f;
        meet.Y = ((shoulderA.Y - 0.573f * armA) + (shoulderB.Y - 1.014f * armB)) / 2;
        meet += forward * 0.184f * arm;
        meet = Side(meet, shoulderA, armA, shoulderB, armB);
        Vector3 Pair(float px, float py, float pz) => x * px + Vector3.UnitY * py - forward * pz;
        return meet + (lead ? Pair(-0.0125f, -0.0067f, 0.044f) : Pair(0.0125f, 0.0067f, -0.044f)) * arm;
    }

    /// <summary>HandInHand.FaceMeet's palm.</summary>
    public static Vector3 FacePalm(Vector3 myShoulder, float myArm, Vector3 myForward, Vector3 otherShoulder, float otherArm) {
        var x = otherShoulder - myShoulder;
        x.Y = 0;
        var apart = x.Length();
        x = apart > 0.05f ? x / apart : SlapBefore.SafeNormal(new Vector3(myForward.X, 0, myForward.Z), Vector3.UnitZ);
        var meet = myShoulder + (otherShoulder - myShoulder) * (myArm / (myArm + otherArm));
        meet.Y = ((myShoulder.Y - 0.8f * myArm) + (otherShoulder.Y - 0.8f * otherArm)) / 2;
        meet = Face(meet, myShoulder, myArm, otherShoulder, otherArm);
        return meet - x * 0.045f * ((myArm + otherArm) / 2);
    }
}
