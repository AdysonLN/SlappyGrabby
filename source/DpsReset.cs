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
internal static class DpsReset {
    internal static readonly Settings SettingsDefaults = new() { DefThrows = true, DefFluids = true };
    internal static readonly HandStroke HandStrokeDefault = new();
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
        var colour = hovered ? Look.PanelAccent : ImGui.GetStyle().Colors[(int)(same ? ImGuiCol.TextDisabled : ImGuiCol.Text)];
        colour.W *= alpha;
        Look.IconText(ImGui.GetWindowDrawList(), at + size / 2, FontAwesomeIcon.Redo, colour, 0.8f);
        if(hovered) PluginTip.Action(same ? "Already at default" : "Restore default");
        return clicked;
    }

    // ------------------------------------------------------------------ a whole dropdown

    // (what's in each dropdown - by its number; "M:" yours alone: not put back while editing an actor)
    internal static readonly Dictionary<int, string[]> DpsSectionResets = new() {
        [0] = new[] { nameof(Settings.HandStrokes), nameof(Settings.HandTiming) },
        [17] = new[] {
            nameof(Settings.SndStrokeOn), nameof(Settings.SndStrokeVolume), nameof(Settings.SndFingerOn), nameof(Settings.SndFingerVolume),
            nameof(Settings.SndTitsOn), nameof(Settings.SndTitsVolume), nameof(Settings.SndSquelchOn), nameof(Settings.SndSquelchVolume),
            nameof(Settings.SndThrobOn), nameof(Settings.SndThrobVolume), nameof(Settings.SndHeartOn), nameof(Settings.SndHeartVolume),
            "M:" + nameof(Settings.SndStrokeFar), "M:" + nameof(Settings.SndFingerFar), "M:" + nameof(Settings.SndTitsFar),
            "M:" + nameof(Settings.SndSquelchFar), "M:" + nameof(Settings.SndThrobFar), nameof(Settings.PlapOn), nameof(Settings.PlapSound),
            nameof(Settings.PlapBoost), "M:" + nameof(Settings.PlapFar), nameof(Settings.MoanOn), nameof(Settings.MoanGender),
            nameof(Settings.MoanVoice), nameof(Settings.MoanVoiceMale), nameof(Settings.MoanVolume), nameof(Settings.MoanRate),
            "M:" + nameof(Settings.MoanFar), nameof(Settings.BjSucks), nameof(Settings.BjSuckSound), nameof(Settings.BjVolume),
            nameof(Settings.BjGags), nameof(Settings.BjGagSound), nameof(Settings.BjGagVolume), "M:" + nameof(Settings.MouthFar),
            nameof(Settings.RoomEcho),
        },
        [3] = new[] {
            nameof(Settings.JiggleOn) + "[0]", nameof(Settings.JiggleOn) + "[1]", nameof(Settings.JiggleOn) + "[2]",
            nameof(Settings.JiggleStrength) + "[0]", nameof(Settings.JiggleStrength) + "[1]", nameof(Settings.JiggleStrength) + "[2]",
            nameof(Settings.JigglePartStyle) + "[0]", nameof(Settings.JigglePartStyle) + "[1]", nameof(Settings.JigglePartStyle) + "[2]",
            nameof(Settings.ReactOn), nameof(Settings.ReactStrength),
        },
        [4] = new[] {
            nameof(Settings.JiggleOn) + "[3]", nameof(Settings.JiggleStrength) + "[3]", nameof(Settings.BellyDepthFrom), nameof(Settings.BellyDepthTo),
        },
        [5] = new[] {
            nameof(Settings.OralBob), nameof(Settings.OralBobSpeed), nameof(Settings.OralBobFrom), nameof(Settings.OralBobTo),
            nameof(Settings.MouthOpens), nameof(Settings.MouthJaw), nameof(Settings.ThroatOn), nameof(Settings.ThroatStrength),
            nameof(Settings.ThroatDepthFrom), nameof(Settings.ThroatDepthTo),
        },
        [16] = new[] {
            nameof(Settings.TitsMove), nameof(Settings.TitsMirror), nameof(Settings.TitsCrouch), nameof(Settings.TitsBob), nameof(Settings.TitsDepth),
        },
        [15] = new[] {
            nameof(Settings.OralLick), nameof(Settings.OralLickSpeed), nameof(Settings.OralLickLength), nameof(Settings.OralTongue),
            nameof(Settings.OralLickVolume), nameof(Settings.OralLickGap), nameof(Settings.OralRimGap),
        },
        [6] = new[] {
            nameof(Settings.ButtholeOpens), nameof(Settings.ButtholeStrength), nameof(Settings.ButtholeGapes), nameof(Settings.BellyFills),
            "M:" + nameof(Settings.HolesFit),
        },
        [7] = new[] {
            nameof(Settings.IHavePussy), nameof(Settings.PussyOpens), nameof(Settings.PussyStrength), nameof(Settings.PussyGapes),
            "M:" + nameof(Settings.HolesFit),
        },
        [8] = new[] {
            nameof(Settings.FacesOn), nameof(Settings.FaceStrength), nameof(Settings.FaceStyle), nameof(Settings.FaceTongue),
            nameof(Settings.FaceTongueLift), nameof(Settings.FaceTongueSide), nameof(Settings.FaceGiverStyle), nameof(Settings.FaceGiverTongue),
            nameof(Settings.FaceDrool), nameof(Settings.FaceLipRest), nameof(Settings.FaceTongueRest),
        },
        [10] = new[] { nameof(Settings.KnotOn), nameof(Settings.KnotAtCm), nameof(Settings.KnotGiveCm) },
        [14] = new[] {
            nameof(Settings.ClimaxUi), nameof(Settings.HeartScale), nameof(Settings.HeartOpacity), "M:" + nameof(Settings.HeartHideWithUi),
        },
        [12] = new[] {
            nameof(Settings.CumColor), nameof(Settings.CumDroplets), nameof(Settings.CumSplats), nameof(Settings.CumThickness),
            nameof(Settings.CumRopeThickMin), nameof(Settings.CumRopeThickMax), nameof(Settings.CumAmount), nameof(Settings.CumDistanceMin),
            nameof(Settings.CumDistanceMax), nameof(Settings.CumSpread), nameof(Settings.CumEyeClose), "M:" + nameof(Settings.CumOn),
        },
        [13] = new[] {
            nameof(Settings.IHavePenis), nameof(Settings.PenisPhysicsOn), nameof(Settings.PenisRests), nameof(Settings.PenisSoftens),
            nameof(Settings.PenisPermaSoft), nameof(Settings.PenisSoftAfterCums), nameof(Settings.PenisStaysHard), nameof(Settings.PenisSwingUp),
            nameof(Settings.PenisSwingDown), nameof(Settings.PenisSwingSides), nameof(Settings.PenisSoftOut), nameof(Settings.PenisSoftUp),
            "M:" + nameof(Settings.PenisSoftTransfer), nameof(Settings.BallPhysics), nameof(Settings.BallsShrink), nameof(Settings.BallDroop),
            nameof(Settings.BallDroopMost), nameof(Settings.BallLower), nameof(Settings.CumShowTip), nameof(Settings.PenisTip),
            nameof(Settings.PenisTipSet), nameof(Settings.PenisTipSetF), nameof(Settings.DripTipAlong), nameof(Settings.DripTipUp),
            nameof(Settings.DripTipSide), nameof(Settings.CumTipAlong), nameof(Settings.CumTipUp), nameof(Settings.CumTipSide),
            nameof(Settings.CumTipPitch), nameof(Settings.CumTipYaw), nameof(Settings.CumTipAlongF), nameof(Settings.CumTipUpF),
            nameof(Settings.CumTipSideF), nameof(Settings.CumTipPitchF), nameof(Settings.CumTipYawF),
            "M:" + nameof(Settings.CageSquirt), "M:" + nameof(Settings.CageSquirtStyle),
        },
        [18] = new[] {
            nameof(Settings.MilkDrips), nameof(Settings.MilkDripsDps), nameof(Settings.LactateOnClimax), nameof(Settings.PussyDrips),
            nameof(Settings.SquirtOnClimax), nameof(Settings.MilkThickness), nameof(Settings.SquirtThickness), nameof(Settings.MilkSpotSet),
            nameof(Settings.SquirtSpotSet),
        },
        [11] = new[] {
            nameof(Settings.PermaDangle), nameof(Settings.DangleStyle), nameof(Settings.DangleParts), nameof(Settings.DangleStrength),
            nameof(Settings.DangleNoLeft), nameof(Settings.DangleNoRight),
        },
    };

    internal static bool DpsSectionHasReset(int index) => DpsSectionResets.ContainsKey(index);

    /// <summary>Is everything in this dropdown as it comes?</summary>
    /// <param name="of">whose settings it shows</param>
    /// <param name="mine">yours, for what's yours alone ("M:") - null: that's left out, it isn't shown</param>
    internal static bool DpsSectionIsDefault(int index, Settings of, Settings? mine) {
        if(!DpsSectionResets.TryGetValue(index, out var specs)) return true;
        foreach(var spec in specs) {
            if(spec.StartsWith("M:")) { if(mine != null && !ResetIsDefault(mine, SettingsDefaults, spec[2..])) return false; continue; }
            if(spec == nameof(Settings.HandStrokes)) {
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
