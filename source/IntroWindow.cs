using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using T = GrabbySlappy.Look;

namespace GrabbySlappy;

// The first time the main window opens: a short introduction, page by page - what it is, consent, keybinds, the
// commands, the Discord. Skip (after a few seconds) or Done: never shown again.
public sealed partial class Plugin {
    internal Window introWindow = null!;

    internal sealed class IntroWindow : Window {
        private readonly Plugin plugin;
        private readonly KeyBindings bindings;
        private int page;
        private double openedAt = -1;
        private const int Pages = 6;
        private const double SkipAfter = 5.0;

        public IntroWindow(Plugin plugin, KeyBindings bindings) : base("Welcome to Slappy & Grabby###GrabbySlappyIntro", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse) {
            this.plugin = plugin;
            this.bindings = bindings;
            Size = new Vector2(600, 540);
            SizeCondition = ImGuiCond.FirstUseEver;
            SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(460, 400), MaximumSize = new Vector2(4000, 4000) };
        }

        public override void OnOpen() { page = 0; openedAt = -1; }

        private void Finish() {
            plugin.config.IntroSeen = true;
            plugin.Save();
            IsOpen = false;
        }

        public override void Draw() {
            var s = T.Scale;
            var now = clock.Elapsed.TotalSeconds;
            if(openedAt < 0) openedAt = now;
            var draw = ImGui.GetWindowDrawList();
            var width = ImGui.GetContentRegionAvail().X;
            var footer = 40 * s;

            // ---- the page's title, which page, a line under it
            var top = ImGui.GetCursorScreenPos();
            T.BigText(draw, top, Titles[page], T.Coral, 1.35f);
            var count = $"{page + 1} / {Pages}";
            draw.AddText(top + new Vector2(width - ImGui.CalcTextSize(count).X, 4 * s), ImGui.GetColorU32(T.Muted), count);
            var lineY = top.Y + ImGui.GetFontSize() * 1.35f + 8 * s;
            draw.AddRectFilledMultiColor(new Vector2(top.X, lineY), new Vector2(top.X + width, lineY + 2 * s),
                ImGui.GetColorU32(T.Coral), ImGui.GetColorU32(T.Amber), ImGui.GetColorU32(T.Amber), ImGui.GetColorU32(T.Coral));
            ImGui.SetCursorScreenPos(new Vector2(top.X, lineY + 12 * s));

            // ---- the page (scrolls when the window's small)
            var changed = false;
            if(ImGui.BeginChild("##intropage", new Vector2(0, ImGui.GetContentRegionAvail().Y - footer), false)) {
                switch(page) {
                    case 0: About(); break;
                    case 1: changed |= Consent(); break;
                    case 2: changed |= Keys(); break;
                    case 3: changed |= Sounds(); break;
                    case 4: Commands(); break;
                    default: Discord(); break;
                }
            }
            ImGui.EndChild();
            if(changed) plugin.Save();

            // ---- the footer: back / next in the middle, skip at the right
            var footTop = ImGui.GetCursorScreenPos() + new Vector2(0, 6 * s);
            var button = new Vector2(110 * s, 30 * s);
            var gap = 10 * s;
            var middle = top.X + width / 2;
            ImGui.SetCursorScreenPos(new Vector2(middle - button.X - gap / 2, footTop.Y));
            if(page > 0) { if(T.TextTile("introback", "Previous", button.X, button.Y, false, T.CoralLit)) page--; }
            else ImGui.Dummy(button);
            ImGui.SetCursorScreenPos(new Vector2(middle + gap / 2, footTop.Y));
            var last = page == Pages - 1;
            if(T.TextTile("intronext", last ? "Done" : "Next", button.X, button.Y, true, last ? T.TealLit : T.CoralLit)) {
                if(last) Finish(); else page++;
            }
            var left = SkipAfter - (now - openedAt);
            var skipText = left > 0 ? $"Skip ({Math.Ceiling(left):0})" : "Skip";
            var skipSize = ImGui.CalcTextSize(skipText) + new Vector2(20 * s, 0);
            ImGui.SetCursorScreenPos(new Vector2(top.X + width - skipSize.X, footTop.Y + (button.Y - ImGui.GetFrameHeight()) / 2));
            if(left > 0) ImGui.BeginDisabled();
            if(ImGui.Button(skipText, new Vector2(skipSize.X, 0))) Finish();
            if(left > 0) ImGui.EndDisabled();
        }

        private static readonly string[] Titles = { "What is Slappy & Grabby?", "Consent comes first", "Keybinds", "Sound settings", "Commands", "Join the Discord" };

        private static void Heading(string text, Vector4 colour) {
            ImGui.Spacing();
            ImGui.TextColored(colour, text);
        }

        private static void Body(string text) {
            ImGui.PushStyleColor(ImGuiCol.Text, T.Soft);
            ImGui.TextWrapped(text);
            ImGui.PopStyleColor();
        }

        private static void About() {
            Body("A SFW and NSFW plugin that moves your character's bones live - for some silly results.");
            Heading("SFW", T.Teal);
            Body("Grab, slap, hold hands, carry others - and kiss them!");
            Heading("NSFW (18+)", T.Amber);
            Body("Grabs and slaps work on NSFW parts too. And the 18+ DPS system makes existing NSFW animations better: things go into the right holes, with jiggle, sounds, expressions and bulges.");
        }

        private bool Consent() {
            var config = plugin.config;
            var s = T.Scale;
            var changed = false;
            Body("Let's go through some settings. Whatever you tick here, your pairs can do to you without asking first.");
            Heading("Following", T.Coral);
            ImGui.TextColored(T.Muted, "Leave these off unless you want every pair to be able to do it.");
            changed |= Row("Hand hold", ref config.DefHandsOk, ref config.AutoDenyHands, "Others take your hand and you follow them");
            changed |= Row("Leash", ref config.DefLeashOk, ref config.AutoDenyLeash, "Like hand holding - on a leash");
            changed |= Row("Carry", ref config.DefCarryOk, ref config.AutoDenyCarry, "Others pick you up and carry you along - or drag you along by your tail");
            Heading("Kiss and touch", T.Teal);
            changed |= Row("Kiss", ref config.DefKissOk, ref config.AutoDenyKiss, "Others can kiss you");
            var noDeny = false;
            changed |= Row("Touch", ref config.DefTouchOk, ref noDeny, "Others can touch you with their hands", false);
            Heading("18+", T.Amber);
            changed |= Row("Undress", ref config.DefUndressOk, ref config.AutoDenyUndress, "People touching you can undress you");
            changed |= Row("DPS", ref config.DefDpsOk, ref config.AutoDenyDps, "Dynamic Penetration System");
            ImGui.Spacing();
            ImGui.TextColored(T.Muted, "Auto deny: their requests get a no right away, without asking you.");
            ImGui.TextColored(T.Muted, "You can change these any time in Settings, on the Consent tab.");
            return changed;

            // (ticked: allowed; unticked: asked first - or, auto deny, refused at once)
            bool Row(string label, ref bool on, ref bool deny, string what, bool denies = true) {
                var result = UiToggle($"{label}##introconsent", ref on);
                if(denies && !on) {
                    ImGui.SameLine(115 * s);
                    result |= UiToggle($"Auto deny##introdeny{label}", ref deny);
                }
                ImGui.SameLine(225 * s);
                ImGui.TextColored(T.Muted, what);
                return result;
            }
        }

        private bool Keys() {
            Body("A lot of the features can be bound to keys.");
            ImGui.Spacing();
            return bindings.DrawKeys();
        }

        private bool Sounds() {
            Body("Slappy has sounds that it plays for slaps, kisses, moving chains and 18+ features - feel free to configure them:");
            return SoundOptions.Sound(plugin.config);
        }

        private static readonly (string Command, string What)[] CommandList = {
            ("/slappy", "Opens this menu"),
            ("/slappy settings", "Opens the settings"),
            ("/slappy dps", "18+ DPS settings"),
            ("/slappy carry", "Carry your target"),
            ("/slappy handhold", "Hold your target's hand"),
            ("/slappy leash", "Take a leash in your hands"),
            ("/slappy fight", "Fight your target"),
            ("/slappy gpose", "Slappy's controls in GPose"),
            ("/slappy phone", "Pulls out a silly phone"),
            ("/slappy cpose", "Switches the pose for hand holding and carrying"),
            ("/slappy kiss", "Kiss mode - your hand kisses wherever it grabs"),
            ("/slappy kiss target", "Kisses your target on the lips for a few seconds"),
            ("/slappy hug", "Wraps your arms round your target - use it again to let go"),
            ("/slappy animsync", "Syncs up the animations of everyone in a DPS"),
            ("/slappy stop", "Lets go of everything"),
        };

        private static void Commands() {
            Body("Slappy also has lots of commands:");
            ImGui.Spacing();
            if(!ImGui.BeginTable("##introcommands", 2, ImGuiTableFlags.SizingFixedFit)) return;
            foreach(var (command, what) in CommandList) {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextColored(T.Teal, command);
                ImGui.TableNextColumn();
                ImGui.TextColored(T.Soft, what);
            }
            ImGui.EndTable();
        }

        private static void Discord() {
            var s = T.Scale;
            var width = ImGui.GetContentRegionAvail().X;
            ImGui.Dummy(new Vector2(1, 30 * s));
            Centred("Join the Discord for feedback, bug reports and suggestions!", T.Soft);
            Centred("Everyone is welcome", T.Soft);
            var draw = ImGui.GetWindowDrawList();
            var at = ImGui.GetCursorScreenPos();
            T.IconText(draw, new Vector2(at.X + width / 2, at.Y + 14 * s), FontAwesomeIcon.Heart, T.Coral, 1.4f);
            ImGui.Dummy(new Vector2(1, 34 * s));
            var size = ImGui.CalcTextSize("Discord") + new Vector2(16 * s, 0);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (width - size.X) / 2);
            if(T.Pill("Discord", T.White, T.DiscordBlue, 32 * s)) Dalamud.Utility.Util.OpenLink(PluginInfo.DiscordInvite);
            // (and the Ko-Fi, under it)
            ImGui.Dummy(new Vector2(1, 22 * s));
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
            var note = PluginInfo.KofiTip;
            var lines = ImGui.CalcTextSize(note, false, width * 0.8f);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (width - lines.X) / 2);
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + lines.X + 1);
            ImGui.TextColored(T.Muted, note);
            ImGui.PopTextWrapPos();
            ImGui.PopTextWrapPos();
            ImGui.Dummy(new Vector2(1, 8 * s));
            var kofi = ImGui.CalcTextSize("Ko-Fi") + new Vector2(16 * s, 0);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (width - kofi.X) / 2);
            if(T.Pill("Ko-Fi", T.White, T.KofiOrange, 32 * s)) Dalamud.Utility.Util.OpenLink(PluginInfo.KofiLink);

            void Centred(string text, Vector4 colour) {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0, (width - ImGui.CalcTextSize(text).X) / 2));
                ImGui.TextColored(colour, text);
            }
        }
    }
}
