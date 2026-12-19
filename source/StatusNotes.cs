using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility;

namespace GrabbySlappy;

// Hand lock / Mirror hands status: on screen, as a toast, in the server info bar.
public sealed partial class Plugin {
    private static readonly Vector4 LockColour = new(1f, 0.55f, 0.8f, 1f);
    private static readonly Vector4 MirrorColour = new(0.55f, 0.85f, 1f, 1f);

    internal bool notesMoving;

    private sealed record StatusNote(string Name, string Title, int Key, string After, string ToastText, FontAwesomeIcon Icon, Vector4 Colour,
                                     string OffTitle, string OffText, FontAwesomeIcon OffIcon);

    // Toast texts: two lines each, each narrower than the toast, so every toast is the same height.
    private StatusNote LockNote => new("Hand lock", "Hand lock on", config.HandLockKey, "to let go",
        "Your hands keep holding.\nPress [{0}] to let go.", FontAwesomeIcon.Lock, LockColour,
        "Hand lock off", "Your hands let go.\nPress [{0}] to lock them again.", FontAwesomeIcon.LockOpen);
    private StatusNote MirrorNote => new("Mirror hands", "Mirror hands on", config.UpDownMirrorKey, "to turn off",
        "Group grabs: one side up, one down.\nPress [{0}] to turn it off.", FontAwesomeIcon.ArrowsUpDown, MirrorColour,
        "Mirror hands off", "Group grabs: both sides the same way.\nPress [{0}] to turn it on.", FontAwesomeIcon.ArrowsUpDown);

    private bool LockNoteWanted => config.Enabled && handLock && !config.HideLockNote && !Client.IsGPosing;
    private bool MirrorNoteWanted => config.Enabled && upDownMirror && !config.HideMirrorNote;
    private bool NotesWay(Settings.NoteWays way) => config.StatusNoteWays.HasFlag(way);

    private void UpdateStatusNotes() {
        var toasts = NotesWay(Settings.NoteWays.Toast);
        var sticky = config.StatusNoteWays == Settings.NoteWays.Toast;
        lockToast.Update(LockNote, toasts && LockNoteWanted, handLock, sticky);
        mirrorToast.Update(MirrorNote, toasts && MirrorNoteWanted, upDownMirror, sticky);
        UpdateNoteBars();
        if(notesMoving) { MoveNotes(); return; }
        if(!NotesWay(Settings.NoteWays.OnScreen) || GameGui.GameUiHidden) return;
        var notes = new List<StatusNote>(2);
        if(LockNoteWanted) notes.Add(LockNote);
        if(MirrorNoteWanted) notes.Add(MirrorNote);
        if(notes.Count > 0) DrawNotes(ImGui.GetBackgroundDrawList(), NotesAnchor(), notes, NoteLayoutNow());
    }

    // ---------------------------------------------------------------- on screen

    private static float NoteGap => 3 * UiScale;
    private static float NoteEdge => 2 * UiScale;
    private static float NotePadX => 10 * UiScale;
    private static float NotePadY => 4 * UiScale;
    private static float TitlePx => 16 * UiScale;
    private static float HintPx => 14 * UiScale;
    private static float IconPx => 17 * UiScale;

    // Columns sized from both notes, so every note has the same width and layout.
    private sealed record NoteLayout(float IconW, float TitleW, float CapW, float CapH, Vector2 Size);

    private NoteLayout NoteLayoutNow() {
        var s = UiScale;
        float iconW = 0, titleW = 0, capW = 0, afterW = 0, rowH = 0, capH = 0;
        foreach(var note in new[] { LockNote, MirrorNote }) {
            var icon = Measure(SharpFonts.For(IconPx, true), IconPx, note.Icon.ToIconString());
            var title = Measure(SharpFonts.For(TitlePx), TitlePx, note.Title);
            var key = Measure(SharpFonts.For(HintPx), HintPx, ComboLabel(note.Key));
            var after = Measure(SharpFonts.For(HintPx), HintPx, note.After);
            iconW = MathF.Max(iconW, icon.X);
            titleW = MathF.Max(titleW, title.X);
            capH = MathF.Max(capH, key.Y + 2 * s);
            capW = MathF.Max(capW, MathF.Max(key.X + 8 * s, capH));
            afterW = MathF.Max(afterW, after.X);
            rowH = MathF.Max(rowH, MathF.Max(icon.Y, title.Y));
        }
        rowH = MathF.Max(rowH, capH);
        var width = NoteEdge + NotePadX * 2 + iconW + 6 * s + titleW + 12 * s + capW + 6 * s + afterW;
        return new NoteLayout(iconW, titleW, capW, capH, new Vector2(MathF.Ceiling(width), MathF.Ceiling(rowH + NotePadY * 2)));
    }

    private static Vector2 NotesSize(NoteLayout layout, int count) =>
        new(layout.Size.X, count * layout.Size.Y + (count - 1) * NoteGap);

    private void DrawNotes(ImDrawListPtr draw, Vector2 topMiddle, IReadOnlyList<StatusNote> notes, NoteLayout layout) {
        var y = topMiddle.Y;
        foreach(var note in notes) {
            DrawNote(draw, new Vector2(topMiddle.X, y), note, layout);
            y += layout.Size.Y + NoteGap;
        }
    }

    private Vector2 NotesAnchor() {
        var view = ImGuiHelpers.MainViewport;
        return view.Pos + new Vector2(Math.Clamp(config.NoteX, 0f, 1f) * view.Size.X, Math.Clamp(config.NoteY, 0f, 1f) * view.Size.Y);
    }

    private static Vector2 Measure(ImFontPtr font, float px, string text) {
        ImGui.PushFont(font);
        try { return ImGui.CalcTextSize(text) * (px / ImGui.GetFontSize()); }
        finally { ImGui.PopFont(); }
    }

    private void DrawNote(ImDrawListPtr draw, Vector2 topMiddle, StatusNote note, NoteLayout layout) {
        var s = UiScale;
        var titleFont = SharpFonts.For(TitlePx);
        var hintFont = SharpFonts.For(HintPx);
        var iconFont = SharpFonts.For(IconPx, true);
        var icon = note.Icon.ToIconString();
        var key = ComboLabel(note.Key);
        var min = new Vector2(MathF.Round(topMiddle.X - layout.Size.X / 2), MathF.Round(topMiddle.Y));
        var max = min + layout.Size;
        var round = 5 * s;
        draw.AddRectFilled(min, max, ImGui.GetColorU32(new Vector4(0.05f, 0.05f, 0.07f, 0.9f)), round);
        draw.AddRect(min, max, ImGui.GetColorU32(note.Colour with { W = 0.35f }), round, ImDrawFlags.None, s);
        draw.AddRectFilled(min, new Vector2(min.X + NoteEdge, max.Y), ImGui.GetColorU32(note.Colour), round, ImDrawFlags.RoundCornersLeft);

        var outline = ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.8f));
        var o = MathF.Max(1f, MathF.Round(s));
        var mid = min.Y + layout.Size.Y / 2;
        void Text(ImFontPtr font, float px, float x, uint colour, string text) {
            var p = new Vector2(MathF.Round(x), MathF.Round(mid - Measure(font, px, text).Y / 2));
            draw.AddText(font, px, p + new Vector2(-o, 0), outline, text);
            draw.AddText(font, px, p + new Vector2(o, 0), outline, text);
            draw.AddText(font, px, p + new Vector2(0, -o), outline, text);
            draw.AddText(font, px, p + new Vector2(0, o), outline, text);
            draw.AddText(font, px, p, colour, text);
        }

        var accent = ImGui.GetColorU32(note.Colour);
        var x = min.X + NoteEdge + NotePadX;
        Text(iconFont, IconPx, x + (layout.IconW - Measure(iconFont, IconPx, icon).X) / 2, accent, icon);
        x += layout.IconW + 6 * s;
        Text(titleFont, TitlePx, x, accent, note.Title);
        x += layout.TitleW + 12 * s;

        var keySize = Measure(hintFont, HintPx, key);
        var capSize = new Vector2(MathF.Max(keySize.X + 8 * s, layout.CapH), layout.CapH);
        var capMin = new Vector2(MathF.Round(x), MathF.Round(mid - capSize.Y / 2));
        draw.AddRectFilled(capMin, capMin + capSize, ImGui.GetColorU32(new Vector4(0.92f, 0.92f, 0.95f, 1f)), 2 * s);
        var keyAt = capMin + (capSize - keySize) / 2;
        draw.AddText(hintFont, HintPx, new Vector2(MathF.Round(keyAt.X), MathF.Round(keyAt.Y)), ImGui.GetColorU32(new Vector4(0.08f, 0.08f, 0.1f, 1f)), key);
        x += layout.CapW + 6 * s;
        Text(hintFont, HintPx, x, ImGui.GetColorU32(new Vector4(0.85f, 0.85f, 0.85f, 1f)), note.After);
    }

    private void MoveNotes() {
        var s = UiScale;
        var view = ImGuiHelpers.MainViewport;
        var both = new[] { LockNote, MirrorNote };
        var layout = NoteLayoutNow();
        var size = NotesSize(layout, both.Length);
        var pad = 8 * s;
        var anchor = NotesAnchor();
        ImGui.SetNextWindowPos(new Vector2(anchor.X - size.X / 2 - pad, anchor.Y - pad));
        ImGui.SetNextWindowBgAlpha(0.35f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(pad, pad));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10 * s);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings |
                                       ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove;
        try {
            if(!ImGui.Begin("##slappymovenotes", flags)) return;
            var at = ImGui.GetCursorScreenPos();
            ImGui.InvisibleButton("##notesdrag", size);
            if(ImGui.IsItemHovered() || ImGui.IsItemActive()) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            if(ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0)) {
                var top = anchor + ImGui.GetIO().MouseDelta;
                var half = MathF.Min(size.X / 2 + pad, view.Size.X / 2);
                top.X = Math.Clamp(top.X, view.Pos.X + half, view.Pos.X + view.Size.X - half);
                top.Y = Math.Clamp(top.Y, view.Pos.Y + pad, MathF.Max(view.Pos.Y + pad, view.Pos.Y + view.Size.Y - ImGui.GetWindowSize().Y + pad));
                config.NoteX = (top.X - view.Pos.X) / view.Size.X;
                config.NoteY = (top.Y - view.Pos.Y) / view.Size.Y;
            }
            if(ImGui.IsItemDeactivated()) Save();
            var draw = ImGui.GetWindowDrawList();
            DrawNotes(draw, new Vector2(at.X + size.X / 2, at.Y), both, layout);
            var frameMin = ImGui.GetWindowPos();
            draw.AddRect(frameMin, frameMin + ImGui.GetWindowSize(), ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.6f)), 10 * s, ImDrawFlags.None, 1.5f * s);
            ImGui.TextUnformatted("Drag to move the notes");
            if(ImGui.Button("Done##notesdone")) { notesMoving = false; Save(); }
            ImGui.SameLine();
            if(ImGui.Button("Reset position##notesreset")) { ResetNotesPosition(); Save(); }
        } finally {
            ImGui.End();
            ImGui.PopStyleVar(2);
        }
    }

    internal void ResetNotesPosition() {
        var start = new Settings();
        config.NoteX = start.NoteX;
        config.NoteY = start.NoteY;
    }

    // ---------------------------------------------------------------- toasts

    private readonly NoteToast lockToast = new(), mirrorToast = new();

    // Toast as the only way: stays while the mode is on. With another way: shown for a few seconds. One toast per mode,
    // changed in place between on and off so it doesn't move.
    private sealed class NoteToast {
        private static readonly TimeSpan OnTime = TimeSpan.FromSeconds(5), OffTime = TimeSpan.FromSeconds(3);
        private const string ToastWidthText = "The width of this text will decide the width";   // (Dalamud's NotificationWidthMeasurementString)
        private IActiveNotification? toast;
        private bool showingOn, active, onSticky, closedByUser, timedShown;

        public void Update(StatusNote note, bool wanted, bool on, bool sticky) {
            if(toast?.DismissReason is { } reason) {
                closedByUser |= showingOn && reason == NotificationDismissReason.Manual;
                toast = null;
            }
            if(!wanted && !active) return;
            var (onText, offText) = SameHeight(string.Format(note.ToastText, ComboLabel(note.Key)), string.Format(note.OffText, ComboLabel(note.Key)));
            if(!wanted) {
                active = false;
                if(!on && (sticky || (toast != null && showingOn))) Set(note.OffTitle, offText, note.OffIcon, OffTime, false);
                else if(showingOn) Dismiss();
                return;
            }
            if(!active) {
                active = true;
                closedByUser = timedShown = false;
            }
            if(toast != null && showingOn) {
                if(onSticky && !sticky) Dismiss();
                else { if(toast.Content != onText) toast.Content = onText; return; }
            }
            if(sticky ? closedByUser : timedShown) return;
            Set(note.Title, onText, note.Icon, sticky ? null : OnTime, true);
            onSticky = sticky;
            timedShown = true;
        }

        private void Set(string title, string text, FontAwesomeIcon icon, TimeSpan? time, bool isOn) {
            var expiry = time is { } t ? DateTime.Now + t : DateTime.MaxValue;
            if(toast == null) {
                toast = Notifications.AddNotification(new Notification {
                    Title = title,
                    Content = text,
                    MinimizedText = title,
                    Icon = INotificationIcon.From(icon),
                    Type = NotificationType.Info,
                    InitialDuration = TimeSpan.MaxValue,
                    HardExpiry = expiry,
                    ShowIndeterminateIfNoExpiry = false,
                    Minimized = false,
                    UserDismissable = true,
                });
            } else {
                toast.Title = title;
                toast.Content = text;
                toast.MinimizedText = title;
                toast.Icon = INotificationIcon.From(icon);
                toast.HardExpiry = expiry;
            }
            showingOn = isOn;
        }

        // A long key can wrap a line: the shorter text gets an empty line to match.
        private static (string, string) SameHeight(string a, string b) {
            var width = ImGui.CalcTextSize(ToastWidthText).X;
            int Lines(string text) => (int)MathF.Round(ImGui.CalcTextSize(text, false, width).Y / ImGui.GetTextLineHeight());
            var (la, lb) = (Lines(a), Lines(b));
            for(; la < lb; la++) a += "\n ";
            for(; lb < la; lb++) b += "\n ";
            return (a, b);
        }

        private void Dismiss() {
            if(toast is { DismissReason: null }) toast.DismissNow();
            toast = null;
        }

        public void Close() {
            Dismiss();
            active = false;
        }
    }

    private void CloseNoteToasts() {
        lockToast.Close();
        mirrorToast.Close();
    }

    // ---------------------------------------------------------------- server info bar

    private IDtrBarEntry? lockBar, mirrorBar;
    private string lockBarTip = "", mirrorBarTip = "";
    private volatile bool lockBarClicked, mirrorBarClicked;
    private const ushort BarOffColour = 3;

    private void UpdateNoteBars() {
        if(lockBarClicked) { lockBarClicked = false; if(handLock) UnlockGrabs(); else if(config.Enabled) handLock = true; }
        if(mirrorBarClicked) { mirrorBarClicked = false; upDownMirror = !upDownMirror; }
        var bar = NotesWay(Settings.NoteWays.InfoBar) && config.Enabled;
        if(bar && !Client.IsGPosing) SetNoteBar(ref lockBar, ref lockBarTip, LockNote, SeIconChar.BoxedLetterL, handLock, () => lockBarClicked = true);
        else RemoveNoteBar(ref lockBar);
        if(bar) SetNoteBar(ref mirrorBar, ref mirrorBarTip, MirrorNote, SeIconChar.BoxedLetterM, upDownMirror, () => mirrorBarClicked = true);
        else RemoveNoteBar(ref mirrorBar);
    }

    private static void SetNoteBar(ref IDtrBarEntry? entry, ref string shownTip, StatusNote note, SeIconChar icon, bool on, Action clicked) {
        if(entry == null) {
            entry = DtrBar.Get("Slappy & Grabby: " + note.Name);
            entry.OnClick = _ => clicked();
            shownTip = "";
        }
        var tip = $"{note.Name}: {(on ? "on" : "off")}. Click to turn {(on ? "off" : "on")}.";
        if(shownTip == tip) return;
        shownTip = tip;
        var glyph = ((char)icon).ToString();
        var text = new SeStringBuilder();
        if(on) text.AddText(glyph);
        else text.AddUiForeground(BarOffColour).AddText(glyph).AddUiForegroundOff();
        entry.Text = text.Build();
        entry.Tooltip = new SeStringBuilder().AddText(tip).Build();
        entry.Shown = true;
    }

    private static void RemoveNoteBar(ref IDtrBarEntry? entry) {
        if(entry == null) return;
        try { entry.Remove(); } catch(Exception) { }
        entry = null;
    }

    private void RemoveNoteBars() {
        RemoveNoteBar(ref lockBar);
        RemoveNoteBar(ref mirrorBar);
    }
}
