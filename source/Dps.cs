using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

/// <summary>One of your character's three spots (DPS): where it is and which way in - against the bone it's on
/// (the pelvis, or the head for the mouth), so it moves with you.</summary>
public sealed class DpsHole {
    public bool Set;
    public Vector3 At;       // (against its bone: model units)
    public Vector3 Way;      // (the way in, against its bone)
    public float InOut;      // further in (+) / out (-) along the way, m
    public float Tilt, Turn; // the way in tipped up / down, turned left / right - degrees (no longer set: 0)
    public Vector3 StartBy;  // the start moved: left (+x) / up (+y) / forward (+z) in the body's own axes, m
    public float MidAlong = 0.5f;   // the point between the spot and the inside point: how far along from the one to the other...
    public Vector3 Mid;             // ...and moved off that line: left (+x) / up (+y) / forward (+z) in the body's own axes, m
    public Vector3 Inside;   // where inside the body the way in heads for, moved from where it is as it comes: left (+x) /
                             // up (+y) / forward (+z) in the body's own axes, m
}

// GPose's "Action" list (the DPS window there): besides a shaft in a spot - a hand's stroke, a hand fingering her pussy or
// the butthole (which, said outright - not worked out from the body), and the other things two actors do: one carried,
// a hand held, a leash, a balloon. Each between the giver and the receiver picked there.
internal static class GposeActions {
    // (Type: 0 a shaft in a spot (Hole: which); 1 a hand (Hole: 0 left, 1 right - Kind: 0 a stroke, 1 fingering her pussy, 2 the butthole);
    // 2 carried; 3 a hand held; 4 a leash; 5 a balloon; 6 a rimjob - the giver's mouth)
    // (IPC gives an action by its place here - IpcGpose.cs: a new one goes last)
    internal static readonly (string Label, int Type, int Hole, int Kind)[] PoseActions = {
        ("Pussy", 0, 0, 0), ("Anus", 0, 1, 0), ("Oral", 0, 2, 0), ("Rimjob", 6, 0, 0), ("Tits", 0, DpsTits, 0),
        ("R Stroke", 1, 1, 0), ("L Stroke", 1, 0, 0), ("R Finger Pussy", 1, 1, 1), ("L Finger Pussy", 1, 0, 1), ("R Finger Anus", 1, 1, 2), ("L Finger Anus", 1, 0, 2),
        ("Carry", 2, 0, 0), ("Hand hold", 3, 0, 0), ("Leash", 4, 0, 0), ("Balloon", 5, 0, 0),
    };
}

/// <summary>Display names, hand constants, and settings accessors for the six DPS interaction spots.</summary>
internal static class DpsSpots {
    internal static readonly string[] DpsNames = { "pussy", "butthole", "mouth", "left hand", "right hand", "breasts" };
    internal const int DpsLeftHand = DpsLink.LeftHand, DpsRightHand = DpsLink.RightHand;

    internal static DpsHole CopyHole(DpsHole h) => new() {
        Set = h.Set, At = h.At, Way = h.Way, InOut = h.InOut, Tilt = h.Tilt, Turn = h.Turn, StartBy = h.StartBy,
        MidAlong = h.MidAlong, Mid = h.Mid, Inside = h.Inside,
    };

    /// <summary>One of these settings' spots - as it comes until set up.</summary>
    internal static DpsHole HoleIn(Settings s, int which) {
        if(DpsLink.Hand(which)) return DpsHandSpot;
        if(which == DpsTits) return DpsTitsSpot;
        if(s.DpsHoles == null || s.DpsHoles.Length != 3) s.DpsHoles = new DpsHole[3];
        if(s.DpsHoles[which] is not { Set: true }) s.DpsHoles[which] = DpsDefault(which);
        return s.DpsHoles[which];
    }
}

/// <summary>A pair's side of it, as they tell it.</summary>
internal sealed class DpsSide {
    // each one theirs is in: with whom (their character's hash), which spot, and which way round (false: theirs into
    // that one's spot - true: that one's into theirs) - any number at once
    public readonly List<(string To, int Hole, bool Bottom)> Links = new();
    public readonly HashSet<(string To, int Hole, bool Bottom)> Anal = new();   // (of those: on the butthole instead)
    public readonly HashSet<string> Said = new();   // (what of it you've been told in chat - each by its SaidAs)
    internal static string SaidAs(int hole, bool bottom) => hole is >= 0 and < 8 ? saidNames[hole * 2 + (bottom ? 1 : 0)] : $"{hole}{(bottom ? 'b' : 't')}";
    private static readonly string[] saidNames = Enumerable.Range(0, 16).Select(i => $"{i / 2}{(i % 2 == 1 ? 'b' : 't')}").ToArray();
    public DpsHole?[] Holes = new DpsHole?[3];
    public readonly HashSet<string> Accepts = new();   // whom they've said yes to, right now
    public readonly HashSet<(string Who, int Hole, bool Bottom)> Waits = new();   // (of whom they've said yes to: what they're still being asked about)
    public readonly HashSet<string> Denies = new();    // whom they've just said no to (their ask over)
    public readonly HashSet<(string Who, int Hole, bool Bottom)> Taken = new();   // whose links they've turned away (as that one sent them): another's in that spot of theirs - or has their shaft
    public double AskedAt = -100;
}

// GPose: givers and receivers picked by hand (the DPS tab) - any number of givers on a receiver, a giver a
// receiver too; each giver's one shaft goes to one place
internal sealed class PosedDps(HoleSpots holeSpots, ActorSettings settings, SceneAligns sceneAligns, AnimationSync animationSync,
    List<(nint Giver, nint Receiver, int Hole)> scenePoses, ExternalTiming timing, Action save) {
    private readonly List<(nint Giver, nint Receiver, int Hole)> dpsPose = scenePoses;
    // (a posed hand: 1 - fingering her pussy whatever the body has; 2 - the butthole. None: a stroke - or, no shaft there, fingering)
    private readonly Dictionary<(nint Giver, nint Receiver, int Hole), int> dpsPoseKinds = ByAddress.Map<(nint Giver, nint Receiver, int Hole), int>(k => k.Giver, k => k.Receiver);
    internal IReadOnlyList<(nint Giver, nint Receiver, int Hole)> All => dpsPose;
    internal void Clear() => dpsPose.Clear();
    internal void ClearWithKinds() { Clear(); dpsPoseKinds.Clear(); }
    internal int KindOf((nint Giver, nint Receiver, int Hole) link) => dpsPoseKinds.GetValueOrDefault(link);
    internal void ForgetKind((nint Giver, nint Receiver, int Hole) link) => dpsPoseKinds.Remove(link);
    internal void MarkAnal((nint Giver, nint Receiver, int Hole) link) { if(Contains(link)) dpsPoseKinds[link] = 2; }

    /// <summary>A hand's: the doer's hand (left 0 / right 1) on the other one - kind 0 a stroke, 1 fingering her pussy, 2 the butthole.</summary>
    internal void DpsPoseAddHand(nint doer, nint other, int side, int kind) {
        if(doer == 0 || other == 0) return;
        var hole = side == 0 ? DpsLeftHand : DpsRightHand;
        // (as the list has a hand's: the one touched first, then whose hand it is)
        Add(other, doer, hole);
        dpsPoseKinds.Remove((other, doer, hole));
        if(kind is 1 or 2) dpsPoseKinds[(other, doer, hole)] = kind;
    }

    /// <summary>A rimjob: the doer's mouth on the other one's butthole.</summary>
    internal void DpsPoseAddRim(nint doer, nint other) {
        if(doer == 0 || other == 0 || doer == other) return;
        // (as the list has a mouth's: the one licked first, then whose mouth it is)
        Add(other, doer, 2);
        MarkAnal((other, doer, 2));
    }

    /// <summary>(The rows) a posed mouth that's on the butthole.</summary>
    internal bool DpsPoseRim(nint from, nint on, int which) => which == 2 && KindOf((from, on, which)) == 2;

    internal bool AutoAlign => settings.Yours().AutoAlign;
    internal void SetAutoAlign(bool on) { settings.Yours().AutoAlign = on; save(); }

    internal void AddFromPanel(nint giver, nint receiver, int spot) {
        var config = settings.Yours();
        if(!config.DpsOn) { config.DpsOn = true; save(); }   // (used: on)
        Add(giver, receiver, spot);
    }

    internal void AddFromPreset(nint giver, nint receiver, int spot, int kind) {
        Add(giver, receiver, spot);
        if(kind is 1 or 2 && Contains((giver, receiver, spot))) dpsPoseKinds[(giver, receiver, spot)] = kind;
    }

    internal void RemoveAt(int index) => dpsPose.RemoveAt(index);
    internal bool Contains((nint Giver, nint Receiver, int Hole) link) => dpsPose.Contains(link);
    internal bool Remove((nint Giver, nint Receiver, int Hole) link) => dpsPose.Remove(link);
    internal bool End(nint from, nint on, int which) =>
        dpsPose.RemoveAll(p => p.Giver == from && p.Receiver == on && p.Hole == which) > 0;

    // GPose carries the whole scene across, without lining anyone up again.
    internal void Enter(List<(nint, nint, int)> there) {
        dpsPose.Clear();
        foreach(var one in there) if(dpsPose.Count < 16) dpsPose.Add(one);
    }

    internal void Leave(List<(nint, nint, int)> back) {
        dpsPose.Clear();
        dpsPose.AddRange(back);
    }

    /// <summary>(GPose) That giver's shaft into that receiver's spot - instead of wherever it went before.</summary>
    internal void Add(nint giver, nint receiver, int hole) {
        if(giver == 0 || receiver == 0 || hole is < 0 or > 5 || (giver == receiver && !DpsLink.Hand(hole))) return;
        // (put there again: not the other plugin's any more - its IPC add marks it again after this, Ipc.cs)
        timing.UnmarkIpcPose(giver, receiver);
        // (a giver's one shaft goes one place - but both of someone's hands may be on it at once)
        // (...and it may be between several pairs of breasts at once)
        dpsPose.RemoveAll(p => p.Giver == giver && !(DpsLink.Hand(hole) && DpsLink.Hand(p.Hole) && p.Receiver == receiver && p.Hole != hole) &&
                               !(hole == DpsTits && p.Hole == DpsTits && p.Receiver != receiver));
        if(dpsPose.Count < 16) dpsPose.Add((giver, receiver, hole));
        timing.DpsPoseByIpcPrune();
        if(timing.TimingIsTheirs || animationSync.AnimHeld(giver) || animationSync.AnimHeld(receiver)) { animationSync.ReleaseTimedByIpc(); return; }   // (the other plugin lines them up, whoever put them there)
        sceneAligns.Ask(settings.Yours(), giver, receiver, hole);   // (auto align on: the one that can be moved, put there - SceneAlign.cs)
    }

    internal HashSet<(nint, nint, int)>? Collect(List<(nint, nint, int, DpsHole)> active, HashSet<(nint, nint, int)> analNow) {
        // GPose: who's posed into whom there (picked in the DPS tab) - on your screen only, as all of GPose is
        // (...and out of it, between you and actors of your own - the actors' panel's Scene)
        HashSet<(nint, nint, int)>? fingerNow = null;
        if(!settings.SceneMode) { if(dpsPose.Count > 0) dpsPose.Clear(); }
        else if(settings.Yours().DpsOn)
            for(var i = dpsPose.Count - 1; i >= 0; i--) {
                var (giver, receiver, spot) = dpsPose[i];
                if(!ObjectAlive(giver) || !ObjectAlive(receiver)) { dpsPose.RemoveAt(i); continue; }
                if(DrawnLalafell(giver) || DrawnLalafell(receiver)) continue;
                active.Add((giver, receiver, spot, holeSpots.For(receiver, spot)));
                // (a posed hand said to finger: the butthole - or her pussy, whatever the body has)
                if(dpsPoseKinds.Count > 0 && dpsPoseKinds.TryGetValue((giver, receiver, spot), out var kind)) {
                    if(kind == 2) analNow.Add((giver, receiver, spot));
                    else if(kind == 1) (fingerNow ??= new()).Add((giver, receiver, spot));
                }
            }
        if(dpsPoseKinds.Count > 0) foreach(var key in dpsPoseKinds.Keys.ToList()) if(!dpsPose.Contains(key)) dpsPoseKinds.Remove(key);
        timing.DpsPoseByIpcPrune();   // (whatever's left GPose's list - gone, taken off, cleared: no longer the other plugin's)
        return fingerNow;
    }
}

// DPS - the dynamic penetration system: the shaft's bones bent, each frame, so it goes in at a spot on someone and on
// along the way in there - instead of straight through them.
//   - The spots are YOURS: set by clicking on your own character (the cog's DPS tab) - pussy, butthole, mouth. They're
//     sent to your pairs, so theirs can be found on your screen and yours on theirs.
//   - /slappy pussy | butthole (ass) | mouth, a pair targeted: it starts (they're asked first, unless they ticked DPS
//     for you); the same again, or walking away, stops it.
//   - Each game works the bend out itself from what it sees; only the spots and who's with whom are sent.
// Never with a Lalafell on either side; never NPCs or players who aren't pairs (your own test copy: yes).
internal sealed class DpsSession(Scene scene, Companions companions, TestCopy copyForTests, ActorSettings settings, HoleSpots holeSpots,
    Dictionary<string, RemotePlayer> remotes, Dictionary<string, nint> byIdent, DpsSession.People people, DpsSession.BodyOf body,
    DpsSession.Answers answers, Action open) {
    internal delegate string? PairUid(string ident, out string why);
    internal sealed record People(Func<nint, RemotePlayer?> RemoteFor, Func<nint, string> IdentOf, Func<nint, string> NameOf, PairUid PairUidHere);
    internal sealed record BodyOf(Func<nint, bool> OralLickOf, Func<nint, bool?> Fingered, Func<nint, bool> FingeredInWords, PenisModes Modes);
    internal sealed record Answers(Func<string, bool> Accepted, Func<RemotePlayer, int, bool, bool> AcceptedFor,
        Func<string, string, bool> CanAsk, Action<string, bool> End);

    /// <summary>A pair's spot - a hand's always there.</summary>
    private static DpsHole? TheirHole(RemotePlayer remote, int which) => DpsLink.Hand(which) ? DpsHandSpot : which == DpsTits ? DpsTitsSpot : which is >= 0 and <= 2 ? remote.Dps.Holes[which] : null;
    private bool LocalOne(nint who) => who != 0 && (copyForTests.Is(who) || scene.IsActor(who));
    private DpsHole MyHole(int which) => HoleIn(settings.Yours(), which);

    // yours, going - any number at once: top with one, bottom with another (your one shaft in one place at a time)
    private sealed class MyDps {
        public bool Anal;        // (the mouth or a hand on the butthole instead - a rimjob, fingering it)
        public bool Live;        // (another plugin's animation started it, and ends it - IpcLive.cs)
        public nint Target;
        public string To = string.Empty;
        public int Hole;
        public bool Bottom;      // (false: yours into their spot - "top"; true: theirs into yours - "bottom")
        public bool WasOn;       // (they'd said yes: their yes gone again is them ending it)
        public double FarSince = -1;
        public double GoneSince = -1;   // (they dropped out of sync / sight: kept a few seconds - a redraw or a sync blip comes back)
        public double LostSince = -1;   // (their yes went missing without a no: the same - a blip, not them ending it)
        public double AskedAt = -1;   // (when it was asked: never said yes to in a while - over)
        public int Held = -1;         // (the spot of yours it's been in: it keeps it - another can't come in)
    }
    private readonly List<MyDps> myDps = new();
    /// <summary>Someone in one of yours is out of sight, or their yes gone, a moment: kept (DpsLinks.GraceSeconds).</summary>
    internal bool LostOne => myDps.Exists(m => m.GoneSince >= 0 || m.LostSince >= 0);
    private bool lineUpAnal;   // (the one being lined up: on the butthole)
    // (each of your spots takes one at a time, and your shaft goes one place: who's in which / has it, as last worked
    // out - 0: a pair out of sight a moment)
    private Dictionary<int, nint> dpsHeld = new();
    // (its keys for your shaft - or, with none, whatever of yours goes into theirs: one per spot of theirs it's in)
    private const int DpsShaft = -1;
    private static int ShaftKey(int hole) => DpsShaft - hole;

    internal int Count => myDps.Count;
    internal bool With(nint who) => myDps.Exists(m => m.Target == who);
    internal bool Has(nint who, int hole, bool bottom) => myDps.Any(m => m.Target == who && m.Hole == hole && m.Bottom == bottom);
    internal int FirstSent => myDps.FindIndex(static m => m.To.Length > 0);
    internal (string To, int Hole, bool Bottom, bool Anal) RequestAt(int index) {
        var m = myDps[index];
        return (m.To, m.Hole, m.Bottom, m.Anal);
    }

    /// <summary>(The part picker) what's in front on the one whose part it'd be - yours (top), your target's (bot), yours
    /// with nobody targeted for a hand: "Pussy" when there's no shaft, else "Penis".</summary>
    internal string DpsFrontWord(int which, bool bottom) {
        var me = Objects.LocalPlayer?.Address ?? 0;
        var target = Targets.Target?.Address ?? 0;
        var owner = !bottom || target == 0 || target == me ? me : companions.PairOfCopy(target) is var real and not 0 ? real : target;
        if(owner == 0) return "Penis";
        if(which == 2) return body.OralLickOf(owner) ? "Pussy" : "Penis";
        return body.Fingered(owner) == true ? "Pussy" : "Penis";
    }

    /// <summary>(The part picker) the one going there now: on the butthole (true), in front (false) - none (null).</summary>
    internal bool? DpsAnalGoing(int which, bool bottom) {
        var me = Objects.LocalPlayer?.Address ?? 0;
        var target = Targets.Target?.Address ?? 0;
        var who = DpsLink.Hand(which) && (target == 0 || target == me) ? me : companions.PairOfCopy(target) is var real and not 0 ? real : target;
        return myDps.FirstOrDefault(m => m.Target == who && m.Hole == which && (who == me || m.Bottom == bottom)) is { } m ? m.Anal : null;
    }

    internal bool ChangeSide(int which, bool bottom, bool anal) {
        if((which == 2 || DpsLink.Hand(which)) && Objects.LocalPlayer is { } self) {
            var target = Targets.Target?.Address ?? 0;
            var who = DpsLink.Hand(which) && (target == 0 || target == self.Address) ? self.Address : companions.PairOfCopy(target) is var real and not 0 ? real : target;
            if(myDps.FirstOrDefault(m => m.Target == who && m.Hole == which && (who == self.Address || m.Bottom == bottom)) is { } going && going.Anal != anal) { going.Anal = anal; return true; }
        }
        return false;
    }

    /// <summary>With your target (a pair - or your test copy): yours into their spot (top), or theirs into yours
    /// (bottom). The same again: stop.</summary>
    internal (nint Who, string Ident)? Prepare(nint self, int which, bool bottom, bool anal) {
        // (a hand: on yourself too - nobody targeted, or yourself)
        if(DpsLink.Hand(which) && (Targets.Target == null || Targets.Target.Address == self)) {
            if(myDps.FirstOrDefault(m => m.Target == self && m.Hole == which) is { } own) { DpsStop(own, "stopped."); return null; }
            // (no shaft, but a pussy: fingered - HandDps.cs)
            if(!anal && !DpsChain(self, out _) && body.Fingered(self) != true) { Say("[Slappy & Grabby] your body has no shaft bones (it needs a body mod with them)."); return null; }
            if(DpsSpotTaken(self, which, self, false, out var inHand)) { Say($"[Slappy & Grabby] your {DpsNames[which]} is already occupied by {Occupant(inHand)}."); return null; }
            if(DpsShaftTaken(self, which, out var handShaftBy)) { Say($"[Slappy & Grabby] yours is already taken by {Occupant(handShaftBy, true)}."); return null; }
            lineUpAnal = anal;
            Begin(self, string.Empty, which, false);
            return null;
        }
        if(Targets.Target is not { } target || target.Address == self) { Say("[Slappy & Grabby] target who first."); return null; }
        var who = companions.PairOfCopy(target.Address) is var real and not 0 ? real : target.Address;
        // (the same again with them: that one stops - the rest go on)
        if(myDps.FirstOrDefault(m => m.Target == who && m.Hole == which && m.Bottom == bottom) is { } again) { DpsStop(again, "stopped."); return null; }
        if(DrawnLalafell(who)) return null;
        if(WhyNot(self, who, which, bottom, out var ident, anal) is { } whyNot) { Say($"[Slappy & Grabby] {whyNot}"); return null; }
        // (you're lined up with them first - SimpleHeels moves you: the shaft's bone on the spot's - then it starts)
        lineUpAnal = anal;
        return (who, ident);
    }

    /// <summary>Lining up with them for one (LineUp.cs): what would bend the shaft or the spot meanwhile is over.</summary>
    internal void MakeWay(nint who, int which, bool bottom) {
        foreach(var old in myDps.ToArray())
            if((!bottom && !old.Bottom) || (bottom && old.Bottom && old.Hole == which) || old.Target == who) DpsStop(old, string.Empty);
    }

    /// <summary>Why one with them can't start now, in words for the chat - or null, and <paramref name="ident"/> whose game
    /// is asked (empty: nobody's - a copy or an actor of yours, a pet drawn as a person).</summary>
    internal string? WhyNot(nint self, nint who, int which, bool bottom, out string ident, bool anal = false) {
        ident = string.Empty;
        // (a spot takes one at a time: someone else's in it - not asked)
        if(DpsSpotTaken(bottom ? self : who, which, bottom ? who : self, bottom, out var inIt))
            return bottom ? $"your {DpsNames[which]} is already occupied by {Occupant(inIt)}." : $"{people.NameOf(who)}'s {DpsNames[which]} is already occupied.";
        // (your one shaft: one place at a time - someone else has it: not asked)
        if(!bottom && DpsShaftTaken(who, which, out var shaftBy)) return $"yours is already taken by {Occupant(shaftBy, true)}.";
        // (a hand on a woman with no shaft: fingering her - HandDps.cs; the mouth: no shaft there is a pussy to lick - Oral.cs)
        if(which != 2 && !bottom && !DpsChain(self, out _) && !(DpsLink.Hand(which) && (anal || body.Fingered(self) == true))) return "your body has no shaft bones to bend (it needs a body mod with them) - /slappy bot is theirs into yours.";
        if(which != 2 && bottom && !DpsChain(who, out _) && !(DpsLink.Hand(which) && (anal || body.Fingered(who) == true))) return $"{people.NameOf(who)}'s body has no shaft bones to bend - /slappy top is yours into theirs.";
        if(LocalOne(who) || IsHumanizedPet(who)) return null;   // (a pet drawn as a person: nobody to ask - on your screen only)
        if(people.IdentOf(who) is not { Length: > 0 } id) return "only your pairs (and your test copy).";
        ident = id;
        if(people.RemoteFor(who) is not { } remote) {
            if(people.PairUidHere(ident, out var why) is not { } uid) return $"can't with {people.NameOf(who)}: {why}";
            if(!remotes.ContainsKey(uid)) remotes[uid] = new RemotePlayer { Uid = uid };
            remote = remotes[uid];
        }
        return !bottom && TheirHole(remote, which) is not { Set: true } ? $"{people.NameOf(who)} has DPS off - or isn't on this version." : null;
    }

    /// <summary>One of yours (a top) that takes your shaft - not a mouth licking your pussy or anus, nor a hand fingering them.</summary>
    private bool TopUsesShaft(int hole, bool anal) {
        var me = Objects.LocalPlayer?.Address ?? 0;
        if(hole == 2) return !(anal || body.OralLickOf(me));
        if(DpsLink.Hand(hole)) return !(anal || body.FingeredInWords(me));
        return true;
    }

    /// <summary>A pair's "bottom" with you (you the top: yours into theirs) that takes your shaft - not your mouth on their
    /// anus, nor your hand fingering it.</summary>
    private bool PairTopUsesShaft(RemotePlayer remote, int hole) => TopUsesShaft(hole, remote.Dps.Anal.Contains((Presence.MyIdent(), hole, true)));

    /// <summary>The DPS itself, once you're lined up (or as you are).</summary>
    internal void Begin(nint who, string ident, int which, bool bottom, bool live = false) {
        var what = bottom ? $"{people.NameOf(who)}'s into your {DpsNames[which]}" : $"yours into {people.NameOf(who)}'s {DpsNames[which]}";
        var me = Objects.LocalPlayer?.Address ?? 0;
        var behind = lineUpAnal && (which == 2 || DpsLink.Hand(which));
        // (the mouth on one with no shaft: on their pussy)
        if(which == 2 && body.OralLickOf(bottom ? who : me)) what = bottom ? $"your mouth on {people.NameOf(who)}'s pussy" : $"{people.NameOf(who)}'s mouth on your pussy";
        // (a hand on a pussy: fingering)
        var fingers = DpsLink.Hand(which) && body.FingeredInWords(bottom ? who : me);
        if(fingers) what = bottom ? $"you finger {people.NameOf(who)} with your {DpsNames[which]}" : $"{people.NameOf(who)} fingers you with their {DpsNames[which]}";
        if(which == DpsTits) what = bottom ? $"{people.NameOf(who)}'s between your breasts" : $"yours between {people.NameOf(who)}'s breasts";
        if(lineUpAnal && which == 2) what = bottom ? $"your mouth on {people.NameOf(who)}'s anus" : $"{people.NameOf(who)}'s mouth on your anus";
        if(lineUpAnal && DpsLink.Hand(which)) what = bottom ? $"you finger {people.NameOf(who)}'s anus with your {DpsNames[which]}" : $"{people.NameOf(who)} fingers your anus with their {DpsNames[which]}";
        // (your one shaft: in one place - a new top ends the one before; one of yours taken by one at a time - a new
        // bottom in the same spot ends the one before)
        foreach(var old in myDps.ToArray()) {
            // (both hands at once - on one shaft, yours or theirs: the other hand goes on)
            if(DpsLink.Hand(which) && DpsLink.Hand(old.Hole) && old.Hole != which && old.Target == who && old.Bottom == bottom) continue;
            // (a mouth and a hand on the same one: both - a rimjob or a lick while fingering them, sucking while stroking it)
            if(old.Target == who && old.Bottom == bottom && ((which == 2 && DpsLink.Hand(old.Hole)) || (old.Hole == 2 && DpsLink.Hand(which)))) continue;
            // (yours between someone's breasts, and someone else's too: both at once - Tits.cs)
            if(which == DpsTits && old.Hole == DpsTits && !bottom && !old.Bottom && old.Target != who) continue;
            // (your one shaft in one place - but a mouth or a hand on your pussy or anus isn't on it: a rimjob going on
            // while you finger or stroke yourself, a hand on you while you're licked - both)
            if(!bottom && !old.Bottom && old.Target != who && !(TopUsesShaft(which, behind) && TopUsesShaft(old.Hole, old.Anal))) continue;
            // (a 69: your mouth on theirs while their mouth's on yours - the mouth both ways with the same one: both. Each is
            // its own mouth and its own shaft or pussy; starting the one ended the other)
            if(old.Target == who && which == 2 && old.Hole == 2 && old.Bottom != bottom) continue;
            // (an animation's, both ways between the two of you: each its own shaft and spot - both, as in GPose)
            if(live && old.Target == who && old.Bottom != bottom) continue;
            if((!bottom && !old.Bottom) || (bottom && old.Bottom && old.Hole == which) || old.Target == who) DpsStop(old, string.Empty);
        }
        if(myDps.Count >= 6) DpsStop(myDps[0], string.Empty);
        myDps.Add(new MyDps { Target = who, To = ident, Hole = which, Bottom = bottom, AskedAt = clock.Elapsed.TotalSeconds, Anal = lineUpAnal, Live = live });
        lineUpAnal = false;
        if(who == me) what = behind ? $"you finger your own anus with your {DpsNames[which]}" : fingers ? $"you finger yourself with your {DpsNames[which]}" : $"your own in your {DpsNames[which]}";
        Say(ident.Length == 0 ? $"[Slappy & Grabby] DPS: {what}{(copyForTests.Is(who) ? " (your copy)" : scene.IsActor(who) ? " (your actor)" : string.Empty)}. /slappy stop ends it."
            : $"[Slappy & Grabby] DPS: {what} - they're asked first, unless they ticked DPS for you. /slappy stop ends it.");
        if(settings.Yours().DpsAutoOpen) open();
    }

    /// <summary>A DPS you started (yours into theirs, or theirs into yours as you asked).</summary>
    private MyDps? MyDpsOf(nint from, nint on, int which) {
        var me = SelfActor()?.Address ?? 0;
        return myDps.FirstOrDefault(m => m.Hole == which && (m.Bottom ? m.Target == from && on == me : m.Target == on && from == me));
    }

    internal bool CanSwitchDps(nint from, nint on, int which) => MyDpsOf(from, on, which) != null;

    /// <summary>One with nobody at the other end to agree or send theirs: a copy or an actor of yours - or a pet drawn as a
    /// person (Humanized.cs).</summary>
    internal bool LocalOrPet(nint actor) => LocalOne(actor) || (ObjectAlive(actor) && IsHumanizedPet(actor));

    /// <summary>(The main window's spot dropdown) the same DPS, into another spot - right away: no lining up, the
    /// animations not started over, the SimpleHeels offset left as it is.</summary>
    internal void SwitchDps(nint from, nint on, int which, int hole, Action<nint, int, bool, int> switched) {
        if(hole is < 0 or > 5 || hole == which || MyDpsOf(from, on, which) is not { } m) return;
        var me = Objects.LocalPlayer?.Address ?? 0;
        // (your hand on yourself: into your other hand - nothing else of yours reaches)
        var own = m.Target == me;
        if(own && !DpsLink.Hand(hole)) { Say("[Slappy & Grabby] on yourself: only your hands."); return; }
        if(!own && !m.Bottom && !LocalOrPet(m.Target) && (people.RemoteFor(m.Target) is not { } switchTo || TheirHole(switchTo, hole) is not { Set: true })) {
            Say($"[Slappy & Grabby] {people.NameOf(m.Target)} has no {DpsNames[hole]} set up for DPS.");
            return;
        }
        // (from a hand on a pussy to a spot a shaft goes into: none to go in - the mouth licks one, Oral.cs)
        var giver = m.Bottom ? m.Target : me;
        if(!DpsLink.Hand(hole) && hole != 2 && (!DpsChain(giver, out _) || body.Modes.PenisModeOf(giver) == PenisNone)) {
            Say(giver == me ? "[Slappy & Grabby] your body has no penis showing to put in." : $"[Slappy & Grabby] {people.NameOf(giver)}'s body has no penis showing to put in.");
            return;
        }
        // (someone else's in that one - not one of your own bottoms: left where it is)
        if(DpsSpotTaken(m.Bottom ? me : m.Target, hole, m.Bottom ? m.Target : me, m.Bottom, out var inThere)) {
            Say(m.Bottom || own ? $"[Slappy & Grabby] your {DpsNames[hole]} is already occupied by {Occupant(inThere)}." : $"[Slappy & Grabby] {people.NameOf(m.Target)}'s {DpsNames[hole]} is already occupied.");
            return;
        }
        if(!m.Bottom && DpsShaftTaken(m.Target, hole, out var shaftThere)) { Say($"[Slappy & Grabby] yours is already taken by {Occupant(shaftThere, true)}."); return; }
        // (one of yours taken by one at a time: whoever was in that one already - out)
        if(m.Bottom) foreach(var old in myDps.ToArray()) if(old != m && old.Bottom && old.Hole == hole) DpsStop(old, string.Empty);
        if(own) foreach(var old in myDps.ToArray()) if(old != m && old.Target == me && old.Hole == hole) DpsStop(old, string.Empty);   // (both your hands: that one's this one now)
        // (your shaft: one place - from both their hands on it to somewhere else, the other hand lets go)
        if(!m.Bottom && !DpsLink.Hand(hole)) foreach(var old in myDps.ToArray()) if(old != m && !old.Bottom) DpsStop(old, string.Empty);
        if(hole == 2 && m.Bottom) Targets.Target = null;   // (in your mouth: no target turning your head)
        switched(m.Target, m.Hole, m.Bottom, hole);
        m.Hole = hole;
    }

    /// <summary>The real pair, for a pair's copy walking with you - anyone else as they are.</summary>
    internal nint RealActor(nint actor) => companions.PairOfCopy(actor) is var real and not 0 ? real : actor;

    /// <summary>Someone other than <paramref name="giver"/> is in that one's spot (as last worked out): yours - whoever
    /// holds it (with <paramref name="mineGo"/>, not one of your own bottoms a new one of yours ends, unless their own's
    /// in there too); a pair's - whoever's seen in it. <paramref name="holder"/>: who (0: someone out of sight).</summary>
    private bool DpsSpotTaken(nint on, int which, nint giver, bool mineGo, out nint holder) {
        holder = 0;
        giver = RealActor(giver);
        if(on == (Objects.LocalPlayer?.Address ?? 0)) {
            if(!dpsHeld.TryGetValue(which, out holder) || holder == giver) return false;
            var who = holder;
            var mineThere = mineGo && myDps.Any(m => m.Bottom && m.Target == who && m.Hole == which);
            return !mineThere || people.RemoteFor(who) is { } theirs && theirs.Dps.Links.Contains((Presence.MyIdent(), which, false));
        }
        on = RealActor(on);
        foreach(var (from, at, spot, _) in scene.Dps)
            if(spot == which && RealActor(at) == on && RealActor(from) != giver) { holder = from; return true; }
        return false;
    }

    /// <summary>Your shaft is somewhere other than <paramref name="receiver"/>'s <paramref name="hole"/> (as last worked
    /// out) - not one of your own tops a new one of yours ends, unless their own ask for it is in there too.
    /// <paramref name="holder"/>: whose (0: someone out of sight).</summary>
    private bool DpsShaftTaken(nint receiver, int hole, out nint holder) {
        receiver = RealActor(receiver);
        var mine = Presence.MyIdent();
        foreach(var (key, who) in dpsHeld) {
            if(key > DpsShaft || ShaftFits(key, who, receiver, hole)) continue;
            if(myDps.Any(m => !m.Bottom && m.Target == who) && !(people.RemoteFor(who) is { } theirs && theirs.Dps.Links.Any(l => l.To == mine && l.Bottom))) continue;
            holder = who;
            return true;
        }
        holder = 0;
        return false;
    }

    /// <summary>(The holders' map) a shaft key's entry fits yours going into <paramref name="receiver"/>'s
    /// <paramref name="hole"/>: the same place - or their other hand (both hands on one shaft) - or between two people's
    /// breasts at once (Tits.cs).</summary>
    private static bool ShaftFits(int key, nint who, nint receiver, int hole) {
        var at = DpsShaft - key;
        return (at == DpsTits && hole == DpsTits) || who == receiver && (at == hole || DpsLink.Hand(at) && DpsLink.Hand(hole));
    }

    /// <summary>Your shaft's somewhere (as <paramref name="held"/> has it) it can't be along with
    /// <paramref name="receiver"/>'s <paramref name="hole"/>. <paramref name="holder"/>: whose (0: someone out of sight).</summary>
    private static bool DpsShaftElsewhere(Dictionary<int, nint> held, nint receiver, int hole, out nint holder) {
        foreach(var (key, who) in held)
            if(key <= DpsShaft && !ShaftFits(key, who, receiver, hole)) { holder = who; return true; }
        holder = 0;
        return false;
    }

    /// <summary>Who's in a spot of yours (or has your shaft), for saying so.</summary>
    private string Occupant(nint who, bool shaft = false) =>
        who == 0 ? "someone" : who == (Objects.LocalPlayer?.Address ?? 0) ? (shaft ? "your own hand" : "your own") : people.NameOf(who);

    /// <summary>What's no longer going with you isn't said any more: told again if it starts again.</summary>
    private static void DpsSaidStill(DpsSide side, string mine) =>
        side.Said.RemoveWhere(k => !side.Links.Exists(l => l.To == mine && DpsSide.SaidAs(l.Hole, l.Bottom) == k));

    /// <summary>(Every frame) one of yours: someone else in that spot of yours (a bottom, your own hand) or with your
    /// shaft (a top, your own hand) first - over, saying so; otherwise it's in, and keeps it.</summary>
    private bool DpsHoldOrStop(Dictionary<int, nint> held, MyDps m, nint self) {
        var spot = m.Bottom || m.Target == self;
        if(spot && held.TryGetValue(m.Hole, out var inIt) && inIt != m.Target) { DpsStop(m, $"- your {DpsNames[m.Hole]} is already occupied by {Occupant(inIt)}."); return false; }
        // (a mouth licking, a hand fingering: your shaft isn't in it - nothing of it to be taken)
        var shaft = !m.Bottom && TopUsesShaft(m.Hole, m.Anal);
        if(shaft && DpsShaftElsewhere(held, m.Target, m.Hole, out var taker)) { DpsStop(m, $"- yours is already taken by {Occupant(taker, true)}."); return false; }
        if(spot) held[m.Hole] = m.Target;
        if(shaft) held[ShaftKey(m.Hole)] = m.Target;
        m.Held = m.Hole;
        return true;
    }

    /// <summary>A pair's link with you is turned away: someone else is in that spot of yours (their top) or has your
    /// shaft (their bottom), as <paramref name="held"/> has it - and it isn't theirs, in already.</summary>
    private bool DpsTurnedAway(Dictionary<int, nint> held, RemotePlayer remote, int hole, bool bottom) =>
        !remote.Dps.Said.Contains(DpsSide.SaidAs(hole, bottom)) && (bottom ? PairTopUsesShaft(remote, hole) && DpsShaftElsewhere(held, RealActor(remote.Owner), hole, out _)
            : held.TryGetValue(hole, out var holder) && holder != RealActor(remote.Owner));

    private void DpsStop(MyDps one, string why) {
        if(!myDps.Remove(one)) return;
        if(why.Length > 0) Say($"[Slappy & Grabby] DPS {why}");
    }

    internal bool TurnedAway(RemotePlayer remote, int hole, bool bottom) => DpsTurnedAway(dpsHeld, remote, hole, bottom);

    /// <summary>Whether yours is in someone's spot of that sort right now (0 pussy, 1 butthole, 2 mouth).</summary>
    internal bool GivingIn(int which) => SelfActor() is { } me && scene.Dps.Gives(me.Address, which);

    /// <summary>Whether something's in that spot of yours right now (0 pussy, 1 butthole, 2 mouth).</summary>
    internal bool ReceivingIn(int which) => SelfActor() is { } me && scene.Dps.Takes(me.Address, which);

    /// <summary>Whether there's any with you in it: yours, asked for or begun - or a pair's.</summary>
    internal bool AnyWithYou => myDps.Count > 0 || SelfActor() is { } me && scene.Dps.Has(me.Address);

    /// <summary>One going on with you ended: yours stopped - or theirs told no for a while (their game ends it).</summary>
    internal void End(nint from, nint on, int which) {
        var me = SelfActor()?.Address ?? 0;
        var other = from == me ? on : from;
        var bottom = on == me;
        // (your own hand on your own: whichever way it was started)
        if(from == me && on == me) {
            if(myDps.FirstOrDefault(m => m.Target == me && m.Hole == which) is { } own) DpsStop(own, "stopped.");
            return;
        }
        if(myDps.FirstOrDefault(m => (m.Target == other || companions.PairOfCopy(other) == m.Target) && m.Hole == which && m.Bottom == bottom) is { } mine) { DpsStop(mine, "stopped."); return; }
        if(people.RemoteFor(other) is { } remote) {
            answers.End(remote.Uid, false);
            Say("[Slappy & Grabby] DPS stopped.");
        }
    }

    /// <summary>All of yours over (said once).</summary>
    internal void Stop(string why) {
        if(myDps.Count == 0) return;
        myDps.Clear();
        if(why.Length > 0) Say($"[Slappy & Grabby] DPS {why}");
    }

    internal void StopLive() {
        if(myDps.RemoveAll(m => m.Live) > 0) Say("[Slappy & Grabby] DPS stopped.");
    }

    internal void ForgetHolds() => dpsHeld.Clear();
    internal void KeepHolds(Dictionary<int, nint> occupied) => dpsHeld = Spare.Same(dpsHeld, occupied);

    // each of your spots takes one at a time, and your shaft goes one place: whoever's in keeps it - a pair's already
    // in (said yes to, even out of sight a moment), then yours already in (gone a moment or not); one new is turned away
    internal void Occupied(nint self, string mine, Dictionary<int, nint> occupied) {
        foreach(var remote in remotes.Values) {
            // (not said yes to - in sight or not: not in with you, so back again it's new)
            if(!answers.Accepted(remote.Uid)) { remote.Dps.Said.Clear(); continue; }
            if(remote.Owner != 0 && DrawnLalafell(remote.Owner)) continue;
            // (yours into theirs: only while their spot's set up - DPS off there, nothing of yours is in it)
            foreach(var (to, hole, bottom) in remote.Dps.Links)
                if(to == mine && remote.Dps.Said.Contains(DpsSide.SaidAs(hole, bottom)) && (!bottom || TheirHole(remote, hole) is { Set: true } && PairTopUsesShaft(remote, hole)))
                    occupied.TryAdd(bottom ? ShaftKey(hole) : hole, RealActor(remote.Owner));
        }
        foreach(var m in myDps)
            if(m.Held == m.Hole) {
                if(m.Bottom || m.Target == self) occupied.TryAdd(m.Hole, m.Target);
                if(!m.Bottom && TopUsesShaft(m.Hole, m.Anal) && (people.RemoteFor(m.Target) is not { } topTo || TheirHole(topTo, m.Hole) is { Set: true })) occupied.TryAdd(ShaftKey(m.Hole), m.Target);
            }
    }

    internal void Yours(nint self, string mine, double now, bool off, Dictionary<int, nint> occupied,
        List<(nint, nint, int, DpsHole)> active, HashSet<(nint, nint, int)> analNow) {
        // yours: gone, too far for a moment, or ended by them - over
        using var lent6 = Spare.List(myDps, out var mineNow);
        foreach(var m in mineNow) {
            // (drawn as a Lalafell or a child since - them or you: over)
            if(ObjectAlive(m.Target) && LalaGuard(m.Target)) { DpsStop(m, "stopped."); continue; }
            var pet = !LocalOne(m.Target) && LocalOrPet(m.Target);
            var local = pet || LocalOne(m.Target);
            if(local || m.Target == self) { if(!ObjectAlive(m.Target)) { DpsStop(m, "stopped - they're gone."); continue; } }
            else if(!ObjectAlive(m.Target) || people.RemoteFor(m.Target) == null) {
                // (gone for a moment: paused - only gone a while is it over)
                if(m.GoneSince < 0) m.GoneSince = now;
                else if(now - m.GoneSince > DpsLinks.GraceSeconds) DpsStop(m, "stopped - they're gone.");
                continue;
            }
            m.GoneSince = -1;
            if(Root(self, out var here, out _, out _) && Root(m.Target, out var there, out _, out _)) {
                if(Vector3.Distance(here, there) > 5f) { if(m.FarSince < 0) m.FarSince = now; else if(now - m.FarSince > 0.6) { DpsStop(m, "stopped - too far apart."); continue; } }
                else m.FarSince = -1;
            }
            if(off) continue;
            var countWas = active.Count;
            void MarkMine() { if(m.Anal && active.Count > countWas) analNow.Add((active[^1].Item1, active[^1].Item2, m.Hole)); }
            // (into your spot, or yours into theirs - someone else in it, or with yours, first: over)
            if((m.Target == self || copyForTests.Is(m.Target) || pet) && !DpsHoldOrStop(occupied, m, self)) continue;
            if(m.Target == self) active.Add((self, self, m.Hole, MyHole(m.Hole)));
            else if(local) active.Add(m.Bottom ? (m.Target, self, m.Hole, MyHole(m.Hole)) : (self, m.Target, m.Hole, holeSpots.For(m.Target, m.Hole)));
            MarkMine();
            if(m.Target == self || local) continue;
            if(people.RemoteFor(m.Target) is { } theirs) {
                // (they've turned it away: another's in that spot of theirs - or has theirs)
                if(theirs.Dps.Taken.Contains((mine, m.Hole, m.Bottom))) {
                    DpsStop(m, m.Bottom ? $"- {people.NameOf(m.Target)}'s is already taken." : $"- {people.NameOf(m.Target)}'s {DpsNames[m.Hole]} is already occupied.");
                    continue;
                }
                // (not said yes to: told no - or no answer for a while; the ask's over, not asked again and again)
                var yes = theirs.Dps.Accepts.Contains(mine) && !theirs.Dps.Waits.Contains((mine, m.Hole, m.Bottom));
                if(!m.WasOn && !yes) {
                    if(theirs.Dps.Denies.Contains(mine)) { DpsStop(m, $"- {people.NameOf(m.Target)} said no."); continue; }
                    if(m.AskedAt >= 0 && now - m.AskedAt > 40) { DpsStop(m, $"- no answer from {people.NameOf(m.Target)}."); continue; }
                }
                if(yes) {
                    // (theirs into your spot, or yours into theirs - someone else in it, or with yours, first: over; theirs
                    // not set up - DPS off there: nothing of yours in it, nothing held)
                    var theirSpot = m.Bottom ? null : TheirHole(theirs, m.Hole);
                    if((m.Bottom || theirSpot is { Set: true }) && !DpsHoldOrStop(occupied, m, self)) continue;
                    m.WasOn = true;
                    if(m.Bottom) active.Add((theirs.Owner, self, m.Hole, MyHole(m.Hole)));
                    else if(theirSpot is { Set: true } hole) active.Add((self, theirs.Owner, m.Hole, hole));
                    MarkMine();
                    m.LostSince = -1;
                } else if(m.WasOn) {
                    // (they said no: over now - their yes only missing for a moment: not yet)
                    if(theirs.Dps.Denies.Contains(mine)) DpsStop(m, "stopped - they ended it.");
                    else if(m.LostSince < 0) m.LostSince = now;
                    else if(now - m.LostSince > DpsLinks.GraceSeconds) DpsStop(m, "stopped - they ended it.");
                }
            }
        }
    }

    internal (string Uid, int Hole, bool Bottom) Theirs(nint self, string mine, bool off, bool small, Dictionary<int, nint> occupied,
        List<(nint, nint, int, DpsHole)> active, HashSet<(nint, nint, int)> analNow) {
        // the pairs': each one's with you (if you said yes) or with another pair (if that one did)
        var asking = string.Empty;
        var askingHole = 0;
        var askingBottom = false;
        if(!off)
            foreach(var remote in remotes.Values) {
                var d = remote.Dps;
                if(remote.Owner == 0 || d.Links.Count == 0 || DrawnLalafell(remote.Owner)) continue;
                foreach(var (to, hole, bottom) in d.Links) {
                    if(hole is < 0 or > 5) continue;
                    if(to == mine) {
                        if(small) continue;
                        // (theirs into your spot, or yours into theirs - someone else in it, or with yours: turned away, not
                        // asked; DpsSync tells them)
                        if(DpsTurnedAway(occupied, remote, hole, bottom)) continue;
                        if(!answers.AcceptedFor(remote, hole, bottom)) {
                            if(answers.CanAsk(remote.Uid, asking)) (asking, askingHole, askingBottom) = (remote.Uid, hole, bottom);
                            continue;
                        }
                        // (their "top": theirs into yours; their "bottom": yours into theirs)
                        if(!bottom) { active.Add((remote.Owner, self, hole, MyHole(hole))); occupied.TryAdd(hole, RealActor(remote.Owner)); }
                        else if(TheirHole(remote, hole) is { Set: true } into) { active.Add((self, remote.Owner, hole, into)); if(PairTopUsesShaft(remote, hole)) occupied.TryAdd(ShaftKey(hole), RealActor(remote.Owner)); }
                        else continue;
                        if(d.Anal.Contains((to, hole, bottom))) analNow.Add((active[^1].Item1, active[^1].Item2, hole));
                        if(d.Said.Add(DpsSide.SaidAs(hole, bottom))) {
                            // (the mouth, a hand on the butthole)
                            if(d.Anal.Contains((to, hole, bottom)) && hole == 2)
                                Say(bottom ? $"[Slappy & Grabby] DPS: {people.NameOf(remote.Owner)} has their mouth on your anus. /slappy stop ends it."
                                    : $"[Slappy & Grabby] DPS: your mouth is on {people.NameOf(remote.Owner)}'s anus. /slappy stop ends it.");
                            else if(d.Anal.Contains((to, hole, bottom)) && DpsLink.Hand(hole))
                                Say(bottom ? $"[Slappy & Grabby] DPS: {people.NameOf(remote.Owner)} is fingering your anus with their {DpsNames[hole]}. /slappy stop ends it."
                                    : $"[Slappy & Grabby] DPS: you're fingering {people.NameOf(remote.Owner)}'s anus with your {DpsNames[hole]}. /slappy stop ends it.");
                            // (the mouth, and the shaft's side has none: on a pussy)
                            else if(hole == 2 && body.OralLickOf(bottom ? self : remote.Owner))
                                Say(bottom ? $"[Slappy & Grabby] DPS: {people.NameOf(remote.Owner)} has their mouth on your pussy. /slappy stop ends it."
                                    : $"[Slappy & Grabby] DPS: your mouth is on {people.NameOf(remote.Owner)}'s pussy. /slappy stop ends it.");
                            // (a hand on a pussy: fingering - you, or them)
                            else if(DpsLink.Hand(hole) && body.FingeredInWords(bottom ? self : remote.Owner))
                                Say(bottom ? $"[Slappy & Grabby] DPS: {people.NameOf(remote.Owner)} is fingering you with their {DpsNames[hole]}. /slappy stop ends it."
                                    : $"[Slappy & Grabby] DPS: you're fingering {people.NameOf(remote.Owner)} with your {DpsNames[hole]}. /slappy stop ends it.");
                            else if(hole == DpsTits)
                                Say(bottom ? $"[Slappy & Grabby] DPS: {people.NameOf(remote.Owner)} has yours between their breasts. /slappy stop ends it."
                                    : $"[Slappy & Grabby] DPS: {people.NameOf(remote.Owner)}'s is between your breasts. /slappy stop ends it.");
                            else Say(bottom ? $"[Slappy & Grabby] DPS: {people.NameOf(remote.Owner)} has yours going into their {DpsNames[hole]}. /slappy stop ends it."
                                : $"[Slappy & Grabby] DPS: {people.NameOf(remote.Owner)}'s is going into your {DpsNames[hole]}. /slappy stop ends it.");
                        }
                        continue;
                    }
                    if(!byIdent.TryGetValue(to, out var onWhom) || onWhom == 0 || DrawnLalafell(onWhom)) continue;
                    if(people.RemoteFor(onWhom) is not { } other || other == remote || people.IdentOf(remote.Owner) is not { Length: > 0 } fromIdent || !other.Dps.Accepts.Contains(fromIdent) || other.Dps.Waits.Contains((fromIdent, hole, bottom))) continue;
                    var otherWas = active.Count;
                    if(!bottom) { if(!other.Dps.Taken.Contains((fromIdent, hole, false)) && TheirHole(other, hole) is { Set: true } theirHole) active.Add((remote.Owner, other.Owner, hole, theirHole)); }
                    else if(!other.Dps.Taken.Contains((fromIdent, hole, true)) && TheirHole(remote, hole) is { Set: true } ownHole) active.Add((other.Owner, remote.Owner, hole, ownHole));
                    if(active.Count > otherWas && d.Anal.Contains((to, hole, bottom))) analNow.Add((active[^1].Item1, active[^1].Item2, hole));
                }
                // (what's no longer going with you: told again if it starts again)
                if(d.Said.Count > 0) DpsSaidStill(d, mine);
            }
        return (asking, askingHole, askingBottom);
    }

    internal void Publish(List<(nint, nint, int, DpsHole)> active, HashSet<(nint, nint, int)> analNow, HashSet<(nint, nint, int)>? fingerNow) {
        // (the same one twice - both sides started it: once)
        using var lentOnce = Spare.List(out List<DpsLink> once);
        foreach(var (from, on, which, hole) in active) {
            var one = new DpsLink(from, on, which, hole, analNow.Contains((from, on, which)), fingerNow?.Contains((from, on, which)) == true);
            if(!once.Contains(one)) once.Add(one);
        }
        scene.Publish(DpsLinks.Of(scene.Dps, once));
    }
}

/// <summary>Lists, names, and targets local and GPose characters for the DPS scene and dropdowns.</summary>
internal sealed class DpsActors(IReadOnlyList<ActorOne> actors, StandIns standIns, Func<nint, string?> actorLabelOf, Func<nint, string> nameOf) {
    // (the same names in every row. Only the names are kept - who can take part is checked when asked)
    private readonly Dictionary<nint, string> gposeNames = ByAddress.Map<string>();
    private int namesAsOf = -1;

    private string? ListedName(nint actor) {
        if(!Client.IsGPosing) {
            foreach(var (address, name) in DpsPoseActors()) if(address == actor) return name;
            return null;
        }
        if(namesAsOf != Presence.AsOf) {
            gposeNames.Clear();
            foreach(var (address, name) in DpsPoseActors()) gposeNames.TryAdd(address, name);
            namesAsOf = Presence.AsOf;
        }
        return gposeNames.GetValueOrDefault(actor);
    }

    /// <summary>(GPose) An actor's name as the DPS lists show it - one with none: "Actor 206".</summary>
    internal string GposeActorName(nint actor) {
        if(ListedName(actor) is { } name) return name;
        foreach(var o in Objects) if(o.Address == actor) return UnlistedName(o);
        return "-";
    }

    internal string GposeRowName(IGameObject actor) => ListedName(actor.Address) ?? UnlistedName(actor);
    private static string UnlistedName(IGameObject actor) => actor.Name.TextValue is { Length: > 0 } name ? name : $"Actor {actor.ObjectIndex}";

    /// <summary>The characters standing in GPose (not Lalafell), with their names - a number added where two share one.</summary>
    internal unsafe List<(nint Address, string Name)> DpsPoseActors() {
        var list = new List<(nint, string)>();
        // (out of GPose: an actor of your own - Actors.cs)
        if(!Client.IsGPosing) { foreach(var a in actors) if(ObjectAlive(a.Address) && !DrawnLalafell(a.Address)) list.Add((a.Address, a.Label)); return list; }
        var seen = new Dictionary<string, int>();
        foreach(var obj in Objects) {
            if(obj.ObjectIndex < 200 || obj is not Dalamud.Game.ClientState.Objects.Types.ICharacter) continue;
            if(Pose(obj.Address, out _) == null || DrawnLalafell(obj.Address) || standIns.IsOne(obj.Address)) continue;   // (people only - not our own stand-ins (fluid, leashes...), minions, props)
            var name = actorLabelOf(obj.Address) ?? obj.Name.TextValue;   // (an actor of your own: as its panel calls it)
            if(name.Length == 0) name = $"Actor {obj.ObjectIndex}";
            seen[name] = seen.TryGetValue(name, out var n) ? n + 1 : 1;
            list.Add((obj.Address, seen[name] > 1 ? $"{name} ({seen[name]})" : name));
        }
        return list;
    }

    /// <summary>(GPose) That one made the GPose target.</summary>
    internal void DpsPoseTarget(nint actor) {
        if(!Client.IsGPosing || actor == 0) return;
        try { foreach(var obj in Objects) if(obj.Address == actor) { Targets.GPoseTarget = obj; break; } }
        catch(Exception ex) { Log.Warning($"[dps] GPose target: {ex}"); }
    }

    /// <summary>Someone as the lists call them: an actor of yours by its panel's name; in GPose, an actor by its name there.</summary>
    internal string ShownNameOf(nint who) => actorLabelOf(who) ?? (Client.IsGPosing ? GposeActorName(who) : nameOf(who));
}

/// <summary>Handles DPS slash commands, starts and switches interactions, and stops active DPS sessions.</summary>
internal sealed partial class DpsCommands(ActorSettings settings, DpsSession dps, PosedDps posedDps, LineUps lineUps, DpsRecording dpsRecording,
    OpenMouths openMouths, OpenHoles openHoles, Shafts shafts, Toybox toybox, Consents consents, Window dpsWindow,
    Dictionary<string, RemotePlayer> remotes, ToyRemote toyRemote, GrabTits grabTits, Func<bool> noFollowHere, Action save) {
    private Settings config => settings.Yours();

    /// <summary>The DPS settings opened: the DPS window - in GPose, the GPose window at its DPS tab.</summary>
    internal void OpenDps(bool toggle = false) {
        // (GPose: the same window - its actors' panel has who gives and receives there)
        if(toggle) dpsWindow.Toggle(); else dpsWindow.IsOpen = true;
    }

    // ---------------------------------------------------------------- the commands

    private static readonly string[][] DpsWords = {
        new[] { "pussy", "vagina", "puss" },
        new[] { "butthole", "ass", "asshole", "asspussy", "bussy", "anal", "butt" },
        new[] { "mouth", "bj", "blowjob" },
        new[] { "lhand", "lefthand", "left", "hand", "handjob", "hj" },
        new[] { "rhand", "righthand", "right" },
        new[] { "tits", "titjob", "boobs", "breasts", "paizuri", "tj" },
    };

    internal static int DpsWord(string word) {
        for(var i = 0; i < DpsWords.Length; i++) foreach(var w in DpsWords[i]) if(word.Equals(w, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>/slappy top &lt;spot&gt; - yours into your target's; /slappy bot (bottom) &lt;spot&gt; - theirs into yours. The
    /// spot: pussy (vagina, puss), butthole (ass, asshole, bussy, anal...), mouth (bj, blowjob). True: it was one of these.</summary>
    internal bool DpsCommandText(string arg) {
        var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if(parts.Length == 0) return false;
        var first = parts[0].ToLowerInvariant();
        if(first is "top" or "bot" or "bottom") {
            var which = parts.Length == 2 ? DpsWord(parts[1]) : -1;
            if(which < 0) { Say("[Slappy & Grabby] /slappy top <pussy | butthole | mouth | lhand | rhand | tits> - yours into your target's. /slappy bot <...> - theirs into yours. /slappy stop ends it."); return true; }
            DpsCommand(which, first != "top");
            return true;
        }
        if(parts.Length == 1 && DpsWord(first) is var spot and >= 0) { DpsCommand(spot, false); return true; }   // (the spot alone: top)
        if(arg.Equals("dps stop", StringComparison.OrdinalIgnoreCase)) { DpsStopAll(); return true; }
        if(first == "soft" && parts.Length >= 2 && parts[1].Equals("log", StringComparison.OrdinalIgnoreCase)) {
            shafts.SoftLogStart(parts.Length >= 3 && float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var softSeconds) ? softSeconds : 3f);
            return true;
        }
        if(first == "dps" && parts.Length >= 2 && parts[1].Equals("log", StringComparison.OrdinalIgnoreCase)) {
            dpsRecording.Start(parts.Length >= 3 && float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds) ? seconds : 3f);
            return true;
        }
        if(arg.Equals("dps", StringComparison.OrdinalIgnoreCase)) { OpenDps(); return true; }   // (its window - GPose: the GPose window's)
        return false;
    }

    /// <summary>(The mouth, a hand) started on the butthole (<paramref name="anal"/>) or the front - the same one again,
    /// the other way: switched over; the same way: stopped.</summary>
    internal void DpsCommand(int which, bool bottom, bool anal) {
        if(dps.ChangeSide(which, bottom, anal)) return;
        StartDps(which, bottom, anal && (which == 2 || DpsLink.Hand(which)));
    }

    internal void DpsCommand(int which, bool bottom) => StartDps(which, bottom, false);

    private void StartDps(int which, bool bottom, bool anal) {
        if(Objects.LocalPlayer is not { } self) return;
        // (being lined up: pressed again - stopped)
        if(lineUps.Going) { lineUps.Cancel(); return; }
        if(!config.DpsOn) { config.DpsOn = true; save(); }   // (used: on)
        if(noFollowHere() || Client.IsGPosing) { Say("[Slappy & Grabby] not in a duty, PvP or GPose."); return; }
        if(SelfLalafell) return;
        if(dps.Prepare(self.Address, which, bottom, anal) is { } start)
            lineUps.Begin(config, start.Who, start.Ident, which, bottom);
    }

    internal void SwitchDps(nint from, nint on, int which, int hole) => dps.SwitchDps(from, on, which, hole, lineUps.Switched);

    /// <summary>How far in it is now (m) - where that's known.</summary>
    internal float? DpsInsideNow(nint from, nint on, int which) {
        if(which == 2) return openMouths.Inside(on);
        return openHoles.Inside(on, which);
    }

    internal void DpsEnd(nint from, nint on, int which) {
        // (one of a scene's - GPose's, or with your own actors: off its list)
        if(settings.SceneMode && posedDps.End(from, on, which)) return;
        dps.End(from, on, which);
    }

    /// <summary>All of it over (/slappy stop, let go of all): yours - and whoever has theirs going with you is told no
    /// for a while (their game ends it).</summary>
    internal void DpsStopAll() {
        var any = dps.Count > 0 || lineUps.Going || toybox.MotionOn || consents.HasLiveDpsAsks;
        consents.CancelLiveDpsAsks();   // (an animation's you haven't answered: not asked any more)
        toybox.StopMotion();   // (the Toybox: yours stops going - it stays in your hand)
        lineUps.Cancel(false);   // (being lined up for one: it doesn't start after all)
        if(grabTits.GrabbingTits) grabTits.StopGrabTits("stopped.");   // (Grab Tits too)
        dps.Stop(string.Empty);
        var mine = Presence.MyIdent();
        foreach(var remote in remotes.Values) {
            // (their DPS with you - or their toy in you)
            var toy = Toybox.ToyInMe(remote, mine);
            if(!toy && !remote.Dps.Links.Any(l => l.To == mine)) continue;
            consents.EndDpsConsent(remote.Uid, toy);
            any = true;
        }
        if(any) Say("[Slappy & Grabby] DPS stopped.");
        // (the toy remotes too: yours on someone, and a pair's on you - else their next level sets your toys going again)
        toyRemote.StopAll(mine);
    }
}

/// <summary>Runs the per-frame UI update for live and posed DPS links, consent prompts, and hole markers.</summary>
internal sealed partial class DpsFrame(Scene scene, ActorSettings settings, DpsSession dps, PosedDps posedDps, DpsCommands dpsCommands, Consents consents, DpsPick dpsPick,
    DpsBender dpsBender, OpenMouths openMouths, DpsRecording dpsRecording, Shafts shafts, BreastShape breastShape, Dictionary<string, RemotePlayer> remotes,
    DpsSession.People people, DpsSession.BodyOf body, DpsWindow window, DpsProfiles profiles, Func<bool> noFollowHere, DpsFrame.Others others) {
    internal sealed record Others(Action<DpsLinks> BeforeGpose, Phone Phone);
    private Settings config => settings.Yours();

    internal void UpdateDps() {
        var now = clock.Elapsed.TotalSeconds;
        if(Objects.LocalPlayer is not { } self) { scene.Publish(DpsLinks.None); consents.EndDpsAsk(); dps.ForgetHolds(); return; }
        var mine = Presence.MyIdent();
        using var lent3 = Spare.List(out List<(nint, nint, int, DpsHole)> active);
        using var lent4 = Spare.Set(out HashSet<(nint From, nint On, int Which)> analNow);
        // (a Lalafell: none of it at all - no spots, no markers, nobody's into theirs or theirs into anybody's)
        var small = SelfLalafell;
        if(small) dpsPick.Cancel();
        var off = !config.DpsOn || noFollowHere() || Client.IsGPosing;
        // (GPose: not over - left as it is for the pair, shown there on the actors (GposeScene.cs), and going on after)
        if((!config.DpsOn || noFollowHere() || small) && dps.Count > 0) dps.Stop("stopped.");
        using var lent5 = Spare.Map(out Dictionary<int, nint> occupied);
        if(!off && !small) dps.Occupied(self.Address, mine, occupied);
        dps.Yours(self.Address, mine, now, off, occupied, active, analNow);
        consents.CheckEndedDps(mine);
        var (asking, askingHole, askingBottom) = dps.Theirs(self.Address, mine, off, small, occupied, active, analNow);
        var fingerNow = posedDps.Collect(active, analNow);
        dps.Publish(active, analNow, fingerNow);
        breastShape.TitsLeadsFind();
        if(!Client.IsGPosing) others.BeforeGpose(scene.Dps);   // (what's going, should GPose come next - GposeScene.cs)
        window.Follow(self.Address);
        foreach(var (shaft, on, which, _) in active) { dpsBender.Learn(shaft); if(which == 2) openMouths.MeasureRoom(on); }
        dpsRecording.Tick();
        shafts.SoftLogTick();
        using var lentGoing = Spare.Set(out HashSet<nint> going);
        foreach(var (shaft, _, _, _) in active) going.Add(shaft);
        dpsBender.KeepOnly(going);
        consents.CheckDpsRequests(mine, asking);
        dps.KeepHolds(occupied);
        if(asking.Length > 0) DrawDpsPrompt(asking, askingHole, askingBottom);
        dpsCommands.UpdateDpsLiveAsks(others.Phone.IsOut);
        var show = dpsPick.TakeMarkers(small);
        if(show != 0) dpsPick.DrawDpsMarkers(settings.SceneMode ? profiles.HoleActor : self.Address, show, settings.SceneMode ? settings.Editing : config);
    }

    private void DrawDpsPrompt(string uid, int dpsAskingHole, bool dpsAskingBottom) {
        if(!remotes.TryGetValue(uid, out var remote) || remote.Owner == 0) return;
        var name = people.NameOf(remote.Owner);
        if(PassedOut.Me || consents.DeclinesDps) { consents.DenyConsent(ConsentKind.Dps, uid); return; }
        string message;
        var spotName = DpsNames[Math.Clamp(dpsAskingHole, 0, DpsNames.Length - 1)];
        // (the mouth, a hand on the butthole)
        var askedBehind = remote.Dps.Anal.Contains((Presence.MyIdent(), dpsAskingHole, dpsAskingBottom));
        if(askedBehind && dpsAskingHole == 2)
            message = dpsAskingBottom ? "wants their mouth on your anus." : "wants your mouth on their anus.";
        else if(askedBehind && DpsLink.Hand(dpsAskingHole))
            message = dpsAskingBottom ? $"wants to finger your anus with their {spotName}." : $"wants you to finger their anus with your {spotName}.";
        // (the mouth, and the shaft's side has none: a pussy - yours if they want yours, theirs if they want theirs in)
        else if(dpsAskingHole == 2 && body.OralLickOf(dpsAskingBottom ? Objects.LocalPlayer?.Address ?? 0 : remote.Owner))
            message = dpsAskingBottom ? "wants to go down on you." : "wants your mouth on their pussy.";
        // (a hand on a pussy: fingering - you, or them)
        else if(DpsLink.Hand(dpsAskingHole) && body.FingeredInWords(dpsAskingBottom ? (SelfActor()?.Address ?? 0) : remote.Owner))
            message = dpsAskingBottom ? $"wants to finger you with their {spotName}." : $"wants you to finger them with your {spotName}.";
        else message = dpsAskingBottom ? $"wants yours in their {spotName}." : $"wants to put theirs in your {spotName}.";
        var answer = consents.ConsentPrompt("dps", remote, name, message);
        consents.RecordDpsConsent(remote, answer, name, dpsAskingHole, dpsAskingBottom);
    }
}
