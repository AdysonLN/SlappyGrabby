namespace GrabbySlappy;

// 18+ options out of sight (Settings, Interface): your windows and menus don't offer them, and requests for DPS, undressing,
// toys, 18+ leashes and being carried upside down get a no by themselves (ConsentRules.cs). Only windows, menus and Consents ask this: what's posed, sent, received and
// drawn of others is the same with it on and off. Never out of sight: permissions, questions, stop buttons, "Stop all toys"
// and its key, DPS on or off. Keys and commands go on working: they're yours.
internal static class AdultOptions {
    internal static bool AdultShown(Settings config) => config.ShowNsfwOptions;

    /// <summary>A type of leash you can pick - the one picked already is still named.</summary>
    internal static bool LeashTypeOffered(Settings config, string type, string picked) => AdultShown(config) || !LewdType(type) || type == picked;
}
