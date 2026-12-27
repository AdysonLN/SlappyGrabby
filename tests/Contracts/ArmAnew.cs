using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using Ape;

namespace GrabbySlappy.Tests;

/// <summary>A hand that takes hold anew ends as if it was the first hold there is, whatever the same hand held before: the plugin's own ArmWork, asked
/// a question at a time, on a made-up body (a trunk, hips, a head and two arms) that breathes.</summary>
internal static class ArmAnew {
    private const int Side = 1, Questions = 60;   // (the right hand; so many till it's read)
    private const float Sways = 0.15f;   // (radians)

    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var body = Made();
        // (at the shoulder, where a finger now and then has nothing under it: whether it has is looked at every few frames)
        (string Bone, Vector3 At, Vector3 Off, Vector3 Fingers)[] spots = [
            ("j_ude_a_l", new(0.17f, 1.29f, 0), new(-0.5f, 0.3f, 1), new(0.6f, 0.46f, -0.4f)), ("j_sebo_c", new(0.1f, 1.33f, 0), new(0, 1, 0.5f), new(0, 0, -1)),
        ];
        var held = 0;
        foreach(var on in spots) {
            var first = Hold(body, on, default, 0);
            if(first is not { } wanted) { wrong.Add($"no arm at {on.Bone}"); continue; }
            held++;
            foreach(var before in spots) for(var questions = 5; questions <= 12; questions++) {
                if(Hold(body, on, before, questions) is not { } again) { wrong.Add($"no arm at {on.Bone} after one at {before.Bone}"); continue; }
                float turned = 2 * MathF.Acos(MathF.Min(1, MathF.Abs(Quaternion.Dot(wanted.Hand, again.Hand)))) * 180 / MathF.PI, bent = 0;
                for(var f = 0; f < 5; f++) bent = MathF.Max(bent, Vector2.Distance(wanted.Grip[f], again.Grip[f]));
                if(turned > 0.1f || bent > 0.1f) wrong.Add($"at {on.Bone} after {questions} questions at {before.Bone}: the hand {turned:0.0} degrees off, a finger {bent:0.0}");
            }
        }
        check("a hand taken anew ends as the first one does", wrong, $"{held} spots, each after {spots.Length * 8} other holds");
        Grasp(body, check);
    }

    private delegate ArmProgress ShowGrasp(in ArmFrame frame, in Matrix4x4 metres, bool otherToCome, float share, Vector3 facing, in GraspOpening opening, float depth, float deepest, float dt);
    private delegate ArmProgress ShowTold(in ArmFrame frame, Matrix4x4[] model, in Matrix4x4 metres, float share, in GraspOpening opening, float depth, float deepest, float dt, int queries);

    private static void Grasp(BodyData body, Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Headless.Start();
        var rest = body.Bones.ToArray().Select(b => b.Reference).ToArray();
        var model = (Matrix4x4[])rest.Clone();
        var rigs = new ArmRig[] { new(body, true), new(body, false) };
        var made = Headless.New("ArmBody", ("Data", body), ("Rigs", rigs), ("Rest", rest), ("Model", model));
        var scene = Headless.New("ArmScene", ("mine", made), ("on", (nint)1));
        ((System.Collections.IDictionary)h.Get("arms.armScenes")!)[(nint)1] = scene;
        var hands = (Array)h.Get("arms.graspHands")!;
        (object, object, GraspTube, ShowGrasp) Take(bool finger = false, object? again = null) {
            var next = again ?? Headless.New("HandHold", ("Actor", (nint)1), ("Stroking", true), ("Finger", finger));
            h.Call("arms.PrepareGrasp", Side, next, true);
            var prepared = hands.GetValue(Side)!;
            return (next, prepared, (GraspTube)Of(prepared, "Tube")!, prepared.GetType().GetMethod("Show", Headless.Any)!.CreateDelegate<ShowGrasp>(prepared));
        }
        var (hold, hand, tube, show) = Take();
        object? Sent(object one, int count) {
            var sync = Headless.Kind("ArmSync")!;
            var text = new StringBuilder("{\"s\":1");
            sync.GetMethod("Write", Headless.Any)!.Invoke(null, [text, one]);
            using var sent = JsonDocument.Parse(text.Append('}').ToString());
            var size = sent.RootElement.TryGetProperty("ng", out var numbers) ? numbers.GetArrayLength() : -1;
            if(size != count) wrong.Add($"sent ng of length {size}, expected {count}");
            var read = sync.GetMethod("Read", Headless.Any)!.Invoke(null, [sent.RootElement])!;
            return Of(read, "Item3");
        }
        var waiting = Sent(hold, 0);
        if(waiting == null || waiting != Headless.HandValue(hold, "GraspTold")) wrong.Add("the pair missed the wait for a grip");
        // An empty grip on an ordinary hold still means nothing, even on the same part.
        var zone = Wire.Zone("Penis");
        Wire.Hear(h, Wire.PalUid, $$"""{"v":1,"h":[{"s":0,"z":{{zone}},"to":"self","ng":[]},{"s":1,"z":{{zone}},"to":"self","st":1,"ng":[]}]}""");
        var remote = ((System.Collections.IDictionary)h.Get("remotes")!)[Wire.PalUid]!;
        var wanted = (Array)Headless.PairValue(remote, "Wanted")!;
        if(wanted.GetValue(0) is not { } plainHold || Of(plainHold, "Grasp") != null) wrong.Add("an empty grip changed an ordinary hold");
        if(wanted.GetValue(1) is not { } stroke || Of(stroke, "Grasp") != waiting) wrong.Add("the pair's stroke didn't wait for its grip");

        var frame = rigs[Side].Read(rest, Matrix4x4.Identity);
        var wrist = Array.FindIndex(body.Bones.ToArray(), b => b.Name == "j_te_r");
        ArmProgress Draw(float at = .45f, float away = 0, bool missing = false, float dt = 1 / 60f, Vector3 facing = default) {
            rest.CopyTo(model, 0);
            tube.Clear();
            if(missing) return show(default, Matrix4x4.Identity, false, 0, facing, default, 0, 0, dt);
            tube.Add(new(0, .86f, .1f + away), .018f);
            tube.Add(new(0, .9f, .28f + away), .018f);
            return show(frame, Matrix4x4.Identity, false, at, facing, default, 0, 0, dt);
        }

        // Release while the arm is still on its way, even if the ordinary blend has run out.
        for(var i = 0; i < 120 && Vector3.Distance(model[wrist].Translation, rest[wrist].Translation) < .03f; i++) Draw();
        if(Of(hand, "State") is not ArmState.Held || model[wrist] == rest[wrist]) wrong.Add("never reached out");
        Headless.Set(hold, "Releasing", true);
        if(Draw() != ArmProgress.Moving || Headless.HandValue(hold, "Grasp") is not true) wrong.Add("dropped on the way back");
        for(var i = 0; i < 120 && Draw() != ArmProgress.Home; i++) { }
        if(!model.AsSpan().SequenceEqual(rest) || Headless.HandValue(hold, "Grasp") != null) wrong.Add("didn't finish at home");

        Headless.Set(hold, "Releasing", false);
        for(var i = 0; i < 300; i++) Draw();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for(var i = 0; i < 60; i++) Draw();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if(bytes != 0) wrong.Add($"{bytes} bytes in a second at rest");
        var last = (Matrix4x4[])model.Clone();
        if(Draw(away: 1) != ArmProgress.Moving || Of(hand, "State") is not ArmState.Lost || !model.AsSpan().SequenceEqual(last))
            wrong.Add("a frame out of reach changed the arm");
        Draw();
        if(Of(hand, "State") is not ArmState.Held || Headless.HandValue(hold, "GraspTold") is not { } words) wrong.Add("didn't take hold again");
        else {
            var value = (GraspTold)Of(words, "Value")!;
            var contact = value.Hold;
            var (centre, axis, _) = tube.At(.45f);
            // A pair has just the bones and the last message while the stroke runs on here.
            var read = Sent(hold, 24);
            var pair = Headless.New("HandHold", ("Stroking", true), ("GraspTold", waiting));
            var rig = new ArmRig(new BodyData(body.Bones.ToArray(), [], [], [], []), false);
            var theirs = rig.Read(rest, Matrix4x4.Identity);
            var side = Headless.New("ToldSide", ("rig", rig));
            ShowTold Receive(object next) {
                Do(side, "PrepareGrasp", next);
                var received = Of(side, "Grasp")!;
                var shaft = (GraspTube)Of(received, "Tube")!;
                shaft.Clear();
                shaft.Add(new(0, .86f, .1f), .018f);
                shaft.Add(new(0, .9f, .28f), .018f);
                return received.GetType().GetMethod("Show", Headless.Any)!.CreateDelegate<ShowTold>(received);
            }
            var change = Headless.Kind("ToldGrip")!.GetMethod("Replaced", Headless.Any)!;
            GraspTold Turn(float around) => value with { Setting = value.Setting with { Around = around } };
            if(change.Invoke(null, [Turn(179), Turn(-179)]) is not false || change.Invoke(null, [Turn(179), Turn(-140)]) is not true)
                wrong.Add("the pair missed a change of grip across half a turn");
            var draw = Receive(pair);
            var copy = (Matrix4x4[])rest.Clone();
            ArmProgress Pair(float at = .45f, bool missing = false) {
                rest.CopyTo(copy, 0);
                return draw(missing ? default : theirs, copy, Matrix4x4.Identity, at, default, 0, 0, 1 / 60f, 250);
            }
            // Until the next message nothing reaches, even when the ordinary blend has advanced.
            Headless.Set(pair, "Weight", 1f);
            if(Pair() != ArmProgress.Moving || !copy.AsSpan().SequenceEqual(rest) || Headless.HandValue(pair, "Weight") is not 0f)
                wrong.Add("the pair started a plain reach before the grip arrived");
            Headless.Set(pair, "GraspTold", read);
            if(Pair() != ArmProgress.Moving) wrong.Add("the pair skipped the reach");
            for(var i = 0; i < 240 && Pair() != ArmProgress.There; i++) { }
            if(Vector3.Distance(Vector3.Transform(contact, copy[wrist]), Vector3.Transform(contact, model[wrist])) > .001f)
                wrong.Add("the same words put the pair's hand elsewhere");
            before = GC.GetAllocatedBytesForCurrentThread();
            for(var i = 0; i < 60; i++) Pair();
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if(bytes != 0) wrong.Add($"{bytes} bytes in a second of a told grasp");
            // Same words, another hold on that side. The wrist starts near the old grip, far from the animation.
            copy.CopyTo(last, 0);
            pair = Headless.New("HandHold", ("Stroking", true), ("GraspTold", waiting));
            draw = Receive(pair);
            if(Pair() != ArmProgress.Moving || !copy.AsSpan().SequenceEqual(last)) wrong.Add("the pair dropped the arm while waiting for the next grip");
            Headless.Set(pair, "GraspTold", read);
            var over = Pair(.65f);
            if(Vector3.Distance(copy[wrist].Translation, last[wrist].Translation) > .03f) wrong.Add("the pair's new hold jumped back to the animation");
            for(var i = 0; i < 240 && over != ArmProgress.There; i++) over = Pair(.65f);
            if(over != ArmProgress.There || Headless.HandValue(pair, "Grasp") is not true || Vector3.Distance(copy[wrist].Translation, last[wrist].Translation) < .02f)
                wrong.Add("the pair never reached the new grip");
            // Let go and take hold again before the ordinary fade is over.
            bool TakesOver(object? next) => h.Call("arms.TakesOverGrasp", pair, next) is true;
            if(TakesOver(read)) wrong.Add("the pair started the same hold over while still holding");
            Headless.Set(pair, "Releasing", true);
            if(Pair(.65f) != ArmProgress.Moving || !TakesOver(waiting) || !TakesOver(read) || TakesOver(null))
                wrong.Add("on the way back only another grasp should take over at once");
            copy.CopyTo(last, 0);
            pair = Headless.New("HandHold", ("Stroking", true), ("GraspTold", read));
            draw = Receive(pair);
            if(Pair() != ArmProgress.Moving || Vector3.Distance(copy[wrist].Translation, last[wrist].Translation) > .03f)
                wrong.Add("the pair's next grip didn't start from the returning hand");
            for(var i = 0; i < 240 && Pair() != ArmProgress.There; i++) { }
            float low = float.MaxValue, high = float.MinValue, near = float.MaxValue, far = float.MinValue;
            for(var i = 0; i < 120; i++) {
                var at = .45f + .06f / tube.Length * MathF.Sin(MathF.Tau * 4 * i / 60);
                Draw(at);
                Pair(at);
                if(i < 60) continue;
                var along = Vector3.Dot(Vector3.Transform(contact, model[wrist]) - centre, axis);
                low = MathF.Min(low, along);
                high = MathF.Max(high, along);
                var there = Vector3.Dot(Vector3.Transform(contact, copy[wrist]) - centre, axis);
                near = MathF.Min(near, there);
                far = MathF.Max(far, there);
            }
            if(!(high - low >= .114f)) wrong.Add($"12 cm stroke at 4 Hz drawn as {(high - low) * 100:0.0} cm");
            if(!(far - near >= .114f)) wrong.Add($"the pair's 12 cm stroke at 4 Hz drawn as {(far - near) * 100:0.0} cm");
            copy.CopyTo(last, 0);
            if(Pair(missing: true) != ArmProgress.Moving || !copy.AsSpan().SequenceEqual(last)) wrong.Add("the pair lost a frame of the hold");
            Pair();
            Headless.Set(pair, "Releasing", true);
            Headless.Set(pair, "Weight", 0f);
            if(Pair() != ArmProgress.Moving || Headless.HandValue(pair, "Grasp") is not true) wrong.Add("the pair let go in one frame");
            if(!TakesOver(null)) wrong.Add("a plain hold waited for the arm after the fade");
            for(var i = 0; i < 120 && Pair() != ArmProgress.Home; i++) { }
            if(!copy.AsSpan().SequenceEqual(rest) || Headless.HandValue(pair, "Grasp") != null) wrong.Add("the pair didn't finish at home");
        }
        if(Draw(missing: true) != ArmProgress.Moving) wrong.Add("the arm vanished with the body");
        for(var i = 0; i < 120 && Draw(missing: true) != ArmProgress.Home; i++) { }
        if(!model.AsSpan().SequenceEqual(rest)) wrong.Add("kept reaching for a missing body");
        h.Call("arms.PrepareGrasp", Side, null, true);
        h.Call("arms.PrepareGrasp", 1 - Side, hold, true);
        if(hands.GetValue(Side) != null || hands.GetValue(1 - Side) is not { } other || Of(other, "Shown") is not false) wrong.Add("the other hand took the arm too");

        (hold, hand, tube, show) = Take();
        for(var i = 0; i < 10 && Headless.HandValue(hold, "Grasp") is not false; i++) Draw(away: 1);
        if(Of(hand, "State") is not ArmState.Refused || Headless.HandValue(hold, "Grasp") is not false || Of(hand, "GoingPlain") is not false || !model.AsSpan().SequenceEqual(rest))
            wrong.Add("a first refusal moved the arm");
        if(Sent(hold, -1) != null) wrong.Add("a refusal left the pair waiting");

        // The plain arm differs from both the animation and the measured hold.
        var plain = (Matrix4x4[])rest.Clone();
        var lift = Matrix4x4.CreateRotationZ(-.3f, rest[Array.FindIndex(body.Bones.ToArray(), b => b.Name == "j_ude_a_r")].Translation);
        for(var i = 0; i < plain.Length; i++) if(body.BoneRegions[i] == BodyData.RightArm) plain[i] *= lift;
        var placed = rigs[Side].Read(plain, Matrix4x4.Identity);
        foreach(var why in new[] { "refused", "timeout", "turned off", "pat", "after a kiss" }) {
            (hold, hand, tube, show) = Take();
            for(var i = 0; i < 240 && Draw() != ArmProgress.There; i++) { }
            model.CopyTo(last, 0);
            if(why is "refused" or "timeout") {
                // At 12 frames a second the six lost frames take half a second. Only the search takes it past that.
                var timeout = why == "timeout";
                var dt = timeout ? 1 / 12f : 1 / 60f;
                for(var i = 0; i < 6; i++) Draw(away: 1, dt: dt);
                if(Headless.HandValue(hold, "Grasp") is not true || !model.AsSpan().SequenceEqual(last)) wrong.Add("let go too soon");
                for(var i = 0; i < (timeout ? 1 : 6) && Headless.HandValue(hold, "Grasp") is not false; i++) Draw(away: 1, dt: dt);
                if((ArmState)Of(hand, "State")! != (timeout ? ArmState.Searching : ArmState.Refused) || Headless.HandValue(hold, "GraspTold") != null)
                    wrong.Add("wrong end of a lost grasp");
            } else {
                // The UI can know it's over before the pose does, or the pose alone can know.
                Headless.Set(hold, "Pat", why == "pat");
                h.Call("arms.PrepareGrasp", Side, hold, why != "turned off");
                h.Call("arms.PlainGrasp", hold, Side);
                if(Headless.HandValue(hold, "GraspTold") != null || Of(hand, "GoingPlain") is not true) wrong.Add($"{why}: kept the grasp");
            }
            h.Call("arms.PrepareGrasp", Side, hold, true);
            if(hands.GetValue(Side) != hand) { wrong.Add($"{why}: dropped before going over"); continue; }
            var between = false;
            for(var i = 0; i < 120; i++) {
                h.Call("arms.PlainGrasp", hold, Side);
                plain.CopyTo(model, 0);
                var progress = show(placed, Matrix4x4.Identity, false, 0, default, default, 0, 0, 1 / 60f);
                if(i == 0 && !model.AsSpan().SequenceEqual(last)) wrong.Add($"{why}: jumped off the last arm drawn");
                if(progress == ArmProgress.Home) break;
                between |= Vector3.Distance(model[wrist].Translation, last[wrist].Translation) > .01f && Vector3.Distance(model[wrist].Translation, plain[wrist].Translation) > .01f;
            }
            h.Call("arms.PrepareGrasp", Side, hold, true);
            if(!between || !model.AsSpan().SequenceEqual(plain) || hands.GetValue(Side) != null || Headless.HandValue(hold, "Grasp") is not false)
                wrong.Add($"{why}: didn't go over and stay plain");
        }

        // A whole bone update without this arm: the next reach starts on the arm that's there now.
        (hold, hand, tube, show) = Take();
        for(var i = 0; i < 240 && Draw() != ArmProgress.There; i++) { }
        if(Of(hand, "Shown") is not true) wrong.Add("no arm before the missed frame");
        h.Call("BoneUpdate");
        (hold, hand, tube, show) = Take(again: hold);
        var again = Draw();
        if(!model.AsSpan().SequenceEqual(rest) || Headless.HandValue(hold, "GraspTold") != waiting) wrong.Add("replayed the arm from before a missed frame");
        for(var i = 0; i < 240 && again != ArmProgress.There; i++) again = Draw();
        if(again != ArmProgress.There || Headless.HandValue(hold, "Grasp") is not true) wrong.Add("never reached again after a missed frame");

        // A palm facing down belongs higher on the tube. A pair gets only the grip, without the preferred side.
        float Height(Vector3 facing) {
            (hold, hand, tube, show) = Take();
            for(var i = 0; i < 240; i++) {
                if(Draw(facing: facing) != ArmProgress.There) continue;
                var told = (GraspTold)Of(Headless.HandValue(hold, "GraspTold")!, "Value")!;
                var at = ((ArmGrasp)Of(hand, "grasp")!).Along;
                var copy = (Matrix4x4[])rest.Clone();
                ArmGrasp.Build(rigs[Side], frame, tube, at, told).Write(rigs[Side], frame, copy, Matrix4x4.Identity);
                var palm = Vector3.Transform(told.Hold, model[wrist]);
                if(Vector3.Distance(palm, Vector3.Transform(told.Hold, copy[wrist])) > .001f) wrong.Add("the pair missed the side of the grip");
                return palm.Y - tube.At(at).At.Y;
            }
            return float.NaN;
        }
        if(!(Height(-Vector3.UnitY) > Height(Vector3.UnitY))) wrong.Add("top and underneath on the measured shaft");

        // The ordinary blend can be all the way up while the measured arm is still reaching.
        var hips = new Vector3(.16f, .17f, .11f);
        var outwards = Vector3.Normalize(new Vector3(0, -.3f, 1));
        var opening = new GraspOpening(new Vector3(0, .9f, 0) + hips * outwards, -Vector3.Normalize(outwards / hips), .006f);
        void Finger(object one, Func<float, ArmProgress> draw, string who) {
            var sawReach = false;
            ArmProgress Step(float dt = 1 / 60f) {
                rest.CopyTo(model, 0);
                Headless.Set(one, "Weight", 1f);
                return draw(dt);
            }
            for(var i = 0; i < 600; i++) {
                var progress = Step();
                if(progress == ArmProgress.There) {
                    if(!sawReach || h.Call("handPoser.FingersIn", one) is not true) wrong.Add($"{who}: no contact on arrival");
                    if(Step(0) != ArmProgress.Moving || h.Call("handPoser.FingersIn", one) is not true) wrong.Add($"{who}: a pause lost contact");
                    if(one == hold) Headless.Set(one, "Releasing", true);
                    else {
                        var old = Headless.HandValue(one, "GraspTold")!;
                        var value = (GraspTold)Of(old, "Value")!;
                        var next = value with { Setting = value.Setting with { Around = value.Setting.Around + 30 } };
                        Headless.Set(one, "GraspTold", Do(Activator.CreateInstance(old.GetType(), [true])!, "Of", next, null));
                    }
                    Step();
                    if(h.Call("handPoser.FingersIn", one) is true || h.Call("dpsHands.FingersInLately", one) is true) wrong.Add($"{who}: still in after setting off again");
                    return;
                }
                if(progress == ArmProgress.Moving && Headless.HandValue(one, "Grasp") is true) sawReach = true;
                if(Headless.HandValue(one, "FingerIn") is true || Headless.HandValue(one, "FingerDepth") is > 0f) {
                    wrong.Add($"{who}: in before arrival");
                    return;
                }
            }
            wrong.Add($"{who}: never arrived");
        }
        model.CopyTo(last, 0);
        (hold, hand, tube, show) = Take(finger: true);
        rest.CopyTo(model, 0);
        if(show(frame, Matrix4x4.Identity, false, 0, default, opening, .02f, .027f, 1 / 60f) != ArmProgress.Moving ||
           !model.AsSpan().SequenceEqual(last) || Headless.HandValue(hold, "GraspTold") != waiting)
            wrong.Add("lost the arm or kept the shaft's grip while looking for an opening");
        Finger(hold, dt => show(frame, Matrix4x4.Identity, false, 0, default, opening, .02f, .027f, dt), "own finger");
        model.CopyTo(last, 0);   // (one frame on the way home)
        if(Sent(hold, 23) is { } fingerWords) {
            var pair = Headless.New("HandHold", ("Finger", true), ("GraspTold", fingerWords));
            var received = Headless.New("ToldGrip", ("hold", pair), ("rig", rigs[Side]));
            var draw = received.GetType().GetMethod("Show", Headless.Any)!.CreateDelegate<ShowTold>(received);
            Finger(pair, dt => draw(frame, model, Matrix4x4.Identity, 0, opening, .02f, .027f, dt, 250), "told finger");
        } else wrong.Add("no finger grip to tell");

        // Put a 4 cm ball of skin round the elbow. A new grip moves the solved elbow at once, ahead of the arm drawn.
        (hold, hand, tube, show) = Take();
        if(Draw() != ArmProgress.Moving || !model.AsSpan().SequenceEqual(last)) wrong.Add("a new hold cut the return short at the animation");
        for(var i = 0; i < 240 && Draw() != ArmProgress.There; i++) { }
        var grasp = (ArmGrasp)Of(hand, "grasp")!;
        var blocked = (Matrix4x4[])rest.Clone();
        blocked[Array.FindIndex(body.Bones.ToArray(), b => b.Name == "j_kao")] *=
            Matrix4x4.CreateTranslation(0, -1.58f, 0) * Matrix4x4.CreateScale(.5f) * Matrix4x4.CreateTranslation(grasp.Pose.Joints(frame).Elbow);
        ((ClearanceFrame)Of(scene, "Frame")!).Bind([new PoseInput(0, blocked, Vector3.One, Matrix4x4.Identity)]);
        var replaced = false;
        before = GC.GetAllocatedBytesForCurrentThread();
        for(var i = 0; i < 240; i++) {
            var elbow = grasp.Pose.Joints(frame).Elbow;
            Draw();
            if(grasp.State != ArmState.Held) break;
            if(Vector3.Distance(elbow, grasp.Pose.Joints(frame).Elbow) > .03f) { replaced = true; break; }
        }
        bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if(bytes != 0) wrong.Add($"{bytes} bytes changing grip");
        if(!replaced) wrong.Add("the buried grip wasn't replaced while held");
        else if(Sent(hold, 24) is not { } grip) wrong.Add("missing grip or share");
        else {
            var told = (GraspTold)Of(grip, "Value")!;
            var arm = ArmGrasp.Build(rigs[Side], frame, tube, grasp.Along, told);
            if(!arm.Reaches || MathF.Abs(told.Along - grasp.Along) > .0001f || Vector3.Distance(arm.Joints(frame).Elbow, grasp.Pose.Joints(frame).Elbow) > .001f)
                wrong.Add("the pair didn't get the replacement grip");
        }
        var people = (System.Collections.IDictionary)h.Get("arms.toldPeople")!;
        people[(nint)1] = Headless.New("ToldPerson");
        var stops = (Array)h.Call("Stops", Enum.Parse(Headless.Kind("LeftWhy")!, "Unloaded"))!;
        var leaving = stops.Cast<object>().Single(s => Of(s, "Name") is "who was there");
        ((Action)Of(leaving, "Do")!)();
        if(hands.GetValue(1 - Side) != null || people.Count != 0) wrong.Add("kept a grasp at unload");
        check("a measured grasp reaches, follows a stroke and comes back", wrong, "both hands, a regrip told to a pair, short and long losses, refusal, release on the way, unload");
    }

    /// <summary>The arm there in the end - after another hold of so many questions, let go of.</summary>
    private static ArmTold? Hold(BodyData body, (string Bone, Vector3 At, Vector3 Off, Vector3 Fingers) on, (string Bone, Vector3 At, Vector3 Off, Vector3 Fingers) before, int questions) {
        var rest = body.Bones.ToArray().Select(b => b.Reference).ToArray();
        var rigs = new ArmRig[] { new(body, true), new(body, false) };
        var made = Headless.New("ArmBody", ("Data", body), ("Main", rest.Length), ("Rigs", rigs), ("Rest", rest), ("Model", rest.Clone()), ("Spine", new Spine(body)), ("Hung", rest.Select(_ => -1).ToArray()));
        var scene = Activator.CreateInstance(Headless.Kind("ArmScene")!, Headless.Any, null, [made, (nint)0, null], null)!;
        var work = Do(scene, "Work", Side)!;
        ArmTold? last = null;
        var shown = false;
        if(questions > 0) {
            Do(work, "Anew");
            for(var n = 0; n < questions; n++) Ask(before, n + 7);
            shown = false;
        }
        Do(work, "Anew");
        for(var n = 0; n < Questions; n++) last = Ask(on, n);
        return last;

        int Bone(string name) => Array.FindIndex(body.Bones.ToArray(), b => b.Name == name);

        ArmTold? Ask((string Bone, Vector3 At, Vector3 Off, Vector3 Fingers) at, int time) {
            var model = (Matrix4x4[])rest.Clone();
            // (the chest and all it carries to and fro on the hips, the other arm on its shoulder)
            var (sways, lifts) = (Matrix4x4.CreateRotationX(Sways * MathF.Sin(time * 0.2f), new(0, 1, 0)), Matrix4x4.CreateRotationZ(Sways * MathF.Sin(time * 0.13f), rest[Bone("j_ude_a_l")].Translation));
            for(var b = 0; b < model.Length; b++) {
                if(body.BoneRegions[b] == BodyData.LeftArm) model[b] *= lifts;
                if(body.Bones[b].Name is not ("n_root" or "j_kosi")) model[b] *= sways;
            }
            var input = new PoseInput[] { new(0, model, Vector3.One, Matrix4x4.Identity) };
            var clearance = new ClearanceFrame(new BodySnapshot([new BodyPose(0, body, rest, Vector3.One, Matrix4x4.Identity)]));
            clearance.Bind(input);
            var skin = new PointSurface(clearance.Snapshot);
            Part[] own = [new(0, 0, BodyData.RightArm)];
            skin.Rebind(own);
            // (down onto the skin there, from outside)
            Matrix4x4.Invert(rest[Bone(at.Bone)], out var back);
            back *= model[Bone(at.Bone)];
            var (off, spot) = (Vector3.Normalize(Vector3.TransformNormal(at.Off, back)), Vector3.Transform(at.At + Vector3.Normalize(at.Off) * 0.2f, back));
            for(var n = 0; n < 60 && skin.Query(Sweep.Ball(spot, 0.001f), own).Gap is > 0.0005f and var gap; n++) spot -= off * gap;
            // (no time given while an arm's looked for: that would be as far as it gets by the clock)
            var question = Activator.CreateInstance(Headless.Kind("ArmQuestion")!)!;
            foreach(var (name, value) in new (string, object)[] { ("Holds", true), ("Ask", new ArmAsk(spot, off, Vector3.Normalize(at.Fingers))), ("Reach", 0.05f), ("Own", own), ("Shows", shown), ("Seconds", shown ? 1 / 60f : 0f) }) Headless.Set(question, name, value);
            Do(work, "Read", input, null);
            Do(work, "Ask", question);
            var waited = Stopwatch.StartNew();
            while(Of(work, "Rests") is not true && waited.Elapsed.TotalSeconds < 60) Thread.Sleep(0);
            if(Of(work, "Fault") is Exception fault) throw fault;
            var answer = Do(work, "Take")!;
            if(!(shown = (ArmState)Of(answer, "State")! == ArmState.Held)) return null;
            var rig = rigs[Side];
            var frame = rig.Read(model, Matrix4x4.Identity);
            return ((ArmLaid)Of(answer, "Laid")!).On(rig, frame, skin, out _, out _) is { Reaches: true } arm ? arm.Tell(frame) : null;
        }
    }

    private static object? Do(object of, string method, params object?[] args) => of.GetType().GetMethod(method, Headless.Any)!.Invoke(of, args);
    private static object? Of(object of, string name) => of.GetType().GetProperty(name, Headless.Any)?.GetValue(of) ?? of.GetType().GetField(name, Headless.Any)?.GetValue(of);

    /// <summary>Globes on the game's bones, as one body: the arms hang out at 45 degrees with the palms toward it.</summary>
    private static BodyData Made() {
        var bones = new List<Bone> { new("n_root", -1, Matrix4x4.Identity) };
        var at = new List<Vector3>();
        var weights = new List<Influence[]>();
        var faces = new List<Triangle[]>();
        int Add(string name, int parent, Vector3 spot, Vector3 x, Vector3 y) {
            x = Vector3.Normalize(x);
            y = Vector3.Normalize(y - x * Vector3.Dot(x, y));
            var z = Vector3.Cross(x, y);
            bones.Add(new(name, parent, new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, spot.X, spot.Y, spot.Z, 1)));
            return bones.Count - 1;
        }
        void Globe(int bone, Vector3 middle, Vector3 size, Matrix4x4 turn) {
            const int rings = 23, sides = 48;
            int low = at.Count, first = low + 1, top = first + rings * sides;
            for(var i = 0; i <= rings + 1; i++)
                for(var j = 0; j < (i == 0 || i > rings ? 1 : sides); j++) {
                    var (sin, cos) = MathF.SinCos(j * MathF.Tau / sides);
                    var (up, wide) = MathF.SinCos(i * MathF.PI / (rings + 1) - MathF.PI / 2);
                    at.Add(middle + Vector3.TransformNormal(size * new Vector3(wide * cos, up, wide * sin), turn));
                    weights.Add([new(bone, 1)]);
                }
            var made = new List<Triangle>();
            for(var j = 0; j < sides; j++) {
                var n = (j + 1) % sides;
                made.Add(new(low, first + j, first + n));
                made.Add(new(top - sides + j, top, top - sides + n));
                for(var a = first; a < top - sides; a += sides) {
                    made.Add(new(a + j, a + sides + j, a + n));
                    made.Add(new(a + sides + j, a + sides + n, a + n));
                }
            }
            faces.Add(made.ToArray());
        }
        int hips = Add("j_kosi", 0, new(0, 0.95f, 0), Vector3.UnitY, Vector3.UnitZ), low = Add("j_sebo_a", hips, new(0, 1, 0), Vector3.UnitY, Vector3.UnitZ);
        int waist = Add("j_sebo_b", low, new(0, 1.1f, 0), Vector3.UnitY, Vector3.UnitZ), chest = Add("j_sebo_c", waist, new(0, 1.2f, 0), Vector3.UnitY, Vector3.UnitZ);
        var head = Add("j_kao", chest, new(0, 1.5f, 0), Vector3.UnitY, Vector3.UnitZ);
        Globe(chest, new(0, 1.1f, 0), new(0.135f, 0.36f, 0.095f), Matrix4x4.Identity);
        Globe(hips, new(0, 0.9f, 0), new(0.16f, 0.17f, 0.11f), Matrix4x4.Identity);
        Globe(head, new(0, 1.58f, 0), new(0.08f, 0.12f, 0.1f), Matrix4x4.Identity);
        foreach(var (side, sign) in new[] { ("_r", -1f), ("_l", 1f) }) {
            const float upper = 0.26f, fore = 0.23f;
            var front = Vector3.UnitZ;
            var way = Vector3.Normalize(new Vector3(sign, -1, 0));
            var palm = Vector3.Normalize(new Vector3(-sign, -1, 0));
            var shoulder = new Vector3(sign * 0.125f, 1.33f, -0.01f);
            var elbow = shoulder + way * upper;
            var bent = Vector3.Normalize(way * MathF.Cos(0.219f) + front * MathF.Sin(0.219f));   // (the forearm a little forward)
            var wrist = elbow + bent * fore;
            var across = Vector3.Cross(palm, bent) * sign;
            var collar = Add("j_sako" + side, chest, new(sign * 0.02f, 1.33f, 0), new(sign, 0, -0.1f), Vector3.UnitY);
            int a = Add("j_ude_a" + side, collar, shoulder, way, -front), b = Add("j_ude_b" + side, a, elbow, bent, -front), hand = Add("j_te" + side, b, wrist, bent, -front);
            Add("n_hkata" + side, a, shoulder, way, -front);
            Add("n_hhiji" + side, b, elbow, bent, -front);
            Add("n_hte" + side, b, wrist, bent, -front);
            Add("n_buki" + side, hand, wrist + bent * 0.05f, bent, -front);
            string[] names = ["hito", "naka", "kusu", "ko"];
            for(var f = 0; f < 4; f++) {
                var knuckle = wrist + bent * (0.08f - MathF.Abs(f - 1) * 0.003f) + across * (0.024f - f * 0.016f);
                Add($"j_{names[f]}_b{side}", Add($"j_{names[f]}_a{side}", hand, knuckle, bent, -palm), knuckle + bent * 0.035f, bent, -palm);
            }
            var thumb = Vector3.Normalize(bent * 0.6f + across * 0.5f + palm * 0.6f);
            var ball = wrist + bent * 0.02f + across * 0.02f + palm * 0.008f;
            Add("j_oya_b" + side, Add("j_oya_a" + side, hand, ball, thumb, -palm), ball + thumb * 0.035f, thumb, -palm);
            Globe(a, shoulder + way * upper / 2, new(upper * 0.55f, 0.036f, 0.036f), bones[a].Reference);
            Globe(b, elbow + bent * fore / 2, new(fore * 0.55f, 0.03f, 0.03f), bones[b].Reference);
            var flat = Vector3.Cross(bent, across);
            Globe(hand, wrist + bent * 0.05f, new(0.06f, 0.035f, 0.013f), new(bent.X, bent.Y, bent.Z, 0, across.X, across.Y, across.Z, 0, flat.X, flat.Y, flat.Z, 0, 0, 0, 0, 1));
        }
        return new BodyData([.. bones], [.. at], [.. weights], [.. faces.Select(_ => new Piece("skin", PieceMode.Barrier))], [.. faces], BodyData.ArmRegions([.. bones])).Joined();
    }
}
