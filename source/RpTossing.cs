using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using SlappyProps;

namespace GrabbySlappy;

// Smokes that burn down, in the plugin: how long yours last, flicked away ahead of you or to where you point, sparks where they come down, what
// pairs are told of it. (What they do: RpBurning.cs, RpToss.cs.)
public sealed partial class Plugin {
    private long rpAims;                                    // (yours that's to be tossed: where to is being picked)
    private double rpAimsAt;
    private readonly Dictionary<long, double> rpBurntAt = new();

    /// <summary>One out of a pack, out of a box: the kind that burns down, if that's how you want them.</summary>
    private string RpSmokeOf(string type) => config.RpRealSmokes && rpRigs?.ContainsKey("rp_burn_" + type[3..]) == true ? "rp_burn_" + type[3..] : type;

    /// <summary>Flicked away: to there, or a couple of steps ahead, off to that hand's side.</summary>
    private bool RpTossIt(RpItem held, Vector3? there = null) {
        if(SelfActor() is not { } me || rpScene is not { } scene || held.P.Side is not { } hand || !Root(me.Address, out var at, out var turn, out _)) return false;
        var side = hand == RpHand(0) ? 1 : -1;
        float Some(float most) => (Random.Shared.NextSingle() * 2 - 1) * most;
        var to = there ?? at + Vector3.Transform(new Vector3(side * (.75f + Some(.25f)), 0, 1.75f + Some(.35f)), turn);
        if(there == null && RpHits(to + Vector3.UnitY * 1.2f, -Vector3.UnitY, 3.2f) is { } ground) to = ground.At;
        // (spun off the fingertip: round and round, and over)
        var spin = Vector3.UnitY * (side * (15 + Some(5))) + Vector3.Transform(new Vector3(Some(4), 0, side * (7 + Some(4))), turn);
        var speed = PropScene.TossTo(held.P, scene.TossFrom(me.Address, hand), to);
        Vector3 R(Vector3 v) => new(MathF.Round(v.X, 2), MathF.Round(v.Y, 2), MathF.Round(v.Z, 2));   // (as pairs are told)
        if(!scene.Toss(me.Address, held.P.Id, R(speed), R(spin), Math.Clamp(config.RpTossStays, 1, 60))) { rpSaid = scene.Reason; return false; }
        held.Said++;
        if(rpPlacing == held.P.Id) { rpPlacing = 0; DropRpGhost(); }
        return true;
    }

    private static unsafe (Vector3 At, Vector3 Normal)? RpHits(Vector3 from, Vector3 way, float far) =>
        BGCollisionModule.RaycastMaterialFilter(from, way, out var hit, far) ? (hit.Point, RpNormal(hit, way)) : null;

    private void RpTossReady(PropScene scene) { scene.Hits = RpHits; scene.Knocked += RpTossKnocks; RpAshReady(scene); }

    /// <summary>(The UI, every frame)</summary>
    private void RpTossStep(PropScene scene) {
        if(rpItems.Count == 0) { rpBurntAt.Clear(); return; }
        var now = RpClock;
        foreach(var item in rpItems.Values) {
            var p = item.P;
            if(!PropScene.BurnsDown(p)) continue;
            p.Told = item.From.Length > 0;
            p.Lasts = p.Told ? item.Tells.Lasts : config.RpBurnsFor;
            if(p.Told || !PropScene.BurntOut(p) || p.Fly != null) { if(!p.Told) rpBurntAt.Remove(p.Id); continue; }
            // (all the way down: thrown away by itself, if that's wanted - out of the lips first, if there's a hand for it)
            if(!config.RpTossSpent || p.Busy || item.Going || p.On != null) continue;
            if(!rpBurntAt.TryGetValue(p.Id, out var since)) { rpBurntAt[p.Id] = now; continue; }
            if(now - since < 1.6) continue;
            rpBurntAt[p.Id] = now;
            if(p.Mouth) { var free = RpHandFor((nint)p.Owner, p.Grip.At); if(free >= 0) RpDo(item, Use.TakeOut, 0, free); }
            else if(p.Side != null) RpTossIt(item);
        }
    }

    /// <summary>Sparks: a few as it's let go of, a burst of them where it comes down on its lit end's side.</summary>
    private void RpTossKnocks(Prop p, Vector3 at, float speed) {
        if(!config.RpSmoke || !p.Lit) return;
        var many = speed <= 0 ? 5 : (int)Math.Clamp(speed * 5, 3, 16);
        var size = p.Size * (p.Rig.Thick > .007f ? 1.6f : 1);
        for(var i = 0; i < many && rpSmoke.Count < SmokeMost; i++)
            rpSmoke.Add(new Smoke { At = at, Go = new Vector3(Air(-.5f, .5f), speed <= 0 ? Air(-.1f, .4f) : Air(.15f, .5f) * MathF.Min(1 + speed * .5f, 2.4f), Air(-.5f, .5f)), Life = Air(.10f, .42f), From = Air(.0007f, .0014f) * size, To = .0004f * size,
                Thick = 1, Grow = 1, Stretch = 1, Light = 1, Rise = -4.5f, Drag = 1.6f, Hot = 3 });
    }

    // ---- where to
    private void RpAimToss(RpItem held) { rpAims = rpAims == held.P.Id ? 0 : held.P.Id; rpAimsAt = RpClock; rpSaid = string.Empty; }

    /// <summary>(Drawing) the way it'd go, to where the mouse is. A click: off it goes.</summary>
    private bool RpTossAims() {
        if(rpAims == 0) return false;
        if(rpScene is not { } scene || SelfActor() is not { } me || !rpItems.TryGetValue(rpAims, out var item) || item.P is not { Side: { } hand, Busy: false } p || ImGui.IsMouseClicked(ImGuiMouseButton.Right) || ImGui.IsKeyPressed(ImGuiKey.Escape) || !Root(me.Address, out var at, out var turn, out _)) { rpAims = 0; return false; }
        if(ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow | ImGuiHoveredFlags.AllowWhenBlockedByPopup) || !RpSpotUnder(MoodMouse(ImGui.GetIO().MousePos), out var spot)) return true;
        ImGui.SetNextFrameWantCaptureMouse(true);
        signGizmoBusy = true;
        var off = spot - at;
        var far = new Vector2(off.X, off.Z).Length();
        var ahead = Vector3.Transform(Vector3.UnitZ, turn);
        var fits = far is > .5f and < PropScene.TossFar && (off.X * ahead.X + off.Z * ahead.Z) / far > -.35f;
        var from = scene.TossFrom(me.Address, hand);
        var go = PropScene.TossTo(p, from, spot);
        var draw = ImGui.GetForegroundDrawList();
        var ink = fits ? 0xD0FFFFFFu : 0xB06060FFu;
        for(var i = 1; i < 40; i++) {
            var t = i * .035f;
            var on = from + go * t - Vector3.UnitY * (4.905f * t * t);
            if(on.Y < spot.Y) break;
            if(i % 2 == 0 && GameGui.WorldToScreen(on, out var dot)) draw.AddCircleFilled(dot, 2.2f * UiScale, ink);
        }
        for(var i = 0; i < 20; i++) if(GameGui.WorldToScreen(spot + new Vector3(MathF.Cos(i * .314f), 0, MathF.Sin(i * .314f)) * .09f, out var dot)) draw.AddCircleFilled(dot, 1.4f * UiScale, ink);
        PluginTip.Show(RpName(p.Type), fits ? null : far >= PropScene.TossFar ? "Too far away." : "Not that way.", ("Toss it there", "LMB"), ("Never mind", "RMB"));
        RpLookTo(me.Address, spot, .2f);
        if(fits && RpClock - rpAimsAt > .15 && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) { rpAims = 0; RpTossIt(item, spot); }
        return true;
    }

    // ---- pairs. On its way there: how fast, how it spins, how long it stays. Lying there: which way round it does
    private void RpTossSay(RpItem item, Action<char, string> add) {
        var p = item.P;
        if(!PropScene.BurnsDown(p)) return;
        string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        string All(params float[] v) => string.Join(":", v.Select(N));
        if(MathF.Abs(config.RpBurnsFor - PropScene.LastsUsual) > .01f) add('d', N(config.RpBurnsFor));
        if(rpScene?.Doing(p.Id) is { Action: Use.Toss }) { var (v, w, stays) = p.TossSaid; add('j', All(v.X, v.Y, v.Z, w.X, w.Y, w.Z, stays)); }
        else if(p is { Placed: true, Fly: { } fly }) { var q = fly.Ends.Turn; add('j', All(q.X, q.Y, q.Z, q.W)); }
    }

    private static float[]? RpTossRead(string v) {
        var all = v.Split(':');
        if(all.Length is not (4 or 7)) return null;
        var to = new float[all.Length];
        for(var i = 0; i < all.Length; i++) if(!float.TryParse(all[i], NumberStyles.Float, CultureInfo.InvariantCulture, out to[i]) || !float.IsFinite(to[i]) || MathF.Abs(to[i]) > 99) return null;
        return to;
    }

    /// <summary>A pair's, that's lying where they've tossed it. False: put down as ever.</summary>
    private static bool RpTossLies(PropScene scene, Prop p, Vector3 at, float[]? said) {
        if(said is not { Length: 4 } q || !PropScene.BurnsDown(p)) return false;
        scene.TossEnds(p.Id, at, Quaternion.Normalize(new(q[0], q[1], q[2], q[3])));
        return true;
    }
    private static bool RpTossBegins(PropScene scene, Prop p, float[]? said) =>
        said is { Length: 7 } v && scene.Toss(p.Owner, p.Id, new(v[0], v[1], v[2]), new(v[3], v[4], v[5]), v[6], true);

    /// <summary>(The window, under a burning one) how long, what then.</summary>
    private void RpBurnSettings(float width, float gap) {
        var set = false;
        var minutes = config.RpBurnsFor;
        if(PanelSlider("Burns for", ref minutes, 1, 20, PropScene.LastsUsual, FormattableString.Invariant($"{minutes:0.#} min"), "A cigarette that's left to itself. Drags make it quicker, a cigar lasts three and a half times as long.", width, ref set)) config.RpBurnsFor = MathF.Round(minutes * 2) / 2;
        var stays = config.RpTossStays;
        if(PanelSlider("Stays for", ref stays, 1, 30, 6, FormattableString.Invariant($"{stays:0} s"), "How long a tossed one lies there before it's gone.", width, ref set)) config.RpTossStays = MathF.Round(stays);
        var half = (width - gap) / 2;
        if(PanelChoice("Toss when done", half, config.RpTossSpent)) { config.RpTossSpent = !config.RpTossSpent; Save(); }
        PanelOutline(config.RpTossSpent);
        if(ImGui.IsItemHovered()) PluginTip.Text("Burnt all the way down, it's tossed by itself.");
        ImGui.SameLine();
        if(PanelChoice("In my packs", half, config.RpRealSmokes)) { config.RpRealSmokes = !config.RpRealSmokes; Save(); }
        PanelOutline(config.RpRealSmokes);
        if(ImGui.IsItemHovered()) PluginTip.Text("What you take out of a pack or a cigar box burns down too.");
        if(set) Save();
    }
}
