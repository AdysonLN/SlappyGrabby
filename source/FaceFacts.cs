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

    /// <summary>What's so of this one, to be written in.</summary>
    internal static ref FaceFacts Of(Dictionary<nint, FaceFacts> facts, nint who) => ref CollectionsMarshal.GetValueRefOrAddDefault(facts, who, out _);
}

/// <summary>What everybody's face goes by, found out in one place, once a frame.</summary>
internal sealed class FaceReasons(Settings config, Scene scene, ActorSettings actorSettings, Faces faces, IdleWearers idle, Drool drool, Voices voices,
    Climaxes climaxes, DpsFingers dpsFingers, GrabbedBreasts grabbedBreasts, TestToy testToy, ToyPosing toyPosing, ToyRemote toyRemote, PropFaces propFaces,
    PhoneCrowd phoneCrowd, CrowdLooks crowdLooks, HandFrame handFrame, Func<nint, RemotePlayer?> RemoteFor, FaceReasons.Phones phone) {
    /// <param name="Selfie">Yours is up, for a selfie.</param>
    /// <param name="Held">How a pair has theirs up, as far as it's shown.</param>
    internal readonly record struct Phones(Func<bool> Selfie, Func<nint, PhonePose?> Held);

    /// <summary>(The bone update, before the mouth's) the faces: what's so of everybody, and worn.</summary>
    internal void Apply() {
        var picking = drool.BeginDroolPickFrame();
        using var lent = Spare.Map(out Dictionary<nint, FaceFacts> facts);
        if(config.Enabled) {
            FaceRoles(facts);
            // (their toys buzzing on a remote: the taking face - RemoteToy.cs)
            using(var read = toyRemote.ReadRuns()) foreach(var run in read.Runs) if(run.Active && run.Receiver != 0) {
                ref var f = ref FaceFacts.Of(facts, run.Receiver);
                f.Buzzed |= !f.InDps;
                f.Taking = true;
            }
            idle.MayWear(facts);
        }
        foreach(var (who, _) in faces) FaceFacts.Of(facts, who);
        if(picking is { } pick) FaceFacts.Of(facts, pick.Actor);
        foreach(var who in facts.Keys) FillFacts(who, ref CollectionsMarshal.GetValueRefOrNullRef(facts, who));
        faces.Step(facts, picking);
    }

    /// <summary>Who gives and who takes, whatever it is.</summary>
    private void FaceRoles(Dictionary<nint, FaceFacts> facts) {
        foreach(var (from, on, which, _) in scene.Dps) {
            if(!DpsLink.Hand(which)) Role(on, false, which == 2);   // (a hand's owner: no face for it)
            // (a hand on a pussy: she's the one taking it - whether or not the fingers are in her yet)
            // (...or fingering the butthole, whatever's in front)
            Role(from, !(DpsLink.Hand(which) && (scene.Dps.Anal(from, on, which) || dpsFingers.Fingered(from) == true)));
        }
        // (strokes this game wasn't told the DPS of - a pair on themselves: their face too; fingered: hers is the taking face)
        foreach(var (from, _, _, finger) in scene.Strokes) Role(from, !finger);
        // (their breasts played with by Grab Tits: the taking face)
        foreach(var (_, on) in grabbedBreasts.BreastGrabs()) Role(on, false);
        // (the test prop in one of your spots: your face as for a pair's)
        if(testToy.Working is >= 0 and <= 2 and var propSpot && SelfActor() is { } propOn) Role(propOn.Address, false, propSpot == 2);
        foreach(var (toyOn, toySpot) in toyPosing.Taken()) Role(toyOn, false, toySpot == 2);
        climaxes.FaceClimaxes(facts);
        foreach(var (owner, activity) in voices.Activity) {
            ref var f = ref CollectionsMarshal.GetValueRefOrNullRef(facts, owner);
            if(!System.Runtime.CompilerServices.Unsafe.IsNullRef(ref f)) (f.StrokeRate, f.VoiceEnergy) = activity;
        }

        void Role(nint who, bool giver, bool mouth = false) {
            if(who == 0) return;
            ref var f = ref FaceFacts.Of(facts, who);
            if(giver) f.Giving = true; else f.Taking = true;
            f.Mouth |= mouth;
        }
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
        f.Idle = idle.Of(who);
        if(f.InDps && !f.Lalafell) {
            var (reactive, inEmotes) = (f.Dps.On, idle.ThroughEmotes(who));
            // (a pair's: only the switch turned off is told. Else it may be on, or theirs a version that doesn't know it - as ever, then: the DPS's)
            if(inEmotes && SelfActor()?.Address != who && phoneCrowd.FaceOf(who) == null && RemoteFor(who) != null) (reactive, inEmotes) = (true, false);
            if(!IdleFaces.ChosenWorn(true, reactive, f.Idle is { Chosen: true }, inEmotes, f.Mouth)) f.Idle = null;
        }
        f.GivesWay = f.Idle != null && !idle.ThroughEmotes(who) && !idle.JustIdling(who);
        var you = SelfActor()?.Address == who;
        f.Selfie = you && phone.Selfie();
        // (a selfie - yours, or a pair's: on the camera. Looking at your camera, as you told them: on that)
        f.Lens = (you ? f.Selfie && config.PhoneSelfie.Look && config.PhoneSelfie.Eyes : RemoteFor(who) is { Phone.PhoneUp: true } && phone.Held(who) is { Look: true, Eyes: true }) ? 1
            : crowdLooks.Weight(who);
        // (you: your target as the game's targeting has it - the character's own field isn't kept for you)
        f.Targets = you ? handFrame.SelfTargeting && !Client.IsGPosing : (ulong)((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)who)->TargetId is not (0 or 0xE0000000UL);
    }

    private FaceChoice FaceSettingsOf(nint actor) {
        if(!actorSettings.Mine(actor) && actorSettings.StyleOf(actor) is { } remote) {
            var tongue = new Vector2(TongueTurn(remote.Expression.FaceTongueLift), TongueTurn(remote.Expression.FaceTongueSide));
            return remote.Expression.Faces is { } f ? new(f.On, f.Strength, f.Style, f.Tongue, f.GiverStyle, f.GiverTongue, f.Drool, tongue) : default(FaceChoice) with { TongueSet = tongue };
        }
        var s = config;
        return new(s.FacesOn, s.FaceStrength, s.FaceStyle, s.FaceTongue, s.FaceGiverStyle, s.FaceGiverTongue, s.FaceDrool, new(TongueTurn(s.FaceTongueLift), TongueTurn(s.FaceTongueSide)));
    }
}
