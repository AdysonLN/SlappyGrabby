using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.Havok.Animation.Rig;
using static GrabbySlappy.Cages;

namespace GrabbySlappy;

/// <summary>A gear piece set up as a chastity cage (the DPS window's Penis dropdown, "Setup cages"): worn, it counts as
/// a flaccid penis, and the cum and the drips come out of its hole - set off the hips, for a cage with no bones of
/// its own.</summary>
public sealed class CageSetup {
    public string Id = Guid.NewGuid().ToString("N")[..8];   // (which one: a DPS preset keeps which are on by this)
    public bool On = true;                            // (switched off: kept, but not counted as a cage)
    public string Name = string.Empty;                // (a piece taken off what's worn with no item of its own: its name here)
    public int Slot = 7;                              // the body part it's worn on (Glamourer's slot numbers: 7 legs)
    public uint Item;                                 // (the game's item)
    public ushort Model;                              // (...its model and variant - what's drawn is matched by these)
    public byte Variant;
    public Vector3 Hole = new(0f, -9f, 8f);           // the hole: cm off between the hips - toward the left, up, forward
    public float Pitch = 40f, Yaw;                    // ...the way it shoots: down from straight ahead, toward the left (degrees)
    public Vector3 Drip;                              // the drip point: cm off the hole - toward the left, up, forward
}

// Chastity cages: a gear piece picked for one (by body part, like the undress list), its hole and drip point set off
// the hips - many have no bones of their own and hang off the hip bone. Wearing one: a flaccid penis (tapped, shoots
// and drips from the hole). Yours is sent to pairs while you wear it.
internal sealed class Cages(Func<List<CageSetup>> mine, Func<nint, RemotePlayer?> remoteFor, Func<nint, Settings?> actorSettings,
    Func<nint, Settings> settingsFor, Cages.Hips hipFrame) {
    internal unsafe delegate bool Hips(nint actor, hkaPose* pose, out Vector3 between, out Vector3 front, out Vector3 up);

    // (Glamourer's slot, the game's draw slot, the name)
    private static readonly (int Slot, int Draw, string Name)[] slots = {
        (3, 0, "Head"), (4, 1, "Body"), (5, 2, "Hands"), (7, 3, "Legs"), (8, 4, "Feet"),
        (9, 5, "Ears"), (10, 6, "Neck"), (11, 7, "Wrists"), (12, 8, "Right Ring"), (14, 9, "Left Ring"),
    };

    internal static ReadOnlySpan<(int Slot, int Draw, string Name)> CageSlots => slots;
    internal static int CageSlotIndex(int slot) => Array.FindIndex(slots, s => s.Slot == slot);
    internal static int CageDrawSlot(int slot) { foreach(var s in slots) if(s.Slot == slot) return s.Draw; return -1; }

    /// <summary>The cage this one wears now: yours (as you set them up), a GPose actor's own, a pair's as they sent it.</summary>
    internal CageSetup? CageOf(nint actor) {
        if(actor == 0) return null;
        if(remoteFor(actor) is { } remote) return remote.Cage;
        if(actor == (SelfActor()?.Address ?? 0)) return CageWorn(actor, mine());
        if(actorSettings(actor) is { } own) return CageWorn(actor, own.Cages);
        return null;
    }

    internal static unsafe CageSetup? CageWorn(nint actor, List<CageSetup>? cages) {
        if(cages == null || cages.Count == 0) return null;
        try {
            var character = (Character*)actor;
            foreach(var cage in cages.ToArray()) {
                var draw = CageDrawSlot(cage.Slot);
                if(!cage.On || cage.Model == 0 || draw < 0 || InvisiblePiece(cage.Model, cage.Variant)) continue;
                var worn = character->DrawData.Equipment((DrawDataContainer.EquipmentSlot)draw);
                if(worn.Id == cage.Model && worn.Variant == cage.Variant) return cage;
            }
        } catch { }
        return null;
    }

    // (the Emperor's New pieces - drawn as nothing, worn with all sorts of bodies: never a cage, whatever was set up with
    // one. Known by their English names - the same pieces whatever the game's language)
    private static readonly Lazy<HashSet<uint>> invisibleModels = new(() => {
        var set = new HashSet<uint>();
        try {
            foreach(var row in Data.GetExcelSheet<Lumina.Excel.Sheets.Item>(Dalamud.Game.ClientLanguage.English))
                if(row.ModelMain != 0 && row.Name.ExtractText().StartsWith("The Emperor's New ", StringComparison.Ordinal)) set.Add((uint)(row.ModelMain & 0xFFFFFF));
        } catch(Exception ex) { Log.Warning($"[cages] the invisible pieces couldn't be read: {ex}"); }
        return set;
    });

    internal static void Warm() => _ = invisibleModels.Value;
    internal static bool InvisiblePiece(ushort model, byte variant) => invisibleModels.Value.Contains(model | ((uint)variant << 16));

    /// <summary>The cage's hole (or drip point) and the way it shoots (world), off the hips as posed now.</summary>
    internal unsafe bool CageHole(nint actor, CageSetup cage, bool drip, out Vector3 at, out Vector3 dir) {
        at = dir = default;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale) || !hipFrame(actor, pose, out var between, out var front, out var up)) return false;
        var left = SafeNormal(Vector3.Cross(front, up), Vector3.UnitX);   // (up x left = front)
        Vector3 Off(Vector3 cm) => (left * cm.X + up * cm.Y + front * cm.Z) / 100f;
        var local = between + Off(cage.Hole);
        if(drip) local += Off(cage.Drip);
        var way = Vector3.Transform(front, Quaternion.CreateFromAxisAngle(up, cage.Yaw * MathF.PI / 180f) * Quaternion.CreateFromAxisAngle(left, cage.Pitch * MathF.PI / 180f));
        at = rootAt + Vector3.Transform(local * rootScale, rootTurn);
        dir = SafeNormal(Vector3.Transform(way, rootTurn), Vector3.UnitZ);
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    /// <summary>Coming in a cage: 0 cum as ever - 1 a squirting stream out of its hole, 2 a splash.</summary>
    internal int CageSquirtMode(nint actor) {
        if(actor == 0) return 0;
        if(remoteFor(actor) is { } remote) return remote.Cage != null ? remote.CageSquirt : 0;
        var set = settingsFor(actor);
        return set.CageSquirt && CageOf(actor) != null ? 1 + Math.Clamp(set.CageSquirtStyle, 0, 1) : 0;
    }

    internal string CageState() {
        if(SelfLalafell || SelfActor() is not { } self || CageWorn(self.Address, mine()) is not { } c) return string.Empty;
        return FormattableString.Invariant($",\"cg\":[{c.Hole.X:0.##},{c.Hole.Y:0.##},{c.Hole.Z:0.##},{c.Pitch:0.#},{c.Yaw:0.#},{c.Drip.X:0.##},{c.Drip.Y:0.##},{c.Drip.Z:0.##},{CageSquirtMode(self.Address)}]");
    }

    internal static void ReceiveCage(RemotePlayer remote, JsonElement d) {
        remote.Cage = null;
        remote.CageSquirt = 0;
        if(!d.TryGetProperty("cg", out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() is not (8 or 9)) return;
        // (an older version's cum group comes as "cg" too - names, not numbers: not a cage, nothing thrown)
        if(a.GetArrayLength() == 9 && a[8].NumInt32(out var squirt)) remote.CageSquirt = Math.Clamp(squirt, 0, 2);
        var n = new float[8];
        for(var i = 0; i < 8; i++) if(a[i].ValueKind != JsonValueKind.Number || !a[i].TryGetSingle(out n[i]) || !float.IsFinite(n[i])) return;
        static float C(float v, float most) => Math.Clamp(v, -most, most);
        remote.Cage = new CageSetup {
            Hole = new Vector3(C(n[0], 30f), C(n[1], 30f), C(n[2], 30f)), Pitch = C(n[3], 90f), Yaw = C(n[4], 90f),
            Drip = new Vector3(C(n[5], 15f), C(n[6], 15f), C(n[7], 15f)),
        };
    }
}

/// <summary>"Setup cages": gear pieces picked as cages - and each one's hole and drip point.</summary>
internal sealed class CageWindow(Plugin owner, Cages fitted, Func<CageWindow.Pieces> pieces, Func<int, Dictionary<int, ulong>?> wornItems)
    : ZoomWindow(owner, "Slappy & Grabby - Cages###GrabbySlappyCages", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse) {
    internal readonly record struct Pieces(List<CageSetup> Cages, Dictionary<int, List<(uint Id, string Name)>>? BySlot, Dictionary<uint, string>? Names);

    private int picked = -1;
    private string find = string.Empty;

    protected override void DrawBody() {
        var all = pieces();
        var cages = all.Cages;
        var changed = false;
        ImGui.TextDisabled("A gear piece worn as a chastity cage: counted as a flaccid penis -\nthe cum and drips come out of its hole.");
        ImGui.Spacing();
        var self = SelfActor()?.Address ?? 0;
        var wornNow = self != 0 ? CageWorn(self, cages) : null;
        // (the same piece set up more than once: numbered (1), (2)...)
        var names = new string[cages.Count];
        for(var i = 0; i < cages.Count; i++) names[i] = CageName(cages[i], all.Names);
        for(var i = 0; i < cages.Count; i++) {
            var cage = cages[i];
            var name = names[i];
            var same = 0;
            var nth = 0;
            for(var j = 0; j < cages.Count; j++) if(names[j] == name) { same++; if(j <= i) nth++; }
            if(same > 1) name += $" ({nth})";
            if(UiToggle($"##cageon{i}", ref cage.On)) changed = true;
            if(ImGui.IsItemHovered()) PluginTip.Text(cage.On ? "On: counted as a cage when worn." : "Off: kept, but not counted as a cage.");
            ImGui.SameLine();
            if(!cage.On) ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
            // (the one worn now: said so in its own line, after the name - not drawn over it)
            if(ImGui.Selectable($"{name}{(cage == wornNow ? "  (worn now)" : string.Empty)}##cage{i}", picked == i)) picked = i;
            if(!cage.On) ImGui.PopStyleColor();
        }
        if(cages.Count == 0) ImGui.TextDisabled("None yet.");
        if(ImGui.Button("Add cage##cageadd")) { cages.Add(new CageSetup()); picked = cages.Count - 1; changed = true; }
        if(picked >= 0 && picked < cages.Count) {
            ImGui.SameLine();
            if(ImGui.Button("Remove##cageremove")) { cages.RemoveAt(picked); picked = -1; changed = true; }
        }
        if(picked >= 0 && picked < cages.Count) {
            var cage = cages[picked];
            ImGui.Separator();
            // the body part it's on (legs, unless picked otherwise) - then the piece, as the undress list
            var slotAt = CageSlotIndex(cage.Slot);
            if(slotAt < 0) slotAt = 3;
            ImGui.SetNextItemWidth(220 * SettingsWindow.Scale);
            if(ImGui.BeginCombo("Body part##cageslot", CageSlots[slotAt].Name)) {
                foreach(var s in CageSlots)
                    if(ImGui.Selectable(s.Name, s.Slot == cage.Slot) && s.Slot != cage.Slot) { cage.Slot = s.Slot; cage.Item = 0; cage.Model = 0; cage.Variant = 0; cage.Name = string.Empty; changed = true; }
                ImGui.EndCombo();
            }
            ImGui.SetNextItemWidth(220 * SettingsWindow.Scale);
            var shown = cage.Item != 0 || cage.Name.Length > 0 ? CageName(cage, all.Names) : "Pick the piece...";
            if(ImGui.BeginCombo("Piece##cageitem", shown, ImGuiComboFlags.HeightLarge)) {
                if(ImGui.IsWindowAppearing()) { find = string.Empty; ImGui.SetKeyboardFocusHere(); }
                ImGui.SetNextItemWidth(-1);
                ImGui.InputTextWithHint("##cagefind", "Search...", ref find, 64);
                var count = 0;
                if(all.BySlot != null && all.BySlot.TryGetValue(cage.Slot, out var list))
                    foreach(var (id, name) in list) {
                        if(find.Length > 0 && !name.Contains(find, StringComparison.OrdinalIgnoreCase)) continue;
                        if(++count > 300) { ImGui.TextDisabled("... more - type to narrow it down"); break; }
                        if(ImGui.Selectable($"{name}##{id}", id == cage.Item)) { CagePick(cage, id); changed = true; }
                    }
                ImGui.EndCombo();
            }
            // (or straight off what you have on there now)
            if(ImGui.Button("Use what I'm wearing there##cageworn") && self != 0) { CagePickWorn(self, cage, all); changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("Takes the piece you have on that body part now.");
            if(cage.Item != 0 && cage.Model == 0) ImGui.TextColored(new Vector4(1f, 0.6f, 0.3f, 1f), "That piece has no model of its own - pick another.");
            else if(cage.Model != 0 && InvisiblePiece(cage.Model, cage.Variant)) ImGui.TextColored(new Vector4(1f, 0.6f, 0.3f, 1f), "That piece is invisible - it can't be a cage. Pick another.");
            ImGui.Spacing();
            ImGui.TextDisabled("Hole (off the hips)");
            changed |= Cm("Left / right##cagehx", ref cage.Hole.X, 25f, "Toward your left (+) or your right (-).");
            changed |= Cm("Up / down##cagehy", ref cage.Hole.Y, 25f, null);
            changed |= Cm("Forward / back##cagehz", ref cage.Hole.Z, 25f, null);
            ImGui.SetNextItemWidth(220 * SettingsWindow.Scale);
            changed |= ImGui.SliderFloat("Aim down / up##cagepitch", ref cage.Pitch, -90f, 90f, "%.0f\u00b0");
            if(ImGui.IsItemHovered()) PluginTip.Text("Down from straight ahead (+) or up (-).");
            ImGui.SetNextItemWidth(220 * SettingsWindow.Scale);
            changed |= ImGui.SliderFloat("Aim left / right##cageyaw", ref cage.Yaw, -90f, 90f, "%.0f\u00b0");
            ImGui.Spacing();
            ImGui.TextDisabled("Drip point (off the hole)");
            changed |= Cm("Left / right##cagedx", ref cage.Drip.X, 10f, null);
            changed |= Cm("Up / down##cagedy", ref cage.Drip.Y, 10f, null);
            changed |= Cm("Forward / back##cagedz", ref cage.Drip.Z, 10f, null);
            // (where they are, on you - pink the hole and its aim, blue the drip point)
            if(self != 0) {
                var draw = ImGui.GetForegroundDrawList();
                if(fitted.CageHole(self, cage, false, out var hole, out var way) && GameGui.WorldToScreen(hole, out var at)) {
                    draw.AddCircleFilled(at, 5f * SettingsWindow.Scale, 0xFFB469FF);
                    if(GameGui.WorldToScreen(hole + way * 0.08f, out var ahead)) draw.AddLine(at, ahead, 0xFFB469FF, 2f);
                }
                if(fitted.CageHole(self, cage, true, out var drip, out _) && GameGui.WorldToScreen(drip, out var dripAt))
                    draw.AddCircleFilled(dripAt, 4f * SettingsWindow.Scale, 0xFFFFC040);
                if(cage != wornNow) ImGui.TextDisabled("Not worn now - the points are shown where they'd be.");
            }
        }
        if(changed) plugin.Save();
    }

    private static bool Cm(string label, ref float value, float most, string? tip) {
        ImGui.SetNextItemWidth(220 * SettingsWindow.Scale);
        var changed = ImGui.SliderFloat(label, ref value, -most, most, "%.1f cm");
        if(tip != null && ImGui.IsItemHovered()) PluginTip.Text(tip);
        return changed;
    }

    /// <summary>A cage's piece, by name.</summary>
    private static string CageName(CageSetup cage, Dictionary<uint, string>? wearableNames) =>
        cage.Item != 0 && wearableNames != null && wearableNames.TryGetValue(cage.Item, out var n) ? n : cage.Name.Length > 0 ? cage.Name : "(no piece picked)";

    /// <summary>"Use what I'm wearing there": the model drawn on that body part now - named as the first item of that
    /// body part with that model (a modded or smallclothes piece with none: by its model).</summary>
    private unsafe void CagePickWorn(nint self, CageSetup cage, Pieces all) {
        var draw = CageDrawSlot(cage.Slot);
        if(draw < 0) return;
        var worn = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)self)->DrawData.Equipment((DrawDataContainer.EquipmentSlot)draw);
        cage.Model = worn.Id;
        cage.Variant = worn.Variant;
        cage.Item = 0;
        cage.Name = worn.Id == 0 ? "Nothing worn there" : $"Worn piece ({worn.Id}-{worn.Variant})";
        if(worn.Id == 0) return;
        try {
            // (named as Glamourer has it on you - many items share one model: the first with it was often another one)
            if(wornItems(0) is { } glam && glam.TryGetValue(cage.Slot, out var wornItem) && wornItem is > 0 and < uint.MaxValue - 1000UL &&
               all.Names != null && all.Names.ContainsKey((uint)wornItem)) { cage.Item = (uint)wornItem; return; }
            var sheet = Data.GetExcelSheet<Lumina.Excel.Sheets.Item>();
            if(all.BySlot != null && all.BySlot.TryGetValue(cage.Slot, out var list))
                foreach(var (id, _) in list)
                    if(sheet.GetRowOrDefault(id) is { } row && (ushort)(row.ModelMain & 0xFFFF) == worn.Id && (byte)((row.ModelMain >> 16) & 0xFF) == worn.Variant) { cage.Item = id; break; }
        } catch(Exception ex) { Log.Warning($"[cages] the worn piece couldn't be named: {ex}"); }
    }

    /// <summary>A piece picked for a cage: its model, to know it by when it's worn.</summary>
    private static void CagePick(CageSetup cage, uint item) {
        cage.Name = string.Empty;
        cage.Item = item;
        cage.Model = 0;
        cage.Variant = 0;
        try {
            if(Data.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(item) is { } row) {
                var model = row.ModelMain;
                cage.Model = (ushort)(model & 0xFFFF);
                cage.Variant = (byte)((model >> 16) & 0xFF);
            }
        } catch(Exception ex) { Log.Warning($"[cages] that piece's model couldn't be read: {ex}"); }
    }
}
