using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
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
}

// The toy remote (/slappy remote): a DPS action between two synced players. The one receiving sets their toys up
// (My toys); the one with the remote - the phone in their hand, a remote's screen on it - buzzes them: a pattern, how
// strong each toy is, a button held for full. The one receiving reacts on every screen: their body trembles and their
// flesh quivers, their face, moans, a hand on the part when it's strong (their own game), their real toys (Toys.cs).
// Asked first, as a DPS is (the same tick: DpsOk). The patterns run on each screen from what's sent - pattern, speed,
// levels, the button - not the level itself every frame.
public sealed partial class Plugin {
    internal static readonly string[] RemoteToyNames = { "Vibrator", "Butt plug", "Penis ring", "Nipple clamps" };
    internal static readonly string[] RemotePatternNames = { "Steady", "Pulse", "Wave", "Escalate", "Tease", "Heartbeat" };
    internal static readonly string[] RemoteSlotNames = { "Head", "Body", "Hands", "Legs", "Feet", "Earrings", "Necklace", "Bracelets", "Right ring", "Left ring" };
    internal static readonly string[] RemoteSpotNames = { "Pussy", "Butthole" };
    internal static readonly string[][] RemotePositionNames = {
        new[] { "Left / right", "Up / down", "Deeper" }, new[] { "Left / right", "Up / down", "Deeper" },
        new[] { "Left / right", "Up / down", "Along the shaft" }, new[] { "Wider", "Up / down", "Out" },
    };
    private const double RemoteAskSeconds = 40, RemoteGraceSeconds = 6, RemoteEndHoldSeconds = 8;

    internal static RemoteToyGear[] RemoteToyDefaults() => new[] {
        new RemoteToyGear { On = true }, new RemoteToyGear(), new RemoteToyGear { Color = new Vector3(0.12f, 0.12f, 0.13f) }, new RemoteToyGear { Color = new Vector3(0.85f, 0.85f, 0.9f) },
    };

    /// <summary>Your toys, made sure of: one per kind.</summary>
    internal RemoteToyGear[] MyRemoteGear() {
        if(config.RemoteToys is not { Length: RemoteToyCount } g || Array.Exists(g, x => x == null)) {
            var fresh = RemoteToyDefaults();
            if(config.RemoteToys != null) for(var i = 0; i < Math.Min(config.RemoteToys.Length, RemoteToyCount); i++) if(config.RemoteToys[i] != null) fresh[i] = config.RemoteToys[i];
            config.RemoteToys = fresh;
        }
        return config.RemoteToys;
    }

    // ---------------------------------------------------------------- what's going on

    /// <summary>Your remote, on whose toys: yours (a test), your test copy's (yours) or a pair's - asked first.</summary>
    internal sealed class RemoteSession {
        public nint Target;
        public string To = string.Empty;   // (their ident - empty: yours / your test copy's, nobody to ask)
        public double AskedAt = -1;
        public bool WasOn, Said;
        public double GoneSince = -1, LostSince = -1;
    }
    private RemoteSession? remoteSession;
    internal int remotePattern;
    internal float remoteSpeed = 1f;
    internal readonly float[] remoteLevels = { 0.5f, 0.5f, 0.5f, 0.5f };
    internal bool remoteLinked = true;
    internal float remoteMaster = 0.5f;
    internal bool remoteBurst;           // (the buzz button held)
    private bool remotePhoneOut;         // (the phone taken out for the remote: put away with it)
    internal bool remoteToyPreview;      // (My toys: shown on you, nothing buzzing)
    private (int Kind, Vector3 Colour)? remoteColourDraft;   // (My toys: a colour being picked - put on when let go)
    private int remoteBurstFrame = -1;   // (the frame the buzz button last said it's held: not drawn since - let go)

    /// <summary>A pair's side of it, as they tell it.</summary>
    internal sealed class RemoteToySide {
        public readonly RemoteToyGear?[] Gear = new RemoteToyGear?[RemoteToyCount];   // their toys (null: not one of theirs)
        public bool GearSent;
        public float Shake = 1f;           // (how hard their body trembles with them - as they've set it)
        public string To = string.Empty;   // whose toys their remote is on
        public readonly ToySource Source = new();
        public readonly HashSet<string> Accepts = new(), Denies = new();
    }
    private readonly Dictionary<string, RemoteToySide> remoteToySides = new();
    private RemoteToySide ToySideOf(string uid) {
        if(!remoteToySides.TryGetValue(uid, out var side)) remoteToySides[uid] = side = new RemoteToySide();
        return side;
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
        public RemoteToyGear?[] Gear = new RemoteToyGear?[RemoteToyCount];
        public readonly List<ToySource> From = new();
        public readonly float[] Felt = new float[RemoteToyCount];   // (each toy now, 0 to 1)
        public float Most;
        public bool Active;
        public float Shake = 1f;             // (how hard their body trembles with it - theirs as they've set it)
        public readonly HashSet<string>?[] OwnBones = new HashSet<string>?[RemoteToyCount];   // (your own item's bones to shake - read from its model)
    }
    private volatile ToyRun[] toyRuns = Array.Empty<ToyRun>();
    /// <summary>...as the bone update shows them: none while it's all off.</summary>
    private ToyRun[] ToysBuzzing => config.Enabled ? toyRuns : [];
    internal volatile float remoteToyFelt;   // (your own toys, as strong as the strongest - your real toys take it: Toys.cs)

    private readonly HashSet<string> remoteToyOnce = new();
    private readonly Dictionary<string, DateTime> remoteToyDenied = new();
    private string remoteToyAsking = string.Empty;

    internal Window remoteToyWindow = null!;

    /// <summary>How strong a pattern is now (0 to 1) - <paramref name="t"/> seconds along it.</summary>
    internal static float RemotePatternAt(int pattern, double t) {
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

    /// <summary>/slappy remote [stop]: the remote's window - stop: your remote off.</summary>
    internal void RemoteToyCommand(string arg) {
        if(arg.Equals("stop", StringComparison.OrdinalIgnoreCase)) { RemoteStop("stopped."); return; }
        remoteToyWindow.IsOpen = true;
    }

    /// <summary>Who the remote would go on now: your target (a pair, your test copy) - nobody targeted: you.</summary>
    internal (nint Who, string Label) RemoteTargetNow() {
        if(Objects.LocalPlayer is not { } self) return (0, "nobody");
        var target = Targets.Target?.Address ?? 0;
        if(target == 0 || target == self.Address) return (self.Address, "my own toys");
        var who = PairOfCopy(target) is var real and not 0 ? real : target;
        return (who, who == testClone ? "my test copy" : NameOf(who));
    }

    internal void RemoteStart() {
        if(Objects.LocalPlayer is not { } self) return;
        if(!config.DpsOn) { config.DpsOn = true; Save(); }   // (used: on)
        if(NoFollowHere || Client.IsGPosing) { Say("[Slappy & Grabby] not in a duty, PvP or GPose."); return; }
        if(SelfLalafell) return;
        var (who, _) = RemoteTargetNow();
        if(who == 0 || DrawnLalafell(who)) return;
        var to = string.Empty;
        if(who != self.Address && !LocalOne(who)) {
            if(IdentOf(who) is not { Length: > 0 } id) { Say("[Slappy & Grabby] only your pairs (and your test copy)."); return; }
            if(RemoteFor(who) is not { } remote) {
                if(PairUidHere(id, out var why) is not { } uid) { Say($"[Slappy & Grabby] can't with {NameOf(who)}: {why}"); return; }
                if(!remotes.ContainsKey(uid)) remotes[uid] = new RemotePlayer { Uid = uid };
                remote = remotes[uid];
            }
            var side = ToySideOf(remote.Uid);
            if(!side.GearSent || !Array.Exists(side.Gear, g => g != null)) { Say($"[Slappy & Grabby] {NameOf(who)} has no toys set up for a remote (or DPS off, or an older version)."); return; }
            to = id;
        } else if(!Array.Exists(MyRemoteGear(), g => g.On)) { Say("[Slappy & Grabby] none of your toys is on - tick one in the remote's My toys tab."); return; }
        RemoteStop(null);
        remoteSession = new RemoteSession { Target = who, To = to, AskedAt = clock.Elapsed.TotalSeconds };
        remoteBurst = false;
        if(to.Length == 0) Say($"[Slappy & Grabby] remote on {(who == self.Address ? "your own toys" : "your test copy's toys")}. /slappy remote stop ends it.");
        else Say($"[Slappy & Grabby] asking {NameOf(who)} for their toys' remote...");
        // (the phone in your hand while it's on - a remote's screen on it)
        if(config.RemoteToyPhone && !phoneUp && !leashCarry) { PhoneMakeRoom(); phoneUp = true; phoneCam = 2; remotePhoneOut = true; KeepFaceForPhone(); }
    }

    internal void RemoteStop(string? why) {
        if(remoteSession is { } over) Log.Act("toy remote", $"on {Who(over.Target)}: off");
        if(remoteSession is { } s && why != null)
            Say(s.To.Length == 0 ? $"[Slappy & Grabby] remote {why}" : $"[Slappy & Grabby] remote on {NameOf(s.Target)}'s toys {why}");
        remoteSession = null;
        remoteBurst = false;
        if(remotePhoneOut && phoneUp) PutPhoneAway();
        remotePhoneOut = false;
    }

    /// <summary>Your remote's on, and taken (yours, your copy's - or they've said yes).</summary>
    private bool RemoteConnected(RemoteSession s) =>
        s.To.Length == 0 || (RemoteFor(s.Target) is { } theirs && ToySideOf(theirs.Uid).Accepts.Contains(MyIdent()));

    /// <summary>The ones you ended / said no to: kept no a while.</summary>
    internal void RemoteToyEndFor(string uid) {
        remoteToyDenied[uid] = DateTime.UtcNow.AddSeconds(RemoteEndHoldSeconds);
        remoteToyOnce.Remove(uid);
    }

    private bool RemoteToyAccepted(string uid) {
        if(outColdMe) return false;   // (passed out: none of it - RpPassOut.cs)
        if(remoteToyDenied.TryGetValue(uid, out var until) && until > DateTime.UtcNow) return false;
        if(remoteToyOnce.Contains(uid)) return true;
        foreach(var p in config.SyncPairs) if(p.Uid == uid) return p.DpsOk;
        return AutoPrefForUid(uid)?.DpsOk ?? config.DefDpsOk;
    }

    // ---------------------------------------------------------------- every frame (UI)

    private void UpdateRemoteToys() {
        var now = clock.Elapsed.TotalSeconds;
        if(remoteBurst && ImGui.GetFrameCount() - remoteBurstFrame > 2) remoteBurst = false;   // (the button not drawn: let go)
        if(remotePhoneOut && !phoneUp) remotePhoneOut = false;   // (put away by you: not ours to put away again)
        foreach(var uid in remoteToySides.Keys.ToList()) if(!remotes.ContainsKey(uid)) remoteToySides.Remove(uid);
        foreach(var (uid, till) in remoteToyDenied.ToList()) if(till <= DateTime.UtcNow) remoteToyDenied.Remove(uid);
        var self = Objects.LocalPlayer;
        var off = self == null || !config.DpsOn || NoFollowHere || Client.IsGPosing || SelfLalafell;
        if(off) {
            if(remoteSession != null) RemoteStop(self == null ? null : "stopped.");
            toyRuns = Array.Empty<ToyRun>();
            remoteToyFelt = 0f;
            remoteToyAsking = string.Empty;
            UpdateRemoteHands(null, now);
            return;
        }
        var me = self!.Address;
        var mine = MyIdent();
        // yours: gone, or ended by them - over
        if(remoteSession is { } s) {
            if(s.To.Length == 0) { if(!ObjectAlive(s.Target)) RemoteStop("stopped - they're gone."); }
            else if(!ObjectAlive(s.Target) || RemoteFor(s.Target) is not { } theirs) {
                if(s.GoneSince < 0) s.GoneSince = now;
                else if(now - s.GoneSince > RemoteGraceSeconds) RemoteStop("stopped - they're gone.");
            } else {
                s.GoneSince = -1;
                var side = ToySideOf(theirs.Uid);
                if(side.Accepts.Contains(mine)) {
                    s.WasOn = true; s.LostSince = -1;
                    if(!s.Said) { s.Said = true; Say($"[Slappy & Grabby] {NameOf(s.Target)} gave you their toys' remote. /slappy remote stop ends it."); }
                } else if(!s.WasOn) {
                    if(side.Denies.Contains(mine)) RemoteStop("- they said no.");
                    else if(now - s.AskedAt > RemoteAskSeconds) RemoteStop("- no answer.");
                } else if(side.Denies.Contains(mine)) RemoteStop("stopped - they ended it.");
                else if(s.LostSince < 0) s.LostSince = now;
                else if(now - s.LostSince > RemoteGraceSeconds) RemoteStop("stopped - they ended it.");
            }
        }
        // (whoever stopped asking: their "once" is used up)
        remoteToyOnce.RemoveWhere(uid => !remoteToySides.TryGetValue(uid, out var side) || side.To != mine);
        // pairs asking for yours: one question at a time (hands, the leash, undressing, a fight, a DPS - then this)
        var asking = string.Empty;
        foreach(var (uid, side) in remoteToySides)
            if(side.To == mine && remotes.TryGetValue(uid, out var r) && r.Owner != 0 && !RemoteToyAccepted(uid) && !remoteToyDenied.ContainsKey(uid)) { asking = uid; break; }
        remoteToyAsking = asking;
        if(asking.Length > 0) DrawRemoteToyPrompt();

        // who's buzzing on your screen: your remote's one, pairs' remotes on you, pairs' on each other
        var runs = new Dictionary<nint, ToyRun>();
        ToyRun RunOn(nint who, RemoteToyGear?[] gear) {
            who = DrawnAs(who);   // (a pair walking with you: their copy's the one drawn - the real one's hidden under it)
            if(!runs.TryGetValue(who, out var run)) {
                var shake = who == me || who == testClone ? (config.RemoteToyShake ? Math.Clamp(config.RemoteToyShakeStrength, 0f, 3f) : 0f)
                    : RemoteFor(who) is { } r && remoteToySides.TryGetValue(r.Uid, out var their) ? their.Shake : 1f;
                runs[who] = run = new ToyRun { Receiver = who, Gear = (RemoteToyGear?[])gear.Clone(), Mine = who == me, Shake = shake };   // (a copy: theirs is refilled as their state comes)
            }
            return run;
        }
        if(remoteSession is { } mineNow && RemoteConnected(mineNow) && !DrawnLalafell(mineNow.Target)) {
            var gear = mineNow.To.Length == 0 ? MyRemoteGear() : RemoteFor(mineNow.Target) is { } theirs ? ToySideOf(theirs.Uid).Gear : null;
            if(gear != null) {
                var src = new ToySource { Pattern = remotePattern, Speed = remoteSpeed, Burst = remoteBurst, Who = "You" };
                for(var i = 0; i < RemoteToyCount; i++) src.Levels[i] = remoteLinked ? remoteMaster : remoteLevels[i];
                RunOn(mineNow.Target, gear).From.Add(src);
            }
        }
        foreach(var (uid, side) in remoteToySides) {
            if(side.To.Length == 0 || !remotes.TryGetValue(uid, out var remote) || remote.Owner == 0 || !ObjectAlive(remote.Owner)) continue;
            side.Source.Who = NameOf(remote.Owner);
            if(side.To == mine) { if(RemoteToyAccepted(uid)) RunOn(me, MyRemoteGear()).From.Add(side.Source); continue; }
            if(!byIdent.TryGetValue(side.To, out var onWhom) || onWhom == 0 || onWhom == me || DrawnLalafell(onWhom)) continue;
            if(RemoteFor(onWhom) is not { } receiver) continue;
            if(!remoteToySides.TryGetValue(receiver.Uid, out var theirSide)) continue;
            // (theirs on themselves - a test - or the one they're on has said yes to them)
            if(onWhom != (PairOfCopy(remote.Owner) is var realOwner and not 0 ? realOwner : remote.Owner) && !(IdentOf(remote.Owner) is { Length: > 0 } fromIdent && theirSide.Accepts.Contains(fromIdent))) continue;
            RunOn(onWhom, theirSide.Gear).From.Add(side.Source);
        }
        if(remoteToyPreview && remoteToyWindow.IsOpen) RunOn(me, MyRemoteGear());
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
        }
        toyRuns = runs.Values.ToArray();
        remoteToyFelt = runs.TryGetValue(me, out var myRun) && config.ToysRemoteTaken ? myRun.Most : 0f;
        UpdateRemoteHands(myRun, now);
        // (the remote's screen on the phone: off for now - to be done again)
    }

    /// <summary>The one drawn for this one: a pair walking with you is their copy.</summary>
    private nint DrawnAs(nint who) => PairCopyOf(who) is var copy and not 0 ? copy : who;

    /// <summary>A real DPS in this one's pussy (0) or butthole (1) now - a pair's shaft, or your test toy in yours.</summary>
    private bool SpotTaken(nint actor, int which) {
        foreach(var a in scene.Dps) if(a.Which == which && (a.On == actor || DrawnAs(a.On) == actor)) return true;
        return testToy.Shown == which && SelfActor() is { } me && me.Address == actor;
    }

    /// <summary>What's told of bodies to the toys on them (RemoteToyProps.cs).</summary>
    private unsafe ToysOnBodies MakeToysOnBodies() => new(
        new() {
            Opening = (nint who, int which, out Vector3 entry, out Vector3 way, out Vector3 mid, out Vector3 inside) =>
                holeSpots.World(who, which, holeSpots.For(who, which) is { Set: true } set ? set : DpsDefault(which), out entry, out way, out mid, out inside),
            Taken = SpotTaken, Filled = openHoles.Note, Plug = PlugPoint,
            PenisMode = PenisModeOf, Shaft = ShaftLineWorld, UsualRadius = () => config.PenisRadius,
            ShaftRing = (nint who, out Vector3 centre, out Vector3 way) => ShaftRing(who, out centre, out way),
            NippleAt = (nint who, Vector3 rest, int side, out Vector3 point, out Vector3 outWay, float outBy) => NippleSpotNow(who, rest, side, out point, out outWay, outBy),
            Nipple = NipplePoint, Size = LeashBodyScale,
        },
        new() {
            Of = LeashActorOf, Want = WantLeashActor, Show = ShowStandIn, Loose = () => looseWorks && config.RpLoose,
            PhoneComing = () => phoneUp && SelfActor() is { } me && LeashActorOf(me.Address, PhoneSlot) == 0,
        },
        new() { Body = JiggleRunOf, Flesh = JiggleImpact, Flinch = ReactImpact, Face = FaceDrive, Moan = (who, speed) => voices.Impact(who, 0, speed) },   // (no partner: a remote)
        skinNow, (name, at, volume, source) => soundPlayer.Play(name, at, volume, source: source));

    private static readonly Action AlwaysIsDps = () => ImGui.TextDisabled("Always Accept: all their DPS, not only this.");

    private void DrawRemoteToyPrompt() {
        if(!remotes.TryGetValue(remoteToyAsking, out var remote) || remote.Owner == 0) return;
        if(outColdMe || config.AutoDenyDps && !config.DefDpsOk) { RemoteToyEndFor(remoteToyAsking); return; }
        var name = NameOf(remote.Owner);
        var none = !Array.Exists(MyRemoteGear(), g => g.On);
        var answer = ConsentPrompt("remotetoy", remote, name, none ? "wants the remote for your toys (you have none set up: /slappy remote, My toys)." : "wants the remote for your toys.", extra: AlwaysIsDps);
        if(answer == ConsentChoice.Always) {
            if(config.SyncPairs.FirstOrDefault(p => p.Uid == remoteToyAsking) is { } pair) pair.DpsOk = true;
            else if(AutoPrefMakeForUid(remoteToyAsking, name) is { } auto) { auto.DpsOk = true; auto.Own |= OwnDps; }
            else remoteToyOnce.Add(remoteToyAsking);
            Save();
        }
        if(answer == ConsentChoice.Once) remoteToyOnce.Add(remoteToyAsking);
        if(answer == ConsentChoice.Deny) remoteToyDenied[remoteToyAsking] = DateTime.UtcNow.AddSeconds(20);
        if(answer is ConsentChoice.Always or ConsentChoice.Once) Say($"[Slappy & Grabby] {name} has the remote for your toys. /slappy remote, My toys: Stop ends it.");
    }

    /// <summary>(The DPS window's Right now) each remote going: who on whom - and how to end it.</summary>
    internal List<(string Label, Action Stop)> RemoteToyRows() {
        var rows = new List<(string, Action)>();
        if(remoteSession is { } s)
            rows.Add((s.To.Length == 0 ? (s.Target == testClone ? "Remote  →  Test copy" : "Remote  →  You") : RemoteConnected(s) ? $"Remote  →  {NameOf(s.Target)}" : $"Remote  →  {NameOf(s.Target)} (asking)", () => RemoteStop("stopped.")));
        var mine = MyIdent();
        foreach(var (uid, side) in remoteToySides)
            if(side.To == mine && RemoteToyAccepted(uid) && remotes.TryGetValue(uid, out var r) && r.Owner != 0) {
                var id = uid;
                rows.Add(($"{NameOf(r.Owner)}'s remote  →  You", () => RemoteToyEndFor(id)));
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
        var holding = remoteHold != null && remoteHoldSide is 0 or 1 && hands[remoteHoldSide] == remoteHold && !remoteHold.Releasing;
        if(!holding) { remoteHold = null; remoteHoldSide = -1; }
        var allowed = run != null && config.RemoteToyHands && config.Enabled && config.UseHands && !Client.IsGPosing;
        var most = allowed ? run!.Most : 0f;
        if(holding) {
            if(most < 0.2f) { if(remoteQuietSince < 0) remoteQuietSince = now; } else remoteQuietSince = -1;
            var phoneInIt = phoneUp && SelfActor() is { } holder && PhoneSideOf(holder.Address) == remoteHoldSide;   // (the phone come out into that hand)
            if(!allowed || phoneInIt || (remoteQuietSince >= 0 && now - remoteQuietSince > 1.5)) {
                remoteHold!.Releasing = true;
                LetPartGo(remoteHold);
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
        var phoneHand = phoneUp ? PhoneSideOf(me.Address) : -1;   // (the phone's in that one: not that hand)
        bool Free(int s) => s != phoneHand && hands[s] is not { Releasing: false };
        var side = Free(1) ? 1 : Free(0) ? 0 : -1;
        if(side < 0) return;
        if(RemoteHandTarget(me.Address, run!.Gear[strongest], strongest, side, out var target, out var vertex) && TryStartHands(target, null, side, vertex) &&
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
                if(SkinTarget(me, vertex, out target)) return true;   // (a skin spot: not one of the zones TargetFor gives)
                break;
            case RemoteRing when PenisZone >= 0:
                if(TargetFor(me, PenisZone, out target)) return true;
                break;
            case RemoteClamps when GrabTitsZone(side) is var breast and >= 0:
                if(GrabTitsFrontVertex(me, 0, out var cloud, out var front)) vertex = side == 1 && cloud != null ? MirroredVertex(cloud, front) : front;
                return TargetFor(me, breast, out target);
        }
        vertex = -1;
        return Zone(ZoneKind.Butt) is var butt and >= 0 && TargetFor(me, butt, out target);
    }

    /// <summary>The skin point over the pussy (rest pose): just above and in front of the opening, facing out.</summary>
    private bool PussyVertex(nint actor, out int vertex) {
        vertex = -1;
        RequestSkin(actor);
        if(Skin(actor) is not { } cloud || !cloud.Rest.TryGetValue("j_kosi", out var hip)) return false;
        var hole = DpsHoleFor(actor, 0) is { Set: true } h ? h : DpsDefault(0);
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

    private readonly ConcurrentDictionary<string, HashSet<string>?> ownItemBones = new();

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
        if(!name.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)) return null;
        if(ownItemBones.TryGetValue(name, out var known)) return known;
        if(ownItemBones.Count > 64) ownItemBones.Clear();
        ownItemBones[name] = null;
        var file = name;
        Background.Run("worn piece's bones", _ => {
            try {
                if(ReadModelBytes(file) is { } bytes) ownItemBones[file] = new HashSet<string>(MdlReader.Read(bytes).AllBones, StringComparer.Ordinal);
            } catch(Exception ex) { Log.Debug($"[remote toy] reading {file}: {ex}"); }
        });
        return null;
    }

    // ---------------------------------------------------------------- sync

    private string RemoteToyState() {
        if(!config.DpsOn || SelfLalafell) return string.Empty;
        var text = new StringBuilder();
        var gear = MyRemoteGear();
        if(Array.Exists(gear, g => g.On)) {
            text.Append(",\"rtg\":[");
            var first = true;
            for(var i = 0; i < RemoteToyCount; i++) {
                var g = gear[i];
                if(!g.On) continue;
                text.Append(first ? "[" : ",[").Append(i).Append(',').Append(g.Own ? 1 : 0).Append(',').Append(Math.Clamp(g.Slot, 0, 9)).Append(',').Append(Math.Clamp(g.Spot, 0, 1)).Append(',')
                    .Append(F(Math.Clamp(g.Size, 0.3f, 3f))).Append(',').Append(F(g.Color.X)).Append(',').Append(F(g.Color.Y)).Append(',').Append(F(g.Color.Z)).Append(',').Append(F(Math.Clamp(g.Depth, 0f, 1f))).Append(']');
                first = false;
            }
            text.Append(']');
            // (moved or turned from where it sits: apart from the rest - older versions take only the nine above, and showed
            // none of your toys with more in there)
            first = true;
            for(var i = 0; i < RemoteToyCount; i++) {
                var g = gear[i];
                if(!g.On || (g.Offset == Vector3.Zero && g.Spin == 0f)) continue;
                text.Append(first ? ",\"rtp\":[[" : ",[").Append(i).Append(',').Append(F(g.Offset.X)).Append(',').Append(F(g.Offset.Y)).Append(',').Append(F(g.Offset.Z)).Append(',').Append(F(g.Spin)).Append(']');
                first = false;
            }
            if(!first) text.Append(']');
        }
        // (how hard your body trembles with a toy - sent always: the wand's and a pair's toys shake you on their screens as on yours)
        text.Append(",\"rts\":").Append(F(config.RemoteToyShake ? Math.Clamp(config.RemoteToyShakeStrength, 0f, 3f) : 0f));
        // (your remote: on whose - yours on yourself too, so pairs see your toys buzz)
        if(remoteSession is { } s) {
            var to = s.To.Length > 0 ? s.To : s.Target == (Objects.LocalPlayer?.Address ?? 0) ? MyIdent() : string.Empty;
            if(to.Length > 0) {
                text.Append(",\"rtr\":[\"").Append(to).Append("\",").Append(Math.Clamp(remotePattern, 0, RemotePatternNames.Length - 1)).Append(',').Append(F(Math.Clamp(remoteSpeed, 0.25f, 3f)));
                for(var i = 0; i < RemoteToyCount; i++) text.Append(',').Append(F(Math.Clamp(remoteLinked ? remoteMaster : remoteLevels[i], 0f, 1f)));
                text.Append(',').Append(remoteBurst ? 1 : 0).Append(']');
            }
        }
        // (whom you've said yes to, of those asking now - and no to)
        var mine = MyIdent();
        var yes = new StringBuilder();
        var no = new StringBuilder();
        foreach(var (uid, side) in remoteToySides) {
            if(side.To != mine || !remotes.TryGetValue(uid, out var r) || r.Owner == 0 || IdentOf(r.Owner) is not { Length: > 0 } ident) continue;
            if(RemoteToyAccepted(uid)) yes.Append(yes.Length == 0 ? "\"" : ",\"").Append(ident).Append('"');
            else if(remoteToyDenied.ContainsKey(uid)) no.Append(no.Length == 0 ? "\"" : ",\"").Append(ident).Append('"');
        }
        if(yes.Length > 0) text.Append(",\"rtk\":[").Append(yes).Append(']');
        if(no.Length > 0) text.Append(",\"rtn\":[").Append(no).Append(']');
        return text.ToString();
    }

    private void ReceiveRemoteToy(RemotePlayer remote, JsonElement d) {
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

    // ---------------------------------------------------------------- the phone's screen

    /// <summary>Your phone where your hand has it this frame. Null: it hasn't.</summary>
    private (Vector3 At, Quaternion Turn, float Size)? RemotePhoneAt() => SelfActor() is { } me && phonePlaced.TryGetValue(me.Address, out var phone) && Root(me.Address, out _, out _, out var scale)
        ? (phone.At, phone.Turn, Math.Clamp(PhoneSizeOf(me.Address), 0.4f, 3f) * scale.Y) : null;

    /// <summary>(Your screen) the remote on your phone's screen, in your hand - the toys' levels on it.</summary>
    private unsafe bool PhoneBehindBody(Vector3 camera, Vector3 phoneAt) {
        if(SelfActor() is not { } me || !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var pose = Pose(me.Address, out _);
        if(pose == null) return false;
        var body = HandBody(me.Address);
        var line = phoneAt - camera;
        var length = line.Length();
        if(length < 1e-4f) return false;
        var way = line / length;
        foreach(var (bone, wide) in new[] { ("j_sebo_b", 0.15f), ("j_sebo_c", 0.15f), ("j_kubi", 0.09f), ("j_kao", 0.11f) }) {
            if(!Read(pose, BoneIndex(body, pose, bone), out var model, out _)) continue;
            var at = rootAt + Vector3.Transform(model * rootScale, rootTurn);
            var along = Vector3.Dot(at - camera, way);
            if(along > 0 && along < length - 0.03f && Vector3.Distance(camera + way * along, at) < wide * rootScale.Y) return true;
        }
        return false;
    }

    private void DrawRemotePhone() {
        if(remoteSession is not { } s || !phoneUp || phoneCam != 2 || GameGui.GameUiHidden || RemotePhoneAt() is not { } phone || !CameraPosition(out var camera)) return;
        var normal = Vector3.Transform(Vector3.UnitY, phone.Turn);
        if(Vector3.Dot(normal, camera - phone.At) <= 0) return;   // (its back to you)
        if(PhoneBehindBody(camera, phone.At)) return;   // (you behind them: the screen faces them, not through them to you)
        Vector3 W(float x, float z) => phone.At + Vector3.Transform(new Vector3(x, 0.0062f, z) * phone.Size, phone.Turn);
        const float hx = 0.034f, hz = 0.070f;
        if(!GameGui.WorldToScreen(W(-hx, hz), out var p0) || !GameGui.WorldToScreen(W(hx, hz), out var p1) ||
           !GameGui.WorldToScreen(W(hx, -hz), out var p2) || !GameGui.WorldToScreen(W(-hx, -hz), out var p3)) return;
        var draw = ImGui.GetBackgroundDrawList();
        Vector2 P(float u, float v) => Vector2.Lerp(Vector2.Lerp(p0, p1, u), Vector2.Lerp(p3, p2, u), v);
        draw.AddQuadFilled(p0, p1, p2, p3, ImGui.ColorConvertFloat4ToU32(new Vector4(0.06f, 0.05f, 0.09f, 0.96f)));
        var connected = RemoteConnected(s);
        var pink = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.35f, 0.7f, 1f));
        var dim = ImGui.ColorConvertFloat4ToU32(new Vector4(0.35f, 0.2f, 0.3f, 1f));
        var drawn = DrawnAs(s.Target);
        var run = Array.Find(toyRuns, r => r.Receiver == drawn);
        // (a bar a toy, filling with how strong it is now)
        var shown = new List<int>();
        if(run != null) for(var i = 0; i < RemoteToyCount; i++) if(run.Gear[i] is { On: true }) shown.Add(i);
        for(var n = 0; n < shown.Count; n++) {
            var i = shown[n];
            float v0 = 0.30f + n * 0.14f, v1 = v0 + 0.08f;
            draw.AddQuadFilled(P(0.12f, v0), P(0.88f, v0), P(0.88f, v1), P(0.12f, v1), dim);
            var fill = 0.12f + 0.76f * Math.Clamp(run!.Felt[i], 0f, 1f);
            if(run.Felt[i] > 0.01f) draw.AddQuadFilled(P(0.12f, v0), P(fill, v0), P(fill, v1), P(0.12f, v1), pink);
        }
        // (the big button: lit while it's held)
        var lit = remoteBurst ? pink : dim;
        var c = P(0.5f, 0.86f);
        var r0 = Vector2.Distance(P(0.3f, 0.86f), P(0.7f, 0.86f)) * 0.5f;
        if(r0 > 2f) draw.AddCircleFilled(c, r0, lit, 24);
        var top = P(0.5f, 0.12f);
        if(Vector2.Distance(p0, p3) > 90f) {
            var label = connected ? RemotePatternNames[Math.Clamp(remotePattern, 0, RemotePatternNames.Length - 1)] : "asking...";
            draw.AddText(top - ImGui.CalcTextSize(label) / 2, ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.85f, 0.95f, 1f)), label);
        }
    }

    // ---------------------------------------------------------------- the window

    internal sealed class RemoteToyWindow : Window {
        private readonly Plugin plugin;

        public RemoteToyWindow(Plugin plugin) : base("Toy remote###GrabbySlappyRemoteToy", ImGuiWindowFlags.NoCollapse) {
            this.plugin = plugin;
            Size = new Vector2(400, 600);
            SizeCondition = ImGuiCond.FirstUseEver;
            SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(320, 200), MaximumSize = new Vector2(4000, 4000) };
        }

        public override void OnClose() { plugin.remoteToyPreview = false; plugin.remoteBurst = false; FlushChanges(); }

        // (a slider being dragged: saved once it's let go of - not on every frame of it)
        private bool savePending;
        public override void Draw() {
            savePending |= plugin.DrawRemoteToyWindow();
            if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) FlushChanges();
        }

        internal void FlushChanges() {
            if(!savePending) return;
            savePending = false;
            plugin.Save();
        }
    }

    internal bool DrawRemoteToyWindow() {
        var changed = false;
        if(!ImGui.BeginTabBar("##remotetoytabs")) return false;
        if(ImGui.BeginTabItem("Remote##remotetab")) { changed |= DrawRemoteTab(); ImGui.EndTabItem(); }
        if(ImGui.BeginTabItem("My toys##remotemine")) { changed |= DrawMyToysTab(); ImGui.EndTabItem(); }
        ImGui.EndTabBar();
        return changed;
    }

    private bool DrawRemoteTab() {
        var changed = false;
        var scale = UiScale;
        ImGui.Spacing();
        if(remoteSession is not { } s) {
            ImGui.TextWrapped("Buzz a pair's toys from your phone. Target them (a pair - or your test copy); nobody targeted: your own toys, to try it. They're asked first, as for a DPS.");
            ImGui.Spacing();
            var (who, label) = RemoteTargetNow();
            ImGui.BeginDisabled(who == 0);
            if(ImGui.Button($"Connect to {label}##remoteconnect", new Vector2(-1, ImGui.GetFrameHeight() * 1.4f))) RemoteStart();
            ImGui.EndDisabled();
        } else {
            var connected = RemoteConnected(s);
            var name = s.To.Length == 0 ? (s.Target == testClone ? "your test copy" : "your own toys") : NameOf(s.Target);
            if(connected) ImGui.TextColored(new Vector4(0.45f, 0.9f, 0.45f, 1f), $"On {name}");
            else ImGui.TextUnformatted($"Asking {name}...");
            var gear = s.To.Length == 0 ? MyRemoteGear() : RemoteFor(s.Target) is { } theirs ? ToySideOf(theirs.Uid).Gear : new RemoteToyGear?[RemoteToyCount];
            var have = Enumerable.Range(0, RemoteToyCount).Where(i => gear[i] is { On: true }).ToList();
            ImGui.TextDisabled(have.Count == 0 ? "No toys set up." : string.Join(", ", have.Select(i => RemoteToyLabel(i, gear[i]!))));
            ImGui.Spacing();
            ImGui.BeginDisabled(!connected);
            ImGui.SetNextItemWidth(160 * scale);
            ImGui.Combo("Pattern##remotepattern", ref remotePattern, RemotePatternNames, RemotePatternNames.Length);
            ImGui.SetNextItemWidth(160 * scale);
            var speed = remoteSpeed * 100f;
            if(ImGui.SliderFloat("Speed##remotespeed", ref speed, 25f, 300f, "%.0f%%")) remoteSpeed = Math.Clamp(speed / 100f, 0.25f, 3f);
            UiToggle("All toys together##remotelinked", ref remoteLinked);
            if(remoteLinked) {
                ImGui.SetNextItemWidth(-1);
                var all = remoteMaster * 100f;
                if(ImGui.SliderFloat("##remotemaster", ref all, 0f, 100f, "Strength %.0f%%")) remoteMaster = Math.Clamp(all / 100f, 0f, 1f);
            } else
                foreach(var i in have) {
                    ImGui.SetNextItemWidth(-1);
                    var level = remoteLevels[i] * 100f;
                    if(ImGui.SliderFloat($"##remotelevel{i}", ref level, 0f, 100f, $"{RemoteToyNames[i]} %.0f%%")) remoteLevels[i] = Math.Clamp(level / 100f, 0f, 1f);
                }
            ImGui.Spacing();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.75f, 0.2f, 0.5f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.85f, 0.28f, 0.6f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(1f, 0.35f, 0.7f, 1f));
            ImGui.Button("Hold to buzz##remoteburst", new Vector2(-1, ImGui.GetFrameHeight() * 2f));
            remoteBurst = connected && ImGui.IsItemActive();
            remoteBurstFrame = ImGui.GetFrameCount();
            ImGui.PopStyleColor(3);
            if(ImGui.IsItemHovered()) PluginTip.Text("Every toy at full while it's held.");
            if(ImGui.Button("All off##remotealloff")) { remoteMaster = 0f; Array.Clear(remoteLevels); }
            ImGui.EndDisabled();
            ImGui.SameLine();
            if(ImGui.Button("Disconnect##remotestop")) RemoteStop("stopped.");
        }
        ImGui.Spacing();
        ImGui.Separator();
        changed |= UiToggle("The phone in my hand while it's on##remotephone", ref config.RemoteToyPhone);
        if(ImGui.IsItemHovered()) PluginTip.Text("Your phone comes out with the remote on it (pairs see it in your hand) and goes away after.");
        return changed;
    }

    internal static string RemoteToyLabel(int kind, RemoteToyGear g) =>
        (kind == RemoteVibe ? $"{RemoteToyNames[kind]} ({RemoteSpotNames[Math.Clamp(g.Spot, 0, 1)].ToLowerInvariant()})" : RemoteToyNames[kind]) + (g.Own ? " - own item" : string.Empty);

    private bool DrawMyToysTab() {
        var changed = false;
        var scale = UiScale;
        ImGui.Spacing();
        ImGui.TextWrapped("Your toys a pair's remote buzzes - Slappy's own, or something you wear standing in for one. Pairs are asked first, as for a DPS.");
        ImGui.Spacing();
        var gear = MyRemoteGear();
        for(var i = 0; i < RemoteToyCount; i++) {
            var g = gear[i];
            changed |= UiToggle($"{RemoteToyNames[i]}##remoteon{i}", ref g.On);
            if(!g.On) continue;
            ImGui.Indent();
            var own = g.Own ? 1 : 0;
            if(ImGui.RadioButton($"Slappy's##remoteslappy{i}", own == 0)) { g.Own = false; changed = true; }
            ImGui.SameLine();
            if(ImGui.RadioButton($"My own item##remoteown{i}", own == 1)) { g.Own = true; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text("Something you wear (a mod) is this toy: the remote buzzes it and you react to it as to this one.\nIt shakes on its own bones if its model has any - otherwise it moves with your body.");
            if(g.Own) {
                ImGui.SetNextItemWidth(160 * scale);
                var slot = Math.Clamp(g.Slot, 0, RemoteSlotNames.Length - 1);
                if(ImGui.Combo($"Worn in##remoteslot{i}", ref slot, RemoteSlotNames, RemoteSlotNames.Length)) { g.Slot = slot; changed = true; }
            } else {
                ImGui.SetNextItemWidth(160 * scale);
                var size = Math.Clamp(g.Size, 0.3f, 3f) * 100f;
                if(ImGui.SliderFloat($"Size##remotesize{i}", ref size, 30f, 300f, "%.0f%%")) { g.Size = Math.Clamp(size / 100f, 0.3f, 3f); changed = true; }
                ImGui.SameLine();
                // (put on once you let go - each colour's a new stand-in made, for you and every pair)
                var colour = remoteColourDraft is { } d && d.Kind == i ? d.Colour : g.Color;
                if(ImGui.ColorEdit3($"##remotecolour{i}", ref colour, ImGuiColorEditFlags.NoInputs)) remoteColourDraft = (i, colour);
                if(ImGui.TreeNode($"Position##remotepos{i}")) {
                    var names = RemotePositionNames[i];
                    var o = g.Offset * 100f;
                    float zLow = i == RemoteRing ? -3f : -4f, zHigh = i == RemoteRing ? 10f : 4f;
                    ImGui.SetNextItemWidth(160 * scale);
                    if(ImGui.SliderFloat($"{names[0]}##remoteox{i}", ref o.X, -4f, 4f, "%.1f cm")) { g.Offset.X = o.X / 100f; changed = true; }
                    ImGui.SetNextItemWidth(160 * scale);
                    if(ImGui.SliderFloat($"{names[1]}##remoteoy{i}", ref o.Y, -4f, 4f, "%.1f cm")) { g.Offset.Y = o.Y / 100f; changed = true; }
                    ImGui.SetNextItemWidth(160 * scale);
                    if(ImGui.SliderFloat($"{names[2]}##remoteoz{i}", ref o.Z, zLow, zHigh, "%.1f cm")) { g.Offset.Z = o.Z / 100f; changed = true; }
                    var spin = g.Spin;
                    ImGui.SetNextItemWidth(160 * scale);
                    if(ImGui.SliderFloat($"Turn##remotespin{i}", ref spin, -180f, 180f, "%.0f deg")) { g.Spin = spin; changed = true; }
                    if(ImGui.Button($"Reset##remoteposreset{i}")) { g.Offset = Vector3.Zero; g.Spin = 0f; changed = true; }
                    ImGui.TreePop();
                }
            }
            if(i == RemoteVibe) {
                ImGui.SetNextItemWidth(160 * scale);
                var spot = Math.Clamp(g.Spot, 0, 1);
                if(ImGui.Combo($"In my##remotespot{i}", ref spot, RemoteSpotNames, RemoteSpotNames.Length)) { g.Spot = spot; changed = true; }
                if(!g.Own) {
                    ImGui.SetNextItemWidth(160 * scale);
                    var depth = Math.Clamp(g.Depth, 0f, 1f) * 100f;
                    if(ImGui.SliderFloat($"How deep##remotedepth{i}", ref depth, 0f, 100f, "%.0f%%")) { g.Depth = Math.Clamp(depth / 100f, 0f, 1f); changed = true; }
                }
            }
            ImGui.Unindent();
        }
        if(remoteColourDraft is { } draft && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
            remoteColourDraft = null;
            gear[draft.Kind].Color = draft.Colour;
            changed = true;
        }
        ImGui.Spacing();
        UiToggle("Show them on me##remotepreview", ref remoteToyPreview);
        if(ImGui.IsItemHovered()) PluginTip.Text("Your toys on you as pairs would see them - nothing buzzing. Your screen only.");
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextDisabled("When they buzz");
        changed |= UiToggle("A hand goes to it when it's strong##remotehands", ref config.RemoteToyHands);
        changed |= UiToggle("My body trembles##remoteshake", ref config.RemoteToyShake);
        if(config.RemoteToyShake) {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(120 * scale);
            var shake = Math.Clamp(config.RemoteToyShakeStrength, 0f, 3f) * 100f;
            if(ImGui.SliderFloat("##remoteshakestrength", ref shake, 0f, 300f, "%.0f%%")) { config.RemoteToyShakeStrength = Math.Clamp(shake / 100f, 0f, 3f); changed = true; }
        }
        ImGui.TextDisabled("Your face, moans and real toys (the Toys tab's Remote row) go by their own settings.");
        // (who has your remote now - and ending it)
        var mine = MyIdent();
        foreach(var (uid, side) in remoteToySides) {
            if(side.To != mine || !RemoteToyAccepted(uid) || !remotes.TryGetValue(uid, out var r) || r.Owner == 0) continue;
            ImGui.Spacing();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(new Vector4(1f, 0.5f, 0.8f, 1f), $"{NameOf(r.Owner)} has your remote");
            ImGui.SameLine();
            if(ImGui.Button($"Stop##remoteend{uid}")) RemoteToyEndFor(uid);
        }
        return changed;
    }
}
