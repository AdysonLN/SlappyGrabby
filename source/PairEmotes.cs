using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

internal sealed record DuoState(string Peer, int Token, DuoKind Kind, DuoStage Stage, long At, int Play, bool Face)
{
    internal sealed record ActorPreview(nint Initiator, ActorOne Actor, DuoState Reply);
    public ActorPreview? Preview { get; init; }
    public long JoinedTick { get; init; }
    public long? StartTick { get; init; }
    public long? HostStart { get; init; }
    // Local feedback only. Never included in the duo packet.
    private volatile string? startProblem;
    private volatile bool posed;
    internal string? StartProblem { get => startProblem; init => startProblem = value; }
    internal bool Posed => posed;
    internal void MarkPosed() => posed = true;
    internal void MissedPose(string problem) => startProblem = problem;
}

public sealed partial class Plugin
{
    internal enum DuoKind { HighFive, Shake, Rps, Bump, Pinky, Heart, Double, Kiss, Secret, Thumb, Forehead, Clap, Mirror }
    internal static readonly string[] DuoNames = ["High Five", "Handshake", "Rock Paper Scissors", "Fist Bump",
        "Pinky Promise", "Half Heart", "Double High Five", "Hand Kiss", "Secret Handshake",
        "Thumb War", "Forehead Touch", "Pat-a-Cake", "Mirror"];
    internal enum DuoStage { Invite, Joined, Playing, Declined }

    private bool DuoBusy() => phone.IsOut || fight.Active;
    private bool DuoHandsBusy() => hands[0] != null || hands[1] != null;
    private bool DuoActorHeld(nint who) =>
        holds.Others.TryGetValue(who, out var held) && (held[0] != null || held[1] != null);
    private bool DuoAuthorized(RemotePlayer r) => pairRoster.OwnerOf(r.Uid, out var owner) && owner == r.BoundActor;
}

internal sealed partial class PairEmotes(Leaning leaning, Dictionary<string, RemotePlayer> remotes, Func<Settings> settings,
    PairEmotes.People people, PairEmotes.Consent consent)
{
    internal sealed class People
    {
        internal required Func<string> Uid { get; init; }
        internal required Func<SignChoice> Sign { get; init; }
        internal required Func<bool> Busy { get; init; }
        internal required Func<bool> HandsBusy { get; init; }
        internal required Func<nint, string> NameOf { get; init; }
        internal required Func<ActorOne[]> Shown { get; init; }
        internal required Func<nint, ActorOne?> OfMine { get; init; }
        internal required Func<ActorOne?> Picked { get; init; }
        internal required Func<nint, bool> ActorHeld { get; init; }
    }

    internal delegate ConsentChoice Prompt(string id, RemotePlayer remote, string name, string message, int token, Action? extra);
    internal sealed class Consent
    {
        internal required Func<RemotePlayer, bool> Authorized { get; init; }
        internal required Func<string, AutoPairPref?> AutoPref { get; init; }
        internal required Func<string, string, AutoPairPref?> MakeAutoPref { get; init; }
        internal required Prompt Ask { get; init; }
        internal required Action Save { get; init; }
    }

    private volatile DuoState? duoState;
    private (int Token, DuoStage Stage) lastDuoSent;

    // Keep the same invitation through the whole pose, even if the UI ends it meanwhile.
    internal DuoState? CurrentDuo => duoState;
    internal bool DuoOn => duoState != null;
    internal void Stop() => duoState = null;

    // State snapshots repeat. Trace only transitions addressed to this client,
    // including packets rejected before the consent prompt.
    internal void TraceDuoReceived(RemotePlayer remote, JsonElement data)
    {
        if (!LoggingOn || !data.TryGetProperty("duo", out var a) || a.ValueKind != JsonValueKind.Array ||
            a.GetArrayLength() != 7 || a[0].ValueKind != JsonValueKind.String || !a[0].ValueEquals(people.Uid()) ||
            !a[1].NumInt32(out var token) || !a[3].NumInt32(out var stage) ||
            a[4].ValueKind != JsonValueKind.Number || !a[4].TryGetInt64(out var at)) return;
        var key = (token, (DuoStage)stage, remote.Emote.Duo != null);
        if (remote.Emote.LastDuoTrace == key) return;
        remote.Emote.LastDuoTrace = key;
        Log.Trace("duo-trace", $"#{token} received {(DuoStage)stage} parsed={remote.Emote.Duo != null} ageMs={DuoNow - at} local={duoState?.Stage}");
    }

    internal void TraceDuoSent()
    {
        if (!LoggingOn || duoState is not { Preview: null } s || lastDuoSent == (s.Token, s.Stage)) return;
        lastDuoSent = (s.Token, s.Stage);
        Log.Event("duo-trace", $"#{s.Token} queued {s.Stage} {s.Kind}");
    }

    private string? duoPeer;
    private ActorOne? duoActor;
    private int rpsChoice;
    private string duoNote = "";
    internal string DuoNote => duoNote;
    private int PickPlay() => rpsChoice == 0 ? Random.Shared.Next(3) : rpsChoice - 1;
    internal string DuoPacket()
    {
        if (!settings().Enabled || duoState is not { Preview: null } s) return "";
        var peer = JsonSerializer.Serialize(s.Peer);
        return FormattableString.Invariant($",\"duo\":[{peer},{s.Token},{(int)s.Kind},{(int)s.Stage},{s.At},{s.Play},{(s.Face ? 1 : 0)}]");
    }
    private bool NearDuo(RemotePlayer r) => SelfActor() is { } me && r.Owner != 0 && r.Owner != me.Address &&
        Presence.Has(r.Owner) && Root(r.Owner, out var at, out _, out _) && Vector3.DistanceSquared(at, me.Position) < 4;
    internal bool PreviewActorReady(ActorOne actor) =>
        actor.Drawn && !actor.Failed && Array.IndexOf(people.Shown(), actor) >= 0 && Presence.Has(actor.Address);
    private string? PreviewProblem(nint self, ActorOne actor)
    {
        if (self == 0 || !PreviewActorReady(actor)) return "Waiting for the actor to load.";
        if (self == actor.Address) return "Select yourself in GPose first.";
        if (actor.Hands[0] != null || actor.Hands[1] != null || people.ActorHeld(actor.Address))
            return "Free the actor's hands first.";
        // Use the rendered positions, including any offsets from the Actors panel.
        if (!Root(self, out var a, out _, out _) || !Root(actor.Address, out var b, out _, out _))
            return "Waiting for both poses to load.";
        return Vector3.DistanceSquared(a, b) < 4 ? null : "Move the actor within 2 m.";
    }
    private void StartPreview(ActorOne actor, DuoKind kind)
    {
        if (SelfActor() is not { } me || PreviewProblem(me.Address, actor) != null) return;
        var start = new DuoState("", Random.Shared.Next(1, int.MaxValue), kind, DuoStage.Playing, DuoNow, PickPlay(), people.Sign().Face);
        var reply = start with { Stage = DuoStage.Joined, Play = Random.Shared.Next(3) };
        duoState = start with { Preview = new(me.Address, actor, reply) };
    }
    private void ReplyDuo(RemotePlayer r, DuoState invite, bool join)
    {
        r.Emote.AnsweredDuoToken = invite.Token;
        if (!join) duoRefused[r.Uid] = Environment.TickCount64 + DuoRefusedFor;
        duoState = new(r.Uid, invite.Token, invite.Kind, join ? DuoStage.Joined : DuoStage.Declined,
            DuoNow, PickPlay(), people.Sign().Face) { JoinedTick = Environment.TickCount64 };
        duoNote = "";
    }
    // (said no to: not asked again by them for a while - a new invitation each time would bring the prompt straight back)
    private readonly Dictionary<string, long> duoRefused = new();
    private const int DuoRefusedFor = 20000;
    private RemotePlayer? DuoOffer()
    {
        if (DuoOn || people.Uid().Length == 0 || !settings().Enabled || people.Busy()) return null;
        foreach (var r in remotes.Values)
            if (r.Emote.Duo is { Stage: DuoStage.Invite } invite && invite.Peer == people.Uid() &&
                invite.Token != r.Emote.AnsweredDuoToken && DuoNow - invite.At < 15000 &&
                !(duoRefused.TryGetValue(r.Uid, out var until) && Environment.TickCount64 < until) &&
                consent.Authorized(r) && NearDuo(r)) return r;
        return null;
    }
    internal void UpdateDuo()
    {
        if (duoState is not { } s)
        {
            if (DuoOffer() is not { Emote.Duo: { } ask } from) return;
            var pair = settings().SyncPairs.Find(p => p.Uid == from.Uid);
            var policy = (pair != null ? pair.PairEmotes : consent.AutoPref(from.Uid)?.PairEmotes) ?? settings().PairEmotes;
            if (policy == Settings.EmotePolicy.Deny)
            {
                ReplyDuo(from, ask, false);
                return;
            }
            if (people.HandsBusy()) return;
            if (policy == Settings.EmotePolicy.Allow)
            {
                ReplyDuo(from, ask, true);
                return;
            }
            var name = people.NameOf(from.BoundActor);
            var answer = consent.Ask("duo", from, name, $"invites you to {DuoNames[(int)ask.Kind]}.",
                ask.Token, ask.Kind == DuoKind.Rps ? PlayChoice : null);
            if (answer == ConsentChoice.Pending) return;
            if (answer == ConsentChoice.Always)
            {
                if (pair != null) pair.PairEmotes = Settings.EmotePolicy.Allow;
                else if (consent.MakeAutoPref(from.Uid, name) is { } pref) pref.PairEmotes = Settings.EmotePolicy.Allow;
                consent.Save();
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
                Log.Event("duo-trace", $"#{s.Token} end {s.Stage} {note}");
            duoNote = note;
            Stop();
        }
        if (s.Preview is { } preview)
        {
            if (SelfActor()?.Address != preview.Initiator || people.Busy() || people.HandsBusy())
                End("Preview stopped.");
            else if (PreviewProblem(preview.Initiator, preview.Actor) is { } problem) End(problem);
            else if (now - s.At > Duration(s.Kind) * 1000) End("");
            return;
        }
        if (!remotes.TryGetValue(s.Peer, out var peer) || !NearDuo(peer) || people.Busy() || people.Uid().Length == 0)
        {
            End("Pair unavailable, out of range or busy."); return;
        }
        var other = peer.Emote.Duo;
        var matched = SameDuo(s, other, people.Uid());
        switch (s.Stage)
        {
            case DuoStage.Invite:
                if (now - s.At > 15000) End("Invitation expired.");
                else if (YieldInvite(s, other, people.Uid(), now) && peer.Emote.AnsweredDuoToken != other!.Token) End("");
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
                        Log.Event("duo-trace", $"#{s.Token} {s.Kind}: start adjusted by {correction} ms, round trip {received - s.JoinedTick} ms");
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
    internal void DuoStatus(float width, Vector2 stopSize, Vector4 selection)
    {
        var s = duoState;
        if (s == null && people.HandsBusy() && DuoOffer() != null)
            ImGui.TextDisabled("Free your hands to respond to the invitation.");
        if (s != null && s.Stage != DuoStage.Declined)
        {
            var label = DuoNames[(int)s.Kind];
            var other = s.Preview?.Reply;
            if (other == null && remotes.TryGetValue(s.Peer, out var r) && SameDuo(s, r.Emote.Duo, people.Uid())) other = r.Emote.Duo;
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
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(Look.ActionBackground), 5 * UiScale);
            draw.AddCircleFilled(at + new Vector2(.7f * em, size.Y / 2), .21f * em,
                ImGui.GetColorU32(waiting ? Look.Amber : Look.Teal));
            draw.PushClipRect(at, at + size - new Vector2(.5f * em, 0), true);
            draw.AddText(at + new Vector2(1.3f * em, (size.Y - textSize.Y) / 2), ImGui.GetColorU32(ImGuiCol.Text), text);
            draw.PopClipRect();
            ImGui.Dummy(size);
            if (textSize.X + 1.8f * em > size.X && ImGui.IsItemHovered()) PluginTip.Text(text);
            ImGui.SameLine();
            if (Look.ActionButton("Stop##duo", Dalamud.Interface.FontAwesomeIcon.Stop, "Stop",
                stopSize, false, Look.Coral, selection)) Stop();
            if (ImGui.IsItemHovered()) PluginTip.Action(waiting ? "Cancel invitation" : "Stop pair emote");
        }
    }
    internal void DrawDuoMenu(Vector2 size, string query, OptionsWindow options, Settings mine, bool dev)
    {
        Look.PanelHeading("Invitations", Dalamud.Interface.FontAwesomeIcon.UserFriends, ImGui.GetContentRegionAvail().X);
        if (options.EmoteSwitch(ref mine.PairEmotes, ImGui.GetContentRegionAvail().X)) consent.Save();
        var shown = people.Shown();
        if (duoActor != null && Array.IndexOf(shown, duoActor) < 0) duoActor = null;
        var actor = duoActor;
        RemotePlayer? partner = null;
        if (actor == null)
            foreach (var r in remotes.Values)
                if (NearDuo(r) && (r.Uid == duoPeer || (duoPeer == null && r.Owner == Targets.Target?.Address))) partner = r;
        if (duoPeer == null && actor == null && partner == null)
            actor = people.OfMine(Targets.Target?.Address ?? 0) ?? people.Picked() ?? (shown.Length == 1 ? shown[0] : null);
        ImGui.SetNextItemWidth(size.X * 2 + ImGui.GetStyle().ItemSpacing.X);
        var name = actor != null ? "Actor • " + actor.Label : partner == null ? "Choose pair or actor" : people.NameOf(partner.Owner);
        if (ImGui.BeginCombo("##duowho", name))
        {
            foreach (var a in shown)
                if (ImGui.Selectable("Actor • " + a.Label + "##actor" + a.Index, a == actor))
                {
                    duoPeer = null; partner = null; duoActor = actor = a; duoNote = "";
                }
            foreach (var r in remotes.Values) if (NearDuo(r) && ImGui.Selectable(people.NameOf(r.Owner) + "##" + r.Uid, r == partner))
            {
                duoActor = actor = null; duoPeer = r.Uid; partner = r; duoNote = "";
            }
            ImGui.EndCombo();
        }
        var occupied = people.HandsBusy() || people.Busy();
        var problem = actor == null ? null : PreviewProblem(SelfActor()?.Address ?? 0, actor);
        if (actor != null) ImGui.TextColored(Look.Teal, "Local preview • no invite");
        ImGui.TextDisabled(occupied ? "Free your hands first." : problem ?? "Face each other within arm's reach.");
        PlayChoice();
        Look.PanelHeading("Pair emotes", Dalamud.Interface.FontAwesomeIcon.Hands, ImGui.GetContentRegionAvail().X);
        ImGui.BeginDisabled((partner == null && actor == null) || problem != null || DuoOn || !settings().Enabled || occupied || DuoOffer() != null);
        var duoColumn = 0;
        for (int i = 0; i < DuoNames.Length; i++)
        {
            var devOnly = DevOnlyDuo((DuoKind)i);
            if (devOnly && !dev) continue;
            if (!DuoNames[i].Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            if (duoColumn++ % 2 == 1) ImGui.SameLine();
            var duoAccent = devOnly ? new Vector4(1, .4f, .4f, 1) : Look.PanelAccent;
            var duoPressed = Look.ActionButton("##duo" + i, Dalamud.Interface.FontAwesomeIcon.UserFriends, DuoNames[i], size, false, duoAccent,
                Vector4.Lerp(Look.ActionBackground, duoAccent, 0.42f));
            Look.PanelOutline(false);
            if (duoPressed)
            {
                duoNote = "";
                if (actor != null) StartPreview(actor, (DuoKind)i);
                else if (partner != null)
                {
                    duoRefused.Remove(partner.Uid);   // (you're asking them now: theirs, sent at the same moment, may come through)
                    duoState = new(partner.Uid, Random.Shared.Next(1, int.MaxValue), (DuoKind)i, DuoStage.Invite, DuoNow, PickPlay(), people.Sign().Face);
                }
            }
        }
        ImGui.EndDisabled();
        if (duoColumn == 0) ImGui.TextDisabled("No matching pair emotes.");
        if (dev) ImGui.TextDisabled("Mirror copies the inviter's solo signs.");
    }
}
