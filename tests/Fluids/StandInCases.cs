using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using DrawObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.DrawObject;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>A stand-in is seen only while it's drawn with its own model.</summary>
internal static class StandInCases {
    private static unsafe void Run() {
        var me = Headless.Someone("Testa Probe", 0, new(100, 5, 80));
        var stand = Headless.Someone("", 2, new(100, 7, 80));
        Headless.Around(me, stand);
        var h = Headless.Start();
        var draw = (DrawObject*)NativeMemory.AllocZeroed(0x1000);
        ((GameObjectStruct*)stand.Address)->DrawObject = draw;

        bool Shown(string look, bool before, params (string, object?)[] with) {
            var a = Headless.New("StandIns+LeashActor", [("Address", stand.Address), ("Stage", 2), ("Skin", look), ("DrawnAt", DateTime.UtcNow), .. with]);
            h.Put("standIns.leashActors", new object[] { me.Address, 7 }, a);
            draw->IsVisible = before;
            h.Call("ShowStandIn", stand.Address, me.Address, (nint)7);
            return draw->IsVisible;
        }
        Check("a toy just drawn, its model not looked at yet: hidden", !Shown("dpsprop/silver", true));
        Check("...looked at, its own: seen", Shown("dpsprop/silver", false, ("FileChecked", true)));
        Check("...drawn as another's and given its files again: hidden", !Shown("dpsprop/silver", true, ("FileTries", 1)));
        Check("...can't be told what it's drawn with: seen after a while", Shown("dpsprop/silver", false, ("DrawnAt", DateTime.UtcNow.AddSeconds(-3))));
        Check("drips with their own model: seen", Shown("drip/silver", false, ("FileChecked", true), ("ModelOk", true), ("Dumped", true), ("VerifiedAt", DateTime.UtcNow)));
        Check("...taken for drips once, with another's now: hidden", !Shown("drip/silver", true, ("FileChecked", true), ("ModelOk", false), ("VerifiedAt", DateTime.UtcNow)));

        foreach(var file in new[] { "DripTest.cs", "DpsProp.cs", "Phone.cs", "SelfieStick.cs", "RemoteToyProps.cs", "ToyBox.cs" })
            Check($"{file} shows no stand-in unchecked", !File.ReadAllText(Path.Combine(Program.Source, file)).Contains("IsVisible = true"));
    }
}
