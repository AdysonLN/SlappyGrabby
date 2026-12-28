using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;
using static GrabbySlappy.QuickCatalog;
using QuickTile = GrabbySlappy.MainTiles.Tile;

namespace GrabbySlappy;

/// <summary>Everything the Quick Action Bar can hold: a list each feature adds its buttons to (in Plugin). It knows none of them: what's in a
/// group, how it is and what it does is the group's own. Those there are now, below, read the lists there are already: the main window's buttons,
/// the props, the signs, the faces, the DPS spots. One added to any of those can go on the bar - nothing to do here.</summary>
internal sealed class QuickCatalog {
    private readonly Dictionary<string, (QuickSource Source, QuickAction Action)?> found = new();
    private double foundAt = double.NegativeInfinity;

    /// <summary>The groups, in the picker's order.</summary>
    internal QuickSource[] Sources { get; private set; } = Array.Empty<QuickSource>();

    internal void Add(params QuickSource[] more) => Sources = [.. Sources, .. more];

    /// <summary>What an id does. Null: nobody's, or not for you (now).</summary>
    internal QuickAction? Find(string id) {
        // (looked for again once a second, found or not: favourites come and go, DPS is turned off, you're someone else)
        var now = ImGui.GetTime();
        if(now - foundAt > 1) { found.Clear(); foundAt = now; }
        if(!found.TryGetValue(id, out var one)) {
            foreach(var source in Sources) if(source.Find(id) is { } action) { one = (source, action); break; }
            found[id] = one;
        }
        one?.Source.Glance?.Look();
        return one?.Action;
    }

    /// <summary>One of an action's doings done - and how things are is looked at again right after.</summary>
    internal void Do(Action doing) {
        foreach(var source in Sources) source.Glance?.Again();
        doing();
    }

    /// <summary>What to call it - one that isn't there (any more, or on this character) too: by its id.</summary>
    internal string Label(string id) {
        if(Find(id) is { } action) return action.Label;
        foreach(var source in Sources) if(source.NameOf?.Invoke(id) is { } name) return name;
        return id[(id.IndexOf(':') + 1)..];
    }

    internal static string? QuickRest(string id, string prefix) => id.StartsWith(prefix, StringComparison.Ordinal) ? id[prefix.Length..] : null;

    internal static readonly QuickNow QuickOff = new(QuickState.Unavailable, "Slappy is switched off.");
}

/// <summary>The main window's buttons: a group for each of its rows.</summary>
internal sealed class QuickTiles(Settings config, MainTiles tiles) {
    private readonly QuickGlance glance = new(tiles.Refresh);

    internal QuickSource[] Sources => [
        Row("Together", FontAwesomeIcon.UserFriends, Look.Coral, Look.CoralLit, tiles.Together),
        Row("Fun", FontAwesomeIcon.Gamepad, Look.Teal, Look.TealLit, tiles.OnBar),
        Row("Character", FontAwesomeIcon.UserCircle, Look.Violet, Look.VioletLit, tiles.Character),
    ];

    private QuickSource Row(string name, FontAwesomeIcon icon, Vector4 accent, Vector4 fill, IReadOnlyList<QuickTile> row) {
        return new QuickSource(name, icon, accent, All, id => QuickRest(id, "main:") is { } tile && Seen(tile) is { } t ? Make(t) : null) { Glance = glance };

        IEnumerable<QuickAction> All() {
            foreach(var t in row) yield return Make(t);
        }

        QuickTile? Seen(string id) {
            for(var i = 0; i < row.Count; i++) if(row[i].Id == id) return row[i];
            return null;
        }

        QuickAction Make(QuickTile tile) {
            var id = tile.Id;
            return new QuickAction("main:" + id, tile.Label, tile.Icon, accent, fill, () => {
                if(!config.Enabled) return QuickOff;
                if(Seen(id) is not { } t) return new(QuickState.Unavailable);
                var (waiting, missing) = t.Now();
                return new(waiting ? QuickState.Waiting : t.Lit ? QuickState.On : missing ? QuickState.NeedsTarget : QuickState.Idle);
            }, () => {
                if(Seen(id) is not { } t) return;
                t.Do();
            }) { Tip = tile.Tip, Key = () => tile.Combo(config), OnTarget = tile.OnTarget, Other = tile.Other, OtherName = tile.OtherName };
        }
    }
}

/// <summary>The props: held, used and put away.</summary>
internal sealed class QuickProps(Settings config, PropPack propPack, Props props, PropDoings propDoings, PropWaits propWaits, Holds holds, DevKey devKey,
    BallGame ballGame, PlacedProps placedProps) {
    private bool quickHandFree;

    internal QuickSource Source => new("Props", FontAwesomeIcon.GlassMartiniAlt, Look.Violet, QuickPropsAll, QuickPropFind) {
        Glance = new(() => quickHandFree = SelfActor() is { } me && QuickFreeHand(me.Address) >= 0),
        NameOf = id => QuickRest(id, "prop:") is { } type ? RpName(type) : null,
    };

    private IEnumerable<QuickAction> QuickPropsAll() {
        foreach(var (_, _, icon, props) in RpMenu)
            foreach(var (type, name) in props)
                if(!RpDevOnly(type) || devKey.IsDev()) yield return QuickProp(type, name, icon);
    }

    private QuickAction? QuickPropFind(string id) {
        if(QuickRest(id, "prop:") is not { } wanted || RpDevOnly(wanted) && !devKey.IsDev()) return null;
        foreach(var (_, _, icon, props) in RpMenu)
            foreach(var (type, name) in props)
                if(type == wanted) return QuickProp(type, name, icon);
        return null;
    }

    private QuickAction QuickProp(string type, string name, FontAwesomeIcon group) =>
        new("prop:" + type, type == "rp_rocks" ? name + " glass" : name /* (its bottle has the same name) */, QuickPropIcon(type) is { } use ? RpUse(use).Icon : group, Look.Violet, Look.VioletLit, () => QuickPropNow(type), () => QuickPropPress(type)) {
            Letter = name[..1],
            PressName = () => QuickPropPressName(type),
            Stop = () => { if(SelfActor() is { } me && QuickHeld(me.Address, type) is { } item) props.LetGo(item.P.Id); },
            StopName = "Put away",
            Other = () => QuickPropOtherPress(type),
            OtherName = () => QuickPropOther(type)?.Name,
        };

    // (told apart by what they're for, where the group's own icon is another prop's; one not here has the group's)
    internal static Use? QuickPropIcon(string type) => type switch {
        "rp_wine" => Use.Sip, "rp_shaker" => Use.Shake, "rp_lighter" => Use.Flick, "rp_pack" => Use.TakeOne, "rp_vape" or "rp_vapepen" => Use.Puff,
        "rp_newscam" => Use.Film, _ => null
    };

    /// <summary>The one of this sort you have: in the right hand first, then the left, then the lips. (Not a lighter or a pack
    /// that's only there for a moment.)</summary>
    private RpItem? QuickHeld(nint me, string type) {
        RpItem? best = null;
        var most = -1;
        foreach(var item in props.All) {
            if(item.P.Owner != me || item.P.Type != type || item.P.Placed || item.Going || item.Lent) continue;
            var rank = item.P.Side is { } hand ? 1 + RpSide(hand) : 0;
            if(rank > most) (best, most) = (item, rank);
        }
        return best;
    }

    /// <summary>Put up on the ground, not held (a hoop, a dart board): no hand needed.</summary>
    private bool QuickStands(string type) => propPack.StandsUp(type);

    private int QuickFreeHand(nint me) => propDoings.FreeHand(me, 1) ? 1 : propDoings.FreeHand(me, 0) ? 0 : -1;

    private QuickNow QuickPropNow(string type) {
        if(!config.Enabled) return QuickOff;
        // (the first look starts them loading, as opening their window does - and again a while after that failed)
        if(!propPack.Ready()) return new(QuickState.Unavailable, propPack.Problem.Length > 0 ? "The props couldn't be loaded." : "Getting the props ready...");
        if(SelfActor() is not { } me) return new(QuickState.Unavailable);
        if(QuickHeld(me.Address, type) != null) return new(QuickState.On);
        return quickHandFree || QuickStands(type) ? default : new(QuickState.Unavailable, "Both hands are full.");
    }

    /// <summary>What a prop's mostly for: what a click on its bubble does. Null: nothing - an empty glass, the camera (only to be held).</summary>
    internal static Use? QuickMainUse(Prop prop) => prop.Rig.Kind == "drink" && prop.Fill <= .001f ? null : PropDoings.BubbleMain(prop) is var use && use is Use.Film or Use.Photo or Use.Interview ? null : use;

    // (those that go on until they're stopped; the rest are soon over by themselves)
    internal static bool QuickGoesOn(Use use) => use is Use.Wave or Use.Dribble or Use.Juggle or Use.Read or Use.Blow or Use.Curl or Use.Press or Use.Fan or Use.Film or Use.Talk or Use.Interview or Use.Flick or Use.Play;

    private string QuickPropPressName(string type) {
        if(SelfActor() is not { } me || QuickHeld(me.Address, type) is not { } item) return "Hold";
        if(props.Scene?.Doing(item.P.Id) is { } doing) return QuickGoesOn(doing.Action) ? "Stop" : RpUse(doing.Action).Name;
        return QuickMainUse(item.P) is { } use ? RpUse(use).Name : item.P.Capacity > 0 && !item.P.Busy ? "Refill" : RpName(type);
    }

    private void QuickPropPress(string type) {
        if(!propPack.Ready() || SelfActor() is not { } me) return;
        propDoings.Say(string.Empty);
        if(QuickStands(type)) { if(!ballGame.RpTooSoon()) ballGame.RpSetUp(type); }
        else if(QuickHeld(me.Address, type) is { } item) QuickPropUse(me.Address, item);
        else if(QuickFreeHand(me.Address) is var hand and >= 0) {
            // (out of a pack, if there's a hand for one - not one that's holding someone)
            if(ballGame.RpTooSoon()) { }
            else if(type != "rp_cigarette" || holds.HandBusy(1 - hand) || !propDoings.RpTakeOne(me.Address, hand)) propDoings.Equip(me.Address, hand, type, 1f);
        } else propDoings.Say("Both hands are full.");
        // (their window's likely shut: said where it's seen)
        if(propDoings.Said.Length > 0) Say("[Slappy & Grabby] " + propDoings.Said);
    }

    private void QuickPropUse(nint me, RpItem item) {
        if(props.Scene is not { } scene) return;
        var prop = item.P;
        if(scene.Doing(prop.Id) is { } doing) { if(QuickGoesOn(doing.Action)) scene.Stop(me, prop.Id); return; }
        // (poured into, still in its pack, about to be lit and puffed on: let be)
        if(prop.Busy || prop.Pack != null || propWaits.ToPuff(prop.Id)) return;
        switch(QuickMainUse(prop)) {
            // (an empty glass does nothing at all: filled again)
            case null: if(prop.Capacity > 0) scene.Stock(me, prop.Id, prop.Capacity, prop.Liquid); break;
            case Use.Pour:
                foreach(var glass in scene.PourTargets(me, prop.Id)) if(glass.Owner == me) { propDoings.RpDo(item, Use.Pour, glass.Id); return; }
                propDoings.Say("Hold an open glass with room in your other hand, or put one down in reach.");
                break;
            case Use.PutDown: placedProps.TogglePlacing(prop.Id); break;
            // (the rest as their window's buttons and their bubble have it: lit first, a cutter, a match's box in the other hand)
            case { } use: propDoings.RpUseIt(item, use, prop.Side is { } hand ? RpSide(hand) : 1); break;
        }
    }

    /// <summary>What else one of yours does, by how things are right now (Shift and a right click): its name and the doing of it.
    /// Null: nothing - none there, or it's in the middle of something.</summary>
    private (string Name, Action Do)? QuickPropOther(string type) {
        if(SelfActor() is not { } self || props.Scene is not { } scene) return null;
        var me = self.Address;
        // (one in the lips and one in a hand: the lips' one, or it could never be taken out)
        var item = propDoings.RpInMouth(me) is { Going: false, Lent: false } lips && lips.P.Type == type ? lips : QuickHeld(me, type);
        if(item == null) return null;
        var prop = item.P;
        if(prop.Rig.Kind == "vape") return propDoings.Auto(item) ? ("Stop auto puff", () => propDoings.AutoSet(item, false)) : ("Start auto puff", () => propDoings.RpAutoStart(item));
        if(type == "rp_lighter") {
            if(!propDoings.RpLighterReady(item)) return null;
            foreach(var one in props.All)
                if(one.P is { Rig.Kind: "smoke", Lit: false, Busy: false, Placed: false, Pack: null } && !one.Going && one.P.Owner == me)
                    return ("Light " + RpName(one.P.Type).ToLowerInvariant(), () => propDoings.RpDo(one, Use.LightUp, prop.Id));
            return null;
        }
        // (still in its pack, about to be lit or puffed on: let be)
        if(prop.Busy || prop.Pack != null || propWaits.ToPuff(prop.Id) || propWaits.ToLight(prop.Id)) return null;
        if(prop.Rig.Kind == "smoke") {
            if(!prop.Mouth) return ("Put in lips", () => propDoings.RpDo(item, Use.ToLips));
            return ("Take out of lips", () => {
                if(QuickFreeHand(me) is var hand and >= 0) propDoings.RpDo(item, Use.TakeOut, 0, hand);
                else propDoings.Say("Both hands are full.");
            });
        }
        if(PropScene.PoursOut(prop.Rig))
            foreach(var glass in scene.PourTargets(me, prop.Id))
                if(glass.Owner == me) return (RpUse(Use.Pour).Name, () => propDoings.RpDo(item, Use.Pour, glass.Id));
        foreach(var use in PropScene.Actions(prop)) if(use is Use.Finish or Use.Present) return (use == Use.Present ? RpUse(use).Tip : RpUse(use).Name, () => propDoings.RpDo(item, use));
        return null;
    }

    private void QuickPropOtherPress(string type) {
        if(QuickPropOther(type) is not { } other) return;
        propDoings.Say(string.Empty);
        other.Do();
        if(propDoings.Said.Length > 0) Say("[Slappy & Grabby] " + propDoings.Said);
    }
}

/// <summary>The hand signs: made with both hands, or with the one the phone leaves free.</summary>
internal sealed class QuickSigns(Settings config, Phone phone, PhoneFaces phoneFaces, SignSelection signSelection, PairEmotes pairEmotes, Signs signs) {
    internal QuickSource Source => new("Signs", FontAwesomeIcon.HandPaper, Look.Violet, QuickSignsAll, QuickSignFind);

    private IEnumerable<QuickAction> QuickSignsAll() {
        for(var i = 1; i < GestureNames.Length; i++) if(QuickSignThere((Gesture)i)) yield return QuickSign((Gesture)i);
    }

    private QuickAction? QuickSignFind(string id) =>
        QuickRest(id, "sign:") is { } name && Enum.TryParse<Gesture>(name, out var kind) && kind.ToString() == name && QuickSignThere(kind) ? QuickSign(kind) : null;

    // (the ones past the names are the hands' own, in between)
    private bool QuickSignThere(Gesture kind) =>
        (int)kind > 0 && (int)kind < GestureNames.Length && GestureNames[(int)kind].Length != 0 && signSelection.SignShown(kind) && SignAllowed(SelfActor()?.Address ?? 0, kind);

    private QuickAction QuickSign(Gesture kind) =>
        new("sign:" + kind, GestureNames[(int)kind], SignIcon(kind), Look.Violet, Look.VioletLit, () => {
            if(!config.Enabled) return QuickOff;
            if(phone.IsOut && !PhoneGesture(kind)) return new(QuickState.Unavailable, "It takes both hands - put the phone away first.");
            return new(QuickSignUp == kind ? QuickState.On : QuickState.Idle);
        }, () => QuickSignPress(kind)) { PressName = () => QuickSignUp == kind ? "Lower hands" : "Make the sign" };

    // (the phone out: its free hand's)
    private Gesture QuickSignUp => (phone.IsOut ? phoneFaces.Sign : signSelection.Mine).Kind;

    private void QuickSignPress(Gesture kind) {
        var next = QuickSignUp == kind ? Gesture.None : kind;
        if(phone.IsOut) { phoneFaces.Pick(next); return; }
        pairEmotes.Stop();
        if(next != Gesture.Point) signs.CancelPointPick();
        // (moved by hand: kept from one sign to another of its sort, as in their window)
        var was = signSelection.Mine;
        var other = PairedSign(was.Kind) != PairedSign(next) || SuggestiveSign(was.Kind) != SuggestiveSign(next);
        signSelection.Raise(other ? new(next, was.Sides, was.Animate, Face: was.Face, Tongue: was.Tongue)
            : new(next, was.Sides, was.Animate, was.Height, was.Width, was.Reach, was.Tilt, was.Face, was.Tongue));
    }
}

/// <summary>The faces you wear: your saved ones and the expressions.</summary>
internal sealed class QuickFaces(Settings config, Phone phone, PhoneFaces phoneFaces, WornFace wornFace, HeldFaces heldFaces, Action Save) {
    internal QuickSource Source => new("Faces", FontAwesomeIcon.Smile, Look.Violet, QuickFacesAll, QuickFaceFind);

    private IEnumerable<QuickAction> QuickFacesAll() {
        foreach(var pick in wornFace.Picks()) {
            if(pick.Saved is { } fav) yield return QuickFavorite(fav);
            else if(IdleLookFor(pick.Id) is { } look) yield return QuickFace(pick.Id, look);
        }
    }

    private QuickAction? QuickFaceFind(string id) {
        if(QuickRest(id, "facefav:") is { } name) return QuickFavoriteNamed(name) is { } fav ? QuickFavorite(fav) : null;
        return QuickRest(id, "face:") is { } number && int.TryParse(number, out var style) && IdleLookFor(style) is { } look ? QuickFace(style, look) : null;
    }

    private IdleFacePreset? QuickFavoriteNamed(string name) {
        if(config.IdleFaceFavorites is { } favorites) foreach(var fav in favorites) if(fav.Name == name) return fav;
        return null;
    }

    // (one of the game's own faces held for the phone: that's what's seen, not yours)
    private bool QuickFaceHidden => phone.IsOut && heldFaces.Mine != 0;

    private QuickAction QuickFace(int id, IdleLook look) {
        // (a favourite with the same expression in it: that's what's on, not this)
        bool Worn() => !QuickFaceHidden && wornFace.Pick() == new FacePick(id);
        return new QuickAction($"face:{id}", look.Style.Name, look.Icon, Look.Violet, Look.VioletLit,
            () => !config.Enabled ? QuickOff : new(Worn() ? QuickState.On : QuickState.Idle),
            () => {
                // (combined with another mouth: that goes too, or taking it off would leave half a face)
                if(Worn()) { if(!phone.IsOut) config.IdleFaceMouth = 0; QuickWear(new(0)); }
                else QuickWear(new(id));
            }) { PressName = () => Worn() ? "Take off" : "Wear" };
    }

    private QuickAction QuickFavorite(IdleFacePreset fav) {
        // (by its name each time: saved over, it's another one; deleted, none)
        var name = fav.Name;
        bool Worn() => !QuickFaceHidden && QuickFavoriteNamed(name) is { } one && wornFace.Is(one);
        return new QuickAction("facefav:" + name, name, FavoriteIcon(fav), Look.Violet, Look.VioletLit,
            () => !config.Enabled ? QuickOff : QuickFavoriteNamed(name) == null ? new(QuickState.Unavailable, "That favorite was deleted.") : new(Worn() ? QuickState.On : QuickState.Idle),
            () => {
                if(QuickFavoriteNamed(name) is not { } one) return;
                if(!Worn()) { QuickWear(new(0, one)); return; }
                // (on since before the plugin loaded: nothing kept to go back to, so what came with it goes with it)
                if(!wornFace.GoesBack) { config.IdleFaceMouth = 0; config.IdleFaceTongue = config.IdleFaceDrool = false; }
                QuickWear(new(0));
            }) { PressName = () => Worn() ? "Take off" : "Wear", LogName = "facefav" };
    }

    private void QuickWear(FacePick pick) {
        if(phone.IsOut) { phoneFaces.Wear(pick); return; }
        wornFace.Wear(pick);
        Save();
    }
}

/// <summary>A DPS with your target, by the spot.</summary>
internal sealed class QuickDps(Settings config, DpsSession dps, LineUps lineUps, DpsCommands dpsCommands) {
    private readonly bool[] quickDpsLit = new bool[DpsNames.Length * 2], quickDpsAsked = new bool[DpsNames.Length * 2];

    internal QuickSource Source => new("DPS", FontAwesomeIcon.Fire, Look.Amber, QuickDpsAll, QuickDpsFind) { Glance = new(QuickLook), Listed = Listed };

    // (as the main window's row: with 18+ options out of sight only while there's one to stop. A tile on the bar keeps its slot)
    private bool Listed() => AdultOptions.AdultShown(config) || dps.AnyWithYou;

    private void QuickLook() {
        for(var i = 0; i < quickDpsLit.Length; i++) quickDpsLit[i] = config.DpsOn && (i % 2 == 1 ? dps.ReceivingIn(i / 2) : dps.GivingIn(i / 2));
        // (asked, and not on yet: a click now takes it back)
        Array.Clear(quickDpsAsked);
        for(var i = 0; i < dps.Count; i++) {
            var mine = dps.RequestAt(i);
            if(mine.Hole * 2 + 1 < quickDpsAsked.Length) quickDpsAsked[mine.Hole * 2 + (mine.Bottom ? 1 : 0)] = true;
        }
    }

    private IEnumerable<QuickAction> QuickDpsAll() {
        if(!config.DpsOn || SelfLalafell || !Listed()) yield break;
        for(var i = 0; i < quickDpsLit.Length; i++) yield return QuickDpsSpot(i / 2, i % 2 == 1);
    }

    private QuickAction? QuickDpsFind(string id) {
        if(QuickRest(id, "dps:") == null) return null;
        foreach(var action in QuickDpsAll()) if(action.Id == id) return action;
        return null;
    }

    // (the same as /slappy top and bot: who's asked, and what's allowed, is all theirs. A mouth or a hand: in front, as with those)
    private QuickAction QuickDpsSpot(int which, bool bottom) =>
        new($"dps:{(bottom ? "bot" : "top")}:{which}", (bottom ? "Bottom: " : "Top: ") + DpsButtons.SpotAt(which).Name,
            bottom ? FontAwesomeIcon.ArrowDown : FontAwesomeIcon.ArrowUp,
            Look.Amber, bottom ? Look.DpsPinkLit : Look.AmberLit, () => {
                if(!config.Enabled) return QuickOff;
                if(!config.DpsOn) return new(QuickState.Unavailable, "DPS is switched off.");
                if(NoFollowHere || Client.IsGPosing) return new(QuickState.Unavailable, "Not in a duty, PvP or GPose.");
                if(lineUps.GoingFor(which, bottom)) return new(QuickState.Waiting);
                if(quickDpsLit[which * 2 + (bottom ? 1 : 0)]) return new(QuickState.On);
                if(quickDpsAsked[which * 2 + (bottom ? 1 : 0)]) return new(QuickState.Waiting);
                // (a hand: on yourself, with nobody targeted)
                return new(Targets.Target == null && !DpsLink.Hand(which) ? QuickState.NeedsTarget : QuickState.Idle);
            }, () => dpsCommands.DpsCommand(which, bottom)) { Letter = DpsButtons.SpotAt(which).Letter, PressName = () => bottom ? "Receive" : "Give", OnTarget = true };
}
