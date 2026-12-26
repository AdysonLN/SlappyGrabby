using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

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

// DPS - the dynamic penetration system: the shaft's bones bent, each frame, so it goes in at a spot on someone and on
// along the way in there - instead of straight through them.
//   - The spots are YOURS: set by clicking on your own character (the cog's DPS tab) - pussy, butthole, mouth. They're
//     sent to your pairs, so theirs can be found on your screen and yours on theirs.
//   - /slappy pussy | butthole (ass) | mouth, a pair targeted: it starts (they're asked first, unless they ticked DPS
//     for you); the same again, or walking away, stops it.
//   - Each game works the bend out itself from what it sees; only the spots and who's with whom are sent.
// Never with a Lalafell on either side; never NPCs or players who aren't pairs (your own test copy: yes).
public sealed partial class Plugin {
    internal static readonly string[] DpsNames = { "pussy", "butthole", "mouth", "left hand", "right hand", "breasts" };
    internal const int DpsLeftHand = 3, DpsRightHand = 4;
    /// <summary>A hand (HandDps.cs): no spot to set up or bend into - the hand holds it and strokes.</summary>
    internal static bool DpsHand(int which) => which is DpsLeftHand or DpsRightHand;
    private static readonly DpsHole DpsHandSpot = new() { Set = true };
    /// <summary>A pair's spot - a hand's always there.</summary>
    internal static DpsHole? TheirHole(RemotePlayer remote, int which) => DpsHand(which) ? DpsHandSpot : which == DpsTits ? DpsTitsSpot : which is >= 0 and <= 2 ? remote.Dps.Holes[which] : null;
    internal static string DpsBone(int which) => which == 2 ? "j_kao" : which == DpsTits ? "j_sebo_c" : "j_kosi";
    /// <summary>The bone inside the body a spot's way in heads for: the mid spine's (as the animations' rigs have the
    /// shaft's end follow), the neck's for the mouth.</summary>
    internal static string DpsInside(int which) => which == 2 ? "j_kubi" : which == DpsTits ? string.Empty : "j_sebo_b";   // (the breasts: none - straight up the cleavage)

    /// <summary>The line a shaft follows: through its points one after the other (its base, the spot, the point
    /// between, the point inside) and straight on past the last - each corner rounded off (a curve, not a kink).
    /// <paramref name="s"/>: how far along it.</summary>
    internal static Vector3 DpsPath(Vector3[] p, float round, float s) {
        var n = p.Length;
        if(n < 2) return n == 1 ? p[0] : default;
        using var lentAt = Spare.Array(n, out float[] at);   // (how far along each point is)
        using var lentLen = Spare.Array(n, out float[] len);
        for(var i = 0; i < n - 1; i++) { len[i] = Vector3.Distance(p[i + 1], p[i]); at[i + 1] = at[i] + len[i]; }
        Vector3 Way(int i) => len[i] > 1e-6f ? (p[i + 1] - p[i]) / len[i] : i > 0 ? Way(i - 1) : Vector3.UnitZ;
        // a corner: rounded within its reach either side (never more than a good part of the lines it joins)
        for(var i = 1; i < n - 1; i++) {
            var r = MathF.Min(round, MathF.Min(len[i - 1], len[i]) * 0.45f);
            if(r < 1e-4f || MathF.Abs(s - at[i]) >= r) continue;
            var t = (s - (at[i] - r)) / (2 * r);
            Vector3 a = p[i] - Way(i - 1) * r, c = p[i] + Way(i) * r;
            return Vector3.Lerp(Vector3.Lerp(a, p[i], t), Vector3.Lerp(p[i], c, t), t);
        }
        if(s <= 0) return p[0] + Way(0) * s;
        for(var i = 0; i < n - 1; i++) if(s < at[i + 1]) return p[i] + Way(i) * (s - at[i]);
        return p[n - 1] + Way(n - 2) * (s - at[n - 1]);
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

    /// <summary>A spot as it comes (set up on one body - near enough on most; clicked / tuned on your own where not).</summary>
    internal static DpsHole DpsDefault(int which) => which switch {
        0 => new DpsHole { Set = true, At = new(0.18637f, -0.0107f, 0.00021f), Way = new(-0.99694f, 0.03958f, -0.06738f), StartBy = new(0f, 0f, -0.025f), MidAlong = 0.13f, Mid = new(0f, 0f, -0.006f) },
        1 => new DpsHole { Set = true, At = new(0.1739f, 0.04225f, -0.00756f), Way = new(-0.63795f, -0.18798f, -0.74678f), StartBy = new(0.007f, 0f, -0.005f), MidAlong = 0.13f, Mid = new(0f, 0f, 0.012f) },
        _ => new DpsHole { Set = true, At = new(0.06193f, 0.01775f, 0.00254f), Way = new(-0.13414f, -0.97653f, -0.16851f), InOut = 0f,
            StartBy = new(0f, -0.014f, 0f), Inside = new(0.008f, 0.164f, 0.060f), MidAlong = 0.05f, Mid = new(0f, 0.023f, -0.052f) },
    };

    /// <summary>One of your spots - as it comes until you've set it up yourself.</summary>
    internal DpsHole MyHole(int which) => HoleIn(config, which);

    // ---- GPose: givers and receivers picked by hand (the DPS tab) - any number of givers on a receiver, a giver a
    // receiver too; each giver's one shaft goes to one place
    internal readonly List<(nint Giver, nint Receiver, int Hole)> dpsPose = new();
    private readonly DpsHole[] dpsDefaults = { DpsDefault(0), DpsDefault(1), DpsDefault(2) };

    /// <summary>The characters standing in GPose (not Lalafell), with their names - a number added where two share one.</summary>
    internal unsafe List<(nint Address, string Name)> DpsPoseActors() {
        var list = new List<(nint, string)>();
        // (out of GPose: an actor of your own - Actors.cs)
        if(!Client.IsGPosing) { foreach(var a in actors) if(ObjectAlive(a.Address) && !DrawnLalafell(a.Address)) list.Add((a.Address, a.Label)); return list; }
        var seen = new Dictionary<string, int>();
        foreach(var obj in Objects) {
            if(obj.ObjectIndex < 200 || obj is not Dalamud.Game.ClientState.Objects.Types.ICharacter) continue;
            if(Pose(obj.Address, out _) == null || DrawnLalafell(obj.Address) || IsStandIn(obj.Address)) continue;   // (people only - not our own stand-ins (fluid, leashes...), minions, props)
            var name = ActorLabelOf(obj.Address) ?? obj.Name.TextValue;   // (an actor of your own: as its panel calls it)
            if(name.Length == 0) name = $"Actor {obj.ObjectIndex}";
            seen[name] = seen.TryGetValue(name, out var n) ? n + 1 : 1;
            list.Add((obj.Address, seen[name] > 1 ? $"{name} ({seen[name]})" : name));
        }
        return list;
    }

    /// <summary>The DPS settings opened: the DPS window - in GPose, the GPose window at its DPS tab.</summary>
    internal void OpenDps(bool toggle = false) {
        // (GPose: the same window - its actors' panel has who gives and receives there)
        if(toggle) dpsWindow.Toggle(); else dpsWindow.IsOpen = true;
    }

    /// <summary>(GPose) That one made the GPose target.</summary>
    internal void DpsPoseTarget(nint actor) {
        if(!Client.IsGPosing || actor == 0) return;
        try { foreach(var obj in Objects) if(obj.Address == actor) { Targets.GPoseTarget = obj; break; } }
        catch(Exception ex) { Log.Warning($"[dps] GPose target: {ex}"); }
    }

    /// <summary>(GPose) That giver's shaft into that receiver's spot - instead of wherever it went before.</summary>
    /// <summary>Someone as the lists call them: an actor of yours by its panel's name; in GPose, an actor by its name there.</summary>
    internal string ShownNameOf(nint who) => ActorLabelOf(who) ?? (Client.IsGPosing ? GposeActorName(who) : NameOf(who));

    internal void DpsPoseAdd(nint giver, nint receiver, int hole) {
        if(giver == 0 || receiver == 0 || hole is < 0 or > 5 || (giver == receiver && !DpsHand(hole))) return;
        // (put there again: not the other plugin's any more - its IPC add marks it again after this, Ipc.cs)
        dpsPoseByIpc.Remove((giver, receiver));
        // (a giver's one shaft goes one place - but both of someone's hands may be on it at once)
        // (...and it may be between several pairs of breasts at once)
        dpsPose.RemoveAll(p => p.Giver == giver && !(DpsHand(hole) && DpsHand(p.Hole) && p.Receiver == receiver && p.Hole != hole) &&
                               !(hole == DpsTits && p.Hole == DpsTits && p.Receiver != receiver));
        if(dpsPose.Count < 16) dpsPose.Add((giver, receiver, hole));
        DpsPoseByIpcPrune();
        if(TimingIsTheirs || AnimHeld(giver) || AnimHeld(receiver)) { ReleaseTimedByIpc(); return; }   // (the other plugin lines them up, whoever put them there)
        SceneAlignAsk(giver, receiver, hole);   // (auto align on: the one that can be moved, put there - SceneAlign.cs)
    }

    /// <summary>Whose spot that is: yours on your own character (and its GPose copy), a pair's as they've set theirs up,
    /// anyone else's as it comes.</summary>
    private DpsHole DpsHoleFor(nint actor, int which) {
        if(DpsHand(which)) return DpsHandSpot;
        if(which == DpsTits) return DpsTitsSpot;
        // (GPose: an actor with settings of its own - its own spots)
        if(SceneMode && !gposeSettings.IsEmpty && gposeSettings.TryGetValue(actor, out var own)) return HoleIn(own, which);
        if(LocalOne(actor)) return MyHole(which);   // (an actor of yours, your copy, with none of its own: as yours)
        var name = NameOf(actor);
        if(Objects.LocalPlayer is { } self && (actor == self.Address || name == self.Name.TextValue)) return MyHole(which);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && remote.Dps.Holes[which] is { Set: true } theirs && NameOf(remote.Owner) == name) return theirs;
        return dpsDefaults[which];
    }

    /// <summary>(The settings) which spots' markers to show: the ones whose settings are open there - told every frame
    /// they are, used the frame after.</summary>
    internal int dpsShowMask;

    // yours, going - any number at once: top with one, bottom with another (your one shaft in one place at a time)
    internal sealed class MyDps {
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
    // (consent, as whoever it's done to)
    private readonly HashSet<string> dpsOnce = new();
    private readonly Dictionary<string, DateTime> dpsDenied = new();
    // (one you ended that they'd started: told no only till their game's ended it - then free to start again at once)
    private readonly HashSet<string> dpsEndedSoft = new();
    private const double DpsGraceSeconds = 6;
    private const double DpsEndHoldSeconds = 8;
    private bool lineUpAnal;   // (the one being lined up: on the butthole)
    private string dpsAsking = string.Empty;
    // (each of your spots takes one at a time, and your shaft goes one place: who's in which / has it, as last worked
    // out - 0: a pair out of sight a moment)
    private Dictionary<int, nint> dpsHeld = new();
    // (its keys for your shaft - or, with none, whatever of yours goes into theirs: one per spot of theirs it's in)
    private const int DpsShaft = -1;
    internal static int ShaftKey(int hole) => DpsShaft - hole;
    private int dpsAskingHole;
    private bool dpsAskingBottom;
    // (this frame: whose shaft goes where - worked out on the UI side, posed on the render side)
    private (nint From, nint On, int Which, DpsHole Hole)[] dpsNow = Array.Empty<(nint, nint, int, DpsHole)>();
    // (of those: the mouth or a hand on the butthole instead - made with dpsNow, never changed after)
    private HashSet<(nint From, nint On, int Which)> dpsAnal = new();
    private static readonly HashSet<(nint From, nint On, int Which)> dpsFingerNone = new();
    internal bool DpsAnal(nint from, nint on, int which) => dpsAnal.Contains((from, on, which));
    private readonly Dictionary<nint, float> dpsWeight = ByAddress.Map<float>();
    private readonly Dictionary<nint, float> dpsShaftMetres = ByAddress.Map<float>();   // (render: each shaft's length as last bent, m - eased)
    private readonly Dictionary<nint, float> dpsShaftRaw = ByAddress.Map<float>();      // (...as measured, not eased - debug logging)
    private readonly Dictionary<nint, int> dpsShaftSeen = ByAddress.Map<int>();       // (...the frame it was last measured)
    private const float DpsShaftEase = 2f;   // (s to make up most of a change in it)
    // setting a spot up
    internal int dpsPicking = -1;
    internal nint dpsPickActor;          // (GPose: whose spot's being clicked...)
    internal Settings? dpsPickSettings;  // (...and into whose settings)
    private bool dpsMouseWas;
    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> dpsScratch = new();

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
            SoftLogStart(parts.Length >= 3 && float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var softSeconds) ? softSeconds : 3f);
            return true;
        }
        if(first == "dps" && parts.Length >= 2 && parts[1].Equals("log", StringComparison.OrdinalIgnoreCase)) {
            DpsLogStart(parts.Length >= 3 && float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds) ? seconds : 3f);
            return true;
        }
        if(arg.Equals("dps", StringComparison.OrdinalIgnoreCase)) { OpenDps(); return true; }   // (its window - GPose: the GPose window's)
        return false;
    }

    /// <summary>With your target (a pair - or your test copy): yours into their spot (top), or theirs into yours
    /// (bottom). The same again: stop.</summary>
    /// <summary>(The part picker) what's in front on the one whose part it'd be - yours (top), your target's (bot), yours
    /// with nobody targeted for a hand: "Pussy" when there's no shaft, else "Penis".</summary>
    internal string DpsFrontWord(int which, bool bottom) {
        var me = Objects.LocalPlayer?.Address ?? 0;
        var target = Targets.Target?.Address ?? 0;
        var owner = !bottom || target == 0 || target == me ? me : PairOfCopy(target) is var real and not 0 ? real : target;
        if(owner == 0) return "Penis";
        if(which == 2) return OralLickOf(owner) ? "Pussy" : "Penis";
        return Fingered(owner) == true ? "Pussy" : "Penis";
    }

    /// <summary>(The part picker) the one going there now: on the butthole (true), in front (false) - none (null).</summary>
    internal bool? DpsAnalGoing(int which, bool bottom) {
        var me = Objects.LocalPlayer?.Address ?? 0;
        var target = Targets.Target?.Address ?? 0;
        var who = DpsHand(which) && (target == 0 || target == me) ? me : PairOfCopy(target) is var real and not 0 ? real : target;
        return myDps.FirstOrDefault(m => m.Target == who && m.Hole == which && (who == me || m.Bottom == bottom)) is { } m ? m.Anal : null;
    }

    private bool dpsAnalNext;   // (the one being started: on the butthole - till it's begun)

    /// <summary>(The mouth, a hand) started on the butthole (<paramref name="anal"/>) or the front - the same one again,
    /// the other way: switched over; the same way: stopped.</summary>
    internal void DpsCommand(int which, bool bottom, bool anal) {
        if((which == 2 || DpsHand(which)) && Objects.LocalPlayer is { } self) {
            var target = Targets.Target?.Address ?? 0;
            var who = DpsHand(which) && (target == 0 || target == self.Address) ? self.Address : PairOfCopy(target) is var real and not 0 ? real : target;
            if(myDps.FirstOrDefault(m => m.Target == who && m.Hole == which && (who == self.Address || m.Bottom == bottom)) is { } going && going.Anal != anal) { going.Anal = anal; return; }
        }
        dpsAnalNext = anal && (which == 2 || DpsHand(which));
        DpsCommand(which, bottom);
        dpsAnalNext = false;
    }

    internal void DpsCommand(int which, bool bottom) {
        if(Objects.LocalPlayer is not { } self) return;
        // (being lined up: pressed again - stopped)
        if(lineUp != null) { CancelLineUp(); return; }
        if(!config.DpsOn) { config.DpsOn = true; Save(); }   // (used: on)
        if(NoFollowHere || Client.IsGPosing) { Say("[Slappy & Grabby] not in a duty, PvP or GPose."); return; }
        if(SelfLalafell) return;
        // (a hand: on yourself too - nobody targeted, or yourself)
        if(DpsHand(which) && (Targets.Target == null || Targets.Target.Address == self.Address)) {
            if(myDps.FirstOrDefault(m => m.Target == self.Address && m.Hole == which) is { } own) { DpsStop(own, "stopped."); return; }
            // (no shaft, but a pussy: fingered - HandDps.cs)
            if(!dpsAnalNext && !DpsChain(self.Address, out _) && Fingered(self.Address) != true) { Say("[Slappy & Grabby] your body has no shaft bones (it needs a body mod with them)."); return; }
            if(DpsSpotTaken(self.Address, which, self.Address, false, out var inHand)) { Say($"[Slappy & Grabby] your {DpsNames[which]} is already occupied by {Occupant(inHand)}."); return; }
            if(DpsShaftTaken(self.Address, which, out var handShaftBy)) { Say($"[Slappy & Grabby] yours is already taken by {Occupant(handShaftBy, true)}."); return; }
            lineUpAnal = dpsAnalNext;
            DpsBegin(self.Address, string.Empty, which, false);
            return;
        }
        if(Targets.Target is not { } target || target.Address == self.Address) { Say("[Slappy & Grabby] target who first."); return; }
        var who = PairOfCopy(target.Address) is var real and not 0 ? real : target.Address;
        // (the same again with them: that one stops - the rest go on)
        if(myDps.FirstOrDefault(m => m.Target == who && m.Hole == which && m.Bottom == bottom) is { } again) { DpsStop(again, "stopped."); return; }
        if(DrawnLalafell(who)) return;
        if(DpsWhyNot(self.Address, who, which, bottom, out var ident) is { } whyNot) { Say($"[Slappy & Grabby] {whyNot}"); return; }
        // (you're lined up with them first - SimpleHeels moves you: the shaft's bone on the spot's - then it starts)
        lineUpAnal = dpsAnalNext;
        LineUpThenDps(who, ident, which, bottom);
    }

    /// <summary>Why one with them can't start now, in words for the chat - or null, and <paramref name="ident"/> whose game
    /// is asked (empty: nobody's - a copy or an actor of yours, a pet drawn as a person).</summary>
    private string? DpsWhyNot(nint self, nint who, int which, bool bottom, out string ident) {
        ident = string.Empty;
        // (a spot takes one at a time: someone else's in it - not asked)
        if(DpsSpotTaken(bottom ? self : who, which, bottom ? who : self, bottom, out var inIt))
            return bottom ? $"your {DpsNames[which]} is already occupied by {Occupant(inIt)}." : $"{NameOf(who)}'s {DpsNames[which]} is already occupied.";
        // (your one shaft: one place at a time - someone else has it: not asked)
        if(!bottom && DpsShaftTaken(who, which, out var shaftBy)) return $"yours is already taken by {Occupant(shaftBy, true)}.";
        // (a hand on a woman with no shaft: fingering her - HandDps.cs; the mouth: no shaft there is a pussy to lick - Oral.cs)
        if(which != 2 && !bottom && !DpsChain(self, out _) && !(DpsHand(which) && (dpsAnalNext || Fingered(self) == true))) return "your body has no shaft bones to bend (it needs a body mod with them) - /slappy bot is theirs into yours.";
        if(which != 2 && bottom && !DpsChain(who, out _) && !(DpsHand(which) && (dpsAnalNext || Fingered(who) == true))) return $"{NameOf(who)}'s body has no shaft bones to bend - /slappy top is yours into theirs.";
        if(LocalOne(who) || IsHumanizedPet(who)) return null;   // (a pet drawn as a person: nobody to ask - on your screen only)
        if(IdentOf(who) is not { Length: > 0 } id) return "only your pairs (and your test copy).";
        ident = id;
        if(RemoteFor(who) is not { } remote) {
            if(PairUidHere(ident, out var why) is not { } uid) return $"can't with {NameOf(who)}: {why}";
            if(!remotes.ContainsKey(uid)) remotes[uid] = new RemotePlayer { Uid = uid };
            remote = remotes[uid];
        }
        return !bottom && TheirHole(remote, which) is not { Set: true } ? $"{NameOf(who)} has DPS off - or isn't on this version." : null;
    }

    /// <summary>One of yours (a top) that takes your shaft - not a mouth licking your pussy or anus, nor a hand fingering them.</summary>
    private bool TopUsesShaft(int hole, bool anal) {
        var me = Objects.LocalPlayer?.Address ?? 0;
        if(hole == 2) return !(anal || OralLickOf(me));
        if(DpsHand(hole)) return !(anal || FingeredInWords(me));
        return true;
    }

    /// <summary>A pair's "bottom" with you (you the top: yours into theirs) that takes your shaft - not your mouth on their
    /// anus, nor your hand fingering it.</summary>
    private bool PairTopUsesShaft(RemotePlayer remote, int hole) => TopUsesShaft(hole, remote.Dps.Anal.Contains((MyIdent(), hole, true)));

    /// <summary>The DPS itself, once you're lined up (or as you are).</summary>
    private void DpsBegin(nint who, string ident, int which, bool bottom, bool live = false) {
        var what = bottom ? $"{NameOf(who)}'s into your {DpsNames[which]}" : $"yours into {NameOf(who)}'s {DpsNames[which]}";
        var me = Objects.LocalPlayer?.Address ?? 0;
        var behind = lineUpAnal && (which == 2 || DpsHand(which));
        // (the mouth on one with no shaft: on their pussy)
        if(which == 2 && OralLickOf(bottom ? who : me)) what = bottom ? $"your mouth on {NameOf(who)}'s pussy" : $"{NameOf(who)}'s mouth on your pussy";
        // (a hand on a pussy: fingering)
        var fingers = DpsHand(which) && FingeredInWords(bottom ? who : me);
        if(fingers) what = bottom ? $"you finger {NameOf(who)} with your {DpsNames[which]}" : $"{NameOf(who)} fingers you with their {DpsNames[which]}";
        if(which == DpsTits) what = bottom ? $"{NameOf(who)}'s between your breasts" : $"yours between {NameOf(who)}'s breasts";
        if(lineUpAnal && which == 2) what = bottom ? $"your mouth on {NameOf(who)}'s anus" : $"{NameOf(who)}'s mouth on your anus";
        if(lineUpAnal && DpsHand(which)) what = bottom ? $"you finger {NameOf(who)}'s anus with your {DpsNames[which]}" : $"{NameOf(who)} fingers your anus with their {DpsNames[which]}";
        // (your one shaft: in one place - a new top ends the one before; one of yours taken by one at a time - a new
        // bottom in the same spot ends the one before)
        foreach(var old in myDps.ToArray()) {
            // (both hands at once - on one shaft, yours or theirs: the other hand goes on)
            if(DpsHand(which) && DpsHand(old.Hole) && old.Hole != which && old.Target == who && old.Bottom == bottom) continue;
            // (a mouth and a hand on the same one: both - a rimjob or a lick while fingering them, sucking while stroking it)
            if(old.Target == who && old.Bottom == bottom && ((which == 2 && DpsHand(old.Hole)) || (old.Hole == 2 && DpsHand(which)))) continue;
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
        Say(ident.Length == 0 ? $"[Slappy & Grabby] DPS: {what}{(who == testClone ? " (your copy)" : IsActor(who) ? " (your actor)" : string.Empty)}. /slappy stop ends it."
            : $"[Slappy & Grabby] DPS: {what} - they're asked first, unless they ticked DPS for you. /slappy stop ends it.");
        if(config.DpsAutoOpen) dpsWindow.IsOpen = true;
    }

    /// <summary>A DPS you started (yours into theirs, or theirs into yours as you asked).</summary>
    private MyDps? MyDpsOf(nint from, nint on, int which) {
        var me = SelfActor()?.Address ?? 0;
        return myDps.FirstOrDefault(m => m.Hole == which && (m.Bottom ? m.Target == from && on == me : m.Target == on && from == me));
    }

    internal bool CanSwitchDps(nint from, nint on, int which) => MyDpsOf(from, on, which) != null;

    /// <summary>One with nobody at the other end to agree or send theirs: a copy or an actor of yours - or a pet drawn as a
    /// person (Humanized.cs).</summary>
    private bool LocalOrPet(nint actor) => LocalOne(actor) || (ObjectAlive(actor) && IsHumanizedPet(actor));

    /// <summary>(The main window's spot dropdown) the same DPS, into another spot - right away: no lining up, the
    /// animations not started over, the SimpleHeels offset left as it is.</summary>
    internal void SwitchDps(nint from, nint on, int which, int hole) {
        if(hole is < 0 or > 5 || hole == which || MyDpsOf(from, on, which) is not { } m) return;
        var me = Objects.LocalPlayer?.Address ?? 0;
        // (your hand on yourself: into your other hand - nothing else of yours reaches)
        var own = m.Target == me;
        if(own && !DpsHand(hole)) { Say("[Slappy & Grabby] on yourself: only your hands."); return; }
        if(!own && !m.Bottom && !LocalOrPet(m.Target) && (RemoteFor(m.Target) is not { } switchTo || TheirHole(switchTo, hole) is not { Set: true })) {
            Say($"[Slappy & Grabby] {NameOf(m.Target)} has no {DpsNames[hole]} set up for DPS.");
            return;
        }
        // (from a hand on a pussy to a spot a shaft goes into: none to go in - the mouth licks one, Oral.cs)
        var giver = m.Bottom ? m.Target : me;
        if(!DpsHand(hole) && hole != 2 && (!DpsChain(giver, out _) || PenisModeOf(giver) == PenisNone)) {
            Say(giver == me ? "[Slappy & Grabby] your body has no penis showing to put in." : $"[Slappy & Grabby] {NameOf(giver)}'s body has no penis showing to put in.");
            return;
        }
        // (someone else's in that one - not one of your own bottoms: left where it is)
        if(DpsSpotTaken(m.Bottom ? me : m.Target, hole, m.Bottom ? m.Target : me, m.Bottom, out var inThere)) {
            Say(m.Bottom || own ? $"[Slappy & Grabby] your {DpsNames[hole]} is already occupied by {Occupant(inThere)}." : $"[Slappy & Grabby] {NameOf(m.Target)}'s {DpsNames[hole]} is already occupied.");
            return;
        }
        if(!m.Bottom && DpsShaftTaken(m.Target, hole, out var shaftThere)) { Say($"[Slappy & Grabby] yours is already taken by {Occupant(shaftThere, true)}."); return; }
        // (one of yours taken by one at a time: whoever was in that one already - out)
        if(m.Bottom) foreach(var old in myDps.ToArray()) if(old != m && old.Bottom && old.Hole == hole) DpsStop(old, string.Empty);
        if(own) foreach(var old in myDps.ToArray()) if(old != m && old.Target == me && old.Hole == hole) DpsStop(old, string.Empty);   // (both your hands: that one's this one now)
        // (your shaft: one place - from both their hands on it to somewhere else, the other hand lets go)
        if(!m.Bottom && !DpsHand(hole)) foreach(var old in myDps.ToArray()) if(old != m && !old.Bottom) DpsStop(old, string.Empty);
        if(hole == 2 && m.Bottom) Targets.Target = null;   // (in your mouth: no target turning your head)
        if(linedUpFor is { } lined && lined.Partner == m.Target && lined.Which == m.Hole && lined.Bottom == m.Bottom) linedUpFor = (lined.Partner, hole, lined.Bottom);
        m.Hole = hole;
    }

    /// <summary>The real pair, for a pair's copy walking with you - anyone else as they are.</summary>
    private nint RealActor(nint actor) => PairOfCopy(actor) is var real and not 0 ? real : actor;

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
            return !mineThere || RemoteFor(who) is { } theirs && theirs.Dps.Links.Contains((MyIdent(), which, false));
        }
        on = RealActor(on);
        foreach(var (from, at, spot, _) in dpsNow)
            if(spot == which && RealActor(at) == on && RealActor(from) != giver) { holder = from; return true; }
        return false;
    }

    /// <summary>Your shaft is somewhere other than <paramref name="receiver"/>'s <paramref name="hole"/> (as last worked
    /// out) - not one of your own tops a new one of yours ends, unless their own ask for it is in there too.
    /// <paramref name="holder"/>: whose (0: someone out of sight).</summary>
    private bool DpsShaftTaken(nint receiver, int hole, out nint holder) {
        receiver = RealActor(receiver);
        var mine = MyIdent();
        foreach(var (key, who) in dpsHeld) {
            if(key > DpsShaft || ShaftFits(key, who, receiver, hole)) continue;
            if(myDps.Any(m => !m.Bottom && m.Target == who) && !(RemoteFor(who) is { } theirs && theirs.Dps.Links.Any(l => l.To == mine && l.Bottom))) continue;
            holder = who;
            return true;
        }
        holder = 0;
        return false;
    }

    /// <summary>(The holders' map) a shaft key's entry fits yours going into <paramref name="receiver"/>'s
    /// <paramref name="hole"/>: the same place - or their other hand (both hands on one shaft) - or between two people's
    /// breasts at once (Tits.cs).</summary>
    internal static bool ShaftFits(int key, nint who, nint receiver, int hole) {
        var at = DpsShaft - key;
        return (at == DpsTits && hole == DpsTits) || who == receiver && (at == hole || DpsHand(at) && DpsHand(hole));
    }

    /// <summary>Your shaft's somewhere (as <paramref name="held"/> has it) it can't be along with
    /// <paramref name="receiver"/>'s <paramref name="hole"/>. <paramref name="holder"/>: whose (0: someone out of sight).</summary>
    internal static bool DpsShaftElsewhere(Dictionary<int, nint> held, nint receiver, int hole, out nint holder) {
        foreach(var (key, who) in held)
            if(key <= DpsShaft && !ShaftFits(key, who, receiver, hole)) { holder = who; return true; }
        holder = 0;
        return false;
    }

    /// <summary>Who's in a spot of yours (or has your shaft), for saying so.</summary>
    private string Occupant(nint who, bool shaft = false) =>
        who == 0 ? "someone" : who == (Objects.LocalPlayer?.Address ?? 0) ? (shaft ? "your own hand" : "your own") : NameOf(who);

    /// <summary>Anything of this side's is with that one.</summary>
    private static bool DpsLinked(DpsSide side, string with) {
        foreach(var link in side.Links) if(link.To == with) return true;
        return false;
    }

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

    /// <summary>How far in it is now (m) - where that's known.</summary>
    internal float? DpsInsideNow(nint from, nint on, int which) {
        if(which == 2) return mouthStates.TryGetValue(on, out var m) && m.LastIn >= 0 ? m.LastIn : null;
        return holeStates.TryGetValue((on, which), out var h) ? h.Inside : null;
    }

    /// <summary>One going on with you ended: yours stopped - or theirs told no for a while (their game ends it).</summary>
    internal void DpsEnd(nint from, nint on, int which) {
        // (one of a scene's - GPose's, or with your own actors: off its list)
        if(SceneMode && dpsPose.RemoveAll(p => p.Giver == from && p.Receiver == on && p.Hole == which) > 0) return;
        var me = SelfActor()?.Address ?? 0;
        var other = from == me ? on : from;
        var bottom = on == me;
        // (your own hand on your own: whichever way it was started)
        if(from == me && on == me) {
            if(myDps.FirstOrDefault(m => m.Target == me && m.Hole == which) is { } own) DpsStop(own, "stopped.");
            return;
        }
        if(myDps.FirstOrDefault(m => (m.Target == other || PairOfCopy(other) == m.Target) && m.Hole == which && m.Bottom == bottom) is { } mine) { DpsStop(mine, "stopped."); return; }
        if(RemoteFor(other) is { } remote) {
            dpsDenied[remote.Uid] = DateTime.UtcNow.AddSeconds(DpsEndHoldSeconds);
            dpsEndedSoft.Add(remote.Uid);
            dpsOnce.Remove(remote.Uid);
            Say("[Slappy & Grabby] DPS stopped.");
        }
    }

    /// <summary>All of yours over (said once).</summary>
    internal void DpsStop(string why) {
        if(myDps.Count == 0) return;
        myDps.Clear();
        if(why.Length > 0) Say($"[Slappy & Grabby] DPS {why}");
    }

    /// <summary>All of it over (/slappy stop, let go of all): yours - and whoever has theirs going with you is told no
    /// for a while (their game ends it).</summary>
    internal void DpsStopAll() {
        var any = myDps.Count > 0 || lineUp != null || ToyMotionOn || dpsLiveAsks.Count > 0;
        dpsLiveAsks.Clear();   // (an animation's you haven't answered: not asked any more)
        toyMotionLatched = false;   // (the Toybox: yours stops going - it stays in your hand)
        CancelLineUp(false);   // (being lined up for one: it doesn't start after all)
        if(grabTitsOf != 0) StopGrabTits("stopped.");   // (Grab Tits too)
        DpsStop(string.Empty);
        var mine = MyIdent();
        foreach(var remote in remotes.Values) {
            // (their DPS with you - or their toy in you)
            var toy = ToyInMe(remote, mine);
            if(!toy && !remote.Dps.Links.Any(l => l.To == mine)) continue;
            if(toy) toyOnce.Remove(remote.Uid);
            dpsDenied[remote.Uid] = DateTime.UtcNow.AddSeconds(DpsEndHoldSeconds);
            dpsEndedSoft.Add(remote.Uid);
            dpsOnce.Remove(remote.Uid);
            any = true;
        }
        if(any) Say("[Slappy & Grabby] DPS stopped.");
        // (the toy remotes too: yours on someone, and a pair's on you - else their next level sets your toys going again)
        if(remoteSession != null) RemoteStop("stopped.");
        foreach(var (uid, side) in remoteToySides) if(side.To == mine && mine.Length > 0) RemoteToyEndFor(uid);
    }

    // ---------------------------------------------------------------- every frame (UI)

    private void UpdateDps() {
        var now = clock.Elapsed.TotalSeconds;
        if(Objects.LocalPlayer is not { } self) { dpsNow = Array.Empty<(nint, nint, int, DpsHole)>(); dpsAsking = string.Empty; dpsHeld.Clear(); return; }
        var mine = MyIdent();
        using var lent3 = Spare.List(out List<(nint, nint, int, DpsHole)> active);
        using var lent4 = Spare.Set(out HashSet<(nint From, nint On, int Which)> analNow);
        // (a Lalafell: none of it at all - no spots, no markers, nobody's into theirs or theirs into anybody's)
        var small = SelfLalafell;
        if(small) dpsPicking = -1;
        var off = !config.DpsOn || NoFollowHere || Client.IsGPosing;
        // (GPose: not over - left as it is for the pair, shown there on the actors (GposeScene.cs), and going on after)
        if((!config.DpsOn || NoFollowHere || small) && myDps.Count > 0) DpsStop("stopped.");
        // each of your spots takes one at a time, and your shaft goes one place: whoever's in keeps it - a pair's already
        // in (said yes to, even out of sight a moment), then yours already in (gone a moment or not); one new is turned away
        using var lent5 = Spare.Map(out Dictionary<int, nint> occupied);
        if(!off && !small) {
            foreach(var remote in remotes.Values) {
                // (not said yes to - in sight or not: not in with you, so back again it's new)
                if(!DpsAccepted(remote.Uid)) { remote.Dps.Said.Clear(); continue; }
                if(remote.Owner != 0 && DrawnLalafell(remote.Owner)) continue;
                // (yours into theirs: only while their spot's set up - DPS off there, nothing of yours is in it)
                foreach(var (to, hole, bottom) in remote.Dps.Links)
                    if(to == mine && remote.Dps.Said.Contains(DpsSide.SaidAs(hole, bottom)) && (!bottom || TheirHole(remote, hole) is { Set: true } && PairTopUsesShaft(remote, hole)))
                        occupied.TryAdd(bottom ? ShaftKey(hole) : hole, RealActor(remote.Owner));
            }
            foreach(var m in myDps)
                if(m.Held == m.Hole) {
                    if(m.Bottom || m.Target == self.Address) occupied.TryAdd(m.Hole, m.Target);
                    if(!m.Bottom && TopUsesShaft(m.Hole, m.Anal) && (RemoteFor(m.Target) is not { } topTo || TheirHole(topTo, m.Hole) is { Set: true })) occupied.TryAdd(ShaftKey(m.Hole), m.Target);
                }
        }

        // yours: gone, too far for a moment, or ended by them - over
        using var lent6 = Spare.List(myDps, out var mineNow);
        foreach(var m in mineNow) {
            // (drawn as a Lalafell or a child since - them or you: over)
            if(ObjectAlive(m.Target) && LalaGuard(m.Target)) { DpsStop(m, "stopped."); continue; }
            var pet = !LocalOne(m.Target) && LocalOrPet(m.Target);
            var local = pet || LocalOne(m.Target);
            if(local || m.Target == self.Address) { if(!ObjectAlive(m.Target)) { DpsStop(m, "stopped - they're gone."); continue; } }
            else if(!ObjectAlive(m.Target) || RemoteFor(m.Target) == null) {
                // (gone for a moment: paused - only gone a while is it over)
                if(m.GoneSince < 0) m.GoneSince = now;
                else if(now - m.GoneSince > DpsGraceSeconds) DpsStop(m, "stopped - they're gone.");
                continue;
            }
            m.GoneSince = -1;
            if(Root(self.Address, out var here, out _, out _) && Root(m.Target, out var there, out _, out _)) {
                if(Vector3.Distance(here, there) > 5f) { if(m.FarSince < 0) m.FarSince = now; else if(now - m.FarSince > 0.6) { DpsStop(m, "stopped - too far apart."); continue; } }
                else m.FarSince = -1;
            }
            if(off) continue;
            var countWas = active.Count;
            void MarkMine() { if(m.Anal && active.Count > countWas) analNow.Add((active[^1].Item1, active[^1].Item2, m.Hole)); }
            // (into your spot, or yours into theirs - someone else in it, or with yours, first: over)
            if((m.Target == self.Address || m.Target == testClone || pet) && !DpsHoldOrStop(occupied, m, self.Address)) continue;
            if(m.Target == self.Address) active.Add((self.Address, self.Address, m.Hole, MyHole(m.Hole)));
            else if(local) active.Add(m.Bottom ? (m.Target, self.Address, m.Hole, MyHole(m.Hole)) : (self.Address, m.Target, m.Hole, DpsHoleFor(m.Target, m.Hole)));
            MarkMine();
            if(m.Target == self.Address || local) continue;
            if(RemoteFor(m.Target) is { } theirs) {
                // (they've turned it away: another's in that spot of theirs - or has theirs)
                if(theirs.Dps.Taken.Contains((mine, m.Hole, m.Bottom))) {
                    DpsStop(m, m.Bottom ? $"- {NameOf(m.Target)}'s is already taken." : $"- {NameOf(m.Target)}'s {DpsNames[m.Hole]} is already occupied.");
                    continue;
                }
                // (not said yes to: told no - or no answer for a while; the ask's over, not asked again and again)
                var yes = theirs.Dps.Accepts.Contains(mine) && !theirs.Dps.Waits.Contains((mine, m.Hole, m.Bottom));
                if(!m.WasOn && !yes) {
                    if(theirs.Dps.Denies.Contains(mine)) { DpsStop(m, $"- {NameOf(m.Target)} said no."); continue; }
                    if(m.AskedAt >= 0 && now - m.AskedAt > 40) { DpsStop(m, $"- no answer from {NameOf(m.Target)}."); continue; }
                }
                if(yes) {
                    // (theirs into your spot, or yours into theirs - someone else in it, or with yours, first: over; theirs
                    // not set up - DPS off there: nothing of yours in it, nothing held)
                    var theirSpot = m.Bottom ? null : TheirHole(theirs, m.Hole);
                    if((m.Bottom || theirSpot is { Set: true }) && !DpsHoldOrStop(occupied, m, self.Address)) continue;
                    m.WasOn = true;
                    if(m.Bottom) active.Add((theirs.Owner, self.Address, m.Hole, MyHole(m.Hole)));
                    else if(theirSpot is { Set: true } hole) active.Add((self.Address, theirs.Owner, m.Hole, hole));
                    MarkMine();
                    m.LostSince = -1;
                } else if(m.WasOn) {
                    // (they said no: over now - their yes only missing for a moment: not yet)
                    if(theirs.Dps.Denies.Contains(mine)) DpsStop(m, "stopped - they ended it.");
                    else if(m.LostSince < 0) m.LostSince = now;
                    else if(now - m.LostSince > DpsGraceSeconds) DpsStop(m, "stopped - they ended it.");
                }
            }
        }

        // the pairs': each one's with you (if you said yes) or with another pair (if that one did)
        // (ones you ended: their game's dropped it - the no's over, they can start one again right away)
        if(dpsEndedSoft.Count > 0)
            foreach(var uid in dpsEndedSoft) {
                var still = remotes.TryGetValue(uid, out var r) && DpsLinked(r.Dps, mine);
                var held = dpsDenied.TryGetValue(uid, out var till) && till > DateTime.UtcNow;
                if(!still || !held) { if(!still) dpsDenied.Remove(uid); dpsEndedSoft.Remove(uid); }
            }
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
                        // asked; DpsState tells them)
                        if(DpsTurnedAway(occupied, remote, hole, bottom)) continue;
                        if(!DpsAcceptedFor(remote, hole, bottom)) {
                            if(!(dpsDenied.TryGetValue(remote.Uid, out var until) && until > DateTime.UtcNow) && (asking.Length == 0 || (remote.Uid == dpsAsking && asking != dpsAsking))) { asking = remote.Uid; askingHole = hole; askingBottom = bottom; }
                            continue;
                        }
                        // (their "top": theirs into yours; their "bottom": yours into theirs)
                        if(!bottom) { active.Add((remote.Owner, self.Address, hole, MyHole(hole))); occupied.TryAdd(hole, RealActor(remote.Owner)); }
                        else if(TheirHole(remote, hole) is { Set: true } into) { active.Add((self.Address, remote.Owner, hole, into)); if(PairTopUsesShaft(remote, hole)) occupied.TryAdd(ShaftKey(hole), RealActor(remote.Owner)); }
                        else continue;
                        if(d.Anal.Contains((to, hole, bottom))) analNow.Add((active[^1].Item1, active[^1].Item2, hole));
                        if(d.Said.Add(DpsSide.SaidAs(hole, bottom))) {
                            // (the mouth, a hand on the butthole)
                            if(d.Anal.Contains((to, hole, bottom)) && hole == 2)
                                Say(bottom ? $"[Slappy & Grabby] DPS: {NameOf(remote.Owner)} has their mouth on your anus. /slappy stop ends it."
                                    : $"[Slappy & Grabby] DPS: your mouth is on {NameOf(remote.Owner)}'s anus. /slappy stop ends it.");
                            else if(d.Anal.Contains((to, hole, bottom)) && DpsHand(hole))
                                Say(bottom ? $"[Slappy & Grabby] DPS: {NameOf(remote.Owner)} is fingering your anus with their {DpsNames[hole]}. /slappy stop ends it."
                                    : $"[Slappy & Grabby] DPS: you're fingering {NameOf(remote.Owner)}'s anus with your {DpsNames[hole]}. /slappy stop ends it.");
                            // (the mouth, and the shaft's side has none: on a pussy)
                            else if(hole == 2 && OralLickOf(bottom ? self.Address : remote.Owner))
                                Say(bottom ? $"[Slappy & Grabby] DPS: {NameOf(remote.Owner)} has their mouth on your pussy. /slappy stop ends it."
                                    : $"[Slappy & Grabby] DPS: your mouth is on {NameOf(remote.Owner)}'s pussy. /slappy stop ends it.");
                            // (a hand on a pussy: fingering - you, or them)
                            else if(DpsHand(hole) && FingeredInWords(bottom ? self.Address : remote.Owner))
                                Say(bottom ? $"[Slappy & Grabby] DPS: {NameOf(remote.Owner)} is fingering you with their {DpsNames[hole]}. /slappy stop ends it."
                                    : $"[Slappy & Grabby] DPS: you're fingering {NameOf(remote.Owner)} with your {DpsNames[hole]}. /slappy stop ends it.");
                            else if(hole == DpsTits)
                                Say(bottom ? $"[Slappy & Grabby] DPS: {NameOf(remote.Owner)} has yours between their breasts. /slappy stop ends it."
                                    : $"[Slappy & Grabby] DPS: {NameOf(remote.Owner)}'s is between your breasts. /slappy stop ends it.");
                            else Say(bottom ? $"[Slappy & Grabby] DPS: {NameOf(remote.Owner)} has yours going into their {DpsNames[hole]}. /slappy stop ends it."
                                : $"[Slappy & Grabby] DPS: {NameOf(remote.Owner)}'s is going into your {DpsNames[hole]}. /slappy stop ends it.");
                        }
                        continue;
                    }
                    if(!byIdent.TryGetValue(to, out var onWhom) || onWhom == 0 || DrawnLalafell(onWhom)) continue;
                    if(RemoteFor(onWhom) is not { } other || other == remote || IdentOf(remote.Owner) is not { Length: > 0 } fromIdent || !other.Dps.Accepts.Contains(fromIdent) || other.Dps.Waits.Contains((fromIdent, hole, bottom))) continue;
                    var otherWas = active.Count;
                    if(!bottom) { if(!other.Dps.Taken.Contains((fromIdent, hole, false)) && TheirHole(other, hole) is { Set: true } theirHole) active.Add((remote.Owner, other.Owner, hole, theirHole)); }
                    else if(!other.Dps.Taken.Contains((fromIdent, hole, true)) && TheirHole(remote, hole) is { Set: true } ownHole) active.Add((other.Owner, remote.Owner, hole, ownHole));
                    if(active.Count > otherWas && d.Anal.Contains((to, hole, bottom))) analNow.Add((active[^1].Item1, active[^1].Item2, hole));
                }
                // (what's no longer going with you: told again if it starts again)
                if(d.Said.Count > 0) DpsSaidStill(d, mine);
            }
        // GPose: who's posed into whom there (picked in the DPS tab) - on your screen only, as all of GPose is
        // (...and out of it, between you and actors of your own - the actors' panel's Scene)
        HashSet<(nint, nint, int)>? fingerNow = null;
        if(!SceneMode) { if(dpsPose.Count > 0) dpsPose.Clear(); }
        else if(config.DpsOn)
            for(var i = dpsPose.Count - 1; i >= 0; i--) {
                var (giver, receiver, spot) = dpsPose[i];
                if(!ObjectAlive(giver) || !ObjectAlive(receiver)) { dpsPose.RemoveAt(i); continue; }
                if(DrawnLalafell(giver) || DrawnLalafell(receiver)) continue;
                active.Add((giver, receiver, spot, DpsHoleFor(receiver, spot)));
                // (a posed hand said to finger: the butthole - or her pussy, whatever the body has)
                if(dpsPoseKinds.Count > 0 && dpsPoseKinds.TryGetValue((giver, receiver, spot), out var kind)) {
                    if(kind == 2) analNow.Add((giver, receiver, spot));
                    else if(kind == 1) (fingerNow ??= new()).Add((giver, receiver, spot));
                }
            }
        if(dpsPoseKinds.Count > 0) foreach(var key in dpsPoseKinds.Keys.ToList()) if(!dpsPose.Contains(key)) dpsPoseKinds.Remove(key);
        DpsPoseByIpcPrune();   // (whatever's left GPose's list - gone, taken off, cleared: no longer the other plugin's)
        // (the same one twice - both sides started it: once)
        using var lentOnce = Spare.List(out List<(nint, nint, int, DpsHole)> once);
        foreach(var one in active) if(!once.Contains(one)) once.Add(one);
        dpsNow = Spare.Same(dpsNow, once);
        dpsAnal = Spare.Same(dpsAnal, analNow);
        dpsFinger = fingerNow ?? dpsFingerNone;
        TitsLeadsFind();
        if(!Client.IsGPosing) { dpsBeforeGpose = dpsNow; dpsAnalBeforeGpose = dpsAnal; }   // (what's going, should GPose come next - GposeScene.cs)
        DpsWindowFollow(self.Address);
        foreach(var (shaft, on, which, _) in active) { DpsLearnTip(shaft); DpsMeasureAfter(shaft); if(which == 2) MouthRoomNote(on); }
        DpsLogTick();
        SoftLogTick();
        using var lentGoing = Spare.Set(out HashSet<nint> going);
        foreach(var (shaft, _, _, _) in active) going.Add(shaft);
        foreach(var key in dpsLeft.Keys) if(!going.Contains(key)) { dpsLeft.Remove(key); dpsAfter.Remove(key); dpsAcrossAfter.Remove(key); }
        foreach(var key in dpsWeight.Keys) if(!going.Contains(key)) dpsWeight.Remove(key);
        // (whoever stopped asking: their "once" is used up)
        foreach(var uid in dpsOnce) if(!OnceOn('d', uid, remotes.TryGetValue(uid, out var r) && DpsLinked(r.Dps, mine))) dpsOnce.Remove(uid);
        if(dpsOnceFor.Count > 0) dpsOnceFor.RemoveWhere(d => !dpsOnce.Contains(d.Uid));

        dpsAsking = asking;
        dpsHeld = Spare.Same(dpsHeld, occupied);
        dpsAskingHole = askingHole;
        dpsAskingBottom = askingBottom;
        if(dpsAsking.Length > 0) DrawDpsPrompt();
        if(dpsLiveAsks.Count > 0) UpdateDpsLiveAsks();
        // (your spots' markers: only while their settings are open in the DPS tab - or one's being clicked)
        var show = small ? 0 : dpsShowMask | (dpsPicking is >= 0 and <= 2 ? 1 << dpsPicking : 0);
        dpsShowMask = 0;
        if(show != 0) DrawDpsMarkers(SceneMode ? HoleActor : self.Address, show, SceneMode ? EditingSettings : config);
    }

    /// <summary>A pair allowed to do DPS things to you - milk you by hand, bring you to climax by Grab Tits: their
    /// DPS allowed (always, or by default), or a DPS between you two going now (said yes to).</summary>
    private bool DpsOkFrom(RemotePlayer remote) {
        if(outColdMe) return false;   // (passed out: none of it - RpPassOut.cs)
        if(remote.Owner == 0 || SelfActor() is not { } self) return false;
        if(dpsDenied.TryGetValue(remote.Uid, out var until) && until > DateTime.UtcNow) return false;
        foreach(var (from, on, _, _) in dpsNow)
            if((from == remote.Owner && on == self.Address) || (from == self.Address && on == remote.Owner)) return true;
        foreach(var p in config.SyncPairs) if(p.Uid == remote.Uid) return p.DpsOk;
        return AutoPrefForUid(remote.Uid)?.DpsOk ?? config.DefDpsOk;
    }

    private bool DpsAccepted(string uid) {
        if(outColdMe) return false;
        if(dpsDenied.TryGetValue(uid, out var until) && until > DateTime.UtcNow) return false;   // (said no / stopped it: for a while)
        if(dpsOnce.Contains(uid)) return true;
        foreach(var p in config.SyncPairs) if(p.Uid == uid) return p.DpsOk;
        return AutoPrefForUid(uid)?.DpsOk ?? config.DefDpsOk;
    }

    private void DrawDpsPrompt() {
        if(!remotes.TryGetValue(dpsAsking, out var remote) || remote.Owner == 0) return;
        var name = NameOf(remote.Owner);
        if(outColdMe || config.AutoDenyDps && !config.DefDpsOk) { dpsDenied[dpsAsking] = DateTime.UtcNow.AddSeconds(20); return; }
        string message;
        var spotName = DpsNames[Math.Clamp(dpsAskingHole, 0, DpsNames.Length - 1)];
        // (the mouth, a hand on the butthole)
        var askedBehind = remote.Dps.Anal.Contains((MyIdent(), dpsAskingHole, dpsAskingBottom));
        if(askedBehind && dpsAskingHole == 2)
            message = dpsAskingBottom ? "wants their mouth on your anus." : "wants your mouth on their anus.";
        else if(askedBehind && DpsHand(dpsAskingHole))
            message = dpsAskingBottom ? $"wants to finger your anus with their {spotName}." : $"wants you to finger their anus with your {spotName}.";
        // (the mouth, and the shaft's side has none: a pussy - yours if they want yours, theirs if they want theirs in)
        else if(dpsAskingHole == 2 && OralLickOf(dpsAskingBottom ? Objects.LocalPlayer?.Address ?? 0 : remote.Owner))
            message = dpsAskingBottom ? "wants to go down on you." : "wants your mouth on their pussy.";
        // (a hand on a pussy: fingering - you, or them)
        else if(DpsHand(dpsAskingHole) && FingeredInWords(dpsAskingBottom ? (SelfActor()?.Address ?? 0) : remote.Owner))
            message = dpsAskingBottom ? $"wants to finger you with their {spotName}." : $"wants you to finger them with your {spotName}.";
        else message = dpsAskingBottom ? $"wants yours in their {spotName}." : $"wants to put theirs in your {spotName}.";
        var answer = ConsentPrompt("dps", remote, name, message);
        if(answer == ConsentChoice.Always) DpsAlways(dpsAsking, name);
        // (Always, and nowhere to keep it: this once - to what was asked)
        if(answer == ConsentChoice.Once || answer == ConsentChoice.Always && dpsOnce.Contains(dpsAsking)) { dpsOnce.Add(dpsAsking); dpsOnceFor.Add((dpsAsking, DpsAskKey(remote, dpsAskingHole, dpsAskingBottom), dpsAskingBottom)); }
        if(answer == ConsentChoice.Deny) dpsDenied[dpsAsking] = DateTime.UtcNow.AddSeconds(20);
    }

    /// <summary>(Always Accept) their DPS allowed from now on.</summary>
    private void DpsAlways(string uid, string name) {
        if(config.SyncPairs.FirstOrDefault(p => p.Uid == uid) is { } pair) pair.DpsOk = true;
        else if(AutoPrefMakeForUid(uid, name) is { } auto) { auto.DpsOk = true; auto.Own |= OwnDps; }
        else dpsOnce.Add(uid);
        Save();
    }

    // ---------------------------------------------------------------- sync

    private string DpsState() {
        var text = new StringBuilder();
        if(config.DpsOn && !SelfLalafell && config.DpsHoles is { Length: 3 } holes && holes.Any(h => h is { Set: true })) {
            text.Append(",\"dph\":[");
            for(var i = 0; i < 3; i++) {
                if(i > 0) text.Append(',');
                var h = holes[i];
                if(h is not { Set: true }) { text.Append('0'); continue; }
                text.Append('[').Append(F(h.At.X)).Append(',').Append(F(h.At.Y)).Append(',').Append(F(h.At.Z)).Append(',')
                    .Append(F(h.Way.X)).Append(',').Append(F(h.Way.Y)).Append(',').Append(F(h.Way.Z)).Append(',')
                    .Append(F(h.InOut)).Append(',').Append(F(h.Tilt)).Append(',').Append(F(h.Turn)).Append(',')
                    .Append(F(h.Inside.X)).Append(',').Append(F(h.Inside.Y)).Append(',').Append(F(h.Inside.Z)).Append(',')
                    .Append(F(h.MidAlong)).Append(',').Append(F(h.Mid.X)).Append(',').Append(F(h.Mid.Y)).Append(',').Append(F(h.Mid.Z)).Append(']');
            }
            text.Append(']');
        }
        // (each spot's start nudged - on its own, so a pair on an older version still takes the rest)
        if(config.DpsOn && !SelfLalafell && config.DpsHoles is { Length: 3 } nudged && nudged.Any(h => h is { Set: true } && h.StartBy != Vector3.Zero)) {
            text.Append(",\"dps2\":[");
            for(var i = 0; i < 3; i++) {
                var by = nudged[i] is { Set: true } h ? h.StartBy : Vector3.Zero;
                text.Append(i > 0 ? ",[" : "[").Append(F(by.X)).Append(',').Append(F(by.Y)).Append(',').Append(F(by.Z)).Append(']');
            }
            text.Append(']');
        }
        // (yours going: the first as it always went - and all of them, for those on this version)
        var links = myDps.Where(m => m.To.Length > 0).ToList();
        if(links.Count > 0) {
            text.Append(",\"dp\":[\"").Append(links[0].To).Append("\",").Append(links[0].Hole).Append(',').Append(links[0].Bottom ? 1 : 0).Append(']');
            text.Append(",\"dpm\":[");
            for(var i = 0; i < links.Count; i++) text.Append(i > 0 ? ",[\"" : "[\"").Append(links[i].To).Append("\",").Append(links[i].Hole).Append(',').Append(links[i].Bottom ? 1 : 0).Append(']');
            text.Append(']');
            // (of those: on the butthole - on its own, so a pair on an older version still takes the rest)
            var analFirst = true;
            foreach(var m in links.Where(m => m.Anal)) {
                text.Append(analFirst ? ",\"dpa\":[[\"" : ",[\"").Append(m.To).Append("\",").Append(m.Hole).Append(',').Append(m.Bottom ? 1 : 0).Append(']');
                analFirst = false;
            }
            if(!analFirst) text.Append(']');
        }
        // (pairs' links with you someone else is in the way of - in that spot of yours, or with your shaft: turned away,
        // their game ends it, saying so; with nothing else of theirs going with you, told no as well - a game on an older
        // version ends the ask)
        var me = MyIdent();
        var away = new StringBuilder();
        var allAway = new HashSet<string>();
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || IdentOf(remote.Owner) is not { Length: > 0 } awayIdent) continue;
            var withYou = 0;
            var turned = 0;
            foreach(var (to, hole, bottom) in remote.Dps.Links) {
                if(to != me) continue;
                withYou++;
                if(!DpsTurnedAway(dpsHeld, remote, hole, bottom)) continue;
                turned++;
                away.Append(away.Length == 0 ? "[\"" : ",[\"").Append(awayIdent).Append("\",").Append(hole).Append(bottom ? ",1]" : "]");
            }
            if(turned > 0 && turned == withYou) allAway.Add(remote.Uid);
        }
        // (whom you've just said no to - or turned away: their game ends the ask)
        var firstNo = true;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || !remote.Dps.Links.Any(l => l.To == MyIdent())) continue;
            if(!(dpsDenied.TryGetValue(remote.Uid, out var noTill) && noTill > DateTime.UtcNow) && !allAway.Contains(remote.Uid)) continue;
            if(IdentOf(remote.Owner) is not { Length: > 0 } noIdent) continue;
            text.Append(firstNo ? ",\"dpn\":[\"" : ",\"").Append(noIdent).Append('"');
            firstNo = false;
        }
        if(!firstNo) text.Append(']');
        // (whom you've said yes to, of those asking now)
        var first = true;
        var waits = new StringBuilder();
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || !remote.Dps.Links.Any(l => l.To == MyIdent() && DpsAcceptedFor(remote, l.Hole, l.Bottom)) || allAway.Contains(remote.Uid)) continue;
            if(IdentOf(remote.Owner) is not { Length: > 0 } ident) continue;
            // (...and what of theirs you're still being asked about)
            foreach(var (to, hole, bottom) in remote.Dps.Links)
                if(to == MyIdent() && !DpsAcceptedFor(remote, hole, bottom)) waits.Append(waits.Length == 0 ? "[\"" : ",[\"").Append(ident).Append("\",").Append(hole).Append(bottom ? ",1]" : "]");
            text.Append(first ? ",\"dpk\":[\"" : ",\"").Append(ident).Append('"');
            first = false;
        }
        if(!first) text.Append(']');
        if(waits.Length > 0) text.Append(",\"dpw\":[").Append(waits).Append(']');
        if(away.Length > 0) text.Append(",\"dpt\":[").Append(away).Append(']');
        return text.ToString();
    }

    private void ReceiveDps(RemotePlayer remote, JsonElement d) {
        var side = remote.Dps;
        side.Links.Clear();
        side.Accepts.Clear();
        side.Denies.Clear();
        side.Taken.Clear();
        side.Waits.Clear();
        for(var i = 0; i < 3; i++) side.Holes[i] = null;
        if(d.TryGetProperty("dph", out var holes) && holes.ValueKind == JsonValueKind.Array && holes.GetArrayLength() == 3)
            for(var i = 0; i < 3; i++) {
                var h = holes[i];
                if(h.ValueKind != JsonValueKind.Array || h.GetArrayLength() != 16 || Vec(h, 0, 16) is not { } at || Vec(h, 3, 16) is not { } way || Vec(h, 9, 16) is not { } insideBy ||
                   Vec(h, 13, 16) is not { } midBy || Finite(h[12]) is not { } midAlong) continue;
                if(Finite(h[6]) is not { } inOut || Finite(h[7]) is not { } tilt || Finite(h[8]) is not { } turn) continue;
                // (every number from a pair: in range, or the spot isn't taken)
                if(at.Length() > 1.5f || way.LengthSquared() < 0.25f || way.LengthSquared() > 4f) continue;
                side.Holes[i] = new DpsHole { Set = true, At = at, Way = Vector3.Normalize(way), InOut = Math.Clamp(inOut, -0.1f, 0.1f), Tilt = Math.Clamp(tilt, -60f, 60f), Turn = Math.Clamp(turn, -60f, 60f),
                    Inside = Vector3.Clamp(insideBy, new Vector3(-0.3f), new Vector3(0.3f)),
                    MidAlong = Math.Clamp(midAlong, 0.05f, 0.95f), Mid = Vector3.Clamp(midBy, new Vector3(-0.3f), new Vector3(0.3f)) };
            }
        if(d.TryGetProperty("dps2", out var starts) && starts.ValueKind == JsonValueKind.Array && starts.GetArrayLength() == 3)
            for(var i = 0; i < 3; i++)
                if(side.Holes[i] is { } h && starts[i].ValueKind == JsonValueKind.Array && starts[i].GetArrayLength() == 3 && Vec(starts[i], 0, 3) is { } by)
                    h.StartBy = Vector3.Clamp(by, new Vector3(-0.1f), new Vector3(0.1f));
        static bool Link(JsonElement dp, out (string To, int Hole, bool Bottom) link) {
            link = default;
            if(dp.ValueKind != JsonValueKind.Array || dp.GetArrayLength() is not (2 or 3) || dp[0].ValueKind != JsonValueKind.String ||
               dp[1].ValueKind != JsonValueKind.Number || !dp[1].TryGetInt32(out var which) || which is < 0 or > 5 || dp[0].GetString() is not { Length: > 0 and <= 96 } to) return false;
            link = (to, which, dp.GetArrayLength() == 3 && dp[2].ValueKind == JsonValueKind.Number && dp[2].TryGetInt32(out var role) && role == 1);
            return true;
        }
        if(d.TryGetProperty("dpm", out var many) && many.ValueKind == JsonValueKind.Array) {
            foreach(var one in many.EnumerateArray()) if(side.Links.Count < 6 && Link(one, out var link) && !side.Links.Contains(link)) side.Links.Add(link);
        } else if(d.TryGetProperty("dp", out var dp) && Link(dp, out var link)) side.Links.Add(link);
        side.Anal.Clear();
        if(d.TryGetProperty("dpa", out var anal) && anal.ValueKind == JsonValueKind.Array)
            foreach(var one in anal.EnumerateArray()) if(side.Anal.Count < 6 && Link(one, out var analLink) && side.Links.Contains(analLink)) side.Anal.Add(analLink);
        if(!side.Links.Any(l => l.To == MyIdent())) side.Said.Clear();
        if(d.TryGetProperty("dpn", out var no) && no.ValueKind == JsonValueKind.Array)
            foreach(var one in no.EnumerateArray())
                if(one.ValueKind == JsonValueKind.String && one.GetString() is { Length: > 0 and <= 96 } ident && side.Denies.Count < 8) side.Denies.Add(ident);
        if(d.TryGetProperty("dpk", out var ok) && ok.ValueKind == JsonValueKind.Array)
            foreach(var one in ok.EnumerateArray())
                if(one.ValueKind == JsonValueKind.String && one.GetString() is { Length: > 0 and <= 96 } ident && side.Accepts.Count < 8) side.Accepts.Add(ident);
        if(d.TryGetProperty("dpw", out var waiting) && waiting.ValueKind == JsonValueKind.Array)
            foreach(var one in waiting.EnumerateArray()) if(side.Waits.Count < 32 && Link(one, out var still)) side.Waits.Add(still);
        if(d.TryGetProperty("dpt", out var turned) && turned.ValueKind == JsonValueKind.Array)
            foreach(var one in turned.EnumerateArray())
                if(one.ValueKind == JsonValueKind.Array && one.GetArrayLength() is 2 or 3 && one[0].ValueKind == JsonValueKind.String && one[0].GetString() is { Length: > 0 and <= 96 } awayWho &&
                   one[1].ValueKind == JsonValueKind.Number && one[1].TryGetInt32(out var awayHole) && awayHole is >= 0 and <= 5 && side.Taken.Count < 8)
                    side.Taken.Add((awayWho, awayHole, one.GetArrayLength() == 3 && one[2].ValueKind == JsonValueKind.Number && one[2].TryGetInt32(out var role) && role == 1));
    }

    // ---------------------------------------------------------------- where a spot is

    /// <summary>A spot on someone as posed now: where it is and the way in (world).</summary>
    private bool DpsHoleWorld(nint actor, int which, DpsHole hole, out Vector3 at, out Vector3 way) =>
        DpsHoleWorld(actor, which, hole, out at, out way, out _, out _);

    // (where the way in heads for, against the spine bone: a little under and in front of it - as the animations' rigs
    // have the shaft's end; the mouth: the neck bone itself)
    internal static Vector3 DpsInsideAt(int which) => which == 2 ? Vector3.Zero : new Vector3(0f, -0.035f, 0.04f);

    /// <summary>...and the two points it goes by after the spot (world): the one between, and the one inside (as far
    /// in as it goes).</summary>
    private bool DpsHoleWorld(nint actor, int which, DpsHole hole, out Vector3 at, out Vector3 way, out Vector3 midAt, out Vector3 insideAt) =>
        DpsHoleWorld(actor, which, hole, out at, out way, out midAt, out insideAt, out _, out _);

    /// <summary>...and how far the one between is moved off the line, the one inside off its bone (as DpsHole's Mid, Inside).</summary>
    private unsafe bool DpsHoleWorld(nint actor, int which, DpsHole hole, out Vector3 at, out Vector3 way, out Vector3 midAt, out Vector3 insideAt, out Vector3 midBy, out Vector3 insideBy) {
        at = way = midAt = insideAt = default;
        (midBy, insideBy) = (hole.Mid, hole.Inside);
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        if(!Read(pose, BoneIndex(HandBody(actor), pose, DpsBone(which)), out var boneAt, out var boneTurn)) return false;
        // (a pussy's / butthole's left as it comes, on a measured body, was measured against the hips as they're drawn: in the
        // bone update on them as they'll be drawn - Customize+ can have them moved by a cm, and this pose hasn't that yet)
        if(which is 0 or 1 && HoleLeftAlone(hole, which) && MeasuredOpeningAt(actor, which, out _) && MeasuredHip(actor, out var hipAt, out var hipTurn)) (boneAt, boneTurn) = (hipAt, hipTurn);
        const float deg = MathF.PI / 180;
        var body = HandBody(actor);
        // (a pussy's / butthole's left as it comes, on a measured body: its own opening - MeasuredSpots.cs)
        var spot = boneAt + Vector3.Transform(HoleAt(actor, which, hole), boneTurn);
        // (the breasts: their cleavage as they are now - its bottom, where the shaft comes in under them; Tits.cs)
        if(which == DpsTits) {
            if(titsCleavage.TryGetValue(actor, out var fromSkin)) spot = boneAt + Vector3.Transform(fromSkin, boneTurn);
            else if(TitsCleavage(actor, body, pose, boneTurn, out var cleavage, out _)) spot = cleavage;
            // (deeper in between them, or further out, as its owner set it: along the chest's own front)
            // (several on the one shaft: as the first of them set it, for all)
            var sunk = TitsSetOf(TitsLeadFor(actor)).Depth;
            if(sunk != 0f) {
                var up = SafeNormal(Vector3.Transform(hole.Way, boneTurn), Vector3.UnitY);
                var front = spot - boneAt;
                front -= up * Vector3.Dot(front, up);
                if(front.LengthSquared() > 1e-6f) spot -= Vector3.Normalize(front) * sunk;
            }
        }
        // (the mouth: the middle of it, as it opens round the shaft - found from its lips, wherever they are on this face)
        // (...on a measured face: of its lips as they're drawn - all but the start itself by where they are shut, so that the
        // mouth opening doesn't move the rest - MeasuredParts.cs)
        var mouth = which == 2 ? MeasuredMouth(actor) : null;
        var startBy = hole.StartBy;
        if(mouth != null) {
            spot = boneAt + Vector3.Transform(mouth.Rest * mouth.Size, boneTurn);
            startBy -= dpsDefaults[2].StartBy;
        } else if(which == 2 && MouthMiddle(actor, out var mouthMiddle) && Vector3.Distance(mouthMiddle, boneAt) < 0.3f) spot = mouthMiddle;
        // the way in: from the spot toward the middle of the body - a spine bone inside it (the belly's; the mouth: the
        // neck's), so the tip heads up inside along the spine instead of straight through. (No such bone: as clicked.)
        var modelWay = SafeNormal(Vector3.Transform(hole.Way, boneTurn), Vector3.UnitZ);
        // (everything set "left / up / forward" is in the BODY's own directions there - turned as its bones are turned
        // from how they rest: lying down, bent over, on all fours, "up" is still toward the head)
        var anchor = BoneIndex(body, pose, DpsBone(which));
        var lean = ReferenceModelTurn(pose, anchor, out var anchorRest) ? Quaternion.Normalize(boneTurn * Quaternion.Inverse(anchorRest)) : Quaternion.Identity;
        if(!float.IsFinite(lean.W)) lean = Quaternion.Identity;
        // (the start nudged as set: left / right, up / down, forward / back - in the body's own directions)
        if(startBy.LengthSquared() > 1e-10f) spot += Vector3.Transform(startBy, lean);
        var insideBone = BoneIndex(body, pose, DpsInside(which));
        var hasInside = Read(pose, insideBone, out var inside, out var insideTurn);
        var insideFrom = inside;
        var outWay = modelWay;
        if(hasInside) {
            var insideLean = ReferenceModelTurn(pose, insideBone, out var insideRest) ? Quaternion.Normalize(insideTurn * Quaternion.Inverse(insideRest)) : lean;
            if(!float.IsFinite(insideLean.W)) insideLean = lean;
            // (what comes out of a measured mouth comes out as ever, wherever its inside point is)
            outWay = SafeNormal(inside + Vector3.Transform(DpsInsideAt(which) + dpsDefaults[Math.Min(which, 2)].Inside, insideLean) - spot, modelWay);
            inside += Vector3.Transform(DpsInsideAt(which) + hole.Inside, insideLean);
            if(Vector3.Distance(inside, spot) > 0.03f) modelWay = SafeNormal(inside - spot, modelWay);
        }
        // (tipped up / down, turned left / right - in the body's own axes)
        var tipped = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -hole.Tilt * deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, hole.Turn * deg);
        modelWay = SafeNormal(Vector3.Transform(Vector3.Transform(Vector3.Transform(modelWay, Quaternion.Inverse(lean)), tipped), lean), modelWay);
        // (a measured mouth's inside point left as it comes: down the throat, at the neck's bone)
        if(mouth != null && hasInside && InsideLeftAlone(hole, which)) {
            (inside, insideBy) = (insideFrom, Vector3.Zero);
            modelWay = SafeNormal(inside - spot, modelWay);
        }
        var model = spot + modelWay * (hole.InOut / MathF.Max(rootScale.Y, 0.01f));
        var start = mouth != null ? model + Vector3.Transform(mouth.Now - mouth.Rest * mouth.Size, boneTurn) : model;
        at = rootAt + Vector3.Transform(start * rootScale, rootTurn);
        // (the inside point as the tilt / turn leave it: as deep as it was, along the way in - and the point between:
        // part of the way there, moved off the line as set)
        var deep = hasInside ? MathF.Max(Vector3.Distance(inside, spot), 0.03f) : which == DpsTits ? 0.35f : 0.12f;
        var modelInside = model + modelWay * deep;
        var toMid = modelWay * (deep * Math.Clamp(hole.MidAlong, 0.05f, 0.95f));
        // (left as it comes, on a body with a canal of its own: as far in as ever, but along that - MeasuredSpots.cs)
        if(MeasuredCanal(actor, which, hole, out var canal))
            midBy = Vector3.Transform(Vector3.Transform(canal, boneTurn) * (toMid + Vector3.Transform(hole.Mid, lean)).Length() - toMid, Quaternion.Inverse(lean));
        // (a measured mouth: at the back of it)
        if(mouth != null && MidLeftAlone(hole, which))
            midBy = Vector3.Transform(boneAt + Vector3.Transform(mouth.Back * mouth.Size, boneTurn) - model - toMid, Quaternion.Inverse(lean));
        var modelMid = model + toMid + Vector3.Transform(midBy, lean);
        insideAt = rootAt + Vector3.Transform(modelInside * rootScale, rootTurn);
        midAt = rootAt + Vector3.Transform(modelMid * rootScale, rootTurn);
        way = SafeNormal(Vector3.Transform(mouth != null ? outWay : modelWay, rootTurn), Vector3.UnitZ);
        return float.IsFinite(at.X) && float.IsFinite(at.Y) && float.IsFinite(at.Z);
    }

    /// <summary>The shaft's bones, base to tip - the erect ones, unless they're shrunk away (then the soft ones).</summary>
    internal static bool DpsChain(nint actor, out int[] chain) => DpsChain(actor, out chain, out _);

    internal static unsafe bool DpsChain(nint actor, out int[] chain, out int which) {
        chain = Array.Empty<int>();
        which = 0;
        var pose = Pose(actor, out _);
        if(pose == null) return false;
        var body = HandBody(actor);
        foreach(var def in ZoneDef.All) {
            if(def.Kind != ZoneKind.Penis || def.Chains == null) continue;
            for(var c = 0; c < def.Chains.Length; c++) {
                var names = def.Chains[c];
                var found = new List<int>();
                foreach(var name in names) { var index = BoneIndex(body, pose, name); if(index >= 0) found.Add(index); }
                if(found.Count < 3) continue;
                if(PeekModel(pose, found[0], out var first) && MathF.Abs(first.Scale.X) < 0.2f) continue;   // (not the one showing)
                chain = found.ToArray();
                which = c;
                return true;
            }
        }
        return false;
    }

    // ---------------------------------------------------------------- the bend (render)

    private unsafe void ApplyDps() {
        var list = dpsNow;
        if(list.Length == 0) return;
        foreach(var (from, on, which, hole) in list) {
            if(from == 0 || on == 0 || DpsHand(which)) continue;   // (a hand: held and stroked - HandDps.cs)
            if(!ObjectAlive(from) || !ObjectAlive(on)) continue;   // (the list's the last frame's: gone since)
            // (a mouth on her pussy: no shaft to bend into it - Oral.cs; its ease starts from nothing if it turns to a bob)
            if(which == 2 && OralOnPussy(from, on)) {
                // (its ease keyed by the one licked: theirs into someone else at the same time - a shaft in a mouth while
                // they're rimmed - keeps its own; taken away every frame, that shaft never got into the mouth)
                var shaftElsewhere = false;
                foreach(var (f, o, w, _) in list) if(f == from && (o != on || w != which) && !DpsHand(w) && !(w == 2 && OralOnPussy(f, o))) { shaftElsewhere = true; break; }
                if(!shaftElsewhere) dpsWeight.Remove(from);
                continue;
            }
            // (one shaft between several pairs of breasts: bent into the first one's - the first to start)
            if(which == DpsTits && ((titsLead.TryGetValue(from, out var lead) && lead != on) || !titsBent.Add(from))) continue;
            if(BothUnseen(from, on)) continue;   // (both far off or off the screen: not bent)
            try { DpsBend(from, on, which, hole); }
            catch(Exception ex) { Log.Warning($"[dps] {ex}"); }
        }
    }

    /// <summary>A shaft's bone to start from: as StartOf has it - but moved already this frame with the body (a crouch, a
    /// kiss's legs), as it is now: what that noted as "before" is before the body moved.</summary>
    // (...carried: the whole body's been put where it's carried this frame, from how the game had it - the shaft with
    // it: from there, or it stays behind where the body was)
    private hkQsTransformf ShaftStart(Body body, int index, hkQsTransformf current) =>
        carryPosed.Contains(body.Actor) && body.Last.TryGetValue(index, out var carried) && carried.Valid && Same(current, carried.Result) ? current :
        BodyFor(body.Actor).KissPosedFrame == renderFrame && body.Last.TryGetValue(index, out var noted) && noted.Valid && Same(current, noted.Result) ? current : StartOf(body, index, current);

    private unsafe void DpsBend(nint from, nint on, int which, DpsHole hole) {
        var pose = Pose(from, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(from, out var rootAt, out var rootTurn, out var rootScale)) return;
        // (far from the camera: left as the game has it - like the jiggle and dangling)
        if(CameraPosition(out var camera) && Vector3.Distance(camera, rootAt) >= CarryLooseWithin) return;
        if(!DpsChain(from, out var chain, out var whichChain) || !DpsHoleWorld(on, which, hole, out var holeAt, out _, out var holeMid, out var holeInside)) return;
        var body = HandBody(from);
        // from what the game (and the bounce) left - not from last frame's bend
        using var lent1 = Spare.Map(out Dictionary<int, hkQsTransformf> starts);
        // (moved already this frame with the body - a crouch, a kiss's legs: from there, as it is now. What that noted
        // as "before" is before the crouch - started from that, the shaft stayed where the body isn't any more)
        foreach(var index in Subtree(body, pose, chain[0])) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            var start = ShaftStart(body, index, *bone);
            *bone = start;
            starts[index] = start;
        }
        // the spot in this body's own space
        var size = MathF.Max(rootScale.Y, 0.01f);
        var undo = Quaternion.Inverse(rootTurn);
        var entry = Vector3.Transform(holeAt - rootAt, undo) / size;
        var between = Vector3.Transform(holeMid - rootAt, undo) / size;
        var deepest = Vector3.Transform(holeInside - rootAt, undo) / size;
        // the shaft: each joint's place along it
        var count = chain.Length;
        // What's done to the joints after us (Customize+ & co, where they come after) is known, joint by joint: so the
        // bend is worked out on the joints as they'll be drawn, and what's written is what gets drawn so
        var model = dpsAfter.TryGetValue(from, out var known) && known.Shift.Length == count ? known : null;
        // (only while it tells where the joints are drawn: one that's out by centimetres - a big Customize+ profile it hasn't
        // got the measure of, or never will - isn't gone by; the bend's made on the joints as the game has them, steady)
        var modelOff = false;
        if(model != null)
            for(var i = 0; i < count; i++) {
                var wrong = i > 0 && model.Carried[i] ? model.ErrCarried[i] : model.ErrOwn[i];
                if(wrong <= 0.03f && (model.Carried[i] || model.Shift[i].Length() <= 1f) && float.IsFinite(wrong)) continue;
                model = null; modelOff = true;
                break;
            }
        using var lentStartAt = Spare.Array(count, out Vector3[] startAt);
        using var lentStartTurn = Spare.Array(count, out Quaternion[] startTurn);
        for(var i = 0; i < count; i++) {
            if(!starts.TryGetValue(chain[i], out var joint)) return;
            startAt[i] = ToVector(joint.Translation);
            startTurn[i] = DpsQ(joint);
        }
        using var lentPlaces = Spare.Array(count, out Vector3[] places);
        using var lentTurns = Spare.Array(count, out Quaternion[] turns);
        DpsDrawn(model, startAt, startTurn, places, turns);
        for(var i = 0; i < count; i++) if(!float.IsFinite(places[i].X + places[i].Y + places[i].Z) || !float.IsFinite(turns[i].W)) return;
        using var lentAlong = Spare.Array(count, out float[] along);
        for(var i = 1; i < count; i++) along[i] = along[i - 1] + Vector3.Distance(places[i], places[i - 1]);
        var tip = count > 1 ? along[count - 1] - along[count - 2] : 0.03f;
        // (the skin goes on past the last joint - the glans: as far as this body's own model does, where that's known)
        // (measured: as that has it - MeasuredSpots.cs)
        var skinPast = MeasuredTipPast(from, whichChain) ?? (dpsTips.TryGetValue(from, out var tips) && whichChain < tips.Past.Length ? tips.Past[whichChain] : 0f);
        if(skinPast > 0) tip = MathF.Max(tip, skinPast * along[count - 1]);
        var length = along[count - 1] + tip;
        if(length < 0.01f || !float.IsFinite(length)) return;
        // (how long it is, m - for the head bobbing on it: Oral.cs)
        ByAddress.MakeRoom(dpsShaftMetres, 64, from);
        ByAddress.MakeRoom(dpsShaftRaw, 64, from);
        ByAddress.MakeRoom(dpsShaftSeen, 64, from);
        var metres = length * size;
        dpsShaftRaw[from] = metres;
        // (eased: the measure moves about from frame to frame - with how deep it is, the shaft's own bounce, Customize+ -
        // and a head bobbing on it (Oral.cs) went back and forth with it each frame. Never jumped to: only a shaft not
        // measured for a moment starts from what it measures)
        var recent = dpsShaftSeen.TryGetValue(from, out var seenAt) && seenAt >= renderFrame - 60;
        dpsShaftMetres[from] = recent && dpsShaftMetres.TryGetValue(from, out var easedWas) && easedWas > 0.01f && float.IsFinite(easedWas)
            ? easedWas + (metres - easedWas) * MathF.Min(1f, Math.Clamp(lastDt, 0f, 0.1f) / DpsShaftEase) : metres;
        dpsShaftSeen[from] = renderFrame;
        var baseAt = places[0];
        var toEntry = entry - baseAt;
        var far = toEntry.Length();
        if(!float.IsFinite(far) || far < 1e-4f) return;
        // (out of reach: not bent at all; coming closer: it points at the spot more and more; in reach: all the way)
        var reach = Math.Clamp((2.2f * length - far) / (0.95f * length), 0f, 1f);
        dpsWeight.TryGetValue(from, out var eased);
        eased = Math.Clamp(eased + (reach > 0 ? 1 : -1) * Math.Clamp(lastDt, 0f, 0.1f) / 0.35f, 0f, 1f);
        dpsWeight[from] = eased;
        var weight = SmoothStep(reach) * SmoothStep(eased);
        DemoThrustNote(from, on, which, far * size, length * size, weight, holeAt);
        if(which != DpsTits) JiggleNote(from, on, which, far * size, length * size, weight, Vector3.Transform(toEntry, rootTurn), holeAt, (Vector3.Distance(entry, between) + Vector3.Distance(between, deepest)) * size);
        var thin = 1f;   // (the mouth: how thick it's kept in it, across, against as it is)
        {
            // (the mouth: the face goes with it - MouthFace.cs; the others: they open round it - HoleOpen.cs. How thick
            // it is: the shaft's middle as scaled, across)
            // (against the body's own hips, as HoleOpen sizes a body: a body's size (Root's scale) isn't in its bones'
            // scales - against that, a scaled-up one read thinner than it is)
            var mid = chain[chain.Length / 2];
            var girth = 1f;
            if(mid >= 0 && mid < pose->ModelPose.Length) {
                var sc = pose->ModelPose[mid].Scale;
                var hips = BoneIndex(body, pose, "j_kosi");
                var against = 1f;
                if(hips >= 0 && hips < pose->ModelPose.Length) {
                    var hs = pose->ModelPose[hips].Scale;
                    var mean = (MathF.Abs(hs.X) + MathF.Abs(hs.Y) + MathF.Abs(hs.Z)) / 3f;
                    if(mean > 0.05f && float.IsFinite(mean)) against = mean;
                }
                girth = Math.Clamp((MathF.Abs(sc.X) + MathF.Abs(sc.Y) + MathF.Abs(sc.Z) - MathF.Max(MathF.Abs(sc.X), MathF.Max(MathF.Abs(sc.Y), MathF.Abs(sc.Z)))) / 2f / against, 0.3f, 4f);
            }
            // (how thick it really is there - as its model was measured, as its bones scale it, as big as its body is - m,
            // half across; 0: not measured yet)
            var radius = 0f;
            if(MeasuredRadius(from) is var measured and > 0f && mid >= 0 && mid < pose->ModelPose.Length) {
                var ms = pose->ModelPose[mid].Scale;
                var crossNow = (MathF.Abs(ms.X) + MathF.Abs(ms.Y) + MathF.Abs(ms.Z) - MathF.Max(MathF.Abs(ms.X), MathF.Max(MathF.Abs(ms.Y), MathF.Abs(ms.Z)))) / 2f;
                // (...and as much thicker as what comes after us (Customize+) draws it - not seen in the bones here)
                if(dpsAcrossAfter.TryGetValue(from, out var after) && after is > 0.2f and < 5f) crossNow *= after;
                radius = measured * crossNow * size;
            }
            if(which == 2) {
                // (the mouth: it goes in thin enough to fit the mouth it's in - its real thickness against how much room
                // that face has inside (MouthRoom); not measured yet: a usual one a fifth thinner, a thick one up to two
                // fifths. Eased: the bones' scale bounces. The mouth opens no wider round it than that)
                var mouthRoom = radius > 0.002f && float.IsFinite(radius) && mouthRooms.TryGetValue(on, out var seenRoom) ? seenRoom : 0f;
                var want = mouthRoom > 0f ? Math.Clamp(mouthRoom / radius, MouthThinLeast, 1f) : MouthThinUsual - MouthThinThick * Math.Clamp(girth - 1f, 0f, 1f);
                thin = mouthFitThin.TryGetValue(from, out var thinWas) && float.IsFinite(thinWas) ? thinWas + (want - thinWas) * 0.2f : want;
                ByAddress.MakeRoom(mouthFitThin, 64, from);
                mouthFitThin[from] = thin;
                if(DpsLogging(from, on)) dpsLog!.Append("  mouth: shaft ").Append(LogN(radius * 200f)).Append(" cm across, room ").Append(LogN(mouthRoom * 200f)).Append(" cm, thin ").Append(LogN(thin)).Append('\n');
                MouthNote(on, (length - far) * size, weight, girth * thin);
            } else {
                HoleNote(on, which, (length - far) * size, weight, girth);
                // (the opening's made to fit how thick it really is - HoleFit.cs)
                if(radius > 0f && weight > 0.5f && length - far > 0f) HoleFitNote(on, which, radius);
            }
        }
        var keptAll = new float[count];   // (its own: DpsLeftAs keeps it)
        Array.Fill(keptAll, 1f);
        if(DpsLogging(from, on)) {
            dpsLog!.Append("R f=").Append(renderFrame).Append(" dt=").Append(LogN(lastDt)).Append(" spot=").Append(which).Append(" joints=").Append(count)
                .Append(" w=").Append(LogN(weight)).Append(" reach=").Append(LogN(reach)).Append(" far=").Append(LogN(far)).Append(" len=").Append(LogN(length)).Append(" tip=").Append(LogN(tip))
                .Append(" size=").Append(LogN(size)).Append(" base=").Append(LogV(baseAt)).Append(" start=").Append(LogV(entry)).Append(" mid=").Append(LogV(between)).Append(" end=").Append(LogV(deepest)).Append('\n');
            if(model == null) dpsLog.Append(modelOff ? "  after: not gone by (out by too much)\n" : "  after: none\n");
            else for(var i = 0; i < count; i++)
                dpsLog.Append("  after j").Append(i).Append(model.Carried[i] ? " carried" : " own").Append(" shift=").Append(LogV(model.Shift[i])).Append(" turn=").Append(LogQ(model.Turn[i]))
                    .Append(" grow=").Append(LogN(model.Grow[i])).Append(" lean=").Append(LogQ(model.Lean[i])).Append(" cturn=").Append(LogQ(model.CarriedTurn[i]))
                    .Append(" errOwn=").Append(LogN(model.ErrOwn[i] * 1000)).Append(" errCarried=").Append(LogN(model.ErrCarried[i] * 1000)).Append('\n');
        }
        if(weight <= 0.001f) { DpsLeftAs(from, pose, chain, keptAll); return; }
        dpsBentAt[from] = renderFrame;
        // the line it follows: straight to the spot, then on along the way in
        using var lentLine = Spare.Array(4, out Vector3[] line);
        (line[0], line[1], line[2], line[3]) = (baseAt, entry, between, deepest);
        Vector3 Path(float s) => DpsPath(line, length * 0.22f, s);
        // as deep as it goes: the point between the spot and the inside point. What's past it is pushed into itself -
        // only that part: the joints past the point bunched up at it and shrunk away (the tip with them), the rest of
        // the shaft left as it is
        var room = far + Vector3.Distance(between, entry);
        float Pushed(float s) => s <= room ? s : s + (room + (s - room) * DpsPastStop - s) * weight;
        // (a knot: held at the opening a moment - the shaft before it squeezed up - then it pops in)
        var (knotAt, knotHold, knotCreep) = DpsKnot(from, on, far, size, weight);
        float Knot(float s) {
            if(knotHold <= 0f || knotAt <= 1e-4f) return s;
            var held = far + knotCreep;
            var mapped = s <= knotAt ? s * held / knotAt : s - knotAt + held;
            return s + (mapped - s) * knotHold;
        }
        float Placed(float s) => Pushed(Knot(s));
        using var lentBentAt = Spare.Array(count, out Vector3[] bentAt);
        using var lentBentTurn = Spare.Array(count, out Quaternion[] bentTurn);
        places.CopyTo(bentAt, 0);
        turns.CopyTo(bentTurn, 0);
        using var lentShrunk = Spare.Array(count, out float[] shrunk);
        Array.Fill(shrunk, 1f);
        for(var i = 0; i < count; i++) {
            var at = bentAt[i];
            Vector3 now, want;
            if(i < count - 1) {
                now = bentAt[i + 1] - at;
                want = Path(Placed(along[i + 1])) - at;
            } else {
                // (the last joint: on the way the one before it points, toward where the tip belongs)
                now = at - bentAt[i - 1];
                want = Path(Placed(along[i] + tip)) - at;
            }
            if(now.LengthSquared() < 1e-10f || want.LengthSquared() < 1e-10f) continue;
            // (this joint and all past it, round it)
            var round = Quaternion.Slerp(Quaternion.Identity, FromTo(now, want), weight);
            for(var k = i; k < count; k++) {
                bentAt[k] = at + Vector3.Transform(bentAt[k] - at, round);
                bentTurn[k] = Quaternion.Normalize(round * bentTurn[k]);
            }
            // (pushed in: the next joint slid back along this one, as much as its stretch of the shaft is past the point -
            // and this joint's own skin shrunk by as much)
            var end = i < count - 1 ? along[i + 1] : along[i] + tip;
            var span = end - along[i];
            if(span < 1e-5f) continue;
            var spanNow = Placed(end) - Placed(along[i]);
            if(MathF.Abs(spanNow - span) < 1e-6f) continue;
            var kept = Math.Clamp(spanNow / span, 0.02f, 1f);
            keptAll[i] = kept;
            if(i < count - 1) {
                var by = (bentAt[i + 1] - at) * (kept - 1);
                for(var k = i + 1; k < count; k++) bentAt[k] += by;
            }
            // (its skin: shrunk only by what's pushed into itself past the point - a knot's squeeze shortens, it doesn't thin)
            var knotSpan = Knot(end) - Knot(along[i]);
            if(end > room && knotSpan > 1e-6f) shrunk[i] = MathF.Max(Math.Clamp((Pushed(Knot(end)) - Pushed(Knot(along[i]))) / knotSpan, 0.02f, 1f), DpsSmallest);
        }
        // (the mouth: each joint thinned across - not along - as far as its skin's in (the middle of its stretch of the
        // shaft: the last's, of the glans): from a little before the lips, all of it just past them. Which way is along:
        // toward the next joint, in this one's own axes. Never under what's shrunk all the way past the point)
        using var lentAcross = Spare.Array(count, out Vector3[] thinned);
        Vector3[]? across = null;
        if(thin < 0.999f && count > 1) {
            across = thinned;
            for(var i = 0; i < count; i++) {
                var inside = (Placed(0.5f * (along[i] + (i < count - 1 ? along[i + 1] : along[i] + tip))) - far) * size;
                var by = 1f + (thin - 1f) * weight * SmoothStep(Math.Clamp((inside + MouthThinBefore) / (MouthThinBefore + MouthThinPast), 0f, 1f));
                by = MathF.Max(by, MathF.Min(1f, DpsSmallest / MathF.Max(shrunk[i], 1e-3f)));
                var to = Vector3.Abs(Vector3.Transform(i < count - 1 ? startAt[i + 1] - startAt[i] : startAt[i] - startAt[i - 1], Quaternion.Inverse(startTurn[i])));
                across[i] = to.X >= to.Y && to.X >= to.Z ? new Vector3(1f, by, by) : to.Y >= to.Z ? new Vector3(by, 1f, by) : new Vector3(by, by, 1f);
                if(!float.IsFinite(across[i].X + across[i].Y + across[i].Z)) across[i] = Vector3.One;
            }
        }
        // as to be written: what comes after us taken back off
        using var lentLeftAt = Spare.Array(count, out Vector3[] leftAt);
        using var lentLeftTurn = Spare.Array(count, out Quaternion[] leftTurn);
        DpsUndrawn(model, bentAt, bentTurn, leftAt, leftTurn);
        for(var i = 0; i < count; i++)
            if(!float.IsFinite(leftAt[i].X + leftAt[i].Y + leftAt[i].Z) || !float.IsFinite(leftTurn[i].W)) { DpsLeftAs(from, pose, chain, keptAll); return; }
        // written: the joints so; whatever else hangs off one goes with it
        using var lent2 = Spare.Map(out Dictionary<int, int> jointOf);
        for(var i = 0; i < count; i++) jointOf[chain[i]] = i;
        var parents = pose->Skeleton->ParentIndices;
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var result = start;
            Vector3 at;
            Quaternion turn;
            if(jointOf.TryGetValue(index, out var self)) {
                at = leftAt[self];
                turn = leftTurn[self];
                result.Scale.X *= shrunk[self]; result.Scale.Y *= shrunk[self]; result.Scale.Z *= shrunk[self];
                if(across != null) { result.Scale.X *= across[self].X; result.Scale.Y *= across[self].Y; result.Scale.Z *= across[self].Z; }
            } else {
                var above = index;
                var joint = -1;
                for(var step = 0; step < 64 && above >= 0 && above < parents.Length; step++) {
                    above = parents[above];
                    if(jointOf.TryGetValue(above, out joint)) break;
                    joint = -1;
                }
                if(joint < 0) continue;
                var carry = Quaternion.Normalize(leftTurn[joint] * Quaternion.Inverse(startTurn[joint]));
                at = leftAt[joint] + Vector3.Transform(ToVector(start.Translation) - startAt[joint], carry);
                turn = Quaternion.Normalize(carry * DpsQ(start));
            }
            result.Translation.X = at.X; result.Translation.Y = at.Y; result.Translation.Z = at.Z;
            result.Rotation.X = turn.X; result.Rotation.Y = turn.Y; result.Rotation.Z = turn.Z; result.Rotation.W = turn.W;
            *bone = result;
            body.Last[index] = new Written { Valid = true, Base = start, Result = result };
        }
        if(DpsLogging(from, on)) {
            dpsLog!.Append("  room=").Append(LogN(room)).Append('\n');
            for(var i = 0; i < count; i++)
                dpsLog.Append("  j").Append(i).Append(" along=").Append(LogN(along[i])).Append(" pushed=").Append(LogN(Pushed(along[i]))).Append(" kept=").Append(LogN(keptAll[i]))
                    .Append(" game=").Append(LogV(startAt[i])).Append(LogQ(startTurn[i])).Append(" was=").Append(LogV(places[i])).Append(" bent=").Append(LogV(bentAt[i])).Append(LogQ(bentTurn[i]))
                    .Append(" left=").Append(LogV(leftAt[i])).Append(LogQ(leftTurn[i])).Append(" shrunk=").Append(LogN(shrunk[i])).Append('\n');
        }
        DpsLeftAs(from, pose, chain, keptAll);
    }

    /// <summary>What's done to a shaft's joints after us, as measured. Each joint either on its own (moved and turned
    /// by a fixed amount in its own space, whatever the one before it got) or carried by the one before it (what that
    /// one got goes on to it: its stretch from it grown and leant by a fixed amount, then its own turn). Which of the
    /// two a joint is shows in which one keeps telling where it's drawn.</summary>
    internal sealed class DpsAfter {
        public readonly Vector3[] Shift;
        public readonly Quaternion[] Turn, Lean, CarriedTurn;
        public readonly float[] Grow, ErrOwn, ErrCarried;
        public readonly bool[] Carried;
        public DpsAfter(int count) {
            Shift = new Vector3[count];
            Turn = new Quaternion[count]; Lean = new Quaternion[count]; CarriedTurn = new Quaternion[count];
            Grow = new float[count]; ErrOwn = new float[count]; ErrCarried = new float[count];
            Carried = new bool[count];
            for(var i = 0; i < count; i++) { Turn[i] = Lean[i] = CarriedTurn[i] = Quaternion.Identity; Grow[i] = 1f; }
        }
    }

    /// <summary>The joints as they'll be drawn, from the joints as written.</summary>
    internal static void DpsDrawn(DpsAfter? m, Vector3[] at, Quaternion[] turn, Vector3[] drawnAt, Quaternion[] drawnTurn) {
        for(var i = 0; i < at.Length; i++) {
            if(m == null) { drawnAt[i] = at[i]; drawnTurn[i] = turn[i]; continue; }
            if(i == 0 || !m.Carried[i]) {
                drawnAt[i] = at[i] + Vector3.Transform(m.Shift[i], turn[i]);
                drawnTurn[i] = Quaternion.Normalize(turn[i] * m.Turn[i]);
                continue;
            }
            var local = Vector3.Transform(at[i] - at[i - 1], Quaternion.Inverse(turn[i - 1]));
            drawnAt[i] = drawnAt[i - 1] + Vector3.Transform(Vector3.Transform(local, m.Lean[i]) * m.Grow[i], drawnTurn[i - 1]);
            var carry = drawnTurn[i - 1] * Quaternion.Inverse(turn[i - 1]);
            drawnTurn[i] = Quaternion.Normalize(carry * turn[i] * m.CarriedTurn[i]);
        }
    }

    /// <summary>The joints to write, for them to be drawn as given.</summary>
    internal static void DpsUndrawn(DpsAfter? m, Vector3[] drawnAt, Quaternion[] drawnTurn, Vector3[] at, Quaternion[] turn) {
        for(var i = 0; i < at.Length; i++) {
            if(m == null) { at[i] = drawnAt[i]; turn[i] = drawnTurn[i]; continue; }
            if(i == 0 || !m.Carried[i]) {
                turn[i] = Quaternion.Normalize(drawnTurn[i] * Quaternion.Inverse(m.Turn[i]));
                at[i] = drawnAt[i] - Vector3.Transform(m.Shift[i], turn[i]);
                continue;
            }
            var carry = drawnTurn[i - 1] * Quaternion.Inverse(turn[i - 1]);
            turn[i] = Quaternion.Normalize(Quaternion.Inverse(carry) * drawnTurn[i] * Quaternion.Inverse(m.CarriedTurn[i]));
            var local = Vector3.Transform(drawnAt[i] - drawnAt[i - 1], Quaternion.Inverse(drawnTurn[i - 1]));
            at[i] = at[i - 1] + Vector3.Transform(Vector3.Transform(local, Quaternion.Inverse(m.Lean[i])) / MathF.Max(m.Grow[i], 0.05f), turn[i - 1]);
        }
    }

    internal static float DpsAngle(Quaternion a, Quaternion b) => 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(a, b)), 0f, 1f));

    // by character: its shaft's joints as we left them this frame - and what's done to them after that, as measured
    private readonly Dictionary<nint, (int Frame, hkQsTransformf[] Joints, float[] Kept)> dpsLeft = ByAddress.Map<(int Frame, hkQsTransformf[] Joints, float[] Kept)>();
    internal static Quaternion DpsQ(hkQsTransformf t) => new(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W);
    private readonly Dictionary<nint, DpsAfter> dpsAfter = ByAddress.Map<DpsAfter>();

    private unsafe void DpsLeftAs(nint from, hkaPose* pose, int[] chain, float[] kept) {
        var joints = new hkQsTransformf[chain.Length];
        for(var i = 0; i < chain.Length; i++) {
            var bone = BoneAt(pose, chain[i], hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            joints[i] = *bone;
        }
        ByAddress.MakeRoom(dpsLeft, 64, from);
        dpsLeft[from] = (renderFrame, joints, kept);
    }

    // by character: how much thicker across its shaft's middle is drawn than we left it (Customize+), eased
    private readonly Dictionary<nint, float> dpsAcrossAfter = ByAddress.Map<float>();

    /// <summary>(UI) How much thicker across the shaft's middle joint is drawn than we left it: its scale drawn against
    /// as written, on the two axes that aren't the way to the next joint.</summary>
    private void DpsAcrossLearn(nint actor, Vector3[] at, Quaternion[] turn, hkQsTransformf[] left, Vector3[] drawnScale) {
        var count = at.Length;
        if(count < 2) return;
        var mid = count / 2;
        var next = mid + 1 < count ? mid + 1 : mid - 1;
        var to = Vector3.Abs(Vector3.Transform(at[next] - at[mid], Quaternion.Inverse(turn[mid])));
        var along = to.X >= to.Y && to.X >= to.Z ? 0 : to.Y >= to.Z ? 1 : 2;
        var ls = ToVector(left[mid].Scale);
        var ds = drawnScale[mid];
        float Ratio(int k) {
            var l = MathF.Abs(k == 0 ? ls.X : k == 1 ? ls.Y : ls.Z);
            return l > 1e-3f ? MathF.Abs(k == 0 ? ds.X : k == 1 ? ds.Y : ds.Z) / l : 1f;
        }
        var across = 0f;
        for(var k = 0; k < 3; k++) if(k != along) across += Ratio(k) * 0.5f;
        if(!float.IsFinite(across)) return;
        across = Math.Clamp(across, 0.3f, 5f);
        ByAddress.MakeRoom(dpsAcrossAfter, 64, actor);
        dpsAcrossAfter[actor] = dpsAcrossAfter.TryGetValue(actor, out var was) ? was + (across - was) * 0.2f : across;
    }

    /// <summary>(UI) The shaft as it's drawn against how we left it: what came after us.</summary>
    private unsafe void DpsMeasureAfter(nint actor) {
        try {
            if(!dpsLeft.TryGetValue(actor, out var left) || renderFrame - left.Frame > 2) { dpsAfter.Remove(actor); return; }
            var pose = Pose(actor, out _);
            if(pose == null || pose->ModelInSync == 0 || !DpsChain(actor, out var chain) || chain.Length != left.Joints.Length || chain.Length < 2) return;
            var count = chain.Length;
            var at = new Vector3[count];
            var turn = new Quaternion[count];
            var drawnAt = new Vector3[count];
            var drawnTurn = new Quaternion[count];
            var drawnScale = new Vector3[count];
            var any = false;
            for(var i = 0; i < count; i++) {
                if(!PeekModel(pose, chain[i], out var drawn)) return;
                at[i] = ToVector(left.Joints[i].Translation);
                turn[i] = DpsQ(left.Joints[i]);
                drawnAt[i] = ToVector(drawn.Translation);
                drawnTurn[i] = DpsQ(drawn);
                drawnScale[i] = ToVector(drawn.Scale);
                if(i == count - 1) DpsAcrossLearn(actor, at, turn, left.Joints, drawnScale);
                // (drawn metres from where it was left: nothing to learn from - and what was learnt so far put it there: forgotten,
                // or it's never measured again and stays as it is)
                if(!float.IsFinite(drawnAt[i].X + drawnAt[i].Y + drawnAt[i].Z) || !float.IsFinite(drawnTurn[i].W) || Vector3.Distance(drawnAt[i], at[i]) > 3f) { dpsAfter.Remove(actor); return; }
                any |= Vector3.Distance(drawnAt[i], at[i]) > 0.0005f || DpsAngle(turn[i], drawnTurn[i]) > 0.01f;
            }
            if(dpsLog != null && dpsLog.Length < 2_000_000 && (dpsLogWho == 0 || dpsNow.Any(a => a.Item1 == actor && (a.Item1 == dpsLogWho || a.Item2 == dpsLogWho)))) {
                dpsLog.Append("U f=").Append(renderFrame).Append(" left f=").Append(left.Frame).Append('\n');
                for(var i = 0; i < count; i++)
                    dpsLog.Append("  j").Append(i).Append(" drawn=").Append(LogV(drawnAt[i])).Append(LogQ(drawnTurn[i])).Append(" scale=").Append(LogV(drawnScale[i]))
                        .Append(" left=").Append(LogV(at[i])).Append(LogQ(turn[i])).Append(" scale=").Append(LogV(ToVector(left.Joints[i].Scale))).Append('\n');
            }
            // (nothing came after: as it is)
            if(!any) { dpsAfter.Remove(actor); return; }
            dpsAfter.TryGetValue(actor, out var old);
            if(old != null && old.Shift.Length != count) old = null;
            var m = new DpsAfter(count);
            for(var i = 0; i < count; i++) {
                // on its own: how far it was moved and how it was turned, in its own space as we left it
                var back = Quaternion.Inverse(turn[i]);
                var shift = Vector3.Transform(drawnAt[i] - at[i], back);
                var own = Quaternion.Normalize(back * drawnTurn[i]);
                // carried: its stretch from the joint before it, in that one's space - as left and as drawn
                var grow = old?.Grow[i] ?? 1f;
                var lean = old?.Lean[i] ?? Quaternion.Identity;
                var carriedTurn = Quaternion.Identity;
                float errOwn = 0, errCarried = 0;
                if(i > 0) {
                    var local = Vector3.Transform(at[i] - at[i - 1], Quaternion.Inverse(turn[i - 1]));
                    var localDrawn = Vector3.Transform(drawnAt[i] - drawnAt[i - 1], Quaternion.Inverse(drawnTurn[i - 1]));
                    if(local.Length() > 1e-4f && localDrawn.Length() > 1e-5f) {
                        grow = Math.Clamp(localDrawn.Length() / local.Length(), 0.05f, 20f);
                        lean = FromTo(local, localDrawn);
                    }
                    var carry = drawnTurn[i - 1] * Quaternion.Inverse(turn[i - 1]);
                    carriedTurn = Quaternion.Normalize(Quaternion.Inverse(carry * turn[i]) * drawnTurn[i]);
                    // (how well each way told where this one's drawn, from what was known before)
                    if(old != null) {
                        var span = MathF.Max(localDrawn.Length(), 0.01f);
                        errOwn = Vector3.Distance(drawnAt[i], at[i] + Vector3.Transform(old.Shift[i], turn[i])) + span * DpsAngle(old.Turn[i], own);
                        errCarried = Vector3.Distance(drawnAt[i], drawnAt[i - 1] + Vector3.Transform(Vector3.Transform(local, old.Lean[i]) * old.Grow[i], drawnTurn[i - 1]))
                                     + span * DpsAngle(old.CarriedTurn[i], carriedTurn);
                    }
                }
                if(!float.IsFinite(shift.X + shift.Y + shift.Z) || !float.IsFinite(own.W) || !float.IsFinite(carriedTurn.W) || !float.IsFinite(lean.W) || !float.IsFinite(grow)) return;
                if(old != null) {
                    static Quaternion Ease(Quaternion before, Quaternion measured) => Quaternion.Normalize(Quaternion.Slerp(before, Quaternion.Dot(before, measured) < 0 ? Quaternion.Negate(measured) : measured, 0.5f));
                    shift = Vector3.Lerp(old.Shift[i], shift, 0.5f);
                    own = Ease(old.Turn[i], own);
                    carriedTurn = Ease(old.CarriedTurn[i], carriedTurn);
                    lean = Ease(old.Lean[i], lean);
                    grow = old.Grow[i] + (grow - old.Grow[i]) * 0.5f;
                    m.ErrOwn[i] = old.ErrOwn[i] * 0.8f + errOwn * 0.2f;
                    m.ErrCarried[i] = old.ErrCarried[i] * 0.8f + errCarried * 0.2f;
                    // (the other way only when it's clearly the one that tells it)
                    m.Carried[i] = old.Carried[i];
                    if(i > 0 && !m.Carried[i] && m.ErrCarried[i] < 0.5f * m.ErrOwn[i] - 0.0003f) m.Carried[i] = true;
                    else if(m.Carried[i] && m.ErrOwn[i] < 0.5f * m.ErrCarried[i] - 0.0003f) m.Carried[i] = false;
                }
                m.Shift[i] = shift; m.Turn[i] = own; m.Grow[i] = grow; m.Lean[i] = lean; m.CarriedTurn[i] = carriedTurn;
            }
            ByAddress.MakeRoom(dpsAfter, 64, actor);
            dpsAfter[actor] = m;
        } catch(Exception ex) { Log.Warning($"[dps] measure: {ex}"); }
    }

    // ---------------------------------------------------------------- a recording (/slappy dps log): off unless asked for

    private System.Text.StringBuilder? dpsLog;
    private long dpsLogUntil;
    private nint dpsLogWho;

    internal static string LogN(float v) => v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
    internal static string LogV(Vector3 v) => $"[{LogN(v.X)},{LogN(v.Y)},{LogN(v.Z)}]";
    internal static string LogQ(Quaternion q) => $"[{LogN(q.X)},{LogN(q.Y)},{LogN(q.Z)},{LogN(q.W)}]";

    private bool DpsLogging(nint from, nint on) => dpsLog != null && dpsLog.Length < 2_000_000 && (dpsLogWho == 0 || from == dpsLogWho || on == dpsLogWho);

    /// <summary>(/slappy dps log [seconds]) What the bend does, frame by frame, for a few seconds - with your target
    /// (or everyone it's going on with, without one): into a file and onto the clipboard.</summary>
    private void DpsLogStart(float seconds) {
        if(dpsLog != null) { Say("[Slappy & Grabby] DPS: already recording."); return; }
        if(dpsNow.Length == 0) { Say("[Slappy & Grabby] DPS: nothing's going on to record - start it first."); return; }
        seconds = float.IsFinite(seconds) ? Math.Clamp(seconds, 0.5f, 10f) : 3f;
        dpsLogWho = Targets.Target?.Address ?? 0;
        if(dpsLogWho != 0 && !dpsNow.Any(a => a.Item1 == dpsLogWho || a.Item2 == dpsLogWho)) dpsLogWho = 0;
        dpsLog = new System.Text.StringBuilder();
        dpsLog.Append("dps log ").Append(typeof(Plugin).Assembly.GetName().Version).Append(" - R: the bend (render), then each joint as it was / as left; U: the same joints as drawn (after everything else)\n");
        dpsLogUntil = Environment.TickCount64 + (long)(seconds * 1000);
        Say($"[Slappy & Grabby] DPS: recording for {seconds:0.#} s{(dpsLogWho != 0 ? " (your target's)" : string.Empty)}...");
    }

    private void DpsLogTick() {
        if(dpsLog == null || Environment.TickCount64 < dpsLogUntil) return;
        var text = dpsLog.ToString();
        dpsLog = null;
        try {
            var path = System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), "dps_log.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, text);
            ImGui.SetClipboardText(text.Length > 400_000 ? text[..400_000] : text);
            Say($"[Slappy & Grabby] DPS: recorded ({text.Length / 1024} KB) - on the clipboard, and in {path}");
        } catch(Exception ex) { Say($"[Slappy & Grabby] DPS: the recording couldn't be saved - {ex.Message}"); }
    }

    // by character: how far its shaft's skin goes on past the last joint, as a share of the shaft's length - per chain
    // (and which reading of its skin that's from)
    private readonly Dictionary<nint, (SkinCloud Cloud, float[] Past)> dpsTips = ByAddress.Map<(SkinCloud Cloud, float[] Past)>();

    /// <summary>(UI) A character's shaft measured, once for each time its skin's read (another outfit or body: again):
    /// where its skin ends past the last joint (from its own model). While it's being read: as it was.</summary>
    private void DpsLearnTip(nint actor) {
        if(actor == 0) return;
        RequestSkin(actor);
        // (nothing read at all: caught in the middle of being redrawn - not a body without one)
        if(Skin(actor) is not { } cloud || cloud.Vertices.Count == 0 || (dpsTips.TryGetValue(actor, out var known) && known.Cloud == cloud)) return;
        var past = new float[2];
        foreach(var v in cloud.Vertices)
            if(v.Kind == ZoneKind.Penis && v.Chain is >= 0 and < 2 && float.IsFinite(v.T) && v.T - 1 > past[v.Chain]) past[v.Chain] = MathF.Min(v.T - 1, 0.6f);
        ByAddress.MakeRoom(dpsTips, 64, actor);
        dpsTips[actor] = (cloud, past);
    }

    private const float DpsPastStop = 0.08f;   // (what's past the point keeps this much of its length: bunched up just behind it)
    private const float DpsSmallest = 0.2f;    // (and a joint all the way past it shrinks to this)
    // (in a mouth: as thick across as it's kept - a usual one, and less by this much more for each time as thick again, up
    // to twice; thinned from this far before the lips to this far past them, m - long enough to span a few joints, so it
    // tapers rather than steps, and most of the way there at the lips)
    private const float MouthThinUsual = 0.82f, MouthThinThick = 0.22f;
    private const float MouthThinBefore = 0.06f, MouthThinPast = 0.02f;
    private const float MouthThinLeast = 0.45f;   // (fitted to the mouth: never thinner across than this)
    private readonly Dictionary<nint, float> mouthFitThin = ByAddress.Map<float>();   // (by shaft owner: as thin as it's kept in a mouth, eased)

    // ---------------------------------------------------------------- setting a spot up (a click on yourself)

    /// <summary>Setting one of your spots up: the dot under the mouse on your own body, a click keeps it. True: the
    /// mouse is this's (no grab starts under it).</summary>
    private unsafe bool UpdateDpsPick() {
        if(dpsPicking is < 0 or > 2 || (SelfLalafell && !Client.IsGPosing)) { dpsPicking = -1; dpsMouseWas = true; return false; }
        var down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        var pressed = down && !dpsMouseWas;
        dpsMouseWas = down;
        // (whose: yours - in GPose, the actor picked when it was asked for, into its own settings there; out of it, an
        // actor of your own picked the same way)
        var gpose = Client.IsGPosing || (IsActor(dpsPickActor) && dpsPickSettings != null);
        var whoAt = gpose ? dpsPickActor : Objects.LocalPlayer?.Address ?? 0;
        if(whoAt == 0 || !ObjectAlive(whoAt) || (gpose && (dpsPickSettings == null || DrawnLalafell(whoAt))) || KeyDown(VirtualKey.ESCAPE)) { dpsPicking = -1; return false; }
        var spots = gpose ? dpsPickSettings! : config;
        var which = dpsPicking;
        var io = ImGui.GetIO();
        var draw = ImGui.GetForegroundDrawList();
        var mouse = ImGui.GetMousePos();
        var hint = gpose && whoAt != (SelfActor()?.Address ?? 0) ? $"Click the {DpsNames[which]} on {GposeActorName(whoAt)} (Esc: cancel)" : $"Click your {DpsNames[which]} on your own character (Esc: cancel)";
        draw.AddText(mouse + new Vector2(18, 8) + new Vector2(1, 1), 0xE0000000, hint);
        draw.AddText(mouse + new Vector2(18, 8), 0xFFFFFFFF, hint);
        if(io.WantCaptureMouse) return true;   // (over a window: its own)
        var pose = Pose(whoAt, out _);
        if(pose == null || !Root(whoAt, out var rootAt, out var rootTurn, out var rootScale) || !CameraPosition(out var camera)) return true;
        if(!Read(pose, BoneIndex(HandBody(whoAt), pose, DpsBone(which)), out var boneAt, out var boneTurn)) return true;
        Vector3 ToWorld(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
        (Vector3 Model, Vector3 Normal)? pick = null;
        // the skin under the mouse - of the layer nearest the camera, the point nearest the mouse
        RequestSkin(whoAt);
        if(Skin(whoAt) is { } cloud && SkinNow(whoAt, cloud, dpsScratch)) {
            var wide = 26 * UiScale;
            var nearest = float.MaxValue;
            var candidates = new List<(int Index, float Depth, float Distance)>();
            for(var i = 0; i < dpsScratch.Count; i++) {
                var world = ToWorld(dpsScratch[i].Model);
                if(!GameGui.WorldToScreen(world, out var screen)) continue;
                var distance = Vector2.Distance(mouse, screen);
                if(distance >= wide) continue;
                var depth = Vector3.Distance(camera, world);
                nearest = MathF.Min(nearest, depth);
                candidates.Add((i, depth, distance));
            }
            var best = float.MaxValue;
            foreach(var c in candidates)
                if(c.Depth <= nearest + 0.035f && c.Distance < best) { best = c.Distance; pick = (dpsScratch[c.Index].Model, dpsScratch[c.Index].Normal); }
        }
        // the mouth (no body skin there): on the front of the face, where the mouse is over it
        if(pick == null && which == 2) {
            var centre = boneAt + Vector3.UnitZ * 0.085f;
            var spot = centre;
            for(var pass = 0; pass < 3; pass++) {
                const float step = 0.03f;
                if(!GameGui.WorldToScreen(ToWorld(spot), out var s0) || !GameGui.WorldToScreen(ToWorld(spot + Vector3.UnitX * step), out var sx) ||
                   !GameGui.WorldToScreen(ToWorld(spot + Vector3.UnitY * step), out var sy)) { spot = centre; break; }
                Vector2 ax = (sx - s0) / step, ay = (sy - s0) / step, need = mouse - s0;
                var det = ax.X * ay.Y - ax.Y * ay.X;
                if(MathF.Abs(det) < 1e-3f) break;
                spot += Vector3.UnitX * ((need.X * ay.Y - need.Y * ay.X) / det) + Vector3.UnitY * ((ax.X * need.Y - ax.Y * need.X) / det);
            }
            if(Vector3.Distance(spot, centre) < 0.14f) pick = (spot, Vector3.UnitZ);
        }
        if(pick is not { } hit) return true;
        if(GameGui.WorldToScreen(ToWorld(hit.Model), out var dot)) {
            draw.AddCircleFilled(dot, 5 * UiScale, 0xE0FFFFFF);
            draw.AddCircle(dot, 5 * UiScale, 0xC0000000, 16, 1.5f);
        }
        if(pressed) {
            // kept against its bone: the place, and the way in (into the skin there)
            var undo = Quaternion.Inverse(boneTurn);
            var hole = HoleIn(spots, which);
            hole.At = Vector3.Transform(hit.Model - boneAt, undo);
            hole.Way = SafeNormal(Vector3.Transform(-hit.Normal, undo), -Vector3.UnitZ);
            hole.Set = true;
            Save();
            dpsPicking = -1;
            if(gpose && spots != mainConfig && dpsPickActor != 0) RebuildStyle(dpsPickActor);
            Say(gpose && whoAt != (SelfActor()?.Address ?? 0) ? $"[Slappy & Grabby] {GposeActorName(whoAt)}'s {DpsNames[which]} is set ({(Client.IsGPosing ? "GPose only" : "while it's there")})." : $"[Slappy & Grabby] your {DpsNames[which]} is set.");
        }
        return true;
    }

    /// <summary>Your spots shown on you: a dot each, and a line the way in.</summary>
    private void DrawDpsMarkers(nint self, int which, Settings spots) {
        if(self == 0) return;
        var draw = ImGui.GetForegroundDrawList();
        for(var i = 0; i < 3; i++)
            if((which & (1 << i)) != 0 && HoleIn(spots, i) is { Set: true } hole) DrawDpsMarker(draw, self, i, hole);
    }

    private static readonly uint[] DpsMarkerColours = { 0xFFB080FF, 0xFF60C0FF, 0xFFFFC060, 0xFF80FFB0 };   // (the last: the breasts')

    /// <summary>One spot shown on someone.</summary>
    private void DrawDpsMarker(ImDrawListPtr draw, nint who, int which, DpsHole hole) {
        if(!DpsHoleWorld(who, which, hole, out var at, out _, out var mid, out var inside)) return;
        var colour = DpsMarkerColours[Math.Min(which, 3)];
        // (each point on its own: in front of the camera is enough - zoomed in close, one off the edge of the screen
        // or behind the camera leaves the others drawn)
        bool Seen(Vector3 world, out Vector2 screen) => GameGui.WorldToScreen(world, out screen, out _) && float.IsFinite(screen.X + screen.Y);
        var aSeen = Seen(at, out var a);
        var mSeen = Seen(mid, out var m);
        var bSeen = Seen(inside, out var b);
        // (the spot, the line in by the point between - a small dot - and, a ring, where inside the body it heads for)
        if(aSeen && mSeen) draw.AddLine(a, m, colour, 2f);
        if(mSeen && bSeen) draw.AddLine(m, b, colour, 2f);
        if(mSeen) { draw.AddCircleFilled(m, 4.5f * UiScale, colour); draw.AddCircle(m, 4.5f * UiScale, 0xFF000000, 12, 1.5f); }
        if(bSeen) draw.AddCircle(b, 5 * UiScale, colour, 16, 2f);
        if(aSeen) draw.AddCircleFilled(a, 4 * UiScale, colour);
        // (named: the start - the opening; the middle - as deep as it goes; the end - where it heads for)
        void Name(Vector2 p, string text) { draw.AddText(p + new Vector2(8, -7) + new Vector2(1, 1), 0xE0000000, text); draw.AddText(p + new Vector2(8, -7), colour, text); }
        if(aSeen) Name(a, $"{DpsNames[which]}: start");
        if(mSeen) Name(m, "middle");
        if(bSeen) Name(b, "end");
    }
}
