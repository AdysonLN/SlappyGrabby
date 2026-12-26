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
internal sealed unsafe class RpGameSound(RpGameSound.Finds finds, RpGameSound.Read read, nint module, int size) {
    // ---- the game's side of it: the last mixes, and what's looked at in them. (Kept apart from where they're found, so it can be tried without the game)
    internal struct Mix { internal nint Effect; internal bool Known; }   // (Known: it's the equalizer, the kind it's always been)
    internal delegate int Finds(Span<Mix> into);
    internal delegate bool Read(nint at, void* into, int size);

    // Finding the equalizer doesn't prove the slots and the sound block are still the same.
    // Add a version only after looking at both in the game.
    private static readonly string[] KnownOn = [];
    internal static bool Known(Func<string> version) {
        try { return Array.IndexOf(KnownOn, version()) >= 0; }
        catch(Exception) { return false; }
    }

    private const int Functions = 16, SkipsSlot = 2, RunSlot = 5, Seats = 2;   // (ICoreEffect: 2 IsBypassed, 5 Process)
    private const int TableSize = (Functions + 1) * 8;   // (the word before it says what it is)
    private sealed class Seat {
        internal nint Effect, Was, Ours, Last;   // (seat_of in the dll still knows Last after we've left)
        internal bool Lost;                      // (can't read Effect: it may still point at Ours)
        internal long LeftAt;
        internal RpHearing? One, Two;            // (eight channels each, the sound that's all round has sixteen)
    }
    private readonly Seat[] seats = { new(), new() };
    private readonly Lock gate = new();   // (unloading waits for a UI step already in here; the sound thread never takes it)
    private long looked, wantedAt, missedAt;

    /// <summary>Can the game still be using our table?</summary>
    internal bool There => seats[0].Effect != 0 || seats[1].Effect != 0;
    /// <summary>Wanted for three seconds, and there's no last mix to be found. (Looked for all the same: there may be no headphones on)</summary>
    internal bool Missed => missedAt != 0 && !There && Stopwatch.GetElapsedTime(missedAt).TotalSeconds > 3;
    /// <summary>Why the last look failed.</summary>
    internal string? Why { get; private set; }

    /// <summary>Every frame (the UI): what's wanted. Takes its place when there's something, gives it back when that's gone.</summary>
    internal void Step(bool on, float drunk, float high, float out_, bool calm, double clock, double now) {
        using var held = gate.EnterScope();
        if(GameHooks.Closed) return;
        foreach(var s in seats) { s.One?.Want(on, drunk, high, out_, calm, clock, now); s.Two?.Want(on, drunk, high, out_, calm, clock, now); }
        if(on) {
            wantedAt = Stopwatch.GetTimestamp();
            Come();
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
        Why = null;
        for(var i = 0; i < n; i++) if(!mixes[i].Known) {
            Why = "its equalizer isn't the one known here";
            n = 0;
            break;
        }
        for(var k = 0; k < Seats; k++) {
            var s = seats[k];
            if(s.Effect == 0) continue;
            var still = false;
            for(var i = 0; i < n; i++) still |= mixes[i].Effect == s.Effect;
            if(!still || s.Lost || !PointsAt(s.Effect, s.Ours)) GiveBack(k);
        }
        for(var i = 0; i < n; i++) {
            var effect = mixes[i].Effect;
            if(effect == 0 || seats[0].Effect == effect || seats[1].Effect == effect) continue;
            // (the dll looks at seat 1 first, even when it isn't live)
            var k = seats[0].Effect == 0 ? 0 : 1;
            if(seats[1].Last == effect) k = 1;
            var s = seats[k];
            if(s.Effect != 0 || GameHooks.Closed) continue;
            // (a call through the old table may be on its way in)
            if(s.LeftAt != 0 && (Stopwatch.GetElapsedTime(s.LeftAt).TotalMilliseconds < 200 || RpHearing.SeatInside() != 0)) continue;
            // Another copy of the plugin sees the same equalizer, but its table isn't in the game.
            nint was;
            if(!read(effect, &was, 8) || module == 0 || size < TableSize || (nuint)(was - 8 - module) > (nuint)(size - TableSize)) continue;
            s.One ??= new RpHearing(48000); s.Two ??= new RpHearing(48000);
            // (its list of functions, copied: two of them ours, the rest the game's own. The one before the first says what it is: that too)
            if(s.Ours == 0) s.Ours = (nint)NativeMemory.Alloc(TableSize) + 8;
            if(!read(was - 8, (void*)(s.Ours - 8), TableSize)) continue;
            ((nint*)s.Ours)[SkipsSlot] = RpHearing.SeatSkips; ((nint*)s.Ours)[RunSlot] = RpHearing.SeatRun;
            if(GameHooks.Closed) return;
            RpHearing.SeatTake(k, effect, was, s.One.At, s.Two.At);
            s.Last = effect;
            CrashNote.Now?.GameSound(true);
            if(GameHooks.Closed || !PointsAt(effect, was) || Interlocked.CompareExchange(ref *(nint*)effect, s.Ours, was) != was) {
                RpHearing.SeatLeave(k);
                CrashNote.Now?.GameSound(There);
                continue;
            }
            (s.Was, s.Effect) = (was, effect);
            if(GameHooks.Closed) { Leave(); return; }
        }
    }

    private bool PointsAt(nint effect, nint table) {
        nint at;
        return read(effect, &at, 8) && at == table;
    }

    // A mix missing from the search says nothing about the object we changed. Keep its seat
    // until we can see for ourselves that it no longer has our table.
    private void GiveBack(int k) {
        var s = seats[k];
        if(s.Effect == 0) return;
        if(!s.Lost) RpHearing.SeatLeave(k);
        s.Lost = true;
        nint at;
        if(!read(s.Effect, &at, 8)) return;
        if(at == s.Ours) Interlocked.CompareExchange(ref *(nint*)s.Effect, s.Was, s.Ours);
        s.LeftAt = Stopwatch.GetTimestamp();
        s.Effect = 0;
        s.Lost = false;
        CrashNote.Now?.GameSound(There);
    }

    /// <summary>Gives it back: as the game left it.</summary>
    internal void Leave() {
        using var held = gate.EnterScope();
        looked = 0;
        for(var k = 0; k < Seats; k++) GiveBack(k);
    }

    /// <summary>(Unloading) given back, and nobody's still in it. No: then what it needs has to be left lying.</summary>
    internal bool Dispose() {
        using var held = gate.EnterScope();
        Leave();
        if(There) return false;
        // (the sound's thread may be on its way in with the old address in hand: long past that)
        var leftAt = Math.Max(seats[0].LeftAt, seats[1].LeftAt);
        if(leftAt != 0) {
            var since = Stopwatch.GetElapsedTime(leftAt).TotalMilliseconds;
            if(since < 200) Thread.Sleep((int)Math.Ceiling(200 - since));
            var till = Stopwatch.GetTimestamp();
            while(RpHearing.SeatInside() > 0 && Stopwatch.GetElapsedTime(till).TotalSeconds < 2) Thread.Sleep(1);
            if(RpHearing.SeatInside() > 0) return false;
            Thread.Sleep(10);   // (the count drops just before the return from the dll)
            if(RpHearing.SeatInside() > 0) return false;
        }
        foreach(var s in seats) { if(s.Ours != 0) NativeMemory.Free((void*)(s.Ours - 8)); s.One?.Free(); s.Two?.Free(); (s.Ours, s.One, s.Two) = (0, null, null); }
        return true;
    }
}
