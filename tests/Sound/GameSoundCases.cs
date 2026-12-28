using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Reflection;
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
        var folder = Directory.CreateTempSubdirectory();
        var before = CrashNote.Now;
        try {
            using var note = new CrashNote(folder.FullName, "test");
            CrashNote.Now = note;
            var view = typeof(CrashNote).GetField("view", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Seats((MemoryMappedViewAccessor)view.GetValue(note)!);
        } finally {
            CrashNote.Now = before;
            folder.Delete();
        }
    }

    private static void Seats(MemoryMappedViewAccessor view) {
        bool Marked() => view.ReadInt32(CrashNote.SoundAt) == 1;
        // The module is just the table and the word before it. Two equalizers use it.
        nint* words = stackalloc nint[17];
        for(var i = 0; i < 17; i++) words[i] = i + 20;
        var table = (nint)(words + 1);
        nint first = table, second = table;
        var a = (nint)(&first);
        var b = (nint)(&second);
        bool one = true, two = false, lost = false, refuse = true, markedBeforeSwap = false;
        int Finds(Span<RpGameSound.Mix> into) {
            var n = 0;
            if(one) into[n++] = new() { Effect = a, Known = true };
            if(two) into[n++] = new() { Effect = b, Known = true };
            return n;
        }
        bool Read(nint at, void* into, int size) {
            if(lost && at == b) return false;
            if(refuse && at == a && RpHearing.Live[0] == a) {
                markedBeforeSwap = Marked();
                return false;
            }
            Buffer.MemoryCopy((void*)at, into, size, size);
            return true;
        }
        long ms = 1000;
        RpGameSound Copy() => new(Finds, Read, table - 8, 17 * 8, () => ms);
        static void Take(RpGameSound game) => game.Step(true, 1, 0, 0, false, 1, 1);

        RpGameSound? ForGame(Func<string> version) => RpGameSound.ForGame(version, () => throw new Exception("asked for the game's module"), Finds, Read);
        Check("another game version, or no version: leave the game alone",
            ForGame(() => "unseen") == null && ForGame(() => throw new InvalidOperationException()) == null);

        var game = Copy();
        Take(game);
        Check("note marked before the swap and cleared on failure", markedBeforeSwap && !Marked() && first == table);
        refuse = false;
        two = true;
        ms += 250;
        Take(game);
        var ours = (nint*)first;
        Check("note marked while the game can call us", Marked());
        Check("two seats, only bypass and process changed", first != table && second != table && first != second &&
            ours[-1] == 20 && ours[2] == 12 && ours[5] == 15 && ours[15] == 36);
        var other = Copy();
        var otherTable = second;
        Take(other);
        Check("a second copy leaves both tables alone", !other.There && first == (nint)ours && second == otherTable && other.Dispose());

        one = false;
        ms += 250;
        Take(game);
        Check("one mix left, still marked", first == table && second == otherTable && Marked());
        two = false;
        ms += 250;
        Take(game);
        Check("both mixes gone from the search, both tables given back", !game.There && first == table && second == table && !Marked());
        two = true;
        game.Leave();   // (look again at once, without the quarter-second wait)
        ms += 199;
        Take(game);
        Check("199 ms after leaving, the seat still rests", !game.There && second == table);
        game.Leave();
        ms++;
        Take(game);
        Check("at 200 ms the second comes back in its old seat", RpHearing.Live[0] == 0 && RpHearing.Live[1] == b && second == otherTable);
        lost = true;
        two = false;
        game.Leave();
        Check("unreadable, still marked but no longer live", game.There && Marked() && RpHearing.Live[1] == 0 && RpHearing.Freed == 0);
        lost = false;
        game.Leave();
        Check("readable again, still absent from the search: restored", second == table && !game.There);
        two = true;
        ms += 250;
        Take(game);
        lost = true;
        two = false;
        ms += 250;
        Take(game);
        ms += 3001;
        Take(game);
        Check("device gone, the seat is free and the missing mix reported", game.Missed && !game.There && !Marked() && RpHearing.Freed == 0);
        lost = false;
        one = two = true;
        second = table;
        ms += 250;
        Take(game);
        Check("both seats usable again", first == (nint)ours && second == otherTable && !game.Missed);

        nint* foreign = stackalloc nint[16];
        Buffer.MemoryCopy(ours, foreign, 128, 128);
        first = (nint)foreign;
        Check("another plugin kept our table, keep the dll and free only the ears",
            !game.Dispose() && first == (nint)foreign && second == table && !Marked() && RpHearing.Freed == 4);
        game = Copy();
        ms += 250;
        Take(game);
        Check("reload leaves the foreign table alone", first == (nint)foreign && RpHearing.Live[0] == 0 && second == otherTable);
        first = table;
        ms += 250;
        Take(game);
        lost = true;
        Check("reload reuses both tables and can drop its extra dll reference",
            first == (nint)ours && second == otherTable && game.Dispose() && !Marked() && RpHearing.Freed == 8);

        game = Copy();
        lost = false;
        second = table;
        ms += 199;
        Take(game);
        Check("even an unreadable seat rests across a reload", !game.There && second == table);
        GameHooks.Closed = true;
        ms += 250;
        Take(game);
        Check("unloading: no new seat", first == table && !game.There);
        GameHooks.Closed = false;
        Take(game);
        RpHearing.Inside = 1;
        game.Dispose();
        Check("a call still inside the dll: nothing freed", RpHearing.Freed == 8);
        RpHearing.Inside = 0;
        Check("the last call has left: all four pairs freed", game.Dispose() && RpHearing.Freed == 12);

        var note = new byte[CrashNote.Size];
        BitConverter.TryWriteBytes(note.AsSpan(CrashNote.MagicAt), CrashNote.Magic);
        BitConverter.TryWriteBytes(note.AsSpan(CrashNote.LayoutAt), CrashNote.Layout);
        BitConverter.TryWriteBytes(note.AsSpan(CrashNote.BeatAt), DateTime.UtcNow.Ticks);
        Check("an older note says nothing about sound", CrashNote.Read(note)?.Text.Contains("game's sound") == false);
        note[CrashNote.SoundAt] = 1;
        Check("the game could call the dll between frames", CrashNote.Read(note)?.Text.Contains("game's sound") == true);
    }
}
