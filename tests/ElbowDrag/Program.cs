using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy.Tests;

// An elbow dragged with the mouse (source/ElbowPulls.cs), on a made-up arm that's drawn late, seen by a made-up camera: it goes with the mouse and
// not past it, stops where the arm does and is back at once. No game needed.
internal static class Program {
    private const float Tick = 1 / 60f;
    private static int failed;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    /// <summary>What an arm does with the angle it's asked for.</summary>
    private enum Does {
        Says,     // as a sign's, a toy's, a prop's: says how far it's really swung, and how far it could be
        Refuses,  // as a hand's on measured skin: says what it's asked, drawn after that; asked for more than it can, it stays at what it last could
    }

    private sealed class Arm(int side, Does does) {
        private static readonly Vector3 Shoulder = new(.15f, 1.35f, 0), Line = Vector3.Normalize(new(.3f, -.4f, 1)), Up = Vector3.Normalize(Vector3.Cross(Line, Vector3.UnitX));
        public float Wide = .12f;
        public float Own;              // (where the elbow goes by itself)
        public Vector2 Room = new(-MathF.PI, MathF.PI);
        public float Asked, Drawn;
        public float Late = 10;        // (a second)

        private Vector3 SpotAt(float swing, float along) =>
            Vector3.Lerp(Shoulder + Line * .25f + Vector3.Transform(Up, Quaternion.CreateFromAxisAngle(Line, (Own + swing) * (side == 0 ? 1 : -1))) * Wide, Shoulder + Line * .45f, along);

        public ArmJoints Seen => new(Shoulder, SpotAt(Drawn, 0), Shoulder + Line * .45f, default, 0, does == Does.Says ? Drawn : Asked, does == Does.Says ? Room : null);
        public Vector2 On(Eye eye, float swing, float along) => eye.See(SpotAt(swing, along))!.Value;
        public Vector3 Toward(float swing) => SpotAt(swing, 0) - (Shoulder + Line * .25f);
        public static Vector3 Middle => Shoulder + Line * .25f;
        public static Vector3 Ahead => Line;
        public static Vector3 Beside => Up;

        /// <summary>A frame of the bones.</summary>
        public void Pose(float asked, float dt) {
            if(does == Does.Says) Asked = Math.Clamp(asked, Room.X, Room.Y);
            else if(asked >= Room.X && asked <= Room.Y) Asked = asked;
            Drawn = SwingWrap(Drawn + SwingWrap(Asked - Drawn) * (1 - MathF.Exp(-dt * Late)));
        }
    }

    private sealed record Eye(Vector3 At) {
        private const float Pixels = 1200;
        public Vector2? See(Vector3 spot) {
            var ahead = Vector3.Normalize(Arm.Middle - At);
            var right = Vector3.Normalize(Vector3.Cross(ahead, Vector3.UnitY));
            var down = Vector3.Cross(ahead, right);
            var off = spot - At;
            var far = Vector3.Dot(off, ahead);
            return far < .05f ? null : new Vector2(960, 540) + new Vector2(Vector3.Dot(off, right), Vector3.Dot(off, down)) * (Pixels / far);
        }
        /// <summary>The same as the game has it: to clip space, and the picture's size.</summary>
        public (Matrix4x4 Clip, Vector2 Size) Picture {
            get {
                var ahead = Vector3.Normalize(Arm.Middle - At);
                var right = Vector3.Normalize(Vector3.Cross(ahead, Vector3.UnitY));
                Vector3 x = right * (Pixels / 960), y = -Vector3.Cross(ahead, right) * (Pixels / 540);
                return (new Matrix4x4(x.X, y.X, 0, ahead.X, x.Y, y.Y, 0, ahead.Y, x.Z, y.Z, 0, ahead.Z, -Vector3.Dot(At, x), -Vector3.Dot(At, y), 0, -Vector3.Dot(At, ahead)), new(1920, 1080));
            }
        }
        public Vector2? OnPicture(Vector3 spot) {
            var (through, size) = Picture;
            var clip = Vector4.Transform(new Vector4(spot, 1), through);
            return clip.W > float.Epsilon ? size * .5f * (new Vector2(clip.X, -clip.Y) * (1f / clip.W) + Vector2.One) : null;
        }
    }

    // (down the arm but a little to the side: the way round is seen open. And square to it: one half behind the other)
    private static readonly Eye Open = new(Arm.Middle + Vector3.Normalize(Arm.Ahead + Arm.Beside * .4f) * 1.6f), Flat = new(Arm.Middle + Arm.Beside * 1.6f);

    private sealed class Drag {
        public readonly ElbowPulls Pulls = new();
        public readonly Arm Arm;
        private readonly Eye eye;
        private readonly float along, scale;
        private readonly Vector2 grabbed = new(5, -3);   // (never taken quite in the middle)
        private Vector2 mouse;

        public Drag(Arm arm, Eye eye, int side, float along = 0, float scale = 1) {
            (Arm, this.eye, this.along, this.scale) = (arm, eye, along, scale);
            mouse = arm.On(eye, arm.Drawn, along) + grabbed;
            Pulls.Take(arm.Seen, side, along, grabbed);
        }

        /// <summary>A frame: the mouse where the spot would be, swung so far. What's asked of the arm then.</summary>
        public float To(float swing, float dt = Tick) => At(Arm.On(eye, swing, along) + grabbed, dt);
        public float Rest(float dt = Tick) => At(mouse, dt);
        private float At(Vector2 to, float dt) {
            var moved = to != mouse;
            mouse = to;
            var seen = Arm.Seen;
            if(seen.Room == null) Pulls.Kept(seen.Swing);
            var asked = Pulls.Goes(moved) ? Pulls.Pulled(seen, mouse, eye.Picture, eye.At, scale, dt) : Arm.Asked;
            Arm.Pose(asked, dt);
            return asked;
        }
    }

    private static float Off(float a, float b) => MathF.Abs(SwingWrap(a - b));

    private static void Follows() {
        foreach(var does in new[] { Does.Says, Does.Refuses })
            foreach(var side in new[] { 0, 1 })
                foreach(var along in new[] { 0f, .5f }) {
                    var drag = new Drag(new Arm(side, does), Open, side, along);
                    float worst = 0, mouse = 0;
                    for(var k = 1; k <= 45; k++) worst = MathF.Max(worst, Off(drag.To(mouse = k * .04f), mouse));
                    for(var k = 0; k < 30; k++) drag.Rest();
                    for(var k = 1; k <= 90; k++) worst = MathF.Max(worst, Off(drag.To(mouse = 1.8f - k * .04f), mouse));
                    for(var k = 0; k < 60; k++) drag.Rest();
                    Check($"goes with the mouse, there and back, {does}, side {side}, {along} down the forearm", worst < .02f && Off(drag.Arm.Drawn, mouse) < .02f, $"{worst} off at worst, {drag.Arm.Drawn} at the end, not {mouse}");
                }
        // (how it was: from the arm as it's drawn, each time)
        {
            var arm = new Arm(0, Does.Refuses);
            var drag = new Drag(arm, Open, 0);
            float most = 0;
            for(var k = 1; k <= 45; k++) { drag.Pulls.Take(arm.Seen, 0, 0, new(5, -3)); most = MathF.Max(most, drag.To(k * .04f) - k * .04f); }
            Check("(the test sees it: gone by the drawn arm, it's asked to go far past)", most > .3f, most);
        }
    }

    private static void Stops() {
        foreach(var does in new[] { Does.Says, Does.Refuses })
            foreach(var side in new[] { 0, 1 }) {
                var arm = new Arm(side, does) { Room = new(-.5f, 1) };
                var drag = new Drag(arm, Open, side);
                float most = 0, back = 0;
                for(var k = 1; k <= 60; k++) { drag.To(k * .03f); most = MathF.Max(most, arm.Asked); }
                var stood = arm.Asked;
                for(var k = 1; k <= 60; k++) {
                    var mouse = 1.8f - k * .03f;
                    drag.To(mouse);
                    if(mouse < .95f) back = MathF.Max(back, Off(arm.Asked, mouse));
                }
                Check($"stops where the arm does, and comes back with the mouse at once, {does}, side {side}", most <= 1 && stood > .95f && back < .02f, $"{most} at most, {stood} there, {back} off on the way back");
            }
        foreach(var limit in new[] { 3.1f, MathF.BitIncrement(MathF.PI) }) {
            var arm = new Arm(0, Does.Says) { Room = new(-1, limit) };
            var drag = new Drag(arm, Open, 0);
            var least = 0f;
            for(var k = 1; k <= 120; k++) least = MathF.Min(least, drag.To(k * .03f));
            Check($"a limit at about half a turn, {limit}: past it, it stays there, and isn't at the one across", least >= 0 && arm.Asked > 3.05f, $"{least}, {arm.Asked}");
        }
        {
            var drag = new Drag(new Arm(1, Does.Says), Open, 1);
            var worst = 0f;
            for(var k = 1; k <= 240; k++) worst = MathF.Max(worst, Off(drag.To(k * .03f), k * .03f));
            Check("with no limit it goes all the way round", worst < .03f, worst);
        }
    }

    private static void Jumps() {
        var times = new List<float>();
        foreach(var fps in new[] { 30, 60, 144 }) {
            var arm = new Arm(0, Does.Says) { Late = 1000 };
            var drag = new Drag(arm, Open, 0);
            float dt = 1f / fps, time = dt;
            var step = Off(drag.To(2.8f, dt), 0);
            while(time < 2 && drag.Pulls.Goes(false)) { drag.Rest(dt); time += dt; }
            times.Add(time);
            Check($"far round in one move: it's on its way over, then there, the mouse at rest, {fps} frames a second", step < 12.1f * dt && Off(arm.Asked, 2.8f) < .03f && time < .5f, $"{step} at first, {arm.Asked} after {time} s");
        }
        foreach(var swing in new[] { .8f, 1.1f, 1.6f, 2.2f }) {
            var drag = new Drag(new Arm(1, Does.Says), Open, 1);
            var asked = drag.To(swing);
            for(var k = 0; k < 60; k++) asked = drag.Rest();
            Check($"{swing} round in one move: there too, not some way short of it", Off(asked, swing) < .03f, asked);
        }
        Check("...as fast with any frame rate", times.Max() - times.Min() < .04f, string.Join(", ", times));
        {
            var arm = new Arm(0, Does.Refuses) { Room = new(-.3f, .3f) };
            var drag = new Drag(arm, Open, 0);
            drag.To(2.5f);
            for(var k = 0; k < 10; k++) drag.Rest();
            Check("one that can't get there isn't asked again and again", !drag.Pulls.Goes(false) && arm.Asked is >= -.3f and <= .3f, arm.Asked);
        }
        // (the mouse on the far half, some 45 pixels from the near one)
        foreach(var (scale, over) in new[] { (1f, MathF.PI), (2f, 0f) }) {
            var drag = new Drag(new Arm(0, Does.Says), new(Arm.Middle + Vector3.Normalize(Arm.Beside + Arm.Ahead * .25f) * 1.6f), 0, scale: scale);
            var asked = drag.To(MathF.PI);
            for(var k = 0; k < 60; k++) asked = drag.Rest();
            Check($"how much nearer the other half has to be goes by the UI's size, at {scale}", Off(asked, over) < .1f, asked);
        }
    }

    /// <summary>From wherever it is to wherever the mouse goes in one move: it comes to rest, and there where the arm can go.</summary>
    private static void Settles() {
        foreach(var (name, eye) in new[] { ("open", Open), ("square to it", Flat) }) {
            int restless = 0, missing = 0, all = 0;
            string first = "", missed = "";
            foreach(var side in new[] { 0, 1 })
                foreach(var room in new[] { MathF.PI, 1.9f })
                    for(var from = -1.85f; from < 1.9f; from += .11f)
                        for(var to = -1.85f; to < 1.9f; to += .13f) {
                            var arm = new Arm(side, Does.Says) { Drawn = from, Asked = from, Room = new(-room, room) };
                            var drag = new Drag(arm, eye, side);
                            drag.To(to);
                            for(var k = 0; k < 90; k++) drag.Rest();
                            all++;
                            if(drag.Pulls.Goes(false)) { restless++; if(first == "") first = $"side {side}, room {room}, {from} to {to}"; }
                            // (square to it another spot may be as near: by the picture)
                            else if(Vector2.Distance(arm.On(eye, arm.Asked, 0), arm.On(eye, to, 0)) > 33) { missing++; if(missed == "") missed = $"side {side}, room {room}, {from} to {to}: at {arm.Asked}"; }
                        }
            Check($"flung anywhere it comes to rest, seen {name}", restless == 0, $"{restless} of {all}, {first}");
            Check($"flung anywhere the arm can go it gets there, seen {name}", missing == 0, $"{missing} of {all}, {missed}");
        }
    }

    private static void Halves() {
        foreach(var side in new[] { 0, 1 }) {
            var arm = new Arm(side, Does.Says) { Drawn = -1.1f, Asked = -1.1f };
            var drag = new Drag(arm, Flat, side);
            var worst = 0f;
            for(var k = 1; k <= 44; k++) worst = MathF.Max(worst, Off(drag.To(-1.1f + k * .05f), -1.1f + k * .05f));
            Check($"seen square to the arm it stays on the half it's on, side {side}", worst < .08f, worst);
        }
        // (out to where the two halves meet, the mouse past that, and back: on the near one again)
        foreach(var side in new[] { 0, 1 })
            foreach(var way in new[] { 1, -1 }) {
                var drag = new Drag(new Arm(side, Does.Says), Flat, side);
                var asked = 0f;
                for(var k = 1; k <= 36; k++) asked = drag.To(way * k * .05f);
                for(var k = 35; k >= 6; k--) asked = drag.To(way * k * .05f);
                Check($"out to the edge and back, it's on the half it came from, side {side}, {(way > 0 ? "outward" : "inward")}", Off(asked, way * .3f) < .05f, asked);
            }
    }

    private static void Others() {
        {
            // (an old pull on the elbow goes as it's first dragged: it's somewhere else by itself then)
            var arm = new Arm(0, Does.Says);
            var drag = new Drag(arm, Open, 0);
            var there = arm.Own + .3f;
            drag.To(.1f);
            arm.Own = .5f;
            for(var k = 0; k < 120; k++) drag.To(there - arm.Own + (k % 2) * .002f);
            Check("where it goes by itself changes meanwhile: it's under the mouse again soon", Off(arm.Own + arm.Drawn, there) < .02f, $"{arm.Own + arm.Drawn}, not {there}");
        }
        {
            var arm = new Arm(0, Does.Says) { Wide = 1e-4f, Asked = .4f, Drawn = .4f };
            var pulls = new ElbowPulls();
            pulls.Take(arm.Seen, 0, 0, default);
            Check("a straight arm stays as it is", pulls.Pulled(arm.Seen, new(100, 100), Open.Picture, Open.At, 1, Tick) == .4f && !pulls.Goes(false));
        }
        {
            var arm = new Arm(0, Does.Says) { Asked = .4f, Drawn = .4f };
            var pulls = new ElbowPulls();
            pulls.Take(arm.Seen, 0, 0, default);
            var now = pulls.Pulled(arm.Seen, new(100, 100), (default, new(1920, 1080)), null, 1, Tick);
            Check("one that can't be seen stays as it is", Off(now, .4f) < 1e-3f && !pulls.Goes(false), now);
        }
    }

    /// <summary>Beside the way it was worked out here before (Before.cs): the same mouse, each with an arm of its own. On a nearly straight arm, or where
    /// two spots are as near, the last digit decides - so that one also runs beside itself, its arm a ten-thousandth of a millimetre off by turns.</summary>
    private static void AsBefore() {
        var random = new Random(11);
        float Some(float from, float to) => from + random.NextSingle() * (to - from);
        foreach(var (name, eye) in new[] { ("open", Open), ("square to it", Flat), ("askew", new Eye(Arm.Middle + Vector3.Normalize(Arm.Ahead + Arm.Beside * 2 + Vector3.UnitX * .7f) * 1.1f)) }) {
            const int all = 600;
            var (apart, other) = (new List<float>(), new List<float>());
            for(var run = 0; run < all; run++) {
                var (side, along, scale, dt) = (run & 1, random.Next(3) * .3f, Some(.8f, 2), 1 / Some(30, 144));
                var does = random.Next(3) == 0 ? Does.Refuses : Does.Says;
                var limit = random.Next(3) == 0 ? new Vector2(-MathF.PI, MathF.PI) : new Vector2(Some(-3, -.2f), Some(.2f, 3));
                var start = Some(limit.X, limit.Y) * .9f;
                // (bent as it's taken: a straight one had its way from then, and has it now from as it first bends)
                void Animated(Arm arm, int k) => (arm.Wide, arm.Own) = (MathF.Max(2e-4f, .07f + .08f * MathF.Cos(k * .07f + run % 5 * .2f)), .2f * MathF.Sin(k * .03f + run));
                Arm Made() { var arm = new Arm(side, does) { Room = limit, Asked = start, Drawn = start }; Animated(arm, 0); return arm; }
                var arms = new[] { Made(), Made(), Made() };   // (now, before, before by that hair)
                var pulls = new ElbowPulls();
                var before = new[] { new ElbowPullsBefore(), new ElbowPullsBefore() };
                var grabbed = new Vector2(Some(-8, 8), Some(-8, 8));
                pulls.Take(arms[0].Seen, side, along, grabbed);
                foreach(var one in before) one.Take(arms[1].Seen, side, along, grabbed);
                static ArmJoints Stirred(ArmJoints arm, int k) => arm with { Elbow = arm.Elbow + new Vector3(k % 2, k / 2 % 2, k / 4 % 2) * 1.2e-7f };
                var mouse = arms[1].On(eye, start, along) + grabbed;
                float swing = start, off = 0, offOther = 0;
                for(var k = 0; k < 90; k++) {
                    // (with the elbow, off to the side, flung somewhere, at rest; the arm straightened and bent by its animation meanwhile)
                    var was = mouse;
                    switch(k / 10 % 4) {
                        case 0: case 1: mouse = arms[1].On(eye, swing += Some(-.06f, .1f), along) + grabbed; break;
                        case 2: if(k % 10 == 0) mouse += new Vector2(Some(-300, 300), Some(-300, 300)); break;
                    }
                    var moved = mouse != was;
                    foreach(var arm in arms) Animated(arm, k);
                    if(does == Does.Refuses) { pulls.Kept(arms[0].Asked); for(var i = 0; i < 2; i++) before[i].Kept(arms[i + 1].Asked); }
                    arms[0].Pose(pulls.Goes(moved) ? pulls.Pulled(arms[0].Seen, mouse, eye.Picture, eye.At, scale, dt) : arms[0].Asked, dt);
                    for(var i = 0; i < 2; i++)
                        arms[i + 1].Pose(before[i].Goes(moved) ? before[i].Pulled(i == 0 ? arms[1].Seen : Stirred(arms[2].Seen, k), mouse, eye.OnPicture, eye.At, scale, dt) : arms[i + 1].Asked, dt);
                    off = MathF.Max(off, Off(arms[0].Drawn, arms[1].Drawn) * arms[1].Wide * 1000);
                    offOther = MathF.Max(offOther, Off(arms[2].Drawn, arms[1].Drawn) * arms[1].Wide * 1000);
                }
                apart.Add(off);
                other.Add(offOther);
            }
            apart.Sort();
            other.Sort();
            string Told(List<float> of) => $"{of[all / 2]:0.00} mm in half of the drags, {of[all * 95 / 100]:0.00} in 95 of 100, over 2 mm in {of.Count(w => w > 2)} of {all}";
            Console.WriteLine($"     seen {name}: the elbow drawn off by {Told(apart)}\n        before, by a hair: {Told(other)}");
            Check($"as it was worked out before, no further off than by a hair, seen {name}", apart[all / 2] < .3f && apart[all * 95 / 100] < 2 && apart.Count(w => w > 2) <= other.Count(w => w > 2) * 3 / 2 + 3);
        }
    }

    private static void Mouse() {
        var mouse = new MouseOwner();
        var sign = new MouseOwner.Handle(MouseOwner.Kind.Elbow, 10, 0, "sign");
        var toy = sign with { Of = "toy" };
        Check("only the first handle takes the mouse", mouse.TryTake(sign) && !mouse.TryTake(sign) && !mouse.TryTake(toy));
        mouse.End(toy);
        mouse.Gone(20);
        mouse.Buttons(true, false);
        Check("another handle on the same arm can't let go for it", mouse.Owns(sign) && !mouse.Owns(toy));
        Check("only that arm is being dragged", mouse.Owns(sign.Kind, sign.Who, 0) && !mouse.Owns(sign.Kind, sign.Who, 1));
        mouse.End(sign);
        var toyHand = new MouseOwner.Handle(MouseOwner.Kind.Toy, toy.Who, toy.Side);
        Check("turning a toy hand blocks its elbow", mouse.TryTake(toyHand, right: true) && mouse.Right && !mouse.Allows(toy));
        mouse.Buttons(false, true);
        Check("the other button coming up leaves it held", mouse.Owns(toyHand));
        mouse.Buttons(true, false);
        Check("a handle no longer drawn lets go with its button", mouse.Dragging == null && mouse.TryTake(sign));
        mouse.Buttons(false, true);
        Check("the left button lets go even with the right still down", mouse.Dragging == null && mouse.TryTake(sign));
        mouse.Buttons(true, true);
        mouse.Buttons(true, false);
        Check("a left drag begun with the right already down goes on without it", mouse.Owns(sign) && !mouse.Right);
        mouse.Gone(sign.Who);
        Check("the drag ends when the actor goes away", mouse.Dragging == null);

        var hand = new MouseOwner.Handle(MouseOwner.Kind.Sign, sign.Who, sign.Side);
        var crowd = hand with { Who = 20 };
        Check("turning a sign hand keeps its elbow free of edits", mouse.TryTake(hand, right: true) && !mouse.TryTake(sign) && mouse.Right);
        Check("only that hand takes its starting pose, once", !mouse.TakeFirstMove(crowd) && mouse.TakeFirstMove(hand) && !mouse.TakeFirstMove(hand));
        mouse.End(MouseOwner.Kind.Sign);
        Check("changing signs starts the next hand afresh", mouse.TryTake(crowd) && !mouse.Right && mouse.TakeFirstMove(crowd));
        mouse.End(MouseOwner.Kind.Sign);
        mouse.TryTake(sign);
        mouse.End(MouseOwner.Kind.Sign);
        Check("closing the sign editor leaves an elbow drag alone", mouse.Owns(sign));

        var wrist = new MouseOwner.Handle(MouseOwner.Kind.HandDps, sign.Who, sign.Side);
        var elbow = wrist with { Of = "elbow" };
        Check("a sign's elbow blocks the DPS handles", !mouse.Allows(wrist) && !mouse.Allows(elbow));
        mouse.End(sign);
        Check("dragging the DPS elbow keeps the wheel off its wrist", mouse.Allows(elbow) && mouse.TryTake(elbow) && mouse.Allows(elbow) && !mouse.Allows(wrist));
        mouse.End(MouseOwner.Kind.HandDps);
        Check("the wrist can take the mouse again", mouse.Allows(wrist) && mouse.TryTake(wrist) && !mouse.Allows(elbow));

        mouse.End(MouseOwner.Kind.PropHand);
        Check("closing the props window leaves a wrist drag alone", mouse.Owns(wrist));
        mouse.End(wrist);
        var prop = new MouseOwner.Handle(MouseOwner.Kind.PropHand, sign.Who, sign.Side);
        Check("a busy prop can't start a drag", !mouse.Allows(prop, busy: true));
        Check("a prop becoming busy keeps its drag", mouse.TryTake(prop) && mouse.Allows(prop, busy: true) && !mouse.Allows(prop with { Side = 1 }));

        mouse.End(prop);
        var foot = new MouseOwner.Handle(MouseOwner.Kind.Foot, sign.Who, sign.Side);
        var knee = sign with { Of = "leg" };
        Check("a foot keeps its knee and the other foot out", mouse.TryTake(foot) && !mouse.Allows(knee) && !mouse.Allows(foot with { Side = 1 }));
        Check("only the held foot has a starting point", !mouse.HasMoved(foot) && mouse.TakeFirstMove(foot) && mouse.HasMoved(foot) && !mouse.HasMoved(knee));
        mouse.Buttons(false, false);
        Check("taking the same foot again needs a new starting point", !mouse.HasMoved(foot) && mouse.TryTake(foot) && !mouse.HasMoved(foot) && mouse.TakeFirstMove(foot));

        var over = new List<MouseOwner.Handle>();
        mouse.HandLetGo += over.Add;
        bool Over(params MouseOwner.Handle[] these) { var right = over.SequenceEqual(these); over.Clear(); return right; }
        var lean = new MouseOwner.Handle(MouseOwner.Kind.Lean, sign.Who, 1);
        Check("a foot blocks a slide by the hand's button", !mouse.TryTakeByHand(lean, 1) && !mouse.ByHand && mouse.Side(lean.Kind) == -1);
        mouse.Buttons(false, false);
        Check("the right hand takes the slide", mouse.TryTakeByHand(lean, 1) && mouse.ByHand && mouse.Side(lean.Kind) == 1 && !mouse.TryTake(foot));
        mouse.Buttons(false, false);
        mouse.HandButtons(false, true);
        Check("the mapped hand can stay down with both mouse buttons up", Over() && mouse.Owns(lean));
        var copy = lean with { Who = 20 };
        mouse.Follow(lean.Kind, lean.Who, copy.Who);
        mouse.Gone(lean.Who);
        mouse.HandButtons(true, false);
        mouse.HandButtons(false, false);
        Check("the hand lets go once, on the GPose copy", Over(copy) && mouse.Dragging == null);
        mouse.TryTake(lean);
        mouse.HandButtons(false, false);
        Check("sliding by the handle ignores the hand buttons", !mouse.ByHand && mouse.Owns(lean));
        mouse.Buttons(false, true);
        Check("letting go of the handle frees the mouse, and is no hand's", Over() && mouse.Dragging == null);
        mouse.TryTakeByHand(lean, 1);
        mouse.End(lean.Kind);
        Check("ended by its kind, a hand's is over", Over(lean));
        mouse.TryTakeByHand(lean, 1);
        mouse.Gone(lean.Who);
        Check("...as whose it is goes", Over(lean));
        mouse.TryTakeByHand(lean, 1);
        mouse.Clear();
        Check("...and as everything's cleared", Over(lean) && mouse.Dragging == null);

        var holding = new MouseOwner.Handle(MouseOwner.Kind.HoldElbow, sign.Who, 0);
        Check("the right button takes the left elbow and keeps the sign off it", mouse.TryTakeByHand(holding, 1) && mouse.Side(holding.Kind) == 0 && !mouse.Allows(sign));
        mouse.HandButtons(false, true);
        Check("releasing the grab button leaves its elbow held", Over() && mouse.Owns(holding));
        mouse.HandButtons(true, false);
        Check("the button steering the elbow lets it go", Over(holding) && mouse.Dragging == null);
        mouse.TryTakeByHand(holding, 0);
        mouse.HandButtons(false, true);
        Check("a free elbow uses its own hand's button", Over(holding) && mouse.Dragging == null);

        var slides = lean with { Side = 0 };
        var swung = holding with { Side = 1 };
        Check("one hand slides, the other button takes an elbow", mouse.TryTakeByHand(slides, 0) && mouse.TryTakeByHand(swung, 1) && mouse.Owns(slides) && mouse.Owns(swung));
        Check("...each of them known by its kind", mouse.Drags(lean.Kind) && mouse.Drags(holding.Kind) && mouse.Side(lean.Kind) == 0 && mouse.Side(holding.Kind) == 1);
        Check("...and nothing more beside them", !mouse.TryTake(sign) && !mouse.TryTakeByHand(slides with { Side = 1 }, 1) && !mouse.Allows(sign) && !mouse.Right);
        mouse.HandButtons(true, false);
        Check("the elbow let go of: the other hand slides on", Over(swung) && mouse.Owns(slides) && !mouse.Drags(holding.Kind));
        Check("a second hand's slide has to wait for the first", !mouse.TryTakeByHand(slides with { Side = 1 }, 1));
        mouse.TryTakeByHand(swung, 1);
        mouse.HandButtons(false, true);
        Check("the slide let go of: the elbow stays in hand", Over(slides) && mouse.Owns(swung) && mouse.ByHand);
        mouse.TryTakeByHand(slides, 0);
        mouse.Clear();
        Check("both at once let go of: each of them said", Over(slides, swung) && mouse.Dragging == null && !mouse.ByHand);
        Check("a handle keeps the hands' buttons out", mouse.TryTake(sign) && !mouse.TryTakeByHand(swung, 1));
    }

    private static int Main() {
        Mouse();
        Follows();
        Stops();
        Jumps();
        Settles();
        Halves();
        Others();
        AsBefore();
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
