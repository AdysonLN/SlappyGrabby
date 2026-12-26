using System;
using System.Collections.Generic;
using System.Text;

namespace GrabbySlappy;

/// <summary>Your state, as pairs are told of it: put together by a list of writers, one for each feature, in the order their words have always
/// had. Some 30 times a second it's looked at whether there's anything new in it, and what's new goes out, ten times a second at most.
/// Told by comparing, not by a flag that each feature would have to set: one forgotten, and pairs would never hear of it.
/// What's too much for one message is left out here too, a level at a time, then by StateTrim.</summary>
/// <param name="parts">Who writes, in order.</param>
/// <param name="send">To the server.</param>
/// <param name="stamp">Goes with it, but is nothing new by itself: the moment it's sent.</param>
/// <param name="pages">What's told a few at a time, in the room that's left (bytes): each is asked every time, and goes even with nothing else new.</param>
internal sealed class StateOut(StateOut.Part[] parts, Action<string> send, Func<string> stamp, params Func<int, string>[] pages) {
    /// <summary>How much is left out, each with those before it: your props - how things of yours look too (your tip, your cum, plaps, being
    /// rocked, lips, how your leashes sit) - jiggle, mouth and holes too. In that order, and nothing more: only what a pair's plugin,
    /// 0.1.1885's too, has something of its own for or keeps as it was. All the rest means "off", "no" or "never" by not being there: an
    /// animation or a hold would end, a refusal be taken back, what's counted be done over again. Then your yes to hands and leashes, but for
    /// those near you (HandConsent.cs). Still too long: StateTrim.</summary>
    internal const int Props = 1, Looks = 2, Moves = 3, FarYes = 4;
    private const int Never = int.MaxValue;
    private const int MostBytes = 7900, Spared = 60;   // (the relay takes 8 KB at most; spared: for the stamp)

    /// <summary>One feature's words, each with its comma before it.</summary>
    /// <param name="Write">Adds them; handed how much is left out.</param>
    internal sealed record Part(string Name, Action<StringBuilder, int> Write) {
        /// <param name="gone">Left out whole from there on.</param>
        internal Part(string name, Action<StringBuilder> write, int gone = Never) : this(name, (text, without) => { if(without < gone) write(text); }) { }
        internal Part(string name, Func<string> words, int gone = Never) : this(name, (text, without) => { if(without < gone) text.Append(words()); }) { }
    }

    private readonly StringBuilder text = new(4096);
    private readonly (int From, int Length)[] at = new (int, int)[parts.Length];   // (each one's words in it)
    private readonly string[] last = Array.ConvertAll(parts, _ => string.Empty);   // (...as they last went out)
    private readonly HashSet<string> failedSaid = new();
    private string sent = string.Empty;
    private DateTime sentAt;
    private long lookedAt;
    private (object?, object?, bool?, bool?) held;
    private int leftOutSaid;   // (as much of it as was said to be left out)
    private bool tooMuchSaid;

    /// <summary>It goes out again with nothing new in it: the server has forgotten it.</summary>
    internal void Again() => sent = string.Empty;

    /// <summary>Nothing's been said yet: another connection, maybe another character.</summary>
    internal void Anew() {
        sent = string.Empty;
        Array.Fill(last, string.Empty);
    }

    /// <summary>All of it. A writer that throws costs the rest nothing: its words stay as pairs last had them - left out, they'd take them for "no"
    /// or "over" - and it's said once.</summary>
    internal StringBuilder Write(int without) {
        text.Clear().Append("{\"v\":1");
        for(var i = 0; i < parts.Length; i++) {
            var from = text.Length;
            try {
                parts[i].Write(text, without);
                Readable(from);
            }
            catch(Exception ex) {
                text.Length = from;
                text.Append(last[i]);
                if(failedSaid.Add(parts[i].Name)) Log.Error(ex, $"[sync] what pairs are told of your {new OurText(parts[i].Name)} couldn't be put together - it stays as they last heard");
            }
            at[i] = (from, text.Length - from);
        }
        return text.Append('}');
    }

    /// <summary>(UI, every frame) sent, if it's time and there's something new.</summary>
    /// <param name="holding">What your hands have hold of: with that another, it's looked at at once.</param>
    /// <returns>It went out.</returns>
    internal bool Send((object?, object?, bool?, bool?) holding) {
        // at most ~10 a second (the last one always goes: it's built and sent once the wait is over)
        if((DateTime.UtcNow - sentAt).TotalSeconds < 0.1) return false;
        // (put together to see if anything's new: some 30 times a second, not every frame. A hand that takes hold, lets go or slaps: at once)
        if(holding == held && Environment.TickCount64 - lookedAt is >= 0 and < 30) return false;
        (held, lookedAt) = (holding, Environment.TickCount64);
        var without = 0;
        var built = Write(without);
        var size = Bytes(built);
        // (more than there's room for: some of it left out, before nothing goes at all)
        while(size > MostBytes - Spared && without < FarYes) {
            built = Write(++without);
            size = Bytes(built);
        }
        // (still: the longest of the rest, never what you refuse or let go of)
        List<string>? gone = null;
        if(size > MostBytes - Spared) {
            without = FarYes + 1;
            built = new StringBuilder(StateTrim.Fit(built.ToString(), MostBytes - Spared, gone = new()));
            size = Bytes(built);
        }
        if(without > leftOutSaid) Log.Warning($"[sync] too much at once: your props{(without < Looks ? "" : without < Moves ? " and how things of yours look" : without < FarYes ? ", how things of yours look and your jiggle" : ", how things of yours look, your jiggle and your yes to who's further off")} aren't sent for now{(gone == null ? "" : ", nor the longest of the rest: ")}{new OurText(gone == null ? "" : string.Join(", ", gone))}, the rest is");
        if(without == 0 || without > leftOutSaid) leftOutSaid = without;
        var with = stamp();
        var room = MostBytes - size - with.Length;
        var page = string.Empty;
        foreach(var next in pages) if(room >= page.Length) page += next(room - page.Length);
        // (the same as last sent - as good as every frame: told by looking, not made a string first)
        if(page.Length == 0 && built.Equals(sent.AsSpan())) return false;
        if(room < 0) {
            if(!tooMuchSaid) { tooMuchSaid = true; Log.Warning($"[sync] what you hold is too much to send ({size + with.Length} bytes) - not sent"); }
            return false;
        }
        tooMuchSaid = false;
        sentAt = DateTime.UtcNow;
        sent = built.ToString();
        var whole = gone == null ? sent : text.ToString();
        for(var i = 0; i < parts.Length; i++) if(whole.AsSpan(at[i].From, at[i].Length) is var words && !words.SequenceEqual(last[i])) last[i] = words.ToString();
        send("{\"t\":\"state\",\"d\":" + (page.Length + with.Length > 0 ? sent[..^1] + with + page + "}" : sent) + "}");
        return true;
    }

    /// <summary>How long it is on its way (UTF-8: what the relay counts) - not how many characters.</summary>
    internal static int Bytes(StringBuilder text) {
        var bytes = 0;
        foreach(var part in text.GetChunks()) bytes += Encoding.UTF8.GetByteCount(part.Span);
        return bytes;
    }

    /// <summary>A number that's none, anywhere from there on: nobody could read any of it. (Only as a value: a name may have those letters in it.)</summary>
    private void Readable(int from) {
        var length = text.Length - from;
        if(flat.Length < length) flat = new char[length * 2];
        text.CopyTo(from, flat, length);
        var words = flat.AsSpan(0, length);
        if(!words.Contains("NaN", StringComparison.Ordinal) && !words.Contains("Infinity", StringComparison.Ordinal)) return;
        foreach(var before in Before) foreach(var none in None) text.Replace(before + none, before + "0", from, text.Length - from);
    }
    private char[] flat = new char[4096];
    private static readonly string[] Before = { ",", "[", ":" }, None = { "NaN", "-Infinity", "Infinity" };
}
