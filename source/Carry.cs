using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// Carrying a pair: /slappy carry (them targeted) picks them up - once they've said yes; the same again puts them down
// (or, carried: gets you down). /slappy cpose, carrying: the next way of carrying (CarryData.cs - bridal, piggyback,
// lifted in front, over the shoulder, under the arm, by the legs, dragged, sat on the shoulders).
//   - The carried one's whole body is posed from the simulation's numbers and hung on the carrier's chest - where the
//     load is, and what the holding arms hang from: as the pose has their hips against it, moving with it every
//     frame. Wherever their character really stands (close by) doesn't show.
//   - Whatever the two sizes: bridal and piggyback are placed by where they're held - the spots the carrier's hands
//     hold put on those hands (the carrier's reach is the carrier's body, the rest the carried one's own) - and in
//     every way the two trunks are kept from sinking into each other.
//   - Bridal (the first done this way): the holding hands are put on the other's actual skin. The one who carries
//     works out where once - for each hand, the skin nearest where the pose has the palm, on the carried one's back
//     and thigh, on their own shoulder - and sends it with the carry (each spot: from its joint, in that joint's own
//     axes); everyone, they too, then just bends each arm to its spot every frame. The carried one is seated by the
//     same spots: put so their held skin lies on the carrier's palms.
//   - The carrier keeps their own legs and hips (they walk) and their own head; their spine keeps moving as it's
//     animated, the pose's lean added on top; shoulders, arms and holding fingers are the pose's (against the chest).
//   - What hangs loose on the carried one dangles (which limbs, how loosely: by the way they're carried): each is
//     a weight on a spring toward where the pose has it, left behind as what it hangs from speeds up, slows, bobs.
//   - Dragged by the leg isn't hung on anything: the carried one lies on the ground, pulled along behind the ankle
//     they hold - a trailer: it only moves when that ankle gets further off than their reach - turned toward it.
//   - The carried one really walks along too - their keys don't move them: led to a spot of their own round the carrier
//     (in front, front left, front right, behind - apart from each other), facing them (so that's where they stand once
//     put down - not inside the carrier, nor each other), and a moment behind (as "Delayed random following" does,
//     whatever their own setting: about half a second, each place a little later than the last - not all moving as one).
//   - Far from the camera nothing dangles: the poses as they are.
// Each side sends whom it carries, how and in which place ("cys"), whose carrying it accepts ("cyk") and whom it just said no to ("cyn").
// Up to four at once (/slappy carries: the list - a name clicked: the next way of carrying that one; the carrier's
// arms hold the first) - and someone carried can carry others in turn. Never in a duty, PvP or GPose; players:
// only pairs who said yes; NPCs: anyone with a person's body (on your screen only).
public sealed partial class Plugin {
    internal sealed class CarrySide {
        public readonly List<(string To, int Kind, int Slot, CarryFit? Fit)> Carries = new();   // whom they carry (each: that character's hash), how, and in which place round them
        public bool Said;                                   // (you're one of them, and you've been told)
        public readonly HashSet<string> Accepts = new();    // whose carrying they accept, right now
        public readonly HashSet<string> Denies = new();
        public readonly HashSet<string> NotThatWay = new();   // (whose 18+ way of carrying them they haven't said yes to: carried as a bride till they do)
        public readonly HashSet<string> TailOnly = new(), CarryOnly = new();   // (...of those they accept: only to be dragged by the tail - only to be carried)

        public bool Has(string ident) {
            foreach(var c in Carries) if(c.To == ident) return true;
            return false;
        }
    }

    /// <summary>Where the holding hands go, for one carry - worked out once by the one who carries (the spots found on
    /// the other's actual skin) and sent along, so nobody else has to: each spot by the joint of the body it's on, from
    /// that joint in the joint's own turned axes (that body's own units), and which way the skin faces there.
    /// 0, 1: the carrier's left / right hand, on the carried one. 2, 3: the carried one's left / right, on the carrier.</summary>
    internal sealed class CarryFit {
        public int Kind = -1;
        public bool Near;          // (the joints: as solved the same size - else: as solved with the bigger carrier)
        public bool Snapped;       // (found on the skin - not just the pose's own spots)
        public float T;
        public nint Carrier, Carried;
        public long TriedAt;
        public Vector3 Turn;       // (...and turned: tipped forward/back, turned left/right, rolled - degrees, the carrier's axes, round their hips)
        public Vector3 Nudge;      // (the carried one moved off where the way of carrying has them: to the carrier's left, up, forward - metres; as the carrier set it)
        public readonly string[] Joint = { string.Empty, string.Empty, string.Empty, string.Empty };
        public readonly Vector3[] At = new Vector3[4], Out = new Vector3[4];
    }

    /// <summary>The pose's own spot for one holding hand (0-3 as CarryFit): the joint, and the palm from it in metres of the pose's.</summary>
    internal static (string Joint, Vector3 At) CarryNominal(int kind, int spot, bool near, float t) {
        var same = CarryData.Poses[kind][0];
        var tall = CarryData.Poses[kind][1];
        var (joints0, at0, joints1, at1) = spot < 2 ? (same.HoldJoint, same.HoldAt, tall.HoldJoint, tall.HoldAt) : (same.RestJoint, same.RestAt, tall.RestJoint, tall.RestAt);
        var side = spot & 1;
        // (lifted in front by a carrier a good deal bigger: their back's too broad to get the arms round - the carried
        // one's hands go on top of the carrier's shoulders instead, each on the one in front of it)
        if(kind == CarryData.InFront && spot >= 2 && !near) return (side == 0 ? "j_ude_a_r" : "j_ude_a_l", new Vector3(side == 0 ? 0.02f : -0.02f, 0.05f, 0f));
        if(side >= joints0.Length || side >= joints1.Length || side >= at0.Length || side >= at1.Length) return (string.Empty, default);
        var joint = near ? joints0[side] : joints1[side];
        if(joint.Length == 0) return (string.Empty, default);
        // (solved on the same joint at both sizes: in between - else the nearer size's as it is)
        return (joint, joints0[side] == joints1[side] ? Vector3.Lerp(at0[side], at1[side], t) : near ? at0[side] : at1[side]);
    }

    /// <summary>Your carry's hands, fitted (again when the way of carrying, the sizes or the bodies change - and till both
    /// skins have been read).</summary>
    private void CarryFitUpdate(CarryOne one, CarryEase e) {
        // (a way with no hands on the other: nothing to fit - kept only for where the carried one's moved to, the sliders)
        if(!CarryData.ByGrab[one.Kind]) {
            if(one.Fit == null || one.Fit.Kind != one.Kind || one.Fit.Carrier != e.Carrier || one.Fit.Carried != e.Carried)
                one.Fit = new CarryFit { Kind = one.Kind, Near = e.T < 0.5f, T = e.T, Carrier = e.Carrier, Carried = e.Carried, TriedAt = Environment.TickCount64, Snapped = true };
            return;
        }
        var fit = one.Fit;
        var now = Environment.TickCount64;
        var stale = fit == null || fit.Kind != one.Kind || fit.Carrier != e.Carrier || fit.Carried != e.Carried || MathF.Abs(fit.T - e.T) > 0.12f;
        if(!stale && (fit!.Snapped || now - fit.TriedAt < 500)) return;
        var made = new CarryFit { Kind = one.Kind, Near = e.T < 0.5f, T = e.T, Carrier = e.Carrier, Carried = e.Carried, TriedAt = now, Snapped = true };
        for(var spot = 0; spot < 4; spot++) {
            var (joint, nominal) = CarryNominal(one.Kind, spot, made.Near, e.T);
            if(joint.Length == 0) continue;
            var on = spot < 2 ? e.Carried : e.Carrier;            // (whose body the spot is on)
            var at = nominal * (spot < 2 ? e.DUnit : e.KUnit);    // (in that body's own units)
            var facing = SafeNormal(at, Vector3.UnitZ);
            if(Skin(on) is { } cloud && cloud.Vertices.Count > 0 && cloud.Rest.TryGetValue(joint, out var rest)) {
                // the skin nearest where the pose has the palm (the body at rest: the joint's turned axes are the model's own there)
                var want = rest.At + at;
                var best = float.MaxValue;
                SkinVertex? found = null;
                foreach(var v in cloud.Vertices) {
                    var far = Vector3.DistanceSquared(v.Rest, want);
                    if(far < best) { best = far; found = v; }
                }
                // (only skin right by where the pose has the palm: further off it's some other part - the pose's own spot stays)
                var near = 0.06f * (spot < 2 ? e.DUnit : e.KUnit);
                var moved = MathF.Sqrt(best);
                var took = found != null && moved < near;
                Log.Information($"[carry] fit {new OurText(CarryData.Names[one.Kind])} spot {spot} on {joint}: pose ({at.X:0.000}, {at.Y:0.000}, {at.Z:0.000}), nearest skin {moved:0.000} off{(took ? " - taken" : " - too far, pose's kept")}");
                if(took) { at = found!.Rest - rest.At; facing = SafeNormal(found.RestNormal, facing); }
            } else {
                made.Snapped = false;
                RequestSkin(on);
                if(fit == null || stale) Log.Information($"[carry] fit {new OurText(CarryData.Names[one.Kind])} spot {spot} on {joint}: no skin read yet - the pose's own spot for now");
            }
            made.Joint[spot] = joint;
            made.At[spot] = at;
            made.Out[spot] = facing;
        }
        one.Fit = made;
    }

    /// <summary>One you carry (or have asked to).</summary>
    internal sealed class CarryOne {
        public nint Target;
        public string To = string.Empty;     // (a pair: their character's hash - empty: an NPC, your test copy)
        public string Name = string.Empty;
        public int Kind, Slot;               // (Slot: their place round you - where their own character keeps, and how late it follows)
        public bool SaidNotSo;               // (that way of carrying them isn't said yes to - you've been told)
        public double BackAt = -100;         // (when they were taken up, or last back after being gone)
        public bool WasOn, On;               // (WasOn: they'd said yes - their yes gone again is them getting down)
        public double FarSince = -1, GoneSince = -1;   // (GoneSince: not there, or not a pair just now)
        public CarryFit? Fit;                // (where the holding hands go - CarryFitUpdate)
    }

    private const int CarryMost = 4;
    private const double CarryGrace = 6;     // (s: gone, or their yes only missing, for a moment)
    // (the way each next one is carried to begin with: all four fit on one carrier, more or less)
    private static readonly int[] CarryFirstKind = { 0, 1, 3, 4 };
    private readonly List<CarryOne> carries = new();
    private nint carriedByOwner;              // the pair carrying you, agreed: you walk with them (WalkWithPair.cs)
    private int carriedSlot;                  // (...and which of theirs you are)
    private readonly HashSet<string> carryOnce = new();
    private readonly HashSet<string> tailDragOnce = new();   // (a yes once to being dragged by the tail: its own - not one to being carried)
    private readonly Dictionary<string, DateTime> carryDenied = new();
    private string carryAsking = string.Empty;
    private bool carryAskingLewd;             // (...said yes to, but not to the 18+ way of it)
    private bool carryAskingByTail;           // (...to drag you along by your tail, not to carry you - TailDrag.cs)

    internal readonly record struct CarryPair(nint Carrier, nint Carried, int Kind, float Weight, float T, float Size, bool Drag, Vector3 DragAt, Quaternion DragTurn, bool Loose, CarryFit? Fit);
    internal sealed class CarryEase { public int Kind; public float W, DragFloor, DragYaw, T, KUnit, DUnit; public nint Carrier, Carried; public bool DragOn, DragYawOn; public Vector3 DragAt; public CarryFit? Fit; }
    private readonly Dictionary<(nint, nint), CarryEase> carryEase = ByAddress.Map<(nint, nint), CarryEase>(k => k.Item1, k => k.Item2);

    private const float CarryLooseWithin = 18f;   // (metres from the camera)
    private const float CarryPickUpWithin = 2f;   // (how close you have to stand to pick someone up)

    private int CarryCount => carries.Count;   // (including the ones still asked about)
    private bool CarryWaiting => carries.Exists(static c => !c.On && c.To.Length > 0);
    private nint CarriedBy => carriedByOwner;
    private int CarriedSlot => carriedSlot;
    private void EndCarryFollow() => carriedByOwner = 0;

    private bool CarryTarget(nint who, bool includeAsking = false) {
        foreach(var c in carries) if(c.Target == who && (includeAsking || c.On)) return true;
        return false;
    }

    private bool CarryInvolves(nint actor) => CarryOf(actor) != null;

    /// <summary>The one of yours this character is (them, or their copy).</summary>
    private CarryOne? CarryOf(nint actor) {
        if(actor == 0 || carries.Count == 0) return null;
        var real = companions.PairOfCopy(actor) is var r and not 0 ? r : actor;
        foreach(var c in carries) if(c.Target == actor || c.Target == real || (companions.PairOfCopy(c.Target) is var other and not 0 && other == real)) return c;
        return null;
    }

    private bool ICarry(RemotePlayer remote) {
        foreach(var c in carries) if(c.On && c.To.Length > 0 && RemoteFor(c.Target) == remote) return true;
        return false;
    }

    private bool CarriesMe(RemotePlayer remote) => carriedByOwner != 0 && remote.Owner == carriedByOwner;

    /// <summary>You're carrying someone (agreed).</summary>
    private bool CarryingNow {
        get {
            foreach(var c in carries) if(c.On) return true;
            return false;
        }
    }

    /// <summary>(LeadWalk.cs) The ones you carry: led - their own characters keep round you.</summary>
    private void CarryLed(HashSet<nint> holding) {
        foreach(var c in carries) if(c.On && ObjectAlive(c.Target)) holding.Add(LedKey(c.Target));
    }

    /// <summary>(LeadWalk.cs) Which place round you this led one has, carried by you (-1: not carried).</summary>
    private int CarrySlotOf(nint who) => CarryOf(who) is { On: true } c && LedKey(c.Target) == who ? c.Slot : -1;

    /// <summary>Where each one's own character keeps, round the carrier: in front, front left, front right, behind -
    /// apart from each other, and each facing the carrier (so that's where they stand once put down).</summary>
    internal static float CarryAngle(int slot) => slot switch { 1 => 1.05f, 2 => -1.05f, 3 => MathF.PI, _ => 0f };

    // ---------------------------------------------------------------- the commands

    /// <summary>/slappy carry: your target picked up (a pair: asked first; up to four at once) - one you carry targeted:
    /// put down. Carried yourself (and not carrying, or your carrier targeted): you get down. Nobody targeted, carrying:
    /// the list.</summary>
    internal void CarryCommand(int wantSlot = -1) {
        if(Objects.LocalPlayer is not { } self) return;
        var who = Targets.Target is { } target && target.Address != self.Address ? (companions.PairOfCopy(target.Address) is var real and not 0 ? real : target.Address) : 0;
        if(who != 0 && CarryOf(who) is { } held) { CarryStopOne(held, "put down."); return; }
        unsafe { if(who != 0 && (IsMinion(who) || Pose(who, out _) == null)) { Say("[Slappy & Grabby] only someone with a body like yours can be carried."); return; } }
        var onCarrier = who != 0 && carriedByOwner != 0 && (who == carriedByOwner || RemoteFor(who) is { } aimed && aimed.Owner == carriedByOwner);
        if(carriedByOwner != 0 && (onCarrier || (who == 0 && carries.Count == 0)) && RemoteFor(carriedByOwner) is { } by) {
            carryDenied[by.Uid] = DateTime.UtcNow.AddSeconds(20);
            carryOnce.Remove(by.Uid);
            Say("[Slappy & Grabby] you got down - they can't pick you up again for 20 seconds.");
            return;
        }
        if(who == 0) {
            if(carries.Count > 0) carryWindow.IsOpen = true;
            else Say("[Slappy & Grabby] target who to carry first.");
            return;
        }
        // (dragging someone by the tail: that hand let go of first - not both at once)
        if(tailDrag is { } dragging) { Say($"[Slappy & Grabby] you're dragging {dragging.Name} by the tail - let go of their tail first (/slappy tail on them)."); return; }
        if(carries.Count >= CarryMost) { Say($"[Slappy & Grabby] you carry {CarryMost} already - put someone down first (/slappy carries)."); return; }
        if(!config.Enabled) { Say("[Slappy & Grabby] the plugin is off."); return; }
        if(NoFollowHere || Client.IsGPosing) { Say("[Slappy & Grabby] no carrying in a duty, PvP or GPose."); return; }
        if(SelfRiding()) { Say("[Slappy & Grabby] not from a mount."); return; }
        if(Root(self, out var here, out _, out _) && Root(who, out var there, out _, out _) && Vector3.Distance(here, there) > CarryPickUpWithin) {
            Say("[Slappy & Grabby] too far away - stand right by them to pick them up.");
            return;
        }
        if(LocalOne(who)) {
            var copy = CarryStart(who, string.Empty, wantSlot);
            Say($"[Slappy & Grabby] carrying your {(IsActor(who) ? "actor" : "copy")}: {CarryData.Names[copy.Kind]}. /slappy cpose: another way. /slappy carry on them: put down.");
            return;
        }
        // an NPC: just picked up (nobody to ask) - on your screen only, like one led by the hand
        if(!IsPlayer(who)) {
            // (a minion drawn as a person: carried - Humanized.cs)
            if((IsCompanion(who) && !IsHumanizedPet(who)) || !CarryBodyOk(who)) { Say("[Slappy & Grabby] that one can't be carried (it needs a person's body)."); return; }
            var npc = CarryStart(who, string.Empty, wantSlot);
            Say($"[Slappy & Grabby] carrying {npc.Name}: {CarryData.Names[npc.Kind]}. /slappy cpose: another way. /slappy carry on them: put down.");
            return;
        }
        if(IdentOf(who) is not { Length: > 0 } ident) { Say("[Slappy & Grabby] other players: only your pairs can be carried."); return; }
        if(RemoteFor(who) is not { } remote) {
            if(PairUidHere(ident, out var why) is not { } uid) { Say($"[Slappy & Grabby] can't carry {NameOf(who)}: {why}"); return; }
            if(!remotes.ContainsKey(uid)) remotes[uid] = new RemotePlayer { Uid = uid };
            remote = remotes[uid];
        }
        if(remote.Carry.Has(MyIdent())) { Say($"[Slappy & Grabby] {NameOf(who)} is asking to carry you - answer that first."); return; }
        var asked = CarryStart(who, ident, wantSlot);
        Say($"[Slappy & Grabby] asked {asked.Name} - once they accept you carry them. /slappy carry on them again: never mind.");
    }

    private CarryOne CarryStart(nint who, string ident, int wantSlot = -1) {
        var slot = 0;
        while(slot < CarryMost - 1 && carries.Any(c => c.Slot == slot)) slot++;
        if(wantSlot >= 0 && wantSlot < CarryMost && !carries.Any(c => c.Slot == wantSlot)) slot = wantSlot;   // (the place clicked in the list)
        var one = new CarryOne { Target = who, To = ident, Name = NameOf(who), Slot = slot, BackAt = clock.Elapsed.TotalSeconds, Kind = CarryFirstKind[Math.Clamp(slot, 0, CarryFirstKind.Length - 1)] };
        carries.Add(one);
        // (a hand of yours on them: let go - your arms are the carry's)
        foreach(var h in hands) if(h is { Releasing: false } && (h.Actor == who || companions.PairOfCopy(h.Actor) == who)) h.LetGo(HandRelease.OtherUse);
        carryWindow.IsOpen = true;
        return one;
    }

    private void CarryStopOne(CarryOne one, string why) {
        if(!carries.Remove(one)) return;
        if(why.Length > 0) Say($"[Slappy & Grabby] {one.Name}: {why}");
    }

    private void StopCarryTarget(nint who) {
        foreach(var c in carries)
            if(c.Target == who) { CarryStopOne(c, string.Empty); return; }
    }

    /// <summary>Everyone you carry: put down.</summary>
    internal void CarryStop(string why) {
        if(carries.Count == 0) return;
        carries.Clear();
        if(why.Length > 0) Say($"[Slappy & Grabby] carrying: {why}");
    }

    /// <summary>All of it over (let go of everything): whom you carry is put down, and you get down.</summary>
    internal void CarryStopAll() {
        CarryStop(string.Empty);
        var mine = MyIdent();
        var self = Objects.LocalPlayer?.Address ?? 0;
        foreach(var remote in remotes.Values) {
            // (and dragged by the tail: you pull free - TailDrag.cs)
            if(!remote.Carry.Has(mine) && !(self != 0 && DragsMyTail(remote, self, false))) continue;
            carryDenied[remote.Uid] = DateTime.UtcNow.AddSeconds(20);
            carryOnce.Remove(remote.Uid);
            tailDragOnce.Remove(remote.Uid);
        }
    }

    /// <summary>(The carry window's right click) straight to this way of carrying.</summary>
    private void CarrySetKind(CarryOne one, int kind) {
        if(kind < 0 || kind >= CarryData.Poses.Length || kind == one.Kind) return;
        if(!CarryKindOk(kind, Objects.LocalPlayer?.Address ?? 0, one.Target)) { Say($"[Slappy & Grabby] {CarryData.Names[kind]}: not with a Lalafell."); return; }
        one.Kind = kind;
        Say($"[Slappy & Grabby] {one.Name}: {CarryData.Names[one.Kind]}.");
    }

    private void CarryNext(CarryOne one) {
        var place = Array.IndexOf(CarryData.Order, one.Kind);
        var me = Objects.LocalPlayer?.Address ?? 0;
        for(var step = 1; step <= CarryData.Order.Length; step++) {
            one.Kind = CarryData.Order[(place + step) % CarryData.Order.Length];
            if(CarryKindOk(one.Kind, me, one.Target)) break;
        }
        Say($"[Slappy & Grabby] {one.Name}: {CarryData.Names[one.Kind]}.");
    }

    /// <summary>A way of carrying these two may be posed in: the 18+ one never with a Lalafell, whichever way round.</summary>
    internal static bool CarryKindOk(int kind, nint carrier, nint carried) =>
        kind != CarryData.UpsideDown || (carrier != 0 && carried != 0 && !DrawnLalafell(carrier) && !DrawnLalafell(carried) && !PassedOut.Is(carrier) && !PassedOut.Is(carried));

    /// <summary>/slappy cpose, carrying: the next way of carrying - the one of yours you've targeted, else the first.
    /// False: no carrying going on.</summary>
    private bool NextCarryPose() {
        if(carries.Count == 0) {
            if(carriedByOwner == 0) return false;
            Say("[Slappy & Grabby] the one carrying you picks how (/slappy carry gets you down).");
            return true;
        }
        CarryNext(Targets.Target is { } target && CarryOf(target.Address) is { } aimed ? aimed : carries.OrderBy(c => c.Slot).First());
        return true;
    }

    private bool CarryWhitelisted(string uid) => ConsentFor(uid, static p => p.CarryOk, static a => a.CarryOk, config.DefCarryOk);

    /// <summary>What you've set for someone: a pair's own ticks - an auto pair's - and for anyone you've set nothing for
    /// yet, your default (the cog's Consent tab).</summary>
    private bool ConsentFor(string uid, Func<SyncPair, bool> pair, Func<AutoPairPref, bool> auto, bool unset) {
        foreach(var p in config.SyncPairs) if(p.Uid == uid) return pair(p);
        return AutoPrefForUid(uid) is { } known ? auto(known) : unset;
    }
    private bool CarryAccepted(string uid) => !(carryDenied.TryGetValue(uid, out var until) && until > DateTime.UtcNow) && (carryOnce.Contains(uid) || CarryWhitelisted(uid));
    // (dragged by the tail: the same tick and no, its own yes once)
    private bool TailDragAccepted(string uid) => !(carryDenied.TryGetValue(uid, out var until) && until > DateTime.UtcNow) && (tailDragOnce.Contains(uid) || CarryWhitelisted(uid));

    private (bool Carry, bool Tail) CarryOnceFor(string uid) => (carryOnce.Contains(uid), tailDragOnce.Contains(uid));

    private void RestoreCarryOnce(string uid, bool carry, bool tail) {
        if(carry) { carryOnce.Add(uid); OnceOn('c', uid, true); }
        if(tail) { tailDragOnce.Add(uid); OnceOn('t', uid, true); }
    }

    private void ForgetCarry(string uid) {
        carryOnce.Remove(uid);
        tailDragOnce.Remove(uid);
        if(carryAsking == uid) carryAsking = string.Empty;
    }

    // ---------------------------------------------------------------- the list (/slappy carries)

    private Window carryWindow = null!;
    private Window MakeCarryWindow() => carryWindow = new CarryWindow(this);
    private void ToggleCarryWindow() => carryWindow.Toggle();

    // (a row can put someone down while the list is being drawn)
    private (nint Target, string Name, bool On)[] CarryRows() {
        if(carries.Count == 0) return [];
        var rows = new (nint, string, bool)[carries.Count];
        for(var i = 0; i < rows.Length; i++) {
            var c = carries[i];
            rows[i] = (c.Target, c.Name, c.On);
        }
        return rows;
    }

    internal sealed class CarryWindow(Plugin plugin)
        : ZoomWindow("Carrying###GrabbySlappyCarry", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse) {
        protected override void DrawBody() {
            var scale = UiScale;
            if(plugin.carries.Count == 0) { IsOpen = false; return; }
            // four places, like the leashes' window: someone there - their name (a click: the next way of carrying
            // them) and a red x beside it (put down); nobody - a click picks your target up into it
            var width = MathF.Max(195 * scale, ImGui.GetFontSize()*13f);
            var full = width * 2 + ImGui.GetStyle().CellPadding.X * 4;
            Look.PanelHeading("Carrying",FontAwesomeIcon.PeopleCarry,full);
            var height = 26 * scale;
            CarryOne? down = null;
            // (as wide as its columns, whatever the window is now: as wide as the window, it was cut off when it grew - and
            // the window, sized to what's drawn, never grew to fit)
            if(ImGui.BeginTable("##carried", 2, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoHostExtendX, new Vector2(width * 2 + ImGui.GetStyle().CellPadding.X * 4, 0))) {
                ImGui.TableSetupColumn("##a", ImGuiTableColumnFlags.WidthFixed, width);
                ImGui.TableSetupColumn("##b", ImGuiTableColumnFlags.WidthFixed, width);
                for(var slot = 0; slot < CarryMost; slot++) {
                    if(slot % 2 == 0) ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    CarryOne? one = null;
                    foreach(var c in plugin.carries) if(c.Slot == slot) one = c;
                    var label = $"{slot + 1}.  {(one != null ? (one.Name.Length > 0 ? one.Name : "?") + (one.On ? string.Empty : "  (asking)") : "Pick up target")}##carry{slot}";
                    if(one != null) ImGui.PushStyleColor(ImGuiCol.Button, Look.PanelSelection);
                    var clicked = ImGui.Button(label, new Vector2(one != null ? width - height - 3 * scale : width, height));
                    if(one != null) ImGui.PopStyleColor();
                    if(one == null) {
                        if(ImGui.IsItemHovered()) PluginTip.Show(null, "Stand next to your target.", ("Pick up here", "LMB"));
                        if(clicked) plugin.CarryCommand(slot);
                        ImGui.TextDisabled(" ");
                        continue;
                    }
                    if(ImGui.IsItemHovered()) PluginTip.Show(CarryData.Names[Math.Clamp(one.Kind, 0, CarryData.Names.Length - 1)], "Cycle poses with /slappy cpose while targeting them.",
                        ("Next pose", "LMB"), ("Choose pose", "RMB"));
                    if(clicked) plugin.CarryNext(one);
                    // (a right click: every way of carrying, to pick one straight off)
                    if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) ImGui.OpenPopup($"##carrykinds{slot}");
                    if(PluginTip.BeginPopup($"##carrykinds{slot}")) {
                        foreach(var kind in CarryData.Order)
                            if(CarryKindOk(kind, Objects.LocalPlayer?.Address ?? 0, one.Target) && ImGui.Selectable($"{CarryData.Names[kind]}##carrykind{slot}_{kind}", kind == one.Kind)) plugin.CarrySetKind(one, kind);
                        PluginTip.EndPopup();
                    }
                    ImGui.SameLine(0, 3 * scale);
                    if(Look.ActionButton($"##down{slot}",FontAwesomeIcon.Times,null,new Vector2(height),false,Look.Coral,Look.Stop)) down = one;
                    if(ImGui.IsItemHovered()) PluginTip.Text($"Put {one.Name} down");
                    ImGui.TextDisabled(CarryData.Names[Math.Clamp(one.Kind, 0, CarryData.Names.Length - 1)]);
                }
                ImGui.EndTable();
            }
            if(down != null) plugin.CarryStopOne(down, "put down.");
            if(plugin.carries.Count > 1 && Look.ToolButton("Put everyone down",FontAwesomeIcon.Stop,full,Look.Coral)) plugin.CarryStop("everyone put down.");
            plugin.CarryDevDraw(full);
        }
    }

    // (dev: the carried one moved off where a way of carrying has them - metres, to the carrier's left / up / forward of the
    // carrier; on this screen only, never sent, gone on a reload - for finding what each build of body needs)
    private Vector3[]? carryNudges;   // (X: left, Y: up, Z: forward - per way of carrying; kept in your settings, sent with what you carry)
    private Vector3[] CarryNudges {
        get {
            if(carryNudges != null) return carryNudges;
            carryNudges = new Vector3[CarryMost * CarryData.Poses.Length];   // (by place round you, then by way of carrying)
            var kept = config.CarryNudges;
            if(kept != null)
                for(var i = 0; i < carryNudges.Length; i++) {
                    var from = CarryKeptAt(i, kept.Length);
                    if(from < 0 || from * 3 + 2 >= kept.Length) continue;
                    var v = new Vector3(kept[from * 3], kept[from * 3 + 1], kept[from * 3 + 2]);
                    if(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)) carryNudges[i] = Vector3.Clamp(v, new Vector3(-2f), new Vector3(2f));
                }
            return carryNudges;
        }
    }

    private Vector3[]? carryTurns;   // (X: tip forward / back, Y: turn, Z: roll - degrees, per way of carrying as the nudges)
    private Vector3[] CarryTurns {
        get {
            if(carryTurns != null) return carryTurns;
            carryTurns = new Vector3[CarryMost * CarryData.Poses.Length];
            var kept = config.CarryTurns;
            if(kept != null)
                for(var i = 0; i < carryTurns.Length; i++) {
                    var from = CarryKeptAt(i, kept.Length);
                    if(from < 0 || from * 3 + 2 >= kept.Length) continue;
                    var v = new Vector3(kept[from * 3], kept[from * 3 + 1], kept[from * 3 + 2]);
                    if(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)) carryTurns[i] = Vector3.Clamp(v, new Vector3(-180f), new Vector3(180f));
                }
            return carryTurns;
        }
    }

    /// <summary>How far a carry slider moves a pixel: shift held, ten times that - alt, a tenth.</summary>
    internal static float CarryDragStep(float step) => ImGui.GetIO().KeyShift ? step * 10f : ImGui.GetIO().KeyAlt ? step * 0.1f : step;

    /// <summary>A kept nudge or turn from before there were this many ways of carrying: where it was then, by place and way.</summary>
    internal static int CarryKeptAt(int i, int keptLength) {
        var stride = keptLength / 3 / CarryMost;   // (ways of carrying when they were kept)
        if(stride <= 0 || keptLength != stride * CarryMost * 3) return i;
        int slot = i / CarryData.Poses.Length, kind = i % CarryData.Poses.Length;
        return kind < stride ? slot * stride + kind : -1;
    }

    internal static int CarryNudgeAt(int slot, int kind) => slot >= 0 && slot < CarryMost && kind >= 0 && kind < CarryData.Poses.Length ? slot * CarryData.Poses.Length + kind : -1;

    private void CarryNudgesKeep() {
        var all = CarryNudges;
        var kept = new float[all.Length * 3];
        for(var i = 0; i < all.Length; i++) { kept[i * 3] = all[i].X; kept[i * 3 + 1] = all[i].Y; kept[i * 3 + 2] = all[i].Z; }
        config.CarryNudges = kept;
        var turns = CarryTurns;
        var keptTurns = new float[turns.Length * 3];
        for(var i = 0; i < turns.Length; i++) { keptTurns[i * 3] = turns[i].X; keptTurns[i * 3 + 1] = turns[i].Y; keptTurns[i * 3 + 2] = turns[i].Z; }
        config.CarryTurns = keptTurns;
        Save();
    }

    private int carryNudgeSlot = -1;   // (which of the ones you carry the sliders move)

    private void CarryDevDraw(float full) {
        CarryOne? one = null, first = null;
        var count = 0;
        foreach(var c in carries) {
            if(!c.On) continue;
            count++;
            if(first == null || c.Slot < first.Slot) first = c;
            if(c.Slot == carryNudgeSlot) one = c;
        }
        one ??= first;
        if(one == null || CarryNudgeAt(one.Slot, one.Kind) is not (>= 0 and var at)) return;
        carryNudgeSlot = one.Slot;
        Look.PanelHeading("Position and rotation",FontAwesomeIcon.ArrowsAlt,full);
        if(count > 1)
            foreach(var c in carries.OrderBy(c => c.Slot)) {
                if(!c.On) continue;
                if(ImGui.RadioButton($"{c.Slot + 1}. {(c.Name.Length > 0 ? c.Name : "?")}##carrynudge{c.Slot}", c.Slot == carryNudgeSlot)) carryNudgeSlot = c.Slot;
                ImGui.SameLine();
            }
        if(count > 1) ImGui.NewLine();
        var keep = false;
        ref var off = ref CarryNudges[at];
        ref var turn = ref CarryTurns[at];
        // (where: on the left - turned: on the right, row by row)
        if(ImGui.BeginTable("##carrynudges", 2, ImGuiTableFlags.SizingFixedFit)) {
            void Row(string move, ref float m, string turnLabel, ref float r) {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(110 * UiScale);
                // (dragged, not slid: a millimetre a pixel - fine enough to set a hand just so; shift: faster, alt: finer still; ctrl+click to type one)
                ImGui.DragFloat(move, ref m, CarryDragStep(0.001f), -2f, 2f, "%.3f m");
                keep |= ImGui.IsItemDeactivatedAfterEdit();
                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(110 * UiScale);
                ImGui.DragFloat(turnLabel, ref r, CarryDragStep(0.2f), -180f, 180f, "%.1f\u00b0");
                keep |= ImGui.IsItemDeactivatedAfterEdit();
            }
            Row("left / right##carrydevx", ref off.X, "tip fwd / back##carryrotx", ref turn.X);
            Row("up / down##carrydevy", ref off.Y, "turn##carryroty", ref turn.Y);
            Row("forward / back##carrydevz", ref off.Z, "roll##carryrotz", ref turn.Z);
            ImGui.EndTable();
        }
        off = Vector3.Clamp(off, new Vector3(-2f), new Vector3(2f));
        turn = Vector3.Clamp(turn, new Vector3(-180f), new Vector3(180f));
        if(Look.ToolButton("Reset position",FontAwesomeIcon.Redo,full,Look.PanelAccent,
            hint:"Reset position and rotation for this slot and pose.")) { off = default; turn = default; keep = true; }
        if(keep) CarryNudgesKeep();
    }

    // ---------------------------------------------------------------- GPose

    /// <summary>One actor carried by another: how (its own way of carrying, and where the hands go) and moved / turned off that.</summary>
    internal sealed class SceneCarry(nint carrier, nint carried, int kind) {
        internal nint Carrier => carrier;
        internal nint Carried => One.Target;
        internal CarryOne One { get; } = new() { Target = carried, Kind = kind, On = true };
        // (the window and IPC pick by place in the list, the pose goes by kind)
        internal int Way {
            get => Math.Max(Array.IndexOf(CarryData.Order, One.Kind), 0);
            set => One.Kind = CarryData.Order[value];
        }
        public Vector3 Nudge, Turn;         // (left / up / forward, metres - tipped / turned / rolled, degrees: as the carry window's sliders)
    }
    private readonly List<SceneCarry> sceneCarries = new();
    private ReadOnlySpan<SceneCarry> SceneCarries => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(sceneCarries);
    private bool SceneCarryFull => sceneCarries.Count >= 8;

    internal void SceneCarryAdd(nint carrier, nint carried, int? way = null) {
        if(carrier == 0 || carried == 0 || carrier == carried) return;
        sceneCarries.RemoveAll(c => c.Carried == carried || (c.Carrier == carried && c.Carried == carrier));   // (carried by one at a time - never by the one they carry)
        if(!SceneCarryFull) sceneCarries.Add(new SceneCarry(carrier, carried, way is { } pick ? CarryData.Order[pick] : CarryFirstKind[0]));
    }

    internal void SceneCarryRemove(nint carrier, nint carried) => sceneCarries.RemoveAll(c => c.Carrier == carrier && c.Carried == carried);
    private void ClearScene() => sceneCarries.Clear();

    // ---------------------------------------------------------------- every frame (UI)

    internal readonly record struct ActiveCarry(nint Carrier, nint Carried, int Kind, CarryFit? Fit);
    internal readonly record struct CarryRequests(nint By, int Slot, string Asking, bool Lewd);

    private void ClearCarryPoses() {
        scene.Publish(Carries.None);
        carryEase.Clear();
    }

    private void CarryWithoutPlayer() {
        EndCarryFollow();
        carryAsking = string.Empty;
        foreach(var c in carries) c.On = false;
        ClearCarryPoses();
    }

    private void FindMyCarries(nint self, string mine, bool off, double now, List<ActiveCarry> active) {
        if(carries.Count == 0) return;
        if(off) { CarryStop("everyone put down."); return; }

        // yours: each one - gone, or far off for a while: over; a pair: once they've said yes
        using var lent = Spare.List(carries, out var ordered);
        ordered.Sort(static (a, b) => a.Slot.CompareTo(b.Slot));   // (by place: your arms hold the lowest-numbered one)
        foreach(var one in ordered) {
            one.On = false;
            // (a pair gone for a moment - their clothes put on anew by another sync plugin, a dropped connection: waited for, as a DPS does)
            if(one.To.Length > 0 && !ObjectAlive(one.Target) && byIdent.TryGetValue(one.To, out var again) && again != 0) one.Target = again;
            if(!ObjectAlive(one.Target) || (one.To.Length > 0 && RemoteFor(one.Target) == null)) {
                if(one.To.Length > 0 && one.GoneSince < 0) one.GoneSince = now;
                if(one.To.Length == 0 || now - one.GoneSince > CarryGrace) CarryStopOne(one, "gone - not carried any more.");
                continue;
            }
            var wasGone = one.GoneSince >= 0;
            if(wasGone) { one.GoneSince = -1; one.BackAt = now; }
            // (on a mount - you, or them (the real one behind a copy): put down, as hand holding and leashes end - MountRelease.cs)
            if(Mounted(self) || Mounted(companions.RealOf(one.Target) is var copyOf and not 0 ? copyOf : one.Target)) { CarryStopOne(one, "on a mount - put down."); continue; }
            if(Root(self, out var here, out _, out _) && Root(one.Target, out var there, out _, out _)) {
                if(Vector3.Distance(here, there) > 20f) {
                    if(one.FarSince < 0) one.FarSince = now;
                    else if(now - one.FarSince > 2) { CarryStopOne(one, "too far apart - not carried any more."); continue; }
                } else one.FarSince = -1;
            }
            if(one.To.Length == 0) one.On = true;   // (an NPC, your test copy: nobody to ask)
            else if(RemoteFor(one.Target) is { } theirs) {
                if(theirs.Carry.Accepts.Contains(mine) && !theirs.Carry.TailOnly.Contains(mine)) {
                    if(!one.WasOn) Say($"[Slappy & Grabby] {one.Name} said yes - you carry them: {CarryData.Names[one.Kind]}. /slappy cpose (them targeted) or their name in /slappy carries: another way.");
                    one.WasOn = true;
                    one.On = true;
                } else if(one.WasOn && !theirs.Carry.Denies.Contains(mine) && now - one.BackAt < CarryGrace) { }   // (just taken up again, just back: their yes from before went, the one to this is on its way)
                else if(one.WasOn) { CarryStopOne(one, "got down."); continue; }
                else if(theirs.Carry.Denies.Contains(mine)) { CarryStopOne(one, "said no."); continue; }
            }
            var kindNow = one.Kind;
            if(one.On && kindNow == CarryData.UpsideDown && RemoteFor(one.Target) is { } asked && asked.Carry.NotThatWay.Contains(mine)) {
                kindNow = 0;
                if(!one.SaidNotSo) Say($"[Slappy & Grabby] asked {one.Name} about that way of carrying them - as a bride till they say yes.");
                one.SaidNotSo = true;
            } else if(one.Kind != CarryData.UpsideDown) one.SaidNotSo = false;
            if(one.On) active.Add(new(self, one.Target, kindNow, one.Fit));
        }
    }

    private CarryRequests FindPairCarries(nint self, string mine, bool off, List<ActiveCarry> active) {
        nint by = 0;
        var bySlot = 0;
        var asking = string.Empty;
        var askingLewd = false;
        // the pairs': each one's carrying you (if you said yes) or other pairs (if those did)
        if(!off)
            foreach(var remote in remotes.Values) {
                var side = remote.Carry;
                if(remote.Owner == 0 || side.Carries.Count == 0) { side.Said = false; continue; }
                var withMe = false;
                foreach(var (to, kind, slot, theirFit) in side.Carries) {
                    if(kind < 0 || kind >= CarryData.Poses.Length) continue;
                    if(to == mine) {
                        withMe = true;
                        if(CarryOf(remote.Owner) != null) continue;   // (one you carry: not carrying you at the same time)
                        if(!CarryAccepted(remote.Uid)) {
                            if(!(carryDenied.TryGetValue(remote.Uid, out var until) && until > DateTime.UtcNow) && (asking.Length == 0 || remote.Uid == carryAsking)) (asking, askingLewd) = (remote.Uid, false);   // (the one already asked about stays. Asked for this, not for the 18+ way someone before them wants)
                            continue;
                        }
                        if(by != 0) continue;   // (carried by one at a time)
                        by = remote.Owner;
                        bySlot = slot;
                        var lewd = kind == CarryData.UpsideDown && !LewdOk(remote.Uid);   // (the 18+ way: a yes of its own)
                        if(lewd && asking.Length == 0 && !(lewdDenied.TryGetValue(remote.Uid, out var lewdNo) && lewdNo > DateTime.UtcNow)) { asking = remote.Uid; askingLewd = true; }
                        active.Add(new(remote.Owner, self, lewd ? 0 : kind, theirFit));
                        if(!side.Said) {
                            side.Said = true;
                            Say($"[Slappy & Grabby] {NameOf(remote.Owner)} carries you. /slappy carry gets you down.");
                        }
                        continue;
                    }
                    if(!byIdent.TryGetValue(to, out var whom) || whom == 0) continue;
                    if(RemoteFor(whom) is not { } other || other == remote || other.Owner == 0 || IdentOf(remote.Owner) is not { Length: > 0 } from || !other.Carry.Accepts.Contains(from) || other.Carry.TailOnly.Contains(from)) continue;
                    active.Add(new(remote.Owner, other.Owner, kind == CarryData.UpsideDown && other.Carry.NotThatWay.Contains(from) ? 0 : kind, theirFit));
                }
                if(!withMe) side.Said = false;
            }
        return new(by, bySlot, asking, askingLewd);
    }

    private void FindSceneCarries(List<ActiveCarry> active) {
        if(sceneCarries.Count == 0) return;
        sceneCarries.RemoveAll(c => !Client.IsGPosing || !ObjectAlive(c.Carrier) || !ObjectAlive(c.Carried));
        foreach(var c in sceneCarries) active.Add(new(c.Carrier, c.Carried, c.One.Kind, c.One.Fit));
    }

    private string TailDragAsking(nint self) {
        // (a pair's hand on your tail to drag you along by it - asked as carrying is: TailDrag.cs)
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && DragsMyTail(remote, self, false) && !TailDragAccepted(remote.Uid) &&
               !(carryDenied.TryGetValue(remote.Uid, out var dragDeniedUntil) && dragDeniedUntil > DateTime.UtcNow)) return remote.Uid;
        return string.Empty;
    }

    private void CarryAnswers(nint self, string mine, CarryRequests pairs, string tail) {
        if(carryOnce.Count > 0 || tailDragOnce.Count > 0) ExpireCarryOnce(self, mine);
        carriedByOwner = pairs.By;
        carriedSlot = pairs.Slot;
        carryAskingByTail = tail.Length > 0;
        carryAsking = carryAskingByTail ? tail : pairs.Asking;
        carryAskingLewd = pairs.Lewd;
        if(carryAsking.Length > 0) DrawCarryPrompt();
    }

    private void ExpireCarryOnce(nint self, string mine) {
        // (whoever stopped asking: their "yes" is used up)
        if(carryOnce.Count > 0) carryOnce.RemoveWhere(uid => !OnceOn('c', uid, remotes.TryGetValue(uid, out var r) && r.Carry.Has(mine)));
        if(tailDragOnce.Count > 0) tailDragOnce.RemoveWhere(uid => !OnceOn('t', uid, remotes.TryGetValue(uid, out var r) && DragsMyTail(r, self, false)));
    }

    private void EaseCarries(nint self, double now, float dt, List<ActiveCarry> active) {
        // who's posed, and how far into it: eased in once they're close, out as it ends - one way of carrying eased out
        // before the next comes in
        using var lent = Spare.List(out List<CarryPair> next);
        foreach(var (carrier, carried, wantKind, fit) in active) {
            // (the 18+ way with a Lalafell either way round - from a pair, say: carried as a bride instead)
            var kind = CarryKindOk(wantKind, carrier, carried) ? wantKind : 0;
            var key = (carrier, carried);
            if(!carryEase.TryGetValue(key, out var e)) carryEase[key] = e = new CarryEase { Kind = kind };
            e.Fit = fit != null && fit.Kind == kind ? fit : null;
            e.Carrier = CarryShown(carrier);
            e.Carried = CarryShown(carried);
            // (picked up from close by; once carried, their own character may be a good way behind - it follows a moment late)
            var near = Root(e.Carrier, out var a, out _, out _) && Root(e.Carried, out var b, out _, out _) && Vector3.Distance(a, b) < (e.W > 0 ? 14f : 4f);
            if(e.Kind != kind) { e.W -= dt / 0.2f; if(e.W <= 0) { e.W = 0; e.Kind = kind; } }
            else e.W = Math.Clamp(e.W + (near ? dt / 0.45f : -dt / 0.3f), 0f, 1f);
            if(e.W > 0 && CarryMeasure(e, dt, out var made)) next.Add(made);
        }
        if(carryEase.Count > active.Count) {
            using var keys = Spare.List(carryEase.Keys, out var easing);
            foreach(var key in easing) {
                if(active.Any(x => x.Carrier == key.Item1 && x.Carried == key.Item2)) continue;
                var e = carryEase[key];
                e.W -= dt / 0.3f;
                if(e.W <= 0 || !ObjectAlive(e.Carrier) || !ObjectAlive(e.Carried)) { carryEase.Remove(key); continue; }
                if(CarryMeasure(e, dt, out var made)) next.Add(made);
            }
        }
        CarryReachLog(now);
        CarryHandFits(self);
        scene.Publish(Carries.Of(scene.Carries, next.Count > 1 ? OrderedCarries(next) : next));
    }

    private void CarryReachLog(double now) {
        // (for the log, while a carry's hands reach for spots: how far each had to go, every couple of seconds)
        if(scene.Carries.Count > 0 && now - carryLoggedAt > 2 && (carryReachOff[0] + carryReachOff[1] + carryReachOff[2] + carryReachOff[3] + carrySeatMoved) > 0) {
            carryLoggedAt = now;
            if(LoggingOn) Log.Debug($"[carry] reach: seat moved {carrySeatMoved:0.000}; carrier L {carryReachOff[0]:0.000} R {carryReachOff[1]:0.000}; carried L {carryReachOff[2]:0.000} R {carryReachOff[3]:0.000} (model units; over {CarryReachMost} of an arm: not reached for)");
            Array.Clear(carryReachOff);
            carrySeatMoved = 0;
        }
    }

    private void CarryHandFits(nint self) {
        // (GPose's own: the same - and moved / turned as its row's sliders have it)
        foreach(var c in sceneCarries)
            if(carryEase.TryGetValue((c.Carrier, c.Carried), out var posedEase) && posedEase.W > 0) {
                CarryFitUpdate(c.One, posedEase);
                if(c.One.Fit != null) { c.One.Fit.Nudge = c.Nudge; c.One.Fit.Turn = c.Turn; }
            }
        // (yours: where the holding hands go, worked out here - once - and sent along)
        foreach(var one in carries)
            if(one.On && carryEase.TryGetValue((self, one.Target), out var mineEase) && mineEase.W > 0) {
                CarryFitUpdate(one, mineEase);
                if(one.Fit != null && CarryNudgeAt(one.Slot, one.Kind) is >= 0 and var nudgeAt) { one.Fit.Nudge = CarryNudges[nudgeAt]; one.Fit.Turn = CarryTurns[nudgeAt]; }
            }
            else if(!one.On) one.Fit = null;
    }

    private static List<CarryPair> OrderedCarries(List<CarryPair> next) {
        // (someone carried who carries someone else: posed as carried first - what they carry hangs on them as they end up)
        int Depth(CarryPair pair) {
            var depth = 0;
            var who = pair.Carrier;
            for(var n = 0; n < 4; n++) {
                var above = next.FindIndex(q => q.Carried == who);
                if(above < 0) break;
                depth++;
                who = next[above].Carrier;
            }
            return depth;
        }
        return next.OrderBy(Depth).ToList();
    }

    /// <summary>One pair as it's to be posed this frame: how much bigger the carrier is (between the two solved sizes), the
    /// carrier's size against the pose's - and, dragged, where on the ground the carried one lies now.</summary>
    private unsafe bool CarryMeasure(CarryEase e, float dt, out CarryPair made) {
        made = default;
        var kPose = Pose(e.Carrier, out _);
        var dPose = Pose(e.Carried, out _);
        if(kPose == null || dPose == null || kPose->Skeleton == null || dPose->Skeleton == null) return false;
        if(!Root(e.Carrier, out var kAt, out var kTurn, out var kScale) || !Root(e.Carried, out _, out _, out var cScale)) return false;
        int kHara = BoneIndex(BodyFor(e.Carrier), kPose, "n_hara"), dHara = BoneIndex(BodyFor(e.Carried), dPose, "n_hara");
        if(kHara < 0 || dHara < 0 || kHara >= kPose->Skeleton->ReferencePose.Length || dHara >= dPose->Skeleton->ReferencePose.Length) return false;
        // (by where each one's hips stand)
        var kHigh = kPose->Skeleton->ReferencePose[kHara].Translation.Y;
        var dHigh = dPose->Skeleton->ReferencePose[dHara].Translation.Y;
        if(!(kHigh > 0.05f) || !(dHigh > 0.05f)) return false;
        var kSize = kHigh / CarryData.CarrierHipsHigh;                      // (the carrier's own units per metre of the pose's)
        var dSize = dHigh / CarryData.CarriedHipsHigh * cScale.Y;           // (the carried one, world, against the pose's)
        var t = Math.Clamp((kSize * kScale.Y / dSize - 1) / 0.3f, 0f, 1f);
        if(!float.IsFinite(t) || !float.IsFinite(dSize)) return false;
        e.T = t; e.KUnit = kSize; e.DUnit = dHigh / CarryData.CarriedHipsHigh;
        var drag = e.Kind == CarryData.Dragged;
        Vector3 dragAt = default;
        var dragTurn = Quaternion.Identity;
        if(!drag) { e.DragOn = false; e.DragYawOn = false; }
        else {
            var same = CarryData.Poses[e.Kind][0];
            var tall = CarryData.Poses[e.Kind][1];
            var grip = Vector3.Lerp(same.Grip, tall.Grip, t) * dSize;
            var reach = MathF.Max(0.2f, MathF.Sqrt(grip.X * grip.X + grip.Z * grip.Z));
            // the ankle they hold (the carrier's right), as it moves
            var ankle = ModelPoint(e.Carrier, BodyFor(e.Carrier), "j_asi_d_r", out var ankleAt) ? kAt + Vector3.Transform(ankleAt * kScale, kTurn) : kAt;
            if(!e.DragOn || Vector3.Distance(e.DragAt, ankle) > 5f) {
                // (to begin with: straight out behind the carrier)
                e.DragAt = ankle + SafeNormal(Horizontal(Vector3.Transform(-Vector3.UnitZ, kTurn)), -Vector3.UnitZ) * reach;
                e.DragFloor = kAt.Y;
                e.DragOn = true;
                e.DragYawOn = false;
            }
            // a trailer: pulled along only once the ankle is further off than they reach - and pushed back, not walked
            // through, when the carrier backs onto them
            var away = Horizontal(e.DragAt - ankle);
            var far = away.Length();
            // (not snapped there: hauled, quickly - their arms take up the difference)
            var hauled = e.DragAt;
            if(far > reach) hauled = ankle + away / far * reach;
            else if(far < reach * 0.6f) hauled = ankle + (far > 0.01f ? away / far : SafeNormal(Horizontal(Vector3.Transform(-Vector3.UnitZ, kTurn)), -Vector3.UnitZ)) * reach * 0.6f;
            e.DragAt += Horizontal(hauled - e.DragAt) * (1 - MathF.Exp(-dt * 16));
            // (never left further behind than their arms can make up)
            var left = Horizontal(e.DragAt - ankle);
            if(left.Length() > reach * 1.12f) e.DragAt = ankle + left / left.Length() * reach * 1.12f;
            // on the ground under them (eased over steps)
            var floor = FloorUnder(new Vector3(e.DragAt.X, kAt.Y, e.DragAt.Z), kAt.Y) is { } ground && MathF.Abs(ground - kAt.Y) < 1.5f ? ground : kAt.Y;
            e.DragFloor += (floor - e.DragFloor) * (1 - MathF.Exp(-dt * 10));
            dragAt = new Vector3(e.DragAt.X, e.DragFloor + (same.HipsHigh + (tall.HipsHigh - same.HipsHigh) * t) * dSize, e.DragAt.Z);
            // turned so the way from their hips to their grip points at the ankle
            var toAnkle = Horizontal(ankle - e.DragAt);
            var yaw = toAnkle.Length() > 0.01f ? MathF.Atan2(toAnkle.X, toAnkle.Z) - MathF.Atan2(grip.X, grip.Z) : e.DragYaw;
            // (swung round to it, not snapped: the body's long, and on the ground)
            e.DragYaw = e.DragYawOn ? e.DragYaw + WrapPi(yaw - e.DragYaw) * (1 - MathF.Exp(-dt * 9)) : yaw;
            e.DragYawOn = true;
            yaw = e.DragYaw;
            dragTurn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw) * Quaternion.Slerp(same.HipsTurn, tall.HipsTurn, t));
            if(!float.IsFinite(dragAt.X) || !float.IsFinite(dragAt.Y) || !float.IsFinite(dragAt.Z) || !float.IsFinite(dragTurn.W)) return false;
        }
        // (what hangs loose only swings near the camera - further off, the pose as it is)
        var loose = !CameraPosition(out var camera) || Vector3.Distance(camera, kAt) < CarryLooseWithin;
        made = new CarryPair(e.Carrier, e.Carried, e.Kind, SmoothStep(e.W), t, kSize, drag, dragAt, dragTurn, loose, e.Fit);
        return true;
    }

    /// <summary>A body the poses fit: a person's skeleton (hips, a chest, arms).</summary>
    private unsafe bool CarryBodyOk(nint actor) {
        var pose = Pose(actor, out _);
        if(pose == null || pose->Skeleton == null) return false;
        var body = BodyFor(actor);
        return BoneIndex(body, pose, "n_hara") >= 0 && BoneIndex(body, pose, "j_sebo_c") >= 0 && BoneIndex(body, pose, "j_ude_a_l") >= 0 && BoneIndex(body, pose, "j_asi_a_l") >= 0;
    }

    /// <summary>An NPC you carry swapped for its copy (LeadWalk.cs: taken out of range, the real one would vanish): the copy is the one carried now.</summary>
    private void CarryRetarget(nint from, nint to) {
        if(!companions.IsNpcCopy(to)) return;
        foreach(var c in carries) if(c.Target == from) c.Target = to;
        foreach(var key in carryEase.Keys.ToArray())
            if(key.Item2 == from) { carryEase[(key.Item1, to)] = carryEase[key]; carryEase.Remove(key); }
    }

    /// <summary>The one drawn for a character: the copy standing in for them (a pair led by the hand, the one leading you), else them.</summary>
    private nint CarryShown(nint actor) {
        var real = companions.PairOfCopy(actor) is var r and not 0 ? r : actor;
        if(Client.IsGPosing && GposeCopyOf(real) is var inGpose and not 0) return inGpose;   // (GPose: its actor for them)
        return companions.CopyOf(real, swappedOnly: true) is var copy and not 0 ? copy : real;
    }

    private void DrawCarryPrompt() {
        if(!remotes.TryGetValue(carryAsking, out var remote) || remote.Owner == 0) return;
        var name = NameOf(remote.Owner);
        if(config.AutoDenyCarry && !config.DefCarryOk) {
            carryDenied[carryAsking] = DateTime.UtcNow.AddSeconds(20);
            if(LoggingOn) Log.Information($"[carry] {APair(remote.Uid)}: denied (auto)");
            carryAsking = string.Empty;
            return;
        }
        if(carryAskingLewd) {
            var so = config.AutoDenyDps && !config.DefDpsOk ? ConsentChoice.Deny : ConsentPrompt("carry", remote, name, "wants to carry you upside down (18+).");
            if(so == ConsentChoice.Always) LewdAlways(carryAsking, name);
            if(so == ConsentChoice.Once) lewdOnce.Add(carryAsking);
            if(so == ConsentChoice.Deny) lewdDenied[carryAsking] = DateTime.UtcNow.AddSeconds(60);
            if(so != ConsentChoice.Pending) carryAsking = string.Empty;
            return;
        }
        var message = carryAskingByTail ? "wants to drag you along by your tail." : "wants to pick you up and carry you.";
        var answer = ConsentPrompt("carry", remote, name, message);
        if(answer == ConsentChoice.Always) {
            // (a pair: its Carry tick; an auto pair: theirs - in the Auto-Pairs list)
            if(config.SyncPairs.FirstOrDefault(p => p.Uid == carryAsking) is { } pair) pair.CarryOk = true;
            else if(AutoPrefMakeForUid(carryAsking, name) is { } auto) { auto.CarryOk = true; auto.Own |= OwnCarry; }
            else (carryAskingByTail ? tailDragOnce : carryOnce).Add(carryAsking);
            Save();
            Log.Information($"[carry] {APair(remote.Uid)}: accepted always");
            carryAsking = string.Empty;
        }
        if(answer == ConsentChoice.Once) {
            (carryAskingByTail ? tailDragOnce : carryOnce).Add(carryAsking);
            Log.Information($"[carry] {APair(remote.Uid)}: accepted");
            carryAsking = string.Empty;
        }
        if(answer == ConsentChoice.Deny) {
            carryDenied[carryAsking] = DateTime.UtcNow.AddSeconds(20);
            Log.Information($"[carry] {APair(remote.Uid)}: denied");
            carryAsking = string.Empty;
        }
    }

    // ---------------------------------------------------------------- sync

    private string CarryState() {
        var text = new StringBuilder();
        var first = true;
        foreach(var c in carries) {
            if(c.To.Length == 0) continue;
            text.Append(first ? ",\"cys\":[[\"" : ",[\"").Append(c.To).Append("\",").Append(c.Kind).Append(',').Append(c.Slot);
            // (where the holding hands go: found on the skin here, so nobody else has to - near/tall, then each spot's place and facing)
            if(c.Fit is { } fit && fit.Kind == c.Kind) {
                text.Append(",[").Append(fit.Near ? 1 : 0);
                for(var spot = 0; spot < 4; spot++) {
                    static string N(float v) => MathF.Round(v, 4).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    text.Append(',').Append(N(fit.At[spot].X)).Append(',').Append(N(fit.At[spot].Y)).Append(',').Append(N(fit.At[spot].Z))
                        .Append(',').Append(N(fit.Out[spot].X)).Append(',').Append(N(fit.Out[spot].Y)).Append(',').Append(N(fit.Out[spot].Z));
                }
                text.Append(',').Append(N2(fit.Nudge.X)).Append(',').Append(N2(fit.Nudge.Y)).Append(',').Append(N2(fit.Nudge.Z));
                text.Append(']');
                static string N2(float v) => MathF.Round(v, 3).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            text.Append(']');
            first = false;
        }
        if(!first) text.Append(']');
        // (how each is turned, on its own: older versions read "cys" as it was)
        var firstTurn = true;
        foreach(var c in carries) {
            if(c.To.Length == 0 || c.Fit is not { } f || f.Kind != c.Kind || f.Turn == default) continue;
            static string D(float v) => MathF.Round(v, 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            text.Append(firstTurn ? ",\"cyr\":[[\"" : ",[\"").Append(c.To).Append("\",").Append(D(f.Turn.X)).Append(',').Append(D(f.Turn.Y)).Append(',').Append(D(f.Turn.Z)).Append(']');
            firstTurn = false;
        }
        if(!firstTurn) text.Append(']');
        var mine = MyIdent();
        var now = DateTime.UtcNow;
        var self = Objects.LocalPlayer?.Address ?? 0;
        List<string>? yes = null, no = null, tailOnly = null, carryOnly = null;
        foreach(var remote in remotes.Values) {
            // (dragging you by the tail: the same yes / no - TailDrag.cs)
            if(remote.Owner == 0 || !(remote.Carry.Has(mine) || (self != 0 && DragsMyTail(remote, self, false))) || IdentOf(remote.Owner) is not { Length: > 0 } ident) continue;
            var carryYes = remote.Carry.Has(mine) && CarryAccepted(remote.Uid) && CarryOf(remote.Owner) == null;
            var dragYes = self != 0 && DragsMyTail(remote, self, false) && TailDragAccepted(remote.Uid);
            if(carryYes || dragYes) (yes ??= new()).Add(ident);
            // (a yes to the one isn't a yes to the other: which it is, on its own - an older version takes it for both)
            if(carryYes != dragYes) (carryYes ? carryOnly ??= new() : tailOnly ??= new()).Add(ident);
            else if(carryDenied.TryGetValue(remote.Uid, out var until) && until > now) (no ??= new()).Add(ident);
        }
        if(yes != null) text.Append(",\"cyk\":[").Append(string.Join(',', yes.Select(i => $"\"{i}\""))).Append(']');
        if(tailOnly != null) text.Append(",\"cyd\":[").Append(string.Join(',', tailOnly.Select(i => $"\"{i}\""))).Append(']');
        if(carryOnly != null) text.Append(",\"cyc\":[").Append(string.Join(',', carryOnly.Select(i => $"\"{i}\""))).Append(']');
        List<string>? notSo = null;
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && remote.Carry.Carries.Exists(c => c.To == mine && c.Kind == CarryData.UpsideDown) && !LewdOk(remote.Uid) && IdentOf(remote.Owner) is { Length: > 0 } ident) (notSo ??= new()).Add(ident);
        if(notSo != null) text.Append(",\"cyb\":[").Append(string.Join(',', notSo.Select(i => $"\"{i}\""))).Append(']');
        if(no != null) text.Append(",\"cyn\":[").Append(string.Join(',', no.Select(i => $"\"{i}\""))).Append(']');
        return text.ToString();
    }

    private void ReceiveCarry(RemotePlayer remote, JsonElement d) {
        var side = remote.Carry;
        side.Carries.Clear();
        side.Accepts.Clear();
        side.Denies.Clear();
        side.TailOnly.Clear();
        side.CarryOnly.Clear();
        side.NotThatWay.Clear();
        if(d.TryGetProperty("cys", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach(var cy in list.EnumerateArray()) {
                if(side.Carries.Count >= CarryMost) break;
                if(cy.ValueKind == JsonValueKind.Array && cy.GetArrayLength() is 3 or 4 && cy[0].ValueKind == JsonValueKind.String &&
                   cy[1].ValueKind == JsonValueKind.Number && cy[1].NumInt32(out var kind) && kind >= 0 && kind < CarryData.Poses.Length &&
                   cy[2].ValueKind == JsonValueKind.Number && cy[2].NumInt32(out var slot) && cy[0].GetString() is { Length: > 0 and <= 96 } to && !side.Has(to)) {
                    CarryFit? fit = null;
                    if(cy.GetArrayLength() == 4 && cy[3].ValueKind == JsonValueKind.Array && cy[3].GetArrayLength() is 25 or 28) {
                        var ok = true;
                        var numbers = cy[3].GetArrayLength();
                        Span<float> n = stackalloc float[28];
                        for(var i = 0; i < numbers; i++) {
                            if(cy[3][i].ValueKind != JsonValueKind.Number || !cy[3][i].NumSingle(out n[i]) || !float.IsFinite(n[i]) || MathF.Abs(n[i]) > 2f) { ok = false; break; }
                        }
                        if(ok) {
                            fit = new CarryFit { Kind = kind, Near = n[0] > 0.5f, Snapped = true };
                            if(numbers == 28) fit.Nudge = Vector3.Clamp(new Vector3(n[25], n[26], n[27]), new Vector3(-2f), new Vector3(2f));
                            for(var spot = 0; spot < 4; spot++) {
                                fit.Joint[spot] = CarryNominal(kind, spot, fit.Near, fit.Near ? 0f : 1f).Joint;
                                fit.At[spot] = new Vector3(n[1 + spot * 6], n[2 + spot * 6], n[3 + spot * 6]);
                                fit.Out[spot] = SafeNormal(new Vector3(n[4 + spot * 6], n[5 + spot * 6], n[6 + spot * 6]), Vector3.UnitZ);
                            }
                        }
                    }
                    side.Carries.Add((to, kind, Math.Clamp(slot, 0, CarryMost - 1), fit));
                }
            }
        static void Idents(JsonElement d, string name, HashSet<string> into) {
            if(!d.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return;
            foreach(var one in list.EnumerateArray())
                if(one.ValueKind == JsonValueKind.String && one.GetString() is { Length: > 0 and <= 96 } ident && into.Count < 8) into.Add(ident);
        }
        if(d.TryGetProperty("cyr", out var turns) && turns.ValueKind == JsonValueKind.Array)
            foreach(var tr in turns.EnumerateArray()) {
                if(tr.ValueKind != JsonValueKind.Array || tr.GetArrayLength() != 4 || tr[0].ValueKind != JsonValueKind.String) continue;
                if(!tr[1].NumSingle(out var rx) || !tr[2].NumSingle(out var ry) || !tr[3].NumSingle(out var rz) || !float.IsFinite(rx + ry + rz)) continue;
                var to = tr[0].GetString();
                foreach(var one in side.Carries)
                    if(one.To == to && one.Fit != null) one.Fit.Turn = Vector3.Clamp(new Vector3(rx, ry, rz), new Vector3(-180f), new Vector3(180f));
            }
        Idents(d, "cyk", side.Accepts);
        Idents(d, "cyn", side.Denies);
        Idents(d, "cyd", side.TailOnly);
        Idents(d, "cyc", side.CarryOnly);
        Idents(d, "cyb", side.NotThatWay);
    }
}
