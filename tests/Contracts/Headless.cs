using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.IoC;

namespace GrabbySlappy.Tests;

/// <summary>The built plugin made outside the game: its own constructor, on stand-ins for Dalamud's services. No game
/// memory is there: what's asked of the game itself (a skeleton, a hook) isn't answered.</summary>
internal sealed class Headless {
    public const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static Assembly Dll = null!;
    public static Type PluginType = null!, SettingsType = null!;
    private static string folder = string.Empty;
    private static int made;

    public object Plugin = null!;
    public object Settings = null!;
    /// <summary>The settings' own file, and the folder beside it.</summary>
    public string SettingsFile = string.Empty, Folder = string.Empty;
    public readonly ConcurrentQueue<string> Errors = new();
    /// <summary>IPC: each name with its types, and what answers there (null: an event, nothing answers).</summary>
    public readonly SortedDictionary<string, (Type[] Types, Delegate? Answers)> Ipc = new(StringComparer.Ordinal);
    /// <summary>...and what was said to them, in order: RegisterFunc, UnregisterAction... The one that can't be taken back.</summary>
    public readonly List<(string How, string Name)> IpcSaid = [];
    public string? IpcStuck;

    /// <summary>The plugin's libraries: beside it, or Dalamud's own.</summary>
    public static void Load(string dll) {
        dll = Path.GetFullPath(dll);
        var folders = new[] { Path.GetDirectoryName(dll)!, Meta("Dalamud") };
        AssemblyLoadContext.Default.Resolving += (context, name) =>
            folders.Select(f => Path.Combine(f, name.Name + ".dll")).FirstOrDefault(File.Exists) is { } file ? context.LoadFromAssemblyPath(file) : null;
        AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, name) => {
            foreach(var f in folders)
                foreach(var file in new[] { name, name + ".dll" })
                    if(File.Exists(Path.Combine(f, file)) && NativeLibrary.TryLoad(Path.Combine(f, file), out var handle)) return handle;
            return 0;
        };
        Dll = AssemblyLoadContext.Default.LoadFromAssemblyPath(dll);
        PluginType = Dll.GetType("GrabbySlappy.Plugin", true)!;
        SettingsType = Dll.GetType("GrabbySlappy.Settings", true)!;
        // (what a run before left: cut off, or something still written while it ended)
        foreach(var old in Directory.GetDirectories(Path.GetTempPath(), Folders + "*"))
            try { if(!int.TryParse(Path.GetFileName(old)[Folders.Length..], out var id) || !System.Diagnostics.Process.GetProcesses().Any(p => p.Id == id)) Directory.Delete(old, true); } catch(Exception) { }
        folder = Path.Combine(Path.GetTempPath(), Folders + Environment.ProcessId);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { StopNote(); try { Directory.Delete(folder, true); } catch(Exception) { } };
    }

    private const string Folders = "slappy-contracts-";

    /// <summary>(The crash note of the one before: a file held open, and it listens to every error there is. And its support log: another.)</summary>
    private static void StopNote() {
        Dll.GetType("GrabbySlappy.CrashNote")?.GetMethod("Stop", Any)?.Invoke(null, null);
        Dll.GetType("GrabbySlappy.SupportSessions")?.GetMethod("Stop", Any)?.Invoke(null, null);
    }

    public static string Meta(string key) => typeof(Headless).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == key).Value!;

    /// <summary>What's known of each prop, out of the props' pack beside the plugin - or their zip, from before there was one - into that folder.</summary>
    public static void PropCatalog(string folder) {
        const string name = "catalog.json";
        var beside = Path.Combine(Path.GetDirectoryName(Dll.Location)!, "GrabbySlappy.RpProps");
        if(!File.Exists(beside + ".pack")) {
            using var zip = System.IO.Compression.ZipFile.OpenRead(beside + ".zip");
            using var said = zip.GetEntry(name)!.Open();
            using var to = File.Create(Path.Combine(folder, name));
            said.CopyTo(to);
            return;
        }
        // (the plugin's own way of reading it, all of it: there's no other. Kept for the next suite, as long as it's that pack)
        var pack = new FileInfo(beside + ".pack");
        var all = Path.Combine(Path.GetTempPath(), $"slappy-props-{pack.Length:x}-{pack.LastWriteTimeUtc.Ticks:x}");
        if(!File.Exists(Path.Combine(all, name))) {
            var part = all + "-" + Environment.ProcessId;
            using(var from = File.OpenRead(beside + ".pack")) Dll.GetType("SlappyProps.PackedProps", true)!.GetMethod("Unpack", Any)!.Invoke(null, [from, part]);
            Directory.CreateDirectory(all);
            File.Copy(Path.Combine(part, name), Path.Combine(all, name), true);
            Directory.Delete(part, true);
        }
        File.Copy(Path.Combine(all, name), Path.Combine(folder, name), true);
    }

    /// <summary>Settings as Dalamud writes them.</summary>
    public static string TextOf(object settings) => Newtonsoft.Json.JsonConvert.SerializeObject(settings, Newtonsoft.Json.Formatting.Indented, new Newtonsoft.Json.JsonSerializerSettings {
        TypeNameAssemblyFormatHandling = Newtonsoft.Json.TypeNameAssemblyFormatHandling.Simple, TypeNameHandling = Newtonsoft.Json.TypeNameHandling.Objects });

    /// <summary>The plugin started with these settings (null: its first start ever; a text: the file as it is) - in a folder of its own, nothing kept from the last.</summary>
    public static unsafe Headless Start(object? settings = null) {
        // (what the game itself is asked: the animation someone's in - none - and how you walk)
        Asked(typeof(FFXIVClientStructs.FFXIV.Client.Game.Character.TimelineContainer).GetField("TimelineSequencer")!.FieldType, "GetSlotTimeline", Nothing);
        Asked(typeof(FFXIVClientStructs.FFXIV.Client.Game.Control.Control), "Instance", Zeros);
        // (...and who's there: its own list - Around fills it - and no character of a plugin's)
        Asked(typeof(FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectManager), "Instance", (nint)There);
        Asked(typeof(FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState), "Instance", Zeros);
        Asked(typeof(FFXIVClientStructs.FFXIV.Client.Game.Object.ClientObjectManager), "Instance", Zeros);
        if(!AnswersSlots) Asked(typeof(FFXIVClientStructs.FFXIV.Client.Game.Object.ClientObjectManager), "GetObjectByIndex", Nothing);
        var it = new Headless();
        var here = it.Folder = Path.Combine(folder, (++made).ToString());
        Directory.CreateDirectory(here);
        it.SettingsFile = here + ".json";
        if(settings != null) File.WriteAllText(it.SettingsFile, settings as string ?? TextOf(settings));
        Answer("IDalamudPluginInterface.ConfigFile", _ => new FileInfo(it.SettingsFile));
        Answer("IDalamudPluginInterface.GetPluginConfig", _ => settings);
        Answer("IDalamudPluginInterface.GetPluginConfigDirectory", _ => here);
        Answer("IDalamudPluginInterface.AssemblyLocation", _ => new FileInfo(Dll.Location));
        Answer("ISigScanner.ScanText", _ => throw new KeyNotFoundException("there's no game to look in"));   // (as Dalamud's own when it finds nothing)
        Answer("IPluginLog.Error", args => { it.Errors.Enqueue(string.Join(" | ", args.Select(a => a?.ToString()))); return null; });
        StandIn.Answers["IDalamudPluginInterface.GetIpcProvider"] = (method, args) => it.Gate((string)args[0]!, method);
        var pluginInterface = StandIn.Make<Dalamud.Plugin.IDalamudPluginInterface>();
        void Fill(Type type) {
            foreach(var service in type.GetProperties(Any))
                if(service.GetCustomAttribute<PluginServiceAttribute>() != null)
                    service.SetValue(null, service.PropertyType == typeof(Dalamud.Plugin.IDalamudPluginInterface) ? pluginInterface : StandIn.Make(service.PropertyType));
        }
        StandIn.Answers["IDalamudPluginInterface.Create"] = (method, _) => {
            var services = Activator.CreateInstance(method.ReturnType);
            Fill(method.ReturnType);
            return services;
        };
        // (older builds for the references have the services on Plugin itself)
        var older = PluginType.GetConstructor(Type.EmptyTypes) != null;
        if(older) Fill(PluginType);
        StopNote();
        // (static since the classes in Homes have them: the bodies and skins of the plugin before this one, as a load in the game never finds them)
        foreach(var name in (string[])["bodies", "handBodies", "tailKnown", "creatureSkins", "measured", "povWritten", "loweredNow"])
            if(Has(name) is { } on && Field(on, name) is { IsStatic: true } bodies) ((IDictionary)bodies.GetValue(null)!).Clear();
        Dll.GetType("GrabbySlappy.PenisMeasure")?.GetMethod("ForgetMeasurements", Any)?.Invoke(null, null);
        Dll.GetType("GrabbySlappy.SkinLibrary")?.GetMethod("ForgetSkins", Any)?.Invoke(null, null);
        it.Plugin = older ? Activator.CreateInstance(PluginType)! : Activator.CreateInstance(PluginType, pluginInterface)!;
        it.Set("warmUp.warmStop|warmStop", true);   // (nothing here is in a hurry)
        // (no output of this PC's opened for it: there's no way to any)
        if(Field(PluginType, "sounds")?.GetValue(it.Plugin) is { } sounds && Field(sounds.GetType(), "ways") is { } ways) ways.SetValue(sounds, Array.CreateInstance(ways.FieldType.GetElementType()!, 0));
        // (one from before SettingsStore.cs has them itself)
        it.Settings = Field(PluginType, "mainConfig") is { } own ? own.GetValue(it.Plugin)! : Field(Dll.GetType("GrabbySlappy.SettingsStore", true)!, "Mine")!.GetValue(it.Get("store"))!;
        return it;
    }

    /// <summary>A suite answers itself who's in a plugin's slot.</summary>
    public static bool AnswersSlots;
    public static void Asked(Type of, string what, nint answer) => ((InteropGenerator.Runtime.Address)of.GetNestedType("Addresses", Any)!.GetField(what, Any)!.GetValue(null)!).Value = answer;
    private static readonly unsafe nint Zeros = (nint)NativeMemory.AllocZeroed(0x20000);
    private static readonly unsafe FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectManager* There =
        (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectManager*)NativeMemory.AllocZeroed(FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectManager.StructSize);

    private object Gate(string name, MethodInfo asked) {
        if(name == "GrabbySlappy.Warm") return StandIn.Make(asked.ReturnType);   // (no gate for others: Warm.cs, from a thread of its own)
        Ipc.TryAdd(name, (asked.GetGenericArguments(), null));
        StandIn.Answer register = (how, args) => { IpcSaid.Add((how.Name, name)); Ipc[name] = (Ipc[name].Types, (Delegate)args[0]!); return null; };
        StandIn.Answer off = (how, _) => { IpcSaid.Add((how.Name, name)); Ipc[name] = (Ipc[name].Types, null); return name == IpcStuck ? throw new InvalidOperationException("made to fail") : null; };
        return StandIn.Make(asked.ReturnType, new Dictionary<string, StandIn.Answer> { ["RegisterFunc"] = register, ["RegisterAction"] = register, ["UnregisterFunc"] = off, ["UnregisterAction"] = off });
    }

    public static void Answer(string what, Func<object?[], object?> answer) => StandIn.Answers[what] = (_, args) => answer(args);

    /// <summary>What other plugins answer, by the end of the IPC name (GetState for Glamourer.GetState). Null, or one not named: nobody's there.</summary>
    public static void Plugins(Dictionary<string, Func<object?[], object?>>? answers) => StandIn.Answers["IDalamudPluginInterface.GetIpcSubscriber"] = (method, args) => {
        if(answers == null || !answers.TryGetValue(((string)args[0]!).Split('.')[1], out var answer)) return StandIn.Make(method.ReturnType);
        return StandIn.Make(method.ReturnType, new Dictionary<string, StandIn.Answer> { ["HasFunction"] = (_, _) => true, ["InvokeFunc"] = (_, given) => answer(given) });
    };

    // ---- what's inside it, by name

    public static FieldInfo? Field(Type type, string name) {
        for(var t = type; t != null; t = t.BaseType) if(t.GetField(name, Any | BindingFlags.DeclaredOnly) is { } field) return field;
        return name.StartsWith('<') ? null : Field(type, $"<{name}>k__BackingField");   // (a property that keeps it itself)
    }
    /// <summary>Whose it is by now: Plugin's or a class taken out of it (source/Globals.cs).
    /// Null: nobody's.</summary>
    private static Type? Has(string name) => Homes.FirstOrDefault(t => name.Split('|').Any(n => Field(t, n) != null));
    private static IEnumerable<Type> Homes => new[] { "Plugin", "Ipc", "Services", "Logging", "ChatLines", "PresenceGame", "Skeletons", "SkinLibrary", "SkinPoints", "SkinPicker", "SkinLanding", "SkinDots", "CreatureSkins", "SkinNow", "MeasuredBodies", "PenisMeasure", "JsonNumbers", "PlainMath", "BoneMath", "FaceMath", "FaceBones", "FaceSaid", "BodyKind", "GrabMath", "Unseen", "FrameTime", "DpsReset", "DpsSpots", "StandInBones", "KeptSyncBytes", "HiddenHead", "SpotDefaults", "LegSolver", "KissShape", "BoneShape", "FingerShape", "LeanMath", "DuoRules", "Consents", "TouchRules", "Pairs", "PairRoster", "PairList", "ServerLink", "AutoPairs", "KnownCodes", "SyncCodes", "OnlineCount", "PairPermissionsWindow", "PairListView", "SyncToolbar", "Fight", "ToyRemote", "Shafts", "Climaxes", "ClimaxHearts", "ShaftOpening", "HeartArt", "ClimaxTimes", "Sequence", "TimelineRecorder", "ClimaxCapture", "FaceCapture", "SignTables", "SignSelection", "Signs", "HandFrame", "Undressing", "UndressControls", "Actors", "GposeSession", "LegHandles", "LeanPlans", "LeanPicker", "DpsButtons", "Phone", "PhoneModel", "PhoneBodies", "PhonePoser" }.Select(name => Dll.GetType("GrabbySlappy." + name)).OfType<Type>();
    private object Owner(Type? type) => type?.Name switch {
        "Ipc" => Its("ipc"),
        "SkinPicker" => Its("skinPicker"),
        "SkinLanding" => Get("handPoser.landing")!,
        "SkinDots" => Its("skinDots"),
        "Consents" => Its("consents"),
        "TouchRules" => Get("consents.touch")!,
        "Pairs" => Its("pairs"),
        "PairRoster" => Its("pairRoster"),
        "PairList" => Its("pairList"),
        "ServerLink" => Its("serverLink"),
        "AutoPairs" => Its("autoPairs"),
        "KnownCodes" => Its("knownCodes"),
        "OnlineCount" => Its("onlineCount"),
        "PairPermissionsWindow" => Its("pairPermissions"),
        "PairListView" => Its("pairListView"),
        "SyncToolbar" => Its("syncToolbar"),
        "Fight" => Its("fight"),
        "ToyRemote" => Its("toyRemote"),
        "Shafts" => Its("shafts"),
        "Climaxes" => Its("climaxes"),
        "ClimaxHearts" => Its("hearts"),
        "ShaftOpening" => Its("shaftOpening"),
        "Sequence" => Its("sequence"),
        "TimelineRecorder" => Its("timeline"),
        "ClimaxCapture" => Its("climaxCapture"),
        "FaceCapture" => Its("capturedFaces"),
        "SignSelection" => Its("signSelection"),
        "Signs" => Its("signs"),
        "Phone" => Its("phone"),
        "PhoneBodies" => Its("phoneBodies"),
        "PhonePoser" => Its("phonePoser"),
        "HandFrame" => Its("handFrame"),
        "Undressing" => Its("undressing"),
        "UndressControls" => Its("undressControls"),
        "Actors" => Its("ownActors"),
        "GposeSession" => Its("gposeSession"),
        "LegHandles" => Its("legHandles"),
        "LeanPlans" => Its("leanPlans"),
        "LeanPicker" => Its("leanPicker"),
        _ => Plugin,
    };
    /// <summary>(More names with a | between: whichever there is.)</summary>
    private static FieldInfo Known(Type type, string name) => name.Split('|').Select(n => Field(type, n)).FirstOrDefault(f => f != null) ?? throw new MissingFieldException(type.Name, name);
    /// <summary>Where a name leads: its field, and what has it. "openHoles.clits": clits of what Plugin has as openHoles, as deep as it goes.
    /// "fightOn|fight.on": whichever there is, the first of them. Null: none of them. (Nobody has it: what's on the way there isn't made.)</summary>
    private (object? On, FieldInfo Field)? Find(string name) {
        foreach(var way in name.Split('|')) {
            object? on = null;
            FieldInfo? at = null;
            foreach(var part in way.Split('.')) {
                if(at == null) {
                    var home = Has(part);
                    on = Owner(home);
                    at = home == null ? null : Field(home, part);
                }
                else { on = at.IsStatic || on != null ? at.GetValue(on) : null; at = Field(on?.GetType() ?? at.FieldType, part); }
                if(at == null) break;
            }
            if(at != null) return (on, at);
        }
        return null;
    }
    private (object? On, FieldInfo Field) Found(string name) => Find(name) ?? throw new MissingFieldException(PluginType.Name, name);

    public object? Get(string field) {
        return Missing(field) ? null : Found(field) is var (on, its) && (on != null || its.IsStatic) ? its.GetValue(on) : null;
    }

    public Dictionary<string, string> TileCommands() {
        var tiles = (Array)Get("quickTiles.tiles")!;
        return tiles.Cast<object>().ToDictionary(t => (string)Known(t.GetType(), "Id").GetValue(t)!,
            t => (string)t.GetType().GetProperty("Command", Any)!.GetValue(t)!);
    }

    /// <summary>The class that has a feature's state by now, by Plugin's field for it. A build from before that: the plugin itself.</summary>
    public object Its(string part) => Field(PluginType, part)?.GetValue(Plugin) ?? Plugin;

    private void Set(string field, object? value) {
        var (on, its) = Found(field);
        // (of a struct there's only a copy here: set in that, it would be lost)
        if(!its.IsStatic && (on is null or ValueType)) throw new InvalidOperationException($"{field}: {(on == null ? "nobody has it yet" : "in a struct, which is set as a whole")}");
        its.SetValue(on, Fit(value, its.FieldType));
    }

    /// <summary>Writing a reference: what that one has no field for is left out of a case, and listed.</summary>
    public static bool Older;
    public static readonly SortedSet<string> Lacks = new(StringComparer.Ordinal);
    private bool Missing(string name) => Older && Find(name) == null && !name.Split('|').Any(n => Field(SettingsType, n) != null) && (Lacks.Add(name) || true);

    /// <summary>One of its fields given a value - or a setting, by its name.</summary>
    public object? this[string name] {
        set {
            if(Missing(name)) return;
            if(Find(name) != null) Set(name, value); else Setting(name, value);
        }
    }

    public void Setting(string name, object? value) { var f = Known(SettingsType, name); f.SetValue(Settings, Fit(value, f.FieldType)); }

    /// <summary>One of its collections with these in it, and nothing else (a dictionary: key, value, key, value).</summary>
    public void Put(string field, params object?[] value) {
        if(Get(field) is not { } now) return;
        if(now is Array) { Set(field, value); return; }
        now.GetType().GetMethod("Clear")!.Invoke(now, null);
        var types = now.GetType().GetGenericArguments();
        var add = now.GetType().GetMethod("Add", types)!;
        if(types.Length == 2) for(var i = 0; i < value.Length; i += 2) add.Invoke(now, [Fit(value[i], types[0]), Fit(value[i + 1], types[1])]);
        else foreach(var one in value) add.Invoke(now, [Fit(one, types[0])]);
    }

    /// <summary>What's going on, as whoever works it out would put it in place (source/Scene.cs). A build from before Scene has the field itself.</summary>
    /// <param name="fact">Which: "Dps". Its class is found by what Scene keeps there.</param>
    public void Going(string fact, string before, params object?[] all) {
        if(Field(PluginType, before) != null) { this[before] = all; return; }
        var scene = Get("scene")!;
        var kept = Field(scene.GetType(), fact)!;
        var of = kept.FieldType.GetMethod("Of", Any)!;
        var list = of.GetParameters()[1].ParameterType;
        var one = list.GetGenericArguments()[0];
        var fit = (IList)Activator.CreateInstance(list)!;
        // (what isn't said of one is as it is by default)
        foreach(var values in all) fit.Add(Activator.CreateInstance(one, one.GetConstructors(Any).MaxBy(c => c.GetParameters().Length)!.GetParameters()
            .Select((p, i) => i < ((object?[])values!).Length ? Fit(((object?[])values)[i], p.ParameterType) : p.DefaultValue).ToArray()));
        kept.SetValue(scene, of.Invoke(null, [kept.GetValue(scene), fit]));
    }

    /// <summary>The preset and GPose lists were both in Plugin in earlier builds.</summary>
    public static IEnumerable SettingsFields(string list) {
        var owner = Kind(list == "DpsPresetFields" ? "DpsPreset" : "ActorSettings");
        return (IEnumerable)((owner == null ? null : Field(owner, list)) ?? Field(PluginType, list))!.GetValue(null)!;
    }

    /// <summary>One of the plugin's own types, whichever class it's in by now.</summary>
    public static Type? Kind(string type) => Dll.GetType("GrabbySlappy." + type) ?? Homes.Select(t => t.GetNestedType(type, Any)).FirstOrDefault(t => t != null) ?? Dll.GetType("GrabbySlappy.SkinCloud+" + type) ?? Dll.GetType("GrabbySlappy.Rig+" + type) ?? Dll.GetType("GrabbySlappy.DpsSession+" + type) ?? Dll.GetType("GrabbySlappy.Arms+" + type) ?? Dll.GetType("GrabbySlappy.Companions+" + type) ?? Dll.GetType("GrabbySlappy.PropHands+" + type) ?? Dll.GetType("GrabbySlappy.Carrying+" + type) ?? Dll.GetType("GrabbySlappy.KeptFluidSync+" + type);

    /// <summary>...made without the game, with these fields.</summary>
    public static object New(string type, params (string Name, object? Value)[] fields) {
        var of = Kind(type) ?? throw new TypeLoadException(type);
        object made;
        try { made = Activator.CreateInstance(of, true)!; }
        catch(MissingMethodException) {   // (a record: by its longest constructor, each value by its name)
            var by = of.GetConstructors(Any).Where(c => !c.IsStatic).MaxBy(c => c.GetParameters().Length)!;
            made = by.Invoke(by.GetParameters().Select(p => fields.FirstOrDefault(f => f.Name == p.Name) is { Name: not null } given ? Fit(given.Value, p.ParameterType)
                : p.HasDefaultValue && p.DefaultValue != null ? p.DefaultValue : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray());
            return made;
        }
        // (our characters: one's slot and address are what it was given out with. One from before Own keeps the two itself)
        if(Field(of, "Own") is { } own && fields.Any(f => f.Name is "Index" or "Address" or "Clone")) {
            object? Given(params string[] names) => fields.FirstOrDefault(f => names.Contains(f.Name)).Value;
            own.SetValue(made, Own(Convert.ToUInt16(Given("Index") ?? 0), (nint)(Given("Address", "Clone") ?? (nint)0)));
            fields = fields.Where(f => f.Name is not ("Index" or "Address" or "Clone")).ToArray();
        }
        foreach(var (name, value) in fields) Set(made, name, value);
        return made;
    }

    /// <summary>One of our characters as its owner gives it out - its slot asked of the game, as the plugin does.</summary>
    private static object Own(ushort index, nint address) {
        var at = Dll.GetType("GrabbySlappy.OwnObjects", true)!.GetMethod("CharacterIn", Any)!.CreateDelegate<Func<ushort, nint>>();
        return Activator.CreateInstance(Dll.GetType("GrabbySlappy.Own", true)!, Any, null, [at, index, address], null)!;
    }

    /// <summary>The test copy, at this address.</summary>
    public nint TestCopy {
        get {
            var owner = Its("copyForTests");
            return Field(owner.GetType(), owner == Plugin ? "testCopy" : "character") is { } its ? (nint)Field(its.FieldType, "Address")!.GetValue(its.GetValue(owner))! : (nint)Get("testClone")!;
        }
        set {
            var owner = Its("copyForTests");
            if(Field(owner.GetType(), owner == Plugin ? "testCopy" : "character") is { } its) its.SetValue(owner, Own(0, value)); else this["testClone"] = value;
        }
    }

    public const string StopAll = "interactionStop.StopAll";
    public const string OwnHands = "handsOwn|holds.handsOwn.items|holds.handsOwn|hands";

    /// <summary>A pair's or an actor's two hands, kept in slots or directly on older builds.</summary>
    public static Array HandItems(object who) {
        var hands = Known(who.GetType(), "Hands").GetValue(who)!;
        return hands as Array ?? (Array)Known(hands.GetType(), "items").GetValue(hands)!;
    }

    /// <summary>A value as that type wants it: a number for an enum, tuples and lists of anything into the real ones.</summary>
    public static object? Fit(object? value, Type to) {
        if(value == null || to.IsInstanceOfType(value)) return value;
        to = Nullable.GetUnderlyingType(to) ?? to;
        if(to.IsInstanceOfType(value)) return value;
        if(to.IsEnum) return value is string named ? Enum.Parse(to, named) : Enum.ToObject(to, value);
        if(to == typeof(nint)) return (nint)Convert.ToInt64(value);
        if(value is Pointer) return to.IsPointer ? value : View(value);
        if(value is float weight && to.FullName == "GrabbySlappy.PhoneHolder") {
            var holder = New("PhoneHolder");
            var rise = Known(to, "Whole").GetValue(holder)!;
            rise.GetType().GetMethod("To", Any)!.Invoke(rise, [weight]);
            return holder;
        }
        if(value is Array && to.FullName == "GrabbySlappy.HandSlots") {
            var slots = Activator.CreateInstance(to, true)!;
            Set(slots, "items", value);
            return slots;
        }
        if(value is Array from && to.IsArray) {
            var array = Array.CreateInstance(to.GetElementType()!, from.Length);
            for(var i = 0; i < from.Length; i++) array.SetValue(Fit(from.GetValue(i), to.GetElementType()!), i);
            return array;
        }
        if(value is Array items && typeof(IList).IsAssignableFrom(to)) {
            var list = (IList)Activator.CreateInstance(to)!;
            foreach(var one in items) list.Add(Fit(one, to.GetGenericArguments()[0]));
            return list;
        }
        if(value is Array parts && to.FullName!.StartsWith("System.ValueTuple"))
            return Activator.CreateInstance(to, to.GetGenericArguments().Select((t, i) => Fit(parts.GetValue(i), t)).ToArray());
        return Convert.ChangeType(value, to);
    }

    /// <summary>A pose (a boxed hkaPose*) as the plugin hands it on: one of the game's - or a copy, its bones written straight.</summary>
    public static object View(object pose, bool copy = false, object? stance = null) {
        var view = Kind("PoseView")!;
        return copy ? view.GetMethod("Copy")!.Invoke(null, [pose, stance])! : view.GetMethod("op_Implicit")!.Invoke(null, [pose])!;
    }

    // The cases keep the same names across builds. A hold used to keep these fields itself.
    private static FieldInfo? HandPart(Type type, string name) {
        if(type.Name != "HandHold" || Field(type, name) != null) return null;
        foreach(var part in new[] { "Spot", "Grip", "Wrap", "Joined", "Strike", "Arm", "Ghost", "Part" })
            if(Field(type, part) is { } at && Field(at.FieldType, name) != null) return at;
        return null;
    }

    public static bool HasHandField(string name) {
        var type = Kind("HandHold")!;
        return Field(type, name) != null || HandPart(type, name) != null;
    }

    public static object? HandValue(object hold, string name) {
        var on = HandPart(hold.GetType(), name)?.GetValue(hold) ?? hold;
        return Known(on.GetType(), name).GetValue(on);
    }

    // The pair's fields have the same names as before they were grouped by feature.
    public static IEnumerable<FieldInfo> PairParts(Type type) =>
        type.GetFields(Any).Where(f => !f.IsStatic && f.FieldType.DeclaringType == type && f.FieldType.IsValueType);

    private static FieldInfo? PairPart(Type type, string name) =>
        type.Name == "RemotePlayer" && Field(type, name) == null ? PairParts(type).FirstOrDefault(p => Field(p.FieldType, name) != null)
        // (whose a prop is has a class of its own: WhoseProp.cs)
        : type.Name == "RpItem" && Field(type, name) == null && Field(type, "Whose") is { } whose && Field(whose.FieldType, name) != null ? whose : null;

    public static object? PairValue(object pair, string name) {
        var on = PairPart(pair.GetType(), name)?.GetValue(pair) ?? pair;
        return Known(on.GetType(), name).GetValue(on);
    }

    public static void Set(object of, string field, object? value) {
        var part = HandPart(of.GetType(), field) ?? PairPart(of.GetType(), field);
        var on = part?.GetValue(of) ?? of;
        var f = Known(on.GetType(), field);
        f.SetValue(on, Fit(value, f.FieldType));
        part?.SetValue(of, on);   // (the part came out by value)
    }

    /// <summary>One of its methods, named as a field is: "characterStatus.Pick", "ToySelf|ownToys.ToySelf".</summary>
    public object? Call(string method, params object?[] args) {
        foreach(var way in method.Split('|')) {
            var dot = way.LastIndexOf('.');
            var (owner, name) = dot < 0 ? ("", way) : (way[..dot], way[(dot + 1)..]);
            if(dot >= 0 && Find(owner) == null) continue;
            var on = dot < 0 ? Plugin : Get(owner) ?? throw new InvalidOperationException($"{way}: nobody has it yet");
            var all = (dot < 0 ? Homes : [on.GetType()]).SelectMany(t => t.GetMethods(Any)).Where(m => m.Name == name && m.GetParameters().Length == args.Length).ToArray();
            if(all.Length == 0) continue;
            var one = all.Length == 1 ? all[0] : all.Single(m => m.DeclaringType == PluginType);
            if(dot < 0) on = Owner(one.DeclaringType);
            var takes = one.GetParameters();
            for(var i = 0; i < args.Length; i++)
                if(args[i] is Pointer || args[i] is Array && takes[i].ParameterType.FullName == "GrabbySlappy.HandSlots")
                    args[i] = Fit(args[i], takes[i].ParameterType);
            try { return one.Invoke(one.IsStatic ? null : on, args); }
            catch(TargetInvocationException ex) { throw new InvalidOperationException($"{name}: {ex.InnerException}", ex.InnerException); }
        }
        throw new MissingMethodException(PluginType.Name, method);
    }

    /// <summary>Your character's hash, as pairs know you.</summary>
    public static string MyIdent() => (string)(Dll.GetType("GrabbySlappy.Presence")?.GetMethod("MyIdent", Any) ?? PluginType.GetMethod("MyIdent", Any))!.Invoke(null, null)!;

    // ---- who's there

    /// <summary>A made-up player: where the game would have them there's nothing but zeros, and every call of theirs answers 0.</summary>
    public static unsafe IPlayerCharacter Someone(string name, int index, Vector3 at) {
        const int Size = 0x10000;
        var memory = (nint*)NativeMemory.AllocZeroed(Size * 2);   // (never freed: a handful, and the plugin may still look)
        for(var i = 0; i < Size / sizeof(nint); i++) memory[Size / sizeof(nint) + i] = Nothing;
        *memory = (nint)(memory + Size / sizeof(nint));
        var address = (nint)memory;
        return StandIn.Make<IPlayerCharacter>(new Dictionary<string, StandIn.Answer> {
            ["Address"] = (_, _) => address, ["ObjectIndex"] = (_, _) => (ushort)index, ["EntityId"] = (_, _) => (uint)(0x1000 + index),
            ["ObjectKind"] = (_, _) => ObjectKind.Pc, ["Position"] = (_, _) => at,
            ["Name"] = (_, _) => (Dalamud.Game.Text.SeStringHandling.SeString)name,
        });
    }
    [UnmanagedCallersOnly] private static nint Zero() => 0;
    private static unsafe nint Nothing => (nint)(delegate* unmanaged<nint>)&Zero;

    /// <summary>Who's around: the first of them you.</summary>
    public static unsafe void Around(params IGameObject[] people) {
        var list = There->Objects.IndexSorted;
        list.Clear();
        foreach(var p in people) list[p.ObjectIndex] = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)p.Address;
        Dll.GetType("GrabbySlappy.Presence")?.GetMethod("Made", Any)!.Invoke(null, null);   // (who wasn't there is looked for again)
        Answer("IObjectTable.LocalPlayer", _ => people.FirstOrDefault());
        Answer("IObjectTable.Length", _ => people.Length);
        Answer("IReadOnlyCollection`1.Count", _ => people.Length);
        Answer("IObjectTable.Item", args => people.FirstOrDefault(p => p.ObjectIndex == (int)args[0]!));
        Answer("IObjectTable.GetObjectAddress", args => people.FirstOrDefault(p => p.ObjectIndex == (int)args[0]!)?.Address ?? 0);
        Answer("IEnumerable`1.GetEnumerator", _ => ((IEnumerable<IGameObject>)people).GetEnumerator());
        Answer("IEnumerable.GetEnumerator", _ => people.GetEnumerator());
    }
}
