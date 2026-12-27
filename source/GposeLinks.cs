using System;
using System.Collections.Generic;

namespace GrabbySlappy;

// The GPose action list brings together links kept by four features.
internal sealed class GposeLinks(Settings mainConfig, PosedDps posedDps, Carrying carrying, Holds holds, HoldPoses holdPoses, Leashes leashes) {
    /// <summary>The ways an action can be done, picked as it's added (none: only the one).</summary>
    internal static string[] LinkKinds(int type) => type switch { 2 => CarryData.CarryOrderNames, 3 => HoldPoses.SceneHoldNames, 4 => LeashLooks, _ => Array.Empty<string>() };

    /// <summary>One thing going between two actors in GPose - the one doing it, the other, which action.</summary>
    internal sealed class GposeLink(nint doer, nint other, int action, (nint Giver, nint Receiver, int Hole) dps,
        SceneCarry? carry, LeashLine? line, HoldPoses holdPoses, Leashes leashes, Settings mainConfig) {
        internal nint Doer => doer;
        internal nint Other => other;
        internal int Action => action;
        internal int Type => GposeActions.PoseActions[action].Type;
        internal (nint Giver, nint Receiver, int Hole) Dps => dps;   // (as the DPS list has it)

        // (a hand's kind is already in its action)
        internal int Kind {
            get => Type switch { 2 => carry!.Way, 3 => holdPoses.SceneHoldPick(doer, other), 4 => LeashLookOf(line!), _ => 0 };
            set {
                switch(Type) {
                    case 2: carry!.Way = value; break;
                    case 3: holdPoses.SceneHoldPickSet(doer, other, value); break;
                    case 4 when Kind != value: Leashes.SetPoseLook(line!, LeashLook(line!.Skin, value)); break;
                }
            }
        }

        internal float NudgeLeft { get => carry!.Nudge.X; set => carry!.Nudge.X = value; }
        internal float NudgeUp { get => carry!.Nudge.Y; set => carry!.Nudge.Y = value; }
        internal float NudgeForward { get => carry!.Nudge.Z; set => carry!.Nudge.Z = value; }
        internal float Tip { get => carry!.Turn.X; set => carry!.Turn.X = value; }
        internal float Turn { get => carry!.Turn.Y; set => carry!.Turn.Y = value; }
        internal float Roll { get => carry!.Turn.Z; set => carry!.Turn.Z = value; }

        internal float Length { get => line!.Length; set => Leashes.SetPoseLength(line!, value); }
        internal int Hand { get => line!.Side; set => leashes.SetPoseHand(line!, value); }
        // (where it's clipped is picked with the mouse, on the one on it: only taken back from here)
        internal bool ClipMoved { get => line!.SpotRest != null; set { if(!value) Leashes.ClipBack(line!); } }
        internal float ChainScale { get => mainConfig.LeashChainScale; set => mainConfig.LeashChainScale = value; }
        internal float Clearance { get => mainConfig.LeashClearance; set => mainConfig.LeashClearance = value; }
    }

    internal List<GposeLink> SceneLinks() {
        var links = new List<GposeLink>();
        void Add(nint doer, nint other, int type, int hole = 0, int kind = 0,
            (nint Giver, nint Receiver, int Hole) dps = default, SceneCarry? carry = null, LeashLine? line = null) {
            var action = Array.FindIndex(GposeActions.PoseActions, a => a.Type == type && a.Hole == hole && a.Kind == kind);
            if(action >= 0) links.Add(new GposeLink(doer, other, action, dps, carry, line, holdPoses, leashes, mainConfig));
        }
        foreach(var one in posedDps.All) {
            var (giver, receiver, hole) = one;
            // (a hand, a rimjob: the list has the one it's done to first)
            if(DpsLink.Hand(hole)) Add(receiver, giver, 1, hole == DpsLeftHand ? 0 : 1, posedDps.KindOf(one), one);
            else if(posedDps.DpsPoseRim(giver, receiver, hole)) Add(receiver, giver, 6, dps: one);
            else Add(giver, receiver, 0, hole, dps: one);
        }
        foreach(var c in carrying.SceneCarries) Add(c.Carrier, c.Carried, 2, carry: c);
        foreach(var (giver, receiver) in holds.GposeHandPairs()) Add(giver, receiver, 3);
        foreach(var (holder, line) in leashes.Posed) Add(holder, line.Actor, line.Balloon ? 5 : 4, line: line);
        return links;
    }

    internal GposeLink? FindSceneLink(nint doer, nint other, int action) => SceneLinks().Find(l => l.Doer == doer && l.Other == other && l.Action == action);

    internal enum LinkResult { Added, Full, Invalid, Refused }

    internal bool SceneLinkDisabled(int type) => !mainConfig.Enabled || (type is 0 or 1 or 6 && !mainConfig.DpsOn);

    internal LinkResult AddSceneLink(nint doer, nint other, int action, int kind) {
        var act = GposeActions.PoseActions[action];
        if(doer == other && act.Type != 1) return LinkResult.Invalid;
        var full = false;
        switch(act.Type) {
            case 0 or 1 or 6:
                var pair = act.Type == 0 ? (doer, other, act.Hole) : (other, doer, act.Type == 6 ? 2 : act.Hole == 0 ? DpsLeftHand : DpsRightHand);
                posedDps.ForgetKind(pair);   // (the same two the other way, a rimjob for a mouth: not still that)
                if(act.Type == 0) posedDps.Add(doer, other, act.Hole);
                else if(act.Type == 1) posedDps.DpsPoseAddHand(doer, other, act.Hole, act.Kind);
                else posedDps.DpsPoseAddRim(doer, other);
                full = posedDps.All.Count >= 16;
                break;
            case 2:
                carrying.SceneCarryAdd(doer, other, kind);
                full = carrying.SceneCarryFull;
                break;
            case 3:
                holdPoses.SceneHoldPickSet(doer, other, kind);
                if(FindSceneLink(doer, other, action) == null) holds.GposeHandHold(doer, other);
                break;
            case 4 or 5:
                leashes.GposeLeashAdd(doer, other, act.Type == 5);
                foreach(var (holder, line) in leashes.Posed) if(act.Type == 4 && holder == doer && line.Actor == other) Leashes.SetPoseLook(line, LeashLook(line.Skin, kind));
                full = leashes.PoseFull;
                break;
        }
        return FindSceneLink(doer, other, action) != null ? LinkResult.Added : full ? LinkResult.Full : LinkResult.Refused;
    }

    internal void ClearSceneLinks() {
        foreach(var link in SceneLinks()) EndSceneLink(link);
    }

    internal void EndSceneLink(GposeLink link) {
        switch(link.Type) {
            case 0 or 1 or 6: posedDps.Remove(link.Dps); break;
            case 2: carrying.SceneCarryRemove(link.Doer, link.Other); break;
            case 3: holds.GposeHandLetGo(link.Doer, link.Other); break;
            default: leashes.RemovePoseLeash(link.Doer, link.Other); break;
        }
    }

    internal bool AddSceneDps(nint giver, nint receiver, int spot) {
        // (a link removed since the last frame still has its kind until the next one)
        var link = (giver, receiver, spot);
        if(!posedDps.Contains(link)) posedDps.ForgetKind(link);
        posedDps.Add(giver, receiver, spot);
        return posedDps.Contains(link);   // (16 already: not added)
    }

    private static string[] LeashLooks => leashLooks ??= Array.ConvertAll(LeashSkins, s => s.Name);
    private static string[]? leashLooks;
    private static int LeashLookOf(LeashLine line) => Math.Max(Array.FindIndex(LeashSkins, s => s.Id == SkinPart(line.Skin)), 0);
    /// <summary>That look, on a leash of the type (and with the handle) it had.</summary>
    private static string LeashLook(string had, int look) => KnownSkin(LookKey(TypePart(had), LeashSkins[look].Id, HandlePart(had)));
}
