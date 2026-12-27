using System;
using System.Numerics;

namespace GrabbySlappy.Tests;

// Someone on their knees, put right for how they're drawn (source/LegsDrawn.cs), frame by frame as in the bone update: a hand on them or a
// leash on their skin takes their bones halfway through it, still standing - they stay where they are. No game needed.
internal static class Program {
    private static int failed;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(saw == null ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    /// <summary>One knee: where the game has it standing, where a kneel wants it, how much higher Customize+ has it drawn.</summary>
    private sealed class Someone(float customize = 0) {
        private const float Standing = .511f, Floor = .058f, Dt = 1 / 60f;
        private const int Knee = 3;
        private readonly LegsDrawn legs = new();
        private Matrix4x4[] taken = new Matrix4x4[8];   // (Body.Pre: whoever takes the bones writes over it)
        private float putRight;
        private int frame;
        public float Off;                               // (how far off the floor the knee's drawn, m)

        private void Take(float knee) { for(var i = 0; i < taken.Length; i++) taken[i] = Matrix4x4.CreateTranslation(0, knee, 0); }

        public void NewBody(int bones) { taken = new Matrix4x4[bones]; legs.Forget(); }

        /// <summary>A frame. takes: how often their bones are taken before the kneel. drawn: false - not measured in this one.</summary>
        public void Frame(int takes = 0, bool drawn = true) {
            frame++;
            for(var i = 0; i < takes; i++) Take(Standing);
            // (as KissLegsApply does it)
            var by = legs.Known(frame - 1) && legs.Has(Knee) ? Math.Clamp(legs.Up(Knee), -.12f, .12f) : putRight;
            putRight += (by - putRight) * MathF.Min(1, Dt / .08f);
            var knee = Floor - putRight;
            Take(knee);
            legs.Left(taken, frame);
            Off = knee + customize - Floor;
            if(!drawn) return;
            var shown = new Matrix4x4[taken.Length];
            Array.Fill(shown, Matrix4x4.CreateTranslation(0, knee + customize, 0));
            legs.Drawn(shown);
        }

        public Someone Knelt() { for(var i = 0; i < 120; i++) Frame(); return this; }

        /// <summary>The furthest off the floor in two seconds, mm.</summary>
        public float Most(Action<int> frame) {
            var most = 0f;
            for(var i = 0; i < 120; i++) { frame(i); most = MathF.Max(most, MathF.Abs(Off) * 1000); }
            return most;
        }
    }

    private static int Main() {
        static string Mm(float mm) => $"{mm:0.0} mm at most";
        foreach(var (who, customize) in new[] { ("on their knees", 0f), ("longer legs by Customize+", -.03f), ("shorter ones", .02f) }) {
            var them = new Someone(customize).Knelt();
            Check($"{who}: the knees on the floor", MathF.Abs(them.Off) < .001f, Mm(MathF.Abs(them.Off) * 1000));
            var most = them.Most(_ => them.Frame(1));
            Check("...a hand laid on them: they stay there", most < 1, Mm(most));
            most = them.Most(_ => them.Frame(5));
            Check("...hands and leashes at once: too", most < 1, Mm(most));
            most = them.Most(i => them.Frame(i / 10 % 2));
            Check("...on and off again and again: too", most < 1, Mm(most));
            most = them.Most(i => them.Frame(1, i % 3 != 0));
            Check("...not measured in some frames: too", most < 1, Mm(most));
        }
        {
            var legs = new LegsDrawn();
            Check("nothing's known before they've been drawn", !legs.Known(0) && !legs.Has(0));
            var bones = new Matrix4x4[4];
            legs.Left(bones, 7);
            Check("...left, not drawn yet: not", !legs.Known(7) && !legs.Has(0));
            legs.Drawn(new Matrix4x4[4]);
            Check("...drawn: that frame's, no other's", legs.Known(7) && !legs.Known(6) && !legs.Known(8));
            Check("...no bone there isn't", legs.Has(3) && !legs.Has(4) && !legs.Has(-1));
            legs.Left(new Matrix4x4[6], 8);
            Check("...more bones than were drawn: none compared", !legs.Has(0));
            legs.Forget();
            Check("...another body: nothing's known", !legs.Known(8) && !legs.Has(0));
            var them = new Someone(.02f).Knelt();
            them.NewBody(12);
            var most = them.Most(_ => them.Frame(1));
            Check("their body changed while they kneel, a hand on them: they stay there", most < 1, Mm(most));
        }
        Console.WriteLine(failed == 0 ? "all fine" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
