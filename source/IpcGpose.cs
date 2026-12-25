using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Plugin.Ipc;

namespace GrabbySlappy;

// IPC version 2: GPose, all of it - what the DPS tab's Action list does between two actors there (a link), each actor's
// own settings, its crouch, coming, the presets - so another plugin can set a scene up in its own window. Actors by their
// object table index; an action by its place in that list. Out of GPose, not on the game's thread, or with something that
// can't be: the safe answer, nothing done.
public sealed partial class Plugin {
    private readonly List<Action> ipcGposeOff = new();   // (what's registered: taken off again)
    private ICallGateProvider<object>? ipcChanged;

    private void RegisterGposeIpc() {
        void Func<T>(string name, Func<T> body, T otherwise) { var p = Interface.GetIpcProvider<T>(Gate(name)); p.RegisterFunc(() => IpcTry(name, body, otherwise)); ipcGposeOff.Add(p.UnregisterFunc); }
        void Func1<A, T>(string name, Func<A, T> body, T otherwise) { var p = Interface.GetIpcProvider<A, T>(Gate(name)); p.RegisterFunc(a => IpcTry(name, () => body(a), otherwise)); ipcGposeOff.Add(p.UnregisterFunc); }
        void Func2<A, B, T>(string name, Func<A, B, T> body, T otherwise) { var p = Interface.GetIpcProvider<A, B, T>(Gate(name)); p.RegisterFunc((a, b) => IpcTry(name, () => body(a, b), otherwise)); ipcGposeOff.Add(p.UnregisterFunc); }
        void Func3<A, B, C, T>(string name, Func<A, B, C, T> body, T otherwise) { var p = Interface.GetIpcProvider<A, B, C, T>(Gate(name)); p.RegisterFunc((a, b, c) => IpcTry(name, () => body(a, b, c), otherwise)); ipcGposeOff.Add(p.UnregisterFunc); }
        void Func4<A, B, C, D, T>(string name, Func<A, B, C, D, T> body, T otherwise) { var p = Interface.GetIpcProvider<A, B, C, D, T>(Gate(name)); p.RegisterFunc((a, b, c, d) => IpcTry(name, () => body(a, b, c, d), otherwise)); ipcGposeOff.Add(p.UnregisterFunc); }
        static string Gate(string name) => "GrabbySlappy.Gpose." + name;

        // (these: any time)
        Func("Actions", () => OptionsWindow.PoseActions.Select(a => a.Label).ToList(), new List<string>());
        Func1<int, List<string>>("Kinds", action => IpcActionOk(action) ? IpcKinds(OptionsWindow.PoseActions[action].Type).ToList() : new List<string>(), new List<string>());
        Func1<int, string>("Link.OptionsSchema", action => IpcSchema(IpcActionOk(action) ? IpcLinkFields(OptionsWindow.PoseActions[action].Type) : IpcNoFields), "[]");
        Func("Actor.SettingsSchema", () => IpcSchema(IpcProfileFields), "[]");
        Func("Presets", () => (mainConfig.DpsPresets ?? new List<DpsPreset>()).Select(p => p.Name).ToList(), new List<string>());

        Func("Links", IpcLinks, new List<(int Doer, int Other, int Action, int Kind)>());
        Func4<int, int, int, int, int>("Link.Add", IpcLinkAdd, IpcInvalid);
        Func3<int, int, int, bool>("Link.Remove", IpcLinkRemove, false);
        var clear = Interface.GetIpcProvider<object>(Gate("Link.Clear"));
        clear.RegisterAction(() => IpcTry("Link.Clear", IpcLinkClear));
        ipcGposeOff.Add(clear.UnregisterAction);
        Func3<int, int, int, string>("Link.Options", (doer, other, action) => IpcLinkOf(doer, other, action) is { } link && IpcLinkFields(link.Type) is { Length: > 0 } fields ? IpcValues(fields, link) : string.Empty, string.Empty);
        Func4<int, int, int, string, bool>("Link.SetOptions", IpcLinkSet, false);
        Func3<int, int, int, (bool Ok, float Fx, float Fy, float Fz, float Tx, float Ty, float Tz)>("Link.AlignPoints", IpcAlignPoints, default);

        Func1<int, string>("Actor.Settings", index => IpcGposeActor(index) is var actor and not 0 ? IpcActorSettings(actor) : string.Empty, string.Empty);
        Func2<int, string, bool>("Actor.SetSettings", IpcActorSet, false);
        Func1<int, string>("Actor.State", IpcActorState, string.Empty);
        Func2<int, float, bool>("Actor.SetCrouch", IpcActorCrouch, false);
        Func1<int, bool>("Actor.Climax", IpcActorClimax, false);
        Func1<int, bool>("Actor.PushOut", index => IpcActorToChange(index) is var actor and not 0 && GposeActorFilled(actor) && GposeActorPushOut(actor), false);
        Func1<int, bool>("Actor.CleanUp", index => {
            if(IpcActorToChange(index) is not (var actor and not 0)) return false;
            keptCleanActorsAsked.Enqueue(actor);
            return true;
        }, false);
        Func("GroupClimax", IpcGroupClimax, false);

        Func1<string, bool>("Preset.Load", name => {
            // (GPose's settings kept apart from yours by now: a preset loaded there is GPose's only)
            if(!IpcGposeReady || gposeMineBefore == null || IpcPreset(name) is not (var at and >= 0) || mainConfig.DpsPresets?[at] is not { } preset) return false;
            // (into yours - not whoever's settings the window happens to show)
            var editing = gposeEditing;
            gposeEditing = 0;
            try { DpsPresetLoad(preset); } finally { gposeEditing = editing; }
            dpsPresetPicked = at;
            dpsPresetName = preset.Name;
            return true;
        }, false);
        Func1<string, bool>("Preset.Save", name => {
            var trimmed = name?.Trim() ?? string.Empty;
            if(!IpcGposeReady || trimmed.Length is 0 or > 64) return false;
            var editing = gposeEditing;
            gposeEditing = 0;   // (yours, as Load)
            try { DpsPresetSaveAs(trimmed); } finally { gposeEditing = editing; }
            return true;
        }, false);
        Func1<string, bool>("Preset.Delete", name => {
            if(!IpcGposeReady || IpcPreset(name) is not (var at and >= 0)) return false;
            DpsPresetRemove(at);
            return true;
        }, false);

        var timing = Interface.GetIpcProvider<bool, object>(Gate("ExternalTiming"));
        timing.RegisterAction(on => IpcTry("ExternalTiming", () => {
            if(!Framework.IsInFrameworkUpdateThread) return;
            externalTiming = on;
            ReleaseTimedByIpc();
        }));
        ipcGposeOff.Add(timing.UnregisterAction);
        ipcChanged = Interface.GetIpcProvider<object>(Gate("Changed"));
    }

    // ---------------------------------------------------------------- who, what

    // (Link.Add's answers)
    private const int IpcOk = 0, IpcDisabled = 1, IpcNotInGpose = 2, IpcActorRefused = 3, IpcRuleRefused = 4, IpcFull = 5, IpcInvalid = 6;

    /// <summary>In GPose, on the game's thread - what's there can be read.</summary>
    private bool IpcInGpose => Framework.IsInFrameworkUpdateThread && Client.IsGPosing;
    /// <summary>...and the plugin's on: it can be changed.</summary>
    private bool IpcGposeReady => IpcInGpose && config.Enabled;

    /// <summary>That GPose actor - one the DPS tab offers (0: not).</summary>
    private nint IpcGposeActor(int index) => IpcInGpose && IpcActorAt(index) is var actor and not 0 && DpsPoseActors().Any(a => a.Address == actor) ? actor : 0;
    private nint IpcActorToChange(int index) => IpcGposeReady ? IpcGposeActor(index) : 0;

    internal static bool IpcActionOk(int action) => action >= 0 && action < OptionsWindow.PoseActions.Length;

    /// <summary>The ways an action can be done, picked as it's added (none: only the one).</summary>
    internal static string[] IpcKinds(int type) => type switch { 2 => SettingsWindow.CarryOrderNames, 3 => SceneHoldNames, 4 => IpcLeashLooks, _ => Array.Empty<string>() };

    private int IpcPreset(string? name) => name == null || mainConfig.DpsPresets == null ? -1 : mainConfig.DpsPresets.FindIndex(p => p.Name == name.Trim());

    // ---------------------------------------------------------------- the links

    /// <summary>One thing going between two actors in GPose - the one doing it, the other, which action.</summary>
    internal sealed class IpcLink {
        public nint Doer, Other;
        public int Action, Kind;
        public int Type => OptionsWindow.PoseActions[Action].Type;
        public SceneCarry? Carry;
        public LeashLine? Line;
        public (nint Giver, nint Receiver, int Hole) Dps;   // (as the DPS list has it)
    }

    private List<IpcLink> IpcLinksNow() {
        var links = new List<IpcLink>();
        void Add(IpcLink link, int type, int hole = 0, int kind = 0) {
            link.Action = Array.FindIndex(OptionsWindow.PoseActions, a => a.Type == type && a.Hole == hole && a.Kind == kind);
            if(link.Action >= 0) links.Add(link);
        }
        foreach(var one in dpsPose) {
            var (giver, receiver, hole) = one;
            // (a hand, a rimjob: the list has the one it's done to first)
            if(DpsHand(hole)) Add(new IpcLink { Doer = receiver, Other = giver, Dps = one }, 1, hole == DpsLeftHand ? 0 : 1, dpsPoseKinds.GetValueOrDefault(one));
            else if(DpsPoseRim(giver, receiver, hole)) Add(new IpcLink { Doer = receiver, Other = giver, Dps = one }, 6);
            else Add(new IpcLink { Doer = giver, Other = receiver, Dps = one }, 0, hole);
        }
        foreach(var c in sceneCarries) Add(new IpcLink { Doer = c.Carrier, Other = c.One.Target, Carry = c, Kind = Math.Max(Array.IndexOf(CarryData.Order, c.One.Kind), 0) }, 2);
        // (a hand just asked for: there already - it's taken at the next bone update)
        foreach(var (giver, receiver) in GposeHandHolds().Select(h => (h.Giver, h.Receiver)).Concat(gposeHandAsks).Distinct().ToList())
            Add(new IpcLink { Doer = giver, Other = receiver, Kind = SceneHoldPick(giver, receiver) }, 3);
        foreach(var (holder, line) in poseLeashes) Add(new IpcLink { Doer = holder, Other = line.Actor, Line = line, Kind = line.Balloon ? 0 : IpcLeashLookOf(line) }, line.Balloon ? 5 : 4);
        return links;
    }

    private List<(int Doer, int Other, int Action, int Kind)> IpcLinks() {
        var list = new List<(int Doer, int Other, int Action, int Kind)>();
        if(!IpcInGpose) return list;
        var index = new Dictionary<nint, int>();
        foreach(var obj in Objects) index.TryAdd(obj.Address, obj.ObjectIndex);
        foreach(var l in IpcLinksNow())
            if(index.TryGetValue(l.Doer, out var doer) && index.TryGetValue(l.Other, out var other)) list.Add((doer, other, l.Action, l.Kind));
        return list;
    }

    private IpcLink? IpcFind(nint doer, nint other, int action) => IpcLinksNow().Find(l => l.Doer == doer && l.Other == other && l.Action == action);

    private IpcLink? IpcLinkOf(int doerIndex, int otherIndex, int action) =>
        IpcInGpose && IpcActorAt(doerIndex) is var doer and not 0 && IpcActorAt(otherIndex) is var other and not 0 ? IpcFind(doer, other, action) : null;

    private int IpcLinkAdd(int doerIndex, int otherIndex, int action, int kind) {
        if(!Framework.IsInFrameworkUpdateThread || !IpcActionOk(action)) return IpcInvalid;
        var act = OptionsWindow.PoseActions[action];
        var kinds = IpcKinds(act.Type);
        if(kinds.Length > 0 && (kind < 0 || kind >= kinds.Length)) return IpcInvalid;
        if(!config.Enabled || (act.Type is 0 or 1 or 6 && !config.DpsOn)) return IpcDisabled;
        if(!Client.IsGPosing) return IpcNotInGpose;
        var doer = IpcGposeActor(doerIndex);
        var other = IpcGposeActor(otherIndex);
        if(doer == 0 || other == 0) return IpcActorRefused;
        if(doer == other && act.Type != 1) return IpcInvalid;
        var full = false;
        switch(act.Type) {
            case 0 or 1 or 6:
                var pair = act.Type == 0 ? (doer, other, act.Hole) : (other, doer, act.Type == 6 ? 2 : act.Hole == 0 ? DpsLeftHand : DpsRightHand);
                dpsPoseKinds.Remove(pair);   // (the same two the other way, a rimjob for a mouth: not still that)
                if(act.Type == 0) DpsPoseAdd(doer, other, act.Hole);
                else if(act.Type == 1) DpsPoseAddHand(doer, other, act.Hole, act.Kind);
                else DpsPoseAddRim(doer, other);
                full = dpsPose.Count >= 16;
                break;
            case 2:
                SceneCarryAdd(doer, other);
                foreach(var c in sceneCarries) if(c.Carrier == doer && c.One.Target == other) c.One.Kind = CarryData.Order[kind];
                full = sceneCarries.Count >= 8;
                break;
            case 3:
                SceneHoldPickSet(doer, other, kind);
                if(IpcFind(doer, other, action) == null) GposeHandHold(doer, other);
                break;
            case 4 or 5:
                GposeLeashAdd(doer, other, act.Type == 5);
                foreach(var (holder, line) in poseLeashes) if(act.Type == 4 && holder == doer && line.Actor == other) line.Skin = IpcLeashLook(line.Skin, kind);
                full = poseLeashes.Count >= 12;
                break;
        }
        return IpcFind(doer, other, action) != null ? IpcOk : full ? IpcFull : IpcRuleRefused;
    }

    private bool IpcLinkRemove(int doerIndex, int otherIndex, int action) {
        if(IpcLinkOf(doerIndex, otherIndex, action) is not { } link) return false;
        IpcLinkEnd(link);
        DpsPoseByIpcPrune();
        return true;
    }

    private void IpcLinkClear() {
        if(!IpcInGpose) return;
        foreach(var link in IpcLinksNow()) IpcLinkEnd(link);
        DpsPoseByIpcPrune();
    }

    private void IpcLinkEnd(IpcLink link) {
        switch(link.Type) {
            case 0 or 1 or 6: dpsPose.Remove(link.Dps); break;
            case 2: SceneCarryRemove(link.Doer, link.Other); break;
            case 3:
                // (asked for and not taken yet: not taken)
                for(var n = gposeHandAsks.Count; n > 0 && gposeHandAsks.TryDequeue(out var ask); n--) if(ask != (link.Doer, link.Other)) gposeHandAsks.Enqueue(ask);
                foreach(var (giver, receiver, hold) in GposeHandHolds()) if(giver == link.Doer && receiver == link.Other) hold.Releasing = true;
                break;
            default: GposeLeashRemove(link.Doer, link.Other); break;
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
        var (mid, inside) = HoleInner(actor, which, hole);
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
            before[i] = (set, HoleAt(actor, i, set), mid, inside);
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
        if(!gposeSettings.TryGetValue(actor, out var own) || ReferenceEquals(own, mainConfig)) {
            gposeSettings[actor] = own = CopyOfMySettings();
            // (your own actor, targeted: the window showed yours for it - its own now)
            if(gposeEditing == 0 && gposeTargetSeen == actor && GposeSelfCopy()?.Address == actor) gposeEditing = actor;
        }
        IpcActorPut(actor, own, values, json);
        RebuildStyle(actor);
        return true;
    }

    private string IpcActorState(int index) {
        if(!IpcInGpose || IpcActorAt(index) is not (var actor and not 0) || Objects[index] is not Dalamud.Game.ClientState.Objects.Types.ICharacter) return string.Empty;
        var offered = IpcGposeActor(index) != 0;
        return IpcJson(w => {
            w.WriteStartObject();
            w.WriteBoolean("offered", offered);
            w.WriteBoolean("hasPenis", offered && GposeActorHasPenis(actor));
            // (every spot's somewhere, as it comes: these are the ones set up on this body)
            w.WriteStartArray("holes");
            if(offered) for(var i = 0; i < 3; i++) if(IpcHoleSetUp(DpsHoleFor(actor, i), i)) w.WriteStringValue(DpsNames[i]);
            w.WriteEndArray();
            w.WriteNumber("crouch", offered ? MathF.Round(CrouchLevelOf(actor), 3) : 0f);
            w.WriteBoolean("canCrouch", offered && config.Enabled && !Seated(actor));
            w.WriteEndObject();
        });
    }

    private bool IpcHoleSetUp(DpsHole hole, int which) => hole.Set && (hole.At != dpsDefaults[which].At || hole.Way != dpsDefaults[which].Way);

    private bool IpcActorCrouch(int index, float level) {
        var actor = IpcActorToChange(index);
        if(actor == 0 || !float.IsFinite(level) || Seated(actor)) return false;
        level = Math.Clamp(level, 0f, CrouchTop);
        if(ActorOfMine(actor) is { } mine) ActorCrouchPut(mine, level); else GposeCrouchPut(actor, level);
        return true;
    }

    /// <summary>As the heart's Cum with that actor targeted.</summary>
    private bool IpcActorClimax(int index) {
        var actor = IpcActorToChange(index);
        if(actor == 0) return false;
        var me = SelfActor()?.Address ?? 0;
        var now = clock.Elapsed.TotalSeconds;
        if(actor == me && (ClimaxOn || SoloSeqOn)) return false;
        fromHeartButton = true;
        try { if(actor == me) SoloClimax(me, now); else GposeActorClimax(actor); } finally { fromHeartButton = false; }
        return true;
    }

    /// <summary>As the big heart in a DPS: everyone posed in one comes together.</summary>
    private bool IpcGroupClimax() {
        if(!IpcGposeReady || SelfActor() == null || SelfLalafell || SequenceOn || DpsSpeedGroup().Count == 0) return false;
        HeartClimax(true, clock.Elapsed.TotalSeconds);
        return SequenceOn;
    }

    // ---------------------------------------------------------------- whose timing it is

    private bool externalTiming;   // (the other plugin plays the animations: no DPS posed in GPose is started over, sped up or lined up here - whoever put it there)
    private bool TimingIsTheirs => externalTiming && Client.IsGPosing;

    /// <summary>In a DPS posed in GPose, the timing the other plugin's: how fast and from where it plays isn't ours.</summary>
    private bool PoseTimedByIpc(nint actor) => TimingIsTheirs && dpsPose.Any(p => p.Giver == actor || p.Receiver == actor);

    /// <summary>...or held by an animation of its (AnimSync.cs): not started over here.</summary>
    private bool TimedByIpc(nint actor) => AnimHeld(actor) || PoseTimedByIpc(actor);

    /// <summary>...and how fast it plays its too: no DPS speed, no climax sequence on it.</summary>
    private bool SpeedByIpc(nint actor) => (AnimHeld(actor) && !animHeldPaced) || PoseTimedByIpc(actor);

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
        foreach(var l in IpcLinksNow()) {
            any = true;
            hash.Add((l.Doer, l.Other, l.Action, l.Kind));
            foreach(var f in IpcLinkFields(l.Type)) hash.Add(f.Get(l));
        }
        // (the wheel's in with the rest: another actor targeted, nothing's changed)
        var crouches = gposeCrouchLevels.Select(c => (Actor: c.Key, Level: c.Value)).ToList();
        if(crouchLevel > 0.001f) crouches.Add((CrouchWheelFor(), crouchLevel));
        foreach(var one in crouches.OrderBy(c => c.Actor)) { any = true; hash.Add(one); }
        return any ? hash.ToHashCode() : 0;
    }

    private int IpcSettingsHash() {
        var hash = new HashCode();
        void Of(Settings s) {
            foreach(var f in IpcProfileFields) hash.Add(f.Get(s));
            for(var i = 0; i < 3; i++) { var hole = HoleIn(s, i); hash.Add((hole.At, hole.Way)); }
        }
        Of(mainConfig);
        foreach(var (actor, own) in gposeSettings.OrderBy(g => g.Key)) if(!ReferenceEquals(own, mainConfig)) { hash.Add(actor); Of(own); }
        foreach(var preset in mainConfig.DpsPresets ?? new List<DpsPreset>()) { hash.Add(preset.Name); hash.Add(preset.Settings); hash.Add(preset.Pairs.Count); }
        return hash.ToHashCode();
    }
}
