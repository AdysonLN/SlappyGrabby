using System;
using System.Collections.Generic;
using System.Text.Json;

namespace GrabbySlappy;

/// <summary>Packet parsing, clock synchronization, durations, tie-breaking, and outcomes for synced duo emotes.</summary>
internal static class DuoRules
{
    internal static long DuoNow => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    internal const int DuoStartDelay = 500;
    internal static readonly string[] DuoNames = ["High Five", "Handshake", "Rock Paper Scissors", "Fist Bump",
        "Pinky Promise", "Half Heart", "Double High Five", "Hand Kiss", "Secret Handshake",
        "Thumb War", "Forehead Touch", "Pat-a-Cake", "Mirror"];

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

    internal static bool SameDuo(DuoState s, DuoState? other, string self) =>
        other != null && other.Peer == self && other.Token == s.Token && other.Kind == s.Kind;
    // Crossed invitations: both clients keep the same request. The other side
    // goes through the normal permission check on its next update.
    internal static bool YieldInvite(DuoState local, DuoState? incoming, string self, long now) =>
        incoming is { Stage: DuoStage.Invite } && incoming.Peer == self && now - incoming.At < 15000 &&
        (incoming.Token < local.Token || (incoming.Token == local.Token && string.CompareOrdinal(local.Peer, self) < 0));

    internal static int Outcome(int mine, int theirs) => (mine - theirs + 3) % 3;
    // Both clients already have the same random invitation token, even in a replayed packet.
    internal const float ThumbPinAt = 4.35f;
    internal static bool WonThumbWar(DuoState player) => (player.Token % 2 == 0) == (player.Stage == DuoStage.Playing);

    internal static bool DevOnlyDuo(DuoKind kind) => kind is DuoKind.HighFive or DuoKind.Double or DuoKind.Secret or DuoKind.Mirror
        or DuoKind.Clap or DuoKind.Thumb or DuoKind.Kiss or DuoKind.Forehead;

    internal static class DuoShapes
    {
        private static readonly Dictionary<(Gesture, int), float[]> cache = new();
        public static float[] Get(Gesture kind, int side)
        {
            if (!cache.TryGetValue((kind, side), out var shape)) cache[(kind, side)] = shape = GestureShape(kind, side);
            return shape;
        }
    }
}
