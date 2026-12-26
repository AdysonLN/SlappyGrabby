using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>The props' pack: unpacked and read, or why it couldn't be; what each kind is made of; the files a prop's look is drawn with.</summary>
/// <param name="baked">(Off the game's thread) the files of a plain model's look (RpBaking.cs). Null: it has none.</param>
/// <param name="leash">The leash's own files: what a look has none of is from there.</param>
/// <param name="resource">One of the leash's files in the plugin, written out: where it is.</param>
internal sealed class PropPack(Func<string, Dictionary<string, string>?> baked, Func<Dictionary<string, string>> leash, Func<string, string> resource) {
    private volatile Dictionary<string, PropRig>? rpRigs;
    private Task<long>? rpLoading;                         // (when it was done with, ready or not)
    private const long RpAgainAfter = 30_000;              // (ms: couldn't be made ready - tried again)
    private volatile string rpProblem = string.Empty;
    private string rpFolder = string.Empty, rpLooks = string.Empty;
    private int rpLookVersion;

    /// <summary>What each kind is made of. Null: not ready.</summary>
    internal Dictionary<string, PropRig>? Rigs => rpRigs;
    /// <summary>Why it couldn't be made ready. Empty: nothing's wrong.</summary>
    internal string Problem => rpProblem;
    /// <summary>Where it's unpacked, and this session's own files. (There once it's ready.)</summary>
    internal string Folder => rpFolder;
    internal string Looks => rpLooks;

    /// <summary>The models unpacked (once a version) and read, off the game's thread. True: ready.</summary>
    internal bool RpReady() {
        if(rpRigs != null) return true;
        if(rpLoading is { } last && (!last.IsCompletedSuccessfully || Environment.TickCount64 - last.Result < RpAgainAfter)) return false;   // (it throws nothing: not done yet, or unloading)
        rpProblem = string.Empty;
        var root = Path.Combine(Interface.GetPluginConfigDirectory(), "rpprops");
        rpLoading = Background.Run("props unpacked", stopping => {
            try {
                using var packed = RpPack() ?? throw new FileNotFoundException("the props are missing from the plugin");
                var folder = PackFolder.Ready(packed, root, TimeSpan.FromSeconds(5), stopping);
                // (each session's materials in a folder of their own; the ones from before let go of)
                var looks = Path.Combine(root, "looks");
                if(Directory.Exists(looks)) foreach(var old in Directory.GetDirectories(looks))
                    try { if(Directory.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) Directory.Delete(old, true); } catch(Exception) { }
                rpLooks = Path.Combine(looks, $"{Environment.ProcessId}_{DateTime.UtcNow.Ticks:x}");
                rpFolder = folder;
                smokePictures = File.ReadAllBytes(Path.Combine(folder, "smoke", "atlas.r8"));
                rpRigs = PropRig.Load(Path.Combine(folder, "catalog.json"));
            } catch(Exception ex) {
                rpProblem = ex.Message;
                Log.Warning(ex, $"[props] couldn't be made ready - tried again in {RpAgainAfter / 1000} s");
            }
            return Environment.TickCount64;
        });
        return false;
    }

    /// <summary>The props' pack: beside the plugin. (Inside it, it was in memory all the time, twice while loading - or if it's still in there, that.)</summary>
    internal static Stream? RpPack() {
        var file = Path.Combine(Interface.AssemblyLocation.DirectoryName ?? string.Empty, "GrabbySlappy.RpProps.zip");
        return File.Exists(file) ? File.OpenRead(file) : typeof(Plugin).Assembly.GetManifestResourceStream("GrabbySlappy.RpProps.zip");
    }

    /// <summary>(Off the game's thread, one after another: FilesAhead) the files a prop's stand-in's drawn with - null: not one of these.</summary>
    internal Dictionary<string, string>? RpPaths(string key) {
        if(RpIsBake(key)) return baked(key);
        var type = TypePart(key);
        if(rpRigs is not { } rigs || !RpType(type)) return null;
        var paths = new Dictionary<string, string>(leash());
        Vector3? tint = HandlePart(key) is { } c ? new Vector3(MathF.Pow(c.X, 2.2f), MathF.Pow(c.Y, 2.2f), MathF.Pow(c.Z, 2.2f)) : null;
        foreach(var (game, file) in PropFiles.Stage(rpFolder, rpLooks, key, ++rpLookVersion, rigs, tint)) paths[game] = file;
        // (a drink's points are a bone each: on the fluids' skeleton, the leash's with many more)
        if(rigs[type].Kind == "drink" || rigs[type].Many != 0 || SkinPart(key).EndsWith(PropFiles.InBits, StringComparison.Ordinal)) paths[LeashSkeletonPath] = resource(CumSkeleton);
        return paths;
    }

    /// <summary>A drink: on the fluids' skeleton.</summary>
    internal bool RpBigType(string type) => rpRigs is { } rigs && rigs.TryGetValue(type, out var rig) && (rig.Kind == "drink" || rig.Many != 0);

    internal bool RpType(string type) => rpRigs is { } rigs && type.StartsWith("rp_", StringComparison.Ordinal) && rigs.TryGetValue(type, out var rig) && rig.Kind != "fluid";
}
