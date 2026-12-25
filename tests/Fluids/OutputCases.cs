using System;
using System.Collections.Generic;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>The output the sounds go to stops by itself, whenever: it's seen, and it's opened again. (No device is opened here.)</summary>
internal static class OutputCases {
    private static void Run() {
        var h = Headless.Start();
        var mixer = Headless.Field(Headless.PluginType, "soundMixer")!.FieldType;
        var format = mixer.Assembly.GetType("NAudio.Wave.WaveFormat", true)!.GetMethod("CreateIeeeFloatWaveFormat")!.Invoke(null, [44100, 2]);
        var feed = Activator.CreateInstance(mixer, format)!;
        Delegate? stops = null;
        var gone = 0;
        object Player(Action play) => StandIn.Make(Headless.Field(Headless.PluginType, "soundOut")!.FieldType, new Dictionary<string, StandIn.Answer> {
            ["PlaybackStopped"] = (_, args) => { stops = (Delegate)args[0]!; return null; },
            ["add_PlaybackStopped"] = (_, args) => { stops = (Delegate)args[0]!; return null; },
            ["Play"] = (_, _) => { play(); return null; },
            ["Dispose"] = (_, _) => { gone++; return null; },
        });
        void Stops() => stops!.DynamicInvoke(null, null);
        bool Stopped() => (bool)h.Get("soundOutStopped")!;
        double FailedAt() => (double)h.Get("soundOutFailedAt")!;

        var player = Player(() => { });
        h["soundOutFailedAt"] = 0.0;
        h.Call("StartOut", player, feed);
        Check("an output that plays: open", h.Get("soundOut") == player && !Stopped() && FailedAt() < 0);
        h.Call("StopSounds");
        Stops();
        Check("...stopped by us, which it says later: nothing to do with the next one", h.Get("soundOut") == null && gone == 1 && !Stopped() && FailedAt() < 0);

        player = Player(Stops);
        h.Call("StartOut", player, feed);
        Check("one that stops before it's even said to play: seen", h.Get("soundOut") == player && Stopped());
        Check("...and left alone for a few seconds, not opened with every sound", FailedAt() >= 0 && !(bool)h.Call("EnsureSoundOut")!);

        gone = 0;
        h["soundOut"] = null;
        var thrown = false;
        try { h.Call("StartOut", Player(() => throw new InvalidOperationException("invented")), feed); } catch(InvalidOperationException) { thrown = true; }
        Check("one that can't play: let go of, and said", thrown && gone == 1 && h.Get("soundOut") == null);
    }
}
