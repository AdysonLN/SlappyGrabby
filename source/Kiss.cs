using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Kissing: like a grab, with the mouth for a hand. /slappy kiss turns it on and off; on, the grab key held and the
// left mouse button down on someone's skin puts your lips there - the back, the neck and the head lean in till the
// mouth's on the spot, the head turned to face the skin; held: it stays, the mouse moved: it follows; let go: back up.
//   - Only someone right by you (the body leans - it doesn't step).
//   - Not Lalafell, either side.
//   - Pairs see it (which spot: sent along - "ks"); on you, only from pairs whose touch you take.
public sealed partial class Plugin {
    internal bool kissMode;
    private (nint Actor, int Vertex)? kissMine;                 // (where your lips are wanted, right now)
    private Vector2 kissTilt, kissPressMouse;                   // (the head turned about on the spot, by where the mouse has gone since the click: degrees - side to side, up and down)
    private Vector2 kissPickMouse;
    private DateTime kissPickAt;

    private const float KissWithin = 2.2f;      // (metres between the two of you)

    // (the kisses' sounds: which lot - picked in the little window that's up while kissing's on; 0: none)
    internal static readonly (string Name, string Family, int Takes)[] KissPacks = { ("Regular", "kiss_regular", 7), ("Wet", "kiss_wet", 14), ("Suckles", "kiss_suckle", 22) };

    private void DrawKissWindow() {
        // (the target lip kiss key, held: the same as the window's button - kissing mode on or not; or the short kiss going)
        var lipKey = LipKissKeyHeld() || KissTimedHeld();
        if(!kissMode) { KissButton(lipKey); return; }
        var open = true;
        ImGui.SetNextWindowPos(ImGuiHelpers.MainViewport.Pos + new Vector2(60, 240) * UiScale, ImGuiCond.FirstUseEver);
        // (sized to what's in it - text and buttons keep Dalamud's size)
        if(ImGui.Begin("Kissing###GrabbySlappyKiss", ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoFocusOnAppearing)) {
            ImGui.PushItemWidth(ImGui.GetFontSize() * 16f);
            try {
                KissSoundChoice("w");
                if(UiToggle("Crouch and kneel##kisscrouch", ref config.KissCrouch)) Save();
                KissLipsButtons("w");
                ImGui.Separator();
                ImGui.Button("Kiss their lips (hold)##kisslips");
                KissButton(ImGui.IsItemActive() || lipKey);
            } finally { ImGui.PopItemWidth(); }
        }
        else KissButton(lipKey);
        ImGui.End();
        if(!open) KissCommand();
    }

    private bool kissByButton;
    /// <summary>Which kiss sounds: a choice each (picked: heard once).</summary>
    internal void KissSoundChoice(string id) {
        var now = Math.Clamp(config.KissSounds, 0, KissPacks.Length);
        var picked = now;
        for(var i = 0; i < KissPacks.Length; i++) if(ImGui.RadioButton($"{KissPacks[i].Name}##kisssounds{id}", now == i + 1)) picked = i + 1;
        if(ImGui.RadioButton($"No sound##kisssounds{id}", now == 0)) picked = 0;
        if(picked == config.KissSounds) return;
        config.KissSounds = picked;
        Save();
        if(picked > 0) soundPlayer.PlayOf(KissPacks[picked - 1].Family, KissPacks[picked - 1].Takes);   // (what it sounds like)
    }

    /// <summary>Set my lips (and its reset). True: picking just started (a popup it's in should close).</summary>
    internal bool KissLipsButtons(string id) {
        var started = false;
        if(ImGui.Button(lipsPicking ? $"Click your lips...##lipsset{id}" : $"Set my lips##lipsset{id}")) { lipsPicking = !lipsPicking; started = lipsPicking; }
        if(ImGui.IsItemHovered()) PluginTip.Show(null, "If kisses miss, select the center of your lips on your character.", ("Set lip position", "LMB"));
        if(config.LipsOffsetSet) {
            ImGui.SameLine();
            if(ImGui.Button($"Reset##lipsreset{id}")) { config.LipsOffsetSet = false; config.LipsOffset = Vector3.Zero; Save(); }
        }
        return started;
    }

    private bool lipKissKeyWas, lipKissOn;   // (the target lip kiss key set to toggle: pressed once on, once off)

    /// <summary>The target lip kiss key: held - or, set to toggle, pressed once on and once off.</summary>
    private bool LipKissKeyHeld() {
        var down = CapturingKey == 0 && config.LipKissKey != 0 && config.Enabled && ComboDown(config.LipKissKey);
        var pressed = down && !lipKissKeyWas;
        lipKissKeyWas = down;
        if(!config.LipKissToggle || !config.Enabled) { lipKissOn = false; return down; }
        if(pressed) lipKissOn = !lipKissOn;
        // (the kiss ended some other way - they're gone, GPose's let go: the toggle's off too)
        else if(lipKissOn && kissByButton && kissMine == null) lipKissOn = false;
        return lipKissOn;
    }

    // (the kiss key set to toggle: a kiss stays after the mouse lets go - the key pressed again ends it)
    private bool kissKeyWas;
    private bool KissLockOn => handLock || (config.KissToggle && config.KissKey != 0);

    private void KissKeyPress(bool down) {
        if(down && !kissKeyWas && config.KissToggle && kissLocked) { kissMine = null; kissLocked = false; kissTilt = default; }
        kissKeyWas = down;
    }

    // (/slappy kiss target: a short kiss on your target - from when it lands (a pair saying yes first, unless they always
    // allow you), a couple of seconds, then over)
    internal nint kissTimedOn;
    private DateTime kissTimedWait, kissTimedEnd;
    private bool kissTimedSaid;   // ("asking..." said: only once the lips haven't met for a moment - a pair who always allows you isn't asked)
    private const double KissTimedSeconds = 2.5, KissTimedAsk = 15;

    internal static Dalamud.Game.ClientState.Objects.Types.IGameObject? FindObjectAt(nint address) {
        foreach(var obj in Objects) if(obj.Address == address) return obj;
        return null;
    }

    internal void KissTargetCommand() {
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
            if(RemoteFor(kissTimedOn) != null) Say($"[Slappy & Grabby] asking {NameOf(kissTimedOn)} for a kiss...");
        }
        return true;
    }

    /// <summary>Someone you may kiss: right by you, not a Lalafell; a player only if they're your pair.</summary>
    private bool KissAllowed(Dalamud.Game.ClientState.Objects.Types.IGameObject obj, Dalamud.Game.ClientState.Objects.Types.IGameObject self) {
        if(obj.Address == self.Address || companions.HiddenForClone(obj.Address)) return false;
        if(IsMinion(obj.Address)) return Vector3.Distance(self.Position, obj.Position) <= KissWithin;   // (a minion: its head kissed - Pet.cs)
        if(!Allowed(obj) || DrawnLalafell(obj.Address)) return false;
        // (said no to your kiss: nothing of theirs to kiss at all, for a while)
        if(RemoteFor(obj.Address) is { } said && kissNoFrom.TryGetValue(said.Uid, out var noTill) && noTill > DateTime.UtcNow) return false;
        // (an actor of yours kissing: you yourself, and your other actors - never a pair: there's nobody to ask for it)
        if(Acting.Current?.Actor != null) {
            if(obj.Address != Objects.LocalPlayer?.Address && !LocalOne(obj.Address)) return false;
            return Vector3.Distance(self.Position, obj.Position) <= KissWithin;
        }
        if(obj is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter && !IsPair(obj.Address) && !StrangersTest && !LocalOne(obj.Address)) return false;
        return Vector3.Distance(self.Position, obj.Position) <= KissWithin;
    }

    /// <summary>The window's button, held: your target's lips (nobody targeted: whoever's nearest) - let go: over.</summary>
    private void KissButton(bool held) {
        if(!held || Objects.LocalPlayer is not { } self || SelfLalafell) {
            if(kissByButton) { kissByButton = false; kissMine = null; kissTilt = default; }
            lipKissOn = false;
            return;
        }
        if(kissByButton && kissMine is { } on && ObjectAlive(on.Actor)) {
            // (the mouse moved about with the button held: the head turns on their lips - as on a spot of skin)
            var moved = (ImGui.GetMousePos() - kissPressMouse) / (4f * UiScale);
            kissTilt = new Vector2(Math.Clamp(moved.X, -24f, 24f), 0f);   // (side to side only - no nodding)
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
        kissMine = (whom, KissLipsVertex);
        kissTilt = default;
        kissPressMouse = ImGui.GetMousePos();
        kissByButton = true;
    }

    internal void KissCommand() {
        kissMode = !kissMode;
        kissMine = null;
        kissByButton = false;
        kissLocked = kissHeldDown = false;
        Say(kissMode
            ? $"[Slappy & Grabby] kissing on: hold {ComboLabel(config.GroupKey)} and the left mouse button on someone right by you (the middle button slides; {ComboLabel(config.Key)} still grabs). /slappy kiss again: off."
            : "[Slappy & Grabby] kissing off.");
    }

    /// <summary>The grab key's held, kissing on: the mouse held down on someone's skin - your lips go there.</summary>
    private bool kissHeldDown, kissLocked;   // (the mouse is down on it now; kept on by the hand lock after the mouse let go)

    private void UpdateKissInput(Acting acting, bool held) {
        if(kissByButton) return;   // (the window's button is held: the lips are on theirs)
        // (the hand lock - its key: the lips stay where they are, mouse or not, till it's pressed again; the kiss key set
        // to toggle: the same, till the kiss key's pressed again)
        if(!KissLockOn) { if(kissLocked && !kissHeldDown) { kissMine = null; kissTilt = default; } kissLocked = false; }
        // (Actor Controls: the lips are the actor's - whoever's near it, you too)
        if(!held || (acting.Actor ?? Objects.LocalPlayer) is not { } self || !CameraPosition(out var camera)) {
            kissHeldDown = false;
            if(KissLockOn && kissMine != null) kissLocked = true; else { kissMine = null; kissTilt = default; }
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
        if(!open) { ImGui.End(); kissHeldDown = false; if(!KissLockOn) kissMine = null; return; }
        var mouse = ImGui.GetMousePos();
        var over = ImGui.IsWindowHovered();
        // (the right button, the hand lock on: the kiss is let go of)
        if(over && handButtonClicked[1] && (KissLockOn || kissLocked)) { kissMine = null; kissLocked = false; kissTilt = default; }
        // the left button: down on a spot, the lips go there and stay; the middle one: they follow the mouse over the skin
        var left = handButton[0] && (kissHeldDown || over);
        var slide = slideDown && (kissHeldDown || over);
        var down = left || slide;
        var pressed = down && !kissHeldDown;
        if(!down) {
            if(kissHeldDown && KissLockOn && kissMine != null) kissLocked = true;
            else if(!kissLocked) { kissMine = null; kissTilt = default; }
        } else {
            var now = DateTime.UtcNow;
            // (picked once, as the left button goes down - then the lips stay on that spot till it's let go, wherever the
            // mouse goes; the middle button: picked again as the mouse moves, some 12 times a second)
            var again = slide ? (now - kissPickAt).TotalSeconds > 0.08 && (pressed || Vector2.Distance(mouse, kissPickMouse) >= 2f)
                              : pressed || (kissMine == null && (now - kissPickAt).TotalSeconds > 0.05);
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
                if(lipsOf != 0) { kissMine = (lipsOf, KissLipsVertex); kissPressMouse = mouse; kissLocked = false; }
                else if(actors.Count > 0) {
                    pickNoHair = true;
                    bool picked;
                    nint actor;
                    int vertex;
                    try { picked = MeshPick(mouse, camera, actors, out actor, out _, out _, out vertex, out _); }
                    finally { pickNoHair = false; }
                    if(picked && vertex >= 0 && actor != self.Address) {
                        if(!slide || pressed || kissMine == null) kissPressMouse = mouse;
                        kissMine = (actor, vertex);
                        kissLocked = false;
                    }
                }
            }
        }
        kissHeldDown = down;
        // (the mouse moved about with the left button still down: the head turns on the spot - 4 pixels a degree; sliding: not)
        if(kissMine != null && left && !slide) {
            var moved = (mouse - kissPressMouse) / (4f * UiScale);
            kissTilt = new Vector2(Math.Clamp(moved.X, -24f, 24f), 0f);   // (side to side only - no nodding)
        }
        var draw = ImGui.GetWindowDrawList();
        draw.AddCircle(mouse, 7f * UiScale, kissMine != null ? 0xFFB469FFu : 0x80FFFFFFu, 24, 2f);
        ImGui.End();
    }

    /// <summary>Your lips on someone now (held, locked, or the short kiss): whom.</summary>
    internal bool KissingNow(out nint whom) {
        whom = kissMine?.Actor ?? kissTimedOn;
        return whom != 0;
    }

    /// <summary>The main window's x on the kiss: it's over.</summary>
    internal void EndKissFromUi() {
        kissMine = null; kissLocked = false; kissByButton = false; kissTilt = default; kissTimedOn = 0; lipKissOn = false;
    }

    /// <summary>Every frame (UI): who kisses whom where - you, and your pairs.</summary>
    private const float KissShownWithin = 16f;   // (others' kisses: shown this far from the camera, m)

    private void UpdateKiss() {
        DrawKissWindow();
        if(Objects.LocalPlayer is not { } self || !config.Enabled || InPvPMatch) {
            kissMine = null;
            scene.Publish(Kisses.None);
            return;
        }
        if(kissMine is { } gone && !ObjectAlive(gone.Actor)) kissMine = null;
        if(kissMine is { } asleep && (PassedOut.Is(asleep.Actor) || PassedOut.Is(self.Address))) EndKissFromUi();   // (passed out: nobody's kissed)
        if(kissMode || scene.Kisses.Count > 0) heldFaces.All();   // (the pucker: looked up once - Expressions.cs)
        List<KissLink>? all = null;
        var mine = MyIdent();
        var asking = string.Empty;
        var now = DateTime.UtcNow;
        var kisser = SelfActor()?.Address ?? self.Address;   // (GPose: your GPose copy - or your GPose target: GPose.cs)
        if(kissMine is { } mineNow && !LalaGuard(mineNow.Actor) && !DrawnLalafell(kisser)) {
            // (a pair: only once they've said yes - asked on their side as your lips go for them; said no: off, and not
            // tried again for a while. An NPC, your test copy: nobody to ask)
            if(RemoteFor(mineNow.Actor) is not { } theirs) {
                // (a player you've heard nothing of yet, or nothing any more: not a yes either)
                if(!IsPlayer(mineNow.Actor) || LocalOne(mineNow.Actor) || StrangersTest || Client.IsGPosing) (all ??= new()).Add(new(kisser, mineNow.Actor, mineNow.Vertex, kissTilt, KissHow));
            } else if(theirs.KissDenies.Contains(mine)) {
                kissNoFrom[theirs.Uid] = now.AddSeconds(20);
                kissMine = null; kissLocked = false; kissByButton = false; kissTilt = default; kissTimedOn = 0; lipKissOn = false;
                Say($"[Slappy & Grabby] {NameOf(mineNow.Actor)} said no to the kiss.");
            } else if(theirs.KissAccepts.Contains(mine)) (all ??= new()).Add(new(kisser, mineNow.Actor, mineNow.Vertex, kissTilt, KissHow));
        }
        // (your actors' own kisses - Actor Hands: on you, on each other, on anyone who isn't a pair; your screen only)
        foreach(var a in actorsShown) {
            if(a.KissMine is not { } theirKiss) continue;
            if(!ObjectAlive(a.Address) || !ObjectAlive(theirKiss.Actor) || theirKiss.Actor == a.Address) { a.KissMine = null; a.KissLocked = false; continue; }
            if(RemoteFor(theirKiss.Actor) != null || DrawnLalafell(a.Address) || DrawnLalafell(theirKiss.Actor)) continue;
            (all ??= new()).Add(new(a.Address, theirKiss.Actor, theirKiss.Vertex, a.KissTilt, KissHow));
        }
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || remote.KissTo.Length == 0 || (remote.KissVertex < 0 && remote.KissVertex != KissLipsVertex) || DrawnLalafell(remote.Owner)) continue;
            nint whom;
            if(remote.KissTo == mine) {
                if(SelfLalafell || KissOff(remote.Uid) || PassedOut.Is(self.Address)) continue;
                // (asked first - unless they're one you always allow, or you said yes a little while ago)
                if(!KissAccepted(remote.Uid)) {
                    if(!(kissDenied.TryGetValue(remote.Uid, out var until) && until > now) && (asking.Length == 0 || remote.Uid == kissAsking)) asking = remote.Uid;   // (the one already asked about stays)
                    continue;
                }
                if(kissOnce.ContainsKey(remote.Uid)) kissOnce[remote.Uid] = now.AddMinutes(10);   // (a "once": good for as long as the kisses keep coming)
                whom = self.Address;
            } else {
                if(!byIdent.TryGetValue(remote.KissTo, out whom) || whom == 0 || whom == remote.Owner || DrawnLalafell(whom)) continue;
                // (someone else kissed: only if that one's said yes - a pair of yours; anyone else: not known, not shown)
                if(RemoteFor(whom) is not { } other || PassedOut.Is(whom) || IdentOf(remote.Owner) is not { Length: > 0 } from || !other.KissAccepts.Contains(from)) continue;
            }
            // (both far off - past 16 m from the camera, not you nor anyone near you: not shown, eased off)
            if(whom != self.Address && FarFromCamera(remote.Owner, KissShownWithin) && FarFromCamera(whom, KissShownWithin)) continue;
            (all ??= new()).Add(new(remote.Owner, whom, remote.KissVertex, remote.KissTilt, remote.KissSounds));
        }
        // (the question stays up a little after their lips have gone - a quick peck is still asked about)
        if(asking.Length > 0) { kissAsking = asking; kissAskTill = now.AddSeconds(15); }
        else if(kissAsking.Length > 0 && (now > kissAskTill || KissAccepted(kissAsking))) kissAsking = string.Empty;
        // (the short kiss: its seconds counted from when the lips meet)
        if(kissTimedOn != 0 && kissTimedEnd == DateTime.MaxValue && all != null && all.Exists(k => k.Kisser == kisser && k.Target == kissTimedOn))
            kissTimedEnd = now.AddSeconds(KissTimedSeconds);
        scene.Publish(Kisses.Of(scene.Kisses, all));
    }

    // ---- being kissed by a pair: only once it's agreed - like being carried or leashed. Always (their Kiss tick), once
    // (good while the kisses keep coming - ten minutes after the last), or no (not asked again for 20 seconds; on their
    // side kissing you doesn't work at all meanwhile). Sent: whose kisses you take ("kyk") and whose you've refused ("kyn").
    private readonly Dictionary<string, DateTime> kissOnce = new(), kissDenied = new(), kissNoFrom = new();
    private string kissAsking = string.Empty;
    private DateTime kissAskTill;

    private bool KissWhitelisted(string uid) => ConsentFor(uid, static p => p.KissOk, static a => a.KissOk, config.DefKissOk);
    /// <summary>Their Touch off: no kiss either, and nobody's asked - unless you've ticked their kisses all the same.</summary>
    private bool KissOff(string uid) => !PairTouchAllowed(uid) && !KissWhitelisted(uid);
    private bool KissAccepted(string uid) => !PassedOut.Me && !(kissDenied.TryGetValue(uid, out var until) && until > DateTime.UtcNow) &&
        (KissWhitelisted(uid) || (kissOnce.TryGetValue(uid, out var good) && good > DateTime.UtcNow));

    private void DrawKissPrompt() {
        if(!remotes.TryGetValue(kissAsking, out var remote) || remote.Owner == 0) return;
        var name = NameOf(remote.Owner);
        if(PassedOut.Me || config.AutoDenyKiss && !config.DefKissOk) { kissDenied[kissAsking] = DateTime.UtcNow.AddSeconds(20); kissAsking = string.Empty; return; }
        var message = "wants to kiss you.";
        var answer = ConsentPrompt("kiss", remote, name, message);
        if(answer == ConsentChoice.Always) {
            if(config.SyncPairs.Find(p => p.Uid == kissAsking) is { } pair) pair.KissOk = true;
            else if(AutoPrefMakeForUid(kissAsking, name) is { } auto) { auto.KissOk = true; auto.Own |= OwnKiss; }
            else kissOnce[kissAsking] = DateTime.UtcNow.AddMinutes(10);
            Save();
            kissAsking = string.Empty;
        }
        if(answer == ConsentChoice.Once) { kissOnce[kissAsking] = DateTime.UtcNow.AddMinutes(10); kissAsking = string.Empty; }
        if(answer == ConsentChoice.Deny) { kissDenied[kissAsking] = DateTime.UtcNow.AddSeconds(20); kissAsking = string.Empty; }
    }

    /// <summary>Added to your state: of the pairs whose lips are going for you now - whose kiss you take, whose you've refused.</summary>
    private string KissConsentState() {
        var mine = MyIdent();
        var now = DateTime.UtcNow;
        List<string>? yes = null, no = null;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || remote.KissTo != mine || mine.Length == 0 || IdentOf(remote.Owner) is not { Length: > 0 } ident) continue;
            if(KissAccepted(remote.Uid) && !KissOff(remote.Uid) && !SelfLalafell) (yes ??= new()).Add(ident);
            else if(KissOff(remote.Uid) || PassedOut.Me || kissDenied.TryGetValue(remote.Uid, out var until) && until > now) (no ??= new()).Add(ident);
        }
        var text = string.Empty;
        if(yes != null) text += ",\"kyk\":[" + string.Join(',', yes.ConvertAll(i => $"\"{i}\"")) + "]";
        if(no != null) text += ",\"kyn\":[" + string.Join(',', no.ConvertAll(i => $"\"{i}\"")) + "]";
        return text;
    }

    // (how you kiss, as one number: which sounds (0: none) - and 16 on top: no crouching or kneeling for it)
    private int KissHow => Math.Clamp(config.KissSounds, 0, KissPacks.Length) | (config.KissCrouch ? 0 : 16);

    private string KissState() =>
        (kissMine is { } k && IdentOf(k.Actor) is { Length: > 0 } ident ? $",\"ks\":[\"{ident}\",{k.Vertex},{(int)MathF.Round(kissTilt.X)},{(int)MathF.Round(kissTilt.Y)},{KissHow}]" : string.Empty) + KissConsentState();

    private void ReceiveKiss(RemotePlayer remote, JsonElement d) {
        remote.KissTo = string.Empty;
        remote.KissVertex = -1;
        remote.KissTilt = default;
        remote.KissSounds = 0;
        remote.KissAccepts.Clear();
        remote.KissDenies.Clear();
        foreach(var (key, into) in new[] { ("kyk", remote.KissAccepts), ("kyn", remote.KissDenies) })
            if(d.TryGetProperty(key, out var list) && list.ValueKind == JsonValueKind.Array)
                foreach(var one in list.EnumerateArray())
                    if(one.ValueKind == JsonValueKind.String && one.GetString() is { Length: > 0 and <= 96 } who && into.Count < 8) into.Add(who);
        if(d.TryGetProperty("ks", out var ks) && ks.ValueKind == JsonValueKind.Array && ks.GetArrayLength() is 2 or 4 or 5 &&
           ks[0].ValueKind == JsonValueKind.String && ks[0].GetString() is { Length: > 0 and <= 96 } to &&
           ks[1].ValueKind == JsonValueKind.Number && ks[1].NumInt32(out var vertex) && (vertex >= 0 || vertex == KissLipsVertex) && vertex < 1000000) {
            remote.KissTo = to;
            remote.KissVertex = vertex;
            if(ks.GetArrayLength() == 5 && ks[4].ValueKind == JsonValueKind.Number && ks[4].NumInt32(out var sounds)) remote.KissSounds = Math.Clamp(sounds & 15, 0, KissPacks.Length) | (sounds & 16);
            if(ks.GetArrayLength() >= 4 && ks[2].NumSingle(out var tx) && ks[3].NumSingle(out var ty) && float.IsFinite(tx) && float.IsFinite(ty))
                remote.KissTilt = new Vector2(Math.Clamp(tx, -24f, 24f), Math.Clamp(ty, -15f, 15f));
        }
    }

    // ---------------------------------------------------------------- the bone update

    private const int KissHeldPack = 1;   // (the wet ones: heard while a kiss is held)
    internal readonly Dictionary<nint, float> kissWeight = ByAddress.Map<float>();                        // (how far into it each one is: eased in and out)
    private readonly Dictionary<nint, (bool On, double At, Vector2 Tilt)> kissSound = ByAddress.Map<(bool On, double At, Vector2 Tilt)>();   // (each one's kisses heard: the last one - when, and how the head was turned)
    private Vector3 kissSpotWorld;   // (KissPose: where the spot was, the last one posed - and whether it was)
    private bool kissPosed;
    private readonly Dictionary<nint, (nint Target, int Vertex, Vector2 Tilt, Vector2 Shown, int Sounds)> kissLast = ByAddress.Map<(nint Target, int Vertex, Vector2 Tilt, Vector2 Shown, int Sounds)>();     // (...and where - still, while easing out)
    private readonly HashSet<nint> kissSeen = new();
    private readonly List<nint> kissScratch = new();
    private readonly Dictionary<int, hkQsTransformf> kissBefore = new();
    private readonly HashSet<int> kissTouched = new();

    private unsafe void ApplyKiss() {
        var pairs = scene.Kisses;
        if(pairs.Count == 0 && kissWeight.Count == 0) { KissAfter(); return; }
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        kissSeen.Clear();
        foreach(var k in pairs) {
            if(!kissSeen.Add(k.Kisser)) continue;
            // (the turning about: glided to)
            var shown = kissLast.TryGetValue(k.Kisser, out var was) && was.Target == k.Target ? was.Shown : default;
            shown += (k.Tilt - shown) * (1 - MathF.Exp(-dt * 10f));
            kissLast[k.Kisser] = (k.Target, k.Vertex, k.Tilt, shown, k.Sounds);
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
                var held = clock.Elapsed.TotalSeconds;
                if(kissPosed && !heard.On && kissWeight[who] >= 0.9f) {
                    kissSound[who] = (true, held, default);
                    // (a kiss that landed: counted - yours given, or one on you)
                    if(SelfActor() is { } me) {
                        if(who == me.Address) Count(ref config.StatKissesGiven);
                        else if(to.Target == me.Address) Count(ref config.StatKissesTaken);
                    }
                }
                // (held on: a wet one every second - whatever's picked for the one as the lips come off; no sound picked: none)
                else if(kissPosed && heard.On && held - heard.At >= 1.0 && (to.Sounds & 15) > 0) {
                    kissSound[who] = (true, held, default);
                    soundPlayer.PlayOf(KissPacks[KissHeldPack].Family, KissPacks[KissHeldPack].Takes, kissSpotWorld, 0.8f, who);
                }
                continue;
            }
            if(!heard.On) continue;
            kissSound.Remove(who);
            if(kissPosed && (to.Sounds & 15) > 0 && (to.Sounds & 15) <= KissPacks.Length) {
                var pack = KissPacks[(to.Sounds & 15) - 1];
                soundPlayer.PlayOf(pack.Family, pack.Takes, kissSpotWorld, 0.9f, who);
            }
        }
        HeadTrace("kiss");
        KissAfter();
    }

    /// <summary>After the kisses (or none): the DPS mouth's own leans - bobbing, licking: as a kiss's, all that comes after
    /// a kiss goes for them too.</summary>
    private void KissAfter() {
        using(Time("kiss: oral")) ApplyOral();
        HeadTrace("oral");
        using(Time("kiss: crouch")) CrouchAfterKisses();
        HeadTrace("crouch");
        using(Time("kiss: tits")) ApplyTits();   // (after the crouch: its bob on top of it - the crouch would set the back and head again)
        HeadTrace("tits");
        using(Time("kiss: stances held")) { HandsBowsLeft(); KissStancesHold(); }
        HeadTrace("legs");
        using(Time("kiss: phones after")) ApplyPhonesLate();
        using(Time("kiss: hands after")) {
            if(kissDone.Count > 0 && scene.Carries.Count > 0) {
                using var lent = Spare.Set(out HashSet<nint> changed);
                try { carryPoser.HandsAfterKiss(kissDone, changed); }
                finally { foreach(var who in changed) kissDone.Add(who); }   // (keep the ones done even if a later pair failed)
            }
            HandsAfterKiss();
        }
        HeadTrace("hands-after");
        using(Time("kiss: record")) KissRecord();
    }

    private readonly HashSet<nint> kissDone = new();   // (whose bones a kiss - or its legs - changed this frame)

    /// <summary>The bones as a kiss leaves them, noted for each one posed: what Customize+ &amp; co do to them after is
    /// measured against this next frame (Hands.cs) - left at what the hands noted earlier in the frame, all a kiss moved
    /// after that was taken for another plugin's doing and undone: the arms thrown about.</summary>
    private void KissRecord() {
        if(kissDone.Count == 0) return;
        foreach(var who in kissDone) {
            if(!ObjectAlive(who)) continue;
            RecordPre(who);
            Follow(who);
        }
        kissDone.Clear();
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
            if(KissShare(kisser, target, mine, theirs, legs && crouching.Level(kisser) <= 0.001f && !Seated(kisser), out var share)) {
                var across = new Vector3(theirs.X - mine.X, 0f, theirs.Z - mine.Z);
                var gap = across.Length();
                var along = gap > 1e-4f ? across / gap : Vector3.UnitZ;
                var met = new Vector3(mine.X, 0f, mine.Z) + along * (gap * share.Fx) + Vector3.UnitY * (share.Low + (share.High - share.Low) * share.Fy);
                float cos = MathF.Cos(share.Slope), sin = MathF.Sin(share.Slope);   // (the slope: above 0, you're the taller - you look down, they look up)
                kissSpotWorld = met;
                var shared = leaning.To(kisser, new(met, -(along * cos - Vector3.UnitY * sin), w, tilt + tipped, Legs: legs, Tiptoe: share.Tiptoe == 1));
                if(shared) {
                    if(share.TheirLegs) { ByAddress.MakeRoom(kissLegTargets, 64, target); kissLegTargets[target] = renderFrame; }
                    leaning.To(target, new(met, -(-along * cos + Vector3.UnitY * sin), w, tipped + tilt, Legs: share.TheirLegs, Tiptoe: share.Tiptoe == 2));
                }
                kissPosed = shared;
                return;
            }
            var meet = theirs + apart * 0.3f;
            var toMe = Vector3.Normalize(apart);
            kissSpotWorld = meet;
            var leant = leaning.To(kisser, new(meet, toMe, w, tilt + tipped, Legs: legs));
            if(leant) leaning.To(target, new(meet, -toMe, w, tipped + tilt, Amount: 0.6f));   // (their head turns about as yours does: each to their own side - the two stay fitted together)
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
    // where the two stand; side on, on each body's own lengths.
    private readonly Dictionary<nint, int> kissLegTargets = ByAddress.Map<int>();   // (whose legs a kiss on them has - and the frame)
    private readonly Dictionary<nint, (nint Target, Vector3 Mine, Vector3 Theirs, int Frame, bool Legs, bool Ok, KissShared Found, int Made)> kissShares = ByAddress.Map<(nint Target, Vector3 Mine, Vector3 Theirs, int Frame, bool Legs, bool Ok, KissShared Found, int Made)>();

    internal struct KissShared {
        public float Fx, Fy, Low, High, Slope;   // (how far across from your mouth to theirs; how far up from the lower mouth to the higher - world heights)
        public int Tiptoe;                       // (1: you're the shorter - 2: they are)
        public bool TheirLegs;
    }

    /// <summary>Their legs take part in a kiss on their lips: their own setting - yours for yourself, a pair's as sent;
    /// anyone else (an NPC): as you have it.</summary>
    private bool KissCrouchOf(nint actor) => !GposeNoCrouch && (
        SelfActor() is { } me && me.Address == actor ? config.KissCrouch : RemoteFor(actor) is { } remote ? remote.KissCrouch : config.KissCrouch);

    /// <summary>(The GPose window's Grab & Kiss) the legs take them down to reach - off: nobody crouches or kneels there.</summary>
    internal bool gposeCrouch;
    private bool GposeNoCrouch => !gposeCrouch && Client.IsGPosing;

    private unsafe bool KissSideOf(nint actor, out KissSide b, out float size, out Vector3 rootAt, out bool upright) {
        b = default; size = 0f; rootAt = default; upright = false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(actor, out rootAt, out _, out var rootScale)) return false;
        var body = HandBody(actor);
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        int hara = BoneIndex(body, pose, "n_hara"), back1 = BoneIndex(body, pose, "j_sebo_b"), back2 = BoneIndex(body, pose, "j_sebo_c"), neck = BoneIndex(body, pose, "j_kubi"),
            head = BoneIndex(body, pose, "j_kao"), thigh = BoneIndex(body, pose, "j_asi_a_l"), knee = BoneIndex(body, pose, "j_asi_b_l"), ankle = BoneIndex(body, pose, "j_asi_d_l");
        if(count <= 0 || count > 4096) return false;
        Span<int> joints = stackalloc int[] { hara, back1, back2, neck, head, thigh, knee, ankle };
        foreach(var index in joints) if(index < 0 || index >= count) return false;
        var unit = KissUnit(body, pose, count);
        if(unit <= 0f) return false;
        var lips = leaning.LipsOf(actor, pose, head, RestTransform(pose, head).Turn, unit);
        b = new KissSide { Hara = KissFlat(pose, unit, hara), Hip = KissFlat(pose, unit, thigh), Knee = KissFlat(pose, unit, knee), Ankle = KissFlat(pose, unit, ankle) };
        b.S0 = KissFlat(pose, unit, back1) - b.Hara; b.S1 = KissFlat(pose, unit, back2) - KissFlat(pose, unit, back1); b.S2 = KissFlat(pose, unit, neck) - KissFlat(pose, unit, back2);
        b.S3 = KissFlat(pose, unit, head) - KissFlat(pose, unit, neck); b.S4 = new Vector2(lips.Z, lips.Y) / unit;
        b.Thigh = Vector2.Distance(b.Hip, b.Knee); b.Shin = Vector2.Distance(b.Knee, b.Ankle);
        if(b.Thigh < 0.05f || b.Shin < 0.05f || !float.IsFinite(b.Thigh) || !float.IsFinite(b.Shin)) return false;
        size = unit * rootScale.Y;
        // (on their feet: the hips about as high as they are at rest - as the game has them, whatever's been posed on top;
        // sat down, lying, riding: not something to share out by height)
        var hips = BoneAt(pose, hara, hkaPose.PropagateOrNot.DontPropagate);
        var rest = RestTransform(pose, hara).At.Y;
        upright = hips != null && rest > 0.05f && StartOf(body, hara, *hips).Translation.Y > 0.85f * rest;
        return size > 0.05f && float.IsFinite(size);
    }

    private unsafe bool KissShare(nint kisser, nint target, Vector3 mine, Vector3 theirs, bool legs, out KissShared found) {
        found = default;
        ByAddress.MakeRoom(kissShares, 64, kisser);
        // (kept while the two stand where they stood: mouths move as they lean in - where they stand doesn't)
        if(kissShares.TryGetValue(kisser, out var had) && had.Target == target && had.Legs == legs && had.Frame >= renderFrame - 30 &&
           (!had.Ok || had.Found.TheirLegs == (KissCrouchOf(target) && crouching.Level(target) <= 0.001f && !Seated(target) && !scene.InCarryPose(target))) &&
           Root(kisser, out var atNow, out _, out _) && Root(target, out var theirNow, out _, out _) &&
           // (one of them on the move: not worked out all over again every frame - a few times a second at most)
           ((Vector3.Distance(atNow, had.Mine) < 0.05f && Vector3.Distance(theirNow, had.Theirs) < 0.05f) || renderFrame - had.Made < 20)) {
            kissShares[kisser] = had with { Frame = renderFrame };
            found = had.Found;
            return had.Ok;
        }
        var ok = KissShareFind(kisser, target, mine, theirs, legs, out found, out var mineAt, out var theirsAt);
        kissShares[kisser] = (target, mineAt, theirsAt, renderFrame, legs, ok, found, renderFrame);
        if(ok) Log.Trace("kiss", $"lips shared: met {found.Fx:0.0} across, {found.Fy:0.00} up between {found.Low:0.00} and {found.High:0.00}; slope {found.Slope * 180f / MathF.PI:0}; tiptoes {found.Tiptoe}; their legs {found.TheirLegs}");
        else if(had.Target != target || had.Ok) Log.Trace("kiss", "lips not shared (one of the two isn't standing): as before");
        return ok;
    }

    private unsafe bool KissShareFind(nint kisser, nint target, Vector3 mine, Vector3 theirs, bool legs, out KissShared found, out Vector3 mineAt, out Vector3 theirsAt) {
        found = default; theirsAt = default; mineAt = default;
        // (carried, or carrying: their bodies aren't where they stand - nothing to share out by height; as before)
        if(scene.InCarryPose(kisser) || scene.InCarryPose(target)) return false;
        if(!KissSideOf(kisser, out var a, out var sizeA, out mineAt, out var uprightA) || !KissSideOf(target, out var b, out var sizeB, out theirsAt, out var uprightB)) return false;
        if(!uprightA || !uprightB) return false;
        var theirLegs = KissCrouchOf(target) && crouching.Level(target) <= 0.001f && !Seated(target) && !scene.InCarryPose(target);
        // side on: you at 0 looking along +x; they stand facing you, their mouth as far off as the two mouths are now
        Vector2 lipsA = a.Hara + a.S0 + a.S1 + a.S2 + a.S3 + a.S4, lipsB = b.Hara + b.S0 + b.S1 + b.S2 + b.S3 + b.S4;
        var gap = MathF.Max(new Vector2(theirs.X - mine.X, theirs.Z - mine.Z).Length(), 0.02f);
        float mouthA = lipsA.X * sizeA, mouthB = mouthA + gap, standB = mouthB + lipsB.X * sizeB, floorB = theirsAt.Y - mineAt.Y;
        float highA = lipsA.Y * sizeA, highB = floorB + lipsB.Y * sizeB;
        float low = MathF.Min(highA, highB), high = MathF.Max(highA, highB);
        bool tallerA = highA > highB + 0.03f, tallerB = highB > highA + 0.03f;
        var slope = Math.Clamp(0.8f * MathF.Atan2(highA - highB, gap), -32f * MathF.PI / 180f, 32f * MathF.PI / 180f);
        Vector2 faceA = new(-MathF.Cos(slope), MathF.Sin(slope)), faceB = new(-MathF.Cos(slope), -MathF.Sin(slope));
        var least = float.MaxValue;
        for(var y = 0; y <= 6; y++)
            for(var x = 0; x < 3; x++) {
                float fy = high - low < 0.01f ? 0f : y / 6f, fx = 0.3f + 0.2f * x;
                var meet = new Vector2(mouthA + fx * gap, low + fy * (high - low));
                Vector2 forA = meet / sizeA, forB = new Vector2(standB - meet.X, meet.Y - floorB) / sizeB;
                var legsA = SideSolve(a, forA, faceA, MathF.Min(forA.X - 0.02f, 0.6f), 0f, tallerB, legs);
                var legsB = SideSolve(b, forB, faceB, MathF.Min(forB.X - 0.02f, 0.6f), 0f, tallerA, theirLegs);
                var cost = legsA.Cost + legsB.Cost;
                if(cost >= least) continue;
                least = cost;
                found = new KissShared { Fx = fx, Fy = fy, Low = mineAt.Y + low, High = mineAt.Y + high, Slope = slope, Tiptoe = tallerB ? 1 : tallerA ? 2 : 0, TheirLegs = theirLegs };
                if(high - low < 0.01f && x == 2) y = 7;
            }
        return least < float.MaxValue;
    }

    /// <summary>Where they clicked their own lips, off where they are: theirs as sent, yours as set. Zero: they didn't.</summary>
    private Vector3 LipsClicked(nint actor) => MineFor(actor) ? (config.LipsOffsetSet ? config.LipsOffset : Vector3.Zero) : StyleFor(actor) is { LipsOffset: { } theirs } ? theirs : Vector3.Zero;

    // ---------------------------------------------------------------- your lips, clicked

    internal bool lipsPicking;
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
    private bool UpdateLipsPick() {
        if(!lipsPicking) { lipsMouseWas = true; return false; }
        var down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        var pressed = down && !lipsMouseWas;
        lipsMouseWas = down;
        if(SelfActor() is not { } self || KeyDown(VirtualKey.ESCAPE)) { lipsPicking = false; return false; }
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
                Save();
                Say("[Slappy & Grabby] your lips are set - kisses go there.");
            }
            lipsPicking = false;
        }
        return true;
    }

    private string LipsState(Settings config) => config.LipsOffsetSet && config.LipsOffset != Vector3.Zero
        ? FormattableString.Invariant($",\"lpo\":[{config.LipsOffset.X:0.####},{config.LipsOffset.Y:0.####},{config.LipsOffset.Z:0.####}]") : string.Empty;

    internal static void ReceiveLips(RemotePlayer remote, JsonElement d) {
        remote.LipsOffset = null;
        if(!d.TryGetProperty("lpo", out var l) || l.ValueKind != JsonValueKind.Array || l.GetArrayLength() != 3) return;
        if(!l[0].NumSingle(out var x) || !l[1].NumSingle(out var y) || !l[2].NumSingle(out var z) || !float.IsFinite(x + y + z)) return;
        var v = new Vector3(x, y, z);
        remote.LipsOffset = v.Length() > 0.06f ? Vector3.Normalize(v) * 0.06f : v;
    }

    /// <summary>What's been turned and moved, kept track of (so it isn't added twice to a pose the game doesn't make
    /// again) - and the face's, the hair's, a hat's skeleton taken along with the head.</summary>
    private unsafe void KissDone(nint actor, Body body, hkaPose* pose, int count, Dictionary<int, hkQsTransformf> before, HashSet<int> touched) {
        kissDone.Add(actor);
        BodyFor(actor).KissPosedFrame = renderFrame;
        NoteLowered(actor, touched);
        foreach(var index in touched) {
            if(index < 0 || index >= count) continue;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            body.Last[index] = new Written { Valid = true, Base = before[index], Result = *bone };
        }
        MoveHungSkeletons(actor, pose, before);
    }
    private unsafe void KissDone(nint actor, Body body, hkaPose* pose, int count) => KissDone(actor, body, pose, count, kissBefore, kissTouched);
}
