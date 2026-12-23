using System.Collections.Generic;
using Aftertouch.Memory;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Less garbage in the bone update: the same work, without new sets and arrays for each go. Garbage is cleared by stopping
// every plugin at once, so what's made each frame comes back as a hitch now and then - worse on a slow processor.
// (Bones' names put together where they're asked for ($"j_te_{side}") were tried without the strings too, three ways: each
// took longer than making the string. Left as they are.)
public sealed partial class Plugin {
    // ---- the hands' sets, one after another (yours, your pairs', the ghost's) - handed back emptied, used again

    private readonly Spares<HashSet<int>> spareSets = new(() => new(), set => set.Clear());
    private readonly Spares<Dictionary<int, hkQsTransformf>> spareStarts = new(() => new(), starts => starts.Clear());
}
