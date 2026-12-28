using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GrabbySlappy {
    /// <summary>(Stands in for the plugin's: SettingsStore.cs only writes what it's given.)</summary>
    internal sealed class Settings {
        public int Slaps;
        [JsonExtensionData] internal Dictionary<string, JToken>? Unknown = null;
    }
}

namespace GrabbySlappy.Tests {
    // The settings are written a moment after they change, whole, and nothing of them is lost: closed in the middle, a file held by something
    // else, unloading, logging out, another character, a field only another version knows. First source/SettingsStore.cs by itself, then the
    // built GrabbySlappy.dll outside the game.
    //   dotnet run            today's Debug build
    //   dotnet run -- <dll>   another one
    internal static class Program {
        private static int failed;
        private static readonly string Folder = Path.Combine(Path.GetTempPath(), $"slappy-settings-{Environment.ProcessId}");

        private static void Check(string what, bool right, object? saw = null) {
            Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right || saw == null ? "" : $": {saw}")}");
            if(!right) failed++;
        }

        private static int Main(string[] args) {
            Directory.CreateDirectory(Folder);
            try {
                Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
                Alone();
                Unloading();
                Built();
                SignPlaces();
                Older();
                TurnedOff();
            } finally { try { Directory.Delete(Folder, true); } catch(IOException) { } }
            Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
            return failed;
        }

        // ---- by itself

        private sealed class One {
            public readonly string Path = System.IO.Path.Combine(Folder, Guid.NewGuid().ToString("N"), "settings.json");
            public readonly List<string> Said = new();
            public (string Path, string Text)? Sync;
            public Exception? Wrong;
            public SettingsStore Store;
            public One(string? file = null) {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                if(file != null) File.WriteAllText(Path, file);
                Store = Again();
            }
            public SettingsStore Again() => Store = new SettingsStore(Path, () => Wrong != null ? throw Wrong : Store!.Mine, () => Sync, Said.Add);
            /// <summary>A look at that time, and what it began done.</summary>
            public void Tick(double now) { Store.Tick(now); ((Task)Headless.Field(typeof(SettingsStore), "writing")!.GetValue(Store)!).Wait(10000); }
            public void Slap(int slaps) { Store.Mine.Slaps = slaps; Store.Changed(); }
            /// <summary>How many the file has (-1: there's none).</summary>
            public int Kept => File.Exists(Path) ? JObject.Parse(File.ReadAllText(Path)).Value<int>("Slaps") : -1;
        }

        /// <summary>All else in the background is stopped first (source/Unload.cs), a while before the store: what it begins to write meanwhile still is.</summary>
        private static void Unloading() {
            var one = new One();
            one.Slap(1);
            one.Store.Tick(1);
            Background.Close();
            one.Store.Tick(2.1);
            one.Store.Stop();
            Check("begun as it's unloading: written", one.Kept == 1 && one.Said.Count == 0, one.Kept);
        }

        private static void Alone() {
            var one = new One();
            one.Tick(100);
            Check("nothing changed: nothing written", one.Kept == -1);
            one.Slap(1);
            Check("changed: not written by whoever changed it", one.Kept == -1);
            one.Tick(101);
            one.Tick(101.9);
            Check("...nor within the second after", one.Kept == -1);
            one.Tick(102.1);
            Check("...then it is", one.Kept == 1, one.Kept);
            File.Delete(one.Path);
            one.Tick(103);
            one.Tick(150);
            Check("...once", one.Kept == -1);

            for(var t = 200.0; t < 209.9; t += 0.5) { one.Slap((int)t); one.Tick(t); }
            Check("changing all the time: waited for", one.Kept == -1, one.Kept);
            for(var t = 210.0; t < 211; t += 0.5) { one.Slap((int)t); one.Tick(t); }
            Check("...ten seconds, no longer", one.Kept == 210, one.Kept);
            one.Tick(220);
            Check("...and the last of it after", one.Kept == 210 && one.Said.Count == 0, one.Kept);

            one.Slap(5);
            one.Store.Flush();
            Check("asked for at once: there at once", one.Kept == 5, one.Kept);
            File.Delete(one.Path);
            one.Store.Flush();
            one.Tick(300);
            one.Tick(310);
            Check("...and nothing more to write", one.Kept == -1);
            one.Slap(6);
            one.Store.Stop();
            Check("unloading: what's left is written", one.Kept == 6, one.Kept);
            one.Slap(7);
            Check("...and what's still changed after it, at once", one.Kept == 7, one.Kept);

            // (closed in the middle of writing: the one before is whole, and the half of one is no trouble)
            var cut = new One("{\"Slaps\": 3}");
            File.WriteAllText(cut.Path + ".new", "{\"Sla");
            Check("half of one written beside it: the last is read", cut.Again().Mine.Slaps == 3);
            cut.Slap(4);
            cut.Store.Flush();
            Check("...and the next written over it", cut.Kept == 4 && !File.Exists(cut.Path + ".new"));
            File.WriteAllText(cut.Path, "{\"Sla");
            var thrown = false;
            try { cut.Again(); } catch(JsonException) { thrown = true; }
            Check("the file itself damaged: said, not begun anew over it", thrown && File.ReadAllText(cut.Path) == "{\"Sla");

            // (something else has the file)
            var held = new One("{\"Slaps\": 1}");
            using(File.Open(held.Path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                held.Slap(2);
                foreach(var t in new[] { 1.0, 2.1, 2.2, 3, 7, 7.3, 7.4, 8 }) held.Tick(t);
                Check("can't be written: said once, though tried again", held.Said.Count == 1, string.Join(" | ", held.Said));
            }
            Check("...the last one is still whole", held.Kept == 1, held.Kept);
            held.Tick(20);
            held.Tick(26);
            Check("...and written once it can be", held.Kept == 2, held.Kept);
            held.Wrong = new InvalidOperationException("invented");
            held.Slap(3);
            held.Tick(30);
            held.Tick(31.1);
            Check("no text made of them: the file left alone, said", held.Kept == 2 && held.Said.Count == 2, string.Join(" | ", held.Said));
            held.Wrong = null;
            held.Tick(33);
            Check("...not at every look", held.Kept == 2);
            held.Tick(36.5);
            Check("...tried again after a while", held.Kept == 3, held.Kept);

            // (the sync file beside them)
            var sync = new One();
            var (a, b) = (Path.Combine(Folder, "sync", "1.json"), Path.Combine(Folder, "sync", "2.json"));
            sync.Sync = (a, "first");
            sync.Slap(1);
            sync.Store.Flush();
            Check("the sync file with them", File.ReadAllText(a) == "first");
            File.WriteAllText(a, "another's");
            sync.Slap(2);
            sync.Store.Flush();
            Check("...not when it's as it was", File.ReadAllText(a) == "another's");
            sync.Sync = (b, "first");
            sync.Slap(3);
            sync.Store.Flush();
            Check("...another character's: theirs", File.ReadAllText(b) == "first");
            sync.Sync = (a, "first");
            sync.Store.SyncFileRead();
            sync.Store.Flush();
            Check("...one that's been read again: written", File.ReadAllText(a) == "first");
            using(File.Open(a, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                sync.Sync = (a, "second");
                sync.Slap(4);
                sync.Tick(1);
                sync.Tick(2.1);
                Check("...held by something else: the settings are written all the same", sync.Kept == 4 && File.ReadAllText(a) == "first");
                sync.Tick(2.2);
            }
            sync.Tick(8);
            Check("...and it once it can be", File.ReadAllText(a) == "second" && sync.Said.Count == 1);
        }

        // ---- the built plugin

        private static object Store(Headless h) => h.Get("store")!;
        private static void Flush(Headless h) => Store(h).GetType().GetMethod("Flush", Headless.Any)!.Invoke(Store(h), null);
        private static JObject Kept(Headless h) => JObject.Parse(File.ReadAllText(h.SettingsFile));
        private static object? Of(object settings, string name) => Headless.Field(settings.GetType(), name)!.GetValue(settings);

        private static void Built() {
            // (as Dalamud writes them: its own code asked, with something in every list and dictionary)
            var text = Headless.Dll.GetType("GrabbySlappy.SettingsStore", true)!.GetMethod("TextOf", Headless.Any)!;
            var theirs = typeof(Dalamud.Plugin.IDalamudPluginInterface).Assembly.GetType("Dalamud.Configuration.PluginConfigurations", true)!;
            var serialize = theirs.GetMethod("SerializeConfig", Headless.Any)!;
            var filled = Activator.CreateInstance(Headless.SettingsType)!;
            var put = Fill(filled);
            foreach(var (what, settings) in new[] { ("new ones", Activator.CreateInstance(Headless.SettingsType)!), ($"{put} lists and dictionaries with something in them", filled) }) {
                var (ours, dalamuds) = ((string)text.Invoke(null, [settings])!, (string)serialize.Invoke(null, [settings])!);
                Check($"byte for byte as Dalamud writes them: {what}", ours == dalamuds && ours.Length > 10000, $"{ours.Length} and {dalamuds.Length} characters");
            }

            // (what only another version knows)
            var file = JObject.Parse(Headless.TextOf(Activator.CreateInstance(Headless.SettingsType)!));
            var unknown = new JObject {
                ["FromLater"] = 1.5, ["FromLaterText"] = "invented", ["FromLaterNone"] = null, ["FromLaterList"] = new JArray(1, 2),
                ["FromLaterThing"] = new JObject { ["$type"] = "GrabbySlappy.NotYet, GrabbySlappy", ["Inside"] = true },
            };
            foreach(var (name, value) in unknown) file[name] = value;
            bool Has(JObject kept) => unknown.Properties().All(p => JToken.DeepEquals(kept[p.Name], p.Value));
            var h = Headless.Start(file.ToString());
            h["StatSlapsGiven"] = 77;
            h.Call("Save");
            Flush(h);
            Check("what only another version knows stays in the file", Has(Kept(h)) && Kept(h).Value<int>("StatSlapsGiven") == 77);
            Check("...nothing else is taken for it", ((IDictionary)Of(h.Settings, "Unknown")!).Count == unknown.Count, string.Join(", ", ((IDictionary)Of(h.Settings, "Unknown")!).Keys.Cast<string>()));

            // (in GPose: yours as they were before it, all the rest as it is)
            h["DpsSpeed"] = 1f;
            h["actorSettings.gposeMineBefore"] = h.Call("actorSettings.GposeMineSnapshot");
            h["DpsSpeed"] = 3f;
            h["StatSlapsGiven"] = 78;
            h.Call("Save");
            Flush(h);
            Check("saved in GPose: yours from before it", Kept(h).Value<float>("DpsSpeed") == 1f && Kept(h).Value<int>("StatSlapsGiven") == 78 && Has(Kept(h)));
            Check("...what's set there goes on", (float)Of(h.Settings, "DpsSpeed")! == 3f);

            // (Dalamud's own reading of what's written, as older versions do)
            var folder = Path.GetDirectoryName(h.SettingsFile)!;
            var read = theirs.GetMethod("LoadForType")!.MakeGenericMethod(Headless.SettingsType).Invoke(Activator.CreateInstance(theirs, folder), [Path.GetFileNameWithoutExtension(h.SettingsFile)])!;
            Check("read by Dalamud, as an older version has it do", (int)Of(read, "StatSlapsGiven")! == 78);

            // (logging out)
            h = Headless.Start();
            h["StatSlapsGiven"] = 5;
            h.Call("Save");
            Check("saved: not written by whoever saves", !File.Exists(h.SettingsFile) || Kept(h).Value<int>("StatSlapsGiven") != 5);
            h.Call("endings.OnLogout", 0, 0);
            Check("logged out: written", File.Exists(h.SettingsFile) && Kept(h).Value<int>("StatSlapsGiven") == 5);

            // (another character: what the last one's pairs had changed is in its own file, which is what counts when it's back)
            h = Headless.Start();
            var (first, second) = (Path.Combine(h.Folder, "sync", "1.json"), Path.Combine(h.Folder, "sync", "2.json"));
            (h["SyncOwner"], h["syncFileFor"], h["SyncKey"]) = (1ul, 1ul, "INVENTEDKEY");
            ((IList)Of(h.Settings, "SyncPairs")!).Add(Headless.New("SyncPair", ("Uid", "TESTAPAL22")));
            h.Call("Save");
            h.Call("SwitchSyncCharacter", 2ul);
            Check("another character: the last one's pairs are in its file", File.Exists(first) && File.ReadAllText(first) is var pairs && pairs.Contains("TESTAPAL22") && pairs.Contains("INVENTEDKEY"));
            Flush(h);
            Check("...and nothing of it under the new one's", !File.Exists(second) && !Kept(h)["SyncPairs"]!.ToString().Contains("TESTAPAL22") && Kept(h)["CharacterSyncs"]!.ToString().Contains("TESTAPAL22"));
        }

        private static void SignPlaces() {
            var h = Headless.Start();
            h.Call("SetMySignPlace", 3, Headless.New("SignPlace", ("Dist", .125f)));
            h.Call("Save");
            Flush(h);
            var saved = Kept(h)["SignPlaces"]!;
            Check("the peace sign's placement is saved", saved["peace"]?.Value<float>("Dist") == .125f);

            h = Headless.Start(File.ReadAllText(h.SettingsFile));
            Headless.Set(h.Call("MySignPlace", 3)!, "Dist", .5f);
            Headless.Set(h.Call("MySignPlace", 8)!, "Bulge", .5f);
            Check("an unsaved edit leaves the saved placement alone", (float)Of(h.Call("MySignPlace", 3)!, "Dist")! == .125f);
            Check("an unsaved edit leaves the flex default alone", (float)Of(h.Call("MySignPlace", 8)!, "Bulge")! == .2f);
            h.Call("Save");
            Flush(h);
            Check("reading signs adds nothing to the file", JToken.DeepEquals(saved, Kept(h)["SignPlaces"]));
        }

        // ---- settings from before

        private static void Older() {
            var older = Activator.CreateInstance(Headless.SettingsType)!;
            Headless.SettingsType.GetProperty("Version")!.SetValue(older, 40);
            var was = Headless.TextOf(older);
            var h = Headless.Start(was);
            var copy = Path.Combine(h.Folder, "settings_before_40.json");
            Check("from an older version: saved as it starts", Kept(h).Value<int>("Version") == 51 && Kept(h).Value<bool>("DpsDefaults4"));
            Check("...as they were, kept beside", File.Exists(copy) && File.ReadAllText(copy) == was);
            var now = File.ReadAllText(h.SettingsFile);
            h = Headless.Start(now);
            Check("started again: nothing done, no copy, the file as it was", File.ReadAllText(h.SettingsFile) == now && Directory.GetFiles(h.Folder, "settings_before_*").Length == 0);
            h = Headless.Start();
            Check("the first start ever: no copy of nothing", Kept(h).Value<int>("Version") == 51 && Directory.GetFiles(h.Folder, "settings_before_*").Length == 0);

            // (those by a name: made up, there are none yet)
            var byName = Headless.Dll.GetType("GrabbySlappy.Migrations", true)!.GetMethod("ByName", Headless.Any)!;
            var one = byName.GetParameters()[1].ParameterType.GetElementType()!;
            var steps = Array.CreateInstance(one, 2);
            foreach(var (i, name) in new[] { (0, "first"), (1, "second") }) steps.SetValue(Activator.CreateInstance(one, name, Delegate.CreateDelegate(one.GetGenericArguments()[1], typeof(Program).GetMethod(name == "first" ? "First" : "Second", Headless.Any)!)), i);
            done.Clear();
            var settings = Activator.CreateInstance(Headless.SettingsType)!;
            Headless.Set(settings, "Migrated", new List<string> { "a newer one's", "first" });
            byName.Invoke(null, [settings, steps]);
            byName.Invoke(null, [settings, steps]);
            Check("by name: what's not done yet, once", done.SequenceEqual(["second"]) && ((List<string>)Of(settings, "Migrated")!).SequenceEqual(["a newer one's", "first", "second"]), string.Join(", ", done));
        }
        private static readonly List<string> done = new();
        private static void First(object settings) => done.Add("first");
        private static void Second(object settings) => done.Add("second");

        // ---- turned off in GPose

        private static void TurnedOff() {
            var h = Headless.Start();
            h["DpsSpeed"] = 1f;
            (h["actorSettings.gposeMineBefore"], h["actorSettings.gposeProfilesWas"]) = (h.Call("actorSettings.GposeMineSnapshot"), true);
            (h["DpsSpeed"], h["Enabled"]) = (3f, false);
            void Off() { var lists = h.Get("frames.frameLists")!; var off = lists.GetType().GetProperty("UiOff", Headless.Any)!.GetValue(lists)!; off.GetType().GetMethod("Run", Headless.Any)!.Invoke(off, null); }
            Headless.Answer("IClientState.IsGPosing", _ => true);
            Off();
            Check("turned off in GPose: what's set there stays while it lasts", (float)Of(h.Settings, "DpsSpeed")! == 3f);
            Headless.Answer("IClientState.IsGPosing", _ => false);
            Off();
            Check("...yours back as it ends, still off", (float)Of(h.Settings, "DpsSpeed")! == 1f && h.Get("actorSettings.gposeMineBefore") == null);
            h["DpsSpeed"] = 2f;
            h.Call("Save");
            Flush(h);
            Off();
            Check("...and what you set after it is kept", Kept(h).Value<float>("DpsSpeed") == 2f && (float)Of(h.Settings, "DpsSpeed")! == 2f);
        }

        /// <summary>One of its kind into every empty list and dictionary of the settings.</summary>
        private static int Fill(object settings) {
            var put = 0;
            foreach(var f in settings.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public)) {
                var type = f.FieldType;
                if(type.IsArray) { if(Made(type.GetElementType()!) is { } item) { var array = Array.CreateInstance(type.GetElementType()!, 1); array.SetValue(item, 0); f.SetValue(settings, array); put++; } continue; }
                if(!type.IsGenericType || !typeof(IEnumerable).IsAssignableFrom(type)) continue;
                var into = f.GetValue(settings) ?? Activator.CreateInstance(type)!;
                var of = type.GetGenericArguments().Select(Made).ToArray();
                if(of.Any(o => o == null)) continue;
                if(into is IDictionary all) all[of[0]!] = of[1]; else if(into is IList list) list.Add(of[0]); else continue;
                f.SetValue(settings, into);
                put++;
            }
            return put;
            static object? Made(Type type) => type == typeof(string) ? "invented" : type.IsArray ? Array.CreateInstance(type.GetElementType()!, 2) : type.IsAbstract ? null
                : type.IsValueType || type.GetConstructor(Type.EmptyTypes) != null ? Activator.CreateInstance(type) : RuntimeHelpers.GetUninitializedObject(type);
        }
    }
}
