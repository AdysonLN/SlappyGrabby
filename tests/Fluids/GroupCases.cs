using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>Who's in your group without a DPS (source/CumGroup.cs): asked for, refused, near enough, gone from the area.</summary>
internal static unsafe class GroupCases {
    private const string PalUid = "TESTAPAL22", OtherUid = "TESTOTHER3";

    private static void Run() {
        var (me, pal, other) = (Headless.Someone("Testa Probe", 0, default), Headless.Someone("Proba Secunda", 2, default), Headless.Someone("Invented Passer", 4, default));
        Drawn(me.Address, new(100, 5, 80));
        Drawn(other.Address, new(100, 5, 100));
        var palRoot = Drawn(pal.Address, new(110, 5, 80));
        Headless.Around(me, pal, other);
        IGameObject? target = null;
        var (area, said) = (130, new List<string>());
        Headless.Answer("ITargetManager.Target", _ => target);
        Headless.Answer("IClientState.TerritoryType", _ => Convert.ChangeType(area, typeof(IClientState).GetProperty("TerritoryType")!.PropertyType));
        Headless.Answer("IChatGui.Print", args => { said.Add(string.Join(" ", args)); return null; });
        try {
            var h = Headless.Start();
            (h["Enabled"], h["DefTouchOk"]) = (true, true);
            object palsPart = Headless.New("RemotePlayer", ("Uid", PalUid), ("Owner", pal.Address)), othersPart = Headless.New("RemotePlayer", ("Uid", OtherUid), ("Owner", other.Address));
            h.Put("remotes", PalUid, palsPart, OtherUid, othersPart);
            nint[] Around() { h.Call("cumGroup.Update"); return (nint[])h.Get("cumGroup.around")!; }
            string Sent() => (string)h.Call("cumGroup.State")!;
            string Told() { var all = string.Join("|", said); said.Clear(); return all; }
            HashSet<string> Denies(object part) => (HashSet<string>)Headless.PairValue(part, "TouchDenies")!;
            string mine = Ident("Testa Probe"), pals = Ident("Proba Secunda");

            Told();
            Check("nobody added: nobody in it, nothing sent", Around().Length == 0 && Sent() == "");
            h.Call("cumGroup.Toggle");
            Check("nobody targeted: said so", Told().Contains("target a pair first") && Sent() == "");
            target = pal;
            h.Call("cumGroup.Toggle");
            Check("a pair added: in it, and sent", Told().Contains("Proba Secunda is in your group") && Around().SequenceEqual([pal.Address]) && Sent() == $",\"cgr\":[\"{pals}\"]", Sent());
            var before = Around();
            Check("...the same ones: the same array", ReferenceEquals(before, Around()));
            Check("...asked whether they are", (bool)h.Call("cumGroup.Has", pal.Address)! && !(bool)h.Call("cumGroup.Has", other.Address)! && !(bool)h.Call("cumGroup.Has", (nint)0)!);

            Headless.Set(othersPart, "CumGroup", new[] { mine });
            Check("one who added you: in it too, not sent", Around().SequenceEqual([pal.Address, other.Address]) && Sent() == $",\"cgr\":[\"{pals}\"]");
            palRoot->Transform.Position = new Vector3(131, 5, 80);
            Check("over 30 m away: not in it", Around().SequenceEqual([other.Address]));
            palRoot->Transform.Position = new Vector3(129, 5, 80);
            Check("...back within: in it again", Around().Length == 2);
            h["DefFluidsOk"] = false;
            Check("you have 18+ fluids off for them: nobody in it", Around().Length == 0);
            (h["DefFluidsOk"], h["DefTouchOk"]) = (true, false);
            Check("...only Touch: that's for hands", Around().Length == 2);
            h["DefTouchOk"] = true;
            Denies(othersPart).Add(mine);
            Check("they have it off for you: not in it", Around().SequenceEqual([pal.Address]));
            target = other;
            Told();
            h.Call("cumGroup.Toggle");
            Check("...nor can you add them", Told().Contains("has 18+ fluids off for you") && Sent() == $",\"cgr\":[\"{pals}\"]");
            h["Enabled"] = false;
            Check("turned off: nobody in it", Around().Length == 0);
            h["Enabled"] = true;

            target = pal;
            h.Call("cumGroup.Toggle");
            Check("a second time: out of it again", Told().Contains("is out of your group") && Around().Length == 0 && Sent() == "");
            h.Call("cumGroup.Clear");
            Check("cleared with nobody in it: nothing said", Told() == "");
            h.Call("cumGroup.Toggle");
            Told();
            h.Call("cumGroup.Clear");
            Check("...with somebody: said, and empty", Told().Contains("group's cleared") && Around().Length == 0 && Sent() == "");
            h.Call("cumGroup.Toggle");
            area = 131;
            Check("another area: empty", Around().Length == 0 && Sent() == "");
        } finally {
            // (who's around too: what goes through other lists of Dalamud's is answered by the same name)
            foreach(var what in new[] { "ITargetManager.Target", "IClientState.TerritoryType", "IChatGui.Print", "IEnumerable`1.GetEnumerator", "IEnumerable.GetEnumerator" }) StandIn.Answers.TryRemove(what, out _);
        }
    }

    private static string Ident(string name) => (string)(Headless.Kind("SyncCodes") ?? Headless.PluginType).GetMethod("CharacterIdent", Headless.Any)!.Invoke(null, [name, 0u])!;

    // ---- somebody drawn, with a skeleton of no bones: only where they stand is asked

    [UnmanagedCallersOnly] private static uint IsCharacter(nint one) => (uint)ObjectType.CharacterBase;
    [UnmanagedCallersOnly] private static uint IsHuman(nint one) => (uint)CharacterBase.ModelType.Human;

    internal static Skeleton* Drawn(nint who, Vector3 at) {
        var model = Zeroed<Human>();
        var table = Zeroed<CharacterBase.CharacterBaseVirtualTable>();
        *(nint*)&table->GetObjectType = (nint)(delegate* unmanaged<nint, uint>)&IsCharacter;
        *(nint*)&table->GetModelType = (nint)(delegate* unmanaged<nint, uint>)&IsHuman;
        *(CharacterBase.CharacterBaseVirtualTable**)model = table;
        var skeleton = ((CharacterBase*)model)->Skeleton = Zeroed<Skeleton>();
        skeleton->PartialSkeletons = Zeroed<PartialSkeleton>();
        skeleton->PartialSkeletonCount = 1;
        var pose = Zeroed<hkaPose>();
        pose->Skeleton = Zeroed<hkaSkeleton>();
        skeleton->PartialSkeletons->HavokPoses[0] = (ulong)pose;
        (skeleton->Transform.Position, skeleton->Transform.Rotation, skeleton->Transform.Scale) = (at, Quaternion.Identity, Vector3.One);
        ((GameObjectStruct*)who)->DrawObject = (DrawObject*)model;
        return skeleton;
    }
    internal static T* Zeroed<T>() where T : unmanaged {
        var at = (T*)NativeMemory.AlignedAlloc((nuint)sizeof(T), 16);   // (never freed: the plugin may still look)
        NativeMemory.Clear(at, (nuint)sizeof(T));
        return at;
    }
}
