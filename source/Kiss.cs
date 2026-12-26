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
    private (nint Kisser, nint Target, int Vertex, Vector2 Tilt, int Sounds)[] kissNow = Array.Empty<(nint, nint, int, Vector2, int)>();   // (everyone's - made on the UI's side, read by the bone update)
    private Vector2 kissPickMouse;
    private DateTime kissPickAt;

    private const float KissWithin = 2.2f;      // (metres between the two of you)

    // (the kisses' sounds: which lot - picked in the little window that's up while kissing's on; 0: none)
    private static readonly (string Name, string Family, int Takes)[] KissPacks = { ("Regular", "kiss_regular", 7), ("Wet", "kiss_wet", 14), ("Suckles", "kiss_suckle", 22) };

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
        if(picked > 0) PlaySoundOf(KissPacks[picked - 1].Family, KissPacks[picked - 1].Takes);   // (what it sounds like)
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
        if(obj.Address == self.Address || HiddenForClone(obj.Address)) return false;
        if(IsMinion(obj.Address)) return Vector3.Distance(self.Position, obj.Position) <= KissWithin;   // (a minion: its head kissed - Pet.cs)
        if(!Allowed(obj) || DrawnLalafell(obj.Address)) return false;
        // (said no to your kiss: nothing of theirs to kiss at all, for a while)
        if(RemoteFor(obj.Address) is { } said && kissNoFrom.TryGetValue(said.Uid, out var noTill) && noTill > DateTime.UtcNow) return false;
        // (an actor of yours kissing: you yourself, and your other actors - never a pair: there's nobody to ask for it)
        if(selfScoped != null) {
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

    private void UpdateKissInput(bool held) {
        if(kissByButton) return;   // (the window's button is held: the lips are on theirs)
        // (the hand lock - its key: the lips stay where they are, mouse or not, till it's pressed again; the kiss key set
        // to toggle: the same, till the kiss key's pressed again)
        if(!KissLockOn) { if(kissLocked && !kissHeldDown) { kissMine = null; kissTilt = default; } kissLocked = false; }
        // (Actor Controls: the lips are the actor's - whoever's near it, you too)
        if(!held || (selfScoped ?? Objects.LocalPlayer) is not { } self || !CameraPosition(out var camera)) {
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
                        if(!KissMouthWorld(who, out var mouth) || !GameGui.WorldToScreen(mouth, out var mouthScreen) || !GameGui.WorldToScreen(mouth + Vector3.UnitY * 0.035f, out var edge)) continue;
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
            if(kissNow.Length > 0) kissNow = Array.Empty<(nint, nint, int, Vector2, int)>();
            return;
        }
        if(kissMine is { } gone && !ObjectAlive(gone.Actor)) kissMine = null;
        if(kissMine is { } asleep && (PassedOut(asleep.Actor) || PassedOut(self.Address))) EndKissFromUi();   // (passed out: nobody's kissed)
        if(faces == null && (kissMode || kissNow.Length > 0)) Faces();   // (the pucker: looked up once - Expressions.cs)
        List<(nint, nint, int, Vector2, int)>? all = null;
        var mine = MyIdent();
        var asking = string.Empty;
        var now = DateTime.UtcNow;
        var kisser = SelfActor()?.Address ?? self.Address;   // (GPose: your GPose copy - or your GPose target: GPose.cs)
        if(kissMine is { } mineNow && !LalaGuard(mineNow.Actor) && !DrawnLalafell(kisser)) {
            // (a pair: only once they've said yes - asked on their side as your lips go for them; said no: off, and not
            // tried again for a while. An NPC, your test copy: nobody to ask)
            if(RemoteFor(mineNow.Actor) is not { } theirs) {
                // (a player you've heard nothing of yet, or nothing any more: not a yes either)
                if(!IsPlayer(mineNow.Actor) || LocalOne(mineNow.Actor) || StrangersTest || Client.IsGPosing) (all ??= new()).Add((kisser, mineNow.Actor, mineNow.Vertex, kissTilt, KissHow));
            } else if(theirs.KissDenies.Contains(mine)) {
                kissNoFrom[theirs.Uid] = now.AddSeconds(20);
                kissMine = null; kissLocked = false; kissByButton = false; kissTilt = default; kissTimedOn = 0; lipKissOn = false;
                Say($"[Slappy & Grabby] {NameOf(mineNow.Actor)} said no to the kiss.");
            } else if(theirs.KissAccepts.Contains(mine)) (all ??= new()).Add((kisser, mineNow.Actor, mineNow.Vertex, kissTilt, KissHow));
        }
        // (your actors' own kisses - Actor Hands: on you, on each other, on anyone who isn't a pair; your screen only)
        foreach(var a in actorsShown) {
            if(a.KissMine is not { } theirKiss) continue;
            if(!ObjectAlive(a.Address) || !ObjectAlive(theirKiss.Actor) || theirKiss.Actor == a.Address) { a.KissMine = null; a.KissLocked = false; continue; }
            if(RemoteFor(theirKiss.Actor) != null || DrawnLalafell(a.Address) || DrawnLalafell(theirKiss.Actor)) continue;
            (all ??= new()).Add((a.Address, theirKiss.Actor, theirKiss.Vertex, a.KissTilt, KissHow));
        }
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || remote.KissTo.Length == 0 || (remote.KissVertex < 0 && remote.KissVertex != KissLipsVertex) || DrawnLalafell(remote.Owner)) continue;
            nint whom;
            if(remote.KissTo == mine) {
                if(SelfLalafell || KissOff(remote.Uid) || PassedOut(self.Address)) continue;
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
                if(RemoteFor(whom) is not { } other || PassedOut(whom) || IdentOf(remote.Owner) is not { Length: > 0 } from || !other.KissAccepts.Contains(from)) continue;
            }
            // (both far off - past 16 m from the camera, not you nor anyone near you: not shown, eased off)
            if(whom != self.Address && FarFromCamera(remote.Owner, KissShownWithin) && FarFromCamera(whom, KissShownWithin)) continue;
            (all ??= new()).Add((remote.Owner, whom, remote.KissVertex, remote.KissTilt, remote.KissSounds));
        }
        // (the question stays up a little after their lips have gone - a quick peck is still asked about)
        if(asking.Length > 0) { kissAsking = asking; kissAskTill = now.AddSeconds(15); }
        else if(kissAsking.Length > 0 && (now > kissAskTill || KissAccepted(kissAsking))) kissAsking = string.Empty;
        // (the short kiss: its seconds counted from when the lips meet)
        if(kissTimedOn != 0 && kissTimedEnd == DateTime.MaxValue && all != null && all.Exists(k => k.Item1 == kisser && k.Item2 == kissTimedOn))
            kissTimedEnd = now.AddSeconds(KissTimedSeconds);
        if(all != null) kissNow = all.ToArray();
        else if(kissNow.Length > 0) kissNow = Array.Empty<(nint, nint, int, Vector2, int)>();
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
    private bool KissAccepted(string uid) => !outColdMe && !(kissDenied.TryGetValue(uid, out var until) && until > DateTime.UtcNow) &&
        (KissWhitelisted(uid) || (kissOnce.TryGetValue(uid, out var good) && good > DateTime.UtcNow));

    private void DrawKissPrompt() {
        if(!remotes.TryGetValue(kissAsking, out var remote) || remote.Owner == 0) return;
        var name = NameOf(remote.Owner);
        if(outColdMe || config.AutoDenyKiss && !config.DefKissOk) { kissDenied[kissAsking] = DateTime.UtcNow.AddSeconds(20); kissAsking = string.Empty; return; }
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
            else if(KissOff(remote.Uid) || outColdMe || kissDenied.TryGetValue(remote.Uid, out var until) && until > now) (no ??= new()).Add(ident);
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
    private readonly Dictionary<nint, float> kissWeight = ByAddress.Map<float>();                        // (how far into it each one is: eased in and out)
    private readonly Dictionary<nint, (bool On, double At, Vector2 Tilt)> kissSound = ByAddress.Map<(bool On, double At, Vector2 Tilt)>();   // (each one's kisses heard: the last one - when, and how the head was turned)
    private Vector3 kissSpotWorld;   // (KissPose: where the spot was, the last one posed - and whether it was)
    private bool kissPosed;
    private readonly Dictionary<nint, (nint Target, int Vertex, Vector2 Tilt, Vector2 Shown, int Sounds)> kissLast = ByAddress.Map<(nint Target, int Vertex, Vector2 Tilt, Vector2 Shown, int Sounds)>();     // (...and where - still, while easing out)
    private readonly HashSet<nint> kissSeen = new();
    private readonly List<nint> kissScratch = new();
    private readonly Dictionary<int, hkQsTransformf> kissBefore = new();
    private readonly HashSet<int> kissTouched = new();
    private static readonly string[] KissChain = { "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao" };
    private static readonly float[] KissMost = { 32f, 32f, 32f, 40f, 36f };   // (how far each of those may bend for it, degrees)
    // (the lips' joints, on the face's own skeleton - whichever of these a face has: their middle is the mouth)
    private static readonly string[] KissLipJoints = { "j_f_ulip_01_l", "j_f_ulip_01_r", "j_f_dlip_01_l", "j_f_dlip_01_r", "j_f_ulip_a", "j_f_dlip_a", "j_f_ulip_b", "j_f_dlip_b" };
    private readonly int[] kissJoint = new int[5];
    private readonly float[] kissUsed = new float[5];

    private unsafe void ApplyKiss() {
        var pairs = kissNow;
        if(pairs.Length == 0 && kissWeight.Count == 0) { KissAfter(); return; }
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        kissSeen.Clear();
        foreach(var k in pairs) {
            if(!kissSeen.Add(k.Kisser)) continue;
            // (the turning about: glided to)
            var shown = kissLast.TryGetValue(k.Kisser, out var was) && was.Target == k.Target ? was.Shown : default;
            shown += (k.Tilt - shown) * (1 - MathF.Exp(-dt * 10f));
            kissLast[k.Kisser] = (k.Target, k.Vertex, k.Tilt, shown, k.Sounds);
            // (down on the knees takes longer than a lean)
            var takes = kissStances.TryGetValue(k.Kisser, out var legsNow) && legsNow.To.Kneel ? 0.75f : 0.3f;
            kissWeight[k.Kisser] = MathF.Min(1f, (kissWeight.TryGetValue(k.Kisser, out var had) ? had : 0f) + dt / takes);
        }
        kissScratch.Clear();
        foreach(var who in kissWeight.Keys) kissScratch.Add(who);
        foreach(var who in kissScratch) {
            if(!kissSeen.Contains(who)) {
                var less = kissWeight[who] - dt / (kissStances.TryGetValue(who, out var legsWere) && legsWere.To.Kneel ? 0.75f : 0.3f);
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
                    PlaySoundOf(KissPacks[KissHeldPack].Family, KissPacks[KissHeldPack].Takes, kissSpotWorld, 0.8f, who);
                }
                continue;
            }
            if(!heard.On) continue;
            kissSound.Remove(who);
            if(kissPosed && (to.Sounds & 15) > 0 && (to.Sounds & 15) <= KissPacks.Length) {
                var pack = KissPacks[(to.Sounds & 15) - 1];
                PlaySoundOf(pack.Family, pack.Takes, kissSpotWorld, 0.9f, who);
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
        using(Time("kiss: crouch")) ApplyCrouch();
        HeadTrace("crouch");
        using(Time("kiss: tits")) ApplyTits();   // (after the crouch: its bob on top of it - the crouch would set the back and head again)
        HeadTrace("tits");
        using(Time("kiss: stances held")) { HandsBowsLeft(); KissStancesHold(); }
        HeadTrace("legs");
        using(Time("kiss: phones after")) ApplyPhonesLate();
        using(Time("kiss: hands after")) { CarryHandsAfterKiss(kissDone); HandsAfterKiss(); }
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

    /// <summary>Where the lips are as the head is now, and which way the face looks.</summary>
    internal static unsafe bool KissMouth(hkaPose* pose, int head, Quaternion restHead, Vector3 lips, out Vector3 at, out Vector3 looks) {
        at = looks = default;
        if(!Read(pose, head, out var headAt, out var headTurn)) return false;
        var turned = Quaternion.Normalize(headTurn * Quaternion.Inverse(restHead));
        at = headAt + Vector3.Transform(lips, turned);
        looks = Vector3.Transform(Vector3.UnitZ, turned);
        return float.IsFinite(at.X) && float.IsFinite(at.Y) && float.IsFinite(at.Z);
    }

    /// <summary>One pass up the back to the head: each joint turned a share of what would put the lips on the spot -
    /// as far as it's still got room to bend (<paramref name="most"/>: how far each may, degrees - else as a kiss has it).</summary>
    private unsafe void KissReach(Body body, hkaPose* pose, int head, Quaternion restHead, Vector3 lips, Vector3 aim, float w, int joints, float share, float extra, float[]? most = null) {
        for(var j = 0; j < joints; j++) {
            if(!Read(pose, kissJoint[j], out var pivot, out _) || !KissMouth(pose, head, restHead, lips, out var mouth, out _)) return;
            Vector3 a = mouth - pivot, b = aim - pivot;
            if(a.LengthSquared() < 1e-8f || b.LengthSquared() < 1e-8f) continue;
            var angle = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f));
            var room = ((most != null ? most[j] : j == 0 ? kissFirstMost : KissMost[j]) + extra) * kissAmount * w * MathF.PI / 180f - kissUsed[j];
            var step = MathF.Min(angle * share, room);
            if(!(step > 0.0005f) || !float.IsFinite(angle) || angle < 1e-5f) continue;
            var turn = Quaternion.Slerp(Quaternion.Identity, FromTo(a, b), step / angle);
            if(!float.IsFinite(turn.W) || !float.IsFinite(turn.X)) continue;
            RotateSubtree(body, pose, kissJoint[j], pivot, turn, kissTouched);
            kissUsed[j] += step;
        }
    }

    // (licking: the body's shape for it, as a lick animation has it - degrees, each joint against the one below: the bottom
    // of the back forward, the middle back, the top forward again, the body near upright; the neck and the head bent back,
    // the face about 45 up into her; and how far the reach may move each joint of the back off that shape to put the lips on
    // her - the bottom of the back most: the reach is made from the hips)
    private static readonly float[] KissLickBow = { 14f, -16f, 19f };
    private const float KissLickNeck = 16f, KissLickHead = 46f;
    private static readonly float[] KissLickSlack = { 25f, 5f, 5f };
    private Vector3 kissLickNod;   // (the lean asked for next is a lick: how far its nod moves the lips off the spot, world - Oral.cs)
    private const float KissLickNodMost = 15f;                  // (...the neck's and the head's turn for it at most, degrees, each)
    private float kissLickSway;    // (...and how far its body rocks with it: degrees, + drawn back at the top of a lick, - in at the bottom)
    private const float KissLickSwayPerMetre = 37.5f, KissLickSwayMost = 2f;   // (...as long as the lick is: 1.5 for 4 cm, at most 2)
    private bool kissLickFresh;    // (...and it's eased in again from nothing: its reach for her eased in again from none - KissLean)
    private bool kissLegsPaced;    // (the lean asked for next - a lick, a bob knelt down to it: no further on than the knees are down - KissLean)
    private Vector3 kissBobStroke; // (the lean asked for next is a bob: how far this moment of it takes the lips off its middle, world - KissBobRock)
    private const float KissBobBendShare = 0.5f, KissBobBendMost = 12f;   // (...how much of the bend a straight line needs the top of the back takes, and at most either way of the middle, degrees)
    private const float KissBobKnee = 0.04f;   // (...how near all the way straight (m short of it) it starts easing toward straight instead)

    /// <summary>A bob's stroke (KissLean, after the lips are on its middle): the body rocked forward or back from the bottom
    /// of the back, and the top of the back bent a little with it, till the lips have moved <paramref name="by"/> (this
    /// one's own axes) - in a straight line, the head turned back each time as it was: slid along the shaft, not nodded.</summary>
    private unsafe void KissBobRock(Body body, hkaPose* pose, int head, Quaternion restHead, Vector3 lips, Vector3 by) {
        if(by.LengthSquared() < 1e-8f) return;
        int bottom = kissJoint[0], top = kissJoint[2];
        if(!Read(pose, bottom, out var low, out _) || !Read(pose, top, out var high, out _) || !Read(pose, head, out var headAt, out var headWas)) return;
        // (the head's turned back as it was after: the lips go as its pivot does - so it's the pivot that's moved by it)
        var target = headAt + by;
        // (a turn at the bottom of the back alone swings the head round it - on an arc, off the line: the top of the back
        // bent first, as much as puts the head as far from the bottom as the spot is, then the bottom turned to it)
        // (bent about the body's own left - hip to hip: forward and back only, never sideways, and the same way round
        // through straight; the bend as an angle all the way round it: under 180 curled forward, over it arched back)
        if(!Read(pose, BoneIndex(body, pose, "j_asi_a_l"), out var hipLeft, out _) || !Read(pose, BoneIndex(body, pose, "j_asi_a_r"), out var hipRight, out _)) return;
        var axis = -SafeNormal(hipLeft - hipRight, Vector3.UnitX);
        Vector3 down = low - high, up = headAt - high;
        down -= axis * Vector3.Dot(down, axis);
        up -= axis * Vector3.Dot(up, axis);
        float lower = down.Length(), upper = up.Length();
        if(lower < 1e-3f || upper < 1e-3f) return;
        var now = MathF.Atan2(Vector3.Dot(axis, Vector3.Cross(down, up)), Vector3.Dot(down, up));
        if(now < 0f) now += 2f * MathF.PI;
        var toTarget = target - low;
        toTarget -= axis * Vector3.Dot(toTarget, axis);
        var toHead = headAt - low;
        toHead -= axis * Vector3.Dot(toHead, axis);
        // (how far open the back is for a reach - near all the way straight, eased toward it and never quite: the last of
        // straightening takes a big turn for a little reach, which jumped with every wobble at the deep end of a stroke)
        float longest = lower + upper, shortest = MathF.Abs(lower - upper), knee = MathF.Min(KissBobKnee, 0.25f * longest);
        float OpenFor(float reach) {
            if(reach > longest - knee) reach = longest - knee * MathF.Exp(-(reach - (longest - knee)) / knee);
            reach = MathF.Max(reach, shortest);
            return MathF.Acos(Math.Clamp((lower * lower + upper * upper - reach * reach) / (2f * lower * upper), -1f, 1f));
        }
        // (opened by as much more as the spot's further off than the head is now - none in the bob's middle; arched back: the
        // other way round)
        var want = OpenFor(toTarget.Length()) - OpenFor(toHead.Length());
        if(now > MathF.PI) want = -want;
        // (...only a share of it, smoothly through the stroke, and never more than a little either way of how the lean left
        // it: the back not curled and arched for it - what's left, the shaft bends to)
        var change = Math.Clamp(want * KissBobBendShare, -KissBobBendMost * MathF.PI / 180f, KissBobBendMost * MathF.PI / 180f);
        if(MathF.Abs(change) > 1e-5f && float.IsFinite(change)) {
            var bend = Quaternion.CreateFromAxisAngle(axis, change);
            if(float.IsFinite(bend.W) && float.IsFinite(bend.X)) RotateSubtree(body, pose, top, high, bend, kissTouched);
        }
        if(!Read(pose, head, out headAt, out _)) return;
        Vector3 from = headAt - low, to = target - low;
        if(from.LengthSquared() > 1e-6f && to.LengthSquared() > 1e-6f) {
            var swing = FromTo(from, to);
            if(float.IsFinite(swing.W) && float.IsFinite(swing.X)) RotateSubtree(body, pose, bottom, low, swing, kissTouched);
        }
        if(!Read(pose, head, out headAt, out var headNow)) return;
        var back = Quaternion.Normalize(headWas * Quaternion.Inverse(headNow));
        if(float.IsFinite(back.W) && float.IsFinite(back.X)) RotateSubtree(body, pose, head, headAt, back, kissTouched);
    }
    private const float KissLickReachTime = 0.8f;            // (how long the back's reach for her takes to ease in, getting down to lick, seconds)

    /// <summary>How far a turn is pitched about an axis (radians, the twist part of it: a positive one as
    /// CreateFromAxisAngle(axis, +) turns).</summary>
    internal static float PitchAbout(Quaternion q, Vector3 axis) {
        if(q.W < 0f) q = Quaternion.Negate(q);
        return 2f * MathF.Atan2(q.X * axis.X + q.Y * axis.Y + q.Z * axis.Z, q.W);
    }

    /// <summary>A lick's lean (KissLean, with kissLegsLick): the body put in the lick's shape - the back bowed forward,
    /// the neck and the head bent back - then the back alone, a little either way of that, puts the lips on the spot; last
    /// the lick itself: the neck and the head nodded, the lips slid by <paramref name="nod"/> (this one's own axes) along
    /// her skin, kept as far off it as the spot is - the body rocked a little under it by <paramref name="sway"/> (degrees).
    /// <paramref name="reach"/>: how far the back's reach for the spot has eased in yet (0..1 - none till they're nearly
    /// down on their knees).</summary>
    private unsafe void KissLickLean(nint actor, Body body, hkaPose* pose, int head, Quaternion restHead, Vector3 lips, Vector3 aim, float w, Vector3 nod, float sway, float reach) {
        const float deg = MathF.PI / 180f;
        // (pitched about the body's own left - hip to hip: not turned or rolled with it; a positive turn tips the top of the
        // body toward its front, as the legs' hinge does)
        if(!Read(pose, BoneIndex(body, pose, "j_asi_a_l"), out var hipLeft, out _) || !Read(pose, BoneIndex(body, pose, "j_asi_a_r"), out var hipRight, out _)) return;
        var left = SafeNormal(hipLeft - hipRight, Vector3.UnitX);
        // the shape: each joint pitched to it against its rest - whatever the animation had pitched it (an idle tips the neck
        // forward) undone as far as the lick's on; its roll and turn left as they are. Pitched now: the joint's turn against
        // what it'd be at its rest under its parent as that is now (model space: joint · rest⁻¹ · parent⁻¹), its twist about
        // the body's left. The hips' share less what the legs' hinge has tipped them already (that's eased in by itself)
        var hinged = kissStances.TryGetValue(actor, out var down) && down.DoneFrame == renderFrame ? down.HingeDone / deg : 0f;
        var parents = pose->Skeleton->ParentIndices;
        var reference = pose->Skeleton->ReferencePose;
        for(var j = 0; j < KissChain.Length; j++) {
            var index = kissJoint[j];
            if(index < 0 || index >= parents.Length || index >= reference.Length || parents[index] < 0) continue;
            if(!Read(pose, index, out var pivot, out var jointTurn) || !Read(pose, parents[index], out _, out var parentTurn)) continue;
            var restLocal = reference[index].Rotation;
            var off = Quaternion.Normalize(jointTurn * Quaternion.Inverse(new Quaternion(restLocal.X, restLocal.Y, restLocal.Z, restLocal.W)) * Quaternion.Inverse(parentTurn));
            var now = PitchAbout(off, left) / deg;
            if(!float.IsFinite(now)) now = 0f;
            var by = ((j < 3 ? KissLickBow[j] : j == 3 ? -KissLickNeck : -KissLickHead) - now) * w;
            // (the hinge counts toward a forward bow - never bent back past the animation's for it)
            if(j == 0 && by > 0f) by = MathF.Max(by - hinged, 0f);
            if(MathF.Abs(by) < 0.01f) continue;
            var turn = Quaternion.CreateFromAxisAngle(left, by * deg);
            if(float.IsFinite(turn.W) && float.IsFinite(turn.X)) RotateSubtree(body, pose, index, pivot, turn, kissTouched);
        }
        // the lips onto the spot: the back alone, each joint at most the slack off its shape (kissUsed: none of it yet) -
        // the bottom of it first, the face kept up (as KissLegs.cs plans it: SideReachLick). Getting down: none of it till
        // nearly there, then eased in - the lips taken from where the shape has them toward the spot by reach, not
        // lunged at her as far as the slack lets (the body goes down in its shape, not tipped over at her from half stood)
        var to = KissMouth(pose, head, restHead, lips, out var shaped, out _) ? Vector3.Lerp(shaped, aim, Math.Clamp(reach, 0f, 1f)) : aim;
        for(var pass = 0; pass < 4; pass++) KissReach(body, pose, head, restHead, lips, to, w, 1, pass < 3 ? 0.5f : 1f, 0f, KissLickSlack);
        for(var pass = 0; pass < 3; pass++) KissReach(body, pose, head, restHead, lips, to, w, 3, pass < 2 ? 0.5f : 1f, 0f, KissLickSlack);
        // a little of the lick in the body, as the reference rocks: the bottom of the back tipped back toward the top of each
        // lick and in toward the bottom of it, the middle and the top of the back half that each the other way - the chest
        // moved, not tipped; the lips a little off her at the top, a little in at the bottom. Getting down: none of it yet
        var rock = sway * w * Math.Clamp(reach, 0f, 1f);
        if(MathF.Abs(rock) > 0.001f)
            for(var j = 0; j < 3; j++) {
                if(kissJoint[j] < 0 || !Read(pose, kissJoint[j], out var rockAt, out _)) continue;
                var turn = Quaternion.CreateFromAxisAngle(left, (j == 0 ? -rock : 0.5f * rock) * deg);
                if(float.IsFinite(turn.W) && float.IsFinite(turn.X)) RotateSubtree(body, pose, kissJoint[j], rockAt, turn, kissTouched);
            }
        // the lick: the neck and the head pitched about the head's own left-right, together - as near as two turns can get
        // the lips slid up her or down by the nod and nowhere else (not into her, not off her, not across her: least squares
        // over all three ways, exact while her up lies in the plane they nod in - square on to her - and less far, never
        // wild, as she's turned from it); then once more for what's left. The head may turn against the neck: the head
        // turning as the lips slide over her. The back holds as rocked under it
        if(nod == Vector3.Zero || !Read(pose, head, out _, out var headTurn) || !KissMouth(pose, head, restHead, lips, out var start, out _)) return;
        var axis = SafeNormal(Vector3.Transform(Vector3.UnitX, Quaternion.Normalize(headTurn * Quaternion.Inverse(restHead))), Vector3.UnitX);
        var wanted = nod * w;
        const float most = KissLickNodMost * deg;
        float neckDone = 0f, headDone = 0f;   // (the two passes' together: never past what each may)
        for(var pass = 0; pass < 2; pass++) {
            if(!Read(pose, kissJoint[3], out var neckAt, out _) || !Read(pose, head, out var headAt, out _) || !KissMouth(pose, head, restHead, lips, out var mouth, out _)) return;
            // (where a positive turn of each moves the lips - as far as they are from its joint; and how far they've still to go)
            Vector3 byNeck = Vector3.Cross(axis, mouth - neckAt), byHead = Vector3.Cross(axis, mouth - headAt);
            var toGo = wanted - (mouth - start);
            // (JᵀJ θ = Jᵀ r, a hair added down its middle - never singular, whichever way she's turned)
            float n11 = Vector3.Dot(byNeck, byNeck), n12 = Vector3.Dot(byNeck, byHead), n22 = Vector3.Dot(byHead, byHead);
            var ridge = 1e-4f * (n11 + n22) + 1e-12f;
            n11 += ridge; n22 += ridge;
            float g1 = Vector3.Dot(byNeck, toGo), g2 = Vector3.Dot(byHead, toGo);
            var det = n11 * n22 - n12 * n12;
            var neck = (g1 * n22 - n12 * g2) / det;
            var turnHead = (n11 * g2 - n12 * g1) / det;
            if(!float.IsFinite(neck) || !float.IsFinite(turnHead)) return;
            // (more than either may: both cut down together, as far as fits - the lips slide less far, the same way)
            var fits = 1f;
            if(MathF.Abs(neck) > 1e-7f) fits = MathF.Min(fits, ((neck > 0f ? most : -most) - neckDone) / neck);
            if(MathF.Abs(turnHead) > 1e-7f) fits = MathF.Min(fits, ((turnHead > 0f ? most : -most) - headDone) / turnHead);
            fits = Math.Clamp(fits, 0f, 1f);
            neck *= fits;
            turnHead *= fits;
            neck = Math.Clamp(neckDone + neck, -most, most) - neckDone;
            turnHead = Math.Clamp(headDone + turnHead, -most, most) - headDone;
            neckDone += neck;
            headDone += turnHead;
            var turn = Quaternion.CreateFromAxisAngle(axis, neck);
            if(MathF.Abs(neck) > 1e-6f && float.IsFinite(turn.W) && float.IsFinite(turn.X)) RotateSubtree(body, pose, kissJoint[3], neckAt, turn, kissTouched);
            turn = Quaternion.CreateFromAxisAngle(axis, turnHead);
            if(MathF.Abs(turnHead) > 1e-6f && float.IsFinite(turn.W) && float.IsFinite(turn.X) && Read(pose, head, out var headNow, out _)) RotateSubtree(body, pose, head, headNow, turn, kissTouched);
        }
    }

    /// <summary>One body leant in till its mouth is on a spot of another's skin: the back, the neck and the head each
    /// bent a share of the way (none past what it may), the head turned to face the skin.</summary>
    private readonly Dictionary<nint, (nint Target, Vector3 At, Vector3 Normal, int Frame)> kissSpots = ByAddress.Map<(nint Target, Vector3 At, Vector3 Normal, int Frame)>();   // (each one's lips: where on the other's body they're drawn going to)
    private const int KissLipsVertex = -2;   // (not a spot of skin: their lips - the two mouths meet, both heads leant in)

    private unsafe void KissPose(nint kisser, nint target, int vertex, float w, Vector2 tilt, bool legs) {
        if(w <= 0.001f || kisser == target || !ObjectAlive(kisser) || !ObjectAlive(target)) return;
        // (a minion: a kiss on the top of its head - leant, knelt down to it)
        if(IsMinion(target)) {
            if(!MinionTop(target, out var head)) return;
            kissSpotWorld = head;
            kissPosed = KissLean(kisser, head, Vector3.UnitY, w, tilt, 1f, legs);
            return;
        }
        if(vertex == KissLipsVertex) {
            // mouth to mouth: met most of the way over at theirs - they lean in the rest; each faces the other, both
            // heads tipped the same way round (their own right), so the noses pass
            if(!KissMouthWorld(kisser, out var mine) || !KissMouthWorld(target, out var theirs)) return;
            var apart = mine - theirs;
            if(apart.LengthSquared() < 1e-8f || !float.IsFinite(apart.X)) return;
            var tipped = new Vector2(12f, 0f);
            // the two of them standing: shared out by height (KissShare) - the taller comes down, the shorter goes up, each
            // head pitched to the other; met where it's the least strain on the two together
            if(KissShare(kisser, target, mine, theirs, legs && CrouchLevelOf(kisser) <= 0.001f && !Seated(kisser), out var share)) {
                var across = new Vector3(theirs.X - mine.X, 0f, theirs.Z - mine.Z);
                var gap = across.Length();
                var along = gap > 1e-4f ? across / gap : Vector3.UnitZ;
                var met = new Vector3(mine.X, 0f, mine.Z) + along * (gap * share.Fx) + Vector3.UnitY * (share.Low + (share.High - share.Low) * share.Fy);
                float cos = MathF.Cos(share.Slope), sin = MathF.Sin(share.Slope);   // (the slope: above 0, you're the taller - you look down, they look up)
                kissSpotWorld = met;
                kissLegsTiptoe = share.Tiptoe == 1;
                var shared = KissLean(kisser, met, -(along * cos - Vector3.UnitY * sin), w, tilt + tipped, 1f, legs);
                kissLegsTiptoe = share.Tiptoe == 2;
                if(shared) {
                    if(share.TheirLegs) { ByAddress.MakeRoom(kissLegTargets, 64, target); kissLegTargets[target] = renderFrame; }
                    KissLean(target, met, -(-along * cos + Vector3.UnitY * sin), w, tipped + tilt, 1f, share.TheirLegs);
                }
                kissLegsTiptoe = false;
                kissPosed = shared;
                return;
            }
            var meet = theirs + apart * 0.3f;
            var toMe = Vector3.Normalize(apart);
            kissSpotWorld = meet;
            var leant = KissLean(kisser, meet, toMe, w, tilt + tipped, 1f, legs);
            if(leant) KissLean(target, meet, -toMe, w, tipped + tilt, 0.6f, false);   // (their head turns about as yours does: each to their own side - the two stay fitted together)
            kissPosed = leant;
            return;
        }
        var tPose = Pose(target, out _);
        if(tPose == null || tPose->ModelInSync == 0) return;
        if(Skin(target) is not { } cloud || vertex < 0 || vertex >= cloud.Vertices.Count) return;
        if(!Root(target, out var tAt, out var tTurn, out var tScale)) return;
        if(!SkinPointNow(BodyFor(target), tPose, cloud, cloud.Vertices[vertex], out var spot, out var normal)) return;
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
        kissPosed = KissLean(kisser, kissSpotWorld, normal == Vector3.Zero ? Vector3.Zero : Vector3.Transform(normal, tTurn), w, tilt, 1f, legs);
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
        var lips = KissLipsOf(actor, pose, head, RestTransform(pose, head).Turn, unit);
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
           (!had.Ok || had.Found.TheirLegs == (KissCrouchOf(target) && CrouchLevelOf(target) <= 0.001f && !Seated(target) && !carryPosed.Contains(target) && !carryCarriers.Contains(target))) &&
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
        if(carryPosed.Contains(kisser) || carryCarriers.Contains(kisser) || carryPosed.Contains(target) || carryCarriers.Contains(target)) return false;
        if(!KissSideOf(kisser, out var a, out var sizeA, out mineAt, out var uprightA) || !KissSideOf(target, out var b, out var sizeB, out theirsAt, out var uprightB)) return false;
        if(!uprightA || !uprightB) return false;
        var theirLegs = KissCrouchOf(target) && CrouchLevelOf(target) <= 0.001f && !Seated(target) && !carryPosed.Contains(target) && !carryCarriers.Contains(target);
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

    /// <summary>The lips against the head's joint (the head's own turned axes): where the face's own lip joints are,
    /// right now (the face as it's drawn) - none found: about where a face has them. <paramref name="measured"/>: nobody
    /// clicked them - on a measured face, the middle of its lips.</summary>
    private unsafe Vector3 KissLipsOf(nint actor, hkaPose* pose, int head, Quaternion restHead, float unit, bool measured = true) {
        // (moved by where they clicked their own lips - theirs as sent, yours as set)
        var off = MineFor(actor) ? (config.LipsOffsetSet ? config.LipsOffset : Vector3.Zero) : StyleFor(actor) is { LipsOffset: { } theirs } ? theirs : Vector3.Zero;
        if(measured && off == Vector3.Zero && KissLipsMeasured(actor, restHead) is { } own) return own;
        var lips = KissLipsBase(actor, pose, head, restHead, unit);
        return off == Vector3.Zero ? lips : lips + off * unit;
    }

    /// <summary>The same as measured (MeasuredParts.cs) - as the lips rest: read as drawn, they'd have what the mouth did last
    /// frame in them, and the head going by them would bob with it.</summary>
    private Vector3? KissLipsMeasured(nint actor, Quaternion restHead) => MeasuredMouth(actor) is { } mouth ? Vector3.Transform(mouth.Rest * mouth.Size, restHead) : null;

    private static long lipsUnreadSaid;

    private unsafe Vector3 KissLipsBase(nint actor, hkaPose* pose, int head, Quaternion restHead, float unit) {
        var lips = new Vector3(0f, LipRest.Up, LipRest.Out + 0.004f) * unit;
        if(!Read(pose, head, out var headNow, out var headTurnNow)) return lips;
        Vector3 sum = Vector3.Zero, rest = Vector3.Zero;
        int found = 0, resting = 0;
        foreach(var name in KissLipJoints) {
            if(!CachedAnyBone(actor, name, out var lipPose, out var lipIndex) || lipPose == null || lipIndex < 0) continue;
            if(LipAtRest(lipPose, lipIndex, restHead) is { } still) { rest += still; resting++; }
            if(lipPose->ModelInSync == 0 || !Read(lipPose, lipIndex, out var lipAt, out _)) continue;
            sum += lipAt;
            found++;
        }
        // (not to be read just now: where this face has them at rest - not where faces have them, more or less)
        if(resting > 0 && rest / resting is var own && own.Z > 0.03f * unit && own.Length() < 0.25f * unit) lips = own + new Vector3(0f, 0f, 0.004f * unit);
        if(found == 0) {
            if(LoggingOn && Environment.TickCount64 - lipsUnreadSaid > 5000) { lipsUnreadSaid = Environment.TickCount64; Log.Warning($"[props] {actor:X}: the lips aren't to be read, {(resting > 0 ? "taken as the face rests" : "no lip bones found")}"); }
            return KissLipsSteady(actor, null, lips, unit);
        }
        var local = Vector3.Transform(sum / found - headNow, Quaternion.Inverse(Quaternion.Normalize(headTurnNow * Quaternion.Inverse(restHead))));
        // (only if it's where a mouth could be: in front of the head's joint, not far off it)
        return float.IsFinite(local.X) && local.Z > 0.03f * unit && local.Length() < 0.25f * unit ? KissLipsSteady(actor, local + new Vector3(0f, 0f, 0.004f * unit), lips, unit) : KissLipsSteady(actor, null, lips, unit);
    }

    /// <summary>A lip bone off the head's joint as the face's own skeleton rests. Null: it doesn't hang from a head.</summary>
    internal static unsafe Vector3? LipAtRest(hkaPose* face, int lip, Quaternion restHead) {
        if(face->Skeleton == null) return null;
        var parents = face->Skeleton->ParentIndices;
        if(lip >= parents.Length || parents.Length > face->Skeleton->ReferencePose.Length) return null;
        var deep = 0;
        for(int up = parents[lip]; up >= 0 && up < parents.Length && deep++ < 32; up = parents[up]) {
            if(!StillBone(face, up, "j_kao")) continue;
            var skull = RestTransform(face, up);
            return LipRest.Off(skull.At, skull.Turn, RestTransform(face, lip).At, restHead);
        }
        return null;
    }

    // (the lips against the head, in the bone update: read once a frame - the first time, before anything's leant the head
    // - and eased: the lips are read off the face, which can still have some of what the mouth and the face did to it last
    // frame on it. As read, they went back and forth with that each frame - and the head with them, bobbing on a shaft)
    private readonly Dictionary<nint, (int Frame, Vector3 Local, Vector3 Raw)> kissLipsSteady = ByAddress.Map<(int Frame, Vector3 Local, Vector3 Raw)>();
    private const float KissLipsEase = 0.25f;   // (s to make up most of a change)

    private Vector3 KissLipsSteady(nint actor, Vector3? read, Vector3 guess, float unit) {
        if(!inBoneUpdate) return read ?? guess;
        var had = kissLipsSteady.TryGetValue(actor, out var was);
        if(had && was.Frame == renderFrame) return was.Local;
        var recent = had && renderFrame - was.Frame <= 5;
        // (not found this frame: as they were a moment ago - not the face's usual spot for a frame and back)
        if(read is not { } raw) return recent ? was.Local : guess;
        var local = recent && Vector3.Distance(was.Local, raw) < 0.1f * unit ? was.Local + (raw - was.Local) * MathF.Min(1f, Math.Clamp(lastDt, 0f, 0.1f) / KissLipsEase) : raw;
        ByAddress.MakeRoom(kissLipsSteady, 64, actor);
        kissLipsSteady[actor] = (renderFrame, local, raw);
        return local;
    }

    internal static unsafe float KissUnit(Body body, hkaPose* pose, int count) {
        var hara = BoneIndex(body, pose, "n_hara");
        var unit = hara >= 0 && hara < count ? pose->Skeleton->ReferencePose[hara].Translation.Y / CarryData.CarriedHipsHigh : 1f;
        return unit > 0.05f && float.IsFinite(unit) ? unit : 0f;
    }

    /// <summary>Where someone's mouth is, as they stand right now (world).</summary>
    private unsafe bool KissMouthWorld(nint actor, out Vector3 world) {
        world = default;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(actor, out var at, out var turn, out var scale)) return false;
        var body = HandBody(actor);
        var head = BoneIndex(body, pose, "j_kao");
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(head < 0 || head >= count) return false;
        var unit = KissUnit(body, pose, count);
        if(unit <= 0f) return false;
        var restHead = RestTransform(pose, head).Turn;
        if(!KissMouth(pose, head, restHead, KissLipsOf(actor, pose, head, restHead, unit), out var mouth, out _)) return false;
        world = at + Vector3.Transform(mouth * scale, turn);
        return float.IsFinite(world.X) && float.IsFinite(world.Y) && float.IsFinite(world.Z);
    }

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
        lipsBase = KissLipsBase(me, pose, head, restHead, unit);
        lipsMeasured = KissLipsMeasured(me, restHead);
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

    private string LipsState() => config.LipsOffsetSet && config.LipsOffset != Vector3.Zero
        ? FormattableString.Invariant($",\"lpo\":[{config.LipsOffset.X:0.####},{config.LipsOffset.Y:0.####},{config.LipsOffset.Z:0.####}]") : string.Empty;

    internal static void ReceiveLips(RemotePlayer remote, JsonElement d) {
        remote.LipsOffset = null;
        if(!d.TryGetProperty("lpo", out var l) || l.ValueKind != JsonValueKind.Array || l.GetArrayLength() != 3) return;
        if(!l[0].NumSingle(out var x) || !l[1].NumSingle(out var y) || !l[2].NumSingle(out var z) || !float.IsFinite(x + y + z)) return;
        var v = new Vector3(x, y, z);
        remote.LipsOffset = v.Length() > 0.06f ? Vector3.Normalize(v) * 0.06f : v;
    }

    private DateTime kissFarLogged;
    private readonly CarryScratch kissArm = new();   // (for the arm's bend and swing - Carry.cs's: only what it touched is kept)
    private float kissFirstMost = 32f;   // (how far the bottom of the back may bend: more, down on the knees)
    private float kissAmount = 1f;   // (how much of what each joint may bend this one's given: the one who's kissed leans in less)

    /// <summary>One body leant in till its mouth is on a spot (world; which way the skin there faces - zero: not
    /// known): the back, the neck and the head each bent a share of the way (none past what it may), the head turned to
    /// face the skin, turned about on the spot by <paramref name="tilt"/>. <see cref="kissLegsLick"/> set: the lean is a
    /// lick (Oral.cs) - leant by KissLickLean: a shape of its own, the back bowed, the neck and the head bent back, the
    /// head nodded by <see cref="kissLickNod"/> (not by <paramref name="tilt"/>).</summary>
    private unsafe bool KissLean(nint actor, Vector3 worldSpot, Vector3 worldFacing, float w, Vector2 tilt, float amount, bool legs) {
        if(Seated(actor)) legs = false;   // (sat down: only the upper body leans to it)
        using var timing = Time("kiss: lean");
        var leanPhase = Time("lean: 1 before");
        var pose = Pose(actor, out _);
        kissLeanMiss = "";
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) { kissLeanMiss = "not posed"; return false; }
        var toMine = Quaternion.Inverse(rootTurn);
        var goal = Vector3.Transform(worldSpot - rootAt, toMine) / rootScale;   // (the spot, in this one's own axes)
        var facing = worldFacing == Vector3.Zero ? Vector3.Zero : Vector3.Transform(worldFacing, toMine);
        if(!float.IsFinite(goal.X) || !float.IsFinite(goal.Y) || !float.IsFinite(goal.Z)) { kissLeanMiss = "the spot not finite"; return false; }
        kissAmount = Math.Clamp(amount, 0f, 1f);

        var body = HandBody(actor);
        BoneIndex(body, pose, "j_kao");   // (first: a new skeleton forgets what was written on the old one)
        for(var j = 0; j < KissChain.Length; j++) {
            kissJoint[j] = BoneIndex(body, pose, KissChain[j]);
            if(kissJoint[j] < 0) { kissLeanMiss = "no " + KissChain[j]; return false; }
            kissUsed[j] = 0f;
        }
        var head = kissJoint[^1];
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(count <= 0 || count > 4096 || head >= count) { kissLeanMiss = "bad bone count"; return false; }
        var unit = KissUnit(body, pose, count);
        if(unit <= 0f) { kissLeanMiss = "no body size"; return false; }
        var restHead = RestTransform(pose, head).Turn;
        var lips = KissLipsOf(actor, pose, head, restHead, unit);

        // (what the game had - for whatever's been posed already this frame: before that)
        kissBefore.Clear();
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) { kissLeanMiss = "a bone not readable"; return false; }
            kissBefore[i] = StartOf(body, i, *bone);
        }
        kissTouched.Clear();
        // (the arms: as they were held before any of it - turned back to that after, not swung along with the back)
        int armLeft = BoneIndex(body, pose, "j_ude_a_l"), armRight = BoneIndex(body, pose, "j_ude_a_r");
        Quaternion armLeftWas = default, armRightWas = default;
        var hasLeft = armLeft >= 0 && armLeft < count && Read(pose, armLeft, out _, out armLeftWas);
        var hasRight = armRight >= 0 && armRight < count && Read(pose, armRight, out _, out armRightWas);
        // (a hand that holds something: it stays on it - where its palm is now, and how the hand's turned, kept for after)
        var holds = SelfActor() is { } me && me.Address == actor ? hands : RemoteFor(actor)?.Hands;
        Span<bool> holding = stackalloc bool[2];
        Span<Vector3> palmWas = stackalloc Vector3[2];
        Span<Quaternion> handWas = stackalloc Quaternion[2];
        Span<int> handBone = stackalloc int[2], foreBone = stackalloc int[2];
        for(var side = 0; side < 2; side++) {
            handBone[side] = BoneIndex(body, pose, "j_te_" + SideName[side]);
            foreBone[side] = BoneIndex(body, pose, "j_ude_b_" + SideName[side]);
            holding[side] = holds != null && side < holds.Length && holds[side] is { Releasing: false, Leash: false, Away: false } && handBone[side] >= 0 && foreBone[side] >= 0 &&
                handBone[side] < count && foreBone[side] < count && PalmNormal(body, pose, side, out _, out _, out palmWas[side]) && Read(pose, handBone[side], out _, out handWas[side]);
            // (where the hand wanted to be, not where the arm got it to: from the lean, a spot that was out of reach standing
            // up is reached - and a body that crouched after the hands were worked out is followed)
            if(holding[side] && holds![side] is { } held && held.TargetFrame == renderFrame) {
                var to = Vector3.Transform(held.TargetWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
                // (eased in with the lean, and out with it: all at once, the hand snapped as a kiss began and ended)
                if(float.IsFinite(to.X) && float.IsFinite(to.Y) && float.IsFinite(to.Z)) palmWas[side] = Vector3.Lerp(palmWas[side], to, Math.Clamp(w, 0f, 1f));
            }
        }

        Phase(ref leanPhase, "lean: 2 legs");
        // the legs first: stepped in, knees bent - or down on both knees, sat back as far as the spot's low (KissLegs.cs);
        // not for someone carried or carrying (their body's somewhere else already)
        kissFirstMost = KissMost[0];
        var onLegs = false;
        var armsKissHang = 1f;   // (folded forward by hand: the arms go with the body, by that much)
        var lickReach = 1f;      // (a lick: how far the back's reach for her has eased in yet - KissLickLean)
        var hipsToGo = Vector3.Zero;   // (a lick: how far the hips have still to go to where the legs are taking them)
        // (down by hand - the crouch key: those legs, whatever the spot - nothing's worked out for the kiss)
        var byHand = CrouchLevelOf(actor);
        if((legs || byHand > 0.001f) && !carryPosed.Contains(actor) && !carryCarriers.Contains(actor)) {
            if(byHand > 0.001f) kissLegsManual = CrouchLegs(byHand);
            // (out of reach whatever the legs do - they go up and down only: nothing of theirs touched, and the lean alone
            // goes as far as a lean does)
            var legsGoal = kissLegsAt is { } legsAt ? Vector3.Transform(legsAt - rootAt, toMine) / rootScale : goal;
            try { onLegs = KissLegsApply(actor, body, pose, count, unit, lips, legsGoal, facing, w, true, out _); }
            finally { kissLegsManual = null; }
            armsKissHang = armsHang; armsHang = 1f;
            // (down on the knees the bottom of the back may bend further - that much more as they get down, not all at once)
            if(kissStances.TryGetValue(actor, out var down)) kissFirstMost = KissMost[0] + 13f * down.KneelShown * SmoothStep(Math.Clamp(down.W, 0f, 1f));
            // (a lick: its shape no further on than the hips have got down to the knees - not the face up into nothing, half
            // stood, while they get there; on the way out the lick's own ease takes it off as ever)
            // (...a bob knelt down to it too: its lean no further on than the knees are down)
            if((kissLegsLick || kissLegsPaced) && down != null && down.To.Kneel) {
                var gotDown = down.KneelShown * SmoothStep(Math.Clamp(down.W, 0f, 1f));
                w = MathF.Min(w, gotDown);
                // (...and its reach for her none of it till 70% of the way down, all of it once there)
                if(kissLegsLick) lickReach = Math.Clamp((gotDown - 0.7f) / 0.3f, 0f, 1f);
            }
            // (...and never more of it than it's had time to ease into: over KissLickReachTime, slow at both ends - not
            // lunged at her as the knees land. A few frames without a lick (her spot not found): on from where it was,
            // not from none again - kept on the stance: new legs start from none)
            if(kissLegsLick && down != null) {
                // (a lick eased in again from nothing - a new one on knees an earlier lick left down: its reach eased in
                // again from none too, planned for the hips' whole way from here, as on fresh legs)
                if(kissLickFresh) {
                    if(down.DoneFrame == renderFrame) {
                        down.HipsToGo += down.HaraTo - down.HaraToShown;
                        down.HaraToShown = down.HaraTo;
                    }
                    down.LickPlanFrom = renderFrame;   // (...and next frame's legs too: a hand's hold may have had them first this one)
                }
                var had = down.LickReachFrame >= 0 && !kissLickFresh ? down.LickReach : 0f;
                if(down.LickReachFrame != renderFrame) {
                    lickReach = MathF.Min(lickReach, had + Math.Clamp(lastDt, 0.001f, 0.1f) / KissLickReachTime);
                    down.LickReach = lickReach;
                    down.LickReachFrame = renderFrame;
                } else lickReach = MathF.Min(lickReach, had);
                lickReach = SmoothStep(lickReach);
                // (...reached for from where the hips will be once they're down, not where they are on the way: the back
                // doesn't bend on further to make up for hips still sinking, then give it back as they land)
                if(down.DoneFrame == renderFrame) hipsToGo = down.HipsToGo;
            }
            // (a bob knelt down to it: likewise reached for from where the hips will be - not the neck bent down to the
            // shaft while they're still high, then back up as they land)
            else if(kissLegsPaced && down != null && down.DoneFrame == renderFrame) hipsToGo = down.HipsToGo;
        }
        if(!KissMouth(pose, head, restHead, lips, out var from, out _)) { kissLeanMiss = "no mouth"; if(onLegs) KissDone(actor, body, pose, count); return false; }
        // (too far to lean to: left alone - never bent double at something out of reach)
        // (with the legs in it, they've been worked out to reach: the lean's on from the start - it doesn't wait till the body's got near)
        if(!onLegs && Vector3.Distance(from, goal) > 0.75f * unit) {
            kissLeanMiss = LoggingOn ? $"too far: {Vector3.Distance(from, goal) / unit:0.00} of a body away (0.75 at most), legs {legs}" : "too far";
            if(LoggingOn && (DateTime.UtcNow - kissFarLogged).TotalSeconds > 1) { kissFarLogged = DateTime.UtcNow; Log.Trace("kiss", $"too far to lean to: {Vector3.Distance(from, goal) / unit:0.00} of a body away (0.75 at most), legs {legs}"); }
            return false;
        }
        Phase(ref leanPhase, "lean: 3 reach, head");
        var aim = Vector3.Lerp(from, goal - hipsToGo - facing * (0.003f * unit), w);   // (the lips on the skin, pressed in a hair - eased there)

        // (a lick - kissLegsLick, Oral.cs: a lean of its own instead, its nod (kissLickNod) in this one's own axes)
        var lick = kissLegsLick;
        if(lick) KissLickLean(actor, body, pose, head, restHead, lips, aim, w,Vector3.Transform(kissLickNod, toMine) / rootScale, kissLickSway, lickReach);
        if(!lick) for(var pass = 0; pass < 4; pass++) KissReach(body, pose, head, restHead, lips, aim, w, KissChain.Length, pass < 3 ? 0.4f : 1f, 0f);
        // the head turned so the mouth faces the skin - never round by more than 35 degrees - then the back and the
        // neck take the lips back onto the spot
        if(!lick && KissMouth(pose, head, restHead, lips, out _, out var looks) && Read(pose, head, out var headPivot, out _)) {
            var turn = Quaternion.Identity;
            if(facing != Vector3.Zero) {
                var onto = -Vector3.Normalize(facing);
                var angle = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(looks), onto), -1f, 1f));
                const float most = 35f * MathF.PI / 180f;
                if(angle > 0.02f && float.IsFinite(angle)) turn = Quaternion.Slerp(Quaternion.Identity, FromTo(looks, onto), w * MathF.Min(1f, most / angle));
            }
            // the kissing itself: the head rolled side to side (and turned a little with it), nodded up and down - on
            // the spot: the lips are put back on it after
            if(tilt != Vector2.Zero) {
                var forward = SafeNormal(Vector3.Transform(looks, turn), Vector3.UnitZ);
                var right = SafeNormal(Vector3.Cross(Vector3.UnitY, forward), Vector3.UnitX);
                const float degree = MathF.PI / 180f;
                var about = Quaternion.CreateFromAxisAngle(forward, tilt.X * w * degree) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, tilt.X * 0.35f * w * degree) *
                    Quaternion.CreateFromAxisAngle(right, tilt.Y * w * degree);
                turn = Quaternion.Normalize(about * turn);
            }
            if(turn != Quaternion.Identity && float.IsFinite(turn.W) && float.IsFinite(turn.X)) {
                RotateSubtree(body, pose, head, headPivot, turn, kissTouched);
                for(var pass = 0; pass < 3; pass++) KissReach(body, pose, head, restHead, lips, aim, w, KissChain.Length - 1, pass < 2 ? 0.5f : 1f, 10f);
            }
        }
        Phase(ref leanPhase, "lean: 4 rock, arms");
        // (a bob: all of the above for the middle of it, the face down the shaft - then the body rocked for where it is now)
        if(!lick && kissBobStroke != Vector3.Zero) KissBobRock(body, pose, head, restHead, lips, Vector3.Transform(kissBobStroke, toMine) / rootScale * w);

        if(hasLeft && !holding[0] && Read(pose, armLeft, out var leftAt, out var leftNow)) RotateSubtree(body, pose, armLeft, leftAt, Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(armLeftWas * Quaternion.Inverse(leftNow)), armsKissHang), kissTouched);
        if(hasRight && !holding[1] && Read(pose, armRight, out var rightAt, out var rightNow)) RotateSubtree(body, pose, armRight, rightAt, Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(armRightWas * Quaternion.Inverse(rightNow)), armsKissHang), kissTouched);
        // (the holding hands: the body's leant away from under them - each arm bent and swung to put its palm back where it
        // was, the hand turned back as it was, the palm put back once more)
        for(var side = 0; side < 2; side++) {
            var upper = side == 0 ? armLeft : armRight;
            if(!holding[side] || upper < 0 || upper >= count) continue;
            kissArm.Touched.Clear();
            CarryReachOnce(pose, body, kissArm, upper, foreBone[side], handBone[side], side, palmWas[side]);
            if(Read(pose, handBone[side], out var wristNow, out var handNow)) {
                var back = Quaternion.Normalize(handWas[side] * Quaternion.Inverse(handNow));
                if(float.IsFinite(back.W) && float.IsFinite(back.X)) RotateSubtree(body, pose, handBone[side], wristNow, back, kissTouched);
            }
            CarryReachOnce(pose, body, kissArm, upper, foreBone[side], handBone[side], side, palmWas[side]);
            foreach(var index in kissArm.Touched) kissTouched.Add(index);
        }
        Phase(ref leanPhase, "lean: 5 done");
        KissDone(actor, body, pose, count);
        PhaseEnd(ref leanPhase);
        return true;
    }

    /// <summary>What's been turned and moved, kept track of (so it isn't added twice to a pose the game doesn't make
    /// again) - and the face's, the hair's, a hat's skeleton taken along with the head.</summary>
    private unsafe void KissDone(nint actor, Body body, hkaPose* pose, int count) {
        kissDone.Add(actor);
        BodyFor(actor).KissPosedFrame = renderFrame;
        NoteLowered(actor, kissTouched);
        foreach(var index in kissTouched) {
            if(index < 0 || index >= count) continue;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            body.Last[index] = new Written { Valid = true, Base = kissBefore[index], Result = *bone };
        }
        MoveHungSkeletons(actor, pose, kissBefore);
    }
}
