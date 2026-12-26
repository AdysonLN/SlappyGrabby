using System;

namespace GrabbySlappy;

/// <summary>A bone's name as the game keeps it, compared where it is: it's asked for every bone, every frame - nothing's made for it.</summary>
internal static unsafe class BoneName {
    public static bool Is(byte* text, string name) {
        if(text == null) return false;
        for(var i = 0; i < name.Length; i++) if(text[i] != name[i]) return false;   // (a shorter one ends in a 0: no letter's that)
        return text[name.Length] == 0;
    }

    public static bool IsOne(byte* text, string[] names) {
        foreach(var name in names) if(Is(text, name)) return true;
        return false;
    }

    public static bool Has(byte* text, string part) {
        if(text == null) return false;
        for(; *text != 0; text++) {
            var i = 0;
            while(i < part.Length && text[i] == part[i]) i++;
            if(i == part.Length) return true;
        }
        return false;
    }
}

/// <summary>A bone's name with its side, made once: "j_te_" and "l".</summary>
internal static class Sided {
    internal static readonly string[] SideName = { "l", "r" };
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Stem, string Side), string> made = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Finger, string Side), string[]> fingers = new();
    public static string Bone(string stem, string side) => made.GetOrAdd((stem, side), static k => k.Stem + k.Side);
    /// <summary>A finger's bones, the first to the last (the thumb, "oya": two). Not to be changed.</summary>
    public static string[] Finger(string finger, string side) => fingers.GetOrAdd((finger, side), static k => k.Finger == "oya" ? [$"j_oya_a_{k.Side}", $"j_oya_b_{k.Side}"]
        : [$"j_{k.Finger}_a_{k.Side}", $"j_{k.Finger}_b_{k.Side}", $"iv_{k.Finger}_c_{k.Side}"]);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> limbSides = new();

    /// <summary>An arm's bone or its hand's or fingers': which side's (0 left, 1 right) - neither: -1.</summary>
    internal static int ArmOrHandSide(string bone) {
        if(limbSides.TryGetValue(bone, out var known)) return known;
        var side = ArmSide(bone);
        if(side < 0 && (bone.StartsWith("j_te_", StringComparison.Ordinal) || bone.StartsWith("n_hte_", StringComparison.Ordinal) || bone.StartsWith("j_hito_", StringComparison.Ordinal) ||
                        bone.StartsWith("j_naka_", StringComparison.Ordinal) || bone.StartsWith("j_kusu_", StringComparison.Ordinal) || bone.StartsWith("j_ko_", StringComparison.Ordinal) ||
                        bone.StartsWith("j_oya_", StringComparison.Ordinal) || bone.StartsWith("iv_hito_", StringComparison.Ordinal) || bone.StartsWith("iv_naka_", StringComparison.Ordinal) ||
                        bone.StartsWith("iv_kusu_", StringComparison.Ordinal) || bone.StartsWith("iv_ko_", StringComparison.Ordinal) || bone.StartsWith("iv_oya_", StringComparison.Ordinal)))
            side = bone.EndsWith("_l", StringComparison.Ordinal) ? 0 : bone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;
        if(limbSides.Count < 2048) limbSides[bone] = side;
        return side;
    }

    /// <summary>Which arm a bone belongs to (0 left, 1 right; -1 not an arm): the upper arm, forearm and their helpers.</summary>
    internal static int ArmSide(string bone) {
        if(!(bone.StartsWith("j_ude_", StringComparison.Ordinal) || bone.StartsWith("n_hte_", StringComparison.Ordinal) ||
             bone.StartsWith("n_hhiji_", StringComparison.Ordinal) || bone.StartsWith("n_hkata_", StringComparison.Ordinal) ||
             bone.StartsWith("iv_nitoukin_", StringComparison.Ordinal) || bone.StartsWith("iv_ude_", StringComparison.Ordinal))) return -1;
        return bone.EndsWith("_l", StringComparison.Ordinal) ? 0 : bone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;
    }
}
