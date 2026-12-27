using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;
using QuickTile = (string Id, Dalamud.Interface.FontAwesomeIcon Icon, string Label, bool Lit, System.Action Do, string Tip);

namespace GrabbySlappy;

// Everything the Quick Action Bar can hold, read from the lists there are already: the main window's buttons, the props, the
// signs, the faces, the DPS spots. One added to any of those can go on the bar - nothing to do here.
public sealed partial class Plugin {
    private QuickSource[]? quickSources;
    private QuickSource[] QuickSources => quickSources ??= new[] {
        QuickTiles("Together", FontAwesomeIcon.UserFriends, Look.Coral, Look.CoralLit, 0),
        QuickTiles("Fun", FontAwesomeIcon.Gamepad, Look.Teal, Look.TealLit, 1),
        QuickTiles("Character", FontAwesomeIcon.UserCircle, Look.Violet, Look.VioletLit, 2),
        new QuickSource("Props", FontAwesomeIcon.GlassMartiniAlt, Look.Violet, QuickProps, QuickPropFind),
        new QuickSource("Signs", FontAwesomeIcon.HandPaper, Look.Violet, QuickSigns, QuickSignFind),
        new QuickSource("Faces", FontAwesomeIcon.Smile, Look.Violet, QuickFaces, QuickFaceFind),
        new QuickSource("DPS", FontAwesomeIcon.Fire, Look.Amber, QuickDps, QuickDpsFind),
    };

    // ---------------------------------------------------------------- by id

    private readonly Dictionary<string, QuickAction?> quickFound = new();
    private double quickFoundAt = double.NegativeInfinity;

    /// <summary>What an id does. Null: nobody's, or not for you (now).</summary>
    private QuickAction? QuickFind(string id) {
        // (looked for again once a second, found or not: favourites come and go, DPS is turned off, you're someone else)
        var now = ImGui.GetTime();
        if(now - quickFoundAt > 1) { quickFound.Clear(); quickFoundAt = now; }
        if(quickFound.TryGetValue(id, out var found)) return found;
        foreach(var source in QuickSources) if((found = source.Find(id)) != null) break;
        return quickFound[id] = found;
    }

    internal static string? QuickRest(string id, string prefix) => id.StartsWith(prefix, StringComparison.Ordinal) ? id[prefix.Length..] : null;

    private static readonly QuickNow QuickOff = new(QuickState.Unavailable, "Slappy is switched off.");

    // ---------------------------------------------------------------- how things are (what costs something to ask: ten times a second)

    private double quickSeenAt = double.NegativeInfinity;
    private QuickTile[][] quickTiles = Array.Empty<QuickTile[]>();
    private readonly bool[] quickDpsLit = new bool[DpsNames.Length * 2], quickDpsAsked = new bool[DpsNames.Length * 2];
    private bool quickHandFree;

    private void QuickLook() {
        var now = ImGui.GetTime();
        if(now - quickSeenAt < .1) return;
        quickSeenAt = now;
        quickTiles = new[] { MainTiles.TogetherTiles(this), MainTiles.FunTiles(this), MainTiles.CharacterTiles(this) };
        quickHandFree = SelfActor() is { } me && QuickFreeHand(me.Address) >= 0;
        for(var i = 0; i < quickDpsLit.Length; i++) quickDpsLit[i] = config.DpsOn && (i % 2 == 1 ? dps.ReceivingIn(i / 2) : dps.GivingIn(i / 2));
        // (asked, and not on yet: a click now takes it back)
        Array.Clear(quickDpsAsked);
        for(var i = 0; i < dps.Count; i++) {
            var mine = dps.RequestAt(i);
            if(mine.Hole * 2 + 1 < quickDpsAsked.Length) quickDpsAsked[mine.Hole * 2 + (mine.Bottom ? 1 : 0)] = true;
        }
    }

    /// <summary>Something's been pressed: looked at again right after.</summary>
    private void QuickLookAgain() => quickSeenAt = double.NegativeInfinity;

    // ---------------------------------------------------------------- the main window's buttons

    private QuickSource QuickTiles(string name, FontAwesomeIcon icon, Vector4 accent, Vector4 fill, int row) {
        return new QuickSource(name, icon, accent, All, id => QuickRest(id, "main:") is { } tile && Seen(tile) is { } t ? Make(t) : null);

        IEnumerable<QuickAction> All() {
            QuickLook();
            foreach(var t in quickTiles[row]) yield return Make(t);
        }

        QuickTile? Seen(string id) {
            QuickLook();
            foreach(var t in quickTiles[row]) if(t.Id == id) return t;
            return null;
        }

        QuickAction Make(QuickTile tile) {
            var id = tile.Id;
            return new QuickAction("main:" + id, tile.Label, tile.Icon, accent, fill, () => {
                if(!mainConfig.Enabled) return QuickOff;
                if(Seen(id) is not { } t) return new(QuickState.Unavailable);
                var (waiting, missing) = MainTiles.TileNow(this, id, t.Lit);
                return new(waiting ? QuickState.Waiting : t.Lit ? QuickState.On : missing ? QuickState.NeedsTarget : QuickState.Idle);
            }, () => {
                if(Seen(id) is not { } t) return;
                QuickLookAgain();
                t.Do();
            }) { Tip = tile.Tip, Key = () => MainTiles.TileKeyCombo(this, id), OnTarget = MainTiles.TileOnTarget(id),
                Other = id == "phone" ? phoneSnap.Take : null, OtherName = id == "phone" ? () => phoneUp && !phoneSnap.Taking ? "Take photo" : null : null };
        }
    }

    // ---------------------------------------------------------------- props

    private IEnumerable<QuickAction> QuickProps() {
        foreach(var (_, _, icon, props) in RpGroups)
            foreach(var (type, name) in props)
                if(!RpDevOnly(type) || IsDev()) yield return QuickProp(type, name, icon);
    }

    private QuickAction? QuickPropFind(string id) {
        if(QuickRest(id, "prop:") is not { } wanted || RpDevOnly(wanted) && !IsDev()) return null;
        foreach(var (_, _, icon, props) in RpGroups)
            foreach(var (type, name) in props)
                if(type == wanted) return QuickProp(type, name, icon);
        return null;
    }

    private QuickAction QuickProp(string type, string name, FontAwesomeIcon group) =>
        new("prop:" + type, type == "rp_rocks" ? name + " glass" : name /* (its bottle has the same name) */, QuickPropIcon(type) is { } use ? RpUse(use).Icon : group, Look.Violet, Look.VioletLit, () => QuickPropNow(type), () => QuickPropPress(type)) {
            Letter = name[..1],
            PressName = () => QuickPropPressName(type),
            Stop = () => { if(SelfActor() is { } me && QuickHeld(me.Address, type) is { } item) { QuickLookAgain(); props.LetGo(item.P.Id); } },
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

    private int QuickFreeHand(nint me) => propDoings.FreeHand(me, 1) ? 1 : propDoings.FreeHand(me, 0) ? 0 : -1;

    private QuickNow QuickPropNow(string type) {
        if(!mainConfig.Enabled) return QuickOff;
        // (the first look starts them loading, as opening their window does - and again a while after that failed)
        if(!propPack.Ready()) return new(QuickState.Unavailable, propPack.Problem.Length > 0 ? "The props couldn't be loaded." : "Getting the props ready...");
        if(SelfActor() is not { } me) return new(QuickState.Unavailable);
        if(QuickHeld(me.Address, type) != null) return new(QuickState.On);
        QuickLook();
        return quickHandFree ? default : new(QuickState.Unavailable, "Both hands are full.");
    }

    /// <summary>What a prop's mostly for: what a click on its bubble does. Null: nothing - an empty glass, the camera (only to be held).</summary>
    internal static Use? QuickMainUse(Prop prop) => prop.Rig.Kind == "drink" && prop.Fill <= .001f ? null : PropDoings.BubbleMain(prop) is var use && use is Use.Film or Use.Photo or Use.Interview ? null : use;

    // (those that go on until they're stopped; the rest are soon over by themselves)
    internal static bool QuickGoesOn(Use use) => use is Use.Dribble or Use.Juggle or Use.Read or Use.Blow or Use.Curl or Use.Press or Use.Fan or Use.Film or Use.Talk or Use.Interview or Use.Flick or Use.Play;

    private string QuickPropPressName(string type) {
        if(SelfActor() is not { } me || QuickHeld(me.Address, type) is not { } item) return "Hold";
        if(props.Scene?.Doing(item.P.Id) is { } doing) return QuickGoesOn(doing.Action) ? "Stop" : RpUse(doing.Action).Name;
        return QuickMainUse(item.P) is { } use ? RpUse(use).Name : item.P.Capacity > 0 && !item.P.Busy ? "Refill" : RpName(type);
    }

    private void QuickPropPress(string type) {
        if(!propPack.Ready() || SelfActor() is not { } me) return;
        QuickLookAgain();
        propDoings.Say(string.Empty);
        if(propPack.Rigs?.TryGetValue(type, out var stands) == true && PropScene.Fixture(stands.Kind)) ballGame.RpSetUp(type);
        else if(QuickHeld(me.Address, type) is { } item) QuickPropUse(me.Address, item);
        else if(QuickFreeHand(me.Address) is var hand and >= 0) {
            // (out of a pack, if there's a hand for one - not one that's holding someone)
            if(type != "rp_cigarette" || HandBusy(1 - hand) || !propDoings.RpTakeOne(me.Address, hand)) propDoings.Equip(me.Address, hand, type, 1f);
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
        QuickLookAgain();
        propDoings.Say(string.Empty);
        other.Do();
        if(propDoings.Said.Length > 0) Say("[Slappy & Grabby] " + propDoings.Said);
    }

    // ---------------------------------------------------------------- signs

    private IEnumerable<QuickAction> QuickSigns() {
        for(var i = 1; i < GestureNames.Length; i++) if(QuickSignThere((Gesture)i)) yield return QuickSign((Gesture)i);
    }

    private QuickAction? QuickSignFind(string id) =>
        QuickRest(id, "sign:") is { } name && Enum.TryParse<Gesture>(name, out var kind) && kind.ToString() == name && QuickSignThere(kind) ? QuickSign(kind) : null;

    // (the ones past the names are the hands' own, in between)
    private bool QuickSignThere(Gesture kind) =>
        (int)kind > 0 && (int)kind < GestureNames.Length && GestureNames[(int)kind].Length != 0 && signSelection.SignShown(kind) && SignAllowed(SelfActor()?.Address ?? 0, kind);

    private QuickAction QuickSign(Gesture kind) =>
        new("sign:" + kind, GestureNames[(int)kind], SignIcon(kind), Look.Violet, Look.VioletLit, () => {
            if(!mainConfig.Enabled) return QuickOff;
            if(phoneUp && !PhoneGesture(kind)) return new(QuickState.Unavailable, "It takes both hands - put the phone away first.");
            return new(QuickSignUp == kind ? QuickState.On : QuickState.Idle);
        }, () => QuickSignPress(kind)) { PressName = () => QuickSignUp == kind ? "Lower hands" : "Make the sign" };

    // (the phone out: its free hand's)
    private Gesture QuickSignUp => (phoneUp ? phoneFaces.Sign : signSelection.Mine).Kind;

    private void QuickSignPress(Gesture kind) {
        var next = QuickSignUp == kind ? Gesture.None : kind;
        if(phoneUp) { phoneFaces.Pick(next); return; }
        pairEmotes.Stop();
        if(next != Gesture.Point) signs.CancelPointPick();
        // (moved by hand: kept from one sign to another of its sort, as in their window)
        var was = signSelection.Mine;
        var other = PairedSign(was.Kind) != PairedSign(next) || SuggestiveSign(was.Kind) != SuggestiveSign(next);
        signSelection.Raise(other ? new(next, was.Sides, was.Animate, Face: was.Face, Tongue: was.Tongue)
            : new(next, was.Sides, was.Animate, was.Height, was.Width, was.Reach, was.Tilt, was.Face, was.Tongue));
    }

    // ---------------------------------------------------------------- faces

    private IEnumerable<QuickAction> QuickFaces() {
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
        if(mainConfig.IdleFaceFavorites is { } favorites) foreach(var fav in favorites) if(fav.Name == name) return fav;
        return null;
    }

    // (one of the game's own faces held for the phone: that's what's seen, not yours)
    private bool QuickFaceHidden => phoneUp && heldFaces.Mine != 0;

    private QuickAction QuickFace(int id, IdleLook look) {
        // (a favourite with the same expression in it: that's what's on, not this)
        bool Worn() => !QuickFaceHidden && wornFace.Pick() == new FacePick(id);
        return new QuickAction($"face:{id}", look.Style.Name, look.Icon, Look.Violet, Look.VioletLit,
            () => !mainConfig.Enabled ? QuickOff : new(Worn() ? QuickState.On : QuickState.Idle),
            () => {
                // (combined with another mouth: that goes too, or taking it off would leave half a face)
                if(Worn()) { if(!phoneUp) mainConfig.IdleFaceMouth = 0; QuickWear(new(0)); }
                else QuickWear(new(id));
            }) { PressName = () => Worn() ? "Take off" : "Wear" };
    }

    private QuickAction QuickFavorite(IdleFacePreset fav) {
        // (by its name each time: saved over, it's another one; deleted, none)
        var name = fav.Name;
        bool Worn() => !QuickFaceHidden && QuickFavoriteNamed(name) is { } one && wornFace.Is(one);
        return new QuickAction("facefav:" + name, name, FavoriteIcon(fav), Look.Violet, Look.VioletLit,
            () => !mainConfig.Enabled ? QuickOff : QuickFavoriteNamed(name) == null ? new(QuickState.Unavailable, "That favorite was deleted.") : new(Worn() ? QuickState.On : QuickState.Idle),
            () => {
                if(QuickFavoriteNamed(name) is not { } one) return;
                if(!Worn()) { QuickWear(new(0, one)); return; }
                // (on since before the plugin loaded: nothing kept to go back to, so what came with it goes with it)
                if(!wornFace.GoesBack) { mainConfig.IdleFaceMouth = 0; mainConfig.IdleFaceTongue = mainConfig.IdleFaceDrool = false; }
                QuickWear(new(0));
            }) { PressName = () => Worn() ? "Take off" : "Wear" };
    }

    private void QuickWear(FacePick pick) {
        if(phoneUp) { phoneFaces.Wear(pick); return; }
        wornFace.Wear(pick);
        Save();
    }

    // ---------------------------------------------------------------- DPS

    private IEnumerable<QuickAction> QuickDps() {
        if(!config.DpsOn || SelfLalafell) yield break;
        for(var i = 0; i < quickDpsLit.Length; i++) yield return QuickDpsSpot(i / 2, i % 2 == 1);
    }

    private QuickAction? QuickDpsFind(string id) {
        if(QuickRest(id, "dps:") == null) return null;
        foreach(var action in QuickDps()) if(action.Id == id) return action;
        return null;
    }

    // (the same as /slappy top and bot: who's asked, and what's allowed, is all theirs. A mouth or a hand: in front, as with those)
    private QuickAction QuickDpsSpot(int which, bool bottom) =>
        new($"dps:{(bottom ? "bot" : "top")}:{which}", (bottom ? "Bottom: " : "Top: ") + MainTiles.Spot(which).Name,
            bottom ? FontAwesomeIcon.ArrowDown : FontAwesomeIcon.ArrowUp,
            Look.Amber, bottom ? Look.DpsPinkLit : Look.AmberLit, () => {
                if(!mainConfig.Enabled) return QuickOff;
                if(!config.DpsOn) return new(QuickState.Unavailable, "DPS is switched off.");
                if(NoFollowHere || Client.IsGPosing) return new(QuickState.Unavailable, "Not in a duty, PvP or GPose.");
                if(lineUps.GoingFor(which, bottom)) return new(QuickState.Waiting);
                QuickLook();
                if(quickDpsLit[which * 2 + (bottom ? 1 : 0)]) return new(QuickState.On);
                if(quickDpsAsked[which * 2 + (bottom ? 1 : 0)]) return new(QuickState.Waiting);
                // (a hand: on yourself, with nobody targeted)
                return new(Targets.Target == null && !DpsLink.Hand(which) ? QuickState.NeedsTarget : QuickState.Idle);
            }, () => { QuickLookAgain(); dpsCommands.DpsCommand(which, bottom); }) { Letter = MainTiles.Spot(which).Letter, PressName = () => bottom ? "Receive" : "Give", OnTarget = true };
}
