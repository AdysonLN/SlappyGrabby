using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.ImGuiNotification.EventArgs;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace GrabbySlappy;

/// <summary>Queues and displays pair permission prompts and stores once, always, or denied consent rules across interactions.</summary>
internal sealed partial class Consents {
    internal enum ConsentChoice { Pending, Once, Always, Deny }

    private sealed class ConsentToast(RemotePlayer player, string name, string message, bool fight, int token, Action? extra) {
        private readonly nint actor = player.BoundActor;
        private readonly long born = Environment.TickCount64;
        private readonly IActiveNotification notification = Notifications.AddNotification(new Notification {
            Title = fight ? "Fight invitation" : "Permission request",
            MinimizedText = $"{name} {message}",
            Content = $"{name} {message}",
            Type = NotificationType.Info,
            InitialDuration = TimeSpan.MaxValue,
            ShowIndeterminateIfNoExpiry = false,
            Minimized = false,
            UserDismissable = true,
        });

        public bool Seen;
        private ConsentChoice choice;

        public bool Matches(RemotePlayer current, string currentName, string question, int requestToken) =>
            token == requestToken && current == player && actor == current.BoundActor && name == currentName && message == question;

        public void Show() => notification.DrawActions += Draw;

        private void Draw(INotificationDrawArgs _) {
            if(notification.DismissReason != null || choice != ConsentChoice.Pending) return;
            if(extra != null) { ImGui.Spacing(); extra(); ImGui.Spacing(); }
            choice = ConsentButtons(fight, true, Environment.TickCount64 - born > ConsentStill * 1000);
            if(choice != ConsentChoice.Pending) notification.DismissNow();
        }

        public ConsentChoice Answer => choice != ConsentChoice.Pending ? choice :
            notification.DismissReason != null ? ConsentChoice.Deny : ConsentChoice.Pending;

        public void Close() {
            notification.DrawActions -= Draw;
            if(notification.DismissReason == null) notification.DismissNow();
        }
    }

    private readonly Dictionary<string, ConsentToast> consentToasts = new();
    private readonly Dictionary<string, (string Asked, double At)> consentHeard = new();

    // Apply a button press only when the original request is still eligible on the next update.
    internal ConsentChoice ConsentPrompt(string id, RemotePlayer remote, string name, string message, int token = 0, Action? extra = null) {
        // (one at a time, whoever asks: the others wait their turn - ConsentRules.cs)
        if(!ConsentTurn(id, remote.Uid, message, token, out var armed)) return ConsentChoice.Pending;
        ConsentSoundFor(id, remote, name, message, consentLine[0]);
        var given = ConsentShown(id, remote, name, message, token, extra, armed);
        if(given != ConsentChoice.Pending) Log.Act("consent", $"{around.Names.Who(remote)}, about {new OurText(id)}: {given}");
        return given;
    }

    private ConsentChoice ConsentShown(string id, RemotePlayer remote, string name, string message, int token, Action? extra, bool armed) {
        var fight = id == "fight";
        if(config.ConsentNotifications == Settings.ConsentDisplay.DalamudToast) {
            if(!consentToasts.TryGetValue(id, out var toast) || !toast.Matches(remote, name, message, token)) {
                toast?.Close();
                consentToasts[id] = toast = new ConsentToast(remote, name, message, fight, token, extra);
                toast.Show();
            }
            var answer = toast.Answer;
            toast.Seen = answer == ConsentChoice.Pending;
            return answer;
        }

        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size / 2, ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse;
        var visible = ImGui.Begin($"##{id}prompt", flags);
        try {
            if(!visible) return ConsentChoice.Pending;
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.85f, 1f), name);
            ImGui.SameLine(0, 4);
            ImGui.TextUnformatted(message);
            ImGui.Spacing();
            if(extra != null) { extra(); ImGui.Spacing(); }
            // (each question's buttons its own: pressed on one, let go over the next is no answer to it)
            ImGui.PushID(remote.Uid);
            ImGui.PushID(message);
            ImGui.PushID(token);
            try { return ConsentButtons(fight, false, armed); }
            finally { ImGui.PopID(); ImGui.PopID(); ImGui.PopID(); }
        } finally { ImGui.End(); }
    }

    /// <summary>A request that's new - not the one shown a moment ago, nor one whose turn has come again: its sound, once.</summary>
    private void ConsentSoundFor(string id, RemotePlayer remote, string name, string message, ConsentWait turn) {
        var now = clock.Elapsed.TotalSeconds;
        var asked = $"{remote.Uid}|{name}|{message}";
        var fresh = !consentHeard.TryGetValue(id, out var was) || was.Asked != asked || now - was.At > 1.0;
        consentHeard[id] = (asked, now);
        fresh &= !turn.Heard;
        turn.Heard = true;
        if(!fresh) return;
        Log.Act("consent", $"{around.Names.Who(remote)} asks you about {new OurText(id)}");
        PlayConsentSound(config.ConsentSound);
    }

    /// <summary>One of the game's chat sounds, <se.1> to <se.16> - 0: none.</summary>
    internal static void PlayConsentSound(int sound) {
        if(sound is < 1 or > 16) return;
        try { UIGlobals.PlayChatSoundEffect((uint)sound); }
        catch(Exception ex) { Log.Warning($"[consent] sound {sound}: {ex}"); }
    }

    internal void CloseConsentToasts(bool all = false) {
        foreach(var (id, toast) in consentToasts) {
            if(!all && config.Enabled && config.ConsentNotifications == Settings.ConsentDisplay.DalamudToast && toast.Seen) {
                toast.Seen = false;
                continue;
            }
            consentToasts.Remove(id);
            toast.Close();
        }
    }

    /// <summary>(Not armed: there to be read, a moment before they can be pressed.)</summary>
    internal static ConsentChoice ConsentButtons(bool fight, bool toast, bool armed) {
        if(armed) return ConsentButtons(fight, toast);
        ImGui.BeginDisabled();
        try { ConsentButtons(fight, toast); return ConsentChoice.Pending; }
        finally { ImGui.EndDisabled(); }
    }

    internal static ConsentChoice ConsentButtons(bool fight, bool toast) {
        var count = fight ? 2 : 3;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var available = ImGui.GetContentRegionAvail().X;
        var width = 120 * UiScale;
        var stack = false;
        if(toast) {
            width = (available - gap * (count - 1)) / count;
            stack = width < ImGui.CalcTextSize(fight ? "Fight!" : "Always Accept").X + 2 * ImGui.GetStyle().FramePadding.X;
            if(stack) width = available;
        } else {
            var free = available - width * count - gap * (count - 1);
            if(free > 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + free / 2);
        }
        var size = new Vector2(width, 0);
        if(fight ? ImGui.Button("Fight!", size) : ColoredButton("Accept Once", new Vector4(0.08f, 0.45f, 0.23f, 1)))
            return ConsentChoice.Once;
        if(!stack) ImGui.SameLine();
        if(!fight) {
            if(ColoredButton("Always Accept", new Vector4(1f, 0.82f, 0.18f, 1), true)) return ConsentChoice.Always;
            if(!stack) ImGui.SameLine();
        }
        return ColoredButton(fight ? "No" : "Deny", new Vector4(0.69f, 0.15f, 0.18f, 1))
            ? ConsentChoice.Deny : ConsentChoice.Pending;

        bool ColoredButton(string label, Vector4 color, bool darkText = false) {
            if(darkText) ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.1f, 0.08f, 0.02f, 1));
            ImGui.PushStyleColor(ImGuiCol.Button, color);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Vector4.Lerp(color, Vector4.One, 0.14f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, color * new Vector4(0.8f, 0.8f, 0.8f, 1));
            try { return ImGui.Button(label, size); }
            finally { ImGui.PopStyleColor(darkText ? 4 : 3); }
        }
    }
}
