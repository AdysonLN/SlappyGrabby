using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy.Tests;

/// <summary>A model's file somebody else had open for a moment: tried again without a redraw.</summary>
internal static class ModelLocked {
    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        var who = ((Dalamud.Game.ClientState.Objects.Types.IGameObject)h.Call("SelfActor")!).Address;
        var file = Path.Combine(Path.GetTempPath(), $"slappy-{Guid.NewGuid():n}-c0201e0000_top.mdl");
        Vector3[] places = [new(0, 1.2f, 0), new(.012f, 1.2f, 0), new(0, 1.212f, 0)];
        File.WriteAllBytes(file, MadeFiles.Model([], new MadeFiles.Mesh("cloth", places, [.. places.Select(_ => -Vector3.UnitZ)],
            [.. places.Select(_ => new[] { ("j_sebo_a", (byte)255) })], [new([0, 1, 2])])));
        (string, int, Vector3)[] bones = [("j_sebo_a", -1, Vector3.UnitY)];
        int Points() => h.Call("Skin", who) is { } skin ? Hover.Items(skin, "Vertices").Length : -1;
        bool Till(int ms, Func<bool> done) => DrawnBody.Frames(h, ms, () => { h.Call("RequestSkin", who, false); return done(); });
        try {
            using(var drawn = new DrawnBody(who, [null, file], bones)) {
                using(File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    if(!Till(3000, () => Points() == 0)) wrong.Add($"its file held open: {Points()} points");
                if(!Till(8000, () => Points() == 3)) wrong.Add($"let go of, no redraw: {Points()} points");

                // measured first after a redraw in the same clothes, then asked for: the same skin, not nothing for ever
                drawn.Redraw();
                if(!DrawnBody.Frames(h, 3000, () => {
                    h.Call("Worn", who);
                    if(h.Call("looks.Known", who) is not { } draw) return false;
                    h.Call("Outfits.ForShaft", who, draw);
                    return Hover.Of(draw, "Copy") != null;
                })) wrong.Add("the redraw wasn't measured");
                if(!Till(3000, () => Points() == 3)) wrong.Add($"redrawn, and measured before the skin was wanted again: {Points()} points");
            }
        } finally {
            h.Call("ForgetSkins");
            File.Delete(file);
        }
        check("a model that couldn't be opened for a moment", wrong, "there once its file is let go of");
    }
}
