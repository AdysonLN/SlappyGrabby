using System;
using System.Collections.Generic;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// The stringy drip (Cum settings: Stringy drip test): something thick hanging out of the hole - a bead at the opening
// that grows heavy, sags, and draws out into a string as its weight pulls on it: thinning in the middle, the blob at its
// end swinging as the body moves; long enough, it snaps - the end falls (to the floor, a puddle there - kept if it
// stays) and what's left springs back up to the opening to start again. A rope of nine points, the first held at the
// opening, drawn as two of the strands' tubes end to end; the falling piece a third. Yours - and a pair's tip after they came.
public sealed partial class Plugin {
    private static readonly nint StringDripSlot = 37;
    private const int StringPoints = 9;

    internal sealed class StringBit { public Vector3 At, Was; }

    private int stringSpot = -1;                  // (0 pussy, 1 anus - -1 off)
    internal bool stringLoop;
    private double stringLastAt, stringUntil;
    private float stringSeg, stringSnapAt, stringFloor = float.NaN, stringMass, stringFallFloor = float.NaN;
    private double stringFloorAt;
    private readonly StringBit[] stringRope = MakeStringBits(StringPoints);
    private readonly StringBit[] stringFall = MakeStringBits(5);
    private float stringFallSeg, stringFallMass;
    private bool stringFalling;
    private readonly Random stringRandom = new();
    private volatile int stringAsk = -1;

    internal static StringBit[] MakeStringBits(int n) { var a = new StringBit[n]; for(var i = 0; i < n; i++) a[i] = new StringBit(); return a; }

    internal bool StringDripOn => stringSpot >= 0;
    internal void StringDripStart(int spot) { stringActorAsk = 0; stringAsk = Math.Clamp(spot, 0, 2); }   // (2: your penis's tip)
    // (a pair's: after they came, not inside - their tip drips on your screen too, as yours does on theirs)
    private nint stringActor, stringActorAsk, remoteTipDripWho;
    internal double remoteTipDripAt = -1;
    internal void RemoteTipDripAfter(nint actor, double at) { remoteTipDripWho = actor; remoteTipDripAt = at; }
    internal double tipDripAt = -1;   // (after you come, not inside: the tip drips stringy - from then)
    /// <summary>A pair's hole drips stringy: shown on theirs (yours going: not).</summary>
    private void StringDripFor(nint actor, int spot) { if(actor != 0 && stringSpot < 0 && stringAsk == -1) { stringActorAsk = actor; stringAsk = Math.Clamp(spot, 0, 1); } }
    internal void StringDripStop() { stringLoop = false; stringAsk = -2; }

    /// <summary>(The bone update) the string a frame on and onto its stand-in.</summary>
    private unsafe void ApplyStringDrip() {
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(stringLastAt > 0 ? now - stringLastAt : 0, 0, 0.033);
        stringLastAt = now;
        if(tipDripAt > 0 && now >= tipDripAt) { tipDripAt = -1; if(stringSpot < 0 && stringAsk == -1) { stringActorAsk = 0; stringAsk = 2; } }
        if(remoteTipDripAt > 0 && now >= remoteTipDripAt) {
            remoteTipDripAt = -1;
            if(stringSpot < 0 && stringAsk == -1 && remoteTipDripWho != 0) { stringActorAsk = remoteTipDripWho; stringAsk = 2; }
        }
        var ask = stringAsk;
        if(ask == -2) { stringAsk = -1; stringSpot = -1; return; }
        if(ask >= 0) {
            stringAsk = -1;
            stringSpot = ask;
            stringActor = stringActorAsk;
            stringActorAsk = 0;
            stringUntil = now + (ask == 2 ? 30 + stringRandom.NextDouble() * 30 : 14);
            stringFloor = float.NaN;
            stringFalling = false;
            NewString(Vector3.Zero, true);
        }
        if(stringSpot < 0) return;
        if(stringLoop) stringUntil = now + 10;
        if(now > stringUntil && !stringFalling) { stringSpot = -1; return; }
        if(!config.Enabled || !CumOn || SelfActor() is not { } self) { stringSpot = -1; return; }
        // (whose: yours - or a pair's tip, shown here)
        if(stringActor == 0 ? SelfLalafell : !ObjectAlive(stringActor) || DrawnLalafell(stringActor)) { stringSpot = -1; return; }
        var me = stringActor != 0 ? stringActor : self.Address;
        Vector3 outward, mouth;
        if(stringSpot == 2) {
            // (the tip: hanging off it as it points)
            if(!PenisTipWorld(me, true, out var tipAt, out var tipDir, skinTip: true)) return;
            outward = SafeNormal(tipDir, -Vector3.UnitY);
            // (moved as set: along the shaft, up / down, left / right of it - cm)
            var tipUp = Root(me, out _, out var tipTurn, out _) ? Vector3.Transform(Vector3.UnitY, tipTurn) : Vector3.UnitY;
            tipUp = SafeNormal(tipUp - outward * Vector3.Dot(tipUp, outward), Vector3.UnitY);
            var tipSide = Vector3.Cross(outward, tipUp);
            // (moved as its owner set it - not known, right at the tip. Left as it comes on a measured body: just out of it)
            mouth = measuredTips.At(me, TipSettingsOf(me), out _) ? tipAt + outward * MeasuredTips.TipOut : TipSettingsOf(me) is { } tips ? tipAt + outward * (tips.DripAlong / 100f) + tipUp * (tips.DripUp / 100f) + tipSide * (tips.DripSide / 100f) : tipAt;
        } else {
            if((stringActor != 0 ? DpsHoleFor(me, stringSpot) : MyHole(stringSpot)) is not { Set: true } hole || !DpsHoleWorld(me, stringSpot, hole, out var opening, out var way)) return;
            outward = SafeNormal(-way, -Vector3.UnitY);
            mouth = opening + outward * 0.003f;
        }
        // (what it lands on, under the opening: looked at again every half second - you move, you get on the bed)
        var groundNow = Root(me, out var rootAt, out _, out _) ? rootAt.Y : mouth.Y - 1f;
        if(float.IsNaN(stringFloor)) {
            stringFloor = CumFloor(mouth, me);
            stringFloorAt = now;
            NewString(mouth, true);
        } else if(now - stringFloorAt > 0.5) {
            stringFloor = CumFloor(mouth, me);
            stringFloorAt = now;
        }
        if(dt > 0) {
            // the string: held at the opening, the rest hanging and swinging - drawing out as its weight pulls on it
            // (the further it's drawn, the faster - till it's long enough to snap)
            var stretch = stringSeg * (StringPoints - 1);
            stringSeg += dt * (0.0018f + 0.012f * stringMass * MathF.Min(1f, stretch / 0.03f + 0.25f)) / (StringPoints - 1);
            Verlet(stringRope, dt, 0.985f);
            stringRope[0].At = stringRope[0].Was = mouth;
            for(var pass = 0; pass < 8; pass++) {
                stringRope[0].At = mouth;
                for(var i = 0; i + 1 < StringPoints; i++) Tie(stringRope[i], stringRope[i + 1], stringSeg, i == 0);
            }
            // (hanging down to the bed / floor: it lies on it, not through it)
            for(var i = 1; i < StringPoints; i++)
                if(stringRope[i].At.Y < stringFloor + 0.001f) { stringRope[i].At.Y = stringFloor + 0.001f; stringRope[i].Was.Y = stringRope[i].At.Y; }
            // (it's heavy at its end: grown at the bead a little while it hangs)
            stringMass = MathF.Min(1.4f, stringMass + dt * 0.12f);
            if(stretch >= stringSnapAt) Snap(mouth);
            // the falling piece: down, still a string - to the floor, a puddle there
            if(stringFalling) {
                // (where the piece that snapped off lands: under where it is now)
                if(float.IsNaN(stringFallFloor)) stringFallFloor = CumFloor(stringFall[^1].At, me);
                Verlet(stringFall, dt, 0.995f);
                for(var pass = 0; pass < 4; pass++) for(var i = 0; i + 1 < stringFall.Length; i++) Tie(stringFall[i], stringFall[i + 1], stringFallSeg, false);
                var lowest = float.MaxValue;
                foreach(var b in stringFall) lowest = MathF.Min(lowest, b.At.Y);
                if(!float.IsNaN(stringFallFloor) && lowest <= stringFallFloor + 0.002f) {
                    var at = stringFall[^1].At;
                    StringPuddle(new Vector3(at.X, stringFallFloor + 0.0012f, at.Z), stringFallMass);
                    stringFalling = false;
                }
            }
        }
        DrawString(me, mouth);
    }

    /// <summary>A new bead at the opening (all the points there - the string's yet to draw out).</summary>
    private void NewString(Vector3 mouth, bool first) {
        stringSeg = 0.0012f;
        stringMass = first ? 0.35f : 0.15f;
        stringSnapAt = 0.035f + (float)stringRandom.NextDouble() * 0.06f;   // (3.5 to 9.5 cm before it snaps)
        foreach(var b in stringRope) b.At = b.Was = mouth;
    }

    /// <summary>Long enough: it snaps two thirds of the way down - the end falls on its own, the rest springs back up.</summary>
    private void Snap(Vector3 mouth) {
        var from = StringPoints - 5;
        for(var i = 0; i < 5; i++) { stringFall[i].At = stringRope[from + i].At; stringFall[i].Was = stringRope[from + i].Was; }
        stringFallSeg = stringSeg;
        stringFallMass = stringMass;
        stringFalling = true;
        stringFallFloor = float.NaN;
        // (what's left: back up to the opening - quick, as a stretched string does)
        var keep = stringRope[from].At;
        for(var i = from; i < StringPoints; i++) { stringRope[i].At = keep; stringRope[i].Was = keep + (mouth - keep) * 0.35f; }
        stringSeg *= 0.35f;
        stringMass = 0.15f;
        stringSnapAt = 0.035f + (float)stringRandom.NextDouble() * 0.06f;
        if(!stringLoop && clock.Elapsed.TotalSeconds > stringUntil - 5) stringUntil = clock.Elapsed.TotalSeconds + 2;
    }

    internal static void Verlet(StringBit[] bits, float dt, float keep) {
        var g = new Vector3(0, -9.8f * dt * dt, 0);
        foreach(var b in bits) {
            var moved = (b.At - b.Was) * keep;
            b.Was = b.At;
            b.At += moved + g;
        }
    }

    internal static void Tie(StringBit a, StringBit b, float length, bool aHeld) {
        var gap = b.At - a.At;
        var far = gap.Length();
        if(far < 1e-6f || far <= length) return;
        var fix = gap / far * (far - length);
        if(aHeld) b.At -= fix;
        else { a.At += fix * 0.5f; b.At -= fix * 0.5f; }
    }

    /// <summary>Where the falling end lands: a puddle - kept with the rest if it stays.</summary>
    private void StringPuddle(Vector3 at, float mass) => DripIntoPool(stringActor != 0 ? RemotePoolKey(stringActor, stringSpot) : stringSpot, at, 0.45f + 0.5f * mass, stringActor);   // (into the puddle under whoever's it is)

    /// <summary>The string as two tubes end to end (thick at the bead and the opening, thin where it's drawn out), the
    /// falling piece as a third.</summary>
    private unsafe void DrawString(nint me, Vector3 mouth) {
        WantLeashActor(me, StringDripSlot, CumLookOf(me));   // (whose it is: their colour)
        var actor = LeashActorOf(me, StringDripSlot);
        if(actor == 0) return;
        var pose = MinionPose(actor, out var skeleton);
        if(pose == null || skeleton == null) return;
        var ready = StandInChecked(me, StringDripSlot);
        if(((GameObjectStruct*)actor)->DrawObject is var shown && shown != null) {
            if(shown->IsVisible != ready) shown->IsVisible = ready;
            var model = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)shown;
            var fade = CumSolid;
            if(MathF.Abs(model->GetTransparency() - fade) > 0.005f) model->SetTransparency(fade);
        }
        PlaceStandIn(actor, skeleton, mouth, 3f);
        var root = skeleton->Transform;
        var standAt = (Vector3)root.Position;
        var toModel = Quaternion.Inverse(root.Rotation);
        var standScale = MathF.Max(root.Scale.Y, 0.01f);
        CameraPosition(out var camera);
        var thick = Math.Clamp(CumStyleOf(me).Thickness, 0.4f, 2.5f);   // (and their thickness)
        // (how thin the middle's drawn: the longer it is, the thinner - never to nothing)
        var drawn = MathF.Max(stringSeg * (StringPoints - 1), 0.001f);
        var thin = Math.Clamp(MathF.Sqrt(0.02f / (drawn + 0.02f)), 0.18f, 1f);
        float RopeWidth(int i) {
            var t = i / (float)(StringPoints - 1);
            var bead = 0.9f + 0.9f * stringMass;                          // (the blob at its end)
            var top = 0.9f;                                               // (at the opening)
            var middle = thin;
            var w = t < 0.5f ? top + (middle - top) * (t / 0.5f) : middle + (bead - middle) * MathF.Pow((t - 0.5f) / 0.5f, 2.2f);
            return w * thick;
        }
        void Tube(int tube, Func<int, Vector3> at, Func<int, float> width, int count) {
            for(var k = 0; k < StrandPoints; k++) {
                var bone = tube * 5 + k;
                if(count < 2) { PutTubeBone(pose, StrandBoneBase + bone, StrandModelSpacing, standAt, toModel, standScale, mouth, Quaternion.Identity, 0.0001f, k); continue; }
                var n = Math.Min(k, count - 1);
                var p = at(n);
                var along = SafeNormal(at(Math.Min(n + 1, count - 1)) - at(Math.Max(n - 1, 0)), -Vector3.UnitY);
                var up = camera - p;
                up -= along * Vector3.Dot(up, along);
                up = SafeNormal(up, Vector3.Cross(along, Vector3.UnitX));
                var across = Vector3.Cross(up, along);
                var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(across.X, across.Y, across.Z, 0, up.X, up.Y, up.Z, 0, along.X, along.Y, along.Z, 0, 0, 0, 0, 1));
                PutTubeBone(pose, StrandBoneBase + bone, StrandModelSpacing, standAt, toModel, standScale, p, turn, k < count ? MathF.Max(width(n), 0.0001f) : 0.0001f, k);
            }
        }
        Tube(0, i => stringRope[i].At, RopeWidth, 5);
        Tube(1, i => stringRope[4 + i].At, i => RopeWidth(4 + i), 5);
        if(stringFalling) Tube(2, i => stringFall[i].At, i => (0.5f + (0.9f + 0.9f * stringFallMass - 0.5f) * (i / 4f)) * thick, 5);
        else Tube(2, _ => mouth, _ => 0f, 0);
        for(var tube = 3; tube < StrandTubes; tube++) Tube(tube, _ => mouth, _ => 0f, 0);   // (the cum model's other tubes: folded away)
        FoldBlobs(pose, 0, standAt, toModel, standScale, mouth);   // (...and its blobs)
    }
}
