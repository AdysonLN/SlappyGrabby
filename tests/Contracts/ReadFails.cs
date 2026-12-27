using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy.Tests;

/// <summary>A reading that throws: not begun again in every frame.</summary>
internal static class ReadFails {
    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        var who = ((Dalamud.Game.ClientState.Objects.Types.IGameObject)h.Call("SelfActor")!).Address;
        int Reads() => (int)h.Get("skinReads")!;
        // (a bone that comes before its parent can't be read)
        using(new DrawnBody(who, [null, "chara/equipment/e0000/model/c0201e0000_top.mdl"], ("j_kosi", 1, default), ("j_sebo_a", -1, Vector3.UnitY))) {
            var before = Reads();
            DrawnBody.Frames(h, 1500, () => { h.Call("RequestSkin", who, false); return false; });
            if(Reads() - before != 1) wrong.Add($"asked for in every frame for 1.5 s: read {Reads() - before} times");
            if(h.Call("Skin", who) != null) wrong.Add("given out");
            h.Call("RequestSkin", who, false);
            if(h.Call("SkinBeingRead", who) is not false) wrong.Add("said to be on its way");
        }
        var mended = Reads();
        using(new DrawnBody(who, [null, "chara/equipment/e0000/model/c0201e0000_top.mdl"], ("j_sebo_a", -1, Vector3.UnitY)))
            if(!DrawnBody.Frames(h, 3000, () => { h.Call("RequestSkin", who, false); return h.Call("Skin", who) != null; }) || Reads() - mended != 1)
                wrong.Add($"redrawn since: read {Reads() - mended} times");
        h.Call("ForgetSkins");
        check("a skin whose reading throws is left alone for a while, a new draw isn't", wrong, "one reading of each");
    }
}
