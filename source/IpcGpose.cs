using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Plugin.Ipc;
using static GrabbySlappy.GposeLinks;
using static GrabbySlappy.IpcFields;
using static GrabbySlappy.IpcObjects;
using SpotPoints = (System.Numerics.Vector3? Mid, System.Numerics.Vector3? Inside);

namespace GrabbySlappy;

// Saves and actor edits can come before the gates are set up. Either asks for one more look at the settings.
internal sealed class IpcSettingsChanges {
    private volatile bool touched = true;

    internal void Touch() => touched = true;

    internal bool Take() {
        if(!touched) return false;
        touched = false;
        return true;
    }
}

// IPC version 2: GPose, all of it - what the DPS tab's Action list does between two actors there (a link), each actor's
// own settings, its crouch, coming, the presets - so another plugin can set a scene up in its own window. Actors by their
// object table index; an action by its place in that list. Out of GPose, or with something that can't be: the safe answer,
// nothing done (from another thread than the game's too: IpcGates.cs).
internal sealed partial class Ipc {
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
        ipcGates.Add<int, float, bool>("Gpose.Actor.SetCrouch", (index, level) => gposeActors.CrouchSceneActor(IpcActorToChange(index), level), false);
        ipcGates.Add<int, bool>("Gpose.Actor.Climax", index => hearts.GposeActorCum(IpcActorOrGuest(index)), false);
        ipcGates.Add<int, bool>("Gpose.Actor.PushOut", index => hearts.GposePushOut(IpcActorOrGuest(index)), false);
        ipcGates.Add<int, bool>("Gpose.Actor.CleanUp", index => hearts.GposeCleanUp(IpcActorOrGuest(index)), false);
        ipcGates.Add("Gpose.GroupClimax", () => IpcGposeReady && hearts.StartGposeGroupClimax(), false);

        ipcGates.Add<string, bool>("Gpose.Preset.Load", name => {
            // (GPose's settings kept apart from yours by now: a preset loaded there is GPose's only)
            return IpcGposeReady && actorSettings.HasSnapshot && dpsPresets.Apply(name);
        }, false);
        ipcGates.Add<string, bool>("Gpose.Preset.Save", name => {
            var trimmed = name?.Trim() ?? string.Empty;
            if(!IpcGposeReady || trimmed.Length is 0 or > 64) return false;
            dpsPresets.Save(trimmed, actorSettings.Yours());
            return true;
        }, false);
        ipcGates.Add<string, bool>("Gpose.Preset.Delete", name => IpcGposeReady && dpsPresets.Remove(name), false);

        ipcGates.AddAction<bool>("Gpose.ExternalTiming", on => { externalTiming.SetExternalTiming(on); animationSync.ReleaseTimedByIpc(); });
        ipcChanged = IpcGates.Event("Gpose.Changed");
    }

    // ---------------------------------------------------------------- who, what

    // (Link.Add's answers)
    private const int IpcOk = 0, IpcDisabled = 1, IpcNotInGpose = 2, IpcActorRefused = 3, IpcRuleRefused = 4, IpcFull = 5, IpcInvalid = 6;

    /// <summary>In GPose, and the plugin's on: it can be changed.</summary>
    private bool IpcGposeReady => Client.IsGPosing && actorSettings.Yours().Enabled;

    /// <summary>That GPose actor - one the DPS tab offers (0: not).</summary>
    private nint IpcGposeActor(int index) => Client.IsGPosing && IpcActorAt(index) is var actor and not 0 && gposeActors.SceneActorsOffered(actor) ? actor : 0;
    private nint IpcActorToChange(int index) => IpcGposeReady ? IpcGposeActor(index) : 0;
    /// <summary>...or, out of GPose, one of that plugin's own (never you: your heart is Heart.Press).</summary>
    private nint IpcActorOrGuest(int index) => IpcActorToChange(index) is var posed and not 0 ? posed
        : actorSettings.Yours().Enabled && IpcActorAt(index) is var actor && guestActors.Is(actor) ? actor : 0;

    private static bool IpcActionOk(int action) => action >= 0 && action < GposeActions.PoseActions.Length;

    // ---------------------------------------------------------------- the links

    private List<(int Doer, int Other, int Action, int Kind)> IpcLinks() {
        var list = new List<(int Doer, int Other, int Action, int Kind)>();
        if(!Client.IsGPosing) return list;
        var index = IpcActorIndexes();
        foreach(var l in gposeLinks.SceneLinks())
            if(index.TryGetValue(l.Doer, out var doer) && index.TryGetValue(l.Other, out var other)) list.Add((doer, other, l.Action, l.Kind));
        return list;
    }

    private GposeLink? IpcLinkOf(int doerIndex, int otherIndex, int action) =>
        Client.IsGPosing && IpcActorAt(doerIndex) is var doer and not 0 && IpcActorAt(otherIndex) is var other and not 0 ? gposeLinks.FindSceneLink(doer, other, action) : null;

    private int IpcLinkAdd(int doerIndex, int otherIndex, int action, int kind) {
        if(!IpcActionOk(action)) return IpcInvalid;
        var type = GposeActions.PoseActions[action].Type;
        var kinds = LinkKinds(type);
        if(kinds.Length > 0 && (kind < 0 || kind >= kinds.Length)) return IpcInvalid;
        if(gposeLinks.SceneLinkDisabled(type)) return IpcDisabled;
        if(!Client.IsGPosing) return IpcNotInGpose;
        var doer = IpcGposeActor(doerIndex);
        var other = IpcGposeActor(otherIndex);
        if(doer == 0 || other == 0) return IpcActorRefused;
        return gposeLinks.AddSceneLink(doer, other, action, kind) switch {
            LinkResult.Added => IpcOk,
            LinkResult.Full => IpcFull,
            LinkResult.Invalid => IpcInvalid,
            _ => IpcRuleRefused,
        };
    }

    private bool IpcLinkRemove(int doerIndex, int otherIndex, int action) {
        if(IpcLinkOf(doerIndex, otherIndex, action) is not { } link) return false;
        gposeLinks.EndSceneLink(link);
        externalTiming.DpsPoseByIpcPrune();
        return true;
    }

    private void IpcLinkClear() {
        if(!Client.IsGPosing) return;
        gposeLinks.ClearSceneLinks();
        externalTiming.DpsPoseByIpcPrune();
    }

    private bool IpcLinkSet(int doerIndex, int otherIndex, int action, string json) {
        if(!IpcGposeReady || IpcLinkOf(doerIndex, otherIndex, action) is not { } link || IpcLinkFields(link.Type) is not { Length: > 0 } fields || IpcRead(fields, json) is not { } values) return false;
        foreach(var (field, value) in values) field.Set(link, value);
        return true;
    }

    // ---------------------------------------------------------------- the actors

    // (among the values, no field: the points of its spots that are where they were measured, not set by anyone)
    private const string IpcMeasured = "measuredSpots";

    private string IpcActorSettings(nint actor) {
        var (profile, measured) = gposeActors.SceneActorSettings(actor);
        return IpcValues(IpcProfileFields, profile, w => {
            if(measured.All(p => p.Mid == null && p.Inside == null)) return;
            void Point(string key, Vector3 at) {
                w.WriteStartArray(key);
                w.WriteNumberValue(at.X); w.WriteNumberValue(at.Y); w.WriteNumberValue(at.Z);
                w.WriteEndArray();
            }
            w.WriteStartObject(IpcMeasured);
            for(var i = 0; i < measured.Length; i++) {
                if(measured[i].Mid is { } mid) Point(IpcSpotKeys[i].Mid, mid);
                if(measured[i].Inside is { } inside) Point(IpcSpotKeys[i].Inside, inside);
            }
            w.WriteEndObject();
        });
    }

    private static SpotPoints[] IpcMeasuredRead(string json) {
        var found = new SpotPoints[IpcSpotKeys.Length];
        using var doc = JsonDocument.Parse(json);
        if(!doc.RootElement.TryGetProperty(IpcMeasured, out var spots) || spots.ValueKind != JsonValueKind.Object) return found;
        foreach(var spot in spots.EnumerateObject()) {
            if(spot.Value.ValueKind != JsonValueKind.Array || spot.Value.GetArrayLength() != 3) continue;
            var at = new float[3];
            var n = 0;
            foreach(var v in spot.Value.EnumerateArray()) if(v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var number) && float.IsFinite(number)) at[n++] = number;
            if(n != 3) continue;
            var key = spot.Name;
            var point = new Vector3(at[0], at[1], at[2]);
            for(var i = 0; i < IpcSpotKeys.Length; i++) {
                if(key == IpcSpotKeys[i].Mid) found[i].Mid = point;
                if(key == IpcSpotKeys[i].Inside) found[i].Inside = point;
            }
        }
        return found;
    }

    private bool IpcActorSet(int index, string json) {
        var actor = IpcActorToChange(index);
        if(actor == 0 || IpcRead(IpcProfileFields, json) is not { } values) return false;
        gposeActors.SetSceneActorSettings(actor, own => {
            foreach(var (field, value) in values) field.Set(own, value);
            return IpcMeasuredRead(json);
        });
        return true;
    }

    private string IpcActorState(int index) {
        if(!Client.IsGPosing || IpcCharacterAt(index) is not (var actor and not 0)) return string.Empty;
        var offered = IpcGposeActor(index) != 0;
        using var lent = Spare.List(out List<int> holes);
        var state = offered ? gposeActors.SceneActorState(actor, holes) : default;
        return IpcJson(w => {
            w.WriteStartObject();
            w.WriteBoolean("offered", offered);
            w.WriteBoolean("hasPenis", state.HasPenis);
            w.WriteStartArray("holes");
            foreach(var i in holes) w.WriteStringValue(DpsNames[i]);
            w.WriteEndArray();
            w.WriteNumber("crouch", MathF.Round(state.Crouch, 3));
            w.WriteBoolean("canCrouch", state.CanCrouch);
            w.WriteEndObject();
        });
    }

    // ---------------------------------------------------------------- told when something's changed

    private int ipcSceneWas;          // (the links and how they're set, the crouches - as last told)
    private int? ipcSettingsWere;     // (...the actors' settings, the presets)
    private double ipcSaveAt = -1;

    /// <summary>(A setting of yours set over IPC) saved once it's stopped moving - not on every step of a slider.</summary>
    private void IpcSaveSoon() => ipcSaveAt = clock.Elapsed.TotalSeconds + 1;

    /// <summary>(Every frame) what's changed since the last - here or over IPC: told once.</summary>
    internal void IpcGposeTick() {
        var posing = Client.IsGPosing;
        externalTiming.TimingGposeTick(posing);
        if(ipcSaveAt >= 0 && clock.Elapsed.TotalSeconds >= ipcSaveAt) { ipcSaveAt = -1; save(); }
        var changed = false;
        // (nobody listening: not looked through - whoever starts to is told if it's another by then)
        var scene = !posing ? 0 : ipcChanged?.SubscriptionCount > 0 ? IpcSceneHash() : ipcSceneWas;
        if(scene != ipcSceneWas) { ipcSceneWas = scene; changed = true; }
        // (not before the first GPose: nobody's settings are asked for till then - told as it begins)
        if((posing || ipcSettingsWere != null) && ipcSettingsChanges.Take()) {
            var settings = IpcSettingsHash();
            changed |= ipcSettingsWere != settings;
            ipcSettingsWere = settings;
        }
        if(changed) ipcChanged?.SendMessage();
    }

    private int IpcSceneHash() {
        var hash = new HashCode();
        var any = false;
        foreach(var l in gposeLinks.SceneLinks()) {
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
        Of(actorSettings.Yours());
        foreach(var (actor, own) in actorSettings.Profiles) { hash.Add(actor); Of(own); }
        foreach(var preset in dpsPresets.All) { hash.Add(preset.Name); hash.Add(preset.Settings); hash.Add(preset.Pairs.Count); }
        return hash.ToHashCode();
    }
}
