using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using NAudio.Wave;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>The output: opened beside the frames, on the right device; it stops, it can't be opened, it comes back, and it's let go of while it opens.</summary>
internal static class OutputCases {
    /// <summary>An output that isn't one: it only says what was done with it.</summary>
    private sealed class Player(Action<Player> play) : IWavePlayer {
        public ISampleProvider? Feed;
        public bool Playing, Gone;
        public int Thread;
        public void Init(IWaveProvider from) => Feed = from.ToSampleProvider();
        public void Play() { Thread = Environment.CurrentManagedThreadId; play(this); Playing = true; }
        public void Stop() { Playing = false; Stops(); }
        public void Dispose() => Gone = true;
        /// <summary>By itself, or because it was told to.</summary>
        public void Stops() => PlaybackStopped?.Invoke(this, new StoppedEventArgs());
        public void Pause() { }
        public float Volume { get; set; }
        public PlaybackState PlaybackState => Playing ? PlaybackState.Playing : PlaybackState.Stopped;
        public WaveFormat OutputWaveFormat => WaveFormat.CreateIeeeFloatWaveFormat(SoundRate, 2);
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public float Loudest() {
            var buffer = new float[SoundRate / 5];
            Feed!.Read(buffer, 0, buffer.Length);
            return buffer.Max(MathF.Abs);
        }
    }

    /// <summary>An engine with a clock, a device for the game's sound, and outputs, all as each case wants them.</summary>
    private sealed class Case {
        public double Now;
        public string Game = "A";
        public bool Both;   // (it's on B as well)
        public Action<Player> Play = _ => { };
        public readonly ConcurrentQueue<Player> Made = new();
        public readonly ConcurrentQueue<string> Said = new(), Wanted = new();
        public readonly SoundEngine Engine;

        public Case(params SoundOutput.Way[] ways) {
            Engine = new SoundEngine(() => Now, new SoundClips(() => Now, _ => null, (_, _) => { }), Where, (what, _) => Said.Enqueue(what), ways is [] ? [Way] : ways);
        }

        private (string, bool) Where(string ours) {
            var on = Both && ours == Game ? "B" : Game;
            return (on, ours.Length > 0 && ours != on);
        }

        public (IWavePlayer, ISampleProvider, string) Way(string wanted, ISampleProvider mixed) {
            Wanted.Enqueue(wanted);
            var player = new Player(Play);
            Made.Enqueue(player);
            return (player, mixed, wanted);
        }

        public void Step() => Engine.Step(new ReverbSet(1f, .5f, .5f, 1f, 0));
        /// <summary>Frames, the clock standing still, till it's so.</summary>
        public bool Till(Func<bool> so) => Soon(() => { Step(); return so(); });
        /// <summary>Frames for a while, the clock standing still: whatever is going on beside them is over with.</summary>
        public void Settle() { for(var i = 0; i < 20; i++) { Step(); Thread.Sleep(5); } }
        public bool Opened() => Till(() => Engine.Ready);
        public void Slap() => Engine.Play(Enumerable.Repeat(.5f, SoundRate).ToArray(), 0, 1f, 0f, false, 1f, 1f, null);
        public Player Last => Made.Last();
    }

    internal static void Run() {
        Late();
        Stops();
        Fails();
        Follows();
        Voices();
        Loops();
        LastStage();
        LetGoWhileOpening();
    }

    private static void Loops() {
        var c = new Case();
        var clip = Enumerable.Repeat(.5f, SoundRate / 10).ToArray();
        Check("one that goes round, and no output: none begun", c.Engine.Begin(clip, 0, 1f, 0f, null) == null);
        c.Opened();
        Check("...its place isn't one: neither", c.Engine.Begin(clip, 0, float.NaN, 0f, null) == null && c.Last.Loudest() == 0);
        var loop = c.Engine.Begin(clip, 0, 1f, 0f, null)!;
        loop.Is(1f, 0f);
        c.Last.Loudest();
        loop.Is(1f, 0f);
        Check("it goes round, past its end", c.Last.Loudest() > .1f && c.Engine.Goes(loop));
        loop.Is(float.NaN, 0f);
        c.Last.Loudest();
        loop.Is(1f, 0f);
        c.Last.Loudest();
        Check("...its place isn't one for a moment: heard again after", c.Last.Loudest() is > .1f and < 1f);
        loop.End();
        for(var i = 0; i < 5; i++) c.Last.Loudest();
        Check("let go of: it fades out, and is over", c.Last.Loudest() == 0 && loop.Over && !c.Engine.Goes(loop), $"{c.Last.Loudest()}, over {loop.Over}");
        loop = c.Engine.Begin(clip, 0, 1f, 0f, null)!;
        Thread.Sleep(600);
        for(var i = 0; i < 4; i++) c.Last.Loudest();
        Check("nobody says anything of it for half a second: over by itself", loop.Over);
        loop = c.Engine.Begin(clip, 0, 1f, 0f, null)!;
        c.Engine.Failed();
        Check("the output it's on let go of: it doesn't go on, and none is begun", !c.Engine.Goes(loop) && c.Engine.Begin(clip, 0, 1f, 0f, null) == null);
        c.Engine.Stop();
    }

    /// <summary>What all of it goes through at the end: twice as loud.</summary>
    private sealed class Twice(ISampleProvider from) : ISampleProvider {
        public WaveFormat WaveFormat => from.WaveFormat;
        public int Read(float[] buffer, int offset, int count) {
            var n = from.Read(buffer, offset, count);
            for(var i = 0; i < n; i++) buffer[offset + i] *= 2;
            return n;
        }
    }
    private static void LastStage() {
        float Slapped(Func<ISampleProvider, ISampleProvider>? last, out int outputs) {
            var (now, made, asked) = (0.0, new ConcurrentQueue<Player>(), 0);
            var engine = new SoundEngine(() => now, new SoundClips(() => now, _ => null, (_, _) => { }), _ => ("A", false), (_, _) => { }, (wanted, mixed) => { var p = new Player(_ => { }); made.Enqueue(p); return (p, mixed, wanted); }) {
                Last = last == null ? null : mixed => { Interlocked.Increment(ref asked); return last(mixed); },
            };
            bool Ready() => Soon(() => { engine.Step(new ReverbSet(0f, .5f, .5f, 1f, 0)); return engine.Ready; });
            Ready();
            engine.Failed();
            now = 100;
            Ready();
            engine.Play(Enumerable.Repeat(.25f, SoundRate).ToArray(), 0, 1f, 0f, false, 1f, 0f, null);
            var loud = made.Last().Loudest();
            engine.Stop();
            outputs = asked;
            return loud;
        }
        float plain = Slapped(null, out _), through = Slapped(mixed => new Twice(mixed), out var made);
        Check("the last stage: all of it goes through there", plain > .05f && MathF.Abs(through - 2 * plain) < 1e-4f, $"{plain}, {through}");
        Check("...asked for anew with each output", made == 2, made);
    }

    private static void Voices() {
        var c = new Case();
        c.Opened();
        var pair = new PairChannel(true);
        c.Engine.Play(Enumerable.Repeat(.5f, SoundRate * 5).ToArray(), 0, 1f, 0f, true, 1f, 0f, pair);
        c.Engine.Hush.Se = true;
        Check("the game's effects quiet in the background: a voice is still heard", c.Last.Loudest() > .1f && pair.Until > 0);
        c.Engine.Hush.Voice = true;
        Check("...its voices too: not that one either", c.Last.Loudest() == 0);
        c.Engine.Hush.Voice = false;
        Check("...heard again after", c.Last.Loudest() > .1f);
        pair.Stopped = true;
        Check("their pair muted: ended", c.Last.Loudest() == 0);
        c.Engine.Hush.Se = false;
        c.Engine.Play([.5f], 0, float.NaN, 0f, false, float.NaN, 1f, null);
        c.Engine.Play([.5f], 0, 1f, float.NaN, false, 1f, 1f, null);
        c.Slap();
        Check("one whose place isn't one: left out, the next is heard", c.Last.Loudest() is > .1f and < 10f, c.Last.Loudest());
    }

    private static void Late() {
        using var may = new ManualResetEventSlim();
        var c = new Case { Play = _ => may.Wait() };
        var frame = Stopwatch.StartNew();
        c.Step();
        Check("opened beside the frame: the frame goes on", frame.ElapsedMilliseconds < 2000 && !c.Engine.Ready);
        Check("...which one is asked first", Soon(() => { c.Step(); return c.Made.Count == 1; }) && c.Wanted.SequenceEqual(["A"]), string.Join(" ", c.Wanted));
        c.Slap();   // (before there's an output)
        c.Settle();
        Check("...one at a time, and not there before it plays", c.Made.Count == 1 && !c.Engine.Ready, c.Made.Count);
        may.Set();
        Check("...there, on another thread than the frame's", c.Opened() && c.Last.Thread != Environment.CurrentManagedThreadId);
        Check("what was asked for before isn't played late", c.Last.Loudest() == 0);
        c.Slap();
        Check("what's asked for now is", c.Last.Loudest() > .1f);
        Check("nothing said", c.Said.IsEmpty, string.Join(", ", c.Said));
        c.Engine.Stop();
        Check("unloading: let go of", Soon(() => c.Last.Gone) && !c.Engine.Ready);
    }

    private static void Stops() {
        var c = new Case();
        c.Opened();
        var first = c.Last;
        c.Now = 60;
        first.Stops();
        Check("one that stops by itself: another right away", c.Till(() => c.Engine.Ready && c.Last != first) && Soon(() => first.Gone));
        var second = c.Last;
        c.Now = 62;
        second.Stops();
        c.Settle();
        Check("one that stops within a few seconds: left alone for some", !c.Engine.Ready && c.Made.Count == 2 && Soon(() => second.Gone), c.Made.Count);
        c.Now = 67;
        Check("...then another", c.Opened() && c.Made.Count == 3);

        c.Play = p => p.Stops();
        c.Now = 120;
        c.Last.Stops();
        c.Settle();
        Check("one that stops as it's told to play: seen, and left alone", !c.Engine.Ready && c.Made.Count == 4 && Soon(() => c.Last.Gone), c.Made.Count);

        c.Play = _ => { };
        c.Now = 130;
        c.Opened();
        Check("a sound that can't be played: said, the output let go of", c.Engine.Failed() && !c.Engine.Ready && Soon(() => c.Last.Gone));
        Check("...once", !c.Engine.Failed());
        c.Settle();
        Check("...opened again a few seconds on", !c.Engine.Ready && c.Made.Count == 5, c.Made.Count);
        c.Now = 135;
        Check("...there", c.Opened() && c.Made.Count == 6);
    }

    private static void Fails() {
        var good = false;
        Case c = null!;
        c = new Case((wanted, mixed) => throw new InvalidOperationException("invented"), (wanted, mixed) => {
            var (player, feed, _) = c.Way(wanted, mixed);
            if(!good) ((Player)player).Dispose();
            return good ? (player, feed, string.Empty) : throw new InvalidOperationException("invented too");
        });
        c.Till(() => c.Said.Count == 2);
        c.Settle();
        Check("none can be opened: said for both ways", !c.Engine.Ready && c.Said.Count == 2 && c.Made.Count == 1, string.Join(", ", c.Said));
        for(var i = 1; i <= 3; i++) { c.Now = i * 5; c.Till(() => c.Made.Count == i + 1); c.Settle(); }
        Check("...tried every few seconds, said once", c.Made.Count == 4 && c.Said.Count == 2, $"{c.Made.Count} tries, {string.Join(", ", c.Said)}");
        good = true;
        c.Now = 20;
        Check("...there's one again, the plain way: heard", c.Opened());
        c.Slap();
        Check("...by the one that plays", c.Last.Loudest() > .1f);

        var bad = new Case { Play = _ => throw new InvalidOperationException("invented") };
        bad.Till(() => bad.Made.Count == 1);
        bad.Settle();
        Check("one that can't play: let go of, never taken", !bad.Engine.Ready && bad.Last.Gone);
    }

    private static void Follows() {
        var c = new Case();
        c.Opened();
        var first = c.Last;
        c.Now = 2;
        c.Game = "B";
        c.Settle();
        Check("the game's sound moves: not looked for in every frame", c.Engine.Ready && c.Made.Count == 1);
        c.Now = 10;
        Check("...a few seconds on: ours follows", c.Till(() => c.Made.Count == 2 && c.Engine.Ready) && c.Wanted.Last() == "B" && Soon(() => first.Gone), string.Join(" ", c.Wanted));
        c.Now = 20;
        c.Settle();
        Check("...and stays", c.Made.Count == 2);

        // (sound of the game's process on two devices: whichever ours is on, it's found on the other one)
        var two = new Case { Both = true };
        two.Opened();
        for(two.Now = 1; two.Now <= 180; two.Now++) { two.Step(); two.Till(() => two.Engine.Ready); Thread.Sleep(2); two.Step(); }
        Check("its sound on two devices: ours doesn't go to and fro all the time", two.Made.Count is > 2 and < 9, two.Made.Count);

        var asked = 0;
        var broken = new SoundEngine(() => c.Now, new SoundClips(() => 0, _ => null, (_, _) => { }), _ => { asked++; throw new InvalidOperationException("invented"); }, (what, _) => c.Said.Enqueue(what), c.Way);
        Check("it can't be looked for: the default one, and said", Soon(() => { broken.Step(default); return broken.Ready; }) && c.Wanted.Last() == "" && c.Said.Count == 1, string.Join(", ", c.Said));
        c.Now += 4;
        for(var i = 0; i < 20; i++) { broken.Step(default); Thread.Sleep(2); }
        Check("...left alone for a while", asked == 1, asked);
        c.Now += 2;
        Check("...then looked for again", Soon(() => { broken.Step(default); return asked == 2; }), asked);
    }

    /// <summary>(Last: after this nothing is begun any more.)</summary>
    private static void LetGoWhileOpening() {
        using ManualResetEventSlim may = new(), begun = new();
        var c = new Case { Play = _ => { begun.Set(); may.Wait(); } };
        Soon(() => { c.Step(); return begun.IsSet; });
        Background.Close();
        c.Engine.Stop();
        Check("unloading while it opens: waited for, and named", Background.Left(TimeSpan.FromMilliseconds(200)).Contains("sound output") && !c.Last.Gone);
        may.Set();
        var left = Background.Left(TimeSpan.FromSeconds(10));
        Check("...let go of once it's open", left.Length == 0 && c.Last.Gone && !c.Engine.Ready, string.Join(", ", left));
        c.Now = 100;
        c.Settle();
        Check("...none opened after", c.Made.Count == 1 && !c.Engine.Ready);
    }
}
