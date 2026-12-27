using System;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// The props put together: what they and what goes on with them ask of the rest of Plugin, and who hears what becomes of them.
public sealed partial class Plugin {
    private Props MakeProps(int host) => new(propPack, mainConfig, new(() => SelfActor()?.Address ?? 0, () => propHands, RpSceneMade, host, said => propDoings.Say(said)));

    /// <summary>What the scene asks, and who hears of what happens in it.</summary>
    private void RpSceneMade(PropScene scene) {
        PropScene.Throwable = p => tumbling.RpTumbles(p) && !PropScene.BurnsDown(p);
        (scene.HandTaken, scene.Easiest) = ((who, hand) => SelfActor()?.Address == (nint)who ? !propDoings.FreeHand((nint)who, RpSide(hand)) : RpStowed((nint)who, RpSide(hand)), propHands.RpEasiest);
        scene.FeedReady = propHands.RpFeedReady;
        scene.Permission = propSharing.RpAllows;
        scene.Caught += propSharing.RpCaught;
        scene.Ended += (r, why) => { if(why == PropScene.OutOfReach && SelfActor()?.Address == (nint)r.Actor) propDoings.Say("Too far away. Step closer."); else if(why == PropScene.NoAnswer && SelfActor()?.Address == (nint)r.Actor) propDoings.Say($"{propSharing.RpFirstName((nint)r.Interviewee)} didn't say yes."); };
        scene.Strain = propHands.RpStrain;
        throwing.RpTossReady(scene);
        scene.Drank += (p, ml) => { if(SelfActor()?.Address == props.Holder(p)) tipsiness.Drank(p, ml); };
        scene.Dragged += p => { if(SelfActor()?.Address == props.Holder(p) && p.Like == "rp_joint") tipsiness.Dragged(p.Took, props.Find(p.Id, out var item) && propDoings.Auto(item)); };
    }

    /// <summary>Who keeps something by the prop, or by who has it.</summary>
    private void HearProps() {
        propDoings.Begun += propMessages.Began;
        propOwners.Passed += propMessages.Passed;
        propOwners.TakenElsewhere += propSharing.TakenElsewhere;
        props.Taken += item => drinkColour.Look(item);
        props.Leaves += item => placedProps.StopPlacing(item.P.Id);
        props.Gone += item => {
            looseModels.LooseDrop((nint)item.P.Owner, item.Slot);
            drinkColour.Forget(item.P.Id);
            propMessages.Forget(item.P.Id);
            props.Exchanges.Forget(item.P.Id);
            props.Flights.Forget(item.P.Id);
            tumbling.RpTumbleGone(item.P.Id);
            throwing.RpTossGone(item.P.Id);
            heldThings.Forget(item.P.Id);
            plainModels.Forget(item.P.Id);
            propHands.RpForgetEdit(item.P.Id);
            placedProps.Forget(item.P.Id);
        };
        props.Clearing += () => { throwing.RpTumbleStops(); wrecks.RpWrecksClear(); };
        props.Cleared += () => { plainModels.RpBakeClear(); propHands.RpArmsClear(); leans.Clear(); placedProps.StopPlacing(); propFaces.Clear(); propEffects.Clear(); };
        props.Failed += propHands.RpArmsBack;
        props.Forgot += who => { propEffects.Forget(who); propFaces.Forget(who); propHands.RpForgetArms(who); };
    }

    private PropHands MakePropHands() => new(props, propFaces, propEffects, faces, leaning, tipsiness, grips, handPoser, placedHands, toyPosing, () => standing, () => config,
        new(() => LeanAny, LeanOf, LeanOwners, LeanForget, LeanReached, LeanArm, LeanRoundReady, LeanAim, LeanElbow),
        (who, side) => throwing.RpFollows(who, side),
        new(RpStowed, flameDrag.RpDraggedBy, PhoneIn, RpCarryPhone, StartAfterPhone, RememberAfterPhone, HandsPosed, handPoser.PoseSignFingers, CurrentTransform,
            (who, cloud, points, keep, which) => SkinPointsNow(who, cloud, points, which: which, keep: keep)));

    private PropDoings MakePropDoings() => new(props, toybox, propWaits, propModels, propHands, drinkColour, grips, () => config, Save,
        new(item => propOwners.RpAdopt(item), placedProps),
        new(() => standing, RpHandsBy, LeanArm, () => leanLooks = Environment.TickCount64,
            (me, at, on) => { overlay.Show(OverlayLayer.Surface, new SurfaceWish(SurfaceUv(on), .05f, at, leanLooks, OverlayView())); LeanLookWide(me, at); },
            at => leanLooks = Math.Max(leanLooks, at), LeanOf, (me, side, lean) => leans[(me, side)] = lean, LeanRemember, LeanCan,
            (me, side, arm, lean, spot) => LeanPut(me, side, arm, lean, spot)),
        new(() => phoneUp, () => PhoneHandSide, HandBusy, () => propsFrame.KeepNone(), type => throwing.RpSmokeOf(type), item => throwing.RpTossIt(item),
            item => throwing.RpAimThrow(item), scene => throwing.RpTossStep(scene), id => throwing.FromSix(id),
            (item, use, target, does) => propSharing.RpUpToThem(item, use, target, does), dt => propSharing.RpSharingStep(dt)));

    private PropsFrame MakePropsFrame() => new(props, mainConfig, propModels, looseModels, propFaces, propEffects, drinkColour,
        propHands, propDoings, RpStowed, placedProps, plainModels, wrecks, new(RpHeadTaken, RpOnLens),
        new(RpManyParts, heldThings, RpBallDrawn), new(props, propPack, drinkColour, who => propHands.RpTrack(who), side => toybox.HeldIn(side) >= 0, propDoings));

    /// <summary>A ball where it's drawn: off its hand, down to the floor there.</summary>
    private void RpBallDrawn(RpItem item, ref Vector3 at, ref Quaternion turn) =>
        ballGame.RpBallOff(item, ref at, ref turn, lastDtRp, item.P.AirAt > 0 ? RpUnder(item, at with { Y = at.Y - .1f }) is > -1e5f and var ground ? ground : null : null);

    /// <summary>What's told of the props to what they do beside being there.</summary>
    private PropEffects MakePropEffects() {
        var seen = new PropsSeen(props, () => propFaces.Mouths.Known, propFaces.Mouths.LipsOf, who => propsFrame!.Sight.Unseen(who), props.Holder,
            (who, side) => propHands.RpArmOf(who, side) is { } arm && arm.Weight > .3f ? (arm.WristWorld, arm.FingersWorld) : null, RpUnder, RagAround.RpHits);
        var shown = new PropPicture(overlay, Ghosts.GhostHostReady, () => Ghosts.PictureOn, () => picture.Smoke.On(Environment.TickCount64), () => picture.Screen.On(Environment.TickCount64), () => viewSize);
        var air = new SmokeAir(new Random());
        var flash = new PropFlash(props, () => propPack.Rigs, new(who => propModels.By(who, RpFlashSlot), PropBones.Put, ObjectAlive));
        var heard = new PropSounds(seen, sounds, new((name, at, volume, far, source) => soundPlayer.Play(name, at, volume, far: far, source: source), pairSounds.Allow, () => config.SoundVolume * soundPlayer.GameVolume(), soundPlayer.From, soundPlayer.Clip),
            () => config.RpSounds, air.Chance);
        return new PropEffects(seen, shown, air, flash, heard, () => config.RpSmoke);
    }

    /// <summary>A kiss, a mouth that's busy, someone being carried: the head's theirs.</summary>
    private bool RpHeadTaken(nint who) => faces.Busy(who) || scene.CarryMoved(who);

    /// <summary>A phone has turned them to its lens this frame.</summary>
    private bool RpOnLens(nint who) => phoneTurnedAt.TryGetValue(who, out var turned) && turned == renderFrame;

    /// <summary>Their face is somebody else's to say: a face picked for a phone, one that's captured or shown as an example.</summary>
    private bool RpFaceElsewhere(nint who) => !config.Enabled || who == faces.Demo.Actor ||
        (SelfActor()?.Address == who ? phoneUp && heldFaces.Mine != 0 || capturedFaces.Running : RemoteFor(who) is { Phone.PhoneUp: true } remote && remote.Expression.Face != 0);

    /// <summary>What a swallow asks, and how the neck is written: as the mouth is.</summary>
    private unsafe PropThroats.Others RpThroatOthers => new(openMouths.ThroatBusy, FarFromCamera, PosedBones.PutBack, PosedBones.Write);
}
