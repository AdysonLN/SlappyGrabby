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

/// <summary>Named start, end, or marker pin placed at a specific frame of a recorded animation timeline.</summary>
internal sealed class TimelinePin {
    public int Frame;
    public int Kind;          // (0 start, 1 end, 2 mark)
    public string Label = string.Empty;
}

/// <summary>Per-frame hip motion, penetration depth, partner link, and user pins recorded from one animation playthrough.</summary>
internal sealed class TimelineRecording {
    public string Key = string.Empty, GamePath = string.Empty, File = string.Empty;
    public int Frames;
    public float[] HipForward = Array.Empty<float>(), HipUp = Array.Empty<float>(), Depth = Array.Empty<float>();
    public bool[] Seen = Array.Empty<bool>();
    public List<TimelinePin> Pins = new();
    public string Partner = string.Empty;   // (the pair's animation, recorded with it - its own recording's key)
    public int SeenCount => Seen.Count(s => s);
}

// The timeline (/slappy timeline, dev): what you (or your target) are playing - its timeline's name, the game file it
// is and the file Penumbra plays for it - its frames (30 a second) with play / pause / a frame on or back / drag to any
// frame (your DPS partner held with you, so the two stay together). Record: one full playthrough of that animation is
// noted frame by frame - only while that one plays - how the hips move and how deep the shaft is; drawn on the bar.
// Pins: put on the bar at a frame, each a start, an end or a mark, with what it is typed in ("climax", "rest"...).
// Saved per animation file (timeline_recordings.json in the plugin's folder) - what the climax will play from later.
internal sealed class TimelineRecorder(Scene scene, TestCopy copyForTests, Playing playing, DpsSpeeds dpsSpeeds,
    LineUps lineUps, OpenHoles openHoles, FilesAhead filesAhead) {
    private Dictionary<string, TimelineRecording>? timelineRecordings;
    private string TimelineFile => Path.Combine(Interface.GetPluginConfigDirectory(), "timeline_recordings.json");
    private readonly Dictionary<nint, SavedSpeed> timelinePaused = new();
    private bool timelineTarget;                                      // (the target's animation, not yours)
    private bool timelineWithPartner = true;
    private volatile TimelineRecording? timelineRecordingNow;           // (being recorded: only while it plays)
    private nint timelineRecordingWho;
    private volatile TimelineRecording? timelinePartnerRecording;       // (the pair's, alongside)
    private nint timelinePartnerWho;

    internal TimelineRecording? Recording => timelineRecordingNow;
    private Dictionary<string, TimelineRecording> TimelineRecordings => timelineRecordings ??= LoadTimelineRecordings();
    internal TimelineRecording? RecordingOf(string key) => TimelineRecordings.GetValueOrDefault(key);

    internal bool UseTarget { get => timelineTarget; set => timelineTarget = value; }
    internal bool WithPartner { get => timelineWithPartner; set => timelineWithPartner = value; }
    internal nint TimelineSubject => TimelineWho(timelineTarget);
    internal List<nint> TimelineActors(nint who, nint watchedLead) => TimelineGroup(who, scene, copyForTests.Address, timelineWithPartner, watchedLead);

    /// <summary>The recording of what they play now (for its depth) - null: not recorded.</summary>
    internal TimelineRecording? SequenceRecording(nint who, int frames) {
        var (key, _, file) = playing.TimelineNowOf(who);
        return TimelineRecordings.TryGetValue(TimelineKeyOf(file, key), out var rec) && rec.Frames == frames ? rec : null;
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
        copyForTests.Spawn(standingInFront: true);
        timelineCopyMineAt = clock.Elapsed.TotalSeconds + 0.6;   // (once it's drawn: your animation on it)
    }

    private double timelineCopyMineAt;

    /// <summary>(Every frame, UI) the copy given your animation once it's up.</summary>
    internal void UpdateTimelinePartner() {
        if(timelineCopyMineAt > 0 && clock.Elapsed.TotalSeconds >= timelineCopyMineAt) {
            timelineCopyMineAt = 0;
            TimelinePartnerSameAsMine();
        }
    }

    internal unsafe void TimelinePartnerPlay(uint timeline) {
        if(copyForTests.Address == 0 || !ObjectAlive(copyForTests.Address)) return;
        var character = (GameCharacter*)copyForTests.Address;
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
        var who = TimelineSubject;
        lineUps.SyncSoon(who, TimelinePartner(who, scene, copyForTests.Address));
    }

    internal bool TimelinePausedNow => timelinePaused.Count > 0;

    // The target or partner can change while held, and the game can reuse a control for another animation.
    internal readonly record struct SavedSpeed(nint Actor, nint Binding, float Speed) {
        internal unsafe hkaDefaultAnimationControl* StillPlaying(nint pointer) {
            if(!ObjectAlive(Actor) || !AnimationControls(Actor, includeEasedOut: true).Contains(pointer)) return null;
            var c = (hkaDefaultAnimationControl*)pointer;
            return (nint)c->hkaAnimationControl.Binding.ptr == Binding ? c : null;
        }
    }

    internal unsafe void Stop() {
        foreach(var (pointer, saved) in timelinePaused) {
            var c = saved.StillPlaying(pointer);
            if(c != null && c->PlaybackSpeed == 0f) c->PlaybackSpeed = saved.Speed;
        }
        timelinePaused.Clear();
    }

    internal unsafe void TimelinePause(bool pause, nint watchedLead) {
        if(!pause) { Stop(); return; }
        foreach(var actor in TimelineActors(TimelineSubject, watchedLead))
            foreach(var pointer in AnimationControls(actor)) {
                var c = (hkaDefaultAnimationControl*)pointer;
                if(float.IsFinite(c->PlaybackSpeed) && c->PlaybackSpeed != 0f)
                    timelinePaused.TryAdd(pointer, new(actor, (nint)c->hkaAnimationControl.Binding.ptr, dpsSpeeds.OwnSpeed(pointer, c->PlaybackSpeed)));
                c->PlaybackSpeed = 0f;
            }
    }

    /// <summary>Everything they (and the partner) play put at this frame.</summary>
    internal unsafe void TimelineSeek(int frame, nint watchedLead) {
        var t = MathF.Max(frame, 0) / TimelineFps;
        foreach(var actor in TimelineActors(TimelineSubject, watchedLead))
            foreach(var pointer in AnimationControls(actor)) {
                var c = (hkaDefaultAnimationControl*)pointer;
                var duration = c->hkaAnimationControl.Binding.ptr->Animation.ptr->Duration;
                if(!float.IsFinite(duration) || duration <= 0) continue;
                c->hkaAnimationControl.LocalTime = t % duration;
            }
    }

    // ---------------------------------------------------------------- recording (the bone update, first thing)

    internal unsafe void TimelineRecordStart() {
        var who = TimelineSubject;
        var (key, gamePath, file) = playing.TimelineNowOf(who);
        if(key.Length == 0) { Say("[Slappy & Grabby] nothing's playing to record."); return; }
        if(TimelineBase(who, out _, out var length) == null || length <= 0) { Say("[Slappy & Grabby] can't read that animation's frames."); return; }
        var frames = Math.Max(1, (int)MathF.Round(length * TimelineFps));
        TimelineRecordings.TryGetValue(TimelineKeyOf(file, key), out var had);
        var rec = new TimelineRecording { Pins = had?.Pins ?? new(), Key = key, GamePath = gamePath, File = file, Frames = frames,
            HipForward = new float[frames], HipUp = new float[frames], Depth = new float[frames], Seen = new bool[frames] };
        TimelineRecordings[TimelineKeyOf(file, key)] = rec;
        // (the pair's animation recorded with it - the two started over together first)
        var partner = TimelinePartner(who, scene, copyForTests.Address);
        timelinePartnerRecording = null;
        if(partner != 0) {
            var (pKey, pGamePath, pFile) = playing.TimelineNowOf(partner);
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
        Stop();
        lineUps.SyncSoon(who, partner);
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

    /// <summary>(The bone update, before anything of ours) this frame of the one being recorded: the hips and the depth.</summary>
    internal unsafe void TimelineRecordFrame() {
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
        foreach(var (taking, inside) in openHoles.AllInUse()) {
            var involved = taking == who;
            foreach(var (from, on, _, _) in scene.Dps) if(on == taking && (from == who || on == who)) involved = true;
            if(involved) deepest = MathF.Max(deepest, inside);
        }
        rec.Depth[frame] = deepest;
        rec.Seen[frame] = true;
    }

    // ---------------------------------------------------------------- saving

    private Dictionary<string, TimelineRecording> LoadTimelineRecordings() {
        try {
            if(File.Exists(TimelineFile))
                return JsonSerializer.Deserialize<Dictionary<string, TimelineRecording>>(File.ReadAllText(TimelineFile), new JsonSerializerOptions { IncludeFields = true }) ?? new();
        } catch(Exception ex) { Log.Warning($"[timeline] couldn't read the recordings ({ex})"); }
        return new();
    }

    internal void SaveTimelineRecordings() {
        try {
            // (as they are now - written off the game's thread)
            var (file, text) = (TimelineFile, JsonSerializer.Serialize(TimelineRecordings, new JsonSerializerOptions { IncludeFields = true }));
            filesAhead.Surely(() => { try { File.WriteAllText(file, text); } catch(Exception ex) { TimelineNotSaved(ex); } });
        } catch(Exception ex) { TimelineNotSaved(ex); }
    }
    private static void TimelineNotSaved(Exception ex) => Log.Warning($"[timeline] couldn't save the recordings ({ex})");
}

/// <summary>Dev window for inspecting, scrubbing, recording, and pinning frames on the local or target character's animation timeline.</summary>
internal sealed class TimelineWindow : Window {
    private readonly TimelineRecorder timeline;
    private readonly Sequence sequence;
    private readonly TestCopy copyForTests;
    private readonly Playing playing;
    private string pinLabel = string.Empty;
    private int pinKind;
    private bool dragging;
    private static readonly string[] Kinds = { "Start", "End", "Mark" };

    internal TimelineWindow(TimelineRecorder timeline, Sequence sequence, TestCopy copyForTests, Playing playing) : base("Timeline###GrabbySlappyTimeline", ImGuiWindowFlags.NoCollapse) {
        this.timeline = timeline;
        this.sequence = sequence;
        this.copyForTests = copyForTests;
        this.playing = playing;
        Size = new Vector2(720, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(480, 260), MaximumSize = new Vector2(4000, 4000) };
    }

    public override void OnClose() { sequence.SequenceStop(); timeline.Stop(); }

    public override unsafe void Draw() {
        var target = timeline.UseTarget;
        if(UiToggle("Target's", ref target)) timeline.UseTarget = target;
        if(ImGui.IsItemHovered()) PluginTip.Text("Your target's animation instead of yours.");
        ImGui.SameLine();
        var withPartner = timeline.WithPartner;
        if(UiToggle("Hold the partner too", ref withPartner)) timeline.WithPartner = withPartner;
        DrawPartner();
        ImGui.Separator();
        var who = timeline.TimelineSubject;
        var (key, gamePath, file) = playing.TimelineNowOf(who);
        if(key.Length == 0) { ImGui.TextDisabled("Nothing playing."); return; }
        ImGui.TextUnformatted($"Timeline: {key}");
        ImGui.TextWrapped($"Game file: {(gamePath.Length > 0 ? gamePath : "?")}");
        var modded = file.Length > 0 && !string.Equals(file, gamePath, StringComparison.OrdinalIgnoreCase);
        ImGui.TextWrapped($"Playing: {(modded ? file : "the game's own")}");
        if(TimelineBase(who, out var time, out var length) == null || length <= 0) { ImGui.TextDisabled("Its frames can't be read."); return; }
        var frames = Math.Max(1, (int)MathF.Round(length * TimelineFps));
        var frame = Math.Clamp((int)(time * TimelineFps), 0, frames - 1);
        var rec = timeline.RecordingOf(TimelineKeyOf(file, key));
        if(rec != null && rec.Frames != frames) rec = null;
        // play / pause / step
        ImGui.Separator();
        var paused = timeline.TimelinePausedNow;
        if(ImGui.Button(paused ? "Play" : "Pause", new Vector2(70, 0))) { sequence.SequenceStop(); timeline.TimelinePause(!paused, sequence.WatchedLead); }
        ImGui.SameLine();
        if(ImGui.Button("<")) { if(!timeline.TimelinePausedNow) timeline.TimelinePause(true, sequence.WatchedLead); timeline.TimelineSeek((frame - 1 + frames) % frames, sequence.WatchedLead); }
        ImGui.SameLine();
        if(ImGui.Button(">")) { if(!timeline.TimelinePausedNow) timeline.TimelinePause(true, sequence.WatchedLead); timeline.TimelineSeek((frame + 1) % frames, sequence.WatchedLead); }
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
            if(!timeline.TimelinePausedNow) timeline.TimelinePause(true, sequence.WatchedLead);
            timeline.TimelineSeek(want, sequence.WatchedLead);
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
            if(rec.Partner.Length > 0 && timeline.RecordingOf(rec.Partner) is { } pair && pair != rec && pair.Frames > 0) {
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
        if(timeline.Recording is { } recording) {
            ImGui.TextUnformatted($"Recording: {recording.SeenCount} / {recording.Frames} frames - let it play through.");
            ImGui.SameLine();
            if(ImGui.Button("Stop")) timeline.TimelineRecordStop();
        } else {
            if(ImGui.Button(rec == null ? "Record this animation" : "Record it again")) timeline.TimelineRecordStart();
            if(ImGui.IsItemHovered()) PluginTip.Text("Notes one full playthrough, frame by frame - only while this animation plays.");
            if(rec != null) { ImGui.SameLine(); ImGui.TextDisabled($"recorded: {rec.SeenCount} / {rec.Frames} frames"); }
        }
        DrawSequenceRow(rec != null);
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
            timeline.SaveTimelineRecordings();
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
                if(ImGui.Button("Go")) { if(!timeline.TimelinePausedNow) timeline.TimelinePause(true, sequence.WatchedLead); timeline.TimelineSeek(pin.Frame, sequence.WatchedLead); }
                ImGui.SameLine();
                if(ImGui.Button("x")) remove = pin;
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        if(remove != null) { rec.Pins.Remove(remove); changed = true; }
        if(changed && !ImGui.IsAnyItemActive()) timeline.SaveTimelineRecordings();
        else if(changed) pendingSave = true;
        if(pendingSave && !ImGui.IsAnyItemActive()) { pendingSave = false; timeline.SaveTimelineRecordings(); }
    }

    /// <summary>(The timeline window) the sequence's row: play / stop, and what part it's in.</summary>
    private void DrawSequenceRow(bool recorded) {
        if(sequence.Now is { } playingNow) {
            if(ImGui.Button("Stop sequence")) sequence.SequenceStop();
            ImGui.SameLine();
            var total = Sequence.Duration;
            ImGui.TextUnformatted($"{playingNow.PartName}   ({clock.Elapsed.TotalSeconds - playingNow.StartedAt:0.0} / {total:0} s)");
        } else {
            if(ImGui.Button("Play the test sequence")) sequence.SequenceStart();
            if(ImGui.IsItemHovered()) PluginTip.Text("This loop, at other speeds: slow, building, hard, bursts, flat out - held deep to come, rest, back at it.");
            if(!recorded) { ImGui.SameLine(); ImGui.TextDisabled("(record it first for the deep hold)"); }
        }
    }

    private bool pendingSave;
    private string emoteFind = string.Empty;

    /// <summary>The partner copy: made in front of you, given an animation (yours, or any emote's), the two synced.</summary>
    private void DrawPartner() {
        ImGui.Separator();
        ImGui.TextUnformatted("Partner copy");
        ImGui.SameLine();
        if(copyForTests.Address == 0) {
            if(ImGui.Button("Spawn in front of me")) timeline.TimelineSpawnPartner();
            if(ImGui.IsItemHovered()) PluginTip.Text("A copy of you, facing you, doing what you're doing. Only on your screen.");
            return;
        }
        if(ImGui.Button("Same as mine")) timeline.TimelinePartnerSameAsMine();
        ImGui.SameLine();
        if(ImGui.Button("Sync us")) timeline.TimelineSync();
        if(ImGui.IsItemHovered()) PluginTip.Text("Both started over from the first frame together.");
        ImGui.SameLine();
        if(ImGui.Button("Stop it")) timeline.TimelinePartnerPlay(0);
        ImGui.SameLine();
        if(ImGui.Button("Remove")) copyForTests.Stop();
        ImGui.SetNextItemWidth(220);
        ImGui.InputTextWithHint("##emotefind", "Its animation: find an emote...", ref emoteFind, 48);
        if(emoteFind.Length > 0) {
            if(ImGui.BeginChild("##emotes", new Vector2(0, 120), true))
                foreach(var (name, command, loop) in timeline.TimelineEmotes()) {
                    if(!name.Contains(emoteFind, StringComparison.OrdinalIgnoreCase) && !command.Contains(emoteFind, StringComparison.OrdinalIgnoreCase)) continue;
                    if(ImGui.Selectable($"{name}  {command}##{loop}")) { timeline.TimelinePartnerPlay(loop); timeline.TimelineSync(); }
                }
            ImGui.EndChild();
        }
    }
}
