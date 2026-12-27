using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using Ape.Posing;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Your kiss or an actor's. The mouse works on one at a time, but pairs always hear yours.
internal sealed class Lips {
    internal (nint Actor, int Vertex)? Spot { get; private set; }
    internal Vector2 Tilt { get; private set; }
    internal bool Locked { get; private set; }
    internal bool HeldDown { get; private set; }
    private Vector2 pressedAt;

    // (only the pose goes into GPose and back. On the copy the kiss stays locked.)
    internal void CopyFrom(Lips from, nint onto = 0) {
        Spot = onto != 0 && from.Spot is { } spot ? (onto, spot.Vertex) : from.Spot;
        Tilt = from.Tilt;
        Locked = onto != 0 || from.Locked;
    }

    internal void ForgetSpot() => Spot = null;
    internal void End(bool keepTilt = false, bool releaseMouse = false) {
        Spot = null;
        Locked = false;
        if(!keepTilt) Tilt = default;
        if(releaseMouse) HeldDown = false;
    }

    internal void Button(nint who, Vector2 mouse) {
        Spot = (who, KissLink.Lips);
        Tilt = default;
        pressedAt = mouse;
    }

    internal void ButtonUp() { Spot = null; Tilt = default; }

    internal void Unlock() {
        if(Locked && !HeldDown) End();
        Locked = false;
    }

    internal void KeyUp(bool keep) {
        HeldDown = false;
        if(keep && Spot != null) Locked = true;
        else ButtonUp();
    }

    internal void OverlayClosed(bool keep) {
        HeldDown = false;
        if(!keep) Spot = null;
    }

    internal void Pick(nint actor, int vertex, Vector2 mouse, bool sliding) {
        if(!sliding || Spot == null) pressedAt = mouse;
        Spot = (actor, vertex);
        Locked = false;
    }

    internal void Mouse(bool down, bool keep) {
        if(!down) {
            if(HeldDown && keep && Spot != null) Locked = true;
            else if(!Locked) ButtonUp();
        }
        HeldDown = down;
    }

    internal void Turn(Vector2 mouse, float scale) {
        var moved = (mouse - pressedAt) / (4f * scale);
        Tilt = new Vector2(Math.Clamp(moved.X, -24f, 24f), 0f);   // (side to side only - no nodding)
    }
}

// Kissing: like a grab, with the mouth for a hand. /slappy kiss turns it on and off; on, the grab key held and the
// left mouse button down on someone's skin puts your lips there - the back, the neck and the head lean in till the
// mouth's on the spot, the head turned to face the skin; held: it stays, the mouse moved: it follows; let go: back up.
//   - Only someone right by you (the body leans - it doesn't step).
//   - Not Lalafell, either side.
//   - Pairs see it (which spot: sent along - "ks"); on you, only from pairs whose touch you take.
internal sealed class KissControls(Settings config, Keys keys, Scene scene, Holds holds, Companions companions, HeldFaces heldFaces,
    Leaning leaning, Sounds soundPlayer, Consents consents, Consents.Participants people, Dictionary<string, RemotePlayer>.ValueCollection remotes,
    IReadOnlyDictionary<string, nint> byIdent, Func<bool> inPvPMatch, KissControls.PickSkin pick, Action save) {
    internal delegate bool PickSkin(Vector2 mouse, Vector3 camera, List<nint> actors, out nint actor, out int vertex);

    internal bool KissMode { get; private set; }
    internal Lips Mine => myLips;
    private readonly Lips myLips = new();
    private Vector2 kissPickMouse;
    private DateTime kissPickAt;

    private const float KissWithin = 2.2f;      // (metres between the two of you)

    private void DrawKissWindow() {
        // (the target lip kiss key, held: the same as the window's button - kissing mode on or not; or the short kiss going)
        var lipKey = LipKissKeyHeld() || KissTimedHeld();
        if(!KissMode) { KissButton(lipKey); return; }
        var open = true;
        ImGui.SetNextWindowPos(ImGuiHelpers.MainViewport.Pos + new Vector2(60, 240) * UiScale, ImGuiCond.FirstUseEver);
        // (sized to what's in it - text and buttons keep Dalamud's size)
        if(ImGui.Begin("Kissing###GrabbySlappyKiss", ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoFocusOnAppearing)) {
            ImGui.PushItemWidth(ImGui.GetFontSize() * 16f);
            try {
                KissSoundChoice("w");
                if(UiToggle("Crouch and kneel##kisscrouch", ref config.KissCrouch)) save();
                KissLipsButtons("w");
                ImGui.Separator();
                ImGui.Button("Kiss their lips (hold)##kisslips");
                KissButton(ImGui.IsItemActive() || lipKey);
            } finally { ImGui.PopItemWidth(); }
        }
        else KissButton(lipKey);
        ImGui.End();
        if(!open) Start();
    }

    private bool kissByButton;
    /// <summary>Which kiss sounds: a choice each (picked: heard once).</summary>
    internal void KissSoundChoice(string id) {
        var now = Math.Clamp(config.KissSounds, 0, Kissing.Packs.Length);
        var picked = now;
        for(var i = 0; i < Kissing.Packs.Length; i++) if(ImGui.RadioButton($"{Kissing.Packs[i].Name}##kisssounds{id}", now == i + 1)) picked = i + 1;
        if(ImGui.RadioButton($"No sound##kisssounds{id}", now == 0)) picked = 0;
        if(picked == config.KissSounds) return;
        config.KissSounds = picked;
        save();
        if(picked > 0) soundPlayer.PlayOf(Kissing.Packs[picked - 1].Family, Kissing.Packs[picked - 1].Takes);   // (what it sounds like)
    }

    /// <summary>Set my lips (and its reset). True: picking just started (a popup it's in should close).</summary>
    internal bool KissLipsButtons(string id) {
        var started = false;
        if(ImGui.Button(lipsPicking ? $"Click your lips...##lipsset{id}" : $"Set my lips##lipsset{id}")) { lipsPicking = !lipsPicking; started = lipsPicking; }
        if(ImGui.IsItemHovered()) PluginTip.Show(null, "If kisses miss, select the center of your lips on your character.", ("Set lip position", "LMB"));
        if(config.LipsOffsetSet) {
            ImGui.SameLine();
            if(ImGui.Button($"Reset##lipsreset{id}")) { config.LipsOffsetSet = false; config.LipsOffset = Vector3.Zero; save(); }
        }
        return started;
    }

    private bool lipKissKeyWas, lipKissOn;   // (the target lip kiss key set to toggle: pressed once on, once off)

    /// <summary>The target lip kiss key: held - or, set to toggle, pressed once on and once off.</summary>
    private bool LipKissKeyHeld() {
        var down = keys.Capturing == 0 && config.LipKissKey != 0 && config.Enabled && keys.Down(config.LipKissKey);
        var pressed = down && !lipKissKeyWas;
        lipKissKeyWas = down;
        if(!config.LipKissToggle || !config.Enabled) { lipKissOn = false; return down; }
        if(pressed) lipKissOn = !lipKissOn;
        // (the kiss ended some other way - they're gone, GPose's let go: the toggle's off too)
        else if(lipKissOn && kissByButton && myLips.Spot == null) lipKissOn = false;
        return lipKissOn;
    }

    // (the kiss key set to toggle: a kiss stays after the mouse lets go - the key pressed again ends it)
    private bool kissKeyWas;

    internal void KissKeyPress(Lips lips, bool down) {
        if(down && !kissKeyWas && config.KissToggle && lips.Locked) lips.End();
        kissKeyWas = down;
    }

    // (/slappy kiss target: a short kiss on your target - from when it lands (a pair saying yes first, unless they always
    // allow you), a couple of seconds, then over)
    private nint kissTimedOn;
    private DateTime kissTimedWait, kissTimedEnd;
    private bool kissTimedSaid;   // ("asking..." said: only once the lips haven't met for a moment - a pair who always allows you isn't asked)
    private const double KissTimedSeconds = 2.5, KissTimedAsk = 15;

    internal nint TimedKissTarget => kissTimedOn;
    internal bool TimedKissWaiting => kissTimedOn != 0 && kissTimedEnd == DateTime.MaxValue;
    internal bool TimedKissLanded => kissTimedOn != 0 && kissTimedEnd != DateTime.MaxValue;

    private static Dalamud.Game.ClientState.Objects.Types.IGameObject? FindObjectAt(nint address) {
        foreach(var obj in Objects) if(obj.Address == address) return obj;
        return null;
    }

    internal void Timed() {
        if(kissTimedOn != 0) { kissTimedOn = 0; return; }
        if(Objects.LocalPlayer is not { } self) return;
        if(!config.Enabled) { Say("[Slappy & Grabby] the plugin's turned off."); return; }
        if(SelfLalafell) { Say("[Slappy & Grabby] kissing isn't available for Lalafell."); return; }
        if(Targets.Target is not { } target) { Say("[Slappy & Grabby] target someone right by you to kiss them."); return; }
        if(!KissAllowed(target, self)) {
            Say(Vector3.Distance(self.Position, target.Position) > KissWithin
                ? "[Slappy & Grabby] get right by them to kiss them."
                : "[Slappy & Grabby] you can't kiss them - a player needs to be your pair (and not have just said no).");
            return;
        }
        kissTimedOn = target.Address;
        kissTimedWait = DateTime.UtcNow.AddSeconds(KissTimedAsk);
        kissTimedEnd = DateTime.MaxValue;
        kissTimedSaid = false;
    }

    /// <summary>(Every frame) the short kiss: still waiting for a yes, kissing, or over.</summary>
    private bool KissTimedHeld() {
        if(kissTimedOn == 0) return false;
        var now = DateTime.UtcNow;
        if(!ObjectAlive(kissTimedOn) || now > kissTimedEnd || (kissTimedEnd == DateTime.MaxValue && now > kissTimedWait)) {
            if(kissTimedEnd == DateTime.MaxValue && now > kissTimedWait) Say("[Slappy & Grabby] no answer to the kiss.");
            kissTimedOn = 0;
            return false;
        }
        // (a pair's yes only comes back once the lips go for them - not met after a moment: they're being asked)
        if(!kissTimedSaid && kissTimedEnd == DateTime.MaxValue && now > kissTimedWait.AddSeconds(1.5 - KissTimedAsk)) {
            kissTimedSaid = true;
            if(people.RemoteFor(kissTimedOn) != null) Say($"[Slappy & Grabby] asking {people.NameOf(kissTimedOn)} for a kiss...");
        }
        return true;
    }

    /// <summary>Someone you may kiss: right by you, not a Lalafell; a player only if they're your pair.</summary>
    private bool KissAllowed(Dalamud.Game.ClientState.Objects.Types.IGameObject obj, Dalamud.Game.ClientState.Objects.Types.IGameObject self) {
        if(obj.Address == self.Address || companions.HiddenForClone(obj.Address)) return false;
        if(IsMinion(obj.Address)) return Vector3.Distance(self.Position, obj.Position) <= KissWithin;   // (a minion: its head kissed - Pet.cs)
        if(!Allowed(obj) || DrawnLalafell(obj.Address)) return false;
        // (said no to your kiss: nothing of theirs to kiss at all, for a while)
        if(people.RemoteFor(obj.Address) is { } said && kissNoFrom.TryGetValue(said.Uid, out var noTill) && noTill > DateTime.UtcNow) return false;
        // (an actor of yours kissing: you yourself, and your other actors - never a pair: there's nobody to ask for it)
        if(Acting.Current?.Actor != null) {
            if(obj.Address != Objects.LocalPlayer?.Address && !people.LocalOne(obj.Address)) return false;
            return Vector3.Distance(self.Position, obj.Position) <= KissWithin;
        }
        if(obj is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter && !people.IsPair(obj.Address) && !people.StrangersTest() && !people.LocalOne(obj.Address)) return false;
        return Vector3.Distance(self.Position, obj.Position) <= KissWithin;
    }

    /// <summary>The window's button, held: your target's lips (nobody targeted: whoever's nearest) - let go: over.</summary>
    private void KissButton(bool held) {
        if(!held || Objects.LocalPlayer is not { } self || SelfLalafell) {
            if(kissByButton) { kissByButton = false; myLips.ButtonUp(); }
            lipKissOn = false;
            return;
        }
        if(kissByButton && myLips.Spot is { } on && ObjectAlive(on.Actor)) {
            // (the mouse moved about with the button held: the head turns on their lips - as on a spot of skin)
            myLips.Turn(ImGui.GetMousePos(), UiScale);
            return;
        }
        nint whom = 0;
        if(kissTimedOn != 0) { if(FindObjectAt(kissTimedOn) is { } on2 && KissAllowed(on2, self)) whom = kissTimedOn; else { kissTimedOn = 0; return; } }
        else if(Targets.Target is { } target && KissAllowed(target, self)) whom = target.Address;
        else {
            var nearest = float.MaxValue;
            foreach(var obj in Objects) {
                if(!KissAllowed(obj, self) || IsMinion(obj.Address)) continue;   // (a minion: only when it's your target)
                var far = Vector3.Distance(self.Position, obj.Position);
                if(far < nearest) { nearest = far; whom = obj.Address; }
            }
        }
        if(whom == 0) { lipKissOn = false; return; }   // (nobody to kiss: the toggle doesn't stay on, waiting)
        myLips.Button(whom, ImGui.GetMousePos());
        kissByButton = true;
    }

    internal void Start() {
        KissMode = !KissMode;
        myLips.End(keepTilt: true, releaseMouse: true);
        kissByButton = false;
        Say(KissMode
            ? $"[Slappy & Grabby] kissing on: hold {ComboLabel(config.GroupKey)} and the left mouse button on someone right by you (the middle button slides; {ComboLabel(config.Key)} still grabs). /slappy kiss again: off."
            : "[Slappy & Grabby] kissing off.");
    }

    /// <summary>The grab key's held, kissing on: the mouse held down on someone's skin - your lips go there.</summary>
    internal void UpdateKissInput(Acting acting, Lips lips, bool held, bool handLock, bool rightClicked, bool leftDown, bool slideDown) {
        if(kissByButton) return;   // (the window's button is held: the lips are on theirs)
        // (the hand lock - its key: the lips stay where they are, mouse or not, till it's pressed again; the kiss key set
        // to toggle: the same, till the kiss key's pressed again)
        var lockOn = handLock || (config.KissToggle && config.KissKey != 0);
        if(!lockOn) lips.Unlock();
        // (Actor Controls: the lips are the actor's - whoever's near it, you too)
        if(!held || (acting.Actor ?? Objects.LocalPlayer) is not { } self || !CameraPosition(out var camera)) {
            lips.KeyUp(lockOn);
            return;
        }
        // a see-through window over the whole screen, so clicks go to us and not to the game
        var viewport = ImGuiHelpers.MainViewport;
        ImGui.SetNextWindowPos(viewport.Pos);
        ImGui.SetNextWindowSize(viewport.Size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var open = ImGui.Begin("##GrabbySlappyKissOverlay", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground |
            ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNav);
        ImGui.PopStyleVar();
        if(!open) { ImGui.End(); lips.OverlayClosed(lockOn); return; }
        var mouse = ImGui.GetMousePos();
        var over = ImGui.IsWindowHovered();
        // (the right button, the hand lock on: the kiss is let go of)
        if(over && rightClicked && (lockOn || lips.Locked)) lips.End();
        // the left button: down on a spot, the lips go there and stay; the middle one: they follow the mouse over the skin
        var left = leftDown && (lips.HeldDown || over);
        var slide = slideDown && (lips.HeldDown || over);
        var down = left || slide;
        var pressed = down && !lips.HeldDown;
        if(down) {
            var now = DateTime.UtcNow;
            // (picked once, as the left button goes down - then the lips stay on that spot till it's let go, wherever the
            // mouse goes; the middle button: picked again as the mouse moves, some 12 times a second)
            var again = slide ? (now - kissPickAt).TotalSeconds > 0.08 && (pressed || Vector2.Distance(mouse, kissPickMouse) >= 2f)
                              : pressed || (lips.Spot == null && (now - kissPickAt).TotalSeconds > 0.05);
            if(again) {
                kissPickMouse = mouse;
                kissPickAt = now;
                var actors = new List<nint>();
                foreach(var obj in Objects) if(KissAllowed(obj, self)) actors.Add(obj.Address);
                // their lips (nothing drawn there - a click on the mouth): mouth to mouth, as the window's button does it
                nint lipsOf = 0;
                if(!slide) {
                    var nearest = float.MaxValue;
                    foreach(var who in actors) {
                        if(!leaning.Mouth(who, out var mouth) || !GameGui.WorldToScreen(mouth, out var mouthScreen) || !GameGui.WorldToScreen(mouth + Vector3.UnitY * 0.035f, out var edge)) continue;
                        var wide = MathF.Max(Vector2.Distance(mouthScreen, edge), 9f * UiScale);
                        var off = Vector2.Distance(mouse, mouthScreen);
                        if(off <= wide && off < nearest) { nearest = off; lipsOf = who; }
                    }
                }
                if(lipsOf != 0) lips.Pick(lipsOf, KissLink.Lips, mouse, false);
                else if(actors.Count > 0) {
                    if(pick(mouse, camera, actors, out var actor, out var vertex) && vertex >= 0 && actor != self.Address) lips.Pick(actor, vertex, mouse, slide && !pressed);
                }
            }
        }
        lips.Mouse(down, lockOn);
        // (the mouse moved about with the left button still down: the head turns on the spot - 4 pixels a degree; sliding: not)
        if(lips.Spot != null && left && !slide) lips.Turn(mouse, UiScale);
        var draw = ImGui.GetWindowDrawList();
        draw.AddCircle(mouse, 7f * UiScale, lips.Spot != null ? 0xFFB469FFu : 0x80FFFFFFu, 24, 2f);
        ImGui.End();
    }

    /// <summary>Your lips on someone now (held, locked, or the short kiss): whom.</summary>
    internal bool KissingNow(out nint whom) {
        whom = myLips.Spot?.Actor ?? kissTimedOn;
        return whom != 0;
    }

    /// <summary>The main window's x on the kiss: it's over.</summary>
    internal void End() {
        myLips.End(); kissByButton = false; kissTimedOn = 0; lipKissOn = false;
    }

    /// <summary>Every frame (UI): who kisses whom where - you, and your pairs.</summary>
    internal void UpdateKiss(ActorOne[] actorsShown) {
        DrawKissWindow();
        if(Objects.LocalPlayer is not { } self || !config.Enabled || inPvPMatch()) {
            myLips.ForgetSpot();
            scene.Publish(Kisses.None);
            return;
        }
        if(myLips.Spot is { } gone && !ObjectAlive(gone.Actor)) myLips.ForgetSpot();
        if(myLips.Spot is { } asleep && (PassedOut.Is(asleep.Actor) || PassedOut.Is(self.Address))) End();   // (passed out: nobody's kissed)
        if(KissMode || scene.Kisses.Count > 0) heldFaces.All();   // (the pucker: looked up once - Expressions.cs)
        List<KissLink>? all = null;
        var mine = Presence.MyIdent();
        var asking = string.Empty;
        var now = DateTime.UtcNow;
        var kisser = holds.ActingNow.Self?.Address ?? self.Address;   // (GPose: your GPose copy - or your GPose target: GPose.cs)
        if(myLips.Spot is { } mineNow && !LalaGuard(mineNow.Actor) && !DrawnLalafell(kisser)) {
            // (a pair: only once they've said yes - asked on their side as your lips go for them; said no: off, and not
            // tried again for a while. An NPC, your test copy: nobody to ask)
            if(people.RemoteFor(mineNow.Actor) is not { } theirs) {
                // (a player you've heard nothing of yet, or nothing any more: not a yes either)
                if(!people.IsPlayer(mineNow.Actor) || people.LocalOne(mineNow.Actor) || people.StrangersTest() || Client.IsGPosing) (all ??= new()).Add(new(kisser, mineNow.Actor, mineNow.Vertex, myLips.Tilt, KissHow));
            } else if(theirs.Kiss.KissDenies.Contains(mine)) {
                kissNoFrom[theirs.Uid] = now.AddSeconds(20);
                End();
                Say($"[Slappy & Grabby] {people.NameOf(mineNow.Actor)} said no to the kiss.");
            } else if(theirs.Kiss.KissAccepts.Contains(mine)) (all ??= new()).Add(new(kisser, mineNow.Actor, mineNow.Vertex, myLips.Tilt, KissHow));
        }
        // (your actors' own kisses - Actor Hands: on you, on each other, on anyone who isn't a pair; your screen only)
        foreach(var a in actorsShown) {
            if(a.Lips.Spot is not { } theirKiss) continue;
            if(!ObjectAlive(a.Address) || !ObjectAlive(theirKiss.Actor) || theirKiss.Actor == a.Address) { a.Lips.End(keepTilt: true); continue; }
            if(people.RemoteFor(theirKiss.Actor) != null || DrawnLalafell(a.Address) || DrawnLalafell(theirKiss.Actor)) continue;
            (all ??= new()).Add(new(a.Address, theirKiss.Actor, theirKiss.Vertex, a.Lips.Tilt, KissHow));
        }
        foreach(var remote in remotes) {
            if(remote.Owner == 0 || remote.Kiss.KissTo.Length == 0 || (remote.Kiss.KissVertex < 0 && remote.Kiss.KissVertex != KissLink.Lips) || DrawnLalafell(remote.Owner)) continue;
            nint whom;
            if(remote.Kiss.KissTo == mine) {
                if(SelfLalafell || consents.KissOff(remote.Uid) || PassedOut.Is(self.Address)) continue;
                // (asked first - unless they're one you always allow, or you said yes a little while ago)
                if(!consents.TakeKiss(remote.Uid, now, ref asking)) continue;
                whom = self.Address;
            } else {
                if(!byIdent.TryGetValue(remote.Kiss.KissTo, out whom) || whom == 0 || whom == remote.Owner || DrawnLalafell(whom)) continue;
                // (someone else kissed: only if that one's said yes - a pair of yours; anyone else: not known, not shown)
                if(people.RemoteFor(whom) is not { } other || PassedOut.Is(whom) || people.IdentOf(remote.Owner) is not { Length: > 0 } from || !other.Kiss.KissAccepts.Contains(from)) continue;
            }
            // (both far off - past 16 m from the camera, not you nor anyone near you: not shown, eased off)
            if(whom != self.Address && FarFromCamera(remote.Owner, Kissing.ShownWithin) && FarFromCamera(whom, Kissing.ShownWithin)) continue;
            (all ??= new()).Add(new(remote.Owner, whom, remote.Kiss.KissVertex, remote.Kiss.KissTilt, remote.Kiss.KissSounds));
        }
        consents.KeepKissAsk(asking, now);
        // (the short kiss: its seconds counted from when the lips meet)
        if(TimedKissWaiting && all != null && all.Exists(k => k.Kisser == kisser && k.Target == kissTimedOn))
            kissTimedEnd = now.AddSeconds(KissTimedSeconds);
        scene.Publish(Kisses.Of(scene.Kisses, all));
    }

    private readonly Dictionary<string, DateTime> kissNoFrom = new();

    /// <summary>Added to your state: of the pairs whose lips are going for you now - whose kiss you take, whose you've refused.</summary>
    private string KissConsentState() {
        var mine = Presence.MyIdent();
        var now = DateTime.UtcNow;
        List<string>? yes = null, no = null;
        foreach(var remote in remotes) {
            if(remote.Owner == 0 || remote.Kiss.KissTo != mine || mine.Length == 0 || people.IdentOf(remote.Owner) is not { Length: > 0 } ident) continue;
            if(consents.KissAccepted(remote.Uid) && !consents.KissOff(remote.Uid) && !SelfLalafell) (yes ??= new()).Add(ident);
            else if(consents.KissOff(remote.Uid) || PassedOut.Me || consents.KissToldNo(remote.Uid, now)) (no ??= new()).Add(ident);
        }
        var text = string.Empty;
        if(yes != null) text += ",\"kyk\":[" + string.Join(',', yes.ConvertAll(i => $"\"{i}\"")) + "]";
        if(no != null) text += ",\"kyn\":[" + string.Join(',', no.ConvertAll(i => $"\"{i}\"")) + "]";
        return text;
    }

    // (how you kiss, as one number: which sounds (0: none) - and 16 on top: no crouching or kneeling for it)
    private int KissHow => Math.Clamp(config.KissSounds, 0, Kissing.Packs.Length) | (config.KissCrouch ? 0 : 16);

    internal string KissState() =>
        (myLips.Spot is { } k && people.IdentOf(k.Actor) is { Length: > 0 } ident ? $",\"ks\":[\"{ident}\",{k.Vertex},{(int)MathF.Round(myLips.Tilt.X)},{(int)MathF.Round(myLips.Tilt.Y)},{KissHow}]" : string.Empty) + KissConsentState();

    internal static void ReceiveKiss(RemotePlayer remote, JsonElement d) {
        remote.Kiss.KissTo = string.Empty;
        remote.Kiss.KissVertex = -1;
        remote.Kiss.KissTilt = default;
        remote.Kiss.KissSounds = 0;
        remote.Kiss.KissAccepts.Clear();
        remote.Kiss.KissDenies.Clear();
        foreach(var (key, into) in new[] { ("kyk", remote.Kiss.KissAccepts), ("kyn", remote.Kiss.KissDenies) })
            if(d.TryGetProperty(key, out var list) && list.ValueKind == JsonValueKind.Array)
                foreach(var one in list.EnumerateArray())
                    if(one.ValueKind == JsonValueKind.String && one.GetString() is { Length: > 0 and <= 96 } who && into.Count < 8) into.Add(who);
        if(d.TryGetProperty("ks", out var ks) && ks.ValueKind == JsonValueKind.Array && ks.GetArrayLength() is 2 or 4 or 5 &&
           ks[0].ValueKind == JsonValueKind.String && ks[0].GetString() is { Length: > 0 and <= 96 } to &&
           ks[1].ValueKind == JsonValueKind.Number && ks[1].NumInt32(out var vertex) && (vertex >= 0 || vertex == KissLink.Lips) && vertex < 1000000) {
            remote.Kiss.KissTo = to;
            remote.Kiss.KissVertex = vertex;
            if(ks.GetArrayLength() == 5 && ks[4].ValueKind == JsonValueKind.Number && ks[4].NumInt32(out var sounds)) remote.Kiss.KissSounds = Math.Clamp(sounds & 15, 0, Kissing.Packs.Length) | (sounds & 16);
            if(ks.GetArrayLength() >= 4 && ks[2].NumSingle(out var tx) && ks[3].NumSingle(out var ty) && float.IsFinite(tx) && float.IsFinite(ty))
                remote.Kiss.KissTilt = new Vector2(Math.Clamp(tx, -24f, 24f), Math.Clamp(ty, -15f, 15f));
        }
    }

    // ---------------------------------------------------------------- your lips, clicked

    private bool lipsPicking;
    private bool lipsMouseWas = true;

    /// <summary>Your head as it is now: where it is, how it's turned off its rest (model), your size, the lips found - and as measured.</summary>
    private unsafe bool MyHeadFrame(nint me, out Vector3 rootAt, out Quaternion rootTurn, out Vector3 rootScale, out Vector3 headAt, out Quaternion turned, out float unit, out Vector3 lipsBase, out Vector3? lipsMeasured) {
        rootAt = headAt = lipsBase = rootScale = default; rootTurn = turned = Quaternion.Identity; unit = 0f; lipsMeasured = null;
        var pose = Pose(me, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(me, out rootAt, out rootTurn, out rootScale)) return false;
        var body = HandBody(me);
        var head = BoneIndex(body, pose, "j_kao");
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(head < 0 || head >= count) return false;
        unit = KissUnit(body, pose, count);
        if(unit <= 0f || !Read(pose, head, out headAt, out var headTurn)) return false;
        var restHead = RestTransform(pose, head).Turn;
        turned = Quaternion.Normalize(headTurn * Quaternion.Inverse(restHead));
        lipsBase = leaning.LipsBase(me, pose, head, restHead, unit);
        lipsMeasured = leaning.LipsMeasured(me, restHead);
        return true;
    }

    /// <summary>Setting your lips: the mouse on your face (a flat front over your mouth), a click keeps it. True: the mouse is this's.</summary>
    internal bool UpdateLipsPick() {
        if(!lipsPicking) { lipsMouseWas = true; return false; }
        var down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        var pressed = down && !lipsMouseWas;
        lipsMouseWas = down;
        if(holds.ActingNow.Self is not { } self || KeyDown(VirtualKey.ESCAPE)) { lipsPicking = false; return false; }
        var draw = ImGui.GetForegroundDrawList();
        var mouse = ImGui.GetMousePos();
        const string hint = "Click the middle of your lips (Esc: cancel)";
        draw.AddText(mouse + new Vector2(19, 9), 0xE0000000, hint);
        draw.AddText(mouse + new Vector2(18, 8), 0xFFFFFFFF, hint);
        if(!MyHeadFrame(self.Address, out var rootAt, out var rootTurn, out var rootScale, out var headAt, out var turned, out var unit, out var lipsBase, out var lipsMeasured)) return true;
        Vector3 World(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
        // (never clicked: where a kiss goes then - as measured, if they are)
        var clicked = config.LipsOffsetSet ? config.LipsOffset * unit : Vector3.Zero;
        var lipsNow = World(headAt + Vector3.Transform(clicked == Vector3.Zero && lipsMeasured is { } own ? own : lipsBase + clicked, turned));
        if(GameGui.WorldToScreen(lipsNow, out var nowDot)) { draw.AddCircleFilled(nowDot, 4 * UiScale, 0xFFFFB040, 16); draw.AddCircle(nowDot, 6.5f * UiScale, 0xFFFFFFFF, 20, 1.2f); }
        if(ImGui.GetIO().WantCaptureMouse) return true;
        // (the point on a flat front through where the lips are found, facing the way the face does, under the mouse)
        var origin = World(headAt + Vector3.Transform(lipsBase, turned));
        var left = Vector3.Transform(Vector3.Transform(Vector3.UnitX, turned), rootTurn);
        var up = Vector3.Transform(Vector3.Transform(Vector3.UnitY, turned), rootTurn);
        var uv = Vector2.Zero;
        const float step = 0.01f;
        for(var it = 0; it < 4; it++) {
            var p = origin + left * uv.X + up * uv.Y;
            if(!GameGui.WorldToScreen(p, out var s0) || !GameGui.WorldToScreen(p + left * step, out var sx) || !GameGui.WorldToScreen(p + up * step, out var sy)) return true;
            Vector2 a = (sx - s0) / step, b = (sy - s0) / step, r = mouse - s0;
            var det = a.X * b.Y - a.Y * b.X;
            if(MathF.Abs(det) < 1e-3f) return true;
            uv += new Vector2((r.X * b.Y - r.Y * b.X) / det, (a.X * r.Y - a.Y * r.X) / det);
        }
        var most = 0.06f * rootScale.Y * unit;
        if(uv.Length() > most * 3f) return true;   // (nowhere near your face)
        var hit = origin + left * uv.X + up * uv.Y;
        if(GameGui.WorldToScreen(hit, out var dot)) { draw.AddCircleFilled(dot, 4 * UiScale, 0xE0FFFFFF); draw.AddCircle(dot, 4 * UiScale, 0xC0000000, 16, 1.5f); }
        if(pressed) {
            var model = Vector3.Transform(hit - origin, Quaternion.Inverse(rootTurn)) / rootScale;
            var local = Vector3.Transform(model, Quaternion.Inverse(turned)) / unit;
            if(local.Length() > 0.06f) local = Vector3.Normalize(local) * 0.06f;
            if(float.IsFinite(local.X + local.Y + local.Z)) {
                config.LipsOffset = local;
                config.LipsOffsetSet = true;
                save();
                Say("[Slappy & Grabby] your lips are set - kisses go there.");
            }
            lipsPicking = false;
        }
        return true;
    }

    internal static string LipsState(Settings config) => config.LipsOffsetSet && config.LipsOffset != Vector3.Zero
        ? FormattableString.Invariant($",\"lpo\":[{config.LipsOffset.X:0.####},{config.LipsOffset.Y:0.####},{config.LipsOffset.Z:0.####}]") : string.Empty;

    internal static void ReceiveLips(RemotePlayer remote, JsonElement d) {
        remote.Kiss.LipsOffset = null;
        if(!d.TryGetProperty("lpo", out var l) || l.ValueKind != JsonValueKind.Array || l.GetArrayLength() != 3) return;
        if(!l[0].NumSingle(out var x) || !l[1].NumSingle(out var y) || !l[2].NumSingle(out var z) || !float.IsFinite(x + y + z)) return;
        var v = new Vector3(x, y, z);
        remote.Kiss.LipsOffset = v.Length() > 0.06f ? Vector3.Normalize(v) * 0.06f : v;
    }
}

// The kisses on screen, including the ones still easing out.
internal sealed class Kissing(Settings config, Scene scene, Holds holds, Crouching crouching, Leaning leaning, Stances stances,
    SkinNow skinNow, KissBones bones, Func<nint, RemotePlayer?> remoteFor, CountStat countStat) {
    internal const float ShownWithin = 16f;   // (others' kisses: shown this far from the camera, m)

    // (the kisses' sounds: which lot - picked in the little window that's up while kissing's on; 0: none)
    private static readonly (string Name, string Family, int Takes)[] KissPacks = { ("Regular", "kiss_regular", 7), ("Wet", "kiss_wet", 14), ("Suckles", "kiss_suckle", 22) };
    internal static ReadOnlySpan<(string Name, string Family, int Takes)> Packs => KissPacks;

    private const int KissHeldPack = 1;   // (the wet ones: heard while a kiss is held)
    private readonly Dictionary<nint, float> kissWeight = ByAddress.Map<float>();                        // (how far into it each one is: eased in and out)
    private readonly Dictionary<nint, (bool On, double At, Vector2 Tilt)> kissSound = ByAddress.Map<(bool On, double At, Vector2 Tilt)>();   // (each one's kisses heard: the last one - when, and how the head was turned)
    private Vector3 kissSpotWorld;   // (KissPose: where the spot was, the last one posed - and whether it was)
    private bool kissPosed;
    private readonly Dictionary<nint, (nint Target, int Vertex, Vector2 Tilt, Vector2 Shown, int Sounds, bool Told)> kissLast = ByAddress.Map<(nint Target, int Vertex, Vector2 Tilt, Vector2 Shown, int Sounds, bool Told)>();     // (...and where - still, while easing out)
    private readonly HashSet<nint> kissSeen = new();
    private readonly List<nint> kissScratch = new();

    /// <summary>True when there was a kiss to follow, even one easing out.</summary>
    internal bool PoseKisses(Sounds soundPlayer) {
        var pairs = scene.Kisses;
        if(pairs.Count == 0 && kissWeight.Count == 0) return false;
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        kissSeen.Clear();
        foreach(var k in pairs) {
            if(!kissSeen.Add(k.Kisser)) continue;
            // (the turning about: glided to)
            var same = kissLast.TryGetValue(k.Kisser, out var was) && was.Target == k.Target;
            var shown = same ? was.Shown : default;
            shown += (k.Tilt - shown) * (1 - MathF.Exp(-dt * 10f));
            kissLast[k.Kisser] = (k.Target, k.Vertex, k.Tilt, shown, k.Sounds, same && was.Vertex == k.Vertex && was.Told);
            // (down on the knees takes longer than a lean)
            var takes = scene.Stances.Of(k.Kisser) is { } legsNow && legsNow.To.Kneel ? 0.75f : 0.3f;
            kissWeight[k.Kisser] = MathF.Min(1f, (kissWeight.TryGetValue(k.Kisser, out var had) ? had : 0f) + dt / takes);
        }
        kissScratch.Clear();
        foreach(var who in kissWeight.Keys) kissScratch.Add(who);
        foreach(var who in kissScratch) {
            if(!kissSeen.Contains(who)) {
                var less = kissWeight[who] - dt / (scene.Stances.Of(who) is { } legsWere && legsWere.To.Kneel ? 0.75f : 0.3f);
                if(less <= 0f) { kissWeight.Remove(who); kissLast.Remove(who); kissSound.Remove(who); continue; }
                kissWeight[who] = less;
            }
            if(!kissLast.TryGetValue(who, out var to)) continue;
            kissPosed = false;
            KissPose(who, to.Target, to.Vertex, SmoothStep(Math.Clamp(kissWeight[who], 0f, 1f)), to.Shown, (to.Sounds & 16) == 0 && !GposeNoCrouch);
            // heard: once, as the lips come off (a kiss that landed)
            kissSound.TryGetValue(who, out var heard);
            if(kissSeen.Contains(who)) {
                if(LoggingOn && !to.Told && to.Vertex == KissLipsVertex && kissWeight[who] >= 1f && KissLog(who, to.Target))
                    kissLast[who] = to with { Told = true };
                var held = clock.Elapsed.TotalSeconds;
                if(kissPosed && !heard.On && kissWeight[who] >= 0.9f) {
                    kissSound[who] = (true, held, default);
                    // (a kiss that landed: counted - yours given, or one on you)
                    if(holds.ActingNow.Self is { } me) {
                        if(who == me.Address) countStat(ref config.StatKissesGiven);
                        else if(to.Target == me.Address) countStat(ref config.StatKissesTaken);
                    }
                }
                // (held on: a wet one every second - whatever's picked for the one as the lips come off; no sound picked: none)
                else if(kissPosed && heard.On && held - heard.At >= 1.0 && (to.Sounds & 15) > 0) {
                    kissSound[who] = (true, held, default);
                    soundPlayer.PlayOf(KissPacks[KissHeldPack].Family, KissPacks[KissHeldPack].Takes, kissSpotWorld, 0.8f, who);
                }
                continue;
            }
            if(to.Told) kissLast[who] = to with { Told = false };
            if(!heard.On) continue;
            kissSound.Remove(who);
            if(kissPosed && (to.Sounds & 15) > 0 && (to.Sounds & 15) <= KissPacks.Length) {
                var pack = KissPacks[(to.Sounds & 15) - 1];
                soundPlayer.PlayOf(pack.Family, pack.Takes, kissSpotWorld, 0.9f, who);
            }
        }
        return true;
    }

    /// <summary>One body leant in till its mouth is on a spot of another's skin: the back, the neck and the head each
    /// bent a share of the way (none past what it may), the head turned to face the skin.</summary>
    private readonly Dictionary<nint, (nint Target, Vector3 At, Vector3 Normal, int Frame)> kissSpots = ByAddress.Map<(nint Target, Vector3 At, Vector3 Normal, int Frame)>();   // (each one's lips: where on the other's body they're drawn going to)
    private const int KissLipsVertex = KissLink.Lips;   // (not a spot of skin: their lips - the two mouths meet, both heads leant in)

    private unsafe void KissPose(nint kisser, nint target, int vertex, float w, Vector2 tilt, bool legs) {
        if(w <= 0.001f || kisser == target || !ObjectAlive(kisser) || !ObjectAlive(target)) return;
        // (a minion: a kiss on the top of its head - leant, knelt down to it)
        if(IsMinion(target)) {
            if(!MinionTop(target, out var head)) return;
            kissSpotWorld = head;
            kissPosed = leaning.To(kisser, new(head, Vector3.UnitY, w, tilt, Legs: legs));
            return;
        }
        if(vertex == KissLipsVertex) {
            // mouth to mouth: met most of the way over at theirs - they lean in the rest; each faces the other, both
            // heads tipped the same way round (their own right), so the noses pass
            if(!leaning.Mouth(kisser, out var mine) || !leaning.Mouth(target, out var theirs)) return;
            var apart = mine - theirs;
            if(apart.LengthSquared() < 1e-8f || !float.IsFinite(apart.X)) return;
            var tipped = new Vector2(12f, 0f);
            // the two of them standing: shared out by height (KissShare) - the taller comes down, the shorter goes up, each
            // head pitched to the other; met where it's the least strain on the two together
            legs &= !Mounted(kisser) && !Seated(kisser) && crouching.Level(kisser) <= .001f && !scene.InCarryPose(kisser);
            var meeting = KissShare(kisser, target, mine, theirs, legs);
            // Start the glide only once we know where both bodies are going. On a retry the kiss is already in progress.
            if(meeting.Searching && !meeting.Shown) {
                if(kissSeen.Contains(kisser)) kissWeight[kisser] = 0f;
                return;
            }
            meeting.Shown = true;
            var share = meeting.Found;
            var meet = theirs + apart * 0.3f;
            var along = Vector3.UnitZ;
            if(meeting.Blend > 0f) {
                var across = new Vector3(theirs.X - mine.X, 0f, theirs.Z - mine.Z);
                var gap = across.Length();
                if(gap > 1e-4f) along = across / gap;
                var met = Vector3.Lerp(mine, theirs, share.Fx) with { Y = share.Height };
                meet = meeting.Blend >= 1f ? met : Vector3.Lerp(meet, met, SmoothStep(meeting.Blend));
            }
            kissSpotWorld = meet;
            // (the faces and how far theirs comes over go along with the meeting point: a try that works out later isn't a nod)
            var eased = SmoothStep(meeting.Blend);
            var toMe = Vector3.Normalize(apart);
            float cos = MathF.Cos(share.Slope), sin = MathF.Sin(share.Slope);   // (the slope: above 0, you're the taller - you look down, they look up)
            var mineFaces = along * cos - Vector3.UnitY * sin;
            mineFaces = eased >= 1f ? -mineFaces : eased <= 0f ? toMe : SafeNormal(Vector3.Lerp(toMe, -mineFaces, eased), toMe);
            var leant = leaning.To(kisser, new(meet, mineFaces, w, tilt + tipped, Legs: legs, Tiptoe: meeting.Ok && share.Tiptoe == 1,
                Shared: meeting.Ok ? share.Mine : default, Blend: eased));
            if(leant) {
                var theirLegs = meeting.Ok && meeting.TheirLegs;
                if(theirLegs) { ByAddress.MakeRoom(kissLegTargets, 64, target); kissLegTargets[target] = renderFrame; }
                // (their head turns about as yours does: each to their own side - the two stay fitted together)
                leaning.To(target, new(meet, -mineFaces, w, tipped + tilt, Amount: 0.6f + 0.4f * eased, Legs: theirLegs, Tiptoe: meeting.Ok && share.Tiptoe == 2,
                    Shared: meeting.Ok ? share.Theirs : default, Blend: eased));
            }
            kissPosed = leant;
            return;
        }
        var tPose = Pose(target, out _);
        if(tPose == null || tPose->ModelInSync == 0) return;
        if(Skin(target) is not { } cloud || vertex < 0 || vertex >= cloud.Vertices.Count) return;
        if(!Root(target, out var tAt, out var tTurn, out var tScale)) return;
        if(!skinNow.SkinPointNow(BodyFor(target), tPose, cloud, cloud.Vertices[vertex], out var spot, out var normal)) return;
        // (the spot the lips go to: glided to - slid over the skin with the middle button, or moved to another, they travel
        // there; kept against the kissed one's own body, so it goes with them)
        ByAddress.MakeRoom(kissSpots, 64, kisser);
        if(kissSpots.TryGetValue(kisser, out var shown) && shown.Target == target && shown.Frame >= renderFrame - 2) {
            var k = 1f - MathF.Exp(-Math.Clamp(lastDt, 0.001f, 0.1f) * 9f);
            spot = shown.At + (spot - shown.At) * k;
            normal = SafeNormal(shown.Normal + (normal - shown.Normal) * k, normal);
        }
        kissSpots[kisser] = (target, spot, normal, renderFrame);
        kissSpotWorld = tAt + Vector3.Transform(spot * tScale, tTurn);
        kissPosed = leaning.To(kisser, new(kissSpotWorld, normal == Vector3.Zero ? Vector3.Zero : Vector3.Transform(normal, tTurn), w, tilt, Legs: legs));
    }

    // ---- mouth to mouth, shared out by height (the "lips - height difference" simulation): where the two mouths meet is
    // looked for - a handful of heights between them as they stand, a little nearer one or the other - and the one that's
    // the least strain on the two bodies together taken. The shorter may go up on tiptoes, the taller down on bent knees
    // (or kneeling, a long way taller); each one's legs only if their own "crouch and kneel" is on. Worked out once for
    // where the two stand, on a copy of each one's pose.
    private readonly Dictionary<nint, int> kissLegTargets = ByAddress.Map<int>();   // (whose legs a kiss on them has - and the frame)
    private readonly Dictionary<nint, KissMeeting> kissShares = ByAddress.Map<KissMeeting>();

    internal int Count => kissWeight.Count;
    internal bool InPose(nint who) => kissWeight.ContainsKey(who);
    internal float? Weight(nint who) => kissWeight.TryGetValue(who, out var w) ? w : null;
    internal bool TakesLegs(nint who) => kissLegTargets.TryGetValue(who, out var frame) && frame >= renderFrame - 1;

    private readonly record struct KissShared(float Fx, float Height, float Slope, int Tiptoe, ReachState Mine, ReachState Theirs);

    private sealed class KissMeeting(Stances stances) {
        internal nint Target;
        internal int Frame, Made;
        internal bool Legs, TheirLegs, Shown, Searching;
        internal bool Ok { get; set; }
        internal float Blend;
        internal KissShared Found;

        internal readonly Stances.KissTrial A = new(stances), B = new(stances);
        internal Standing Mine, Theirs;
        internal Vector3 From, To;
        internal int Next, Count;
        internal float Shortfall, Least;
        internal KissShared Best;
        internal Vector3 Correction;
    }

    /// <summary>Their legs take part in a kiss on their lips: their own setting - yours for yourself, a pair's as sent;
    /// anyone else (an NPC): as you have it.</summary>
    private bool KissCrouchOf(nint actor) => !GposeNoCrouch && (
        holds.ActingNow.Self is { } me && me.Address == actor ? config.KissCrouch : remoteFor(actor) is { } remote ? remote.Kiss.KissCrouch : config.KissCrouch);

    /// <summary>(The GPose window's Grab & Kiss) the legs take them down to reach - off: nobody crouches or kneels there.</summary>
    internal bool GposeCrouch { get; private set; }
    internal void SetGposeCrouch(bool on) => GposeCrouch = on;
    internal bool GposeNoCrouch => !GposeCrouch && Client.IsGPosing;

    private readonly record struct Standing(Body Body, Rig Rig, MotionTransform Root, Vector3 Lips, float Height) {
        internal bool Same(in Standing other) => Body == other.Body && Rig == other.Rig && Root.Scale == other.Root.Scale &&
            Vector3.DistanceSquared(Root.Position, other.Root.Position) < .05f * .05f &&
            MathF.Abs(Quaternion.Dot(Root.Rotation, other.Root.Rotation)) > .999f;
    }

    private unsafe bool OnFeet(nint actor, in Standing previous, out Standing standing) {
        standing = default;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(actor, out var at, out var turn, out var scale) ||
           scene.InCarryPose(actor) || Seated(actor) || Mounted(actor) || crouching.Level(actor) > .001f) return false;
        var count = pose->Skeleton->Bones.Length;
        if(count is <= 0 or > 4096 || count > pose->ModelPose.Length || count > pose->LocalPose.Length ||
           count > pose->Skeleton->ParentIndices.Length || count > pose->Skeleton->ReferencePose.Length) return false;
        var body = HandBody(actor);
        var hara = BoneIndex(body, pose, "n_hara");
        if(hara < 0 || hara >= count) return false;
        // Look under last frame's kneel on a paused pose.
        var rest = RestTransform(pose, hara).At.Y;
        if(!(rest > .05f && StartOf(body, hara, pose->ModelPose[hara]).Translation.Y > .85f * rest)) return false;
        var root = new MotionTransform(at, turn, scale);
        if(previous.Body == body && previous.Rig == body.Rig && previous.Root == root) {
            standing = previous;
            return true;
        }
        var unit = KissUnit(body, pose, count);
        var head = BoneIndex(body, pose, "j_kao");
        if(head < 0 || head >= count || !(unit * scale.Y > .05f)) return false;
        var skull = RestTransform(pose, head);
        var lips = leaning.LipsOf(actor, pose, head, skull.Turn, unit);
        var height = at.Y + Vector3.Transform((skull.At + lips) * scale, turn).Y;
        standing = new(body, body.Rig!, root, lips, height);
        return float.IsFinite(height);
    }

    private KissMeeting KissShare(nint kisser, nint target, Vector3 mine, Vector3 theirs, bool legs) {
        if(!kissShares.TryGetValue(kisser, out var m)) {
            ByAddress.MakeRoom(kissShares, 64, kisser);
            kissShares[kisser] = m = new(stances);
        }
        var same = m.Target == target && m.Frame >= renderFrame - 30;
        if(!same || m.Frame < renderFrame - 1) m.Shown = false;
        var theirLegs = KissCrouchOf(target);
        // A no expires even at the same two roots. A yes is good only on the same two bodies.
        var keep = same && m.Legs == legs && m.TheirLegs == theirLegs;
        if(!keep || m.Searching || m.Ok || renderFrame - m.Made >= 20) {
            var start = Stopwatch.GetTimestamp();
            var reuse = keep && (m.Searching || m.Ok);
            if(!OnFeet(kisser, reuse ? m.Mine : default, out var a) || !OnFeet(target, reuse ? m.Theirs : default, out var b)) {
                m.Made = renderFrame;
                m.Searching = m.Ok = false;
            } else {
                if(!reuse || !m.Mine.Same(a) || !m.Theirs.Same(b)) {
                    m.Made = renderFrame;
                    m.Ok = false;
                    m.Searching = m.A.Take(kisser, a.Root, a.Lips, legs) && m.B.Take(target, b.Root, b.Lips, theirLegs);
                    m.Mine = a;
                    m.Theirs = b;
                    m.From = mine;
                    m.To = theirs;
                    m.Shortfall = m.Least = float.PositiveInfinity;
                    m.Next = 0;
                    m.Count = MathF.Abs(a.Height - b.Height) < .01f ? 3 : 21;
                }
                if(m.Searching) KissShareFind(m, start);
            }
        }
        m.Target = target;
        m.Legs = legs;
        m.TheirLegs = theirLegs;
        // Ease the point, faces and the other one's reach together when a later try works out.
        var step = Math.Clamp(lastDt, .001f, .1f) / .25f;
        m.Blend = !m.Shown ? (m.Ok ? 1f : 0f) : Math.Clamp(m.Blend + (m.Ok ? step : -step), 0f, 1f);
        m.Frame = renderFrame;
        return m;
    }

    // (once both have leant as far as they go, even if they couldn't reach. The height may be worked out several times in one kiss.)
    private bool KissLog(nint kisser, nint target) {
        if(!kissShares.TryGetValue(kisser, out var meeting) || meeting.Frame != renderFrame || meeting.Target != target) return false;
        if(!leaning.Mouth(kisser, out var mine) || !leaning.Mouth(target, out var theirs)) return false;
        OurText From(nint who) => new(bones.LipsClicked(who) != Vector3.Zero ? "clicked" : MeasuredAsk(who, false)?.Mouth != null ? "measured" :
            leaning.LipsNow(who) != null ? "lip bones" : "last or estimated");
        var gap = Vector3.Distance(mine, theirs) * 1000f;
        var found = meeting.Found;
        if(meeting.Ok) Log.Trace("kiss", $"lips shared ({From(kisser)}, {From(target)}), {gap:0.0} mm apart: met {found.Fx:0.0} across at {found.Height:0.00}; slope {found.Slope * 180f / MathF.PI:0}; tiptoes {found.Tiptoe}; legs {meeting.Legs}, {meeting.TheirLegs}");
        else Log.Trace("kiss", $"lips not shared ({From(kisser)}, {From(target)}), {gap:0.0} mm apart");
        return true;
    }

    private static void KissShareFind(KissMeeting m, long start) {
        var across = (m.To - m.From) with { Y = 0 };
        var gap = MathF.Max(across.Length(), .02f);
        var along = SafeNormal(across, Vector3.UnitZ);
        var difference = m.Mine.Height - m.Theirs.Height;
        var low = MathF.Min(m.Mine.Height, m.Theirs.Height);
        var tiptoe = difference < -.03f ? 1 : difference > .03f ? 2 : 0;
        var slope = Math.Clamp(.8f * MathF.Atan2(difference, gap), -32f * MathF.PI / 180f, 32f * MathF.PI / 180f);
        var faces = along * MathF.Cos(slope) - Vector3.UnitY * MathF.Sin(slope);
        var first = m.Next;
        while(m.Next < m.Count + 2) {
            var i = m.Next++;
            var fx = .3f + .2f * (i % 3);
            var height = low + MathF.Abs(difference) * (i / 3) / 6f;
            if(i >= m.Count) {
                // Both may be reaching up and falling short, even at equal heights. Try the middle
                // of where the two mouths actually got to, with the same slope.
                fx = Math.Clamp(m.Best.Fx - Vector3.Dot(m.Correction, along) / gap, .3f, .7f);
                height = m.Best.Height - m.Correction.Y;
                m.Correction = default;
            }
            var meet = Vector3.Lerp(m.From, m.To, fx) with { Y = height };
            var a = m.A.Try(meet, faces, tiptoe == 1, out var missA);
            var b = m.B.Try(meet, -faces, tiptoe == 2, out var missB);
            if(a.Found && b.Found) {
                // Where the mouths meet, take the least strain. Otherwise take the smallest gap.
                var shortfall = MathF.Max(0f, Vector3.Distance(missA, missB) - .02f);
                var cost = a.Cost + b.Cost;
                if(shortfall < m.Shortfall || shortfall == m.Shortfall && cost < m.Least) {
                    m.Shortfall = shortfall;
                    m.Least = cost;
                    m.Best = new(fx, height, slope, tiptoe, a.Next, b.Next);
                    m.Correction = (missA + missB) * .5f;
                }
            }

            if(m.Next >= m.Count && (!float.IsFinite(m.Least) || m.Correction.LengthSquared() < .001f * .001f)) break;
            // Allow one more point only if it should fit in this millisecond.
            var elapsed = Stopwatch.GetTimestamp() - start;
            if(m.Next < m.Count + 2 && elapsed + elapsed / (m.Next - first) >= Stopwatch.Frequency / 1000) return;
        }
        m.Searching = false;
        m.Made = renderFrame;
        m.Ok = float.IsFinite(m.Least);
        if(m.Ok) m.Found = m.Best;
    }
}

// The lean and the legs both leave a record, even when a mouth moved for something else.
internal sealed class KissBones(Settings config, ActorSettings actors, Action<nint, HashSet<int>> noteLowered) {
    private readonly HashSet<nint> kissDone = new();   // (whose bones a kiss - or its legs - changed this frame)
    internal IReadOnlySet<nint> Moved => kissDone;
    internal void MarkDone(nint who) => kissDone.Add(who);

    /// <summary>The bones as a kiss leaves them, noted for each one posed: what Customize+ &amp; co do to them after is
    /// measured against this next frame (Hands.cs) - left at what the hands noted earlier in the frame, all a kiss moved
    /// after that was taken for another plugin's doing and undone: the arms thrown about.</summary>
    internal void KissRecord() {
        if(kissDone.Count == 0) return;
        foreach(var who in kissDone) {
            if(!ObjectAlive(who)) continue;
            RecordPre(who);
            Follow(who);
        }
        kissDone.Clear();
    }

    /// <summary>Where they clicked their own lips, off where they are: theirs as sent, yours as set. Zero: they didn't.</summary>
    internal Vector3 LipsClicked(nint actor) => actors.Mine(actor) ? (config.LipsOffsetSet ? config.LipsOffset : Vector3.Zero) : actors.StyleOf(actor) is { Kiss.LipsOffset: { } theirs } ? theirs : Vector3.Zero;

    /// <summary>What's been turned and moved, kept track of (so it isn't added twice to a pose the game doesn't make
    /// again) - and the face's, the hair's, a hat's skeleton taken along with the head.</summary>
    internal unsafe void KissDone(nint actor, Body body, hkaPose* pose, int count, Dictionary<int, hkQsTransformf> before, HashSet<int> touched) {
        MarkDone(actor);
        BodyFor(actor).KissPosedFrame = renderFrame;
        noteLowered(actor, touched);
        foreach(var index in touched) {
            if(index < 0 || index >= count) continue;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            body.Last[index] = new Written { Valid = true, Base = before[index], Result = *bone };
        }
        MoveHungSkeletons(actor, pose, before);
    }
}
