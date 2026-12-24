namespace GrabbySlappy;

/// <summary>A bone's name as the game keeps it, compared where it is: it's asked for every bone, every frame - nothing's made for it.</summary>
internal static unsafe class BoneName {
    public static bool Is(byte* text, string name) {
        if(text == null) return false;
        for(var i = 0; i < name.Length; i++) if(text[i] != name[i]) return false;   // (a shorter one ends in a 0: no letter's that)
        return text[name.Length] == 0;
    }
}
