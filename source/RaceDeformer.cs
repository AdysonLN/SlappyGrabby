using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace GrabbySlappy;

// APE shapes the drawn skin. Only pairs and saved spots need the steps from the game's own human.pbd.
internal sealed class SkinRaces {
    /// <summary>A 3x4 transform, rows: x' = XRow . (v, 1).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct Affine {
        public readonly Vector4 X, Y, Z;
        public Affine(Vector4 x, Vector4 y, Vector4 z) { X = x; Y = y; Z = z; }
        public static readonly Affine Identity = new(Vector4.UnitX, Vector4.UnitY, Vector4.UnitZ);
        public Vector3 Apply(Vector3 v) {
            var p = new Vector4(v, 1);
            return new Vector3(Vector4.Dot(X, p), Vector4.Dot(Y, p), Vector4.Dot(Z, p));
        }
        /// <summary>a * b: b first, then a.</summary>
        public static Affine operator *(Affine a, Affine b) {
            Vector4 Row(Vector4 r) => new(
                r.X * b.X.X + r.Y * b.Y.X + r.Z * b.Z.X,
                r.X * b.X.Y + r.Y * b.Y.Y + r.Z * b.Z.Y,
                r.X * b.X.Z + r.Y * b.Y.Z + r.Z * b.Z.Z,
                r.X * b.X.W + r.Y * b.Y.W + r.Z * b.Z.W + r.W);
            return new Affine(Row(a.X), Row(a.Y), Row(a.Z));
        }
    }

    private readonly Dictionary<ushort, (ushort[] Line, Dictionary<string, Affine> Step)> races = new();

    public SkinRaces(byte[] data) {
        var count = BitConverter.ToInt32(data);
        if(count is < 1 or > 4096 || 4 + count * 20 > data.Length) throw new InvalidDataException("Missing race tables.");
        for(var i = 0; i < count; i++) {
            var race = BitConverter.ToUInt16(data, 4 + i * 12);
            var start = BitConverter.ToInt32(data, 8 + i * 12);
            var step = new Dictionary<string, Affine>();
            if(start != 0) {
                var block = data.AsSpan(start);
                var bones = BitConverter.ToInt32(block);
                var names = MemoryMarshal.Cast<byte, ushort>(block.Slice(4, checked(bones * 2)));
                // Three rows per bone, with the name offsets padded to an even count.
                var transforms = MemoryMarshal.Cast<byte, Affine>(block[(4 + (bones + (bones & 1)) * 2)..]);
                for(var b = 0; b < bones; b++) {
                    var name = block[names[b]..];
                    var end = name.IndexOf((byte)0);
                    step[Encoding.ASCII.GetString(end < 0 ? name : name[..end])] = transforms[b];
                }
            }
            races.TryAdd(race, (ModPaths.Lineage(race, data), step));
        }
    }

    internal ushort[] Lineage(ushort race) => races.TryGetValue(race, out var from) ? from.Line : [race];

    // Older versions applied the wearer's step first, including bones listed only by an ancestor.
    internal Dictionary<string, Affine>? WireShape(ushort wearer, ushort model) {
        if(wearer == model || wearer == 0 || model == 0 || !races.TryGetValue(wearer, out var from) || !races.ContainsKey(model)) return null;
        var result = new Dictionary<string, Affine>(from.Step);
        foreach(var parent in from.Line.AsSpan(1)) {
            if(parent == model) break;
            foreach(var (bone, step) in races[parent].Step)
                result[bone] = result.TryGetValue(bone, out var mine) ? step * mine : step;
        }
        return result;
    }

    /// <summary>The race a model is made for, from its file name (c0201... = Midlander woman); 0 if it doesn't say.</summary>
    public static ushort RaceOf(string file) {
        // a game-style name (c0201e0279_dwn.mdl: race, type letter, id), or a race folder (chara/human/c0201/...) -
        // not just any "c" and four digits (a hashed file name could have that by chance)
        var name = RaceInName.Match(Path.GetFileName(file));
        if(name.Success && ushort.TryParse(name.Groups[1].Value, out var race)) return race;
        var folder = RaceFolder.Match(file.Replace('\\', '/'));
        return folder.Success && ushort.TryParse(folder.Groups[1].Value, out race) ? race : (ushort)0;
    }

    private static readonly Regex RaceInName = new(@"^c(\d{4})[a-z]\d{4}", RegexOptions.IgnoreCase);
    private static readonly Regex RaceFolder = new(@"/c(\d{4})/", RegexOptions.IgnoreCase);

    /// <summary>The race code of a character's skeleton (0101 Midlander man ... 1801 Viera woman).</summary>
    public static ushort RaceCode(byte race, byte sex, byte tribe) {
        var male = race switch {
            1 => tribe == 2 ? 3 : 1,   // Hyur: Midlander / Highlander
            2 => 5, 3 => 11, 4 => 7, 5 => 9, 6 => 13, 7 => 15, 8 => 17,
            _ => 0,
        };
        if(male == 0) return 0;
        return (ushort)((male + (sex == 1 ? 1 : 0)) * 100 + 1);
    }
}
