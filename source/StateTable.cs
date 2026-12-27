using System;
using System.Text;

namespace GrabbySlappy;

// What pairs are told about you, and what's read of theirs: which class writes and reads each word of a state.
public sealed partial class Plugin {
    /// <summary>Who writes your state, in the order the words have (StateOut.cs): a new one last. What a word that isn't there means to a pair, and
    /// whether it may be left out: StateTrim.cs.</summary>
    private StateOut MakeStateOut() => new([
        new("hands", handsSync.State),
        new("leashes", leashSync.State),
        new("carrying", carrying.CarryState),
        new("kiss", kissControls.KissState),
        new("touch", consents.Touch.TouchState),
        new("hair", text => { if(config.HairOff) text.Append(",\"nh\":1"); }),   // (your hair: not to be grabbed)
        new("grabs turn you", text => { if(!config.GrabTwist) text.Append(",\"gtw\":0"); }),   // ("gtw": "gt" is Grab Tits' too - sent after this, it was the one read)
        new("lean", () => arms.ArmLeanState(hands)),
        new("held hands' place", leading.HoldNudgeState),
        new("chain swap", handInHand.HoldChainState),
        new("pair emote", pairEmotes.DuoPacket),
        new("status", characterStatus.State),
        new("animation", animationSync.AnimState),
        new("session", text => text.Append(",\"ses\":").Append(serverLink.Session)),
        new("reach", text => {
            if(!config.KissCrouch) text.Append(",\"kc\":0");   // (your legs take no part in a kiss on your lips)
            if(config.GrabCrouchOn) text.Append(",\"gc\":1");   // (you crouch and kneel to reach a grab: pairs see you do it)
        }),
        new("ways of holding hands", holdPoses.State),
        new("lead", walkSync.LeadState),
        new("claims", walkSync.Claims),
        new("hands' consent", handAsking.State),
        new("leashes' consent", consents.LeashConsentState),
        new("letting go", text => text.Append(",\"lg\":").Append(letGo.Count)),
        new("leash carried", leashSync.CarriedState),
        new("own spot", walkSync.SelfSpotState),
        new("phone", phone.State),
        new("sign", signs.SignState),
        new("elbows", () => grabbing.FreeElbowState(gposeSession.WasGposing)),
        new("face", () => heldFaces.State(phone.IsOut)),
        new("crouch", crouching.State),
        new("dangle", () => DangleState(config)),
        new("follow", walkSync.FollowState),
        new("undressing", undressControls.UndressState),
        new("hug", hugging.State),
        new("fight", fight.FightState),
        new("DPS", text => dpsSync.State(text, config)),
        new("remote toy", text => ToyRemoteSync.Write(text, toyRemote, config, consents)),
        new("toybox", toybox.State),
        new("props", (text, without) => text.Append(propWords.RpState(without))),
        new("tipsiness", () => tipsiness.State()),
        new("passing out", passedOut.State),
        new("leans", () => leans.LeanState(standing.Level)),
        new("stance", () => standing.State()),
        new("legs", legHandles.LegsState),
        new("jiggle", text => jiggleSync.JiggleState(text, config), StateOut.Moves),
        new("react", text => JiggleSync.ReactState(text, config), StateOut.Looks),
        new("plaps", text => Plaps.State(text, config), StateOut.Looks),
        new("knot", () => Knots.KnotState(config)),
        new("tip", text => ShaftTips.TipState(text, config), StateOut.Looks),
        new("cage", cages.CageState),
        new("moans", () => Voices.State(config)),
        new("faces", () => FaceMoodState(config)),
        new("idle face", () => IdleFaceState(mainConfig, phone.IsOut, heldFaces.Mine != 0)),
        new("DPS speed", () => dpsSpeeds.State(config)),
        new("rates", dpsRates.RateState),
        new("climax", climaxes.ClimaxSyncState),
        new("cum style", text => FluidLooks.State(text, config), StateOut.Looks),
        new("penis mode", penisModes.PenisModeState),
        new("soft", text => shafts.PenisSoftState(text, config)),
        new("soft spacing", shafts.SoftSpacingState),
        new("lips", () => KissControls.LipsState(config), StateOut.Looks),
        new("cleaning", hearts.CleanSyncState),
        new("cum kept", keptFluidSync.KeptSyncSaysState),
        new("games", () => games.Say()),
    ], json => serverLink.Send(json), () => pairEmotes.DuoStamp() + animationSync.AnimStamp(), keptFluidSync.KeptSyncState, propWords.RpTellSome);

    private StateIn MakeStateIn() => new([
        // (what they agree to, what they refuse and their letting go: before anything else)
        new("hands' consent", handAsking.Receive),
        new("leashes' consent", consents.ReceiveLeashConsent),
        new("touch", consents.Touch.ReceiveTouch),
        new("hair", static (r, d) => r.Grabs.HairOff = Int(d, "nh", 0) == 1),
        new("letting go", handAsking.ReceiveLetGo),
        new("animation", (r, d) => animationSync.ReceiveAnim(r, d, serverLink.Replaying)),   // (their no to yours is in it)
        new("pair emote", (r, d) => {
            r.Emote.Duo = ReceiveDuo(d, r.Emote.Duo, serverLink.Replaying);
            if(LoggingOn) pairEmotes.TraceDuoReceived(r, d);
        }),
        new("hands", handsSync.Receive),
        new("leashes", LeashSync.Receive),
        new("ways of holding hands", HoldPoses.Receive),
        new("phone", phone.Receive),
        new("sign", Signs.ReceiveSign),
        new("elbows", Grabbing.ReceiveFreeElbow),
        new("face", heldFaces.Receive),
        new("crouch", static (r, d) => r.Crouching.Crouch = Crouching.Read(d)),
        new("dangle", ReceiveDangle),
        new("jiggle", JiggleSync.ReceiveJiggle),
        new("react", JiggleSync.ReceiveReact),
        new("plaps", Plaps.Receive),
        new("knot", Knots.ReceiveKnot),
        new("tip", ShaftTips.ReceiveTip),
        new("cage", Cages.ReceiveCage),
        new("moans", Voices.Receive),
        new("faces", ReceiveFaceMood),
        new("idle face", ReceiveIdleFace),
        new("status", static (r, d) => r.Status = StatusLine.Known(Int(d, "stl", 0))),
        new("DPS speed", DpsSpeeds.Receive),
        new("rates", DpsRates.ReceiveRates),
        new("climax", climaxes.ReceiveClimaxSync),
        new("grab tits", GrabTits.ReceiveGrabTits),
        new("cum style", FluidLooks.Receive),
        new("penis mode", PenisModes.ReceivePenisMode),
        new("soft", Shafts.ReceivePenisSoft),
        new("lips", KissControls.ReceiveLips),
        new("cleaning", hearts.ReceiveCleanSync),
        new("cum kept", keptFluidSync.ReceiveKeptSync),
        new("undressing", undressControls.ReceiveUndress),
        new("hug", hugging.ReceiveHug),
        new("DPS", DpsSync.Receive),
        new("remote toy", toyRemote.ReceiveRemoteToy),
        new("toybox", Toybox.ReceiveToybox),
        new("props", PropWords.ReceiveRpProps),
        new("tipsiness", Tipsiness.Receive),
        new("passing out", passedOut.Receive),
        new("standing", static (r, d) => r.Standing.Stood = ReadStood(d)),
        new("leans", Leans.ReceiveLeans),
        new("stance", static (r, d) => { if(ReadStance(d) is var stood && stood != r.Standing.Stance) r.Standing.Stance = stood; }),
        new("legs", static (r, d) => { if(LegHandles.ReadLegs(d) is var legs && !(legs != null && r.Standing.Legs != null && legs[0] == r.Standing.Legs[0] && legs[1] == r.Standing.Legs[1])) r.Standing.Legs = legs; }),
        new("carrying", carrying.ReceiveCarry),
        new("kiss", KissControls.ReceiveKiss),
        new("reach", static (r, d) => {
            r.Crouching.GrabCrouch = Int(d, "gc", 0) == 1;
            r.Grabs.Lean = ReadLean(d);
            r.Grabs.GrabTwist = Int(d, "gtw", Int(d, "gt", 1)) != 0;   // (an older version's "gt": a number - Grab Tits' is an array)
            r.Kiss.KissCrouch = Int(d, "kc", 1) != 0;
        }),
        new("held hands' place", ReceiveHoldNudge),
        new("chain swap", handInHand.ReceiveHoldChain),
        new("fight", fight.ReceiveFight),
        new("yank", leashSync.ReceiveYank),
        new("leash on you", (r, _) => leashSync.LetsGo(r)),
        new("lead", walkSync.ReceiveLead),
        new("walk", WalkSync.ReceiveWalk),
        new("games", GameHub.Hear),
    ]);
}
