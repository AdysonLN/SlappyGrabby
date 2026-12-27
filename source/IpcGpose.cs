using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Plugin.Ipc;
using static GrabbySlappy.IpcFields;

namespace GrabbySlappy;

// IPC version 2: GPose, all of it - what the DPS tab's Action list does between two actors there (a link), each actor's
// own settings, its crouch, coming, the presets - so another plugin can set a scene up in its own window. Actors by their
// object table index; an action by its place in that list. Out of GPose, or with something that can't be: the safe answer,
// nothing done (from another thread than the game's too: IpcGates.cs).
public sealed partial class Plugin {
    private ICallGateProvider<object>? ipcChanged;

    private void RegisterGposeIpc() {
        // (these: any time, from any thread)
        ipcGates.AddList("Gpose.Actions", () => GposeActions.PoseActions.Select(a => a.Label).ToList(), anyThread: true);
        ipcGates.Add<int, List<string>>("Gpose.Kinds", action => IpcActionOk(action) ? LinkKinds(GposeActions.PoseActions[action].Type).ToList() : new List<string>(), new List<string>(), anyThread: true);
        ipcGates.Add<int, string>("Gpose.Link.OptionsSchema", action => IpcSchema(IpcActionOk(action) ? IpcLinkFields(GposeActions.PoseActions[action].Type) : IpcNoFields), "[]", anyThread: true);
        ipcGates.Add("Gpose.Actor.SettingsSchema", () => IpcSchema(IpcProfileFields), "[]", anyThread: true);
        ipcGates.AddList("Gpose.Presets", () => dpsPresets.All.Select(p => p.Name).ToList(), anyThread: true);

        ipcGates.AddList("Gpose.Links", IpcLinks);
        ipcGates.Add<int, int, int, int, int>("Gpose.Link.Add", IpcLinkAdd, IpcInvalid);
        ipcGates.Add<int, int, int, bool>("Gpose.Link.Remove", IpcLinkRemove, false);
        ipcGates.AddAction("Gpose.Link.Clear", IpcLinkClear);
        ipcGates.Add<int, int, int, string>("Gpose.Link.Options", (doer, other, action) => IpcLinkOf(doer, other, action) is { } link && IpcLinkFields(link.Type) is { Length: > 0 } fields ? IpcValues(fields, link) : string.Empty, string.Empty);
        ipcGates.Add<int, int, int, string, bool>("Gpose.Link.SetOptions", IpcLinkSet, false);
        ipcGates.Add<int, int, int, (bool Ok, float Fx, float Fy, float Fz, float Tx, float Ty, float Tz)>("Gpose.Link.AlignPoints", IpcAlignPoints, default);

        ipcGates.Add<int, string>("Gpose.Actor.Settings", index => IpcGposeActor(index) is var actor and not 0 ? IpcActorSettings(actor) : string.Empty, string.Empty);
        ipcGates.Add<int, string, bool>("Gpose.Actor.SetSettings", IpcActorSet, false);
        ipcGates.Add<int, string>("Gpose.Actor.State", IpcActorState, string.Empty);
        ipcGates.Add<int, float, bool>("Gpose.Actor.SetCrouch", IpcActorCrouch, false);
        ipcGates.Add<int, bool>("Gpose.Actor.Climax", IpcActorClimax, false);
        ipcGates.Add<int, bool>("Gpose.Actor.PushOut", index => IpcActorToChange(index) is var actor and not 0 && drips.GposeActorFilled(actor) && hearts.GposeActorPushOut(actor), false);
        ipcGates.Add<int, bool>("Gpose.Actor.CleanUp", index => {
            if(IpcActorToChange(index) is not (var actor and not 0)) return false;
            keptFluid.AskClean(actor);
            return true;
        }, false);
        ipcGates.Add("Gpose.GroupClimax", IpcGroupClimax, false);

        ipcGates.Add<string, bool>("Gpose.Preset.Load", name => {
            // (GPose's settings kept apart from yours by now: a preset loaded there is GPose's only)
            return IpcGposeReady && actorSettings.HasSnapshot && dpsPresets.Apply(name);
        }, false);
        ipcGates.Add<string, bool>("Gpose.Preset.Save", name => {
            var trimmed = name?.Trim() ?? string.Empty;
            if(!IpcGposeReady || trimmed.Length is 0 or > 64) return false;
            dpsPresets.Save(trimmed, mainConfig);
            return true;
        }, false);
        ipcGates.Add<string, bool>("Gpose.Preset.Delete", name => IpcGposeReady && dpsPresets.Remove(name), false);

        ipcGates.AddAction<bool>("Gpose.ExternalTiming", on => { externalTiming = on; animationSync.ReleaseTimedByIpc(); });
        ipcChanged = IpcGates.Event("Gpose.Changed");
    }

    // ---------------------------------------------------------------- who, what

    // (Link.Add's answers)
    private const int IpcOk = 0, IpcDisabled = 1, IpcNotInGpose = 2, IpcActorRefused = 3, IpcRuleRefused = 4, IpcFull = 5, IpcInvalid = 6;

    /// <summary>In GPose, and the plugin's on: it can be changed.</summary>
    private bool IpcGposeReady => Client.IsGPosing && config.Enabled;

    /// <summary>That GPose actor - one the DPS tab offers (0: not).</summary>
    private nint IpcGposeActor(int index) => Client.IsGPosing && IpcActorAt(index) is var actor and not 0 && dpsActors.DpsPoseActors().Any(a => a.Address == actor) ? actor : 0;
    private nint IpcActorToChange(int index) => IpcGposeReady ? IpcGposeActor(index) : 0;

    internal static bool IpcActionOk(int action) => action >= 0 && action < GposeActions.PoseActions.Length;

    /// <summary>The ways an action can be done, picked as it's added (none: only the one).</summary>
    internal static string[] LinkKinds(int type) => type switch { 2 => CarryData.CarryOrderNames, 3 => HoldPoses.SceneHoldNames, 4 => LeashLooks, _ => Array.Empty<string>() };

    // ---------------------------------------------------------------- the links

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

    private List<GposeLink> SceneLinks() {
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

    private List<(int Doer, int Other, int Action, int Kind)> IpcLinks() {
        var list = new List<(int Doer, int Other, int Action, int Kind)>();
        if(!Client.IsGPosing) return list;
        var index = new Dictionary<nint, int>();
        foreach(var obj in Objects) index.TryAdd(obj.Address, obj.ObjectIndex);
        foreach(var l in SceneLinks())
            if(index.TryGetValue(l.Doer, out var doer) && index.TryGetValue(l.Other, out var other)) list.Add((doer, other, l.Action, l.Kind));
        return list;
    }

    private GposeLink? FindSceneLink(nint doer, nint other, int action) => SceneLinks().Find(l => l.Doer == doer && l.Other == other && l.Action == action);

    private GposeLink? IpcLinkOf(int doerIndex, int otherIndex, int action) =>
        Client.IsGPosing && IpcActorAt(doerIndex) is var doer and not 0 && IpcActorAt(otherIndex) is var other and not 0 ? FindSceneLink(doer, other, action) : null;

    private int IpcLinkAdd(int doerIndex, int otherIndex, int action, int kind) {
        if(!IpcActionOk(action)) return IpcInvalid;
        var type = GposeActions.PoseActions[action].Type;
        var kinds = LinkKinds(type);
        if(kinds.Length > 0 && (kind < 0 || kind >= kinds.Length)) return IpcInvalid;
        if(SceneLinkDisabled(type)) return IpcDisabled;
        if(!Client.IsGPosing) return IpcNotInGpose;
        var doer = IpcGposeActor(doerIndex);
        var other = IpcGposeActor(otherIndex);
        if(doer == 0 || other == 0) return IpcActorRefused;
        return AddSceneLink(doer, other, action, kind) switch {
            LinkResult.Added => IpcOk,
            LinkResult.Full => IpcFull,
            LinkResult.Invalid => IpcInvalid,
            _ => IpcRuleRefused,
        };
    }

    internal enum LinkResult { Added, Full, Invalid, Refused }

    private bool SceneLinkDisabled(int type) => !mainConfig.Enabled || (type is 0 or 1 or 6 && !mainConfig.DpsOn);

    private LinkResult AddSceneLink(nint doer, nint other, int action, int kind) {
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

    private bool IpcLinkRemove(int doerIndex, int otherIndex, int action) {
        if(IpcLinkOf(doerIndex, otherIndex, action) is not { } link) return false;
        EndSceneLink(link);
        DpsPoseByIpcPrune();
        return true;
    }

    private void IpcLinkClear() {
        if(!Client.IsGPosing) return;
        ClearSceneLinks();
        DpsPoseByIpcPrune();
    }

    private void ClearSceneLinks() {
        foreach(var link in SceneLinks()) EndSceneLink(link);
    }

    private void EndSceneLink(GposeLink link) {
        switch(link.Type) {
            case 0 or 1 or 6: posedDps.Remove(link.Dps); break;
            case 2: carrying.SceneCarryRemove(link.Doer, link.Other); break;
            case 3: holds.GposeHandLetGo(link.Doer, link.Other); break;
            default: leashes.RemovePoseLeash(link.Doer, link.Other); break;
        }
    }

    private bool IpcLinkSet(int doerIndex, int otherIndex, int action, string json) {
        if(!IpcGposeReady || IpcLinkOf(doerIndex, otherIndex, action) is not { } link || IpcLinkFields(link.Type) is not { Length: > 0 } fields || IpcRead(fields, json) is not { } values) return false;
        foreach(var (field, value) in values) field.Set(link, value);
        return true;
    }

    // ---------------------------------------------------------------- the actors

    // (among the values, no field: the points of its spots that are where they were measured, not set by anyone)
    private const string IpcMeasured = "measuredSpots";

    /// <summary>An actor's settings. Its spots' middle and inside points as they are on that body: left as they come, on a
    /// measured one, they're on its canal or in its mouth, not where the numbers kept say (as the sliders have it). Which those
    /// are is told too: all of it kept and sent back later - a scene's - leaves them as they come, on whatever body it is then.</summary>
    private string IpcActorSettings(nint actor) {
        var own = SettingsFor(actor);
        var measured = new List<(string Key, Vector3 At)>();
        var seen = new DpsHole[3];
        for(var i = 0; i < 3; i++) {
            var set = HoleIn(own, i);
            var hole = seen[i] = CopyHole(set);
            var (mid, inside) = IpcSpotMeasured(actor, i, set);
            if(mid is { } m) measured.Add((IpcSpotKeys[i] + "Mid", hole.Mid = m));
            if(inside is { } n) measured.Add((IpcSpotKeys[i] + "Inside", hole.Inside = n));
        }
        return IpcValues(IpcProfileFields, own.WithSpots(seen), w => {
            if(measured.Count == 0) return;
            w.WriteStartObject(IpcMeasured);
            foreach(var (key, at) in measured) {
                w.WriteStartArray(key);
                w.WriteNumberValue(at.X); w.WriteNumberValue(at.Y); w.WriteNumberValue(at.Z);
                w.WriteEndArray();
            }
            w.WriteEndObject();
        });
    }

    /// <summary>A spot's middle and inside points where they're measured to be (within what can be set) - null: as set.</summary>
    private (Vector3? Mid, Vector3? Inside) IpcSpotMeasured(nint actor, int which, DpsHole hole) {
        var (mid, inside) = measuredSpots.Inner(actor, which, hole);
        return (IpcSame(mid, hole.Mid) ? null : Vector3.Clamp(mid, -IpcMidMost, IpcMidMost), IpcSame(inside, hole.Inside) ? null : Vector3.Clamp(inside, -IpcInsideMost, IpcInsideMost));
    }

    /// <summary>(Half a step of theirs)</summary>
    internal static bool IpcSame(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < 0.0005f;

    /// <summary>What's sent goes from what was told: a spot's point that's moved goes from where it is on that body, and the
    /// rest of the spot stays there (as with the sliders: SpotSlider, KeepSpot); one sent back as it was told is still as it was.</summary>
    private void IpcActorPut(nint actor, Settings own, List<(IpcField<Settings> Field, double Value)> values, string json) {
        var before = new (DpsHole Set, Vector3 At, Vector3? Mid, Vector3? Inside)[3];
        for(var i = 0; i < 3; i++) {
            var set = CopyHole(HoleIn(own, i));
            var (mid, inside) = IpcSpotMeasured(actor, i, set);
            before[i] = (set, measuredSpots.At(actor, i, set), mid, inside);
        }
        for(var i = 0; i < 3; i++) (HoleIn(own, i).Mid, HoleIn(own, i).Inside) = (before[i].Mid ?? before[i].Set.Mid, before[i].Inside ?? before[i].Set.Inside);
        foreach(var (field, value) in values) field.Set(own, value);
        var told = IpcMeasuredRead(json);
        for(var i = 0; i < 3; i++) {
            var hole = HoleIn(own, i);
            var (set, at, mid, inside) = before[i];
            // (its start moved: the rest kept where it was - but the mouth's, that's where the face has it)
            var moved = i != 2 && (!IpcSame(hole.StartBy, set.StartBy) || MathF.Abs(hole.InOut - set.InOut) >= 0.0005f);
            if(moved) hole.At = at;
            if(told.TryGetValue(IpcSpotKeys[i] + "Mid", out var midTold) && IpcSame(hole.Mid, midTold) && MathF.Abs(hole.MidAlong - dpsDefaults[i].MidAlong) < 0.0005f) hole.Mid = dpsDefaults[i].Mid;
            else if(mid is { } m && IpcSame(hole.Mid, m) && MathF.Abs(hole.MidAlong - set.MidAlong) < 0.0005f && !moved) hole.Mid = set.Mid;
            if(told.TryGetValue(IpcSpotKeys[i] + "Inside", out var insideTold) && IpcSame(hole.Inside, insideTold)) hole.Inside = dpsDefaults[i].Inside;
            else if(inside is { } n && IpcSame(hole.Inside, n)) hole.Inside = set.Inside;
        }
    }

    internal static Dictionary<string, Vector3> IpcMeasuredRead(string json) {
        var found = new Dictionary<string, Vector3>();
        using var doc = JsonDocument.Parse(json);
        if(!doc.RootElement.TryGetProperty(IpcMeasured, out var spots) || spots.ValueKind != JsonValueKind.Object) return found;
        foreach(var spot in spots.EnumerateObject()) {
            if(spot.Value.ValueKind != JsonValueKind.Array || spot.Value.GetArrayLength() != 3) continue;
            var at = new float[3];
            var n = 0;
            foreach(var v in spot.Value.EnumerateArray()) if(v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var number) && float.IsFinite(number)) at[n++] = number;
            if(n == 3) found[spot.Name] = new(at[0], at[1], at[2]);
        }
        return found;
    }

    private bool IpcActorSet(int index, string json) {
        var actor = IpcActorToChange(index);
        if(actor == 0 || IpcRead(IpcProfileFields, json) is not { } values) return false;
        // (none of its own yet - or yours themselves, on your own character: a copy of yours to start from)
        var own = SettingsFor(actor);
        if(ReferenceEquals(own, mainConfig)) own = actorSettings.StartProfile(actor);
        IpcActorPut(actor, own, values, json);
        actorStyles.RebuildStyle(actorSettings, actor);
        return true;
    }

    private string IpcActorState(int index) {
        if(!Client.IsGPosing || IpcActorAt(index) is not (var actor and not 0) || Objects[index] is not Dalamud.Game.ClientState.Objects.Types.ICharacter) return string.Empty;
        var offered = IpcGposeActor(index) != 0;
        return IpcJson(w => {
            w.WriteStartObject();
            w.WriteBoolean("offered", offered);
            w.WriteBoolean("hasPenis", offered && climaxes.GposeActorHasPenis(actor));
            // (every spot's somewhere, as it comes: these are the ones set up on this body)
            w.WriteStartArray("holes");
            if(offered) for(var i = 0; i < 3; i++) if(IpcHoleSetUp(holeSpots.For(actor, i), i)) w.WriteStringValue(DpsNames[i]);
            w.WriteEndArray();
            w.WriteNumber("crouch", offered ? MathF.Round(crouching.Level(actor), 3) : 0f);
            w.WriteBoolean("canCrouch", offered && config.Enabled && !Seated(actor));
            w.WriteEndObject();
        });
    }

    private bool IpcHoleSetUp(DpsHole hole, int which) => hole.Set && (hole.At != dpsDefaults[which].At || hole.Way != dpsDefaults[which].Way);

    private bool IpcActorCrouch(int index, float level) {
        var actor = IpcActorToChange(index);
        if(actor == 0 || !float.IsFinite(level) || Seated(actor)) return false;
        level = Math.Clamp(level, 0f, Crouching.Top);
        crouching.Set(actor, level);
        return true;
    }

    /// <summary>As the heart's Cum with that actor targeted.</summary>
    private bool IpcActorClimax(int index) {
        var actor = IpcActorToChange(index);
        if(actor == 0) return false;
        var me = SelfActor()?.Address ?? 0;
        var now = clock.Elapsed.TotalSeconds;
        if(actor == me && (climaxes.ClimaxOn || climaxes.SoloSeqOn)) return false;
        climaxes.HeartCumFor(actor, me, now);
        return true;
    }

    /// <summary>As the big heart in a DPS: everyone posed in one comes together.</summary>
    private bool IpcGroupClimax() {
        if(!IpcGposeReady || SelfActor() == null || SelfLalafell || sequence.SequenceOn || dpsSpeeds.Group().Count == 0) return false;
        hearts.HeartClimax(true, clock.Elapsed.TotalSeconds);
        return sequence.SequenceOn;
    }

    // ---------------------------------------------------------------- whose timing it is

    private bool externalTiming;   // (the other plugin plays the animations: no DPS posed in GPose is started over, sped up or lined up here - whoever put it there)
    private bool TimingIsTheirs => externalTiming && Client.IsGPosing;

    /// <summary>In a DPS posed in GPose, the timing the other plugin's: how fast and from where it plays isn't ours.</summary>
    private bool PoseTimedByIpc(nint actor) => TimingIsTheirs && posedDps.All.Any(p => p.Giver == actor || p.Receiver == actor);

    /// <summary>In a DPS the other plugin posed itself, whoever has the timing.</summary>
    private bool PosedByIpc(nint actor) => dpsPoseByIpc.Any(k => k.Giver == actor || k.Receiver == actor);

    /// <summary>...or held by an animation of its (AnimSync.cs): not started over here.</summary>
    private bool TimedByIpc(nint actor) => animationSync.AnimHeld(actor) || PoseTimedByIpc(actor);

    /// <summary>...and how fast it plays its too: no DPS speed, no climax sequence on it.</summary>
    private bool SpeedByIpc(nint actor) => animationSync.HoldsSpeed(actor) || PoseTimedByIpc(actor);

    // ---------------------------------------------------------------- told when something's changed

    private bool ipcWasPosing;
    private int ipcSceneWas;          // (the links and how they're set, the crouches - as last told)
    private int? ipcSettingsWere;     // (...the actors' settings, the presets)
    private volatile bool ipcSettingsTouched = true;   // (some of them saved or put on since: looked through again)
    private double ipcSaveAt = -1;

    /// <summary>(A setting of yours set over IPC) saved once it's stopped moving - not on every step of a slider.</summary>
    private void IpcSaveSoon() => ipcSaveAt = clock.Elapsed.TotalSeconds + 1;

    /// <summary>(Every frame) what's changed since the last - here or over IPC: told once.</summary>
    private void IpcGposeTick() {
        var posing = Client.IsGPosing;
        if(ipcWasPosing && !posing) externalTiming = false;
        ipcWasPosing = posing;
        if(ipcSaveAt >= 0 && clock.Elapsed.TotalSeconds >= ipcSaveAt) { ipcSaveAt = -1; Save(); }
        var changed = false;
        // (nobody listening: not looked through - whoever starts to is told if it's another by then)
        var scene = !posing ? 0 : ipcChanged?.SubscriptionCount > 0 ? IpcSceneHash() : ipcSceneWas;
        if(scene != ipcSceneWas) { ipcSceneWas = scene; changed = true; }
        // (not before the first GPose: nobody's settings are asked for till then - told as it begins)
        if(ipcSettingsTouched && (posing || ipcSettingsWere != null)) {
            ipcSettingsTouched = false;
            var settings = IpcSettingsHash();
            changed |= ipcSettingsWere != settings;
            ipcSettingsWere = settings;
        }
        if(changed) ipcChanged?.SendMessage();
    }

    private int IpcSceneHash() {
        var hash = new HashCode();
        var any = false;
        foreach(var l in SceneLinks()) {
            any = true;
            hash.Add((l.Doer, l.Other, l.Action, l.Kind));
            foreach(var f in IpcLinkFields(l.Type)) hash.Add(f.Get(l));
        }
        foreach(var one in crouching.All().OrderBy(c => c.Actor)) { any = true; hash.Add(one); }
        return any ? hash.ToHashCode() : 0;
    }

    private int IpcSettingsHash() {
        var hash = new HashCode();
        void Of(Settings s) {
            foreach(var f in IpcProfileFields) hash.Add(f.Get(s));
            for(var i = 0; i < 3; i++) { var hole = HoleIn(s, i); hash.Add((hole.At, hole.Way)); }
        }
        Of(mainConfig);
        foreach(var (actor, own) in actorSettings.Profiles) { hash.Add(actor); Of(own); }
        foreach(var preset in dpsPresets.All) { hash.Add(preset.Name); hash.Add(preset.Settings); hash.Add(preset.Pairs.Count); }
        return hash.ToHashCode();
    }
}
