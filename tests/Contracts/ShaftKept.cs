using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy.Tests;

/// <summary>A shaft's radius over a redraw: in the same clothes it's still the one measured.</summary>
internal static class ShaftKept {
    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        var who = ((Dalamud.Game.ClientState.Objects.Types.IGameObject)h.Call("SelfActor")!).Address;
        Headless.Kind("Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);   // (who it is: known from then on)
        var root = Directory.CreateTempSubdirectory("slappy-shaft-").FullName;
        string Worn(string name, float radius) {
            var points = Enumerable.Range(0, 24).Select(i => new Vector3(i % 2 == 0 ? radius : -radius, 0, i / 240f)).ToArray();
            var file = Path.Combine(root, name);
            File.WriteAllBytes(file, MadeFiles.Model([], new MadeFiles.Mesh("body", points, [.. points.Select(_ => Vector3.UnitX)],
                [.. points.Select(_ => new[] { ("iv_ochinko_a", (byte)255) })], [new([.. Enumerable.Range(0, 24)])])));
            return file;
        }
        var bones = "abcdef".Select((letter, i) => ($"iv_ochinko_{letter}", i - 1, i == 0 ? Vector3.Zero : new Vector3(0, 0, .1f))).ToArray();
        const float thin = 1f / 64, thick = 1f / 32;
        float Radius() => (float)h.Call("MeasuredRadius", who)!;
        // (what's asked for as somebody's hand is there, in every frame)
        bool Frames(int ms, Func<bool> done) => DrawnBody.Frames(h, ms, () => {
            h.Call("RequestMeasure", who);
            h.Call("CheckShaftCollection");
            h.Call("UpdateShaftMeasures");
            return done();
        });
        try {
            using(var drawn = new DrawnBody(who, [null, Worn("c0201e0000_top.mdl", thin)], bones)) {
                if(!Frames(3000, () => Radius() == thin)) wrong.Add($"measured: {Radius()}");
                h["measureNote"] = "";
                drawn.Redraw();
                var (lost, frames) = (0, 0);
                Frames(1500, () => { frames++; if(Radius() != thin) lost++; return false; });
                if(lost > 0) wrong.Add($"drawn anew in the same clothes: no radius in {lost} of {frames} frames");
                if(h.Get("measureNote") is not "") wrong.Add("...and measured again");
            }
            using(new DrawnBody(who, [null, Worn("c0201e0001_top.mdl", thick)], bones))
                if(!Frames(3000, () => Radius() == thick)) wrong.Add($"other clothes: {Radius()}");
        } finally {
            h.Call("ForgetMeasurements");
            h.Call("ForgetSkins");
            Directory.Delete(root, true);
        }
        check("a shaft drawn anew in the same clothes", wrong, "its radius all the way, measured once");
    }
}
