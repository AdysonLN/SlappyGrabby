using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace GrabbySlappy.Tests;

internal static unsafe partial class Program {
    /// <summary>Two hands that meet: beside the sums from before, then two people through the plugin.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Meetings() {
        var (side, face, offer, reached) = (0f, 0f, 0f, 0);
        for(var run = 0; run < 40000; run++) {
            var (a, armA, armB) = (Any() * Some(0, 60), Some(.2f, .9f), Some(.2f, .9f));
            // (touching, stretched out to each other and out of reach)
            var b = a + Any() * Some(0, 1.3f) * (armA + armB);
            var wish = Vector3.Lerp(a, b, Some(0, 1)) + Any() * Some(0, 1.2f);
            Vector3 Now(bool ordered) => Ape.Posing.BodyReach.SharedPoint(wish, a, armA * .96f, b, armB * .96f, ordered);
            var both = Now(false);
            side = MathF.Max(side, Vector3.Distance(both, MeetBefore.Side(wish, a, armA, b, armB)) * 1000);
            face = MathF.Max(face, Vector3.Distance(Now(true), MeetBefore.Face(wish, a, armA, b, armB)) * 1000);
            offer = MathF.Max(offer, Vector3.Distance(Ape.Posing.BodyReach.SharedPoint(wish, a, armA, a, armA, true), MeetBefore.Offer(wish, a, armA)) * 1000);
            if(Vector3.Distance(both, wish) > .001f) reached++;
        }
        Console.WriteLine($"     where two hands meet: side by side {side:0.0000} mm off, face to face {face:0.0000}, a hand offered {offer:0.0000}; {reached} of 40000 had to come nearer");
        Check("the spot both reach is where it was", side < .05f && face < .05f && offer < .05f && reached is > 5000 and < 39000, (side, face, offer, reached));

        // (...and through the plugin: two people, any way round, small and big)
        var (mine, theirs) = (new Skel(), new Skel());
        Draw(me.Address, mine);
        Draw(pal.Address, theirs);
        MethodInfo hands = How("HandInHand", "HandMeet"), faces = How("HandInHand", "FaceMeet"), shoulders = How("HoldPoses", "ShoulderNow");
        (Vector3, float, Vector3) Shoulder(nint who, int s) { object?[] args = [who, s, null, null, null, null]; return (bool)shoulders.Invoke(null, args)! ? ((Vector3)args[2]!, (float)args[3]!, (Vector3)args[4]!) : throw new InvalidOperationException("no shoulder"); }
        var (offHands, offFaces, together) = (0f, 0f, 0f);
        for(var run = 0; run < 2000; run++) {
            var (mySide, otherSide, mySize, otherSize) = (run & 1, run >> 1 & 1, Some(.55f, 1.5f), run % 5 == 0 ? 0 : Some(.55f, 1.5f));
            Put(mine, 0, .8f, 1); Put(mine, 1, .7f, 1);
            Copy(mine, theirs);
            if(otherSize == 0) otherSize = mySize;
            var at = new Vector3(100, 5, 80);
            mine.Stand(at, Quaternion.CreateFromAxisAngle(Vector3.UnitY, Some(-3, 3)), mySize);
            theirs.Stand(at + new Vector3(Some(-1.4f, 1.4f), Some(-.2f, .2f), Some(-1.4f, 1.4f)), Quaternion.CreateFromAxisAngle(Vector3.UnitY, Some(-3, 3)), otherSize);
            Of("Presence").GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
            var (myShoulder, myArm, myForward) = Shoulder(me.Address, mySide);
            var (otherShoulder, otherArm, otherForward) = Shoulder(pal.Address, otherSide);
            object?[] args = [me.Address, mySide, pal.Address, otherSide, null, null, null, null];
            object?[] back = [pal.Address, otherSide, me.Address, mySide, null, null, null, null];
            if(!(bool)hands.Invoke(null, args)! || !(bool)hands.Invoke(null, back)!) { Check("two people's hands meet", false); return; }
            var lead = (bool)args[7]!;
            var old = lead ? MeetBefore.Palm(true, myShoulder, myArm, myForward, mySide, otherShoulder, otherArm) : MeetBefore.Palm(false, otherShoulder, otherArm, otherForward, otherSide, myShoulder, myArm);
            offHands = MathF.Max(offHands, Vector3.Distance((Vector3)args[4]!, old) * 1000);
            // (each palm its own side of one spot: .092 of an arm apart, whichever's asked first)
            together = MathF.Max(together, MathF.Abs(Vector3.Distance((Vector3)args[4]!, (Vector3)back[4]!) / ((myArm + otherArm) / 2) - .0924f));
            object?[] facing = [me.Address, mySide, pal.Address, otherSide, null, null, null, null, null];
            faces.Invoke(null, facing);
            offFaces = MathF.Max(offFaces, Vector3.Distance((Vector3)facing[5]!, MeetBefore.FacePalm(myShoulder, myArm, myForward, otherShoulder, otherArm)) * 1000);
        }
        Console.WriteLine($"     two people's palms: hand in hand {offHands:0.000} mm off, both hands {offFaces:0.000} mm; from one palm to the other {together:0.0000} of an arm off");
        Check("two people's hands meet where they met", offHands < .1f && offFaces < .1f && together < .001f, (offHands, offFaces, together));
        // (somebody whose skeleton isn't to be made sense of: nobody's hand goes to the middle of the world)
        mine[First(0)] = (new(float.NaN, 0, 0), Quaternion.Identity);
        Check("no meeting with an arm that can't be read", !(bool)hands.Invoke(null, [me.Address, 0, pal.Address, 1, null, null, null, null])!);
    }
}
