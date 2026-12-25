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
        void Trace() => log.GetType().GetMethod("Trace")!.Invoke(log, ["area", "text"]);
        logging.SetValue(null, false);
        Trace();
        Check("logging off: nothing told", said.Count == 0, string.Join(", ", said));
        logging.SetValue(null, true);
        Trace();
        logging.SetValue(null, false);
        Check("logging on: told, by what it's about, not as a warning", said is ["Information: [area] text"], string.Join(", ", said));
    }
}
