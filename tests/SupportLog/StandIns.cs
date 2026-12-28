using System;
using System.Collections.Generic;

// What GatedLog.cs asks of the plugin and of Dalamud.
namespace Dalamud.Plugin.Services {
    public interface IPluginLog {
        void Error(string text);
        void Error(Exception ex, string text);
        void Warning(string text);
        void Warning(Exception ex, string text);
        void Information(string text);
        void Debug(string text);
    }
}

namespace GrabbySlappy {
    internal static class Logging { internal static bool LoggingOn; }
}

namespace GrabbySlappy.Tests {
    /// <summary>Dalamud's log: what it was given.</summary>
    internal sealed class HisLog : Dalamud.Plugin.Services.IPluginLog {
        internal readonly List<string> Lines = new();
        public void Error(string text) => Lines.Add(text);
        public void Error(Exception ex, string text) => Lines.Add(text);
        public void Warning(string text) => Lines.Add(text);
        public void Warning(Exception ex, string text) => Lines.Add(text);
        public void Information(string text) => Lines.Add(text);
        public void Debug(string text) => Lines.Add(text);
    }
}
