using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>One of a pair's, as they said.</summary>
internal readonly record struct RpSaid(int Number, string Type, int Side, float Fill, bool Lit, bool Fizzy, int Doing, int Said, int Target, Vector3 Liquid, Vector3 At, float Yaw, SignEditData Edit, int Pose, float Life, float Lips, float Strength, bool Ice, int Pace, bool Held, bool Uncapped, int Touched, int Host, string Key, string Drink);

internal sealed partial class PropOwners {
    private readonly Dictionary<(string Uid, int Number), RpItem> rpTheirs = new();

    internal void IndexTheirs() {
        rpTheirs.Clear();
        foreach(var one in props.All) if(one.From.Length > 0 && !one.Going) rpTheirs[(one.From, one.Theirs)] = one;
    }

    internal bool FindTheirs(string uid, int number, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out RpItem item) =>
        rpTheirs.TryGetValue((uid, number), out item);
}

// What pairs are told of your props ("rpp"): each one's kind, which hand or where it's put down, how full, what it's doing. Their
// screen has the pack too and works the rest out by itself. Older plugins don't know the word, and leave it.
internal sealed partial class PropWords(Settings config, Props props, PropPack propPack, PropHands propHands, DrinkColour drinkColour,
    PropOwners owners, PropSharing sharing, PropMessages messages, Pairs pairs, PairRoster pairRoster,
    PlacedProps placedProps, Tumbling tumbling, Throwing throwing, PropMakers makers) {
    private const int RpSentLength = 24, RpSentNow = 33;   // (at least; as many as there are now)

    internal string RpState(int without) => RpStateOfMine(without) + sharing.RpSharingSays() + RpAskFor();

    private string RpStateOfMine(int without) {
        rpTelling.Clear();
        if(SelfActor() is not { } me || props.Scene is not { } scene ) return string.Empty;
        // (GPose: they're held by you as you stand there, not by the copy)
        var mine = me.Address;
        if(Client.IsGPosing && Objects.LocalPlayer is { } real && !props.All.Any(i => i.P.Owner == mine)) mine = real.Address;
        if(!props.All.Any(i => i.P.Owner == mine && !i.Test && i.Caught == 0)) return string.Empty;   // (a table that's only held up for a moment isn't yours: CardStay.cs)
        if(without >= StateOut.Props) return ",\"rpk\":1";   // (said, so they stay as they were there)
        return RpTellAll(scene, mine);
    }

    /// <summary>One of yours, as pairs are told of it.</summary>
    private string RpTell(PropScene scene, RpItem item) {
            var p = item.P;
            var text = new StringBuilder(220);
            var doing = scene.Doing(p.Id);
            var edit = propHands.RpEditOf(item);
            var side = p.Side is { } hand ? RpSide(hand) : p.Mouth ? 2 : p.Worn > 0 ? 2 + p.Worn : -1;   // (3 to 5: a towel over a shoulder, round the neck)
            // (the spot it's on, and which way round)
            var puts = side >= 0 && doing is { Action: Use.PutDown };   // (on its way down: where to)
            var at = side < 0 || puts ? p.PutAt : Vector3.Zero;
            text.Append('[').Append(p.Id).Append(",\"").Append(p.Type).Append("\",").Append(side);
            void N(float v) => text.Append(',').Append(F(v));   // (never "NaN": nobody could read anything of yours)
            N(item.Spilling ? 0 : PropScene.FillSaid(p)); N(p.Lit || p.Brought ? 1 : 0); N(p.Fizzy ? 1 : 0); N(doing is { } d ? (int)(d.Action == Use.Finish ? Use.Sip : d.Action) : -1); N(Math.Max(0, messages.ToldOf(item).Said)); N(doing?.Target ?? p.Pack?.Id ?? 0);
            N(p.Liquid.X); N(p.Liquid.Y); N(p.Liquid.Z); N(at.X); N(at.Y); N(at.Z); N(side < 0 || puts ? p.PutYaw : 0);
            N(edit.Move.X); N(edit.Move.Y); N(edit.Move.Z);
            var turn = edit.Turn.W < 0 ? new Quaternion(-edit.Turn.X, -edit.Turn.Y, -edit.Turn.Z, -edit.Turn.W) : edit.Turn;   // (the fourth follows from these)
            N(turn.X); N(turn.Y); N(turn.Z); N(edit.Swing); N(p.Pose); N(config.RpLife); N(p.Lips); N(p.Strength); N(p.IceOn ? 1 : 0);
            // (gulped for as long as it's held on to: an older plugin takes it for a sip, and has how full it is after)
            var (pace, held) = scene.Going(p.Id);
            N(pace); N(held ? 1 : 0); N(p.Uncapped ? 1 : 0);
            // (what it's called, for whoever takes it up: not said, nobody can)
            N(item.Touched); N(item.Host);
            text.Append(",\"").Append(config.RpShare || !p.Placed || props.Exchanges.PassTo(p.Id).Length > 0 ? item.Key : string.Empty).Append("\",\"").Append(RpRecipes.Say(p)).Append(RpSayMore(item, doing?.Target ?? p.Pack?.Id ?? 0)).Append('"');
            return text.Append(']').ToString();
    }

    internal static RpSaid? ReadRpProp(JsonElement one) {
            if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() < RpSentLength || one[1].ValueKind != JsonValueKind.String || one[1].GetString() is not { Length: > 3 and < 24 } type) return null;
            var v = new float[RpSentNow];
            (v[24], v[26]) = (1, -1);                        // (an older plugin says nothing of a strength, and has no ice)
            var ok = one[0].NumInt32(out var number) && number is > 0 and < 1_000_000_000;
            for(var i = 2; i < Math.Min(v.Length, one.GetArrayLength()) && ok; i++) ok = one[i].NumSingle(out v[i]) && float.IsFinite(v[i]) && MathF.Abs(v[i]) < PropKeys.RpNumbersUnder;
            if(!ok || v[2] is < -1 or > 5) return null;
            var w = MathF.Sqrt(MathF.Max(0, 1 - v[19] * v[19] - v[20] * v[20] - v[21] * v[21]));
            var edit = SignEditClamp(new SignEditData(new(v[16], v[17], v[18]), new(v[19], v[20], v[21], w), Vector3.Zero, v[22])) ?? SignEditData.None;
            return new RpSaid(number, type, (int)v[2], Math.Clamp(v[3], 0, 1), v[4] != 0, v[5] != 0, (int)v[6], (int)v[7], (int)v[8],
                Vector3.Clamp(new(v[9], v[10], v[11]), Vector3.Zero, Vector3.One), new(v[12], v[13], v[14]), v[15], edit, Math.Clamp((int)v[23], 0, PropScene.SmokePoses - 1), Math.Clamp(v[24], 0, 2), Math.Clamp(v[25], -1, 1), MathF.Min(v[26], 1), v[27] != 0, (int)v[28], v[29] != 0, v[30] != 0, (int)v[31], (int)v[32],
                one.GetArrayLength() > RpSentNow && one[RpSentNow].ValueKind == JsonValueKind.String && one[RpSentNow].GetString() is { Length: > 0 and < 24 } key ? key : string.Empty,
                one.GetArrayLength() > RpSentNow + 1 && one[RpSentNow + 1].ValueKind == JsonValueKind.String && one[RpSentNow + 1].GetString() is { Length: < 400 } drink ? drink : string.Empty);
    }
}

/// <summary>Tracks per-prop sync history from paired players, deduplicating actions, drink mixes, and fill updates.</summary>
internal sealed partial class PropMessages {
    // A prop on its way out can still be here when another comes with the same number of theirs.
    // PropOwners finds the live one by pair and number. Keep each one's history until it's gone.
    private readonly Dictionary<long, Heard> heard = new();

    internal sealed class Heard {
        private string? split;
        private string saidMore = string.Empty, saidDrink = string.Empty;
        private float saidFill = -1, emptyFor;
        private double waitsFrom, triesFrom, doneFrom;

        internal int Said { get; private set; }
        private RpMoreSaid tells;
        internal ref readonly RpMoreSaid Tells => ref tells;
        internal (string Drink, string More) Parted { get; private set; }

        internal void Arrived(in RpSaid said) => Said = said.Doing >= 0 ? said.Said - 1 : said.Said;
        internal void Passed() => (saidMore, split) = (string.Empty, null);
        internal void MissedPass() => tells = tells with { Pass = string.Empty };

        internal bool Knows(string drink) => ReferenceEquals(split, drink);

        internal void Read(string drink, (string Drink, string More) parts, in RpMoreSaid more) {
            split = drink;
            Parted = parts;
            tells = more;
        }

        internal bool NewDrink() {
            if(Parted.Drink.Length == 0 || saidDrink == Parted.Drink) return false;
            saidDrink = Parted.Drink;
            return true;
        }

        internal bool NewMore() {
            if(saidMore == Parted.More) return false;
            saidMore = Parted.More;
            return true;
        }

        /// <summary>How full a pair's is. Turned over, it runs out here as it does there, in its own time.</summary>
        internal void TakeFill(RpItem item, float said, float dt) {
            var p = item.P;
            // (all at once empty, and it's not been seen turned over: that's on its way - the hand's a little behind what they said)
            if(dt > 0 && said <= 0 && p.Fill > .02f && !item.Flipped && (emptyFor += dt) < 1.2f) return;
            emptyFor = 0;
            if(!item.Flipped || said != saidFill && said > p.Fill)
                // (a little off from a sip: there bit by bit)
                p.Fill = dt > 0 && MathF.Abs(said - p.Fill) < .2f ? p.Fill + Math.Clamp(said - p.Fill, -.25f * dt, .25f * dt) : said;
            saidFill = said;
        }

        internal bool Waits(double now) {
            if(waitsFrom == 0) waitsFrom = now;
            return now - waitsFrom < .6;
        }

        internal void Ready() => (waitsFrom, doneFrom) = (0, 0);
        internal void Skip(int number) => Said = number;

        internal bool Tried(int number, bool began, double now) {
            if(!began) {
                if(triesFrom == 0) triesFrom = now;
                if(now - triesFrom < 1) return false;
            }
            (triesFrom, Said) = (0, number);
            return true;
        }

        internal bool Done(double now) {
            if(doneFrom == 0) doneFrom = now;
            else if(now - doneFrom > .7) { doneFrom = 0; return true; }
            return false;
        }

        internal void StillGoing() => doneFrom = 0;
    }

    internal Heard HeardOf(long id) {
        if(!heard.TryGetValue(id, out var one)) heard[id] = one = new();
        return one;
    }

    internal RpMoreSaid Tells(long id) => heard.TryGetValue(id, out var one) ? one.Tells : default;
    internal void MissedPass(long id) { if(heard.TryGetValue(id, out var one)) one.MissedPass(); }

    internal void Forget(long id) {
        heard.Remove(id);
        told.Remove(id);
    }

    internal void Passed(RpItem item, RpSaid? to) {
        var id = item.P.Id;
        if(told.TryGetValue(id, out var mine)) mine.Passed();
        if(heard.TryGetValue(id, out var theirs)) theirs.Passed();
        if(to is { } said) HeardOf(id).Arrived(said);
    }
}

internal sealed partial class PropWords {
    private double rpPairsAt;
    private readonly Dictionary<(string Uid, int Number), int> rpSaidOf = new();     // (this frame: where in what they've said)

    internal static void ReceiveRpProps(RemotePlayer remote, JsonElement d) {
        PropSharing.RpSharingHears(remote, d);
        remote.Props.RpAsks = d.TryGetProperty("rpa", out _);
        // (too much to say at once: as they were)
        if(d.TryGetProperty("rpk", out var kept) && kept.ValueKind == JsonValueKind.Number) return;
        remote.Props.RpProps = RpHearAll(remote, d);
    }

    /// <summary>(The UI, every frame) pairs' props as they've said: made, changed, taken away.</summary>
    internal void UpdateRpPairs() {
        var any = false;
        foreach(var remote in pairs.All) any |= remote.Props.RpProps.Count > 0;
        if(!any) foreach(var item in props.All) any |= item.From.Length > 0 || item.StillSay != null;
        if(!any) return;
        if(!propPack.Ready()) return;
        owners.RpWhoseIsIt();
        var scene = props.SceneNow();
        var now = RpClock;
        var dt = (float)Math.Clamp(now - rpPairsAt, .0005, .1);
        rpPairsAt = now;
        ForgetMissing();
        owners.IndexTheirs();
        foreach(var remote in pairs.All) {
            if(remote.Owner == 0 || !ObjectAlive(remote.Owner) || !Root(remote.Owner, out var theirsAt, out _, out _)) continue;
            foreach(var said in remote.Props.RpProps) {
                if(!owners.RpStill(said.Key, said.Touched, said.Host)) continue;   // (someone's had it since)
                var item = FindOrEquip(remote, said, theirsAt);
                if(item == null) continue;
                var history = messages.HeardOf(item.P.Id);
                if(!history.Knows(said.Drink)) {
                    var parts = RpSplit(said.Drink);
                    history.Read(said.Drink, parts, RpReadMore(parts.More));
                }
                ApplyDetails(scene, item, remote, said, history.Tells);
                if(!item.P.Busy) {
                    if(!Move(scene, item, remote, said, theirsAt, history.Tells)) continue;
                    Contents(scene, item, said, history, dt);
                }
                if(!InPlace(scene, item, remote, said, theirsAt, history)) continue;
                ActionFrom(scene, item, remote, said, history, now);
            }
        }
    }

    private void ForgetMissing() {
        rpSaidOf.Clear();
        foreach(var remote in pairs.All) for(var i = 0; i < remote.Props.RpProps.Count; i++) rpSaidOf.TryAdd((remote.Uid, remote.Props.RpProps[i].Number), i);
        using var lentAll = Spare.List(props.All, out var all);
        foreach(var item in all) {
            if(item.From.Length == 0) continue;
            if(pairs.ByCode.TryGetValue(item.From, out var from) && from.Owner == item.P.Owner && rpSaidOf.TryGetValue((item.From, item.Theirs), out var on)) {
                var said = from.Props.RpProps[on];
                if(said.Type == item.P.Type && owners.RpStill(said.Key, said.Touched, said.Host)) continue;
            }
            if(props.Games.Of(item)?.Keeps(item) == true) continue;
            propHands.RpForgetEdit(item.P.Id);
            props.LetGo(item.P.Id);
        }
    }

    private RpItem? FindOrEquip(RemotePlayer remote, in RpSaid said, Vector3 theirsAt) {
        if(owners.FindTheirs(remote.Uid, said.Number, out var item)) return item;
        // (put down, between the lips: there, whatever their hands are full of)
        if(said.Side < 0 && Vector3.Distance(said.At, theirsAt) > PlacedProps.RpPlacedFar + 4) return null;
        item = props.Games.KeptFor(remote, said) ?? props.Equip(remote.Owner, said.Side, said.Type, said.Fill, out _);
        if(item == null) return null;
        item.BelongsTo(remote.Uid, said.Number);
        messages.HeardOf(item.P.Id).Arrived(said);
        item.P.Liquid = said.Liquid;
        if(item.P.Rig.Kind == "book") item.P.Fill = said.Fill;   // (where they've got to in it)
        return item;
    }

    private void ApplyDetails(PropScene scene, RpItem item, RemotePlayer remote, in RpSaid said, in RpMoreSaid tells) {
        var p = item.P;
        (item.Key, item.Touched, item.Host) = (said.Key, said.Touched, said.Host);
        props.Exchanges.Told(p.Id, tells.Lets);
        makers.Heard(item, remote, tells.By);
        p.AsGripped = p.Rig.Kind == "drink" ? tells.Gripped : null;
        p.GoesBack = tells.Back && p.AsGripped != null;
        scene.Make(p.Id, tells.Made > 0, tells.Made > 1);
        if(p.Rig.Kind == "pack") p.Brought = said.Lit;
        propHands.RpEditFrom(p.Id, said.Edit);
        item.Life = said.Life;
        if(p.Lips != said.Lips) scene.SetLips(p.Owner, p.Id, said.Lips);
        if(p.IceOn != said.Ice) scene.SetIce(p.Owner, p.Id, said.Ice);
        // (their phone's come into the hand it's in, and it's gone over to the other: here too, whatever it's at)
        if(p.Busy && p.Side is { } hadIn && remote.Phone.PhoneUp && remote.Phone.PhoneHand == RpSide(hadIn) && said.Side == 1 - remote.Phone.PhoneHand && said.Doing < 0) scene.Break(p.Id);
    }

    private bool Move(PropScene scene, RpItem item, RemotePlayer remote, in RpSaid said, Vector3 theirsAt, in RpMoreSaid tells) {
        var p = item.P;
        // (put down: as big as they have it. Taken up again by somebody: as big as it is for them)
        if(said.Side < 0 && tells.Size > 0 && MathF.Abs(p.Size - tells.Size) > .002f) { p.Size = tells.Size; if(p.Placed && p.Lies == null && p.PutAt != Vector3.Zero) scene.Put(p.Id, p.PutAt, p.PutYaw); }
        if(said.Side is 0 or 1 && p.Placed && p.PutAt != Vector3.Zero && tells.Gripped == null) item.Resize = true;
        if(said.Side < 0) {
            if(Vector3.Distance(said.At, theirsAt) > PlacedProps.RpPlacedFar + 4) return false;
            if(RpTossLies(scene, p, said.At, tells.Toss) || tumbling.RpTumbleHears(item, said.At, tells.Lies, tells.Flies)) { }
            else if(!p.Placed || p.Lies != null || Vector3.DistanceSquared(p.PutAt, said.At) > 1e-6f || MathF.Abs(p.PutYaw - said.Yaw) > .001f) scene.Put(p.Id, said.At, said.Yaw);
        } else if(said.Side == 2) { if(!p.Mouth && said.Doing != (int)Use.ToLips) scene.PutInMouth(p.Id); }
        else if(said.Side > 2) { if(p.Worn != said.Side - 2 && said.Doing < 0) scene.Wear(p.Id, said.Side - 2); }
        else if(p.Mouth || p.Worn > 0 && p.Side == null) { if(said.Doing < 0 && props.Held(remote.Owner, said.Side) == null) { p.Mouth = false; p.Worn = 0; p.Side = RpHand(said.Side); } }
        else if(p.Side != RpHand(said.Side) && props.Held(remote.Owner, said.Side) == null) p.Side = RpHand(said.Side);
        return true;
    }

    private void Contents(PropScene scene, RpItem item, in RpSaid said, PropMessages.Heard history, float dt) {
        var p = item.P;
        if(p.Capacity > 0 && said.Doing < 0) {
            history.TakeFill(item, said.Fill, dt);
            // (what it's called or what's on it, when that's changed; a made one's colours are worked out here as they are there)
            if(history.NewDrink()) RpRecipes.Hear(scene, p, history.Parted.Drink, said.Fill, said.Liquid);
            if(p.Recipe.Length == 0 && Vector3.DistanceSquared(p.Liquid, said.Liquid) > 1e-5f) p.Liquid = said.Liquid;
            if(said.Strength >= 0) p.Strength = said.Strength;
            p.Wakes = history.Tells.Wakes;
        }
        if(p.Rig.Kind == "book" && said.Doing < 0 && !p.Busy && scene.Doing(p.Id) == null) p.Fill = said.Fill;
        if(said.Doing < 0) RpHearMore(item, history, history.Tells);
        if(p.Uncapped != said.Uncapped && said.Doing < 0) scene.SetCap(p.Id, said.Uncapped);
        if(p.Pose != said.Pose) scene.SetPose(p.Owner, p.Id, said.Pose);
        if(p.Lit != said.Lit && (said.Lit || !scene.JustLit(p.Id))) scene.SetLit(p.Owner, p.Id, said.Lit);
        if(p.Fizzy != said.Fizzy) scene.SetFizz(p.Owner, p.Id, said.Fizzy);
    }

    private bool InPlace(PropScene scene, RpItem item, RemotePlayer remote, in RpSaid said, Vector3 theirsAt, PropMessages.Heard history) {
        var p = item.P;
        ref readonly var tells = ref history.Tells;
        // (being put down: the hand takes it there, as theirs does)
        if(said.Doing == (int)Use.PutDown && !p.Busy && p.Side != null && said.At != Vector3.Zero && Vector3.Distance(said.At, theirsAt) < 12f) scene.Place(p.Owner, p.Id, said.At, said.Yaw);
        // (in a pack, about to be taken out of it - or taken away with that)
        var number = said.Target;
        long Mine() { foreach(var one in props.All) if(one.From == remote.Uid && one.Theirs == number) return one.P.Id; return 0; }
        if(p.Rig.Kind == "smoke" && !p.Busy) {
            if(said.Target != 0 && (said.Doing < 0 || said.Doing == (int)Use.TakeOne && said.Said != history.Said)) { if(p.Pack == null) { if(Mine() is var its and not 0) scene.Tuck(p.Id, its); else if(owners.RpByKey(tells.Target) is var theirs and not 0) scene.TuckIn(p.Id, theirs, tells.Notch); } }
            else if(said.Doing < 0) scene.Untuck(p.Id);
            if(said.Doing == (int)Use.TakeOne && said.Said != history.Said && p.Pack == null) return false;   // (its pack's not here yet)
        }
        // (out of a box, a six, off a hookah: in there first, as it was)
        if(said.Doing == (int)Use.TakeFrom && said.Said != history.Said && !p.Busy && p.Pack == null) {
            var from = owners.RpByKey(tells.Target) is var called and not 0 ? called : Mine();
            if(from == 0) return false;                  // (that's not here yet)
            if(!scene.TuckIn(p.Id, from, tells.Notch)) { history.Skip(said.Said); if(p.Rig.Kind == "hose") scene.PutIn(p.Id, from, tells.Notch); return false; }
        }
        return true;
    }

    private void ActionFrom(PropScene scene, RpItem item, RemotePlayer remote, in RpSaid said, PropMessages.Heard history, double now) {
        var p = item.P;
        ref readonly var tells = ref history.Tells;
        if(said.Doing >= 0 && said.Said != history.Said) {
            Begin(scene, p, remote, said, history, now);
            return;
        }
        var number = said.Number;
        if(said.Doing < 0 && scene.Doing(p.Id) is { Action: Use.Talk or Use.Film or Use.Flick or Use.Eat or Use.Play or Use.Curl or Use.Press or Use.Fan or Use.Read or Use.Blow or Use.Dribble or Use.Juggle or Use.Wave or Use.HandOver or Use.Feed }
            // (a lighter they're lighting one with now: left burning for that)
            && !remote.Props.RpProps.Exists(o => o.Doing == (int)Use.LightUp && o.Target == number)) scene.Stop(p.Owner, p.Id);
        else if(said.Doing == (int)Use.Feed) PropSharing.RpFedHears(scene, p.Id, tells, said.Held);
        // (over there well before it is here: they stopped it)
        else if(said.Pace > 0 && !said.Held && said.Doing >= 0) { if(said.Doing == (int)Use.Puff) scene.LetGoAs(p.Id, tells.Drag.Pull); scene.Release(p.Id); }
        else if(said.Doing < 0 && scene.Doing(p.Id) != null) {
            if(history.Done(now)) scene.Stop(p.Owner, p.Id);
        } else history.StillGoing();
    }

    private void Begin(PropScene scene, Prop p, RemotePlayer remote, in RpSaid said, PropMessages.Heard history, double now) {
        ref readonly var tells = ref history.Tells;
        var target = 0L;
        if(said.Target != 0) foreach(var one in props.All) if(one.From == remote.Uid && one.Theirs == said.Target) target = one.P.Id;
        if(target == 0) target = owners.RpByKey(tells.Target);
        // (the last thing they did isn't quite over here yet - they're a moment ahead. It ends first; the new one's not lost)
        if(!((Use)said.Doing == Use.LightUp && scene.Burning(target) || (Use)said.Doing == Use.LightFor && scene.Burning(p.Id))) {
            var busy = false;
            foreach(var one in props.All) busy |= one.P.Owner == p.Owner && one.P.Busy;
            if(busy) {
                if(history.Waits(now)) return;
                using var lent = Spare.List(props.All, out var all);
                foreach(var one in all) if(one.P.Owner == p.Owner && one.P.Busy) scene.Break(one.P.Id);
            }
        }
        history.Ready();
        if((Use)said.Doing == Use.Pour) Pour(scene, p, remote, said, tells, target);
        var act = (Use)said.Doing == Use.Sip && said.Pace > 0 ? Use.Finish : (Use)said.Doing;
        var began = true;
        if(act == Use.RestOn) began = scene.RestIn(p.Owner, p.Id, target);
        else if(act == Use.Toss) began = RpTossBegins(scene, p, tells.Toss);
        else if(Enum.IsDefined(act) && act != Use.Interview) began = scene.Start(new Request(p.Owner, p.Id, act, target, Into: RpHand(act == Use.Dress && said.Side < 0 ? said.Pace == 2 ? 0 : 1 : said.Side is 0 or 1 ? said.Side : 1), Fast: said.Pace == 2, Hold: said.Held || act == Use.Dress, Top: (Top)tells.Top, Ml: act == Use.Pour ? tells.Ml : 0, Interviewee: sharing.RpWhoIs(tells.With, act), Sure: true, Drag: tells.Drag));
        // (not just now - what it's done with isn't here yet, say: tried again a moment, not left out)
        if(!history.Tried(said.Said, began, now)) return;
        if(said.Pace > 0 && !said.Held) scene.Release(p.Id);
        if(act == Use.Feed) PropSharing.RpFedHears(scene, p.Id, tells, said.Held);
    }

    private void Pour(PropScene scene, Prop p, RemotePlayer remote, in RpSaid said, in RpMoreSaid tells, long target) {
        // (what's poured out of it: that, not only the colour of it - and slowly, if it is)
        if(tells.Of.Length > 0 && p.Of != tells.Of) { var full = p.Fill; scene.Holds(p.Id, tells.Of, tells.Slowly); p.Fill = full; }
        // (poured into: what's in that glass is as they have it - its colour from the start)
        if(props.Find(target, out var glass) && glass.P.Fill <= .02f)
            foreach(var other in remote.Props.RpProps) {
                if(other.Number != said.Target) continue;
                (glass.P.Liquid, glass.P.Fill) = (other.Liquid, .002f);
                drinkColour.Look(glass);
            }
        // (into somebody else's, yours: the colour of what comes out of it)
        if(props.Find(target, out var guest) && guest.From != remote.Uid && guest.P.Side != null && guest.P.Fill <= .001f) { (guest.P.Wakes, guest.P.Liquid, guest.P.Strength, guest.P.Fill) = (p.Wakes, p.Liquid, p.Strength, .002f); drinkColour.Look(guest); }
    }
}
