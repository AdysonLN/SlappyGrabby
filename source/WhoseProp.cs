namespace GrabbySlappy;

/// <summary>Whose a prop is: whose it's known to be here, who put it there in the first place, and whom it's minded for.</summary>
internal sealed class WhoseProp {
    /// <summary>The pair it's told of by. Empty: yours. "~": nobody's for a moment.</summary>
    internal string From { get; private set; } = string.Empty;
    internal int Theirs { get; private set; }          // (their number also gives the hand its own movement)
    /// <summary>Who put it there in the first place, whoever has it now: PropMakers.cs.</summary>
    internal string By { get; private set; } = string.Empty;
    // (a card table, a game on at it: minded for whoever put it up; since when it's nobody's: CardTablesStay.cs)
    internal string Minds { get; private set; } = string.Empty;
    internal double Caught { get; private set; }

    internal void Is(string uid, int number) => (From, Theirs) = (uid, number);
    internal void Made(string by) => By = by;
    /// <summary>Nobody's for a moment: whoever put it up has it again, or somebody else at it takes it over.</summary>
    internal void Unminded() => (From, Caught) = ("~", RpClock);
    /// <summary>It's caught, for so long as it's held.</summary>
    internal void Catch() => Caught = RpClock;
    /// <summary>Somebody's again, minded for whoever's said (nobody: their own).</summary>
    internal void Handed(string whose) => (Caught, Minds) = (0, whose);
}
