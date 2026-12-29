using System;
using System.Collections.Generic;

namespace GrabbySlappy;

// Leashes in GPose: put between any two of the characters standing there (/slappy leash in GPose: the leashes window,
// with who holds it and who's on it picked by hand) - on your screen only, as all of GPose is. Each is a leash like any
// other: its type and look, the hand it's in, its length, where it's clipped on (Ctrl + click / drag on the one on it,
// Ctrl + the wheel: out of their skin / in closer).
internal sealed partial class Leashes {
    private readonly List<(nint Holder, LeashLine Line)> poseLeashes = new();   // (each line's Actor: the one on it)
    private (nint Holder, LeashLine Line)[] poseLeashesNow = Array.Empty<(nint, LeashLine)>();   // (as the bone update reads them)

    internal IReadOnlyList<(nint Holder, LeashLine Line)> Posed => poseLeashes;
    internal ReadOnlySpan<(nint Holder, LeashLine Line)> PosedNow => poseLeashesNow;
    internal (nint Holder, LeashLine Line)[] PoseSnapshot() => poseLeashes.ToArray();
    internal bool PoseFull => poseLeashes.Count >= 12;

    /// <summary>(GPose) The leash put between these two there, if there is one.</summary>
    private LeashLine? PoseLeashLine(nint holder, nint leashed) {
        if(leashed == 0) return null;
        foreach(var (h, line) in poseLeashesNow) if(h == holder && line.Actor == leashed) return line;
        return null;
    }

    /// <summary>(GPose) A leash from this one's hand to that one - instead of the one between them, if there was one.</summary>
    internal void PoseLeashAdd(nint holder, nint leashed, int side, string skin) {
        if(!Client.IsGPosing || holder == 0 || leashed == 0 || holder == leashed) return;
        LeashLine? kept = null;
        foreach(var (h, line) in poseLeashes) if(h == holder && line.Actor == leashed) kept = line;
        poseLeashes.RemoveAll(p => p.Holder == holder && p.Line.Actor == leashed);
        if(PoseFull) return;
        var added = kept ?? new LeashLine { Actor = leashed };
        added.Side = Math.Clamp(side, 0, 1);
        added.Skin = KnownSkin(skin);
        poseLeashes.Add((holder, added));
        Log.Act("leash", $"{names.Who(holder)} leashes {names.Who(leashed)} in GPose ({new OurText(TypePart(added.Skin))})");
        PoseLeashesChanged();
    }

    internal void PoseLeashAdd(nint holder, nint leashed, bool balloon) {
        PoseLeashAdd(holder, leashed, 1, balloon ? BalloonCord(PickedLook()) : PickedLook());
        foreach(var (h, line) in poseLeashes) if(h == holder && line.Actor == leashed) line.Balloon = balloon;
        PoseLeashesChanged();
    }

    internal void RemovePoseLeash(nint holder, nint leashed) {
        if(poseLeashes.RemoveAll(p => p.Holder == holder && p.Line.Actor == leashed) > 0) PoseLeashesChanged();
    }

    internal void SetPoseLengths(int length) {
        foreach(var (_, line) in poseLeashes) line.Length = Math.Clamp(length / 100f, 0.1f, 1f);
    }

    internal static void SetPoseLength(LeashLine line, float length) => line.Length = length;
    internal static void SetPoseLook(LeashLine line, string look) => line.Skin = look;

    internal void SetPoseHand(LeashLine line, int side) {
        if(line.Side == side) return;
        line.Side = side;
        PoseLeashesChanged();
    }

    // The leash window finishes the whole list before numbering the hands again.
    internal static void SwitchPoseHand(LeashLine line) => line.Side = 1 - line.Side;

    internal void FinishPoseEdit(int remove, bool changed) {
        if(remove >= 0) { poseLeashes.RemoveAt(remove); changed = true; }
        if(changed) PoseLeashesChanged();
    }

    /// <summary>(GPose) The leashes there numbered again (each hand's: first, second, third) and handed to the bone update.</summary>
    private void PoseLeashesChanged() {
        var taken = new Dictionary<(nint, int), int>();
        foreach(var (holder, line) in poseLeashes) {
            taken.TryGetValue((holder, line.Side), out var n);
            line.Slot = Math.Min(n, PerHand - 1);
            taken[(holder, line.Side)] = n + 1;
        }
        poseLeashesNow = poseLeashes.ToArray();
    }

    /// <summary>Every frame (UI): out of GPose - none of them; one of the two gone - that leash too.</summary>
    internal void UpdatePoseLeashes() {
        if(poseLeashes.Count == 0) return;
        if(!Client.IsGPosing) { poseLeashes.Clear(); PoseLeashesChanged(); return; }
        if(poseLeashes.RemoveAll(p => !ObjectAlive(p.Holder) || !ObjectAlive(p.Line.Actor)) > 0) PoseLeashesChanged();
    }
}
