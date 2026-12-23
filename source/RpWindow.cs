using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using SlappyProps;

namespace GrabbySlappy;

// The RP Props window: a hand, what goes in it, what to do with it. Laid out as Signs and Toys are.
public sealed partial class Plugin {
    private Window rpWindow = null!;
    private string rpSaid = string.Empty;       // (why the last thing couldn't be done)
    private long rpPlacing;                     // (the one being put down: the next click's where)

    private static readonly (string Title, FontAwesomeIcon Icon, (string Type, string Name)[] Props)[] RpGroups = {
        ("Drinks", FontAwesomeIcon.GlassMartini, new[] { ("rp_rocks", "Whiskey"), ("rp_shot", "Shot"), ("rp_highball", "Highball"), ("rp_martini", "Martini"), ("rp_coupe", "Coupe"), ("rp_wine", "Wine") }),
        ("Bar", FontAwesomeIcon.WineBottle, new[] { ("rp_bottle", "Bottle"), ("rp_decanter", "Decanter"), ("rp_shaker", "Shaker") }),
        ("Smoking", FontAwesomeIcon.Smoking, new[] { ("rp_cigarette", "Cigarette"), ("rp_joint", "Joint"), ("rp_vape", "Pod vape"), ("rp_vapepen", "Vape pen") }),
        ("Flowers and gifts", FontAwesomeIcon.Gift, new[] { ("rp_rose", "Rose"), ("rp_bouquet", "Rose bouquet"), ("rp_flowers", "Daisies"), ("rp_gift", "Gift"), ("rp_ringbox", "Ring box") }),
        ("Stage and camera", FontAwesomeIcon.Microphone, new[] { ("rp_mic", "Microphone"), ("rp_pressmic", "Press mic"), ("rp_newscam", "Video camera") }),
        ("Dressing table", FontAwesomeIcon.Magic, new[] { ("rp_lipstick", "Lipstick"), ("rp_brush", "Hairbrush"), ("rp_mirror", "Hand mirror") }),
        ("Party", FontAwesomeIcon.BirthdayCake, new[] { ("rp_balloon", "Balloon") }),
    };

    private static string RpName(string type) {
        foreach(var group in RpGroups) foreach(var (id, name) in group.Props) if(id == type) return name;
        return type;
    }

    private static (string Name, FontAwesomeIcon Icon, string Tip) RpUse(Use use) => use switch {
        Use.Pour => ("Pour", FontAwesomeIcon.FillDrip, "Into another glass of yours: in the other hand, or put down in reach."),
        Use.Sip => ("Sip", FontAwesomeIcon.WineGlass, "A sip."),
        Use.Finish => ("Drink up", FontAwesomeIcon.GlassCheers, "All of what's left."),
        Use.Puff => ("Puff", FontAwesomeIcon.Wind, "A drag, then breathed out."),
        Use.Shake => ("Shake", FontAwesomeIcon.Blender, "Shake it."),
        Use.Present => ("Offer", FontAwesomeIcon.HandHolding, "Held out to someone."),
        Use.Reveal => ("Open", FontAwesomeIcon.BoxOpen, "The lid lifted, then closed again."),
        Use.Smell => ("Smell", FontAwesomeIcon.Seedling, "Brought up to your nose."),
        Use.Talk => ("Talk", FontAwesomeIcon.Microphone, "Held at your mouth until you stop."),
        Use.Film => ("Record", FontAwesomeIcon.Video, "Held up filming, its red light on, until you stop."),
        Use.Photo => ("Take photo", FontAwesomeIcon.Camera, "Held up, with a flash."),
        Use.Brush => ("Brush hair", FontAwesomeIcon.Magic, "Down one side of your hair."),
        Use.Apply => ("Put on lipstick", FontAwesomeIcon.Magic, "Along your lips. With a mirror in the other hand, you look in it."),
        Use.CheckMirror => ("Look in mirror", FontAwesomeIcon.Eye, "Held up to your face."),
        Use.Tug => ("Tug", FontAwesomeIcon.ArrowDown, "A pull on the string."),
        _ => (use.ToString(), FontAwesomeIcon.Circle, string.Empty),
    };

    /// <summary>One of yours set doing something.</summary>
    private void RpDo(RpItem item, Use use, long target = 0) {
        rpSaid = string.Empty;
        if(rpScene is not { } scene || SelfActor() is not { } me) return;
        // (poured into an empty glass: that's the drink's colour from the start - a new colour's a new stand-in, made while there's nothing in it)
        if(use == Use.Pour && scene.Props.TryGetValue(target, out var into) && into.Fill <= .001f) {
            into.Liquid = item.P.Liquid;
            if(rpItems.TryGetValue(target, out var glass)) { into.Fill = .002f; RpLookOf(glass); }
        }
        if(!scene.Start(new Request(me.Address, item.P.Id, use, target))) rpSaid = scene.Reason;
        else item.Said++;
    }

    private sealed class RpPropsWindow : CharacterListWindow {
        private static readonly string[] SideNames = { "Left", "Right" };
        private int hand = 1;

        public RpPropsWindow(Plugin plugin) : base(plugin, "RP Props (Experimental)###GrabbySlappyRpProps") { }

        public override void OnOpen() => plugin.RpReady();

        protected override void DrawBody() {
            var p = plugin;
            var config = p.mainConfig;
            if(!config.Enabled) { ImGui.TextDisabled("Enable Slappy to hold a prop."); return; }
            if(!p.RpReady()) {
                ImGui.TextDisabled(p.rpProblem.Length > 0 ? "The props couldn't be loaded. See /xllog." : "Getting the props ready...");
                return;
            }
            if(SelfActor() is not { } me) return;
            var em = ImGui.GetFontSize();
            var gap = ImGui.GetStyle().ItemSpacing.X;
            var column = ListColumn();
            var width = column * 2 + ImGui.GetStyle().ScrollbarSize + gap * 2;
            var half = (width - gap) / 2;
            var item = p.RpHeld(me.Address, hand);
            var phoneHand = p.phoneUp ? p.PhoneHandSide : -1;

            // ---- the hands
            var big = new Vector2(half, ImGui.GetFrameHeight() * 1.6f);
            for(var side = 0; side < 2; side++) {
                if(side == 1) ImGui.SameLine();
                var held = p.RpHeld(me.Address, side);
                if(SettingsWindow.ActionButton(side == 0 ? "##rpleft" : "##rpright", side == 0 ? FontAwesomeIcon.HandPointLeft : FontAwesomeIcon.HandPointRight,
                    $"{SideNames[side]}: {(held == null ? "empty" : RpName(held.P.Type))}", big, hand == side, PanelAccent, PanelSelection)) { hand = side; p.rpSaid = string.Empty; }
                Outline(hand == side);
                if(held != null && ImGui.IsItemClicked(ImGuiMouseButton.Right)) p.RpRemove(held.P.Id);
                if(!ImGui.IsItemHovered()) continue;
                if(held == null) PluginTip.Show(ToyHandNames[side], "Pick a prop for it below.", ("Select hand", "LMB"));
                else PluginTip.Show(ToyHandNames[side], "Drag the hand to move it.", ("Select hand", "LMB"), ("Put away", "RMB"));
            }

            // ---- the props
            var listTop = ImGui.GetCursorPosY();
            if(ImGui.BeginChild("##rplist", new Vector2(width, ListHeight()), false)) {
                var size = new Vector2(column, ImGui.GetFrameHeight() * 1.14f);
                foreach(var (title, icon, props) in RpGroups) {
                    PanelHeading(title, icon, ImGui.GetContentRegionAvail().X);
                    for(var i = 0; i < props.Length; i++) {
                        if(i % 2 == 1) ImGui.SameLine();
                        var (type, name) = props[i];
                        var here = item?.P.Type == type;
                        var vessel = p.rpRigs!.TryGetValue(type, out var rig) && rig.Kind == "drink" && rig.Cap.Length == 0;
                        ImGui.BeginDisabled(phoneHand == hand);
                        if(SettingsWindow.ActionButton("##" + type, null, name, size, here, PanelAccent, PanelSelection)) {
                            if(here) p.RpRemove(item!.P.Id); else Take(type, 1f);
                        }
                        PanelOutline(here);
                        if(vessel && ImGui.IsItemClicked(ImGuiMouseButton.Right)) Take(type, 0f);
                        ImGui.EndDisabled();
                        if(!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) continue;
                        if(phoneHand == hand) PluginTip.Text("Your phone is in that hand.");
                        else if(vessel) PluginTip.Show(name, null, (here ? "Put away" : "Hold", "LMB"), ("Hold an empty one", "RMB"));
                        else PluginTip.Show(name, null, (here ? "Put away" : "Hold", "LMB"));
                    }
                    ImGui.Spacing();
                }
            }
            ImGui.EndChild();
            var footerStart = ImGui.GetCursorPosY();
            item = p.RpHeld(me.Address, hand);

            // ---- what the one in this hand does
            PanelHeading(item == null ? "Actions" : RpName(item.P.Type), FontAwesomeIcon.HandSparkles, width);
            if(item == null) ImGui.TextDisabled("Pick a prop to use it.");
            else Actions(item);

            // ---- the ones put down
            var placed = p.rpItems.Values.Where(i => i.P.Owner == me.Address && i.P.Placed).ToArray();
            if(placed.Length > 0) {
                PanelHeading("Put down", FontAwesomeIcon.ChevronCircleDown, width);
                foreach(var down in placed) {
                    ImGui.PushID((int)down.P.Id);
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(down.P.Capacity > 0 ? $"{RpName(down.P.Type)}, {down.P.Fill * 100:0}%" : RpName(down.P.Type));
                    ImGui.SameLine(width - 2 * (ImGui.GetFrameHeight() + gap) + ImGui.GetStyle().WindowPadding.X);
                    ImGui.BeginDisabled(item != null || down.P.Busy);
                    if(OptionsWindow.ToolButton("Pick up", FontAwesomeIcon.HandHolding, ImGui.GetFrameHeight(), PanelAccent, true, item != null ? "That hand is full" : "Pick up"))
                        p.rpSaid = p.rpScene!.PickUp(me.Address, down.P.Id, RpHand(hand)) ? string.Empty : p.rpScene.Reason;
                    ImGui.EndDisabled();
                    ImGui.SameLine();
                    if(OptionsWindow.ToolButton("Remove", FontAwesomeIcon.Times, ImGui.GetFrameHeight(), SettingsWindow.Coral, true)) p.RpRemove(down.P.Id);
                    ImGui.PopID();
                }
            }

            // ---- (its line's room kept, said or not)
            ImGui.TextDisabled(p.rpPlacing != 0 ? "Click a flat surface in reach. Right-click cancels." : p.rpSaid.Length > 0 ? p.rpSaid : " ");
            var native = config.RpNativeEffects;
            if(UiToggle("Smoke, pour and bubble effects", ref native)) { config.RpNativeEffects = native; if(!native) p.RpEffectsClear(); p.Save(); }
            if(ImGui.IsItemHovered()) PluginTip.Text("Untested: these use the game's own effects and could crash it. If it closes right after the first one, they turn themselves off.");
            ImGui.BeginDisabled(!p.rpItems.Values.Any(i => i.P.Owner == me.Address));
            if(OptionsWindow.ToolButton("Reset position", FontAwesomeIcon.Redo, half, PanelAccent, hint: "Put this hand back where it comes for this prop.") && item != null && config.RpEdits?.Remove($"{item.P.Type}:{hand}") == true) p.Save();
            PanelOutline(false);
            ImGui.SameLine();
            if(OptionsWindow.ToolButton("Put all away", FontAwesomeIcon.HandPaper, half, SettingsWindow.Coral)) p.RpPutAway(me.Address);
            PanelOutline(false);
            ImGui.EndDisabled();
            MeasureFooter(listTop, footerStart);

            void Take(string type, float fill) {
                if(p.toyInHand[hand] >= 0) p.toyInHand[hand] = -1;   // (one thing in a hand)
                p.RpEquip(me.Address, hand, type, fill, out p.rpSaid);
            }

            void Actions(RpItem held) {
                var scene = p.rpScene!;
                var prop = held.P;
                var third = (width - 2 * gap) / 3;
                var n = 0;
                void Next() { if(n++ % 3 != 0) ImGui.SameLine(); }
                if(scene.Doing(prop.Id) is { } doing) {
                    var (name, icon, _) = RpUse(doing.Action);
                    if(SettingsWindow.ActionButton("##rpstop", FontAwesomeIcon.Stop, "Stop", new Vector2(width, ImGui.GetFrameHeight() * 1.14f), true, SettingsWindow.Coral, Vector4.Lerp(SettingsWindow.ActionBackground, SettingsWindow.Coral, .42f)))
                        scene.Stop(me.Address, prop.Id);
                    if(ImGui.IsItemHovered()) PluginTip.Action("Stop: " + name);
                } else {
                    foreach(var use in PropScene.Actions(prop)) {
                        if(use == Use.Interview) continue;   // (someone else's face: not yet)
                        Next();
                        var (name, icon, tip) = RpUse(use);
                        if(PanelChoice(name, third, false, icon)) {
                            if(use != Use.Pour) {
                                // (a mirror in the other hand: looked in, putting on lipstick)
                                var mirror = use == Use.Apply && p.RpHeld(me.Address, 1 - hand) is { } other && other.P.Type == "rp_mirror" && !other.P.Busy ? other.P.Id : 0;
                                p.RpDo(held, use, mirror);
                            } else {
                                var into = scene.PourTargets(me.Address, prop.Id).ToArray();
                                if(into.Length == 1) p.RpDo(held, use, into[0].Id);
                                else if(into.Length == 0) p.rpSaid = "Hold an open glass with room in the other hand, or put one down in reach.";
                                else ImGui.OpenPopup("##rpinto");
                            }
                        }
                        PanelOutline(false);
                        if(ImGui.IsItemHovered()) PluginTip.Text(tip);
                    }
                    if(PluginTip.BeginPopup("##rpinto")) {
                        foreach(var glass in scene.PourTargets(me.Address, prop.Id).ToArray())
                            if(ImGui.Selectable($"{RpName(glass.Type)}, {glass.Fill * 100:0}% ({(glass.Side is { } at ? ToyHandNames[RpSide(at)].ToLowerInvariant() : "put down")})##{glass.Id}")) p.RpDo(held, Use.Pour, glass.Id);
                        PluginTip.EndPopup();
                    }
                    if(prop.Capacity > 0) {
                        Next();
                        if(PanelChoice("Put down", third, p.rpPlacing == prop.Id, FontAwesomeIcon.ChevronCircleDown)) p.rpPlacing = p.rpPlacing == prop.Id ? 0 : prop.Id;
                        PanelOutline(p.rpPlacing == prop.Id);
                        if(ImGui.IsItemHovered()) PluginTip.Text("On a table, a counter or the ground: click where.");
                    }
                    if(prop.Rig.Kind == "smoke") {
                        Next();
                        if(PanelChoice(prop.Lit ? "Put out" : "Light", third, prop.Lit, FontAwesomeIcon.Fire)) scene.SetLit(me.Address, prop.Id, !prop.Lit);
                        PanelOutline(prop.Lit);
                    }
                    if(prop.Type == "rp_highball") {
                        Next();
                        if(PanelChoice("Fizzy", third, prop.Fizzy, FontAwesomeIcon.Soap)) scene.SetFizz(me.Address, prop.Id, !prop.Fizzy);
                        PanelOutline(prop.Fizzy);
                        if(ImGui.IsItemHovered()) PluginTip.Text(config.RpNativeEffects ? "Bubbles in it." : "Bubbles in it. Needs the effects switch below.");
                    }
                }
                if(prop.Capacity <= 0) return;
                var fill = prop.Fill * 100;
                var done = false;
                ImGui.BeginDisabled(prop.Busy);
                if(PanelSlider("Filled", ref fill, 0, 100, 100, "%.0f%%", null, width, ref done)) scene.Stock(me.Address, prop.Id, prop.Capacity * Math.Clamp(fill / 100, 0, 1), prop.Liquid);
                ImGui.EndDisabled();
            }
        }
    }

    // ---- the hands' handles, and a glass being put down (while the window's open)

    private int rpDrag = -1;
    private bool rpDragTurning, rpEditDirty;

    private void SetRpEdit(RpItem item, int side, SignEditData edit) {
        if(SignEditClamp(edit) is not { } e) return;
        (config.RpEdits ??= new())[$"{item.P.Type}:{side}"] = SignEditKept(e);
        rpEditDirty = true;
    }

    private void DrawRpHandles() {
        if(rpEditDirty && rpDrag < 0 && elbowDrag == null) { rpEditDirty = false; Save(); }
        if(rpWindow is not { IsOpen: true } || GameGui.GameUiHidden || SelfActor() is not { } me || !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale)) { rpDrag = -1; rpPlacing = 0; return; }
        if(rpPlacing != 0) { RpPlaceClick(me.Address); return; }
        var anyHeld = false;
        for(var side = 0; side < 2; side++) {
            if(RpHeld(me.Address, side) is not { } item || !rpArms.TryGetValue((me.Address, side), out var arm) || renderFrame - arm.Joints.Frame > 3 || item.P.Busy && rpDrag != side) continue;
            var world = rootAt + Vector3.Transform(arm.GizmoAt * rootScale, rootTurn);
            if(PoseHandle("prop", me.Address, side, world, rpDrag == side, ref rpDragTurning, out var move, out var turn, out var held)) {
                var frame = Quaternion.Normalize(rootTurn * arm.Heading);
                var edit = RpEditOf(item);
                SetRpEdit(item, side, edit with {
                    Move = edit.Move + Vector3.Transform(move, Quaternion.Inverse(frame)) / rootScale / MathF.Max(arm.Length, .01f),
                    Turn = Quaternion.Normalize(Quaternion.Inverse(frame) * turn * frame * edit.Turn),
                });
            }
            if(held) { rpDrag = side; anyHeld = true; }
        }
        if(!anyHeld) rpDrag = -1;
        for(var side = 0; side < 2; side++)
            if(RpHeld(me.Address, side) is { } item && rpArms.TryGetValue((me.Address, side), out var arm)) {
                var edit = RpEditOf(item);
                if(ElbowHandle("prop", me.Address, side, arm.Joints, edit.Swing, edit.Swing, false, out var swing)) SetRpEdit(item, side, edit with { Swing = swing });
            }
    }

    /// <summary>A hand's handle - the hand itself lit, or a circle: dragged, turned, pushed away with the wheel. True: moved -
    /// how far and how it's turned (the world's).</summary>
    private bool PoseHandle(string of, nint who, int side, Vector3 world, bool mine, ref bool turning, out Vector3 move, out Quaternion turn, out bool held) {
        (move, turn, held) = (Vector3.Zero, Quaternion.Identity, false);
        if(!GameGui.WorldToScreen(world, out var screen)) return false;
        var io = ImGui.GetIO();
        var scale = UiScale;
        var radius = 22 * scale;
        var off = Vector2.Distance(io.MousePos, screen) - radius;
        var own = HandleReady(who, side, PosePart.Hand) && MouseOffHand(who, side, io.MousePos, out off);
        var circle = !own || !HandleSeen(who, side, PosePart.Hand);
        var over = off <= 3 * scale;
        if(!mine && (off > 50 * scale || signGizmoBusy)) return false;
        if(own) {
            LightHandle(who, side, PosePart.Hand, off, over, mine);
            if(!mine && !over && !circle) return false;
        }
        ImGui.SetNextWindowPos((own && (mine || over) ? io.MousePos : screen) - new Vector2(radius), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(radius * 2), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        bool hovered = false, changed = false;
        if(ImGui.Begin($"##{of}hand{side}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse)) {
            ImGui.InvisibleButton("##handle", new Vector2(radius * 2), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
            hovered = ImGui.IsItemHovered();
            if(ImGui.IsItemActivated()) turning = ImGui.IsMouseDown(ImGuiMouseButton.Right);
            held = ImGui.IsItemActive();
            if(hovered || held) {
                signGizmoBusy = true;
                PluginTip.Show("Hand", null, ("Move", "LMB + drag"), ("Rotate", "RMB + drag"), ("Roll", "Shift + RMB"), ("Closer or further", "Wheel"));
            }
            if(held && io.MouseDelta != Vector2.Zero) {
                if(!turning) changed = ScreenMove(world, io.MouseDelta, out move);
                else if(ScreenWays(world, out var right, out var down)) {
                    const float degrees = MathF.PI / 180 * .45f;
                    var across = Vector3.Normalize(right);
                    turn = io.KeyShift ? Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(right, down)), io.MouseDelta.X * degrees)
                        : Quaternion.CreateFromAxisAngle(Vector3.UnitY, io.MouseDelta.X * degrees) * Quaternion.CreateFromAxisAngle(across, io.MouseDelta.Y * degrees);
                    changed = true;
                }
            } else if(hovered && io.MouseWheel != 0 && CameraPosition(out var camera) && (world - camera).LengthSquared() > 1e-6f) {
                move = Vector3.Normalize(world - camera) * (io.MouseWheel * .02f);
                changed = true;
            }
        }
        ImGui.End();
        ImGui.PopStyleVar();
        if(circle) {
            var draw = ImGui.GetForegroundDrawList();
            draw.AddCircleFilled(screen, radius, held ? 0x70FFD840u : hovered ? 0x50FFFFFFu : 0x30FFFFFFu);
            draw.AddCircle(screen, radius, held || hovered ? 0xFF40D8FFu : 0xE0FFFFFFu, 0, 2.5f * scale);
        }
        return changed;
    }

    /// <summary>A glass being put down: a ring where the mouse is on something - flat and in reach, or not - and the click.</summary>
    private void RpPlaceClick(nint me) {
        if(rpScene is not { } scene || !scene.Props.TryGetValue(rpPlacing, out var p) || p.Placed || p.Owner != me) { rpPlacing = 0; return; }
        var io = ImGui.GetIO();
        if(ImGui.IsMouseClicked(ImGuiMouseButton.Right) || ImGui.IsKeyPressed(ImGuiKey.Escape)) { rpPlacing = 0; return; }
        if(io.WantCaptureMouse && !rpPlaceOver) return;
        var mouse = io.MousePos;
        rpPlaceOver = false;
        if(!GameGui.ScreenToWorld(mouse, out var at, 20f)) return;
        var normal = Vector3.UnitY;
        if(GameGui.ScreenToWorld(mouse + new Vector2(5, 0), out var right, 20f) && GameGui.ScreenToWorld(mouse + new Vector2(0, 5), out var down, 20f)) {
            normal = SafeNormal(Vector3.Cross(right - at, down - at), Vector3.UnitY);
            if(normal.Y < 0) normal = -normal;
        }
        var flat = normal.Y >= .94f;
        var draw = ImGui.GetForegroundDrawList();
        var colour = flat ? 0xFF80FF80u : 0xFF6060FFu;
        Vector2? was = null;
        for(var i = 0; i <= 24; i++) {
            var a = i * MathF.Tau / 24;
            if(!GameGui.WorldToScreen(at + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * .06f, out var on)) { was = null; continue; }
            if(was is { } from) draw.AddLine(from, on, colour, 2.5f * UiScale);
            was = on;
        }
        // (the click's ours, not the game's)
        ImGui.SetNextWindowPos(mouse - new Vector2(12), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(24), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        if(ImGui.Begin("##rpplace", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove)) {
            if(ImGui.InvisibleButton("##here", new Vector2(24))) {
                if(!flat) rpSaid = "That isn't flat enough.";
                else if(!scene.Place(me, p.Id, at, Vector3.UnitY)) rpSaid = scene.Reason;
                else { rpSaid = string.Empty; rpPlacing = 0; }
            }
            rpPlaceOver = ImGui.IsItemHovered() || ImGui.IsItemActive();
        }
        ImGui.End();
        ImGui.PopStyleVar();
        signGizmoBusy = true;
    }

    private bool rpPlaceOver;   // (the mouse is on the click's own little window - not on another)
}
