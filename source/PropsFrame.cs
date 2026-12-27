using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>What goes on with the props in a frame, and in what order: in the UI's step who's gone, what's put away, whose have a model; in the
/// bone update the heads, the arms, each prop in its hand, what they do beside being there. It decides nothing itself: each line is a call to whoever does.</summary>
internal sealed class PropsFrame {
    /// <param name="Taken">A kiss, a mouth that's busy, someone being carried: the head's theirs.</param>
    /// <param name="OnLens">A phone has turned them to its lens this frame.</param>
    internal sealed record HeadsOf(Func<nint, bool> Taken, Func<nint, bool> OnLens);

    /// <summary>How long the bone update's last frame of these was.</summary>
    internal static float lastDtRp { get; private set; }

    private readonly Props props;
    private readonly Settings config;
    private readonly PropModels models;
    private readonly PropFaces faces;
    private readonly PropEffects effects;
    private readonly DrinkColour colour;
    private readonly PropHands hands;
    private readonly PropDoings doings;
    private readonly Func<nint, int, bool> stowed;      // (that hand is on someone)
    private readonly PlacedProps placed;
    private readonly PlainModels plain;
    private readonly Wrecks wrecks;
    private readonly HeadsOf heads;
    private readonly PropCalm calm;
    private readonly PropsDrawn drawn;
    private readonly PropsKept kept;
    internal readonly PropRoom Room;
    internal readonly PropSight Sight = new();

    internal PropsFrame(Props props, Settings config, PropModels models, LooseModels loose, PropFaces faces, PropEffects effects, DrinkColour colour,
        PropHands hands, PropDoings doings, Func<nint, int, bool> stowed, PlacedProps placed,
        PlainModels plain, Wrecks wrecks, HeadsOf heads, PropsDrawn.Others own, PropsKept kept) {
        (this.props, this.config, this.models, this.faces, this.effects, this.colour) = (props, config, models, faces, effects, colour);
        (this.hands, this.doings, this.plain, this.wrecks, this.heads) = (hands, doings, plain, wrecks, heads);
        (this.stowed, this.placed) = (stowed, placed);
        this.kept = kept;
        calm = new(props, models, loose);
        drawn = new(props, models, faces, calm, hands, own);
        Room = new(props, models);
    }

    /// <summary>How many were left alone, the last frame.</summary>
    internal int LeftAlone => calm.LeftAlone;
    /// <summary>What you had isn't there again in the next place.</summary>
    internal void KeepNone() => kept.Drop();

    // ---------------------------------------------------------------- the UI side, every frame

    internal void Update() {
        var between = Conditions[ConditionFlag.BetweenAreas] || Conditions[ConditionFlag.BetweenAreas51];
        if(!config.Enabled) kept.Drop(); else if(!between) kept.Take();
        if(props.Count == 0) { plain.Step(); if(props.Games.Any()) props.Games.Step(Math.Clamp(lastDt, 0, .1f)); return; }   // (the last one put away: whoever was at a game on it is let go of all the same)
            // (the plain models nobody needs any more: their files away all the same)
        if(config.Enabled && between) kept.Keep();
        if(!config.Enabled || between) { props.Clear(); return; }
        using var lentEnds = Spare.List(out List<long> ends);
        var mineGone = false;
        foreach(var i in props.All) if(!Presence.Has((nint)i.P.Owner)) { ends.Add(i.P.Id); mineGone |= i.From.Length == 0; }
        if(mineGone) kept.Keep();
        if(ends.Count > 0) { props.Games.KeepTheirs(); ends.RemoveAll(id => props.Find(id, out var item) && Presence.Has((nint)item.P.Owner)); }
        foreach(var id in ends) props.Remove(id);
        doings.RpDoingsStep();
        props.Games.Step(Math.Clamp(lastDt, 0, .1f));
        // (never taken out: gone with its pack)
        ends.Clear();
        foreach(var i in props.All) if(i.From.Length == 0 && i.P is { Pack: not null, Busy: false } && !doings.RpComesOut(i.P.Id)) ends.Add(i.P.Id);
        foreach(var id in ends) props.Remove(id);
        ends.Clear();
        foreach(var i in props.All) if(i.Lent && !i.P.Busy && !doings.RpWaitedFor(i)) ends.Add(i.P.Id);
        foreach(var id in ends) props.LetGo(id);
        ends.Clear();
        foreach(var by in props.All) if(by.PutBy >= 0 && (by.PutBy += Math.Clamp(lastDt, 0, .1f)) > .15f) ends.Add(by.P.Id);
        foreach(var id in ends) props.Remove(id);
        placed.RpPlacedLeft(Math.Clamp(lastDt, 0, .1f));
        Room.Step();
        plain.Step();
        foreach(var item in props.All) {
            if(!item.P.Still && (item.Calm <= PropCalm.After || (renderFrame + item.P.Id) % 16 == 0)) {
                colour.Step(item);
                colour.Look(item, clock.Elapsed.TotalSeconds);
            }
            if(!item.Near) continue;
            models.Want((nint)item.P.Owner, item.Slot, plain.Look(item));
            if(item.P.Rig.Kind is "smoke" or "vape" or "sweet" or "hose" or "bong" or "food") faces.Mouths.Wanted((nint)item.P.Owner);
            // (the flash's own stand-in: ready before it's needed)
            var owner = (nint)item.P.Owner;
            if(item.P.Placed) continue;
            if(item.P.Rig.Kind == "camera") models.Want(owner, RpFlashSlot, LookKey("rp_flash", LeashSkinClassic, null));
        }
    }

    // ---------------------------------------------------------------- the bone update

    internal void Pose() {
        if(props.Scene is not { } scene) return;
        try {
            hands.RpArmsIdle();
            if(props.Count == 0 && !hands.RpArmsAny && !props.Games.Any() && faces.Heads.Off.Count == 0 && !effects.Any && !wrecks.Any) return;
            Step(scene);
        } catch(Exception ex) { props.PutOff(ex); }
    }

    private unsafe void Step(PropScene scene) {
        plain.Begin();
        calm.Step();
        using var lent1 = Spare.Set(out HashSet<nint> owners);
        foreach(var item in props.All) owners.Add((nint)item.P.Owner);
        hands.RpArmOwners(owners);
        foreach(var who in faces.Heads.Off) owners.Add(who);
        props.Games.Before();                                    // (each cue where it's to be, before the arms go to it)
        foreach(var who in scene.Others()) if(Presence.Has((nint)who)) owners.Add((nint)who);   // (with nothing of their own: held out to them)
        Sight.Look(owners);
        foreach(var who in owners) {
            if(!Presence.Has(who)) { props.Forget(who); continue; }
            if(!Sight.Unseen(who)) try { faces.Heads.Tilt(who, faces.FaceOf(who), heads.Taken(who), heads.OnLens(who), lastDt); hands.RpTrack(who, true); } catch(Exception ex) { props.PutOff(who, ex); }
        }
        hands.RpEditsStep();
        scene.Tick(clock.Elapsed.TotalSeconds);
        using var lent2 = Spare.List(out List<nint> posed);
        hands.RpPoseArms(scene, Sight, posed);
        lastDtRp = Math.Clamp(lastDt, 0, .1f);
        // (a hand that's down again: what it had's put away)
        using var lentGone = Spare.List(out List<long> gone);
        foreach(var i in props.All) if(i.Going && (i.P.Side is not { } was || hands.RpArmWeight((nint)i.P.Owner, RpSide(was)) is not > 0)) gone.Add(i.P.Id);
        foreach(var id in gone) props.Remove(id);
        foreach(var item in props.All) {
            var most = (item.Going || item.P.Side is { } on && !item.P.Mouth && stowed((nint)item.P.Owner, RpSide(on))) && item.P.Side is { } side && hands.RpArmWeight((nint)item.P.Owner, RpSide(side)) is { } held ? Math.Clamp((held - .04f) / .30f, 0, 1) : 1;
            if(item.PutBy >= 0) most = MathF.Min(most, 1 - Math.Clamp(item.PutBy / .14f, 0, 1));
            item.There = item.Hidden ? most : item.Shown ? MathF.Min(most, item.There + lastDtRp / .22f) : item.There;
        }
        using var lent4 = Spare.List(props.All, out var now4);
        foreach(var item in now4) try {
            if(!props.Has(item.P.Id)) continue;
            if(!item.P.Placed && Sight.Unseen((nint)item.P.Owner)) drawn.Hide(item);
            else { item.Hidden = false; if(item.P.Pack == null && !PropsDrawn.Rests(item) && !plain.Stands(item)) drawn.Place(item, lastDtRp); }
        } catch(Exception ex) { props.PutOff((nint)item.P.Owner, ex); }
        using var lent5 = Spare.List(props.All, out var now5);
        foreach(var item in now5) try {
            if(item.P.Pack != null && !item.Hidden && props.Has(item.P.Id)) drawn.Place(item, lastDtRp);   // (as its pack's drawn)
        } catch(Exception ex) { props.PutOff((nint)item.P.Owner, ex); }
        effects.Flash(scene);
        wrecks.RpPoseWrecks();
        effects.Hear(scene);
        props.Games.After(scene);                                // (what goes off, what sparkles)
        effects.Step(scene, Math.Clamp(lastDt, 0, .1f));
        props.Games.Posed(posed);                                // (whoever's sat at a table: how they're drawn is what their seat goes by)
        RpArmsPosed(posed);
    }
}
