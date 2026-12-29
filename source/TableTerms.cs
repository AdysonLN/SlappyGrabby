using System;
using System.Collections.Generic;
using System.Linq;

namespace SlappyProps;

/// <summary>How quickly a table goes on between two hands.</summary>
internal enum CardPace : byte { Normal, Relaxed, Dealer }

/// <summary>What whoever puts a card table up decides for it: what for, how fast, by which of the rules that can be chosen.</summary>
internal sealed record TableTerms {
    internal const int DaresMost = 10, DareLong = 60;
    internal long Min { get; init; } internal long Most { get; init; } internal long Big { get; init; } internal int Secs { get; init; } internal int Splits { get; init; } internal int Charlie { get; init; }
    internal CardPace Pace { get; init; }
    /// <summary>What's lost is a dare off the list (too); no gil goes with it: the chips only keep score.</summary>
    internal bool ForDares { get; init; } internal bool NoGil { get; init; }
    /// <summary>(Blackjack) half the bet back for giving up on the first two; half of it beside the bet, against the dealer's twenty-one.</summary>
    internal bool Surrender { get; init; } internal bool Insurance { get; init; }
    internal string[] Dares { get; init; } = [];

    /// <summary>What anybody typed, fit to be told and shown: one line each, not too long, not too many.</summary>
    internal static string[] Fit(IEnumerable<string> dares) => dares.Select(d => new string(d.Where(c => !char.IsControl(c)).ToArray()).Trim()).Where(d => d.Length > 0).Select(d => d.Length > DareLong ? d[..DareLong].TrimEnd() : d).Take(DaresMost).ToArray();
    /// <summary>Nothing in it that an older version doesn't know.</summary>
    internal bool Plain => Pace == CardPace.Normal && !ForDares && !NoGil && !Surrender && !Insurance;
}
