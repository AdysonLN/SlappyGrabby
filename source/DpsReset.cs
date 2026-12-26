using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

// The DPS settings' reset buttons: a small reload arrow after a slider or a dropdown (that one back to as it comes),
// and Reset on each dropdown's bar (everything in it). Whose settings: the ones being edited - yours, or an actor's.
public sealed partial class Plugin {
    internal static readonly Settings SettingsDefaults = new();
    private static readonly HandStroke HandStrokeDefault = new();
    private static readonly Dictionary<(Type, string), FieldInfo?> resetFieldCache = new();

    internal static FieldInfo? ResetField(Type type, string name) {
        if(!resetFieldCache.TryGetValue((type, name), out var field))
            resetFieldCache[(type, name)] = field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
        return field;
    }

    /// <summary>"Name" or "Name[3]": that field (or that one of it) on <paramref name="owner"/> - false: no such thing.</summary>
    internal static bool ResetRead(object owner, string spec, out object? value) {
        value = null;
        var at = spec.IndexOf('[');
        var field = ResetField(owner.GetType(), at < 0 ? spec : spec[..at]);
        if(field == null) return false;
        var whole = field.GetValue(owner);
        if(at < 0) { value = whole; return true; }
        var index = int.Parse(spec[(at + 1)..^1]);
        var elementType = field.FieldType.IsArray ? field.FieldType.GetElementType()! : typeof(object);
        if(whole is Array array && index < array.Length) { value = array.GetValue(index); return true; }
        value = elementType.IsValueType ? Activator.CreateInstance(elementType) : null;   // (no such one: as it comes, nothing)
        return true;
    }

    internal static bool ResetSame(object? a, object? b) {
        if(a is Array x && b is Array y) {
            if(x.Length != y.Length) return false;
            for(var i = 0; i < x.Length; i++) if(!Equals(x.GetValue(i), y.GetValue(i))) return false;
            return true;
        }
        return Equals(a, b);
    }

    internal static bool ResetIsDefault(object owner, object defaults, string spec) =>
        !ResetRead(owner, spec, out var now) || !ResetRead(defaults, spec, out var was) || ResetSame(now, was);

    /// <summary>Puts one back as it comes (an array: a copy of the one it comes with; an object of settings: a new one).</summary>
    internal static void ResetPut(object owner, object defaults, string spec) {
        if(!ResetRead(defaults, spec, out var was)) return;
        var at = spec.IndexOf('[');
        var field = ResetField(owner.GetType(), at < 0 ? spec : spec[..at]);
        if(field == null) return;
        if(at < 0) {
            object? copy = was switch {
                Array array => array.Clone(),
                null => null,
                _ when was.GetType().IsValueType || was is string => was,
                _ => Activator.CreateInstance(was.GetType()),
            };
            if(copy is Array items && items.GetType().GetElementType() is { IsValueType: false, IsArray: false } kind && kind != typeof(string))
                for(var i = 0; i < items.Length; i++) items.SetValue(Activator.CreateInstance(kind), i);   // (settings objects in it: new ones)
            field.SetValue(owner, copy);
            return;
        }
        var index = int.Parse(spec[(at + 1)..^1]);
        if(field.GetValue(owner) is Array mine && index < mine.Length) mine.SetValue(was, index);
    }

    /// <summary>The reload arrow after the last item: dim as it comes, lit when changed, pink under the mouse - clicked,
    /// these of <paramref name="of"/>'s back to as they come. True: put back.</summary>
    internal static bool ResetIcon(Settings of, params string[] specs) => ResetIconOf(of, SettingsDefaults, specs);

    internal static bool ResetIconOf(object owner, object defaults, params string[] specs) {
        var same = true;
        foreach(var spec in specs) if(!ResetIsDefault(owner, defaults, spec)) { same = false; break; }
        if(!ResetArrow("##rst" + string.Join(",", specs), same)) return false;
        foreach(var spec in specs) ResetPut(owner, defaults, spec);
        return true;
    }

    private static bool ResetArrow(string id, bool same) {
        ImGui.SameLine(0, 4 * UiScale);
        var height = ImGui.GetFrameHeight();
        var size = new Vector2(height * 0.8f, height);
        var at = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var alpha = ImGui.GetStyle().Alpha;   // (in a part that's off: faded with it)
        var colour = hovered ? PanelAccent : ImGui.GetStyle().Colors[(int)(same ? ImGuiCol.TextDisabled : ImGuiCol.Text)];
        colour.W *= alpha;
        SettingsWindow.IconText(ImGui.GetWindowDrawList(), at + size / 2, FontAwesomeIcon.Redo, colour, 0.8f);
        if(hovered) PluginTip.Action(same ? "Already at default" : "Restore default");
        return clicked;
    }

    // ------------------------------------------------------------------ a whole dropdown

    // (what's in each dropdown - by its number; "M:" yours alone: not put back while editing an actor)
    private static readonly Dictionary<int, string[]> DpsSectionResets = new() {
        [0] = new[] { "HandStrokes" },
        [17] = new[] {
            "SndStrokeOn", "SndStrokeVolume", "SndFingerOn", "SndFingerVolume", "SndTitsOn", "SndTitsVolume", "SndSquelchOn", "SndSquelchVolume",
            "SndThrobOn", "SndThrobVolume", "SndHeartOn", "SndHeartVolume", "M:SndStrokeFar", "M:SndFingerFar", "M:SndTitsFar", "M:SndSquelchFar", "M:SndThrobFar",
            "PlapOn", "PlapSound", "PlapBoost", "M:PlapFar", "MoanOn", "MoanGender", "MoanVoice", "MoanVoiceMale", "MoanVolume", "MoanRate", "M:MoanFar",
            "BjSucks", "BjSuckSound", "BjVolume", "BjGags", "BjGagSound", "BjGagVolume", "M:MouthFar", "RoomEcho" },
        [3] = new[] { "JiggleOn[0]", "JiggleOn[1]", "JiggleOn[2]", "JiggleStrength[0]", "JiggleStrength[1]", "JiggleStrength[2]",
            "JigglePartStyle[0]", "JigglePartStyle[1]", "JigglePartStyle[2]", "ReactOn", "ReactStrength" },
        [4] = new[] { "JiggleOn[3]", "JiggleStrength[3]", "BellyDepthFrom", "BellyDepthTo" },
        [5] = new[] { "OralBob", "OralBobSpeed", "OralBobFrom", "OralBobTo", "MouthOpens", "MouthJaw", "ThroatOn", "ThroatStrength", "ThroatDepthFrom", "ThroatDepthTo" },
        [16] = new[] { "TitsMove", "TitsMirror", "TitsCrouch", "TitsBob", "TitsDepth" },
        [15] = new[] { "OralLick", "OralLickSpeed", "OralLickLength", "OralTongue", "OralLickVolume", "OralLickGap", "OralRimGap" },
        [6] = new[] { "ButtholeOpens", "ButtholeStrength", "ButtholeGapes", "BellyFills" },
        [7] = new[] { "IHavePussy", "PussyOpens", "PussyStrength", "PussyGapes" },
        [8] = new[] { "FacesOn", "FaceStrength", "FaceStyle", "FaceTongue", "FaceTongueLift", "FaceTongueSide", "FaceGiverStyle", "FaceGiverTongue", "FaceDrool",
            "FaceLipRest", "FaceTongueRest" },
        [10] = new[] { "KnotOn", "KnotAtCm", "KnotGiveCm" },
        [14] = new[] { "ClimaxUi", "HeartScale", "HeartOpacity" },
        [12] = new[] { "CumColor", "CumDroplets", "CumSplats", "CumThickness", "CumRopeThickMin", "CumRopeThickMax", "CumAmount", "CumDistanceMin", "CumDistanceMax", "CumSpread", "CumEyeClose" },
        [13] = new[] { "IHavePenis", "PenisPhysicsOn", "PenisRests", "PenisSoftens", "PenisPermaSoft", "PenisSoftAfterCums", "PenisStaysHard", "PenisSwingUp", "PenisSwingDown", "PenisSwingSides",
            "PenisSoftOut", "PenisSoftUp", "M:PenisSoftTransfer", "BallPhysics", "BallsShrink", "BallDroop", "BallDroopMost", "BallLower", "CumShowTip", "PenisTip", "PenisTipSet", "PenisTipSetF",
            "DripTipAlong", "DripTipUp", "DripTipSide", "CumTipAlong", "CumTipUp", "CumTipSide", "CumTipPitch", "CumTipYaw",
            "CumTipAlongF", "CumTipUpF", "CumTipSideF", "CumTipPitchF", "CumTipYawF" },
        [18] = new[] { "MilkDrips", "MilkDripsDps", "LactateOnClimax", "PussyDrips", "SquirtOnClimax", "MilkThickness", "SquirtThickness", "MilkSpotSet", "SquirtSpotSet" },
        [11] = new[] { "PermaDangle", "DangleStyle", "DangleParts", "DangleStrength", "DangleNoLeft", "DangleNoRight" },
    };

    internal static bool DpsSectionHasReset(int index) => DpsSectionResets.ContainsKey(index);

    /// <summary>Is everything in this dropdown as it comes?</summary>
    /// <param name="of">whose settings it shows</param>
    /// <param name="mine">yours, for what's yours alone ("M:") - null: that's left out, it isn't shown</param>
    internal static bool DpsSectionIsDefault(int index, Settings of, Settings? mine) {
        if(!DpsSectionResets.TryGetValue(index, out var specs)) return true;
        foreach(var spec in specs) {
            if(spec.StartsWith("M:")) { if(mine != null && !ResetIsDefault(mine, SettingsDefaults, spec[2..])) return false; continue; }
            if(spec == "HandStrokes") {
                foreach(var stroke in of.HandStrokes ?? Array.Empty<HandStroke>())
                    if(stroke != null) foreach(var f in typeof(HandStroke).GetFields()) if(!Equals(f.GetValue(stroke), f.GetValue(new HandStroke()))) return false;
                continue;
            }
            if(!ResetIsDefault(of, SettingsDefaults, spec)) return false;
        }
        return true;
    }

    /// <summary>Everything in this dropdown back to as it comes: whose settings as above.</summary>
    internal static void DpsSectionReset(int index, Settings of, Settings? mine) {
        if(!DpsSectionResets.TryGetValue(index, out var specs)) return;
        foreach(var spec in specs) {
            if(spec.StartsWith("M:")) { if(mine != null) ResetPut(mine, SettingsDefaults, spec[2..]); continue; }
            ResetPut(of, SettingsDefaults, spec);
        }
    }
}
