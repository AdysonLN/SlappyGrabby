using System;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;

namespace GrabbySlappy;

// A log line, built twice: whole for Dalamud's log, which stays on this PC, and fit to be sent for the support log (SupportLog.cs).
// The compiler hands over what's written in the source and what's put into it apart, so nothing has to be searched for names afterwards.
// What may go into the second one is listed in Fit; anything else is Hidden there. No game in here: tests/SupportLog.

/// <summary>Someone in a log line: their name in Dalamud's, "you", "pair 1" or "NPC 2" in the support log.</summary>
internal readonly record struct Someone(string Name, string As) {
    public override string ToString() => Name;
}

/// <summary>Text out of our own code (a part's name, a step's, a prop's): goes into the support log as it is. Never for anything
/// typed, saved, received, read from a file or taken from the game.</summary>
internal readonly record struct OurText(string Text) {
    public override string ToString() => Text;
}

/// <summary>A whole text that may hold a name or a path, and what the support log has of it.</summary>
internal readonly record struct Instead(string Text, string Sent) {
    public override string ToString() => Text;
}

/// <summary>When a line is built at all.</summary>
internal interface ILogGate { static abstract bool On { get; } }
/// <summary>Log gate that is always enabled so interpolated log lines are unconditionally built.</summary>
internal readonly struct Always : ILogGate { public static bool On => true; }

/// <summary>Interpolated log builder that formats a full Dalamud line alongside a redacted line for support logs.</summary>
[InterpolatedStringHandler]
internal readonly ref struct LogLine<TGate> where TGate : struct, ILogGate {
    internal const string Hidden = "(hidden)";

    private readonly StringBuilder whole = null!, fit = null!;
    private readonly int[] shape = null!;

    public LogLine(int literals, int values, out bool on) {
        on = TGate.On;
        if(!on) return;
        whole = new(literals + values * 12);
        fit = new(literals + values * 12);
        shape = new int[1];
    }

    /// <summary>Its gate was open as it was put together. Not asked again after: another thread may turn logging on meanwhile, and there's nothing in it.</summary>
    internal bool Built => whole != null;
    internal string Whole => whole.ToString();
    internal string ForSupport => fit.ToString();
    /// <summary>The same for each line from this place in the source, whatever is put into it.</summary>
    internal int Shape => shape[0];

    public void AppendLiteral(string text) {
        whole.Append(text);
        fit.Append(text);
        shape[0] = HashCode.Combine(shape[0], text);
    }

    public void AppendFormatted<T>(T value, int alignment = 0, string? format = null, [CallerArgumentExpression(nameof(value))] string written = "") {
        var text = value switch {
            Exception ex => ex.Message,
            IFormattable number => number.ToString(format, CultureInfo.InvariantCulture),
            _ => value?.ToString() ?? string.Empty,
        };
        Put(whole, text, alignment);
        Put(fit, Fit(value, text, written), alignment);
    }

    private static void Put(StringBuilder to, string text, int alignment) => to.Append(alignment < 0 ? text.PadRight(-alignment) : text.PadLeft(alignment));

    /// <summary>What may go into a file that's sent. Numbers that may be somebody's id (64 bits, uint) aren't in it, nor what an error says:
    /// that holds paths and names.</summary>
    private static string Fit<T>(T value, string text, string written) => value switch {
        null => string.Empty,
        Instead other => other.Sent,
        Someone who => who.As,
        OurText ours => ours.Text,
        Exception ex => ex.GetType().Name,
        string word => word.Length == 0 || Quoted(word, written) ? word : Hidden,
        bool or byte or sbyte or short or ushort or int or float or double or nint or Enum or Vector2 or Vector3 => text,
        long number when number is >= int.MinValue and <= int.MaxValue => text,
        _ => Hidden,
    };

    /// <summary>One of the texts between quotes in the source itself, as in {(left ? "left" : "right")}.</summary>
    private static bool Quoted(string word, string written) => written.Contains($"\"{word}\"", StringComparison.Ordinal);
}

/// <summary>A line that isn't put together in the call: fit to be sent only if it's a text in quotes there.</summary>
internal static class PlainLine {
    internal static string ForSupport(string text, string written) =>
        written.AsSpan(written.StartsWith('$') ? 1 : 0) is ['"', .. var inside, '"'] && inside.SequenceEqual(text) ? text : LogLine<Always>.Hidden;
}
