using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

// A titjob (DPS spot 5): the shaft between the breasts. The one whose breasts they are: their upper body - the back, the
// neck and head, the arms with the hands pressing the breasts together round it - posed as a made pose has it, and bobbed
// up and down along it; the legs left to the animation. The shaft bends into the cleavage as it would into any spot
// (Dps.cs). A second one on the same shaft: on the other side of it, posed and bobbing the same - the shaft bent into the
// first one's cleavage.
public sealed partial class Plugin {
    internal const int DpsTits = 5;
    private static readonly DpsHole DpsTitsSpot = new() { Set = true, At = TitsData.SpotAt, Way = TitsData.SpotWay };

    // (bobs a minute at 100% DPS speed; how far up and down it goes either way, m at size 1; s to ease in and out)
    private const float TitsBobPerMinute = 40f, TitsBobReach = 0.035f, TitsEase = 0.5f;

    private sealed class TitsRun {
        public nint From;
        public float Phase, Weight;
        public int Frame;
    }
    private readonly Dictionary<nint, TitsRun> titsRuns = new();
    private readonly HashSet<int> titsTouched = new();
    private readonly HashSet<nint> titsBent = new();   // (shafts already bent into a cleavage this frame - the first one's)

    /// <summary>(Render, after the kisses - before the shafts are bent: they bend to where the cleavage's gone.) Each
    /// one whose breasts are on a shaft: posed and bobbing.</summary>
    private unsafe void ApplyTits() {
        titsBent.Clear();
        var list = dpsNow;
        if(titsRuns.Count == 0 && !list.Any(d => d.Which == DpsTits)) return;
        var dt = Math.Clamp(lastDt, 0f, 0.1f);
        foreach(var (from, on, which, _) in list) {
            if(which != DpsTits || from == 0 || on == 0 || from == on) continue;
            if(!titsRuns.TryGetValue(on, out var run)) {
                if(titsRuns.Count > 16) titsRuns.Clear();
                titsRuns[on] = run = new TitsRun();
            }
            run.From = from;
            run.Frame = renderFrame;
        }
        foreach(var on in titsRuns.Keys.ToArray()) {
            var run = titsRuns[on];
            var going = run.Frame == renderFrame;
            if(!ObjectAlive(on)) { titsRuns.Remove(on); continue; }
            // (a kiss has the upper body meanwhile; a Lalafell: none of it)
            var free = going && !kissWeight.ContainsKey(on) && !DrawnLalafell(on) && !DrawnLalafell(run.From);
            run.Weight = Math.Clamp(run.Weight + (free ? 1f : -1f) * dt / TitsEase, 0f, 1f);
            if(run.Weight <= 0f) { if(!going) titsRuns.Remove(on); continue; }
            try {
                var speed = run.From != 0 ? DpsSpeedNow(new List<nint> { run.From, on }) : 1f;
                var phase = run.Phase + dt * TitsBobPerMinute / 60f * MathF.Max(speed, 0f) * 2f * MathF.PI;
                run.Phase = float.IsFinite(phase) ? phase % (2f * MathF.PI) : 0f;
                TitsPose(on, SmoothStep(run.Weight), run.Phase);
            } catch(Exception ex) { Log.Warning($"[tits] {ex.Message}"); }
        }
    }

    /// <summary>The upper body as the pose has it (each joint against the one it's made against, eased in by
    /// <paramref name="w"/>), then the whole body moved up / down along the cleavage for the bob.</summary>
    private unsafe void TitsPose(nint actor, float w, float phase) {
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(actor);
        titsTouched.Clear();
        foreach(var (bone, against, turn) in TitsData.Pose) {
            var b = BoneIndex(body, pose, bone);
            var a = BoneIndex(body, pose, against);
            if(b < 0 || a < 0 || !Read(pose, a, out _, out var againstTurn) || !Read(pose, b, out var at, out var now)) continue;
            var wanted = Quaternion.Normalize(againstTurn * turn);
            var by = Quaternion.Normalize(wanted * Quaternion.Inverse(now));
            if(!float.IsFinite(by.W)) continue;
            RotateSubtree(body, pose, b, at, Quaternion.Slerp(Quaternion.Identity, by, w), titsTouched);
        }
        // the bob: everything but the root, up and down the way the cleavage runs
        var chest = BoneIndex(body, pose, "j_sebo_c");
        var hips = BoneIndex(body, pose, "n_hara");
        if(chest < 0 || hips < 0 || !Read(pose, chest, out _, out var chestTurn)) return;
        var way = SafeNormal(Vector3.Transform(TitsData.SpotWay, chestTurn), Vector3.UnitY);
        var by2 = way * (TitsBobReach * MathF.Sin(phase) * w);
        if(float.IsFinite(by2.X) && float.IsFinite(by2.Y) && float.IsFinite(by2.Z)) MoveSubtree(body, pose, hips, by2, titsTouched);
    }
}
