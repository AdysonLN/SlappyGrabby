using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

public sealed partial class Plugin
{
    internal enum DuoKind { HighFive, Shake, Rps, Bump, Pinky, Heart, Double, Kiss, Secret, Thumb, Forehead, Clap, Mirror }
    private static readonly string[] DuoNames = ["High Five", "Handshake", "Rock Paper Scissors", "Fist Bump",
        "Pinky Promise", "Half Heart", "Double High Five", "Hand Kiss", "Secret Handshake",
        "Thumb War", "Forehead Touch", "Pat-a-Cake", "Mirror"];
    internal enum DuoStage { Invite, Joined, Playing, Declined }
    internal sealed record ActorPreview(nint Initiator, ActorOne Actor, DuoState Reply);
    internal sealed record DuoState(string Peer, int Token, DuoKind Kind, DuoStage Stage, long At, int Play, bool Face)
    {
        public ActorPreview? Preview { get; init; }
        public long JoinedTick { get; init; }
        public long? StartTick { get; init; }
        public long? HostStart { get; init; }
        // Local feedback only. Never included in the duo packet.
        public volatile string? StartProblem;
        public volatile bool Posed;
    }
    private volatile DuoState? duoState;
    private (int Token, DuoStage Stage) lastDuoSent;

    // State snapshots repeat. Trace only transitions addressed to this client,
    // including packets rejected before the consent prompt.
    private void TraceDuoReceived(RemotePlayer remote, JsonElement data)
    {
        if (!LoggingOn || !data.TryGetProperty("duo", out var a) || a.ValueKind != JsonValueKind.Array ||
            a.GetArrayLength() != 7 || a[0].ValueKind != JsonValueKind.String || !a[0].ValueEquals(syncUid) ||
            !a[1].NumInt32(out var token) || !a[3].NumInt32(out var stage) ||
            a[4].ValueKind != JsonValueKind.Number || !a[4].TryGetInt64(out var at)) return;
        var key = (token, (DuoStage)stage, remote.Duo != null);
        if (remote.LastDuoTrace == key) return;
        remote.LastDuoTrace = key;
        Log.Warning($"[duo-trace] #{token} received {(DuoStage)stage} parsed={remote.Duo != null} ageMs={DuoNow - at} local={duoState?.Stage}");
    }

    private void TraceDuoSent()
    {
        if (!LoggingOn || duoState is not { Preview: null } s || lastDuoSent == (s.Token, s.Stage)) return;
        lastDuoSent = (s.Token, s.Stage);
        Log.Warning($"[duo-trace] #{s.Token} queued {s.Stage} {s.Kind}");
    }

    private static long DuoNow => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private const int DuoStartDelay = 500;

    // The host schedules Playing 500 ms after receiving Joined. That receipt
    // must fall between our reply and our first observation of Playing.
    internal static long LocalDuoStart(long joinedTick, long receivedTick, long now, long hostStart)
    {
        var hostReceipt = receivedTick + (hostStart - now) - DuoStartDelay;
        if (hostReceipt < joinedTick || hostReceipt > receivedTick)
            hostReceipt = joinedTick + (receivedTick - joinedTick) / 2;
        return hostReceipt + DuoStartDelay;
    }

    internal static long DuoElapsed(DuoState start, DuoState? local) =>
        local is { Stage: DuoStage.Joined }
            ? local.StartTick is long tick ? Environment.TickCount64 - tick : -1
            : DuoNow - start.At;
    internal static float Duration(DuoKind kind) => kind switch
    {
        DuoKind.Mirror => 30,
        DuoKind.Rps => 5.5f,
        DuoKind.Clap or DuoKind.Thumb => 6,
        DuoKind.Secret => 5,
        DuoKind.HighFive or DuoKind.Bump or DuoKind.Double => 2.4f,
        _ => 4
    };
    private string? duoPeer;
    private ActorOne? duoActor;
    private int rpsChoice;
    private string duoNote = "";
    private int PickPlay() => rpsChoice == 0 ? Random.Shared.Next(3) : rpsChoice - 1;
    private string DuoPacket()
    {
        if (!config.Enabled || duoState is not { Preview: null } s) return "";
        var peer = JsonSerializer.Serialize(s.Peer);
        return FormattableString.Invariant($",\"duo\":[{peer},{s.Token},{(int)s.Kind},{(int)s.Stage},{s.At},{s.Play},{(s.Face ? 1 : 0)}]");
    }
    internal static DuoState? ReadDuo(JsonElement d)
    {
        if (!d.TryGetProperty("duo", out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 7 ||
            a[0].ValueKind != JsonValueKind.String || a[0].GetString() is not { Length: > 0 and <= 128 } peer ||
            !a[1].NumInt32(out var token) || token <= 0 || !a[2].NumInt32(out var kind) || kind < 0 || kind >= DuoNames.Length ||
            !a[3].NumInt32(out var stage) || stage is < 0 or > 3 || a[4].ValueKind != JsonValueKind.Number ||
            !a[4].TryGetInt64(out var at) ||
            !a[5].NumInt32(out var play) || play is < 0 or > 2 || !a[6].NumInt32(out var face) || face is < 0 or > 1) return null;
        var now = DuoNow;
        var original = at;
        // Compare timestamps from the same clock. Legacy peers only send At.
        if (d.TryGetProperty("duoSent", out var stamp))
        {
            if (stamp.ValueKind != JsonValueKind.Number || !stamp.TryGetInt64(out var sent) ||
                sent < now - 300000 || sent > now + 300000 || at < sent - 40000 || at > sent + DuoStartDelay) return null;
            // Keep the original start for the round-trip correction in LocalDuoStart.
            if (Math.Abs(sent - now) > 1000) at += now - sent;
        }
        else if (at < now - 40000 || at > now + 5000) return null;
        return new(peer, token, (DuoKind)kind, (DuoStage)stage, at, play, face == 1)
            { HostStart = stage == (int)DuoStage.Playing ? original : null };
    }
    internal static DuoState? ReceiveDuo(JsonElement data, DuoState? previous, bool buffered)
    {
        var next = ReadDuo(data);
        if (next is not { Stage: DuoStage.Invite }) return next;
        // A cached state isn't a fresh request. Repeated snapshots must not extend consent.
        if (buffered) return null;
        if (previous is { Stage: DuoStage.Invite } && SameDuo(next, previous, next.Peer) && previous.At < next.At)
            return previous;
        return next;
    }
    private bool NearDuo(RemotePlayer r) => SelfActor() is { } me && r.Owner != 0 && r.Owner != me.Address &&
        ObjectAlive(r.Owner) && Root(r.Owner, out var at, out _, out _) && Vector3.DistanceSquared(at, me.Position) < 4;
    private bool PreviewActorReady(ActorOne actor) =>
        actor.Drawn && !actor.Failed && Array.IndexOf(actorsShown, actor) >= 0 && ObjectAlive(actor.Address);
    private string? PreviewProblem(nint self, ActorOne actor)
    {
        if (self == 0 || !PreviewActorReady(actor)) return "Waiting for the actor to load.";
        if (self == actor.Address) return "Select yourself in GPose first.";
        if (actor.Hands[0] != null || actor.Hands[1] != null ||
            (gposeHands.TryGetValue(actor.Address, out var held) && (held[0] != null || held[1] != null)))
            return "Free the actor's hands first.";
        // Use the rendered positions, including any offsets from the Actors panel.
        if (!Root(self, out var a, out _, out _) || !Root(actor.Address, out var b, out _, out _))
            return "Waiting for both poses to load.";
        return Vector3.DistanceSquared(a, b) < 4 ? null : "Move the actor within 2 m.";
    }
    private void StartPreview(ActorOne actor, DuoKind kind)
    {
        if (SelfActor() is not { } me || PreviewProblem(me.Address, actor) != null) return;
        var start = new DuoState("", Random.Shared.Next(1, int.MaxValue), kind, DuoStage.Playing, DuoNow, PickPlay(), characterSign.Face);
        var reply = start with { Stage = DuoStage.Joined, Play = Random.Shared.Next(3) };
        duoState = start with { Preview = new(me.Address, actor, reply) };
    }
    internal static bool SameDuo(DuoState s, DuoState? other, string self) =>
        other != null && other.Peer == self && other.Token == s.Token && other.Kind == s.Kind;
    // Crossed invitations: both clients keep the same request. The other side
    // goes through the normal permission check on its next update.
    internal static bool YieldInvite(DuoState local, DuoState? incoming, string self, long now) =>
        incoming is { Stage: DuoStage.Invite } && incoming.Peer == self && now - incoming.At < 15000 &&
        (incoming.Token < local.Token || (incoming.Token == local.Token && string.CompareOrdinal(local.Peer, self) < 0));
    private void ReplyDuo(RemotePlayer r, DuoState invite, bool join)
    {
        r.AnsweredDuoToken = invite.Token;
        if (!join) duoRefused[r.Uid] = Environment.TickCount64 + DuoRefusedFor;
        duoState = new(r.Uid, invite.Token, invite.Kind, join ? DuoStage.Joined : DuoStage.Declined,
            DuoNow, PickPlay(), characterSign.Face) { JoinedTick = Environment.TickCount64 };
        duoNote = "";
    }
    // (said no to: not asked again by them for a while - a new invitation each time would bring the prompt straight back)
    private readonly Dictionary<string, long> duoRefused = new();
    private const int DuoRefusedFor = 20000;
    private RemotePlayer? DuoOffer()
    {
        if (duoState != null || syncUid.Length == 0 || !config.Enabled || phoneUp || FightActive) return null;
        foreach (var r in remotes.Values)
            if (r.Duo is { Stage: DuoStage.Invite } invite && invite.Peer == syncUid &&
                invite.Token != r.AnsweredDuoToken && DuoNow - invite.At < 15000 &&
                !(duoRefused.TryGetValue(r.Uid, out var until) && Environment.TickCount64 < until) &&
                TryGetAuthorizedOwner(r.Uid, out var owner) && owner == r.BoundActor && NearDuo(r)) return r;
        return null;
    }
    private void UpdateDuo()
    {
        if (duoState is not { } s)
        {
            if (DuoOffer() is not { Duo: { } ask } from) return;
            var pair = config.SyncPairs.Find(p => p.Uid == from.Uid);
            var policy = (pair != null ? pair.PairEmotes : AutoPrefForUid(from.Uid)?.PairEmotes) ?? config.PairEmotes;
            if (policy == Settings.EmotePolicy.Deny)
            {
                ReplyDuo(from, ask, false);
                return;
            }
            if (hands[0] != null || hands[1] != null) return;
            if (policy == Settings.EmotePolicy.Allow)
            {
                ReplyDuo(from, ask, true);
                return;
            }
            var name = NameOf(from.BoundActor);
            var answer = ConsentPrompt("duo", from, name, $"invites you to {DuoNames[(int)ask.Kind]}.",
                ask.Token, ask.Kind == DuoKind.Rps ? PlayChoice : null);
            if (answer == ConsentChoice.Pending) return;
            if (answer == ConsentChoice.Always)
            {
                if (pair != null) pair.PairEmotes = Settings.EmotePolicy.Allow;
                else if (AutoPrefMakeForUid(from.Uid, name) is { } pref) pref.PairEmotes = Settings.EmotePolicy.Allow;
                Save();
            }
            ReplyDuo(from, ask, answer is ConsentChoice.Once or ConsentChoice.Always);
            return;
        }
        var now = DuoNow;
        void End(string note)
        {
            if (s.Stage == DuoStage.Joined && !s.Posed)
            {
                note = s.StartProblem ?? (note.Length > 0 ? note : "No start confirmation from the other player.");
                Say($"[Slappy & Grabby] {DuoNames[(int)s.Kind]}: {note}");
            }
            if (LoggingOn && s.Preview == null && note.Length > 0)
                Log.Warning($"[duo-trace] #{s.Token} end {s.Stage} {note}");
            duoNote = note;
            duoState = null;
        }
        if (s.Preview is { } preview)
        {
            if (SelfActor()?.Address != preview.Initiator || phoneUp || FightActive || hands[0] != null || hands[1] != null)
                End("Preview stopped.");
            else if (PreviewProblem(preview.Initiator, preview.Actor) is { } problem) End(problem);
            else if (now - s.At > Duration(s.Kind) * 1000) End("");
            return;
        }
        if (!remotes.TryGetValue(s.Peer, out var peer) || !NearDuo(peer) || phoneUp || FightActive || syncUid.Length == 0)
        {
            End("Pair unavailable, out of range or busy."); return;
        }
        var other = peer.Duo;
        var matched = SameDuo(s, other, syncUid);
        switch (s.Stage)
        {
            case DuoStage.Invite:
                if (now - s.At > 15000) End("Invitation expired.");
                else if (YieldInvite(s, other, syncUid, now) && peer.AnsweredDuoToken != other!.Token) End("");
                else if (matched && other!.Stage == DuoStage.Declined) End("Invitation declined.");
                else if (matched && other!.Stage == DuoStage.Joined) duoState = s with { Stage = DuoStage.Playing, At = now + DuoStartDelay };
                break;
            case DuoStage.Joined:
                if (!matched || other!.Stage is not (DuoStage.Invite or DuoStage.Playing) || now - s.At > 37000 ||
                    (other.Stage == DuoStage.Invite && now - s.At > 15000)) { End(""); break; }
                if (other.Stage != DuoStage.Playing) break;
                if (s.StartTick == null)
                {
                    var received = Environment.TickCount64;
                    var hostStart = other.HostStart ?? other.At;
                    var start = LocalDuoStart(s.JoinedTick, received, now, hostStart);
                    var correction = (start - received) - (hostStart - now);
                    if (LoggingOn && correction != 0)
                        Log.Warning($"[duo-trace] #{s.Token} {s.Kind}: start adjusted by {correction} ms, round trip {received - s.JoinedTick} ms");
                    duoState = s with { StartTick = start, StartProblem = "Start confirmed, but the pose was interrupted." };
                }
                else if (DuoElapsed(other, s) >= Duration(s.Kind) * 1000) End("");
                break;
            case DuoStage.Playing:
                if (!matched || other!.Stage != DuoStage.Joined || now - s.At > Duration(s.Kind) * 1000) End("");
                break;
            case DuoStage.Declined:
                if (!matched || now - s.At > 2000) End("");
                break;
        }
    }

    private static readonly string[] Throws = ["Random", "Rock", "Paper", "Scissors"];
    private void PlayChoice()
    {
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 10);
        ImGui.Combo("Throw", ref rpsChoice, Throws, Throws.Length);
    }
    internal static int Outcome(int mine, int theirs) => (mine - theirs + 3) % 3;
    // Both clients already have the same random invitation token, even in a replayed packet.
    private const float ThumbPinAt = 4.35f;
    internal static bool WonThumbWar(DuoState player) => (player.Token % 2 == 0) == (player.Stage == DuoStage.Playing);
    private void DuoStatus(float width, Vector2 stopSize)
    {
        var s = duoState;
        if (s == null && (hands[0] != null || hands[1] != null) && DuoOffer() != null)
            ImGui.TextDisabled("Free your hands to respond to the invitation.");
        if (s != null && s.Stage != DuoStage.Declined)
        {
            var label = DuoNames[(int)s.Kind];
            var other = s.Preview?.Reply;
            if (other == null && remotes.TryGetValue(s.Peer, out var r) && SameDuo(s, r.Duo, syncUid)) other = r.Duo;
            if (other != null)
            {
                var start = s.Stage == DuoStage.Playing ? s : other;
                if (start.Stage == DuoStage.Playing && s.Kind == DuoKind.Thumb && DuoElapsed(start, s) >= ThumbPinAt * 1000)
                    label = WonThumbWar(s) ? "Pinned! You win!" : "Pinned! You lose";
                if (start.Stage == DuoStage.Playing && s.Kind == DuoKind.Rps)
                {
                    var t = DuoElapsed(start, s) * .001f;
                    label = t < 2.35f ? "Throw in " + Math.Clamp((int)Math.Ceiling((2.35f - t) / .6f), 1, 3)
                        : Outcome(s.Play, other.Play) switch { 0 => "Draw", 1 => "You win!", _ => "You lose" };
                }
            }
            var waiting = s.Stage == DuoStage.Invite;
            var text = (s.Preview != null ? "Preview • " : waiting ? "Waiting • " : "") + label;
            var em = ImGui.GetFontSize();
            var gap = ImGui.GetStyle().ItemSpacing.X;
            var textSize = ImGui.CalcTextSize(text);
            var minStop = MathF.Max(5 * em, ImGui.CalcTextSize("Stop").X + 2.4f * em);
            stopSize.X = Math.Clamp(width - gap - textSize.X - 2 * em, minStop, MathF.Max(minStop, stopSize.X));
            var size = new Vector2(width - gap - stopSize.X, stopSize.Y);
            var at = ImGui.GetCursorScreenPos();
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(SettingsWindow.ActionBackground), 5 * UiScale);
            draw.AddCircleFilled(at + new Vector2(.7f * em, size.Y / 2), .21f * em,
                ImGui.GetColorU32(waiting ? SettingsWindow.Amber : SettingsWindow.Teal));
            draw.PushClipRect(at, at + size - new Vector2(.5f * em, 0), true);
            draw.AddText(at + new Vector2(1.3f * em, (size.Y - textSize.Y) / 2), ImGui.GetColorU32(ImGuiCol.Text), text);
            draw.PopClipRect();
            ImGui.Dummy(size);
            if (textSize.X + 1.8f * em > size.X && ImGui.IsItemHovered()) PluginTip.Text(text);
            ImGui.SameLine();
            if (SettingsWindow.ActionButton("Stop##duo", Dalamud.Interface.FontAwesomeIcon.Stop, "Stop",
                stopSize, false, SettingsWindow.Coral, PanelSelection)) duoState = null;
            if (ImGui.IsItemHovered()) PluginTip.Action(waiting ? "Cancel invitation" : "Stop pair emote");
        }
    }
    private void DrawDuoMenu(Vector2 size, string query)
    {
        PanelHeading("Invitations", Dalamud.Interface.FontAwesomeIcon.UserFriends, ImGui.GetContentRegionAvail().X);
        if (optionsWindow.EmoteSwitch(ref mainConfig.PairEmotes, ImGui.GetContentRegionAvail().X)) Save();
        var shown = actorsShown;
        if (duoActor != null && Array.IndexOf(shown, duoActor) < 0) duoActor = null;
        var actor = duoActor;
        RemotePlayer? partner = null;
        if (actor == null)
            foreach (var r in remotes.Values)
                if (NearDuo(r) && (r.Uid == duoPeer || (duoPeer == null && r.Owner == Targets.Target?.Address))) partner = r;
        if (duoPeer == null && actor == null && partner == null)
            actor = ActorOfMine(Targets.Target?.Address ?? 0) ?? ActorPicked() ?? (shown.Length == 1 ? shown[0] : null);
        ImGui.SetNextItemWidth(size.X * 2 + ImGui.GetStyle().ItemSpacing.X);
        var name = actor != null ? "Actor • " + actor.Label : partner == null ? "Choose pair or actor" : NameOf(partner.Owner);
        if (ImGui.BeginCombo("##duowho", name))
        {
            foreach (var a in shown)
                if (ImGui.Selectable("Actor • " + a.Label + "##actor" + a.Index, a == actor))
                {
                    duoPeer = null; partner = null; duoActor = actor = a; duoNote = "";
                }
            foreach (var r in remotes.Values) if (NearDuo(r) && ImGui.Selectable(NameOf(r.Owner) + "##" + r.Uid, r == partner))
            {
                duoActor = actor = null; duoPeer = r.Uid; partner = r; duoNote = "";
            }
            ImGui.EndCombo();
        }
        var occupied = hands[0] != null || hands[1] != null || phoneUp || FightActive;
        var problem = actor == null ? null : PreviewProblem(SelfActor()?.Address ?? 0, actor);
        if (actor != null) ImGui.TextColored(SettingsWindow.Teal, "Local preview • no invite");
        ImGui.TextDisabled(occupied ? "Free your hands first." : problem ?? "Face each other within arm's reach.");
        PlayChoice();
        PanelHeading("Pair emotes", Dalamud.Interface.FontAwesomeIcon.Hands, ImGui.GetContentRegionAvail().X);
        ImGui.BeginDisabled((partner == null && actor == null) || problem != null || duoState != null || !config.Enabled || occupied || DuoOffer() != null);
        var duoColumn = 0;
        for (int i = 0; i < DuoNames.Length; i++)
        {
            var devOnly = DevOnlyDuo((DuoKind)i);
            if (devOnly && !IsDev()) continue;
            if (!DuoNames[i].Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            if (duoColumn++ % 2 == 1) ImGui.SameLine();
            var duoAccent = devOnly ? new Vector4(1, .4f, .4f, 1) : PanelAccent;
            var duoPressed = SettingsWindow.ActionButton("##duo" + i, Dalamud.Interface.FontAwesomeIcon.UserFriends, DuoNames[i], size, false, duoAccent,
                Vector4.Lerp(SettingsWindow.ActionBackground, duoAccent, 0.42f));
            PanelOutline(false);
            if (duoPressed)
            {
                duoNote = "";
                if (actor != null) StartPreview(actor, (DuoKind)i);
                else if (partner != null)
                {
                    duoRefused.Remove(partner.Uid);   // (you're asking them now: theirs, sent at the same moment, may come through)
                    duoState = new(partner.Uid, Random.Shared.Next(1, int.MaxValue), (DuoKind)i, DuoStage.Invite, DuoNow, PickPlay(), characterSign.Face);
                }
            }
        }
        ImGui.EndDisabled();
        if (duoColumn == 0) ImGui.TextDisabled("No matching pair emotes.");
        if (IsDev()) ImGui.TextDisabled("Mirror copies the inviter's solo signs.");
    }
}
