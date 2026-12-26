using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace GrabbySlappy.Tests;

/// <summary>The bone update's own parts, from the leashes to the hiding of what nobody holds, one of them failing: which stand-ins it puts out of sight.</summary>
internal static class Unheld {
    public static void Run(Action<string, IReadOnlyList<string>, string> check) {
        var wrong = new List<string>();
        var h = Wire.Start();
        IPlayerCharacter me = Headless.Someone("Invented One", 0, new(100, 5, 80)), pal = Headless.Someone("Invented Two", 2, new(101, 5, 80));
        // (a leash on somebody, the phone, its stick, the test toy: by the other half of their key)
        var slots = new (string Name, nint Slot)[] { ("leash", pal.Address), ("phone", (nint)Headless.Field(Headless.PluginType, "PhoneSlot")!.GetValue(null)!), ("stick", (nint)Headless.Field(Headless.PluginType, "StickSlot")!.GetValue(null)!), ("toy", 2) };
        var stands = slots.Select((s, i) => Headless.Someone("", 240 + i, default)).ToArray();
        Headless.Around([me, pal, .. stands]);
        h.Put("standIns.ours", slots.SelectMany((s, i) => new object[] { new object[] { me.Address, s.Slot }, Headless.New("StandIns+StandIn", ("Index", (ushort)(40 + i)), ("Address", stands[i].Address), ("Stage", 2)) }).ToArray());

        var lists = h.Get("frameLists")!;
        var bones = lists.GetType().GetProperty("Bones", Headless.Any)!.GetValue(lists)!;
        var steps = ((Array)Headless.Field(bones.GetType(), "steps")!.GetValue(bones)!).Cast<object>().ToDictionary(s => (string)Headless.Field(s.GetType(), "Name")!.GetValue(s)!, s => (Action)Headless.Field(s.GetType(), "Run")!.GetValue(s)!);

        void Is(string what, string wanted, params string[] failing) {
            foreach(var s in stands) At(s.Address) = new(100, 5, 80);
            foreach(var part in (string[])["hands before", "leash", "phones", "crowd", "hands after phones", "signs", "stand-ins unheld"]) if(!failing.Contains(part)) steps[part]();
            // (out of sight: a kilometre under the ground)
            var hidden = string.Join(", ", slots.Where((_, i) => At(stands[i].Address).Y < -500).Select(s => s.Name));
            if(hidden != wanted) wrong.Add($"{what}: hidden {hidden}, not {wanted}");
        }
        Is("nobody holds any", "leash, phone, stick, toy");
        Is("the leashes' part failed", "phone, stick, toy", "leash");
        Is("the phones' part failed", "leash, toy", "phones");
        Is("the frame after", "leash, phone, stick, toy");
        // (your phone up, shown to you - and a kiss that moves you yet: the phone's put in the hand after it)
        (h["phoneUp"], h["phoneCam"]) = (true, 2);
        h.Put("kissing.kissWeight|kissWeight", me.Address, 1f);
        Is("the phone in your hand", "leash, stick, toy");
        Is("the phone in your hand, the leashes' part failed", "stick, toy", "leash");
        h["phoneUp"] = false;
        Is("the phone put away", "leash, phone, stick, toy");
        Is("the phone put away, the leashes' part failed", "phone, stick, toy", "leash");
        check("a stand-in nobody holds goes out of sight at once, one whose part failed stays", wrong, "so it is");
    }

    private static unsafe ref Vector3 At(nint who) => ref System.Runtime.CompilerServices.Unsafe.As<FFXIVClientStructs.FFXIV.Common.Math.Vector3, Vector3>(ref ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->Position);
}
