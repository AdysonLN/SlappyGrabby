using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.Types;
using static GrabbySlappy.LeanFingers;

namespace GrabbySlappy;

/// <summary>Synced state of one leaning hand including offset, surface normal, finger bends, and optional bar or elbow angle.</summary>
internal sealed record LeanSaid(int Side, Vector3 At, Vector3 Out, Vector3 Fingers, float[] Bends, float Thick = 0, Vector3 Along = default, float Keep = 0, float Level = 0, float Elbow = 0);

/// <summary>Stores active surface-leaning hands per actor, tracks GPose hand transfers, and serializes leans for pair sync.</summary>
internal sealed class Leans(MouseOwner mouseOwner, Func<IGameObject?> selfActor) {
    private readonly Dictionary<(nint Who, int Side), LeanHand> resting = new();
    private nint leanMe;

    internal IGameObject? Self => selfActor();
    /// <summary>Whose hand the mouse slides along something: yours or an actor's (0: none), and which.</summary>
    internal nint Slid => mouseOwner.Who(MouseOwner.Kind.Lean);
    internal int LeanSide() => mouseOwner.Side(MouseOwner.Kind.Lean);
    internal bool Any => resting.Count > 0;
    internal LeanHand? At(nint who, int side) => resting.GetValueOrDefault((who, side));
    internal bool Rests(nint who, int side) => At(who, side) is { Going: false };
    internal void Rest(nint who, int side, LeanHand hand) => resting[(who, side)] = hand;
    internal void Forget(nint who, int side) => resting.Remove((who, side));
    internal void Clear() => resting.Clear();
    internal Dictionary<(nint Who, int Side), LeanHand>.KeyCollection Keys => resting.Keys;
    public Dictionary<(nint Who, int Side), LeanHand>.Enumerator GetEnumerator() => resting.GetEnumerator();
    internal void Owners(HashSet<nint> owners) { foreach(var key in resting.Keys) owners.Add(key.Who); }

    /// <summary>Which of someone's hands are on something: 1 the left, 2 the right.</summary>
    internal int ArmsOf(nint who) => (Rests(who, 0) ? 1 : 0) | (Rests(who, 1) ? 2 : 0);

    /// <summary>Those that rest on nothing first: a hand for something.</summary>
    internal IEnumerable<int> HandsBy(nint me) {
        var first = Rests(me, 1) && !Rests(me, 0) ? 0 : 1;
        yield return first;
        yield return 1 - first;
    }

    internal void Follow(nint mine) {
        // (GPose: your own copy there has them on now)
        if(mine != 0 && leanMe != 0 && mine != leanMe) {
            for(var side = 0; side < 2; side++) if(resting.Remove((leanMe, side), out var its)) resting[(mine, side)] = its;
            mouseOwner.Follow(MouseOwner.Kind.Lean, leanMe, mine);
        }
        if(mine != 0) leanMe = mine;
    }

    /// <summary>Yours let go of.</summary>
    internal void LetGo() {
        if(Self is not { } me) return;
        for(var side = 0; side < 2; side++) if(resting.TryGetValue((me.Address, side), out var lean)) lean.LetGo();
        mouseOwner.End(MouseOwner.Kind.Lean);
    }

    // Letting go of the handle leaves it there. Taken by the hand's own button it goes, whatever ended that - but an actor's stays
    // where it was put.
    internal void LeanReleased(MouseOwner.Handle up, bool handLock) {
        if(up.Kind == MouseOwner.Kind.Lean && !handLock && up.Who == leanMe && At(up.Who, up.Side) is { } lean) lean.LetGo();
    }

    // ---- what pairs are told ("hso"): which hand, where off your own spot, its facing, the fingers' way, their bends

    internal string LeanState(float level) {
        if(resting.Count == 0 || Self is not { } me || !Root(me.Address, out var at, out _, out _)) return string.Empty;
        StringBuilder? text = null;
        for(var side = 0; side < 2; side++) {
            if(!resting.TryGetValue((me.Address, side), out var lean) || lean.Going) continue;
            text = text == null ? new StringBuilder(",\"hso\":[") : text.Append(',');
            var off = lean.At - at;
            text.Append(CultureInfo.InvariantCulture, $"[{side},{off.X:0.###},{off.Y:0.###},{off.Z:0.###},{lean.Out.X:0.##},{lean.Out.Y:0.##},{lean.Out.Z:0.##},{lean.Fingers.X:0.##},{lean.Fingers.Y:0.##},{lean.Fingers.Z:0.##}");
            foreach(var bend in lean.FingerBends) text.Append(CultureInfo.InvariantCulture, $",{bend:0}");
            text.Append(CultureInfo.InvariantCulture, $",{Math.Clamp(lean.Keep + Vector3.Dot(lean.At - lean.Stands, lean.Way), .05f, 3):0.##},{level:0.##}");
            if(lean.Thick > 0) text.Append(CultureInfo.InvariantCulture, $",{lean.Thick:0.###},{lean.Along.X:0.##},{lean.Along.Y:0.##},{lean.Along.Z:0.##}");
            // (its elbow, put by hand: last of all, an older plugin doesn't look there)
            if(lean.Elbow != 0) text.Append(CultureInfo.InvariantCulture, $",{lean.Elbow:0.##}");
            text.Append(']');
        }
        return text == null ? string.Empty : text.Append(']').ToString();
    }

    internal static LeanSaid[] ReadLeans(JsonElement d) {
        if(!d.TryGetProperty("hso", out var list) || list.ValueKind != JsonValueKind.Array) return Array.Empty<LeanSaid>();
        var all = new List<LeanSaid>();
        foreach(var one in list.EnumerateArray()) {
            if(all.Count == 2) break;
            if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() < 12 + LeanBends || !one[0].NumInt32(out var side) || side is not (0 or 1)) continue;
            var v = new float[9 + LeanBends];
            var good = true;
            for(var i = 0; i < v.Length && good; i++) good = one[i + 1].NumSingle(out v[i]) && float.IsFinite(v[i]);
            Vector3 at = new(v[0], v[1], v[2]), out_ = new(v[3], v[4], v[5]), fingers = new(v[6], v[7], v[8]);
            if(!good || at.Length() > 4 || out_.Length() is < .5f or > 1.5f || fingers.Length() is < .5f or > 1.5f) continue;
            var bends = v[9..];
            var keep = one[10 + LeanBends].NumSingle(out var said) && float.IsFinite(said) ? Math.Clamp(said, 0, 3) : 0;
            var level = one[11 + LeanBends].NumSingle(out var over) && float.IsFinite(over) ? Math.Clamp(over, 0, Crouching.Top) : 0;
            for(var i = 0; i < bends.Length; i++) bends[i] = Math.Clamp(bends[i], -30, 140);
            var bar = new float[4];
            var round = one.GetArrayLength() >= 16 + LeanBends;
            for(var i = 0; i < 4 && round; i++) round = one[12 + LeanBends + i].NumSingle(out bar[i]) && float.IsFinite(bar[i]);
            var along = new Vector3(bar[1], bar[2], bar[3]);
            round = round && bar[0] is > .004f and < .05f && along.Length() is > .5f and < 1.5f;
            all.Add(new LeanSaid(side, at, Vector3.Normalize(out_), Vector3.Normalize(fingers), bends, round ? bar[0] : 0, round ? Vector3.Normalize(along) : default, keep, level, one.GetArrayLength() is var n && n == (round ? 17 : 13) + LeanBends && one[n - 1].NumSingle(out var elbow) && float.IsFinite(elbow) ? Math.Clamp(elbow, -MathF.PI, MathF.PI) : 0));
        }
        return all.ToArray();
    }

    internal static void ReceiveLeans(RemotePlayer remote, JsonElement d) {
        var said = ReadLeans(d);
        // (the same as before: nothing to move for)
        if(remote.Standing.Leans is { } had && had.Length == said.Length && Enumerable.Range(0, had.Length).All(i => had[i].Side == said[i].Side && had[i].At == said[i].At && had[i].Out == said[i].Out && had[i].Fingers == said[i].Fingers && had[i].Thick == said[i].Thick && had[i].Along == said[i].Along && had[i].Keep == said[i].Keep && had[i].Level == said[i].Level && had[i].Elbow == said[i].Elbow && had[i].Bends.AsSpan().SequenceEqual(said[i].Bends))) return;
        remote.Standing.Leans = said;
    }
}
