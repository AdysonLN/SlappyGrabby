using System;
using System.Threading.Tasks;
using FFXIVClientStructs.SQEX.Sd.Driver;
using FFXIVClientStructs.SQEX.Sd.Driver.Core;
using NAudio.Wave;

namespace GrabbySlappy;

// Your own ears after a few drinks, or a joint: how it all sounds (RpHearing.cs). As the drunk screen: only yours, off by itself where that
// is, nothing's sent to anyone.
/// <summary>The ears themselves: SlappyEars.dll loaded once there's something to hear, and what the plugin's own sounds go through (Behind). The game's
/// sound is left alone for now: RpGameSound.cs and GameMixes are here, and nobody calls them yet.</summary>
/// <param name="library">Where SlappyEars.dll is.</param>
internal sealed class Ears(Func<string> library) : IDisposable {
    private readonly object gate = new();                                     // (the plugin's own sounds have a thread too)
    private RpHearing? own;
    private float drunk, high;
    private double told;
    private Task? loading;
    private readonly Retry rest = new();                                      // (it couldn't be loaded: tried again after a while)
    private bool over;

    /// <summary>(The UI, every frame, after TipsyScreen)</summary>
    internal void Update(float dt, Settings config, Tipsiness tipsiness, PassedOut passedOut, TipsyScreen tipsyScreen) {
        // (through the phone's camera too: that has eyes of its own, but no ears)
        var off = !config.Enabled || tipsiness.Off || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas] || !config.RpEarsOn || config.RpEars <= 0;
        var much = off ? 0 : Math.Clamp(config.RpEars, 0, 1);
        // (passed out: with how dark it gets)
        var faint = MathF.Max(passedOut.Screen.Dark, passedOut.Screen.Shut) * Math.Clamp(config.RpScreenOut, 0, 1) * much;
        var now = clock.Elapsed.TotalSeconds;
        Step(dt, off, MathF.Min(tipsiness.Drunk, 1) * much, tipsiness.High * much, faint, config.RpScreenCalm, now - tipsyScreen.From, now);      // (the second: the picture's)
    }

    /// <summary>Every frame (the UI): how much there is to hear, 0 to 1 each, by the setting already.</summary>
    private void Step(float dt, bool off, float toDrunk, float toHigh, float faint, bool calm, double time, double now) {
        if(over) return;
        var k = 1 - MathF.Exp(-MathF.Min(dt, .1f) / (off ? .25f : 1.4f));
        drunk = Go(drunk, toDrunk);
        high = Go(high, toHigh);
        // (what's hardly there isn't worth anything: then nothing's touched. Off: faded out in a third of a second, not slid back)
        var on = !off && drunk + high + faint > .02f;
        if(on && !RpHearing.Loaded) {
            if(loading is { IsCompleted: true } done) {
                loading = null;
                if(!done.IsCompletedSuccessfully) rest.Failed(now);           // (why: Background has said it)
            }
            if(loading == null && !rest.Rests(now)) loading = Background.Run("drunk sound loaded", _ => RpHearing.Load(library()));
        }
        if(!RpHearing.Loaded) return;
        (own ??= new RpHearing(SoundRate)).Want(on, drunk, high, faint, calm, time, told = now);
        float Go(float x, float to) { x += (to - x) * k; return to <= 0 && x < .004f ? 0 : x; }
    }

    /// <summary>(Turned off, logged out, unloading) nothing's done to any sound any more: it fades out by itself, in a third of a second.</summary>
    internal void GiveBack() {
        drunk = high = 0;
        own?.Want(false, 0, 0, 0, true, 0, told);
    }

    /// <summary>(Unloading, after the plugin's own sounds have stopped)</summary>
    public void Dispose() {
        over = true;
        lock(gate) { own?.Free(); own = null; }
        RpHearing.Unload();
    }

    /// <summary>The last thing the plugin's own sounds go through (SoundEngine.Last).</summary>
    internal ISampleProvider Behind(ISampleProvider mixed) => new Heard(mixed, this);

    private sealed class Heard(ISampleProvider from, Ears ears) : ISampleProvider {
        public WaveFormat WaveFormat => from.WaveFormat;
        public unsafe int Read(float[] buffer, int offset, int count) {
            var n = from.Read(buffer, offset, count);
            if(ears.own == null || n < 2) return n;
            lock(ears.gate) if(ears.own is { Rests: false } own) fixed(float* sound = &buffer[offset]) own.Process(sound, n / 2, 2);
            return n;
        }
    }

    private static bool? gameKnown;

    /// <summary>The game's last mixes: the one your headphones get, and the one that's all round (added to it). In each the equalizer, second in the row.
    /// Read the careful way: the game makes them anew when the device changes, and it doesn't ask us.</summary>
    internal static unsafe int GameMixes(Span<RpGameSound.Mix> into) {
        if(!(gameKnown ??= RpGameSound.Known(() => Data.GameData.Repositories["ffxiv"].Version))) return 0;
        var all = CoreMasterVoice.Instances();
        var known = (nint)Equalizer4Band.StaticVirtualTablePointer;
        var n = 0;
        if(all == null) return 0;
        for(var i = 0; i < 5 && n < into.Length; i++) {
            CoreMasterVoice mix; nint what;
            var at = (nint)all[i];
            if(at == 0 || !ReadCarefully(at, &mix, sizeof(CoreMasterVoice)) || mix.BusId is not (MasterBusId.Bed or MasterBusId.Ambisonics) || mix.EffectCount is < 2 or > 4) continue;
            var effect = (nint)mix.Effects[1].Value;
            // (what's kept there is the part of it that works on sound, 8 bytes in: what it is stands at its start)
            if(effect == 0 || !ReadCarefully(effect - 8, &what, 8)) continue;
            into[n++] = new() { Effect = effect, Known = known != 0 && what == known };
        }
        return n;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern unsafe int ReadProcessMemory(nint process, nint at, void* into, nint size, nint* read);
    /// <summary>Memory that may be gone by now: no, then, not a crash.</summary>
    private static unsafe bool ReadCarefully(nint at, void* into, int size) { nint read; return ReadProcessMemory(-1, at, into, size, &read) != 0 && read == size; }
}
