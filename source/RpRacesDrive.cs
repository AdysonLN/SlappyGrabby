using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using SlappyProps;

using static GrabbySlappy.CardTables;

using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// The screen while you drive: what you've got and the tank a bit to the side of your kart, a ring round them that closes in when it's time to press something, the rest at the edges - all of it within the middle sixteen by nine.
internal sealed partial class Races {
    internal bool RacePodiumShown(RaceLive live) => racePodiumSkipped != live.World.Race && RacePodiumAge(live) is >= 0 and < RacePodiumFor;
    private float raceTank, raceTankLit; private readonly double[] raceGotAt = { -9, -9 }; private readonly RaceThing[] raceGot = new RaceThing[2];

    /// <summary>A ring that closes in on where it's to be pressed. left: seconds yet; best, good: how near is near enough; says: what to press.</summary>
    private void RaceTimes(ImDrawListPtr draw, Vector2 at, float r, float left, float best, float good, string says, float k, float a, float from) {
        if(left > from || left < -good) return; var now_ = MathF.Abs(left) <= best; var near = MathF.Abs(left) <= good; var ink = now_ ? RaceGreen : near ? RaceWarm : new Vector4(1, 1, 1, 1); a *= Math.Clamp((from - left) * 4, 0, 1);
        // (the band it has to be in, then the ring itself)
        draw.AddCircle(at, r, ImGui.GetColorU32(RaceGreen with { W = .30f * a }), 72, 9 * k); draw.AddCircle(at, r, ImGui.GetColorU32(new Vector4(1, 1, 1, .55f * a)), 72, 1.6f * k); var big = r + MathF.Max(0, left) * 66 * k; draw.AddCircle(at, big, ImGui.GetColorU32(ink with { W = .95f * a }), 72, (now_ ? 6 : 3.6f) * k); if(now_) draw.AddCircleFilled(at, r, ImGui.GetColorU32(RaceGreen with { W = .13f * a }), 60);
        ToonText(draw, says, at + new Vector2(r + 16 * k, 0), (now_ ? 28 : 21) * k, now_ ? ToonLime : near ? ToonGold : ToonWhite, a, -1);
    }
    /// <summary>One of your two places for things: what's in it, the key for it.</summary>
    private void RaceSlot(ImDrawListPtr draw, RaceWorld w, int which, Vector2 at, float r, string key, double now, float k, float a) {
        var rolls = w.Roll[which] > 0; var shows = rolls ? (RaceThing)(1 + (int)(now * 14 + which * 2) % 5) : w.Got[which]; if(shows != raceGot[which] && !rolls) { raceGot[which] = shows; raceGotAt[which] = now; } var fresh = (float)Math.Clamp((now - raceGotAt[which]) * 5, 0, 1); var there = shows != RaceThing.None; if(there && !rolls) r *= 1 + .16f * MathF.Sin(MathF.PI * fresh);
        PoolGlassRound(draw, at, r, a * (there ? 1.25f : .60f)); if(there) RacePicture(draw, shows, at + new Vector2(0, rolls ? MathF.Sin((float)(now % 100) * 44) * 3 * k : 0), r * 1.72f, a);
        var tag = at + new Vector2(-r * .74f, r * .74f); GamePanels.Keys(draw, key, tag - new Vector2(9 * k, 0), 12 * k, a * (there ? 1 : .7f));
    }

    private static readonly GameView raceMapView = new("race", stays: true);   // (where it is is where it stays)
    private void RaceDuring(ImDrawListPtr draw, ImGuiViewportPtr view, RaceLive live, RpItem item, float k, float dt) {
        var w = live.World; var g = w.Told; var now = RaceNow; var clock = w.Clock(now); var mine = w.Karts[w.Mine]; var order = w.Order(); var place = Array.IndexOf(order, w.Mine) + 1; var a = SmoothStep(raceIn); var over = g.Phase == RacePhase.Over; var (vp, vs) = GameHub.GameArea(view.Pos, view.Size); var mid = vp + vs / 2;
        RaceFinishes(w, now); if(RacePodiumShown(live)) { RaceOnPodium(draw, view, live, item, k, a); if(RaceLeaves(draw, vp, vs, k, a)) RaceLeave(); return; }
        // pushed along: the edges rush by
        var rush = MathF.Max(raceCamWide * .9f, Math.Clamp((raceCamFast - .82f) * 1.1f, 0, .22f)); if(rush > .03f) for(var i = 0; i < 34; i++) { var life = (float)((now * 2.6 + i * .381966) % 1); var ang = i * 2.39996f; var dir = new Vector2(MathF.Cos(ang) * view.Size.X * .62f, MathF.Sin(ang) * view.Size.Y * .66f); var c = view.Pos + view.Size / 2; Vector2 p0 = c + dir * (.62f + .34f * life), p1 = c + dir * (.74f + .42f * life); draw.AddLine(p0, p1, ImGui.GetColorU32((mine.Burns ? RaceBlue : new Vector4(1, 1, 1, 1)) with { W = .40f * rush * MathF.Sin(MathF.PI * life) }), 2.4f * k); }
        // who's who, over their heads
        for(var i = 0; i < RaceTold.Karts; i++) {
            var kart = w.Karts[i]; if(!kart.In || i == w.Mine || live.Who[i] == 0 || over || !raceEyeOn) continue; var spot = RaceAt(item.P, live.At[i] + new Vector3(0, 0, .25f * kart.Size)); var far = Vector3.Distance(raceEye, spot) * RaceTrack.Big / item.P.Size; if(far < 4f && RaceToScreen(spot, out var name)) RaceText_(draw, RaceNamed(live, i), name, 12 * k, new(1, 1, 1, .9f * a * Math.Clamp((4f - far) * 1.5f, 0, 1)));
        }
        if(over) { RaceDarkens(draw, view, live); if(RaceLeaves(draw, vp, vs, k, a)) RaceLeave(); return; }
        // which lap, which place, how long; a way out (home already: the big one)
        RaceTopSigns(draw, w, Math.Max(1, place), order.Length, clock, now, vp, vs, k, a); if(mine.Done ? RaceLeaves(draw, vp, vs, k, a) : RacePill(draw, "Get out", new(vp.X + 68 * k, vp.Y + vs.Y - 36 * k), 11.5f * k, a, new(1, 1, 1, .85f))) { RaceLeave(); return; }
        // the first few, and you: on a dark back, whatever the road's like behind them
        var rows = order.Take(Math.Min(order.Length, 6)).ToList(); if(place > 6) rows[5] = w.Mine; if(rows.Count > 1) { var low = new Vector2(vp.X + 26 * k, vp.Y + vs.Y * .32f); draw.AddRectFilled(low, low + new Vector2(158 * k, (rows.Count * 23 + 11) * k), ImGui.GetColorU32(new Vector4(.05f, .045f, .10f, .56f * a)), 11 * k); for(var r = 0; r < rows.Count; r++) { var i = rows[r]; var at = low + new Vector2(8 * k, (17 + r * 23) * k); var nth = Array.IndexOf(order, i) + 1; if(i == w.Mine) draw.AddRectFilled(at + new Vector2(-3 * k, -11 * k), at + new Vector2(145 * k, 11 * k), ImGui.GetColorU32(new Vector4(1, 1, 1, .20f * a)), 8 * k); RaceText_(draw, nth.ToString(), at + new Vector2(16 * k, 0), 13.5f * k, i == w.Mine ? RaceWarm with { W = a } : new(1, 1, 1, .95f * a), 1); draw.AddCircleFilled(at + new Vector2(29 * k, 0), 6 * k, ImGui.GetColorU32(RaceInkOf(i, a)), 18); draw.AddCircle(at + new Vector2(29 * k, 0), 6 * k, ImGui.GetColorU32(new Vector4(1, 1, 1, .55f * a)), 18, 1.1f * k); RaceText_(draw, RaceNamed(live, i), at + new Vector2(41 * k, 0), 13 * k, new(1, 1, 1, .97f * a), -1); } }
        { var whole = new Vector2(150, 106) * k; var views = config.RpGameViews ??= new(); var (on, by) = raceMapView.Place(views, vp, vs, whole, vs - new Vector2(172, 128) * k); RaceMap(draw, live, on, whole * by, k * MathF.Sqrt(by), a); if(raceMapView.Pulled(draw, views, vp, vs, whole, on, by, false, k, a, out var onMap)) Save(); raceOver |= onMap; }
        var left_ = (float)(g.Start - clock); var lights = g.Phase == RacePhase.Lights;
        // what you've got, what's in the tank: beside your kart, a little under the middle
        if(!mine.Done && mine.Car is { } car) {
            var hub = new Vector2(mid.X + vs.Y * .235f, vp.Y + vs.Y * .615f); var small = 27 * k; if(g.Things) { RaceSlot(draw, w, 0, hub - new Vector2(31 * k, 6 * k), small, "Q", now, k, a); RaceSlot(draw, w, 1, hub + new Vector2(31 * k, -6 * k), small, "E", now, k, a); }
            // (filling up it's gold, enough for a go and it's blue, lit up as it burns)
            raceTank += (car.Nitro - raceTank) * (1 - MathF.Exp(-dt * 14)); raceTankLit += ((car.Burns ? 1 : 0) - raceTankLit) * (1 - MathF.Exp(-dt * 12)); var bar = hub + new Vector2(-59 * k, 34 * k); var wide = 118 * k; var high = 10 * k; draw.AddRectFilled(bar, bar + new Vector2(wide, high), ImGui.GetColorU32(new Vector4(.04f, .055f, .09f, .72f * a)), high / 2); var can = car.Slide == 0 && (car.Nitro > RaceCar.NitroLeast || car.Burns); var ink = can ? RaceBlue : RaceWarm; if(raceTank > .02f) { draw.AddRectFilled(bar + new Vector2(1.5f, 1.5f) * k, bar + new Vector2(MathF.Max(high, wide * raceTank) - 1.5f * k, high - 1.5f * k), ImGui.GetColorU32(Vector4.Lerp(ink, new(1, 1, 1, 1), .35f * raceTankLit * (.6f + .4f * MathF.Sin((float)(now % 100) * 30))) with { W = a }), high / 2); }
            draw.AddRect(bar, bar + new Vector2(wide, high), ImGui.GetColorU32(new Vector4(1, 1, 1, (.45f + .4f * raceTankLit) * a)), high / 2, ImDrawFlags.None, 1.3f * k); GamePanels.KeyLine(draw, bar + new Vector2(wide / 2, high + 18 * k), 11.5f * k, k, can ? a : .65f * a, (can ? "Shift" : string.Empty, "Nitro"));
            // (the first time: what it does)
            for(var i = 0; i < 2; i++) if(w.Got[i] is not RaceThing.None and var has && (config.RpRaceSeen >> (int)has & 1) == 0) { RaceSaid(draw, $"{RaceThings[(int)has]}: {char.ToLowerInvariant(RaceThingDoes[(int)has][0])}{RaceThingDoes[(int)has][1..]}", hub + new Vector2(0, 84 * k), 13 * k, new(1, 1, 1, 1), a); if(now - raceGotAt[i] > 5) { config.RpRaceSeen |= 1 << (int)has; Save(); } break; }
            // when to press: the gas as it goes green, Space at the top of a jump
            if(lights || g.Phase == RacePhase.Races && left_ > -.3f) RaceTimes(draw, hub, 76 * k, left_, RaceCar.StartBest, RaceCar.StartGood, left_ > RaceCar.StartGood ? "GET READY" : "GAS!", k, a, 1.9f); else if(car.ToTop is { } top_) RaceTimes(draw, hub, 76 * k, top_, RaceCar.TrickNear, RaceCar.TrickNear, "SPACE", k, a, .75f);
        }
        // the lights, and what's to be told
        if(lights || g.Phase == RacePhase.Races && left_ > -1.2f) RaceCounts(draw, left_, mid - new Vector2(0, vs.Y * .15f), vs, now); RaceFinishSign(draw, w, now, vp, vs, k);
        if(lights || g.Phase == RacePhase.Races && left_ > -3) { var in_ = a * Math.Clamp(left_ + 3, 0, 1); (string, string)[] keys = [("W", "Gas"), ("A D", "Steer"), ("Space", "Slide in a bend"), ("Shift", "Nitro"), ("Q E", "Items")]; GamePanels.KeyLine(draw, new(mid.X, vp.Y + vs.Y * .88f), 13.5f * k, k, in_, g.Things ? keys : keys[..4]); GamePanels.Text(draw, "Steer through your slides: in for tighter, out for wider. They and tricks fill the nitro. Space at the top of a jump: a trick.", new(mid.X, vp.Y + vs.Y * .88f + 27 * k), 12.5f * k, GamePanels.White, in_); }
        var wrong = mine.Car is { Backwards: true, Done: false }; var ago = (float)(now - raceNewsAt); if(wrong) ToonText(draw, "WRONG WAY!", mid - new Vector2(0, vs.Y * .17f), vs.Y * .062f, ToonRed, .75f + .25f * MathF.Sin((float)(now % 100) * 9)); else if(ago < 2.0f && raceNews.Length > 0 && !mine.Done) { var says_ = raceNews.ToUpperInvariant(); var in_ = ToonPops(ago * 4); ToonText(draw, ToonCan(says_) ? says_ : "!", mid - new Vector2(0, vs.Y * .20f), vs.Y * .047f * MathF.Max(.01f, in_), raceNewsGood ? ToonGold : ToonRed, Math.Clamp((2.0f - ago) * 3, 0, 1)); }
        if(mine.Done) { if(now - raceDoneSince > 2.6) RaceSaid(draw, "Waiting for the others to come in", new(mid.X, vp.Y + vs.Y * .24f), 14 * k, new(1, 1, 1, 1), a); } else if(live.Keep == null && now - live.StreamAt > 2 && g.Phase == RacePhase.Races && now - raceToldAt > 3) RaceSaid(draw, "Nothing's heard from whoever put it up", new(mid.X, vp.Y + vs.Y * .24f), 13 * k, RaceBad, a); if(g.Phase != RacePhase.Races) raceToldAt = now;
    }

    /// <summary>The race is over for you: the way out, big, low in the middle, for as long as you're still in it.</summary>
    private bool RaceLeaves(ImDrawListPtr draw, Vector2 vp, Vector2 vs, float k, float a) => RaceBig(draw, "LEAVE RACE", new(vp.X + vs.X / 2, vp.Y + vs.Y - 58 * k), Look.Coral, Look.CoralLit, k, a);
    /// <summary>A big button in the race's own letters. True: pressed.</summary>
    private bool RaceBig(ImDrawListPtr draw, string says, Vector2 at, Vector4 ink, Vector4 lit, float k, float a, bool can = true) {
        var high = 25 * k; var half = new Vector2(MathF.Max(ToonWide("LEAVE RACE", high), ToonWide(says, high)) / 2 + 30 * k, 28 * k); var over = false; var pressed = can && RaceHit(at, half, out over); if(over) half *= 1.05f; var round = 15 * k;
        draw.AddRectFilled(at - half + new Vector2(0, 4 * k), at + half + new Vector2(0, 4 * k), ImGui.GetColorU32(new Vector4(.05f, .03f, .08f, .75f * a)), round); draw.AddRectFilled(at - half, at + half, ImGui.GetColorU32((over ? ink : lit) with { W = a }), round); draw.AddRect(at - half, at + half, ImGui.GetColorU32(new Vector4(1, 1, 1, (over ? 1 : .85f) * a)), round, ImDrawFlags.None, 2.6f * k);
        ToonText(draw, says, at, high * (over ? 1.05f : 1), ToonWhite, a); return pressed;
    }

    private static readonly Vector4 RaceGo = new(.13f, .62f, .47f, 1), RaceGoLit = new(.18f, .72f, .55f, 1);
    /// <summary>On to the next one: the podium's over for you, and you're ready.</summary>
    private void RaceOnceMore(RaceWorld w) { racePodiumSkipped = w.Race; (raceWish.Ready, raceWish.Race, raceSaidAt) = (true, w.Told.Race, 0); }

    /// <summary>The first three on their steps: their names, a way on.</summary>
    private void RaceOnPodium(ImDrawListPtr draw, ImGuiViewportPtr view, RaceLive live, RpItem item, float k, float a) {
        var w = live.World; var (vp, vs) = GameHub.GameArea(view.Pos, view.Size); var t = RacePodiumAge(live); if(RacePodiumOn(live)) {
            var won = RaceWinners(w); for(var i = 0; i < won.Length; i++) { var (at, _) = RaceStands(w.Track, i, 0); if(!RaceToScreen(RaceAt(item.P, at + new Vector3(0, 0, .30f * RaceTrack.Grown)), out var on)) continue; RaceText_(draw, RaceNamed(live, won[i]), on, 17 * k, i == 0 ? RaceWarm with { W = a } : new(1, 1, 1, a)); RaceText_(draw, RaceTime(w.Karts[won[i]].DoneAt), on + new Vector2(0, 17 * k), 12 * k, RaceDim with { W = .9f * a }); }
            var head = won.Length > 0 && won[0] == w.Mine ? "YOU WIN!" : Array.IndexOf(won, w.Mine) is > 0 and var nth ? $"{RaceNth(nth + 1).ToUpperInvariant()} PLACE!" : won.Length > 0 ? $"{RaceNamed(live, won[0])} wins!" : string.Empty; var in_ = (float)(t - RacePodiumDark - .4) / .4f; var where = new Vector2(vp.X + vs.X / 2, vp.Y + vs.Y * .13f); if(ToonCan(head)) ToonText(draw, head, where, vs.Y * .085f * MathF.Max(.01f, ToonPops(in_)), ToonGold, a); else RaceText_(draw, head, where, 36 * k, RaceWarm with { W = a * Math.Clamp(in_ * 1.4f, 0, 1) });
            // (another one: they've said they're ready for it, whoever put it up starts it once all have)
            if(RaceBig(draw, "RACE AGAIN", new(vp.X + vs.X / 2, vp.Y + vs.Y - 132 * k), RaceGo, RaceGoLit, k, a * (float)Math.Clamp((t - RacePodiumDark - 1.5) * 2, 0, 1), t > RacePodiumDark + 1.5)) RaceOnceMore(w);
        } else if(t < RacePodiumDark) RaceFinishSign(draw, w, RaceNow, vp, vs, k);
        RaceDarkens(draw, view, live);
    }
    private void RaceDarkens(ImDrawListPtr draw, ImGuiViewportPtr view, RaceLive live) { var dark = racePodiumSkipped == live.World.Race ? 0 : RaceDark(RacePodiumAge(live)); if(dark > .004f) draw.AddRectFilled(view.Pos, view.Pos + view.Size, ImGui.GetColorU32(new Vector4(0, 0, 0, dark))); }
}
