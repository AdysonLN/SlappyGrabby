using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

namespace GrabbySlappy;

// Glass that breaks, in the game: how hard it takes, its pieces' model fetched while it's still on its way, and then those instead of it - till they've
// lain there long enough. Whoever threw it says that it broke, where and how; the pieces everybody's screen throws about by itself (Shatter.cs).
public sealed partial class Plugin {
    private const int RpWreckFirst = 200, RpWreckSlots = 24, RpWrecksMost = 12;
    private sealed class RpWreck {
        public required RpItem Stand; public required PropRig Rig; public nint Owner, Slot; public string Look = string.Empty; public Vector3 At, Anchor; public Quaternion Turn; public float Size; public long Of;
        public Shatter? S; public Func<Shatter>? Make; public double From; public readonly Part[] Parts = Enumerable.Repeat(Part.Identity, DrinkLevel.Bones).ToArray();
    }
    private const float RpShardsStay = 10;                  // (seconds, fading away and all: never longer)
    private readonly List<RpWreck> rpWrecks = new();
    private long rpBreakSoon;                                   // (one that may be about to: its pieces fetched)
    private readonly List<long> rpRunBroke = new();

    /// <summary>How hard it has to be hit to break, metres a second. 0: it doesn't - it's no glass, or that's turned off, or it's somebody else's.</summary>
    private float RpBreaksAt(RpItem item) => !config.RpBreaks || item.From.Length > 0 || item.P.Rig.Bits.Length == 0 || item.P.Type.Length < 4 ? 0 : Shatter.Breaks(item.P.Type[3..], rpFalls.TryGetValue(item.P.Id, out var fall) && fall.Thrown);

    /// <summary>Its pieces' look: its own, as it's coloured now.</summary>
    private static string RpBitsLook(Prop p) {
        Vector3? tint = null;
        if(p.Rig.Kind == "drink" && !p.Rig.Can && p.Fill > 0) { static float C(float x) => Math.Clamp(MathF.Round(MathF.Pow(Math.Max(x, 0), 1 / 2.2f) * 24) / 24, 0, 1); tint = new Vector3(C(p.Liquid.X), C(p.Liquid.Y), C(p.Liquid.Z)); }
        return LookKey(p.Type, (p.Clouded ? "milky" : LeashSkinClassic) + PropFiles.InBits, tint);
    }

    /// <summary>One that's about to break, or may be: its pieces fetched, nothing of them seen yet.</summary>
    private RpWreck? RpWreckOf(RpItem item) {
        foreach(var had in rpWrecks) if(had.Of == item.P.Id && had.S == null) { if(had.Make == null) had.Look = RpBitsLook(item.P); had.From = Math.Max(had.From, RpClock); return had; }
        if(item.P.Rig.Bits.Length == 0) return null;
        // (too many: the oldest goes)
        if(rpWrecks.Count(w => w.S != null) >= RpWrecksMost && rpWrecks.Where(w => w.S != null).MaxBy(w => w.S!.Age) is { } old && old.S!.Age < old.S.Stays) old.S.Stays = old.S.Age;
        for(var k = 0; k < RpWreckSlots; k++) {
            var slot = (nint)(RpWreckFirst + k); if(rpWrecks.Any(w => w.Slot == slot && w.Owner == (nint)item.P.Owner)) continue;
            var one = new RpWreck { Stand = new RpItem { P = item.P, Slot = slot }, Rig = item.P.Rig, Owner = (nint)item.P.Owner, Slot = slot, Look = RpBitsLook(item.P), Of = item.P.Id, From = RpClock };
            rpWrecks.Add(one); return one;
        }
        return null;
    }

    /// <summary>It's hit something, harder than it takes: seen there now.</summary>
    private void RpSmashes(TumbleRun.Thing t) {
        if(rpScene is not { } scene || t.Breaks is not { } how || !rpItems.TryGetValue(t.B.Id, out var item) || item.P.Smashed) return;
        var p = item.P; var grip = RpGripOf(p, t.B.S, t.At, t.Turn); var hit = t.At + how.At;
        var anchor = p.Rig.Anchor; var (bits, size, fill, capped, ice) = (p.Rig.Bits, p.Size, p.Ml, p.Rig.Cap.Length > 0 && !p.Uncapped, p.IceOn && p.Fill > .02f);
        if(LoggingOn && item.From.Length == 0) Log.Trace("props", $"{p.Type} broke at {hit:0.00}, facing {how.Way:0.00}, {how.Hard:0.0} m/s, after {how.K}; its middle at {t.At:0.00}");
        // (the same number everywhere: what was said of it, to the letter - and here too it's gone by as that says)
        var said = TumbleWords.SayBroke(how); if(TumbleWords.ReadBroke(said, out var told)) how = told;
        var seed = 17; foreach(var c in said[2..9] + said[16..]) seed = seed * 31 + c;
        if(RpWreckOf(item) is { } wreck) {
            (wreck.At, wreck.Turn, wreck.Anchor, wreck.Size) = (grip.At, grip.Turn, anchor, size); wreck.From = RpClock; var stays = RpShardsStay - Shatter.FadesFor;
            var somebody = t.Hits != null; wreck.Make = () => new Shatter(bits, anchor, size, grip.At, grip.Turn, hit, how.Way, how.Speed, how.Spin, fill, capped, ice, seed, stays, somebody);
        }
        scene.Smash(p.Id);
        PlaySound($"rp_break_{(p.Type is "rp_mug" or "rp_cup" or "rp_espresso" or "rp_teacup" or "rp_teapot" or "rp_milkjug" ? "cup" : p.Rig.Cap.Length > 0 || p.Type is "rp_bong" or "rp_ashtray" or "rp_decanter" ? "bottle" : "glass")}_{random.Next(1, 4)}", hit, Math.Clamp(.45f + how.Hard * .05f, .5f, 1), far: 22, source: (nint)p.Owner);
        RpGlitter(hit, how.Way, how.Hard, size);
    }

    /// <summary>The finest of it: a moment's glitter off where it was hit.</summary>
    private void RpGlitter(Vector3 at, Vector3 way, float hard, float size) {
        if(!config.RpSmoke) return;
        var many = (int)Math.Clamp(hard * 3, 8, 26);
        for(var i = 0; i < many && rpSmoke.Count < SmokeMost; i++)
            rpSmoke.Add(new Smoke { At = at + way * .02f, Go = (way * Air(.4f, 1.6f) + new Vector3(Air(-1, 1), Air(-.2f, 1), Air(-1, 1))) * Air(.5f, 1.6f), Life = Air(.14f, .5f), From = Air(.0006f, .0013f) * size, To = .0004f * size,
                Thick = 1, Grow = 1, Stretch = 1, Light = 1, Rise = -5.5f, Drag = 1.2f, Hot = 0 });
    }

    /// <summary>(The window, under a held one that can) whether it breaks.</summary>
    private void RpBreakSettings(float width, bool glass) {
        if(!glass) return;
        if(PanelChoice("Glass breaks", width, config.RpBreaks, FontAwesomeIcon.WineGlassAlt)) { config.RpBreaks = !config.RpBreaks; Save(); }
        PanelOutline(config.RpBreaks);
        if(ImGui.IsItemHovered()) PluginTip.Text("Thrown or dropped hard enough. Off: it only bounces.");
    }

    /// <summary>(The UI, every frame) what lies there in pieces: a moment on.</summary>
    private void UpdateRpWrecks(float dt) {
        // yours, that's been told for long enough; what may break soon, or will
        if(rpItems.Count > 0) {
            foreach(var (id, item) in rpItems) {
                if(item.P.Smashed) { if(item.From.Length == 0 && (!rpFalls.TryGetValue(id, out var fall) || !fall.Pending && RpClock > fall.SaidTill)) rpRunBroke.Add(id); continue; }
                if(id == rpBreakSoon && RpBreaksAt(item) > 0 || rpRun.Things.TryGetValue(id, out var t) && t is { Moving: true, Breaks: not null }) RpWreckOf(item);
            }
            foreach(var id in rpRunBroke) { rpFalls.Remove(id); RpRemove(id); }
            rpRunBroke.Clear();
        }
        rpBreakSoon = 0;
        for(var i = rpWrecks.Count - 1; i >= 0; i--) {
            var w = rpWrecks[i]; var now = RpClock;
            // (nothing came of it; it's all gone again; whoever's it was isn't there any more)
            if(w.S == null && w.Make == null && now - w.From > 1.2 || w.S is { Gone: true } || !ObjectAlive(w.Owner)) { looseModels.LooseDrop(w.Owner, w.Slot); rpWrecks.RemoveAt(i); continue; }
            if(config.RpLoose && looseWorks) WantRpModel(w.Owner, w.Slot, w.Look);
            if(w.S == null && w.Make != null) {
                // (its model not there yet: a moment's grace - it isn't to be thrown about unseen)
                if(RpModelOf(w.Owner, w.Slot) == 0 && now - w.From < .5) continue;
                w.S = w.Make(); w.Make = null; w.S.Stays -= (float)(now - w.From);
            }
            w.S?.Step(dt, RpHits);
        }
    }

    /// <summary>None of it any more.</summary>
    private void RpWrecksClear() {
        foreach(var w in rpWrecks) looseModels.LooseDrop(w.Owner, w.Slot);
        rpWrecks.Clear();
    }

    /// <summary>(Bone update) every piece where it is. (Something wrong with one: the pieces go, not the props with them.)</summary>
    private void RpPoseWrecks() {
        try { RpPutWrecks(); } catch(Exception ex) { Log.Error(ex, "[props] glass in pieces: put away - something went wrong"); RpWrecksClear(); }
    }
    private void RpPutWrecks() {
        foreach(var w in rpWrecks) {
            var model = RpModelOf(w.Owner, w.Slot);
            if(model == 0 || w.S == null) continue;
            w.S.Pose(w.Parts, w.At, w.Turn, w.Anchor);
            RpPutBones(w.Stand, model, 0, w.Rig, w.Parts, w.At, w.Turn, w.Size);
        }
    }
}
