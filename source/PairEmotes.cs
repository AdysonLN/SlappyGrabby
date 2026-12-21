using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

public sealed partial class Plugin
{
    private enum DuoKind { HighFive, Shake, Rps, Bump, Pinky, Heart, Double, Kiss, Secret, Thumb, Forehead, Clap, Mirror }
    private static readonly string[] DuoNames = ["High Five", "Handshake", "Rock Paper Scissors", "Fist Bump",
        "Pinky Promise", "Half Heart", "Double High Five", "Hand Kiss", "Secret Handshake",
        "Thumb War", "Forehead Touch", "Pat-a-Cake", "Mirror"];
    private enum DuoStage { Invite, Joined, Playing, Declined }
    private sealed record ActorPreview(nint Initiator, ActorOne Actor, DuoState Reply);
    private sealed record DuoState(string Peer, int Token, DuoKind Kind, DuoStage Stage, long At, int Play, bool Face)
    {
        public ActorPreview? Preview { get; init; }
    }
    private volatile DuoState? duoState;
    private static long DuoNow => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static float Duration(DuoKind kind) => kind switch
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
    private bool autoDuo, allowDuo = true;
    private int rpsChoice;
    private string duoNote = "";
    private int PickPlay() => rpsChoice == 0 ? Random.Shared.Next(3) : rpsChoice - 1;
    private string DuoPacket()
    {
        if (!config.Enabled || duoState is not { Preview: null } s) return "";
        var peer = JsonSerializer.Serialize(s.Peer);
        return FormattableString.Invariant($",\"duo\":[{peer},{s.Token},{(int)s.Kind},{(int)s.Stage},{s.At},{s.Play},{(s.Face ? 1 : 0)}]");
    }
    private static DuoState? ReadDuo(JsonElement d)
    {
        if (!d.TryGetProperty("duo", out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 7 ||
            a[0].ValueKind != JsonValueKind.String || a[0].GetString() is not { Length: > 0 and <= 128 } peer ||
            !a[1].NumInt32(out var token) || token <= 0 || !a[2].NumInt32(out var kind) || kind < 0 || kind >= DuoNames.Length ||
            !a[3].NumInt32(out var stage) || stage is < 0 or > 3 || a[4].ValueKind != JsonValueKind.Number ||
            !a[4].TryGetInt64(out var at) || at < DuoNow - 40000 || at > DuoNow + 5000 ||
            !a[5].NumInt32(out var play) || play is < 0 or > 2 || !a[6].NumInt32(out var face) || face is < 0 or > 1) return null;
        return new(peer, token, (DuoKind)kind, (DuoStage)stage, at, play, face == 1);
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
    private static bool SameDuo(DuoState s, DuoState? other, string self) =>
        other != null && other.Peer == self && other.Token == s.Token && other.Kind == s.Kind;
    private void ReplyDuo(RemotePlayer r, DuoState invite, bool join)
    {
        duoState = new(r.Uid, invite.Token, invite.Kind, join ? DuoStage.Joined : DuoStage.Declined,
            DuoNow, PickPlay(), characterSign.Face);
        duoNote = "";
    }
    private (string Uid, int Token) shownInvite;
    private RemotePlayer? DuoOffer()
    {
        if (duoState != null || syncUid.Length == 0 || !config.Enabled || phoneUp || FightActive) return null;
        foreach (var r in remotes.Values)
            if (r.Duo is { Stage: DuoStage.Invite } invite && invite.Peer == syncUid && DuoNow - invite.At < 15000 && NearDuo(r)) return r;
        return null;
    }
    private void UpdateDuo()
    {
        if (duoState is not { } s)
        {
            if (DuoOffer() is { Duo: { } ask } from && shownInvite != (from.Uid, ask.Token))
            {
                shownInvite = (from.Uid, ask.Token);
                if (!allowDuo) ReplyDuo(from, ask, false);
                else if (autoDuo && hands[0] == null && hands[1] == null) ReplyDuo(from, ask, true);
                else signsWindow.IsOpen = true;
            }
            return;
        }
        var now = DuoNow;
        void End(string note) { duoNote = note; duoState = null; }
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
            End("Pair emote stopped."); return;
        }
        var other = peer.Duo;
        var matched = SameDuo(s, other, syncUid);
        switch (s.Stage)
        {
            case DuoStage.Invite:
                if (now - s.At > 15000) End("Invitation expired.");
                else if (matched && other!.Stage == DuoStage.Declined) End("Invitation declined.");
                else if (matched && other!.Stage == DuoStage.Joined) duoState = s with { Stage = DuoStage.Playing, At = now + 500 };
                break;
            case DuoStage.Joined:
                if (!matched || other!.Stage is not (DuoStage.Invite or DuoStage.Playing) || now - s.At > 37000 ||
                    (other.Stage == DuoStage.Invite && now - s.At > 15000) ||
                    (other.Stage == DuoStage.Playing && now - other.At > Duration(s.Kind) * 1000)) End("");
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
    private static int Outcome(int mine, int theirs) => (mine - theirs + 3) % 3;
    // Both clients already have the same random invitation token, even in a replayed packet.
    private const float ThumbPinAt = 4.35f;
    private static bool WonThumbWar(DuoState player) => (player.Token % 2 == 0) == (player.Stage == DuoStage.Playing);
    private void DuoStatus()
    {
        var s = duoState;
        if (s == null && allowDuo && DuoOffer() is { Duo: { } invite } from)
        {
            ImGui.TextColored(SettingsWindow.Teal, NameOf(from.Owner));
            ImGui.TextUnformatted("Invites you to " + DuoNames[(int)invite.Kind]);
            if (invite.Kind == DuoKind.Rps) PlayChoice();
            ImGui.BeginDisabled(hands[0] != null || hands[1] != null);
            if (ImGui.Button("Accept##duo")) ReplyDuo(from, invite, true);
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("Decline##duo")) ReplyDuo(from, invite, false);
            if (hands[0] != null || hands[1] != null) ImGui.TextDisabled("Free your hands to accept.");
            ImGui.Separator();
        }
        else if (s != null && s.Stage != DuoStage.Declined)
        {
            var label = DuoNames[(int)s.Kind];
            var other = s.Preview?.Reply;
            if (other == null && remotes.TryGetValue(s.Peer, out var r) && SameDuo(s, r.Duo, syncUid)) other = r.Duo;
            if (other != null)
            {
                var start = s.Stage == DuoStage.Playing ? s : other;
                if (start.Stage == DuoStage.Playing && s.Kind == DuoKind.Thumb && DuoNow - start.At >= ThumbPinAt * 1000)
                    label = WonThumbWar(s) ? "Pinned! You win!" : "Pinned! You lose";
                if (start.Stage == DuoStage.Playing && s.Kind == DuoKind.Rps)
                {
                    var t = (DuoNow - start.At) * .001f;
                    label = t < 2.35f ? "Throw in " + Math.Clamp((int)Math.Ceiling((2.35f - t) / .6f), 1, 3)
                        : Outcome(s.Play, other.Play) switch { 0 => "Draw", 1 => "You win!", _ => "You lose" };
                }
            }
            ImGui.TextColored(SettingsWindow.Teal, (s.Preview != null ? "Preview • " : s.Stage == DuoStage.Invite ? "Waiting • " : "") + label);
            ImGui.SameLine();
            if (ImGui.Button("Stop##duo")) duoState = null;
            ImGui.Separator();
        }
    }
    private void DrawDuoMenu(Vector2 size)
    {
        ImGui.TextColored(SettingsWindow.Soft, "Pair emotes");
        ImGui.Checkbox("Allow invites", ref allowDuo);
        ImGui.SameLine();
        ImGui.BeginDisabled(!allowDuo);
        ImGui.Checkbox("Auto-join", ref autoDuo);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered()) PluginTip.Text("Join nearby pairs' invitations automatically for this session.");
        var shown = actorsShown;
        if (duoActor != null && Array.IndexOf(shown, duoActor) < 0) duoActor = null;
        var actor = duoActor;
        RemotePlayer? partner = null;
        if (actor == null)
            foreach (var r in remotes.Values)
                if (NearDuo(r) && (r.Uid == duoPeer || (duoPeer == null && r.Owner == Targets.Target?.Address))) partner = r;
        if (duoPeer == null && actor == null && partner == null)
            actor = ActorOfMine(Targets.Target?.Address ?? 0) ?? ActorPicked() ?? (shown.Length == 1 ? shown[0] : null);
        ImGui.SetNextItemWidth(size.X * 2);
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
        ImGui.BeginDisabled((partner == null && actor == null) || problem != null || duoState != null || !config.Enabled || occupied || DuoOffer() != null);
        var duoColumn = 0;
        for (int i = 0; i < DuoNames.Length; i++)
        {
            var devOnly = DevOnlyDuo((DuoKind)i);
            if (devOnly && !IsDev()) continue;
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
                    duoState = new(partner.Uid, Random.Shared.Next(1, int.MaxValue), (DuoKind)i, DuoStage.Invite, DuoNow, PickPlay(), characterSign.Face);
            }
        }
        ImGui.EndDisabled();
        if (IsDev()) ImGui.TextDisabled("Mirror copies the inviter's solo signs.");
        if (duoNote.Length > 0) ImGui.TextUnformatted(duoNote);
    }
}
