using System;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>A line of the face lists: a saved one, or one of the expressions (0: none).</summary>
internal readonly record struct FacePick(int Id, IdleFacePreset? Saved = null);

/// <summary>The face you wear, as it's set: one of your saved ones or of the expressions put on and taken off again, for the phone's lists, the
/// quick bar and the Face window - and yours back as the phone's put away.</summary>
internal sealed class WornFace(Settings mine, Action save, Action dropDrool) {
    private IdleFacePreset? before;   // (a favorite worn: the settings as they were before it - back on leaving it)
    private IdleFacePreset? favorite; // (...which)
    // (the face worn as the phone came out - none too: back on as it's put away)
    private (IdleFacePreset Face, IdleFacePreset? Before, IdleFacePreset? Favorite)? beforePhone;
    private bool favoriteOnPhone;     // (a favorite put on since then)

    /// <summary>What you wore before the favorite that's on is known.</summary>
    internal bool GoesBack => before != null;
    /// <summary>An expression's on: the whole face's, the eyes' or the mouth's.</summary>
    internal bool Some => IdleLookFor(mine.IdleFace) != null || mine.IdleFaceCombine && IdleLookFor(mine.IdleFaceMouth) != null;

    /// <summary>As it is now, to be saved under that name.</summary>
    internal IdleFacePreset Capture(string name) {
        var c = mine;
        return new() {
            Name = name, Face = c.IdleFace, Mouth = c.IdleFaceMouth, Combine = c.IdleFaceCombine, Linked = c.IdleFaceLinked,
            Strength = c.IdleFaceStrength, MouthStrength = c.IdleMouthStrength, CheekStrength = c.IdleCheekStrength,
            Tongue = c.IdleFaceTongue, TongueLift = c.IdleFaceTongueLift, TongueSide = c.IdleFaceTongueSide, Drool = c.IdleFaceDrool,
        };
    }

    /// <summary>All of it set like this.</summary>
    internal void Set(IdleFacePreset fav) {
        var c = mine;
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
        if(!fav.Drool) dropDrool();
    }

    internal void Wear(IdleFacePreset fav) {
        before ??= Capture(string.Empty);   // (from one favorite to another: still as before the first)
        favorite = fav;
        if(beforePhone != null) favoriteOnPhone = true;
        Set(fav);
    }

    /// <summary>That's the one that's on, set just so.</summary>
    internal bool Is(IdleFacePreset fav) {
        var c = mine;
        return fav.Face == c.IdleFace && fav.Combine == c.IdleFaceCombine && (!fav.Combine || fav.Mouth == c.IdleFaceMouth) &&
            fav.Linked == c.IdleFaceLinked && MathF.Abs(fav.Strength - c.IdleFaceStrength) < .005f &&
            (fav.Linked || (MathF.Abs(fav.MouthStrength - c.IdleMouthStrength) < .005f && MathF.Abs(fav.CheekStrength - c.IdleCheekStrength) < .005f)) &&
            fav.Tongue == c.IdleFaceTongue && MathF.Abs(fav.TongueLift - c.IdleFaceTongueLift) < .05f &&
            MathF.Abs(fav.TongueSide - c.IdleFaceTongueSide) < .05f && fav.Drool == c.IdleFaceDrool;
    }

    /// <summary>A favorite worn, an expression picked: the blend, tongue and drool back as they were before the favorite -
    /// and its expressions let go of, so the pick starts afresh. True: it was left.</summary>
    internal bool Leave() {
        if(before is not { } was) return false;
        Forget();
        var c = mine;
        c.IdleFaceLinked = was.Linked;
        c.IdleFaceStrength = ClampIdleStrength(was.Strength);
        c.IdleMouthStrength = MouthStrength(was.MouthStrength);
        c.IdleCheekStrength = MouthStrength(was.CheekStrength);
        c.IdleFaceTongue = was.Tongue;
        c.IdleFaceTongueLift = was.TongueLift;
        c.IdleFaceTongueSide = was.TongueSide;
        c.IdleFaceDrool = was.Drool;
        if(!was.Drool) dropDrool();
        c.IdleFace = c.IdleFaceMouth = 0;
        return true;
    }

    /// <summary>What's worn isn't one of the favorites any more, however it's set.</summary>
    internal void Forget() => before = favorite = null;

    internal void Wear(FacePick pick) { if(pick.Saved is { } fav) Wear(fav); else Wear(pick.Id); }

    /// <summary>One expression for the whole face again: the mouth's own goes, its tongue with it.</summary>
    internal void Uncombine() {
        if(!mine.IdleFaceCombine) return;
        var tongue = TongueStyleOn(mine);
        mine.IdleFaceCombine = false;
        if(tongue && !TongueStyleOn(mine)) mine.IdleFaceTongue = false;
    }

    /// <summary>An expression put on (0: none) - the tongue out with one that's the tongue out, back in after it.</summary>
    internal void Wear(int id) {
        Leave();
        var tongueWas = TongueStyleOn(mine);
        mine.IdleFace = id;
        var tongueNow = TongueStyleOn(mine);
        if(tongueNow && !tongueWas) mine.IdleFaceTongue = true;
        else if(tongueWas && !tongueNow) mine.IdleFaceTongue = false;
        if(!Some) dropDrool();
    }

    /// <summary>The phone comes out.</summary>
    internal void KeepForPhone() {
        beforePhone = (Capture(string.Empty), before, favorite);
        favoriteOnPhone = false;
    }

    /// <summary>...and is put away: what you wore before it.</summary>
    internal void PutBack() {
        if(beforePhone is not { } kept) return;
        beforePhone = null;
        var was = kept.Face;
        if(favoriteOnPhone) Set(was);   // (a saved face worn for the shot: its blend and tongue off with it)
        else {
            if(mine.IdleFace == was.Face && mine.IdleFaceMouth == was.Mouth && mine.IdleFaceCombine == was.Combine) return;
            mine.IdleFace = was.Face; mine.IdleFaceMouth = was.Mouth;
            mine.IdleFaceCombine = was.Combine; mine.IdleFaceTongue = was.Tongue;
        }
        favoriteOnPhone = false;
        before = kept.Before;
        favorite = kept.Favorite;
        if(!Some) dropDrool();
        save();
    }

    /// <summary>None, your saved faces, then every expression in the Face window's order. Everyday: those only (for a Lalafell).</summary>
    internal List<FacePick> Picks(bool everyday = false) {
        var picks = new List<FacePick> { new(0) };
        foreach(var fav in mine.IdleFaceFavorites ?? new()) if(!everyday || EverydayOnly(fav)) picks.Add(new(0, fav));
        for(var group = 2; group >= 0; group--)
            foreach(var id in IdleLooks.Value.Keys)
                if(group == FaceGroup(id) && (!everyday || group == 1)) picks.Add(new(id));
        return picks;
    }

    /// <summary>What you're wearing now, as a line of the list.</summary>
    internal FacePick Pick() {
        // (a saved one, its blend changed since: still that one)
        var c = mine;
        if(before != null && favorite is { } fav && c.IdleFaceFavorites?.Contains(fav) == true &&
           fav.Face == c.IdleFace && fav.Combine == c.IdleFaceCombine && (!fav.Combine || fav.Mouth == c.IdleFaceMouth)) return new(0, fav);
        return new(IdleLookFor(c.IdleFace) != null ? c.IdleFace : 0);
    }
}
