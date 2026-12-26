using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Text.Json;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace GrabbySlappy;

/// <summary>One hand's toy: yours as set, a pair's as sent.</summary>
internal record struct ToyHeld {
    public ToyHeld() { }

    public int Kind, Side;
    public Vector3 Color, Accent;
    public float Length = 1f, Width = 1f, Vibe, Flop = 1f;
    public SignEditData Edit = SignEditData.None;
    public bool Motion;
    public float Speed = 45f, DepthMin = 0.15f, DepthMax = 0.75f, Clear, Arch = 0.7f;
    public int Pattern;
    public nint Target;          // (a pair's: the one their toy's going into, if this screen lets it - resolved on the UI side)
    public int Spot = -1, End = 1;
    public bool Fixed;           // (...or a spot this screen can't name - an NPC's: where it is, as sent)
    public Vector3 FixedAt, FixedWay;
    public nint[]? WandOn;       // (a pair's wand: who may feel it here - yours goes by the spots yours may go for)
    public readonly bool Buzzing => Vibe > 0.01f;

    /// <summary>The same, just held: not going in and out, not buzzing, at nobody.</summary>
    public readonly ToyHeld PutAway() => this with { Motion = false, Vibe = 0, Target = 0, Fixed = false, WandOn = null };
}

/// <summary>A pair's toy, as they sent it.</summary>
internal sealed class ToySent {
    public int Kind, Side, Spot = -1, End = 1;
    public Vector3 Color, Accent, FixedAt, FixedWay;
    public float Length = 1f, Width = 1f, Speed = 45f, DepthMin = 0.15f, DepthMax = 0.75f, Vibe, Flop = 1f, Clear, Arch = 0.7f;
    public int Pattern;
    public SignEditData Edit = SignEditData.None;
    public bool Motion, Fixed;
    public string TargetIdent = string.Empty;
}

// The Toybox (DPS): toys of the plugin's own (LeashFiles/m8146b0001_toy1..6.mdl - ToyModels/build_toys.py), held in your
// left or right hand, each in two colours of your own and a size. The hand holding one is moved as a hand sign is (its
// handles while the Toybox is open: drag, turn, the wheel; the elbow swung) - held in the handjob grip (Hands.cs), the
// one-sided ones by the base. Out of a spot the toys are silicone: they sag and wobble with the hand (a spring toward
// their shape, stiffer near the hand). Motion (its button, or its key - pressed on and off, or held): the toy goes for the
// nearest spot to its tip from whichever way you hold it - yours, a pair's who allows DPS with you, an NPC's or an actor's -
// the hand taking it in and out and the shaft bent into the spot as a body's is (Dps.cs). The sleeve goes over the
// nearest shaft instead, stretched round it and down it till the tip comes out the far end; the wand presses its buzzing
// head on a spot. Pairs are sent the toy, the hand's edit and the spot it's in; each screen moves it.
internal sealed class Toybox(Func<Settings> settings, Action Save, Dictionary<string, RemotePlayer> remotes, Scene scene, Props props, ToyPosing posing,
    Toybox.People people, Toybox.Questions questions) {
    internal sealed record People(Func<nint, RemotePlayer?> RemoteFor, Func<nint, string> IdentOf, Func<nint, bool> LocalOne, Func<nint, bool?> Fingered, Func<nint, int> PenisModeOf);
    internal sealed record Questions(Func<RemotePlayer, bool> DpsOkFrom, Func<string, bool> Denied, Action<string> Deny,
        Func<nint, string> NameOf, Func<RemotePlayer, string, ConsentChoice> Ask, Func<string, string, bool> AllowAuto);

    private Settings config => settings();
    private const float ToyFreeArch = 2f;                // (Arch as sent: the toy goes just as the hand has it - an older plugin takes it for its most)

    // (yours: which toy in each hand - -1 none; this session's)
    private readonly int[] toyInHand = { -1, -1 };
    private bool toyMotionLatched, toyMotionKeyWas;
    internal bool MotionOn => Holds && (toyMotionLatched || (!config.ToyMotionToggle && config.ToyMotionKey != 0 && ComboDown(config.ToyMotionKey)));
    private (Vector3 Color, Vector3 Accent, float Clear)[] toyShown = Array.Empty<(Vector3, Vector3, float)>();   // (the colours each toy's made in: picked ones once they've settled)
    private double[] toyLookChangedAt = Array.Empty<double>();

    // (UI -> bone update, every frame: who holds what, and the spots yours may go for)
    private volatile (nint Actor, bool Mine, ToyHeld Toy)[] toyboxNow = Array.Empty<(nint, bool, ToyHeld)>();
    private volatile (nint Actor, int Spot)[] toyTargetsNow = Array.Empty<(nint, int)>();

    internal int HeldIn(int side) => toyInHand[side];
    internal ReadOnlySpan<int> Hands => toyInHand;
    internal ReadOnlySpan<(nint Actor, bool Mine, ToyHeld Toy)> Now => toyboxNow;
    internal void PutAway(int side) => toyInHand[side] = -1;
    internal void PutAway() => toyInHand[0] = toyInHand[1] = -1;
    internal void StopMotion() => toyMotionLatched = false;
    internal void ForgetOnce(string uid) => toyOnce.Remove(uid);
    internal void PoseHeld() => posing.ApplyToybox(toyboxNow, toyTargetsNow);

    internal SignEditData MyToyEdit(int kind, int side) =>
        config.ToyEdits != null && config.ToyEdits.TryGetValue(ToyEditKey(kind, side), out var e) && SignEditRead(e) is { } read ? read :
        Toys[kind].Cup <= 0 ? SignEditData.None : side == 0 ? ToyCupHeld : ToyCupHeld.Mirrored;

    // (one cupped by its base, till you've moved it: leaned in over the belly, the fingers straight on - no wrist turns the palm up far enough
    // for it upright. The left hand's; an edit like any, so a pair's plugin has it the same)
    private static readonly SignEditData ToyCupHeld = new(Vector3.Zero, Quaternion.Normalize(RpFrame(new Vector3(0, -.3f, 1), Vector3.Normalize(new Vector3(-.6f, .65f, .76f))) *
        Quaternion.Inverse(RpFrame(new Vector3(-.4f, -.3f, 1), Vector3.Normalize(new Vector3(0, .65f, .76f))))), Vector3.Zero);

    internal void SetMyToyEdit(int kind, int side, SignEditData edit) {
        if(SignEditClamp(edit) is not { } e) return;
        config.ToyEdits ??= new();
        config.ToyEdits[ToyEditKey(kind, side)] = SignEditKept(e);
        toyEditDirty = true;
    }
    private bool toyEditDirty;

    internal Vector3 ToyColor(int kind) => config.ToyColors is { } c && kind < c.Length ? Vector3.Clamp(c[kind], Vector3.Zero, Vector3.One) : Toys[kind].Color;
    internal Vector3 ToyAccent(int kind) => config.ToyAccents is { } c && kind < c.Length ? Vector3.Clamp(c[kind], Vector3.Zero, Vector3.One) : Toys[kind].Accent;
    internal float ToyLength(int kind) => ToyScaleOf(config.ToyLengths, config.ToySizes, kind);
    internal float ToyWidth(int kind) => ToyScaleOf(config.ToyWidths, config.ToySizes, kind);
    internal float ToyClear(int kind) => 0f;   // (all solid for now)

    private const float ToyFlop = 2f;   // (how floppy they all are - no setting)

    internal void SetToyColor(int kind, Vector3 color, bool accent) {
        if(accent) { config.ToyAccents = ToyArray(config.ToyAccents, k => Toys[k].Accent); config.ToyAccents[kind] = Vector3.Clamp(color, Vector3.Zero, Vector3.One); }
        else { config.ToyColors = ToyArray(config.ToyColors, k => Toys[k].Color); config.ToyColors[kind] = Vector3.Clamp(color, Vector3.Zero, Vector3.One); }
        if(kind < toyLookChangedAt.Length) toyLookChangedAt[kind] = clock.Elapsed.TotalSeconds;
    }

    internal void SetToyScale(int kind, float value, bool width) {
        if(width) { config.ToyWidths = ToyArray(config.ToyWidths, ToyWidth); config.ToyWidths[kind] = Math.Clamp(value, 0.5f, 4f); }
        else { config.ToyLengths = ToyArray(config.ToyLengths, ToyLength); config.ToyLengths[kind] = Math.Clamp(value, 0.5f, 4f); }
    }

    /// <summary>A toy into one hand, or out of it if it's there (-1: out of both) - both hands may hold the same one.</summary>
    internal void Hold(int kind, int side) {
        if(side is < 0 or > 1) { for(var s = 0; s < 2; s++) if(toyInHand[s] == kind) toyInHand[s] = -1; return; }
        if(toyInHand[side] == kind) { toyInHand[side] = -1; return; }
        ResetToyHand(kind, side);
        if(SelfActor() is { } me && props.Held(me.Address, side) is { } prop) props.Remove(prop.P.Id);   // (one thing in a hand)
        toyInHand[side] = kind;
    }

    internal bool Holds => toyInHand[0] >= 0 || toyInHand[1] >= 0;

    internal void ToggleToyMotion() => toyMotionLatched = !toyMotionLatched;

    /// <summary>(The plugin turned off) your toys put away: not back in your hands, or going, once it's on again.</summary>
    internal void TurnOff() {
        toyInHand[0] = toyInHand[1] = -1;
        toyMotionLatched = false;
        toyAsking = toyAskSent = string.Empty;
        toyOnce.Clear();
        toyboxNow = Array.Empty<(nint, bool, ToyHeld)>();
        toyTargetsNow = Array.Empty<(nint, int)>();
        posing.ClearTaken();
    }

    /// <summary>A pair's toy going in you (as they say).</summary>
    internal static bool ToyInMe(RemotePlayer remote, string mine) =>
        mine.Length > 0 && Array.Exists(remote.Toybox, t => t != null && t.TargetIdent == mine);

    // ---------------------------------------------------------------- UI side, every frame

    internal unsafe void UpdateToybox(bool dragging) {
        var me = SelfActor();
        var on = config.Enabled && config.DpsOn && me != null && !SelfLalafell;
        if(!on && Holds) toyInHand[0] = toyInHand[1] = -1;
        // (the Motion key: pressed - on, again - off; held - on while it's down)
        var down = config.ToyMotionKey != 0 && ComboDown(config.ToyMotionKey);
        if(config.ToyMotionToggle && down && !toyMotionKeyWas && Holds) toyMotionLatched = !toyMotionLatched;
        toyMotionKeyWas = down;
        if(!Holds) toyMotionLatched = false;
        var now = clock.Elapsed.TotalSeconds;
        // (colours picked: the toy made in them once they've stayed a moment - not a new look every frame of a drag)
        if(toyShown.Length != ToyCount) {
            toyShown = new (Vector3, Vector3, float)[ToyCount];
            for(var k = 0; k < ToyCount; k++) toyShown[k] = (ToyColor(k), ToyAccent(k), ToyClear(k));
            toyLookChangedAt = new double[ToyCount];
        }
        for(var k = 0; k < ToyCount; k++) {
            var want = (ToyColor(k), ToyAccent(k), ToyClear(k));
            if(toyShown[k] != want && now - toyLookChangedAt[k] > 0.35) toyShown[k] = want;
        }
        if(toyEditDirty && !dragging) { toyEditDirty = false; Save(); }
        var was = toyboxNow;
        using var lent1 = Spare.List(out List<(nint, bool, ToyHeld)> list);
        var needsTargets = false;
        if(on) {
            var motion = MotionOn;
            for(var side = 0; side < 2; side++) {
                var kind = toyInHand[side];
                if(kind < 0 || kind >= ToyCount) continue;
                var toy = new ToyHeld {
                    Kind = kind, Side = side, Color = toyShown[kind].Color, Accent = toyShown[kind].Accent, Clear = toyShown[kind].Clear, Arch = ToyFreeArch, Pattern = Toys[kind].Form == ToyForm.Wand ? 0 : Math.Clamp(config.ToyPattern, 0, ToyPatternNames.Length - 1), Length = ToyLength(kind), Width = ToyWidth(kind), Edit = MyToyEdit(kind, side),
                    Motion = motion, Speed = Math.Clamp(config.ToySpeed, 5f, 150f), DepthMin = Math.Clamp(config.ToyDepthMin, 0f, 1f), DepthMax = Math.Clamp(config.ToyDepth, 0.05f, 1f),
                    Vibe = Toys[kind].Form == ToyForm.Wand ? Math.Clamp(config.ToyVibe, 0f, 2f) : 0f, Flop = ToyFlop,
                };
                list.Add((me!.Address, true, toy));
                // (the single and double go for a spot even by hand)
                needsTargets |= Toys[kind].Form switch {
                    ToyForm.Wand => toy.Buzzing,
                    ToyForm.Sleeve => motion,
                    _ => true,
                };
            }
        }
        // (the NPCs and actors about - near you: yours may go for them; near a pair: their wand's felt by them here too)
        using var lent2 = Spare.List(out List<(nint Address, Vector3 At)> npcs);
        var looked = false;
        List<(nint Address, Vector3 At)> Nearby() {
            if(looked || me == null || !config.DpsOn) return npcs;
            looked = true;
            foreach(var obj in Objects) {
                if(obj is not Dalamud.Game.ClientState.Objects.Types.ICharacter || obj.Address == me.Address || Vector3.Distance(obj.Position, me.Position) > 8f) continue;
                if(people.RemoteFor(obj.Address) != null) continue;
                var local = people.LocalOne(obj.Address);
                var kind = obj.ObjectKind;
                // (other players: pairs only - but in GPose everyone there's a posed copy)
                if(!local && !(kind is ObjectKind.EventNpc or ObjectKind.BattleNpc) && !(kind == ObjectKind.Pc && Client.IsGPosing)) continue;
                if(DrawnLalafell(obj.Address) || posing.IsStandIn(obj.Address)) continue;
                var character = (CharacterStruct*)obj.Address;
                if(character->ModelContainer.ModelCharaId != 0 || character->GameObject.DrawObject == null) continue;   // (a drawn human)
                npcs.Add((obj.Address, obj.Position));
            }
            return npcs;
        }
        // (pairs': theirs as sent - the spot it's going into only if this screen lets it)
        if(config.Enabled)
            foreach(var remote in remotes.Values) {
                if(remote.Toybox[0] == null && remote.Toybox[1] == null) continue;
                if(remote.Owner == 0 || !Presence.Has(remote.Owner) || DrawnLalafell(remote.Owner) || PassedOut.Is(remote.Owner)) continue;
                foreach(var sent in remote.Toybox) {
                    if(sent == null || sent.Kind < 0 || sent.Kind >= ToyCount) continue;
                    var glide = remote.ToyGlides[sent.Side].Now(sent, sent.Kind, new(sent.Edit.Move, sent.Edit.Turn, sent.Edit.Elbow, sent.Length, sent.Width, sent.Speed, sent.DepthMin, sent.DepthMax,
                        sent.Arch, sent.Vibe, sent.Fixed, sent.FixedAt, sent.FixedWay, sent.Edit.Swing), now);
                    var toy = new ToyHeld { Kind = sent.Kind, Side = sent.Side, Color = sent.Color, Accent = sent.Accent, Clear = 0f, Arch = glide.Arch, Pattern = sent.Pattern, Length = glide.Length, Width = glide.Width, Edit = new(glide.Move, glide.Turn, sent.Edit.Swing != 0 ? Vector3.Zero : glide.Elbow, glide.Swing),
                        Motion = sent.Motion, Speed = glide.Speed, DepthMin = glide.DepthMin, DepthMax = glide.DepthMax, Spot = sent.Spot, End = sent.End, Vibe = glide.Vibe, Flop = sent.Flop };
                    if(sent.TargetIdent.Length > 0 && sent.Spot is >= 0 and <= 2 or ToySpotShaft) {
                        var target = ToyTargetFor(sent.TargetIdent);
                        if(target != 0 && !DrawnLalafell(target) && ToyTargetAllowed(remote, target)) toy.Target = target;
                    } else if(sent.Fixed && sent.Spot is >= 0 and <= 2) {
                        toy.Fixed = true; toy.FixedAt = glide.FixedAt; toy.FixedWay = glide.FixedWay;
                    }
                    // (a pair's wand: felt here by whoever it's allowed on - as on their screen: themselves, you if you've let
                    // them, the pairs who've let them, the NPCs and actors near them)
                    if(Toys[sent.Kind].Form == ToyForm.Wand && toy.Buzzing && Root(remote.Owner, out var holderAt, out _, out _)) {
                        using var lentFeelers = Spare.List(out List<nint> feelers);
                        feelers.Add(remote.Owner);
                        if(me != null && !SelfLalafell && ToyOkFrom(remote)) feelers.Add(me.Address);
                        foreach(var other in remotes.Values)
                            if(other != remote && other.Owner != 0 && Presence.Has(other.Owner) && !DrawnLalafell(other.Owner) && ToyTargetAllowed(remote, other.Owner)) feelers.Add(other.Owner);
                        foreach(var (npc, npcAt) in Nearby()) if(Vector3.Distance(npcAt, holderAt) <= 4f) feelers.Add(npc);
                        // (the array is part of the toy: keep it too while nobody's changed)
                        var before = list.Count < was.Length ? was[list.Count].Toy.WandOn : null;
                        toy.WandOn = Spare.Same(before ?? Array.Empty<nint>(), feelers);
                    }
                    list.Add((remote.Owner, false, toy));
                }
            }
        toyboxNow = Spare.Same(was, list);
        // (the spots yours may go for: your own, pairs' who allow DPS with you, NPCs' and actors' about)
        using var lent3 = Spare.List(out List<(nint, int)> targets);
        if(on && Holds && (needsTargets || posing.HasTarget(me!.Address))) {
            AddToyTargets(targets, me!.Address);
            var mine = Presence.MyIdent();
            foreach(var remote in remotes.Values) {
                if(remote.Owner == 0 || !Presence.Has(remote.Owner) || DrawnLalafell(remote.Owner) || PassedOut.Is(remote.Owner)) continue;
                if(remote.ToyboxOk.Contains(mine) || remote.Dps.Accepts.Contains(mine) || scene.Dps.Between(me.Address, remote.Owner)) AddToyTargets(targets, remote.Owner);
            }
            foreach(var (npc, npcAt) in Nearby()) if(Vector3.Distance(npcAt, me.Position) <= 4f) AddToyTargets(targets, npc);
        }
        toyTargetsNow = Spare.Same(toyTargetsNow, targets);
        ToyAsks(me, on);
    }

    // ---- asking: Motion on near a pair who hasn't let your toys on them - they're asked, as for any DPS (your target if
    // it's one of them, else the nearest). Asked: yes once (while you hold one), always (their DPS allowed), or no.

    private string toyAskSent = string.Empty;   // (yours: who you're asking - an ident)
    private string toyAsking = string.Empty;    // (who's asking you - a uid)
    private readonly HashSet<string> toyOnce = new();   // (said yes once: while they hold one)

    /// <summary>A pair who may use their toys on you: allowed DPS with you, or said yes to once.</summary>
    private bool ToyOkFrom(RemotePlayer remote) =>
        questions.DpsOkFrom(remote) || (!PassedOut.Me && toyOnce.Contains(remote.Uid) && !questions.Denied(remote.Uid));

    private void ToyAsks(Dalamud.Game.ClientState.Objects.Types.IGameObject? me, bool on) {
        // (yours: Motion on near a pair who hasn't let you)
        var ask = string.Empty;
        if(on && me != null && Holds && MotionOn) {
            var mine = Presence.MyIdent();
            var targeted = Targets.Target?.Address ?? 0;
            var best = 2.5f;
            foreach(var remote in remotes.Values) {
                if(remote.Owner == 0 || !Presence.Has(remote.Owner) || DrawnLalafell(remote.Owner) || !Root(remote.Owner, out var theirs, out _, out _)) continue;
                if(remote.ToyboxOk.Contains(mine) || remote.Dps.Accepts.Contains(mine) || scene.Dps.Between(me.Address, remote.Owner)) continue;
                var far = remote.Owner == targeted ? 0f : Vector3.Distance(theirs, me.Position);
                if(far < best && people.IdentOf(remote.Owner) is { Length: > 0 } ident) { best = far; ask = ident; }
            }
        }
        toyAskSent = ask;
        // (theirs: asking you)
        if(toyOnce.Count > 0) toyOnce.RemoveWhere(uid => !remotes.TryGetValue(uid, out var r) || r.Owner == 0 || (r.Toybox[0] == null && r.Toybox[1] == null));
        var asking = string.Empty;
        if(config.Enabled && config.DpsOn && !SelfLalafell && me != null) {
            var mine = Presence.MyIdent();
            foreach(var remote in remotes.Values) {
                if(remote.Owner == 0) continue;
                if(ToyOkFrom(remote)) continue;
                if(asking.Length == 0 && remote.ToyAskTo == mine && !DrawnLalafell(remote.Owner) && !questions.Denied(remote.Uid)) asking = remote.Uid;
            }
        }
        toyAsking = asking;
        if(asking.Length > 0) DrawToyAskPrompt();
    }

    private void DrawToyAskPrompt() {
        if(!remotes.TryGetValue(toyAsking, out var remote) || remote.Owner == 0) return;
        if(PassedOut.Me || config.AutoDenyDps && !config.DefDpsOk) { questions.Deny(toyAsking); return; }
        var name = questions.NameOf(remote.Owner);
        var answer = questions.Ask(remote, name);
        if(answer == ConsentChoice.Always) {
            var pair = config.SyncPairs.Find(p => p.Uid == toyAsking);
            if(pair != null) pair.DpsOk = true;
            else if(!questions.AllowAuto(toyAsking, name)) toyOnce.Add(toyAsking);
            Save();
        }
        if(answer == ConsentChoice.Once) toyOnce.Add(toyAsking);
        if(answer == ConsentChoice.Deny) questions.Deny(toyAsking);
    }

    private void AddToyTargets(List<(nint, int)> targets, nint who) {
        if(people.Fingered(who) == true) targets.Add((who, 0));
        targets.Add((who, 1));
        targets.Add((who, 2));
        if(people.PenisModeOf(who) != PenisNone) targets.Add((who, ToySpotShaft));
    }

    /// <summary>Whose ident that is: you or a pair.</summary>
    private nint ToyTargetFor(string ident) {
        if(ident == Presence.MyIdent()) return SelfActor()?.Address ?? 0;
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && people.IdentOf(remote.Owner) == ident) return remote.Owner;
        return 0;
    }

    /// <summary>A pair's toy going into this one: into themselves, into you if you allow DPS with them, into another pair if
    /// that one's said their toys may.</summary>
    private bool ToyTargetAllowed(RemotePlayer giver, nint target) {
        if(PassedOut.Is(target)) return false;
        if(target == giver.Owner) return true;
        if(SelfActor() is { } me && target == me.Address) return ToyOkFrom(giver);
        var giverIdent = people.IdentOf(giver.Owner);
        foreach(var remote in remotes.Values)
            if(remote.Owner == target) return giverIdent.Length > 0 && (remote.ToyboxOk.Contains(giverIdent) || remote.Dps.Accepts.Contains(giverIdent) || scene.Dps.Between(giver.Owner, target));
        return false;
    }

    internal void ResetToyHand(int kind, int side) {
        if(config.ToyEdits?.Remove(ToyEditKey(kind, side)) == true) Save();
    }

    // ---------------------------------------------------------------- sync

    private const int ToySentLength = 39, ToySentIdent = 25;

    internal string State() {
        if(!config.DpsOn || SelfLalafell) return string.Empty;
        var text = new StringBuilder();
        var me = SelfActor();
        if(Holds && me != null) {
            text.Append(",\"tyb\":[");
            var first = true;
            var swings = new float[2];
            foreach(var (actor, mine, toy) in toyboxNow) {
                if(!mine) continue;
                var pick = posing.Pick(toy.Side);
                // (into you or a pair: who; into anyone else - an NPC, an actor: where. Motion off: put there by hand)
                var to = string.Empty;
                var place = false;
                if(pick.Actor != 0) {
                    if(pick.Actor == me.Address) to = Presence.MyIdent();
                    else if(people.RemoteFor(pick.Actor) != null) to = people.IdentOf(pick.Actor);
                    else if(pick.Spot is >= 0 and <= 2) place = true;
                }
                var e = posing.EditForPair(actor, toy);
                swings[toy.Side] = e.Swing;
                void N(float v) => text.Append(',').Append(F(v));
                text.Append(first ? "[" : ",[").Append(toy.Kind).Append(',').Append(toy.Side);
                N(toy.Color.X); N(toy.Color.Y); N(toy.Color.Z); N(toy.Accent.X); N(toy.Accent.Y); N(toy.Accent.Z); N(toy.Length); N(toy.Width); N(toy.Vibe);
                N(e.Move.X); N(e.Move.Y); N(e.Move.Z); N(e.Turn.X); N(e.Turn.Y); N(e.Turn.Z); N(e.Turn.W); N(e.Elbow.X); N(e.Elbow.Y); N(e.Elbow.Z);
                text.Append(',').Append(toy.Motion ? 1 : 0); N(toy.Speed); N(toy.DepthMin); N(toy.DepthMax);
                text.Append(",\"").Append(to).Append("\",").Append(to.Length > 0 || place ? pick.Spot : -1).Append(',').Append(pick.End < 0 ? -1 : 1).Append(',').Append(place ? 1 : 0);
                N(pick.At.X); N(pick.At.Y); N(pick.At.Z); N(pick.Way.X); N(pick.Way.Y); N(pick.Way.Z); N(toy.Flop); text.Append(',').Append(toy.Pattern); N(toy.Clear); N(toy.Arch);
                text.Append(']');
                first = false;
            }
            text.Append(']');
            SwingState(text, "tyw", swings[0], swings[1]);
        }
        // (whose toys may go into you: the pairs about whom you allow DPS with)
        var ok = new StringBuilder();
        var count = 0;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || count >= 16 || !ToyOkFrom(remote) || people.IdentOf(remote.Owner) is not { Length: > 0 } ident) continue;
            ok.Append(ok.Length == 0 ? "\"" : ",\"").Append(ident).Append('"');
            count++;
        }
        if(ok.Length > 0) text.Append(",\"tyk\":[").Append(ok).Append(']');
        if(Holds && toyAskSent.Length > 0) text.Append(",\"tya\":\"").Append(toyAskSent).Append('"');
        return text.ToString();
    }

    internal static void ReceiveToybox(RemotePlayer remote, JsonElement d) {
        Array.Clear(remote.Toybox);
        remote.ToyboxOk.Clear();
        (remote.ToySwing[0], remote.ToySwing[1]) = ReceiveSwing(d, "tyw");
        if(d.TryGetProperty("tyb", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach(var one in list.EnumerateArray()) {
                if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() != ToySentLength || one[ToySentIdent].ValueKind != JsonValueKind.String) continue;
                var v = new float[ToySentLength];
                var bad = false;
                for(var i = 0; i < ToySentLength && !bad; i++) {
                    if(i == ToySentIdent) continue;
                    if(one[i].ValueKind == JsonValueKind.Number && one[i].TryGetSingle(out var x) && float.IsFinite(x)) v[i] = x; else bad = true;
                }
                if(bad || v[0] < 0 || v[0] >= ToyCount || v[1] is < 0 or > 1) continue;
                var edit = SignEditClamp(new SignEditData(new Vector3(v[11], v[12], v[13]), new Quaternion(v[14], v[15], v[16], v[17]), new Vector3(v[18], v[19], v[20]))) ?? SignEditData.None;
                var side = (int)v[1];
                edit = edit with { Swing = remote.ToySwing[side] };
                var spot = (int)v[26];
                remote.Toybox[side] = new ToySent {
                    Kind = (int)v[0], Side = side,
                    Color = Vector3.Clamp(new Vector3(v[2], v[3], v[4]), Vector3.Zero, Vector3.One), Accent = Vector3.Clamp(new Vector3(v[5], v[6], v[7]), Vector3.Zero, Vector3.One),
                    Length = Math.Clamp(v[8], 0.5f, 4f), Width = Math.Clamp(v[9], 0.5f, 4f), Vibe = Math.Clamp(v[10], 0f, 2f), Edit = edit,
                    Motion = v[21] != 0, Speed = Math.Clamp(v[22], 5f, 150f), DepthMin = Math.Clamp(v[23], 0f, 1f), DepthMax = Math.Clamp(v[24], 0.05f, 1f),
                    TargetIdent = one[ToySentIdent].GetString() is { Length: <= 96 } t ? t : string.Empty,
                    Spot = spot is >= 0 and <= 2 or ToySpotShaft ? spot : -1, End = v[27] < 0 ? -1 : 1, Fixed = v[28] != 0,
                    FixedAt = new Vector3(v[29], v[30], v[31]), FixedWay = new Vector3(v[32], v[33], v[34]), Flop = Math.Clamp(v[35], 0f, 2f),
                    Pattern = Math.Clamp((int)v[36], 0, ToyPatternNames.Length - 1), Clear = Math.Clamp(v[37], 0f, 0.85f), Arch = v[38] > 1.5f ? ToyFreeArch : Math.Clamp(v[38], 0f, 1f),
                };
            }
        remote.ToyAskTo = d.TryGetProperty("tya", out var asks) && asks.ValueKind == JsonValueKind.String && asks.GetString() is { Length: > 0 and <= 96 } asked ? asked : string.Empty;
        if(d.TryGetProperty("tyk", out var ok) && ok.ValueKind == JsonValueKind.Array)
            foreach(var one in ok.EnumerateArray())
                if(one.ValueKind == JsonValueKind.String && one.GetString() is { Length: > 0 and <= 96 } ident && remote.ToyboxOk.Count < 16) remote.ToyboxOk.Add(ident);
    }
}
