using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace GrabbySlappy;

// /slappy skeletons (dev): every monster skeleton in the game (minions among them) counted by its bones - the ones with
// the most listed (skeleton_bones.txt in the plugin's folder, the top few in chat). For a stand-in that can carry far
// more pieces than the leash's sixteen: its skeleton borrowed, not its look.
internal static class SkeletonFinder {
    internal static void SkeletonFinderCommand() {
        Say("[Slappy & Grabby] counting every monster skeleton's bones - a moment...");
        Background.Run("skeletons counted", stopping => {
            try {
                var minions = new Dictionary<uint, string>();
                foreach(var c in Data.GetExcelSheet<Lumina.Excel.Sheets.Companion>())
                    if(c.Model.RowId != 0 && !minions.ContainsKey(c.Model.RowId)) minions[c.Model.RowId] = c.Singular.ExtractText();
                var seen = new HashSet<(int, int)>();
                var found = new List<(int Bones, int Model, int Base, uint Row, string Minion, string Sample)>();
                foreach(var row in Data.GetExcelSheet<Lumina.Excel.Sheets.ModelChara>()) {
                    if(stopping.IsCancellationRequested) return;
                    if(row.Type != 3 || !seen.Add((row.Model, row.Base))) continue;
                    var path = $"chara/monster/m{row.Model:0000}/skeleton/base/b{row.Base:0000}/skl_m{row.Model:0000}b{row.Base:0000}.sklb";
                    var data = Data.GetFile(path)?.Data;
                    if(data == null) continue;
                    var names = BoneNamesIn(data);
                    if(names.Count == 0) continue;
                    found.Add((names.Count, row.Model, row.Base, row.RowId, minions.TryGetValue(row.RowId, out var m) ? m : string.Empty, string.Join(" ", names.Take(6))));
                }
                found.Sort((a, b) => b.Bones.CompareTo(a.Bones));
                var sb = new StringBuilder();
                foreach(var f in found.Take(60))
                    sb.AppendLine($"{f.Bones,4} bones  m{f.Model:0000} b{f.Base:0000}  ModelChara {f.Row}{(f.Minion.Length > 0 ? $"  minion: {f.Minion}" : "")}  ({f.Sample} ...)");
                File.WriteAllText(Path.Combine(Interface.GetPluginConfigDirectory(), "skeleton_bones.txt"), sb.ToString());
                var minionsOnly = found.Where(f => f.Minion.Length > 0).Take(5).Select(f => $"{f.Minion} {f.Bones}");
                Say($"[Slappy & Grabby] {found.Count} skeletons counted - the most bones: {found.FirstOrDefault().Bones}. Minions with the most: {string.Join(", ", minionsOnly)}. The list: skeleton_bones.txt in the plugin's folder.");
            } catch(Exception ex) { Say($"[Slappy & Grabby] couldn't count them: {ex.Message}"); }
        });
    }

    /// <summary>The bone names in a skeleton file: the j_ / n_ names as the tagfile stores them (a length, then the name).</summary>
    internal static List<string> BoneNamesIn(byte[] data) {
        var names = new List<string>();
        var seen = new HashSet<string>();
        for(var i = 0; i + 3 < data.Length; i++) {
            if(!((data[i + 1] == (byte)'j' || data[i + 1] == (byte)'n') && data[i + 2] == (byte)'_')) continue;
            var length = data[i] / 2;
            if(data[i] % 2 != 0 || length < 3 || length > 40 || i + 1 + length > data.Length) continue;
            var ok = true;
            for(var k = 0; k < length; k++) { var c = data[i + 1 + k]; if(c < 0x21 || c > 0x7E) { ok = false; break; } }
            if(!ok) continue;
            var name = Encoding.ASCII.GetString(data, i + 1, length);
            if(seen.Add(name)) names.Add(name);
        }
        return names;
    }
}
