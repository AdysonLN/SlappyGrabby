using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using KeptSeat = (nint Was, nint Ours, nint Last, long LeftAt);

namespace GrabbySlappy;

// The way into the game's own sound. Everything it plays - music, steps, voices, the wind - is added up into one last mix, and that goes
// through a short row of effects before it's sent to your headphones: a filter, then the equalizer from System Configuration. This sits on
// that equalizer: it still does what it did, and then ours (SlappyEars.dll) goes over the same piece of sound.
//
// None of the game's code is changed. What's changed is one address in one object: the list of functions this one equalizer is called by.
// Only while there's something to hear; sober, it's as the game left it.
internal sealed unsafe class RpGameSound(RpGameSound.Finds finds, RpGameSound.Read read, nint module, int size, Func<long>? milliseconds = null) {
    // ---- the game's side of it: the last mixes, and what's looked at in them. (Kept apart from where they're found, so it can be tried without the game)
    internal struct Mix { internal nint Effect; internal bool Known; }   // (Known: it's the equalizer, the kind it's always been)
    internal delegate int Finds(Span<Mix> into);
    internal delegate bool Read(nint at, void* into, int size);

    // Before adding a version, find what keeps the equalizer alive from read to swap, taking and giving back.
    // No lock in ClientStructs is known to do that. Unmapping it in between can crash the game.
    // Check slots 2 (IsBypassed) and 5 (Process), at most 16 functions, and SlappyEars.c's piece:
    // float* sound, then three int32s (other, frames, channels), interleaved at 48 kHz,
    // 1 to 8192 frames and 2, 8 or 16 channels.
    // Try stereo and spatial sound, switching devices while drunk, off, logout, twenty reloads
    // and upstream's plugin loaded together with ours. See testing.md.
    // 2026.11.25: the table's looked at in the game's file (six functions; 2 reads its switch, 5 takes the piece as SlappyEars.c has it), and upstream's
    // 0.1.1933 has done the same swap on it since 26 December, no crash told of. Still open is what's said above: nothing keeps the equalizer alive while
    // it's swapped, a device changed at that very moment could crash the game. On all the same because its owner asked for it, knowing that.
    private static readonly string[] KnownOn = ["2026.11.25.0000.0000"];
    internal static bool Available(Func<string> version) {
        try { return KnownOn.Length != 0 && Array.IndexOf(KnownOn, version()) >= 0; }
        catch(Exception) { return false; }
    }
    internal static RpGameSound? ForGame(Func<string> version, Func<ProcessModule> program, Finds mixes, Read carefully) {
        if(!Available(version)) return null;
        var image = program();
        return new(mixes, carefully, image.BaseAddress, image.ModuleMemorySize);
    }

    private const int Functions = 16, SkipsSlot = 2, RunSlot = 5, Seats = 2;   // (ICoreEffect: 2 IsBypassed, 5 Process)
    private const int TableSize = (Functions + 1) * 8;   // (the word before it says what it is)
    private sealed class Seat {
        internal nint Effect, Was, Ours, Last;   // (seat_of in the dll still knows Last after we've left)
        internal long LostAt, LeftAt;
        internal RpHearing? One, Two;            // (eight channels each, the sound that's all round has sixteen)
    }
    private readonly Seat[] seats = { new(), new() };
    private long Now => milliseconds?.Invoke() ?? Environment.TickCount64;
    private long looked, wantedAt, missedAt;

    // Another plugin can keep calling through our table after we've given it back. Keep at most
    // two tables (272 bytes) and one dll reference per process, nothing more per reload.
    // Only numbers cross the reload, so the old plugin itself can go away.
    private const string Kept = "GrabbySlappy.SlappyEars.v1";
    private bool owner, pinned;
    private bool Claim() {
        if(owner) return true;
        var domain = AppDomain.CurrentDomain;
        lock(domain) {
            var saved = domain.GetData(Kept);
            if(saved is true) return false;   // (another copy is using the dll's two seats)
            if(saved is KeptSeat[] kept) {
                foreach(var old in kept) if(old.Ours != 0 && ((nint*)old.Ours)[RunSlot] != RpHearing.SeatRun) return false;
                for(var k = 0; k < Seats; k++) {
                    var s = seats[k];
                    (s.Was, s.Ours, s.Last, s.LeftAt) = kept[k];
                }
                pinned = true;
            }
            domain.SetData(Kept, true);
            owner = true;
            return true;
        }
    }

    /// <summary>Still on a mix, or trying to give one back.</summary>
    internal bool There => seats[0].Effect != 0 || seats[1].Effect != 0;
    /// <summary>Wanted for three seconds, and there's no last mix to be found. (Looked for all the same: there may be no headphones on)</summary>
    internal bool Missed => missedAt != 0 && !There && Now - missedAt > 3000;
    /// <summary>Why the last look failed.</summary>
    internal string? Why { get; private set; }

    /// <summary>Every frame (the UI): what's wanted. Takes its place when there's something, gives it back when that's gone.</summary>
    internal void Step(bool on, float drunk, float high, float out_, bool calm, double clock, double now) {
        if(GameHooks.Closed) return;
        foreach(var s in seats) { s.One?.Want(on, drunk, high, out_, calm, clock, now); s.Two?.Want(on, drunk, high, out_, calm, clock, now); }
        if(on) {
            wantedAt = Now;
            Come();
            if(Array.Exists(seats, s => s.Effect != 0 && s.LostAt == 0)) missedAt = 0; else if(missedAt == 0) missedAt = wantedAt;
            return;
        }
        missedAt = 0;
        if(!There) return;
        // (faded out, or there's nothing playing for it to fade)
        if(Array.TrueForAll(seats, s => s.Effect == 0 || s.One!.Rests) || Now - wantedAt > 1500) Leave();
    }

    private void Come() {
        // (four times a second is plenty)
        var now = Now;
        if(looked != 0 && now - looked < 250) return;
        looked = now;
        Span<Mix> mixes = stackalloc Mix[Seats];
        var n = Math.Min(finds(mixes), Seats);
        Why = null;
        for(var i = 0; i < n; i++) if(!mixes[i].Known) {
            Why = "its equalizer isn't the one known here";
            n = 0;
            break;
        }
        if(n > 0 && !Claim()) return;
        for(var k = 0; k < Seats; k++) {
            var s = seats[k];
            if(s.Effect == 0) continue;
            var still = false;
            for(var i = 0; i < n; i++) still |= mixes[i].Effect == s.Effect;
            if(!still || s.LostAt != 0 || !PointsAt(s.Effect, s.Ours)) GiveBack(k);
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
            if(s.LeftAt != 0 && (Now - s.LeftAt < 200 || RpHearing.SeatInside() != 0)) continue;
            // Another copy of the plugin sees the same equalizer, but its table isn't in the game.
            nint was;
            if(!read(effect, &was, 8) || module == 0 || size < TableSize || (nuint)(was - 8 - module) > (nuint)(size - TableSize)) continue;
            // Never rewrite a table a sound thread could have seen.
            if(s.Was == 0) {
                if(s.Ours == 0) s.Ours = (nint)NativeMemory.Alloc(TableSize) + 8;
                if(!read(was - 8, (void*)(s.Ours - 8), TableSize)) continue;
                ((nint*)s.Ours)[SkipsSlot] = RpHearing.SeatSkips; ((nint*)s.Ours)[RunSlot] = RpHearing.SeatRun;
            } else if(s.Was != was) continue;
            s.One ??= new RpHearing(48000); s.Two ??= new RpHearing(48000);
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

    // A mix can disappear before its equalizer does. Try to restore it for three seconds,
    // then let a new device have the seat. The old table stays callable either way.
    private void GiveBack(int k, bool unloading = false) {
        var s = seats[k];
        if(s.Effect == 0) return;
        if(s.LostAt == 0) { RpHearing.SeatLeave(k); s.LostAt = Now; }
        nint at;
        if(!read(s.Effect, &at, 8)) {
            if(!unloading && Now - s.LostAt < 3000) return;
        } else if(at == s.Ours) Interlocked.CompareExchange(ref *(nint*)s.Effect, s.Was, s.Ours);
        s.LeftAt = Now;
        s.Effect = 0;
        s.LostAt = 0;
        CrashNote.Now?.GameSound(There);
    }

    /// <summary>Gives it back: as the game left it.</summary>
    internal void Leave() {
        looked = 0;
        for(var k = 0; k < Seats; k++) GiveBack(k);
    }

    /// <summary>May this load's reference to the dll go? The first one that put a table out stays.</summary>
    internal bool Dispose() {
        var published = seats[0].Was != 0 || seats[1].Was != 0;
        if(!owner) return !published || pinned;
        for(var k = 0; k < Seats; k++) GiveBack(k, unloading: true);
        if(published) {
            // A late call sees live off. Only calls already inside can still use the ears.
            // If one sticks, keep its buffers and leave the seats claimed until the game ends.
            var till = Stopwatch.GetTimestamp();
            while(RpHearing.SeatInside() > 0 && Stopwatch.GetElapsedTime(till).TotalSeconds < 2) Thread.Sleep(1);
            if(RpHearing.SeatInside() > 0) return pinned;
        }
        var kept = new KeptSeat[Seats];
        for(var k = 0; k < Seats; k++) {
            var s = seats[k];
            if(s.Was == 0 && s.Ours != 0) { NativeMemory.Free((void*)(s.Ours - 8)); s.Ours = 0; }
            kept[k] = (s.Was, s.Ours, s.Last, s.LeftAt);
            s.One?.Free(); s.Two?.Free();
            s.One = s.Two = null;
        }
        AppDomain.CurrentDomain.SetData(Kept, published ? kept : null);
        owner = false;
        return !published || pinned;
    }
}
