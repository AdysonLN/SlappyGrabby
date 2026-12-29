using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;
using static GrabbySlappy.CardTables;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// The two at a board, as they're drawn: sat the way they sit at a card table (CardTablesBody.cs), a hand to the piece that moves, the other to the one that's taken,
// a hand at the chin when it takes them long. Somebody who sits already (or stands at a table with only the board on it) stays as they are, and leans over.
/// <summary>Whoever sits at a board: how they sit, where their hands go for a piece.</summary>
internal sealed class BoardBodies(GameParts parts, GameHub games) : Game(parts, games) {
    /// <summary>What they sit at, from the floor they're on.</summary>
    internal static CardFrame BoardBodyFrame(Prop p, CardBodies.CardSitter s) => new(p.Grip.At + new Vector3(0, ((p.Pose == 0 ? BoardScene.TableHigh : 0) - s.High) * p.Size, 0), p.Grip.Turn, s.High, p.Size);
    internal void BoardSits(nint me, float dt, double now) {
        foreach(var live in Games.Boards.boardLives.Values) {
            if(live.Seen != renderFrame || live.Game is not { } g || !props.Find(live.Item, out var item) || BoardTables.BoardGarden(item.P)) continue;
            for(var seat = 0; seat < 2; seat++) {
                var ident = g.Seats[seat].Who; if(ident.Length == 0) continue; var who = Games.Boards.BoardWho(ident); if(who == 0 || !ObjectAlive(who) || !Root(who, out var at, out _, out _)) continue; var sat = ident == Games.People.Me ? Games.Boards.boardSat && Games.Boards.boardMine == live.Key : Games.Boards.BoardPair(ident) is { Games.BoardSat: true } r && r.Games.BoardSaid?.Key == live.Key;
                if(!Games.Cards.Bodies.cardSits.TryGetValue(who, out var s)) { if(!sat) continue; Games.Cards.Bodies.cardSits[who] = s = new CardBodies.CardSitter { Seed = (uint)who.GetHashCode() | 1 }; foreach(var c in ident) s.Seed = (s.Seed ^ c) * 16777619; s.Fore = (int)(s.Seed % 3); } if(s.Board == null && s.Frame == renderFrame) continue;   // (at a card table)
                if(s.Key != live.Key || s.Seat != seat || s.Board != live) (s.Key, s.Seat, s.Board, s.DidNo, s.Round, s.MeasuredAt) = (live.Key, seat, live, -1, -1, -9); (s.Item, s.Frame, s.Looks) = (live.Item, renderFrame, null);
                s.Sized(item.P.Size); Games.Cards.Bodies.CardFlesh(who, s, BoardBodyFrame(item.P, s), BoardTables.BoardPlace(seat, s.High), dt, now); var again = now - s.MeasuredAt > 3; if(again) { s.MeasuredAt = now; s.Body = Games.Cards.Bodies.CardBodyOf(who).Times(1 / s.Size); }
                if(again || MathF.Abs(s.Body.Flesh - s.Flesh) + MathF.Abs(s.Body.Wide - s.Wide) > .0004f) {
                    s.Body = s.Body with { Flesh = s.Flesh, Wide = s.Wide }; s.High = item.P.Pose == 0 ? BoardScene.TableHigh : Math.Clamp((item.P.Grip.At.Y - at.Y) / s.Size, 0, 3); var fit = SeatedByGame(who) && s.Anim == 0 || item.P.Pose != 0 && s.High * s.Size > 1.15f ? new(CardTable.How.Own, 0, 0, 1, .255f, 1) : CardTable.FitOf(s.Body, CardKind.Board, false, s.High, s.Size); if(fit != s.Fit) { s.Fit = fit; live.Scene.Anew(); }
                }
                var spot = BoardTables.BoardSeat(item, seat, at.Y); s.Wants = sat && s.Fit.Sits && Vector2.Distance(new(spot.X, spot.Z), new(at.X, at.Z)) < 2.6f && !PassedOut.Is(who) && !its.Scene.InCarryPose(who) && !Mounted(who) && !its.Leashes.LeashedBy(who) && !its.Fight.Down;
                for(var side = 0; side < 2; side++) s.Free[side] = props.Held(who, side) == null && its.Hands.RpHelped(who, side, true) == null; BoardPlays(who, s, live, g, item, seat, dt, now);
            }
        }
    }
    private void BoardPlays(nint who, CardBodies.CardSitter s, BoardTables.BoardLive live, BoardGame g, RpItem item, int seat, float dt, double now) {
        s.Lead = s.Free[1] || !s.Free[0] ? 1 : 0; s.Peeks = 0; s.Smile = MathF.Max(0, s.Smile - dt / 5); s.Frown = MathF.Max(0, s.Frown - dt / 4.5f); s.Throws.Clear(); var turn = g.On && g.Turn == seat;
        // (won, lost; thinking for a while)
        if(g.End != BoardEnd.None && s.Round != g.Round) { if(s.DidNo >= 0) { if(g.Winner == seat) s.Smile = 1.2f; else if(g.Winner is 0 or 1) s.Frown = 1; } s.Round = g.Round; } s.DidNo = 1; if(s.TurnNo != g.Moves.Count) { s.TurnNo = g.Moves.Count; s.ThenAt = now + (turn ? 4 + 5 * s.Chance() : 1e9); } var thinks = turn && now > s.ThenAt && !live.Scene.Hands(seat, now) && live.Up[seat] < 0; if(thinks != (s.Move == CardBodies.CardMove.Drum)) (s.Move, s.MoveAt) = (thinks ? CardBodies.CardMove.Drum : CardBodies.CardMove.Rest, now);
        if(s.W < .3f) return; var f = BoardTables.BoardFrameOf(item.P); var place = BoardTables.BoardPlace(seat, s.High); Vector3? to = null;
        foreach(var o in new[] { seat, 1 - seat }) for(var h = 0; h < 2 && to == null; h++) if(live.Scene.HandAt(o, h, now) is { } hand) to = f.World(hand.P.At + new Vector3(0, 0, .02f));
        if(to is { } seen) { s.LooksAt = s.LooksAt == default ? seen : Vector3.Lerp(s.LooksAt, seen, 1 - MathF.Exp(-dt * 7)); s.LookTill = now + .5; }
        else if(now > s.LookTill) {
            s.LookTill = now + 1.1 + 2.6 * s.Chance(); var c = s.Chance(); Vector3? face = null; foreach(var o in Games.Cards.Bodies.cardSits.Values) if(o.Board == live && o.Seat == 1 - seat && o.Eye != default) face = o.Eye;
            s.LooksAt = c < (turn ? .10f : .34f) && face is { } theirs ? theirs : f.World(live.Scene.To >= 0 && c < .55f ? live.Scene.Spot(live.Scene.To) : new Vector3((s.Chance() - .5f) * .30f, (s.Chance() - .5f) * .26f, 0));
        }
        RpLookTo(who, s.LooksAt, .4f); var ahead = f.Way(place.Ahead); var way = s.LooksAt - s.Eye; var by = s.Eye == default ? 0 : Math.Clamp(WrapPi(MathF.Atan2(way.X, way.Z) - MathF.Atan2(ahead.X, ahead.Z)), -1.0f, 1.0f); s.Yaw += (by - s.Yaw) * (1 - MathF.Exp(-dt * 4.5f));
    }

    /// <summary>Whether something on the board's further off than they get, sat there and bent right over.</summary>
    internal bool BoardFar(CardBodies.CardSitter s, Vector3 at) { if(s.Fit.How == CardTable.How.Own) return false; var place = BoardTables.BoardPlace(s.Seat, s.High); var on = Vector2.Distance(new(at.X, at.Y), place.Edge + place.Away * s.Fit.Out); var tall = s.Body.Elbow + .47f * s.Body.Arm; return on > tall * .90f + s.Body.Arm * .93f + .03f; }
    /// <summary>How far that hand still is from where it's told to be, metres: it goes over there, it isn't there at once.</summary>
    internal float BoardOff(nint who, int side) => its.Hands.RpArmLags(who, side, "lean cards") is { } off && Root(who, out _, out _, out var scale) ? off * .53f * MathF.Max(scale.Y, .05f) : 9;
    /// <summary>Where that hand is: at a piece, at the chin, on the table's edge. Null: as the game has it.</summary>
    internal CardBodies.CardHold? BoardHold(nint who, CardBodies.CardSitter s, int side) {
        if(!s.Wants || s.W < .55f || !s.Free[side] || s.Board is not { Game: { } g } live || !props.Find(s.Item, out var item)) return null; var f = BoardTables.BoardFrameOf(item.P); var now = RpClock; var place = BoardTables.BoardPlace(s.Seat, s.High); float m = side == 1 ? 1 : -1, b = Math.Clamp(s.Body.Broad / .36f, .70f / f.Size, 1.5f); var small = Math.Clamp(s.Body.Arm / .53f, .35f, 1.4f);
        Vector3 D(float r, float a, float z) => SafeNormal(f.Way(place.Right * r + place.Ahead * a, z), Vector3.UnitZ); var elbow = D(m * .62f, -.35f, -.72f);
        if(live.Scene.HandAt(s.Seat, side == s.Lead ? 0 : 1, now) is { } on) {
            // (further than their arms go, small as they are: they point, and it goes by itself)
            if(live.Far[s.Seat]) { var chest = f.World(place.On(m * .30f * s.Body.Broad, -CardTable.Rail - .02f), .10f); var way = SafeNormal(f.World(on.At) - chest, f.Way(place.Ahead)); return new(chest + way * (s.Body.Arm * s.Size * .92f), way, SafeNormal(-Vector3.UnitY - way * Vector3.Dot(-Vector3.UnitY, way), -Vector3.UnitY), elbow, CardBodies.CardShape.Point, CardBodies.CardTouch.Tip, 0, false); }
            var man = on.P.Man; return new(f.World(on.At), D(-.20f * m, .60f, man ? -.80f : -.72f), D(-.05f * m, man ? -.80f : -.74f, man ? -.58f : -.62f), elbow, man ? CardBodies.CardShape.Man : CardBodies.CardShape.Piece, CardBodies.CardTouch.Tip, on.Grip, on.With); }
        if(s.Move == CardBodies.CardMove.Drum && side == s.Lead && s.Eye != default && now - s.MoveAt > .1) { var chin = s.Eye + (f.Way(place.Ahead) * .010f - Vector3.UnitY * .078f) * (s.Body.Eyes * s.Size / .66f); return new(chin, D(-m * .52f, -.30f, .80f), D(-m * .22f, -.86f, -.46f), D(m * .55f, .30f, -.80f), CardBodies.CardShape.Cup, CardBodies.CardTouch.Tip, .75f, false); }
        if(item.P.Pose != 0 || s.Fit.How != CardTable.How.Stool) return null; Vector3 P(float r, float a, float z) => f.World(place.On(r, a), z / f.Size - BoardScene.High);
        return new(P(m * (g.On && g.Turn == s.Seat ? .150f : .125f) * b, CardTable.OnEdge(-.045f + (s.Fore == side ? .018f : 0), f.Size), .030f), D(-.38f * m, .92f, -.10f), D(-.06f * m, -.10f, -1), elbow, CardBodies.CardShape.Rest, CardBodies.CardTouch.Palm, 0, false);
    }
}
