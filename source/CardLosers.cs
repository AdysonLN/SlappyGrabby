using System.Linq;

namespace SlappyProps;

/// <summary>Whose the dare is once a round's been paid: whoever lost the most in it.</summary>
internal static class CardLosers {
    /// <summary>Nobody (empty): nobody lost, or whoever did isn't there to be dared.</summary>
    /// <param name="put">(Poker) what each had in it before it was paid. A hand that everybody else folded isn't a lost one.</param>
    internal static string Loser(CardGame g, long[]? put = null) {
        var (who, most) = (string.Empty, 0L); long bank = 0;
        for(var i = 0; i < g.Seats.Length; i++) {
            var s = g.Seats[i]; if(!s.There || !s.In) continue; var lost = put != null ? put[i] - s.Won : s.Did is CardAct.Lost or CardAct.Fold ? s.DidFor : 0; bank += s.Did == CardAct.Won ? s.DidFor : -lost;
            if(lost > most && !s.Gone && !s.Away && !s.Leaves) (who, most) = (s.Who, lost);
        }
        return g.Banked && g.Hosted && bank > most ? g.Host : who;
    }
    /// <summary>Whether it came to cards on the table: more than one was still in it.</summary>
    internal static bool Shown(CardGame g) => g.Seats.Count(s => s.Plays) > 1;
}
