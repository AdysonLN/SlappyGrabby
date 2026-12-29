using System.Collections.Generic;
using System.Linq;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>The terms you put a card table up with, as you've set them.</summary>
internal static class CardTerms {
    internal const int ForGil = 0, OnlyDares = 1, Both = 2;
    /// <summary>What's on the list till you've written your own. (Tame: everybody at the table reads them, and anybody may say no)</summary>
    internal static readonly string[] UsualDares = ["Give the winner a compliment", "Buy the winner a drink", "Dance for one minute", "Tell a secret", "Sit on the floor for a round", "Do the winner's favourite emote"];

    internal static List<string> Dares(Settings config) => config.RpCardDares ??= [.. UsualDares];
    /// <param name="on">What the table's played by already. Whether gil goes with it stays: what's been won so far would be owed all of a sudden, or dropped.</param>
    internal static TableTerms Of(Settings config, TableTerms? on = null) {
        var plays = on == null ? config.RpCardPlays : on.NoGil ? OnlyDares : config.RpCardPlays == Both ? Both : ForGil; var dares = plays == ForGil ? [] : TableTerms.Fit(Dares(config)); return new() {
            Min = config.RpCardMin, Most = config.RpCardMost, Big = config.RpCardBig, Secs = config.RpCardSecs, Splits = config.RpJackSplit, Charlie = config.RpJackCharlie, Pace = (CardPace)System.Math.Clamp(config.RpCardPace, 0, 2),
            ForDares = dares.Length > 0, NoGil = plays == OnlyDares, Surrender = config.RpJackSurrender, Insurance = config.RpJackInsure, Dares = dares,
        };
    }
}
