using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SlappyProps;
using static GrabbySlappy.BoardTables;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

/// <summary>Your way to your seat at a card table, and whether you've sat down there.</summary>
internal sealed class CardWalk(GameParts parts, GameHub games) : Game(parts, games) {
    internal void CardSelf(nint me, Vector3 at, float dt, double now) {
        cardRing = null; if(Games.Cards.cardMine.Length == 0) return; if(Games.Cards.cardLives.TryGetValue(Games.Cards.cardMine, out var lost) && lost.Game is { Closed: false } && now - lost.SeenAt < CardTables.CardLost + 1 && Games.Cards.CardItem(Games.Cards.cardMine) == null) { Games.Cards.CardSits(false); return; }   // (not there just now: a moment, before it's taken for gone)
        if(!Games.Cards.cardLives.TryGetValue(Games.Cards.cardMine, out var live) || Games.Cards.CardItem(Games.Cards.cardMine) is not { } item || live.Game is not { } g || g.Closed) { Games.Cards.CardNotAt(); return; }
        // (somebody else is the bank by now, or you are)
        if(Games.Cards.cardIsDealer && g.Host != Games.Cards.CardMe) { Games.Cards.CardNotAt(); return; } if(!Games.Cards.cardIsDealer && g.Host == Games.Cards.CardMe && g.SeatOf(Games.Cards.CardMe) < 0 && !(Games.Cards.cardMe?.Waits(CardWant.Sit) ?? false)) { if(!g.Hosted) { Games.Cards.CardNotAt(); return; } Games.Cards.CardIsAt(Games.Cards.cardMine, true); }
        var seat = Games.Cards.cardIsDealer ? -1 : g.SeatOf(Games.Cards.CardMe);
        if(!Games.Cards.cardIsDealer && seat < 0) {
            // (not yet, or not any more: it said why)
            var why = live.Heard!.Refused == Games.Cards.CardMe ? live.Heard.Why : string.Empty; if(!Games.Cards.cardMe!.Waits(CardWant.Sit)) { if(why.Length > 0 && now - Games.Cards.cardAskedAt < 30) Games.Cards.CardWarns(why); Games.Cards.CardNotAt(); }
            else if(now - Games.Cards.cardAskedAt > 12) { Games.Cards.cardMe.Drop(_ => true); Games.Cards.CardWarns("The table doesn't answer. Is its owner still here?"); Games.Cards.CardNotAt(); }
            return;
        }
        live.Me = Games.Cards.CardMe; var place = CardTable.At(g.Kind, g.Hosted, seat); var spot = CardTables.CardFrameOf(item.P).Floor(place.Seat); spot.Y = at.Y; var far = Vector2.Distance(new(spot.X, spot.Z), new(at.X, at.Z)); var moves = CardMoving(me, at, dt);
        Games.Cards.CardSits(Games.Cards.cardSat ? far < CardTables.CardStays && !moves : !moves && far < (config.RpCardWalks && !cardWalked ? .30f : 1.15f)); if(Games.Cards.cardSat) (cardWalked, cardStill, cardStucks, cardNotBy) = (false, 0, 0, 0); else if(far > .30f) cardRing = spot;
        // (not getting on: a chair, a wall in the way. Round the other side then; sat down from as near as they've got; or it's left to them)
        if(cardRing != null && config.RpCardWalks && (walkHook || cardTestWalks) && !cardWalked) {
            cardStill = moves ? 0 : cardStill + dt;
            if(cardStill > CardTables.CardGivesUp) { cardStill = 0; if(far < CardTables.CardStays - .3f) { Games.Cards.CardSits(true); cardRing = null; } else if(cardStucks++ == 0) cardNotBy = cardBy; else { cardWalked = true; Games.Cards.CardWarns("Something's in the way. Go to your seat yourself."); } }
        }
        if(Games.Cards.CardOff(far > CardTables.CardStays, dt)) { Games.Cards.CardGetUp(); Games.Cards.CardWarns("You walked off: you've left the table."); }
    }
    internal Vector3? cardRing { get; private set; } private bool cardWalked; private float cardStill; private int cardStucks, cardNotBy, cardBy; 
    private Vector3 cardWas; private float cardMoves; internal bool cardTestWalks { get; }       // (the tests walk them by hand)
    /// <summary>Whether you're walking by your own keys: then you're up at once.</summary>
    private bool CardMoving(nint me, Vector3 at, float dt) { var by = Vector3.Distance(at, cardWas) / MathF.Max(dt, .001f); cardWas = at; cardMoves = by is > .35f and < 30 ? .25f : MathF.Max(0, cardMoves - dt); return cardMoves > 0; }
    /// <summary>On the way there by itself, round the table. Null: stays where it is.</summary>
    internal Vector3? CardWalks() {
        if(!config.RpCardWalks || cardWalked || cardRing is not { } to || Games.Cards.cardSat || Games.Cards.cardMine.Length == 0 || Games.Cards.CardItem(Games.Cards.cardMine) is not { } on || SelfActor() is not { } me || !Root(me.Address, out var at, out _, out _)) return null; var table = CardTables.CardFrameOf(on.P); Vector3 a = table.Own(at), b = table.Own(to);
        if(Vector2.Distance(new(a.X, a.Y), new(b.X, b.Y)) < .16f) return null; return table.Floor(CardTable.Way(CardTables.CardKindOf(on.P), new(a.X, a.Y), new(b.X, b.Y), .16f, cardNotBy, out cardBy)) with { Y = at.Y };
    }
}
