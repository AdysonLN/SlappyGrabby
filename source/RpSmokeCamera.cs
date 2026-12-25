using System;
using System.Numerics;
using GameControl = FFXIVClientStructs.FFXIV.Client.Game.Control.Control;
using SceneCameraManager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;

namespace GrabbySlappy;

// The camera a moment of smoke belongs to. The card draws it while the game's already on to the next moment: with the camera as
// it's then, whoever walks or runs left the glow on their cigarette a frame behind - ten centimetres, running.
public sealed partial class Plugin {
    private float smokeViewOff;                            // (how far the camera had gone on when it was last drawn: metres)
    private long smokeViewSaid;

    /// <summary>The camera's matrix as this moment's picture has it. Null: it can't be told - whatever's current when it's drawn.</summary>
    internal static unsafe Matrix4x4? SmokeView() {
        var control = GameControl.Instance();
        var manager = SceneCameraManager.Instance();
        if(control == null || manager == null || manager->CurrentCamera == null) return null;
        var camera = manager->CurrentCamera;
        return ViewFrom(control->ViewProjectionMatrix, (Vector3)((SceneObject*)camera)->Position, (Vector3)camera->LookAtVector);
    }

    internal static unsafe Matrix4x4? RpViewNow() { var control = GameControl.Instance(); return control == null ? null : control->ViewProjectionMatrix; }

    // (the smoke of everyone together: the screen covered so many times over, about - and no more. Bigger than 1440p: as many dots as there -
    // on a 4K screen the same smoke was four times the work it is at 1080p)
    private static float RpSmokeScreens = 8;
    internal static float RpSmokeScreensFor(Vector2 screen) => Math.Clamp(8 * (2560 * 1440) / MathF.Max(1, screen.X * screen.Y), 3, 8);
    private const float RpSmokeLeast = .2f, RpSmokeFade = .15f;   // (of the big ones, at least so many of them; each fading over so much of that)

    /// <summary>What smoke costs is how much of the screen it covers, one puff over another: near the camera a breath of it covers all
    /// of it dozens of times. Past what there's to be, the ones that cover most are fewer - and each of those that much thicker: as
    /// much smoke to see. Still too much, right in it: smaller as well. What isn't seen at all - off the screen, too near to be drawn -
    /// is left out. The small ones, a cigarette's thread, stay as they are. How many are left.</summary>
    internal static int RpSmokeFits(SmokePuff[] puffs, int count, Vector3 anchor, Matrix4x4 m) {
        float wide = new Vector3(m.M11, m.M21, m.M31).Length(), high = new Vector3(m.M12, m.M22, m.M32).Length();
        // (how high it is on the screen, half: 1 is all of it; how much of the screen it covers, at so much of its size)
        (float High, float Covers) On(in SmokePuff p, float size) {
            var at = Vector4.Transform(new Vector4(p.At + anchor, 1), m);
            if(!(at.W > .05f)) return (0, 0);
            var reach = p.Size * MathF.Max(1, p.Stretch) * size;
            float x = at.X / at.W, y = at.Y / at.W, w = reach * wide / at.W, h = reach * high / at.W;
            var across = MathF.Min(1, x + w) - MathF.Max(-1, x - w);
            var up = MathF.Min(1, y + h) - MathF.Max(-1, y - h);
            // (drawn out, it's that much narrower)
            return (h, across <= 0 || up <= 0 ? 0 : across * up / 4 / MathF.Max(1, p.Stretch));
        }
        var left = 0;
        float all = 0, biggest = 0, tallest = 0;
        for(var i = 0; i < count; i++) {
            ref var p = ref puffs[i];
            if(p.Hot > .5f) { puffs[left++] = p; continue; }
            var (tall, covers) = On(p, 1);
            if(covers <= 0) continue;
            all += covers;
            (biggest, tallest) = (MathF.Max(biggest, covers), MathF.Max(tallest, tall));
            puffs[left++] = p;
        }
        if(all <= RpSmokeScreens) return left;
        // (so much of the screen for each, on the whole: one that covers more is there that much less often)
        static float Share(float covers, float each) => covers <= each ? 1 : MathF.Max(RpSmokeLeast, each / covers);
        float low = 0, most = biggest;
        for(var step = 0; step < 14; step++) {
            var each = (low + most) / 2;
            var sum = 0f;
            for(var i = 0; i < left; i++) if(puffs[i].Hot <= .5f) { var covers = On(puffs[i], 1).Covers; sum += covers * MathF.Min(1, Share(covers, each) * (1 + RpSmokeFade)); }
            if(sum > RpSmokeScreens) most = each; else low = each;
        }
        // (which ones: by their own number, the same from frame to frame - fading out and in as it changes, never there and gone)
        static float There(in SmokePuff p, float share) {
            var turn = p.Own * .7548777f + p.Tile * .2137f;
            turn -= MathF.Floor(turn);
            return Math.Clamp((share * (1 + RpSmokeFade) - turn) / RpSmokeFade, 0, 1);
        }
        // (and what those left come to against what there was: a few of them, and the thickest of them gone, it was half as much smoke)
        float was = 0, now = 0;
        for(var i = 0; i < left; i++) {
            ref var p = ref puffs[i];
            if(p.Hot > .5f || On(p, 1).Covers is var covers && Share(covers, low) is var share && share >= 1) continue;
            was += covers * p.Thick;
            now += covers * p.Thick * There(p, share) / share;
        }
        var even = now > 0 ? Math.Clamp(was / now, .5f, 2.2f) : 1;
        var kept = 0;
        for(var i = 0; i < left; i++) {
            ref var p = ref puffs[i];
            if(p.Hot <= .5f && Share(On(p, 1).Covers, low) is < 1 and var share) {
                var there = There(p, share);
                if(there <= 0) continue;
                p.Thick *= even * there / MathF.Pow(share, 1.17f);
            }
            puffs[kept++] = p;
        }
        left = kept;
        all = 0;
        for(var i = 0; i < left; i++) if(puffs[i].Hot <= .5f) all += On(puffs[i], 1).Covers;
        var limit = RpSmokeScreens * 1.35f;
        if(all <= limit) return left;
        (low, most) = (0, tallest);
        for(var step = 0; step < 12; step++) {
            var to = (low + most) / 2;
            var sum = 0f;
            for(var i = 0; i < left && sum <= limit; i++) if(puffs[i].Hot <= .5f && On(puffs[i], 1).High is var tall) sum += On(puffs[i], MathF.Min(1, to / tall)).Covers;
            if(sum > limit) most = to; else low = to;
        }
        for(var i = 0; i < left; i++) if(puffs[i].Hot <= .5f && On(puffs[i], 1).High is var tall && tall > low) puffs[i].Size *= low / tall;
        return left;
    }

    /// <summary>A camera's matrix with its eye there, looking at that: its lens and all the rest as it was.</summary>
    internal static Matrix4x4? ViewFrom(Matrix4x4 m, Vector3 eye, Vector3 at) {
        Vector3 x = new(m.M11, m.M21, m.M31), y = new(m.M12, m.M22, m.M32), z = new(m.M13, m.M23, m.M33), w = new(m.M14, m.M24, m.M34);
        float wide = x.Length(), high = y.Length(), deep = w.Length();
        if(!(wide > 1e-3f) || !(high > 1e-3f) || MathF.Abs(deep - 1) > .01f) return null;
        var ahead = w / deep;
        if(ViewEye(m) is not { } was) return null;
        var look = at - eye;
        if(!float.IsFinite(eye.LengthSquared() + look.LengthSquared()) || look.LengthSquared() < 1e-6f || Vector3.Distance(eye, was) > 3) return null;
        look = Vector3.Normalize(look);
        if(Vector3.Dot(look, ahead) < .9f) return null;
        // (turned from the one way to the other: whichever way up it is, and mirrored or not, it stays)
        var by = FromTo(ahead, look);
        Vector3 x2 = Vector3.Transform(x, by), y2 = Vector3.Transform(y, by);
        // (level: a turn from one look to the next can leave a little roll)
        var flat = Vector3.Cross(Vector3.UnitY, look);
        if(flat.LengthSquared() > .01f && MathF.Abs(x.Y) < 1e-3f * wide) {
            flat = Vector3.Normalize(flat) * MathF.Sign(Vector3.Dot(flat, x2));
            (x2, y2) = (flat * wide, Vector3.Normalize(Vector3.Cross(look, flat)) * high);
            if(Vector3.Dot(y2, Vector3.Transform(y, by)) < 0) y2 = -y2;
        }
        float a = Vector3.Dot(z, ahead), b = m.M43 + Vector3.Dot(z, was);
        return new Matrix4x4(x2.X, y2.X, a * look.X, look.X, x2.Y, y2.Y, a * look.Y, look.Y, x2.Z, y2.Z, a * look.Z, look.Z,
            -Vector3.Dot(x2, eye), -Vector3.Dot(y2, eye), -a * Vector3.Dot(look, eye) + b, -Vector3.Dot(look, eye));
    }

    /// <summary>Where a camera's matrix has its eye.</summary>
    internal static Vector3? ViewEye(Matrix4x4 m) {
        // (the spot that's nowhere across, nowhere up and no way ahead)
        var turn = new Matrix4x4(m.M11, m.M12, m.M14, 0, m.M21, m.M22, m.M24, 0, m.M31, m.M32, m.M34, 0, 0, 0, 0, 1);
        if(!Matrix4x4.Invert(turn, out var back)) return null;
        var eye = Vector3.TransformNormal(-new Vector3(m.M41, m.M42, m.M44), back);
        return float.IsFinite(eye.LengthSquared()) ? eye : null;
    }

    /// <summary>(As it's drawn) how far the camera's got since: with the logging on, now and then.</summary>
    private void SmokeViewSeen(Matrix4x4? then, Matrix4x4 now) {
        if(!LoggingOn || then is not { } was || ViewEye(was) is not { } a || ViewEye(now) is not { } b) return;
        smokeViewOff = MathF.Max(smokeViewOff * .98f, Vector3.Distance(a, b));
        if(Environment.TickCount64 - smokeViewSaid < 5000) return;
        smokeViewSaid = Environment.TickCount64;
        Log.Warning($"[props] the camera was up to {smokeViewOff * 100:0.0} cm further on when the smoke was drawn");
    }
}
