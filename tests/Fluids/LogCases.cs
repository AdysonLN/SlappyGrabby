using System;
using System.Collections.Generic;
using System.Linq;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>What's only told isn't a warning, and nothing's told with logging off.</summary>
internal static class LogCases {
    private static void Run() {
        Headless.Start();
        var said = new List<string>();
        foreach(var level in new[] { "Information", "Warning", "Error", "Debug" })
            Headless.Answer($"IPluginLog.{level}", args => { said.Add($"{level}: {args.OfType<string>().First()}"); return null; });
        var log = Headless.Field(Headless.PluginType, "Log")!.GetValue(null)!;
        var logging = Headless.PluginType.GetField("LoggingOn", Headless.Any)!;
        void Trace() => log.GetType().GetMethod("Trace", Headless.Any, [typeof(string), typeof(string), typeof(string)])!.Invoke(log, ["area", "text", "\"text\""]);
        logging.SetValue(null, false);
        Trace();
        Check("logging off: nothing told", said.Count == 0, string.Join(", ", said));
        logging.SetValue(null, true);
        Trace();
        logging.SetValue(null, false);
        Check("logging on: told, by what it's about, not as a warning", said is ["Information: [area] text"], string.Join(", ", said));
        Support();
    }

    /// <summary>The support log of the built plugin with its real settings (what's put into lines: tests/SupportLog).</summary>
    private static void Support() {
        const string key = "sk0f3b9a77c1", code = "K7Q2M9XW4T", server = "wss://sync.testa.example";
        var settings = Activator.CreateInstance(Headless.SettingsType)!;
        void Set(string name, object value) => Headless.SettingsType.GetField(name)!.SetValue(settings, value);
        Set("SyncKey", key);
        Set("DevKey", key);
        Set("SyncServer", server);
        Set("SignFile", @"C:\Users\testa\sign.png");
        Set("MaxDistance", 9.25f);
        var pair = Activator.CreateInstance(Headless.Dll.GetType("GrabbySlappy.SyncPair", true)!)!;
        pair.GetType().GetField("Uid")!.SetValue(pair, code);
        ((System.Collections.IList)Headless.SettingsType.GetField("SyncPairs")!.GetValue(settings)!).Add(pair);
        Headless.Answer("IDalamudPluginInterface.get_InstalledPlugins", _ => Array.Empty<Dalamud.Plugin.IExposedPlugin>());
        var it = Headless.Start(settings);
        var header = (string)Headless.PluginType.GetMethod("SupportHeader", Headless.Any)!.Invoke(it.Plugin, ["summary"])!;
        Headless.PluginType.GetMethod("OnCommand", Headless.Any)!.Invoke(it.Plugin, [$"devkey {key}"]);
        Headless.PluginType.GetMethod("StopSupportLog", Headless.Any)!.Invoke(null, null);
        var files = System.IO.Directory.GetFiles(System.IO.Path.Combine(it.Folder, "support_log"));
        var all = header + string.Join("\n", files.Select(System.IO.File.ReadAllText));
        Check("the support log of the built plugin: a file, with the command in it", files.Length == 1 && all.Contains("[command] /slappy devkey"), all);
        Check("... what its export says first: the setting that differs, how many pairs", header.Contains("MaxDistance = 9.25 (default ") && header.Contains("Pairs: 1"), header.ReplaceLineEndings(" | "));
        Check("... no key, code, server or path", !new[] { key, code, "testa" }.Any(s => all.Contains(s, StringComparison.OrdinalIgnoreCase)), all);
    }
}
