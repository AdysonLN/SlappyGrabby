using System;
using System.Collections.Generic;
using System.Reflection;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>The output the sounds go to stops by itself, whenever: it's seen, and it's opened again. (No device is opened here.)</summary>
internal static class OutputCases {
    private static void Run() {
        var sounds = Headless.Start().Get("sounds")!;
        var engine = sounds.GetType();
        object? Get(string field) => Headless.Field(engine, field)!.GetValue(sounds);
        object? Call(string method, params object?[] args) {
            try { return engine.GetMethod(method, Headless.Any)!.Invoke(sounds, args); }
            catch(TargetInvocationException ex) { throw ex.InnerException!; }
        }
        var mixer = Headless.Field(engine, "soundMixer")!.FieldType;
        var format = mixer.Assembly.GetType("NAudio.Wave.WaveFormat", true)!.GetMethod("CreateIeeeFloatWaveFormat")!.Invoke(null, [44100, 2]);
        var feed = Activator.CreateInstance(mixer, format)!;
        Delegate? stops = null;
        var gone = 0;
        object Player(Action play) => StandIn.Make(Headless.Field(engine, "soundOut")!.FieldType, new Dictionary<string, StandIn.Answer> {
            ["PlaybackStopped"] = (_, args) => { stops = (Delegate)args[0]!; return null; },
            ["add_PlaybackStopped"] = (_, args) => { stops = (Delegate)args[0]!; return null; },
            ["Play"] = (_, _) => { play(); return null; },
            ["Dispose"] = (_, _) => { gone++; return null; },
        });
        void Stops() => stops!.DynamicInvoke(null, null);
        bool Stopped() => (bool)Get("soundOutStopped")!;
        double FailedAt() => (double)Get("soundOutFailedAt")!;

        var player = Player(() => { });
        Headless.Set(sounds, "soundOutFailedAt", 0.0);
        Call("StartOut", player, feed);
        Check("an output that plays: open", Get("soundOut") == player && !Stopped() && FailedAt() < 0);
        Call("StopSounds");
        Stops();
        Check("...stopped by us, which it says later: nothing to do with the next one", Get("soundOut") == null && gone == 1 && !Stopped() && FailedAt() < 0);

        player = Player(Stops);
        Call("StartOut", player, feed);
        Check("one that stops before it's even said to play: seen", Get("soundOut") == player && Stopped());
        Check("...and left alone for a few seconds, not opened with every sound", FailedAt() >= 0 && !(bool)Call("EnsureSoundOut")!);

        gone = 0;
        Headless.Set(sounds, "soundOut", null);
        var thrown = false;
        try { Call("StartOut", Player(() => throw new InvalidOperationException("invented")), feed); } catch(InvalidOperationException) { thrown = true; }
        Check("one that can't play: let go of, and said", thrown && gone == 1 && Get("soundOut") == null);
    }
}
