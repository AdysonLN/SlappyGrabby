#nullable disable
using System;
using System.Numerics;
using Ape.Posing;
using SlappyProps;

namespace SlappyProps
{
    // A bag and a shoulder: worn on it with both hands free, or held over it, down their back.
    public sealed partial class PropScene
    {
        internal const int PursePoses=4,OverShoulder=2,OnStrap=3;
        /// <summary>How many ways there are to have that bag. (A flat one's only got a loop for the wrist: none over the shoulder.)</summary>
        internal static int BagPoses(PropRig r)=>Slings(r)?PursePoses:r.Lugs.Length==1?OverShoulder:OnStrap;
        /// <summary>What can be worn: a towel, a bag whose strap goes round a shoulder with the arm through it.</summary>
        internal static bool Slings(PropRig r)=>r.Kind=="towel"||r.Kind=="purse"&&r.Lugs.Length==2&&r.Strap.Length==4&&r.Strap[1]>=.45f;

        static readonly ArmSample BagDown=ArmSample.Of(new(.15f,-.985f,-.02f),new(.09f,-.985f,.11f),new(.05f,-.99f,.10f),new(-.985f,-.04f,.14f)),
            BagBend=ArmSample.Of(new(.40f,-.90f,.15f),new(.34f,.44f,.83f),new(.20f,.06f,.98f),new(-.80f,-.58f,.20f)),
            BagBack=ArmSample.Of(new(.281f,-.694f,.664f),new(-.403f,.896f,-.184f),new(.112f,.980f,-.162f),new(.094f,-.173f,-.980f)),
            // (a short handle: the fist itself on top of the shoulder)
            BagBackShort=ArmSample.Of(new(.150f,.480f,.864f),new(-.170f,.020f,-.985f),new(.112f,-.180f,-.977f),new(.094f,-.978f,.180f)),
            // (on one's shoulder, a hand on the strap in front of it)
            BagStrap=ArmSample.Of(new(.53f,-.72f,-.44f),new(-.35f,.16f,.92f),new(-.82f,.20f,.54f),new(-.55f,0,-.835f)),
            // (across, to the other one)
            BagAcross=ArmSample.Of(new(-.42f,-.52f,.74f),new(-.62f,.72f,.30f),new(-.72f,.62f,-.30f),new(-.10f,-.40f,-.91f));
        static ArmSample BagAt(Prop p,int pose)=>pose==OverShoulder?p.Rig.Handle.Length==3?BagBackShort:BagBack:pose==OnStrap?BagStrap:pose==1?BagBend:BagDown;
        /// <summary>Whether the scene has the whole arm for it: over the shoulder, on the way there and back.</summary>
        bool BagArm(Prop p)=>p.Rig.Kind=="purse"&&(p.Pose>=OverShoulder||p.PosedFrom!=null&&clock-p.PosedAt<PoseTakes(p));
        /// <summary>How long the arm takes from one way of holding it to another.</summary>
        internal static float PoseTakes(Prop p)=>p.Rig.Kind=="purse"?p.Rig.Handle.Length==3?1.30f:1.05f:p.Rig.Kind=="sparkler"?1f:.62f;
        /// <summary>How far it is on its way there (1: there).</summary>
        internal float PosedBy(Prop p)=>p.PosedFrom==null?1:Math.Clamp((float)(clock-p.PosedAt)/PoseTakes(p),0,1);
        void BagPosed(Prop p,int to){p.PosedFrom=to>=OverShoulder||p.Pose>=OverShoulder?p.Arm??BagAt(p,p.Pose):null;p.PosedAt=clock;}
    }
}

namespace GrabbySlappy
{
    internal sealed partial class HeldThings {
        /// <summary>How a strap lies over a shoulder, by their chest (their model's own size): worked out once for each body, each place on it.</summary>
        private sealed class ShoulderStrap {
            public readonly StrapWay Way = new();
            public PurseHold? Had;
            // (thrown over the shoulder, and back: how far, where from - by their chest -, which way; whether it's down their back)
            public float Goes = -1, At = .70f;
            public bool ToBack, Behind;
            public SlappyProps.Pose From;
            private readonly Vector3[][] at = { new Vector3[StrapWay.Most], new Vector3[StrapWay.Most] }, off = { new Vector3[StrapWay.Most], new Vector3[StrapWay.Most] };
            private (TorsoShape?, float, float, float) of;
            private const float Step = .024f;
            /// <summary>x: so far out, own size; ahead, behind: which half goes that way (its middle at the top). Both: over it, down their back.</summary>
            public void Lay(TorsoShape? torso, float x, float thick, bool both) {
                if(of == (torso, x, thick, both ? 1 : 0)) return;
                of = (torso, x, thick, both ? 1 : 0);
                (Way.Count, Way.Least) = both ? (14, 1) : (13, 0);
                for(var h = 0; h < 2; h++) for(var i = 0; i < StrapWay.Most; i++) {
                    var s = both ? -1f : h == 0 ? -1 : 1;                                       // (0: behind, 1: ahead)
                    var along = both ? -(i - 1) * Step : s * i * Step;
                    Vector3 On(float l) => torso != null ? torso.Over(x, l, thick) : new Vector3(x, .05f + thick - MathF.Max(0, MathF.Abs(l) - .05f), Math.Clamp(l, -.075f, .075f));
                    Vector3 a = On(along), b = On(along + s * Step);
                    var way = b - a;
                    at[h][i] = a;
                    off[h][i] = Vector3.Normalize((s > 0 ? new Vector3(0, way.Z, -way.Y) : new Vector3(0, -way.Z, way.Y)) + new Vector3(0, 1e-5f, 0));
                }
            }
            /// <summary>There now. first: behind's half is the bag's left one. fist: from there (over the shoulder); k: how much of it is there by now.</summary>
            public void Put(in TowelHold body, bool first, Vector3? fist, Vector3 from, Vector3 across, float k) {
                var scale = MathF.Max(body.Scale, .05f);
                for(var h = 0; h < 2; h++) {
                    var own = first ? h : 1 - h;
                    for(var i = 0; i < Way.Count; i++) {
                        var to = body.Chest.At + Vector3.Transform(at[h][i] * scale, body.Chest.Turn) + across * (own == 0 ? -1 : 1);
                        if(i == 0 && fist is { } hand) to = hand + across * (own == 0 ? -1 : 1);
                        Way.At[own][i] = k >= 1 ? to : Vector3.Lerp(from, to, k);
                        Way.Off[own][i] = i == 0 && fist != null ? -Vector3.UnitY : Vector3.Transform(off[h][i], body.Chest.Turn);
                    }
                }
                Way.Measure();
            }
        }

        /// <summary>What a bag hangs from while it's on somebody's shoulder, or over it.</summary>
        private void RpBagShoulder(RpItem item, Worn wear, nint who, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, ref PurseHold hold) {
            var p = item.P;
            var worn = p.Side == null && p.Worn > 0;
            // (a hand on its strap: it's on the shoulder as soon as that's up there)
            var strap = !worn && p.Side != null && p.Pose == PropScene.OnStrap && p.Lays <= 0;
            wear.Slung = Math.Clamp(wear.Slung + (strap ? 1 : -1) * Math.Clamp(lastDtRp, 0, .1f) / .95f, 0, 1);
            if(!item.Shown) wear.Slung = strap ? 1 : 0;
            var laid = worn ? 1 : SmoothStep(MathF.Max(p.Lays, wear.Slung));
            var over = !worn && laid <= 0 && p.Side != null && p.Pose == PropScene.OverShoulder;
            if(laid <= 0 && !over && (wear.Strap is not { } was || !item.Shown || p.Side == null || was.Goes < 0 && !was.Behind)) { if(wear.Strap is { } gone) (gone.Goes, gone.Behind) = (-1, false); return; }
            var body = new TowelHold { Scale = rootScale.Y };
            propHands.RpChestNow(who, rootAt, rootTurn, rootScale, ref body);
            // (their pose not to be had this moment: where it was a moment ago)
            if(body.Wide < .01f) { if(laid > 0 && wear.Strap?.Had is { } had) hold = had; return; }
            var scale = MathF.Max(body.Scale, .05f);
            var side = p.Side is { } hand && (over || p.Lays <= 0) ? RpSide(hand) == 0 ? 1 : 2 : worn ? p.Worn : p.LaysOn;
            var lies = wear.Strap ??= new ShoulderStrap();
            var thick = MathF.Round(.0040f * p.Size / scale, 4);
            if(laid > 0) {
                lies.Lay(body.Torso, (side == 1 ? 1 : -1) * MathF.Round(body.Wide * .80f, 3), thick, false);
                // (its front out to the side, as it is down beside them; its right half ahead on their right side)
                var bar = Vector3.Transform(Vector3.UnitZ * (side == 1 ? -1 : 1), body.Chest.Turn);
                if(strap && laid > .75f) (hold.Caught, hold.Fist) = (side == 1 ? -1 : 1, hold.At);
                lies.Put(body, side == 2, null, hold.At, Vector3.Zero, laid);
                hold.Bar = SafeNormal(Vector3.Lerp(Vector3.Dot(hold.Bar, bar) < 0 ? -hold.Bar : hold.Bar, bar, laid), bar);
                (hold.Arm, hold.Round, hold.Hangs, hold.Way, hold.At) = (0, 0, true, lies.Way, lies.Way.At[0][0]);
                lies.Had = hold;
                return;
            }
            // (over it: thrown round the outside of the shoulder as the hand comes up to that, and round again as it goes down)
            (hold.Hangs, hold.Arm) = (true, 0);
            var stiff = p.Rig.Handle.Length == 3;
            var bag = wear.Purse!;
            var s = side == 1 ? 1f : -1f;
            Vector3 Own(Vector3 v) => Vector3.Transform(v - body.Chest.At, Quaternion.Inverse(body.Chest.Turn)) / scale;
            Vector3 There(Vector3 v) => body.Chest.At + Vector3.Transform(v * scale, body.Chest.Turn);
            var by = props.Scene!.PosedBy(p);
            if(!item.Shown || bag.Turn == default) (lies.Goes, lies.Behind) = (-1, over);
            var back = over && (by > .50f || lies.Behind);
            var under = bag.Still(hold.At - Vector3.UnitY * bag.Hang(p.Size), hold.Bar, p.Size);   // (as it hangs from that hand)
            if(lies.Goes < 0 && back != lies.Behind) (lies.Goes, lies.ToBack, lies.From) = (0, back, new SlappyProps.Pose(Own(bag.Middle) - (back ? Own(under.At) : Vector3.Zero), Quaternion.Normalize(Quaternion.Inverse(body.Chest.Turn) * bag.Turn)));
            if(lies.Goes >= 0) lies.Goes += Math.Clamp(lastDtRp, 0, .1f) / .72f;
            if(lies.Goes >= 1) (lies.Goes, lies.Behind) = (-1, lies.ToBack);
            var fist = hold.At;
            var u = lies.Goes < 0 ? lies.Behind ? 1 : 0 : lies.ToBack ? SmoothStep(lies.Goes) : 1 - SmoothStep(lies.Goes);
            // (how much of its strap lies over them by now)
            var lain = lies.Goes < 0 ? u : lies.ToBack ? SmoothStep(Math.Clamp((lies.Goes - .45f) / .50f, 0, 1)) : 1 - SmoothStep(Math.Clamp(lies.Goes / .50f, 0, 1));
            var across = Vector3.Transform(-Vector3.UnitX, body.Chest.Turn);
            hold.Bar = SafeNormal(across * u + (Vector3.Dot(hold.Bar, across) < 0 ? -hold.Bar : hold.Bar) * (1 - .65f * u), across);
            if(over && by >= .98f || lies.At <= 0) lies.At = Math.Clamp(Own(fist).X * s / body.Wide, .50f, .85f);
            if(u > 0 || lies.Goes >= 0) lies.Lay(body.Torso, s * MathF.Round(body.Wide * lies.At * 50) / 50, thick, true);
            if(lies.Goes >= 0) {
                lies.Put(body, true, fist, fist, Vector3.Zero, 1);
                // down their back: as far along the strap as that goes, clear of them. Or under the hand
                Vector3 rings;
                if(stiff || !lies.ToBack) rings = fist - Vector3.UnitY * bag.Hang(p.Size);
                else {
                    var left = p.Rig.Strap[1] * p.Size / 2;
                    var last = lies.Way.Count - 1;
                    rings = lies.Way.On(0, left) - Vector3.UnitY * MathF.Max(0, left - lies.Way.Far[0][last]);
                }
                var to = lies.ToBack ? bag.Still(rings, across, p.Size) : under;
                var goal = Own(to.At);
                if(lies.ToBack) {
                    var wall = goal.Z;
                    var near = 9f;
                    for(var i = 1; i < lies.Way.Count; i++) { var spot = Own(lies.Way.At[0][i]); if(MathF.Abs(spot.Y - goal.Y) < near) (near, wall) = (MathF.Abs(spot.Y - goal.Y), spot.Z); }
                    goal.Z = MathF.Min(goal.Z, wall - bag.Deep * p.Size / scale - .004f);
                }
                var turn = Quaternion.Normalize(Quaternion.Inverse(body.Chest.Turn) * to.Turn);
                // (round it, by the outside: from ahead of them to behind, or the other way)
                var t = lies.Goes * lies.Goes * lies.Goes * (lies.Goes * (lies.Goes * 6 - 15) + 10);
                // (still in the hand at first, that's on its way up)
                var from = lies.ToBack ? new SlappyProps.Pose(Own(under.At) + lies.From.At * (1 - t), lies.From.Turn) : lies.From;
                var pin = s * body.Wide * .66f;
                float Round(Vector3 v) => MathF.Atan2((v.X - pin) * s, v.Z);
                float Far(Vector3 v) => new Vector2(v.X - pin, v.Z).Length();
                float a = Round(from.At), b = Round(goal);
                if(lies.ToBack) { if(a < -1.9f) a += MathF.Tau; if(b < a) b += MathF.Tau; } else { if(a < 0) a += MathF.Tau; if(b < -1.9f) b += MathF.Tau; if(b > a) b -= MathF.Tau; }
                var hump = MathF.Sin(MathF.PI * t);
                var round = a + (b - a) * t;
                var clear = body.Wide * .30f + (.055f + bag.Deep * p.Size) / scale;
                var far = Far(from.At) + (Far(goal) - Far(from.At)) * t;
                far += MathF.Max(0, clear - far) * hump;
                var at = new Vector3(pin + s * MathF.Sin(round) * far, from.At.Y + (goal.Y - from.At.Y) * t + .10f * hump, MathF.Cos(round) * far);
                Quaternion Yaw(float r) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, r * s);
                // (turned about with that, if it's to be the other way round there - not all the way round itself)
                float with = 0, least = -1;
                for(var k = -1; k <= 1; k++) { var same = MathF.Abs(Quaternion.Dot(Quaternion.Normalize(Yaw(k * (b - a)) * from.Turn), turn)); if(same > least + .02f) (least, with) = (same, k); }
                var turned = Quaternion.Normalize(Quaternion.Slerp(Yaw(with * (round - a)) * from.Turn, Yaw(with * (round - b)) * turn, t));
                turned = Quaternion.Normalize(body.Chest.Turn * turned);
                // (never further from the hand than it hangs)
                var pull = bag.Held(There(at), turned, p.Size) - fist;
                var most = bag.Hang(p.Size);
                hold.Thrown = new SlappyProps.Pose(There(at) - (stiff || pull.Length() > most ? pull - SafeNormal(pull, -Vector3.UnitY) * most : Vector3.Zero), turned);
            }
            // (down their back: against it, not in it. As far out as that is anywhere behind the bag)
            if(body.Torso is { } torso && lies.Behind && lies.Goes < 0) {
                float Out(float y) { var most = -9f; for(var x = -.1f; x < .95f; x += .15f) most = MathF.Max(most, torso.Behind(s * body.Wide * x, y)); return most; }
                float up = MathF.Max(Out(-.06f), Out(-.12f)), low = MathF.Max(Out(-.20f), Out(-.28f));
                if(TorsoShape.Is(up) && TorsoShape.Is(low)) (hold.Back, hold.Behind) = (There(new Vector3(0, -.09f, -up)), Vector3.Transform(Vector3.Normalize(new Vector3(0, up - low, -.15f)), body.Chest.Turn));
            }
            if(stiff || lain <= 0) return;
            lies.Put(body, true, fist, fist, hold.Bar * ((p.Rig.Lugs.Length == 1 ? .004f : .020f) * p.Size), lain);
            (hold.Way, hold.At) = (lies.Way, Vector3.Lerp(fist, lies.Way.At[0][1], lain));
        }
    }
}
