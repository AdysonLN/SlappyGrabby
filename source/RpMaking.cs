using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Interface;
using SlappyProps;

namespace GrabbySlappy;

// A drink really made: the glass for it in one hand, or put down, and all that goes in it poured out of its own bottle by the other, one after
// the other - then what goes on top.
internal sealed partial class Bartending(PropDoings propDoings, Props props, Toybox toybox, PropWaits propWaits, PropDoings.Placed placed) {
    internal static (Top Top, string Word, FontAwesomeIcon Sign)[] RpTopNames { get; } = [
        (Top.Ice, "Ice", FontAwesomeIcon.Cubes), (Top.Fluff, "Marshmallows", FontAwesomeIcon.Cloud),
        (Top.Straw, "Straw", FontAwesomeIcon.GripLinesVertical), (Top.Cream, "Whipped cream", FontAwesomeIcon.IceCream), (Top.Cherry, "Cherry", FontAwesomeIcon.AppleAlt), (Top.Mint, "Mint", FontAwesomeIcon.Leaf),
        (Top.Slices, "Slices in it", FontAwesomeIcon.Lemon), (Top.Garnish, "On the rim", FontAwesomeIcon.Lemon), (Top.Umbrella, "Umbrella", FontAwesomeIcon.UmbrellaBeach), (Top.Salt, "Salt rim", FontAwesomeIcon.Snowflake),
        (Top.Stick, "Cinnamon", FontAwesomeIcon.Mitten), (Top.Pearls, "Pearls", FontAwesomeIcon.EllipsisH), (Top.Lid, "Lid", FontAwesomeIcon.HatCowboy),
    ];

    internal enum RpMakeHow { InHand, Placed, Ready }

    private sealed class RpMaking {
        public required RpRecipes.Recipe R;
        public long Glass;
        public bool Placed, Dressed;
        public int Stage, Tries;                             // (0: the glass there, 1: what's under it all, 2: poured, 3: on top)
        public double Since;
        public readonly Queue<Top> First = new(), Last = new();
        public readonly Queue<(string Thing, float Upto)> Pours = new();   // (how much there's to be in it after that)
        public string Doing = string.Empty;
    }
    private RpMaking? rpMaking;
    internal bool RpMakingDrink => rpMaking != null;
    internal bool RpMakingFor(long id) => rpMaking?.Glass == id;
    internal bool RpDrinkNeedsHand => RpMakingDrink || rpAdds.Count > 0;

    /// <summary>Picked off the menu: a glass for it - in the hand it is, or the same kind that's there - and off it goes.</summary>
    internal void RpMakePicked(nint who, int hand, RpRecipes.Recipe r, RpMakeHow how) {
        if(how == RpMakeHow.Ready) { RpMakingEnd(); RpMakeIt(who, hand, r); return; }
        propDoings.Say(string.Empty);
        if(how == RpMakeHow.InHand && !propDoings.FreeHand(who, 1 - hand)) { propDoings.Say("Your other hand has to be free: it pours."); return; }
        var glass = props.Has(who, hand);
        if(glass != null && (glass.P.Type != r.Glass || glass.P.Busy)) { props.Remove(glass.P.Id); glass = null; }
        toybox.PutAway(hand);
        glass ??= propDoings.Equip(who, hand, r.Glass, 0);
        if(glass == null) return;
        RpMakeIn(glass, r, how == RpMakeHow.Placed);
        if(how == RpMakeHow.Placed && rpMaking != null) placed.Props.StartPlacing(glass.P.Id);
    }

    /// <summary>Into that hand: the glass for it, or the same glass over again.</summary>
    private void RpMakeIt(nint who, int hand, RpRecipes.Recipe r) {
        propDoings.Say(string.Empty);
        if(props.Scene is not { } scene) return;
        if(props.Has(who, hand) is { } had) {
            if(had.P.Type == r.Glass) { if(!scene.Make(who, had.P.Id, r)) propDoings.Say("Finish what you're doing with it first."); return; }
            props.Remove(had.P.Id);
        }
        toybox.PutAway(hand);
        if(propDoings.Equip(who, hand, r.Glass, 0) is { } item) scene.Make(who, item.P.Id, r);
    }

    /// <summary>Made in a glass there is: emptied first. place: once it's been put down.</summary>
    internal void RpMakeIn(RpItem glass, RpRecipes.Recipe r, bool place = false) {
        RpMakingEnd();
        if(props.Scene is not { } scene || SelfActor() is not { } me || glass.P.Type != r.Glass || glass.P.Busy || glass.P.Placed && !placed.Adopt(glass)) { propDoings.Say("Finish what you're doing with it first."); return; }
        var p = glass.P;
        var made = RpRecipes.Make(r, p.Rig, p.Capacity);
        scene.Stock(me.Address, p.Id, 0, RpRecipes.Middle(made.Mix));
        p.IceOn = false;
        scene.Dress(p.Id, Top.None, made.Dress with { Froth = 0, Art = Art.None });
        var making = new RpMaking { R = r, Glass = p.Id, Placed = place, Since = clock.Elapsed.TotalSeconds };
        // (at the bottom, or on the rim, before anything's in it)
        const Top under = Top.Ice | Top.Pearls | Top.Salt;
        foreach(var (top, _, _) in RpTopNames) if((made.Tops & top) != 0) ((under & top) != 0 ? making.First : making.Last).Enqueue(top);
        var all = r.In().Sum(i => i.Ml);
        var upto = 0f;
        foreach(var (thing, ml) in r.In()) making.Pours.Enqueue((thing, upto += ml * made.Fill * p.Capacity / MathF.Max(all, 1)));
        rpMaking = making;
    }

    /// <summary>Not gone on with: what's in it so far stays.</summary>
    internal void RpMakingEnd() {
        if(rpMaking == null) return;
        var glass = rpMaking.Glass;
        rpMaking = null;
        props.Scene?.Make(glass, false);
        propWaits.CancelPour(glass);
        foreach(var lent in props.All.Where(i => i.Lent && i.From.Length == 0).ToArray()) { if(lent.P.Busy) props.Scene?.Stop(lent.P.Owner, lent.P.Id); else props.LetGo(lent.P.Id); }
    }

    /// <summary>How it's getting on: "Mojito: white rum".</summary>
    internal string RpMakingSays => rpMaking is not { } m ? string.Empty : m.Placed && m.Stage == 0 ? $"{m.R.Name}: click where the glass goes." : m.Doing.Length > 0 ? $"{m.R.Name}: {m.Doing.ToLowerInvariant()}" : m.R.Name;

    /// <summary>(The UI, every frame) one thing after the other, each once the last's done.</summary>
    internal void RpMakingOn() {
        if(rpMaking is not { } m) return;
        if(SelfActor() is not { } me || props.Scene is not { } scene || !props.Find(m.Glass, out var glass) || glass.Going || glass.From.Length > 0) { RpMakingEnd(); return; }
        var p = glass.P;
        var now = clock.Elapsed.TotalSeconds;
        if(p.Placed && Root(me.Address, out var at, out _, out _) && new Vector2(p.Grip.At.X - at.X, p.Grip.At.Z - at.Z).Length() > 2.1f) { RpMakingEnd(); propDoings.Say("Too far from the glass."); return; }
        // (its foam, its straw's colour: from the first of it on)
        if(!m.Dressed && m.Stage == 2 && p.Ml > 3) { m.Dressed = true; scene.Dress(p.Id, p.Tops, RpRecipes.Make(m.R, p.Rig, p.Capacity).Dress with { Art = Art.None }); }
        var busy = p.Busy || propWaits.Together != null || propDoings.RpOnWay || rpAdds.Count > 0;
        foreach(var item in props.All) busy |= item.From.Length == 0 && item.P.Owner == me.Address && (item.P.Busy || item.Lent && (!item.P.Kept || item.PutBy >= 0));
        if(busy) { m.Since = now; return; }
        if(now - m.Since < (m.Stage == 0 ? .5 : m.Stage == 2 ? 0 : .08)) return;
        m.Since = now;
        switch(m.Stage) {
            case 0:
                if(m.Placed ? !p.Placed : !p.Placed && glass.Way.Over < 1) { if(m.Placed && !placed.Props.Placing(p.Id)) RpMakingEnd(); return; }
                m.Stage = 1;
                scene.Make(p.Id, true);                      // (from here on it's held up before them, and looked at)
                break;
            case 1:
                if(m.First.TryDequeue(out var under)) { m.Doing = RpTopName(under); propDoings.RpDress(glass, under, true); } else m.Stage = 2;
                break;
            case 2:
                // (what the last of it came out of: in the other hand still, at their back)
                var had = props.All.FirstOrDefault(i => i.Lent && i.P.Kept && i.From.Length == 0 && !i.Going && i.P.Owner == me.Address);
                while(m.Pours.TryPeek(out var done) && done.Upto - p.Ml < 1.2f) { m.Pours.Dequeue(); m.Tries = 0; }
                if(!m.Pours.TryPeek(out var next)) {
                    if(had != null) { props.LetGo(had.P.Id); break; }
                    m.Stage = 3;
                    scene.Finish(me.Address, p.Id, m.R);
                    break;
                }
                var lacks = next.Upto - p.Ml;
                m.Doing = RpRecipes.Things[next.Thing].Name;
                // (something else next: that one's put by there, the next one's taken up. More of the same: poured on)
                if(had != null && had.Has != next.Thing) { props.LetGo(had.P.Id); break; }
                // (they don't get there from where they are, or it won't go in: it's in there all the same. A drink that's begun is made)
                if(++m.Tries > 2) { if(had != null) props.LetGo(had.P.Id); scene.AddTo(me.Address, p.Id, next.Thing, lacks, m.R.Pour < .5f); }
                else if(had != null) { rpPourMl = lacks; propDoings.RpDo(had, Use.Pour, p.Id, fast: lacks > 90, ml: lacks); }
                else RpPourSome(me.Address, scene, glass, next.Thing, lacks, m.R.Pour < .5f);
                break;
            default:
                if(m.Last.TryDequeue(out var over)) { m.Doing = RpTopName(over); propDoings.RpDress(glass, over, true); break; }
                rpMaking = null;
                scene.Make(p.Id, false);
                propDoings.Say($"{m.R.Name}: done.");
                break;
        }
    }

    internal static string RpTopName(Top top) { foreach(var (its, word, _) in RpTopNames) if(its == top) return word; return string.Empty; }
}
