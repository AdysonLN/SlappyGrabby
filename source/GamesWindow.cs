using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

using static GrabbySlappy.CardTables;

using static GrabbySlappy.BoardTables;

using static GrabbySlappy.PoolTables;

using static GrabbySlappy.Races;

namespace GrabbySlappy;

// The Games window: everything there is to play, a picture of each. One you've put up is lit up here till it's put away. (What each does: its own files. They're props all the same, for whatever else asks.)
internal sealed partial class GameHub {
    private GamesWindow gamesWindow = null!;
    internal static readonly (string Title, FontAwesomeIcon Icon, (string Id, string Name, string Says)[] Games)[] GameList = {
        ("Racing", FontAwesomeIcon.FlagCheckered, new[] { ("rp_race_mountain", "Pinball Pass", "Up to eight of you, in little karts inside a pinball table.") }),
        ("At a table", FontAwesomeIcon.Chair, new[] { ("rp_pooltable", "Pool table", "8-ball for two or four."), ("rp_cardtable", "Poker", "Two to six, for gil you settle yourselves."), (RpJack, "Blackjack", "Against whoever's the bank."), ("rp_roulette", "Roulette", "Up to five against the bank."), ("rp_chess", "Chess", "One against one."), (RpCheckers, "Checkers", "One against one.") }),
        ("Ball and darts", FontAwesomeIcon.BasketballBall, new[] { ("rp_hoop", "Hoop", "Put it up, then take a basketball."), ("rp_basketball", "Basketball", "In your hand: throw it, dribble it."), ("rp_volleyball", "Volleyball", "In your hand: throw it."), ("rp_dartboard", "Dart board", "Put it up by a wall, then take a dart."), ("rp_dart", "Dart", "In your hand: aim and throw.") }),
    };
    /// <summary>Yours of that sort, if it's out.</summary>
    private RpItem? GameOut(string id) { var (type, pose) = RpOfMenu(id); if(id is "rp_chess" or RpCheckers && config.RpBoardGame != (id == RpCheckers ? 1 : 0)) return null; foreach(var i in props.All) if(i.From.Length == 0 && !i.Going && !i.Test && i.P.Type == type && (type != "rp_cardtable" || i.P.Pose == pose)) return i; return null; }
    /// <summary>One of them's out, or there's a fight on.</summary>
    internal bool GamesAny { get { if(its.Fight.On) return true; foreach(var i in props.All) if(i.From.Length == 0 && !i.Going && !i.Test && RpIsGame(i.P.Type)) return true; return false; } }
    internal static bool RpIsGame(string type) { foreach(var g in RpGroups) if(g.Title == RpGamesGroup) foreach(var (id, _) in g.Props) if(id == type) return true; return false; }
    /// <summary>Whose keys those are (GamePanels.AllControls), by what it's played on.</summary>
    internal static string KeysOf(Prop p) => p.Rig.Kind switch { "race" => "racehelp", "pool" => "poolhelp", "hoop" => "ballhelp", "dartboard" => "darthelp", "board" => p.Pose == 1 ? "checkershelp" : "chesshelp", _ => CardKindOf(p) switch { CardKind.Roulette => "roulettehelp", CardKind.Blackjack => "blackjackhelp", _ => "pokerhelp" } };
    internal static string GamePicture(string id) => id[3..];
    private void GamePress(string id) {
        its.Doings.Say(string.Empty); if(SelfActor() is not { } me) return; if(its.Pack.StandsUp(id)) { if(!its.Balls.RpTooSoon()) its.Balls.RpSetUp(id); return; }
        if(props.Held(me.Address, 1) is { } had && had.P.Type == id || props.Held(me.Address, 0) is { } left && left.P.Type == id) { if(GameOut(id) is { } mine) props.Remove(mine.P.Id); return; } var hand = its.Doings.FreeHand(me.Address, 1) ? 1 : its.Doings.FreeHand(me.Address, 0) ? 0 : -1; if(hand < 0) { its.Doings.Say("Your hands are full."); return; } its.Doings.Equip(me.Address, hand, id, 1);
    }

    internal sealed class GamesWindow : FitWindow {
        private readonly GameHub plugin; public GamesWindow(GameHub hub) : base("Games###GrabbySlappyGames") { plugin = hub; }
        public override void OnOpen() => plugin.its.Pack.Ready();

        protected override void Body(float width) {
            var p = plugin; if(!p.config.Enabled) { ImGui.TextDisabled("Enable Slappy to play."); return; }
            if(!p.its.Pack.Ready()) { ImGui.TextDisabled(p.its.Pack.Problem.Length > 0 ? "The games couldn't be loaded. See /xllog." : "Getting the games ready..."); return; }
            var em = ImGui.GetFontSize(); var gap = ImGui.GetStyle().ItemSpacing.X; const int across = 3; var one = new Vector2(MathF.Floor((width - gap * (across - 1)) / across), MathF.Round(6.1f * em));
            foreach(var (title, icon, games) in GameList) {
                Look.PanelHeading(title, icon, width); var n = 0;
                foreach(var (id, name, says) in games) { if(n++ % across != 0) ImGui.SameLine(); var mine = p.GameOut(id); if((games.Length == 1 ? Wide(id, name, says, new(width, MathF.Round(5.2f * em)), mine != null, GamePicture(id)) : Tile(id, name, one, mine != null, GamePicture(id))) && !p.its.QuickBar.Dragging) p.GamePress(id); p.its.QuickBar.DragFrom("prop:" + id); if(mine != null && ImGui.IsItemClicked(ImGuiMouseButton.Right)) { if(p.props.Games.HeldFast(mine)) p.its.Doings.Say(p.Pool.PoolPlayed(mine) ? "There's a game on at yours." : "Yours is locked where it is."); else p.props.Remove(mine.P.Id); } if(!ImGui.IsItemHovered()) continue; var stands = p.its.Pack.StandsUp(id); if(mine == null) PluginTip.Show(name, says, (stands ? "Put it up" : "Take it", "LMB")); else if(stands) PluginTip.Show(name, says, ("In front of you", "LMB"), ("Put away", "RMB")); else PluginTip.Show(name, says, ("Put away", "RMB")); }
                ImGui.Spacing();
            }
            Look.PanelHeading("Fight", FontAwesomeIcon.FistRaised, width); if(Look.ToolButton(p.its.Fight.On ? "You're in a fight" : "Fight your target", FontAwesomeIcon.FistRaised, width, Look.Teal, hint: p.its.Fight.On ? "Invites whoever you target. /slappy fight leave ends it for you." : "Target one of your pairs first. They're asked. (/slappy fight)", high: MathF.Round(2.4f * em))) p.its.Fight.FightCommand(string.Empty); Look.PanelOutline(p.its.Fight.On);
            ImGui.Spacing(); var hides = p.config.RpGameHidesHud; if(UiToggle("Hide the game's bars while I play", ref hides)) { p.config.RpGameHidesHud = hides; p.Save(); } if(ImGui.IsItemHovered()) PluginTip.Text("Health, targets, hot bars and such, while you're in a kart or at a table. Never the chat.");
            var keys = p.config.RpKeysHidden is not { Count: > 0 }; if(UiToggle("Show the controls in games", ref keys)) { p.config.RpKeysHidden = keys ? null : [.. GamePanels.AllControls]; p.Save(); } if(ImGui.IsItemHovered()) PluginTip.Text("A small panel with the keys. Each game's own can be hidden with its cross, and shown again in that game's menu.");
            var line = ImGui.GetCursorPosY(); if(p.its.Doings.Said.Length > 0) { ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled)); ImGui.TextWrapped(p.its.Doings.Said); ImGui.PopStyleColor(); } ImGui.SetCursorPosY(line + 2 * ImGui.GetTextLineHeightWithSpacing()); ImGui.Dummy(Vector2.Zero);   // (room for two lines, said or not)

        }
        private static void Back(ImDrawListPtr draw, Vector2 at, Vector2 size, bool lit, bool over) { var round = 6 * UiScale; draw.AddRectFilled(at, at + size, ImGui.GetColorU32(lit ? Vector4.Lerp(Look.ActionBackground, Look.Teal, over ? .50f : .38f) : over ? Vector4.Lerp(Look.ActionBackground, Vector4.One, .10f) : Look.ActionBackground), round); draw.AddRect(at, at + size, ImGui.GetColorU32(lit ? Look.Teal : new Vector4(1, 1, 1, over ? .35f : .14f)), round); }
        /// <summary>The only one of its sort: as wide as the window, its picture on the left, its name and what it is beside that.</summary>
        private static bool Wide(string id, string name, string says, Vector2 size, bool lit, string picture) {
            var at = ImGui.GetCursorScreenPos(); var pressed = ImGui.InvisibleButton("##game" + id, size); var over = ImGui.IsItemHovered(); var draw = ImGui.GetWindowDrawList(); var em = ImGui.GetFontSize(); Back(draw, at, size, lit, over);
            var side = size.Y * .90f; var low = at + new Vector2(.8f * em, (size.Y - side) / 2); draw.AddImage(BubblePicture(picture, side), low, low + new Vector2(side)); var x = low.X + side + .9f * em; var room = at.X + size.X - .8f * em - x; var tall = ImGui.CalcTextSize(says, false, room).Y; var y = MathF.Round(at.Y + (size.Y - tall - 1.45f * em) / 2);
            draw.AddText(new Vector2(x, y), ImGui.GetColorU32(lit || over ? Vector4.One : new Vector4(.90f, .90f, .92f, 1)), name); draw.AddText(ImGui.GetFont(), em, new Vector2(x, y + 1.45f * em), ImGui.GetColorU32(new Vector4(.90f, .90f, .92f, .62f)), says, room); return pressed;
        }
        /// <summary>A picture with its name under it; lit while it's out.</summary>
        private static bool Tile(string id, string name, Vector2 size, bool lit, string picture) {
            var at = ImGui.GetCursorScreenPos(); var pressed = ImGui.InvisibleButton("##game" + id, size); var over = ImGui.IsItemHovered(); var draw = ImGui.GetWindowDrawList(); var em = ImGui.GetFontSize(); Back(draw, at, size, lit, over);
            var high = size.Y - 1.75f * em; var side = MathF.Min(high, size.X) * .94f; var mid = at + new Vector2(size.X / 2, high / 2 + .10f * em); draw.AddImage(BubblePicture(picture, side), mid - new Vector2(side / 2), mid + new Vector2(side / 2));
            var text = ImGui.CalcTextSize(name); draw.AddText(new Vector2(MathF.Round(at.X + (size.X - text.X) / 2), MathF.Round(at.Y + size.Y - 1.45f * em)), ImGui.GetColorU32(lit || over ? Vector4.One : new Vector4(.90f, .90f, .92f, 1)), name); return pressed;
        }
    }
}
