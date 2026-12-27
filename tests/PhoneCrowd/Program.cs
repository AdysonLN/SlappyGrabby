using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace GrabbySlappy.Tests;

// The people around who look at the phone's camera (source/PhoneCrowd.cs), and the signs and faces picked on the phone - theirs, and yours,
// put back with it (WornFace.cs, PhonePoses.cs): the built GrabbySlappy.dll outside the game (tests/Contracts/Headless.cs), on people made up
// (tests/Leaning/Figure.cs).
//   dotnet run            today's Debug build; how they stand turned to the camera against looking.txt
//   dotnet run -- write   writes looking.txt: only when they're meant to turn otherwise
//   dotnet run -- show [<dll>]   those numbers (of another build, one from before the classes too)
internal static class Program {
    private static int failed;
    internal static Headless H = null!;

    internal static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok || saw == null ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    private static int Main(string[] args) {
        Headless.Load(args is ["show", var other] ? other : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run(args);
    }

    // (Dalamud's own dlls are only found from there on)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int Run(string[] args) {
        Figure.Answers();
        var said = Looking.Settled();
        if(args is ["show", ..]) { foreach(var line in said) Console.WriteLine(line); return 0; }
        var file = Path.Combine(Headless.Meta("Here"), "looking.txt");
        if(args is ["write"]) { File.WriteAllLines(file, said); return 0; }
        var was = File.ReadAllLines(file);
        Check("as many ways to stand as are written down", was.Length == said.Count, $"{said.Count}, {was.Length} in looking.txt");
        foreach(var (before, now) in was.Zip(said)) Check(now.Split(" | ")[0], Near(before, now), $"{now}, and was {before}");
        Looking.Look();
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>The same words, and no number off by more than what's left to ease (each turns at a speed of their own).</summary>
    private static bool Near(string a, string b) {
        string[] x = a.Split(' ', ','), y = b.Split(' ', ',');
        return x.Length == y.Length && x.Zip(y).All(p => p.First == p.Second || (float.TryParse(p.First, CultureInfo.InvariantCulture, out var m) &&
            float.TryParse(p.Second, CultureInfo.InvariantCulture, out var n) && MathF.Abs(m - n) < .0025f));
    }

    // ---- the plugin's own, by name

    /// <summary>A method of one of its classes: the one that takes these.</summary>
    internal static object? Do(object on, string name, params object?[] args) {
        var one = on.GetType().GetMethods(Headless.Any).Single(m => m.Name == name && m.GetParameters() is var its && its.Length == args.Length &&
            its.Zip(args).All(p => p.Second == null ? !p.First.ParameterType.IsValueType || Nullable.GetUnderlyingType(p.First.ParameterType) != null : p.First.ParameterType.IsInstanceOfType(p.Second)));
        try { return one.Invoke(on, args); } catch(TargetInvocationException ex) { throw ex.InnerException!; }
    }
    internal static object? Of(object on, string name) => on.GetType().GetProperty(name, Headless.Any) is { } its ? its.GetValue(on) : (Headless.Field(on.GetType(), name) ?? throw new MissingFieldException(on.GetType().Name, name)).GetValue(on);
    internal static object? Set(string setting) => Headless.Field(Headless.SettingsType, setting)!.GetValue(H.Settings);
    internal static object Kind(string name) => Enum.Parse(Headless.Kind("Gesture")!, name);
    /// <summary>A line of the face lists.</summary>
    internal static object Line(int id, object? saved = null) => Activator.CreateInstance(Headless.Dll.GetType("GrabbySlappy.FacePick", true)!, id, saved)!;
    internal static IEnumerable<object> All(object? many) => ((IEnumerable)many!).Cast<object>();

    /// <summary>Somebody whose place can be changed, as the object table has them.</summary>
    internal static IPlayerCharacter Somebody(string name, int index, Func<System.Numerics.Vector3> at, Dalamud.Game.ClientState.Objects.Enums.ObjectKind kind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc) {
        var one = Headless.Someone(name, index, default);
        return StandIn.Make<IPlayerCharacter>(new Dictionary<string, StandIn.Answer> {
            ["Address"] = (_, _) => one.Address, ["ObjectIndex"] = (_, _) => (ushort)index, ["EntityId"] = (_, _) => (uint)(0x1000 + index), ["GameObjectId"] = (_, _) => (ulong)(0x1000 + index),
            ["ObjectKind"] = (_, _) => kind, ["Position"] = (_, _) => at(), ["Name"] = (_, _) => (Dalamud.Game.Text.SeStringHandling.SeString)name,
        });
    }

    internal static unsafe void Race(nint who, byte race, byte sex = 0, byte tribe = 1) {
        var custom = (byte*)&((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)who)->DrawData.CustomizeData;
        (custom[0], custom[1], custom[4]) = (race, sex, tribe);
        ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human*)((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)who)->GameObject.DrawObject)->Customize.Race = race;
        ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human*)((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)who)->GameObject.DrawObject)->Customize.Sex = sex;
    }
    internal static unsafe void Mode(nint who, FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes mode) => ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)who)->Mode = mode;
}
