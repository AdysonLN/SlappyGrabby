using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using static GrabbySlappy.IpcFields;

namespace GrabbySlappy;

/// <summary>IPC: what can be set over it - an actor's GPose settings, a carry's, a leash's... Each kind of thing has the one list of
/// fields: its schema, what it's set to now and what's set are all made from that list, so none can say other than the rest.</summary>
internal static class IpcFields {
    internal delegate ref bool FlagOf(Settings s);
    internal delegate ref int WholeOf(Settings s);
    internal delegate ref float NumberOf(Settings s);

    /// <summary>One thing that can be set: on or off as 1 / 0, a choice by its place in the list.</summary>
    internal sealed record IpcField<T>(string Group, string Key, string Label, string Type, double Min, double Max, double Step, string[] Choices, Func<T, double> Get, Action<T, double> Set);

    internal static IpcField<T> IpcFlag<T>(string group, string key, string label, Func<T, bool> get, Action<T, bool> set) =>
        new(group, key, label, "bool", 0, 1, 1, Array.Empty<string>(), t => get(t) ? 1 : 0, (t, v) => set(t, v > 0.5));
    internal static IpcField<T> IpcNumber<T>(string group, string key, string label, float min, float max, float step, Func<T, float> get, Action<T, float> set) =>
        new(group, key, label, "float", min, max, step, Array.Empty<string>(), t => get(t), (t, v) => set(t, (float)v));
    internal static IpcField<T> IpcChoice<T>(string group, string key, string label, string[] names, Func<T, int> get, Action<T, int> set) =>
        new(group, key, label, "choice", 0, names.Length - 1, 1, names, t => get(t), (t, v) => set(t, (int)v));

    internal static string IpcJson(Action<Utf8JsonWriter> write) {
        using var stream = new MemoryStream();
        using(var writer = new Utf8JsonWriter(stream)) write(writer);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>(JSON has no NaN; a float written as one - not with a double's noise after it.)</summary>
    internal static double IpcValueOf<T>(IpcField<T> field, T of) => field.Get(of) is var v && double.IsFinite(v) ? Math.Clamp(v, field.Min, field.Max) : field.Min;

    internal static string IpcSchema<T>(IReadOnlyList<IpcField<T>> fields) => IpcJson(w => {
        w.WriteStartArray();
        foreach(var f in fields) {
            w.WriteStartObject();
            w.WriteString("key", f.Key);
            w.WriteString("label", f.Label);
            w.WriteString("type", f.Type);
            w.WriteNumber("min", (float)f.Min);
            w.WriteNumber("max", (float)f.Max);
            w.WriteNumber("step", (float)f.Step);
            w.WriteStartArray("choices");
            foreach(var name in f.Choices) w.WriteStringValue(name);
            w.WriteEndArray();
            w.WriteString("group", f.Group);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    });

    internal static string IpcValues<T>(IReadOnlyList<IpcField<T>> fields, T of, Action<Utf8JsonWriter>? more = null) => IpcJson(w => {
        w.WriteStartObject();
        foreach(var f in fields) {
            var v = IpcValueOf(f, of);
            if(f.Type == "bool") w.WriteBoolean(f.Key, v > 0.5);
            else if(f.Type == "float") w.WriteNumber(f.Key, (float)v);
            else w.WriteNumber(f.Key, (int)Math.Round(v));
        }
        more?.Invoke(w);
        w.WriteEndObject();
    });

    /// <summary>What a JSON object has of these fields - null: not an object, or one of them isn't a value it can have
    /// (nothing's set then). Keys that aren't a field: left out. Numbers past the field's ends: at the end.</summary>
    internal static List<(IpcField<T> Field, double Value)>? IpcRead<T>(IReadOnlyList<IpcField<T>> fields, string? json) {
        if(string.IsNullOrWhiteSpace(json)) return null;
        try {
            using var doc = JsonDocument.Parse(json);
            if(doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var found = new List<(IpcField<T>, double)>();
            foreach(var f in fields) {
                if(!doc.RootElement.TryGetProperty(f.Key, out var v)) continue;
                if(f.Type == "bool") {
                    if(v.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
                    found.Add((f, v.GetBoolean() ? 1 : 0));
                    continue;
                }
                if(v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out var number) || !double.IsFinite(number)) return null;
                if(f.Type != "float") number = Math.Round(number);
                if(f.Type == "choice" && (number < f.Min || number > f.Max)) return null;
                found.Add((f, Math.Clamp(number, f.Min, f.Max)));
            }
            return found;
        } catch(JsonException) { return null; }
    }
}

// The lists themselves: they go by what each feature has to pick from.
public sealed partial class Plugin {
    // ---------------------------------------------------------------- an actor's GPose settings

    private IpcField<Settings>[]? ipcProfileFields;
    private IpcField<Settings>[] IpcProfileFields => ipcProfileFields ??= MakeIpcProfileFields();

    /// <summary>What an actor's own settings hold, in the settings' own units, ranged as the DPS window's sliders. Not in it:
    /// what's the whole scene's or only ever yours (the speed, auto align, the test toy, Grab Tits, the climax UI, the DPS
    /// sounds...), and the spots clicked on a body.</summary>
    internal static IpcField<Settings>[] MakeIpcProfileFields() {
        var list = new List<IpcField<Settings>>();
        var group = string.Empty;
        // (a key: the setting's name, its first letter small)
        static string Key(string name) => char.ToLowerInvariant(name[0]) + name[1..];
        void Flag(string name, string label, FlagOf of) => list.Add(IpcFlag<Settings>(group, Key(name), label, s => of(s), (s, v) => of(s) = v));
        void Number(string name, string label, NumberOf of, float min, float max, float step = 0.01f) => list.Add(IpcNumber<Settings>(group, Key(name), label, min, max, step, s => of(s), (s, v) => of(s) = v));
        void Choice(string name, string label, WholeOf of, string[] names) => list.Add(IpcChoice<Settings>(group, Key(name), label, names, s => of(s), (s, v) => of(s) = v));
        // (from ... to: each keeps the other the gap away, as the sliders do)
        void Range(string from, string to, string fromLabel, string toLabel, NumberOf low, NumberOf high, float min, float max, float gap) {
            list.Add(IpcNumber<Settings>(group, Key(from), fromLabel, min, max - gap, 0.01f, s => low(s), (s, v) => { low(s) = v; if(high(s) < v + gap) high(s) = v + gap; }));
            list.Add(IpcNumber<Settings>(group, Key(to), toLabel, min + gap, max, 0.01f, s => high(s), (s, v) => { high(s) = v; if(low(s) > v - gap) low(s) = v - gap; }));
        }

        group = "Penis";
        // (a penis, a pussy: one or the other)
        list.Add(IpcFlag<Settings>(group, "iHavePenis", "It has a penis", s => s.IHavePenis, (s, v) => { s.IHavePenis = v; if(v) s.IHavePussy = false; }));
        Flag("PenisRests", "Dynamic penis", s => ref s.PenisRests);
        Flag("PenisPermaSoft", "Perma soft", s => ref s.PenisPermaSoft);
        Flag("PenisPhysicsOn", "Penis physics", s => ref s.PenisPhysicsOn);
        Flag("PenisSoftens", "Goes soft after cumming", s => ref s.PenisSoftens);
        list.Add(new(group, "penisSoftAfterCums", "Goes soft after this many times", "int", 1, 10, 1, Array.Empty<string>(), s => s.PenisSoftAfterCums, (s, v) => s.PenisSoftAfterCums = (int)v));
        Number("PenisStaysHard", "Stays hard for (minutes)", s => ref s.PenisStaysHard, 0.5f, 30f, 0.1f);
        Number("PenisSwingUp", "Swings toward the tummy (degrees)", s => ref s.PenisSwingUp, 0f, 180f, 1f);
        Number("PenisSwingDown", "Swings toward the legs (degrees)", s => ref s.PenisSwingDown, 0f, 180f, 1f);
        Number("PenisSwingSides", "Swings left / right (degrees)", s => ref s.PenisSwingSides, 0f, 180f, 1f);
        Number("PenisSoftOut", "Soft: offset out / in (cm)", s => ref s.PenisSoftOut, -5f, 5f);
        Number("PenisSoftUp", "Soft: offset up / down (cm)", s => ref s.PenisSoftUp, -5f, 5f);
        Flag("BallPhysics", "Ball physics", s => ref s.BallPhysics);
        Number("BallDroop", "Balls: droop (%)", s => ref s.BallDroop, 0f, 100f, 1f);
        Number("BallDroopMost", "Balls: droop limit (degrees)", s => ref s.BallDroopMost, 0f, 120f, 1f);
        Number("BallLower", "Balls: hang lower when soft (cm)", s => ref s.BallLower, 0f, 3f, 0.1f);
        Flag("BallsShrink", "Balls draw in after cumming", s => ref s.BallsShrink);
        Flag("CageSquirt", "Squirt in cages", s => ref s.CageSquirt);
        Choice("CageSquirtStyle", "Squirt in cages: as a", s => ref s.CageSquirtStyle, OptionsWindow.CageSquirtStyles);
        Number("CumTipAlong", "Cum's start: along (cm)", s => ref s.CumTipAlong, -5f, 5f, 0.1f);
        Number("CumTipUp", "Cum's start: down / up (cm)", s => ref s.CumTipUp, -3f, 3f, 0.1f);
        Number("CumTipSide", "Cum's start: left / right (cm)", s => ref s.CumTipSide, -3f, 3f, 0.1f);
        Number("CumTipPitch", "Cum's aim: down / up (degrees)", s => ref s.CumTipPitch, -180f, 180f, 1f);
        Number("CumTipYaw", "Cum's aim: left / right (degrees)", s => ref s.CumTipYaw, -180f, 180f, 1f);
        Number("CumTipAlongF", "Flaccid, cum's start: along (cm)", s => ref s.CumTipAlongF, -5f, 5f, 0.1f);
        Number("CumTipUpF", "Flaccid, cum's start: down / up (cm)", s => ref s.CumTipUpF, -3f, 3f, 0.1f);
        Number("CumTipSideF", "Flaccid, cum's start: left / right (cm)", s => ref s.CumTipSideF, -3f, 3f, 0.1f);
        Number("CumTipPitchF", "Flaccid, cum's aim: down / up (degrees)", s => ref s.CumTipPitchF, -180f, 180f, 1f);
        Number("CumTipYawF", "Flaccid, cum's aim: left / right (degrees)", s => ref s.CumTipYawF, -180f, 180f, 1f);
        Number("DripTipAlong", "Drip after: along (cm)", s => ref s.DripTipAlong, -5f, 5f, 0.1f);
        Number("DripTipUp", "Drip after: down / up (cm)", s => ref s.DripTipUp, -3f, 3f, 0.1f);
        Number("DripTipSide", "Drip after: left / right (cm)", s => ref s.DripTipSide, -3f, 3f, 0.1f);
        Flag("KnotOn", "Knot", s => ref s.KnotOn);
        Number("KnotAtCm", "Knot: from the base (cm)", s => ref s.KnotAtCm, 0f, 40f, 0.1f);
        Number("KnotGiveCm", "Knot: pops in after (cm)", s => ref s.KnotGiveCm, 0.5f, 10f, 0.1f);

        group = "Pussy and anus";
        list.Add(IpcFlag<Settings>(group, "iHavePussy", "It has a pussy", s => s.IHavePussy, (s, v) => { s.IHavePussy = v; if(v) s.IHavePenis = false; }));
        Flag("PussyOpens", "Pussy opens", s => ref s.PussyOpens);
        Number("PussyStrength", "Pussy opens: how much", s => ref s.PussyStrength, 0f, 2f);
        Flag("PussyGapes", "Pussy stays open after", s => ref s.PussyGapes);
        Flag("ButtholeOpens", "Anus opens", s => ref s.ButtholeOpens);
        Number("ButtholeStrength", "Anus opens: how much", s => ref s.ButtholeStrength, 0f, 2f);
        Flag("ButtholeGapes", "Anus stays open after", s => ref s.ButtholeGapes);

        group = "Spots";
        // (left / up / forward in the body's own directions, metres; At and Way: clicked on the body in Configure Holes)
        foreach(var (which, name) in new[] { (0, "Pussy"), (1, "Anus"), (2, "Mouth") }) {
            var key = IpcSpotKeys[which];
            void Spot(string part, string label, float most, Func<DpsHole, float> get, Action<DpsHole, float> set, float least = float.NaN) =>
                list.Add(IpcNumber<Settings>(group, key + part, $"{name}: {label}", float.IsNaN(least) ? -most : least, most, 0.001f, s => get(HoleIn(s, which)), (s, v) => set(HoleIn(s, which), v)));
            Spot("InOut", "further in / out (m)", 0.05f, h => h.InOut, (h, v) => h.InOut = v);
            Spot("StartLeft", "start left / right (m)", 0.05f, h => h.StartBy.X, (h, v) => h.StartBy.X = v);
            Spot("StartUp", "start up / down (m)", 0.05f, h => h.StartBy.Y, (h, v) => h.StartBy.Y = v);
            Spot("StartForward", "start forward / back (m)", 0.05f, h => h.StartBy.Z, (h, v) => h.StartBy.Z = v);
            Spot("MidAlong", "middle point, how far along", 0.95f, h => h.MidAlong, (h, v) => h.MidAlong = v, 0.05f);
            Spot("MidLeft", "middle point left / right (m)", IpcMidMost.X, h => h.Mid.X, (h, v) => h.Mid.X = v);
            Spot("MidUp", "middle point up / down (m)", IpcMidMost.Y, h => h.Mid.Y, (h, v) => h.Mid.Y = v);
            Spot("MidForward", "middle point forward / back (m)", IpcMidMost.Z, h => h.Mid.Z, (h, v) => h.Mid.Z = v);
            Spot("InsideLeft", "inside point left / right (m)", IpcInsideMost.X, h => h.Inside.X, (h, v) => h.Inside.X = v);
            Spot("InsideUp", "inside point up / down (m)", IpcInsideMost.Y, h => h.Inside.Y, (h, v) => h.Inside.Y = v);
            Spot("InsideForward", "inside point forward / back (m)", IpcInsideMost.Z, h => h.Inside.Z, (h, v) => h.Inside.Z = v);
        }

        group = "Blowjob";
        Flag("OralBob", "Head bobs", s => ref s.OralBob);
        Number("OralBobSpeed", "Bobs a minute", s => ref s.OralBobSpeed, 10f, 120f, 1f);
        Range("OralBobFrom", "OralBobTo", "Bobs from (share of the shaft)", "Bobs to (share of the shaft)", s => ref s.OralBobFrom, s => ref s.OralBobTo, 0.02f, 0.95f, 0.02f);
        Flag("MouthOpens", "Mouth opens", s => ref s.MouthOpens);
        Number("MouthJaw", "Mouth opens: jaw (degrees)", s => ref s.MouthJaw, 4.5f, 36f, 0.1f);
        Flag("ThroatOn", "Throat bulge", s => ref s.ThroatOn);
        Number("ThroatStrength", "Throat bulge: strength", s => ref s.ThroatStrength, 0f, 3f);
        Range("ThroatDepthFrom", "ThroatDepthTo", "Throat bulge: from this deep (m)", "Throat bulge: to this deep (m)", s => ref s.ThroatDepthFrom, s => ref s.ThroatDepthTo, 0f, ThroatDeepest, 0.01f);
        Flag("BjSucks", "Sucking sounds", s => ref s.BjSucks);
        Choice("BjSuckSound", "Sucking sound", s => ref s.BjSuckSound, BjSuckNames);
        Number("BjVolume", "Sucking volume", s => ref s.BjVolume, 0f, 2f);
        Flag("BjGags", "Gagging sounds", s => ref s.BjGags);
        Choice("BjGagSound", "Gagging sound", s => ref s.BjGagSound, BjGagNames);
        Number("BjGagVolume", "Gagging volume", s => ref s.BjGagVolume, 0f, 2f);

        group = "Licking";
        Flag("OralLick", "Licks", s => ref s.OralLick);
        Number("OralLickSpeed", "Licks a minute", s => ref s.OralLickSpeed, 10f, 150f, 1f);
        Number("OralLickLength", "Lick length (m)", s => ref s.OralLickLength, 0.01f, 0.1f);
        Flag("OralTongue", "Tongue out", s => ref s.OralTongue);
        Number("OralLickVolume", "Lick volume", s => ref s.OralLickVolume, 0f, 2f);
        Number("OralLickGap", "Distance, pussy (cm)", s => ref s.OralLickGap, -20f, 20f, 0.1f);
        Number("OralRimGap", "Distance, anus (cm)", s => ref s.OralRimGap, -20f, 20f, 0.1f);

        group = "Titjob";
        Number("TitsMove", "Breast movement", s => ref s.TitsMove, 0f, 2f);
        Flag("TitsMirror", "Mirror tits", s => ref s.TitsMirror);
        Number("TitsBob", "Body bob", s => ref s.TitsBob, 0f, 3f);
        Number("TitsDepth", "Titjob depth (m)", s => ref s.TitsDepth, -0.1f, 0.04f, 0.001f);

        for(var h = 0; h < 2; h++) {
            var side = h;
            var hand = side == 0 ? "Left" : "Right";
            group = hand + " hand";
            void Hand(string part, string label, float min, float max, float step, Func<HandStroke, float> get, Action<HandStroke, float> set) =>
                list.Add(IpcNumber<Settings>(group, Key(hand) + "Hand" + part, $"{hand} hand: {label}", min, max, step, s => get(HandStrokesIn(s)[side]), (s, v) => set(HandStrokesIn(s)[side], v)));
            void HandChoice(string part, string label, string[] names, Func<HandStroke, int> get, Action<HandStroke, int> set) =>
                list.Add(IpcChoice<Settings>(group, Key(hand) + "Hand" + part, $"{hand} hand: {label}", names, s => get(HandStrokesIn(s)[side]), (s, v) => set(HandStrokesIn(s)[side], v)));
            Hand("Speed", "strokes a minute", 10f, 240f, 1f, x => x.Speed, (x, v) => x.Speed = v);
            Hand("Amount", "how much of it", 0.1f, 1f, 0.01f, x => x.Amount, (x, v) => x.Amount = v);
            HandChoice("Motion", "on a penis", HandMotionNames, x => x.Motion, (x, v) => x.Motion = v);
            HandChoice("From", "grip from", HandStrokeFroms, x => x.From, (x, v) => x.From = v);
            HandChoice("Thumb", "thumb toward", HandThumbWays, x => x.Thumb, (x, v) => x.Thumb = v);
            Hand("Left", "stroking, left / right (m)", -HandEditReach, HandEditReach, 0.001f, x => x.Left, (x, v) => x.Left = v);
            Hand("Up", "stroking, up / down (m)", -HandEditReach, HandEditReach, 0.001f, x => x.Up, (x, v) => x.Up = v);
            Hand("Thick", "stroking, thickness (m)", -0.02f, HandEditThick, 0.001f, x => x.Thick, (x, v) => x.Thick = v);
            Hand("FingerLeft", "fingering, left / right (m)", -HandEditReach, HandEditReach, 0.001f, x => x.FingerLeft, (x, v) => x.FingerLeft = v);
            Hand("FingerHigh", "fingering, up / down (m)", -HandEditReach, HandEditReach, 0.001f, x => x.FingerHigh, (x, v) => x.FingerHigh = v);
            Hand("FingerForward", "fingering, forward / back (m)", -HandEditReach, HandEditReach, 0.001f, x => x.FingerForward, (x, v) => x.FingerForward = v);
            Hand("PatSpeed", "taps a minute", 20f, 200f, 1f, x => x.PatSpeed, (x, v) => x.PatSpeed = v);
            Hand("PatStrength", "tapping, how hard", 0.1f, 1f, 0.01f, x => x.PatStrength, (x, v) => x.PatStrength = v);
            Hand("PatLeft", "tapping, left / right (m)", -HandEditReach, HandEditReach, 0.001f, x => x.PatLeft, (x, v) => x.PatLeft = v);
            Hand("PatUp", "tapping, up / down (m)", -HandEditReach, HandEditReach, 0.001f, x => x.PatUp, (x, v) => x.PatUp = v);
            Hand("PatForward", "tapping, forward / back (m)", -HandEditReach, HandEditReach, 0.001f, x => x.PatForward, (x, v) => x.PatForward = v);
            Hand("PatTurn", "tapping, turn (degrees)", -HandEditTurn, HandEditTurn, 1f, x => x.PatTurn, (x, v) => x.PatTurn = v);
            Hand("PatTilt", "tapping, tilt (degrees)", -HandEditTurn, HandEditTurn, 1f, x => x.PatTilt, (x, v) => x.PatTilt = v);
            Hand("PatRoll", "tapping, roll (degrees)", -HandEditTurn, HandEditTurn, 1f, x => x.PatRoll, (x, v) => x.PatRoll = v);
        }

        group = "Faces";
        Flag("FacesOn", "Reactive faces", s => ref s.FacesOn);
        Number("FaceStrength", "Faces: strength", s => ref s.FaceStrength, 0f, 1.5f);
        // (a face kept by its id - picked by its place in the list, the first: by itself. Some bring the tongue out with them)
        void Face(string name, string label, WholeOf style, FlagOf tongue) => list.Add(IpcChoice<Settings>(group, Key(name), label, ExprStyleNames,
            s => ReactiveStyle(style(s)) is { } now ? Array.FindIndex(ExprStyles, e => e.Id == now.Id) + 1 : 0, (s, v) => PickFaceStyle(v == 0 ? 0 : ExprStyles[v - 1].Id, ref style(s), ref tongue(s))));
        Face("FaceGiverStyle", "Giving: face", s => ref s.FaceGiverStyle, s => ref s.FaceGiverTongue);
        Flag("FaceGiverTongue", "Giving: tongue", s => ref s.FaceGiverTongue);
        Face("FaceStyle", "Receiving: face", s => ref s.FaceStyle, s => ref s.FaceTongue);
        Flag("FaceTongue", "Receiving: tongue", s => ref s.FaceTongue);
        Number("FaceTongueLift", "Tongue up / down (degrees)", s => ref s.FaceTongueLift, -TongueLiftMost, TongueLiftMost, 1f);
        Number("FaceTongueSide", "Tongue left / right (degrees)", s => ref s.FaceTongueSide, -TongueLiftMost, TongueLiftMost, 1f);
        Flag("FaceDrool", "Drool", s => ref s.FaceDrool);

        group = "Moans";
        Flag("MoanOn", "Moans", s => ref s.MoanOn);
        Choice("MoanGender", "Voice", s => ref s.MoanGender, Voices.MoanGenderNames);
        Choice("MoanVoice", "Female voice", s => ref s.MoanVoice, Voices.MoanNames[..Voices.MoanFemaleCount]);
        Choice("MoanVoiceMale", "Male voice", s => ref s.MoanVoiceMale, Voices.MoanNames[Voices.MoanFemaleCount..]);
        Number("MoanVolume", "Moan volume", s => ref s.MoanVolume, 0f, 2f);
        Number("MoanRate", "Moans: how often", s => ref s.MoanRate, 0.1f, 2f);

        group = "Impacts";
        Flag("PlapOn", "Plaps", s => ref s.PlapOn);
        Choice("PlapSound", "Plap sound", s => ref s.PlapSound, Plaps.PlapNames);
        Number("PlapBoost", "Plap volume", s => ref s.PlapBoost, 0f, 2f);
        Flag("RoomEcho", "Room echo", s => ref s.RoomEcho);
        Flag("ReactOn", "Body reacts to impacts", s => ref s.ReactOn);
        Number("ReactStrength", "Body reacts: strength", s => ref s.ReactStrength, 0f, 3f);

        group = "Jiggle";
        for(var j = 0; j < JiggleNames.Length; j++) {
            var part = j;
            var name = JiggleNames[part];
            list.Add(IpcFlag<Settings>(group, $"jiggle{name}", $"{name} jiggle", s => { JiggleSettings(s); return s.JiggleOn[part]; }, (s, v) => { JiggleSettings(s); s.JiggleOn[part] = v; }));
            list.Add(IpcNumber<Settings>(group, $"jiggle{name}Strength", $"{name} jiggle: strength", 0f, JiggleMostOf(part), 0.01f, s => { JiggleSettings(s); return s.JiggleStrength[part]; }, (s, v) => { JiggleSettings(s); s.JiggleStrength[part] = v; }));
            // (the belly's has no style)
            if(part != JiggleBelly) list.Add(IpcChoice<Settings>(group, $"jiggle{name}Style", $"{name} jiggle: style", JiggleStyleNames, s => JigglePartStyles(s)[part], (s, v) => JigglePartStyles(s)[part] = v));
        }
        Range("BellyDepthFrom", "BellyDepthTo", "Belly bulge: from this deep (m)", "Belly bulge: to this deep (m)", s => ref s.BellyDepthFrom, s => ref s.BellyDepthTo, 0f, BellyDeepest, 0.01f);

        group = "Loose limbs";
        Choice("DangleStyle", "Loose limbs: style", s => ref s.DangleStyle, Array.ConvertAll(LooseStyles, s => s.Name));
        foreach(var (name, bit) in new[] { ("Head", LooseHead), ("Torso", LooseTorso), ("Hips", LooseHips), ("Arms", LooseArms), ("Hands", LooseHands), ("Fingers", LooseFingers), ("Legs", LooseLegs), ("Feet", LooseFeet), ("Tail", LooseTail), ("Penis", LoosePenis) }) {
            var slot = System.Numerics.BitOperations.TrailingZeroCount(bit);
            list.Add(IpcFlag<Settings>(group, $"dangle{name}", $"{name} loose", s => (s.DangleParts & bit) != 0, (s, v) => s.DangleParts = v ? s.DangleParts | bit : s.DangleParts & ~bit));
            list.Add(IpcNumber<Settings>(group, $"dangle{name}Strength", $"{name} loose: strength", 0f, 2f, 0.01f, s => DangleStrengths(s)[slot], (s, v) => DangleStrengths(s)[slot] = v));
            if((bit & LooseSided) == 0) continue;
            list.Add(IpcFlag<Settings>(group, $"dangle{name}Left", $"{name} loose: the left", s => (s.DangleNoLeft & bit) == 0, (s, v) => s.DangleNoLeft = v ? s.DangleNoLeft & ~bit : s.DangleNoLeft | bit));
            list.Add(IpcFlag<Settings>(group, $"dangle{name}Right", $"{name} loose: the right", s => (s.DangleNoRight & bit) == 0, (s, v) => s.DangleNoRight = v ? s.DangleNoRight & ~bit : s.DangleNoRight | bit));
        }

        group = "Cum";
        list.Add(IpcNumber<Settings>(group, "cumColorR", "Colour: red", 0f, 1f, 0.01f, s => s.CumColor.X, (s, v) => s.CumColor.X = v));
        list.Add(IpcNumber<Settings>(group, "cumColorG", "Colour: green", 0f, 1f, 0.01f, s => s.CumColor.Y, (s, v) => s.CumColor.Y = v));
        list.Add(IpcNumber<Settings>(group, "cumColorB", "Colour: blue", 0f, 1f, 0.01f, s => s.CumColor.Z, (s, v) => s.CumColor.Z = v));
        list.Add(IpcChoice<Settings>(group, "cumDroplets", "Style", OptionsWindow.CumStyleNames, s => s.CumDroplets ? 1 : 0, (s, v) => s.CumDroplets = v == 1));
        list.Add(IpcChoice<Settings>(group, "cumSplats", "Shape", OptionsWindow.CumShapeNames, s => s.CumSplats ? 1 : 0, (s, v) => s.CumSplats = v == 1));
        Number("CumThickness", "Thickness", s => ref s.CumThickness, 0.4f, 2f);
        Range("CumRopeThickMin", "CumRopeThickMax", "Ropes: thinnest", "Ropes: thickest", s => ref s.CumRopeThickMin, s => ref s.CumRopeThickMax, 0.3f, 1f, 0f);
        Number("CumAmount", "Amount", s => ref s.CumAmount, 0.25f, 3f);
        Range("CumDistanceMin", "CumDistanceMax", "Distance: nearest", "Distance: furthest", s => ref s.CumDistanceMin, s => ref s.CumDistanceMax, 0.1f, 1.5f, 0f);
        Number("CumSpread", "Spread", s => ref s.CumSpread, 0f, 1f);

        group = "Liquids";
        Flag("MilkDrips", "Drip milk during titjob", s => ref s.MilkDrips);
        Flag("MilkDripsDps", "Drip milk during penetration", s => ref s.MilkDripsDps);
        Flag("LactateOnClimax", "Breast milk squirt climax", s => ref s.LactateOnClimax);
        Number("MilkThickness", "Milk thickness", s => ref s.MilkThickness, 0.3f, 6f);
        Number("MilkAim", "Milk: aim up / down (degrees)", s => ref s.MilkAim, -60f, 60f, 1f);
        Number("MilkAimSide", "Milk: aim left / right (degrees)", s => ref s.MilkAimSide, -60f, 60f, 1f);
        Number("MilkPower", "Milk: power", s => ref s.MilkPower, 0.3f, 2.5f);
        Flag("PussyDrips", "Pussy drip", s => ref s.PussyDrips);
        Flag("SquirtOnClimax", "Pussy squirt climax", s => ref s.SquirtOnClimax);
        Number("SquirtThickness", "Pussy liquid thickness", s => ref s.SquirtThickness, 0.3f, 6f);
        Number("SquirtAim", "Squirt: aim up / down (degrees)", s => ref s.SquirtAim, -60f, 60f, 1f);
        Number("SquirtAimSide", "Squirt: aim left / right (degrees)", s => ref s.SquirtAimSide, -60f, 60f, 1f);
        Number("SquirtPower", "Squirt: power", s => ref s.SquirtPower, 0.3f, 2.5f);
        return list.ToArray();
    }

    private static readonly string[] IpcSpotKeys = { "pussy", "anus", "mouth" };
    private static readonly Vector3 IpcMidMost = new(0.15f, 0.15f, 0.15f), IpcInsideMost = new(0.15f, 0.25f, 0.2f);

    private static readonly string[] HandMotionNames = { "By itself", "Always stroked", "Always tapped" };

    internal static HandStroke[] HandStrokesIn(Settings s) {
        if(s.HandStrokes is not { Length: 2 } || s.HandStrokes[0] == null || s.HandStrokes[1] == null)
            s.HandStrokes = new[] { s.HandStrokes?.ElementAtOrDefault(0) ?? new HandStroke(), s.HandStrokes?.ElementAtOrDefault(1) ?? new HandStroke() };
        return s.HandStrokes;
    }

    // ---------------------------------------------------------------- a link's options

    private static readonly IpcField<IpcLink>[] IpcNoFields = Array.Empty<IpcField<IpcLink>>();
    private IpcField<IpcLink>[]? ipcCarryFields, ipcHoldFields, ipcLeashFields, ipcBalloonFields;

    /// <summary>What can be set on a link of that action (its type as the DPS tab's list has it) - as its row's cog there.</summary>
    private IpcField<IpcLink>[] IpcLinkFields(int type) => type switch {
        2 => ipcCarryFields ??= MakeIpcCarryFields(),
        3 => ipcHoldFields ??= new[] { IpcChoice<IpcLink>("Hand hold", "way", "Way", SceneHoldNames, l => SceneHoldPick(l.Doer, l.Other), (l, v) => SceneHoldPickSet(l.Doer, l.Other, v)) },
        4 => ipcLeashFields ??= MakeIpcLeashFields(false),
        5 => ipcBalloonFields ??= MakeIpcLeashFields(true),
        _ => IpcNoFields,
    };

    internal static IpcField<IpcLink>[] MakeIpcCarryFields() {
        const string group = "Carry";
        IpcField<IpcLink> Slide(string key, string label, float most, float step, Func<SceneCarry, float> get, Action<SceneCarry, float> set) =>
            IpcNumber<IpcLink>(group, key, label, -most, most, step, l => get(l.Carry!), (l, v) => set(l.Carry!, v));
        return new[] {
            IpcChoice<IpcLink>(group, "way", "Way", SettingsWindow.CarryOrderNames, l => Math.Max(Array.IndexOf(CarryData.Order, l.Carry!.One.Kind), 0), (l, v) => l.Carry!.One.Kind = CarryData.Order[v]),
            Slide("nudgeLeft", "Left / right (m)", 2f, 0.001f, c => c.Nudge.X, (c, v) => c.Nudge.X = v),
            Slide("nudgeUp", "Up / down (m)", 2f, 0.001f, c => c.Nudge.Y, (c, v) => c.Nudge.Y = v),
            Slide("nudgeForward", "Forward / back (m)", 2f, 0.001f, c => c.Nudge.Z, (c, v) => c.Nudge.Z = v),
            Slide("tip", "Tip fwd / back (degrees)", 180f, 0.2f, c => c.Turn.X, (c, v) => c.Turn.X = v),
            Slide("turn", "Turn (degrees)", 180f, 0.2f, c => c.Turn.Y, (c, v) => c.Turn.Y = v),
            Slide("roll", "Roll (degrees)", 180f, 0.2f, c => c.Turn.Z, (c, v) => c.Turn.Z = v),
        };
    }

    private IpcField<IpcLink>[] MakeIpcLeashFields(bool balloon) {
        var group = balloon ? "Balloon" : "Leash";
        var list = new List<IpcField<IpcLink>> {
            IpcNumber<IpcLink>(group, "length", balloon ? "String length" : "Chain length", 0.1f, 1f, 0.01f, l => l.Line!.Length, (l, v) => l.Line!.Length = v),
            IpcChoice<IpcLink>(group, "hand", "Hand", new[] { "Left hand", "Right hand" }, l => l.Line!.Side, (l, v) => { if(l.Line!.Side != v) { l.Line.Side = v; PoseLeashesChanged(); } }),
        };
        if(!balloon) {
            list.Add(IpcChoice<IpcLink>(group, "look", "Look", IpcLeashLooks, l => IpcLeashLookOf(l.Line!), (l, v) => { if(IpcLeashLookOf(l.Line!) != v) l.Line!.Skin = IpcLeashLook(l.Line.Skin, v); }));
            // (where it's clipped is picked with the mouse, on the one on it: only taken back from here)
            list.Add(IpcFlag<IpcLink>(group, "clipMoved", "Clip on the spot picked (off: back)", l => l.Line!.SpotRest != null, (l, v) => { if(!v) { l.Line!.SpotRest = null; l.Line.SpotOut = 0; } }));
        }
        // (these two: every leash's - kept in your settings)
        list.Add(IpcNumber<IpcLink>(group, "chainScale", balloon ? "String scale, all of them" : "Chain scale, all of them", 0.5f, 2f, 0.01f, _ => mainConfig.LeashChainScale, (_, v) => { mainConfig.LeashChainScale = v; IpcSaveSoon(); }));
        if(!balloon) list.Add(IpcNumber<IpcLink>(group, "clearance", "Keeps off the body, all of them (m)", 0f, 0.5f, 0.01f, _ => mainConfig.LeashClearance, (_, v) => { mainConfig.LeashClearance = v; IpcSaveSoon(); }));
        return list.ToArray();
    }

    // (made when asked for: LeashSkins is another file's static - set up after this file's own)
    private static string[] IpcLeashLooks => ipcLeashLooks ??= Array.ConvertAll(LeashSkins, s => s.Name);
    private static string[]? ipcLeashLooks;
    internal static int IpcLeashLookOf(LeashLine line) => Math.Max(Array.FindIndex(LeashSkins, s => s.Id == SkinPart(line.Skin)), 0);
    /// <summary>That look, on a leash of the type (and with the handle) it had.</summary>
    internal static string IpcLeashLook(string had, int look) => KnownSkin(LookKey(TypePart(had), LeashSkins[look].Id, HandlePart(had)));
}
