using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using T = GrabbySlappy.Plugin.SettingsWindow;

namespace GrabbySlappy;

// Your stats: counted on your own game only, never sent anywhere (but for your Honorific title, if you've one of them) - a card each, given and taken side by side.
public sealed partial class Plugin {
    internal Window statsWindow = null!;
    private bool? requestedStatsTab;

    internal sealed class StatsWindow : ZoomWindow {

        public StatsWindow(Plugin plugin) : base(plugin, "Slappy & Grabby - Stats###GrabbySlappyStats", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse) {
        }

        private static readonly Vector4 HeartRed = new(0.92f, 0.16f, 0.2f, 1f);
        private static readonly Vector4 FlameOrange = new(1f, 0.6f, 0.12f, 1f);

        internal readonly record struct StatRow(FontAwesomeIcon Icon, string What, Vector4 Colour,
            System.Func<Settings,int> Given, string GivenLabel, System.Func<Settings,int> Taken, string TakenLabel);

        internal static readonly StatRow[] sfw = {
            new(FontAwesomeIcon.HandPaper, "Slaps", T.Coral, c => c.StatSlapsGiven, "given", c => c.StatSlapsTaken, "taken"),
            new(FontAwesomeIcon.HandHoldingHeart, "Hands held", T.Coral, c => c.StatHandsHeld, "times", c => -1, string.Empty),
            new(FontAwesomeIcon.Link, "Leashes", T.Teal, c => c.StatLeashesClipped, "clipped on", c => c.StatTimesLeashed, "times leashed"),
            new(FontAwesomeIcon.Heart, "Kisses", T.Teal, c => c.StatKissesGiven, "given", c => c.StatKissesTaken, "received"),
            new(FontAwesomeIcon.Users, "Hugs", T.Coral, c => c.StatHugsGiven, "given", c => c.StatHugsTaken, "received"),
            new(FontAwesomeIcon.FistRaised, "Fights", T.Teal, c => c.StatKills, "kills", c => c.StatDeaths, "deaths"),
        };
        internal static readonly StatRow[] nsfw = {
            new(FontAwesomeIcon.Fire, "Impacts", T.Amber, c => c.StatImpactsGiven, "given", c => c.StatImpactsTaken, "taken"),
            new(FontAwesomeIcon.Kiss, "Sucks", T.Amber, c => c.StatSucksGiven, "given", c => c.StatSucksTaken, "taken"),
            new(FontAwesomeIcon.HandRock, "Strokes", T.Amber, c => c.StatStrokesGiven, "given", c => c.StatStrokesTaken, "received"),
            new(FontAwesomeIcon.Tshirt, "Undressed", T.Coral, c => c.StatUndressed, "times", c => -1, string.Empty),
            new(FontAwesomeIcon.Tint, "Cum", T.White, c => c.StatFilled, "filled", c => c.StatCame, "came"),
            new(FontAwesomeIcon.Heart, "Climax", HeartRed, c => c.StatClimaxes, "times", c => -1, string.Empty),
        };

        protected override void DrawBody() {
            var config = plugin.config;
            var s = T.Scale;
            var rows = sfw;
            if(ImGui.BeginTabBar("##statstabs")) {
                if(ImGui.BeginTabItem("SFW##statssfw", plugin.requestedStatsTab == false ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None)) { rows = sfw; ImGui.EndTabItem(); }
                if(ImGui.BeginTabItem("NSFW##statsnsfw", plugin.requestedStatsTab == true ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None)) { rows = nsfw; ImGui.EndTabItem(); }
                plugin.requestedStatsTab = null;
                ImGui.EndTabBar();
            }
            var width = 380 * s;
            var height = 58 * s;
            var draw = ImGui.GetWindowDrawList();
            foreach(var row in rows) {
                var at = ImGui.GetCursorScreenPos();
                draw.AddRectFilled(at, at + new Vector2(width, height), ImGui.GetColorU32(T.CardBg), 10 * s);
                draw.AddRectFilled(at, at + new Vector2(3 * s, height), ImGui.GetColorU32(row.Colour), 10 * s, ImDrawFlags.RoundCornersLeft);
                T.IconText(draw, at + new Vector2(28 * s, height / 2), row.Icon, row.Colour, 1.4f);
                // (the climax: a heart on fire - a flame over its top corner)
                if(row.What == "Climax") T.IconText(draw, at + new Vector2(36 * s, height / 2 - 9 * s), FontAwesomeIcon.Fire, FlameOrange, 0.8f);
                T.BigText(draw, at + new Vector2(52 * s, (height - ImGui.GetFontSize() * 1.1f) / 2), row.What, T.Soft, 1.1f);
                void Number(float x, int value, string label) {
                    var text = value.ToString("N0");
                    var size = ImGui.CalcTextSize(text) * 1.5f;
                    T.BigText(draw, at + new Vector2(x - size.X / 2, 8 * s), text, T.White, 1.5f);
                    var labelSize = ImGui.CalcTextSize(label);
                    draw.AddText(at + new Vector2(x - labelSize.X / 2, height - labelSize.Y - 7 * s), ImGui.GetColorU32(T.Muted), label);
                }
                var given = row.Given(config);
                var taken = row.Taken(config);
                if(taken >= 0) {
                    Number(width - 150 * s, given, row.GivenLabel);
                    Number(width - 55 * s, taken, row.TakenLabel);
                } else Number(width - 100 * s, given, row.GivenLabel);
                ImGui.Dummy(new Vector2(width, height));
                ImGui.Dummy(new Vector2(1, 2 * s));
            }
            ImGui.TextColored(T.Muted, plugin.mainConfig.HonorificOn ? "Counted on your own game only. Your Honorific title shows the ones in it."
                : "Counted on your own game only - never sent anywhere.");
        }
    }
}
