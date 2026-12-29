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

/// <summary>What the props ask of a card table.</summary>
internal sealed class CardProps(GameParts its, GameHub Games) : TableGame {
    internal override bool Has(string kind) => kind == "cards";
    internal override float Ahead => 3.0f + 1.2f * (TableSizing.Fair(its.Config.RpCardSize) - 1);
    internal override void PutUp(RpItem item) => item.P.Size = TableSizing.Fair(its.Config.RpCardSize);
    internal override void MenuOfYours(RpItem item, nint me) => TableSizing.Menu(its, item, "Table", ref its.Config.RpCardSize);
    internal override string PutUpSays(string type) => "Shift + drag moves it, then click what's over it to open it.";
    internal override (string[] Poses, string[] Tips, string[] Dyes, (string Name, string Dyes)[] Sets)? Words(string type) =>
        type == "rp_roulette" ? (["Roulette"], ["Up to five against whoever put it up. One nought."], CardTables.RpCardDyes, CardTables.RpCardSets) : (CardTables.RpCardPoses, CardTables.RpCardTips, CardTables.RpCardDyes, CardTables.RpCardSets);
    internal override bool Stirs(RpItem item) => Games.Cards.CardStirs(item);
    internal override bool Played(RpItem item) => Games.Cards.CardPlayed(item);
    internal override bool MineIs(RpItem item) => Games.Cards.CardMineIs(item);
    internal override Part[]? Parts(RpItem item) => Games.Cards.Bones.Of(item);
    internal override void Menu(RpItem item, nint me) => Games.Cards.CardMenu(item, me);
    internal override float Comes => 2.4f;
    internal override bool Holds(nint who, int side) => Games.Cards.Bodies.CardHoldOf(who, side) != null;
    internal override bool Aim(nint who, int side, in RpArmView arm, out LaidHand? to) { to = Games.Cards.Bodies.CardHoldOf(who, side) is { } on ? Games.Cards.Bodies.CardAim(who, side, arm, on) : null; return true; }
    internal override void Owners(HashSet<nint> owners) { foreach(var who in Games.Cards.Bodies.cardSits.Keys) owners.Add(who); }
    internal override bool Keeps(RpItem item) => Games.Cards.Stay.CardCatches(item);
    internal override RpItem? KeptFor(RemotePlayer remote, in RpSaid said) => Games.Cards.Stay.CardCaughtBy(remote, said);
}
