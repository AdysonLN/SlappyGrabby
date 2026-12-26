using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace GrabbySlappy;

// The way into the game's own sound. Everything it plays - music, steps, voices, the wind - is added up into one last mix, and that goes
// through a short row of effects before it's sent to your headphones: a filter, then the equalizer from System Configuration. This sits on
// that equalizer: it still does what it did, and then ours (SlappyEars.dll) goes over the same piece of sound.
//
// None of the game's code is changed. What's changed is one address in one object: the list of functions this one equalizer is called by.
// Only while there's something to hear; sober, it's as the game left it.
internal sealed unsafe class RpGameSound {
    // ---- the game's side of it: the last mixes, and what's looked at in them. (Kept apart from where they're found, so it can be tried without the game)
    internal struct Mix { internal nint Effect; internal bool Known; }   // (Known: it's the equalizer, the kind it's always been)
    internal delegate int Finds(Span<Mix> into);
    private readonly Finds finds;
    internal RpGameSound(Finds finds) { this.finds = finds; }

    private const int Functions = 16, SkipsSlot = 2, RunSlot = 5, Seats = 2;   // (ICoreEffect: 2 IsBypassed, 5 Process)
    // (One, Two: a pair of ears has eight channels, the sound that's all round has sixteen)
    private sealed class Seat { internal nint Effect, Was, Ours; internal RpHearing? One, Two; }
    private readonly Seat[] seats = { new(), new() };
    private long leftAt, looked, wantedAt, missedAt;

    /// <summary>Is it in the game's sound now?</summary>
    internal bool There => seats[0].Effect != 0 || seats[1].Effect != 0;
    /// <summary>Wanted for three seconds, and there's no last mix to be found. (Looked for all the same: there may be no headphones on)</summary>
    internal bool Missed => missedAt != 0 && !There && Stopwatch.GetElapsedTime(missedAt).TotalSeconds > 3;
    /// <summary>Why it isn't tried any more, till the plugin's loaded anew.</summary>
    internal string? Why { get; private set; }

    /// <summary>Every frame (the UI): what's wanted. Takes its place when there's something, gives it back when that's gone.</summary>
    internal void Step(bool on, float drunk, float high, float out_, bool calm, double clock, double now) {
        foreach(var s in seats) { s.One?.Want(on, drunk, high, out_, calm, clock, now); s.Two?.Want(on, drunk, high, out_, calm, clock, now); }
        if(on) {
            wantedAt = Stopwatch.GetTimestamp();
            if(Why == null) Come();
            if(There) missedAt = 0; else if(missedAt == 0) missedAt = wantedAt;
            return;
        }
        missedAt = 0;
        if(!There) return;
        // (faded out, or there's nothing playing for it to fade)
        if(Array.TrueForAll(seats, s => s.Effect == 0 || s.One!.Rests) || Stopwatch.GetElapsedTime(wantedAt).TotalSeconds > 1.5) Leave();
    }

    private void Come() {
        // (four times a second is plenty)
        var now = Stopwatch.GetTimestamp();
        if(looked != 0 && Stopwatch.GetElapsedTime(looked, now).TotalSeconds < .25) return;
        looked = now;
        Span<Mix> mixes = stackalloc Mix[Seats];
        var n = Math.Min(finds(mixes), Seats);
        // (the game made its sound anew - another device, another setting: what was ours is gone, and isn't touched again)
        for(var k = 0; k < Seats; k++) {
            var s = seats[k];
            if(s.Effect == 0) continue;
            var still = false;
            for(var i = 0; i < n; i++) still |= mixes[i].Effect == s.Effect;
            if(!still || Volatile.Read(ref *(nint*)s.Effect) != s.Ours) { RpHearing.SeatLeave(k); s.Effect = 0; leftAt = now; }
        }
        for(var i = 0; i < n; i++) {
            var effect = mixes[i].Effect;
            if(effect == 0 || seats[0].Effect == effect || seats[1].Effect == effect) continue;
            if(!mixes[i].Known) { Why = "its equalizer isn't the one known here"; Leave(); return; }
            var k = seats[0].Effect == 0 ? 0 : 1;
            var s = seats[k];
            var was = *(nint*)effect;
            if(s.Effect != 0 || was == 0 || was == s.Ours) return;
            s.One ??= new RpHearing(48000); s.Two ??= new RpHearing(48000);
            // (its list of functions, copied: two of them ours, the rest the game's own. The one before the first says what it is: that too)
            if(s.Ours == 0) s.Ours = (nint)NativeMemory.Alloc((Functions + 1) * 8) + 8;
            Buffer.MemoryCopy((void*)(was - 8), (void*)(s.Ours - 8), (Functions + 1) * 8, (Functions + 1) * 8);
            ((nint*)s.Ours)[SkipsSlot] = RpHearing.SeatSkips; ((nint*)s.Ours)[RunSlot] = RpHearing.SeatRun;
            RpHearing.SeatTake(k, effect, was, s.One.At, s.Two.At);
            (s.Was, s.Effect) = (was, effect);
            Thread.MemoryBarrier();
            if(Interlocked.CompareExchange(ref *(nint*)effect, s.Ours, was) != was) { RpHearing.SeatLeave(k); s.Effect = 0; }
        }
    }

    /// <summary>Gives it back: as the game left it.</summary>
    internal void Leave() {
        looked = 0;
        if(!There) return;
        Span<Mix> mixes = stackalloc Mix[Seats];
        var n = Math.Min(finds(mixes), Seats);
        for(var k = 0; k < Seats; k++) {
            var s = seats[k];
            if(s.Effect == 0) continue;
            // (only if it's still there, and still ours to give back)
            for(var i = 0; i < n; i++) if(mixes[i].Effect == s.Effect) Interlocked.CompareExchange(ref *(nint*)s.Effect, s.Was, s.Ours);
            RpHearing.SeatLeave(k);
            s.Effect = 0;
            leftAt = Stopwatch.GetTimestamp();
        }
    }

    /// <summary>(Unloading) given back, and nobody's still in it. No: then what it needs has to be left lying.</summary>
    internal bool Dispose() {
        Leave();
        // (the sound's thread may be on its way in with the old address in hand: long past that)
        if(leftAt != 0) {
            var since = Stopwatch.GetElapsedTime(leftAt).TotalMilliseconds;
            if(since < 200) Thread.Sleep((int)(200 - since));
            var till = Stopwatch.GetTimestamp();
            while(RpHearing.SeatInside() > 0 && Stopwatch.GetElapsedTime(till).TotalSeconds < 2) Thread.Sleep(1);
            if(RpHearing.SeatInside() > 0) return false;
        }
        foreach(var s in seats) { if(s.Ours != 0) NativeMemory.Free((void*)(s.Ours - 8)); s.One?.Free(); s.Two?.Free(); (s.Ours, s.One, s.Two) = (0, null, null); }
        return true;
    }
}
