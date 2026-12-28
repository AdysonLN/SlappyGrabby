using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using SlappyProps;

using static GrabbySlappy.CardTables;

using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// What's on the screen of a race: over the track what's going on and the way in; before it, which kart, how many rounds, who's ready; in it, where you are, which round, what you've got, a little map; after it, how it came out. The bubbles' glass, as everywhere.
internal sealed partial class Races {
    internal static readonly uint[] RaceInk = { 0xd8352c, 0xf07f1f, 0xf4c622, 0x93c83d, 0x2f9e4f, 0x1fa7a0, 0x4db8ea, 0x2c5fd0, 0x7a4fd0, 0xef6fa8, 0xf2f0ea, 0x2b2d33, 0x8a5a35, 0xa8e6c4, 0xffb59a, 0x9aa3b0 };
    internal static readonly string[] RaceColours = { "Red", "Orange", "Yellow", "Lime", "Green", "Teal", "Sky blue", "Blue", "Violet", "Pink", "White", "Black", "Brown", "Mint", "Peach", "Silver" };
    internal static readonly string[] RaceThings = { "", "Turbo", "Banana", "Rocket", "Shield", "Cake" }, RaceThingDoes = { "", "Off you go, all on fire", "Lies behind you, whoever drives over it spins", "Flies down the road at whoever's ahead", "Whatever hits you next, hits that", "You're big for five seconds. Drive into them" };
    internal static readonly Vector4 RaceBlue = new(.45f, .76f, 1, 1), RaceWarm = new(1, .82f, .46f, 1), RaceDim = new(.80f, .85f, .94f, 1), RaceGreen = new(.55f, .92f, .62f, 1), RaceBad = new(1, .55f, .46f, 1); internal bool raceOver; private float raceIn, raceRollAt; private double raceThingAt;
    internal static Vector4 RaceInkOf(int kart, float a = 1) { var c = RaceInk[kart]; return new((c >> 16) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, a); }

    /// <summary>(The UI, every frame.)</summary>
    internal void DrawRaces() {
        RaceCameraHeld(); RaceEngines(); raceOver = false; if(!config.Enabled || raceLives.Count == 0 || GameGui.GameUiHidden || phone.IsOut || Client.IsGPosing || SelfActor() == null) return; var view = ImGui.GetMainViewport(); var k = UiScale * BubbleUsual; var dt = Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f);
        ImGui.SetNextWindowPos(view.Pos); ImGui.SetNextWindowSize(view.Size); ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero); ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f); var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoInputs;
        try { if(ImGui.Begin("##slappyrace", flags)) { var draw = ImGui.GetWindowDrawList(); var yours = RaceYours(out _, out var kart); foreach(var live in raceLives.Values) if(live != yours && live.Seen >= renderFrame - 2 && live.Off < RaceNear && props.Find(live.Item, out var item)) RaceLabel(draw, live, item, k);
            raceIn += ((yours != null ? 1 : 0) - raceIn) * (1 - MathF.Exp(-dt * 8)); if(yours != null && props.Find(yours.Item, out var on)) { if(kart < 0) RaceText_(draw, "Getting in", new(view.Pos.X + view.Size.X / 2, view.Pos.Y + 60 * k), 16 * k, RaceDim); if(kart >= 0 && yours.World.Told.Phase != RacePhase.Waits) RaceDuring(draw, view, yours, on, k, dt); } }
        } finally { ImGui.End(); ImGui.PopStyleVar(2); }
        if(raceOver) ImGui.SetNextFrameWantCaptureMouse(true);
    }
    internal static void RaceText_(ImDrawListPtr draw, string text, Vector2 at, float size, Vector4 ink, int side = 0) => PoolText(draw, text, at, size, ink, side);
    private bool RaceHit(Vector2 at, Vector2 half, out bool over) { var mouse = ImGui.GetMousePos(); over = MathF.Abs(mouse.X - at.X) < half.X && MathF.Abs(mouse.Y - at.Y) < half.Y; raceOver |= over; return over && ImGui.IsMouseClicked(ImGuiMouseButton.Left); }
    private bool RacePill(ImDrawListPtr draw, string says, Vector2 at, float size, float a, Vector4 ink, float wide = 0, bool can = true) { var half = new Vector2(MathF.Max(wide, BubbleWide(says, size) + size * 2.2f), size * 2.05f) / 2; var pressed = RaceHit(at, half, out var over) && can; if(over && can) half *= 1.04f; PoolGlass(draw, at - half, half * 2, a, over && can ? .34f : .52f); RaceText_(draw, says, at, size, ink with { W = ink.W * a * (can ? 1 : .5f) }); return pressed; }
    internal string RaceNamed(RaceLive live, int kart) => live.World.Told.Who[kart].TrimStart(RaceTold.Left) is var who && who == raceMe ? "You" : (live.Who[kart] != 0 ? live.Who[kart] : RaceWho(who)) is var a && a != 0 && pairs.NameOf(a) is { Length: > 0 } name ? name.Split(' ')[0] : "Somebody";
    internal static string RaceTime(double t) => t < 0 ? "not in" : $"{(int)(t / 60)}:{t % 60:00.00}";
    /// <summary>One of the things there are, as a picture.</summary>
    internal static void RacePicture(ImDrawListPtr draw, RaceThing what, Vector2 at, float size, float a) { var picture = Textures.GetFromManifestResource(typeof(Plugin).Assembly, "GrabbySlappy.Ui.race_sheet.png").GetWrapOrEmpty(); var col = (int)what - 1; draw.AddImage(picture.Handle, at - new Vector2(size / 2), at + new Vector2(size / 2), new(col / 5f, 0), new((col + 1) / 5f, 1), ImGui.GetColorU32(new Vector4(1, 1, 1, a))); }

    /// <summary>Over a track you're near: what's going on, the way in.</summary>
    private void RaceLabel(ImDrawListPtr draw, RaceLive live, RpItem item, float k) {
        var g = live.World.Told; if(!GameGui.WorldToScreen(RaceAt(item.P, live.World.Track.At[0] + new Vector3(0, 0, 1.0f)), out var on)) return; var a = Math.Clamp((RaceNear - live.Off) * .8f, 0, 1); var near = SelfActor() is { } me && Root(me.Address, out var at, out _, out _) && Vector3.Distance(at, item.P.Grip.At) < RaceNear * MathF.Max(1, item.P.Size); var people = g.People; var runs = g.Phase is RacePhase.Lights or RacePhase.Races; var can = near && !runs && raceMine.Length == 0;
        if(RacePill(draw, runs ? people == 1 ? "Somebody's racing" : $"{people} are racing" : people == 0 ? "Race" : $"Race along, {people} {(people == 1 ? "waits" : "wait")}", on, 15 * k, a, new(1, 1, 1, 1), 0, can)) RaceJoin(live.Key); if(runs && live.World.Order() is { Length: > 0 } o) RaceText_(draw, $"{RaceNamed(live, o[0])} {(RaceNamed(live, o[0]) == "You" ? "lead" : "leads")}, lap {Math.Clamp(live.World.Karts[o[0]].Lap + 1, 1, g.Laps)} of {g.Laps}", on + new Vector2(0, 27 * k), 12 * k, RaceDim with { W = .85f * a }); else if(!near && !runs) RaceText_(draw, "Come closer", on + new Vector2(0, 27 * k), 12 * k, RaceDim with { W = .7f * a });
    }

    /// <summary>In it.</summary>
    private double raceToldAt;
    internal static void PoolGlassRound(ImDrawListPtr draw, Vector2 at, float r, float a) { draw.AddCircleFilled(at, r, ImGui.GetColorU32(new Vector4(.04f, .055f, .09f, .50f * a)), 40); draw.AddCircle(at, r, ImGui.GetColorU32(new Vector4(1, 1, 1, .55f * a)), 40, 1.8f); draw.PathArcTo(at, r * .84f, -2.6f, -.9f, 18); draw.PathStroke(ImGui.GetColorU32(new Vector4(1, 1, 1, .28f * a)), ImDrawFlags.None, r * .07f); }
    /// <summary>The road from above, everybody on it.</summary>
    internal static void RaceMap(ImDrawListPtr draw, RaceLive live, Vector2 min, Vector2 size, float k, float a) {
        var t = live.World.Track; var by = MathF.Min(size.X / (2 * t.HalfX), size.Y / (2 * t.HalfY)); var mid = min + size / 2; Vector2 On(Vector3 p) => mid + new Vector2(p.X, -p.Y) * by; const int every = 5;
        for(var go = 0; go < 2; go++) { for(var i = 0; i < t.Count; i += every) draw.PathLineTo(On(t.At[i])); draw.PathStroke(ImGui.GetColorU32(go == 0 ? new Vector4(0, 0, 0, .55f * a) : new Vector4(1, 1, 1, .78f * a)), ImDrawFlags.Closed, (go == 0 ? 9 : 5.5f) * k); }
        var line = t.Along(0); var side = new Vector2(line.Y, line.X); draw.AddLine(On(t.At[0]) - side * 6 * k, On(t.At[0]) + side * 6 * k, ImGui.GetColorU32(new Vector4(.05f, .05f, .07f, a)), 2 * k);
        for(var i = 0; i < RaceTold.Karts; i++) if(live.World.Karts[i].In && i != live.World.Mine) { var at = On(live.World.Karts[i].At); draw.AddCircleFilled(at, 4.6f * k, ImGui.GetColorU32(new Vector4(0, 0, 0, .8f * a)), 14); draw.AddCircleFilled(at, 3.6f * k, ImGui.GetColorU32(RaceInkOf(i, a)), 14); } if(live.World.Mine >= 0) { var at = On(live.World.Karts[live.World.Mine].At); draw.AddCircleFilled(at, 7 * k, ImGui.GetColorU32(new Vector4(1, 1, 1, a)), 20); draw.AddCircleFilled(at, 5 * k, ImGui.GetColorU32(RaceInkOf(live.World.Mine, a)), 18); }
    }
}
