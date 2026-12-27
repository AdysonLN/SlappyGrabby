using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace GrabbySlappy;

/// <summary>A DPS's own face as somebody has it set.</summary>
/// <param name="TongueSet">Tipped up (+) or down (-), swung left (-) or right (+), degrees.</param>
internal readonly record struct FaceChoice(bool On, float Strength, int Style, bool Tongue, int GiverStyle, bool GiverTongue, bool Drool, Vector2 TongueSet);

/// <summary>The idle face somebody wears now: an expression picked, or only a sign's, a prop's or a drink's.</summary>
/// <param name="MouthStyle">-1 not combined, 0 combined with no mouth, else the mouth's expression.</param>
/// <param name="Chosen">An expression that was picked - not a sign's, a prop's, a drink's or a pair emote's.</param>
internal readonly record struct WornIdle(int Style, float Strength, bool Tongue, bool Drool, float Mouth, float Cheeks, int MouthStyle, SignExpression Sign, Vector2 TongueSet = default, bool Chosen = false);

/// <summary>All that's so of one person this frame that their face goes by. The faces know nothing else of what goes on.</summary>
internal record struct FaceFacts {
    /// <summary>In the game's list, a skeleton that can be read.</summary>
    public bool There { get; set; }
    public bool Lalafell { get; set; }
    /// <summary>A female Au Ra: the lips are spread for her tongue.</summary>
    public bool NarrowMouth { get; set; }
    /// <summary>The dev's demo of the styles may be on them: it's you.</summary>
    public bool MayDemo { get; set; }

    // ---- in a DPS, or something like one
    public bool Giving { get; set; }
    public bool Taking { get; set; }
    /// <summary>It's in their mouth.</summary>
    public bool Mouth { get; set; }
    /// <summary>Only their toys, buzzing on a remote: none of a DPS's sounds are theirs.</summary>
    public bool Buzzed { get; set; }
    /// <summary>Coming, as the receiver and as the giver: since when. Null: not.</summary>
    public double? ReceiverAt { get; set; }
    public double? GiverAt { get; set; }
    /// <summary>What their voice goes by.</summary>
    public float StrokeRate { get; set; }
    public float VoiceEnergy { get; set; }
    public FaceChoice Dps { get; set; }
    /// <summary>What a prop has their face do over a DPS's.</summary>
    public SignExpression Over { get; set; }
    public bool Kissing { get; set; }

    // ---- the one they have out of one
    /// <summary>The idle face they wear, in a DPS too if it's that one there. Null: none, or a DPS's is on.</summary>
    public WornIdle? Idle { get; set; }
    /// <summary>...which lets an animation's own expression show, and one may be playing.</summary>
    public bool GivesWay { get; set; }

    // ---- the eyes
    /// <summary>On a camera, 0 to 1: a selfie's, or yours as you told them.</summary>
    public float Lens { get; set; }
    public bool Targets { get; set; }
    /// <summary>You, in a selfie.</summary>
    public bool Selfie { get; set; }

    public readonly bool InDps => Giving || Taking;
}

// What everybody's face goes by, found out in one place, once a frame.
public sealed partial class Plugin {
    /// <summary>(The bone update, before the mouth's) the faces: what's so of everybody, and worn.</summary>
    private void ApplyFaceMoods() {
        var picking = drool.BeginDroolPickFrame();
        using var lent = Spare.Map(out Dictionary<nint, FaceFacts> facts);
        if(config.Enabled) {
            FaceRoles(facts);
            // (their toys buzzing on a remote: the taking face - RemoteToy.cs)
            using(var read = toyRemote.ReadRuns()) foreach(var run in read.Runs) if(run.Active && run.Receiver != 0) {
                ref var f = ref FactsOf(facts, run.Receiver);
                f.Buzzed |= !f.InDps;
                f.Taking = true;
            }
            MayWearIdle(facts);
        }
        foreach(var (who, _) in faces) FactsOf(facts, who);
        if(picking is { } pick) FactsOf(facts, pick.Actor);
        foreach(var who in facts.Keys) FillFacts(who, ref CollectionsMarshal.GetValueRefOrNullRef(facts, who));
        faces.Step(facts, picking);
    }

    /// <summary>(Render, after the game's own - every plugin done with the bones) the bones as they're drawn.</summary>
    private void RecordFacesDrawn() { faces.Record(); PosedBones.Drawn(); }
    private void ForgetFacesDrawn() { faces.ForgetDrawn(); PosedBones.ForgetDrawn(); }

    private static ref FaceFacts FactsOf(Dictionary<nint, FaceFacts> facts, nint who) => ref CollectionsMarshal.GetValueRefOrAddDefault(facts, who, out _);

    /// <summary>Who gives and who takes, whatever it is.</summary>
    private void FaceRoles(Dictionary<nint, FaceFacts> facts) {
        foreach(var (from, on, which, _) in scene.Dps) {
            if(!DpsLink.Hand(which)) Role(on, false, which == 2);   // (a hand's owner: no face for it)
            // (a hand on a pussy: she's the one taking it - whether or not the fingers are in her yet)
            // (...or fingering the butthole, whatever's in front)
            Role(from, !(DpsLink.Hand(which) && (scene.Dps.Anal(from, on, which) || Fingered(from) == true)));
        }
        // (strokes this game wasn't told the DPS of - a pair on themselves: their face too; fingered: hers is the taking face)
        foreach(var (from, _, _, finger) in scene.Strokes) Role(from, !finger);
        // (their breasts played with by Grab Tits: the taking face)
        foreach(var (_, on) in grabTitsNow) Role(on, false);
        // (the test prop in one of your spots: your face as for a pair's)
        if(testToy.Working is >= 0 and <= 2 and var propSpot && SelfActor() is { } propOn) Role(propOn.Address, false, propSpot == 2);
        foreach(var (toyOn, toySpot) in toyPosing.Taken()) Role(toyOn, false, toySpot == 2);
        FaceClimaxes(facts);
        foreach(var (owner, activity) in voices.Activity) {
            ref var f = ref CollectionsMarshal.GetValueRefOrNullRef(facts, owner);
            if(!System.Runtime.CompilerServices.Unsafe.IsNullRef(ref f)) (f.StrokeRate, f.VoiceEnergy) = activity;
        }

        void Role(nint who, bool giver, bool mouth = false) {
            if(who == 0) return;
            ref var f = ref FactsOf(facts, who);
            if(giver) f.Giving = true; else f.Taking = true;
            f.Mouth |= mouth;
        }
    }

    // Use the existing body clocks even for a standalone climax, and keep a pair's
    // timing separate from ours. An existing interaction still owns the role and mouth.
    private void FaceClimaxes(Dictionary<nint, FaceFacts> facts) {
        var now = clock.Elapsed.TotalSeconds;
        if((now - receiverClimaxAt < ReceiverLength || now - climaxAt < ClimaxLength) && SelfActor() is { } self) {
            Note(self.Address, receiverClimaxAt, false);
            Note(self.Address, climaxAt, true);
        }
        foreach(var other in otherClimaxes) Note(other.Actor, other.At, true);
        if(!soloRuns.IsEmpty) foreach(var (actor, run) in soloRuns) Note(actor, run.At + (run.SpasmOnly ? 0 : SoloBuild), false);

        void Note(nint actor, double start, bool giver) {
            if(actor == 0 || start > now || now - start > (giver ? ClimaxLength : ReceiverBuild + ReceiverPeak)) return;
            if(!facts.ContainsKey(actor) && (!ObjectAlive(actor) || DrawnLalafell(actor))) return;
            ref var f = ref FactsOf(facts, actor);
            if(!f.InDps) (f.Giving, f.Taking) = (giver, !giver);
            if(giver) f.GiverAt = start; else f.ReceiverAt = start;
        }
    }

    /// <summary>Everyone who might have an idle face on.</summary>
    private void MayWearIdle(Dictionary<nint, FaceFacts> facts) {
        if(SelfActor() is { } me) FactsOf(facts, me.Address).MayDemo = !SelfLalafell && !DrawnLalafell(me.Address);
        if(pairEmotes.CurrentDuo?.Preview is { } preview && pairEmotes.PreviewActorReady(preview.Actor)) Look(preview.Actor.Address);
        foreach(var remote in remotes.Values) Look(remote.Owner);
        foreach(var one in phoneCrowd.Looking) if(one.Given) Look(one.Who);
        if(props.Scene is { } said) foreach(var cue in said.Faces) Look((nint)cue.Actor);
        foreach(var who in tipsiness.Everyone) Look(who);

        void Look(nint who) { if(who != 0) FactsOf(facts, who); }
    }

    /// <summary>The rest of what's so of one of them.</summary>
    private unsafe void FillFacts(nint who, ref FaceFacts f) {
        if(!ObjectAlive(who)) return;
        f.There = true;
        f.Lalafell = DrawnLalafell(who);
        f.NarrowMouth = DrawnAuRaFemale(who);
        f.Dps = FaceSettingsOf(who);
        f.Over = propFaces.FaceOver(who);
        f.Kissing = scene.Kisses.Lips(who);
        f.Idle = IdleFaceFor(who);
        if(f.InDps && !f.Lalafell) {
            var (reactive, inEmotes) = (f.Dps.On, IdleFaceThroughEmotes(who));
            // (a pair's: only the switch turned off is told. Else it may be on, or theirs a version that doesn't know it - as ever, then: the DPS's)
            if(inEmotes && SelfActor()?.Address != who && phoneCrowd.FaceOf(who) == null && RemoteFor(who) != null) (reactive, inEmotes) = (true, false);
            if(!IdleFaces.ChosenWorn(true, reactive, f.Idle is { Chosen: true }, inEmotes, f.Mouth)) f.Idle = null;
        }
        f.GivesWay = f.Idle != null && !IdleFaceThroughEmotes(who) && !JustIdling(who);
        var you = SelfActor()?.Address == who;
        f.Selfie = you && phoneUp && phoneCam == 0;
        // (a selfie - yours, or a pair's: on the camera. Looking at your camera, as you told them: on that)
        f.Lens = (you ? f.Selfie && config.PhoneSelfie.Look && config.PhoneSelfie.Eyes : RemoteFor(who) is { Phone.PhoneUp: true } && RemoteHeldShown(who) is { Look: true, Eyes: true }) ? 1
            : crowdLooks.Weight(who);
        // (you: your target as the game's targeting has it - the character's own field isn't kept for you)
        f.Targets = you ? selfTargeting && !Client.IsGPosing : (ulong)((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)who)->TargetId is not (0 or 0xE0000000UL);
    }

    private FaceChoice FaceSettingsOf(nint actor) {
        if(!MineFor(actor) && StyleFor(actor) is { } remote) {
            var tongue = new Vector2(TongueTurn(remote.Expression.FaceTongueLift), TongueTurn(remote.Expression.FaceTongueSide));
            return remote.Expression.Faces is { } f ? new(f.On, f.Strength, f.Style, f.Tongue, f.GiverStyle, f.GiverTongue, f.Drool, tongue) : default(FaceChoice) with { TongueSet = tongue };
        }
        var s = mainConfig;
        return new(s.FacesOn, s.FaceStrength, s.FaceStyle, s.FaceTongue, s.FaceGiverStyle, s.FaceGiverTongue, s.FaceDrool, new(TongueTurn(s.FaceTongueLift), TongueTurn(s.FaceTongueSide)));
    }

    /// <summary>The idle face this actor wears now, if any: yours, or a pair's as they sent it.</summary>
    private WornIdle? IdleFaceFor(nint actor) {
        if(!config.Enabled || actor == 0) return null;
        WornIdle face;
        if(SelfActor() is { } me && me.Address == actor) {
            if(phoneUp && heldFaces.Mine != 0) return null;
            if(FaceCapturing) return null;   // (the game's own face being written down: FaceCapture.cs)
            var c = mainConfig;
            face = new(c.IdleFace, c.IdleFaceStrength, c.IdleFaceTongue, c.IdleFaceDrool,
                c.IdleFaceLinked ? ClampIdleStrength(c.IdleFaceStrength) : MouthStrength(c.IdleMouthStrength),
                c.IdleFaceLinked ? ClampIdleStrength(c.IdleFaceStrength) : MouthStrength(c.IdleCheekStrength),
                CombinedMouth(c), default);
        } else if(phoneCrowd.FaceOf(actor) is { } given) {
            var strong = ClampIdleStrength(given.Strength);   // (one you gave them for the shot: PhoneCrowdUi.cs)
            face = new(given.Face, strong, given.Tongue, given.Drool, given.Linked ? strong : MouthStrength(given.MouthStrength),
                given.Linked ? strong : MouthStrength(given.CheekStrength), CombinedMouth(given.Combine, given.Face, given.Mouth), default);
        } else if(RemoteFor(actor) is { } remote) {
            if(remote.Phone.PhoneUp && remote.Expression.Face != 0) return null;
            var its = remote.Expression.IdleFace ?? default;
            face = new(its.Style, its.Strength, its.Tongue, its.Drool, its.Mouth, its.Cheeks, its.MouthStyle, default);
        } else if(IsActor(actor) || signs.HasSignArm(actor, 0) || signs.HasSignArm(actor, 1) || propFaces.FaceOf(actor) != null || tipsiness.LidsOf(actor) >= .02f || tipsiness.LevelOf(actor).Wired > .02f) {
            face = new(0, 0, false, false, 0, 0, -1, default);
        } else return null;
        var tongue = IdleTongueOf(actor);
        if(signs.MatchingLook(actor) is var match && match > 0) return new(match, 1f, false, false, 1f, 1f, -1, default, tongue);
        var sign = tipsiness.FaceOf(actor, propFaces.FaceFor(actor) ?? signs.SignFaceFor(actor));
        if(IdleLookFor(face.Style) == null && face.MouthStyle <= 0)
            return sign.Weight > 0 ? new(0, 1f, false, false, 1f, 1f, -1, sign, tongue) : null;
        return face with { Strength = ClampIdleStrength(face.Strength), Sign = sign, TongueSet = tongue, Chosen = true };
    }

    private Vector2 IdleTongueOf(nint actor) {
        if(phoneCrowd.FaceOf(actor) is { } given) return new(TongueTurn(given.TongueLift), TongueTurn(given.TongueSide));
        if(!MineFor(actor) && StyleFor(actor) is { } remote) return new(TongueTurn(remote.Expression.IdleTongueLift), TongueTurn(remote.Expression.IdleTongueSide));
        return new(TongueTurn(mainConfig.IdleFaceTongueLift), TongueTurn(mainConfig.IdleFaceTongueSide));
    }

    /// <summary>Yours as set (the phone out: always); a pair's as they say; anyone else's: over it, as ever.</summary>
    private bool IdleFaceThroughEmotes(nint actor) =>
        SelfActor() is { } me && me.Address == actor ? phoneUp || mainConfig.IdleFaceInEmotes : phoneCrowd.FaceOf(actor) != null || RemoteFor(actor) is not { } remote || remote.Expression.IdleFaceInEmotes;

    /// <summary>Just standing or sitting there - its idle (any of them), a sit - with nothing played on top: an idle's
    /// own look is no expression to give way to.</summary>
    private unsafe bool JustIdling(nint actor) {
        try {
            var character = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor;
            var mode = character->Mode;
            var sitting = mode == FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.InPositionLoop;
            if(!sitting && mode != FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.Normal) return false;
            var ids = character->Timeline.TimelineSequencer.TimelineIds;
            // (an emote on top - the upper body's, an expression's: not just idling)
            for(var slot = 1; slot < ids.Length; slot++) if(ids[slot] != 0) return false;
            if(sitting || ids[0] == 0) return true;
            var key = ledAnimation.TimelineKey(ids[0]);
            return key.Length == 0 || key.Contains("idle", StringComparison.OrdinalIgnoreCase) || key.Contains("pose", StringComparison.OrdinalIgnoreCase);
        } catch(Exception) { return false; }
    }
}
