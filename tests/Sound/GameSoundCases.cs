using System;
using System.Threading;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy;

// What the dll would remember. Nothing here loads it or calls through a table.
internal static class GameHooks { internal static bool Closed; }
internal sealed class RpHearing {
    internal static readonly nint[] Live = new nint[2];
    internal static int Inside, Freed;
    internal static nint SeatSkips => 12;
    internal static nint SeatRun => 15;
    internal static void SeatTake(int k, nint effect, nint was, nint one, nint two) => Live[k] = effect;
    internal static void SeatLeave(int k) => Live[k] = 0;
    internal static int SeatInside() => Inside;
    internal RpHearing(int rate) { }
    internal nint At => 1;
    internal bool Rests => true;
    internal void Want(bool on, float drunk, float high, float faint, bool calm, double clock, double now) { }
    internal void Free() => Freed++;
}

internal static unsafe class GameSoundCases {
    internal static void Run() {
        // The module is just the table and the word before it. Two equalizers use it.
        nint* words = stackalloc nint[17];
        for(var i = 0; i < 17; i++) words[i] = i + 20;
        var table = (nint)(words + 1);
        nint first = table, second = table;
        var a = (nint)(&first);
        var b = (nint)(&second);
        bool one = true, two = true, lost = false;
        int Finds(Span<RpGameSound.Mix> into) {
            var n = 0;
            if(one) into[n++] = new() { Effect = a, Known = true };
            if(two) into[n++] = new() { Effect = b, Known = true };
            return n;
        }
        bool Read(nint at, void* into, int size) {
            if(lost && at == b) return false;
            Buffer.MemoryCopy((void*)at, into, size, size);
            return true;
        }
        RpGameSound Copy() => new(Finds, Read, table - 8, 17 * 8);
        static void Take(RpGameSound game) => game.Step(true, 1, 0, 0, false, 1, 1);

        RpGameSound? ForGame(Func<string> version) => RpGameSound.ForGame(version, () => throw new Exception("asked for the game's module"), Finds, Read);
        Check("another game version, or no version: leave the game alone",
            ForGame(() => "unseen") == null && ForGame(() => throw new InvalidOperationException()) == null);

        var game = Copy();
        Take(game);
        var ours = (nint*)first;
        Check("two seats, only bypass and process changed", first != table && second != table && first != second &&
            ours[-1] == 20 && ours[2] == 12 && ours[5] == 15 && ours[15] == 36);
        var other = Copy();
        var otherTable = second;
        Take(other);
        Check("a second copy leaves both tables alone", !other.There && first == (nint)ours && second == otherTable && other.Dispose());

        one = two = false;
        Thread.Sleep(300);   // (the next look)
        Take(game);
        Check("both mixes gone from the search, both tables given back", !game.There && first == table && second == table);
        two = true;
        Thread.Sleep(300);
        Take(game);
        Check("only the second came back, in its old seat", RpHearing.Live[0] == 0 && RpHearing.Live[1] == b && second != table);
        lost = true;
        two = false;
        Check("can't read it: no freeing and no unloading", !game.Dispose() && game.There && RpHearing.Live[1] == 0 && RpHearing.Freed == 0);
        lost = false;
        game.Leave();
        Check("readable again, still absent from the search: restored", second == table && !game.There);
        GameHooks.Closed = true;
        one = true;
        Take(game);
        Check("unloading: no new seat", first == table && !game.There);
        RpHearing.Inside = 1;
        Check("a call still inside the dll: nothing freed", !game.Dispose() && RpHearing.Freed == 0);
        RpHearing.Inside = 0;
        Check("the last call has left: all four pairs freed", game.Dispose() && RpHearing.Freed == 4);
        GameHooks.Closed = false;

        var note = new byte[CrashNote.Size];
        BitConverter.TryWriteBytes(note.AsSpan(CrashNote.MagicAt), CrashNote.Magic);
        BitConverter.TryWriteBytes(note.AsSpan(CrashNote.LayoutAt), CrashNote.Layout);
        BitConverter.TryWriteBytes(note.AsSpan(CrashNote.BeatAt), DateTime.UtcNow.Ticks);
        Check("an older note says nothing about sound", CrashNote.Read(note)?.Text.Contains("game's sound") == false);
        note[CrashNote.SoundAt] = 1;
        Check("the game could call the dll between frames", CrashNote.Read(note)?.Text.Contains("game's sound") == true);
    }
}
