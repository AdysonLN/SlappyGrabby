using System;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace GrabbySlappy;

// The shaft's tip as its owner set it up (sent to pairs): the clicked tip (erect, soft), where the fluid comes out and
// which way it shoots (erect, soft), and where the drip hangs off it. Pairs see theirs where they put it.
public sealed partial class Plugin {
    internal sealed record TipSettings(
        bool Set, Vector3 Tip, bool SetF, Vector3 TipF,
        float Along, float Up, float Side, float Pitch, float Yaw,
        float AlongF, float UpF, float SideF, float PitchF, float YawF,
        float DripAlong, float DripUp, float DripSide);

    internal static TipSettings TipSettingsFrom(Settings s) => new(
        s.PenisTipSet, s.PenisTip, s.PenisTipSetF, s.PenisTipF,
        s.CumTipAlong, s.CumTipUp, s.CumTipSide, s.CumTipPitch, s.CumTipYaw,
        s.CumTipAlongF, s.CumTipUpF, s.CumTipSideF, s.CumTipPitchF, s.CumTipYawF,
        s.DripTipAlong, s.DripTipUp, s.DripTipSide);

    /// <summary>A shaft's tip set up: yours - a pair's as they sent it (an actor's own, in GPose). None: not known.</summary>
    private TipSettings? TipSettingsOf(nint actor) {
        if(actor == 0) return null;
        if(MineFor(actor)) return TipSettingsFrom(config);
        return StyleFor(actor)?.Soft.Tip;
    }

    /// <summary>Nothing about that shaft's tip was put anywhere by hand: the tip, and where the cum and the drip start off it, are
    /// as they come (a pair's come rounded) - or nothing's known of it. Which way it shoots can be set and it's still left alone.</summary>
    internal static bool TipLeftAlone(TipSettings? tips, bool flaccid) {
        if(tips == null) return true;
        static bool Same(float a, float b) => MathF.Abs(a - b) < 0.0055f;
        var usual = SettingsDefaults;
        return (flaccid ? !tips.SetF && Same(tips.AlongF, usual.CumTipAlongF) && Same(tips.UpF, usual.CumTipUpF) && Same(tips.SideF, usual.CumTipSideF)
                : Vector3.Distance(tips.Tip, Settings.DefaultPenisTip) < 1e-4f && Same(tips.Along, usual.CumTipAlong) && Same(tips.Up, usual.CumTipUp) && Same(tips.Side, usual.CumTipSide)) &&
            Same(tips.DripAlong, usual.DripTipAlong) && Same(tips.DripUp, usual.DripTipUp) && Same(tips.DripSide, usual.DripTipSide);
    }

    private const float TipOffsetMost = 30f;     // (cm / deg kept to)
    internal const float TipPointMost = 0.3f;     // (the clicked tip: this far from its bone at most, m)

    private void TipState(StringBuilder text, Settings config) {
        if(SelfLalafell) return;
        var t = TipSettingsFrom(config);
        text.Append(CultureInfo.InvariantCulture,
            $",\"tp\":[{(t.Set ? 1 : 0)},{t.Tip.X:0.#####},{t.Tip.Y:0.#####},{t.Tip.Z:0.#####},{(t.SetF ? 1 : 0)},{t.TipF.X:0.#####},{t.TipF.Y:0.#####},{t.TipF.Z:0.#####},{t.Along:0.##},{t.Up:0.##},{t.Side:0.##},{t.Pitch:0.#},{t.Yaw:0.#},{t.AlongF:0.##},{t.UpF:0.##},{t.SideF:0.##},{t.PitchF:0.#},{t.YawF:0.#},{t.DripAlong:0.##},{t.DripUp:0.##},{t.DripSide:0.##}]");
    }

    internal static void ReceiveTip(RemotePlayer remote, JsonElement d) {
        remote.Soft.Tip = null;
        if(!d.TryGetProperty("tp", out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 21) return;
        var n = new float[21];
        for(var i = 0; i < 21; i++)
            if(a[i].ValueKind != JsonValueKind.Number || !a[i].TryGetSingle(out n[i]) || !float.IsFinite(n[i])) return;
        static float O(float v) => Math.Clamp(v, -TipOffsetMost, TipOffsetMost);
        static float A(float v) => Math.Clamp(v, -90f, 90f);
        static Vector3 P(float x, float y, float z) {
            var v = new Vector3(x, y, z);
            return v.Length() > TipPointMost ? Vector3.Normalize(v) * TipPointMost : v;
        }
        remote.Soft.Tip = new TipSettings(
            n[0] > 0.5f, P(n[1], n[2], n[3]), n[4] > 0.5f, P(n[5], n[6], n[7]),
            O(n[8]), O(n[9]), O(n[10]), A(n[11]), A(n[12]),
            O(n[13]), O(n[14]), O(n[15]), A(n[16]), A(n[17]),
            O(n[18]), O(n[19]), O(n[20]));
    }
}
