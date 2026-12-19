using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Buttplug.Client;
using Buttplug.Core;
using Buttplug.Core.Messages;

namespace GrabbySlappy;

// Toys (Toys.cs): the connection to Intiface Central (Buttplug.io, a WebSocket on this PC - it talks to the toys over
// Bluetooth). One loop on its own thread: connect, scan, then about 15 times a second the latest level the game wants
// goes to every toy not unticked (its vibrate, oscillate or rotate motors) - only when it changed, never a backlog; a send or a stop that didn't go through
// is tried again on the next pass. Not there: tried again now and then, quietly. The game quiet for half a second (a
// freeze, a loading screen): 0. Every Buttplug call is made from this loop - never from the game's thread - and nothing
// here throws back at the game. No Dalamud in here either.
internal sealed class ToyLink : IDisposable {
    public const string NotRunning = "Not connected - is Intiface Central running with its server started?";
    private const string ClientName = "Slappy & Grabby";

    /// <summary>A toy with something to vibrate: its name (what unticking is kept by), the name to show, how many motors.</summary>
    public readonly record struct Device(string Name, string Shown, int Motors);

    public readonly string Url;
    public volatile string Status = "Connecting...";
    public volatile Device[] Devices = Array.Empty<Device>();
    public bool Connected => connected;
    /// <summary>Its loop has ended (closed, or never started: a bad address) - a new link can take over.</summary>
    public bool Closed => loop.IsCompleted;

    private readonly Action<string> log;
    private readonly ToyMixer mixer = new();
    private readonly ToyGate gate = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly CancellationTokenSource cancel = new();
    private readonly SemaphoreSlim wake = new(0);
    private readonly Task loop;
    private volatile HashSet<string> off;
    private volatile bool connected, closing, stopNow, scanNow, devicesChanged;
    private string lastProblem = string.Empty;

    // (one connection's own: its client dropping says so here - an old client's late word can't end a newer one)
    private sealed class Session { public volatile bool Dropped; }

    public ToyLink(string url, Action<string> log, IEnumerable<string>? devicesOff = null) {
        Url = url;
        this.log = log;
        off = new HashSet<string>(devicesOff ?? Array.Empty<string>());
        loop = Task.Run(() => Loop(cancel.Token));
    }

    private double Now => clock.Elapsed.TotalSeconds;

    /// <summary>(The game, every frame) the steady level, 0 to 1 - 0 too: it's what tells the link the game's still there.</summary>
    public void SetSteady(float level) { lock(mixer) mixer.SetSteady(level, Now); }

    /// <summary>A short pulse: this level held a moment, faded out by the end.</summary>
    public void Pulse(float level, double seconds, double hold = 0.1) { lock(mixer) mixer.Pulse(level, seconds, Now, hold); }

    public void SetMax(float max) { lock(mixer) mixer.Max = ToyMixer.Clamp01(max); }

    public void SetDevicesOff(IEnumerable<string> names) { off = new HashSet<string>(names); devicesChanged = true; Wake(); }

    public void Scan() { scanNow = true; Wake(); }

    /// <summary>Every toy stopped now (the level forgotten - it starts again from what the game sets next).</summary>
    public void StopAll() {
        lock(mixer) mixer.Clear();
        stopNow = true;
        Wake();
    }

    /// <summary>Stopped, disconnected, the loop ended - waiting for that at most this long (0: not at all, it goes on by itself).</summary>
    public void Close(TimeSpan wait) {
        lock(mixer) mixer.Clear();
        closing = true;
        stopNow = true;
        Wake();
        // (not connected: nothing to stop - whatever it's waiting on dropped at once; connected: a moment to stop the
        // toys and say goodbye, then dropped anyway)
        if(!connected) cancel.Cancel();
        else cancel.CancelAfter(TimeSpan.FromSeconds(2));
        if(wait > TimeSpan.Zero) {
            try { loop.Wait(wait); } catch(Exception) { }
            cancel.Cancel();
        }
    }

    public void Dispose() => Close(TimeSpan.FromSeconds(1));

    private void Wake() { try { if(wake.CurrentCount == 0) wake.Release(); } catch(Exception) { } }

    private async Task Loop(CancellationToken token) {
        if(!Uri.TryCreate(Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("ws" or "wss")) {
            Status = "Not connected - the address should look like ws://127.0.0.1:12345";
            return;
        }
        var wait = 5.0;
        while(!token.IsCancellationRequested && !closing) {
            var client = new ButtplugClient(ClientName);
            var session = new Session();
            EventHandler onDropped = (_, _) => { session.Dropped = true; Wake(); };
            EventHandler<DeviceAddedEventArgs> onAdded = (_, _) => { devicesChanged = true; Wake(); };
            EventHandler<DeviceRemovedEventArgs> onRemoved = (_, _) => { devicesChanged = true; Wake(); };
            client.ServerDisconnect += onDropped;
            client.DeviceAdded += onAdded;
            client.DeviceRemoved += onRemoved;
            var stopped = false;
            try {
                Status = "Connecting...";
                // (a handshake that never answers: given up on all the same)
                using(var timeout = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                    timeout.CancelAfter(TimeSpan.FromSeconds(5));
                    await client.ConnectAsync(new ButtplugWebsocketConnector(uri), timeout.Token).WaitAsync(TimeSpan.FromSeconds(5), token);
                }
                connected = true;
                wait = 5;
                lastProblem = string.Empty;
                log($"connected to {Url}");
                gate.Reset();
                devicesChanged = true;
                Status = "Connected";
                await Bounded(() => client.StartScanningAsync(token), 1000, "scan");
                var resend = false;   // (the toys changed, or the last send didn't go through: everyone gets the level again - an unticked one its 0)
                while(!token.IsCancellationRequested && !session.Dropped && client.Connected) {
                    if(stopNow) {
                        stopNow = false;
                        if(await Bounded(() => client.StopAllDevicesAsync(token), 400, "stop all")) {
                            gate.Reset();
                            stopped = true;
                            log("stop all sent");
                        } else {
                            stopNow = true;   // (again on the next pass)
                            resend = true;    // (and a 0 on its way, if the level's 0)
                        }
                    }
                    if(closing && stopped) break;
                    if(!closing) stopped = false;
                    if(scanNow) {
                        scanNow = false;
                        await Bounded(() => client.StopScanningAsync(token), 1000, "stop scanning");
                        await Bounded(() => client.StartScanningAsync(token), 1000, "scan");
                    }
                    if(devicesChanged) {
                        devicesChanged = false;
                        Devices = Snapshot(client);
                        Status = $"Connected - {Devices.Length} toy{(Devices.Length == 1 ? "" : "s")}";
                        resend = true;
                    }
                    float level;
                    lock(mixer) level = mixer.Level(Now);
                    if(gate.ShouldSend(level, Now, resend)) {
                        if(await Send(client, level, resend, token)) { gate.Done(level, Now); resend = false; }
                        else { gate.Failed(Now); resend = true; }
                    }
                    try { await wake.WaitAsync(TimeSpan.FromSeconds(ToyGate.Gap), token); } catch(OperationCanceledException) { }
                }
            } catch(OperationCanceledException) when(token.IsCancellationRequested || closing) {
            } catch(ButtplugHandshakeException ex) {
                Problem("Intiface Central answered but wouldn't connect - it may need updating.", ex);
            } catch(Exception ex) {
                Problem(NotRunning, ex);
            } finally {
                if(connected) {
                    if(!stopped) await Bounded(() => client.StopAllDevicesAsync(CancellationToken.None), 400, "stop all");
                    await Bounded(() => client.DisconnectAsync(), 400, "disconnect");
                    log("disconnected");
                }
                connected = false;
                Devices = Array.Empty<Device>();
                client.ServerDisconnect -= onDropped;
                client.DeviceAdded -= onAdded;
                client.DeviceRemoved -= onRemoved;
                try { client.Dispose(); } catch(Exception) { }
            }
            if(token.IsCancellationRequested || closing) break;
            if(session.Dropped && lastProblem.Length == 0) Status = NotRunning;
            try { await Task.Delay(TimeSpan.FromSeconds(wait), token); } catch(OperationCanceledException) { break; }
            wait = Math.Min(wait * 2, 30);
        }
        Status = "Off";
    }

    /// <summary>Couldn't connect (or lost it): shown in the status, logged once - not again while it's the same.</summary>
    private void Problem(string status, Exception ex) {
        Status = status;
        var said = ex.GetBaseException().Message;
        if(said == lastProblem) return;
        lastProblem = said;
        log($"{status} ({said})");
    }

    /// <summary>A call given this long at most - true: it went through.</summary>
    private async Task<bool> Bounded(Func<Task> call, int ms, string what) {
        try { await call().WaitAsync(TimeSpan.FromMilliseconds(ms)); return true; }
        catch(Exception ex) { log($"{what}: {ex.GetBaseException().Message}"); return false; }
    }

    // (what a level can drive, best first: a motor that does more than one - a stroker's oscillate and position - gets
    // the first it has. Position isn't one: it wants strokes, not a level)
    private static readonly OutputType[] LevelOutputs = { OutputType.Vibrate, OutputType.Oscillate, OutputType.Rotate };

    /// <summary>A toy's motors a level can drive, each with what it's driven by.</summary>
    private static IEnumerable<(ButtplugClientDeviceFeature Feature, OutputType Kind)> Motors(ButtplugClientDevice device) {
        foreach(var feature in device.Features.Values)
            foreach(var kind in LevelOutputs)
                if(feature.HasOutput(kind)) { yield return (feature, kind); break; }
    }

    private static DeviceOutputCommand Command(OutputType kind, double level) => kind switch {
        OutputType.Oscillate => DeviceOutput.Oscillate.Percent(level),
        OutputType.Rotate => DeviceOutput.Rotate.Percent(level),
        _ => DeviceOutput.Vibrate.Percent(level),
    };

    private static Device[] Snapshot(ButtplugClient client) {
        var list = new List<Device>();
        foreach(var device in client.Devices) {
            var motors = Motors(device).Count();
            if(motors == 0) continue;
            list.Add(new Device(device.Name, string.IsNullOrWhiteSpace(device.DisplayName) ? device.Name : device.DisplayName, motors));
        }
        return list.ToArray();
    }

    /// <summary>The level to every vibrator of every toy that isn't unticked - an unticked one 0 (once, when the list
    /// changed). True: every one of them went through (one failing doesn't keep the rest from being tried).</summary>
    private async Task<bool> Send(ButtplugClient client, float level, bool force, CancellationToken token) {
        var skip = off;
        var sends = new List<Task>();
        var ok = true;
        ButtplugClientDevice[] devices;
        try { devices = client.Devices; } catch(Exception ex) { log($"vibrate: {ex.GetBaseException().Message}"); return false; }
        foreach(var device in devices) {
            try {
                var unticked = skip.Contains(device.Name);
                if(unticked && !force) continue;
                var value = unticked ? 0.0 : Math.Clamp(level, 0f, 1f);
                foreach(var (feature, kind) in Motors(device)) {
                    try { sends.Add(feature.RunOutputAsync(Command(kind, value), token)); }
                    catch(Exception ex) { ok = false; log($"vibrate {device.Name}: {ex.GetBaseException().Message}"); }
                }
            } catch(Exception ex) { ok = false; log($"vibrate {device.Name}: {ex.GetBaseException().Message}"); }
        }
        if(sends.Count > 0 && !await Bounded(() => Task.WhenAll(sends), 500, "vibrate")) ok = false;
        return ok;
    }
}
