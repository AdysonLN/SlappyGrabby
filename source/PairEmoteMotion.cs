using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

public sealed partial class Plugin
{
    private readonly record struct DuoGoal(Vector3 Wrist, Vector3 Fingers, Vector3 Palm, float[] Shape,
        float[]? Accent = null, float Mix = 0);
    private sealed record DuoPose(int Sides, DuoGoal Left, DuoGoal Right, int Expression)
    {
        public DuoGoal Goal(int side) => side == 0 ? Left : Right;
    }
    private readonly Dictionary<nint, SignChoice> duoSigns = new();
    private readonly record struct DuoRig(Vector3 Chest, Vector3 Mouth, float Arm, float Hand);
    private unsafe bool DuoRigOf(nint who, bool needsMouth, out DuoRig rig)
    {
        rig = default;
        if (!ObjectAlive(who) || !Root(who, out var origin, out var rotation, out var scale)) return false;
        var mouth = Vector3.Zero;
        if (needsMouth && !KissMouthWorld(who, out mouth)) return false;
        var pose = Pose(who, out _);
        if (pose == null || pose->Skeleton == null || pose->ModelInSync == 0) return false;
        var body = HandBody(who);
        bool At(string name, out Vector3 p)
        {
            p = default;
            var index = BoneIndex(body, pose, name);
            if (index < 0 || !Read(pose, index, out var at, out _)) return false;
            p = origin + Vector3.Transform(at * scale, rotation);
            return float.IsFinite(p.LengthSquared());
        }
        if (!At("j_sebo_c", out var chest) || !At("j_ude_a_r", out var shoulder) ||
            !At("j_ude_b_r", out var elbow) || !At("j_te_r", out var wrist) || !At("j_naka_a_r", out var middle)) return false;
        rig = new(chest, mouth, Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist), Vector3.Distance(wrist, middle));
        return rig.Arm is > .08f and < 3f && rig.Hand is > .01f and < .5f;
    }

    private void BuildDuos(nint self, DuoState? local, List<nint> recorded, Func<nint, int, RemotePlayer?, bool> busy)
    {
        duoSigns.Clear();
        if (!config.Enabled || self == 0) return;
        if (local is { Stage: DuoStage.Playing, Preview: { } preview } && preview.Initiator == self &&
            preview.Actor.Address != self && PreviewActorReady(preview.Actor))
            PoseBoth(self, preview.Actor.Address, local, preview.Reply, null, null);
        if (syncUid.Length == 0) return;
        if (local is { Stage: DuoStage.Playing, Preview: null }) Play(self, syncUid, local, null);
        foreach (var remote in remotes.Values)
            if (remote.Duo is { Stage: DuoStage.Playing } state && remote.Owner != 0)
                Play(remote.Owner, remote.Uid, state, remote);

        void Play(nint a, string uid, DuoState s, RemotePlayer? from)
        {
            RemotePlayer? to = null;
            if (s.Peer != syncUid && !remotes.TryGetValue(s.Peer, out to)) return;
            var b = to?.Owner ?? self;
            var reply = to == null ? local : to.Duo;
            if (b == 0 || a == b || (a == self && from != null) || (b == self && to != null) ||
               reply is not { Stage: DuoStage.Joined } || !SameDuo(s, reply, uid)) return;
            PoseBoth(a, b, s, reply, from, to);
        }

        void PoseBoth(nint a, nint b, DuoState s, DuoState reply, RemotePlayer? from, RemotePlayer? to)
        {
            var t = DuoElapsed(s, ReferenceEquals(reply, local) ? local : null) * .001f;
            if (t < 0 || t >= Duration(s.Kind) || !ObjectAlive(a) || !ObjectAlive(b)) return;
            var received = ReferenceEquals(reply, local) && !reply.Posed;
            if (s.Kind == DuoKind.Mirror)
            {
                if (received) reply.Posed = true;
                var source = from == null ? characterSign : from.RaisedSign;
                if (source == null || source.Kind == Gesture.None || SuggestiveSign(source.Kind)) source = new(Gesture.Wave);
                duoSigns[a] = source with { MirrorTime = t };
                duoSigns[b] = source with { Sides = source.Sides switch { 1 => 2, 2 => 1, _ => 3 }, Face = reply.Face, MirrorTime = t };
                return;
            }
            if (!DuoRigOf(a, s.Kind == DuoKind.Forehead, out var ra) ||
                !DuoRigOf(b, s.Kind is DuoKind.Forehead or DuoKind.Kiss, out var rb)) {
                if (received) reply.StartProblem = "Could not read one of the character poses.";
                return;
            }
            if (Vector3.DistanceSquared(ra.Chest, rb.Chest) > 4) {
                if (received) reply.StartProblem = "Move closer together (under 2 m).";
                return;
            }
            var kind = s.Kind;
            var two = kind is DuoKind.Double or DuoKind.Clap;
            var opposite = kind is DuoKind.HighFive or DuoKind.Bump or DuoKind.Heart;
            int sa = two ? 3 : 2, sb = two ? 3 : opposite ? 1 : 2;
            for (int side = 0; side < 2; side++)
            {
                if (((sa & (1 << side)) != 0 && busy(a, side, from)) || ((sb & (1 << side)) != 0 && busy(b, side, to))) {
                    if (received) reply.StartProblem = "A required hand was busy.";
                    return;
                }
            }
            if (received) {
                if (kind is DuoKind.Forehead or DuoKind.Kiss) reply.Posed = true;
                else reply.StartProblem = "Could not apply the hand pose.";
            }
            var up = Vector3.UnitY;
            var delta = rb.Chest - ra.Chest;
            var axis = SafeNormal(new(delta.X, 0, delta.Z), Vector3.UnitZ);
            var across = Vector3.Cross(up, axis);
            var arm = Math.Min(ra.Arm, rb.Arm);
            var center = Vector3.Lerp(ra.Chest, rb.Chest, ra.Arm / (ra.Arm + rb.Arm));
            float Ease(float x) => SmoothStep(Math.Clamp(x, 0, 1));
            var weight = Ease(t / .62f) * Ease((Duration(kind) - t) / .43f);
            void Lean(nint who, Vector3 target, Vector3 normal)
            {
                if (KissLean(who, target, normal, weight, Vector2.Zero, 1, false) && !recorded.Contains(who)) recorded.Add(who);
            }
            if (kind == DuoKind.Forehead)
            {
                var meet = (ra.Mouth + rb.Mouth) * .5f;
                // Pitch both heads down so their foreheads lead their mouths.
                Lean(a, meet - axis * .035f, up * .34f - axis);
                Lean(b, meet + axis * .035f, up * .34f + axis);
                duoSigns[a] = new(); duoSigns[b] = new();
                return;
            }
            if (kind == DuoKind.Kiss)
            {
                center = Vector3.Lerp(center, rb.Mouth, .40f) - up * .05f;
                var offer = center - ra.Chest;
                if (offer.Length() > ra.Arm) center = ra.Chest + Vector3.Normalize(offer) * ra.Arm;
                Lean(b, center + up * .022f, up);
                duoSigns[b] = new();
            }
            duoSigns[a] = Choose(true, ra, sa, s, reply);
            if (kind != DuoKind.Kiss) duoSigns[b] = Choose(false, rb, sb, reply, s);

            SignChoice Choose(bool first, DuoRig rig, int sides, DuoState mine, DuoState other)
            {
                var f = first ? axis : -axis;
                var left = first ? across : -across;
                var h = rig.Hand;
                var expression = kind switch
                {
                    DuoKind.Heart or DuoKind.Kiss => 221,
                    DuoKind.Thumb => 106,
                    DuoKind.Shake => 122,
                    _ => 112
                };
                if (kind == DuoKind.Rps) expression = t < 2.35f ? 106 : Outcome(mine.Play, other.Play) switch { 1 => 104, 2 => 214, _ => 107 };
                if (kind == DuoKind.Thumb && t >= ThumbPinAt) expression = WonThumbWar(mine) ? 104 : 214;
                var pose = new DuoPose(sides, (sides & 1) != 0 ? Goal(0) : default, (sides & 2) != 0 ? Goal(1) : default, expression);
                return new SignChoice(Gesture.HighFive, sides, Face: mine.Face, Tongue: false) { Duo = pose };

                DuoGoal Goal(int side)
                {
                    var lane = left * (side == 0 ? 1 : -1);
                    var wave = MathF.Sin((t - .8f) * 8);
                    var cycle = Math.Clamp((t - .65f) / .72f, 0, 6.99f);
                    var beat = (int)cycle;
                    var contact = Ease((t - .48f) / .47f);
                    var k = kind;
                    if (k == DuoKind.Secret)
                    {
                        k = t < 1.6f ? DuoKind.HighFive : t < 2.85f ? DuoKind.Bump : DuoKind.Shake;
                        contact *= Ease(MathF.Min(MathF.Abs(t - 1.6f), MathF.Abs(t - 2.85f)) / .38f);
                    }
                    var gap = (1 - contact) * .32f * arm;
                    var mid = center - f * gap;
                    if(k is DuoKind.Thumb or DuoKind.Shake or DuoKind.Pinky)
                        mid += lane * (.68f * gap * (kind == DuoKind.Secret ? Ease((t - 2.85f) / .24f) : 1));
                    // The hand starts above the elbow and levels out on the approach.
                    var approach = SafeNormal(f + up * (1 - contact), f);
                    DuoGoal Hand(Gesture shape, Vector3 wrist, Vector3 fingers, Vector3 palm) =>
                        new(wrist, fingers, palm, DuoShapes.Get(shape, side));
                    switch (k)
                    {
                        case DuoKind.Rps:
                            var show = Ease((t - 2.13f) / .22f);
                            var bounce = (1 - show) * MathF.Sin(Math.Clamp(t - .55f, 0, 1.8f) * MathF.Tau / .6f);
                            var form = mine.Play switch
                            {
                                1 => Gesture.Salute,
                                2 => Gesture.Peace,
                                _ => Gesture.FistPump
                            };
                            // Each player stays on their own right, even when close.
                            // Count with the thumb uppermost. Only pronate for a flat throw.
                            var dir = SafeNormal(f + up * (.31f + .46f * bounce - .17f * show), f);
                            var roll = (form == Gesture.FistPump ? 0 : show) * MathF.PI * .5f;
                            var normalRps = left * MathF.Cos(roll) + Vector3.Cross(left, dir) * MathF.Sin(roll);
                            return new(rig.Chest + rig.Arm * (lane * .39f + f * (.53f + .1f * show) + up * (-.12f + .14f * bounce)),
                                dir, normalRps, DuoShapes.Get(Gesture.FistPump, side), DuoShapes.Get(form, side), show);
                        case DuoKind.Double:
                        case DuoKind.HighFive:
                        case DuoKind.Clap:
                            var active = k != DuoKind.Clap || (beat % 3 == 2 || (Vector3.Dot(lane, across) > 0) == (beat % 3 == 1));
                            var pull = k == DuoKind.Clap ? (active ? MathF.Pow(MathF.Cos(cycle * MathF.PI), 2) : 1f)
                                : Ease((t - 1.18f) / .38f);
                            var lateral = two ? lane * .29f : kind == DuoKind.Secret ? Vector3.Zero : -across * .16f;
                            var pad = mid + arm * (lateral + up * (two ? .22f : .38f) - f * (.28f * pull));
                            var vertical = up * .95882f + f * .28402f;
                            var normal = (f * .95882f - up * .28402f) * .98629f + lane * .16505f;
                            return Hand(Gesture.Slap, pad - up * h * .93f - f * h * .50f, vertical, normal);
                        case DuoKind.Bump:
                            var recoil = kind == DuoKind.Secret ? 0 : Ease((t - 1.2f) / .4f);
                            var punch = SafeNormal(f + up * (.46f + 1 - contact + .62f * recoil), f);
                            var hit = mid - punch * (1.17f * h) - f * (recoil * arm * .22f);
                            return Hand(Gesture.FistPump, hit, punch, Vector3.Cross(left, punch));
                        case DuoKind.Pinky:
                            var hook = SafeNormal(up + f * .66f, up);
                            return Hand(contact > .88f ? Gesture.PinkyHook : Gesture.PinkyPromise,
                                mid - up * (first ? 1.13f : 1.01f) * h - f * 1.15f * h + lane * .39f * h, hook, -lane);
                        case DuoKind.Heart:
                            // Reuse the two halves of the solo heart in the vertical
                            // plane joining the two players.
                            var inward = f * .5f + up * .8660254f;
                            return Hand(Gesture.Heart, mid - f * 1.325f * h, inward, f * .8660254f - up * .5f);
                        case DuoKind.Kiss:
                            return Hand(Gesture.Salute, mid - approach * h * .83f, approach, Vector3.Cross(left, approach));
                        case DuoKind.Thumb:
                            // Keep the clasp still. Alternate feints with the thumb joints,
                            // then fold the losing thumb under the winner's last press.
                            var win = WonThumbWar(mine);
                            var pin = Ease((t - ThumbPinAt + (win ? .31f : .52f)) / .31f);
                            var feint = contact * (.5f + .5f * (first ? wave : -wave)) * .54f;
                            var grip = mid - up * (.17f * arm) - approach * h * .91f - left * h * .46f;
                            return new(grip, approach, left, DuoShapes.Get(Gesture.ThumbGuard, side),
                                DuoShapes.Get(win ? Gesture.ThumbPress : Gesture.ThumbPinned, side), feint + pin * (1 - feint));
                        default:
                            var shake = contact * .10f * arm * wave;
                            return Hand(contact > .68f ? Gesture.Catch : Gesture.Salute,
                                mid + up * (shake - .18f * arm) - approach * .91f * h - left * .35f * h, approach, left);
                    }
                }
            }
        }
    }

    private static class DuoShapes
    {
        private static readonly Dictionary<(Gesture, int), float[]> cache = new();
        public static float[] Get(Gesture kind, int side)
        {
            if (!cache.TryGetValue((kind, side), out var shape)) cache[(kind, side)] = shape = GestureShape(kind, side);
            return shape;
        }
    }
}
