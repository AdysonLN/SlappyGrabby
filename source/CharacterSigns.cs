using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private Window signsWindow = null!;
    // ID 13 is retired. Never interpret a sign from an older client as a new one.
    private enum Gesture {
        None, Wave, Peace, ThumbsUp, Horns, NumberOne, HighFive, Rock, FistPump, MiddleFinger, Heart, Diamond, Prayer,
        InAndOut = 14, MouthStroke, LipTease, LipV
    }
    private static readonly string[] GestureNames = ["None", "Wave", "Peace", "Thumbs up", "Horns", "Erm Actually", "High five", "Rock", "Fist pump",
        "Middle finger", "Heart", "Diamond", "Prayer", "", "In & out", "Mouth stroke", "Lip tease", "Lip V"];
    private static bool PairedSign(Gesture kind) => kind is Gesture.Heart or Gesture.Diamond or Gesture.Prayer or Gesture.InAndOut;
    private static bool SuggestiveSign(Gesture kind) => kind >= Gesture.InAndOut;
    private static bool SignAllowed(nint actor, Gesture kind) {
        if(!SuggestiveSign(kind)) return true;
        if(actor == 0 || LalaGuard(actor)) return false;
        var rig = DrawnRace(actor, out _);
        return rig is >= 101 and <= 1801 && rig % 100 == 1;
    }

    // Session pose, independent of the selfie hand. One immutable selection is
    // shared by the UI, sync and bone update. Sides: 1 left, 2 right, 3 both.
    private sealed record SignChoice(Gesture Kind = Gesture.None, int Sides = 2, bool Animate = true,
        float Height = 0, float Width = 0, float Reach = 0, float Tilt = 0, bool Face = true, bool Tongue = true) {
        public int ActiveSides => PairedSign(Kind) ? 3 : Sides;
    }
    private volatile SignChoice characterSign = new();

    private static string CharacterSignState(SignChoice s) => s.Kind == Gesture.None ? string.Empty :
        FormattableString.Invariant($",\"hsg\":[{(int)s.Kind},{s.ActiveSides},{(s.Animate ? 1 : 0)},{s.Height:0.#},{s.Width:0.#},{s.Reach:0.#},{s.Tilt:0.#}]") +
        (SuggestiveSign(s.Kind) && s.Face ? (s.Tongue ? ",\"hsgf\":3" : ",\"hsgf\":1") : "");

    private static SignChoice? ReadCharacterSign(JsonElement d) {
        if(!d.TryGetProperty("hsg", out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 7 ||
           !a[0].NumInt32(out var id) || id < 1 || id >= GestureNames.Length || GestureNames[id].Length == 0 ||
           !a[1].NumInt32(out var sides) || sides is < 1 or > 3 ||
           !a[2].NumInt32(out var motion) || motion is < 0 or > 1) return null;
        float Offset(int i, float limit) => a[i].NumSingle(out var v) && float.IsFinite(v) ? Math.Clamp(v, -limit, limit) : 0;
        // Old packets carry only the hand pose. Never add a face on their behalf.
        var face = SuggestiveSign((Gesture)id) && d.TryGetProperty("hsgf", out var flags) &&
            flags.NumInt32(out var value) && value is 1 or 3 ? value : 0;
        return new((Gesture)id, sides, motion == 1, Offset(3, 45), Offset(4, 30), Offset(5, 35), Offset(6, 55), face != 0, face == 3);
    }

    // Finger directions in the palm frame measured on the supplied Miqo'te
    // hand. Each angle is absolute, so the two-joint game hand and optional
    // third finger joints share the same knuckle and middle segment pose.
    private static float[] GestureShape(Gesture kind, int side) {
        var shape = new float[14 * 6];
        void Joint(int j, Vector3 dir, Vector3 across) {
            dir = Vector3.Normalize(dir);
            across = Vector3.Normalize(across - dir * Vector3.Dot(across, dir));
            var i = j * 6;
            shape[i] = dir.X; shape[i+1] = dir.Y; shape[i+2] = dir.Z;
            shape[i+3] = across.X; shape[i+4] = across.Y; shape[i+5] = across.Z;
        }
        void Finger(int start, float spread, float knuckle, float middle, float tip) {
            var a = spread * MathF.PI / 180;
            var ray = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            var across = new Vector3(ray.Z, 0, -ray.X);
            Vector3 Curl(float degrees) {
                var b = degrees * MathF.PI / 180;
                return MathF.Cos(b) * ray + MathF.Sin(b) * Vector3.UnitY;
            }
            Joint(start, Curl(knuckle), across);
            Joint(start + 1, Curl(middle), across);
            Joint(start + 2, Curl(tip), across);
        }
        // The stock mesh only weights A and B. Close the fist with those
        // joints alone, converging the knuckles slightly across the palm.
        void Fold(int start, float curl, float inward, float fold) {
            Vector3 Way(float degrees, float spread = 0) {
                var rad = degrees * MathF.PI / 180;
                return new(MathF.Cos(rad), MathF.Sin(rad), MathF.Sin(spread * MathF.PI / 180));
            }
            Joint(start, Way(curl, inward), -Vector3.UnitZ);
            Joint(start + 1, Way(fold), -Vector3.UnitZ);
            Joint(start + 2, Way(fold + 26), -Vector3.UnitZ);
        }
        Fold(2, 81, 7, 191);
        Fold(5, 85, 2.5f, 192);
        Fold(8, 89, -4, 194);
        Fold(11, 92, -9, 198);
        var thumb = new Vector3(.69f, .69f, .24f);
        var end = new Vector3(.31f, .09f, .95f);
        switch(kind) {
            case Gesture.Wave:
            case Gesture.HighFive:
                var spread = kind == Gesture.Wave ? .65f : 1f;
                Finger(2, -13 * spread, 3, 6, 9);
                Finger(5, -2 * spread, 1, 4, 6);
                Finger(8, 9 * spread, 4, 8, 12);
                Finger(11, 24 * spread, 8, 14, 19);
                thumb = new(.69f, .21f, -.7f);
                end = new(.79f, .06f, -.61f);
                break;
            case Gesture.Peace:
                Finger(2, -16, 1, 4, 6);
                Finger(5, 14, 0, 3, 7);
                thumb = new(.67f, .65f, .39f);
                break;
            case Gesture.Horns:
                Finger(2, -11, 1, 5, 9);
                Finger(11, 22, 4, 7, 11);
                break;
            case Gesture.NumberOne:
                Finger(2, -5, 0, 2, 5);
                break;
            case Gesture.Rock:
                Finger(11, 32, 4, 8, 13);
                thumb = new(.29f, .14f, -.95f);
                end = new(.24f, .03f, -.97f);
                break;
            case Gesture.ThumbsUp:
                thumb = new(.30f, .24f, -.93f);
                end = new(.12f, .03f, -.99f);
                break;
            case Gesture.MiddleFinger:
                // Leave the two knuckles beside the middle finger raised
                // while folding the fingertips back against the palm.
                Finger(2, -2, 72, 194, 217);
                Finger(5, -1, -4, 1, 6);
                Finger(8, 2, 74, 198, 219);
                Finger(11, 4, 87, 201, 220);
                thumb = new(.72f, .69f, .08f);
                end = new(.39f, .06f, .92f);
                break;
            case Gesture.Heart:
                Finger(2, 0, 43, 114, 132);
                Finger(5, 0, 45, 119, 134);
                Finger(8, 0, 48, 119, 136);
                Finger(11, 0, 49, 116, 137);
                Joint(0, new(.06f, .96f, .08f), -Vector3.UnitZ);
                Joint(1, new(.02f, .98f, .12f), -Vector3.UnitZ);
                return shape;
            case Gesture.Diamond:
                Finger(2, -3, 1, 3, 7);
                Finger(5, 5, 4, 9, 12);
                Finger(8, 13, 7, 12, 16);
                Finger(11, 22, 10, 15, 20);
                thumb = new(.14f, .12f, -.985f);
                end = new(.12f, .04f, -1);
                break;
            case Gesture.Prayer:
                // The palms slope from the thumb pad to the little finger.
                // Counter the wrist tilt so the finger pads lie flat together.
                Finger(2, 6, -3.25f, -16.25f, -16.25f);
                Finger(5, 2, -6.5f, -16, -16);
                Finger(8, -3.5f, -8.5f, -12.25f, -12.25f);
                Finger(11, -9.5f, -6, -13, -13);
                Joint(0, new(.96f, -.119f, -.22f), new(-.35f, -.28f, -.92f));
                Joint(1, new(.99f, -.134f, -.08f), new(-.35f, -.28f, -.92f));
                return shape;
            case Gesture.InAndOut when side == 0:
                // Bring the index pad to the thumb without closing the loop.
                Finger(2, 0, 40, 123, 142);
                Finger(5, 5, 4, 11, 16);
                Finger(8, 15, 9, 16, 24);
                Finger(11, 25, 16, 22, 30);
                Joint(0, new(.74f, .65f, .04f), new(.05f, 0, -1));
                Joint(1, new(.99f, .14f, .08f), new(.05f, 0, -1));
                return shape;
            case Gesture.InAndOut:
                Finger(2, 0, 0, 0, 0);
                break;
            case Gesture.MouthStroke:
                Finger(2, 0, 57, 149, 176);
                Finger(5, 0, 60, 152, 180);
                Finger(8, 0, 61, 154, 181);
                Finger(11, 0, 65, 161, 185);
                thumb = new(.71f, .69f, .08f);
                end = new(.6f, .02f, .8f);
                break;
            case Gesture.LipTease:
                Finger(2, -3, 4, 14, 19);
                Finger(5, 3, 39, 93, 113);
                Finger(8, 7, 52, 111, 130);
                Finger(11, 11, 61, 122, 141);
                thumb = new(.89f, .45f, -.09f);
                end = new(.85f, .43f, .31f);
                break;
            case Gesture.LipV:
                Finger(2, -18, 2, 5, 8);
                Finger(5, 18, 1, 4, 7);
                thumb = new(.71f, .58f, .39f);
                break;
        }
        // Rolling a thumb into opposition turns its nail toward the camera.
        var thumbAcross = thumb.Z < 0 ? new Vector3(-.84f, -.47f, -.42f) : new Vector3(.27f, .28f, -.92f);
        Joint(0, thumb, thumbAcross);
        Joint(1, end, thumbAcross);
        return shape;
    }

    // Targets are wrist offsets from the animated shoulder as fractions of
    // arm reach. +X goes out from the body on either side. +Z goes forward.
    private readonly record struct SignTarget(Vector3 Offset, float Tilt, float Turn, float Pitch, float Travel = 0);
    private static SignTarget GestureTarget(SignChoice s, float time) {
        // Short gestures separated by a quiet hold. The hand drifts only
        // a few millimetres between them. The chest supplies the larger motion.
        float Phrase(float cycle, float duration, float turns) {
            var t = time % cycle / duration;
            if(!s.Animate || t >= 1) return 0;
            var envelope = MathF.Sin(t * MathF.PI);
            return envelope * envelope * MathF.Sin(t * MathF.Tau * turns);
        }
        var wave = Phrase(5.8f, 2.45f, 2.15f);
        var sway = s.Animate ? .65f * MathF.Sin(time * 1.18f) + .35f * MathF.Sin(time * 1.93f) : 0f;
        var pump = Phrase(6.7f, 1.85f, 1.28f);
        if(SuggestiveSign(s.Kind)) {
            var rate = s.Kind switch { Gesture.InAndOut => .73f, Gesture.MouthStroke => .94f, Gesture.LipTease => .32f, _ => .21f };
            var travel = s.Animate ? MathF.Sin(time * MathF.Tau * rate + .38f * sway) : 0f;
            return new(new(s.Width * .01f, s.Height * .01f, s.Reach * .01f), s.Tilt, 0, 0, travel);
        }
        if(PairedSign(s.Kind)) {
            // Half-width in palm lengths, relative to the same chest centre
            // on both sides. A tilt rotates the whole sign around the X axis.
            SignTarget pair = s.Kind switch {
                Gesture.Heart => new(new(1.325f, -.11f, .65f), -30, -90, 0),
                Gesture.Diamond => new(new(1.395f, -.15f, .68f), -33.5f, 0, 0),
                Gesture.Prayer => new(new(.497f, -.18f, .54f), -16.5f, -99.5f, 0),
                _ => default
            };
            var half = pair.Offset.X + s.Width / 100f;
            var y = pair.Offset.Y + s.Height * .01f + .006f * sway;
            var z = Math.Clamp(pair.Offset.Z + s.Reach * .01f, .44f, .86f);
            // Stay inside the reach of both arms even with the sign raised.
            z = MathF.Min(z, MathF.Sqrt(.84f * .84f - y * y));
            return new(new(half, y, z), pair.Tilt, pair.Turn, Math.Clamp(s.Tilt, -35f, 35f));
        }
        SignTarget t = s.Kind switch {
            Gesture.Wave => new(new(.29f + .025f * wave, .27f, .32f), -9 + 12 * wave, -9, 3),
            Gesture.Peace => new(new(.115f, .18f, .38f), -10 + 1.4f * sway, -12, 4),
            Gesture.ThumbsUp => new(new(.11f, .045f, .72f), 1, -88, 78),
            Gesture.Horns => new(new(.24f, .39f, .34f), -12 + 1.8f * sway, -6, 5),
            Gesture.NumberOne => new(new(.26f, .24f, .38f), -7 + 1.5f * sway, -25, 4),
            Gesture.HighFive => new(new(.35f, .51f, .52f + .008f * sway), 4, -10, 5),
            Gesture.Rock => new(new(.22f, .105f, .43f), -20 + 6 * Phrase(5.1f, 2.1f, 1.8f), -20, 7),
            Gesture.FistPump => new(new(.28f, .50f + .11f * pump, .29f), -12, -43, 4),
            Gesture.MiddleFinger => new(new(.045f, .08f, .55f), -7 + .85f * sway, 173, 13 + 1.5f * sway),
            _ => default
        };
        var v = t.Offset + new Vector3(s.Width, s.Height, s.Reach) * .01f;
        v.X = MathF.Max(-.06f, v.X);
        v.Y += .006f * sway;
        v.Z = MathF.Max(.19f, v.Z);
        if(v.LengthSquared() > .96f * .96f) v = Vector3.Normalize(v) * .96f;
        return new(v, t.Tilt + s.Tilt, t.Turn, t.Pitch);
    }

    // Measure the contact point in the same palm frame as GestureShape.
    // Solve back to the wrist so changing the angle doesn't break contact.
    private static (Vector3 Wrist, Vector3 Fingers, Vector3 Palm, Vector3 Contact) CloseSignGoal(
        SignArm arm, float reach, float hand, Vector3 chest, Quaternion body, Vector3 lips, Quaternion head, bool lowerLip = false) {
        var place = arm.Place;
        var side = arm.Side == 0 ? 1f : -1f;
        var travel = arm.Travel;
        var kind = arm.Choice.Kind;
        Vector3 target, fingers, palm, contact;
        if(kind == Gesture.InAndOut) {
            // Both hands solve against one opening. The left thumb meets
            // the index, the right index travels along the opening's axis.
            var yaw = body * Degrees(Vector3.UnitY, -42 - .55f * place.Tilt);
            var axis = Vector3.Transform(Vector3.UnitX, yaw);
            var normal = Vector3.Transform(Vector3.UnitZ, yaw);
            var height = .14f + place.Up * .64f;
            var forward = .69f + place.Dist * .46f;
            target = chest + Vector3.Transform(new Vector3(.045f, height, forward) * reach, body);
            if(arm.Side == 0) {
                var ring = yaw * Degrees(Vector3.UnitX, 19);
                fingers = Vector3.Transform(Vector3.UnitY, ring);
                palm = Vector3.Transform(Vector3.UnitZ, ring);
                contact = new(1.01f, .385f, -.239f);
            } else {
                fingers = axis;
                palm = -normal;
                contact = new(1.83f - .37f * travel + place.Side, .04f, -.232f);
            }
        } else {
            // Follow the head and the same calibrated lip point as kissing.
            var tilt = Degrees(Vector3.UnitZ, -side * place.Tilt);
            var apart = arm.Choice.ActiveSides == 3 ? .94f : 0f;
            var offset = new Vector3(side * (apart + place.Side * 2), place.Up * 2, place.Dist * 2);
            if(kind == Gesture.MouthStroke) {
                var grip = head * tilt * Degrees(Vector3.UnitX, 22);
                fingers = Vector3.Transform(Vector3.UnitY, grip);
                palm = Vector3.Transform(-side * Vector3.UnitX, grip);
                contact = new(.89f, .32f, .10f);
                var along = Vector3.Transform(Vector3.UnitZ, grip);
                target = lips + (Vector3.Transform(offset, head) + along * (1.55f + .61f * travel)) * hand;
            } else {
                var v = kind == Gesture.LipV;
                var frame = head * tilt * Degrees(Vector3.UnitZ, side * (v ? 9 : 18)) * Degrees(Vector3.UnitX, v ? -13 : -23);
                fingers = Vector3.Transform(Vector3.UnitY, frame);
                palm = Vector3.Transform(-Vector3.UnitZ, frame);
                contact = v ? new(1.56f, .067f, -.12f) : new(1.98f, .18f, -.28f);
                offset += v ? new Vector3(0, .08f * travel, .35f)
                            : new Vector3(side * .065f, lowerLip ? 0f : -.082f, .119f + .004f * travel);
                target = lips + Vector3.Transform(offset * hand, head);
            }
        }
        var little = -side * Vector3.Cross(palm, fingers);
        var wrist = target - (contact.X * fingers + contact.Y * palm + contact.Z * little) * hand;
        return (wrist, fingers, palm, target);
    }

    // Keep the elbow below the raised fist and let the forearm carry the
    // inward tilt. Other signs keep their usual space beside the torso.
    private static Vector3 SignElbowPole(Gesture kind, float outward) {
        var width = kind == Gesture.MiddleFinger ? .24f : PairedSign(kind) ? 1f : .6f;
        return new(outward * width, -1, .14f);
    }

    // Rotate the collarbone in the chest frame. Keep the requested wrist
    // position fixed while solving from the new shoulder socket.
    private static Quaternion SignShoulder(float height, float forward, float outward, bool paired) {
        var lift = 31f * SmoothStep(Math.Clamp((height + .20f) / 1.08f, 0f, 1f));
        var reach = (paired ? 6f : 0f) + 10f * SmoothStep(Math.Clamp((forward - .25f) / .64f, 0f, 1f));
        return Degrees(Vector3.UnitY, -outward * reach) * Degrees(Vector3.UnitZ, outward * lift);
    }

    private sealed class SignArm(int side, SignChoice choice) {
        public readonly int Side = side;
        public readonly HandHold Wrist = new() { Side = side };
        public readonly float[] Shape = GestureShape(choice.Kind, side);
        public SignChoice Choice = choice;
        public readonly SignPlace Place = new();
        public float Pitch, Weight, Time, Travel;
        public float FaceWeight, TongueWeight;
        public bool Posed;
        // (where the wrist was put last, in the model's space, with the body's way round and the arm's length - for the
        // edit handle: SignEdit.cs)
        public Vector3 GizmoAt, GizmoElbow;
        public Quaternion GizmoHeading = Quaternion.Identity;
        public float GizmoLength;
        public int GizmoFrame = -100;

        public void Step(float dt, bool lowering) {
            var first = Weight == 0;
            Weight = Math.Clamp(Weight + dt * (lowering ? -3.4f : 2.35f), 0, 1);
            Posed = false;
            var face = SuggestiveSign(Choice.Kind) && Choice.Face && !lowering;
            FaceWeight = Math.Min(Weight, Math.Clamp(FaceWeight + dt * (face ? 3f : -3.4f), 0, 1));
            TongueWeight = Math.Min(FaceWeight, Math.Clamp(TongueWeight + dt * (face && Choice.Tongue ? 3f : -4f), 0, 1));
            Time += dt;
            var target = GestureTarget(Choice, Time);
            var k = first ? 1f : 1 - MathF.Exp(-dt * 20);
            Place.Side += (target.Offset.X - Place.Side) * k;
            Place.Up += (target.Offset.Y - Place.Up) * k;
            Place.Dist += (target.Offset.Z - Place.Dist) * k;
            Place.Turn = target.Turn;
            Place.Tilt += (target.Tilt - Place.Tilt) * k;
            Pitch += (target.Pitch - Pitch) * k;
            Travel += (target.Travel - Travel) * k;
        }
    }

    private readonly Dictionary<(nint Who, int Side), SignArm> signArms = new();
    private readonly List<(nint Who, int Side)> signArmKeys = new();

    private void ApplyCharacterSigns(List<nint> recorded, float dt) {
        var self = SelfActor()?.Address ?? 0;
        bool Busy(nint who, int side, RemotePlayer? remote) =>
            (who == self ? phoneUp || FightActive || hands[side] != null :
                remote?.PhoneUp == true || remote?.Fight.In == true || remote?.Hands[side] != null)
            || phoneWeight.ContainsKey(who) || signWeight.ContainsKey(who)
            || leashFistPosed.ContainsKey((who, side)) || carryWeight.ContainsKey(who)
            || carryPosed.Contains(who) || carryCarriers.Contains(who) || BalloonDangles(who);
        void Want(nint who, SignChoice? choice, RemotePlayer? remote) {
            if(who == 0 || choice == null || choice.Kind == Gesture.None || !ObjectAlive(who) || !SignAllowed(who, choice.Kind)) return;
            if(PairedSign(choice.Kind)) {
                // Wait for both arms to finish their previous gesture. Start
                // the new pose on the same frame so the two halves stay aligned.
                if(signArms.ContainsKey((who, 0)) != signArms.ContainsKey((who, 1))) return;
                for(var side = 0; side < 2; side++)
                    if(Busy(who, side, remote) || (signArms.TryGetValue((who, side), out var old) && old.Choice.Kind != choice.Kind))
                        return;
            }
            for(var side = 0; side < 2; side++)
                if((choice.ActiveSides & (1 << side)) != 0 && !signArms.ContainsKey((who, side)) && !Busy(who, side, remote))
                    signArms[(who, side)] = new SignArm(side, choice);
        }
        if(config.Enabled) {
            Want(self, characterSign, null);
            foreach(var r in remotes.Values) Want(r.Owner, r.RaisedSign, r);
        }
        if(signArms.Count == 0) return;
        signArmKeys.Clear();
        signArmKeys.AddRange(signArms.Keys);
        foreach(var key in signArmKeys) {
            var (who, side) = key;
            var mine = who == self;
            var remote = mine ? null : RemoteFor(who);
            if(!ObjectAlive(who)) { signArms.Remove(key); continue; }
            var arm = signArms[key];
            var request = mine ? characterSign : remote?.RaisedSign;
            // Another controller owns this hand. Don't ease over its writes.
            if(Busy(who, side, remote) || !SignAllowed(who, arm.Choice.Kind)) { signArms.Remove(key); continue; }
            var lowering = !config.Enabled || request == null || request.Kind != arm.Choice.Kind || (request.ActiveSides & (1 << side)) == 0 ||
                (PairedSign(arm.Choice.Kind) && (Busy(who, 1 - side, remote) || !signArms.ContainsKey((who, 1 - side))));
            if(!lowering) arm.Choice = request!;
            arm.Step(dt, lowering);
            var done = lowering && arm.Weight <= 0;
            // (a pair's, further than the hands are posed at all or off the screen: its arm not posed - it goes on rising /
            // lowering unseen, and is where it should be when they're back in sight. Never yours, nor anyone right by you)
            if(!mine && !done && FarFromCamera(who, HandsOffBeyond)) continue;
            PoseSign(who, 0, arm.Place, arm.Shape, SmoothStep(arm.Weight), done, arm);
            if(done) signArms.Remove(key);
            else if(!recorded.Contains(who)) recorded.Add(who);
        }
    }

    private sealed class SignsWindow : ZoomWindow {
        public override void PreDraw() => ImGui.PushStyleColor(ImGuiCol.ResizeGrip, Vector4.Zero);
        public override void PostDraw() => ImGui.PopStyleColor();
        public SignsWindow(Plugin plugin) : base(plugin, "Signs###GrabbySlappySigns",
            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse) { }

        protected override void DrawBody() {
            var s = plugin.characterSign;
            if(!plugin.mainConfig.Enabled) { ImGui.TextDisabled("Enable Slappy to select a sign."); return; }
            var kind = s.Kind;
            var sides = s.Sides;
            var animate = s.Animate;
            var face = s.Face;
            var tongue = s.Tongue;
            var height = s.Height;
            var width = s.Width;
            var reach = s.Reach;
            var tilt = s.Tilt;
            var gap = ImGui.GetStyle().ItemSpacing.X;
            var cell = ImGui.GetFontSize() * 11.6f;
            var full = cell*2+gap;
            if(IdleLookFor(plugin.mainConfig.IdleFace) is { } idle)
                ExpressionNotice(full, "Face active: " + idle.Style.Name, "Lowering your hands keeps the idle face.\nChoose None in Face to clear it.");
            PanelHeading(GestureNames[(int)kind],FontAwesomeIcon.HandPaper,full);
            ImGui.TextDisabled(plugin.phoneUp ? "Paused while the phone is up." : "Free hands only. Nearby pairs can see it.");
            if(UiToggle("Preserve Sign", ref plugin.mainConfig.PreserveSign)) plugin.Save();
            if(ImGui.IsItemHovered()) PluginTip.Text("Resume this sign when switching Slappy back on. Logging out or unloading always lowers your hands.");
            var paired = PairedSign(kind);
            ImGui.BeginDisabled(paired);
            var sideWidth = (full-2*gap)/3;
            if(PanelChoice("Left",sideWidth,!paired && sides == 1)) sides = 1;
            ImGui.SameLine();
            if(PanelChoice("Right",sideWidth,!paired && sides == 2)) sides = 2;
            ImGui.SameLine();
            if(PanelChoice("Both",sideWidth,paired || sides == 3)) sides = 3;
            ImGui.EndDisabled();
            if(paired && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("This sign uses both hands.");
            PanelHeading("One hand",FontAwesomeIcon.HandPointer,full);
            void Choice(int i) {
                var picked = kind == (Gesture)i;
                if(PanelChoice(GestureNames[i],cell,picked)) kind = picked ? Gesture.None : (Gesture)i;
            }
            for(var i = 1; i < (int)Gesture.Heart; i++) {
                if(i % 2 == 0) ImGui.SameLine();
                Choice(i);
            }
            ImGui.Spacing();
            PanelHeading("Two hands",FontAwesomeIcon.Hands,full);
            for(var i = (int)Gesture.Heart; i <= (int)Gesture.Prayer; i++) {
                if((i - (int)Gesture.Heart) % 2 == 1) ImGui.SameLine();
                Choice(i);
            }
            var showExpressions = SelfActor() is { } me && SignAllowed(me.Address, Gesture.InAndOut);
            if(showExpressions) {
                ImGui.Spacing();
                PanelHeading("Suggestive",FontAwesomeIcon.Smile,full);
                for(var i = (int)Gesture.InAndOut; i < GestureNames.Length; i++) {
                    if((i - (int)Gesture.InAndOut) % 2 == 1) ImGui.SameLine();
                    Choice(i);
                    if(ImGui.IsItemHovered()) PluginTip.Text((Gesture)i switch {
                        Gesture.InAndOut => "Both hands. The right index slides through a loop on the left.",
                        Gesture.MouthStroke => "A loose grip moving back and forth in front of the lips.",
                        Gesture.LipTease => "Rest a fingertip on the lower lip.",
                        _ => "Frame the lips with two fingers."
                    });
                }
            }
            if(paired != PairedSign(kind) || SuggestiveSign(s.Kind) != SuggestiveSign(kind))
                height = width = reach = tilt = 0;
            ImGui.Spacing();
            PanelHeading("Motion and expression",FontAwesomeIcon.SlidersH,full);
            UiToggle("Animate",ref animate);
            if(showExpressions) {
                ImGui.SameLine();
                UiToggle("Face##sign",ref face);
                if(ImGui.IsItemHovered()) PluginTip.Text("Match the expression to suggestive signs. Lower your hands to return to your idle face.");
                ImGui.SameLine();
                ImGui.BeginDisabled(!face);
                UiToggle("Tongue##sign",ref tongue);
                ImGui.EndDisabled();
                if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("Include tongue movement when the gesture has a matching expression.");
            }
            PanelHeading("Position",FontAwesomeIcon.ArrowsAlt,full);
            ImGui.BeginDisabled(kind == Gesture.None);
            UiToggle("Edit position##signedit",ref plugin.signEditOn);
            if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                PluginTip.Show("Position handles","Saved per gesture and hand.",("Move","Drag"),("Rotate","RMB + drag"),("Roll","Shift + RMB"),("Depth","Wheel"));
            if(plugin.signEditOn && kind != Gesture.None) {
                ImGui.SameLine();
                ImGui.TextDisabled(plugin.HasSignEdit(kind) ? "Custom" : "Default");
            }
            if(OptionsWindow.ToolButton("Reset position",FontAwesomeIcon.Redo,cell,PanelAccent,
                hint:"Restore both hand positions for this sign only.")) {
                height = width = reach = tilt = 0;
                plugin.ResetSignEdit(kind);
            }
            ImGui.SameLine();
            if(OptionsWindow.ToolButton("Lower hands",FontAwesomeIcon.HandPaper,cell,SettingsWindow.Coral)) {
                if(PairedSign(kind) || SuggestiveSign(kind)) height = width = reach = tilt = 0;
                kind = Gesture.None;
            }
            ImGui.EndDisabled();
            if(OptionsWindow.ToolButton("Restore defaults",FontAwesomeIcon.Undo,full,SettingsWindow.Soft,
                hint:"Lower hands and reset hand selection, motion and expression. Saved gesture positions are kept.")) {
                plugin.signEditOn = false;
                plugin.characterSign = new();
                if(plugin.mainConfig.PreserveSign) { plugin.mainConfig.PreserveSign = false; plugin.Save(); }
                return;
            }
            if(kind == Gesture.None) plugin.signEditOn = false;
            if(kind != s.Kind || sides != s.Sides || animate != s.Animate || face != s.Face || tongue != s.Tongue ||
                height != s.Height || width != s.Width || reach != s.Reach || tilt != s.Tilt)
                plugin.characterSign = new(kind, sides, animate, height, width, reach, tilt, face, tongue);
        }
    }
}
