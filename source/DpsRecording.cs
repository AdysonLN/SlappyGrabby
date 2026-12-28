using System;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

/// <summary>What the bend does, frame by frame, for a few seconds (/slappy dps log): off unless asked for.</summary>
internal sealed class DpsRecording(Scene scene) {
    private System.Text.StringBuilder? log;
    private long until;
    private nint who;   // (0: everyone)

    /// <summary>To write into, of the two of them. Null: they're not recorded.</summary>
    internal System.Text.StringBuilder? Of(nint from, nint on) => log is { Length: < 2_000_000 } && (who == 0 || from == who || on == who) ? log : null;

    /// <summary>...of whoever has a shaft: theirs is in the one that's recorded, or they are that one.</summary>
    internal System.Text.StringBuilder? Of(nint from) {
        if(log is not { Length: < 2_000_000 }) return null;
        if(who == 0) return log;
        foreach(var d in scene.Dps) if(d.From == from && d.Has(who)) return log;
        return null;
    }

    /// <summary>(/slappy dps log [seconds]) Begun - with your target
    /// (or everyone it's going on with, without one): into a file and onto the clipboard.</summary>
    internal void Start(float seconds) {
        if(log != null) { Say("[Slappy & Grabby] DPS: already recording."); return; }
        if(scene.Dps.Count == 0) { Say("[Slappy & Grabby] DPS: nothing's going on to record - start it first."); return; }
        seconds = float.IsFinite(seconds) ? Math.Clamp(seconds, 0.5f, 10f) : 3f;
        who = Targets.Target?.Address ?? 0;
        if(who != 0 && !scene.Dps.Has(who)) who = 0;
        log = new System.Text.StringBuilder();
        log.Append("dps log ").Append(typeof(Plugin).Assembly.GetName().Version).Append(" - R: the bend (render), then each joint as it was / as left; U: the same joints as drawn (after everything else)\n");
        until = Environment.TickCount64 + (long)(seconds * 1000);
        Say($"[Slappy & Grabby] DPS: recording for {seconds:0.#} s{(who != 0 ? " (your target's)" : string.Empty)}...");
    }

    internal void Tick() {
        if(log == null || Environment.TickCount64 < until) return;
        var text = log.ToString();
        log = null;
        try {
            var path = System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), "dps_log.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, text);
            ImGui.SetClipboardText(text.Length > 400_000 ? text[..400_000] : text);
            Say($"[Slappy & Grabby] DPS: recorded ({text.Length / 1024} KB) - on the clipboard, and in {path}");
        } catch(Exception ex) { Say($"[Slappy & Grabby] DPS: the recording couldn't be saved - {ex.Message}"); }
    }
}
