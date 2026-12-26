using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Hand signs: the hand that isn't holding the phone comes up between your face and the phone - toward its camera - and
// makes a sign (a finger heart, peace, ...), or flexes (a fist by the head, the bicep bulging). Each finger joint's way
// (and its roll) is kept in the hand's own frame - fingers / out of the palm / across - as made in Blender (the Hand
// Signs add-on exports them). Pairs are sent only which sign and where it's held; their plugin has the shapes.
public sealed partial class Plugin {
    // (each sign: for these joints in turn, the joint's way and its "across" way in the hand's frame - a right hand's)
    internal static readonly string[] SignJoints = {
        "j_oya_a", "j_oya_b", "j_hito_a", "j_hito_b", "iv_hito_c", "j_naka_a", "j_naka_b", "iv_naka_c",
        "j_kusu_a", "j_kusu_b", "iv_kusu_c", "j_ko_a", "j_ko_b", "iv_ko_c",
    };
    internal static readonly string[] SignKeys = { "heart", "ily", "peace", "ok", "middle", "l", "crossed", "fist" };
    internal static readonly string[] SignLabels = { "Heart", "Horns", "Peace", "OK", "Middle", "L", "Crossed", "Flex" };
    private const int FlexSign = 8;   // (1-based: the last - the fist by the head)

    private static readonly Dictionary<string, float[]> BuiltInSignShapes = new() {
        ["heart"] = new float[] { 0.8601f, 0.4501f, -0.24f, -0.1695f, -0.1931f, -0.9667f, 0.8026f, 0.2006f, 0.5618f, 0.5553f, 0.0908f, -0.8269f, 0.435f, 0.9f, -0.0211f, -0.0476f, -0.0005f, -0.999f, 0.0666f, 0.9977f, -0.0032f, -0.0474f, -0.0002f, -0.999f, -0.0728f, 0.9972f, 0.0035f, -0.0474f, -0.0001f, -0.999f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f },
        ["ily"] = new float[] { 0.3518f, 0.0503f, -0.9347f, -0.8018f, -0.5001f, -0.3279f, 0.4507f, -0.0501f, -0.8913f, -0.8088f, -0.4467f, -0.3831f, 0.998f, 0.038f, -0.0484f, -0.0485f, -0.001f, -0.999f, 0.998f, 0.038f, -0.0484f, -0.0485f, -0.001f, -0.999f, 0.998f, 0.038f, -0.0484f, -0.0485f, -0.001f, -0.999f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f, 0.9434f, 0.038f, 0.329f, 0.3293f, -0.001f, -0.9444f, 0.9434f, 0.038f, 0.329f, 0.3293f, -0.001f, -0.9444f, 0.9434f, 0.038f, 0.329f, 0.3293f, -0.001f, -0.9444f },
        ["peace"] = new float[] { 0.5514f, 0.7018f, 0.4511f, 0.337f, 0.3067f, -0.8904f, 0.2519f, 0.6046f, 0.7557f, 0.5002f, 0.5868f, -0.6371f, 0.9922f, 0.038f, -0.1179f, -0.1181f, -0.001f, -0.9932f, 0.9922f, 0.038f, -0.1179f, -0.1181f, -0.001f, -0.9932f, 0.9922f, 0.038f, -0.1179f, -0.1181f, -0.001f, -0.9932f, 0.9641f, 0.038f, 0.2624f, 0.2626f, -0.001f, -0.9651f, 0.9641f, 0.038f, 0.2624f, 0.2626f, -0.001f, -0.9651f, 0.9641f, 0.038f, 0.2624f, 0.2626f, -0.001f, -0.9651f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f },
        ["ok"] = new float[] { 0.7796f, 0.5498f, -0.2999f, -0.2191f, -0.2102f, -0.953f, 0.8575f, 0.5044f, -0.1009f, -0.0493f, -0.1159f, -0.9922f, 0.6768f, 0.7334f, 0.0619f, 0.0917f, -0.0008f, -0.9959f, -0.21f, 0.9774f, -0.0192f, 0.0921f, 0.0001f, -0.9959f, -0.7303f, 0.6796f, -0.0668f, 0.0919f, 0.0006f, -0.9959f, 0.9763f, 0.1767f, 0.1238f, 0.1258f, -0.001f, -0.9922f, 0.9424f, 0.3119f, 0.1195f, 0.126f, -0.001f, -0.9922f, 0.9185f, 0.3774f, 0.1165f, 0.126f, -0.001f, -0.9922f, 0.9474f, 0.2109f, 0.2402f, 0.2459f, -0.001f, -0.9695f, 0.8975f, 0.3774f, 0.2275f, 0.246f, -0.001f, -0.9694f, 0.8622f, 0.4567f, 0.2186f, 0.2461f, -0.0009f, -0.9694f, 0.8909f, 0.2449f, 0.3823f, 0.3945f, -0.001f, -0.919f, 0.8382f, 0.4095f, 0.3597f, 0.3947f, -0.001f, -0.919f, 0.8023f, 0.4875f, 0.3443f, 0.3948f, -0.0009f, -0.9189f },
        ["middle"] = new float[] { 0.5514f, 0.7018f, 0.4511f, 0.337f, 0.3067f, -0.8904f, 0.2519f, 0.6046f, 0.7557f, 0.5002f, 0.5868f, -0.6371f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f, 0.995f, 0.038f, 0.091f, 0.091f, -0.001f, -0.996f, 0.995f, 0.038f, 0.091f, 0.091f, -0.001f, -0.996f, 0.995f, 0.038f, 0.091f, 0.091f, -0.001f, -0.996f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f },
        ["l"] = new float[] { 0.1496f, 0.0499f, -0.9875f, -0.8176f, -0.5559f, -0.1513f, 0.2493f, -0.0499f, -0.9672f, -0.8479f, -0.4945f, -0.1924f, 0.9989f, 0.038f, 0.0214f, 0.0213f, -0.001f, -0.9999f, 0.9989f, 0.038f, 0.0214f, 0.0213f, -0.001f, -0.9999f, 0.9989f, 0.038f, 0.0214f, 0.0213f, -0.001f, -0.9999f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f },
        ["crossed"] = new float[] { 0.6084f, 0.7098f, 0.3549f, 0.2733f, 0.2318f, -0.9338f, 0.4534f, 0.6549f, 0.6046f, 0.4414f, 0.4238f, -0.7912f, 0.937f, 0.2953f, 0.186f, 0.1949f, -0.001f, -0.981f, 0.9082f, 0.3774f, 0.1802f, 0.195f, -0.001f, -0.981f, 0.9082f, 0.3774f, 0.1802f, 0.195f, -0.001f, -0.981f, 0.9552f, -0.0666f, -0.2879f, -0.2888f, -0.001f, -0.9575f, 0.9571f, 0.0206f, -0.2885f, -0.2888f, -0.001f, -0.9576f, 0.9571f, 0.0206f, -0.2885f, -0.2888f, -0.001f, -0.9576f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f },
        ["fist"] = new float[] { 0.4963f, 0.7444f, 0.4467f, 0.3093f, 0.3285f, -0.8927f, 0.1483f, 0.5934f, 0.7911f, 0.4826f, 0.6546f, -0.5823f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f, 0.1355f, 0.9906f, 0.0124f, 0.0921f, -0.0003f, -0.9959f, -0.9945f, 0.0492f, -0.091f, 0.0913f, 0.001f, -0.996f, -0.6106f, -0.7898f, -0.0558f, 0.0904f, 0.0007f, -0.9961f },
    };
    private Dictionary<string, float[]> signShapes = new(BuiltInSignShapes);

    internal int mySign;                                   // (0: none; 1..8 - SignKeys[n - 1])
    private readonly Dictionary<nint, float> signWeight = ByAddress.Map<float>();
    private readonly Dictionary<nint, float[]> signShown = ByAddress.Map<float[]>();      // (the fingers as drawn - eased toward the sign's)
    private readonly Dictionary<nint, int> signLastOf = ByAddress.Map<int>();         // (the sign drawn - held while it eases out)
    private readonly Dictionary<nint, SignPlace> signPlaceShown = ByAddress.Map<SignPlace>(); // (where it's held as drawn - eased)
    private readonly Dictionary<nint, int> signPlaceOf = ByAddress.Map<int>();

    private void ForgetSign(nint who) {
        selfieSignArms.Remove(who);
        signWeight.Remove(who); signShown.Remove(who); signLastOf.Remove(who); signPlaceShown.Remove(who); signPlaceOf.Remove(who);
    }

    internal static SignPlace SignDefault(int sign) => sign switch {
        1 => new SignPlace { Dist = 0.04f, Side = 0.219f, Up = -0.04f, Turn = -75f },                            // heart
        2 => new SignPlace { Dist = 0.046f, Side = 0.219f, Up = -0.04f },                                        // horns
        3 => new SignPlace { Dist = 0.046f, Side = 0.219f, Up = -0.04f },                                        // peace
        4 => new SignPlace { Dist = 0.046f, Side = 0.219f, Up = -0.04f, Turn = -51f, Tilt = -13f },              // ok
        5 => new SignPlace { Dist = .062f, Side = .16f, Up = -.052f, Turn = 180, Tilt = -8 },   // middle
        6 => new SignPlace { Dist = 0.023f, Side = 0.272f, Up = -0.04f },                                        // l
        7 => new SignPlace { Dist = 0.023f, Side = 0.206f, Up = -0.04f },                                        // crossed
        FlexSign => new SignPlace { Dist = 0.036f, Side = 0.64f, Up = 0.87f, Turn = 71f, Tilt = -6f, Bulge = 0.2f, UpperTwist = -42f, ForeTwist = -39f },
        _ => new SignPlace { Dist = 0.046f, Side = 0.219f, Up = -0.04f },
    };

    /// <summary>A sign you can make: the heart's only for the dev for now (it's being remade).</summary>
    internal bool SignOffered(int sign) => sign != 1 || IsDev();

    internal SignPlace MySignPlace(int sign) {
        if(sign < 1 || sign > SignKeys.Length) return SignDefault(1);
        if(!config.SignPlaces.TryGetValue(SignKeys[sign - 1], out var place)) config.SignPlaces[SignKeys[sign - 1]] = place = SignDefault(sign);
        return place;
    }

    /// <summary>The side the signs are made with: the hand not holding the phone.</summary>
    private int SignSideOf(nint actor) => 1 - PhoneSideOf(actor);

    /// <summary>Added to your state: the sign you're making and where it's held.</summary>
    private string SignState() {
        if(!phoneUp || mySign == 0) {
            var sign = phoneUp ? PhoneSignChoice() : characterSign;
            return config.Enabled && !FightActive && sign.Kind != Gesture.None && SelfActor() is { } me && SignAllowed(me.Address, sign.Kind)
                ? CharacterSignState(sign) + SignEditState(sign) + PointState(sign) : string.Empty;
        }
        var p = MySignPlace(mySign);
        var d = SignDefault(mySign);
        static bool Same(float a, float b) => MathF.Abs(a - b) < 1e-4f;
        // (where it's held only if not as it comes - pairs have the defaults themselves)
        if(mySign != 5 && Same(p.Dist, d.Dist) && Same(p.Side, d.Side) && Same(p.Up, d.Up) && Same(p.Turn, d.Turn) && Same(p.Tilt, d.Tilt) && Same(p.Bulge, d.Bulge)
           && Same(p.UpperTwist, d.UpperTwist) && Same(p.ForeTwist, d.ForeTwist))
            return FormattableString.Invariant($",\"sg\":[{mySign}]");
        return FormattableString.Invariant($",\"sg\":[{mySign},{p.Dist:0.###},{p.Side:0.###},{p.Up:0.###},{p.Turn:0.#},{p.Tilt:0.#},{p.Bulge:0.###},{p.UpperTwist:0.#},{p.ForeTwist:0.#}]");
    }

    private void ReceiveSign(RemotePlayer remote, System.Text.Json.JsonElement d) {
        remote.RaisedSign = ReadCharacterSign(d);
        remote.PointAim = remote.RaisedSign?.Kind == Gesture.Point ? ReadPoint(d) : null;
        ReceiveSignEdit(remote, d);
        remote.Sign = 0;
        if(!d.TryGetProperty("sg", out var a) || a.ValueKind != System.Text.Json.JsonValueKind.Array || a.GetArrayLength() < 1) return;
        var full = a.GetArrayLength() >= 7;
        float V(int i, float lo, float hi, float fallback) => (i == 0 || full) && a[i].NumSingle(out var v) && float.IsFinite(v) ? Math.Clamp(v, lo, hi) : fallback;
        var sign = (int)V(0, 0, SignKeys.Length, 0);
        if(sign < 1) return;
        var def = SignDefault(sign);
        remote.SignHeld = new SignPlace {
            Dist = V(1, -0.5f, 1.5f, def.Dist), Side = V(2, -1f, 1.5f, def.Side), Up = V(3, -1f, 1.5f, def.Up),
            Turn = V(4, -360f, 360f, def.Turn), Tilt = V(5, -180f, 180f, def.Tilt), Bulge = V(6, 0f, 1f, def.Bulge),
            UpperTwist = a.GetArrayLength() > 7 ? V(7, -180f, 180f, def.UpperTwist) : def.UpperTwist,
            ForeTwist = a.GetArrayLength() > 8 ? V(8, -180f, 180f, def.ForeTwist) : def.ForeTwist,
        };
        remote.Sign = sign;
    }

    /// <summary>Every frame after the phones, pose signs on the available hands.</summary>
    private unsafe void ApplySigns() {
        using var lent1 = Spare.List(out List<(nint Who, int Sign, SignPlace Place)> wanted);
        if(mySign != 0 && !SignOffered(mySign)) mySign = 0;
        if(SelfActor() is { } self && phoneUp && mySign != 0) wanted.Add((self.Address, mySign, MySignPlace(mySign)));
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && remote.PhoneUp && remote.Sign != 0 && remote.SignHeld != null && ObjectAlive(remote.Owner))
                wanted.Add((remote.Owner, remote.Sign, remote.SignHeld));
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
            var placeTo = last == target ? item.Place : SignDefault(last);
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
        var onPhone = actor == SelfActor()?.Address ? phoneUp : RemoteFor(actor)?.PhoneUp == true;
        if(onPhone && side == PhoneSideOf(actor)) return;
        var s = SideName[side];
        int upper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", s)), fore = BoneIndex(body, pose, Sided.Bone("j_ude_b_", s)), hand = BoneIndex(body, pose, Sided.Bone("j_te_", s));
        int chestIndex = BoneIndex(body, pose, "j_sebo_c"), headIndex = BoneIndex(body, pose, "j_kao");
        if(upper < 0 || fore < 0 || hand < 0 || headIndex < 0) return;
        if(raised != null && (HandsPosed(actor, hand) || HandsPosed(actor, fore))) return;
        var top = ArmTop(body, pose, side, upper);
        // (moved by its handle: the arm that goes with it - not a pair emote's, nor arms crossed one on the other. The upper
        // body helps a hand on its own, away from the face)
        var placed = raised is { Choice.Duo: null } && raised.Choice.Kind != Gesture.CrossedArms ? raised.Placed : null;
        var bodyHelps = placed != null && !onPhone && !PairedSign(raised!.Choice.Kind) && !SuggestiveSign(raised.Choice.Kind) && !AtFace(raised.Choice.Kind) &&
            UpperBodyFree(actor, body, pose, side);
        var bodyTurns = placed != null && (placed.Body > 0 || bodyHelps && placed.Share > 0);
        var bodyTurned = Quaternion.Identity;
        using var lent5 = Spare.Set(out HashSet<int> touched);
        using var lent6 = Spare.Map(out Dictionary<int, hkQsTransformf> starts);
        foreach(var index in Subtree(body, pose, top)) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var start = StartAfterHands(body, actor, index, *bone);
            // The phone has already moved the chest and both shoulders. Keep
            // that transform for the solve, but remember the unposed base.
            if(!onPhone) *bone = start;
            starts[index] = start;
        }
        if(bodyTurns) StartUpperBody(actor, body, pose, starts);
        if(done) {
            if(!onPhone) foreach(var index in starts.Keys) if(!HandsPosed(actor, index) && !Lowered(actor, index)) body.Last.Remove(index);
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
        var handLength = PalmNormal(body, pose, side, out _, out var fingersNow, out _) ? fingersNow.Length() : 0.08f;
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
                        if(kind == Gesture.CheekHook && faceWrites.TryGetValue(actor, out var saved) &&
                            saved.CornerFrame == renderFrame - 1 && saved.Corners[side] is { } corner) {
                            var measured = Vector3.Transform(corner, rest);
                            if(Vector3.DistanceSquared(measured, mouth) < .0064f * unit * unit)
                                where = measured + new Vector3(0, 0, .003f * unit);
                        }
                        var offset = new Vector3(outward * raised.Choice.Width, raised.Choice.Height, raised.Choice.Reach);
                        landmark = head + Vector3.Transform(where + offset * (.01f * handLength), face);
                        digit = ContactDigit(body, pose, raised, wrist, handLength);
                    }
                    if(raised.Choice.Kind == Gesture.LipTease && faceWrites.TryGetValue(actor, out var write) &&
                       write.LowerLipFrame == renderFrame - 1) {
                        var lower = Vector3.Transform(write.LowerLip, rest);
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
                   (actor == SelfActor()?.Address ? PointAim() : RemoteFor(actor)?.PointAim) is { } aim &&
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
            var edit = SignEditOf(actor, raised);
            var ours = actor == SelfActor()?.Address || CrowdOf(actor) != null;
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
                raised.Pair = new PairHand(Vector3.Transform(round, bodyWay), Vector3.Transform(spot - round, bodyWay), moving, Vector3.Transform(shoulder, bodyWay), length, .97f, comesWith.Turn);
            }
            if(placed != null) {
                var want = edit ?? SignEditData.None;
                EaseEdit(placed, want, (Vector3.Transform(spot - shoulder, bodyWay) + raised.Pair.Turned(want.Turn)) / MathF.Max(length, .001f));
                edit = placed.Shown;
                // (an elbow set by its own handle, before it went by itself: as it was left, till the hand's moved again)
                EaseShare(placed, Vector3.Distance(want.Elbow, comesWith.Elbow) > .02f ? 0 : MovedShare(placed.Shown, comesWith), bodyHelps);
            }
            if(edit is { } edited && !edited.Nothing) {
                // (a sign that touches - a fingertip on the lip: turned round that point, it stays on the lip)
                spot += Body(edited.Move * length + raised.Pair.Turned(edited.Turn));
                // (only as far as the arm reaches - the handle stays on the hand)
                var fromShoulder = spot - shoulder;
                var most = placed != null ? ReachMost(placed) : .97f;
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
            var arm = placed is { Share: > 0 } ? PlaceHand(placed, shoulder, spot, fingersWay, palmWay, heading, length, outward, ours) : null;
            var share = arm != null ? placed!.Share : 0;
            if(arm is { } goes && bodyTurns && placed!.Body > 0) bodyTurned = TurnUpperBody(actor, body, pose, heading, goes.Body * (placed.Body * weight), outward, starts, touched);
            raised.GizmoAt = spot;
            raised.GizmoHeading = heading;
            raised.GizmoLength = length;
            raised.GizmoFrame = renderFrame;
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
            if(arm is { } bends) pole = ElbowBetween(pole, bends.Elbow, spot - shoulder, share);
            elbowSwing = edit?.Swing ?? 0;
            // (the little it moves by itself: on top of where it's been put - the handle stays there, and so does what's kept)
            if(SignLoose(raised, onPhone, contact != null) is > 0 and var loose && length > .01f && Root(actor, out var standsAt, out var standsTurn, out var standsScale)) {
                var toTable = HandPlace.Arm / (length * MathF.Max(standsScale.Y, .05f));
                var middle = standsAt + Vector3.Transform((paired ? chest : shoulder) * standsScale, standsTurn);
                var (move, turned) = raised.Life.Step(Math.Clamp(lastDt, 0, .1f), loose * weight, (uint)(paired ? 40 : 40 + side) + (uint)raised.Choice.Kind * 16, SignEditOf(actor, raised) ?? SignEditData.None,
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
        var swung = PlaceArm(body, pose, side, wristGoes, fingersWay, palmWay, pole, elbowSwing, raised?.Put ?? PutArmOf(selfieSignArms, actor), touched);
        if(raised != null && onPhone && Read(pose, hand, out var solved, out _)) raised.GizmoAt = solved;
        if(raised != null) raised.Joints = ArmJointsOf(pose, upper, fore, hand, heading, swung);
        PoseSignFingers(body, pose, side, shape, touched);
        // the upper arm twisted round its own length as set - that bone alone (its skin): nothing below it moves. The
        // forearm's twist carries the hand round with it (fingers too) - the wrist stays where it is
        TwistBoneAlone(pose, upper, fore, place.UpperTwist * outward, touched);
        if(place.ForeTwist != 0 && Read(pose, fore, out var foreAt, out _) && Read(pose, hand, out var wristAt, out _) && (wristAt - foreAt).LengthSquared() > 1e-8f)
            RotateSubtree(body, pose, fore, foreAt, Degrees(Vector3.Normalize(wristAt - foreAt), Math.Clamp(place.ForeTwist, -180, 180) * outward), touched);
        // the flex: the bicep bulging (the upper arm's own bone grown round, not along - the elbow stays)
        if(sign == FlexSign && place.Bulge > 0) BulgeBone(pose, upper, fore, Math.Clamp(place.Bulge, 0, 1), touched);
        if(raised != null) {
            if(raised.Choice.Duo != null) { if(weight < .999f) BlendArm(pose, Subtree(body, pose, top), starts, touched, weight); }
            else if(raised.Rise.At < 1) BlendArmRise(pose, Subtree(body, pose, top), fore, hand, starts, touched, raised.Rise.At);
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
            RememberAfterHands(body, actor, index, start, *bone, touched.Contains(index));
        }
        // Keep subsequent controllers from undoing the sign.
        NotePlaced(actor, body, pose, top, touched, bodyTurns);
        if(raised != null) raised.Posed = true;
    }

    // Measure the knuckle and first phalanx on the current rig. The stock hand
    // ends at B, so the pad beyond it is estimated from the palm length.
    private unsafe Vector3? ContactDigit(Body body, hkaPose* pose, SignArm arm, Vector3 wrist, float palm) {
        if(palm < .001f || !HandFrame(body, pose, arm.Side, out var f, out var n, out var across)) return null;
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

    private static readonly Dictionary<int,float[]> CameraSignShapes = new() {
        [1] = GestureShape(Gesture.FingerHeart, 1), [2] = GestureShape(Gesture.Horns, 1),
        [3] = GestureShape(Gesture.Peace, 1), [4] = GestureShape(Gesture.Okay, 1),
        [5] = GestureShape(Gesture.MiddleFinger, 1), [6] = GestureShape(Gesture.Frame, 1),
        [7] = GestureShape(Gesture.CrossedFingers, 1), [8] = GestureShape(Gesture.FistPump, 1)
    };

    private (Vector3 Spot, Vector3 Fingers, Vector3 Palm) PhoneSignGoal(nint actor, Vector3 head,
        Quaternion heading, float side, float hand, SignPlace place) {
        var face = head + Vector3.Transform(new Vector3(0, .054f, .078f), heading);
        var lens = head + Vector3.Transform(SignCameraOffset(actor), heading);
        var way = SafeNormal(lens - face, Vector3.Transform(Vector3.UnitZ, heading));
        var vertical = Vector3.Transform(Vector3.UnitY, heading);
        float fov = 0;
        if(phoneUp && phoneCam == 0 && phonePivotKnown && SelfActor()?.Address == actor &&
            Root(actor, out var origin, out var rot, out var scale) &&
            CameraPosition(out var eye) && CameraOrbit(out var orbit, out _)) {
            var inv = Quaternion.Inverse(rot);
            lens = Vector3.Transform(eye - origin, inv) / scale;
            way = SafeNormal(Vector3.Transform(orbit, inv) / scale, way);
            vertical = Vector3.Transform(config.PhoneFlipCamera ? myPhoneUp : Vector3.UnitY, inv);
            fov = phoneFovNow;
        }
        var aspect = PhoneShotAspect;
        return CameraSignGoal(face, lens, way, vertical, side, hand, fov, place, MathF.Min(aspect, phoneAspect));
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
            if(!phoneUp) return new Vector3(0, 0, 0.6f);
            return phoneCam == 0 && myArmKnown && float.IsFinite(myLiveOffset.X) ? myLiveOffset : phoneOffset;
        }
        return RemoteFor(actor) is { PhoneUp: true } r && float.IsFinite(r.PhoneOffsetShown.X) ? r.PhoneOffsetShown : new Vector3(0, 0, 0.6f);
    }

    /// <summary>The fingers put the way a sign has them, in the hand's frame now.</summary>
    private unsafe void PoseSignFingers(Body body, hkaPose* pose, int side, float[] shape, HashSet<int> touched) {
        if(HandFrame(body, pose, side, out var f, out var n, out var sAxis)) PutFingers(body, pose, side, shape, f, n, sAxis, touched);
    }

    /// <summary>Each finger joint turned so it points (and rolls) the way the shape has it, in the hand's frame: the fingers' way
    /// (<paramref name="f"/>), the palm's (<paramref name="n"/>) and across.</summary>
    internal static unsafe void PutFingers(Body body, hkaPose* pose, int side, float[] shape, Vector3 f, Vector3 n, Vector3 sAxis, HashSet<int> touched) {
        if(shape.Length < SignJoints.Length * 6) return;
        var s = SideName[side];
        var mirror = side == 0 ? -1f : 1f;   // (the shapes are a right hand's)
        Vector3 InHand(float x, float y, float z) => SafeNormal(f * x + n * y + sAxis * z * mirror, f);
        // (the hand at rest: across the knuckles - each joint's roll is kept against it)
        int wristI = BoneIndex(body, pose, $"j_te_{s}"), indexI = BoneIndex(body, pose, $"j_hito_a_{s}"), littleI = BoneIndex(body, pose, $"j_ko_a_{s}");
        if(wristI < 0 || indexI < 0 || littleI < 0) return;
        var restAcross = RestTransform(pose, indexI).At - RestTransform(pose, littleI).At;
        for(var j = 0; j < SignJoints.Length; j++) {
            var name = SignJoints[j];
            var index = BoneIndex(body, pose, $"{name}_{s}");
            if(index < 0 || !Read(pose, index, out var at, out var turnNow)) continue;
            var rest = RestTransform(pose, index);
            var delta = Quaternion.Normalize(turnNow * Quaternion.Inverse(rest.Turn));
            // (its way: to the next joint - the last of a finger: on along the line it had at rest from the one before)
            var nextName = j + 1 < SignJoints.Length && SameFinger(name, SignJoints[j + 1]) ? SignJoints[j + 1] : null;
            Vector3 dirNow, restDir;
            var nextIndex = nextName != null ? BoneIndex(body, pose, $"{nextName}_{s}") : -1;
            if(nextIndex >= 0 && Read(pose, nextIndex, out var nextAt, out _)) {
                dirNow = nextAt - at;
                restDir = RestTransform(pose, nextIndex).At - rest.At;
            } else {
                var prevIndex = j > 0 && SameFinger(name, SignJoints[j - 1]) ? BoneIndex(body, pose, $"{SignJoints[j - 1]}_{s}") : -1;
                if(prevIndex < 0) continue;
                restDir = rest.At - RestTransform(pose, prevIndex).At;
                dirNow = Vector3.Transform(restDir, delta);
            }
            if(dirNow.LengthSquared() < 1e-12f || restDir.LengthSquared() < 1e-12f) continue;
            var restSide = restAcross - Vector3.Normalize(restDir) * Vector3.Dot(restAcross, Vector3.Normalize(restDir));
            var sideNow = Vector3.Transform(restSide, delta);
            var o = j * 6;
            var wantDir = InHand(shape[o], shape[o + 1], shape[o + 2]);
            var wantSide = InHand(shape[o + 3], shape[o + 4], shape[o + 5]);
            // (the way exact, the roll as near as it goes)
            RotateSubtree(body, pose, index, at, TurnFrame(sideNow, dirNow, wantSide, wantDir), touched);
        }
    }

    internal static bool SameFinger(string a, string b) => a[(a.IndexOf('_') + 1)..a.LastIndexOf('_')] == b[(b.IndexOf('_') + 1)..b.LastIndexOf('_')];

    /// <summary>A bone twisted round its own length (toward <paramref name="next"/>) - only it, its skin: what hangs
    /// off it stays exactly where it is.</summary>
    internal static unsafe void TwistBoneAlone(hkaPose* pose, int index, int next, float degrees, HashSet<int> touched) {
        if(degrees == 0 || !Read(pose, index, out var from, out _) || !Read(pose, next, out var to, out _)) return;
        var length = to - from;
        if(length.LengthSquared() < 1e-8f) return;
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return;
        var twist = Degrees(Vector3.Normalize(length), Math.Clamp(degrees, -180, 180));
        var rotation = Quaternion.Normalize(twist * new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W));
        bone->Rotation.X = rotation.X; bone->Rotation.Y = rotation.Y; bone->Rotation.Z = rotation.Z; bone->Rotation.W = rotation.W;
        touched.Add(index);
    }

    /// <summary>A bone grown round (its two short ways) - only it, its skin: what hangs off it stays put.</summary>
    internal static unsafe void BulgeBone(hkaPose* pose, int index, int next, float amount, HashSet<int> touched) {
        if(!Read(pose, index, out var from, out var turn) || !Read(pose, next, out var to, out _)) return;
        var length = SafeNormal(to - from, Vector3.UnitX);
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return;
        // (which of its own ways runs along it)
        float ax = MathF.Abs(Vector3.Dot(Vector3.Transform(Vector3.UnitX, turn), length));
        float ay = MathF.Abs(Vector3.Dot(Vector3.Transform(Vector3.UnitY, turn), length));
        float az = MathF.Abs(Vector3.Dot(Vector3.Transform(Vector3.UnitZ, turn), length));
        var round = 1 + amount;
        var along = 1 + amount * 0.1f;
        bone->Scale.X *= ax >= ay && ax >= az ? along : round;
        bone->Scale.Y *= ay > ax && ay >= az ? along : round;
        bone->Scale.Z *= az > ax && az > ay ? along : round;
        touched.Add(index);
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
