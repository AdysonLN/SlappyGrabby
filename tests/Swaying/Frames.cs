using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Numerics;

namespace GrabbySlappy.Tests;

// Two builds on the same moves, frame by frame:
//   dotnet run -- frames <dll> <new file> [fps]   every bone of every frame of the cases, and of bodies going up to things all round them
// tests/Leaning reads two of those: dotnet run -- against <old file> <new file>.
internal static partial class Program {
    private static int Recorded(string file, float fps) {
        Dt = 1 / fps;
        using var into = new BinaryWriter(File.Create(file));
        foreach(var (what, does) in Cases) {
            Scene(what);
            Start();
            var one = new Figure(Me, Here, 1.04f);
            var next = 0;
            // (the cases count in sixtieths of a second)
            Go(one, 160 / 60f, t => { for(; next <= t * 60 + .01f; next++) does(next, one); });
        }
        var random = new Random(23);
        float R(float a, float b) => a + (b - a) * random.NextSingle();
        for(var n = 0; n < 90; n++) {
            var size = new[] { .62f, .84f, 1, 1.2f, 1.4f }[n % 5];
            var kind = n % 6;
            Scene($"{new[] { "a table", "a wall", "something low", "both hands", "turned round", "feet put by hand" }[kind]}, size {size:0.00}, {n}");
            Start();
            var one = new Figure(Me, Here, size, whole: true);
            var side = n / 6 % 2;
            var wall = kind == 1;
            // (ahead of them mostly, some of it beside or behind)
            Vector3 Spot() {
                float round = (n % 4 == 3 ? R(-170, 170) : R(-50, 50)) * MathF.PI / 180, far = R(.35f, 1.3f);
                return new Vector3(MathF.Sin(round) * far, kind switch { 1 => R(1.1f, 1.7f), 2 => R(.2f, .6f), _ => R(.75f, 1.05f) }, MathF.Cos(round) * far) * size;
            }
            void Put(int hand, Vector3 at) {
                var way = Vector3.Normalize(at with { Y = 0 });
                Hand(hand, Here + at, wall ? -way : Vector3.UnitY, Here + at - way * .06f * size + (wall ? -.05f : .06f) * size * Vector3.UnitY, ("Keep", R(.2f, .5f)));
            }
            var (spot, then) = (Spot(), Spot());
            var by = R(-120, 120);
            var level = n % 3 == 0 ? R(.2f, 1.4f) : 0;
            var foot = new Vector3(R(-.2f, .2f), R(0, .06f), R(-.3f, .1f));
            var (wired, half) = (n % 9 == 0, 0);
            Put(side, spot);
            if(kind == 3) Put(1 - side, spot + new Vector3(side == 0 ? -.3f : .3f, 0, .05f) * size);
            Go(one, 7, t => {
                if(wired) In(Me, 0, 0, .8f);
                if(t is > 2 && half == 0) { half = 1; if(kind != 3) Put(side, then); }
                if(t > 4.5f && half == 1) { half = 2; LetGo(); }
                Level(level * Math.Clamp(MathF.Min(t - 1, 4 - t), 0, 1));
                if(kind == 5 && t > 1.2f) h["legPoses"] = new[] { New("LegPose", ("Foot", foot), ("Yaw", 25f), ("Pitch", 8f), ("Knee", .2f)), New("LegPose", ("Foot", foot with { X = .1f, Y = 0 })) };
                if(kind == 4) one.Go(Here, by * Math.Clamp(t - 1.5f, 0, 1));
                if(t > 5.5f) one.Go(Here - new Vector3(0, 0, (t - 5.5f) * 1.2f), kind == 4 ? by : 0);
            });
        }
        return 0;

        void Scene(string name) { into.Write((byte)1); into.Write(name); }
        void Go(Figure one, float seconds, Action<float> moves) {
            into.Write((byte)2);
            float facing = 0, turned = -1;
            for(var i = 0; i * Dt < seconds; i++) {
                var t = i * Dt;
                moves(t);
                // (how long ago they turned is by the computer's clock: here by the frames')
                one.Stand();
                var ahead = one.Faces("n_hara");
                var yaw = MathF.Atan2(ahead.X, ahead.Z);
                if(MathF.Abs(MathF.IEEERemainder(yaw - facing, MathF.Tau)) > 1e-4f) (facing, turned) = (yaw, t);
                if(((IDictionary)h.Get("standing.leanBodies")!)[Me.Address] is { } body) Headless.Field(body.GetType(), "TurnedAt")!.SetValue(body, turned >= 0 && t - turned < .22f ? Environment.TickCount64 : 0L);
                Step(one);
                After();
                into.Write((byte)0);
                into.Write(1);
                one.Into(into);
            }
        }
    }
}
