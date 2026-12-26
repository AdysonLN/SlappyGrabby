using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace GrabbySlappy;

// What drink and smoke do to what you hear: how much of what. Everything there is to tune is in For, below; SlappyEars.dll does it to the
// sound (Ears/SlappyEars.c). Used for the plugin's own sounds and for the game's (RpEars.cs).
//
// Drunk: the pitch swims, the ears close and open again, speech goes first, a second one comes a moment late, and it leans to one side as
// the picture tips. High: slow, wide, a hollow that wanders through it, and it's all said again further off. Passed out: through a wall.
internal sealed unsafe class RpHearing {
    /// <summary>As in SlappyEars.c, in the same order.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Numbers {
        internal fixed float Deep[3], Hz[3];                               // three slow waves it's late by: seconds, times a second
        internal float Second, Again, GainSecond, GainAgain;               // a second one a moment later; said again further off: seconds, how loud
        internal float Feeds, Dark, Thin, Low, Dip, Muffle;                // how much of that comes round again, how dull, how thin; the ears; speech
        internal float Hollow; internal fixed float TurnL[4], TurnR[4], TurnC[4];
        internal float Wide, Left, Right, All;
    }

    private static float S(float a, float b, float x) { x = Math.Clamp((x - a) / (b - a), 0, 1); return x * x * (3 - 2 * x); }
    private static float Db(float db) => MathF.Pow(10, db / 20);

    /// <param name="drunk">0 to 1, and so are the others. out_: passed out.</param>
    /// <param name="calm">Nothing that swims, wanders or leans.</param>
    /// <param name="clock">The picture's time, seconds: they tip together.</param>
    internal static Numbers For(float drunk, float high, float out_, bool calm, double clock, float rate) {
        static float In(float x) => x > 0 ? MathF.Min(x, 1) : 0;           // (not a number: none)
        float d = In(drunk), h = In(high), o = In(out_), t = (float)(clock % 100000);
        float Pole(float hz) => 1 - MathF.Exp(-MathF.Tau * MathF.Min(hz, rate * .45f) / rate);
        float Turn(float hz) { var w = MathF.Tan(MathF.PI * MathF.Min(hz, rate * .4f) / rate); return (1 - w) / (1 + w); }
        var n = new Numbers();
        // the pitch. How late the sound is goes up and down in waves that never meet; how fast that changes is how far off the pitch is.
        // Cents (a semitone is 100) at the most: tipsy 8, drunk 19, wasted 38; high 21, and much slower
        var much = .10f * d + .90f * d * d;
        (n.Hz[0], n.Hz[1], n.Hz[2]) = (.23f, .37f, .073f);
        if(!calm) (n.Deep[0], n.Deep[1], n.Deep[2]) = (.0077f * much, .0048f * much, .0262f * h);
        // the ears: a little shut, open again, not in time with anything
        var ears = calm ? 0 : .6f * MathF.Sin(t * .57f) + .4f * MathF.Sin(t * .91f + 2);
        var hz = 10500 * MathF.Pow(.12f, S(.05f, 1, d)) * MathF.Pow(2, .65f * d * ears);
        n.Low = Pole(MathF.Max(1 / (1 / hz + o * o / 260), 160));
        n.Muffle = 1 - (1 - .88f * S(.04f, .95f, d)) * (1 - .30f * h) * (1 - .985f * S(0, .8f, o));
        // speech: a wide dip round 1 kHz
        n.Dip = 1 - Db(-7 * S(.1f, 1, d) * (1 - .5f * o));
        // a second one
        n.Second = .074f + (calm ? 0 : .011f * MathF.Sin(t * .33f + 1));
        n.GainSecond = .52f * S(.28f, .95f, d);
        // said again, further off
        n.Again = .335f + (calm ? 0 : .012f * MathF.Sin(t * .21f));
        n.GainAgain = .46f * S(0, .9f, h);
        n.Feeds = .40f * S(0, .9f, h);
        (n.Dark, n.Thin) = (Pole(2100), Pole(220));                        // (between these two, Hz)
        // the hollow: left and right go opposite ways
        n.Hollow = .62f * S(0, .8f, h);
        var go = calm ? 0 : MathF.Sin(t * .42f);
        ReadOnlySpan<float> at = [260, 640, 1500, 3400];
        for(var i = 0; i < 4; i++) { n.TurnL[i] = Turn(at[i] * MathF.Pow(2, 1.1f * go)); n.TurnR[i] = Turn(at[i] * MathF.Pow(2, -1.1f * go)); n.TurnC[i] = Turn(at[i]); }
        // how wide, and which side: the picture's own tipping (MoodCore.hlsli). The ear that's up hears less
        n.Wide = 1 + .45f * h - .25f * d * (1 - h);
        var leans = calm ? 0 : d * d * (MathF.Sin(t * .41f) + .5f * MathF.Sin(t * .23f + 1.7f)) / 1.5f;
        (n.Left, n.Right) = (1 - .36f * MathF.Max(0, leans), 1 - .36f * MathF.Max(0, -leans));
        n.All = (1 - .10f * d) * (1 - .78f * o);
        return n;
    }

    // ---- SlappyEars.dll
    private static nint library;
    private static delegate* unmanaged<nint, float, float, void> begin;
    private static delegate* unmanaged<nint, float*, int, double, void> want;
    private static delegate* unmanaged<nint, int> rests;
    private static delegate* unmanaged<nint, float*, int, int, int, void> process;
    internal static delegate* unmanaged<int, nint, nint, nint, nint, void> SeatTake;
    internal static delegate* unmanaged<int, void> SeatLeave;
    internal static delegate* unmanaged<int> SeatInside;
    internal static nint SeatSkips, SeatRun;
    private static int size;
    internal static bool Loaded => Volatile.Read(ref library) != 0;

    /// <summary>(Beside the frame: the disk, a virus scanner) there after it, or it throws what went wrong.</summary>
    internal static void Load(string path) {
        if(Loaded) return;
        if(!NativeLibrary.TryLoad(path, out var from)) throw new InvalidOperationException("SlappyEars.dll isn't there, or Windows won't have it");
        try {
            nint Of(string name) => NativeLibrary.GetExport(from, name);
            size = ((delegate* unmanaged<int>)Of("ears_size"))();
            var numbers = ((delegate* unmanaged<int>)Of("ears_numbers"))();
            if(numbers * 4 != sizeof(Numbers)) throw new InvalidOperationException("SlappyEars.dll is of another version");
            begin = (delegate* unmanaged<nint, float, float, void>)Of("ears_begin"); want = (delegate* unmanaged<nint, float*, int, double, void>)Of("ears_want");
            rests = (delegate* unmanaged<nint, int>)Of("ears_rests"); process = (delegate* unmanaged<nint, float*, int, int, int, void>)Of("ears_process");
            SeatTake = (delegate* unmanaged<int, nint, nint, nint, nint, void>)Of("seat_take"); SeatLeave = (delegate* unmanaged<int, void>)Of("seat_leave"); SeatInside = (delegate* unmanaged<int>)Of("seat_inside");
            (SeatSkips, SeatRun) = (Of("seat_skips"), Of("seat_run"));
        } catch(Exception) { NativeLibrary.Free(from); throw; }
        Volatile.Write(ref library, from);   // (last: whoever sees it has all of the above)
    }
    /// <summary>(Unloading) only once nobody's in it.</summary>
    internal static void Unload() { if(library == 0) return; var from = library; library = 0; NativeLibrary.Free(from); }

    // ---- one pair of ears
    private readonly nint at; private readonly float rate;
    internal nint At => at;
    internal RpHearing(int rate) {
        this.rate = rate;
        at = (nint)NativeMemory.AlignedAlloc((nuint)size, 64);
        NativeMemory.Clear((void*)at, (nuint)size);
        begin(at, rate, MathF.Tan(MathF.PI * 1000 / rate));
    }
    internal void Free() => NativeMemory.AlignedFree((void*)at);

    /// <summary>Every frame (the UI).</summary>
    internal void Want(bool on, float drunk, float high, float out_, bool calm, double clock, double now) {
        var n = For(drunk, high, out_, calm, clock, rate);
        want(at, (float*)&n, on ? 1 : 0, now);
    }
    /// <summary>Nothing of it left: what goes in comes out, to the last bit.</summary>
    internal bool Rests => rests(at) != 0;
    /// <summary>Interleaved, in place. first: the channel that goes first (16 channels: two pairs of ears, one for each half).</summary>
    internal void Process(float* sound, int frames, int channels, int first = 0) => process(at, sound, frames, channels, first);
}
