using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>Who wears which idle face, and whether it goes on through an emote: yours, a pair's, one given for a shot, only a sign's or a prop's.</summary>
internal sealed class IdleWearers(Settings config, Scene scene, ActorSettings actorSettings, Faces faces, HeldFaces heldFaces, FaceCapture capturedFaces, PhoneCrowd phoneCrowd,
    Signs signs, PairEmotes pairEmotes, Props props, PropFaces propFaces, Tipsiness tipsiness, LedAnimation ledAnimation,
    Pairs pairs, Phone phone) {
    /// <summary>How they look at a game (GameHub.cs). Null: as they do else.</summary>
    private Func<nint, SignExpression?> atTable = static _ => null;
    internal void AtTables(Func<nint, SignExpression?> asked) => atTable = asked;
    /// <summary>Their face is somebody else's to say: a face picked for a phone, one that's captured or shown as an example.</summary>
    internal bool FaceElsewhere(nint who) => !config.Enabled || who == faces.Demo.Actor ||
        (SelfActor()?.Address == who ? phone.IsOut && heldFaces.Mine != 0 || capturedFaces.Running : pairs.For(who) is { Phone.PhoneUp: true } remote && remote.Expression.Face != 0);

    /// <summary>Everyone who might have an idle face on.</summary>
    internal void MayWear(Dictionary<nint, FaceFacts> facts) {
        if(SelfActor() is { } me) FaceFacts.Of(facts, me.Address).MayDemo = !SelfLalafell && !DrawnLalafell(me.Address);
        if(pairEmotes.CurrentDuo?.Preview is { } preview && pairEmotes.PreviewActorReady(preview.Actor)) Look(preview.Actor.Address);
        foreach(var remote in pairs.All) Look(remote.Owner);
        foreach(var one in phoneCrowd.Looking) if(one.Given) Look(one.Who);
        if(props.Scene is { } said) foreach(var cue in said.Faces) Look((nint)cue.Actor);
        foreach(var who in tipsiness.Everyone) Look(who);

        void Look(nint who) { if(who != 0) FaceFacts.Of(facts, who); }
    }

    /// <summary>The idle face this actor wears now, if any: yours, or a pair's as they sent it.</summary>
    internal WornIdle? Of(nint actor) {
        if(!config.Enabled || actor == 0) return null;
        WornIdle face;
        if(SelfActor() is { } me && me.Address == actor) {
            if(phone.IsOut && heldFaces.Mine != 0) return null;
            if(capturedFaces.Running) return null;   // (the game's own face being written down: FaceCapture.cs)
            var c = config;
            face = new(c.IdleFace, c.IdleFaceStrength, c.IdleFaceTongue, c.IdleFaceDrool,
                c.IdleFaceLinked ? ClampIdleStrength(c.IdleFaceStrength) : MouthStrength(c.IdleMouthStrength),
                c.IdleFaceLinked ? ClampIdleStrength(c.IdleFaceStrength) : MouthStrength(c.IdleCheekStrength),
                CombinedMouth(c), default);
        } else if(phoneCrowd.FaceOf(actor) is { } given) {
            var strong = ClampIdleStrength(given.Strength);   // (one you gave them for the shot: PhoneCrowdUi.cs)
            face = new(given.Face, strong, given.Tongue, given.Drool, given.Linked ? strong : MouthStrength(given.MouthStrength),
                given.Linked ? strong : MouthStrength(given.CheekStrength), CombinedMouth(given.Combine, given.Face, given.Mouth), default);
        } else if(pairs.For(actor) is { } remote) {
            if(remote.Phone.PhoneUp && remote.Expression.Face != 0) return null;
            var its = remote.Expression.IdleFace ?? default;
            face = new(its.Style, its.Strength, its.Tongue, its.Drool, its.Mouth, its.Cheeks, its.MouthStyle, default);
        } else if(scene.IsActor(actor) || signs.HasSignArm(actor, 0) || signs.HasSignArm(actor, 1) || propFaces.FaceOf(actor) != null || tipsiness.LidsOf(actor) >= .02f || tipsiness.LevelOf(actor).Wired > .02f) {
            face = new(0, 0, false, false, 0, 0, -1, default);
        } else return null;
        var tongue = TongueOf(actor);
        if(signs.MatchingLook(actor) is var match && match > 0) return new(match, 1f, false, false, 1f, 1f, -1, default, tongue);
        var sign = tipsiness.FaceOf(actor, propFaces.FaceFor(actor) ?? atTable(actor) ?? signs.SignFaceFor(actor));
        if(IdleLookFor(face.Style) == null && face.MouthStyle <= 0)
            return sign.Weight > 0 ? new(0, 1f, false, false, 1f, 1f, -1, sign, tongue) : null;
        return face with { Strength = ClampIdleStrength(face.Strength), Sign = sign, TongueSet = tongue, Chosen = true };
    }

    private Vector2 TongueOf(nint actor) {
        if(phoneCrowd.FaceOf(actor) is { } given) return new(TongueTurn(given.TongueLift), TongueTurn(given.TongueSide));
        if(!actorSettings.Mine(actor) && actorSettings.StyleOf(actor) is { } remote) return new(TongueTurn(remote.Expression.IdleTongueLift), TongueTurn(remote.Expression.IdleTongueSide));
        return new(TongueTurn(config.IdleFaceTongueLift), TongueTurn(config.IdleFaceTongueSide));
    }

    /// <summary>Yours as set (the phone out: always); a pair's as they say; anyone else's: over it, as ever.</summary>
    internal bool ThroughEmotes(nint actor) =>
        SelfActor() is { } me && me.Address == actor ? phone.IsOut || config.IdleFaceInEmotes : phoneCrowd.FaceOf(actor) != null || pairs.For(actor) is not { } remote || remote.Expression.IdleFaceInEmotes;

    /// <summary>Just standing or sitting there - its idle (any of them), a sit - with nothing played on top: an idle's
    /// own look is no expression to give way to.</summary>
    internal unsafe bool JustIdling(nint actor) {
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
