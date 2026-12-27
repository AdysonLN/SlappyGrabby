using System.Numerics;

namespace GrabbySlappy;

/// <summary>Where a bone will be drawn, from where it's posed and what was measured of Customize+ (MeasuredBodies.cs, ShotHits.cs).
/// Your head hidden in first person is shrunk down into the neck after all that goes by it, and before the bones are taken to be
/// compared with how they're drawn: what's measured of it then isn't Customize+'s, and can be metres off.</summary>
internal static class DrawnBone {
    /// <summary>What was measured last (in frame <paramref name="changed"/>) is of the hidden head: last taken so in
    /// <paramref name="hidden"/>. Later than changed: taken again since, and not compared yet.</summary>
    internal static bool WasHidden(int hidden, int changed) => hidden >= changed;

    /// <summary>The new measure, eased a little out of the last one - not out of one too old, nor out of the hidden head's.</summary>
    internal static Matrix4x4 Eased(Matrix4x4 last, Matrix4x4 now, bool recent, bool hidden) => recent && !hidden ? Matrix4x4.Lerp(last, now, 0.5f) : now;

    /// <summary>As it'll be drawn. <paramref name="change"/>: what's done to it in its own space, <paramref name="delta"/>: in the
    /// model's, gone by without the first (null: not known). <paramref name="hidden"/>: neither, both would have the hidden head in them.</summary>
    internal static Matrix4x4 Now(Matrix4x4 posed, bool hidden, Matrix4x4? change, Matrix4x4? delta) =>
        hidden ? posed : change is { } own ? own * posed : delta is { } model ? posed * model : posed;
}
