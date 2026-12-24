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
        ("Smoking", FontAwesomeIcon.Smoking, new[] { ("rp_cigarette", "Cigarette"), ("rp_joint", "Joint"), ("rp_lighter", "Lighter"), ("rp_pack", "Cigarette pack"), ("rp_vape", "Pod vape"), ("rp_vapepen", "Vape pen") }),
        ("Flowers and gifts", FontAwesomeIcon.Gift, new[] { ("rp_rose", "Rose"), ("rp_bouquet", "Rose bouquet"), ("rp_flowers", "Daisies"), ("rp_gift", "Gift"), ("rp_ringbox", "Ring box") }),
        ("Stage and camera", FontAwesomeIcon.Microphone, new[] { ("rp_mic", "Microphone"), ("rp_pressmic", "Press mic"), ("rp_newscam", "Video camera") }),
        ("Dressing table", FontAwesomeIcon.Magic, new[] { ("rp_lipstick", "Lipstick"), ("rp_brush", "Hairbrush"), ("rp_mirror", "Hand mirror") }),
        ("Party", FontAwesomeIcon.BirthdayCake, new[] { ("rp_balloon", "Balloon") }),
    };

    // (what's ready for everyone: the drinks and the smoking things. The rest's for the dev till it is)
    private static bool RpDevOnly(string type) => type is not ("rp_cigarette" or "rp_joint" or "rp_lighter" or "rp_pack" or "rp_vapepen"
        or "rp_rocks" or "rp_highball" or "rp_martini" or "rp_coupe" or "rp_wine" or "rp_bottle" or "rp_decanter");
    private const bool RpPutsDown = false;                 // (putting things down: off for now)

    private static string RpName(string type) {
        foreach(var group in RpGroups) foreach(var (id, name) in group.Props) if(id == type) return name;
        return type;
    }

    private static (string Name, FontAwesomeIcon Icon, string Tip) RpUse(Use use) => use switch {
        Use.Pour => ("Pour", FontAwesomeIcon.FillDrip, RpPutsDown ? "Into another glass of yours: in the other hand, or put down in reach." : "Into an open glass in your other hand."),
        Use.Sip => ("Sip", FontAwesomeIcon.WineGlass, "A sip."),
        Use.Finish => ("Drink up", FontAwesomeIcon.GlassCheers, "All of what's left."),
        Use.Puff => ("Puff", FontAwesomeIcon.Wind, "A drag, then breathed out."),
        Use.Shake => ("Shake", FontAwesomeIcon.Blender, "With both hands, if the other one's empty."),
        Use.LightUp => ("Light", FontAwesomeIcon.Fire, "In your lips, a lighter under it. Needs your other hand empty, or a lighter in it."),
        Use.ToLips => ("To lips", FontAwesomeIcon.Kiss, "Left between your lips, your hands free."),
        Use.TakeOut => ("Take out", FontAwesomeIcon.HandHolding, "Out of your lips, into a free hand."),
        Use.Flick => ("Flick", FontAwesomeIcon.Fire, "Open and burning until you stop."),
        Use.TakeOne => ("Take one", FontAwesomeIcon.HandHolding, "One out of the pack, into your other hand."),
        Use.PutDown => ("Put down", FontAwesomeIcon.ChevronCircleDown, string.Empty),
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

    private static readonly string[] RpPoseNames = { "Easy", "Raised", "Pinched", "Cupped", "Reversed" };
    private static readonly int[] RpPoseOrder = { 0, 1, 2, 4, 3 };
    private static readonly string[] RpPoseTips = { "Low, between two fingers.", "Up beside your face.", "Between thumb and fingertips.", "Deep between the fingers, the hand over your mouth for a drag.", "Up by your shoulder, pinched with the lit end pointing down." };

    private RpItem? RpInMouth(nint who) => rpScene?.InMouth(who) is { } p && rpItems.TryGetValue(p.Id, out var item) ? item : null;

    /// <summary>A cigarette lit: by the lighter in a hand, or one that's only there for it. No hand for one: lit all the same.</summary>
    private void RpLight(RpItem item) {
        if(rpScene is not { } scene || SelfActor() is not { } me) return;
        for(var side = 1; side >= 0; side--) if(RpHas(me.Address, side) is { } had && RpLighterReady(had)) { RpDo(item, Use.LightUp, had.P.Id); return; }
        for(var side = 1; side >= 0; side--) {
            if(!RpFreeHand(me.Address, side)) continue;
            if(RpEquip(me.Address, side, "rp_lighter", 0, out rpSaid) is not { } lent) return;
            lent.Lent = true;
            rpLightNext = (item.P.Id, lent.P.Id, clock.Elapsed.TotalSeconds);
            return;
        }
        scene.SetLit(me.Address, item.P.Id, true);
    }

    /// <summary>Nothing in that hand of yours: no prop, no toy, no phone, nobody.</summary>
    private bool RpFreeHand(nint me, int side) => RpHas(me, side) == null && toyInHand[side] < 0 && !(phoneUp && PhoneHandSide == side) && !HandBusy(side);

    /// <summary>There's a lighter in a hand to light one with, or a hand free for one.</summary>
    private bool RpCanLight(nint me) {
        for(var side = 0; side < 2; side++) if(RpFreeHand(me, side) || RpHas(me, side) is { } had && RpLighterReady(had)) return true;
        return false;
    }

    /// <summary>A lighter one can be lit with: shut, or burning already.</summary>
    private bool RpLighterReady(RpItem item) => item.P.Type == "rp_lighter" && (!item.P.Busy || rpScene?.Burning(item.P.Id) == true);

    private long rpPuffNext;                               // (one to be puffed on, once it's been lit)

    /// <summary>A puff on one that isn't lit: lit first, with a lighter - if there's a hand for it.</summary>
    private void RpLightThenPuff(RpItem item) {
        rpPuffNext = 0;
        if(SelfActor() is { } me && RpCanLight(me.Address)) {
            RpLight(item);
            if(rpLightNext?.One == item.P.Id || rpScene?.Doing(item.P.Id) is { Action: Use.LightUp }) rpPuffNext = item.P.Id;
            return;
        }
        RpDo(item, Use.Puff);
    }

    /// <summary>The one to be puffed on now: lit, the lighter shut again. (Broken off before it was lit: none.)</summary>
    private RpItem? RpPuffDue() {
        if(rpPuffNext == 0) return null;
        if(!rpItems.TryGetValue(rpPuffNext, out var item) || item.Going) { rpPuffNext = 0; return null; }
        if(rpLightNext?.One == rpPuffNext || item.P.Busy) return null;
        rpPuffNext = 0;
        return item.P.Lit ? item : null;
    }

    /// <summary>One of yours set doing something.</summary>
    private void RpDo(RpItem item, Use use, long target = 0, int side = 1) {
        rpSaid = string.Empty;
        if(rpScene is not { } scene || SelfActor() is not { } me) return;
        // (poured into an empty glass: that's the drink's colour from the start - a new colour's a new stand-in, made while there's nothing in it)
        if(use == Use.Pour && scene.Props.TryGetValue(target, out var into) && into.Fill <= .001f) {
            into.Liquid = item.P.Liquid;
            if(rpItems.TryGetValue(target, out var glass)) { into.Fill = .002f; RpLookOf(glass); }
        }
        if(!scene.Start(new Request(me.Address, item.P.Id, use, target, Into: RpHand(side)))) rpSaid = scene.Reason;
        else item.Said++;
    }

    private sealed class RpPropsWindow : CharacterListWindow {
        private static readonly string[] SideNames = { "Left", "Right", "Lips" };
        private int hand = 1, phoneWas = -1;
        private float listTall;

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
            var lips = p.RpInMouth(me.Address);
            if(hand == 2 && lips == null) hand = 1;
            RpItem? InIt() => hand == 2 ? p.RpInMouth(me.Address) : p.RpHas(me.Address, hand);
            var item = InIt();
            var phoneHand = p.phoneUp ? p.PhoneHandSide : -1;
            // (the phone come into the hand picked here: the other one, where what it held is)
            if(phoneHand != phoneWas) {
                if(phoneHand == hand) { hand = 1 - phoneHand; item = InIt(); }
                phoneWas = phoneHand;
            }

            // ---- the hands
            var spots = lips == null ? 2 : 3;
            var big = new Vector2((width - (spots - 1) * gap) / spots, ImGui.GetFrameHeight() * 1.6f);
            for(var side = 0; side < spots; side++) {
                if(side > 0) ImGui.SameLine();
                var held = side == 2 ? lips : p.RpHas(me.Address, side);
                if(SettingsWindow.ActionButton(side == 0 ? "##rpleft" : side == 1 ? "##rpright" : "##rplips", spots == 3 ? null : side == 0 ? FontAwesomeIcon.HandPointLeft : FontAwesomeIcon.HandPointRight,
                    $"{SideNames[side]}: {(held != null ? RpName(held.P.Type) : side == phoneHand ? "Phone" : "empty")}", big, hand == side, PanelAccent, PanelSelection)) { hand = side; p.rpSaid = string.Empty; }
                Outline(hand == side);
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { if(held != null) p.RpLetGo(held.P.Id); else if(side == phoneHand) p.PutPhoneAway(); }
                if(!ImGui.IsItemHovered()) continue;
                if(side == 2) PluginTip.Show("Between your lips", null, ("Select", "LMB"), ("Put away", "RMB"));
                else if(held == null && side == phoneHand) PluginTip.Show(ToyHandNames[side], "Your phone is in this hand.", ("Select hand", "LMB"), ("Put away", "RMB"));
                else if(held == null) PluginTip.Show(ToyHandNames[side], "Pick a prop for it below.", ("Select hand", "LMB"));
                else PluginTip.Show(ToyHandNames[side], "Drag the hand to move it.", ("Select hand", "LMB"), ("Put away", "RMB"));
            }

            // ---- the props
            var listTop = ImGui.GetCursorPosY();
            if(ImGui.BeginChild("##rplist", new Vector2(width, listTall > 0 ? MathF.Min(ListHeight(), listTall) : ListHeight()), false)) {
                var size = new Vector2(column, ImGui.GetFrameHeight() * 1.14f);
                var dev = p.IsDev();
                foreach(var (title, icon, props) in RpGroups) {
                    if(!dev && Array.TrueForAll(props, one => RpDevOnly(one.Type))) continue;
                    PanelHeading(title, icon, ImGui.GetContentRegionAvail().X);
                    var shown = 0;
                    for(var i = 0; i < props.Length; i++) {
                        var (type, name) = props[i];
                        var devOnly = RpDevOnly(type);
                        if(devOnly && !dev) continue;
                        if(shown++ % 2 == 1) ImGui.SameLine();
                        var accent = devOnly ? new Vector4(1, .4f, .4f, 1) : PanelAccent;
                        var here = item?.P.Type == type;
                        var vessel = p.rpRigs!.TryGetValue(type, out var rig) && rig.Kind == "drink" && rig.Cap.Length == 0;
                        ImGui.BeginDisabled(phoneHand == hand);
                        if(SettingsWindow.ActionButton("##" + type, null, name, size, here || devOnly, accent, devOnly ? Vector4.Lerp(SettingsWindow.ActionBackground, accent, here ? .42f : .16f) : PanelSelection) && p.quickDrag == null) {
                            if(here) p.RpLetGo(item!.P.Id); else Take(type, 1f);
                        }
                        p.QuickDragSource("prop:" + type);
                        PanelOutline(here);
                        var packed = type == "rp_cigarette" && !here;
                        if((vessel || packed) && ImGui.IsItemClicked(ImGuiMouseButton.Right)) Take(type, 0f);
                        ImGui.EndDisabled();
                        if(!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) continue;
                        if(phoneHand == hand) PluginTip.Text("Your phone is in that hand.");
                        else if(vessel) PluginTip.Show(name, null, (here ? "Put away" : "Hold", "LMB"), ("Hold an empty one", "RMB"));
                        else if(packed) PluginTip.Show(name, "Out of a pack, if your other hand's empty.", ("Take one", "LMB"), ("Without the pack", "RMB"));
                        else PluginTip.Show(name, null, (here ? "Put away" : "Hold", "LMB"));
                    }
                    ImGui.Spacing();
                }
                listTall = ImGui.GetCursorPosY();             // (a short list: what's under it right under it)
            }
            ImGui.EndChild();
            var footerStart = ImGui.GetCursorPosY();
            item = InIt();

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
                    ImGui.BeginDisabled(item != null || down.P.Busy || hand == 2);
                    if(OptionsWindow.ToolButton("Pick up", FontAwesomeIcon.HandHolding, ImGui.GetFrameHeight(), PanelAccent, true, item != null ? "That hand is full" : "Pick up"))
                        p.rpSaid = p.rpScene!.PickUp(me.Address, down.P.Id, RpHand(hand)) ? string.Empty : p.rpScene.Reason;
                    ImGui.EndDisabled();
                    ImGui.SameLine();
                    if(OptionsWindow.ToolButton("Remove", FontAwesomeIcon.Times, ImGui.GetFrameHeight(), SettingsWindow.Coral, true)) p.RpRemove(down.P.Id);
                    ImGui.PopID();
                }
            }

            // ---- (its line's room kept, said or not)
            ImGui.TextDisabled(p.rpSaid.Length > 0 ? p.rpSaid : p.rpPlacing != 0 ? "Click where. Wheel turns it, right-click cancels." : " ");
            ImGui.BeginDisabled(!p.rpItems.Values.Any(i => i.P.Owner == me.Address));
            if(OptionsWindow.ToolButton("Reset position", FontAwesomeIcon.Redo, half, PanelAccent, hint: "Put this hand back where it comes for this prop.") && item != null && config.RpEdits?.Remove($"{RpHoldType(item.P)}:{hand}") == true) p.Save();
            PanelOutline(false);
            ImGui.SameLine();
            if(OptionsWindow.ToolButton("Put all away", FontAwesomeIcon.HandPaper, half, SettingsWindow.Coral)) p.RpPutAway(me.Address);
            PanelOutline(false);
            ImGui.EndDisabled();
            MeasureFooter(listTop, footerStart);

            void Take(string type, float fill) {
                if(hand == 2) hand = phoneHand >= 0 ? 1 - phoneHand : p.RpHas(me.Address, 1) == null ? 1 : 0;
                if(p.toyInHand[hand] >= 0) p.toyInHand[hand] = -1;   // (one thing in a hand)
                if(type == "rp_cigarette" && fill > 0 && p.RpTakeOne(me.Address, hand)) return;
                p.RpEquip(me.Address, hand, type, fill, out p.rpSaid);
            }

            // The button just drawn: at its right end, one of its own for puffing on by itself. True: the mouse is on that.
            bool Loop(RpItem held, bool pressed) {
                Vector2 low = ImGui.GetItemRectMin(), high = ImGui.GetItemRectMax();
                var tall = high.Y - low.Y;
                var from = new Vector2(high.X - tall, low.Y);
                var over = ImGui.IsItemHovered() && ImGui.IsMouseHoveringRect(from, high);
                var draw = ImGui.GetWindowDrawList();
                if(over || held.Auto) draw.AddRectFilled(from + new Vector2(2), high - new Vector2(2), ImGui.GetColorU32(held.Auto ? PanelAccent with { W = over ? .42f : .30f } : new Vector4(1, 1, 1, .12f)), tall * .18f);
                SettingsWindow.IconText(draw, (from + high) / 2, FontAwesomeIcon.SyncAlt, held.Auto ? new Vector4(1) : new Vector4(1, 1, 1, over ? .9f : .45f), .72f);
                if(!over) return false;
                if(pressed) { if(held.Auto) p.RpAutoSet(held, false); else p.RpAutoStart(held); }
                PluginTip.Text(held.Auto ? "Auto puff is on. Click to stop it." : "Auto puff: a drag now and then, by itself. One in each hand takes turns.");
                return true;
            }

            void Actions(RpItem held) {
                var scene = p.rpScene!;
                var prop = held.P;
                var third = (width - 2 * gap) / 3;
                var n = 0;
                void Next() { if(n++ % 3 != 0) ImGui.SameLine(); }
                // (a lighter: the one in your other hand or lips that it can light)
                RpItem? unlit = null;
                if(p.RpLighterReady(held))
                    foreach(var one in p.rpItems.Values) if(one.P is { Rig.Kind: "smoke", Lit: false, Busy: false, Placed: false, Pack: null } && !one.Going && one.P.Owner == me.Address) unlit = one;
                if(scene.Doing(prop.Id) is { } doing) {
                    var (name, icon, _) = RpUse(doing.Action);
                    if(unlit != null) {
                        if(PanelChoice("Light " + RpName(unlit.P.Type).ToLowerInvariant(), half, true, FontAwesomeIcon.Smoking)) p.RpDo(unlit, Use.LightUp, prop.Id);
                        PanelOutline(true);
                        if(ImGui.IsItemHovered()) PluginTip.Text("With the flame that's burning.");
                        ImGui.SameLine();
                    }
                    if(SettingsWindow.ActionButton("##rpstop", FontAwesomeIcon.Stop, "Stop", new Vector2(unlit != null ? half : width, ImGui.GetFrameHeight() * 1.14f), true, SettingsWindow.Coral, Vector4.Lerp(SettingsWindow.ActionBackground, SettingsWindow.Coral, .42f)))
                    {
                        if(held.Auto) p.RpAutoSet(held, false);
                        p.rpPuffNext = 0;
                        scene.Stop(me.Address, prop.Id);
                    }
                    if(ImGui.IsItemHovered()) PluginTip.Action(held.Auto ? "Stop, auto puff too" : "Stop: " + name);
                } else {
                    foreach(var use in PropScene.Actions(prop)) {
                        if(prop.Pack != null) continue;      // (about to be taken out of its pack)
                        if(use == Use.Interview) continue;   // (someone else's face: not yet)
                        Next();
                        var (name, icon, tip) = RpUse(use);
                        var next = use == Use.LightUp && held.Fresh;   // (just out of its pack: that's what's next)
                        var chosen = PanelChoice(name, third, next, icon);
                        var loop = use == Use.Puff && Loop(held, chosen);
                        if(chosen && !loop) {
                            if(use == Use.LightUp) p.RpLight(held);
                            else if(use == Use.Puff && prop.Rig.Kind == "smoke" && !prop.Lit) p.RpLightThenPuff(held);
                            else if(use == Use.TakeOne) {
                                if(p.RpHas(me.Address, 1 - hand) != null) p.rpSaid = "Your other hand is full.";
                                else if(!p.RpTakeOne(me.Address, 1 - hand)) p.rpSaid = p.rpSaid.Length > 0 ? p.rpSaid : "Your other hand is busy.";
                                else hand = 1 - hand;
                            }
                            else if(use == Use.TakeOut) {
                                var free = p.RpHeld(me.Address, 1) == null && phoneHand != 1 ? 1 : p.RpHeld(me.Address, 0) == null && phoneHand != 0 ? 0 : -1;
                                if(free < 0) p.rpSaid = "Both hands are full.";
                                else { p.RpDo(held, use, 0, free); hand = free; }
                            } else if(use != Use.Pour) {
                                // (a mirror in the other hand: looked in, putting on lipstick)
                                var mirror = use == Use.Apply && p.RpHeld(me.Address, 1 - hand) is { } other && other.P.Type == "rp_mirror" && !other.P.Busy ? other.P.Id : 0;
                                p.RpDo(held, use, mirror);
                            } else {
                                var into = scene.PourTargets(me.Address, prop.Id).ToArray();
                                if(into.Length == 1) p.RpDo(held, use, into[0].Id);
                                else if(into.Length == 0) p.rpSaid = RpPutsDown ? "Hold an open glass with room in the other hand, or put one down in reach." : "Hold an open glass with room in your other hand.";
                                else ImGui.OpenPopup("##rpinto");
                            }
                        }
                        PanelOutline(next);
                        if(ImGui.IsItemHovered() && !loop) PluginTip.Text(use == Use.Puff && prop.Rig.Kind == "smoke" && !prop.Lit ? "Lit first, if your other hand's free." : tip);
                    }
                    if(PluginTip.BeginPopup("##rpinto")) {
                        foreach(var glass in scene.PourTargets(me.Address, prop.Id).ToArray())
                            if(ImGui.Selectable($"{RpName(glass.Type)}, {glass.Fill * 100:0}% ({(glass.Side is { } at ? ToyHandNames[RpSide(at)].ToLowerInvariant() : "put down")})##{glass.Id}")) p.RpDo(held, Use.Pour, glass.Id);
                        PluginTip.EndPopup();
                    }
                    if(RpPutsDown && prop.Rig.Kind != "rope" && !prop.Mouth) {
                        Next();
                        if(PanelChoice("Put down", third, p.rpPlacing == prop.Id, FontAwesomeIcon.ChevronCircleDown)) { p.rpPlacing = p.rpPlacing == prop.Id ? 0 : prop.Id; p.rpPlaceYaw = 0; p.rpSaid = string.Empty; }
                        PanelOutline(p.rpPlacing == prop.Id);
                        if(ImGui.IsItemHovered()) PluginTip.Text("On a table, a counter or the ground near you.");
                    }
                    if(prop.Rig.Kind == "smoke") {
                        if(prop.Lit) {
                            Next();
                            if(PanelChoice("Put out", third, false, FontAwesomeIcon.FireExtinguisher)) scene.SetLit(me.Address, prop.Id, false);
                            PanelOutline(false);
                        }
                        if(!prop.Mouth) {
                            // (how it's held)
                            var each = (width - (RpPoseOrder.Length - 1) * gap) / RpPoseOrder.Length;
                            foreach(var i in RpPoseOrder) {
                                if(i > 0) ImGui.SameLine();
                                if(PanelChoice(RpPoseNames[i], each, prop.Pose == i) && scene.SetPose(me.Address, prop.Id, i)) { (config.RpPoses ??= new())[prop.Type] = i; p.Save(); }
                                PanelOutline(prop.Pose == i);
                                if(ImGui.IsItemHovered()) PluginTip.Text(RpPoseTips[i]);
                            }
                        }
                        // (where in the lips: its left the left of them)
                        var aside = -prop.Lips * 100;
                        var set = false;
                        var said = MathF.Abs(aside) < .5f ? "0" : FormattableString.Invariant($"{MathF.Abs(aside):0} {(aside < 0 ? "left" : "right")}");
                        if(PanelSlider("In the lips", ref aside, -100, 100, 0, said, "Where it sits in your lips: 0 is the middle, then as far to your left or right as you like.", width, ref set)) {
                            if(MathF.Abs(aside) < 3) aside = 0;
                            scene.SetLips(me.Address, prop.Id, -aside / 100);
                            p.config.RpLipAt = prop.Lips;
                        }
                        if(set) p.Save();
                    }
                    if(unlit != null) {
                        Next();
                        if(PanelChoice("Light " + RpName(unlit.P.Type).ToLowerInvariant(), third * 1.5f, false, FontAwesomeIcon.Smoking)) p.RpDo(unlit, Use.LightUp, prop.Id);
                        PanelOutline(false);
                    }
                    if(prop.Type == "rp_highball") {
                        Next();
                        if(PanelChoice("Fizzy", third, prop.Fizzy, FontAwesomeIcon.Soap)) scene.SetFizz(me.Address, prop.Id, !prop.Fizzy);
                        PanelOutline(prop.Fizzy);
                        if(ImGui.IsItemHovered()) PluginTip.Text("Bubbles in it.");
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
        (config.RpEdits ??= new())[$"{RpHoldType(item.P)}:{side}"] = SignEditKept(e);
        rpEditDirty = true;
    }

    private void DrawRpHandles() {
        if(rpEditDirty && rpDrag < 0 && elbowDrag == null) { rpEditDirty = false; Save(); }
        if(rpWindow is not { IsOpen: true } || GameGui.GameUiHidden || SelfActor() is not { } me || !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale)) { rpDrag = -1; rpPlacing = 0; DropRpGhost(); return; }
        if(rpPlacing != 0) { RpPlaceClick(me.Address); return; }
        if(rpGhostFrame != null) DropRpGhost();
        var anyHeld = false;
        for(var side = 0; side < 2; side++) {
            if(RpHas(me.Address, side) is not { } item || !rpArms.TryGetValue((me.Address, side), out var arm) || renderFrame - arm.Joints.Frame > 3 || item.P.Busy && rpDrag != side) continue;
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
}
