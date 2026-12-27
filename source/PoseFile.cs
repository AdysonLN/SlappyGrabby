using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GrabbySlappy;

/// <summary>A pose recording as it's kept in a file: some characters' bones, frame by frame, each frame before the hands are posed and as drawn.
/// Made in the game by PoseRecord.cs, compared by tests/PoseCompare. No game in here, and no names of characters.</summary>
internal sealed class PoseFile {
    /// <summary>What was read of one place: position, turn (x y z w), scale. Not a number: it couldn't be read then.</summary>
    internal const int Floats = 10;
    internal const int Before = 0, Drawn = 1, Stages = 2;
    private const uint Magic = 0x45534F50;   // "POSE"
    private const int Version = 1;

    /// <summary>Key: "self", or "#" and its place in the game's list. Parts: each partial skeleton's bones, by name.</summary>
    internal sealed record Actor(string Key, string[][] Parts) {
        /// <summary>One stage of one frame: where it stands (the root, in the world), then each part's bones (against the root).</summary>
        internal int Length => Floats * (1 + Parts.Sum(p => p.Length));
    }

    internal string Label = string.Empty, Build = string.Empty;
    internal Actor[] Actors = Array.Empty<Actor>();
    internal readonly List<float[]> Frames = new();

    internal int FrameLength => Stages * Actors.Sum(a => a.Length);

    /// <summary>Where in a frame that character's stage begins.</summary>
    internal int At(int stage, int actor) {
        var at = stage * (FrameLength / Stages);
        for(var i = 0; i < actor; i++) at += Actors[i].Length;
        return at;
    }

    internal void Write(string path) {
        // (whole or not at all: one cut off in the middle isn't taken for a recording)
        var making = path + ".tmp";
        using(var w = new BinaryWriter(File.Create(making))) {
            w.Write(Magic);
            w.Write(Version);
            w.Write(Label);
            w.Write(Build);
            w.Write(Actors.Length);
            foreach(var actor in Actors) {
                w.Write(actor.Key);
                w.Write(actor.Parts.Length);
                foreach(var part in actor.Parts) {
                    w.Write(part.Length);
                    foreach(var bone in part) w.Write(bone);
                }
            }
            w.Write(Frames.Count);
            foreach(var frame in Frames) foreach(var value in frame) w.Write(value);
        }
        File.Move(making, path, true);
    }

    internal static PoseFile Read(string path) {
        using var r = new BinaryReader(File.OpenRead(path));
        try {
            if(r.ReadUInt32() != Magic) throw new InvalidDataException("not a pose recording");
            if(r.ReadInt32() is var version && version != Version) throw new InvalidDataException($"a pose recording of version {version}, not {Version}");
            var file = new PoseFile { Label = r.ReadString(), Build = r.ReadString() };
            file.Actors = new Actor[Count(64)];
            for(var a = 0; a < file.Actors.Length; a++) {
                var key = r.ReadString();
                var parts = new string[Count(256)][];
                for(var p = 0; p < parts.Length; p++) {
                    parts[p] = new string[Count(4096)];
                    for(var b = 0; b < parts[p].Length; b++) parts[p][b] = r.ReadString();
                }
                file.Actors[a] = new Actor(key, parts);
            }
            var frames = Count(100_000);
            var length = file.FrameLength;
            for(var f = 0; f < frames; f++) {
                var frame = new float[length];
                for(var i = 0; i < length; i++) frame[i] = r.ReadSingle();
                file.Frames.Add(frame);
            }
            return file;
        } catch(EndOfStreamException) { throw new InvalidDataException("cut off in the middle"); }

        int Count(int most) => r.ReadInt32() is var n && n >= 0 && n <= most ? n : throw new InvalidDataException($"a count of {n}");
    }
}
