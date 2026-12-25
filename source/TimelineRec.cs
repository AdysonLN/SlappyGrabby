using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.Havok.Animation.Playback.Control.Default;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// The timeline (/slappy timeline, dev): what you (or your target) are playing - its timeline's name, the game file it
// is and the file Penumbra plays for it - its frames (30 a second) with play / pause / a frame on or back / drag to any
// frame (your DPS partner held with you, so the two stay together). Record: one full playthrough of that animation is
// noted frame by frame - only while that one plays - how the hips move and how deep the shaft is; drawn on the bar.
// Pins: put on the bar at a frame, each a start, an end or a mark, with what it is typed in ("climax", "rest"...).
// Saved per animation file (timeline_recordings.json in the plugin's folder) - what the climax will play from later.
public sealed partial class Plugin {
    internal Window timelineWindow = null!;
    private const float TimelineFps = 30f;

    internal sealed class TimelinePin {
        public int Frame;
        public int Kind;          // (0 start, 1 end, 2 mark)
        public string Label = string.Empty;
    }

    internal sealed class TimelineRecording {
        public string Key = string.Empty, GamePath = string.Empty, File = string.Empty;
        public int Frames;
        public float[] HipForward = Array.Empty<float>(), HipUp = Array.Empty<float>(), Depth = Array.Empty<float>();
        public bool[] Seen = Array.Empty<bool>();
        public List<TimelinePin> Pins = new();
        public string Partner = string.Empty;   // (the pair's animation, recorded with it - its own recording's key)
        public int SeenCount => Seen.Count(s => s);
    }

    private Dictionary<string, TimelineRecording>? timelineRecordings;
    private string TimelineFile => Path.Combine(Interface.GetPluginConfigDirectory(), "timeline_recordings.json");
    private readonly Dictionary<nint, float> timelinePaused = new();   // (each animation held: its speed before)
    internal bool timelineTarget;                                      // (the target's animation, not yours)
    internal bool timelineWithPartner = true;
    private volatile TimelineRecording? timelineRecordingNow;           // (being recorded: only while it plays)
    private nint timelineRecordingWho;
    private volatile TimelineRecording? timelinePartnerRecording;       // (the pair's, alongside)
    private nint timelinePartnerWho;
    private readonly Dictionary<(nint, string), (double At, string File)> timelineResolved = ByAddress.Map<(nint, string), (double At, string File)>(k => k.Item1);

    internal Dictionary<string, TimelineRecording> TimelineRecordings => timelineRecordings ??= LoadTimelineRecordings();

    /// <summary>Whose animation it shows: yours, or your target's.</summary>
    internal nint TimelineWho() {
        if(timelineTarget && Targets.Target is { } target && target.Address != 0) return target.Address;
        return SelfActor()?.Address ?? 0;
    }

    /// <summary>What they play now: its timeline's name, the game file, the file Penumbra plays for it.</summary>
    internal unsafe (string Key, string GamePath, string File) TimelineNowOf(nint actor) {
        if(actor == 0 || !ObjectAlive(actor)) return (string.Empty, string.Empty, string.Empty);
        var timeline = &((GameCharacter*)actor)->Timeline;
        uint id = timeline->BaseOverride;
        if(id == 0) id = timeline->TimelineSequencer.TimelineIds[0];
        if(id == 0) return (string.Empty, string.Empty, string.Empty);
        var key = Data.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>().GetRowOrDefault(id) is { } row ? row.Key.ExtractText() : $"#{id}";
        if(string.IsNullOrEmpty(key)) key = $"#{id}";
        var race = DrawnRace(actor, out _);
        var gamePath = key.StartsWith('#') ? string.Empty : $"chara/human/c{race:0000}/animation/a0001/bt_common/{key}.pap";
        var file = gamePath;
        if(gamePath.Length > 0) {
            var now = clock.Elapsed.TotalSeconds;
            if(timelineResolved.TryGetValue((actor, gamePath), out var known) && now - known.At < 2) file = known.File;
            else {
                try { file = Interface.GetIpcSubscriber<string, int, string>("Penumbra.ResolveGameObjectPath.V5").InvokeFunc(gamePath, ((GameCharacter*)actor)->GameObject.ObjectIndex); }
                catch(Exception) { file = gamePath; }
                if(string.IsNullOrEmpty(file)) file = gamePath;
                if(timelineResolved.Count > 64) timelineResolved.Clear();
                timelineResolved[(actor, gamePath)] = (now, file);
            }
        }
        return (key, gamePath, file);
    }

    /// <summary>The animation that's leading on them (the most weight): where it is and how long it is (seconds).</summary>
    internal static unsafe hkaDefaultAnimationControl* TimelineBase(nint actor, out float time, out float length) {
        time = length = 0;
        hkaDefaultAnimationControl* best = null;
        var bestWeight = -1f;
        foreach(var pointer in AnimationControls(actor)) {
            var c = (hkaDefaultAnimationControl*)pointer;
            if(c->EaseStatus == hkaDefaultAnimationControl.EaseStatusEnum.EasingOut) continue;
            var duration = c->hkaAnimationControl.Binding.ptr->Animation.ptr->Duration;
            if(!float.IsFinite(duration) || duration <= 0) continue;
            var weight = c->hkaAnimationControl.Weight * c->MasterWeight + duration * 0.001f;
            if(weight > bestWeight) { bestWeight = weight; best = c; }
        }
        if(best == null) return null;
        length = best->hkaAnimationControl.Binding.ptr->Animation.ptr->Duration;
        time = best->hkaAnimationControl.LocalTime;
        return best;
    }

    /// <summary>The ones held with them: them, and whoever's in a DPS with them (the partner - so the two stay together).</summary>
    private List<nint> TimelineGroup(nint who) {
        var group = new List<nint> { who };
        if(timelineWithPartner || (SequenceWatching && who == seqLead)) {
            // (the whole chain - everyone in a DPS with them, and on through those: a climax speeds them all up together)
            foreach(var a in DpsChainOf(who, withSelf: true)) if(!group.Contains(a)) group.Add(a);
            if(testClone != 0 && !group.Contains(testClone) && !(SequenceWatching && who == seqLead)) group.Add(testClone);
        }
        return group;
    }

    /// <summary>Who they're paired with for the timeline: your copy if it's out - else whoever's in a DPS with them.</summary>
    private nint TimelinePartner(nint who) {
        if(testClone != 0 && who != testClone && ObjectAlive(testClone)) return testClone;
        foreach(var (from, on, _, _) in dpsNow) { if(from == who) return on; if(on == who) return from; }
        return 0;
    }

    // ---------------------------------------------------------------- the partner copy (the test copy, playing an animation)

    private List<(string Name, string Command, uint Loop)>? timelineEmotes;

    /// <summary>Every emote with an animation of its own: its name, its command, the timeline it loops on.</summary>
    internal List<(string Name, string Command, uint Loop)> TimelineEmotes() {
        if(timelineEmotes != null) return timelineEmotes;
        var list = new List<(string, string, uint)>();
        foreach(var emote in Data.GetExcelSheet<Lumina.Excel.Sheets.Emote>()) {
            var name = emote.Name.ExtractText();
            if(name.Length == 0 || emote.ActionTimeline.Count == 0) continue;
            var loop = emote.ActionTimeline[0].RowId;
            if(loop == 0) continue;
            var command = emote.TextCommand.ValueNullable is { } said ? said.Command.ExtractText() : string.Empty;
            list.Add((name, command, loop));
        }
        list.Sort((a, b) => string.Compare(a.Item1, b.Item1, StringComparison.OrdinalIgnoreCase));
        return timelineEmotes = list;
    }

    /// <summary>The copy made (in front of you, facing you) - doing what you're doing.</summary>
    internal void TimelineSpawnPartner() {
        TestCloneSpot = 0;
        TestCloneLying = 0;
        SpawnTestClone();
        timelineCopyMineAt = clock.Elapsed.TotalSeconds + 0.6;   // (once it's drawn: your animation on it)
    }

    private double timelineCopyMineAt;

    /// <summary>(Every frame, UI) the copy given your animation once it's up.</summary>
    private void UpdateTimelinePartner() {
        if(timelineCopyMineAt > 0 && clock.Elapsed.TotalSeconds >= timelineCopyMineAt) {
            timelineCopyMineAt = 0;
            TimelinePartnerSameAsMine();
        }
    }

    internal unsafe void TimelinePartnerPlay(uint timeline) {
        if(testClone == 0 || !ObjectAlive(testClone)) return;
        var character = (GameCharacter*)testClone;
        character->Timeline.BaseOverride = (ushort)timeline;
        if(timeline != 0) character->Timeline.TimelineSequencer.PlayTimeline((ushort)timeline);
    }

    internal unsafe void TimelinePartnerSameAsMine() {
        if(SelfActor() is not { } me) return;
        var timeline = &((GameCharacter*)me.Address)->Timeline;
        uint id = timeline->BaseOverride;
        if(id == 0) id = timeline->TimelineSequencer.TimelineIds[0];
        TimelinePartnerPlay(id);
        TimelineSync();
    }

    /// <summary>The two started over together - from the first frame, at the same moment.</summary>
    internal void TimelineSync() {
        var who = TimelineWho();
        animSyncs.Enqueue((who, TimelinePartner(who)));
    }

    internal bool TimelinePausedNow => timelinePaused.Count > 0;

    internal unsafe void TimelinePause(bool pause) {
        var who = TimelineWho();
        if(pause) {
            foreach(var actor in TimelineGroup(who))
                foreach(var pointer in AnimationControls(actor)) {
                    var c = (hkaDefaultAnimationControl*)pointer;
                    if(!timelinePaused.ContainsKey(pointer) && float.IsFinite(c->PlaybackSpeed) && c->PlaybackSpeed != 0f) timelinePaused[pointer] = DpsOwnSpeed(pointer, c->PlaybackSpeed);
                    c->PlaybackSpeed = 0f;
                }
            return;
        }
        // (played on: only what's still playing on them - an animation since changed is left alone)
        var live = new HashSet<nint>();
        foreach(var actor in TimelineGroup(who)) live.UnionWith(AnimationControls(actor, includeEasedOut: true));
        foreach(var (pointer, speed) in timelinePaused)
            if(live.Contains(pointer)) { var c = (hkaDefaultAnimationControl*)pointer; if(c->PlaybackSpeed == 0f) c->PlaybackSpeed = speed; }
        timelinePaused.Clear();
    }

    /// <summary>Everything they (and the partner) play put at this frame.</summary>
    internal unsafe void TimelineSeek(int frame) {
        var t = MathF.Max(frame, 0) / TimelineFps;
        foreach(var actor in TimelineGroup(TimelineWho()))
            foreach(var pointer in AnimationControls(actor)) {
                var c = (hkaDefaultAnimationControl*)pointer;
                var duration = c->hkaAnimationControl.Binding.ptr->Animation.ptr->Duration;
                if(!float.IsFinite(duration) || duration <= 0) continue;
                c->hkaAnimationControl.LocalTime = t % duration;
            }
    }

    // ---------------------------------------------------------------- recording (the bone update, first thing)

    internal unsafe void TimelineRecordStart() {
        var who = TimelineWho();
        var (key, gamePath, file) = TimelineNowOf(who);
        if(key.Length == 0) { Say("[Slappy & Grabby] nothing's playing to record."); return; }
        if(TimelineBase(who, out _, out var length) == null || length <= 0) { Say("[Slappy & Grabby] can't read that animation's frames."); return; }
        var frames = Math.Max(1, (int)MathF.Round(length * TimelineFps));
        TimelineRecordings.TryGetValue(TimelineKeyOf(file, key), out var had);
        var rec = new TimelineRecording { Pins = had?.Pins ?? new(), Key = key, GamePath = gamePath, File = file, Frames = frames,
            HipForward = new float[frames], HipUp = new float[frames], Depth = new float[frames], Seen = new bool[frames] };
        TimelineRecordings[TimelineKeyOf(file, key)] = rec;
        // (the pair's animation recorded with it - the two started over together first)
        var partner = TimelinePartner(who);
        timelinePartnerRecording = null;
        if(partner != 0) {
            var (pKey, pGamePath, pFile) = TimelineNowOf(partner);
            if(pKey.Length > 0 && TimelineBase(partner, out _, out var pLength) != null && pLength > 0) {
                var pFrames = Math.Max(1, (int)MathF.Round(pLength * TimelineFps));
                var pHadKey = TimelineKeyOf(pFile, pKey) == TimelineKeyOf(file, key) ? TimelineKeyOf(pFile, pKey) + "#pair" : TimelineKeyOf(pFile, pKey);
                TimelineRecordings.TryGetValue(pHadKey, out var pHad);
                var pRec = new TimelineRecording { Pins = pHad?.Pins ?? new(), Key = pKey, GamePath = pGamePath, File = pFile, Frames = pFrames,
                    HipForward = new float[pFrames], HipUp = new float[pFrames], Depth = new float[pFrames], Seen = new bool[pFrames] };
                // (its own entry - even playing the very same file as you, the pair's is kept beside yours, not dropped)
                var pairKey = TimelineKeyOf(pFile, pKey);
                if(pairKey == TimelineKeyOf(file, key)) pairKey += "#pair";
                TimelineRecordings[pairKey] = pRec;
                rec.Partner = pairKey;
                timelinePartnerWho = partner;
                timelinePartnerRecording = pRec;
            }
        }
        if(TimelinePausedNow) TimelinePause(false);
        animSyncs.Enqueue((who, partner));
        timelineRecordingWho = who;
        timelineRecordingNow = rec;
        Say(partner != 0 ? "[Slappy & Grabby] recording you both (started over together): let it play once all the way through."
                         : "[Slappy & Grabby] recording: let it play once all the way through.");
    }

    /// <summary>The name of the timeline leading on them now (cheap - for the bone update).</summary>
    private unsafe string TimelineKeyNow(nint actor) {
        var timeline = &((GameCharacter*)actor)->Timeline;
        uint id = timeline->BaseOverride;
        if(id == 0) id = timeline->TimelineSequencer.TimelineIds[0];
        if(id == 0) return string.Empty;
        var key = Data.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>().GetRowOrDefault(id) is { } row ? row.Key.ExtractText() : string.Empty;
        return string.IsNullOrEmpty(key) ? $"#{id}" : key;
    }

    internal void TimelineRecordStop() {
        if(timelineRecordingNow is not { } rec) return;
        timelineRecordingNow = null;
        timelinePartnerRecording = null;
        SaveTimelineRecordings();
        Say($"[Slappy & Grabby] recorded {rec.SeenCount} of {rec.Frames} frames - saved.");
    }

    internal static string TimelineKeyOf(string file, string key) => file.Length > 0 ? file : key;

    /// <summary>(The bone update, before anything of ours) this frame of the one being recorded: the hips and the depth.</summary>
    private unsafe void TimelineRecordFrame() {
        if(timelineRecordingNow is not { } rec) return;
        if(timelinePartnerRecording is { } partnerRec && ObjectAlive(timelinePartnerWho) && partnerRec.SeenCount < partnerRec.Frames)
            TimelineRecordInto(partnerRec, timelinePartnerWho);
        if(!ObjectAlive(timelineRecordingWho)) return;
        TimelineRecordInto(rec, timelineRecordingWho);
        if(rec.SeenCount >= rec.Frames) {
            timelineRecordingNow = null;
            timelinePartnerRecording = null;
            SaveTimelineRecordings();
            Say($"[Slappy & Grabby] recorded all {rec.Frames} frames - saved. Put pins on it now.");
        }
    }

    private unsafe void TimelineRecordInto(TimelineRecording rec, nint who) {
        if(TimelineKeyNow(who) != rec.Key) return;   // (only that animation)
        if(TimelineBase(who, out var time, out var length) == null || length <= 0) return;
        var frame = Math.Clamp((int)(time * TimelineFps), 0, rec.Frames - 1);
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var hip = BoneIndex(HandBody(who), pose, "j_kosi");
        if(hip < 0 || !PeekModel(pose, hip, out var bone)) return;
        rec.HipForward[frame] = bone.Translation.Z;
        rec.HipUp[frame] = bone.Translation.Y;
        // (how deep: anything of theirs in someone - or in them - this frame, the deepest)
        var deepest = 0f;
        foreach(var (k, h) in holeStates) {
            var involved = k.Actor == who;
            foreach(var (from, on, _, _) in dpsNow) if(on == k.Actor && (from == who || on == who)) involved = true;
            if(involved && clock.Elapsed.TotalSeconds - h.Seen < 0.2) deepest = MathF.Max(deepest, h.Inside);
        }
        rec.Depth[frame] = deepest;
        rec.Seen[frame] = true;
    }

    // ---------------------------------------------------------------- saving

    private Dictionary<string, TimelineRecording> LoadTimelineRecordings() {
        try {
            if(File.Exists(TimelineFile))
                return JsonSerializer.Deserialize<Dictionary<string, TimelineRecording>>(File.ReadAllText(TimelineFile), new JsonSerializerOptions { IncludeFields = true }) ?? new();
        } catch(Exception ex) { Log.Warning($"[timeline] couldn't read the recordings ({ex.Message})"); }
        return new();
    }

    internal void SaveTimelineRecordings() {
        try {
            // (as they are now - written off the game's thread)
            var (file, text) = (TimelineFile, JsonSerializer.Serialize(TimelineRecordings, new JsonSerializerOptions { IncludeFields = true }));
            filesAhead.Surely(() => { try { File.WriteAllText(file, text); } catch(Exception ex) { TimelineNotSaved(ex); } });
        } catch(Exception ex) { TimelineNotSaved(ex); }
    }
    private static void TimelineNotSaved(Exception ex) => Log.Warning($"[timeline] couldn't save the recordings ({ex.Message})");

    // ---------------------------------------------------------------- the window

    internal sealed class TimelineWindow : Window {
        private readonly Plugin plugin;
        private string pinLabel = string.Empty;
        private int pinKind;
        private bool dragging;
        private static readonly string[] Kinds = { "Start", "End", "Mark" };

        public TimelineWindow(Plugin plugin) : base("Timeline###GrabbySlappyTimeline", ImGuiWindowFlags.NoCollapse) {
            this.plugin = plugin;
            Size = new Vector2(720, 420);
            SizeCondition = ImGuiCond.FirstUseEver;
            SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(480, 260), MaximumSize = new Vector2(4000, 4000) };
        }

        public override void OnClose() { plugin.SequenceStop(); if(plugin.TimelinePausedNow) plugin.TimelinePause(false); }

        public override unsafe void Draw() {
            UiToggle("Target's", ref plugin.timelineTarget);
            if(ImGui.IsItemHovered()) PluginTip.Text("Your target's animation instead of yours.");
            ImGui.SameLine();
            UiToggle("Hold the partner too", ref plugin.timelineWithPartner);
            DrawPartner();
            ImGui.Separator();
            var who = plugin.TimelineWho();
            var (key, gamePath, file) = plugin.TimelineNowOf(who);
            if(key.Length == 0) { ImGui.TextDisabled("Nothing playing."); return; }
            ImGui.TextUnformatted($"Timeline: {key}");
            ImGui.TextWrapped($"Game file: {(gamePath.Length > 0 ? gamePath : "?")}");
            var modded = file.Length > 0 && !string.Equals(file, gamePath, StringComparison.OrdinalIgnoreCase);
            ImGui.TextWrapped($"Playing: {(modded ? file : "the game's own")}");
            if(TimelineBase(who, out var time, out var length) == null || length <= 0) { ImGui.TextDisabled("Its frames can't be read."); return; }
            var frames = Math.Max(1, (int)MathF.Round(length * TimelineFps));
            var frame = Math.Clamp((int)(time * TimelineFps), 0, frames - 1);
            plugin.TimelineRecordings.TryGetValue(TimelineKeyOf(file, key), out var rec);
            if(rec != null && rec.Frames != frames) rec = null;
            // play / pause / step
            ImGui.Separator();
            var paused = plugin.TimelinePausedNow;
            if(ImGui.Button(paused ? "Play" : "Pause", new Vector2(70, 0))) { plugin.SequenceStop(); plugin.TimelinePause(!paused); }
            ImGui.SameLine();
            if(ImGui.Button("<")) { if(!plugin.TimelinePausedNow) plugin.TimelinePause(true); plugin.TimelineSeek((frame - 1 + frames) % frames); }
            ImGui.SameLine();
            if(ImGui.Button(">")) { if(!plugin.TimelinePausedNow) plugin.TimelinePause(true); plugin.TimelineSeek((frame + 1) % frames); }
            ImGui.SameLine();
            ImGui.TextUnformatted($"Frame {frame} / {frames}   ({time:0.00} s of {length:0.00} s)");
            // the bar: the recording drawn on it, the pins, where it is - click / drag to go to a frame
            var draw = ImGui.GetWindowDrawList();
            var at = ImGui.GetCursorScreenPos();
            var width = MathF.Max(ImGui.GetContentRegionAvail().X, 100);
            const float height = 90f;
            ImGui.InvisibleButton("##timelinebar", new Vector2(width, height));
            var hovered = ImGui.IsItemHovered();
            if(ImGui.IsItemActivated()) dragging = true;
            if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) dragging = false;
            float X(int f) => at.X + width * (f + 0.5f) / frames;
            if(dragging || (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))) {
                var want = Math.Clamp((int)((ImGui.GetMousePos().X - at.X) / width * frames), 0, frames - 1);
                if(!plugin.TimelinePausedNow) plugin.TimelinePause(true);
                plugin.TimelineSeek(want);
                frame = want;
            }
            draw.AddRectFilled(at, at + new Vector2(width, height), 0xFF2A2026, 4f);
            if(rec != null) {
                void Curve(float[] values, uint colour) {
                    float lo = float.MaxValue, hi = float.MinValue;
                    for(var i = 0; i < values.Length; i++) if(rec.Seen[i]) { lo = MathF.Min(lo, values[i]); hi = MathF.Max(hi, values[i]); }
                    if(hi - lo < 1e-5f) return;
                    Vector2? last = null;
                    for(var i = 0; i < values.Length; i++) {
                        if(!rec.Seen[i]) { last = null; continue; }
                        var p = new Vector2(X(i), at.Y + height - 8 - (values[i] - lo) / (hi - lo) * (height - 24));
                        if(last is { } l) draw.AddLine(l, p, colour, 1.5f);
                        last = p;
                    }
                }
                Curve(rec.HipForward, 0xFF66CCFF);
                Curve(rec.Depth, 0xFFB469FF);
                // (the pair's hips too, on the same frames - stretched to fit if theirs is another length)
                if(rec.Partner.Length > 0 && plugin.TimelineRecordings.TryGetValue(rec.Partner, out var pair) && pair != rec && pair.Frames > 0) {
                    float lo = float.MaxValue, hi = float.MinValue;
                    for(var i = 0; i < pair.Frames; i++) if(pair.Seen[i]) { lo = MathF.Min(lo, pair.HipForward[i]); hi = MathF.Max(hi, pair.HipForward[i]); }
                    if(hi - lo > 1e-5f) {
                        Vector2? last = null;
                        for(var i = 0; i < pair.Frames; i++) {
                            if(!pair.Seen[i]) { last = null; continue; }
                            var p = new Vector2(at.X + width * (i + 0.5f) / pair.Frames, at.Y + height - 8 - (pair.HipForward[i] - lo) / (hi - lo) * (height - 24));
                            if(last is { } l) draw.AddLine(l, p, 0xFF66FF99, 1.2f);
                            last = p;
                        }
                    }
                }
                for(var i = 0; i < frames; i++) if(!rec.Seen[i]) draw.AddRectFilled(new Vector2(X(i) - width / frames / 2, at.Y + height - 4), new Vector2(X(i) + width / frames / 2, at.Y + height), 0x80FFFFFF);
                foreach(var pin in rec.Pins) {
                    var x = X(Math.Clamp(pin.Frame, 0, frames - 1));
                    var colour = pin.Kind switch { 0 => 0xFF66FF66u, 1 => 0xFF6666FFu, _ => 0xFF66FFFFu };
                    draw.AddLine(new Vector2(x, at.Y), new Vector2(x, at.Y + height), colour, 1.5f);
                    draw.AddTriangleFilled(new Vector2(x - 5, at.Y), new Vector2(x + 5, at.Y), new Vector2(x, at.Y + 8), colour);
                    if(pin.Label.Length > 0) draw.AddText(new Vector2(x + 4, at.Y + 8), colour, pin.Label);
                }
            }
            var head = X(frame);
            draw.AddLine(new Vector2(head, at.Y), new Vector2(head, at.Y + height), 0xFFFFFFFF, 2f);
            if(hovered) PluginTip.Text($"Frame {Math.Clamp((int)((ImGui.GetMousePos().X - at.X) / width * frames), 0, frames - 1)}");
            ImGui.TextColored(new Vector4(1f, 0.8f, 0.4f, 1f), "— hips");
            ImGui.SameLine();
            ImGui.TextColored(new Vector4(1f, 0.41f, 0.71f, 1f), "— depth");
            ImGui.SameLine();
            ImGui.TextColored(new Vector4(0.6f, 1f, 0.4f, 1f), "— pair's hips");
            // record
            ImGui.Separator();
            if(plugin.timelineRecordingNow is { } recording) {
                ImGui.TextUnformatted($"Recording: {recording.SeenCount} / {recording.Frames} frames - let it play through.");
                ImGui.SameLine();
                if(ImGui.Button("Stop")) plugin.TimelineRecordStop();
            } else {
                if(ImGui.Button(rec == null ? "Record this animation" : "Record it again")) plugin.TimelineRecordStart();
                if(ImGui.IsItemHovered()) PluginTip.Text("Notes one full playthrough, frame by frame - only while this animation plays.");
                if(rec != null) { ImGui.SameLine(); ImGui.TextDisabled($"recorded: {rec.SeenCount} / {rec.Frames} frames"); }
            }
            plugin.DrawSequenceRow(rec != null);
            // pins
            if(rec == null) { ImGui.TextDisabled("Record it to put pins on it."); return; }
            ImGui.Separator();
            ImGui.SetNextItemWidth(90);
            ImGui.Combo("##pinkind", ref pinKind, Kinds, Kinds.Length);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(220);
            ImGui.InputTextWithHint("##pinlabel", "what it is (climax, rest...)", ref pinLabel, 64);
            ImGui.SameLine();
            if(ImGui.Button($"Pin at frame {frame}")) {
                rec.Pins.Add(new TimelinePin { Frame = frame, Kind = pinKind, Label = pinLabel.Trim() });
                rec.Pins.Sort((a, b) => a.Frame.CompareTo(b.Frame));
                plugin.SaveTimelineRecordings();
            }
            var changed = false;
            TimelinePin? remove = null;
            if(ImGui.BeginTable("##pins", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit)) {
                for(var i = 0; i < rec.Pins.Count; i++) {
                    var pin = rec.Pins[i];
                    ImGui.PushID(i);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.SetNextItemWidth(80);
                    var f = pin.Frame;
                    if(ImGui.InputInt("##f", ref f)) { pin.Frame = Math.Clamp(f, 0, frames - 1); changed = true; }
                    ImGui.TableNextColumn();
                    ImGui.SetNextItemWidth(80);
                    var k = pin.Kind;
                    if(ImGui.Combo("##k", ref k, Kinds, Kinds.Length)) { pin.Kind = k; changed = true; }
                    ImGui.TableNextColumn();
                    ImGui.SetNextItemWidth(200);
                    var label = pin.Label;
                    if(ImGui.InputText("##l", ref label, 64)) { pin.Label = label; changed = true; }
                    ImGui.TableNextColumn();
                    if(ImGui.Button("Go")) { if(!plugin.TimelinePausedNow) plugin.TimelinePause(true); plugin.TimelineSeek(pin.Frame); }
                    ImGui.SameLine();
                    if(ImGui.Button("x")) remove = pin;
                    ImGui.PopID();
                }
                ImGui.EndTable();
            }
            if(remove != null) { rec.Pins.Remove(remove); changed = true; }
            if(changed && !ImGui.IsAnyItemActive()) plugin.SaveTimelineRecordings();
            else if(changed) pendingSave = true;
            if(pendingSave && !ImGui.IsAnyItemActive()) { pendingSave = false; plugin.SaveTimelineRecordings(); }
        }

        private bool pendingSave;
        private string emoteFind = string.Empty;

        /// <summary>The partner copy: made in front of you, given an animation (yours, or any emote's), the two synced.</summary>
        private void DrawPartner() {
            ImGui.Separator();
            ImGui.TextUnformatted("Partner copy");
            ImGui.SameLine();
            if(plugin.testClone == 0) {
                if(ImGui.Button("Spawn in front of me")) plugin.TimelineSpawnPartner();
                if(ImGui.IsItemHovered()) PluginTip.Text("A copy of you, facing you, doing what you're doing. Only on your screen.");
                return;
            }
            if(ImGui.Button("Same as mine")) plugin.TimelinePartnerSameAsMine();
            ImGui.SameLine();
            if(ImGui.Button("Sync us")) plugin.TimelineSync();
            if(ImGui.IsItemHovered()) PluginTip.Text("Both started over from the first frame together.");
            ImGui.SameLine();
            if(ImGui.Button("Stop it")) plugin.TimelinePartnerPlay(0);
            ImGui.SameLine();
            if(ImGui.Button("Remove")) plugin.RemoveTestClone();
            ImGui.SetNextItemWidth(220);
            ImGui.InputTextWithHint("##emotefind", "Its animation: find an emote...", ref emoteFind, 48);
            if(emoteFind.Length > 0) {
                if(ImGui.BeginChild("##emotes", new Vector2(0, 120), true))
                    foreach(var (name, command, loop) in plugin.TimelineEmotes()) {
                        if(!name.Contains(emoteFind, StringComparison.OrdinalIgnoreCase) && !command.Contains(emoteFind, StringComparison.OrdinalIgnoreCase)) continue;
                        if(ImGui.Selectable($"{name}  {command}##{loop}")) { plugin.TimelinePartnerPlay(loop); plugin.TimelineSync(); }
                    }
                ImGui.EndChild();
            }
        }
    }
}
