using System;

namespace GrabbySlappy;

/// <summary>Whose settings somebody's go by, for the classes that ask it each time (they keep none).</summary>
/// <param name="Mine">Yours.</param>
/// <param name="Style">Their own: a pair's as sent, a GPose actor's. Null: they have none.</param>
/// <param name="SentNone">A pair whose version sends none: none of it for them.</param>
/// <param name="Yours">Yours, as they are now.</param>
internal sealed record WhoseSettings(Func<nint, bool> Mine, Func<nint, RemotePlayer?> Style, Func<nint, bool> SentNone, Func<Settings> Yours) {
    internal int[]? JiggleStyle(nint actor) => Style(actor)?.JiggleStyle;
    internal float[]? Jiggle(nint actor) => Style(actor)?.Jiggle;
    internal (float From, float To)? BellyDepth(nint actor) => Style(actor)?.BellyDepth;
    internal float? React(nint actor) => Style(actor)?.React;
}
