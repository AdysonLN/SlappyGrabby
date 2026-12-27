using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

/// <summary>One of your toys a pair's remote can buzz (Settings.RemoteToys - one per kind: vibrator, plug, penis ring,
/// nipple clamps): Slappy's own model, or an item you wear yourself standing in for it.</summary>
[Serializable]
public sealed class RemoteToyGear {
    public bool On;
    public bool Own;                                    // your own worn item (Slot) - not Slappy's model
    public int Slot = 5;                                // ...which gear slot: 0 head .. 9 left ring
    public int Spot;                                    // the vibrator: 0 pussy, 1 butthole
    public float Size = 1f;
    public System.Numerics.Vector3 Color = new(1f, 0.22f, 0.62f);
    public float Depth = 0.5f;                          // the vibrator: how far in (0 at the opening, 1 deep)
    public System.Numerics.Vector3 Offset;              // moved from where it sits (metres: side, up, in / along / out - RemotePositionNames)
    public float Spin;                                  // turned round itself (degrees)

    internal RemoteToyGear Copy() => (RemoteToyGear)MemberwiseClone();

    internal static RemoteToyGear[] Defaults() => new[] {
        new RemoteToyGear { On = true }, new RemoteToyGear(), new RemoteToyGear { Color = new Vector3(0.12f, 0.12f, 0.13f) }, new RemoteToyGear { Color = new Vector3(0.85f, 0.85f, 0.9f) },
    };
}

/// <summary>A pair's side of it, as they tell it.</summary>
internal sealed class RemoteToySide {
    public readonly RemoteToyGear?[] Gear = new RemoteToyGear?[RemoteToyCount];   // their toys (null: not one of theirs)
    public bool GearSent;
    public float Shake = 1f;           // (how hard their body trembles with them - as they've set it)
    public string To = string.Empty;   // whose toys their remote is on
    public readonly ToySource Source = new();
    public readonly HashSet<string> Accepts = new(), Denies = new();
}

/// <summary>A remote on someone's toys: its pattern, speed, each toy's level, the button.</summary>
internal sealed class ToySource {
    public int Pattern;
    public float Speed = 1f;
    public readonly float[] Levels = new float[RemoteToyCount];
    public bool Burst;
    public string Who = string.Empty;   // (whose remote - shown)
    public bool Active => Burst || Array.Exists(Levels, l => l > 0.005f);
}

/// <summary>Someone's toys buzzing on your screen this frame - from every remote on them. Swapped whole each frame
/// (UI), read by the bone update.</summary>
internal sealed class ToyRun {
    public nint Receiver;
    public bool Mine;                    // (your own body: your hands, your real toys)
    public readonly RemoteToyGear?[] Gear = new RemoteToyGear?[RemoteToyCount];
    public readonly List<ToySource> From = new();
    public readonly float[] Felt = new float[RemoteToyCount];   // (each toy now, 0 to 1)
    public float Most;
    public bool Active;
    public float Shake = 1f;             // (how hard their body trembles with it - theirs as they've set it)
    public readonly HashSet<string>?[] OwnBones = new HashSet<string>?[RemoteToyCount];   // (your own item's bones to shake - read from its model)
}

// The toy remote (/slappy remote): a DPS action between two synced players. The one receiving sets their toys up
// (My toys); the one with the remote - the phone in their hand, a remote's screen on it - buzzes them: a pattern, how
// strong each toy is, a button held for full. The one receiving reacts on every screen: their body trembles and their
// flesh quivers, their face, moans, a hand on the part when it's strong (their own game), their real toys (Toys.cs).
// Asked first, as a DPS is (the same tick: DpsOk). The patterns run on each screen from what's sent - pattern, speed,
// levels, the button - not the level itself every frame.
internal sealed class ToyRemote(Settings config, Scene scene, TestCopy copyForTests, Companions companions, Holds holds, TestToy testToy,
    HoleSpots holeSpots, MeasuredSpots measuredSpots, Names names, WornFace wornFace, Dictionary<string, RemotePlayer> remotes,
    Dictionary<string, nint> byIdent, ToyRemote.People people, ToyRemote.Permissions consent, ToyRemote.Phone phone,
    ToyRemote.Hands grab, Func<bool> noFollowHere, Action save) {
    internal sealed record People(Func<nint, RemotePlayer?> RemoteFor, Func<nint, string> IdentOf, Func<nint, string> NameOf, CarryPairUid PairUidHere);
    internal sealed record Permissions(Func<string, bool> Accepted, Action<string> EndFor, Action Expire, Action Clear,
        Func<string, Dictionary<string, RemoteToySide>, string> Request);
    internal sealed record Phone(Func<bool> Up, Func<bool> TakeOut, Action PutAway, Func<nint, int> SideOf);
    internal delegate bool FindTarget(nint actor, int index, out Target target);
    internal delegate bool BreastFront(nint actor, int breast, out SkinCloud? cloud, out int vertex);
    internal sealed record Hands(FindTarget TargetFor, FindTarget SkinTarget, BreastFront FrontVertex, Func<Target, int, int, bool> Start);

    internal static readonly string[] RemotePatternNames = { "Steady", "Pulse", "Wave", "Escalate", "Tease", "Heartbeat" };
    private const double RemoteAskSeconds = 40, RemoteGraceSeconds = 6;
    internal static readonly Action AlwaysIsDps = () => ImGui.TextDisabled("Always Accept: all their DPS, not only this.");

    /// <summary>Your toys, made sure of: one per kind.</summary>
    internal RemoteToyGear[] MyRemoteGear() {
        if(config.RemoteToys is not { Length: RemoteToyCount } g || Array.Exists(g, x => x == null)) {
            var fresh = RemoteToyGear.Defaults();
            if(config.RemoteToys != null) for(var i = 0; i < Math.Min(config.RemoteToys.Length, RemoteToyCount); i++) if(config.RemoteToys[i] != null) fresh[i] = config.RemoteToys[i];
            config.RemoteToys = fresh;
        }
        return config.RemoteToys;
    }

    // ---------------------------------------------------------------- what's going on

    /// <summary>Your remote, on whose toys: yours (a test), your test copy's (yours) or a pair's - asked first.</summary>
    private sealed class RemoteSession {
        public nint Target;
        public string To = string.Empty;   // (their ident - empty: yours / your test copy's, nobody to ask)
        public double AskedAt = -1;
        public bool WasOn, Said;
        public double GoneSince = -1, LostSince = -1;
    }
    private RemoteSession? remoteSession;
    private int remotePattern;
    private float remoteSpeed = 1f;
    private readonly float[] remoteLevels = { 0.5f, 0.5f, 0.5f, 0.5f };
    private bool remoteLinked = true;
    private float remoteMaster = 0.5f;
    private bool remoteBurst;           // (the buzz button held)
    private bool remotePhoneOut;         // (the phone taken out for the remote: put away with it)
    private bool remoteToyPreview;      // (My toys: shown on you, nothing buzzing)
    private int remoteBurstFrame = -1;   // (the frame the buzz button last said it's held: not drawn since - let go)

    private readonly Dictionary<string, RemoteToySide> remoteToySides = new();
    private RemoteToySide ToySideOf(string uid) {
        if(!remoteToySides.TryGetValue(uid, out var side)) remoteToySides[uid] = side = new RemoteToySide();
        return side;
    }

    private readonly ToySource mySource = new() { Who = "You" };
    private volatile ToyRun[] toyRuns = [];
    private ToyRun[] spareRuns = [];
    private readonly Dictionary<ToyRun[], int> readers = new();
    private volatile float remoteToyFelt;   // (your own toys, as strong as the strongest - your real toys take it: Toys.cs)

    /// <summary>On the UI thread, until the next update. The bone update borrows its runs instead.</summary>
    internal ToyRun[] Runs => toyRuns;
    internal float Felt => remoteToyFelt;
    internal float ShakeOf(string uid) => remoteToySides.TryGetValue(uid, out var their) ? their.Shake : 1f;
    internal bool PhoneOut => remotePhoneOut;
    internal bool Preview { get => remoteToyPreview; set => remoteToyPreview = value; }
    internal int Pattern { get => remotePattern; set => remotePattern = value; }
    internal float Speed { get => remoteSpeed; set => remoteSpeed = value; }
    internal bool Linked { get => remoteLinked; set => remoteLinked = value; }
    internal float Master { get => remoteMaster; set => remoteMaster = value; }
    internal float Level(int i) => remoteLevels[i];
    internal void SetLevel(int i, float level) => remoteLevels[i] = level;
    internal void AllOff() { remoteMaster = 0f; Array.Clear(remoteLevels); }
    internal bool Burst => remoteBurst;
    internal void HoldButton(bool held) { remoteBurst = held; remoteBurstFrame = ImGui.GetFrameCount(); }
    internal void Close() { remoteToyPreview = false; remoteBurst = false; }

    /// <summary>How strong a pattern is now (0 to 1) - <paramref name="t"/> seconds along it.</summary>
    private static float RemotePatternAt(int pattern, double t) {
        t = Math.Max(t, 0);
        switch(pattern) {
            case 1: return t % 1.0 < 0.5 ? 1f : 0.15f;                                             // pulse
            case 2: return 0.55f + 0.45f * MathF.Sin((float)(t * 2 * Math.PI / 3.0));             // wave
            case 3: { var p = t % 10.0; return p < 8.5 ? 0.2f + 0.8f * (float)(p / 8.5) : 1f; }   // escalate
            case 4: { var p = t % 6.0; return p < 0.3 || p is >= 0.6 and < 0.9 ? 0.9f : p is >= 1.2 and < 2.2 ? 1f : 0f; }   // tease
            case 5: { var p = t % 1.1; return p < 0.12 ? 1f : p is >= 0.24 and < 0.36 ? 0.8f : 0.1f; }                    // heartbeat
            default: return 1f;
        }
    }

    // ---------------------------------------------------------------- starting and stopping (yours)

    /// <summary>Who the remote would go on now: your target (a pair, your test copy) - nobody targeted: you.</summary>
    internal (nint Who, string Label) RemoteTargetNow() {
        if(Objects.LocalPlayer is not { } self) return (0, "nobody");
        var target = Targets.Target?.Address ?? 0;
        if(target == 0 || target == self.Address) return (self.Address, "my own toys");
        var who = companions.PairOfCopy(target) is var real and not 0 ? real : target;
        return (who, copyForTests.Is(who) ? "my test copy" : people.NameOf(who));
    }

    internal void RemoteStart() {
        if(Objects.LocalPlayer is not { } self) return;
        if(!config.DpsOn) { config.DpsOn = true; save(); }   // (used: on)
        if(noFollowHere() || Client.IsGPosing) { Say("[Slappy & Grabby] not in a duty, PvP or GPose."); return; }
        if(SelfLalafell) return;
        var (who, _) = RemoteTargetNow();
        if(who == 0 || DrawnLalafell(who)) return;
        var to = string.Empty;
        if(who != self.Address && !copyForTests.Is(who) && !scene.IsActor(who)) {
            if(people.IdentOf(who) is not { Length: > 0 } id) { Say("[Slappy & Grabby] only your pairs (and your test copy)."); return; }
            if(people.RemoteFor(who) is not { } remote) {
                if(people.PairUidHere(id, out var why) is not { } uid) { Say($"[Slappy & Grabby] can't with {people.NameOf(who)}: {why}"); return; }
                if(!remotes.ContainsKey(uid)) remotes[uid] = new RemotePlayer { Uid = uid };
                remote = remotes[uid];
            }
            var side = ToySideOf(remote.Uid);
            if(!side.GearSent || !Array.Exists(side.Gear, g => g != null)) { Say($"[Slappy & Grabby] {people.NameOf(who)} has no toys set up for a remote (or DPS off, or an older version)."); return; }
            to = id;
        } else if(!Array.Exists(MyRemoteGear(), g => g.On)) { Say("[Slappy & Grabby] none of your toys is on - tick one in the remote's My toys tab."); return; }
        Stop(null);
        remoteSession = new RemoteSession { Target = who, To = to, AskedAt = clock.Elapsed.TotalSeconds };
        remoteBurst = false;
        if(to.Length == 0) Say($"[Slappy & Grabby] remote on {(who == self.Address ? "your own toys" : "your test copy's toys")}. /slappy remote stop ends it.");
        else Say($"[Slappy & Grabby] asking {people.NameOf(who)} for their toys' remote...");
        // (the phone in your hand while it's on - a remote's screen on it)
        if(config.RemoteToyPhone && phone.TakeOut()) { remotePhoneOut = true; wornFace.KeepForPhone(); }
    }

    internal void Stop(string? why) {
        if(remoteSession is { } over) Log.Act("toy remote", $"on {names.Who(over.Target)}: off");
        if(remoteSession is { } s && why != null)
            Say(s.To.Length == 0 ? $"[Slappy & Grabby] remote {why}" : $"[Slappy & Grabby] remote on {people.NameOf(s.Target)}'s toys {why}");
        remoteSession = null;
        remoteBurst = false;
        if(remotePhoneOut && phone.Up()) phone.PutAway();
        remotePhoneOut = false;
    }

    /// <summary>Your remote's on, and taken (yours, your copy's - or they've said yes).</summary>
    private bool RemoteConnected(RemoteSession s) =>
        s.To.Length == 0 || (people.RemoteFor(s.Target) is { } theirs && ToySideOf(theirs.Uid).Accepts.Contains(Presence.MyIdent()));

    internal void StopAll(string mine) {
        if(remoteSession != null) Stop("stopped.");
        foreach(var (uid, side) in remoteToySides) if(side.To == mine && mine.Length > 0) consent.EndFor(uid);
    }

    internal void Forget() {
        Publish([]);
        remoteToyFelt = 0f;
    }

    internal void Logout() {
        Forget();
        remoteToySides.Clear();
        consent.Clear();
        remoteHold = null;
    }

    internal (bool Connected, string Name, RemoteToyGear?[] Gear)? Current() {
        if(remoteSession is not { } s) return null;
        var connected = RemoteConnected(s);
        var name = s.To.Length == 0 ? (copyForTests.Is(s.Target) ? "your test copy" : "your own toys") : people.NameOf(s.Target);
        var gear = s.To.Length == 0 ? MyRemoteGear() : people.RemoteFor(s.Target) is { } theirs ? ToySideOf(theirs.Uid).Gear : new RemoteToyGear?[RemoteToyCount];
        return (connected, name, gear);
    }

    internal bool On => remoteSession != null;
    internal bool Connected => remoteSession is { } s && RemoteConnected(s);
    internal ToyRun? TargetRun() {
        if(remoteSession is not { } s) return null;
        var drawn = DrawnAs(s.Target);
        return Array.Find(toyRuns, r => r.Receiver == drawn);
    }

    // ---------------------------------------------------------------- every frame (UI)

    // The UI can get ahead by more than one frame. Only reuse what the last reader has finished with.
    internal readonly struct Reading(ToyRemote owner, ToyRun[] runs) : IDisposable {
        internal ToyRun[] Runs => runs;
        public void Dispose() => owner.Release(runs);
    }

    internal Reading ReadRuns(bool buzzingOnly = false) {
        if(toyRuns.Length == 0 || buzzingOnly && !config.Enabled) return new(this, []);
        lock(readers) {
            var runs = toyRuns;
            if(runs.Length > 0) readers[runs] = readers.GetValueOrDefault(runs) + 1;
            return new(this, runs);
        }
    }

    private void Release(ToyRun[] runs) {
        if(runs.Length == 0) return;
        lock(readers) {
            if(--readers[runs] != 0) return;
            readers.Remove(runs);
            if(runs != toyRuns) spareRuns = runs;
        }
    }

    private ToyRun[] TakeSpare() {
        lock(readers) {
            var runs = spareRuns;
            spareRuns = [];
            return runs;
        }
    }

    private void Publish(ToyRun[] next) {
        if(next.Length == 0 && toyRuns.Length == 0) return;
        lock(readers) {
            var previous = toyRuns;
            toyRuns = next;
            if(previous.Length > 0 && !readers.ContainsKey(previous)) spareRuns = previous;
        }
    }

    internal void UpdateRemoteToys(bool open, Action<string> prompt) {
        var now = clock.Elapsed.TotalSeconds;
        if(remoteBurst && ImGui.GetFrameCount() - remoteBurstFrame > 2) remoteBurst = false;   // (the button not drawn: let go)
        if(remotePhoneOut && !phone.Up()) remotePhoneOut = false;   // (put away by you: not ours to put away again)
        foreach(var uid in remoteToySides.Keys) if(!remotes.ContainsKey(uid)) remoteToySides.Remove(uid);
        consent.Expire();
        var self = Objects.LocalPlayer;
        var off = self == null || !config.DpsOn || noFollowHere() || Client.IsGPosing || SelfLalafell;
        if(off) {
            if(remoteSession != null) Stop(self == null ? null : "stopped.");
            Forget();
            UpdateRemoteHands(null, now);
            return;
        }
        var me = self!.Address;
        var mine = Presence.MyIdent();
        // yours: gone, or ended by them - over
        if(remoteSession is { } s) {
            if(s.To.Length == 0) { if(!ObjectAlive(s.Target)) Stop("stopped - they're gone."); }
            else if(!ObjectAlive(s.Target) || people.RemoteFor(s.Target) is not { } theirs) {
                if(s.GoneSince < 0) s.GoneSince = now;
                else if(now - s.GoneSince > RemoteGraceSeconds) Stop("stopped - they're gone.");
            } else {
                s.GoneSince = -1;
                var side = ToySideOf(theirs.Uid);
                if(side.Accepts.Contains(mine)) {
                    s.WasOn = true; s.LostSince = -1;
                    if(!s.Said) { s.Said = true; Say($"[Slappy & Grabby] {people.NameOf(s.Target)} gave you their toys' remote. /slappy remote stop ends it."); }
                } else if(!s.WasOn) {
                    if(side.Denies.Contains(mine)) Stop("- they said no.");
                    else if(now - s.AskedAt > RemoteAskSeconds) Stop("- no answer.");
                } else if(side.Denies.Contains(mine)) Stop("stopped - they ended it.");
                else if(s.LostSince < 0) s.LostSince = now;
                else if(now - s.LostSince > RemoteGraceSeconds) Stop("stopped - they ended it.");
            }
        }
        var asking = consent.Request(mine, remoteToySides);
        if(asking.Length > 0) prompt(asking);

        // who's buzzing on your screen: your remote's one, pairs' remotes on you, pairs' on each other
        using var lent = Spare.Map(out Dictionary<nint, ToyRun> runs);
        ToyRun[] next = [];
        ToyRun RunOn(nint who, RemoteToyGear?[] gear) {
            who = DrawnAs(who);   // (a pair walking with you: their copy's the one drawn - the real one's hidden under it)
            if(!runs.TryGetValue(who, out var run)) {
                var shake = who == me || copyForTests.Is(who) ? (config.RemoteToyShake ? Math.Clamp(config.RemoteToyShakeStrength, 0f, 3f) : 0f)
                    : people.RemoteFor(who) is { } r && remoteToySides.TryGetValue(r.Uid, out var their) ? their.Shake : 1f;
                if(runs.Count == 0) next = TakeSpare();
                run = runs.Count < next.Length ? next[runs.Count] : new ToyRun();
                run.Receiver = who;
                run.Mine = who == me;
                run.Shake = shake;
                gear.CopyTo(run.Gear, 0);   // (theirs is refilled as their state comes)
                Array.Clear(run.Felt);
                Array.Clear(run.OwnBones);
                run.Active = false;
                runs.Add(who, run);
            }
            return run;
        }
        if(remoteSession is { } mineNow && RemoteConnected(mineNow) && !DrawnLalafell(mineNow.Target)) {
            var gear = mineNow.To.Length == 0 ? MyRemoteGear() : people.RemoteFor(mineNow.Target) is { } theirs ? ToySideOf(theirs.Uid).Gear : null;
            if(gear != null) {
                mySource.Pattern = remotePattern;
                mySource.Speed = remoteSpeed;
                mySource.Burst = remoteBurst;
                for(var i = 0; i < RemoteToyCount; i++) mySource.Levels[i] = remoteLinked ? remoteMaster : remoteLevels[i];
                RunOn(mineNow.Target, gear).From.Add(mySource);
            }
        }
        foreach(var (uid, side) in remoteToySides) {
            if(side.To.Length == 0 || !remotes.TryGetValue(uid, out var remote) || remote.Owner == 0 || !ObjectAlive(remote.Owner)) continue;
            side.Source.Who = people.NameOf(remote.Owner);
            if(side.To == mine) { if(consent.Accepted(uid)) RunOn(me, MyRemoteGear()).From.Add(side.Source); continue; }
            if(!byIdent.TryGetValue(side.To, out var onWhom) || onWhom == 0 || onWhom == me || DrawnLalafell(onWhom)) continue;
            if(people.RemoteFor(onWhom) is not { } receiver) continue;
            if(!remoteToySides.TryGetValue(receiver.Uid, out var theirSide)) continue;
            // (theirs on themselves - a test - or the one they're on has said yes to them)
            if(onWhom != (companions.PairOfCopy(remote.Owner) is var realOwner and not 0 ? realOwner : remote.Owner) && !(people.IdentOf(remote.Owner) is { Length: > 0 } fromIdent && theirSide.Accepts.Contains(fromIdent))) continue;
            RunOn(onWhom, theirSide.Gear).From.Add(side.Source);
        }
        if(remoteToyPreview && open) RunOn(me, MyRemoteGear());
        else remoteToyPreview = false;
        var t = now;
        foreach(var run in runs.Values) {
            run.Most = 0f;
            foreach(var src in run.From) run.Active |= src.Active;
            run.Active &= Array.Exists(run.Gear, g => g is { On: true });   // (nothing on them: nothing to take)
            for(var i = 0; i < RemoteToyCount; i++) {
                var gear = run.Gear[i];
                if(gear is not { On: true }) continue;
                var felt = 0f;
                foreach(var src in run.From) {
                    var level = src.Burst ? 1f : Math.Clamp(src.Levels[i], 0f, 1f) * RemotePatternAt(src.Pattern, t * Math.Clamp(src.Speed, 0.25f, 3f) + i * 0.21);
                    felt = MathF.Max(felt, level);
                }
                run.Felt[i] = felt;
                run.Most = MathF.Max(run.Most, felt);
                if(gear.Own) run.OwnBones[i] = OwnItemBones(run.Receiver, gear.Slot);
            }
            run.From.Clear();   // (the sources change with the next message: only the levels go to the bones)
        }
        if(next.Length != runs.Count) {
            next = new ToyRun[runs.Count];
            runs.Values.CopyTo(next, 0);
        }
        Publish(next);
        remoteToyFelt = runs.TryGetValue(me, out var myRun) && config.ToysRemoteTaken ? myRun.Most : 0f;
        UpdateRemoteHands(myRun, now);
        // (the remote's screen on the phone: off for now - to be done again)
    }

    /// <summary>The one drawn for this one: a pair walking with you is their copy.</summary>
    private nint DrawnAs(nint who) => companions.PairCopyOf(who) is var copy and not 0 ? copy : who;

    /// <summary>A real DPS in this one's pussy (0) or butthole (1) now - a pair's shaft, or your test toy in yours.</summary>
    internal bool SpotTaken(nint actor, int which) {
        foreach(var a in scene.Dps) if(a.Which == which && (a.On == actor || DrawnAs(a.On) == actor)) return true;
        return testToy.Shown == which && SelfActor() is { } me && me.Address == actor;
    }

    /// <summary>(The DPS window's Right now) each remote going: who on whom - and how to end it.</summary>
    internal List<(string Label, Action Stop)> RemoteToyRows() {
        var rows = new List<(string, Action)>();
        if(remoteSession is { } s)
            rows.Add((s.To.Length == 0 ? (copyForTests.Is(s.Target) ? "Remote  →  Test copy" : "Remote  →  You") : RemoteConnected(s) ? $"Remote  →  {people.NameOf(s.Target)}" : $"Remote  →  {people.NameOf(s.Target)} (asking)", () => Stop("stopped.")));
        var mine = Presence.MyIdent();
        foreach(var (uid, side) in remoteToySides)
            if(side.To == mine && consent.Accepted(uid) && remotes.TryGetValue(uid, out var r) && r.Owner != 0) {
                var id = uid;
                rows.Add(($"{people.NameOf(r.Owner)}'s remote  →  You", () => consent.EndFor(id)));
            }
        return rows;
    }

    // ---------------------------------------------------------------- your hand on it (your own game)

    private HandHold? remoteHold;
    private int remoteHoldSide = -1;
    private double remoteStrongSince = -1, remoteQuietSince = -1;

    /// <summary>A free hand to the toy buzzing hardest, once it's been strong a moment - let go once it's quiet a while
    /// (or over).</summary>
    private void UpdateRemoteHands(ToyRun? run, double now) {
        var hands = holds.ActingNow.Hands;
        var holding = remoteHold != null && remoteHoldSide is 0 or 1 && hands[remoteHoldSide] == remoteHold && !remoteHold.Releasing;
        if(!holding) { remoteHold = null; remoteHoldSide = -1; }
        var allowed = run != null && config.RemoteToyHands && config.Enabled && config.UseHands && !Client.IsGPosing;
        var most = allowed ? run!.Most : 0f;
        if(holding) {
            if(most < 0.2f) { if(remoteQuietSince < 0) remoteQuietSince = now; } else remoteQuietSince = -1;
            var phoneInIt = phone.Up() && SelfActor() is { } holder && phone.SideOf(holder.Address) == remoteHoldSide;   // (the phone come out into that hand)
            if(!allowed || phoneInIt || (remoteQuietSince >= 0 && now - remoteQuietSince > 1.5)) {
                remoteHold!.LetGo(HandRelease.GrabEnded);
                remoteHold = null; remoteHoldSide = -1; remoteQuietSince = -1; remoteStrongSince = -1;
            }
            return;
        }
        if(most < 0.55f) { remoteStrongSince = -1; return; }
        if(remoteStrongSince < 0) { remoteStrongSince = now; return; }
        if(now - remoteStrongSince < 0.6) return;
        remoteStrongSince = now + 2;   // (tried: not again straight away, if it didn't take)
        var strongest = 0;
        for(var i = 1; i < RemoteToyCount; i++) if(run!.Felt[i] > run.Felt[strongest]) strongest = i;
        if(SelfActor() is not { } me) return;
        var phoneHand = phone.Up() ? phone.SideOf(me.Address) : -1;   // (the phone's in that one: not that hand)
        bool Free(int s) => s != phoneHand && hands[s] is not { Releasing: false };
        var side = Free(1) ? 1 : Free(0) ? 0 : -1;
        if(side < 0) return;
        if(RemoteHandTarget(me.Address, run!.Gear[strongest], strongest, side, out var target, out var vertex) && grab.Start(target, side, vertex) &&
           hands[side] is { Releasing: false } h && h.Actor == me.Address) { remoteHold = h; remoteHoldSide = side; remoteQuietSince = -1; }
    }

    /// <summary>Where a hand goes for a toy: the vibrator's spot (the pussy's mound; a butt cheek for the butthole), a
    /// butt cheek for the plug, the shaft for the ring, a breast for the clamps.</summary>
    private bool RemoteHandTarget(nint me, RemoteToyGear? gear, int kind, int side, out Target target, out int vertex) {
        target = default;
        vertex = -1;
        int Zone(ZoneKind wanted) {
            for(var i = 0; i < ZoneDef.All.Length; i++) if(ZoneDef.All[i].Kind == wanted && SideOf(i) == side) return i;
            return -1;
        }
        switch(kind) {
            case RemoteVibe when gear is { Spot: 0 } && PussyVertex(me, out vertex):
                if(grab.SkinTarget(me, vertex, out target)) return true;   // (a skin spot: not one of the zones TargetFor gives)
                break;
            case RemoteRing when PenisZone >= 0:
                if(grab.TargetFor(me, PenisZone, out target)) return true;
                break;
            case RemoteClamps when GrabTitsZone(side) is var breast and >= 0:
                if(grab.FrontVertex(me, 0, out var cloud, out var front)) vertex = side == 1 && cloud != null ? MirroredVertex(cloud, front) : front;
                return grab.TargetFor(me, breast, out target);
        }
        vertex = -1;
        return Zone(ZoneKind.Butt) is var butt and >= 0 && grab.TargetFor(me, butt, out target);
    }

    /// <summary>The skin point over the pussy (rest pose): just above and in front of the opening, facing out.</summary>
    private bool PussyVertex(nint actor, out int vertex) {
        vertex = -1;
        RequestSkin(actor);
        if(Skin(actor) is not { } cloud || !cloud.Rest.TryGetValue("j_kosi", out var hip)) return false;
        var hole = holeSpots.For(actor, 0) is { Set: true } h ? h : DpsDefault(0);
        var spot = hip.At + Vector3.Transform(measuredSpots.At(actor, 0, hole, atRest: true), hip.Turn) + new Vector3(0f, 0.025f, 0.02f);
        var best = 0.08f * 0.08f;
        for(var i = 0; i < cloud.Vertices.Count; i++) {
            var v = cloud.Vertices[i];
            if(v.RestNormal.Z < 0.2f) continue;
            var d = Vector3.DistanceSquared(v.Rest, spot);
            if(d < best) { best = d; vertex = i; }
        }
        return vertex >= 0;
    }

    // ---------------------------------------------------------------- your own item: its model's bones

    // Only the UI keeps the reads. A late answer for a file let go of can't put it back.
    private readonly Dictionary<string, (long Used, Task<HashSet<string>?> Read)> ownItemBones = new();
    private long itemUse;

    private void KeepItemBones(string file, Task<HashSet<string>?> read) {
        if(ownItemBones.Count >= 64) {
            var oldest = string.Empty;
            var used = long.MaxValue;
            foreach(var (name, entry) in ownItemBones)
                if(entry.Used < used) (oldest, used) = (name, entry.Used);
            ownItemBones.Remove(oldest);
        }
        ownItemBones.Add(file, (++itemUse, read));
    }

    private static Task<HashSet<string>?> ReadItemBones(Ape.BodyReader reader, string file) =>
        Background.Run<HashSet<string>?>("worn piece's bones", _ => {
            try {
                if(OpenModel(reader, file) is { } model) return new HashSet<string>(model.AllBones.ToArray(), StringComparer.Ordinal);
            } catch(Exception ex) { Log.Debug($"[remote toy] reading {file}: {ex}"); }
            return null;
        });

    private HashSet<string>? BonesForFile(string file) {
        if(!ownItemBones.TryGetValue(file, out var entry)) {
            KeepItemBones(file, ReadItemBones(ModelReader, file));
            return null;
        }
        ownItemBones[file] = (++itemUse, entry.Read);
        return entry.Read.IsCompletedSuccessfully ? entry.Read.Result : null;
    }

    /// <summary>The bones a worn piece's model is weighted to (read in the background, once a file) - null: not yet / none.</summary>
    private unsafe HashSet<string>? OwnItemBones(nint actor, int slot) {
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return null;
        var characterBase = (CharacterBase*)draw;
        if(slot < 0 || slot >= characterBase->SlotCount) return null;
        var model = characterBase->Models[slot];
        if(model == null || model->ModelResourceHandle == null) return null;
        var name = ResourcePath(ref model->ModelResourceHandle->ResourceHandle.FileName);
        var bar = name.LastIndexOf('|');
        if(bar >= 0) name = name[(bar + 1)..];
        return name.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) ? BonesForFile(name) : null;
    }

    // ---------------------------------------------------------------- sync

    internal string TargetIdent => remoteSession is not { } s ? string.Empty :
        s.To.Length > 0 ? s.To : s.Target == (Objects.LocalPlayer?.Address ?? 0) ? Presence.MyIdent() : string.Empty;

    internal void Drivers(string mine, List<string> into) {
        foreach(var (uid, side) in remoteToySides) if(side.To == mine) into.Add(uid);
    }

    internal string RemoteToyOwner(string uid) => remotes.TryGetValue(uid, out var r) && r.Owner != 0 ? people.IdentOf(r.Owner) : string.Empty;

    internal void ReceiveRemoteToy(RemotePlayer remote, JsonElement d) {
        var side = ToySideOf(remote.Uid);
        Array.Clear(side.Gear);
        side.GearSent = false;
        side.Shake = d.TryGetProperty("rts", out var shake) && shake.ValueKind == JsonValueKind.Number && shake.TryGetSingle(out var shook) && float.IsFinite(shook) ? Math.Clamp(shook, 0f, 3f) : 1f;
        side.To = string.Empty;
        side.Accepts.Clear();
        side.Denies.Clear();
        static float? N(JsonElement a, int i) => a.GetArrayLength() > i && a[i].ValueKind == JsonValueKind.Number && a[i].TryGetSingle(out var f) && float.IsFinite(f) ? f : null;
        if(d.TryGetProperty("rtg", out var gear) && gear.ValueKind == JsonValueKind.Array) {
            side.GearSent = true;
            foreach(var one in gear.EnumerateArray()) {
                if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() is not (9 or 13) || N(one, 0) is not { } kind || kind is < 0 or > RemoteToyCount - 1) continue;
                if(N(one, 1) is not { } own || N(one, 2) is not { } slot || N(one, 3) is not { } spot || N(one, 4) is not { } size ||
                   N(one, 5) is not { } r || N(one, 6) is not { } g || N(one, 7) is not { } b || N(one, 8) is not { } depth) continue;
                side.Gear[(int)kind] = new RemoteToyGear { On = true, Own = own != 0, Slot = Math.Clamp((int)slot, 0, 9), Spot = Math.Clamp((int)spot, 0, 1), Size = Math.Clamp(size, 0.3f, 3f),
                    Color = Vector3.Clamp(new Vector3(r, g, b), Vector3.Zero, Vector3.One), Depth = Math.Clamp(depth, 0f, 1f),
                    Offset = Vector3.Clamp(new Vector3(N(one, 9) ?? 0f, N(one, 10) ?? 0f, N(one, 11) ?? 0f), new Vector3(-0.05f), new Vector3(0.12f)), Spin = Math.Clamp(N(one, 12) ?? 0f, -180f, 180f) };
            }
            if(d.TryGetProperty("rtp", out var moved) && moved.ValueKind == JsonValueKind.Array)
                foreach(var one in moved.EnumerateArray()) {
                    if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() != 5 || N(one, 0) is not { } kind || kind is < 0 or > RemoteToyCount - 1 || side.Gear[(int)kind] is not { On: true } worn ||
                       N(one, 1) is not { } x || N(one, 2) is not { } y || N(one, 3) is not { } z || N(one, 4) is not { } spin) continue;
                    worn.Offset = Vector3.Clamp(new Vector3(x, y, z), new Vector3(-0.05f), new Vector3(0.12f));
                    worn.Spin = Math.Clamp(spin, -180f, 180f);
                }
        }
        if(d.TryGetProperty("rtr", out var rt) && rt.ValueKind == JsonValueKind.Array && rt.GetArrayLength() == 8 && rt[0].ValueKind == JsonValueKind.String &&
           rt[0].GetString() is { Length: > 0 and <= 96 } to && N(rt, 1) is { } pattern && N(rt, 2) is { } speed) {
            side.To = to;
            side.Source.Pattern = Math.Clamp((int)pattern, 0, RemotePatternNames.Length - 1);
            side.Source.Speed = Math.Clamp(speed, 0.25f, 3f);
            for(var i = 0; i < RemoteToyCount; i++) side.Source.Levels[i] = Math.Clamp(N(rt, 3 + i) ?? 0f, 0f, 1f);
            side.Source.Burst = N(rt, 7) == 1f;
        }
        void Idents(string key, HashSet<string> into) {
            if(!d.TryGetProperty(key, out var list) || list.ValueKind != JsonValueKind.Array) return;
            foreach(var one in list.EnumerateArray())
                if(one.ValueKind == JsonValueKind.String && one.GetString() is { Length: > 0 and <= 96 } ident && into.Count < 8) into.Add(ident);
        }
        Idents("rtk", side.Accepts);
        Idents("rtn", side.Denies);
    }
}

internal static class ToyRemoteSync {
    internal static void Write(StringBuilder text, ToyRemote remote, Settings config, Consents consents) {
        if(!config.DpsOn || SelfLalafell) return;
        var gear = remote.MyRemoteGear();
        if(Array.Exists(gear, static g => g.On)) {
            text.Append(",\"rtg\":[");
            var first = true;
            for(var i = 0; i < RemoteToyCount; i++) {
                var g = gear[i];
                if(!g.On) continue;
                text.Append(first ? "[" : ",[").Append(i).Append(',').Append(g.Own ? 1 : 0).Append(',').Append(Math.Clamp(g.Slot, 0, 9)).Append(',').Append(Math.Clamp(g.Spot, 0, 1)).Append(',')
                    .Number(Math.Clamp(g.Size, 0.3f, 3f)).Append(',').Number(g.Color.X).Append(',').Number(g.Color.Y).Append(',').Number(g.Color.Z).Append(',').Number(Math.Clamp(g.Depth, 0f, 1f)).Append(']');
                first = false;
            }
            text.Append(']');
            // (moved or turned from where it sits: apart from the rest - older versions take only the nine above, and showed
            // none of your toys with more in there)
            first = true;
            for(var i = 0; i < RemoteToyCount; i++) {
                var g = gear[i];
                if(!g.On || (g.Offset == Vector3.Zero && g.Spin == 0f)) continue;
                text.Append(first ? ",\"rtp\":[[" : ",[").Append(i).Append(',').Number(g.Offset.X).Append(',').Number(g.Offset.Y).Append(',').Number(g.Offset.Z).Append(',').Number(g.Spin).Append(']');
                first = false;
            }
            if(!first) text.Append(']');
        }
        // (how hard your body trembles with a toy - sent always: the wand's and a pair's toys shake you on their screens as on yours)
        text.Append(",\"rts\":").Number(config.RemoteToyShake ? Math.Clamp(config.RemoteToyShakeStrength, 0f, 3f) : 0f);
        // (your remote: on whose - yours on yourself too, so pairs see your toys buzz)
        if(remote.TargetIdent is { Length: > 0 } to) {
            text.Append(",\"rtr\":[\"").Append(to).Append("\",").Append(Math.Clamp(remote.Pattern, 0, ToyRemote.RemotePatternNames.Length - 1)).Append(',').Number(Math.Clamp(remote.Speed, 0.25f, 3f));
            for(var i = 0; i < RemoteToyCount; i++) text.Append(',').Number(Math.Clamp(remote.Linked ? remote.Master : remote.Level(i), 0f, 1f));
            text.Append(',').Append(remote.Burst ? 1 : 0).Append(']');
        }
        // (whom you've said yes to, of those asking now - and no to)
        using var lent = Spare.List(out List<string> drivers);
        remote.Drivers(Presence.MyIdent(), drivers);
        var yes = new StateList(text, "rtk");
        foreach(var uid in drivers) if(consents.RemoteToyAccepted(uid) && remote.RemoteToyOwner(uid) is { Length: > 0 } ident) yes.Name(ident);
        yes.End();
        var no = new StateList(text, "rtn");
        foreach(var uid in drivers) if(consents.RemoteToyToldNo(uid) && remote.RemoteToyOwner(uid) is { Length: > 0 } ident) no.Name(ident);
        no.End();
    }
}

public sealed partial class Plugin {
    private bool TakeOutRemotePhone() {
        if(phoneUp || leashCarry) return false;
        propDoings.PhoneMakeRoom();
        phoneUp = true;
        phoneCam = 2;
        return true;
    }

    /// <summary>Your phone where your hand has it this frame. Null: it hasn't.</summary>
    private (Vector3 At, Quaternion Turn, float Size)? RemotePhoneAt() => phoneUp && phoneCam == 2 && !GameGui.GameUiHidden && SelfActor() is { } me && phonePlaced.TryGetValue(me.Address, out var phone) && Root(me.Address, out _, out _, out var scale)
        ? (phone.At, phone.Turn, Math.Clamp(PhoneSizeOf(me.Address), 0.4f, 3f) * scale.Y) : null;

    /// <summary>What's told of bodies to the toys on them (RemoteToyProps.cs).</summary>
    private unsafe ToysOnBodies MakeToysOnBodies() => new(
        new() {
            Opening = (nint who, int which, out Vector3 entry, out Vector3 way, out Vector3 mid, out Vector3 inside) =>
                holeSpots.World(who, which, holeSpots.For(who, which) is { Set: true } set ? set : DpsDefault(which), out entry, out way, out mid, out inside),
            Taken = toyRemote.SpotTaken, Filled = openHoles.Note, Plug = leashPoints.PlugPoint,
            PenisMode = penisModes.PenisModeOf, Shaft = (nint who, out List<Vector3> line, out float radius) => toyPosing.ShaftLineWorld(who, out line, out radius), UsualRadius = () => config.PenisRadius,
            ShaftRing = (nint who, out Vector3 centre, out Vector3 way) => ShaftRing(who, out centre, out way, MyTune, measured: false),
            NippleAt = (nint who, Vector3 rest, int side, out Vector3 point, out Vector3 outWay, float outBy) => leashPoints.NippleSpotNow(who, rest, side, out point, out outWay, outBy),
            Nipple = leashPoints.NipplePoint, Size = LeashBodyScale,
        },
        new() {
            Of = LeashActorOf, Want = WantLeashActor, Show = ShowStandIn, Loose = () => propModels.Loose,
            PhoneComing = () => phoneUp && SelfActor() is { } me && LeashActorOf(me.Address, PhoneSlot) == 0,
        },
        skinNow, jiggles, voices, soundPlayer, faces.Drive);
}
