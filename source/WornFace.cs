using System;
using System.Collections.Generic;

namespace GrabbySlappy;

// The face you wear, as it's set: one of your saved ones or of the expressions put on and taken off again, for the phone's lists, the quick bar
// and the Face window - and yours back as the phone's put away.
public sealed partial class Plugin {
    private IdleFacePreset? beforeFavorite;   // (a favorite worn: the settings as they were before it - back on leaving it)
    private IdleFacePreset? wornFavorite;     // (...which)
    private bool favoriteOnPhone;             // (...one put on since the phone came out)
    // (the face worn as the phone came out - none too: back on as it's put away)
    private (IdleFacePreset Face, IdleFacePreset? BeforeFavorite, IdleFacePreset? Favorite)? faceBeforePhone;

    /// <summary>A line of the face lists: a saved one, or one of the expressions (0: none).</summary>
    internal readonly record struct FacePick(int Id, IdleFacePreset? Saved = null);

    private IdleFacePreset CaptureFace(string name) {
        var c = mainConfig;
        return new() {
            Name = name, Face = c.IdleFace, Mouth = c.IdleFaceMouth, Combine = c.IdleFaceCombine, Linked = c.IdleFaceLinked,
            Strength = c.IdleFaceStrength, MouthStrength = c.IdleMouthStrength, CheekStrength = c.IdleCheekStrength,
            Tongue = c.IdleFaceTongue, TongueLift = c.IdleFaceTongueLift, TongueSide = c.IdleFaceTongueSide, Drool = c.IdleFaceDrool,
        };
    }

    private void ApplyFace(IdleFacePreset fav) {
        var c = mainConfig;
        c.IdleFace = IdleLookFor(fav.Face) != null ? fav.Face : 0;
        c.IdleFaceMouth = IdleLookFor(fav.Mouth) != null ? fav.Mouth : 0;
        c.IdleFaceCombine = fav.Combine;
        c.IdleFaceLinked = fav.Linked;
        c.IdleFaceStrength = ClampIdleStrength(fav.Strength);
        c.IdleMouthStrength = MouthStrength(fav.MouthStrength);
        c.IdleCheekStrength = MouthStrength(fav.CheekStrength);
        c.IdleFaceTongue = fav.Tongue;
        c.IdleFaceTongueLift = TongueTurn(fav.TongueLift);
        c.IdleFaceTongueSide = TongueTurn(fav.TongueSide);
        c.IdleFaceDrool = fav.Drool;
        if(!fav.Drool) droolPick = null;
    }

    private void WearFavorite(IdleFacePreset fav) {
        beforeFavorite ??= CaptureFace(string.Empty);   // (from one favorite to another: still as before the first)
        wornFavorite = fav;
        if(phoneUp) favoriteOnPhone = true;
        ApplyFace(fav);
    }

    private bool FavoriteWorn(IdleFacePreset fav) {
        var c = mainConfig;
        return fav.Face == c.IdleFace && fav.Combine == c.IdleFaceCombine && (!fav.Combine || fav.Mouth == c.IdleFaceMouth) &&
            fav.Linked == c.IdleFaceLinked && MathF.Abs(fav.Strength - c.IdleFaceStrength) < .005f &&
            (fav.Linked || (MathF.Abs(fav.MouthStrength - c.IdleMouthStrength) < .005f && MathF.Abs(fav.CheekStrength - c.IdleCheekStrength) < .005f)) &&
            fav.Tongue == c.IdleFaceTongue && MathF.Abs(fav.TongueLift - c.IdleFaceTongueLift) < .05f &&
            MathF.Abs(fav.TongueSide - c.IdleFaceTongueSide) < .05f && fav.Drool == c.IdleFaceDrool;
    }

    /// <summary>A favorite worn, an expression picked: the blend, tongue and drool back as they were before the favorite -
    /// and its expressions let go of, so the pick starts afresh. True: it was left.</summary>
    private bool LeaveFavorite() {
        if(beforeFavorite is not { } was) return false;
        beforeFavorite = wornFavorite = null;
        var c = mainConfig;
        c.IdleFaceLinked = was.Linked;
        c.IdleFaceStrength = ClampIdleStrength(was.Strength);
        c.IdleMouthStrength = MouthStrength(was.MouthStrength);
        c.IdleCheekStrength = MouthStrength(was.CheekStrength);
        c.IdleFaceTongue = was.Tongue;
        c.IdleFaceTongueLift = was.TongueLift;
        c.IdleFaceTongueSide = was.TongueSide;
        c.IdleFaceDrool = was.Drool;
        if(!was.Drool) droolPick = null;
        c.IdleFace = c.IdleFaceMouth = 0;
        return true;
    }

    /// <summary>An expression put on (0: none) - the tongue out with one that's the tongue out, back in after it.</summary>
    private void WearIdleFace(int id) {
        LeaveFavorite();
        var tongueWas = TongueStyleOn(config);
        config.IdleFace = id;
        var tongueNow = TongueStyleOn(config);
        if(tongueNow && !tongueWas) config.IdleFaceTongue = true;
        else if(tongueWas && !tongueNow) config.IdleFaceTongue = false;
        if(IdleLookFor(config.IdleFace) == null && !(config.IdleFaceCombine && IdleLookFor(config.IdleFaceMouth) != null)) droolPick = null;
    }

    private void KeepFaceForPhone() {
        faceBeforePhone = (CaptureFace(string.Empty), beforeFavorite, wornFavorite);
        favoriteOnPhone = false;
    }

    private void RestoreFaceAfterPhone() {
        if(faceBeforePhone is not { } kept) return;
        faceBeforePhone = null;
        var was = kept.Face;
        if(favoriteOnPhone) ApplyFace(was);   // (a saved face worn for the shot: its blend and tongue off with it)
        else {
            if(config.IdleFace == was.Face && config.IdleFaceMouth == was.Mouth && config.IdleFaceCombine == was.Combine) return;
            config.IdleFace = was.Face; config.IdleFaceMouth = was.Mouth;
            config.IdleFaceCombine = was.Combine; config.IdleFaceTongue = was.Tongue;
        }
        favoriteOnPhone = false;
        beforeFavorite = kept.BeforeFavorite;
        wornFavorite = kept.Favorite;
        if(IdleLookFor(config.IdleFace) == null && !(config.IdleFaceCombine && IdleLookFor(config.IdleFaceMouth) != null)) droolPick = null;
        Save();
    }

    /// <summary>None, your saved faces, then every expression in the Face window's order. Everyday: those only (for a Lalafell).</summary>
    private List<FacePick> FacePicks(bool everyday = false) {
        var picks = new List<FacePick> { new(0) };
        foreach(var fav in mainConfig.IdleFaceFavorites ?? new()) if(!everyday || EverydayOnly(fav)) picks.Add(new(0, fav));
        for(var group = 2; group >= 0; group--)
            foreach(var id in IdleLooks.Value.Keys)
                if(group == FaceGroup(id) && (!everyday || group == 1)) picks.Add(new(id));
        return picks;
    }

    /// <summary>What you're wearing now, as a line of the list.</summary>
    private FacePick MyFacePick() {
        // (a saved one, its blend changed since: still that one)
        var c = mainConfig;
        if(beforeFavorite != null && wornFavorite is { } fav && c.IdleFaceFavorites?.Contains(fav) == true &&
           fav.Face == c.IdleFace && fav.Combine == c.IdleFaceCombine && (!fav.Combine || fav.Mouth == c.IdleFaceMouth)) return new(0, fav);
        return new(IdleLookFor(c.IdleFace) != null ? c.IdleFace : 0);
    }
}
