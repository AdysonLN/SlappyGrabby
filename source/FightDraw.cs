using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface;

namespace GrabbySlappy;

// The fight on screen: the health bars over the fighters' heads, the numbers that float up off a hit, the fight bar
// (the moves - movable, like the phone's bars), the invite and the knocked-out prompt.
internal sealed partial class Fight {
    internal void Accept(RemotePlayer remote, string name, double now) {
        if(pairs.IdentOf(remote.Owner) is { Length: > 0 } ident) {
            if(!fightOn) FightStart();
            fightGone.Remove(ident);
            FightAdd(ident, now);
            Say($"[Slappy & Grabby] You're now fighting {name}! Use keys 1-5 and F, or the fight bar. Use /slappy fight leave to exit.");
        }
    }

    internal bool HasOverheads => Active || fightNumbers.Count > 0;

    internal void DrawOverheads(nint self, double now, float scale) {
        if(Active) {
            DrawFightBarOver(self, fightMe, now, true, scale);
            if(fightSparring.Fighting) DrawFightBarOver(fightSparring.Who, fightSparring.Side, now, false, scale);
            foreach(var (ident, remote) in fightByIdent)
                if(fightGroup.ContainsKey(ident) && remote.Fight.In) DrawFightBarOver(remote.Owner, remote.Fight, now, false, scale);
        }
        DrawFightNumbers(now, scale);
    }

    /// <summary>Where a fighter's head is on screen (as posed this frame - on the floor too).</summary>
    private bool FightHeadOnScreen(nint actor, FightSide side, double now, float above, out Vector2 at) {
        at = default;
        Vector3 head;
        if(now - side.HeadAt < 0.5) head = side.Head;
        else if(Root(actor, out var root, out _, out var size)) head = root + Vector3.UnitY * 1.6f * size.Y;
        else return false;
        return GameGui.WorldToScreen(head + Vector3.UnitY * above, out at);
    }

    private void DrawFightBarOver(nint actor, FightSide side, double now, bool mine, float scale) {
        if(actor == 0 || !FightHeadOnScreen(actor, side, now, 0.34f, out var at)) return;
        var draw = ImGui.GetForegroundDrawList();
        var size = new Vector2(96, 9) * scale;
        var min = at - new Vector2(size.X / 2, size.Y);
        var max = min + size;
        var share = Math.Clamp(side.Hp / (float)FightMaxHp, 0f, 1f);
        var pad = new Vector2(5 * scale, ImGui.GetTextLineHeight() + 6 * scale);
        var top = min - pad;
        var panel = size + pad + new Vector2(5 * scale);
        draw.AddRectFilled(top, top + panel, 0xF2171616, 5 * scale);
        draw.AddRect(top, top + panel, mine ? 0xFFD9D9D9u : 0x38FFFFFFu, 5 * scale);
        draw.AddRectFilled(min, max, 0x38FFFFFF, 2 * scale);
        // (green, through yellow, to red as it empties)
        var colour = ImGui.GetColorU32(new Vector4(Math.Clamp(2 - 2 * share, 0, 1) * 0.9f + 0.1f, Math.Clamp(2 * share, 0, 1) * 0.8f, 0.15f, 1f));
        if(share > 0) draw.AddRectFilled(min, new Vector2(min.X + size.X * share, max.Y), colour, 2 * scale);
        var tag = side.Down ? "  KO" : side.Stagger ? "  Staggered" : side.Block ? "  Block" : string.Empty;
        Span<char> label = stackalloc char[24];
        label.TryWrite($"{side.Hp}{tag}", out var length);
        var text = label[..length];
        var textSize = ImGui.CalcTextSize(text);
        var textAt = new Vector2(at.X - textSize.X / 2, min.Y - textSize.Y - 2 * scale);
        draw.AddText(textAt + new Vector2(1, 1), 0xE0000000, text);
        draw.AddText(textAt, side.Down ? 0xFF6060FF : side.Stagger ? 0xFF40C0FF : 0xFFFFFFFF, text);
    }

    private void DrawFightNumbers(double now, float scale) {
        if(fightNumbers.Count == 0) return;
        var draw = ImGui.GetForegroundDrawList();
        foreach(var (actor, text, colour, at, size) in fightNumbers) {
            var age = (float)(now - at);
            if(age < 0 || age > 1.1f) continue;
            FightSide? side = null;
            if(Objects.LocalPlayer is { } self && self.Address == actor) side = fightMe;
            else if(actor == fightSparring.Who && actor != 0) side = fightSparring.Side;
            else if(pairs.For(actor) is { } remote) side = remote.Fight;
            if(side == null || !FightHeadOnScreen(actor, side, now, 0.62f, out var screen)) continue;
            var textSize = ImGui.CalcTextSize(text);
            // (up and a little out, quick at first; gone in the last third)
            var rise = (1 - MathF.Pow(1 - age / 1.1f, 2)) * 46 * scale * size;
            var drawAt = new Vector2(screen.X - textSize.X / 2 + ((actor.GetHashCode() ^ text.GetHashCode()) % 17 - 8) * scale, screen.Y - rise);
            var alpha = (uint)(Math.Clamp((1.1f - age) / 0.35f, 0f, 1f) * 255);
            draw.AddText(drawAt + new Vector2(1, 1), alpha << 24, text);
            draw.AddText(drawAt, (colour & 0x00FFFFFF) | (alpha << 24), text);
        }
    }

    internal void ExpireNumbers(double now) {
        for(var i = fightNumbers.Count - 1; i >= 0; i--)
            if(now - fightNumbers[i].At > 1.1) fightNumbers.RemoveAt(i);
    }
}

/// <summary>Draws the draggable fight action bar, knockout countdown overlay, overhead bars, and fight invite prompts.</summary>
internal sealed class FightWindow(Fight fight, Consents consents, Settings config, Action Save, Pairs pairs) {
    private static readonly string[] FightKeyNames = { "1", "2", "3", "4", "5", "F" };
    private static readonly string[][] MoveLines = Array.ConvertAll(FightMoves, static move => move.Name.Split(' '));
    private static readonly string[] BlockLines = { "Block" };
    private static readonly string DragButton = Dalamud.Interface.FontAwesomeExtensions.ToIconString(Dalamud.Interface.FontAwesomeIcon.ArrowsAlt) + "##fightmove";
    private static readonly (string Label, string Key)[] DragActions = { ("Move", "Drag"), ("Reset to bottom center", "Double LMB") };
    private readonly string?[] buttonTips = new string?[FightKeyNames.Length];
    private Vector2? fightBarDrag;

    internal void UpdateFight() {
        var now = clock.Elapsed.TotalSeconds;
        if(!fight.UpdateFight(now, consents.FightAsked)) { consents.EndFightAsk(); return; }
        UpdateFightAsk(now);
        fight.ExpireNumbers(now);
        DrawFight(now);
    }

    private readonly GameView fightHelp = new("fighthelp");
    private void DrawFight(double now) {
        if(Objects.LocalPlayer is not { } self) return;
        if(fight.HasOverheads) fight.DrawOverheads(self.Address, now, UiScale);
        if(GameGui.GameUiHidden) return;
        if(fight.ShowBar) {
            GamePanels.Controls(ImGui.GetBackgroundDrawList(), fightHelp, config, Save, GameRoom.Now, "Fight controls", UiScale, 1, "",
                ("1", FightMoves[0].Name), ("2", FightMoves[1].Name), ("3", FightMoves[2].Name), ("4", FightMoves[3].Name),
                ("5", "Heal"), ("F", "Hold to block"));
            DrawFightBar(now);
        }
        else fight.BlockButton(false);
        if(fight.Down) DrawKnockedOut(now);
    }

    // ---------------------------------------------------------------- the fight bar

    private void DrawFightBar(double now) {
        var viewport = ImGui.GetMainViewport();
        var views = config.RpGameViews ??= new();
        var zoom = GameWindowTools.Scale(views, "fightbar");
        using var scaled = new WindowScale.WindowZoom(zoom);
        var scale = UiScale;
        var style = ImGui.GetStyle();
        var button = new Vector2(62, 62) * scale;
        var small = new Vector2(24 * scale, button.Y);
        var bar = new Vector2(button.X * 6 + small.X * 2 + style.ItemSpacing.X * 7 + style.WindowPadding.X * 2, button.Y + style.WindowPadding.Y * 2);
        var barAt = fightBarDrag ?? (config.FightBarAt is { } set ? viewport.Pos + set * viewport.Size
            : viewport.Pos + new Vector2((viewport.Size.X - bar.X) / 2, viewport.Size.Y * 0.74f));
        barAt = Vector2.Clamp(barAt, viewport.Pos, viewport.Pos + viewport.Size - bar);
        ImGui.SetNextWindowPos(barAt, ImGuiCond.Always);
        ImGui.SetNextWindowSize(bar, ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0f);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
                    ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoNav;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10 * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8 * scale);
        if(ImGui.Begin("##slappyfight", flags)) {
            var over = fightBarDrag == null && ImGui.IsWindowHovered();
            if(GameWindowTools.Zoom(views, "fightbar", barAt, barAt + bar, zoom, over, window: true)) Save();
            if(GameWindowTools.ResetMenu("fightbar", over && ImGui.IsMouseClicked(ImGuiMouseButton.Right))) {
                config.FightBarAt = null;
                Save();
            }
            using var fonts = SharpFonts.Begin(zoom);
            GamePanels.Panel(ImGui.GetWindowDrawList(), ImGui.GetWindowPos(), bar, scale, 1);
            // the handle: drag it to move the bar (double-click: back to where it starts)
            using(SharpFonts.Icon()) ImGui.Button(DragButton, small);
            if(ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0)) {
                fightBarDrag = (fightBarDrag ?? barAt) + ImGui.GetIO().MouseDelta;
            } else if(fightBarDrag is { } dropped) {
                fightBarDrag = null;
                config.FightBarAt = (Vector2.Clamp(dropped, viewport.Pos, viewport.Pos + viewport.Size - bar) - viewport.Pos) / viewport.Size;
                Save();
            }
            if(ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) { fightBarDrag = null; config.FightBarAt = null; Save(); }
            if(ImGui.IsItemHovered() && !ImGui.IsItemActive()) PluginTip.Show("Fight bar", null, DragActions);

            var blockHeld = false;
            for(var i = 0; i < 6; i++) {
                ImGui.SameLine();
                var pressed = FightButton(i, button, now, out var held);
                if(i == FightBlock) blockHeld = held;
                else if(pressed) fight.FightUse(i);
            }
            fight.BlockButton(blockHeld);

            ImGui.SameLine();
            if(Look.ActionButton("##fightleave", FontAwesomeIcon.Times, null, small, false, Look.Coral, Look.ActionBackground)) fight.FightEnd("You left the fight.");
            if(ImGui.IsItemHovered()) PluginTip.Action("Leave fight");
        }
        ImGui.End();
        ImGui.PopStyleVar(2);
    }

    /// <summary>One of the bar's buttons: what it is, its key, and its cooldown wiping off it.</summary>
    private bool FightButton(int which, Vector2 size, double now, out bool held) {
        var scale = UiScale;
        var pressed = ImGui.InvisibleButton($"##fightbutton{which}", size);
        held = ImGui.IsItemActive();
        var hovered = ImGui.IsItemHovered();
        Vector2 min = ImGui.GetItemRectMin(), max = ImGui.GetItemRectMax();
        var draw = ImGui.GetWindowDrawList();
        var cooldown = which < FightMoves.Length ? FightMoves[which].Cooldown : which == FightHeal ? FightHealCooldown : 0f;
        var left = which < 5 ? (float)Math.Max(0, fight.ReadyAt(which) - now) : 0f;
        var off = fight.FightCantAct || (which < FightHeal && fight.Blocking);
        var on = which == FightBlock && fight.Blocking;
        GamePanels.Action(draw, (min + max) / 2, size / 2, scale, off ? .55f : 1, hovered && !off, on);
        var ink = off ? 0xFF808080u : 0xFFFFFFFFu;
        if(which == FightHeal) {
            // a green +
            var centre = (min + max) / 2 + new Vector2(0, 3 * scale);
            float arm = 15 * scale, thick = 5 * scale;
            var green = off ? 0xFF407040u : 0xFF50E050u;
            draw.AddRectFilled(centre - new Vector2(arm, thick), centre + new Vector2(arm, thick), green, 2 * scale);
            draw.AddRectFilled(centre - new Vector2(thick, arm), centre + new Vector2(thick, arm), green, 2 * scale);
        } else {
            var lines = which == FightBlock ? BlockLines : MoveLines[which];
            var lineHeight = ImGui.GetTextLineHeight();
            var top = (min.Y + max.Y) / 2 - lineHeight * lines.Length / 2 + 5 * scale;
            for(var l = 0; l < lines.Length; l++) {
                var width = ImGui.CalcTextSize(lines[l]).X;
                draw.AddText(new Vector2((min.X + max.X - width) / 2, top + l * lineHeight), ink, lines[l]);
            }
        }
        // its key, top left
        draw.AddText(min + new Vector2(5, 2) * scale, 0xFF60D0FFu, FightKeyNames[which]);
        // the cooldown: a shade wiping down off it, and the seconds left
        if(left > 0 && cooldown > 0) {
            var share = Math.Clamp(left / cooldown, 0f, 1f);
            draw.AddRectFilled(new Vector2(min.X, max.Y - (max.Y - min.Y) * share), max, 0xB0000000, 5 * scale);
            if(cooldown >= 1) {
                Span<char> label = stackalloc char[16];
                int length;
                if(left >= 10) MathF.Ceiling(left).TryFormat(label, out length, "0");
                else left.TryFormat(label, out length, "0.0", System.Globalization.CultureInfo.InvariantCulture);
                var seconds = label[..length];
                var width = ImGui.CalcTextSize(seconds).X;
                draw.AddText(new Vector2((min.X + max.X - width) / 2, max.Y - ImGui.GetTextLineHeight() - 3 * scale), 0xFFFFFFFFu, seconds);
            }
        }
        if(hovered) PluginTip.Text(buttonTips[which] ??= FightTip(which));
        return pressed && !off;
    }

    private static string FightTip(int which) {
        if(which == FightHeal) return $"Heal [{FightKeyNames[which]}]\n+{FightHealBy} HP ({FightHealCooldown:0}s cooldown).";
        if(which == FightBlock) return $"Block [{FightKeyNames[which]}] (hold)\nReduces incoming damage and prevents stagger. Can't attack while blocking.";
        var move = FightMoves[which];
        return $"{move.Name} [{FightKeyNames[which]}]\n{move.Damage} damage ({move.Cooldown:0.#}s cooldown)." +
            (move.Stagger > 0 ? $"\n{move.Stagger * 100:0}% chance to stagger (can't move or attack for {FightStaggerTime:0}s)." : string.Empty);
    }

    // ---------------------------------------------------------------- prompts

    /// <summary>A pair's invite waiting: accept (you're in their fight) or deny.</summary>
    private void UpdateFightAsk(double now) {
        if(consents.FightInvitation(now) is not { } remote) return;
        var name = pairs.NameOf(remote.Owner);
        var message = "wants to fight you.";
        var answer = consents.ConsentPrompt("fight", remote, name, message);
        if(answer == ConsentChoice.Once) {
            fight.Accept(remote, name, now);
            consents.EndFightAsk();
        }
        if(answer == ConsentChoice.Deny) {
            consents.DenyConsent(ConsentKind.Fight, remote.Uid);
            consents.EndFightAsk();
        }
    }

    /// <summary>Knocked out: nothing to do but get up - once the wait's over.</summary>
    private void DrawKnockedOut(double now) {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size * new Vector2(0.5f, 0.42f), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse;
        if(!ImGui.Begin("##fightdown", flags)) { ImGui.End(); return; }
        try {
            var width = 242 * UiScale;
            Look.PanelHeading("Knocked out", FontAwesomeIcon.Flag, width);
            ImGui.TextDisabled("Getting up ends your fight.");
            ImGui.Spacing();
            var wait = fight.ReviveAt - now;
            ImGui.BeginDisabled(wait > 0);
            try {
                var label = wait > 0 ? $"Get up in {Math.Ceiling(wait)}s" : "Get up";
                if(Look.ActionButton("##fightrevive", FontAwesomeIcon.ArrowUp, label, new(width, ImGui.GetFrameHeight() * 1.4f),
                    false, Look.Teal, Look.ActionBackground) && wait <= 0) fight.FightRevive();
            } finally { ImGui.EndDisabled(); }
        } finally { ImGui.End(); }
    }
}
