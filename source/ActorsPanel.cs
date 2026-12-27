using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;

namespace GrabbySlappy;

internal sealed class ActorsPanel(Actors ownActors, ActorSettings actorSettings, ActorLooks actorLooks, ActorAnimations actorAnimations,
    Crouching crouching, DpsActors dpsActors, PosedDps posedDps, Settings config, Action Save, Func<nint, string> GposeActorName, Func<bool> handLocked) {
    private readonly FileDialogManager actorFiles = new();
    private bool actorDrawerOpen;
    private float actorDrawerShown;
    internal float Bottom { get; private set; }   // (the screen's Y its panel ends at - 0: put away; the GPose settings' panel goes under it)
    internal const float ActorTabDown = 44f;   // (under the align nudge's own tab)
    private bool actorOffsetOpen, actorSceneOpen;
    private nint sceneGiver, sceneReceiver;
    private int sceneSpot;
    private static readonly int[] SceneSpots = { 0, 2, 1, DpsTits, DpsLeftHand, DpsRightHand };

    internal void Open() => actorDrawerOpen = true;
    internal void Close() { actorDrawerOpen = false; actorDrawerShown = 0f; }

    /// <summary>(The DPS window) a second tab under the align nudge's - pink, a white person: the actors' drawer.</summary>
    internal void Draw(Vector2 windowAt, Vector2 windowSize, bool alignShowing) {
        actorFiles.Draw();
        var posing = Client.IsGPosing;   // (GPose: the same panel - its DPS Scene is who gives and receives there, among every actor)
        var scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.1f);
        actorDrawerShown = Math.Clamp(actorDrawerShown + (actorDrawerOpen ? dt : -dt) / 0.18f, 0f, 1f);
        var t = actorDrawerShown * actorDrawerShown * (3f - 2f * actorDrawerShown);
        var pad = 8f * scale;
        var row = ImGui.GetFrameHeight();
        var gap = style.ItemSpacing.Y;
        var sliderWidth = 120f * scale;
        var panel = pad + 310f * scale + pad;
        var me = Objects.LocalPlayer?.Address ?? 0;
        var actors = ownActors.All;
        var picked = ownActors.Picked();
        var said = picked?.Note is { Length: > 0 } note ? note : ownActors.Said;
        // (as tall as what's in it: the title, the spawn row, each actor, what's said, the buttons, the two dropdowns)
        var rows = 2 + actors.Count + (said.Length > 0 ? 2 : 0) + (picked != null ? 2 + (picked is { Look.FromYou: true } ? 1 : 0) + (actorOffsetOpen ? 5 : 0) : 0) +
            (picked != null && !Client.IsGPosing ? 1 + (actorSceneOpen ? 5 + posedDps.All.Count : 0) : 0);
        var height = pad + row * rows + gap * (rows - 1) + pad;
        var tab = 16f * scale;
        var tabHeight = 40f * scale;
        var width = tab + panel * t;
        // (under the align nudge's tab - under its whole panel while that's out)
        var alignOut = alignShowing ? pad + row * 5 + gap * 4 + pad + 4f * scale : 0f;
        var top = windowAt.Y + ImGui.GetFontSize() + style.FramePadding.Y * 2 + 4f * scale + MathF.Max(ActorTabDown * scale, alignOut);
        var view = ImGui.GetMainViewport();
        var right = windowAt.X - (tab + panel) < view.Pos.X;
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollWithMouse;
        // (the panel: its own window, beside the tab's strip - only while it's out)
        var panelOn = t > 0.01f;
        var shown = false;
        if(panelOn) {
            ImGui.SetNextWindowPos(new Vector2(right ? windowAt.X + windowSize.X + tab : windowAt.X - width, top), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(MathF.Max(panel * t, 1f), MathF.Max(height, tabHeight)), ImGuiCond.Always);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
            ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0, 0, 0, 0));
            shown = ImGui.Begin("##dpsactordrawer", flags);
            ImGui.PopStyleColor();
            ImGui.PopStyleVar(3);
        }
        ImDrawListPtr draw = default;
        var at = Vector2.Zero;
        if(shown) { draw = ImGui.GetWindowDrawList(); at = ImGui.GetWindowPos(); }
        var rounding = style.WindowRounding;
        var outerCorners = right ? ImDrawFlags.RoundCornersRight : ImDrawFlags.RoundCornersLeft;
        var pink = new Vector4(0.86f, 0.36f, 0.63f, 1f);
        // (as the DPS window itself: rounded, the tiles' colours)
        if(shown) Look.DpsComboStyle(true);
        try {
        if(shown) {
            var panelAt = at;
            var panelEnd = panelAt + new Vector2(panel * t, MathF.Max(height, tabHeight));
            draw.AddRectFilled(panelAt, panelEnd, ImGui.GetColorU32(ImGuiCol.WindowBg), rounding, outerCorners);
            if(style.WindowBorderSize > 0) draw.AddRect(panelAt, panelEnd, ImGui.GetColorU32(ImGuiCol.Border), rounding, outerCorners, style.WindowBorderSize);
            var x = pad - panel * (1f - t);
            var inner = panel - pad * 2;
            ImGui.SetCursorPos(new Vector2(x, pad));
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.85f, 1f), "Actors");
            if(ownActors.ControlOn) { ImGui.SameLine(); ImGui.TextColored(new Vector4(1f, 0.25f, 0.25f, 1f), "CONTROLLING ACTOR!"); }
            if(ImGui.IsItemHovered()) PluginTip.Text("Characters beside you, on your screen only.\nGrab one, hold its hand, leash or carry it - it walks along with you.");
            // (Spawn actor: not made yet - what it's to be picked first)
            ImGui.SetCursorPosX(x);
            ImGui.BeginDisabled(ownActors.Full);
            if(ImGui.Button("Spawn actor##actor", new Vector2(inner, 0))) ImGui.OpenPopup("##actorpick");
            ImGui.EndDisabled();
            if(PluginTip.BeginPopup("##actorpick")) {
                if(ImGui.Selectable("A clone of you")) ownActors.SpawnActorClone();
                if(ImGui.Selectable("From an MCDF file..."))
                    actorFiles.OpenFileDialog("Pick an MCDF file", "MCDF{.mcdf}", (ok, path) => { if(ok && !string.IsNullOrEmpty(path)) ownActors.SpawnActorFromFile(path); });
                PluginTip.EndPopup();
            }
            // (each one: clicked - targeted; the x: gone)
            nint gone = 0;
            var closeWidth = ImGui.CalcTextSize("x").X + style.FramePadding.X * 2;
            // (GPose: every actor there - the one clicked is your GPose target: the one you pose as, whose grabs and
            // kisses the mouse's are, whose settings show - as the GPose window's own list was)
            if(posing) {
                var posedAs = Targets.GPoseTarget?.Address ?? 0;
                var yourself = actorSettings.GposeSelfCopy();
                foreach(var (address, name) in dpsActors.DpsPoseActors()) {
                    var ours = ownActors.OfMine(address);
                    if(ours == null) continue;   // (your own actors only - anyone else there is still in the giver / receiver lists)
                    ImGui.SetCursorPosX(x);
                    var chosen = address == posedAs;
                    if(chosen) ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.6f, 0.85f, 1f));
                    if(ImGui.Selectable($"{name}##actorrowg{address}", chosen, ImGuiSelectableFlags.None, new Vector2(inner - closeWidth - style.ItemSpacing.X, row))) {
                        // (clicked again: yourself again)
                        if(chosen) { try { if(yourself != null) Targets.GPoseTarget = yourself; } catch(Exception) { } }
                        else {
                            try { foreach(var obj in Objects) if(obj.Address == address) { Targets.GPoseTarget = obj; break; } } catch(Exception) { }
                            ownActors.Click(address);
                        }
                    }
                    if(chosen) ImGui.PopStyleColor();
                    if(ImGui.IsItemHovered()) PluginTip.Show(null, chosen ? "Use this actor for poses, grabs, kisses and settings." : null, (chosen ? "Return to yourself" : "Pose as this actor", "LMB"));
                    if(ours != null) {
                        ImGui.SameLine(x + inner - closeWidth);
                        if(ImGui.Button($"x##actorgoneg{address}")) gone = address;
                    }
                }
            } else
            foreach(var a in actors.ToArray()) {
                ImGui.SetCursorPosX(x);
                var isPicked = picked == a;
                if(isPicked) ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.6f, 0.85f, 1f));
                var label = a.Look is { Stage: 1, FromYou: false } ? $"{a.Label} (reading...)" : a.Label;
                if(ImGui.Selectable($"{label}##actorrow{a.Address}", isPicked, ImGuiSelectableFlags.None, new Vector2(inner - closeWidth - style.ItemSpacing.X, row)))
                {
                    if(isPicked) {
                        // (clicked again: let go of - the DPS settings yours again)
                        ownActors.Click(0);
                        actorSettings.StopEditing(a.Address);
                    } else {
                        ownActors.Click(a.Address);
                        actorSettings.Edit(a.Address);   // (...and the DPS settings its own)
                        try { foreach(var obj in Objects) if(obj.Address == a.Address) { Targets.Target = obj; break; } } catch(Exception) { }
                        // (not taken that way: put there as it is)
                        try { ownActors.ActorTargetStraight(a.Address); } catch(Exception) { }
                    }
                }
                if(isPicked) ImGui.PopStyleColor();
                if(ImGui.IsItemHovered()) PluginTip.Show(null, isPicked ? null : a.GameTargets || !a.Drawn ? "Settings appear below."
                    : $"Settings appear below. The game won't target this actor ({a.GameSays}).", (isPicked ? "Release actor" : a.GameTargets || !a.Drawn ? "Select and target" : "Select actor", "LMB"));
                ImGui.SameLine(x + inner - closeWidth);
                if(ImGui.Button($"x##actorgone{a.Address}")) gone = a.Address;
            }
            if(gone != 0) ownActors.Remove(gone);
            if(said.Length > 0) {
                ImGui.SetCursorPosX(x);
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + inner);
                ImGui.TextDisabled(Clip(said, inner));
                ImGui.PopTextWrapPos();
            }
            var hasPicked = picked != null && actors.Contains(picked);
            if(hasPicked) {
              {
                // (the one targeted: your animation, as you are now - kept till it's let go; you targeted - its head on you)
                ImGui.SetCursorPosX(x);
                ImGui.BeginDisabled(picked == null);
                var copying = picked is { Anim: not 0 };
                if(ImGui.Button(copying ? "Free Anim##actor" : "Set Anim##actor") && picked != null) { if(copying) actorAnimations.Free(picked); else actorAnimations.Copy(picked, ownActors.YouNow()); }
                if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
                    if(picked == null) PluginTip.Text("Select an actor above first.");
                    else PluginTip.Action(copying ? "Restore original animation" : "Keep actor in your current animation");
                }
                ImGui.SameLine();
                var looking = picked is { TargetsYou: true };
                if(ImGui.Button(looking ? "Untarget you##actor" : "Target you##actor") && picked != null) picked.TargetsYou = !looking;
                if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
                    if(picked == null) PluginTip.Text("Select an actor above first.");
                    else PluginTip.Action(looking ? "Stop tracking you" : "Follow you with head and eyes");
                }
                // (the mouse's grabs, slaps and kisses: this actor's, while it's picked - off unless ticked)
                if(picked != null && !posing) {   // (GPose: the one clicked above is the one controlled - nothing to tick)
                    ImGui.SameLine();
                    var theirHands = picked.HandsOn;
                    if(UiToggle("Actor Controls##actor", ref theirHands)) {
                        picked.HandsOn = theirHands;
                        if(!theirHands && !handLocked()) ownActors.ActorHandsDrop(picked);
                    }
                    if(ImGui.IsItemHovered()) PluginTip.Text("Grabs, slaps and kisses with the mouse are this actor's, not yours, while it's picked - and the\nclimax heart is its own: Cum, Aimed cum, Clean up, Push out.\nYour own hands stay as they are. On your screen only - your pairs never see it.");
                }
                ImGui.EndDisabled();
                // (a clone of you stays as you were when it was made - made you again, as you are now, only when asked)
                if(picked is { Look.FromYou: true }) {
                    ImGui.SetCursorPosX(x);
                    ImGui.BeginDisabled(picked.Look.Stage != 3);
                    if(ImGui.Button("Update Look##actor")) actorLooks.Renew(picked, ownActors.LiftOfYou());
                    ImGui.EndDisabled();
                    if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("Your look as it is now put on this clone.\nOtherwise it stays as you were when it was made.");
                }
                // (moved a little from where it stands - not while it's led: that puts it back)
                ImGui.SetCursorPosX(x);
                ImGui.SetNextItemOpen(actorOffsetOpen);
                actorOffsetOpen = ImGui.TreeNodeEx("Actor Offset##actoroffset", ImGuiTreeNodeFlags.NoTreePushOnOpen);
                if(ImGui.IsItemHovered()) PluginTip.Text("Moves and crouches the one picked where it stands.\nHeld by the hand, leashed or carried, it goes back to none.");
                if(actorOffsetOpen) {
                    var ledNow = picked == null || ownActors.Led(picked.Address);
                    ImGui.BeginDisabled(ledNow);
                    var by = picked?.Offset ?? Vector3.Zero;
                    var turn = picked?.Turn ?? 0f;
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
                    // (how far down - as the crouch key and wheel take you: knees bent, on the knees, sat back on the heels)
                    var down = (picked != null ? crouching.LevelOf(picked) : 0f) / Crouching.Most * 100f;
                    ImGui.SetCursorPosX(x);
                    ImGui.SetNextItemWidth(sliderWidth);
                    // (only when moved here: risen on the knees - the wheel's - is past the slider's end, and stays as it is)
                    var crouchMoved = ImGui.SliderFloat("Crouch##actorcrouch", ref down, 0f, 100f, "%.0f%%");
                    if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { down = 0f; crouchMoved = true; }
                    if(ImGui.IsItemHovered()) PluginTip.Action("Return to standing", "RMB");
                    if(crouchMoved && !ledNow && picked != null) crouching.Set(picked.Address, Math.Clamp(down, 0f, 100f) / 100f * Crouching.Most);
                    if(!ledNow && picked != null) {
                        picked.Offset = Vector3.Clamp(by, new Vector3(-300f), new Vector3(300f));
                        picked.Turn = WrapDegrees(turn);
                    }
                    ImGui.EndDisabled();
                }
              }
              // (GPose: who gives and receives is in the DPS window itself there)
              if(!posing) {
                // (who's in whom: picked by hand - you and every actor - as GPose's list)
                ImGui.SetCursorPosX(x);
                ImGui.SetNextItemOpen(actorSceneOpen);
                actorSceneOpen = ImGui.TreeNodeEx("DPS Scene##actorscene", ImGuiTreeNodeFlags.NoTreePushOnOpen);
                if(ImGui.IsItemHovered()) PluginTip.Text("Who gives, who receives, and where - between you and your actors.");
                if(actorSceneOpen) {
                    var cast = new List<(nint Address, string Name)>();
                    // (GPose: every actor there - you among them, by name)
                    if(posing) { cast.AddRange(dpsActors.DpsPoseActors()); me = actorSettings.GposeSelfCopy()?.Address ?? 0; }
                    else {
                        if(me != 0) cast.Add((me, "You"));
                        foreach(var a in actors) cast.Add((a.Address, a.Label));
                    }
                    string CastName(nint who) { foreach(var (address, name) in cast) if(address == who) return name; return "..."; }
                    string ShownName(nint who) => CastName(who) is var known && known != "..." ? known : GposeActorName(who);   // (someone with no actor there - a pair brought in: by name)
                    if(CastName(sceneGiver) == "...") sceneGiver = me;
                    if(CastName(sceneReceiver) == "...") sceneReceiver = cast.FirstOrDefault(c => c.Address != sceneGiver).Address;
                    void Pick(string label, ref nint who) {
                        ImGui.SetCursorPosX(x);
                        ImGui.SetNextItemWidth(inner - ImGui.CalcTextSize("Receiver").X - style.ItemInnerSpacing.X);
                        if(!ImGui.BeginCombo(label, CastName(who))) return;
                        foreach(var (address, name) in cast) if(ImGui.Selectable($"{name}##{label}{address}", address == who)) who = address;
                        ImGui.EndCombo();
                    }
                    Pick("Giver##actorscene", ref sceneGiver);
                    Pick("Receiver##actorscene", ref sceneReceiver);
                    ImGui.SetCursorPosX(x);
                    ImGui.SetNextItemWidth(inner - ImGui.CalcTextSize("Receiver").X - style.ItemInnerSpacing.X);
                    if(ImGui.BeginCombo("Spot##actorscene", DpsNames[Math.Clamp(sceneSpot, 0, DpsNames.Length - 1)])) {
                        foreach(var i in SceneSpots) if(ImGui.Selectable(DpsNames[i], i == sceneSpot)) sceneSpot = i;
                        ImGui.EndCombo();
                    }
                    ImGui.SetCursorPosX(x);
                    var ok = sceneGiver != 0 && sceneReceiver != 0 && (sceneGiver != sceneReceiver || DpsLink.Hand(sceneSpot));
                    ImGui.BeginDisabled(!ok);
                    if(ImGui.Button("Add##actorscene", new Vector2(70 * scale, 0))) { if(!config.DpsOn) { config.DpsOn = true; Save(); } posedDps.Add(sceneGiver, sceneReceiver, sceneSpot); }
                    ImGui.EndDisabled();
                    if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("The giver's goes into the receiver's spot.\nA hand: the receiver's hand on the giver's.");
                    ImGui.SameLine();
                    if(ImGui.Button("Clear all##actorscene")) posedDps.Clear();
                    // (added with it on: the giver's put there - turned as the receiver faces, its shaft's bone on the spot's)
                    ImGui.SetCursorPosX(x);
                    var auto = config.AutoAlign;
                    if(UiToggle("Auto align##actorscene", ref auto)) { config.AutoAlign = auto; Save(); }
                    if(ImGui.IsItemHovered()) PluginTip.Text("A pussy or a butthole added: the giver is moved and turned onto it (it can't be - it's you, out of GPose: the receiver).\nThe align nudge moves it from there, in GPose.");
                    var remove = -1;
                    for(var i = 0; i < posedDps.All.Count; i++) {
                        var (giver, receiver, spot) = posedDps.All[i];
                        ImGui.SetCursorPosX(x);
                        if(ImGui.SmallButton($"x##actorscenex{i}")) remove = i;
                        ImGui.SameLine();
                        ImGui.TextUnformatted(Clip($"{ShownName(giver)} > {ShownName(receiver)}: {DpsNames[Math.Clamp(spot, 0, DpsNames.Length - 1)]}", (inner - 30 * scale) / 2f));
                    }
                    if(remove >= 0 && remove < posedDps.All.Count) posedDps.RemoveAt(remove);
                }
            }
        }
            }
        } finally { if(shown) Look.DpsComboStyle(false); }
        if(panelOn) ImGui.End();
        Bottom = shown ? top + MathF.Max(height, tabHeight) : 0f;
        // the tab: pink, a white person - a window of its own, always where it is (the panel goes down under the align
        // nudge's while that's out; the tab doesn't)
        var tabSize = new Vector2(tab, tabHeight);
        var tabTop = windowAt.Y + ImGui.GetFontSize() + style.FramePadding.Y * 2 + 4f * scale + ActorTabDown * scale;
        ImGui.SetNextWindowPos(new Vector2(right ? windowAt.X + windowSize.X : windowAt.X - tab, tabTop), ImGuiCond.Always);
        ImGui.SetNextWindowSize(tabSize, ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0, 0, 0, 0));
        var tabShown = ImGui.Begin("##dpsactortab", flags);
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(3);
        if(!tabShown) { ImGui.End(); return; }
        draw = ImGui.GetWindowDrawList();
        var tabAt = ImGui.GetWindowPos();
        ImGui.SetCursorScreenPos(tabAt);
        if(ImGui.InvisibleButton("##actordrawertab", tabSize)) actorDrawerOpen = !actorDrawerOpen;
        var hovered = ImGui.IsItemHovered();
        draw.AddRectFilled(tabAt, tabAt + tabSize, ImGui.GetColorU32(hovered ? new Vector4(0.95f, 0.45f, 0.72f, 1f) : pink), rounding, outerCorners);
        Look.IconText(draw, tabAt + tabSize / 2, Dalamud.Interface.FontAwesomeIcon.User, Vector4.One, 0.75f);   // (a person: the actors)
        if(hovered) PluginTip.Text(actorDrawerOpen ? "Put the actors' panel away" : "Actors: clones of you, or looks from MCDF files, beside you");
        ImGui.End();
    }

    private static string Clip(string text, float width) {
        if(ImGui.CalcTextSize(text).X <= width * 2f) return text;
        while(text.Length > 8 && ImGui.CalcTextSize(text + "...").X > width * 2f) text = text[..^4];
        return text + "...";
    }
}
