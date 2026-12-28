using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using SlappyProps;

using static GrabbySlappy.CardTables;

using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// The race's big letters, and the signs made of them: which lap, which place, how long and how long at best, the count at the start, the finish. (RaceLetters.cs: the letters themselves)
internal sealed partial class Races {
    internal readonly record struct Toon(Vector3 Top, Vector3 Low);
    internal static readonly Toon ToonRed = new(new(1, .45f, .27f), new(.88f, .15f, .12f)), ToonGold = new(new(1, .91f, .35f), new(1, .60f, .09f)), ToonLime = new(new(.76f, 1, .30f), new(.35f, .82f, .16f)), ToonSky = new(new(.50f, .86f, 1), new(.18f, .54f, .95f)), ToonOrange = new(new(1, .76f, .26f), new(.97f, .46f, .08f)), ToonWhite = new(new(1, 1, 1), new(.80f, .87f, .98f));
    internal const float ToonGap = .055f, ToonSpace = .34f; internal static readonly float ToonDigit = ToonDigits();
    internal static float ToonDigits() { var most = 0f; for(var i = 0; i < 10; i++) most = MathF.Max(most, RaceLetters.Ends[i].To - RaceLetters.Ends[i].From); return most; }
    /// <summary>How wide that is, that high. (even: every number as wide as the widest, so a clock doesn't shake)</summary>
    internal static float ToonWide(string text, float high, bool even = false) { var x = 0f; foreach(var c in text) x += c == ' ' ? ToonSpace : RaceLetters.All.IndexOf(c) is >= 0 and var i ? (even && i < 10 ? ToonDigit : RaceLetters.Ends[i].To - RaceLetters.Ends[i].From) + ToonGap : 0; return (x - ToonGap) * high; }
    internal static bool ToonCan(string text) { foreach(var c in text) if(c != ' ' && RaceLetters.All.IndexOf(c) < 0) return false; return text.Length > 0; }
    /// <summary>In big letters. at: its middle up and down; side: -1 begins there, 0 its middle's there, 1 ends there. moves: each letter somewhere else, bigger, turned (letters' heights, radians).</summary>
    internal static void ToonText(ImDrawListPtr draw, string text, Vector2 at, float high, Toon ink, float a, int side = 0, bool even = false, Func<int, (Vector2 By, float Size, float Turn)>? moves = null) {
        if(a <= .004f || high < 1) return; var pick = high <= 34 ? 32 : high <= 70 ? 64 : 128; var wide = ToonWide(text, high, even); var from = at.X - (side < 0 ? 0 : side > 0 ? wide : wide / 2); var many = RaceLetters.All.Length; draw.PushTextureID(BubblePicture("toon", pick));
        for(var layer = -1; layer < 3; layer++) {
            var x = from; for(var n = 0; n < text.Length; n++) {
                if(text[n] == ' ') { x += ToonSpace * high; continue; } var i = RaceLetters.All.IndexOf(text[n]); if(i < 0) continue; var (l, r) = RaceLetters.Ends[i]; var own = (r - l) * high; var takes = even && i < 10 ? ToonDigit * high : own; var mid = new Vector2(x + takes / 2, at.Y); x += takes + ToonGap * high;
                var (by, size, turn) = moves?.Invoke(n) ?? (Vector2.Zero, 1, 0); if(size <= .01f) continue; mid += by * high; if(layer < 0) mid.Y += .075f * high; var (sn, cs) = MathF.SinCos(turn); var h = high * size;
                // (its place on the sheet; the letter's own middle is where it's turned and grown about)
                float x0 = -(l + r) / 2 * h, x1 = x0 + RaceLetters.Wide * h, y1 = RaceLetters.High / 2 * h, y0 = -y1; var cell = Math.Max(layer, 0) * many + i; float u0 = cell % RaceLetters.Across / (float)RaceLetters.Across, v0 = cell / RaceLetters.Across / (float)RaceLetters.Down, u1 = u0 + 1f / RaceLetters.Across, v1 = v0 + 1f / RaceLetters.Down;
                Vector3 top = layer < 1 ? new(.075f, .05f, .14f) : layer == 1 ? ink.Top : Vector3.One, low = layer < 1 ? top : layer == 1 ? ink.Low : Vector3.One; var alpha = layer < 0 ? .80f * a : a; uint c0 = ImGui.GetColorU32(new Vector4(top, alpha)), c1 = ImGui.GetColorU32(new Vector4(low, alpha));
                Vector2 P(float px, float py) => mid + new Vector2(px * cs - py * sn, px * sn + py * cs); var b = draw.VtxCurrentIdx; draw.PrimReserve(6, 4); draw.PrimWriteIdx((ushort)b); draw.PrimWriteIdx((ushort)(b + 1)); draw.PrimWriteIdx((ushort)(b + 2)); draw.PrimWriteIdx((ushort)b); draw.PrimWriteIdx((ushort)(b + 2)); draw.PrimWriteIdx((ushort)(b + 3));
                draw.PrimWriteVtx(P(x0, y0), new(u0, v0), c0); draw.PrimWriteVtx(P(x1, y0), new(u1, v0), c0); draw.PrimWriteVtx(P(x1, y1), new(u1, v1), c1); draw.PrimWriteVtx(P(x0, y1), new(u0, v1), c1);
            }
        }
        draw.PopTextureID();
    }
    /// <summary>Into its place with a bounce: 0 not there yet, a bit over, 1.</summary>
    internal static float ToonPops(float t) => t <= 0 ? 0 : t >= 1 ? 1 : 1 + 2.7f * MathF.Pow(t - 1, 3) + 1.7f * MathF.Pow(t - 1, 2);
    /// <summary>Something said in small letters, on a dark back so that it's read on any road.</summary>
    internal static void RaceSaid(ImDrawListPtr draw, string text, Vector2 at, float size, Vector4 ink, float a) { var half = new Vector2(BubbleWide(text, size) / 2 + size * .85f, size * .92f); draw.AddRectFilled(at - half, at + half, ImGui.GetColorU32(new Vector4(.05f, .045f, .10f, .66f * a)), half.Y); RaceText_(draw, text, at, size, ink with { W = ink.W * a }); }
    internal static string RaceClock(double t) => $"{(int)(t / 60)}:{(t % 60).ToString("00.00", System.Globalization.CultureInfo.InvariantCulture)}";

    // ---- the best you've done: on that track, that many laps, that fast
    internal static string RaceBestKey(RaceWorld w) => $"{w.Track.Name}:{w.Told.Laps}:{w.Told.Speed}";
    private int raceDoneRace = -1; private double raceDoneSince = -99; private bool raceNewBest; private double raceBestWas = -1;
    private void RaceFinishes(RaceWorld w, double now) {
        var g = w.Told; if(w.Mine < 0 || !w.Karts[w.Mine].Done) { if(g.Phase == RacePhase.Races) raceDoneRace = -1; return; } if(raceDoneRace == g.Race) return; raceDoneRace = g.Race; raceDoneSince = now; var took = w.Karts[w.Mine].DoneAt; var all = config.RpRaceBests ??= new(); var key = RaceBestKey(w);
        raceBestWas = all.TryGetValue(key, out var had) ? had : -1; raceNewBest = took > 1 && (raceBestWas < 0 || took < raceBestWas - .004); if(raceNewBest) { all[key] = (float)took; Save(); }
    }

    // ---- the signs
    private int racePlaceWas; private double racePlaceAt = -9;
    private void RaceTopSigns(ImDrawListPtr draw, RaceWorld w, int place, int many, double clock, double now, Vector2 vp, Vector2 vs, float k, float a) {
        var g = w.Told; var mine = w.Karts[w.Mine]; var high = MathF.Max(25 * k, vs.Y * .037f); var top = vp.Y + 24 * k + high / 2; var lap = Math.Clamp((mine.Car?.Lap ?? 0) + 1, 1, g.Laps);
        ToonText(draw, $"LAP {lap}/{g.Laps}", new(vp.X + 30 * k, top), high, ToonLime, a, -1);
        // which place: it jumps as it changes
        if(place != racePlaceWas) (racePlaceWas, racePlaceAt) = (place, now); var fresh = (float)(now - racePlaceAt) / .45f; var big = MathF.Max(66 * k, vs.Y * .128f) * (fresh is >= 0 and < 1 ? .55f + .45f * ToonPops(fresh) : 1); var said = RaceNth(place); var digits = said[..^2]; var end = said[^2..].ToUpperInvariant(); var mid = new Vector2(vp.X + vs.X / 2, vp.Y + 20 * k + MathF.Max(66 * k, vs.Y * .128f) / 2); var wide = ToonWide(digits, big); var small = big * .34f; var all = wide + small * .25f + ToonWide(end, small); var x = mid.X - all / 2;
        ToonText(draw, digits, new(x, mid.Y), big, place == 1 ? ToonGold : ToonRed, a, -1); ToonText(draw, end, new(x + wide + small * .25f, mid.Y - big / 2 + small / 2), small, ToonSky, a, -1);
        // how long, how long at best
        var time = mine.Done ? mine.DoneAt : Math.Max(0, clock - g.Start); var right = vp.X + vs.X - 30 * k; ToonText(draw, RaceClock(time), new(right, top), high, ToonGold, a, 1, true); var best = config.RpRaceBests?.TryGetValue(RaceBestKey(w), out var b) == true ? b : -1; var less = high * .70f; ToonText(draw, "BEST " + (best > 0 ? RaceClock(best) : "-:--.--"), new(right, top + high / 2 + 12 * k + less / 2), less, ToonRed, a, 1, true);
    }
    /// <summary>Three, two, one: as big as there's room for.</summary>
    internal static void RaceCounts(ImDrawListPtr draw, float left, Vector2 mid, Vector2 vs, double now) {
        if(left is >= 3.2f or <= -1.15f) return; var high = vs.Y * .25f; if(left > 0) { var n = (int)MathF.Ceiling(left / 1.06f); if(n > 3) return; var gone = 1 - (left / 1.06f - (n - 1)); var size = gone < .22f ? 2.1f - 1.1f * ToonPops(gone / .22f) : 1 - .10f * (gone - .22f); var a = Math.Clamp(MathF.Min(gone * 9, (1 - gone) * 6), 0, 1); ToonText(draw, n.ToString(), mid, high * size, n == 3 ? ToonRed : n == 2 ? ToonOrange : ToonGold, a, 0, false, _ => (Vector2.Zero, 1, -.20f * MathF.Max(0, 1 - gone / .22f))); return; }
        var t = -left; var fade = Math.Clamp((1.15f - t) * 4, 0, 1); ToonText(draw, "GO!", mid, high * 1.12f, ToonLime, fade, 0, false, i => { var own = (t - i * .045f) / .26f; return (new Vector2(0, -.10f * MathF.Abs(MathF.Sin(t * 9 + i * .7f)) * MathF.Max(0, 1 - t)), ToonPops(own) * (1 + .25f * MathF.Max(0, t - .85f)), .07f * MathF.Sin(t * 11 + i)); });
    }
    /// <summary>Over the line: one letter after the other, then off again. Under it how you came in, under that whether it's your best.</summary>
    private void RaceFinishSign(ImDrawListPtr draw, RaceWorld w, double now, Vector2 vp, Vector2 vs, float k) {
        const float stays = 3.1f; var t = (float)(now - raceDoneSince); if(raceDoneRace != w.Told.Race || t is < 0 or > stays) return; var high = vs.Y * .175f; high *= MathF.Min(1, vs.X * .66f / ToonWide("FINISH!", high)); var fade = Math.Clamp((stays - t) * 3.5f, 0, 1); var mid = new Vector2(vp.X + vs.X / 2, vp.Y + vs.Y * .36f);
        // (up as it goes, all of it a little up to the right)
        ToonText(draw, "FINISH!", mid - new Vector2(0, (1 - fade) * high * .4f), high, ToonGold, fade, 0, false, i => { var own = (t - i * .055f) / .34f; var in_ = ToonPops(own); return (new Vector2(0, -(i - 3) * .055f - MathF.Max(0, 1 - own) * 1.1f - .07f * MathF.Max(0, MathF.Sin(t * 5.5f - i * .55f)) * (own >= 1 ? 1 : 0)), in_, -.05f + .035f * MathF.Sin(t * 4 + i)); });
        var low = high * .92f; if(w.Told.All > 1 && w.Place(w.Mine) is > 0 and var place) { ToonText(draw, place == 1 ? "YOU WIN!" : $"{RaceNth(place).ToUpperInvariant()} PLACE!", mid + new Vector2(0, low), high * .40f * ToonPops((t - .45f) / .3f), place == 1 ? ToonGold : ToonSky, fade); low += high * .50f; }
        if(raceNewBest && raceBestWas > 0) ToonText(draw, "NEW BEST!", mid + new Vector2(0, low), high * .34f * ToonPops((t - .8f) / .3f), ToonLime, fade);
    }
}
