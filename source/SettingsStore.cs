using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace GrabbySlappy;

/// <summary>Your settings, and when they're written: a second after the last change (ten after the first, if they go on changing), made into text on
/// the game's thread, written off it. At once when unloading, logging out, and where it's asked for. Beside them, with every save, this character's own
/// sync file. Read and written here, not by Dalamud's SavePluginConfig: that writes on the thread that asks, and it doesn't see our attributes (it has a
/// Newtonsoft of its own beside ours), so what Settings.Unknown keeps would be lost. The copy it keeps in its own store besides is never read for a
/// plugin whose settings are a class. The text is the same as its. No game in here (tests/SettingsStore).</summary>
internal sealed class SettingsStore {
    internal const double After = 1, AtMost = 10, AgainAfter = 5;   // (seconds)
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(5);   // (waited for one being written)

    /// <summary>Yours, always.</summary>
    internal readonly Settings Mine;
    private readonly string path;
    private readonly Func<Settings> toSave;
    private readonly Func<(string Path, string Text)?> syncFile;
    private readonly Action<string> say;
    private string? asRead;   // (the file as it was read: for Warm)

    private readonly FilesAhead writer = new("settings");   // (of its own: it doesn't wait behind a leash's texture)
    private Task writing = Task.CompletedTask;
    private volatile string? trouble;   // (why the last one wasn't written)
    private bool troubleSaid, stopped;
    private volatile bool touched;      // (changed since the last look: from any thread)
    private int changes;
    internal int Changes => Volatile.Read(ref changes);
    private bool waiting;
    private double first, last, notBefore = double.NegativeInfinity;
    private volatile string? syncWritten;   // (the sync file as last written: where, and what)

    /// <param name="toSave">What's to be saved of them now: in GPose not all of it is.</param>
    /// <param name="syncFile">This character's sync file as it should be now (null: none to write).</param>
    internal SettingsStore(string path, Func<Settings> toSave, Func<(string Path, string Text)?> syncFile, Action<string> say) {
        (this.path, this.toSave, this.syncFile, this.say) = (path, toSave, syncFile, say);
        // (one that can't be read is thrown, and the plugin doesn't load: gone on with new ones, they'd be written over it)
        Mine = Of(asRead = File.Exists(path) ? File.ReadAllText(path) : null);
    }

    private static Settings Of(string? text) => (text == null ? null : JsonConvert.DeserializeObject<Settings>(text)) ?? new Settings();

    /// <summary>(As we load, beside the frames) all that's compiled when settings are first made into text, a getter for each of them: 50 ms in the first
    /// save. On a copy, from the same file: yours may change meanwhile, and new ones haven't everything yours have in them.</summary>
    internal void Warm() => TextOf(Of(Interlocked.Exchange(ref asRead, null)));

    /// <summary>As Dalamud writes them, to the byte.</summary>
    internal static string TextOf(Settings settings) => JsonConvert.SerializeObject(settings, Formatting.Indented,
        new JsonSerializerSettings { TypeNameAssemblyFormatHandling = TypeNameAssemblyFormatHandling.Simple, TypeNameHandling = TypeNameHandling.Objects });

    internal void Changed() {
        Interlocked.Increment(ref changes);
        touched = true;
        if(stopped) Flush();   // (unloading: nobody looks any more)
    }

    /// <summary>Another character's sync file has been read: what was written last says nothing about it.</summary>
    internal void SyncFileRead() { syncWritten = null; Changed(); }

    /// <summary>(The game's thread, every frame.)</summary>
    internal void Tick(double now) {
        if(!writing.IsCompleted) return;
        if(trouble is { } why) { trouble = null; NotWritten(why, now); }
        if(touched) {
            touched = false;
            last = now;
            if(!waiting) (waiting, first) = (true, now);
        }
        if(!waiting || now < notBefore || (now - last < After && now - first < AtMost)) return;
        waiting = false;
        try {
            var (settings, sync) = Texts();
            writing = writer.Surely(() => WriteBoth(settings, sync));   // (surely: unloading begins before Stop, and nobody would write these again)
        } catch(Exception ex) { NotWritten(ex.Message, now); }
    }

    /// <summary>(The game's thread) what isn't written yet: now, before this returns.</summary>
    internal void Flush() {
        try {
            // (never two at one file: the older could end up on top)
            if(!writing.Wait(Longest)) { say("[settings] still being written - what's changed since isn't yet"); return; }
        } catch(AggregateException) { }
        if(!touched && !waiting && trouble == null) return;
        (touched, waiting, trouble) = (false, false, null);
        try { var (settings, sync) = Texts(); WriteBoth(settings, sync); } catch(Exception ex) { trouble = ex.Message; }
        if(stopped && trouble != null) say($"[settings] couldn't be saved: {trouble}");
    }

    /// <summary>(Unloading) all that's left written - and anything saved after this at once.</summary>
    internal void Stop() {
        stopped = true;
        Flush();
        if(!writer.Stop(Longest)) say("[settings] still being written");
    }

    /// <summary>The file as it is now, kept beside before something changes for good.</summary>
    internal void KeepCopy(string to) {
        try { if(File.Exists(path)) File.Copy(path, to, true); } catch(Exception ex) { say($"[settings] couldn't keep a copy of them: {ex.Message}"); }
    }

    private void NotWritten(string why, double now) {
        if(!waiting) (waiting, first, last) = (true, now, now);
        notBefore = now + AgainAfter;
        if(!troubleSaid) say($"[settings] couldn't be saved, tried again: {why}");
        troubleSaid = true;
    }

    private (string Settings, (string Path, string Text)? Sync) Texts() => (TextOf(toSave()), syncFile());

    /// <summary>(On either thread, never on both) one that can't be written doesn't keep the other from it.</summary>
    private void WriteBoth(string settings, (string Path, string Text)? sync) {
        string? wrong = null;
        try { Write(path, settings); } catch(Exception ex) { wrong = ex.Message; }
        if(sync is { } its && its.Path + its.Text is var all && all != syncWritten) try { Write(its.Path, its.Text); syncWritten = all; } catch(Exception ex) { wrong = $"this character's sync file: {ex.Message}"; }
        trouble = wrong;
        if(wrong == null) troubleSaid = false;
    }

    /// <summary>Whole on the disk beside it before it takes its place: closed, or the power gone, in the middle, the last one is still there.</summary>
    internal static void Write(string path, string text) {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var next = path + ".new";   // (not .tmp: Dalamud's own)
        using(var file = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None)) {
            file.Write(Encoding.UTF8.GetBytes(text));
            file.Flush(true);
        }
        File.Move(next, path, true);
    }
}
