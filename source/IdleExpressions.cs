using System;
using System.Collections.Generic;
using System.Numerics;
using Icon = Dalamud.Interface.FontAwesomeIcon;

namespace GrabbySlappy;

public sealed partial class Plugin {
    // Separate from the DPS catalogue. Existing idle IDs stay valid in settings
    // and idf. New IDs occupy their own range and are ignored by older clients.
    internal enum IdleGesture {
        Quiet, Scan, Startle, SideEye, Delight, Question, Focus, Squeeze, Shy,
        Ponder, Pout, Downcast, Scoff, Nervous, Sleepy, Shut, WinkLeft, WinkRight,
        Grin, Laugh, Chew, Talk, DoubleTake
    }

    internal enum IdleLipPose { Closed, Teeth, Parted }
    internal sealed record IdleLook(ExprStyle Style, Icon Icon, IdleGesture Gesture, float Seconds, IdleLipPose Lips);
    private static readonly Lazy<Dictionary<int, IdleLook>> IdleLooks = new(BuildIdleLooks);
    internal static IdleLook? IdleLookFor(int id) => id > 0 && IdleLooks.Value.TryGetValue(id, out var look) ? look : null;

    // Closed expressions move each upper/lower pair together. Leave the jaw,
    // dental bones and the second joints along the lip seam at rest. The
    // corners travel farther than the middle, with independent left and right.
    internal static FaceDelta[] IdleLips(float left, float right, float purse = 0) {
        var result = new List<FaceDelta>();
        foreach(var side in new[] { "l", "r" }) {
            var curve = side == "l" ? left : right;
            var inward = side == "l" ? 1f : -1f;
            void Pair(string part, float height, float push, float pinch) {
                var move = .001f * new Vector3(push * purse, height * curve, inward * pinch * purse);
                foreach(var lip in new[] { "u", "d" })
                    result.Add(new FaceDelta($"j_f_{lip}{part}_{side}", move, Quaternion.Identity, Vector3.One));
            }
            Pair("lip_01", .7f, 3.2f, .4f);
            Pair("mlip_01", 2.4f, 2.1f, 1.8f);
            Pair("slip", 5f, .65f, 3.1f);
        }
        return result.ToArray();
    }

    internal static Dictionary<int, IdleLook> BuildIdleLooks() {
        var looks = new Dictionary<int, IdleLook>();
        // Bake both ends of each gesture once. At runtime the eyes lead,
        // followed by brows, cheeks and finally the lip corners.
        FaceDelta[] Part(FaceDelta[] pose, FaceRegion region) =>
            Array.FindAll(pose, d => PreviewRegion(d.Bone) == region && !d.Bone.StartsWith("j_f_eyepuru", StringComparison.Ordinal));
        FaceDelta[] Split(FaceDelta[] left, FaceDelta[] right) => [
            .. Array.FindAll(left, d => !d.Bone.EndsWith("_r", StringComparison.Ordinal)),
            .. Array.FindAll(right, d => d.Bone.EndsWith("_r", StringComparison.Ordinal))];
        FaceDelta[] Lips(float lift, float purse = 0) => IdleLips(lift, lift, purse);
        FaceDelta[] Open(float amount, float smile = 0) => MixFace(
            (Part(FaceGasp, FaceRegion.Mouth), amount, ""), (Lips(smile), 1f, ""));

        // The capture holds the characteristic expression. Ease individual
        // regions towards rest by different amounts, without changing lip shape
        // independently of the jaw. All this work happens once per catalogue.
        void Bake(int id, string name, Icon icon, IdleGesture gesture, float seconds,
            FaceDelta[] pose, IdleLipPose mouth = IdleLipPose.Closed, float rest = .8f) {
            var regions = Array.ConvertAll(pose, d => PreviewRegion(d.Bone));
            var calm = new FaceDelta[pose.Length];
            for(var i = 0; i < calm.Length; i++) {
                var region = regions[i];
                var weight = region switch {
                    FaceRegion.Eyes => gesture switch {
                        IdleGesture.Sleepy or IdleGesture.Squeeze => .36f,
                        IdleGesture.Grin => .87f,
                        _ => .68f
                    },
                    FaceRegion.Brows => gesture is IdleGesture.Question or IdleGesture.Scoff ? .36f : .65f,
                    FaceRegion.Cheeks => gesture == IdleGesture.Grin ? .78f : .56f,
                    _ => rest
                };
                var neutral = NeutralDelta(pose[i].Bone);
                calm[i] = BetweenPoses(neutral, pose[i], weight);
                if(gesture == IdleGesture.Grin) {
                    // Show both rows of teeth throughout. Let the cheeks and corners
                    // lift a little further at the peak without rotating the jaw.
                    var peak = region switch {
                        FaceRegion.Cheeks => 1.12f,
                        FaceRegion.Mouth => pose[i].Bone.Contains("slip") ? 1.08f : 1.035f,
                        _ => 1f
                    };
                    pose[i] = BetweenPoses(neutral, pose[i], peak);
                }
            }
            var preview = new FacePreview(pose, regions, FaceBeat.Smile);
            var style = new ExprStyle(id, name, calm, 0, 0, 0, gesture != IdleGesture.Shut, false, preview);
            looks.Add(id, new(style, icon, gesture, seconds, mouth));
        }

        // Keep the idle expression's character. Borrow brow and cheek detail
        // from the capture, with less influence on our animated eyelids.
        void Add(int id, string name, Icon icon, IdleGesture gesture, float seconds, FaceDelta[]? capture,
            FaceDelta[] eyes, float lids, FaceDelta[] brows, float brow, FaceDelta[] cheeks, float cheek,
            FaceDelta[] lips, float rest = .7f, IdleLipPose mouth = IdleLipPose.Closed) {
            var upper = MixFace((Part(eyes, FaceRegion.Eyes), lids, ""),
                (Part(brows, FaceRegion.Brows), brow, ""), (Part(cheeks, FaceRegion.Cheeks), cheek, ""));
            if(capture != null) {
                // A captured wink is fully shut. Let our timed wink handle that eye.
                var eyeMix = gesture is IdleGesture.WinkLeft or IdleGesture.WinkRight ? 0f : .26f;
                upper = MixFace((Part(upper, FaceRegion.Eyes), 1 - eyeMix, ""),
                    (Part(capture, FaceRegion.Eyes), eyeMix, ""),
                    (Part(upper, FaceRegion.Brows), .62f, ""), (Part(capture, FaceRegion.Brows), .38f, ""),
                    (Part(upper, FaceRegion.Cheeks), .55f, ""), (Part(capture, FaceRegion.Cheeks), .45f, ""));
                var measured = Part(capture, FaceRegion.Mouth);
                if(mouth == IdleLipPose.Teeth) lips = measured;
                else if(mouth == IdleLipPose.Parted) lips = MixFace((lips, .65f, ""), (measured, .35f, ""));
                else {
                    // Transfer the curve and width, never the gap. Move each pair
                    // together even if the source held its mouth slightly open.
                    for(var i = 0; i < lips.Length; i++) {
                        var d = lips[i];
                        var upperName = d.Bone.Replace("j_f_d", "j_f_u");
                        var lowerName = d.Bone.Replace("j_f_u", "j_f_d");
                        var u = Array.Find(measured, x => x.Bone == upperName);
                        var l = Array.Find(measured, x => x.Bone == lowerName);
                        if(u.Bone == null || l.Bone == null) continue;
                        var target = (u.Move + l.Move) * .5f;
                        lips[i] = d with { Move = Vector3.Lerp(d.Move, target, gesture == IdleGesture.Pout ? .55f : .3f) };
                    }
                }
            }
            Bake(id, name, icon, gesture, seconds, [.. upper, .. lips], mouth, rest);
        }

        var raised = Split(FaceGasp, FaceGiverFocus);
        var skeptical = Split(FaceGiverFocus, FaceGasp);
        var squint = Split(FaceGiverFocus, FaceRelaxed);
        var worried = MixFace((FaceSmirk, .68f, ""), (FaceGiverStrain, .42f, ""));

        Add(101, "Alert", Icon.Eye, IdleGesture.Scan, 4.1f, IdlePose.Alert(),
            FaceGasp, .94f, FaceGasp, .76f, FaceCalm, .28f, Lips(-.06f));
        Add(102, "Amazed", Icon.Surprise, IdleGesture.Startle, 5.7f, IdlePose.Amazed(),
            FaceGasp, 1.2f, FaceGasp, 1.15f, FaceGasp, .85f, Open(.64f), .38f, IdleLipPose.Parted);
        Bake(129, "Angry", Icon.Angry, IdleGesture.Focus, 4.8f, IdlePose.Angry(), IdleLipPose.Parted, .51f);
        Add(103, "Annoyed", Icon.Angry, IdleGesture.SideEye, 5.5f, IdlePose.Annoyed(),
            FaceGiverFocus, .72f, FaceGiverFocus, 1.12f, FaceWince, .48f, IdleLips(-.55f, -.21f));
        var sorry = IdlePose.Apologetic();
        Add(130, "Apologetic", Icon.SadTear, IdleGesture.Downcast, 6.4f, sorry,
            FaceRelaxed, .48f, sorry, 1f, sorry, 1f, Lips(-.23f, .32f));
        Add(104, "Beam", Icon.GrinBeam, IdleGesture.Delight, 5.9f, IdlePose.Beam(),
            FaceGiverSmile, 1.28f, FaceSmile, .88f, FaceSmile, 1.15f, Lips(1.05f), .8f);
        Bake(105, "Big Grin", Icon.Grin, IdleGesture.Grin, 4.6f, IdlePose.BigGrin(), IdleLipPose.Teeth, .95f);
        Add(106, "Concentrate", Icon.Brain, IdleGesture.Focus, 6.2f, IdlePose.Concentrate(),
            FaceGiverFocus, .5f, FaceGiverFocus, .85f, FaceCalm, .28f, Lips(-.09f, .12f));
        Add(107, "Confused", Icon.QuestionCircle, IdleGesture.Question, 4.8f, IdlePose.Confused(),
            squint, .64f, skeptical, 1.16f, FaceSmirk, .48f, IdleLips(-.45f, .07f, .11f));
        Add(108, "Content", Icon.SmileBeam, IdleGesture.Quiet, 7.6f, IdlePose.Content(),
            FaceGiverSmile, .94f, FaceRelaxed, .72f, FaceSmile, .55f, Lips(.5f), .75f);
        Add(109, "Endure", Icon.Tired, IdleGesture.Squeeze, 5.8f, IdlePose.Endure(),
            FaceGiverFocus, .95f, FaceGiverStrain, 1.1f, FaceWince, .87f, [], .72f, IdleLipPose.Teeth);
        Add(110, "Fake Smile", Icon.GrinBeamSweat, IdleGesture.Nervous, 6.3f, IdlePose.FakeSmile(),
            FaceGasp, .7f, raised, .66f, FaceCalm, .18f, [], .66f, IdleLipPose.Teeth);
        Add(111, "Furrow", Icon.Frown, IdleGesture.Focus, 4.9f, IdlePose.Furrow(),
            FaceWince, .68f, FaceGiverFocus, 1.3f, FaceGiverStrain, .68f, Lips(-.52f));
        Add(112, "Grin", Icon.GrinAlt, IdleGesture.Delight, 5.2f, IdlePose.Grin(),
            FaceSmirk, .91f, FaceSmile, .78f, FaceSmile, .86f, Lips(1.16f), .72f);
        Bake(131, "Laugh", Icon.GrinBeam, IdleGesture.Laugh, 5.1f, IdlePose.Laugh(), IdleLipPose.Parted, .33f);
        Add(113, "Ouch", Icon.Dizzy, IdleGesture.Squeeze, 4.3f, IdlePose.Ouch(),
            FaceWince, 1.22f, FaceWince, 1.12f, FaceWince, 1f, Open(.41f, -.29f), .08f, IdleLipPose.Parted);
        Add(114, "Ponder", Icon.Question, IdleGesture.Ponder, 7.1f, IdlePose.Ponder(),
            FaceRelaxed, .74f, raised, .82f, FaceSmirk, .26f, IdleLips(.04f, -.19f, .29f));
        Add(115, "Pucker Up", Icon.Kiss, IdleGesture.Pout, 5.5f, IdlePose.PuckerUp(),
            FaceGiverLidded, .68f, FaceCalm, .94f, FaceRelaxed, .36f, Lips(.05f, 1f), .58f);
        Add(116, "Reflect", Icon.Moon, IdleGesture.Downcast, 8.6f, IdlePose.Reflect(),
            FaceGiverLidded, .68f, FaceRelaxed, .77f, FaceRelaxed, .58f, Lips(-.08f));
        Add(117, "Sad", Icon.SadTear, IdleGesture.Downcast, 6.8f, IdlePose.Sad(),
            FaceWorried, 1.15f, worried, 1.07f, FaceWorried, .95f, Lips(-.78f, .14f), .82f);
        Add(118, "Scared", Icon.FrownOpen, IdleGesture.Nervous, 3.9f, IdlePose.Scared(),
            FaceGasp, 1.33f, worried, 1.15f, FaceGasp, .83f, Open(.46f, -.33f), .44f, IdleLipPose.Parted);
        Add(119, "Scoff", Icon.MehRollingEyes, IdleGesture.Scoff, 6.1f, IdlePose.Scoff(),
            squint, .8f, raised, .96f, FaceSmirk, .68f, IdleLips(.67f, -.23f), .21f);
        Add(120, "Shut Eyes", Icon.EyeSlash, IdleGesture.Shut, 7.3f, IdlePose.ShutEyes(),
            FaceRelaxed, .4f, FaceCalm, .53f, FaceRelaxed, .72f, Lips(.12f));
        Add(121, "Simper", Icon.Flushed, IdleGesture.Shy, 5.8f, IdlePose.Simper(),
            FaceGiverSmile, .88f, worried, .54f, FaceSmile, .72f, IdleLips(.56f, .4f, .18f), .42f);
        Add(122, "Smile", Icon.Smile, IdleGesture.Quiet, 5.6f, IdlePose.Smile(),
            FaceSmile, .73f, FaceSmile, .64f, FaceSmile, .72f, Lips(.78f));
        Add(4, "Smirk", Icon.SmileWink, IdleGesture.SideEye, 6.8f, IdlePose.Smirk(),
            FaceSmirk, .93f, skeptical, .8f, FaceSmirk, .8f, IdleLips(.12f, .87f), .54f);
        Add(123, "Sneer", Icon.Meh, IdleGesture.Scoff, 4.9f, IdlePose.Sneer(),
            Split(FaceWince, FaceGiverFocus), .76f, FaceGiverFocus, 1.02f,
            Split(FaceWince, FaceSmirk), 1.08f, IdleLips(-.51f, .75f, .09f));
        Add(124, "Straight Face", Icon.MehBlank, IdleGesture.Quiet, 8.2f, null,
            FaceRelaxed, .21f, FaceCalm, .19f, FaceRelaxed, .1f, []);
        Bake(132, "Stunned", Icon.MehBlank, IdleGesture.Focus, 6.7f, IdlePose.Stunned(), IdleLipPose.Parted, .89f);
        Bake(133, "Surprised", Icon.Surprise, IdleGesture.Startle, 4.1f, IdlePose.Surprised(), IdleLipPose.Parted, .56f);
        Add(125, "Taunt", Icon.GrinWink, IdleGesture.Question, 4.4f, IdlePose.Taunt(),
            squint, .67f, raised, 1.1f, FaceSmile, .85f, [], .76f, IdleLipPose.Teeth);
        Add(126, "Wink (Left)", Icon.SmileWink, IdleGesture.WinkLeft, 5.1f, IdlePose.WinkLeft(),
            FaceSmile, .64f, raised, .76f, FaceSmile, .9f, IdleLips(.96f, .49f));
        Add(127, "Wink (Right)", Icon.SmileWink, IdleGesture.WinkRight, 5.1f, IdlePose.WinkRight(),
            FaceSmile, .64f, skeptical, .76f, FaceSmile, .9f, IdleLips(.49f, .96f));
        Add(128, "Worried", Icon.SadCry, IdleGesture.Nervous, 5.2f, IdlePose.Worried(),
            FaceWorried, .9f, worried, 1f, FaceWorried, .53f, Lips(-.42f, .21f));

        Add(1, "Warm Smile", Icon.SmileBeam, IdleGesture.Delight, 6.8f, null,
            FaceGiverSmile, .78f, FaceCalm, .82f, FaceSmile, .8f, Lips(.9f), .58f);
        Add(2, "Excited", Icon.GrinStars, IdleGesture.Scan, 3.7f, null,
            FaceSmile, .96f, FaceGasp, .88f, FaceSmile, .78f, Open(.23f, .9f), .25f, IdleLipPose.Parted);
        Add(12, "Eepy", Icon.Moon, IdleGesture.Sleepy, 7.2f, null,
            FaceGiverLidded, .86f, FaceRelaxed, .85f, FaceRelaxed, .75f, Lips(.04f));
        Add(8, "Super eepy", Icon.Tired, IdleGesture.Sleepy, 5.8f, null,
            FaceGiverLidded, 1f, FaceWorried, .65f, FaceRelaxed, .95f, Lips(-.1f));
        void Original(int id, Icon icon) {
            var style = ReactiveStyle(id)!;
            looks.Add(id, new(style, icon, IdleGesture.Quiet, 6.4f, IdleLipPose.Parted));
        }
        // Expressions use their own combinations of the measured regions.
        // Keep the jaw and lips from the same pose for exposed teeth.
        FaceDelta[] Detail(string part, float forward, float lift, float spread = 0) =>
            [new("j_f_" + part + "_l", new(forward, lift, -spread), Quaternion.Identity, Vector3.One),
             new("j_f_" + part + "_r", new(forward, lift, spread), Quaternion.Identity, Vector3.One)];
        var puff = MixFace((Detail("dhoho", .004f, .001f, .005f), 1f, ""),
            (Detail("hoho", .003f, 0, .003f), 1f, ""));
        void Mood(int id, string name, Icon icon, IdleGesture move, float period,
            FaceDelta[] eyes, FaceDelta[] brow, FaceDelta[] cheeks, FaceDelta[] mouth,
            IdleLipPose lip = IdleLipPose.Closed, float rest = .68f) =>
            Bake(id, name, icon, move, period, [..Part(eyes, FaceRegion.Eyes), ..Part(brow, FaceRegion.Brows),
                ..Part(cheeks, FaceRegion.Cheeks), ..Part(mouth, FaceRegion.Mouth)], lip, rest);
        Mood(200, "Eyebrow Raise", Icon.Question, IdleGesture.Question, 4.7f, FaceCalm,
            Split(IdlePose.Surprised(), IdlePose.Concentrate()), FaceSmirk, IdleLips(.32f, -.06f));
        Mood(201, "Judging", Icon.Meh, IdleGesture.SideEye, 5.3f, IdlePose.Annoyed(), skeptical, FaceRelaxed, IdleLips(-.31f,-.08f));
        Mood(202, "Unimpressed", Icon.MehBlank, IdleGesture.Quiet, 6.7f, FaceGiverLidded, IdlePose.Annoyed(), FaceCalm, Lips(-.13f));
        Mood(203, "Suspicious", Icon.QuestionCircle, IdleGesture.Scan, 4.4f, IdlePose.Furrow(), IdlePose.Concentrate(), FaceWince, Lips(-.2f,.17f));
        Mood(204, "Mischievous", Icon.GrinWink, IdleGesture.SideEye, 4.5f, FaceSmirk, raised, FaceSmile, IdleLips(.92f,.19f));
        Mood(205, "Cocky", Icon.Grin, IdleGesture.Grin, 5.1f, FaceGiverFocus, skeptical, FaceSmirk, IdlePose.Taunt(), IdleLipPose.Teeth);
        Mood(206, "Flustered", Icon.Flushed, IdleGesture.Nervous, 3.9f, IdlePose.Confused(), worried, FaceSmile, IdleLips(.59f,.26f,.12f), rest:.31f);
        Mood(207, "Embarrassed", Icon.Flushed, IdleGesture.Shy, 5.7f, FaceGiverSmile, IdlePose.Apologetic(), FaceSmile, Lips(.38f,.25f));
        Mood(208, "Crazy", Icon.GrinStars, IdleGesture.Startle, 3.2f, IdlePose.Scared(), raised, IdlePose.Laugh(), IdlePose.BigGrin(), IdleLipPose.Teeth,.94f);
        Mood(209, "Bored", Icon.Tired, IdleGesture.Sleepy, 7.8f, FaceGiverLidded, FaceCalm, FaceRelaxed, IdleLips(-.1f,-.23f));
        Mood(210, "Puppy Eyes", Icon.SadTear, IdleGesture.Shy, 5.6f, IdlePose.Amazed(), IdlePose.Worried(), FaceWorried, Lips(-.54f,.6f));
        Mood(211, "Sulking", Icon.Frown, IdleGesture.Pout, 5f, IdlePose.Annoyed(), IdlePose.Furrow(), puff, Lips(-.69f,.68f));
        Mood(212, "Holding Back Laughter", Icon.GrinBeamSweat, IdleGesture.Laugh, 5.3f, FaceGiverSmile, raised, IdlePose.Laugh(), Lips(.94f,.31f),rest:.35f);
        Mood(213, "Disgusted", Icon.Meh, IdleGesture.Scoff, 4.9f, IdlePose.Sneer(), IdlePose.Furrow(), IdlePose.Sneer(), IdlePose.Sneer(), IdleLipPose.Teeth);
        Mood(214, "Disappointed", Icon.SadCry, IdleGesture.Downcast, 6.1f, FaceRelaxed, IdlePose.Sad(), FaceWorried, Lips(-.67f));
        Mood(215, "Lost in Thought", Icon.Brain, IdleGesture.Ponder, 8.6f, IdlePose.Reflect(), IdlePose.Ponder(), FaceRelaxed, Lips(.06f,.15f));
        Mood(216, "Whistling", Icon.Kiss, IdleGesture.Scan, 5.1f, FaceCalm, FaceGasp, puff,
            MixFace((IdlePose.PuckerUp(),.83f,""),(Open(.14f),1f,"")), IdleLipPose.Parted,.82f);
        Mood(217, "Cheek Puff", Icon.Flushed, IdleGesture.Quiet, 4.4f, FaceGiverFocus, FaceGasp, puff, Lips(.02f,.85f));
        Mood(218, "Lip Bite", Icon.Smile, IdleGesture.Shy, 5.2f, FaceSmirk, worried, FaceSmirk,
            MixFace((IdlePose.BigGrin(),.43f,""),(Detail("dlip_01",-.003f,.002f),1f,"")), IdleLipPose.Teeth,.6f);
        Mood(219, "Teasing", Icon.GrinTongueSquint, IdleGesture.Question, 4.8f, FaceGiverSmile, skeptical, FaceSmile, IdleLips(.18f,.89f));
        Mood(220, "Tongue Out", Icon.GrinTongueSquint, IdleGesture.Scan, 5.6f, FaceCalm, FaceGasp, FaceSmile, Open(.64f,.52f), IdleLipPose.Parted);
        Mood(221, "Smitten", Icon.SmileBeam, IdleGesture.Quiet, 6.1f, FaceGiverSmile, worried, FaceSmile, Lips(.73f,.13f));
        // (nothing left: the lids half down, the brows and cheeks let go, the corners sunk - and held so, below)
        Mood(222, "Dead Inside", Icon.MehBlank, IdleGesture.Quiet, 10f, MixFace((FaceBlink, .32f, ""), (FaceRelaxed, 1f, "")),
            MixFace((IdlePose.Sad(), .55f, "")), Detail("hoho", -.0004f, -.0012f), Lips(-.34f));
        Mood(223, "Chewing", Icon.Smile, IdleGesture.Chew, 4.8f, FaceCalm, FaceRelaxed, puff,
            MixFace((Open(.15f),1f,""), (Lips(.08f,.36f),1f,"")), IdleLipPose.Parted, 0);
        Mood(224, "Talking", Icon.Comment, IdleGesture.Talk, 4.2f, FaceCalm, raised, FaceSmile,
            Open(.54f,.22f), IdleLipPose.Parted, 0);
        Mood(225, "Eye Pop", Icon.Surprise, IdleGesture.DoubleTake, 4.3f, IdlePose.Surprised(), raised,
            IdlePose.Amazed(), Open(.88f), IdleLipPose.Parted, .04f);
        Original(9, Icon.Flushed);
        Original(14, Icon.MehRollingEyes);
        Original(18, Icon.GrinTongueSquint);
        return looks;
    }

    internal sealed partial class FaceMotion {
        public float IdleEyes, IdleBrows, IdleCheeks, IdleMouth, IdleClose, Wink;
        public float ChewSide, RoundLips, EyePop;
        public float IdleTempo = 1f;
        private float idleStep;
        private int idlePass;
        private IdleLook? idleLook;

        // A short glance, a longer hold, then a different return path. Use
        // elapsed time rather than frame counts and vary the next interval.
        private void AdvanceIdle(FaceMood m, IdleLook look, double now, float dt) {
            if(idleLook != look) {
                idleLook = look;
                idleStep = 0;
                idlePass = 0;
                m.BlinkAt = -10;
                m.NextBlink = now + 3.2 / IdleTempo;
            }
            idleStep += dt * IdleTempo / (look.Seconds * (1 + .13f * MathF.Sin(idlePass * 2.37f)));
            if(idleStep >= 1) { idleStep -= 1; idlePass++; }
            var t = idleStep;
            var side = (idlePass & 1) == 0 ? 1f : -1f;
            static float Pulse(float t, float at, float rise, float hold, float fall) =>
                Ease((t - at) / rise) * (1 - Ease((t - at - rise - hold) / fall));
            var slow = look.Gesture is IdleGesture.Downcast or IdleGesture.Sleepy or IdleGesture.Shut or IdleGesture.Quiet;
            var sharp = look.Gesture is IdleGesture.Startle or IdleGesture.Squeeze or IdleGesture.Nervous;
            float Accent(float phase) => slow ? Pulse(phase, .08f, .29f, .14f, .38f)
                : sharp ? Pulse(phase, .16f, .055f, .13f, .24f) + .43f * Pulse(phase, .61f, .055f, .045f, .18f)
                : Pulse(phase, .14f, .14f, .18f, .29f);
            var accent = Accent(t);
            // Two short laughs with a smaller trailing one. Keep the smile
            // between pulses and let the lids squeeze along with the cheeks.
            float Laugh(float phase) => Pulse(phase, .14f, .055f, .035f, .09f)
                + .82f * Pulse(phase, .315f, .045f, .03f, .09f)
                + .5f * Pulse(phase, .49f, .045f, .015f, .11f);
            if(look.Gesture == IdleGesture.Laugh) accent = Laugh(t);
            var glance = Pulse(t, .09f, .028f, .23f, .058f);
            var second = Pulse(t, .53f, .036f, .115f, .075f);
            var breath = .5f + .5f * (float)Math.Sin(now * 1.43);
            var yaw = side * (.046f * glance - .025f * second);
            var up = .023f * accent - .018f * second;
            ChewSide = RoundLips = EyePop = Wink = IdleClose = 0;
            switch(look.Gesture) {
                case IdleGesture.Scan:
                    yaw *= 2.7f; up += .055f * second; break;
                case IdleGesture.Startle:
                    yaw *= .5f; up = .11f * glance + .05f * accent; break;
                case IdleGesture.SideEye:
                    yaw = side * .17f * Pulse(t, .12f, .04f, .34f, .06f); up = .032f * second; break;
                case IdleGesture.Delight:
                    up += .038f * glance;
                    IdleClose = Pulse(t, .27f, .09f, .06f, .18f) * (look.Style.Id == 104 ? .88f : .32f); break;
                case IdleGesture.Grin:
                    up += .03f * glance;
                    IdleClose = .16f * Pulse(t, .27f, .09f, .08f, .17f); break;
                case IdleGesture.Laugh:
                    up += .04f * accent;
                    IdleClose = .54f * accent; break;
                case IdleGesture.DoubleTake:
                    yaw = up = 0;
                    if(t is > .04f and < .56f) m.NextBlink = Math.Max(m.NextBlink, now + .25);
                    break;
                case IdleGesture.Question:
                    yaw *= 1.9f; up = .083f * glance - .042f * second; break;
                case IdleGesture.Focus:
                    yaw *= .54f; up = -.047f - .021f * glance; break;
                case IdleGesture.Squeeze:
                    IdleClose = Pulse(t, .16f, .04f, .09f, .14f) * (look.Style.Id == 113 ? 1 : .63f);
                    up = -.055f * accent; break;
                case IdleGesture.Shy:
                    yaw *= 1.75f; up = -.12f * accent + .032f * second; break;
                case IdleGesture.Ponder:
                    yaw = side * .105f * Pulse(t, .08f, .05f, .36f, .085f);
                    up = .15f * Pulse(t, .105f, .07f, .36f, .085f); break;
                case IdleGesture.Pout:
                    IdleClose = accent * .64f; yaw *= .3f; break;
                case IdleGesture.Downcast:
                    up = -.071f - .08f * accent + .052f * second;
                    IdleClose = .21f * accent; break;
                case IdleGesture.Scoff:
                    up = .145f * Pulse(t, .18f, .065f, .055f, .105f); yaw *= 2f; break;
                case IdleGesture.Nervous:
                    yaw = side * (.119f * glance - .10f * second + .063f * Pulse(t, .76f, .03f, .043f, .036f));
                    up = -.048f * second; break;
                case IdleGesture.Sleepy:
                    up = -.09f * accent;
                    IdleClose = Pulse(t, .32f, .13f, look.Style.Id == 8 ? .26f : .07f, .16f); break;
                case IdleGesture.Shut:
                    yaw = up = 0; IdleClose = 1; break;
                case IdleGesture.WinkLeft:
                case IdleGesture.WinkRight:
                    // Leave the opposite eye open through the whole wink.
                    if(t is > .14f and < .4f) m.NextBlink = Math.Max(m.NextBlink, now + .25);
                    Wink = Pulse(t, .225f, .023f, .062f, .041f);
                    yaw = (look.Gesture == IdleGesture.WinkLeft ? 1 : -1) * .045f * glance;
                    break;
            }
            switch(look.Style.Id) {
                case 210: up = .045f + .055f * accent; break;
                case 215: up = .055f + .075f * glance; break;
                case 220: IdleClose = 0; break;
                case 222:
                    // A fixed stare. No quick blinks, just a slow heavy one each time round.
                    yaw = up = 0;
                    m.NextBlink = Math.Max(m.NextBlink, now + .5);
                    IdleClose = Pulse(t, .44f, .035f, .012f, .08f);
                    break;
            }
            yaw += (m.Sign.Yaw - yaw) * m.Sign.Weight;
            up += (m.Sign.Up - up) * m.Sign.Weight;
            GazeSide = Follow(GazeSide, yaw, dt, .035f, .055f);
            GazeUp = Follow(GazeUp, up, dt, .06f, .09f);
            IdleEyes = .85f * accent + .15f * breath;
            IdleBrows = .84f * Accent(t + .022f) + .16f * second;
            IdleCheeks = .82f * Accent(t - .016f) + .18f * breath;
            IdleMouth = Accent(t - .036f);
            if(look.Gesture == IdleGesture.Laugh) {
                IdleCheeks = Laugh(t - .008f);
                IdleMouth = Laugh(t - .015f);
            }
            if(look.Gesture == IdleGesture.Chew) {
                // Two clusters of bites with a pause to swallow. Load the opposite cheek on the next pass.
                var biting = Pulse(t, .01f, .045f, .36f, .075f) + Pulse(t, .54f, .045f, .23f, .08f);
                var cycle = MathF.Tau * (8 * t + .055f * MathF.Sin(t * MathF.Tau * 3));
                IdleMouth = biting * (.5f - .5f * MathF.Cos(cycle));
                ChewSide = side * biting * (.54f + .46f * MathF.Sin(cycle));
                IdleCheeks = .18f + .72f * biting - .43f * IdleMouth;
                IdleClose = .27f * Pulse(t, .86f, .05f, .015f, .065f);
            } else if(look.Gesture == IdleGesture.Talk) {
                // Short and long syllables, lip closures, a rounded vowel and a break between phrases.
                float Syllable(float at, float width, float height) =>
                    height * Pulse(t, at, width * .38f, width * .17f, width * .45f);
                IdleMouth = Syllable(.02f,.069f,.62f) + Syllable(.083f,.052f,.38f)
                    + Syllable(.145f,.097f,.98f) + Syllable(.237f,.071f,.48f) + Syllable(.31f,.08f,.71f)
                    + Syllable(.49f,.062f,.48f) + Syllable(.56f,.103f,.83f)
                    + Syllable(.65f,.06f,.32f) + Syllable(.713f,.11f,.68f);
                RoundLips = Pulse(t,.126f,.043f,.025f,.061f) + .82f * Pulse(t,.53f,.056f,.032f,.05f);
                IdleBrows = .84f * Pulse(t,.07f,.06f,.06f,.14f) + .62f * Pulse(t,.48f,.05f,.12f,.17f);
            } else if(look.Gesture == IdleGesture.DoubleTake) {
                var surprise = Pulse(t, .115f, .043f, .22f, .17f);
                EyePop = .77f * surprise + .23f * Pulse(t,.134f,.032f,.009f,.054f)
                    + .12f * Pulse(t,.23f,.028f,.01f,.067f) + .19f * Pulse(t,.505f,.034f,0,.068f);
                IdleEyes = IdleBrows = surprise;
                IdleMouth = Pulse(t,.147f,.079f,.22f,.21f);
                IdleClose = .52f * Pulse(t,.04f,.04f,0,.04f) + .85f * Pulse(t,.605f,.024f,.014f,.039f);
            }
            if(look.Style.Id == 222) IdleEyes = IdleBrows = IdleCheeks = IdleMouth = 1;
            if(look.Style.Id == 217) IdleCheeks = .5f + .5f * MathF.Sin(t * MathF.Tau);
            if(look.Style.Id == 216) IdleMouth = .5f + .5f * MathF.Sin(t * 4 * MathF.Tau);
            if(look.Style.Id == 219 && t is > .32f and < .49f) m.TongueWanted = true;
            // No breath, lip-round or voice input to the jaw in idle mode.
            AdvanceTongue(m, dt, 0, breath, 0);
        }
    }

    internal static class IdleLids {
        public static readonly FaceDelta[] Left = Array.FindAll(FaceBlink, d => d.Bone.EndsWith("_l", StringComparison.Ordinal));
        public static readonly FaceDelta[] Right = Array.FindAll(FaceBlink, d => d.Bone.EndsWith("_r", StringComparison.Ordinal));
    }
}
