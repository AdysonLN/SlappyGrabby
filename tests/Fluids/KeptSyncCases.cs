using System;
using System.Collections;
using System.Numerics;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

internal static class KeptSyncCases {
    private static void Run() {
        var h = Headless.Start();
        var skin = Headless.New("SkinCloud");
        var anchor = h.Call("KeptSyncAnchor", new Vector3(.125f, -.5f, .25f), Vector3.UnitY, true, true);
        var blob = Headless.New("KeptBlob", ("Anchor", anchor), ("Size", .5f), ("Streak", 2f), ("Lay", -Vector3.UnitX));
        var on = Headless.New("KeptPoint", ("State", 2), ("Anchor", anchor), ("Width", .25f));
        var off = Headless.New("KeptPoint", ("State", 4), ("From", 0), ("At", -.125f * Vector3.UnitY), ("Width", .125f));
        var strand = Headless.New("KeptStrand", ("Count", 2), ("P", new[] { on, off }), ("Spacing", .0625f));
        byte[] Written(object b, object s) => [.. (byte[])h.Call("KeptSyncBlobBytes", b, skin)!, .. (byte[])h.Call("KeptSyncStrandBytes", s, skin)!];

        // (layout 1: a blob on bare skin, a strand hanging from the same spot)
        var bytes = Written(blob, strand);
        const string page = "010009E20478ECC409007F0000380040810000" + "020002002C02003403E20478ECC409007F000400300000001EFB0000";
        Check("a kept page, down to the last byte", Convert.ToHexString(bytes) == page, Convert.ToHexString(bytes));

        const string look = "cumshot/silver|112233";
        var set = Headless.New("KeptSyncSet", ("Version", 8), ("Pages", new[] { (new[] { look }, bytes) }));
        var held = Headless.New("KeptSyncHeld", ("Set", set), ("Actor", Headless.Someone("Body", 2, default).Address));
        h.Call("keptFluidSync.KeptSyncOn", 5u, held, Vector3.Zero);
        var group = h.Call("keptFluid.PiecesOn", 5u)!;
        var blobs = (IList)Headless.PairValue(group, "Blobs")!;
        var strands = (IList)Headless.PairValue(group, "Strands")!;
        Check("read and put on their body, the same pieces in their colour", blobs.Count == 1 && strands.Count == 1 &&
            Headless.PairValue(blobs[0]!, "Look") is look && Headless.PairValue(strands[0]!, "Look") is look &&
            Convert.ToHexString(Written(blobs[0]!, strands[0]!)) == page);
    }
}
