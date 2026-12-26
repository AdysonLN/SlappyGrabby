using System;
using System.Numerics;

namespace GrabbySlappy;

// The end of a shaft on a measured body: left as it comes, the cum and the drip start there.
/// <param name="on">Going by the measured body is on (the settings).</param>
internal sealed class MeasuredTips(Func<bool> on, MeasuredTips.Others others) {
    /// <param name="Mode">Which of its shafts somebody has: PenisNone, PenisErect, PenisFlaccid.</param>
    /// <param name="Caged">Whether it's in a cage.</param>
    /// <param name="Fixed">How far off its bone the tip's drawn, model space (the bone update). Null: not known.</param>
    /// <param name="Usual">Where the cum would start by the bones alone, and which way it goes. Null: no such shaft.</param>
    /// <param name="Length">How long its shaft is drawn. Null: not known.</param>
    internal sealed record Others(Func<nint, int> Mode, Func<nint, bool> Caged, Func<nint, Vector3?> Fixed, Func<nint, (Vector3 At, Vector3 Way)?> Usual, Func<nint, float?> Length);

    internal const float TipOut = 0.002f;   // (m: the cum and the drip start this far out of a measured tip)

    /// <summary>The very end of its shaft as measured, now (world) - for one whose tip nobody set up (TipLeftAlone): the cum and
    /// the drip start right out of it then, without the way off it that was made for the usual one. False: not measured, set up
    /// by hand, another shaft than the one measured, or in a cage.</summary>
    internal unsafe bool At(nint actor, TipSettings? tips, out Vector3 at) {
        at = default;
        if(!on()) return false;
        var mode = others.Mode(actor);
        if(mode == PenisNone || !TipLeftAlone(tips, mode == PenisFlaccid) || others.Caged(actor) ||
           MeasuredAsk(actor)?.Rests is not { Tip: { } tip } rests || rests.TipSoft != (mode == PenisFlaccid)) return false;
        // (as ClickedTipWorld - but only looked at: this is asked from the UI too, in sync or not)
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale) || !PeekModel(pose, BoneIndex(HandBody(actor), pose, TipBone(mode)), out var bone)) return false;
        var turn = new Quaternion(bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W);
        at = rootAt + Vector3.Transform((ToVector(bone.Translation) + Vector3.Transform(tip * ToVector(bone.Scale), turn)) * rootScale, rootTurn);
        if(OnBoneThread && others.Fixed(actor) is { } off) at += Vector3.Transform(off * rootScale, rootTurn);
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    /// <summary>(UI) What the tip's settings would have to be for a measured tip that's left alone to stay where it's shown: the
    /// clicked tip, and how far off it the drip and the cum start (cm: along, up, to the side). Null: as set.</summary>
    internal (Vector3 Tip, Vector3 Drip, Vector3 Cum)? AsSet(nint actor, Settings of) {
        if(actor == 0 || !At(actor, TipSettingsFrom(of), out var tip) || MeasuredAsk(actor)?.Rests?.Tip is not { } local) return null;
        var right = new Vector3(TipOut * 100f, 0f, 0f);
        if(others.Mode(actor) == PenisFlaccid) return (local, right, right);
        // (the erect one's cum starts from its last joint, not from the clicked tip: PenisTipWorld)
        if(others.Usual(actor) is not var (end, way) || others.Length(actor) is not { } length || !Root(actor, out _, out var rootTurn, out _)) return null;
        var up = Vector3.Transform(Vector3.UnitY, rootTurn);
        up = SafeNormal(up - way * Vector3.Dot(up, way), Vector3.UnitY);
        var off = (tip + way * TipOut - (end + way * (length * 0.1f))) * 100f;
        return (local, right, new(Vector3.Dot(off, way), Vector3.Dot(off, up), Vector3.Dot(off, Vector3.Cross(way, up))));
    }

    /// <summary>How far its shaft's skin goes on past the last joint as measured, as a share of its joints' length - for the shaft on
    /// those joints (0 the erect one's, 1 the flaccid one's). Null: not measured, the other one was, or in a cage.</summary>
    internal float? Past(nint actor, int chain) =>
        MeasuredAsk(actor)?.Rests is { TipPast: { } past } rests && rests.TipSoft == (chain == 1) && !others.Caged(actor) ? past : null;
}
