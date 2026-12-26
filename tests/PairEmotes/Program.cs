using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace GrabbySlappy.Tests;

internal static class Program {
    private static int failed;

    private static void Check(string what, bool ok) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        if(!ok) failed++;
    }

    private static int Main() {
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        Run(Headless.Start());
        return failed == 0 ? 0 : 1;
    }

    private static void Run(Headless h) {
        static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        static long Time(object state, string name) => (long)Headless.Field(state.GetType(), name)!.GetValue(state)!;
        // The sender's clock is a minute ahead. The invitation is already five seconds old.
        var sent = Now() + 60000;
        object? Hear(int stage, long offset, object? previous = null, bool buffered = false) =>
            h.Call("ReceiveDuo", JsonSerializer.SerializeToElement(new {
                duo = new object[] { "A", 17, 2, stage, sent + offset, 1, 1 }, duoSent = sent
            }), previous, buffered);

        var before = Now();
        var invite = Hear(0, -5000)!;
        var at = Time(invite, "At");
        Check("the invitation keeps its age across clocks", before - 5000 <= at && at <= Now() - 5000);
        Check("a repeat cannot renew the invitation", Time(Hear(0, 0, invite)!, "At") == at);
        Check("a buffered invitation never asks", Hear(0, 0, buffered: true) == null);
        Check("a start more than 500 ms after sending is refused", Hear(2, 501) == null);

        object State(string peer, int token, int stage) => Headless.New("DuoState", ("Peer", peer), ("Token", token),
            ("Kind", 2), ("Stage", stage), ("At", at));
        bool Yield(object mine, object theirs, string self, long age = 0) => (bool)h.Call("YieldInvite", mine, theirs, self, at + age)!;
        var higher = State("B", 18, 0);
        var tied = State("B", 17, 0);
        Check("crossed invitations keep the lower token", Yield(higher, invite, "A") && !Yield(invite, higher, "B"));
        Check("even on a tie just one side yields", !Yield(tied, invite, "A") && Yield(invite, tied, "B"));
        Check("an expired invitation cannot win", !Yield(higher, invite, "A", 15000));

        var remote = Headless.New("RemotePlayer", ("Uid", "B"));
        var refused = (Dictionary<string, long>)h.Get("pairEmotes.duoRefused")!;
        foreach(var join in new[] { true, false }) {
            var tick = Environment.TickCount64;
            h.Call("pairEmotes.ReplyDuo", remote, invite, join);
            var after = Environment.TickCount64;
            using var packet = JsonDocument.Parse("{\"v\":1" + h.Call("pairEmotes.DuoPacket") + "}");
            var reply = packet.RootElement.GetProperty("duo");
            Check(join ? "join" : "decline", reply[0].GetString() == "B" && reply[1].GetInt32() == 17 &&
                reply[2].GetInt32() == 2 && reply[3].GetInt32() == (join ? 1 : 3));
            Check(join ? "a yes leaves the pair free to ask again" : "a no holds off that pair for 20 seconds",
                join ? !refused.ContainsKey("B") : refused.TryGetValue("B", out var until) && tick + 20000 <= until && until <= after + 20000);
        }

        var playing = Hear(2, 500)!;
        Check("the host's original start survives the clock adjustment", Time(playing, "HostStart") == sent + 500);
        Check("a start consistent with the round trip is kept", (long)h.Call("LocalDuoStart", 100L, 300L, 9000L, 9440L)! == 740);
        Check("clocks apart use half the round trip plus 500 ms", (long)h.Call("LocalDuoStart", 100L, 300L, sent - 60000, Time(playing, "HostStart"))! == 700);
        var joined = State("B", 17, 1);
        Check("joined waits for confirmation", (long)h.Call("DuoElapsed", playing, joined)! == -1);
        var start = Environment.TickCount64 - 1200;
        Headless.Set(joined, "StartTick", start);
        var elapsed = (long)h.Call("DuoElapsed", playing, joined)!;
        Check("joined counts from the local start", elapsed >= 1200 && elapsed <= Environment.TickCount64 - start);

        int Result(int mine, int theirs) => (int)h.Call("Outcome", mine, theirs)!;
        Check("rock ties rock, beats scissors and loses to paper", Result(0, 0) == 0 && Result(0, 2) == 1 && Result(0, 1) == 2);
        bool Won(int token, int stage) => (bool)h.Call("WonThumbWar", State("B", token, stage))!;
        Check("thumb war goes to the host on even tokens and the guest on odd ones", Won(18, 2) && !Won(18, 1) && !Won(17, 2) && Won(17, 1));
    }
}
