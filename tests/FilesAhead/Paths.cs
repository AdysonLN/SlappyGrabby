using System;
using System.Linq;

namespace GrabbySlappy.Tests;

// What Penumbra puts in place of game files (source/ModPaths.cs): asked of a collection, and of the character only when that can't say.
internal static class Paths {
    private const string Hand = "chara/equipment/e0000/model/c0201e0000_glv.mdl", Body = "chara/human/c0201/obj/body/b0001/model/c0201b0001_top.mdl";

    internal static void Run(Action<string, bool, object?> check) {
        var asked = 0;
        (string[], string[])? Character() { asked++; return (["theirs"], ["their game file"]); }
        string Said(ModPaths.Collection? collection, string[]? files = null) {
            asked = 0;
            var said = ModPaths.Ask([Hand], files ?? [@"D:\mods\a.mdl"], collection, Character);
            return said is not var (inPlace, stands) ? "nobody" : $"{string.Join(",", inPlace)}|{string.Join(",", stands)}|{asked}";
        }
        ModPaths.Collection Of(int code, string[] inPlace, params string[][] stands) => (_, _) => (code, inPlace, stands);
        const string byCharacter = "theirs|their game file|1";

        check("Penumbra's name for a path by character", ModPaths.ResolveGameObjectPath == "Penumbra.ResolveGameObjectPath", ModPaths.ResolveGameObjectPath);
        var good = Said(Of(0, [@"D:\mods\hand.mdl"], [Body]));
        check("mod paths: the collection knows them all, nobody else is asked", good == $@"D:\mods\hand.mdl|{Body}|0", good);
        string[]? games = null, files = null;
        Said((g, f) => { (games, files) = (g, f); return (0, g, [["x.mdl"]]); });
        check("...it's asked once, for all of them", games!.SequenceEqual([Hand]) && files!.SequenceEqual([@"D:\mods\a.mdl"]), null);
        check("...a file for more than one: the first that's a model", Said(Of(0, [Hand], ["a.mtrl", Body, "b.mdl"])) == $"{Hand}|{Body}|0", null);
        check("...for none that is: the first", Said(Of(0, [Hand], ["a.mtrl", "b.tex"])) == $"{Hand}|a.mtrl|0", null);
        check("no collection: the character's asked", Said(null) == byCharacter, null);
        check("a temporary one, which can't be asked: the character", Said(Of(3, [Hand])) == byCharacter, null);
        check("it doesn't know one of their files, so it isn't theirs: the character", Said(Of(0, [Hand], [])) == byCharacter, null);
        check("Penumbra's mods off, no answer for the files: the character", Said(Of(0, [Hand])) == byCharacter, null);
        check("an older Penumbra, or its collections just changing: the character", Said((_, _) => throw new InvalidOperationException()) == byCharacter, null);
        check("no mod's files on them: what the collection says goes", Said(Of(0, ["hand"]), []) == "hand||0", null);
        // (a saved assignment is named before the temporary collection they're drawn with)
        string Saved(string[] files, Func<string[]?> theirs) {
            asked = 0;
            var both = ModPaths.Ask([Hand], files, Of(0, [@"D:\saved\hand.mdl"], [.. files.Select(_ => new[] { Body })]), Character, theirs);
            return both is not var (inPlace, stands) ? "nobody" : $"{string.Join(",", inPlace)}|{string.Join(",", stands)}|{asked}";
        }
        check("saved, and a temporary one on them: the hand is the one they have, no mod's file on them or one that both have",
            Saved([], () => [@"D:\theirs\hand.mdl"]) == @"D:\theirs\hand.mdl||0" && Saved(["a.mdl"], () => [@"D:\theirs\hand.mdl"]) == $@"D:\theirs\hand.mdl|{Body}|0", Saved([], () => ["x"]));
        var partial = ModPaths.Ask([Hand, Body], ["a.mdl"], Of(0, ["saved hand", "saved body"], [Body]), Character, () => [Hand, string.Empty]);
        check("...the game's own hand is an answer, a missing body keeps the collection's file",
            partial is var (paths, originals) && paths.SequenceEqual([Hand, "saved body"]) && originals.SequenceEqual([Body]), partial);
        check("...the call failed: keep the collection's hand", Saved([], () => new string[1]) == @"D:\saved\hand.mdl||0", null);
        check("...no collection either: the game's hand", ModPaths.Ask([Hand], [], null, () => (new string[1], []))?.InPlace[0] == Hand, null);
        check("...gone by then: nobody to ask", Saved([], () => null) == "nobody", null);
        var theirsAsked = false;
        ModPaths.Ask([], ["a.mdl"], Of(0, [], [Body]), Character, () => { theirsAsked = true; return []; });
        check("...no hand wanted: they aren't asked", !theirsAsked, null);
        check("they're gone: nobody to ask", ModPaths.Ask([Hand], [], null, () => null) == null, null);
        asked = 0;
        check("nothing to ask: not asked", ModPaths.Ask([], [], null, Character) is var (none, no) && none.Length + no.Length + asked == 0, null);
    }
}
