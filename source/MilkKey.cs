using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;

namespace GrabbySlappy;

// The Milk key (keybinds, DPS): held with a hand on a breast - your own or someone else's - that breast is squeezed a
// little, over and over, and milk comes out of it with each squeeze; only the breasts held, for as long as the key's
// held. Only from someone with milk on (any of their Liquids' milk ticks): yours and your actors' here - a pair's by
// their own plugin, asked by what's sent with your hands; everyone near sees it (sent with the liquids).
public sealed partial class Plugin {
    // (a squeeze every so long, s - milk coming for this much of it)
    private const double MilkHandEvery = 0.95, MilkHandFlow = 0.7;
    private const float MilkHandSqueeze = 0.6f;   // (how much harder than a grab's own squeeze, at the most)

    // (whose breasts your hands milk now, and which: 1 their left, 2 their right - the UI's, read by the bone update)
    private volatile (nint On, int Sides)[] milkHands = Array.Empty<(nint, int)>();
    private double milkKeyAt = -1;
    private readonly List<(nint Actor, int Zone)> milkSqueezed = new();

    internal static bool MilkOnFor(Settings s) => s.MilkDrips || s.MilkDripsDps || s.LactateOnClimax;

    /// <summary>(Every frame, UI - after the hands and Grab Tits) the key: which breasts your hands are on, and their squeeze.</summary>
    private void UpdateMilkKey() {
        var held = CapturingKey == 0 && config.MilkKey != 0 && config.Enabled && CumOn && !SelfLalafell && ComboDown(config.MilkKey);
        var now = clock.Elapsed.TotalSeconds;
        var list = new List<(nint On, int Sides)>(2);
        var squeezing = new List<(nint Actor, int Zone)>(2);
        if(held) {
            if(milkKeyAt < 0) milkKeyAt = now;
            var phase = (now - milkKeyAt) % MilkHandEvery;
            var pulse = phase < MilkHandFlow ? (float)Math.Sin(Math.PI * phase / MilkHandFlow) : 0f;
            int zoneL = GrabTitsZone(0), zoneR = GrabTitsZone(1);
            foreach(var h in hands) {
                if(h is not { Releasing: false, Away: false } || h.Actor == 0 || !ObjectAlive(h.Actor) || DrawnLalafell(h.Actor)) continue;
                if(h.Zone != zoneL && h.Zone != zoneR) continue;
                var side = h.Zone == zoneL ? 1 : 2;
                var at = list.FindIndex(e => e.On == h.Actor);
                if(at < 0) list.Add((h.Actor, side)); else list[at] = (h.Actor, list[at].Sides | side);
                if(squeezing.Contains((h.Actor, h.Zone))) continue;
                squeezing.Add((h.Actor, h.Zone));
                // (squeezed a little more with each: on top of the grab's own squeeze - Grab Tits': as it has it this frame)
                var spring = SpringFor(BodyFor(h.Actor), h.Zone);
                var grabs = h.Fondle ? spring.BulgeTarget : -spring.Zone.Squeeze * Strength * config.GrabSqueeze;
                spring.BulgeTarget = grabs - spring.Zone.Squeeze * Strength * MilkHandSqueeze * pulse;
            }
        } else milkKeyAt = -1;
        // (let go of - the key, or the breast: back to the grab's own squeeze, if the hand's still on it)
        foreach(var was in milkSqueezed) {
            if(squeezing.Contains(was) || !ObjectAlive(was.Actor)) continue;
            foreach(var h in hands)
                if(h is { Releasing: false, Fondle: false } && h.Actor == was.Actor && h.Zone == was.Zone) {
                    var spring = SpringFor(BodyFor(was.Actor), was.Zone);
                    spring.BulgeTarget = -spring.Zone.Squeeze * Strength * config.GrabSqueeze;
                }
        }
        milkSqueezed.Clear();
        milkSqueezed.AddRange(squeezing);
        milkHands = list.Count == 0 ? Array.Empty<(nint, int)>() : list.ToArray();
    }

    /// <summary>Sent with your hands: whose breasts you're milking by hand, and which ("self": your own).</summary>
    private string MilkKeyState() {
        var list = milkHands;
        if(list.Length == 0 || SelfActor() is not { } me) return string.Empty;
        var text = new System.Text.StringBuilder();
        foreach(var (on, sides) in list) {
            var to = on == me.Address ? "self" : IdentOf(on);
            if(to.Length == 0) continue;
            text.Append(text.Length == 0 ? ",\"mk\":[" : ",").Append("[\"").Append(to).Append("\",").Append(sides & 3).Append(']');
        }
        return text.Length == 0 ? string.Empty : text.Append(']').ToString();
    }

    internal static void ReceiveMilkKey(RemotePlayer remote, JsonElement d) {
        var list = new List<(string To, int Sides)>(2);
        if(d.TryGetProperty("mk", out var mk) && mk.ValueKind == JsonValueKind.Array)
            foreach(var one in mk.EnumerateArray()) {
                if(list.Count >= 2 || one.ValueKind != JsonValueKind.Array || one.GetArrayLength() != 2) continue;
                if(one[0].ValueKind == JsonValueKind.String && one[0].GetString() is { Length: > 0 and < 80 } to && one[1].NumInt32(out var sides) && (sides & 3) != 0) list.Add((to, sides & 3));
            }
        remote.Liquids.MilkHands = list.Count == 0 ? Array.Empty<(string, int)>() : list.ToArray();
    }

    /// <summary>(The bone update, before the liquids) the breasts milked by hand right now: yours - by your own hands or a
    /// pair's - and your actors' by yours; each only if its owner has milk on.</summary>
    private void ApplyMilkHands() {
        if(!config.Enabled || !CumOn) return;
        var me = SelfActor()?.Address ?? 0;
        foreach(var (on, sides) in milkHands) {
            if(on == 0 || !ObjectAlive(on)) continue;
            if(on == me) { if(!SelfLalafell && MilkOnFor(config)) MilkByHand(milkRun, sides); }
            else if(FluidActor(on) && MilkOnFor(SettingsFor(on))) MilkByHand(OtherFluidsOf(on).Milk, sides);
        }
        // (a pair's hands on yours)
        if(me != 0 && !SelfLalafell && MilkOnFor(config))
            foreach(var remote in remotes.Values) {
                // (milked by a pair: only with DPS allowed with them)
                if(remote.Owner == 0 || remote.Liquids.MilkHands.Length == 0 || !remote.Consent.DpsOkNow) continue;
                foreach(var (to, sides) in remote.Liquids.MilkHands)
                    if(to != "self" && byIdent.TryGetValue(to, out var found) && found == me) MilkByHand(milkRun, sides);
            }
    }

    /// <summary>Milk out of these breasts for the next moment - called again each frame it's to go on.</summary>
    private void MilkByHand(FluidRun run, int sides) {
        var now = clock.Elapsed.TotalSeconds;
        var going = now < run.HandUntil;
        if(!going && !run.Flowing(now)) { run.Start = now; run.FloorAt = -100; }
        // (a squirt of its own going - a climax's: both, as that has them)
        run.Sides = now < run.FullUntil ? 3 : going && run.HandFrame == renderFrame ? run.Sides | (sides & 3) : sides & 3;
        run.HandFrame = renderFrame;
        run.HandUntil = now + 0.3;
        run.Until = Math.Max(run.Until, run.HandUntil);
        run.DripUntil = Math.Max(run.DripUntil, run.Until + 3);
    }
}
