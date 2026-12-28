using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using SlappyProps;
using static GrabbySlappy.BallGame;
using static GrabbySlappy.Tumbling;

namespace GrabbySlappy;

// Balls and darts, in the game: aimed and thrown, at a hoop, at a board, to a friend. A hoop, a board put up. What went in, what it's worth: seen by
// everyone the same, since all of them go through the same flight (TumbleRun.cs) - none of it's told.
/// <summary>Runs hoop and dartboard RP mini-games, managing stand placement, aiming marks, catches, scoring shouts, and dart rounds.</summary>
internal sealed partial class BallGame(Settings config, Props props, PropPack propPack, PropDoings propDoings, PropOwners propOwners,
    PropMessages propMessages, Tipsiness tipsiness, Sounds soundPlayer, Tumbling tumbling, Pairs pairs,
    Action Save, TumbleMap map) {
    // ---- a hoop, a board: put up in front of you, slid to where it's to stand. A board by a wall hangs on that
    internal void RpSetUp(string id) {
        var (type, pose) = RpOfMenu(id);
        if(SelfActor() is not { } me || !propPack.Ready() || !propPack.Rigs!.TryGetValue(type, out var rig) || !Root(me.Address, out var at, out var turn, out _)) return;
        var game = props.Games.Of(rig.Kind);
        if(game?.Chosen(id, type) == true) return;
        // (one game at a time, whichever: another one, and the one before goes. Not while it's played, nor locked)
        var before = string.Empty;
        if(game?.Several != true) foreach(var had in props.All.Where(YourGame).ToArray()) {
            var same = had.P.Type == type && (type != "rp_cardtable" || had.P.Pose == pose);
            if(props.Games.HeldFast(had)) { propDoings.Say(NotNow(had, same)); return; }
            if(!same) before = RpName(had.P);
            props.Remove(had.P.Id);
        }
        if(propDoings.Equip(me.Address, -1, type, 1) is not { } item || props.Scene is not { } scene) return;
        if(pose > 0 || type == "rp_cardtable") scene.SetPose(item.P.Owner, item.P.Id, pose);
        game?.PutUp(item);
        var spot = at + Vector3.Transform(new Vector3(0, 0, type == "rp_hoop" ? 4.2f : game?.Ahead ?? 2.4f), turn);
        if(map.Hits(at + Vector3.UnitY * 1.2f, SafeNormal(spot - at, Vector3.UnitZ), Vector3.Distance(at, spot) + .4f) is { } wall) spot = wall.At - SafeNormal(spot - at, Vector3.UnitZ) * .5f;
        if(game != null) spot = game.Beside(spot, turn);
        if(map.Hits(spot with { Y = at.Y + 1.5f }, -Vector3.UnitY, 4) is { } ground) spot = ground.At; else spot.Y = at.Y;
        var back = at - spot;
        RpStandAt(scene, item, spot, MathF.Atan2(back.X, back.Z), false);
        if(before.Length > 0) propDoings.Say($"{before} put away: one game at a time.");
        else propDoings.Say(game?.PutUpSays(type) ?? (type == "rp_hoop" ? "Shift + drag moves it. Right-click for its height." : "Shift + drag moves it. Near a wall it hangs itself up."));
    }
    /// <summary>A game you've put up yourself. (Not a card table you only mind for somebody who's gone; fireworks are none.)</summary>
    private bool YourGame(RpItem item) => item.From.Length == 0 && item.Minds.Length == 0 && !item.Test && !item.Going && item.P.Placed && PropScene.Fixture(item.P.Rig.Kind) && props.Games.Of(item)?.Several != true;
    private string NotNow(RpItem had, bool same) => (props.Games.Played(had), same) switch {
        (true, true) => "There's a game on at yours.",
        (true, false) => $"One game at a time: there's one on at yours ({RpName(had.P)}).",
        (false, true) => "Yours is locked where it is. Right-click it to unlock it.",
        _ => $"One game at a time: yours ({RpName(had.P)}) is locked. Right-click it to unlock it.",
    };
    private void RpStandAt(PropScene scene, RpItem item, Vector3 spot, float yaw, bool sliding) {
        if(item.P.Rig.Kind == "dartboard") {
            var wall = RpWallBy(spot, item.P.Size);
            if(wall is { } on) (spot, yaw) = on;
            if(item.P.Pose != (wall == null ? 0 : 1)) scene.SetPose(item.P.Owner, item.P.Id, wall == null ? 0 : 1);
        }
        var game = props.Games.Of(item);
        if(game?.Stands(scene, item, spot, yaw, sliding) == true) return;
        scene.Put(item.P.Id, spot + Vector3.UnitY * (game?.Over(item) ?? 0), yaw);
    }
    /// <summary>Stood there again, as it's been set anew: another size, another height.</summary>
    internal void RpStandsAgain(RpItem item) { if(props.Scene is { } scene) RpStandAt(scene, item, RpFootOf(item), item.P.PutYaw, false); }
    /// <summary>Where the floor is under it: a race track of yours stands that much higher.</summary>
    internal Vector3 RpFootOf(RpItem item) => item.P.PutAt - Vector3.UnitY * (props.Games.Of(item)?.Over(item) ?? 0);
    /// <summary>The nearest wall there, straight enough: where the foot of what's on it is, which way it looks.</summary>
    private (Vector3 Spot, float Yaw)? RpWallBy(Vector3 spot, float size) {
        (Vector3, float)? best = null; var near = .75f; var high = BallShapes.BullHigh * size;
        for(var i = 0; i < 16; i++) {
            var way = new Vector3(MathF.Cos(i * MathF.Tau / 16), 0, MathF.Sin(i * MathF.Tau / 16));
            if(map.Hits(spot + Vector3.UnitY * high, way, near) is not { } hit || MathF.Abs(hit.Normal.Y) > .12f) continue;
            var n = Vector3.Normalize(hit.Normal with { Y = 0 }); var off = Vector3.Dot(spot + Vector3.UnitY * high - hit.At, n); var on = spot + Vector3.UnitY * high - n * (off - .002f); var side = Vector3.Cross(Vector3.UnitY, n) * (.30f * size);
            // (all of it's to have wall behind it)
            var flat = true;
            foreach(var by in new[] { Vector3.Zero, side, -side, Vector3.UnitY * (.28f * size), Vector3.UnitY * (-.28f * size) }) flat &= map.Hits(on + by + n * .15f, -n, .22f) is { } there && MathF.Abs(Vector3.Dot(there.At - on, n)) < .02f;
            if(!flat) continue;
            near = MathF.Max(off, .001f); best = (on - Vector3.UnitY * high, MathF.Atan2(n.X, n.Z)); if(near < .02f) break;
        }
        return best;
    }
    /// <summary>(Dragged) along with the mouse, turned with the wheel.</summary>
    internal void RpSlideStand(PropScene scene, RpItem item, Vector2 mouse, Vector3 rootAt) {
        var yaw = item.P.PutYaw + ImGui.GetIO().MouseWheel * 15 * MathF.PI / 180;
        var foot = RpFootOf(item);
        if(PropGhost.RpSpotUnder(mouse, out var spot) && Vector3.Distance(spot, rootAt) < PlacedProps.RpSetUpFar) { if(item.P.Pose == 0 || item.P.Rig.Kind != "dartboard") spot = Vector3.Lerp(foot, spot, 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 16)); RpStandAt(scene, item, spot, yaw, true); }
        else if(yaw != item.P.PutYaw) RpStandAt(scene, item, foot, yaw, true);
    }
    internal void RpStandMenu(RpItem item, nint me) {
        var p = item.P;
        var game = props.Games.Of(item);
        if((RpPlayWords(p.Type) ?? game?.Words(p.Type)) is not { } words) return;
        if(p.Rig.Kind == "dartboard" && ImGui.Selectable("Take my darts out")) RpDartsOut(me, propDoings.RpHandFor(me, p.Grip.At));
        if(GameList.NotYours(item)) {
            game?.Menu(item, me);
            ImGui.TextDisabled("Only they can move it.");
            return;
        }
        // (yours: locked, it stays where it is. A game on at it locks it by itself)
        var plays = props.Games.Played(item);
        if(ImGui.MenuItem(plays ? "Locked while there's a game on" : "Locked", string.Empty, item.Locked || plays, !plays)) item.Locked ^= true;
        ImGui.BeginDisabled(props.Games.HeldFast(item));
        if(p.Rig.Kind == "hoop") for(var i = 0; i < words.Poses.Length; i++) if(ImGui.Selectable(words.Poses[i], p.Pose == i) && propOwners.RpAdopt(item)) props.Scene?.SetPose(me, p.Id, i);
        game?.MenuOfYours(item, me);
        ImGui.EndDisabled();
        game?.Menu(item, me);
        if(ImGui.BeginMenu("Colours")) {
            foreach(var (name, dyes) in words.Sets) if(ImGui.MenuItem(name, string.Empty, item.Dyes == dyes) && propOwners.RpAdopt(item)) { item.Dyes = dyes; (config.RpDyes ??= new())[p.Type] = dyes; Save(); }
            ImGui.EndMenu();
        }
    }

    // ---- where to
    internal enum RpAt { Spot, Hoop, Board, Someone }
    internal readonly record struct RpGoal(RpAt What, Vector3 At, long Item = 0, nint Who = 0);
    private readonly Random rpLuck = new();
    private readonly Dictionary<long, long> rpTargets = new();   // (the hoop or board, known before the first step of the flight)

    internal static Vector3 RpRimOf(Prop hoop) => hoop.Grip.At + Vector3.Transform(BallShapes.Rim(hoop.Pose) * hoop.Size, hoop.Grip.Turn);
    internal static Vector3 RpBullOf(Prop board) => board.Grip.At + Vector3.Transform(new Vector3(0, BallShapes.BoardFace, BallShapes.BullHigh) * board.Size, board.Grip.Turn);
    internal static Vector3 RpChestOf(nint who) => Root(who, out var at, out var turn, out var scale) ? at + Vector3.Transform(new Vector3(0, 1.12f, .26f) * scale.Y, turn) : default;

    // What makes a game of it: at a hoop the mark slides from side to side over the rim, at a board it wanders about where you point. It goes to
    // wherever that is as you click. Further off it's wider and quicker; after a few drinks, more so.
    internal const float ShotClean = .10f;                  // (metres off the middle of the rim: in, and nothing touched)
    /// <summary>How far along, and how far it goes at most.</summary>
    internal static (float Off, float Most) RpHoopSlides(double time, float far, float drunk) {
        var f = Math.Clamp((far - 3) / 6, 0, 1); var most = (.30f + .18f * f) * (1 + .35f * drunk); var takes = (2.1f - .55f * f) / (1 + .35f * drunk);
        return ((float)Math.Sin(time % 3600 * Math.Tau / takes) * most, most);
    }
    /// <summary>(Metres on the board, to the right and up.)</summary>
    internal static Vector2 RpDartWanders(double time, float far, float drunk) {
        var t = time % 3600 * (1 + .2f * drunk); var much = Math.Clamp(.019f * far, .03f, .08f) * (1 + .5f * drunk);
        return new Vector2((float)(.62 * Math.Sin(2.1 * t) + .38 * Math.Sin(3.7 * t + 1)), (float)(.62 * Math.Sin(2.6 * t + .7) + .38 * Math.Sin(4.3 * t + 2))) * much;
    }
    /// <summary>Where the mark is just now, and which way a hoop's slides.</summary>
    internal (Vector3 At, Vector3 Side, float Most) RpMarkOf(in RpGoal goal, Vector3 here) {
        var drunk = Math.Clamp((tipsiness.Drunk - .15f) / .85f, 0, 1); var flat = new Vector3(goal.At.X - here.X, 0, goal.At.Z - here.Z); var far = flat.Length();
        if(goal.What == RpAt.Hoop) { var side = Vector3.Cross(Vector3.UnitY, SafeNormal(flat, Vector3.UnitZ)); var (off, most) = RpHoopSlides(RpClock, far, drunk); return (goal.At + side * off, side, most); }
        if(goal.What != RpAt.Board || !props.Find(goal.Item, out var board)) return (goal.At, default, 0);
        var by = RpDartWanders(RpClock, far, drunk); var turn = board.P.Grip.Turn;
        return (goal.At + Vector3.Transform(Vector3.UnitX, turn) * by.X + Vector3.Transform(Vector3.UnitZ, turn) * by.Y, default, 0);
    }

    internal static Vector3 RpPlaySpeed(Prop p, in RpGoal goal, Vector3 from, Vector3 to, float arc) => goal.What switch { RpAt.Hoop => BallShapes.Lob(from, to), RpAt.Someone => TumbleWords.Throw(from, to, 1.25f), _ => RpFreeThrow(from, to, arc, p.Rig.Kind == "ball" ? RpBallSlower : 1) };
    internal const float RpBallSlower = 1.3f;                  // (a ball: straight, but not like a stone)
    /// <summary>(As it leaves the hand) how fast, how it's spun. As sure as anyone is, less after a few drinks.</summary>
    internal Vector3 RpHowFast(RpItem item, Vector3 from, Vector3 to, RpGoal goal, float arc, out Vector3 spin) {
        var p = item.P; if(goal.What == RpAt.Someone && ObjectAlive(goal.Who)) to = RpChestOf(goal.Who);
        var far = Vector3.Distance(from, to); var way = SafeNormal(new Vector3(to.X - from.X, 0, to.Z - from.Z), Vector3.UnitZ); var steady = 1 - Math.Clamp((tipsiness.Drunk - .15f) / .85f, 0, 1);
        spin = p.Rig.Kind == "dart" ? Vector3.Zero : Vector3.Cross(way, Vector3.UnitY) * (goal.What == RpAt.Hoop ? 11 : -5);
        props.Exchanges.Thrown(p.Id, goal.What == RpAt.Someone && pairs.IdentOf(goal.Who) is { Length: >= 8 } ident ? ident[..8] : string.Empty);
        if(goal.What is RpAt.Hoop or RpAt.Board) {
            rpTargets[p.Id] = goal.Item;
            to += BallShapes.Missed(way, far, p.Rig.Kind == "dart" ? .004f : .0025f, steady, rpLuck);   // (a hair of luck: it's the moment you pick that counts)
        } else rpTargets.Remove(p.Id);
        return RpPlaySpeed(p, goal, from, to, arc);
    }

    // ---- what's become of it
    private sealed class RpShout { public Vector3 At; public string Says = string.Empty; public double Since; public bool Big; }
    private readonly List<RpShout> rpShouts = new();
    // (a catch ends the throw too: the next one can score in the same hoop)
    private readonly Dictionary<long, (Vector3 At, long ScoredIn)> rpBallsWere = new();
    private int rpRow;
    private readonly List<long> rpBallsGone = new();

    private void RpShoutAt(Vector3 at, string says, bool big = false) { if(rpShouts.Count > 12) rpShouts.RemoveAt(0); rpShouts.Add(new RpShout { At = at, Says = says, Since = RpClock, Big = big }); }
    internal void RpShoutsDrawn(Func<float> uiScale, Action<ImDrawListPtr, Vector2, string, Vector4, float> bigText) {
        if(rpShouts.Count == 0) return;
        var now = RpClock; rpShouts.RemoveAll(s => now - s.Since > 2 || now < s.Since);
        if(GameGui.GameUiHidden) return;
        var draw = ImGui.GetForegroundDrawList();
        foreach(var s in rpShouts) {
            var t = (float)(now - s.Since);
            if(!GameGui.WorldToScreen(s.At + Vector3.UnitY * (.10f + .16f * MathF.Min(t, 1)), out var at)) continue;
            var pop = MathF.Min(1, t / .12f); var fade = Math.Clamp((2 - t) / .5f, 0, 1); var scale = (s.Big ? 1.9f : 1.4f) * (1.25f - .25f * pop); var size = ImGui.CalcTextSize(s.Says) * scale;
            bigText(draw, at - size / 2 + new Vector2(1.5f * uiScale()), s.Says, new Vector4(0, 0, 0, .75f * fade * pop), scale); bigText(draw, at - size / 2, s.Says, new Vector4(1, s.Big ? .86f : 1, s.Big ? .45f : 1, fade * pop), scale);
        }
    }

    internal void Forget(long id) {
        rpTargets.Remove(id);
        rpBallsWere.Remove(id);
        rpBallAir.Remove(id);
    }

    internal bool RpGameToClear => rpTargets.Count > 0 || rpBallsWere.Count > 0 || rpRounds.Count > 0 || rpRow != 0;
    internal void RpGameStops() { rpTargets.Clear(); rpBallsWere.Clear(); rpRounds.Clear(); rpRow = 0; }
    internal bool RpGameOn() { if(rpBallsWere.Count > 0) return true; foreach(var i in props.All) if(props.Exchanges.Waiting(i.P.Id) || propMessages.Tells(i.P.Id).Pass?.Length > 0) return true; return false; }
    /// <summary>(Every frame, after what's flying's been moved on) through a hoop, into a board, to a friend.</summary>
    internal void RpGameStep(PropScene scene) {
        var now = RpClock;
        rpBallsGone.Clear();
        foreach(var id in rpBallsWere.Keys) if(!tumbling.RpMoving(id)) rpBallsGone.Add(id);
        foreach(var id in rpBallsGone) {
            if(!rpBallsWere.Remove(id, out var last) || !props.Find(id, out var lay)) continue;
            if(lay.P.Rig.Kind == "dart") RpDartIn(lay);
            else if(rpTargets.Remove(id) && lay.From.Length == 0 && last.ScoredIn == 0) rpRow = 0;
        }
        List<(RpItem, nint)>? caught = null;
        using var lent = Spare.List(out List<RpShot> shots);
        tumbling.RpShots(shots);
        foreach(var shot in shots) {
            var item = shot.Item; var id = item.P.Id;
            var had = rpBallsWere.TryGetValue(id, out var last);
            var (was, scoredIn) = last;
            rpBallsWere[id] = (shot.At, scoredIn);
            if(!had || item.P.Rig.Kind == "dart") continue;
            // (well under it by now, not through: missed)
            if(item.From.Length == 0 && shot.At.Y < was.Y && rpTargets.TryGetValue(id, out var target) && props.Find(target, out var aimed) && shot.At.Y < RpRimOf(aimed.P).Y - 1.2f) {
                rpTargets.Remove(id);
                if(scoredIn == 0) rpRow = 0;
            }
            // (a pair's: in only if they say so - a hair's difference on the rim, and it'd count here and not there)
            if(item.From.Length > 0 && string.IsNullOrEmpty(propMessages.Tells(item.P.Id).Via)) continue;
            foreach(var hoop in props.All) {
                if(hoop.P.Rig.Kind != "hoop" || !hoop.P.Placed || !hoop.Shown || scoredIn == hoop.P.Id || !BallShapes.In(was, shot.At, hoop.P.Grip.At, hoop.P.Grip.Turn, hoop.P.Pose, hoop.P.Size)) continue;
                scoredIn = hoop.P.Id;
                rpBallsWere[id] = (shot.At, scoredIn);
                RpScored(scene, hoop, shot, was);
            }
        }
        // (to somebody: into their hand, if they've one for it)
        foreach(var item in props.All) if(item.P.Rig.Kind == "ball" && item.P.Placed && !props.Exchanges.Waiting(item.P.Id) && (item.From.Length == 0 ? props.Exchanges.PassTo(item.P.Id) : propMessages.Tells(item.P.Id).Pass) is { Length: 8 } to && RpWhoIs(to) is var who and not 0 && Vector3.Distance(tumbling.RpFlightPose(item.P.Id)?.At ?? item.P.Grip.At, RpChestOf(who)) < .46f) (caught ??= new()).Add((item, who));
        if(caught != null) foreach(var (item, who) in caught) RpCaught(scene, item, who);
        foreach(var item in props.All) if(props.Exchanges.WaitOver(item.P.Id, now) && item.From.Length == 0 && item.P.Placed) tumbling.RpDropThere(item);
    }
    private nint RpWhoIs(string start) {
        if(Presence.MyIdent().StartsWith(start, StringComparison.Ordinal)) return SelfActor()?.Address ?? 0;
        foreach(var (ident, who) in pairs.ByIdent) if(ident.StartsWith(start, StringComparison.Ordinal)) return who;
        return 0;
    }

    private void RpScored(PropScene scene, RpItem hoop, in RpShot shot, Vector3 was) {
        var rim = RpRimOf(hoop.P); var from = shot.From; var far = new Vector2(from.X - rim.X, from.Z - rim.Z).Length();
        scene.Swished(hoop.P.Id, Vector3.Transform(SafeNormal((shot.At - was) with { Y = 0 }, Vector3.UnitX), Quaternion.Conjugate(hoop.P.Grip.Turn)));
        var ball = shot.Item; var clean = shot.Clean;
        var mine = ball.From.Length == 0; if(mine) rpRow++;
        RpShoutAt(rim + Vector3.UnitY * .45f, far < 1 ? "Dunk!" : (clean ? "Swish! " : string.Empty) + (far > 6.75f ? "3 points" : "2 points"), clean);
        if(mine && rpRow > 1) RpShoutAt(rim + Vector3.UnitY * .75f, $"{rpRow} in a row");
        soundPlayer.Play("rp_net", rim, .4f, far: 12, source: (nint)ball.P.Owner);
    }

    /// <summary>In somebody's reach that it's meant for: theirs, if it's you. Else, if it was yours, it waits there a moment for them to say so.</summary>
    private void RpCaught(PropScene scene, RpItem item, nint who) {
        var p = item.P; var id = p.Id;
        if(RpShape(p) is not { } s || SelfActor() is not { } me) return;
        var (at, turn) = tumbling.RpFlightPose(id) ?? (RpMiddle(p, s, p.Grip), p.Grip.Turn);
        if(who == me.Address) {
            var hand = propDoings.RpHandFor(who, at);
            if(hand < 0 || !config.RpCatch || item.From.Length == 0 || item.Key.Length == 0) { propMessages.MissedPass(id); return; }
            tumbling.RpTumbleGone(id); rpBallsWere.Remove(id); scene.Lie(id, RpGripOf(p, s, at, turn), at - Vector3.UnitY * TumbleWords.Under(s, turn));
            propDoings.RpTakeUp(item, hand); return;
        }
        // (between two others: stopped there till one of them says)
        if(item.From.Length > 0) rpBallsWere.Remove(id);
        var foot = at - Vector3.UnitY * TumbleWords.Under(s, turn);
        tumbling.RpStopPass(item, foot, turn);
        scene.Lie(id, RpGripOf(p, s, at, turn), foot);
    }

    // ---- darts: three of them, one after the other
    // (the next dart can be in the hand before the last one lands, so each counts its own three)
    private readonly record struct DartRound(uint Number, (int Count, double At) Hand = default, (int Count, int Total, double At) Board = default);
    private readonly Dictionary<nint, DartRound> rpRounds = ByAddress.Map<DartRound>();

    internal void RpRoundsLeft(LeftWhy why) {
        rpRow = 0;
        if(why != LeftWhy.Zone) { rpRounds.Clear(); return; }
        foreach(var who in rpRounds.Keys) if(!ObjectAlive(who)) rpRounds.Remove(who);
    }

    // (even with Gone off, whoever comes to the same address starts from nothing)
    internal void RpRoundsHere() {
        if(rpRounds.Count == 0) return;
        var now = RpClock;
        foreach(var (who, round) in rpRounds) {
            var number = Presence.Number(who);
            var gone = number == 0 ? !ObjectAlive(who) : round.Number != 0 && number != round.Number;
            if(gone || now - Math.Max(round.Hand.At, round.Board.At) is < 0 or > 60) rpRounds.Remove(who);
            else if(round.Number == 0 && number != 0) rpRounds[who] = round with { Number = number };
        }
    }

    private DartRound RpRoundOf(nint who, double now) {
        var round = rpRounds.GetValueOrDefault(who);
        return new(Presence.Number(who), now - round.Hand.At is >= 0 and <= 60 ? round.Hand : default,
            now - round.Board.At is >= 0 and <= 60 ? round.Board : default);
    }

    private void RpKeepRound(nint who, DartRound round) {
        if(round.Hand.Count == 0 && round.Board.Count == 0) rpRounds.Remove(who);
        else rpRounds[who] = round;
    }

    // (a miss counts for nothing, but it counts)
    private void RpRound(RpItem dart, Vector3 top, int points) {
        var who = (nint)dart.P.Owner; var now = RpClock; var round = RpRoundOf(who, now);
        var count = round.Board.Count + 1; var total = round.Board.Total + points;
        RpKeepRound(who, round with { Board = count == 3 ? default : (count, total, now) });
        if(count == 3) RpShoutAt(top + Vector3.UnitY * .22f, $"Total {total}", true);
    }
    /// <summary>One's come down somewhere: in a board, what it's worth - and what all of theirs in it are.</summary>
    private void RpDartIn(RpItem dart) {
        rpTargets.Remove(dart.P.Id, out var aimed);   // (picked up and dropped later, it isn't aimed at that board again)
        foreach(var board in props.All) {
            if(board.P.Rig.Kind != "dartboard" || !board.P.Placed || RpDartOn(dart, board) is not { } at) continue;
            var (points, says) = BallShapes.Worth(at.X, at.Y); props.Flights.HitBoard(dart.P.Id, RpClock);
            soundPlayer.Play("rp_dart_hit", dart.P.Grip.At, .30f * (.92f + .16f * random.NextSingle()), far: 10, source: (nint)dart.P.Owner);
            var top = RpBullOf(board.P) + Vector3.UnitY * (.36f * board.P.Size);
            RpShoutAt(top, says, points >= 40); RpRound(dart, top, points);
            return;
        }
        // (beside it: a miss, if there's a board it was meant for)
        foreach(var board in props.All) if(board.P.Rig.Kind == "dartboard" && board.P.Placed && (aimed == board.P.Id || Vector3.Distance(board.P.Grip.At with { Y = 0 }, dart.P.Grip.At with { Y = 0 }) < 3)) { var top = RpBullOf(board.P) + Vector3.UnitY * (.36f * board.P.Size); RpShoutAt(top, "Missed"); RpRound(dart, top, 0); return; }
    }
    private Vector2? RpDartOn(RpItem dart, RpItem board) => RpShape(dart.P) is { } s ? BallShapes.OnBoard(RpMiddle(dart.P, s, dart.P.Grip), dart.P.Grip.Turn, s.Tip, board.P.Grip.At, board.P.Grip.Turn, board.P.Size) : null;
    internal int RpDartsOf(nint me) => props.All.Count(i => i.P.Rig.Kind == "dart" && !i.Going && i.From.Length == 0 && i.P.Owner == me && i.P.Placed);
    internal RpItem? RpDartNext(nint me, int side, string dyes) {
        var now = RpClock; var round = RpRoundOf(me, now); var count = round.Hand.Count + 1;
        RpKeepRound(me, round with { Hand = count == 3 ? default : (count, now) });
        if(count == 3) { propDoings.Say("That was three. Click the board for the next ones."); return null; }
        if(!propDoings.FreeHand(me, side) || propDoings.Equip(me, side, "rp_dart", 1) is not { } one) return null;
        if(dyes.Length > 0) one.Dyes = dyes;
        return one;
    }
    internal void RpDartsOut(nint me, int hand) {
        rpRounds.Remove(me);
        foreach(var one in props.All.Where(i => i.P.Rig.Kind == "dart" && i.From.Length == 0 && i.P.Owner == me && i.P.Placed).ToArray()) props.Remove(one.P.Id);
        if(hand >= 0 && props.Has(me, 0)?.P.Rig.Kind != "dart" && props.Has(me, 1)?.P.Rig.Kind != "dart") propDoings.Equip(me, hand, "rp_dart", 1);
    }

    /// <summary>Bounced on the floor: heard.</summary>
    partial void RpBallKnocks(RpItem item, Vector3 at, float speed) => soundPlayer.Play("rp_knock_basketball", at, Math.Clamp(speed / 12, .10f, .42f), far: 11, source: (nint)item.P.Owner);
}

/// <summary>Simulates physics flights, drops, kicks, mouse lifts, and synced landing states for throwable RP props.</summary>
internal sealed partial class Tumbling {
    // (in the order they fly, even when two go through the hoop together)
    internal readonly record struct RpShot(RpItem Item, Vector3 From, Vector3 At, bool Clean);
    internal void RpShots(List<RpShot> shots) {
        foreach(var (id, t) in rpRun.Things) {
            if(!t.Moving || t.B.Held || !props.Find(id, out var item) || !PropScene.Plays(item.P)) continue;
            var clean = t.Clean ?? (t.Hit < 0 || t.From + t.Hit > rpRun.Now);
            shots.Add(new(item, t.Path[0].At, t.At, clean));
        }
    }

    internal (Vector3 At, Quaternion Turn)? RpFlightPose(long id) => rpRun.Things.TryGetValue(id, out var t) && t.Moving ? (t.At, t.Turn) : null;

    internal void RpStopPass(RpItem item, Vector3 foot, Quaternion turn) {
        var id = item.P.Id;
        var fall = item.From.Length == 0 ? RpFallOf(id) : null;
        rpRun.Forget(id);
        props.Exchanges.Caught(id, RpClock);
        if(fall == null) return;
        fall.Via = string.Empty; propMessages.Changed(id); (fall.Pending, fall.Said, fall.Foot) = (false, "q" + RpTurnSaid(turn), foot);
    }
    internal void RpDropThere(RpItem item) {
        if(RpShape(item.P) is not { } s) return;
        RpRunSet(); if(!rpRun.Things.TryGetValue(item.P.Id, out var t)) return;
        var fall = RpFallOf(item.P.Id); (fall.Pending, fall.Said) = (true, string.Empty); fall.Foot = t.At - Vector3.UnitY * TumbleWords.Under(s, t.Turn);
        rpRun.Throw(t, t.At, t.Turn, new Vector3(0, .4f, 0), default);
    }

    // ---- through a hoop on its way: where, how fast - told with the throw, as a hair's difference on the rim's another way down
    private string RpViaSaid(RpItem item, TumbleRun.Flight one, Vector3 foot) {
        var t = one.Thing;
        if(item.P.Rig.Kind != "ball") return string.Empty;
        for(var k = one.First + 1; k < t.Count; k++) foreach(var hoop in props.All) {
            if(hoop.P.Rig.Kind != "hoop" || !hoop.P.Placed || !BallShapes.In(t.Path[k - 1].At, t.Path[k].At, hoop.P.Grip.At, hoop.P.Grip.Turn, hoop.P.Pose, hoop.P.Size)) continue;
            var f = t.Path[k]; return TumbleWords.Say(t.Hit < 0 || t.Hit >= k ? 1 : 0, k - one.First, f.At, f.Turn, f.Speed, f.Spin, foot);
        }
        return string.Empty;
    }
    private static ((int, TumbleRun.Frame)?, bool?) RpViaRead(string? said, Vector3 foot) => said?.Length > 0 && TumbleWords.Read(said, foot, out var clean, out var k, out var at, out var turn, out var speed, out var spin) && k > 0 ? ((k, new TumbleRun.Frame { At = at, Turn = turn, Speed = speed, Spin = spin }), clean == 1) : (null, null);
}

/// <summary>Handles aiming, wind-up swings, hoop and dartboard targets, and throwing or passing RP props to pairs.</summary>
internal sealed partial class Throwing {
    /// <summary>What the mouse is on that this is thrown at: a hoop, a board, a pair who can catch it. Else, just there.</summary>
    private RpGoal RpGoalUnder(Prop p, Vector2 mouse, nint them, nint passTo) {
        // (on the screen, not by what's hit behind it: there may be nothing but sky there)
        bool On(Vector3 at, float wide) => GameGui.WorldToScreen(at, out var mid) && GameGui.WorldToScreen(at + Vector3.UnitY * wide, out var top, out _) && Vector2.Distance(mid, mouse) < MathF.Max(Vector2.Distance(mid, top), 14 * UiScale);
        foreach(var item in props.All) {
            if(!item.P.Placed || !item.Shown) continue;
            if(p.Rig.Kind == "ball" && item.P.Rig.Kind == "hoop" && On(RpRimOf(item.P) + Vector3.UnitY * .22f, .52f)) return new(RpAt.Hoop, RpRimOf(item.P), item.P.Id);
            if(p.Rig.Kind == "dart" && them == 0 && item.P.Rig.Kind == "dartboard" && RpOnBoard(item.P, mouse) is { } there) return new(RpAt.Board, there, item.P.Id);
        }
        return passTo != 0 ? new(RpAt.Someone, RpChestOf(passTo), Who: passTo) : default;
    }

    /// <summary>The mark over a rim, and what it slides along: green while it's a clean one.</summary>
    private static void RpShotMark(ImDrawListPtr draw, Vector3 rim, Vector3 at, Vector3 side, float most, bool fits) {
        uint ink = !fits ? 0xFF6A6AFFu : Vector3.Distance(at, rim) < ShotClean ? 0xFF7CE07Cu : 0xFF66CCFFu;
        if(GameGui.WorldToScreen(rim - side * most, out var a) && GameGui.WorldToScreen(rim + side * most, out var b)) { draw.AddLine(a, b, 0x90000000u, 4 * UiScale); draw.AddLine(a, b, 0xB0FFFFFFu, 1.6f * UiScale); }
        var ahead = Vector3.Cross(side, Vector3.UnitY);
        for(var pass = 0; pass < 2; pass++) { Vector2 last = default; var had = false; for(var i = 0; i <= 24; i++) { var (s, c) = MathF.SinCos(i * MathF.Tau / 24); if(!GameGui.WorldToScreen(at + (side * c + ahead * s) * .11f, out var dot)) { had = false; continue; } if(had) draw.AddLine(last, dot, pass == 0 ? 0x90000000u : ink, (pass == 0 ? 6 : 3.2f) * UiScale); (last, had) = (dot, true); } }
    }

    /// <summary>One of your pairs, with a hand for it.</summary>
    private bool RpCanCatch(nint who) => who != 0 && participants.Pairs.For(who) != null && propSharing.RpCanWith(who) && (props.Has(who, 0) == null || props.Has(who, 1) == null);
    private void RpPlayTip(Prop p, in RpGoal goal, nint hit, string? why) {
        var name = RpName(p.Type);
        if(goal.What == RpAt.Someone) {
            var pass = $"Pass to {propSharing.RpFirstName(goal.Who)}";
            if(hit == 0) PluginTip.Show(name, why, (pass, "LMB"), ("Never mind", "RMB"));
            else PluginTip.Show(name, why, (pass, "LMB"), ("At them", "Shift + LMB"), ("Never mind", "RMB"));
        } else if(goal.What != RpAt.Spot) PluginTip.Show(name, why, (goal.What == RpAt.Hoop ? "Shoot" : "Throw", "LMB"), ("Never mind", "RMB"));
        else PluginTip.Show(hit != 0 ? $"{name} at {propSharing.RpFirstName(hit)}" : name, why, ("Throw", "LMB"), ("Never mind", "RMB"));
    }
    /// <summary>Where on a board the mouse is. Null: off it, or behind it.</summary>
    private static Vector3? RpOnBoard(Prop board, Vector2 mouse) {
        var bull = RpBullOf(board); var size = board.Size; var right = Vector3.Transform(Vector3.UnitX, board.Grip.Turn); var up = Vector3.Transform(Vector3.UnitZ, board.Grip.Turn);
        if(!CameraPosition(out var camera) || Vector3.Dot(camera - bull, Vector3.Transform(-Vector3.UnitY, board.Grip.Turn)) < .1f || !GameGui.WorldToScreen(bull, out var mid) || !GameGui.WorldToScreen(bull + right * .17f, out var x, out _) || !GameGui.WorldToScreen(bull + up * .17f, out var y, out _)) return null;
        var (a, b, d) = (x - mid, y - mid, mouse - mid); var by = a.X * b.Y - a.Y * b.X; if(MathF.Abs(by) < 1) return null;
        var at = new Vector2(d.X * b.Y - d.Y * b.X, a.X * d.Y - a.Y * d.X) / by * .17f;
        return at.Length() < BallShapes.BoardWide * size * .98f ? bull + right * at.X + up * at.Y : null;
    }
}
