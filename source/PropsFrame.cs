using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>What goes on with the props in a frame, and in what order: in the UI's step who's gone, what's put away, whose have a model; in the
/// bone update the heads, the arms, each prop in its hand, what they do beside being there. It decides nothing itself: each line is a call to whoever does.</summary>
internal sealed class PropsFrame {
    /// <summary>The arms that have them. (6.4i)</summary>
    /// <param name="Idle">Those that are down with nothing to do, let go of.</param>
    /// <param name="Any">There's one, or a hand that leans.</param>
    /// <param name="Track">Where someone is, for the scene; their arms made ready to be posed.</param>
    /// <param name="Edits">How pairs have moved and turned what they hold, a moment on.</param>
    /// <param name="Pose">All of them. The list: who's had one posed.</param>
    /// <param name="Posed">...and what's in the hands too, now.</param>
    /// <param name="Up">How far up that hand is with what it has. Null: it isn't.</param>
    /// <param name="Stowed">That hand's on someone, what it had is out of the way.</param>
    internal sealed record Hands(Action Idle, Func<bool> Any, Action<HashSet<nint>> Owners, Func<nint, bool> Track, Action Edits, Action<PropScene, PropSight, List<nint>> Pose, Action<List<nint>> Posed, Func<nint, int, float?> Up, Func<nint, int, bool> Stowed);
    /// <summary>What you've asked of them. (6.4j; what was put down and walked away from 6.4o)</summary>
    /// <param name="Step">What waits its turn, a moment on.</param>
    /// <param name="ComesOut">One in a pack that's to be taken out of it yet.</param>
    /// <param name="WaitedFor">A lent one something still waits for.</param>
    /// <param name="WalkedFrom">Yours that you've walked away from.</param>
    internal sealed record Doings(Action Step, Func<long, bool> ComesOut, Func<RpItem, bool> WaitedFor, Action<float> WalkedFrom);
    /// <summary>One that only stands there, drawn with a plain model of itself. (6.4v)</summary>
    internal sealed record Plain(Action Begin, Action Step, Func<RpItem, string> Look, Func<RpItem, bool> Stands);
    /// <summary>What's left of one that broke. (6.4r)</summary>
    internal sealed record Wrecks(Func<bool> Any, Action Pose);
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
    private readonly Hands hands;
    private readonly Doings doings;
    private readonly Plain plain;
    private readonly Wrecks wrecks;
    private readonly HeadsOf heads;
    private readonly PropCalm calm;
    private readonly PropsDrawn drawn;
    private readonly PropsKept kept;
    internal readonly PropRoom Room;
    internal readonly PropSight Sight = new();

    internal PropsFrame(Props props, Settings config, PropModels models, LooseModels loose, PropFaces faces, PropEffects effects, DrinkColour colour,
        Hands hands, Doings doings, Plain plain, Wrecks wrecks, HeadsOf heads, PropsDrawn.Others own, PropsKept kept) {
        (this.props, this.config, this.models, this.faces, this.effects, this.colour) = (props, config, models, faces, effects, colour);
        (this.hands, this.doings, this.plain, this.wrecks, this.heads) = (hands, doings, plain, wrecks, heads);
        this.kept = kept;
        calm = new(props, models, loose);
        drawn = new(props, models, faces, calm, own);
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
        if(props.Count == 0) { plain.Step(); return; }     // (the plain models nobody needs any more: their files away all the same)
        if(config.Enabled && between) kept.Keep();
        if(!config.Enabled || between) { props.Clear(); return; }
        using var lentEnds = Spare.List(out List<long> ends);
        var mineGone = false;
        foreach(var i in props.All) if(!Presence.Has((nint)i.P.Owner)) { ends.Add(i.P.Id); mineGone |= i.From.Length == 0; }
        if(mineGone) kept.Keep();
        foreach(var id in ends) props.Remove(id);
        doings.Step();
        // (never taken out: gone with its pack)
        ends.Clear();
        foreach(var i in props.All) if(i.From.Length == 0 && i.P is { Pack: not null, Busy: false } && !doings.ComesOut(i.P.Id)) ends.Add(i.P.Id);
        foreach(var id in ends) props.Remove(id);
        ends.Clear();
        foreach(var i in props.All) if(i.Lent && !i.P.Busy && !doings.WaitedFor(i)) ends.Add(i.P.Id);
        foreach(var id in ends) props.LetGo(id);
        ends.Clear();
        foreach(var by in props.All) if(by.PutBy >= 0 && (by.PutBy += Math.Clamp(lastDt, 0, .1f)) > .15f) ends.Add(by.P.Id);
        foreach(var id in ends) props.Remove(id);
        doings.WalkedFrom(Math.Clamp(lastDt, 0, .1f));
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
            hands.Idle();
            if(props.Count == 0 && !hands.Any() && faces.Heads.Off.Count == 0 && !effects.Any && !wrecks.Any()) return;
            Step(scene);
        } catch(Exception ex) { props.PutOff(ex); }
    }

    private unsafe void Step(PropScene scene) {
        plain.Begin();
        calm.Step();
        using var lent1 = Spare.Set(out HashSet<nint> owners);
        foreach(var item in props.All) owners.Add((nint)item.P.Owner);
        hands.Owners(owners);
        foreach(var who in faces.Heads.Off) owners.Add(who);
        foreach(var who in scene.Others()) if(Presence.Has((nint)who)) owners.Add((nint)who);   // (with nothing of their own: held out to them)
        Sight.Look(owners);
        foreach(var who in owners) {
            if(!Presence.Has(who)) { props.Forget(who); continue; }
            if(!Sight.Unseen(who)) try { faces.Heads.Tilt(who, faces.FaceOf(who), heads.Taken(who), heads.OnLens(who), lastDt); hands.Track(who); } catch(Exception ex) { props.PutOff(who, ex); }
        }
        hands.Edits();
        scene.Tick(clock.Elapsed.TotalSeconds);
        using var lent2 = Spare.List(out List<nint> posed);
        hands.Pose(scene, Sight, posed);
        lastDtRp = Math.Clamp(lastDt, 0, .1f);
        // (a hand that's down again: what it had's put away)
        using var lentGone = Spare.List(out List<long> gone);
        foreach(var i in props.All) if(i.Going && (i.P.Side is not { } was || hands.Up((nint)i.P.Owner, RpSide(was)) is not > 0)) gone.Add(i.P.Id);
        foreach(var id in gone) props.Remove(id);
        foreach(var item in props.All) {
            var most = (item.Going || item.P.Side is { } on && !item.P.Mouth && hands.Stowed((nint)item.P.Owner, RpSide(on))) && item.P.Side is { } side && hands.Up((nint)item.P.Owner, RpSide(side)) is { } held ? Math.Clamp((held - .04f) / .30f, 0, 1) : 1;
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
        wrecks.Pose();
        effects.Hear(scene);
        effects.Step(scene, Math.Clamp(lastDt, 0, .1f));
        hands.Posed(posed);
    }
}
