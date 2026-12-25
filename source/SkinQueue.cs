using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace GrabbySlappy;

// Skins waiting to be read. Reading one is some 0.1 s of work and 35 MB of garbage: a crowd arriving had twenty read at once, on
// every core the game had. Now a few at a time, whoever you're busy with first.
public sealed partial class Plugin {
    private sealed record SkinJob(SkinCloud Cloud, List<string> Files, Dictionary<string, string> GamePaths, BaseHandFile[] BaseHands);

    private const int SkinReadsAtOnce = 4;
    private readonly List<SkinJob> skinsWaiting = new();   // (locked: this and the two below)
    private int skinsReading;
    private bool skinReadsStopped;

    /// <summary>You, your target, who you hold or are about to: read before anyone else.</summary>
    private bool SkinFirst(nint actor) => actor == (SelfActor()?.Address ?? 0) || actor == measuredTarget || press?.Target.Actor == actor ||
        hands[0]?.Actor == actor || hands[1]?.Actor == actor || actor == (Targets.Target?.Address ?? 0);

    private void QueueSkin(SkinJob job) {
        lock(skinsWaiting) {
            if(skinReadsStopped) return;
            skinsWaiting.Add(job);
            if(skinsReading >= SkinReadsAtOnce) return;
            skinsReading++;
        }
        Task.Run(ReadSkins);
    }

    /// <summary>(In the background) one after another, till none's waiting.</summary>
    private void ReadSkins() {
        while(true) {
            SkinJob job;
            lock(skinsWaiting) {
                if(skinsWaiting.Count == 0) { skinsReading--; return; }
                var next = Math.Max(skinsWaiting.FindIndex(j => j.Cloud.First), 0);
                job = skinsWaiting[next];
                skinsWaiting.RemoveAt(next);
            }
            try { LoadSkin(job.Cloud, job.Files, job.GamePaths, job.BaseHands); }
            catch(Exception ex) {
                job.Cloud.Note = $"Reading the skin failed: {ex.Message}";
                job.Cloud.Done = true;
            }
        }
    }

    /// <summary>Whoever's waiting isn't read any more (all skins forgotten; or for good: unloading).</summary>
    private void DropWaitingSkins(bool forGood = false) {
        lock(skinsWaiting) {
            skinsWaiting.Clear();
            skinReadsStopped |= forGood;
        }
    }

    // What Penumbra said a mod's file stands for. It goes through all of someone's modded files for each one it's asked, on the
    // game's thread - and they all were again when only the gloves had changed. No answer isn't kept: asked again next time.
    private readonly Dictionary<(string File, int Index, ushort Race), string> gamePathsKnown = new();

    private string GamePathKnown(string file, int objectIndex, ushort race) {
        var key = (file, objectIndex, race);
        if(gamePathsKnown.TryGetValue(key, out var known)) return known;
        var path = GamePathOf(file, objectIndex);
        if(path.Length == 0) return path;
        if(gamePathsKnown.Count >= 4096) gamePathsKnown.Clear();
        return gamePathsKnown[key] = path;
    }
}
