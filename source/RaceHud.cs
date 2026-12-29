using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;
using static GrabbySlappy.CardTables;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// What's on the screen of a race: over the track what's going on and the way in; before it, which kart, how many rounds, who's ready; in it, where you are, which round, what you've got, a little map; after it, how it came out.
// The screen while you drive: what you've got and the tank a bit to the side of your kart, a ring round them that closes in when it's time to press something, the rest at the edges - all of it within the middle sixteen by nine.
/// <summary>What's on the screen in a race: the places, the map, what you carry, the podium's words.</summary>
internal sealed class RaceHud(GameParts parts, GameHub games) : Game(parts, games) {
    internal static readonly uint[] RaceInk = { 0xd8352c, 0xf07f1f, 0xf4c622, 0x93c83d, 0x2f9e4f, 0x1fa7a0, 0x4db8ea, 0x2c5fd0, 0x7a4fd0, 0xef6fa8, 0xf2f0ea, 0x2b2d33, 0x8a5a35, 0xa8e6c4, 0xffb59a, 0x9aa3b0 };
    internal static readonly string[] RaceColours = { "Red", "Orange", "Yellow", "Lime", "Green", "Teal", "Sky blue", "Blue", "Violet", "Pink", "White", "Black", "Brown", "Mint", "Peach", "Silver" };
    internal static readonly string[] RaceThings = { "", "Turbo", "Banana", "Rocket", "Shield", "Cake" }, RaceThingDoes = { "", "Off you go, all on fire", "Lies behind you, whoever drives over it spins", "Flies down the road at whoever's ahead", "Whatever hits you next, hits that", "You're big for five seconds. Drive into them" };
    internal static readonly Vector4 RaceBlue = new(.45f, .76f, 1, 1), RaceDim = new(.80f, .85f, .94f, 1), RaceGreen = new(.55f, .92f, .62f, 1), RaceBad = new(1, .55f, .46f, 1); internal static readonly Vector4 RaceWarm = new(1, .82f, .46f, 1); internal bool raceOver { get; private set; } private float raceIn, raceRollAt; private double raceThingAt;
    internal static Vector4 RaceInkOf(int kart, float a = 1) { var c = RaceInk[kart]; return new((c >> 16) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, a); }

    /// <summary>(The UI, every frame.)</summary>
    internal void DrawRaces() {
        Games.Races.Camera.RaceCameraHeld(); Games.Races.Sounds.RaceEngines(); raceOver = false; if(!config.Enabled || Games.Races.raceLives.Count == 0 || GameGui.GameUiHidden || phone.IsOut || Client.IsGPosing || SelfActor() == null) return; var view = ImGui.GetMainViewport(); var k = UiScale * BubbleUsual; var dt = Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f);
        ImGui.SetNextWindowPos(view.Pos); ImGui.SetNextWindowSize(view.Size); ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero); ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f); var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoInputs;
        try { if(ImGui.Begin("##slappyrace", flags)) { var draw = ImGui.GetWindowDrawList(); var yours = Games.Races.RaceYours(out _, out var kart); foreach(var live in Games.Races.raceLives.Values) if(live != yours && live.Seen >= renderFrame - 2 && live.Off < Races.RaceNear && props.Find(live.Item, out var item)) RaceLabel(draw, live, item, k);
            raceIn += ((yours != null ? 1 : 0) - raceIn) * (1 - MathF.Exp(-dt * 8)); if(yours != null && props.Find(yours.Item, out var on)) { if(kart < 0) RaceText_(draw, "Getting in", new(view.Pos.X + view.Size.X / 2, view.Pos.Y + 60 * k), 16 * k, RaceDim); if(kart >= 0 && yours.World.Told.Phase != RacePhase.Waits) RaceDuring(draw, view, yours, on, k, dt); } }
        } finally { ImGui.End(); ImGui.PopStyleVar(2); }
        if(raceOver) ImGui.SetNextFrameWantCaptureMouse(true);
    }
    internal static void RaceText_(ImDrawListPtr draw, string text, Vector2 at, float size, Vector4 ink, int side = 0) => PoolHud.PoolText(draw, text, at, size, ink, side);
    private bool RaceHit(Vector2 at, Vector2 half, out bool over) { var mouse = ImGui.GetMousePos(); over = !GamePanels.MouseTaken && MathF.Abs(mouse.X - at.X) < half.X && MathF.Abs(mouse.Y - at.Y) < half.Y; raceOver |= over; return over && ImGui.IsMouseClicked(ImGuiMouseButton.Left); }
    private bool RacePill(ImDrawListPtr draw, string says, Vector2 at, float size, float a, Vector4 ink, float wide = 0, bool can = true) { var half = new Vector2(MathF.Max(wide, GamePanels.Wide(says, size) + size * 2.2f), size * 2.05f) / 2; var pressed = RaceHit(at, half, out var over) && can; GamePanels.Action(draw, at, half, size / 15f, a, over && can); RaceText_(draw, says, at, size, ink with { W = ink.W * a * (can ? 1 : .5f) }); return pressed; }
    internal string RaceNamed(Races.RaceLive live, int kart) => live.World.Told.Who[kart].TrimStart(RaceTold.Left) is var who && who == Games.Races.raceMe ? "You" : (live.Who[kart] != 0 ? live.Who[kart] : Games.Races.RaceWho(who)) is var a && a != 0 && pairs.NameOf(a) is { Length: > 0 } name ? name.Split(' ')[0] : "Somebody";
    internal static string RaceTime(double t) => t < 0 ? "not in" : $"{(int)(t / 60)}:{t % 60:00.00}";
    /// <summary>One of the things there are, as a picture.</summary>
    internal static void RacePicture(ImDrawListPtr draw, RaceThing what, Vector2 at, float size, float a) { var picture = Textures.GetFromManifestResource(typeof(Races).Assembly, "GrabbySlappy.Ui.race_sheet.png").GetWrapOrEmpty(); var col = (int)what - 1; draw.AddImage(picture.Handle, at - new Vector2(size / 2), at + new Vector2(size / 2), new(col / 5f, 0), new((col + 1) / 5f, 1), ImGui.GetColorU32(new Vector4(1, 1, 1, a))); }

    /// <summary>Over a track you're near: what's going on, the way in.</summary>
    private void RaceLabel(ImDrawListPtr draw, Races.RaceLive live, RpItem item, float k) {
        var g = live.World.Told; if(!GameGui.WorldToScreen(Races.RaceAt(item.P, live.World.Track.At[0] + new Vector3(0, 0, 1.0f)), out var on)) return; var a = Math.Clamp((Races.RaceNear - live.Off) * .8f, 0, 1); var near = SelfActor() is { } me && Root(me.Address, out var at, out _, out _) && Vector3.Distance(at, item.P.Grip.At) < Races.RaceNear * MathF.Max(1, item.P.Size); var people = g.People; var runs = g.Phase is RacePhase.Lights or RacePhase.Races; var can = near && !runs && Games.Races.raceMine.Length == 0;
        var label = runs ? $"Racing \u00b7 {people}" : people == 0 ? "Join race" :
            Games.Races.RaceStarts(live) is { Left: >= 0 and var left } ? $"Join race \u00b7 Starts in {Math.Ceiling(left):0}s" : $"Join race \u00b7 {people} waiting";
        if(RacePill(draw, label, on, 15 * k, a, new(1, 1, 1, 1), 0, can)) Games.Races.RaceJoin(live.Key);
        if(runs && live.World.Order() is { Length: > 0 } order)
            GamePanels.Hint($"Leader  {RaceNamed(live, order[0])} \u00b7 Lap {Math.Clamp(live.World.Karts[order[0]].Lap + 1, 1, g.Laps)}/{g.Laps}", on + new Vector2(0, 34 * k), a, k);
        else if(!near && !runs) GamePanels.Hint("Move closer to join", on + new Vector2(0, 34 * k), a, k);
    }

    /// <summary>In it.</summary>
    private double raceToldAt;
    /// <summary>The road from above, everybody on it.</summary>
    internal static void RaceMap(ImDrawListPtr draw, Races.RaceLive live, Vector2 min, Vector2 size, float k, float a) {
        var t = live.World.Track; var by = MathF.Min(size.X / (2 * t.HalfX), size.Y / (2 * t.HalfY)); var mid = min + size / 2; Vector2 On(Vector3 p) => mid + new Vector2(p.X, -p.Y) * by; const int every = 5;
        for(var go = 0; go < 2; go++) { for(var i = 0; i < t.Count; i += every) draw.PathLineTo(On(t.At[i])); draw.PathStroke(ImGui.GetColorU32(go == 0 ? new Vector4(0, 0, 0, .55f * a) : new Vector4(1, 1, 1, .78f * a)), ImDrawFlags.Closed, (go == 0 ? 9 : 5.5f) * k); }
        var line = t.Along(0); var side = new Vector2(line.Y, line.X); draw.AddLine(On(t.At[0]) - side * 6 * k, On(t.At[0]) + side * 6 * k, ImGui.GetColorU32(new Vector4(.05f, .05f, .07f, a)), 2 * k);
        for(var i = 0; i < RaceTold.Karts; i++) if(live.World.Karts[i].In && i != live.World.Mine) { var at = On(live.World.Karts[i].At); draw.AddCircleFilled(at, 4.6f * k, ImGui.GetColorU32(new Vector4(0, 0, 0, .8f * a)), 14); draw.AddCircleFilled(at, 3.6f * k, ImGui.GetColorU32(RaceInkOf(i, a)), 14); } if(live.World.Mine >= 0) { var at = On(live.World.Karts[live.World.Mine].At); draw.AddCircleFilled(at, 7 * k, ImGui.GetColorU32(new Vector4(1, 1, 1, a)), 20); draw.AddCircleFilled(at, 5 * k, ImGui.GetColorU32(RaceInkOf(live.World.Mine, a)), 18); }
    }
    internal bool RacePodiumShown(Races.RaceLive live) => Games.Races.Podium.racePodiumSkipped != live.World.Race && Games.Races.Podium.RacePodiumAge(live) is >= 0 and < RacePodium.RacePodiumFor;
    private float raceTank, raceTankLit; private readonly double[] raceGotAt = { -9, -9 }; private readonly RaceThing[] raceGot = new RaceThing[2];

    /// <summary>A ring that closes in on where it's to be pressed. left: seconds yet; best, good: how near is near enough; says: what to press.</summary>
    private void RaceTimes(ImDrawListPtr draw, Vector2 at, float r, float left, float best, float good, string says, float k, float a, float from) {
        if(left > from || left < -good) return; var now_ = MathF.Abs(left) <= best; var near = MathF.Abs(left) <= good; var ink = now_ ? RaceGreen : near ? RaceWarm : new Vector4(1, 1, 1, 1); a *= Math.Clamp((from - left) * 4, 0, 1);
        // (the band it has to be in, then the ring itself)
        draw.AddCircle(at, r, ImGui.GetColorU32(RaceGreen with { W = .30f * a }), 72, 9 * k); draw.AddCircle(at, r, ImGui.GetColorU32(new Vector4(1, 1, 1, .55f * a)), 72, 1.6f * k); var big = r + MathF.Max(0, left) * 66 * k; draw.AddCircle(at, big, ImGui.GetColorU32(ink with { W = .95f * a }), 72, (now_ ? 6 : 3.6f) * k); if(now_) draw.AddCircleFilled(at, r, ImGui.GetColorU32(RaceGreen with { W = .13f * a }), 60);
        RaceSigns.ToonText(draw, says, at + new Vector2(r + 16 * k, 0), (now_ ? 28 : 21) * k, now_ ? RaceSigns.ToonLime : near ? RaceSigns.ToonGold : RaceSigns.ToonWhite, a, -1);
    }
    /// <summary>One of your two places for things: what's in it, the key for it.</summary>
    private void RaceSlot(ImDrawListPtr draw, RaceWorld w, int which, Vector2 at, float r, string key, double now, float k, float a) {
        var rolls = w.Roll[which] > 0; var shows = rolls ? (RaceThing)(1 + (int)(now * 14 + which * 2) % 5) : w.Got[which]; if(shows != raceGot[which] && !rolls) { raceGot[which] = shows; raceGotAt[which] = now; } var fresh = (float)Math.Clamp((now - raceGotAt[which]) * 5, 0, 1); var there = shows != RaceThing.None; if(there && !rolls) r *= 1 + .16f * MathF.Sin(MathF.PI * fresh);
        GamePanels.Panel(draw, at - new Vector2(r), new Vector2(2 * r), k, a * (there ? 1 : .60f)); if(there) RacePicture(draw, shows, at + new Vector2(0, rolls ? MathF.Sin((float)(now % 100) * 44) * 3 * k : 0), r * 1.72f, a);
        var tag = at + new Vector2(-r * .74f, r * .74f); GamePanels.Keys(draw, key, tag - new Vector2(9 * k, 0), 12 * k, a * (there ? 1 : .7f));
    }

    private readonly GameView raceHelp = new("racehelp", stays: true);
    private static readonly GameView raceMapView = new("race", stays: true);   // (where it is is where it stays)
    private void RaceDuring(ImDrawListPtr draw, ImGuiViewportPtr view, Races.RaceLive live, RpItem item, float k, float dt) {
        var w = live.World; var g = w.Told; var now = Games.Races.RaceNow; var clock = w.Clock(now); var mine = w.Karts[w.Mine]; var order = w.Order(); var place = Array.IndexOf(order, w.Mine) + 1; var a = SmoothStep(raceIn); var over = g.Phase == RacePhase.Over; var (vp, vs) = GameScreen.Area(view.Pos, view.Size); var mid = vp + vs / 2;
        Games.Races.Signs.RaceFinishes(w, now); if(RacePodiumShown(live)) { RaceOnPodium(draw, view, live, item, k, a); if(RaceLeaves(draw, vp, vs, k, a)) Games.Races.RaceLeave(); return; }
        var keyboard = Games.Races.Keys.Keyboard;
        if(!mine.Done && !over) GamePanels.Controls(draw, raceHelp, config, its.Save, GameRoom.Of(view.Pos, view.Size),
            "Race controls", k, a, "", (keyboard.GasLabel, "Accelerate"), ("S", "Brake / reverse"), (keyboard.SteerLabel, "Steer"),
            ("Space", "Drift / jump trick"), ("Shift", "Nitro"), (g.Things ? keyboard.ItemsLabel : "", "Use items"));
        raceOver |= GamePanels.MouseTaken;
        // pushed along: the edges rush by
        var rush = MathF.Max(Games.Races.Camera.raceCamWide * .9f, Math.Clamp((Games.Races.Camera.raceCamFast - .82f) * 1.1f, 0, .22f)); if(rush > .03f) for(var i = 0; i < 34; i++) { var life = (float)((now * 2.6 + i * .381966) % 1); var ang = i * 2.39996f; var dir = new Vector2(MathF.Cos(ang) * view.Size.X * .62f, MathF.Sin(ang) * view.Size.Y * .66f); var c = view.Pos + view.Size / 2; Vector2 p0 = c + dir * (.62f + .34f * life), p1 = c + dir * (.74f + .42f * life); draw.AddLine(p0, p1, ImGui.GetColorU32((mine.Burns ? RaceBlue : new Vector4(1, 1, 1, 1)) with { W = .40f * rush * MathF.Sin(MathF.PI * life) }), 2.4f * k); }
        // who's who, over their heads
        for(var i = 0; i < RaceTold.Karts; i++) {
            var kart = w.Karts[i]; if(!kart.In || i == w.Mine || live.Who[i] == 0 || over || !RaceCamera.RaceEyeOn) continue; var spot = Races.RaceAt(item.P, live.At[i] + new Vector3(0, 0, .25f * kart.Size)); var far = Vector3.Distance(Games.Races.Camera.raceEye, spot) * RaceTrack.Big / item.P.Size; if(far < 4f && Games.Races.Camera.RaceToScreen(spot, out var name)) GamePanels.Nameplate(draw, name, RaceNamed(live, i), 12 * k, k, a * Math.Clamp((4f - far) * 1.5f, 0, 1), RaceInkOf(i));
        }
        if(over) { RaceDarkens(draw, view, live); if(RaceLeaves(draw, vp, vs, k, a)) Games.Races.RaceLeave(); return; }
        // which lap, which place, how long; a way out (home already: the big one)
        Games.Races.Signs.RaceTopSigns(draw, w, Math.Max(1, place), order.Length, clock, now, vp, vs, k, a); if(mine.Done ? RaceLeaves(draw, vp, vs, k, a) : RacePill(draw, "Get out", new(vp.X + 68 * k, vp.Y + vs.Y - 36 * k), 11.5f * k, a, new(1, 1, 1, .85f))) { Games.Races.RaceLeave(); return; }
        // the first few, and you: on a dark back, whatever the road's like behind them
        var rows = order.Take(Math.Min(order.Length, 6)).ToList(); if(place > 6) rows[5] = w.Mine; if(rows.Count > 1) { var low = new Vector2(vp.X + 26 * k, vp.Y + vs.Y * .32f); GamePanels.Panel(draw, low, new Vector2(158, rows.Count * 23 + 11) * k, k, a); for(var r = 0; r < rows.Count; r++) { var i = rows[r]; var at = low + new Vector2(8 * k, (17 + r * 23) * k); var nth = Array.IndexOf(order, i) + 1; if(i == w.Mine) draw.AddRectFilled(at + new Vector2(-3 * k, -11 * k), at + new Vector2(145 * k, 11 * k), ImGui.GetColorU32(Look.Teal with { W = .18f * a }), 4 * k); RaceText_(draw, nth.ToString(), at + new Vector2(16 * k, 0), 13.5f * k, i == w.Mine ? RaceWarm with { W = a } : new(1, 1, 1, .95f * a), 1); draw.AddCircleFilled(at + new Vector2(29 * k, 0), 6 * k, ImGui.GetColorU32(RaceInkOf(i, a)), 18); draw.AddCircle(at + new Vector2(29 * k, 0), 6 * k, ImGui.GetColorU32(new Vector4(1, 1, 1, .55f * a)), 18, 1.1f * k); RaceText_(draw, RaceNamed(live, i), at + new Vector2(41 * k, 0), 13 * k, new(1, 1, 1, .97f * a), -1); } }
        { var whole = new Vector2(150, 106) * k; var views = config.RpGameViews ??= new(); var (on, by) = raceMapView.Place(views, vp, vs, whole, vs - new Vector2(172, 128) * k); RaceMap(draw, live, on, whole * by, k * MathF.Sqrt(by), a); if(raceMapView.Pulled(draw, views, vp, vs, whole, on, by, false, k, a, out var onMap)) Save(); raceOver |= onMap; }
        var left_ = (float)(g.Start - clock); var lights = g.Phase == RacePhase.Lights;
        // what you've got, what's in the tank: beside your kart, a little under the middle
        if(!mine.Done && mine.Car is { } car) {
            var hub = new Vector2(mid.X + vs.Y * .235f, vp.Y + vs.Y * .615f); var small = 27 * k; if(g.Things) { RaceSlot(draw, w, 0, hub - new Vector2(31 * k, 6 * k), small, keyboard.ItemLabel, now, k, a); RaceSlot(draw, w, 1, hub + new Vector2(31 * k, -6 * k), small, "E", now, k, a); }
            // (filling up it's gold, enough for a go and it's blue, lit up as it burns)
            raceTank += (car.Nitro - raceTank) * (1 - MathF.Exp(-dt * 14)); raceTankLit += ((car.Burns ? 1 : 0) - raceTankLit) * (1 - MathF.Exp(-dt * 12)); var bar = hub + new Vector2(-59 * k, 34 * k); var wide = 118 * k; var high = 10 * k; GamePanels.Panel(draw, bar, new(wide, high), k, a, corner: 3); var can = car.Slide == 0 && (car.Nitro > RaceCar.NitroLeast || car.Burns); var ink = can ? RaceBlue : RaceWarm; if(raceTank > .02f) { draw.AddRectFilled(bar + new Vector2(1.5f, 1.5f) * k, bar + new Vector2(MathF.Max(high, wide * raceTank) - 1.5f * k, high - 1.5f * k), ImGui.GetColorU32(Vector4.Lerp(ink, new(1, 1, 1, 1), .35f * raceTankLit * (.6f + .4f * MathF.Sin((float)(now % 100) * 30))) with { W = a }), high / 2); }
            draw.AddRect(bar, bar + new Vector2(wide, high), ImGui.GetColorU32(new Vector4(1, 1, 1, (.45f + .4f * raceTankLit) * a)), high / 2, ImDrawFlags.None, 1.3f * k); GamePanels.KeyLine(draw, bar + new Vector2(wide / 2, high + 18 * k), 11.5f * k, k, can ? a : .65f * a, ("Shift", "Nitro"));
            // (the first time: what it does)
            for(var i = 0; i < 2; i++) if(w.Got[i] is not RaceThing.None and var has && (config.RpRaceSeen >> (int)has & 1) == 0) { RaceSigns.RaceSaid(draw, $"{RaceThings[(int)has]}: {char.ToLowerInvariant(RaceThingDoes[(int)has][0])}{RaceThingDoes[(int)has][1..]}", hub + new Vector2(0, 84 * k), 13 * k, new(1, 1, 1, 1), a); if(now - raceGotAt[i] > 5) { config.RpRaceSeen |= 1 << (int)has; Save(); } break; }
            // when to press: the gas as it goes green, Space at the top of a jump
            if(lights || g.Phase == RacePhase.Races && left_ > -.3f) RaceTimes(draw, hub, 76 * k, left_, RaceCar.StartBest, RaceCar.StartGood, left_ > RaceCar.StartGood ? "GET READY" : "GAS!", k, a, 1.9f); else if(car.ToTop is { } top_) RaceTimes(draw, hub, 76 * k, top_, RaceCar.TrickNear, RaceCar.TrickNear, "SPACE", k, a, .75f);
        }
        // the lights, and what's to be told
        if(lights || g.Phase == RacePhase.Races && left_ > -1.2f) RaceSigns.RaceCounts(draw, left_, mid - new Vector2(0, vs.Y * .15f), vs, now); Games.Races.Signs.RaceFinishSign(draw, w, now, vp, vs, k);
        var wrong = mine.Car is { Backwards: true, Done: false }; var ago = (float)(now - Games.Races.Sounds.raceNewsAt); if(wrong) RaceSigns.ToonText(draw, "WRONG WAY!", mid - new Vector2(0, vs.Y * .17f), vs.Y * .062f, RaceSigns.ToonRed, .75f + .25f * MathF.Sin((float)(now % 100) * 9)); else if(ago < 2.0f && Games.Races.Sounds.raceNews.Length > 0 && !mine.Done) { var says_ = Games.Races.Sounds.raceNews.ToUpperInvariant(); var in_ = RaceSigns.ToonPops(ago * 4); RaceSigns.ToonText(draw, RaceSigns.ToonCan(says_) ? says_ : "!", mid - new Vector2(0, vs.Y * .20f), vs.Y * .047f * MathF.Max(.01f, in_), Games.Races.Sounds.raceNewsGood ? RaceSigns.ToonGold : RaceSigns.ToonRed, Math.Clamp((2.0f - ago) * 3, 0, 1)); }
        if(mine.Done) { if(now - Games.Races.Signs.raceDoneSince > 2.6) RaceSigns.RaceSaid(draw, "Waiting for the others to come in", new(mid.X, vp.Y + vs.Y * .24f), 14 * k, new(1, 1, 1, 1), a); } else if(live.Keep == null && now - live.StreamAt > 2 && g.Phase == RacePhase.Races && now - raceToldAt > 3) RaceSigns.RaceSaid(draw, "Nothing's heard from whoever put it up", new(mid.X, vp.Y + vs.Y * .24f), 13 * k, RaceBad, a); if(g.Phase != RacePhase.Races) raceToldAt = now;
    }

    /// <summary>The race is over for you: the way out, big, low in the middle, for as long as you're still in it.</summary>
    private bool RaceLeaves(ImDrawListPtr draw, Vector2 vp, Vector2 vs, float k, float a) => RaceBig(draw, "LEAVE RACE", new(vp.X + vs.X / 2, vp.Y + vs.Y - 58 * k), Look.Coral, Look.CoralLit, k, a);
    /// <summary>A big button in the race's own letters. True: pressed.</summary>
    private bool RaceBig(ImDrawListPtr draw, string says, Vector2 at, Vector4 ink, Vector4 lit, float k, float a, bool can = true) {
        var high = 25 * k; var half = new Vector2(MathF.Max(RaceSigns.ToonWide("LEAVE RACE", high), RaceSigns.ToonWide(says, high)) / 2 + 30 * k, 28 * k); var over = false; var pressed = can && RaceHit(at, half, out over); if(over) half *= 1.05f; var round = 15 * k;
        draw.AddRectFilled(at - half + new Vector2(0, 4 * k), at + half + new Vector2(0, 4 * k), ImGui.GetColorU32(new Vector4(.05f, .03f, .08f, .75f * a)), round); draw.AddRectFilled(at - half, at + half, ImGui.GetColorU32((over ? ink : lit) with { W = a }), round); draw.AddRect(at - half, at + half, ImGui.GetColorU32(new Vector4(1, 1, 1, (over ? 1 : .85f) * a)), round, ImDrawFlags.None, 2.6f * k);
        RaceSigns.ToonText(draw, says, at, high * (over ? 1.05f : 1), RaceSigns.ToonWhite, a); return pressed;
    }

    private static readonly Vector4 RaceGo = new(.13f, .62f, .47f, 1), RaceGoLit = new(.18f, .72f, .55f, 1);
    /// <summary>On to the next one: the podium's over for you - and it's started, if that's yours to do.</summary>
    private void RaceOnceMore(Races.RaceLive live) { var w = live.World; Games.Races.Podium.RaceSkips(w.Race); if(Games.Races.RaceStarts(live) == null || Games.Races.RaceMineToStart(live)) { (Games.Races.raceWish.Ready, Games.Races.raceWish.Race) = (true, w.Told.Race); Games.Races.Soon(); } }

    /// <summary>The first three on their steps: their names, a way on.</summary>
    private void RaceOnPodium(ImDrawListPtr draw, ImGuiViewportPtr view, Races.RaceLive live, RpItem item, float k, float a) {
        var w = live.World; var (vp, vs) = GameScreen.Area(view.Pos, view.Size); var t = Games.Races.Podium.RacePodiumAge(live); if(Games.Races.Podium.RacePodiumOn(live)) {
            var won = RacePodium.RaceWinners(w); for(var i = 0; i < won.Length; i++) { var (at, _) = RacePodium.RaceStands(w.Track, i, 0); if(!Games.Races.Camera.RaceToScreen(Races.RaceAt(item.P, at + new Vector3(0, 0, .30f * RaceTrack.Grown)), out var on)) continue; GamePanels.Nameplate(draw, on, RaceNamed(live, won[i]), 16 * k, k, a, i == 0 ? RaceWarm : RaceInkOf(won[i]), detail: RaceTime(w.Karts[won[i]].DoneAt)); }
            if(won.Length > 0) {
                var place = Array.IndexOf(won, w.Mine);
                var title = place == 0 ? "Victory" : place > 0 ? $"{RaceSounds.RaceNth(place + 1)} place" : "Race results";
                var detail = place >= 0 ? RaceTime(w.Karts[w.Mine].DoneAt) : $"Winner   {RaceNamed(live, won[0])}";
                var fade = Math.Clamp((float)(t - RacePodium.RacePodiumDark - .4) / .4f, 0, 1);
                GamePanels.Result(draw, vp + new Vector2(vs.X / 2, vs.Y * .13f), vs.X, k, a * fade, title, detail,
                    place == 0 ? FontAwesomeIcon.Trophy : FontAwesomeIcon.FlagCheckered, place == 0 ? RaceWarm : GamePanels.White);
            }
            if(Games.Races.RaceStarts(live) is { Left: >= 0 and var next }) RaceSigns.RaceSaid(draw, $"Next race in {Math.Ceiling(next):0}", new(vp.X + vs.X / 2, vp.Y + vs.Y - 190 * k), 15 * k, RaceWarm, a);
            // (another one: whoever's it is to starts it, the others wait for that)
            if(RaceBig(draw, "RACE AGAIN", new(vp.X + vs.X / 2, vp.Y + vs.Y - 132 * k), RaceGo, RaceGoLit, k, a * (float)Math.Clamp((t - RacePodium.RacePodiumDark - 1.5) * 2, 0, 1), t > RacePodium.RacePodiumDark + 1.5)) RaceOnceMore(live);
        } else if(t < RacePodium.RacePodiumDark) Games.Races.Signs.RaceFinishSign(draw, w, Games.Races.RaceNow, vp, vs, k);
        RaceDarkens(draw, view, live);
    }
    private void RaceDarkens(ImDrawListPtr draw, ImGuiViewportPtr view, Races.RaceLive live) { var dark = Games.Races.Podium.racePodiumSkipped == live.World.Race ? 0 : RacePodium.RaceDark(Games.Races.Podium.RacePodiumAge(live)); if(dark > .004f) draw.AddRectFilled(view.Pos, view.Pos + view.Size, ImGui.GetColorU32(new Vector4(0, 0, 0, dark))); }
}
