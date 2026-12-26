using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// GPose: each actor there its own DPS settings - picked at the top of the DPS settings window ("Editing: You / ..."),
// each starting as a copy of yours. Shown on that actor as a pair's are: their settings put in the same form a pair's
// plugin sends (StyleFor) - so everything that goes by a pair's settings goes by these. Forgotten when GPose ends; the
// preset bar saves and loads them like your own (while that actor's picked).
public sealed partial class Plugin {
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, Settings> gposeSettings = ByAddress.Shared<Settings>();     // (each actor's own - edited in the window)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, RemotePlayer> gposeStyles = ByAddress.Shared<RemotePlayer>();   // (...the same, as a pair's would come)
    private nint gposeEditing;                                             // (the actor whose settings the window shows - 0: yours)
    private bool gposeProfilesWas;
    private string? gposeMineBefore;   // (your DPS settings as they were going into GPose - back to them coming out)
    // (what's GPose's only: the DPS window's settings - a preset's - and the climax UI's, the tip's)
    private static readonly string[] GposeOnlyFields = DpsPresetFields.Concat(new[] {
        "ClimaxUi", "HeartScale", "HeartOpacity", "CumShowTip", "DripTipAlong", "DripTipUp", "DripTipSide",
        "CumTipAlong", "CumTipUp", "CumTipSide", "CumTipPitch", "CumTipYaw", "CumTipAlongF", "CumTipUpF", "CumTipSideF", "CumTipPitchF", "CumTipYawF",
    }).Distinct().ToArray();

    private string GposeMineSnapshot() {
        var values = new Dictionary<string, object?>();
        foreach(var name in GposeOnlyFields)
            if(typeof(Settings).GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance) is { } field) values[name] = field.GetValue(mainConfig);
        return JsonSerializer.Serialize(values, DpsPresetJson);
    }

    /// <summary>Your DPS settings put back as they were going into GPose (into these settings).</summary>
    private void GposeMineRestore(Settings into) {
        if(gposeMineBefore == null) return;
        try {
            using var doc = JsonDocument.Parse(gposeMineBefore);
            foreach(var property in doc.RootElement.EnumerateObject())
                if(typeof(Settings).GetField(property.Name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance) is { } field)
                    try { field.SetValue(into, property.Value.Deserialize(field.FieldType, DpsPresetJson)); } catch(Exception) { }
        } catch(Exception ex) { Log.Warning($"[gpose settings] couldn't put yours back: {ex}"); }
    }

    private static readonly Newtonsoft.Json.JsonSerializerSettings ProfileJson = new() {
        ObjectCreationHandling = Newtonsoft.Json.ObjectCreationHandling.Replace,
        TypeNameHandling = Newtonsoft.Json.TypeNameHandling.Auto,
    };

    /// <summary>This actor's settings: its own in GPose, if it has some - else yours.</summary>
    private Settings SettingsFor(nint actor) =>
        actor != 0 && !gposeSettings.IsEmpty && SceneMode && gposeSettings.TryGetValue(actor, out var own) ? own : mainConfig;

    /// <summary>What this actor's settings are, as a pair's come: its own in GPose - else the pair's (or none).</summary>
    private RemotePlayer? StyleFor(nint actor) =>
        actor != 0 && !gposeStyles.IsEmpty && SceneMode && gposeStyles.TryGetValue(actor, out var own) ? own :
        RemoteFor(actor) ?? (actor != 0 && !gposePairs.IsEmpty && gposePairs.TryGetValue(actor, out var pair) ? pair : null);

    /// <summary>(GPose) Whether this actor's penis is dynamic: its own settings say so - or, your own character there (no
    /// settings of its own), yours. Anyone else: left as their model has it.</summary>
    private bool GposePenisOn(nint actor) {
        if(gposeSettings.TryGetValue(actor, out var own)) return own.PenisRests || own.PenisPhysicsOn;
        return mainConfig.PenisRests || mainConfig.PenisPhysicsOn;   // (no settings of its own: yours - every actor posed there)
    }

    /// <summary>(GPose) Your own character as posed there (its copy of you).</summary>
    private bool GposeSelf(nint actor) {
        if(!Client.IsGPosing || SelfActor() is not { } self) return false;
        // (only the one the plugin goes by as you - every other actor, a clone of you too, is one of its own)
        return actor == self.Address;
    }

    /// <summary>Whether this one goes by your own settings: you - but in GPose, not the actor you're posing as if it's
    /// been given settings of its own (they go by those).</summary>
    private bool MineFor(nint actor) => actor != 0 && SelfActor()?.Address == actor && !(Client.IsGPosing && gposeStyles.ContainsKey(actor));

    /// <summary>(GPose) An actor's name as the DPS lists show it - one with none: "Actor 206".</summary>
    internal string GposeActorName(nint actor) {
        foreach(var (address, name) in DpsPoseActors()) if(address == actor) return name;
        foreach(var o in Objects) if(o.Address == actor) return o.Name.TextValue.Length > 0 ? o.Name.TextValue : $"Actor {o.ObjectIndex}";
        return "-";
    }

    private nint gposeTargetSeen = -1;   // (the GPose target when whose settings are edited last followed it)

    /// <summary>(GPose: the DPS tab, Configure Holes) whose settings are edited follows the actor you target - picked
    /// by hand in the meantime: kept till the target changes.</summary>
    internal void FollowGposeTarget() {
        if(!Client.IsGPosing) { gposeTargetSeen = -1; return; }
        var picked = Targets.GPoseTarget is Dalamud.Game.ClientState.Objects.Types.ICharacter t && t.ObjectIndex >= 200 ? t.Address : 0;
        if(picked == gposeTargetSeen) return;
        gposeTargetSeen = picked;
        // (yourself there: your own settings - "You"; given some of its own there (over IPC): those - they're what it goes by)
        var ownThere = gposeSettings.TryGetValue(picked, out var own) && !ReferenceEquals(own, mainConfig);
        GposeEditActor(picked != 0 && picked == (GposeSelfCopy()?.Address ?? 0) && !ownThere ? 0 : picked);
    }

    /// <summary>(The GPose window) whose DPS settings it shows: the actor picked there, or 0 for yours.</summary>
    internal void GposeEditActor(nint actor) {
        gposeEditing = actor;
        if(actor == 0 || gposeSettings.ContainsKey(actor)) return;
        GposeStartProfile(actor);
        RebuildStyle(actor);
    }

    private Settings GposeStartProfile(nint actor) {
        var own = gposeSettings[actor] = CopyOfMySettings();
        // (IPC gave your targeted copy its own settings: the window showed yours for it - its own now)
        if(gposeEditing == 0 && gposeTargetSeen == actor && GposeSelfCopy()?.Address == actor) gposeEditing = actor;
        return own;
    }

    private void GposeStopEditing(nint actor) {
        if(gposeEditing == actor) gposeEditing = 0;
    }

    /// <summary>/slappy test gpose: whose DPS settings are whose, said in chat - each actor, the one being edited, a few
    /// of each one's settings (and which settings object - the same number twice: the same settings).</summary>
    internal void GposeSettingsDebug() {
        if(!Client.IsGPosing) { Chat.Print("[Slappy & Grabby] not in GPose"); return; }
        static string Of(Settings s) =>
            $"#{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(s) % 10000} moans {(s.MoanOn ? "on" : "off")} v{s.MoanVoice}, plap {s.PlapSound}, cum ({s.CumColor.X:0.00},{s.CumColor.Y:0.00},{s.CumColor.Z:0.00}), dyn.penis {(s.PenisRests ? "on" : "off")}, jiggle {string.Join("", Array.ConvertAll(s.JiggleOn ?? Array.Empty<bool>(), b => b ? "1" : "0"))}";
        var target = Targets.GPoseTarget?.Address ?? 0;
        Chat.Print($"[gpose] you: {Of(mainConfig)}");
        Chat.Print($"[gpose] editing: {(gposeEditing == 0 ? "you" : GposeActorName(gposeEditing))}, GPose target: {(target == 0 ? "none" : GposeActorName(target))}");
        foreach(var o in Objects) {
            if(o.ObjectIndex < 200 || o is not Dalamud.Game.ClientState.Objects.Types.ICharacter) continue;
            var a = o.Address;
            var own = gposeSettings.TryGetValue(a, out var s) ? Of(s) : "no settings of its own (yours / none)";
            Chat.Print($"[gpose] {o.ObjectIndex} {GposeActorName(a)}{(GposeSelf(a) ? " (you)" : "")}{(a == gposeEditing ? " [editing]" : "")}: {own}{(gposeStyles.ContainsKey(a) ? "" : (gposeSettings.ContainsKey(a) ? " - NOT APPLIED" : ""))}");
        }
    }

    /// <summary>The settings the DPS window shows now: the GPose actor picked's own - else yours.</summary>
    private Settings EditingSettings => gposeEditing != 0 && SceneMode && gposeSettings.TryGetValue(gposeEditing, out var own) ? own : mainConfig;

    /// <summary>The DPS settings shown now are an actor's own - not yours.</summary>
    internal bool EditingAnActor => gposeEditing != 0 && SceneMode && gposeSettings.ContainsKey(gposeEditing);
    /// <summary>Your settings, for what's yours alone in the DPS settings: null while an actor's are shown.</summary>
    private Settings? MineToo => EditingAnActor ? null : mainConfig;

    /// <summary>(UI, every frame) GPose over: every actor's own settings forgotten.</summary>
    private void UpdateGposeProfiles() {
        var posing = Client.IsGPosing;
        if(!posing) {
            if(gposeProfilesWas) { keptFluid.AskCleanAll(); gposeFilled.Clear(); fillDrips.Clear(); }   // (out of GPose: the fluid there gone - it's not where it was)
            // (an actor of your own out here keeps its own settings while it's there - Actors.cs; GPose's go with GPose)
            // (...an actor of yours keeps its own through GPose and out again - the rest are forgotten)
            if(!gposeSettings.IsEmpty)
                foreach(var gone in gposeSettings.Keys.Where(a => !IsActor(a) || !ObjectAlive(a)).ToList()) { gposeSettings.TryRemove(gone, out _); gposeStyles.TryRemove(gone, out _); }
            if(!gposeStyles.IsEmpty)
                foreach(var gone in gposeStyles.Keys.Where(a => !gposeSettings.ContainsKey(a)).ToList()) gposeStyles.TryRemove(gone, out _);
            if(gposeEditing != 0 && !IsActor(gposeEditing)) gposeEditing = 0;
            if(!gposePairs.IsEmpty) gposePairs.Clear();
            // (out of GPose: yours as they were before it)
            if(gposeMineBefore != null) { GposeMineRestore(mainConfig); gposeMineBefore = null; Save(); }
            gposeProfilesWas = false;
            return;
        }
        if(!gposeProfilesWas) { gposeMineBefore = GposeMineSnapshot(); keptFluid.AskCleanAll(); gposeFilled.Clear(); fillDrips.Clear(); }   // (into GPose: yours kept as they are - and the fluid lying about gone: its stand-ins showed up there as nameless actors)
        gposeProfilesWas = true;
        if(!gposeSettings.IsEmpty)
            foreach(var gone in gposeSettings.Keys.Where(a => !ObjectAlive(a)).ToList()) { gposeSettings.TryRemove(gone, out _); gposeStyles.TryRemove(gone, out _); GposeStopEditing(gone); }
        if(gposeEditing != 0 && !ObjectAlive(gposeEditing)) gposeEditing = 0;
        GposePairsFind();
    }

    // (GPose: a pair's actor there - their copy - goes by that pair's settings, as they sent them; till it's given
    // settings of its own there)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, RemotePlayer> gposePairs = ByAddress.Shared<RemotePlayer>();
    private double gposePairsAt = -10;

    /// <summary>(GPose, now and then) which actors there are your pairs'.</summary>
    private void GposePairsFind() {
        var now = clock.Elapsed.TotalSeconds;
        if(now - gposePairsAt < 0.5) return;
        gposePairsAt = now;
        var pairs = new List<(Dalamud.Game.ClientState.Objects.Types.IGameObject Who, RemotePlayer Remote)>();
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && Presence.At(PairOfCopy(remote.Owner) is var real and not 0 ? real : remote.Owner) is { } who) pairs.Add((who, remote));
        var found = new Dictionary<nint, RemotePlayer>();
        var mine = pairs.Count > 0 ? GposeSelfCopy()?.Address ?? 0 : 0;
        if(pairs.Count > 0)
            foreach(var obj in Objects) {
                if(obj.ObjectIndex < 200 || obj is not Dalamud.Game.ClientState.Objects.Types.ICharacter || obj.Address == mine || IsActor(obj.Address)) continue;
                foreach(var (who, remote) in pairs) if(Presence.IsCopyOf(obj, who)) { found[obj.Address] = remote; break; }
            }
        foreach(var gone in gposePairs.Keys) if(!found.ContainsKey(gone)) gposePairs.TryRemove(gone, out _);
        foreach(var (actor, theirs) in found) gposePairs[actor] = theirs;
    }

    /// <summary>A copy of your settings, for an actor to start from.</summary>
    private Settings CopyOfMySettings() {
        try { return CopyOf(mainConfig); }
        catch(Exception ex) {
            Log.Warning($"[gpose settings] couldn't copy yours: {ex}");
            return new Settings();
        }
    }
    /// <summary>(Throws when it can't: new ones in their place mustn't be saved as yours.)</summary>
    internal static Settings CopyOf(Settings settings) =>
        Newtonsoft.Json.JsonConvert.DeserializeObject<Settings>(Newtonsoft.Json.JsonConvert.SerializeObject(settings, ProfileJson), ProfileJson) ?? throw new InvalidOperationException("nothing came of it");

    private long gposeSelfMirroredAt;

    /// <summary>(GPose, every frame.) Your own character there while you pose as someone else: just another actor then,
    /// with no settings to go by - so it goes by yours (the very same ones: changed, it follows). Posed as again: yours
    /// as ever, and this is taken off.</summary>
    private void GposeSelfMirror() {
        if(GposeSelfCopy() is not { } me) return;
        var mirrored = gposeSettings.TryGetValue(me.Address, out var has) && ReferenceEquals(has, mainConfig);
        if(SelfActor()?.Address == me.Address) {
            if(mirrored) { gposeSettings.TryRemove(me.Address, out _); gposeStyles.TryRemove(me.Address, out _); }
            return;
        }
        if(has != null && !mirrored) return;   // (given settings of its own: those)
        var now = Environment.TickCount64;
        if(mirrored && gposeStyles.ContainsKey(me.Address) && now - gposeSelfMirroredAt < 500) return;
        gposeSelfMirroredAt = now;
        gposeSettings[me.Address] = mainConfig;
        RebuildStyle(me.Address, true);
    }

    /// <summary>That actor's settings, put in the form a pair's come in - what the bodies go by.</summary>
    private string gposeSelfMirrorJson = string.Empty;
    private void RebuildStyle(nint actor, bool mirror = false) {
        if(!mirror) ipcSettingsTouched = true;
        if(!gposeSettings.TryGetValue(actor, out var own)) { gposeStyles.TryRemove(actor, out _); return; }
        var text = new StringBuilder("{\"v\":1").Append(DangleState(own));
        jiggleSync.JiggleState(text, own);
        JiggleSync.ReactState(text, own);
        Plaps.State(text, own);
        text.Append(Knots.KnotState(own));
        TipState(text, own);
        text.Append(Voices.State(own));
        text.Append(FaceMoodState(own));
        text.Append(dpsSpeeds.State(own));
        FluidLooks.State(text, own);
        PenisSoftState(text, own);
        var json = text.Append(LipsState(own)).Append('}').ToString();
        // (your own, mirrored: built again only when something's changed - what's going on it (how soft, how full) is kept)
        if(mirror) {
            if(json == gposeSelfMirrorJson && gposeStyles.ContainsKey(actor)) return;
            gposeSelfMirrorJson = json;
        }
        try {
            using var doc = JsonDocument.Parse(json);
            var d = doc.RootElement;
            var style = new RemotePlayer { Owner = actor };
            ReceiveDangle(style, d);
            JiggleSync.ReceiveJiggle(style, d);
            JiggleSync.ReceiveReact(style, d);
            Plaps.Receive(style, d);
            Knots.ReceiveKnot(style, d);
            ReceiveTip(style, d);
            Voices.Receive(style, d);
            ReceiveFaceMood(style, d);
            DpsSpeeds.Receive(style, d);
            FluidLooks.Receive(style, d);
            ReceivePenisSoft(style, d);
            ReceiveLips(style, d);
            // (yours, not settings: not theirs)
            style.BellyFill = 0f;
            style.PenisSoftNow = null;
            style.PenisHeldSoft = false;
            style.PenisHardCount = 0;
            style.PenisHardSeen = -1;
            gposeStyles[actor] = style;
        } catch(Exception ex) { Log.Warning($"[gpose settings] {Who(actor)}: {ex}"); }
    }

    /// <summary>(The DPS settings window, in GPose) whose settings it shows: yours, or one of the actors' here.</summary>
    internal void DrawGposeProfilePicker(float scale) {
        if(!SceneMode) return;
        var me = SelfActor()?.Address ?? 0;
        var actors = DpsPoseActors();
        string NameHere(nint who) { foreach(var (address, name) in actors) if(address == who) return name; return NameOf(who); }
        if(gposeEditing != 0 && !actors.Any(a => a.Address == gposeEditing)) GposeEditActor(0);
        // (an actor's, not yours: said so, in the actors' pink)
        var theirs = gposeEditing != 0;
        var pink = new System.Numerics.Vector4(1f, 0.45f, 0.75f, 1f);
        if(theirs) ImGui.TextColored(pink, "Editing Actor:"); else ImGui.TextUnformatted("Editing:");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(220 * scale);
        if(theirs) { ImGui.PushStyleColor(ImGuiCol.FrameBg, new System.Numerics.Vector4(0.55f, 0.18f, 0.38f, 0.75f)); ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new System.Numerics.Vector4(0.7f, 0.25f, 0.5f, 0.85f)); }
        var open = ImGui.BeginCombo("##gposeediting", gposeEditing == 0 ? "You" : NameHere(gposeEditing) + (gposeSettings.ContainsKey(gposeEditing) ? "" : " (yours)"));
        if(theirs) ImGui.PopStyleColor(2);
        if(open) {
            if(ImGui.Selectable("You", gposeEditing == 0)) GposeEditActor(0);
            foreach(var (address, name) in actors)
                if(ImGui.Selectable($"{name}{(gposeSettings.ContainsKey(address) ? " *" : "")}##gposeactor{address}", gposeEditing == address)) GposeEditActor(address);
            ImGui.EndCombo();
        }
        if(ImGui.IsItemHovered()) PluginTip.Text(Client.IsGPosing ? "GPose only: yours and each actor's DPS settings - changes here are put back when GPose ends.\nSave them with the preset bar while they're picked."
            : "Whose DPS settings these are: yours, or an actor's own.\nAn actor's aren't kept - save them with the preset bar while it's picked.");
        ImGui.Spacing();
    }

    /// <summary>(The DPS settings window) its settings drawn - for the actor picked in GPose: theirs, edited in place of
    /// yours while it's drawn (nothing of yours touched or saved).</summary>
    internal bool DrawDpsSettingsFor(Func<Settings, bool> draw) {
        var actor = gposeEditing;
        if(actor == 0 || !SceneMode || !gposeSettings.TryGetValue(actor, out var own)) return draw(config);
        bool changed;
        config = own;
        try { changed = draw(own); }
        finally { config = mainConfig; }
        if(changed) RebuildStyle(actor);
        return changed;
    }
}
