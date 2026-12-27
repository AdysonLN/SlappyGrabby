using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using Ape;
using Ape.Game;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

/// <summary>What the measured bodies are told by the rest (Plugin.cs).</summary>
internal sealed class MeasuredTold {
    /// <summary>Whether bodies are measured at all (a setting), whether the plugin's on, and whether the code for it is ready.</summary>
    public Func<bool> Wanted = () => false, On = () => false, Ready = () => false;
    /// <summary>How somebody is tied to you: that decides who comes first.</summary>
    public Func<nint, MeasuredTie> Tied = _ => MeasuredTie.None;
    /// <summary>A player you could grab: measured as soon as you target them.</summary>
    public Func<nint, bool> MayGrab = _ => false;
    /// <summary>Whoever a shot could land on, or everyone in a DPS with you. Another array each time.</summary>
    public Func<nint[]> ShotAt = () => [];
    /// <summary>What they're called in the log.</summary>
    public Func<nint, Someone> Who = _ => default;
}

/// <summary>Priority level describing whether a character is held or leashed by you when scheduling body measurements.</summary>
internal enum MeasuredTie { None, Held, Leashed }

/// <summary>Room for the bones of a body that's only looked at (MeasuredBodies.MeasuredBones): whoever looks has their own.</summary>
internal sealed class MeasuredGlance {
    private Matrix4x4[] bones = [];
    internal Matrix4x4[] Room(int count) => bones.Length >= count ? bones : bones = new Matrix4x4[count];
}

// A character's body as APE measures it (its breasts, butt, waist, limbs...), with its bones as they are now, for any
// part of Slappy that asks (MeasuredFor). Behind Settings.MeasuredSpots: the breasts' and butt's circles, the front of a
// breast and the nipples go by it, and so do its parts: a pussy's / butthole's spot left as it comes and how wide it is, the
// shaft's thickness, the balls, a held tail and ear, and what goes on them (milk, a plug, a wand, a collar's ring, a lick, drool). Never of a Lalafell's or a child's body. Not there (yet), or the setting off:
// nothing, and whoever asked does it the old way.
//  - a body is read and measured in the background, once for each thing worn, one after another (you, your target and who you
//    hold or have on a leash first) and only what was measured is kept: everyone about can have theirs. Let go of when not
//    asked for a while, in another area and with the setting off;
//  - its spots are in the rest pose, and go with its bones: model space, as everything read off the pose here is;
//  - it's for a crowd: only the bones a spot goes with are worked out, for whoever was asked about lately, and nothing's
//    made anew from frame to frame.
internal static unsafe partial class MeasuredBodies {
    internal static MeasuredTold measuredTold = new();

    /// <summary>Before anybody's measured.</summary>
    internal static void UseMeasured(MeasuredTold told) => measuredTold = told;

    private const int MeasuredMost = 64;            // (characters at once)
    private const long MeasuredKeptMs = 10_000;     // (not asked for this long: let go of)
    private const long MeasuredLatelyMs = 500;      // (not asked for this long: its bones aren't looked at)
    private const int MeasuredWait = 5;             // (frames with bones not in sync: as last seen, no longer)
    private const int MeasuredClosedMs = 250;       // (an opening not posed by us for this long is closed)
    private const float MeasuredNear = 0.02f;       // (m, at rest: a skin point this near a measured spot is that spot)

    private static readonly ConcurrentDictionary<nint, Measured> measured = new();
    internal static readonly ConditionalWeakTable<BodyMeasures, MeasuredOutfit> measuredOutfits = new();
    internal static KeyValuePair<nint, Measured>[] measuredNow = [];   // (measured as a list, made again when someone came or went)
    internal static bool measuredChanged;                              // (someone did since)
    internal static readonly nint[] measuredOrder = new nint[MeasuredMost];
    private static LiveCrowd? measuredCrowd;
    internal static uint measuredArea;
    internal static int measuredFrame;
    internal static nint measuredSelf, measuredTarget;
    internal static nint[] measuredShot = [];   // (who a shot could land on now, or in a moment: MeasuredAskShot - a new array each time)

    /// <summary>That character's measured body, asked for by this: null while there's none (being read, too many others, not
    /// allowed, the setting off). Its Shape and Parts are there when it is. <paramref name="ask"/> false: only if it's there
    /// already (for what's asked about everyone near: a crowd would take the places there are).</summary>
    internal static Measured? MeasuredFor(nint actor, bool ask = true) =>
        MeasuredAsk(actor, ask) is { Good: true, Body: not null, Needs.Draw.Changed: false } m ? m : null;

    /// <summary>The same, there or not yet.</summary>
    internal static unsafe Measured? MeasuredAsk(nint actor, bool ask = true) {
        if(!measuredTold.Wanted() || actor == 0 || !MeasuredAllowed(actor)) return null;
        Measured? before = null;
        if(measured.TryGetValue(actor, out var m) && !MeasuredSame(actor, m)) { MeasuredLetGo(actor, m); before = m; m = null; }
        if(!ask) return m;
        if(m == null) {
            var rank = MeasuredRank(actor);
            if(measured.Count >= MeasuredMost && !MeasuredMakeRoom(rank)) return null;
            var obj = &((GameCharacter*)actor)->GameObject;
            m = measured.GetOrAdd(actor, new Measured((nint)obj->DrawObject, obj->ObjectIndex, obj->EntityId, Presence.Number(actor), rank));
            measuredChanged = true;
            if(before != null && before.Entity == m.Entity && before.Number == m.Number)
                (m.Openings, m.Mouth, m.Rests) = (before.Openings, before.Mouth, before.Rests);   // (drawn anew: till it's measured)
        }
        m.AskedAt = Environment.TickCount64;
        return m;
    }

    /// <summary>Still who was measured, and there: at the same place among the objects, drawn by the same object.</summary>
    internal static unsafe bool MeasuredSame(nint actor, Measured m) =>
        Objects.GetObjectAddress(m.Index) == actor && Presence.Number(actor) == m.Number &&
        ((GameCharacter*)actor)->GameObject.EntityId == m.Entity && (nint)((GameCharacter*)actor)->GameObject.DrawObject == m.Draw;

    internal static void MeasuredLetGo(nint actor, Measured m) {
        m.Here = false;
        measured.TryRemove(actor, out _);
        measuredChanged = true;
    }

    /// <summary>All places taken: whoever comes after this one, or wasn't asked for lately, and was asked for longest ago is let
    /// go of. False: there's nobody like that.</summary>
    internal static bool MeasuredMakeRoom(int rank) {
        var askedAt = long.MaxValue;
        KeyValuePair<nint, Measured> oldest = default;
        var lately = Environment.TickCount64 - MeasuredLatelyMs;
        foreach(var one in measuredNow)
            if(one.Value.Here && one.Value.AskedAt < askedAt && (one.Value.Rank > rank || one.Value.AskedAt < lately)) { oldest = one; askedAt = one.Value.AskedAt; }
        if(oldest.Value == null) return false;
        MeasuredLetGo(oldest.Key, oldest.Value);
        return true;
    }

    private const int MeasuredShot = 4, MeasuredAnyone = 5, MeasuredIdle = 6;

    /// <summary>Who comes first: you, your target, who you hold (or carry), who's on a leash of yours (GPose: on any there), who
    /// a shot could land on - then anyone, those not asked for lately last. (Of those asked for, only ever one further down is let go of for another:
    /// two that want the same place don't take turns.)</summary>
    internal static int MeasuredRank(nint actor) {
        if(actor == measuredSelf) return 0;
        if(actor == measuredTarget) return 1;
        return measuredTold.Tied(actor) switch {
            MeasuredTie.Held => 2,
            MeasuredTie.Leashed => 3,
            _ => Array.IndexOf(measuredShot, actor) >= 0 ? MeasuredShot : MeasuredAnyone,
        };
    }

    /// <summary>(UI) whoever a shot in the air could land on, and everyone in a DPS with you (before the first one): measured,
    /// and their skin read - also of whoever joined since it began.</summary>
    internal static void MeasuredAskShot() {
        measuredShot = measuredTold.ShotAt();
        foreach(var actor in measuredShot) { MeasuredAsk(actor); RequestSkin(actor); }
    }

    /// <summary>(RecordPre) its bones taken this frame as we leave them: what Customize+ does to them is known the next.</summary>
    internal static void MeasuredRecorded(nint actor) {
        if(!measuredTold.Wanted() || !measured.TryGetValue(actor, out var m) || m.Recorded == renderFrame) return;
        m.RecordedBefore = m.Recorded;
        m.Recorded = renderFrame;
    }

    /// <summary>(The bone update) what RecordPre does, for someone only their measured spots are looked at: just the bones asked
    /// for lately. RecordPre and its comparing go over the whole skeleton - too much for everyone who has clamps on.</summary>
    internal static unsafe void MeasuredRecord(nint actor) {
        if(!measured.TryGetValue(actor, out var m) || m.NowNeeds == null || m.NowNeeds.Of != m.Body || !MeasuredSame(actor, m)) return;
        var pose = Pose(actor, out _);
        if(pose == null || Skeletons.Of(pose) != m.Rig) return;
        var model = pose->GetSyncedPoseModelSpace();
        if(model == null) return;
        m.OwnRecorded = renderFrame;
        foreach(ref var bone in m.Now.AsSpan()) {
            if(bone.At < 0 || bone.At >= model->Length || renderFrame - bone.Asked > MeasuredWait) continue;
            var t = (*model)[bone.At];
            bone.Before = ToMatrix(ToVector(t.Translation), new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W), ToVector(t.Scale));
            bone.Recorded = renderFrame;
            if(PovHidden(pose, bone.At)) bone.Hidden = renderFrame;
        }
    }

    /// <summary>A person, drawn - no Lalafell (nor you one: LalaOnly), and no child (NPCs' bodies: 0104, 0204...).</summary>
    internal static unsafe bool MeasuredAllowed(nint actor) {
        if(Pose(actor, out _) == null || LalaOnly(actor)) return false;
        return ((CharacterBase*)((GameCharacter*)actor)->GameObject.DrawObject)->GetModelType() == CharacterBase.ModelType.Human;
    }

    /// <summary>(Every frame, UI, before anything asks) the measured bodies kept up: read, measured, their bones as drawn now.</summary>
    internal static void UpdateMeasured() {
        if(!measuredTold.Ready()) return;   // (loading: its code's still being compiled - Warm.cs)
        if(!measuredTold.On() || !measuredTold.Wanted()) { MeasuredDrop(); return; }
        // (between areas, or in another one: an address could be someone else's now)
        var area = (uint)Client.TerritoryType;
        var steady = WorldSteady();
        if(!steady || area != measuredArea) MeasuredDrop();
        measuredArea = area;
        if(!steady) return;
        measuredFrame++;
        // (yours and your target's: there before they're grabbed - of players, only those you could)
        var target = Client.IsGPosing ? Targets.GPoseTarget : Targets.Target;
        (measuredSelf, measuredTarget) = (YourBody(), target?.Address ?? 0);
        if(measuredSelf != 0) MeasuredAsk(measuredSelf);
        if(target is ICharacter && (target is not IPlayerCharacter || Client.IsGPosing || measuredTold.MayGrab(measuredTarget))) MeasuredAsk(measuredTarget);
        MeasuredAskShot();
        if(measuredChanged) {
            foreach(var (actor, m) in measuredNow) if(!m.Here) Outfits.Forget(actor);
            measuredChanged = false;
            measuredNow = measured.ToArray();
        }
        var now = Environment.TickCount64;
        foreach(var (actor, m) in measuredNow) {
            if(now - m.AskedAt > MeasuredKeptMs || !MeasuredSame(actor, m)) MeasuredLetGo(actor, m);
            else if((measuredFrame + m.Index) % 16 == 0) m.Rank = MeasuredRank(actor);   // (now and then, not all in the same frame)
        }
        var count = 0;
        for(var rank = 0; rank <= MeasuredIdle; rank++)
            foreach(var (actor, m) in measuredNow)
                if(m.Here && (now - m.AskedAt > MeasuredLatelyMs ? MeasuredIdle : m.Rank) == rank && count < measuredOrder.Length) measuredOrder[count++] = actor;
        measuredCrowd ??= Outfits.Open();
        measuredCrowd.Update(measuredOrder.AsSpan(0, count));
        foreach(var actor in measuredShot) measuredCrowd.WantHits(actor);
        foreach(var (actor, m) in measuredNow) if(m.Here && now - m.AskedAt <= MeasuredLatelyMs) MeasuredPose(actor, m);
    }

    /// <summary>(UI, once a frame for whoever's asked about) its bones as drawn now - and what was measured, when that's new.</summary>
    internal static void MeasuredPose(nint actor, Measured m) {
        m.PosedFrame = measuredFrame;
        // (APE asks for the bones in sync, and from the UI that must not change them - see UpdateDelta: only when they are)
        if(!BonesInSync(actor)) {
            if(++m.Waited > MeasuredWait) m.Good = false;
            return;
        }
        m.Waited = 0;
        m.Good = false;
        if(m.FrontCloud != null && m.FrontCloud != Skin(actor)) (m.FrontCloud, m.FrontBody) = (null, null);
        if(measuredCrowd?.Find(actor) is not { Measures: { } body } person || Outfits.Known(actor) is not { Version.Content: not 0 } draw) return;
        var needs = m.Needs;
        // APE can keep the previous measures while a file at the same path is replaced.
        if(needs != null && needs.Of == body && needs.Draw.Version.Content != draw.Version.Content) return;
        if(needs == null || needs.Draw != draw || needs.Of != body || needs.Hits != person.Hits) {
            if(!Outfits.Matches(actor, draw)) return;
            needs = null;
        }
        if(body != m.Body) {
            m.Outfit = measuredOutfits.GetValue(body, static b => new MeasuredOutfit(b));
            m.Openings = MeasuredOpenings(m.Outfit, m.Openings);
            m.Mouth = m.Outfit.Mouth is { } mouth ? new(mouth.Rest, m.Mouth is { } was ? mouth.Rest + was.Now - was.Rest : mouth.Rest, mouth.Back) { Size = m.Mouth?.Size ?? 1f } : null;
            m.Rests = m.Outfit.Rests;
            m.ClitOnHip = new Matrix4x4?[m.Outfit.Clit.Length];
            m.Body = body;
            Log.Event("measured", $"{measuredTold.Who(actor)}: {(body.Shape.Missing.Length + body.Parts.Missing.Length == 0 ? "all there" : string.Join(" ", body.Shape.Missing) + " " + string.Join(" ", body.Parts.Missing))}");
        }
        // (its surface to hit came, was let go of or is a better one: another list of bones)
        if(needs == null) {
            m.Needs = needs = new MeasuredNeeds(draw, body, m.Outfit!.Needs, person.Hits);
            if(LoggingOn && needs.Hits is { } surface) Log.Trace("measured", $"{measuredTold.Who(actor)}: a surface to hit, {surface.Bones.Length} bones ({needs.All.Length - needs.Own} more), {needs.Take.Count(t => t)} of {surface.Parts.Length} parts landed on");
        }
        if(measuredCrowd.Pose(actor, needs.All) == null || person.Pose.Bones.Length < body.Bones.Length) return;
        var pose = Pose(actor, out _);
        if(pose == null || draw.Changed) return;
        m.Seen = person.Pose.Bones;
        var rig = Skeletons.Of(pose);
        if(m.NowNeeds != needs || m.Rig != rig) MeasuredMap(m, needs, rig);
        needs.PrepareHits(m.Seen);
        m.Good = true;
        // (one opened by us: with its bones put back as they'd be closed - so its place keeps up with the legs under a plug that's
        // worn on and on)
        if(Environment.TickCount64 - m.OpenedAt > MeasuredClosedMs) MeasuredOpeningsNow(m, m.Seen);
        else if(MeasuredClosed(actor, m)) MeasuredOpeningsNow(m, measuredClosed);
        MeasuredMouthNow(m);
        MeasuredClitNow(m);
        // (as UpdateDelta: what's drawn against what we left, eased a little - in the bone's own space, so it's the same however
        // the body has moved by the next frame)
        if(m.OwnRecorded != renderFrame || m.NowNeeds != needs) return;
        for(var k = 0; k < needs.All.Length; k++) {
            ref var bone = ref m.Now[k];
            if(bone.Recorded != renderFrame) continue;
            var change = Matrix4x4.Invert(bone.Before, out var undo) ? m.Seen[needs.All[k]] * undo : Matrix4x4.Identity;
            if(!float.IsFinite(change.M11) || !float.IsFinite(change.M41)) change = Matrix4x4.Identity;
            bone.Change = DrawnBone.Eased(bone.Change, change, renderFrame - bone.Changed <= MeasuredWait, DrawnBone.WasHidden(bone.Hidden, bone.Changed));
            bone.Changed = renderFrame;
        }
    }

    internal static void MeasuredDrop() {
        if(measuredCrowd == null && !measuredChanged) return;
        measured.Clear();
        measuredNow = [];
        measuredChanged = false;
        measuredCrowd?.Dispose();
        measuredCrowd = null;
        Outfits.Clear();
    }

    /// <summary>All of its skeletons (the hair's and face's too): in sync, so that reading them changes nothing.</summary>
    internal static unsafe bool BonesInSync(nint actor) {
        if(Pose(actor, out var skeleton) == null) return true;   // (none to change)
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
            var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(pose != null && pose->ModelInSync == 0) return false;
        }
        return true;
    }

    /// <summary>Its bones in the measured body's order (model space), for the At of the spots those bones are for (Outfit's
    /// lists; the others hold anything): as drawn - in the bone update, as they'll be drawn from the pose as it is just then, as
    /// SkinBoneNow has it. <paramref name="forHits"/>: only is this one's ForHits - and the face's bones and the like are where
    /// they'll be drawn too, not where they last were. <paramref name="posed"/>: for what we push or go after ourselves - always
    /// this frame's pose with nothing but Customize+'s change on it (MeasuredRecord's: call for it, measuredUsed), never last
    /// frame's bones or RecordPre's change, which have our own of last frame in them. Null then if one's not in this skeleton.
    /// <paramref name="glance"/>: only looked at, on the bone update - nothing's noted on the body, not even that it was asked, and the bones are the
    /// glance's own.</summary>
    internal static unsafe Matrix4x4[]? MeasuredBones(nint actor, Measured m, int[] only, MeasuredNeeds? forHits = null, bool posed = false, MeasuredGlance? glance = null) {
        if(!OnBoneThread) {
            if(m.PosedFrame != measuredFrame) MeasuredPose(actor, m);   // (not asked about for a while: not looked at yet)
            return m.Good ? m.Seen : null;
        }
        var pose = Pose(actor, out _);
        var needs = forHits ?? m.Needs;
        if(pose == null || m.Body is not { } measuredBody || needs == null || needs.Of != measuredBody || m.Seen.Length < measuredBody.Bones.Length) return null;
        bodies.TryGetValue(actor, out var body);
        if(m.NowNeeds != needs || m.Rig != Skeletons.Of(pose)) return null;
        var into = glance == null ? m.Bones : glance.Room(measuredBody.Bones.Length);
        // (posed by a kiss, after this: as drawn last frame)
        var drawn = !posed && body != null && body.KissPosedFrame >= renderFrame - 2 && body.ClimaxPosedFrame != renderFrame ? body.Drawn : null;
        // (what Customize+ does: only as measured on the last frame's bones - left from longer ago, it has the change of
        // pose since then in it too)
        var customized = !posed && body != null && (m.Recorded == renderFrame ? m.RecordedBefore : m.Recorded) == renderFrame - 1;
        // (the breasts bounced already: Delta has last frame's bounce in it - what MeasuredRecord took at the end hasn't)
        var jiggled = jiggledFrame == renderFrame;
        foreach(var k in only) {
            var b = needs.All[k];
            ref var one = ref m.Now[k];
            if(glance == null) one.Asked = renderFrame;
            if(one.At < 0 && posed) return null;
            // (the face's, the hair's...: as last drawn)
            if(one.At < 0) { into[b] = forHits != null && HungBoneNow(body ?? BodyFor(actor), pose, measuredBody.Bones[b].Name, out var hung) ? hung : m.Seen[b]; continue; }
            // (hits go by your head at its own size, hidden in first person or not: as posed this frame, before it's hidden again)
            var hidden = forHits != null && (DrawnBone.WasHidden(one.Hidden, one.Changed) || PovHidden(pose, one.At));
            var asDrawn = !hidden && drawn != null && one.At < drawn.Length;
            var bone = asDrawn ? drawn![one.At] : default;
            if(!asDrawn && (pose->ModelInSync == 0 || !PeekModel(pose, one.At, out bone))) {
                var there = BoneAt(pose, one.At, hkaPose.PropagateOrNot.DontPropagate);
                if(there == null) return null;
                bone = *there;
            }
            if(hidden) bone = PovUnhidden(pose, one.At, bone);   // (not posed again by the game since: still shrunk)
            var now = ToMatrix(ToVector(bone.Translation), new Quaternion(bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W), ToVector(bone.Scale));
            into[b] = asDrawn ? now : DrawnBone.Now(now, hidden, renderFrame - one.Changed <= MeasuredWait && (jiggled || !customized) ? one.Change : null, customized ? DeltaOf(body!, one.At) : null);
        }
        return into;
    }

    /// <summary>Where the bones it needs are in its skeleton (looked up once for a list of them and a skeleton).</summary>
    private static void MeasuredMap(Measured m, MeasuredNeeds needs, Rig rig) {
        var of = needs.Of;
        var names = rig.Names;
        var now = Array.ConvertAll(needs.All, b => new MeasuredBone {
            At = names.GetValueOrDefault(of.Bones[b].Name, -1), Asked = -10, Recorded = -10, Changed = -10, Hidden = -20,
        });
        // (only its surface came or went: what's known of Customize+ on the outfit's own bones stays)
        if(m.NowNeeds?.Of == of && m.NowNeeds.Draw == needs.Draw && m.Rig == rig) Array.Copy(m.Now, now, needs.Own);
        m.Now = now;
        if(m.Bones.Length != of.Bones.Length) m.Bones = new Matrix4x4[of.Bones.Length];
        (m.NowNeeds, m.Rig) = (needs, rig);
    }

    // (the bone update: whose spots MeasuredBones was asked for this frame by something that comes and goes - milk, a wand, a
    // plug: what Customize+ does to them is taken down at its end, FluidRecordPre)
    private static readonly HashSet<nint> measuredUsed = new();
    private static int jiggledFrame = -10;   // (the last frame ApplyJiggle has been through)

    /// <summary>(The bone update) MeasuredBones was asked for this one's this frame.</summary>
    internal static void MeasuredUsed(nint actor) => measuredUsed.Add(actor);

    /// <summary>(The bone update, at its end) what Customize+ does to those taken down. The list's empty then.</summary>
    internal static void MeasuredRecordUsed() {
        foreach(var actor in measuredUsed) MeasuredRecord(actor);
        measuredUsed.Clear();
    }

    /// <summary>(The bone update) the breasts have bounced this frame.</summary>
    internal static void Jiggled() => jiggledFrame = renderFrame;

    /// <summary>(The bone update) an opening of it is posed by us now: its measured spot stays as it was closed.</summary>
    internal static void Opened(nint actor) {
        if(measured.TryGetValue(actor, out var m)) m.OpenedAt = Environment.TickCount64;
    }

    /// <summary>(The bone update) her clit's moved by us this frame: the measured one stays where it was before.</summary>
    internal static void ClitMoved(nint actor) {
        if(measured.TryGetValue(actor, out var m)) m.ClitMoved = renderFrame;
    }

    /// <summary>The lips as drawn now, open or shut.</summary>
    internal static void MeasuredMouthNow(Measured m) {
        if(m.Mouth is not { } place || m.Parts!.Lips is not { } lips || !Matrix4x4.Decompose(m.Seen[m.Outfit!.Head], out var size, out var turn, out var bone)) return;
        var at = Vector3.Transform(lips.Middle.At(m.Seen).At - bone, Quaternion.Inverse(turn));
        if(!float.IsFinite(at.X + at.Y + at.Z)) return;
        place.Now = at;
        place.Size = Math.Clamp((size.X + size.Y + size.Z) / 3f, 0.3f, 3f);
    }

    /// <summary>(UI) her clit as drawn now, in the hip bone's own space - while we move its own bones (a lick draws them along, and
    /// would go after itself; her pussy opened) with those on the hip as they were drawn before that. Not seen so yet: as they
    /// rest.</summary>
    internal static void MeasuredClitNow(Measured m) {
        if(m.Openings[0] is not { } place || m.Parts!.Clit is not { } clit || m.Outfit!.Clit is not { Length: > 0 } goesWith) return;
        var hip = m.Seen[m.Outfit.Hip[0]];
        if(!Matrix4x4.Decompose(hip, out _, out var turn, out var bone)) return;
        if(measuredClosed.Length < m.Seen.Length) measuredClosed = new Matrix4x4[m.Seen.Length];
        // (one frame more: a lick stopped at once is put back the frame after)
        var before = renderFrame - m.ClitMoved > 2 && Matrix4x4.Invert(hip, out var offHip) ? offHip : (Matrix4x4?)null;
        for(var i = 0; i < goesWith.Length; i++) {
            var (b, atRest) = goesWith[i];
            measuredClosed[b] = m.Seen[b];
            if(atRest is not { } rest) continue;
            if(before is { } undo && m.Seen[b] * undo is var now && float.IsFinite(now.M11 + now.M41)) m.ClitOnHip[i] = now;
            measuredClosed[b] = (m.ClitOnHip[i] ?? rest) * hip;
        }
        var at = Vector3.Transform(clit.At(measuredClosed).At - bone, Quaternion.Inverse(turn));
        if(float.IsFinite(at.X + at.Y + at.Z)) place.Clit = at;
    }

    /// <summary>Where a body's openings are. They go with the hip bone alone, as the spots do: the opening's own bones are moved
    /// by what goes in (HoleOpen.cs), and where that goes would follow them. (Measured again: as far off its rest as it was till now.)</summary>
    internal static OpeningPlace?[] MeasuredOpenings(MeasuredOutfit outfit, OpeningPlace?[] before) {
        var found = new OpeningPlace?[2];
        for(var which = 0; which < 2; which++)
            if(outfit.Rest[which] is { } at) found[which] = new(at.Rest, before[which] is { } was ? at.Rest + was.Now - was.Rest : at.Rest, at.Start, at.Canal, at.Into) { Clit = at.Clit };
        return found;
    }

    internal static Matrix4x4[] measuredClosed = Array.Empty<Matrix4x4>();   // (UI: MeasuredClosed's, and MeasuredClitNow's after it)

    /// <summary>(UI) its bones as drawn now, but the openings' as they'd be if we hadn't opened them (HoleOpen.cs) - into
    /// measuredClosed. False: none of them's as we left it.</summary>
    internal static unsafe bool MeasuredClosed(nint actor, Measured m) {
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0) return false;
        if(measuredClosed.Length < m.Seen.Length) measuredClosed = new Matrix4x4[m.Seen.Length];
        m.Seen.CopyTo(measuredClosed, 0);
        var body = HandBody(actor);
        var any = false;
        foreach(var holes in m.Outfit!.Holes)
            foreach(var k in holes) {
                var b = m.Outfit.Needs[k];
                var i = BoneIndex(body, pose, m.Body!.Bones[b].Name);
                if(!PosedBones.Shown(pose, i, out var start, out var result) || !Matrix4x4.Invert(BoneMatrix(result), out var undo)) continue;
                // (what Customize+ did to it since: kept)
                measuredClosed[b] = m.Seen[b] * undo * BoneMatrix(start);
                any = true;
            }
        return any;
        static Matrix4x4 BoneMatrix(in FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf t) =>
            ToMatrix(ToVector(t.Translation), new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W), ToVector(t.Scale));
    }

    /// <summary>The openings' places as drawn now, closed: Customize+ and the legs move their skin against the hip bone too.</summary>
    internal static void MeasuredOpeningsNow(Measured m, Matrix4x4[] bones) {
        for(var which = 0; which < 2; which++) {
            if(m.Openings[which] is not { } place || (which == 0 ? m.Parts!.Front : m.Parts!.Rear) is not { } opening ||
               !Matrix4x4.Decompose(bones[m.Outfit!.Hip[which]], out _, out var turn, out var bone)) continue;
            var undo = Quaternion.Inverse(turn);
            var at = Vector3.Transform(opening.Spot.At(bones).At - bone, undo);
            if(!float.IsFinite(at.X + at.Y + at.Z)) continue;
            if(Vector3.DistanceSquared(at, place.Now) > 1e-8f) place.Now = at;
            if(opening.Inner is { } inner) place.Canal = SafeNormal(Vector3.Transform(inner.At(bones).At - bone, undo) - at, place.Canal);
            place.Into = SafeNormal(Vector3.Transform(opening.Into(bones), undo), place.Into);
        }
    }

    /// <summary>Whether that's a bone's name - without making a string of it.</summary>
    internal static unsafe bool BoneNameIs(hkaPose* pose, int bone, string name) {
        var at = (byte*)((nint)pose->Skeleton->Bones[bone].Name.StringAndFlag & ~1);   // (the lowest bit's a flag)
        if(at == null) return false;
        for(var i = 0; i < name.Length; i++) if(at[i] != name[i]) return false;   // (its end is a 0: no further than that)
        return at[name.Length] == 0;
    }

    /// <summary>(The body view) how it's going with yours.</summary>
    internal static string MeasuredNote {
        get {
            if(!measuredTold.Wanted() || YourBody() is not (var me and not 0)) return string.Empty;
            if(!measured.TryGetValue(me, out var m)) return "You: not measured";
            var person = measuredCrowd?.Find(me);
            if(person?.Failure is { } failure) return $"You: couldn't be read: {failure}";
            if(m.Waited > MeasuredWait) return "You: waiting, bones not in sync";
            if(!m.Good || m.Shape is not { } shape) return person is { Measures: null } ? "You: being measured" : "You: not measured";
            return $"You: measured{(shape.Missing.Length == 0 ? string.Empty : ". " + string.Join(" ", shape.Missing))}";
        }
    }
}
