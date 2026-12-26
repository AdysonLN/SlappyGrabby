using System;
using System.Numerics;

namespace GrabbySlappy;

// A swallow, on the neck: its bone tipped about the nape, so the front of the throat goes up and down again while the nape stays, and a
// little deeper as the mouthful goes past (RpGulp.cs says how much, when).
public sealed partial class Plugin {
    private void RpThroats() {
        if(rpScene is not { } scene || scene.Throats.Count == 0) return;
        foreach(var (who, throat) in scene.Throats) {
            if(throat.Rise + throat.Swell < .01f || !ObjectAlive((nint)who) || FarFromCamera((nint)who)) continue;
            if(mouthStates.TryGetValue((nint)who, out var busy) && busy.ThroatShown > .01f) continue;   // (something else in it)
            RpThroat((nint)who, throat);
        }
    }

    private unsafe void RpThroat(nint actor, RpGulp.Throat throat) {
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(actor);
        int neck = BoneIndex(body, pose, "j_kubi"), head = BoneIndex(body, pose, "j_kao");
        if(neck < 0 || head < 0 || !MouthStart(pose, neck, out var s) || !Read(pose, head, out var skull, out _)) return;
        var unit = KissUnit(body, pose, pose->Skeleton->ReferencePose.Length);
        if(!(unit > 0)) return;
        var turn = TurnOf(s);
        var at = ToVector(s.Translation);
        // (its own ways: up the neck, and ahead - as it's turned now)
        var ahead = Vector3.Transform(Vector3.Transform(Vector3.UnitZ, Quaternion.Inverse(RestTurn(pose, neck))), turn);
        var up = SafeNormal(skull - at, Vector3.UnitY);
        ahead = SafeNormal(ahead - up * Vector3.Dot(ahead, up), Vector3.UnitZ);
        const float thick = .077f;
        var (tip, wider, deeper) = RpGulp.Bone(throat, thick);
        var nape = at - ahead * (.5f * thick * unit);
        var by = Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(ahead, up)), tip);
        var r = s;
        var to = nape + Vector3.Transform(at - nape, by);
        var turned = Quaternion.Normalize(by * turn);
        (r.Translation.X, r.Translation.Y, r.Translation.Z) = (to.X, to.Y, to.Z);
        (r.Rotation.X, r.Rotation.Y, r.Rotation.Z, r.Rotation.W) = (turned.X, turned.Y, turned.Z, turned.W);
        // (thicker across, more so front to back: whichever of its axes those are)
        var back = Quaternion.Inverse(turn);
        Vector3 f = Vector3.Transform(ahead, back), l = Vector3.Transform(up, back);
        float Grow(float ownAhead, float ownUp) => ownUp * ownUp > .5f ? 1 : ownAhead * ownAhead > .5f ? deeper : wider;
        r.Scale.X *= Grow(f.X, l.X); r.Scale.Y *= Grow(f.Y, l.Y); r.Scale.Z *= Grow(f.Z, l.Z);
        MouthWrite(pose, neck, s, r);
    }
}
