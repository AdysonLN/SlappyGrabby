using System;

namespace GrabbySlappy;

// Idle faces: what's set of one, and which expression that has a face's parts wear. Used by name alone (Globals.cs).
internal static class IdleFaces {
    internal const float MinIdleStrength = .05f, MaxIdleStrength = 5f;
    internal static float ClampIdleStrength(float value) =>
        float.IsFinite(value) ? Math.Clamp(value, MinIdleStrength, MaxIdleStrength) : .8f;
    internal static float MouthStrength(float value) => float.IsFinite(value) ? Math.Clamp(value,0f,MaxIdleStrength) : .8f;

    /// <summary>Combined: the mouth's own expression - -1 not combined (the eyes' one all over, or both the same one),
    /// 0 combined with no mouth (left as it is), else the mouth's expression.</summary>
    internal static int CombinedMouth(Settings c) => CombinedMouth(c.IdleFaceCombine, c.IdleFace, c.IdleFaceMouth);
    internal static int CombinedMouth(bool combine, int eyes, int other) {
        if(!combine) return -1;
        var mouth = IdleLookFor(other) != null ? other : 0;
        return mouth > 0 && mouth == eyes ? -1 : mouth;
    }

    /// <summary>An idle face's styles: the eyes' expression and the parts it's worn on, and the mouth's own (combined).
    /// mouth: -1 not combined (the eyes' one all over), 0 combined with no mouth, else the mouth's expression.</summary>
    internal static (ExprStyle? Style, int Parts, ExprStyle? Mouth) IdleStyles(int eyes, int mouth) {
        var eyesLook = IdleLookFor(eyes);
        if(mouth < 0) return (eyesLook?.Style, FaceAll, null);
        var mouthLook = mouth > 0 ? IdleLookFor(mouth) : null;
        // (combined, only one of the two picked: that one's whole face)
        if(eyesLook == null) return (mouthLook?.Style, FaceAll, null);
        if(mouthLook == null) return (eyesLook.Style, FaceAll, null);
        return (eyesLook.Style, FaceUpper, mouthLook.Style);
    }

    /// <summary>Whether a face somebody picked is what they wear. In a DPS: with "Play in emotes" on, or with no reactive faces that
    /// would be worn there instead - never with it in their mouth, which has its own.</summary>
    internal static bool ChosenWorn(bool inDps, bool reactive, bool chosen, bool inEmotes, bool inMouth) => chosen && (!inDps || !inMouth && (inEmotes || !reactive));

    /// <summary>An expression whose own animation is the tongue out (picking it puts the tongue out).</summary>
    internal static bool TongueStyleOn(Settings c) => c.IdleFace == 220 || (c.IdleFaceCombine && c.IdleFaceMouth == 220);

    internal static Dalamud.Interface.FontAwesomeIcon FavoriteIcon(IdleFacePreset fav) =>
        (IdleLookFor(fav.Face) ?? (fav.Combine ? IdleLookFor(fav.Mouth) : null))?.Icon ?? Dalamud.Interface.FontAwesomeIcon.Star;

    internal static int FaceGroup(int id) => id >= 200 ? 2 : EverydayFace(id) ? 1 : 0;
    internal static bool EverydayFace(int id) => id is >= 100 and < 200 or 4;
    internal static bool EverydayOnly(IdleFacePreset f) => (f.Face == 0 || EverydayFace(f.Face)) && (!f.Combine || f.Mouth == 0 || EverydayFace(f.Mouth)) && !f.Tongue && !f.Drool;
}
