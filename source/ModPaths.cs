using System;

namespace GrabbySlappy;

/// <summary>What Penumbra puts in place of game files for someone, and which game files its own stand in for. Finding the second goes through every file of
/// their mods, tens of ms with a lot of them: so it's asked off the game's thread, all in one go, of the collection they have - that needs nobody's memory.
/// Only when that one can't say (a sync plugin's temporary one can't be asked by its id; or it isn't the one they're drawn with: it doesn't know their
/// files) is it asked by who they are, as that has to be: on the game's thread. No game in here (tests/FilesAhead).</summary>
internal static class ModPaths {
    internal const string ResolveGameObjectPath = "Penumbra.ResolveGameObjectPath";

    /// <summary>Penumbra.ResolvePaths of one collection: whether it could (0), what's in place of each game file, all each file stands in for.</summary>
    internal delegate (int Code, string[] InPlace, string[][] For) Collection(string[] games, string[] files);

    /// <param name="character">Asked by who they are. Null: they're gone.</param>
    /// <param name="theirs">Told when the collection may not be the one they have: what's in place of the games, asked by who they are. Null: they're gone.
    /// (A saved assignment is named before a temporary collection they're drawn with. The files say so only if they wear one of a mod's, and then not when
    /// both have it. What's in place is quickly asked, it's what files stand in for that takes long.)</param>
    /// <returns>For each of <paramref name="games"/> the file in its place (itself: none), for each of <paramref name="files"/> the game file it stands in
    /// for (empty: nobody knows). Null: nobody left to ask about.</returns>
    internal static (string[] InPlace, string[] For)? Ask(string[] games, string[] files, Collection? collection, Func<(string[] InPlace, string[] For)?> character, Func<string[]?>? theirs = null) {
        if(games.Length + files.Length == 0) return (games, files);
        (string[] InPlace, string[] For)? said = null;
        if(collection != null)
            try {
                var (code, inPlace, standFor) = collection(games, files);
                if(code == 0 && inPlace.Length == games.Length && standFor.Length == files.Length && Array.TrueForAll(standFor, f => f.Length > 0))
                    said = (inPlace, Array.ConvertAll(standFor, Model));
            } catch(Exception) { }   // (an older Penumbra, or its collections changing just now)
        if(said is not { } its) return character() is { } actor ? (WithFallback(actor.InPlace, games), actor.For) : null;
        if(theirs == null || games.Length == 0) return its;
        return theirs() is { } own ? (WithFallback(own, its.InPlace), its.For) : null;
    }

    // The game path itself is an answer: a temporary collection can leave that file alone.
    private static string[] WithFallback(string[] paths, string[] fallback) {
        if(paths.Length != fallback.Length) return fallback;
        for(var i = 0; i < paths.Length; i++)
            if(string.IsNullOrEmpty(paths[i])) paths[i] = fallback[i];
        return paths;
    }

    /// <summary>Of the game files one stands in for: the first model, else the first.</summary>
    internal static string Model(string[] games) =>
        Array.Find(games, g => g.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)) ?? (games.Length > 0 ? games[0] : string.Empty);
}
