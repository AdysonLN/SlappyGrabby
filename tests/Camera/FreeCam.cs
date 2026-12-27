using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;

namespace GrabbySlappy.Tests;

// Cammy's free cam, switched off while you hold hands (source/CammyFreeCam.cs): Cammys made up here, loaded and unloaded as Dalamud does.
internal static unsafe partial class Program {
    /// <summary>A Cammy loaded, its free cam on or not, locked or not.</summary>
    private static (AssemblyLoadContext Its, Type FreeCam) Cammy() {
        var built = new PersistedAssemblyBuilder(new AssemblyName("Cammy"), typeof(object).Assembly);
        var type = built.DefineDynamicModule("Cammy").DefineType("Cammy.FreeCam", TypeAttributes.Public);
        type.DefineField("locked", typeof(bool), FieldAttributes.Private | FieldAttributes.Static);
        var on = type.DefineField("on", typeof(bool), FieldAttributes.Public | FieldAttributes.Static);
        var get = type.DefineMethod("get_Enabled", MethodAttributes.Public | MethodAttributes.Static, typeof(bool), []);
        var il = get.GetILGenerator();
        il.Emit(OpCodes.Ldsfld, on);
        il.Emit(OpCodes.Ret);
        type.DefineProperty("Enabled", PropertyAttributes.None, typeof(bool), null).SetGetMethod(get);
        type.CreateType();
        using var file = new MemoryStream();
        built.Save(file);
        file.Position = 0;
        var its = new AssemblyLoadContext("Cammy", isCollectible: true);
        return (its, its.LoadFromStream(file).GetType("Cammy.FreeCam", true)!);
    }

    private static void FreeCam() {
        var off = 0;
        Headless.Answer("ICommandManager.ProcessCommand", args => { if(args.OfType<string>().Contains("/cammy freecam")) off++; return true; });
        var cam = Activator.CreateInstance(Of("CammyFreeCam"), Headless.Any, null, [() => now], null)!;
        int Asked(double after) { off = 0; now += after; Do(cam, "Off"); return off; }
        void Set(Type its, string what, bool to) => its.GetField(what, Headless.Any)!.SetValue(null, to);

        now = 300;
        Check("no Cammy: nothing's done", Asked(0) == 0);
        var (first, one) = Cammy();
        Set(one, "on", true);
        Check("one loaded later: found when it's looked for again", Asked(5) == 0 && Asked(6) == 1);
        Check("...not switched twice while it's going off", Asked(1) == 0 && Asked(1.5) == 1);
        Set(one, "locked", true);
        Check("...locked: left alone", Asked(3) == 0);
        Set(one, "locked", false);
        Set(one, "on", false);
        Check("...off: nothing to do", Asked(3) == 0);

        // (reloaded or updated: the old one's still in memory, as it was)
        first.Unload();
        var (second, two) = Cammy();
        Set(two, "on", true);
        Check("Cammy reloaded: the new one's is switched off", Asked(11) == 1, off);
        Set(one, "on", true);
        Set(two, "on", false);
        Check("...the old one's not asked any more", Asked(11) == 0, off);
        second.Unload();
        Check("...unloaded: nothing's done", Asked(11) == 0 && Asked(11) == 0);
    }
}