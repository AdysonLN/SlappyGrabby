using System;
using System.Collections.Generic;

namespace GrabbySlappy.Tests;

/// <summary>That nobody's handed the address of something of ours the game has taken away meanwhile.</summary>
internal static class Gone {
    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        var me = Headless.Someone("Invented One", 0, default);
        var stand = Headless.Someone("", 240, default);
        const long slot = 77;
        void Is(string what, nint wanted) {
            var now = (nint)h.Call("propModels.StandInOf", me.Address, (nint)slot)!;
            if(now != wanted) wrong.Add($"{what}: {(now == 0 ? "none" : now == stand.Address ? "its address" : "another address")}");
        }
        void Stage(int stage) => h.Put("standIns.ours", new object[] { me.Address, (nint)slot }, Headless.New("StandIns+StandIn", ("Index", (ushort)40), ("Address", stand.Address), ("Stage", stage)));
        Headless.Around(me, stand);
        Stage(1);
        Is("not drawn yet", 0);
        Stage(2);
        Is("drawn", stand.Address);
        Headless.Around(me);
        Is("taken by the game, not forgotten yet", 0);
        check("a stand-in the game has taken isn't handed out", wrong, "so it is");
    }
}
