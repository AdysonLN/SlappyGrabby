using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Hand signs: the hand that isn't holding the phone comes up between your face and the phone - toward its camera - and
// makes a sign (a finger heart, peace, ...), or flexes (a fist by the head, the bicep bulging). Each finger joint's way
// (and its roll) is kept in the hand's own frame - fingers / out of the palm / across - as made in Blender (the Hand
// Signs add-on exports them). Pairs are sent only which sign and where it's held; their plugin has the shapes.
internal sealed partial class Signs(Settings config, SignSelection selection, PairEmotes pairEmotes, Fight fight, Holds holds, Scene scene,
    HandPoser handPoser, PlacedHands placedHands, Leaning leaning, Faces faces, PhoneFaces phoneFaces, PhoneCrowd phoneCrowd,
    PhoneCamera phoneCamera, PhoneShape phoneShape, Dictionary<string, RemotePlayer> remotes, Func<nint, RemotePlayer?> RemoteFor,
    Signs.Phone phone, Signs.AfterHands after, Signs.Edits edits, Func<nint, int, bool> leading, Func<nint, bool> BalloonDangles,
    float HandsOffBeyond, Dictionary<nint, PutArm> selfieSignArms) {
    internal readonly record struct View(int Camera, bool ArmKnown, Vector3 LiveOffset, Vector3 Offset, Vector3 Up, float Fov);
    internal sealed record Phone(Func<bool> Up, Func<nint, int> SideOf, Func<nint, bool> Lowering, Func<nint, bool> CrowdBusy, Func<View> ViewNow);
    internal sealed record AfterHands(Func<Body, nint, int, hkQsTransformf, hkQsTransformf> Start,
        Action<Body, nint, int, hkQsTransformf, hkQsTransformf, bool> Remember, Func<nint, int, bool> Lowered);
    internal sealed record Edits(Func<nint, SignArm, bool, SignEditData?> Of, Func<SignChoice, bool, SignArm?, SignArm?, string> State);

    private Dictionary<string, float[]> signShapes = new(BuiltInSignShapes);
    private readonly Dictionary<nint, float> signWeight = ByAddress.Map<float>();
    private readonly Dictionary<nint, float[]> signShown = ByAddress.Map<float[]>();      // (the fingers as drawn - eased toward the sign's)
    private readonly Dictionary<nint, int> signLastOf = ByAddress.Map<int>();         // (the sign drawn - held while it eases out)
    private readonly Dictionary<nint, SignPlace> signPlaceShown = ByAddress.Map<SignPlace>(); // (where it's held as drawn - eased)
    private readonly Dictionary<nint, int> signPlaceOf = ByAddress.Map<int>();

    private void ForgetSign(nint who) {
        selfieSignArms.Remove(who);
        signWeight.Remove(who); signShown.Remove(who); signLastOf.Remove(who); signPlaceShown.Remove(who); signPlaceOf.Remove(who);
    }

    private static readonly SignPlace[] defaults = Enumerable.Range(1, SignKeys.Length).Select(SignDefault).ToArray();

    private SignPlace PlaceForPose(int sign) {
        if(sign < 1 || sign > SignKeys.Length) return defaults[0];
        return config.SignPlaces.TryGetValue(SignKeys[sign - 1], out var place) ? place : defaults[sign - 1];
    }

    // The sliders change their copy before deciding whether to save it.
    internal SignPlace MySignPlace(int sign) => PlaceForPose(sign).Copy();

    internal void SetMySignPlace(int sign, SignPlace place) {
        if(sign >= 1 && sign <= SignKeys.Length) config.SignPlaces[SignKeys[sign - 1]] = place;
    }

    /// <summary>The side the signs are made with: the hand not holding the phone.</summary>
    private int SignSideOf(nint actor) => 1 - phone.SideOf(actor);

    /// <summary>Added to your state: the sign you're making and where it's held.</summary>
    internal string SignState() {
        var onPhone = phone.Up();
        if(!onPhone || selection.PhoneSign == 0) {
            var sign = onPhone ? phoneFaces.Sign : selection.Mine;
            if(!config.Enabled || fight.Active || sign.Kind == Gesture.None || SelfActor() is not { } me || !SignAllowed(me.Address, sign.Kind)) return string.Empty;
            var left = ArmForEdit(me.Address, 0, sign.Kind);
            var right = ArmForEdit(me.Address, 1, sign.Kind);
            return CharacterSignState(sign) + edits.State(sign, onPhone, left, right) + PointState(sign);
        }
        return PhoneSignState(selection.PhoneSign, PlaceForPose(selection.PhoneSign));
    }

    internal static void ReceiveSign(RemotePlayer remote, System.Text.Json.JsonElement d) {
        remote.Signs.RaisedSign = ReadCharacterSign(d);
        remote.Signs.PointAim = remote.Signs.RaisedSign?.Kind == Gesture.Point ? ReadPoint(d) : null;
        ReceiveSignEdit(remote, d);
        var said = ReadPhoneSign(d);
        if(said != null) remote.Signs.SignHeld = said.Value.Held;
        remote.Signs.Sign = said?.Sign ?? 0;
    }

    /// <summary>Every frame after the phones, pose signs on the available hands.</summary>
    internal unsafe void ApplySigns() {
        using var lent1 = Spare.List(out List<(nint Who, int Sign, SignPlace Place)> wanted);
        if(selection.PhoneSign != 0 && !selection.SignOffered(selection.PhoneSign)) selection.LowerPhoneSign();
        if(SelfActor() is { } self && phone.Up() && selection.PhoneSign != 0) wanted.Add((self.Address, selection.PhoneSign, PlaceForPose(selection.PhoneSign)));
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && remote.Phone.PhoneUp && remote.Signs.Sign != 0 && remote.Signs.SignHeld != null && ObjectAlive(remote.Owner))
                wanted.Add((remote.Owner, remote.Signs.Sign, remote.Signs.SignHeld));
        foreach(var (who, _, _) in wanted) if(!signWeight.ContainsKey(who)) signWeight[who] = 0;
        var dt = Math.Clamp(lastDt, 0, 0.1f);
        using var lent2 = Spare.List(out List<nint> recorded);
        using var lent3 = Spare.List(signWeight.Keys, out var now3);
        foreach(var who in now3) {
            if(!ObjectAlive(who)) { ForgetSign(who); continue; }
            var item = wanted.Find(w => w.Who == who);
            var target = item.Who != 0 ? item.Sign : 0;
            // (the sign drawn: another one's eased into - the fingers and where it's held; to / from the flex (the arm
            // somewhere else altogether) it's eased out first, then the new one in)
            var last = signLastOf.TryGetValue(who, out var l) ? l : 0;
            if(last == 0) last = target;
            var fading = target == 0 || last != target && (last == FlexSign || target == FlexSign);
            var w = Math.Clamp(signWeight[who] + (fading ? -dt : dt) / 0.25f, 0, 1);
            signWeight[who] = w;
            if(target != 0 && last != target && (!fading || w <= 0)) last = target;
            if(last == 0) { ForgetSign(who); continue; }
            signLastOf[who] = last;
            var key = SignKeys[last - 1];
            if(!signShapes.TryGetValue(key, out var shape)) shape = BuiltInSignShapes[key];
            if(ReferenceEquals(shape, BuiltInSignShapes[key]) && CameraSignShapes.TryGetValue(last, out var updated))
                shape = updated;
            var k = 1 - MathF.Exp(-dt * 12);
            if(!signShown.TryGetValue(who, out var shown) || shown.Length != shape.Length) signShown[who] = shown = (float[])shape.Clone();
            else for(var i = 0; i < shown.Length; i++) shown[i] += (shape[i] - shown[i]) * k;
            var placeTo = last == target ? item.Place : defaults[last - 1];
            if(!signPlaceShown.TryGetValue(who, out var place) || (signPlaceOf.TryGetValue(who, out var placeSign) && (placeSign == FlexSign) != (last == FlexSign)))
                signPlaceShown[who] = place = placeTo.Copy();
            else place.EaseTo(placeTo, k);
            signPlaceOf[who] = last;
            var done = w <= 0 && fading && target == 0;
            PoseSign(who, last, place, shown, SmoothStep(w), done);
            if(done) { ForgetSign(who); continue; }
            recorded.Add(who);
        }
        ApplyCharacterSigns(recorded, dt);
        foreach(var who in recorded) { RecordPre(who); Follow(who); }
    }

    /// <summary>One sign on one character: the arm up, the hand turned toward the camera, the fingers as the sign has them.</summary>
    private unsafe void PoseSign(nint actor, int sign, SignPlace place, float[] shape, float weight, bool done, SignArm? raised = null) {
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out _, out _, out _)) return;
        var body = HandBody(actor);
        var side = raised?.Side ?? SignSideOf(actor);
        if(!done && ArmBonesOf(body, pose, side) == null) return;
        var onPhone = actor == SelfActor()?.Address ? phone.Up() : RemoteFor(actor)?.Phone.PhoneUp == true;
        if(onPhone && side == phone.SideOf(actor)) return;
        var s = SideName[side];
        int upper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", s)), fore = BoneIndex(body, pose, Sided.Bone("j_ude_b_", s)), hand = BoneIndex(body, pose, Sided.Bone("j_te_", s));
        int chestIndex = BoneIndex(body, pose, "j_sebo_c"), headIndex = BoneIndex(body, pose, "j_kao");
        if(upper < 0 || fore < 0 || hand < 0 || headIndex < 0) return;
        if(raised != null && (scene.Posed.Has(actor, hand) || scene.Posed.Has(actor, fore))) return;
        var top = handPoser.ArmTop(body, pose, side, upper);
        // (moved by its handle: the arm that goes with it - not a pair emote's, nor arms crossed one on the other. The upper
        // body helps a hand on its own, away from the face)
        var placed = raised is { Choice.Duo: null } && raised.Choice.Kind != Gesture.CrossedArms ? raised.Placed : null;
        var bodyHelps = placed != null && !onPhone && !PairedSign(raised!.Choice.Kind) && !SuggestiveSign(raised.Choice.Kind) && !AtFace(raised.Choice.Kind) &&
            handPoser.UpperBodyFree(actor, body, pose, side);
        var bodyTurns = placed != null && (placed.Body > 0 || bodyHelps && placed.Share > 0);
        var bodyTurned = Quaternion.Identity;
        using var lent5 = Spare.Set(out HashSet<int> touched);
        using var lent6 = Spare.Map(out Dictionary<int, hkQsTransformf> starts);
        foreach(var index in Subtree(body, pose, top)) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var start = after.Start(body, actor, index, *bone);
            // The phone has already moved the chest and both shoulders. Keep
            // that transform for the solve, but remember the unposed base.
            if(!onPhone) *bone = start;
            starts[index] = start;
        }
        if(bodyTurns) handPoser.StartUpperBody(actor, body, pose, starts);
        if(done) {
            if(!onPhone) foreach(var index in starts.Keys) if(!scene.Posed.Has(actor, index) && !after.Lowered(actor, index)) body.Last.Remove(index);
            return;
        }
        var animated = Read(pose, upper, out var animUpper, out _) && Read(pose, hand, out var animHand, out _) ? animHand - animUpper : Vector3.Zero;
        // (the arm and hand from the skeleton's own rest, off the shoulder as animated - not the animation's twists)
        ResetToReference(body, pose, upper, touched);
        if(!Read(pose, headIndex, out var head, out _) || !Read(pose, upper, out var shoulder, out _)
           || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) return;
        // (the body's way round: the chest's, as animated)
        var heading = Quaternion.Identity;
        var chest = head;
        if(chestIndex >= 0 && Read(pose, chestIndex, out var chestAt, out var chestTurn)) {
            chest = chestAt;
            heading = Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTurn(pose, chestIndex)));
        }
        Vector3 Body(Vector3 v) => Vector3.Transform(v, heading);
        var outward = side == 0 ? 1f : -1f;   // (model +X: the character's left)
        var upperLength = Vector3.Distance(shoulder, elbow);
        var foreLength = Vector3.Distance(elbow, wrist);
        var handLength = handPoser.PalmNormal(body, pose, side, out _, out var fingersNow, out _) ? fingersNow.Length() : 0.08f;
        Vector3 spot, fingersWay, palmWay, pole;
        var elbowSwing = 0f;   // (by its handle: ElbowHandle.cs)
        if(raised != null) {
            // Anchor to the moving shoulder. Mirror the whole wrist frame,
            // including the thumb-up pose, when changing hands.
            var paired = PairedSign(raised.Choice.Kind);
            var length = upperLength + foreLength;
            Vector3? contact = null;   // (a sign that touches: where - the lips - an edit's turn goes round it)
            var height = place.Up;
            var forward = place.Dist;
            if(raised.Choice.Duo is { } duo && Root(actor, out var origin, out var rot, out var scale)) {
                var inv = Quaternion.Inverse(rot);
                var goal = duo.Goal(side);
                spot = Vector3.Transform(goal.Wrist-origin,inv)/scale;
                fingersWay = Vector3.Transform(goal.Fingers, inv);
                palmWay = Vector3.Transform(goal.Palm, inv);
            } else if(SuggestiveSign(raised.Choice.Kind) || AtFace(raised.Choice.Kind)) {
                var face = heading;
                var lips = head;
                Vector3? landmark = null, digit = null;
                var lowerLip = false;
                if((!paired || AtFace(raised.Choice.Kind)) && Read(pose, headIndex, out _, out var headTurn)) {
                    var rest = RestTurn(pose, headIndex);
                    face = Quaternion.Normalize(headTurn * Quaternion.Inverse(rest));
                    var unit = KissUnit(body, pose, pose->Skeleton->ReferencePose.Length);
                    var anchor = leaning.LipsOf(actor, pose, headIndex, rest, unit, measured: false);   // (the signs are made to the lips' joints)
                    var kind = raised.Choice.Kind;
                    if(kind is Gesture.Shush or Gesture.Salute or Gesture.Thinking or Gesture.CallMe or Gesture.CheekHook) {
                        // Face landmarks scale with the head, independently of the size of the hand.
                        var mouth = leaning.LipsBase(actor, pose, headIndex, rest, unit);
                        var both = raised.Choice.ActiveSides == 3;
                        var where = kind switch {
                            Gesture.CallMe => new Vector3(.086f * outward, .035f, .005f) * unit,
                            Gesture.Salute => mouth + new Vector3(.065f * outward, .074f, -.012f) * unit,
                            Gesture.Shush => mouth + new Vector3(both ? .012f * outward : 0, .011f, .009f) * unit,
                            Gesture.Thinking => mouth + new Vector3(.017f * outward, -.025f, .002f) * unit,
                            _ => mouth + new Vector3(.024f * outward, 0, -.002f) * unit
                        };
                        if(kind == Gesture.CheekHook && faces.Corner(actor, side) is { } corner) {
                            var measured = Vector3.Transform(corner, rest);
                            if(Vector3.DistanceSquared(measured, mouth) < .0064f * unit * unit)
                                where = measured + new Vector3(0, 0, .003f * unit);
                        }
                        var offset = new Vector3(outward * raised.Choice.Width, raised.Choice.Height, raised.Choice.Reach);
                        landmark = head + Vector3.Transform(where + offset * (.01f * handLength), face);
                        digit = ContactDigit(body, pose, raised, wrist, handLength);
                    }
                    if(raised.Choice.Kind == Gesture.LipTease && faces.LowerLip(actor) is { } lip) {
                        var lower = Vector3.Transform(lip, rest);
                        var baseline = leaning.LipsBase(actor, pose, headIndex, rest, unit);
                        // Keep the user's calibration and replace the fallback
                        // mouth-to-lip drop with the measured lip position.
                        if(Vector3.DistanceSquared(lower, baseline) < .035f * .035f * unit * unit) {
                            anchor += lower - baseline;
                            lowerLip = true;
                        }
                    }
                    lips += Vector3.Transform(anchor, face);
                }
                (spot, fingersWay, palmWay, contact) = AtFace(raised.Choice.Kind)
                    ? SocialContact(raised, handLength, lips, face, landmark, digit)
                    : CloseSignGoal(raised, length, handLength, chest, heading, lips, face, lowerLip);
                var local = Vector3.Transform(spot - shoulder, Quaternion.Inverse(heading)) / MathF.Max(length, .001f);
                height = local.Y;
                forward = local.Z;
            } else if(onPhone) {
                var forwardSign = raised.Pitch > 45;
                var relative = new SignPlace {
                    Side = (.29f + .2f * place.Side) * length,
                    Up = (.18f * place.Up - .14f) * length,
                    Dist = .085f * length,
                    Tilt = place.Tilt, Turn = place.Turn
                };
                (spot, fingersWay, palmWay) = PhoneSignGoal(actor, head, heading, outward, handLength, relative);
                // Preserve the wrist pitch of signs such as thumbs up and
                // finger guns, relative to the image instead of the torso.
                var untwisted = Vector3.Transform(palmWay, Degrees(fingersWay, -outward * place.Turn));
                var pitch = Degrees(SafeNormal(Vector3.Cross(fingersWay, untwisted), Vector3.UnitX), raised.Pitch);
                fingersWay = Vector3.Transform(fingersWay, pitch);
                palmWay = Vector3.Transform(palmWay, pitch);
                spot -= fingersWay * handLength * (forwardSign ? .95f : .6f);
                var offset = spot - shoulder;
                if(offset.Length() > .97f * length) spot = shoulder + Vector3.Normalize(offset) * (.97f * length);
            } else {
                if(raised.Choice.Kind == Gesture.CrossedArms) {
                    spot = chest + Body(new Vector3(-outward*.22f, -.13f+.05f*outward, .32f+.035f*outward)) * length;
                } else if(paired && raised.Choice.Kind < Gesture.Salute) {
                    var middle = chest + Body(new Vector3(0, .125f + place.Up, place.Dist)) * length;
                    spot = middle + Body(Vector3.UnitX) * (place.Side * outward * handLength);
                } else {
                    spot = shoulder + Body(new Vector3(outward * place.Side, place.Up, place.Dist)) * length;
                }
                var tilt = Degrees(Vector3.UnitZ, -outward * place.Tilt);
                var pitch = Degrees(Vector3.UnitX, raised.Pitch);
                var turn = Degrees(Vector3.UnitY, outward * place.Turn);
                var frame = paired ? pitch * tilt : tilt * pitch;
                fingersWay = Body(Vector3.Transform(Vector3.UnitY, frame));
                palmWay = Body(Vector3.Transform(Vector3.UnitZ, frame * turn));
                if(raised.Choice.Kind == Gesture.Point &&
                   (actor == SelfActor()?.Address ? PointAim() : RemoteFor(actor)?.Signs.PointAim) is { } aim &&
                   Root(actor, out var pos, out var orientation, out var size)) {
                    if(actor != SelfActor()?.Address) aim = raised.AimSeen(aim, Math.Clamp(lastDt, 0, .1f));
                    var direction = SafeNormal(Vector3.Transform(aim-pos,Quaternion.Inverse(orientation))/size - shoulder, fingersWay);
                    var align = FromTo(fingersWay,direction);
                    palmWay = Vector3.Transform(palmWay,align);
                    fingersWay = direction;
                    spot = shoulder + direction * (.89f * length);
                }
            }
            if(onPhone || raised.Choice.Duo != null || raised.Choice.Kind >= Gesture.Salute) {
                var offset = Vector3.Transform(spot-shoulder,Quaternion.Inverse(heading))/MathF.Max(.001f,length);
                height=offset.Y;
                forward=offset.Z;
            }
            // (the hand's edit - moved in the body's frame, turned round the wrist: SignEdit.cs)
            var edit = edits.Of(actor, raised, onPhone);
            var ours = actor == SelfActor()?.Address || phoneCrowd.Looks(actor);
            var bodyWay = Quaternion.Inverse(heading);
            var comesWith = UsualSignEdit(raised.Placed, raised.Choice.Kind, side, onPhone);
            if(raised.Choice.Duo == null) {
                // (a two-handed sign's own movement: turned with it)
                var moving = Vector3.Zero;
                if(paired && contact == null && raised.Choice.Animate && raised.Choice.Kind != Gesture.CrossedArms) {
                    var off = new Vector3(place.Side, place.Up, place.Dist) - GestureTarget(raised.Choice with { Animate = false }, 0).Offset;
                    moving = off with { X = off.X * outward * (raised.Choice.Kind < Gesture.Salute ? handLength : length), Y = off.Y * length, Z = off.Z * length };
                }
                var round = contact ?? spot;
                raised.BeforeEdit(new PairHand(Vector3.Transform(round, bodyWay), Vector3.Transform(spot - round, bodyWay), moving, Vector3.Transform(shoulder, bodyWay), length, .97f, comesWith.Turn));
            }
            if(placed != null) {
                var want = edit ?? SignEditData.None;
                placedHands.EaseEdit(placed, want, (Vector3.Transform(spot - shoulder, bodyWay) + raised.Pair.Turned(want.Turn)) / MathF.Max(length, .001f));
                edit = placed.Shown;
                // (an elbow set by its own handle, before it went by itself: as it was left, till the hand's moved again)
                placedHands.EaseShare(placed, Vector3.Distance(want.Elbow, comesWith.Elbow) > .02f ? 0 : PlacedHands.MovedShare(placed.Shown, comesWith), bodyHelps);
            }
            if(edit is { } edited && !edited.Nothing) {
                // (a sign that touches - a fingertip on the lip: turned round that point, it stays on the lip)
                spot += Body(edited.Move * length + raised.Pair.Turned(edited.Turn));
                // (only as far as the arm reaches - the handle stays on the hand)
                var fromShoulder = spot - shoulder;
                var most = placed != null ? PlacedHands.ReachMost(placed) : .97f;
                if(fromShoulder.Length() > length * most) spot = shoulder + Vector3.Normalize(fromShoulder) * length * most;
                var twist = Quaternion.Normalize(heading * edited.Turn * Quaternion.Inverse(heading));
                fingersWay = Vector3.Transform(fingersWay, twist);
                palmWay = Vector3.Transform(palmWay, twist);
                // (the collarbone lifted and brought round for where the hand is now - over the head, behind)
                var local = Vector3.Transform(spot - shoulder, Quaternion.Inverse(heading)) / MathF.Max(length, .001f);
                height = local.Y;
                forward = local.Z;
            }
            // (moved: where the elbow, the collarbone and the upper body go for a hand there - as much of it as it's moved)
            var arm = placed is { Share: > 0 } ? placedHands.PlaceHand(placed, shoulder, spot, fingersWay, palmWay, heading, length, outward, ours) : null;
            var share = arm != null ? placed!.Share : 0;
            if(arm is { } goes && bodyTurns && placed!.Body > 0) bodyTurned = handPoser.TurnUpperBody(actor, body, pose, heading, goes.Body * (placed.Body * weight), outward, starts, touched);
            raised.PlaceHandle(spot, heading, length);
            pole = Body(SignElbowPole(raised.Choice.Kind, outward));
            // (the elbow's edit: its pull moved - the arm swung round toward it)
            if(edit is { Elbow: var pull } && pull != Vector3.Zero)
                pole = SafeNormal(pole, Body(-Vector3.UnitY)) + Body(pull);
            if(top != upper && Read(pose, top, out var collar, out _)) {
                var swing = SignShoulder(height, forward, outward, paired);
                if(arm is { } lifts) swing = Quaternion.Slerp(swing, lifts.Collar, share);
                var frame = Quaternion.Normalize(bodyTurned * heading);
                RotateSubtree(body, pose, top, collar, frame * swing * Quaternion.Inverse(frame), touched);
            }
            if(Read(pose, upper, out var lifted, out _)) shoulder = lifted;
            if(arm is { } bends) pole = PlacedHands.ElbowBetween(pole, bends.Elbow, spot - shoulder, share);
            elbowSwing = edit?.Swing ?? 0;
            // (the little it moves by itself: on top of where it's been put - the handle stays there, and so does what's kept)
            if(SignLoose(raised, onPhone, contact != null) is > 0 and var loose && length > .01f && Root(actor, out var standsAt, out var standsTurn, out var standsScale)) {
                var toTable = HandPlace.Arm / (length * MathF.Max(standsScale.Y, .05f));
                var middle = standsAt + Vector3.Transform((paired ? chest : shoulder) * standsScale, standsTurn);
                var (move, turned) = raised.Life.Step(Math.Clamp(lastDt, 0, .1f), loose * weight, (uint)(paired ? 40 : 40 + side) + (uint)raised.Choice.Kind * 16, edits.Of(actor, raised, onPhone) ?? SignEditData.None,
                    middle * toTable, Quaternion.Normalize(standsTurn * heading), Vector3.Transform(animated, bodyWay) * (HandPlace.Arm / length), outward, paired, RpClock);
                spot += Body(move * length);
                var out_ = spot - shoulder;
                if(out_.Length() > .99f * length) spot = shoulder + Vector3.Normalize(out_) * (.99f * length);
                var by = Quaternion.Normalize(heading * turned * Quaternion.Inverse(heading));
                (fingersWay, palmWay) = (Vector3.Transform(fingersWay, by), Vector3.Transform(palmWay, by));
            }
        } else if(sign == FlexSign) {
            // the flex: the upper arm out to the side, the forearm straight up, the fist by the head - the palm toward it
            spot = shoulder + Body(new Vector3(outward * place.Side * upperLength, place.Up * foreLength, place.Dist));
            fingersWay = SafeNormal(Body(Vector3.Transform(Vector3.UnitY, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -outward * place.Tilt * MathF.PI / 180))), Vector3.UnitY);
            palmWay = SafeNormal(Body(new Vector3(-outward, 0, -0.35f)), -Vector3.UnitX * outward);
            palmWay = Vector3.Transform(palmWay, Quaternion.CreateFromAxisAngle(fingersWay, outward * place.Turn * MathF.PI / 180));   // (mirrored in the right hand)
            // Keep the bicep pose but let the fist turn partway with the lens.
            var toCamera = SafeNormal(Body(SignCameraOffset(actor) - new Vector3(0,.054f,.078f)), Body(Vector3.UnitZ));
            var follow = Quaternion.Slerp(Quaternion.Identity, FromTo(Body(Vector3.UnitZ), toCamera), .55f);
            spot = shoulder + Vector3.Transform(spot - shoulder, follow);
            fingersWay = Vector3.Transform(fingersWay, follow);
            palmWay = Vector3.Transform(palmWay, follow);
            pole = Body(new Vector3(outward * 1.5f, -1.5f, -0.4f));
        } else {
            (spot, fingersWay, palmWay) = PhoneSignGoal(actor, head, heading, outward, handLength, place);
            pole = Body(new Vector3(outward * .6f, -1, -.18f));
            if(top != upper && Read(pose, top, out var collar, out _)) {
                var rel = Vector3.Transform(spot - shoulder, Quaternion.Inverse(heading)) / MathF.Max(.001f, upperLength + foreLength);
                var swing = SignShoulder(rel.Y, rel.Z, outward, false);
                RotateSubtree(body, pose, top, collar, heading * swing * Quaternion.Inverse(heading), touched);
                if(Read(pose, upper, out var lifted, out _)) shoulder = lifted;
            }
        }
        // the wrist where the palm's middle lands on the spot, the arm reaching it, then the hand turned
        var wristGoes = raised != null ? spot : spot - fingersWay * handLength * 0.6f;
        var swung = handPoser.PlaceArm(body, pose, side, wristGoes, fingersWay, palmWay, pole, elbowSwing, raised?.Put ?? PutArmOf(selfieSignArms, actor), touched);
        if(raised != null) {
            Vector3? phoneWrist = onPhone && Read(pose, hand, out var solved, out _) ? solved : null;
            raised.Solved(ArmJointsOf(pose, upper, fore, hand, heading, swung), phoneWrist);
        }
        handPoser.PoseSignFingers(body, pose, side, shape, touched);
        // the upper arm twisted round its own length as set - that bone alone (its skin): nothing below it moves. The
        // forearm's twist carries the hand round with it (fingers too) - the wrist stays where it is
        TwistBoneAlone(pose, upper, fore, place.UpperTwist * outward, touched);
        if(place.ForeTwist != 0 && Read(pose, fore, out var foreAt, out _) && Read(pose, hand, out var wristAt, out _) && (wristAt - foreAt).LengthSquared() > 1e-8f)
            RotateSubtree(body, pose, fore, foreAt, Degrees(Vector3.Normalize(wristAt - foreAt), Math.Clamp(place.ForeTwist, -180, 180) * outward), touched);
        // the flex: the bicep bulging (the upper arm's own bone grown round, not along - the elbow stays)
        if(sign == FlexSign && place.Bulge > 0) BulgeBone(pose, upper, fore, Math.Clamp(place.Bulge, 0, 1), touched);
        if(raised != null) {
            if(raised.Choice.Duo != null) { if(weight < .999f) BlendArm(pose, Subtree(body, pose, top), starts, touched, weight); }
            else if(raised.Weight < 1) BlendArmRise(pose, Subtree(body, pose, top), fore, hand, starts, touched, raised.Weight);
        } else foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null || weight >= 0.999f || !touched.Contains(index)) continue;
            *bone = Blend(start, *bone, weight);
        }
        if(config.CancelArmChanges && BodyFor(actor).LocalDelta != null && CancelAfterUs(BodyFor(actor), body, pose, upper, hand, out _, fingers: false, share: weight))
            foreach(var index in Subtree(body, pose, upper)) touched.Add(index);
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            after.Remember(body, actor, index, start, *bone, touched.Contains(index));
        }
        // Keep subsequent controllers from undoing the sign.
        placedHands.NotePlaced(actor, body, pose, top, touched, bodyTurns);
        raised?.MarkPosed();
    }

    // Measure the knuckle and first phalanx on the current rig. The stock hand
    // ends at B, so the pad beyond it is estimated from the palm length.
    private unsafe Vector3? ContactDigit(Body body, hkaPose* pose, SignArm arm, Vector3 wrist, float palm) {
        if(palm < .001f || !handPoser.HandFrame(body, pose, arm.Side, out var f, out var n, out var across)) return null;
        var thumb = arm.Choice.Kind == Gesture.CallMe;
        var j = thumb ? 0 : 2;
        var side = SideName[arm.Side];
        if(!Read(pose, BoneIndex(body, pose, $"{SignJoints[j]}_{side}"), out var a, out _) ||
           !Read(pose, BoneIndex(body, pose, $"{SignJoints[j+1]}_{side}"), out var b, out _)) return null;
        var baseAt = (a - wrist) / palm;
        var root = new Vector3(Vector3.Dot(baseAt, f), Vector3.Dot(baseAt, n),
            Vector3.Dot(baseAt, across) * (arm.Side == 0 ? -1 : 1));
        Vector3 Ray(int joint) => new(arm.Shape[6*joint], arm.Shape[6*joint+1], arm.Shape[6*joint+2]);
        var first = Vector3.Distance(a,b) / palm;
        if(first is < .12f or > .95f || !float.IsFinite(first + root.LengthSquared())) return null;
        var tip = root + first * Ray(j) + (thumb ? .39f : .52f) * Ray(j+1);
        if(!thumb && arm.Choice.Kind == Gesture.CheekHook &&
            Read(pose, BoneIndex(body, pose, $"iv_hito_c_{side}"), out var c, out _)) {
            var last = .52f - Math.Clamp(Vector3.Distance(b,c) / palm, 0, .52f);
            tip += last * (Ray(j+2) - Ray(j+1));
        }
        return tip;
    }

    private (Vector3 Spot, Vector3 Fingers, Vector3 Palm) PhoneSignGoal(nint actor, Vector3 head,
        Quaternion heading, float side, float hand, SignPlace place) {
        var face = head + Vector3.Transform(new Vector3(0, .054f, .078f), heading);
        var lens = head + Vector3.Transform(SignCameraOffset(actor), heading);
        var way = SafeNormal(lens - face, Vector3.Transform(Vector3.UnitZ, heading));
        var vertical = Vector3.Transform(Vector3.UnitY, heading);
        float fov = 0;
        var view = phone.ViewNow();
        if(phone.Up() && view.Camera == 0 && phoneCamera.OnPhone && SelfActor()?.Address == actor &&
            Root(actor, out var origin, out var rot, out var scale) &&
            CameraPosition(out var eye) && CameraOrbit(out var orbit, out _)) {
            var inv = Quaternion.Inverse(rot);
            lens = Vector3.Transform(eye - origin, inv) / scale;
            way = SafeNormal(Vector3.Transform(orbit, inv) / scale, way);
            vertical = Vector3.Transform(config.PhoneFlipCamera ? view.Up : Vector3.UnitY, inv);
            fov = view.Fov;
        }
        return CameraSignGoal(face, lens, way, vertical, side, hand, fov, place, MathF.Min(phoneShape.Aspect, phoneShape.Screen));
    }

    internal static (Vector3 Spot, Vector3 Fingers, Vector3 Palm) CameraSignGoal(Vector3 face, Vector3 lens,
        Vector3 way, Vector3 vertical, float side, float hand, float fov, SignPlace place, float aspect = 16f / 9) {
        var (right, up) = PhoneAxes(-way, vertical);
        var depth = MathF.Max(.08f, Vector3.Dot(lens - face, way));
        var forward = MathF.Min(place.Dist, depth * .32f);
        var lateral = place.Side;
        var lift = place.Up;
        if(fov > 0) {
            var half = (depth - forward) * MathF.Tan(.5f * fov);
            // Reserve room for the knuckles in the active crop. Use the
            // lens centre for the clamp so panning doesn't lose the sign.
            var halfWidth = half * aspect;
            var margin = MathF.Max(.55f * halfWidth, halfWidth - .7f * hand);
            var pan = Vector3.Dot(face - lens, right) * side;
            lateral = Math.Clamp(lateral + pan, -margin, margin) - pan;
            lift = Math.Clamp(lift, -half * .65f, MathF.Max(0, half - hand * 1.55f));
        }
        var spot = face + way * forward + right * (side * lateral) + up * lift;
        var fingers = Vector3.Transform(up, Degrees(way, -side * place.Tilt));
        var toLens = lens - spot;
        var palm = SafeNormal(toLens - fingers * Vector3.Dot(toLens, fingers), way);
        palm = Vector3.Transform(palm, Degrees(fingers, side * place.Turn));
        return (spot, fingers, palm);
    }

    /// <summary>Where the camera the sign's shown to is, from the head (the body's frame): the phone - yours as it is
    /// held, a pair's as sent. No phone: straight out in front.</summary>
    private Vector3 SignCameraOffset(nint actor) {
        if(SelfActor() is { } me && me.Address == actor) {
            if(!phone.Up()) return new Vector3(0, 0, 0.6f);
            var view = phone.ViewNow();
            return view.Camera == 0 && view.ArmKnown && float.IsFinite(view.LiveOffset.X) ? view.LiveOffset : view.Offset;
        }
        return RemoteFor(actor) is { Phone.PhoneUp: true } r && float.IsFinite(r.Phone.PhoneOffsetShown.X) ? r.Phone.PhoneOffsetShown : new Vector3(0, 0, 0.6f);
    }

    /// <summary>Signs from a Blender export (the Hand Signs add-on's JSON) - only on your screen till they're built in.</summary>
    internal string LoadSignShapes(string path) {
        try {
            using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(path));
            if(!doc.RootElement.TryGetProperty("signs", out var signs)) return "No \"signs\" in it.";
            var got = new Dictionary<string, float[]>(BuiltInSignShapes);
            var count = 0;
            foreach(var sign in signs.EnumerateObject()) {
                if(Array.IndexOf(SignKeys, sign.Name) < 0) continue;
                var values = new float[SignJoints.Length * 6];
                var ok = true;
                for(var j = 0; j < SignJoints.Length && ok; j++) {
                    if(!sign.Value.TryGetProperty(SignJoints[j], out var v) || v.GetArrayLength() != 6) { ok = false; break; }
                    for(var i = 0; i < 6; i++) values[j * 6 + i] = v[i].NumSingle(out var x) && float.IsFinite(x) ? x : 0;
                }
                if(ok) { got[sign.Name] = values; count++; }
            }
            signShapes = got;
            return $"{count} sign(s) loaded.";
        } catch(Exception e) {
            return "Couldn't read it: " + e.Message;
        }
    }

    internal void BuiltInSigns() => signShapes = new Dictionary<string, float[]>(BuiltInSignShapes);

    /// <summary>How much of the sway of a hand held up (HandLife.cs) a sign has: none that touches something - a finger on the lips, a hand in a pair's, arms crossed.</summary>
    internal static float SignLoose(SignArm arm, bool onPhone, bool touches) =>
        onPhone || touches || arm.Choice.Duo != null || arm.Choice.Kind == Gesture.CrossedArms || SuggestiveSign(arm.Choice.Kind) || AtFace(arm.Choice.Kind) ? 0 :
        (PairedSign(arm.Choice.Kind) ? .7f : 1) * (arm.Choice.Animate ? .5f : 1);
}

internal sealed unsafe partial class HandPoser {
    /// <summary>The fingers put the way a sign has them, in the hand's frame now.</summary>
    internal void PoseSignFingers(Body body, PoseView pose, int side, float[] shape, HashSet<int> touched) {
        if(HandFrame(body, pose, side, out var f, out var n, out var sAxis)) PutFingers(body, pose, side, shape, f, n, sAxis, touched);
    }
}

/// <summary>Where a sign's held (the flex: Side - out along the upper arm, Up - up along the forearm, Dist - forward).</summary>
public sealed class SignPlace {
    public float Dist, Side, Up, Turn, Tilt, Bulge;
    public float UpperTwist, ForeTwist;   // (the upper arm twisted round its length alone; the forearm's carries the hand)
    public SignPlace Copy() => (SignPlace)MemberwiseClone();
    public void EaseTo(SignPlace to, float k) {
        Dist += (to.Dist - Dist) * k; Side += (to.Side - Side) * k; Up += (to.Up - Up) * k;
        Turn += (to.Turn - Turn) * k; Tilt += (to.Tilt - Tilt) * k; Bulge += (to.Bulge - Bulge) * k;
        UpperTwist += (to.UpperTwist - UpperTwist) * k; ForeTwist += (to.ForeTwist - ForeTwist) * k;
    }
}
