using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using CharacterStruct = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// An actor of your own (the DPS window's pink tab): a character beside you, on your screen only - a clone of you, or a
// look somebody saved to an MCDF file (its mods through a Penumbra collection of its own, its outfit and body through
// Glamourer, its sizes through Customize+). It's the copy (TestClone.cs), so everything that takes a copy takes it:
// grabbed, held by the hand, leashed, carried - walked along with you then - and a DPS. It can be put into your
// animation (Copy Anim), and moved a little from where it stands (Clone Offset - gone again once it's led anywhere).
public sealed partial class Plugin {
    /// <summary>Actors about (or GPose): each can have DPS settings of its own - picked above the presets, kept only while
    /// it's there (save them as a preset) - as GPose's actors do.</summary>
    internal bool SceneMode => Client.IsGPosing || testClone != 0;

    /// <summary>What an actor of yours is called in the lists.</summary>
    internal string ActorLabel => actorLook is { } look ? (look.Read?.Description is { Length: > 0 and <= 40 } about ? about : Path.GetFileNameWithoutExtension(look.File)) : "Clone of you";

    internal bool actorDrawerOpen;
    internal bool actorTargetsYou;   // (the actor has you targeted: its head and eyes on you, as anyone's on their target)
    internal float actorDrawerShown;
    private readonly FileDialogManager actorFiles = new();

    // (a look from a file: read in the background, then put on - Penumbra first, then, once it's drawn, the rest)
    private sealed class ActorLook {
        public string File = string.Empty, Folder = string.Empty;
        public Task<McdfLook>? Reading;
        public McdfLook? Read;
        public Guid Collection;
        public Guid Sizes;         // (its Customize+ profile, as put on it - taken off with it)
        public bool Named;         // (it has a name of its own: the other plugins take it for itself, not for you)
        public int Stage;          // (1 being read - not drawn yet; 2 its mods on, waiting to be drawn; 3 all on)
        public double Since;
    }
    private ActorLook? actorLook;
    private const string ActorModTag = "SlappyActor";

    /// <summary>The actor's busy with you - hand in hand, on your leash, carried, or being walked along: where it is is
    /// yours then, not its offset's.</summary>
    private bool ActorLed() {
        if(testClone == 0) return false;
        if(IHoldHandOf(testClone) || MyLeashOn(testClone) || led.ContainsKey(LedKey(testClone))) return true;
        foreach(var c in carries) if(c.On && c.Target == testClone) return true;
        return false;
    }

    internal void SpawnActorClone() {
        ActorLookDrop();
        SpawnTestClone();
        if(testClone != 0) testCloneNote = "A clone of you.";
    }

    internal unsafe void SpawnActorFromFile(string path) {
        ActorLookDrop();
        if(string.IsNullOrWhiteSpace(path) || !File.Exists(path)) { testCloneNote = "That file isn't there."; return; }
        SpawnTestClone();
        if(testClone == 0) return;
        // (not your mods on it: its own, from the file - and a name of its own: unnamed, the other plugins take it for you,
        // and what's put on it lands on you)
        Unparent(((GameObjectStruct*)testClone)->ObjectIndex);
        var named = NameActor(testClone, ActorName);
        var folder = Path.Combine(Path.GetTempPath(), "GrabbySlappy", "actor_" + Guid.NewGuid().ToString("N"));
        var look = new ActorLook { File = path, Folder = folder, Stage = 1, Since = clock.Elapsed.TotalSeconds, Named = named };
        look.Reading = Task.Run(() => { McdfReader.SweepOld(Path.GetDirectoryName(folder)!, folder); return McdfReader.Load(path, folder); });
        actorLook = look;
        testCloneNote = "Reading the file...";
    }

    private const string ActorName = "Slappy Actor";

    /// <summary>A name of its own (and your home world) on an actor of ours: who it is to Penumbra, Glamourer and
    /// Customize+. False: it couldn't be given one - or it would be yours.</summary>
    private unsafe bool NameActor(nint actor, string name) {
        if(actor == 0 || Objects.LocalPlayer is not { } self || string.Equals(self.Name.TextValue, name, StringComparison.OrdinalIgnoreCase)) return false;
        try {
            var bytes = Encoding.UTF8.GetBytes(name);
            var into = ((GameObjectStruct*)actor)->Name;
            if(bytes.Length == 0 || bytes.Length >= into.Length) return false;
            into.Clear();
            bytes.AsSpan().CopyTo(into);
            ((CharacterStruct*)actor)->HomeWorld = ((CharacterStruct*)self.Address)->HomeWorld;
            return true;
        } catch(Exception ex) { Log.Warning($"[actor] no name for it: {ex.Message}"); return false; }
    }

    /// <summary>The look from a file taken off again: its collection gone from Penumbra, its files deleted.</summary>
    private void ActorLookDrop() {
        if(actorLook is not { } look) return;
        actorLook = null;
        if(look.Sizes != Guid.Empty)
            try { Interface.GetIpcSubscriber<Guid, int>("CustomizePlus.Profile.DeleteTemporaryProfileByUniqueId").InvokeFunc(look.Sizes); } catch(Exception) { }
        if(look.Collection != Guid.Empty)
            try { PenumbraFunc<Guid, int>("Penumbra.DeleteTemporaryCollection.V5", look.Collection); } catch(Exception) { }
        var folder = look.Folder;
        var reading = look.Reading;
        Task.Run(async () => {
            try { if(reading != null) await reading; } catch(Exception) { }
            McdfReader.DeleteFolder(folder);
        });
    }

    /// <summary>(Every frame, before the copy's drawn) a look from a file on its way: read - its mods given to Penumbra for
    /// this actor alone - then, drawn, what it wears and its body through Glamourer, its sizes through Customize+.
    /// True: not to be drawn yet.</summary>
    private unsafe bool UpdateActorLook() {
        if(actorLook is not { } look) return false;
        if(testClone == 0) { ActorLookDrop(); return false; }
        var now = clock.Elapsed.TotalSeconds;
        var index = ((GameObjectStruct*)testClone)->ObjectIndex;
        if(look.Stage == 1) {
            if(look.Reading is not { IsCompleted: true } reading) return true;
            if(reading.IsFaulted || reading.IsCanceled) {
                var why = reading.Exception?.GetBaseException().Message ?? "it couldn't be read";
                Log.Warning($"[actor] the look file couldn't be read: {why}");
                RemoveTestClone();
                testCloneNote = $"That file couldn't be read: {why}";
                return false;
            }
            look.Read = reading.Result;
            // (no name of its own: nothing put on it - it'd land on you)
            if(!look.Named) {
                Log.Warning("[actor] the actor has no name of its own - the look left off");
                look.Stage = 3;
                testCloneNote = "Couldn't set it up for a look of its own - shown as a clone of you.";
                return false;
            }
            // (its mods: a collection of its own in Penumbra, this actor's alone)
            try {
                var (made, collection) = PenumbraFunc<string, string, (int, Guid)>("Penumbra.CreateTemporaryCollection.V6", "GrabbySlappy", "Slappy Actor");
                if(made == 0 && collection != Guid.Empty) {
                    look.Collection = collection;
                    var added = PenumbraFunc<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5", ActorModTag, collection, look.Read.Redirects, look.Read.Manipulations, 0);
                    var assigned = PenumbraFunc<Guid, int, bool, int>("Penumbra.AssignTemporaryCollection.V5", collection, index, true);
                    if(LoggingOn || added != 0 || assigned != 0) Log.Warning($"[actor] {look.Read.Redirects.Count} files of the look given to Penumbra: mod {added}, collection {assigned} (0: taken)");
                    if(added != 0 || assigned != 0) testCloneNote = $"Penumbra didn't take its mods ({added}/{assigned}).";
                } else Log.Warning($"[actor] Penumbra made no collection for the look ({made})");
            } catch(Exception ex) {
                Log.Warning($"[actor] Penumbra couldn't take the look's mods: {ex.Message}");
                testCloneNote = "Penumbra isn't there - shown without the file's mods.";
            }
            look.Stage = 2;
            look.Since = now;
            return false;
        }
        if(look.Stage == 2) {
            // (drawn, and a moment after: what it wears, its body - then its sizes)
            if(((GameObjectStruct*)testClone)->DrawObject == null || now - look.Since < 0.4) return false;
            var said = new List<string>();
            if(look.Read is { Glamourer.Length: > 0 } read)
                try {
                    // (what it wears and its body both - not locked, not "once": Glamourer keeps it on through a redraw)
                    var answer = Interface.GetIpcSubscriber<object, int, uint, ulong, int>("Glamourer.ApplyState").InvokeFunc(read.Glamourer, index, 0u, 6ul);
                    if(LoggingOn || answer != 0) Log.Warning($"[actor] Glamourer answered {answer} to the look (0: taken)");
                    if(answer != 0) said.Add($"Glamourer wouldn't take its look ({answer})");
                } catch(Exception ex) { said.Add("Glamourer isn't there"); Log.Warning($"[actor] Glamourer: {ex.Message}"); }
            // (its sizes - a Customize+ profile: left off for now. Put on the actor it landed on you instead, and stayed)
            look.Stage = 3;
            if(LoggingOn) Log.Warning($"[actor] look on: object {index}, named \"{NameOf(testClone)}\"");
            if(!testCloneNote.StartsWith("Penumbra", StringComparison.Ordinal))
                testCloneNote = said.Count > 0 ? string.Join(", ", said) + "." : look.Read?.Description is { Length: > 0 } about ? about : Path.GetFileNameWithoutExtension(look.File);
        }
        return false;
    }

    // ---------------------------------------------------------------- the drawer (the DPS window's pink tab)

    private const float ActorTabDown = 44f;   // (under the align nudge's own tab)

    /// <summary>(The DPS window) a second tab under the align nudge's - pink, a white arrow: the actor's drawer.</summary>
    internal void DrawActorDrawer(Vector2 windowAt, Vector2 windowSize) {
        actorFiles.Draw();
        if(Client.IsGPosing) { actorDrawerShown = 0f; return; }
        var scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.1f);
        actorDrawerShown = Math.Clamp(actorDrawerShown + (actorDrawerOpen ? dt : -dt) / 0.18f, 0f, 1f);
        var t = actorDrawerShown * actorDrawerShown * (3f - 2f * actorDrawerShown);
        var pad = 8f * scale;
        var row = ImGui.GetFrameHeight();
        var gap = style.ItemSpacing.Y;
        var sliderWidth = 110f * scale;
        var panel = pad + sliderWidth + style.ItemInnerSpacing.X + ImGui.CalcTextSize("Back / forward").X + pad;
        var has = testClone != 0;
        var rows = has ? 6 + (actorOffsetOpen ? 4 : 0) : 2;   // (the title, the buttons, a line or two of what it is, the offset)
        var height = pad + row * rows + gap * (rows - 1) + pad;
        var tab = 16f * scale;
        var tabHeight = 40f * scale;
        var width = tab + panel * t;
        // (under the align nudge's tab - under its whole panel while that's out)
        var alignOut = alignDrawerShown > 0.01f ? pad + row * 5 + gap * 4 + pad + 4f * scale : 0f;
        var top = windowAt.Y + ImGui.GetFontSize() + style.FramePadding.Y * 2 + 4f * scale + MathF.Max(ActorTabDown * scale, alignOut);
        var view = ImGui.GetMainViewport();
        var right = windowAt.X - (tab + panel) < view.Pos.X;
        ImGui.SetNextWindowPos(new Vector2(right ? windowAt.X + windowSize.X : windowAt.X - width, top), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(width, t > 0.01f ? MathF.Max(height, tabHeight) : tabHeight), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0, 0, 0, 0));
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollWithMouse;
        var shown = ImGui.Begin("##dpsactordrawer", flags);
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(2);
        if(!shown) { ImGui.End(); return; }
        var draw = ImGui.GetWindowDrawList();
        var at = ImGui.GetWindowPos();
        var rounding = style.WindowRounding;
        var outerCorners = right ? ImDrawFlags.RoundCornersRight : ImDrawFlags.RoundCornersLeft;
        if(t > 0.01f) {
            var panelAt = at + new Vector2(right ? tab : 0f, 0f);
            var panelEnd = panelAt + new Vector2(panel * t, MathF.Max(height, tabHeight));
            draw.AddRectFilled(panelAt, panelEnd, ImGui.GetColorU32(ImGuiCol.WindowBg), rounding, outerCorners);
            if(style.WindowBorderSize > 0) draw.AddRect(panelAt, panelEnd, ImGui.GetColorU32(ImGuiCol.Border), rounding, outerCorners, style.WindowBorderSize);
            var x = right ? tab + pad - panel * (1f - t) : pad - panel * (1f - t);
            var inner = panel - pad * 2;
            ImGui.SetCursorPos(new Vector2(x, pad));
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Actor");
            if(ImGui.IsItemHovered()) ImGui.SetTooltip("A character beside you, on your screen only.\nGrab it, hold its hand, leash or carry it - it walks along with you.");
            if(has) {
                var removeWidth = ImGui.CalcTextSize("Remove").X + style.FramePadding.X * 2;
                ImGui.SameLine(x + inner - removeWidth);
                if(ImGui.Button("Remove##actor")) { ActorLookDrop(); RemoveTestClone(); testCloneNote = string.Empty; }
            }
            // (Spawn actor: not made yet - what it's to be picked first)
            ImGui.SetCursorPosX(x);
            if(ImGui.Button(has ? "Spawn another##actor" : "Spawn actor##actor", new Vector2(has ? 0 : inner, 0))) ImGui.OpenPopup("##actorpick");
            if(has && ImGui.IsItemHovered()) ImGui.SetTooltip("This one goes - one actor at a time.");
            if(ImGui.BeginPopup("##actorpick")) {
                if(ImGui.Selectable("A clone of you")) SpawnActorClone();
                if(ImGui.Selectable("From an MCDF file..."))
                    actorFiles.OpenFileDialog("Pick an MCDF file", "MCDF{.mcdf}", (ok, path) => { if(ok && !string.IsNullOrEmpty(path)) SpawnActorFromFile(path); });
                ImGui.EndPopup();
            }
            if(has) {
                // (your animation, as you are now - kept till it's let go)
                ImGui.SameLine();
                var copying = testCloneAnim != 0;
                if(ImGui.Button(copying ? "Free Anim##actor" : "Copy Anim##actor")) { if(copying) FreeTestCloneAnim(); else LockTestCloneAnim(); }
                if(ImGui.IsItemHovered()) ImGui.SetTooltip(copying ? "Back to its own animation." : "Puts it in the animation you're in now - it stays in it.");
                ImGui.SetCursorPosX(x);
                if(ImGui.Button(actorTargetsYou ? "Untarget you##actor" : "Target you##actor")) actorTargetsYou = !actorTargetsYou;
                if(ImGui.IsItemHovered()) ImGui.SetTooltip(actorTargetsYou ? "It stops looking at you." : "It targets you: its head and eyes follow you.");
                ImGui.SetCursorPosX(x);
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + inner);
                ImGui.TextDisabled(actorLook is { Stage: 1 } ? "Reading the file..." : testCloneNote.Length > 0 ? Clip(testCloneNote, inner) : "A clone of you.");
                ImGui.PopTextWrapPos();
                // (moved a little from where it stands - not while it's led: that puts it back)
                ImGui.SetCursorPosX(x);
                var ledNow = ActorLed();
                ImGui.SetNextItemOpen(actorOffsetOpen);
                actorOffsetOpen = ImGui.TreeNodeEx("Clone Offset##actoroffset", ImGuiTreeNodeFlags.NoTreePushOnOpen);
                if(ImGui.IsItemHovered()) ImGui.SetTooltip("Moves it from where it stands.\nHeld by the hand, leashed or carried, it goes back to none.");
                if(actorOffsetOpen) {
                    ImGui.BeginDisabled(ledNow);
                    var by = TestCloneOffset;
                    var turn = TestCloneTurn.Y;
                    void Row(string label, string id, ref float value, float speed, string format) {
                        ImGui.SetCursorPosX(x);
                        ImGui.SetNextItemWidth(sliderWidth);
                        ImGui.DragFloat($"{label}##{id}", ref value, speed, 0f, 0f, format);
                        if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) value = 0f;
                    }
                    Row("Down / up", "actory", ref by.Y, 0.1f, "%.1f cm");
                    Row("Back / forward", "actorz", ref by.Z, 0.1f, "%.1f cm");
                    Row("Left / right", "actorx", ref by.X, 0.1f, "%.1f cm");
                    Row("Turn", "actorturn", ref turn, 0.2f, "%.1f deg");
                    if(!ledNow) {
                        TestCloneOffset = Vector3.Clamp(by, new Vector3(-300f), new Vector3(300f));
                        TestCloneTurn = new Vector3(TestCloneTurn.X, WrapDegrees(turn), TestCloneTurn.Z);
                    }
                    ImGui.EndDisabled();
                }
            }
        }
        // the tab: pink, a white arrow
        var tabAt = at + new Vector2(right ? 0f : width - tab, 0f);
        var tabSize = new Vector2(tab, tabHeight);
        ImGui.SetCursorScreenPos(tabAt);
        if(ImGui.InvisibleButton("##actordrawertab", tabSize)) actorDrawerOpen = !actorDrawerOpen;
        var hovered = ImGui.IsItemHovered();
        draw.AddRectFilled(tabAt, tabAt + tabSize, ImGui.GetColorU32(hovered ? new Vector4(0.95f, 0.45f, 0.72f, 1f) : new Vector4(0.86f, 0.36f, 0.63f, 1f)), rounding, outerCorners);
        var pointsLeft = right ? actorDrawerOpen : !actorDrawerOpen;
        SettingsWindow.IconText(draw, tabAt + tabSize / 2, pointsLeft ? Dalamud.Interface.FontAwesomeIcon.ChevronLeft : Dalamud.Interface.FontAwesomeIcon.ChevronRight, Vector4.One, 0.8f);
        if(hovered) ImGui.SetTooltip(actorDrawerOpen ? "Put the actor's panel away" : "Actor: a clone of you, or a look from an MCDF file, beside you");
        ImGui.End();
    }

    private bool actorOffsetOpen;

    private static string Clip(string text, float width) {
        if(ImGui.CalcTextSize(text).X <= width * 2f) return text;
        while(text.Length > 8 && ImGui.CalcTextSize(text + "...").X > width * 2f) text = text[..^4];
        return text + "...";
    }
}

/// <summary>A look read from an MCDF file: what it wears and its body (Glamourer's own text), its sizes (a Customize+
/// profile), its mods' manipulations (Penumbra's own text) - and each game path it changes, with the file to show for it.</summary>
internal sealed class McdfLook {
    public string Description = string.Empty, Glamourer = string.Empty, CustomizePlus = string.Empty, Manipulations = string.Empty;
    public readonly Dictionary<string, string> Redirects = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Reading MCDF files - the files character sync plugins save a character's look into. The file: one stream,
/// packed in chunks (each: a few small numbers - packed or not, how long unpacked, how long packed - then its bytes, LZ4
/// blocks); unpacked: "MCDF", a version byte, how long the description is, the description (JSON: the look, and its files
/// by game path and length), then every file's bytes one after another, in the description's order.</summary>
internal static class McdfReader {
    private const long MostBytes = 4L << 30;
    private const int MostFiles = 20000, MostDescription = 64 << 20, MostChunk = 64 << 20;

    public static McdfLook Load(string path, string folder) {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        var stream = new Chunks(file);
        var start = new byte[9];
        if(!stream.Fill(start, 9) || start[0] != 'M' || start[1] != 'C' || start[2] != 'D' || start[3] != 'F') throw new InvalidDataException("not an MCDF file");
        if(start[4] != 1) throw new InvalidDataException($"a newer kind of MCDF file ({start[4]})");
        var length = BitConverter.ToInt32(start, 5);
        if(length < 2 || length > MostDescription) throw new InvalidDataException("the file's damaged");
        var json = new byte[length];
        if(!stream.Fill(json, length)) throw new InvalidDataException("the file's cut short");
        var look = new McdfLook();
        var files = new List<(List<string> Paths, long Length)>();
        using(var document = JsonDocument.Parse(json)) {
            var root = document.RootElement;
            if(root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("the file's damaged");
            look.Description = Text(root, "Description");
            look.Glamourer = Text(root, "GlamourerData");
            look.Manipulations = Text(root, "ManipulationData");
            // (the sizes: the profile's own text, kept as base64 in the file)
            var sizes = Text(root, "CustomizePlusData");
            if(sizes.Length > 0)
                try { look.CustomizePlus = Encoding.UTF8.GetString(Convert.FromBase64String(sizes)); } catch(FormatException) { look.CustomizePlus = sizes.TrimStart().StartsWith('{') ? sizes : string.Empty; }
            long total = 0;
            if(root.TryGetProperty("Files", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach(var one in list.EnumerateArray()) {
                    if(one.ValueKind != JsonValueKind.Object || !one.TryGetProperty("Length", out var size) || !size.TryGetInt64(out var bytes) || bytes < 0) throw new InvalidDataException("the file's damaged");
                    total += bytes;
                    files.Add((Paths(one), bytes));
                    if(files.Count > MostFiles || total > MostBytes) throw new InvalidDataException("the file's too big");
                }
            if(root.TryGetProperty("FileSwaps", out var swaps) && swaps.ValueKind == JsonValueKind.Array)
                foreach(var one in swaps.EnumerateArray()) {
                    if(one.ValueKind != JsonValueKind.Object) continue;
                    var to = Text(one, "FileSwapPath");
                    if(!GamePath(to)) continue;
                    foreach(var from in Paths(one)) look.Redirects[from] = to;
                }
        }
        Directory.CreateDirectory(folder);
        var buffer = new byte[1 << 16];
        for(var i = 0; i < files.Count; i++) {
            var (paths, left) = files[i];
            // (kept under a number of its own - never a name from the file)
            var target = paths.Count > 0 ? Path.Combine(folder, $"{i}.tmp") : null;
            using(var output = target != null ? new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16) : null)
                while(left > 0) {
                    var read = stream.Read(buffer, (int)Math.Min(buffer.Length, left));
                    if(read <= 0) throw new InvalidDataException("the file's cut short");
                    output?.Write(buffer, 0, read);
                    left -= read;
                }
            if(target != null) foreach(var gamePath in paths) look.Redirects[gamePath] = target;
        }
        return look;
    }

    private static string Text(JsonElement at, string name) => at.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static List<string> Paths(JsonElement at) {
        var paths = new List<string>();
        if(at.TryGetProperty("GamePaths", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach(var one in list.EnumerateArray())
                if(one.ValueKind == JsonValueKind.String && one.GetString() is { } path && GamePath(path)) paths.Add(path);
        return paths;
    }

    /// <summary>A path inside the game's own files: folders by "/", nothing leading out of them, no drive.</summary>
    private static bool GamePath(string path) =>
        path.Length is > 2 and <= 260 && path.Contains('/') && !path.StartsWith('/') && !path.Contains("..", StringComparison.Ordinal) && !path.Contains(':') && !path.Contains('\\');

    /// <summary>A look's folder deleted - only one of ours: "actor_..." in the plugin's own folder in the temp folder.</summary>
    public static void DeleteFolder(string folder) {
        try {
            if(string.IsNullOrEmpty(folder) || !Path.GetFileName(folder).StartsWith("actor_", StringComparison.Ordinal) || Path.GetFileName(Path.GetDirectoryName(folder)) != "GrabbySlappy") return;
            if(Directory.Exists(folder)) Directory.Delete(folder, true);
        } catch(Exception) { }
    }

    /// <summary>What earlier sessions left behind: every look's folder but this one, more than a minute old.</summary>
    public static void SweepOld(string parent, string keep) {
        try {
            if(!Directory.Exists(parent)) return;
            foreach(var folder in Directory.GetDirectories(parent, "actor_*"))
                if(!string.Equals(folder, keep, StringComparison.OrdinalIgnoreCase) && (DateTime.UtcNow - Directory.GetCreationTimeUtc(folder)).TotalMinutes > 1) DeleteFolder(folder);
        } catch(Exception) { }
    }

    /// <summary>The packed stream, read back chunk by chunk.</summary>
    private sealed class Chunks {
        private readonly Stream raw;
        private byte[] chunk = Array.Empty<byte>(), packed = Array.Empty<byte>();
        private int length, offset;

        public Chunks(Stream raw) { this.raw = raw; }

        public bool Fill(byte[] into, int count) {
            var done = 0;
            while(done < count) {
                var read = Read(into, count - done, done);
                if(read <= 0) return false;
                done += read;
            }
            return true;
        }

        public int Read(byte[] into, int count, int at = 0) {
            if(offset >= length && !Next()) return 0;
            var take = Math.Min(count, length - offset);
            Buffer.BlockCopy(chunk, offset, into, at, take);
            offset += take;
            return take;
        }

        private bool Next() {
            if(!Number(out var flags)) return false;   // (the end)
            if((flags >> 2) != 0) throw new InvalidDataException("not an MCDF file");
            if(!Number(out var original) || original == 0 || original > MostChunk) throw new InvalidDataException("the file's damaged");
            var isPacked = (flags & 1) != 0;
            ulong packedLength = original;
            if(isPacked && (!Number(out packedLength) || packedLength == 0 || packedLength > original)) throw new InvalidDataException("the file's damaged");
            if(chunk.Length < (int)original) chunk = new byte[(int)original];
            if(!isPacked) Exactly(chunk, (int)original);
            else {
                if(packed.Length < (int)packedLength) packed = new byte[(int)packedLength];
                Exactly(packed, (int)packedLength);
                Unpack(packed, (int)packedLength, chunk, (int)original);
            }
            length = (int)original;
            offset = 0;
            return true;
        }

        private void Exactly(byte[] into, int count) {
            var done = 0;
            while(done < count) {
                var read = raw.Read(into, done, count - done);
                if(read <= 0) throw new InvalidDataException("the file's cut short");
                done += read;
            }
        }

        // (a number: seven bits a byte, lowest first, the top bit saying more follow)
        private bool Number(out ulong value) {
            value = 0;
            for(var shift = 0; shift < 64; shift += 7) {
                var b = raw.ReadByte();
                if(b < 0) { if(shift == 0) return false; throw new InvalidDataException("the file's cut short"); }
                value |= (ulong)(b & 0x7F) << shift;
                if((b & 0x80) == 0) return true;
            }
            throw new InvalidDataException("the file's damaged");
        }

        /// <summary>One LZ4 block: runs of bytes as they are, and copies of what came before (how far back, how long).</summary>
        private static void Unpack(byte[] from, int fromLength, byte[] to, int toLength) {
            int s = 0, d = 0;
            try {
                while(s < fromLength) {
                    int token = from[s++];
                    var plain = token >> 4;
                    if(plain == 15) { int more; do { more = from[s++]; plain += more; } while(more == 255); }
                    if(plain > 0) {
                        if(s + plain > fromLength || d + plain > toLength) throw new InvalidDataException("the file's damaged");
                        Buffer.BlockCopy(from, s, to, d, plain);
                        s += plain; d += plain;
                    }
                    if(s >= fromLength) break;   // (the last run: nothing copied after it)
                    var back = from[s] | (from[s + 1] << 8);
                    s += 2;
                    var copy = token & 15;
                    if(copy == 15) { int more; do { more = from[s++]; copy += more; } while(more == 255); }
                    copy += 4;
                    if(back == 0 || back > d || d + copy > toLength) throw new InvalidDataException("the file's damaged");
                    var m = d - back;
                    for(var i = 0; i < copy; i++) to[d++] = to[m++];
                }
            } catch(IndexOutOfRangeException) { throw new InvalidDataException("the file's damaged"); }
            if(d != toLength) throw new InvalidDataException("the file's damaged");
        }
    }
}
