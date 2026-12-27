using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace GrabbySlappy;

// The code each character's known by (CodePins, Sync.cs), in a file of their own: some thousands of them, most of what the settings
// file was, written out again with every switch clicked. Here only when there's a new one, the last file kept beside it.
internal sealed partial class KnownCodes(Settings mainConfig, FilesAhead filesAhead, Dictionary<string, nint> byIdent,
    PairRoster roster, Func<nint, string> NameOf, Action Save) {
    private bool codesNew;
    private DateTime codesSavedAt = DateTime.UtcNow;
    private Task codesWriting = Task.CompletedTask;
    private volatile bool codesFailed;

    private static string KnownCodesFile => Path.Combine(Interface.GetPluginConfigDirectory(), "sync", "known_codes.json");

    /// <summary>(Loading, before anything's saved.) Those in the file and any still in the settings: together, in the file from now on.
    /// It can't be read or written: they stay in the settings, as they were, and the file's left alone.</summary>
    internal void LoadKnownCodes() {
        Settings.CodesApart = false;
        var path = KnownCodesFile;
        var pins = mainConfig.CodePins ??= new();
        var kept = ReadKnownCodes(path) ?? ReadKnownCodes(path + ".bak");
        if(kept == null && (File.Exists(path) || File.Exists(path + ".bak"))) { Log.Warning("[sync] the known codes can't be read: any new ones stay in the settings for now"); return; }
        var had = kept?.Count ?? -1;
        kept ??= new();
        var fresh = false;
        foreach(var (ident, pin) in pins) {
            if(ident.Length == 0 || pin is not { Uid.Length: > 0 }) continue;
            // (both know them - an older version ran in between: the code first seen stays theirs, as ever)
            if(kept.TryGetValue(ident, out var first) && (first.Uid != pin.Uid || first.Seen >= pin.Seen)) continue;
            kept[ident] = pin;
            fresh = true;
        }
        if(had < 0 || fresh) {
            try { WriteKnownCodes(path, JsonSerializer.Serialize(kept, SyncFileJson)); }
            catch(Exception ex) { mainConfig.CodePins = kept; Log.Warning($"[sync] the known codes stay in the settings: {ex}"); return; }
        }
        mainConfig.CodePins = kept;
        Settings.CodesApart = true;
    }

    internal static Dictionary<string, CodePin>? ReadKnownCodes(string path) {
        try {
            if(!File.Exists(path)) return null;
            var read = JsonSerializer.Deserialize<Dictionary<string, CodePin>>(File.ReadAllText(path), SyncFileJson);
            if(read == null) return null;
            foreach(var ident in read.Where(p => p.Key.Length == 0 || p.Value is not { Uid.Length: > 0 }).Select(p => p.Key).ToList()) read.Remove(ident);
            return read;
        } catch(Exception ex) { Log.Warning($"[sync] {Path.GetFileName(path)} can't be read: {ex}"); return null; }
    }

    // (whole on the disk before it takes the last one's place: the power going meanwhile costs nothing)
    internal static void WriteKnownCodes(string path, string text) {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using(var file = new FileStream(temp, FileMode.Create, FileAccess.Write)) {
            file.Write(System.Text.Encoding.UTF8.GetBytes(text));
            file.Flush(true);
        }
        if(File.Exists(path) && ReadKnownCodes(path) != null) File.Replace(temp, path, path + ".bak", true);
        else File.Move(temp, path, true);   // (none yet - or a damaged one, which mustn't take the good one's place beside it)
    }

    /// <summary>A new one, or one seen again: written within a minute (at once when you said so, or unloading).</summary>
    internal void SaveKnownCodes(bool now = false, bool last = false) {
        if(codesFailed) (codesFailed, codesNew) = (false, true);
        if(codesNew && (now || (DateTime.UtcNow - codesSavedAt).TotalSeconds >= 60) && (last || codesWriting.IsCompleted)) {
            codesNew = false;
            codesSavedAt = DateTime.UtcNow;
            if(!Settings.CodesApart) Save();
            else {
                // (as they are now: they go on changing meanwhile. Each is only ever put another in place of, never changed itself)
                var (path, codes) = (KnownCodesFile, new Dictionary<string, CodePin>(mainConfig.CodePins));
                codesWriting = filesAhead.Surely(() => {
                    try { WriteKnownCodes(path, JsonSerializer.Serialize(codes, SyncFileJson)); }
                    catch(Exception ex) { codesFailed = true; Log.Warning($"[sync] the known codes couldn't be written, tried again: {ex}"); }
                });
            }
        }
    }
}
