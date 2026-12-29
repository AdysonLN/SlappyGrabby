using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

using static GrabbySlappy.Races;

namespace GrabbySlappy;

/// <summary>A race before it starts, and how it came out.</summary>
internal sealed class RaceMenuWindow : FitWindow {
    private readonly Races races;
    internal RaceMenuWindow(GameParts parts, Races races) : base(parts, "Race###GrabbySlappyRace") { this.races = races; ShowCloseButton = false; RespectCloseHotkey = false; }

    protected override (Vector2 At, Vector2 Pivot) First { get { var view = ImGui.GetMainViewport(); var (at, size) = GameScreen.Area(view.Pos, view.Size); return (at + new Vector2(size.X - 30 * UiScale, size.Y / 2), new(1, .5f)); } }   // (beside your kart, not over it)
    protected override void Body(float width) {
        if(Live() is not { } live) return; var w = live.World; var g = w.Told; var keep = live.Keep; var mine = keep != null; var draw = ImGui.GetWindowDrawList(); var k = UiScale;
        if(g.Phase == RacePhase.Over) {
            Look.PanelHeading("Race results", FontAwesomeIcon.FlagCheckered, width); var order = w.Order().Where(i => g.Times[i] != 0).ToArray(); var high = ImGui.GetTextLineHeightWithSpacing() * 1.12f;
            for(var row = 0; row < Math.Min(order.Length, 8); row++) { var own = Array.IndexOf(order, w.Mine); var r = row == 7 && own > 7 ? own : row; var i = order[r]; var at = ImGui.GetCursorScreenPos(); if(i == w.Mine) draw.AddRectFilled(at, at + new Vector2(width, high), ImGui.GetColorU32(new Vector4(1, 1, 1, .10f)), 5 * k); var y = at.Y + (high - Em) / 2; void Says(float x, string says, Vector4 ink, bool ends = false) => draw.AddText(new Vector2(MathF.Round(at.X + x - (ends ? ImGui.CalcTextSize(says).X : 0)), MathF.Round(y)), ImGui.GetColorU32(ink), says); Says(2.4f * Em, RaceSounds.RaceNth(r + 1), r == 0 ? Look.Amber : Vector4.One, true); draw.AddCircleFilled(at + new Vector2(3.4f * Em, high / 2), .36f * Em, ImGui.GetColorU32(RaceHud.RaceInkOf(i)), 20); Says(4.2f * Em, races.Games.Races.Hud.RaceNamed(live, i), Vector4.One); Says(width - .5f * Em, r == 0 || g.Times[i] < 0 ? RaceHud.RaceTime(g.Times[i]) : "+" + (g.Times[i] - g.Times[order[0]]).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), new(.80f, .82f, .86f, 1), true); ImGui.Dummy(new Vector2(width, high - ImGui.GetStyle().ItemSpacing.Y)); }
            ImGui.Spacing();
        }
        // eight karts, yours to choose from (timed: whoever put it up starts it. Else an older plugin's: all of them ready)
        var starts = races.RaceStarts(live); var timed = starts != null;
        Look.PanelHeading("Your kart", FontAwesomeIcon.CarSide, width); var step = width / RaceTold.Karts; var tall = 2.3f * Em; var said = string.Empty; var from = ImGui.GetCursorScreenPos();
        for(var i = 0; i < RaceTold.Karts; i++) {
            var at = from + new Vector2(step * (i + .5f), tall / 2); ImGui.SetCursorScreenPos(at - new Vector2(step, tall) / 2); var pressed = ImGui.InvisibleButton("##kart" + i, new Vector2(step, tall)); var over = ImGui.IsItemHovered(); var who = g.Who[i]; var there = g.Sits(i); var yours = i == races.raceWish.Kart; var size = (yours ? .92f : over ? .88f : .80f) * Em;
            draw.AddCircleFilled(at, size, ImGui.GetColorU32(RaceHud.RaceInkOf(i, there && !yours ? .40f : 1)), 32); draw.AddCircle(at, size, ImGui.GetColorU32(new Vector4(1, 1, 1, yours ? 1 : .22f)), 32, yours ? 2.2f * k : 1); var nr = (i + 1).ToString(); var pale = RaceHud.RaceInk[i] is 0xf2f0ea or 0xf4c622 or 0xa8e6c4 or 0xffb59a or 0x93c83d; var wide = ImGui.CalcTextSize(nr); draw.AddText(new Vector2(MathF.Round(at.X - wide.X / 2), MathF.Round(at.Y - wide.Y / 2)), ImGui.GetColorU32(pale ? new Vector4(.08f, .08f, .10f, 1) : Vector4.One), nr);
            if(!timed && there && g.Ready[i]) { draw.AddCircleFilled(at + new Vector2(.62f * Em), .36f * Em, ImGui.GetColorU32(Look.Teal), 18); draw.AddCircle(at + new Vector2(.62f * Em), .36f * Em, ImGui.GetColorU32(new Vector4(0, 0, 0, .6f)), 18); } if(over) said = there ? races.Games.Races.Hud.RaceNamed(live, i) + (!timed && g.Ready[i] ? ", ready" : string.Empty) : RaceHud.RaceColours[i]; if(pressed && !there) { races.raceWish.Kart = i; if(!timed) races.raceWish.Ready = false; config.RpRaceKart = i; races.Soon(); Save(); }
        }
        ImGui.SetCursorScreenPos(from + new Vector2(0, tall + ImGui.GetStyle().ItemSpacing.Y)); var people = g.People; var ready = Enumerable.Range(0, RaceTold.Karts).Count(i => g.Sits(i) && g.Ready[i]); ImGui.TextDisabled(said.Length > 0 ? said : people <= 1 ? "Only you so far. Others can get in while you wait." : timed ? $"{people} of you" : $"{people} of you, {ready} ready"); ImGui.Spacing();
        // how it's to be: whoever put it up says
        Look.PanelHeading(mine ? "The race" : "The race, as its owner has it", FontAwesomeIcon.Cog, width); ImGui.BeginDisabled(!mine); var laps = g.Laps; var rest = Label("Laps", width); ImGui.SetNextItemWidth(rest); ImGui.SliderInt("##laps", ref laps, 1, 9); rest = Label("Speed", width); var speed = Picks("speed", new[] { "Gentle", "Quick", "Mad" }, g.Speed, rest); var things = g.Things; if(UiToggle("Item boxes", ref things)) { } ImGui.EndDisabled();
        if(mine) { laps = Math.Clamp(laps, 1, 9); var was = (config.RpRaceLaps, config.RpRacePace, config.RpRaceThings); (config.RpRaceLaps, config.RpRacePace, config.RpRaceThings) = (laps, speed, things); if(was != (laps, speed, things) || (g.Laps, g.Speed, g.Things) != (laps, speed, things)) { races.RaceSet(live); Save(); } }
        ImGui.Spacing(); var on = races.raceWish.Ready; var third = (width - Gap) * .36f; if(Button("Get out", FontAwesomeIcon.SignOutAlt, third, Look.Coral)) { races.RaceLeave(); return; } ImGui.SameLine();
        if(starts is { } it) {
            var counts = it.Left >= 0; var secs = $"Starts in {Math.Ceiling(it.Left):0}"; var room = width - Gap - third;
            if(races.RaceMineToStart(live)) {
                if(Look.ToolButton(counts ? secs + ". Stop" : g.Phase == RacePhase.Over ? "Race again" : "Start race", counts ? FontAwesomeIcon.Stopwatch : FontAwesomeIcon.FlagCheckered, room, Look.Teal, active: counts)) { (races.raceWish.Ready, races.raceWish.Race) = (!counts, g.Race); races.Soon(); } Look.PanelOutline(counts);
                if(mine && counts && Button("Start now", FontAwesomeIcon.Play, width, Look.PanelAccent)) keep!.Go(races.RaceNow);
            } else { ImGui.BeginDisabled(); Look.ToolButton(counts ? secs : it.Who.Length > 0 && g.Of(it.Who) is >= 0 and var by ? $"Waiting for {races.Games.Races.Hud.RaceNamed(live, by)}" : "Waiting for the start", counts ? FontAwesomeIcon.Stopwatch : FontAwesomeIcon.HourglassHalf, room, Look.Teal, active: counts); ImGui.EndDisabled(); }
        } else if(Look.ToolButton(on ? people > ready ? $"Ready. Waiting for {people - ready} more" : "Starting race" : g.Phase == RacePhase.Over ? "Race again" : "Ready", on ? FontAwesomeIcon.Check : FontAwesomeIcon.FlagCheckered, width - Gap - third, Look.Teal, active: on)) { races.raceWish.Ready ^= true; races.raceWish.Race = g.Race; races.Soon(); } Look.PanelOutline(on);
    }

    /// <summary>The race whose menu's up: you're in a kart, and it hasn't started or it's over.</summary>
    internal Races.RaceLive? Live() => races.RaceYours(out _, out var kart) is { } live && kart >= 0 && live.World.Told.Phase is RacePhase.Waits or RacePhase.Over && !races.Games.Races.Hud.RacePodiumShown(live) ? live : null;
}
