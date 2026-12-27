using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Keys;

namespace GrabbySlappy;

// The number follows a binding between windows, even when they give it different names.
internal static class KeyList {
    internal delegate ref int Shortcut(Settings settings);
    internal delegate ref bool Mode(Settings settings);
    internal enum Extra { None, Grab, Target, LeftHand, Wheel }
    internal sealed record Row(int Number, string Id, Shortcut Field, bool Clearable = true, Extra With = Extra.None, Mode? Toggle = null);

    internal static Row Grab { get; } = new(1, nameof(Settings.Key), c => ref c.Key, false);
    internal static Row Group { get; } = new(2, nameof(Settings.GroupKey), c => ref c.GroupKey, false);
    internal static Row HandLock { get; } = new(3, nameof(Settings.HandLockKey), c => ref c.HandLockKey);
    internal static Row UpDownMirror { get; } = new(4, nameof(Settings.UpDownMirrorKey), c => ref c.UpDownMirrorKey);
    internal static Row HoldHands { get; } = new(5, nameof(Settings.HoldHandsKey), c => ref c.HoldHandsKey);
    internal static Row LetGo { get; } = new(6, nameof(Settings.LetGoKey), c => ref c.LetGoKey);
    internal static Row Undress { get; } = new(7, nameof(Settings.UndressKey), c => ref c.UndressKey, With: Extra.Grab);
    internal static Row Kiss { get; } = new(8, nameof(Settings.KissKey), c => ref c.KissKey, With: Extra.LeftHand, Toggle: c => ref c.KissToggle);
    internal static Row Crouch { get; } = new(9, nameof(Settings.CrouchKey), c => ref c.CrouchKey, With: Extra.Wheel);
    internal static Row LeftHand { get; } = new(10, nameof(Settings.LeftHandKey), c => ref c.LeftHandKey, false);
    internal static Row RightHand { get; } = new(11, nameof(Settings.RightHandKey), c => ref c.RightHandKey, false);
    internal static Row Slide { get; } = new(12, nameof(Settings.SlideKey), c => ref c.SlideKey, false);
    internal static Row Carry { get; } = new(13, nameof(Settings.CarryKey), c => ref c.CarryKey, With: Extra.Target);
    internal static Row Leash { get; } = new(14, nameof(Settings.LeashKey), c => ref c.LeashKey);
    internal static Row LipKiss { get; } = new(15, nameof(Settings.LipKissKey), c => ref c.LipKissKey, Toggle: c => ref c.LipKissToggle);
    internal static Row Hug { get; } = new(16, nameof(Settings.HugKey), c => ref c.HugKey, With: Extra.Target);
    internal static Row ToysStop { get; } = new(17, nameof(Settings.ToysStopKey), c => ref c.ToysStopKey);
    internal static Row PhoneAim { get; } = new(18, nameof(Settings.PhoneAimKey), c => ref c.PhoneAimKey);
    internal static Row Climax { get; } = new(19, nameof(Settings.ClimaxKey), c => ref c.ClimaxKey);
    internal static Row Cum { get; } = new(20, nameof(Settings.CumKey), c => ref c.CumKey);
    internal static Row CumAim { get; } = new(21, nameof(Settings.CumAimKey), c => ref c.CumAimKey);
    internal static Row Milk { get; } = new(22, nameof(Settings.MilkKey), c => ref c.MilkKey);
    internal static Row TailDrag { get; } = new(23, nameof(Settings.TailDragKey), c => ref c.TailDragKey, With: Extra.Target);
    internal static Row ToyMotion { get; } = new(24, nameof(Settings.ToyMotionKey), c => ref c.ToyMotionKey);

    private static readonly Row[] rows = [
        Grab, Group, HandLock, UpDownMirror, HoldHands, LetGo, Undress, Kiss, LipKiss, Crouch, LeftHand, RightHand,
        Slide, Carry, Leash, Hug, PhoneAim, ToysStop, Climax, Cum, CumAim, Milk, TailDrag, ToyMotion,
    ];

    internal static System.ReadOnlySpan<Row> All => rows;

    internal static Row For(int number) {
        foreach(var row in rows) if(row.Number == number) return row;
        return Grab;
    }
}

// Key settings can be combos: Alt + Shift + L, or just Alt + Shift. Stored in the same int as before - the low byte
// is the key (0: modifiers only), these bits the modifiers that go with it. An old single key (Alt, L...) still reads
// the same.
/// <summary>Reads keybind combos, tracks fresh key presses, captures new bindings, and enforces job and HUD conditions.</summary>
internal sealed partial class Keys {
    private readonly Settings config;

    internal Keys(Settings config) => this.config = config;

    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    // (a mouse button: straight from the mouse - the game's key state doesn't have them all; only with the game in front)
    internal static bool MouseKey(VirtualKey key) => key is VirtualKey.LBUTTON or VirtualKey.RBUTTON or VirtualKey.MBUTTON or VirtualKey.XBUTTON1 or VirtualKey.XBUTTON2;
    internal static bool MouseKeyDown(VirtualKey key) => (GetAsyncKeyState((int)key) & 0x8000) != 0 && GameInFront();
    internal static bool KeyDown(VirtualKey key) => MouseKey(key) ? MouseKeyDown(key) : Services.Keys.IsVirtualKeyValid(key) && Services.Keys[key];

    /// <summary>The game's window is the one in front (a click elsewhere isn't on the game).</summary>
    internal static bool GameInFront() {
        GetWindowThreadProcessId(GetForegroundWindow(), out var process);
        return process == (uint)Environment.ProcessId;
    }

    private const int ComboCtrl = 0x100, ComboShift = 0x200, ComboAlt = 0x400, ComboMods = ComboCtrl | ComboShift | ComboAlt;

    internal static int ModFlag(VirtualKey key) => key switch {
        VirtualKey.CONTROL or VirtualKey.LCONTROL or VirtualKey.RCONTROL => ComboCtrl,
        VirtualKey.SHIFT or VirtualKey.LSHIFT or VirtualKey.RSHIFT => ComboShift,
        VirtualKey.MENU or VirtualKey.LMENU or VirtualKey.RMENU => ComboAlt,
        _ => 0,
    };

    /// <summary>The modifiers a combo needs, and its key (0: none) - an old single modifier key counted as a modifier.</summary>
    internal static (int Mods, VirtualKey Key) SplitCombo(int combo) {
        var key = (VirtualKey)(combo & 0xFF);
        var mods = combo & ComboMods;
        if(ModFlag(key) is var flag and not 0) { mods |= flag; key = 0; }
        return (mods, key);
    }

    internal static int ModsDown() =>
        (KeyDown(VirtualKey.CONTROL) ? ComboCtrl : 0) | (KeyDown(VirtualKey.SHIFT) ? ComboShift : 0) | (KeyDown(VirtualKey.MENU) ? ComboAlt : 0);

    private bool keysOff;   // (the wrong job, the wrong HUD layout, the weapon out - KeyConditions.cs)
    internal bool Allowed => !keysOff;

    /// <summary>(The phone in Selfie) its aim key: every other key of ours on the same modifier / key off till it's put
    /// away - Shift for the aim, Shift for a kiss: only the aim. 0: none.</summary>
    private int phoneAimClaim;
    internal void Claim(int combo) => phoneAimClaim = combo;

    internal bool Down(int combo) => !typingNow && !keysOff && Held(combo);
    private bool Held(int combo) => ComboHeld(combo, phoneAimClaim);

    /// <summary>The toys' stop key works with keys off or with the phone's aim on the same modifier too. (While typing: <see cref="StopsWhileTyping"/>.)</summary>
    internal bool PanicKeyDown(int combo) => ComboHeld(combo, 0);

    /// <summary>Whether a stop key counts while you're typing: one with Ctrl or Alt, or a key text has no use for - the F keys, the mouse's
    /// middle and side buttons, Pause, Scroll Lock, Print, the media keys. A letter, Shift, Enter or an arrow is only typed. Ctrl and Alt
    /// both down may be AltGr, as an @ is typed on many keyboards: then only one that has both.</summary>
    /// <param name="down">The modifiers held now.</param>
    internal static bool StopsWhileTyping(int combo, int down) {
        const int altGr = ComboCtrl | ComboAlt;
        var (mods, key) = SplitCombo(combo);
        if((down & altGr) == altGr) return (mods & altGr) == altGr;
        return (mods & (ComboCtrl | ComboAlt)) != 0 || (int)key is >= 0x70 and <= 0x87 or >= 0x04 and <= 0x06 or 0x13 or 0x91 or 0x2C or >= 0xA6 and <= 0xB7;
    }

    private bool ComboHeld(int combo, int aim) {
        if(combo == 0) return false;
        var (mods, key) = SplitCombo(combo);
        if(aim != 0 && combo != aim) {
            var (aimMods, aimKey) = SplitCombo(aim);
            if((mods & aimMods) != 0 || (aimKey != 0 && key == aimKey)) return false;
        }
        var down = ModsDown();
        if((down & mods) != mods) return false;
        if(key == 0 ? mods == 0 : !ComboKeyDown(key, mods)) return false;
        // (another of your keys that's this one and more - Ctrl + 1 against 1, Alt + X against Alt - held whole: that one,
        // not this)
        foreach(var other in combosSet) {
            if(other == combo) continue;
            var (otherMods, otherKey) = SplitCombo(other);
            if((otherMods & mods) != mods || (key != 0 && otherKey != key)) continue;
            if(otherMods == mods && (key != 0 || otherKey == 0)) continue;   // (not more than this one)
            if((down & otherMods) == otherMods && (otherKey == 0 || ComboKeyDown(otherKey, otherMods))) return false;
        }
        return true;
    }

    /// <summary>A combo's key down: one with modifiers (or any, with Override game keybinds) read from Windows - the game's own
    /// state of it is cleared (ComboKeysTick).</summary>
    private bool ComboKeyDown(VirtualKey key, int mods) =>
        (mods != 0 || overridingGameKeybinds) && !MouseKey(key) ? (GetAsyncKeyState((int)key) & 0x8000) != 0 && GameInFront() : KeyDown(key);

    private bool overridingGameKeybinds;

    /// <summary>Every game tick, before the game reads its keys: a combo with modifiers held whole - its key kept from the
    /// game (Alt + Numpad 1 doesn't do what Numpad 1 does too). With Override game keybinds, single keys too. Not while you're
    /// typing or setting a key.</summary>
    internal void ComboKeysTick() {
        overridingGameKeybinds = config.OverrideGameKeybinds && config.Enabled && Client.IsLoggedIn;
        if(typingNow || keysOff || Capturing != 0 || !config.Enabled) return;
        var down = ModsDown();
        if(down == 0 && !overridingGameKeybinds) return;
        try {
            foreach(var combo in combosSet) {
                var (mods, key) = SplitCombo(combo);
                if(key == 0 || MouseKey(key)) continue;
                if(mods == 0 ? !overridingGameKeybinds : (down & mods) != mods) continue;
                if(Services.Keys.IsVirtualKeyValid(key) && Services.Keys[key]) Services.Keys[key] = false;
            }
        } catch(System.Exception ex) {
            Log.Warning($"[keys] combo keys: {ex}");
        }
    }

    private int[] combosSet = System.Array.Empty<int>();   // (every key you've set - Keys keeps it up to date)

    internal bool Binds(VirtualKey key) {
        foreach(var combo in combosSet) if(SplitCombo(combo).Key == key) return true;
        return false;
    }

    internal void NoteCombos() {
        var set = new List<int>(KeyList.All.Length);
        foreach(var row in KeyList.All) {
            var one = row.Field(config);
            if(one != 0 && !set.Contains(one)) set.Add(one);
        }
        combosSet = set.ToArray();
    }

    internal static string ComboLabel(int combo) {
        if(combo == 0) return "Not set";
        var (mods, key) = SplitCombo(combo);
        var parts = new List<string>();
        if((mods & ComboCtrl) != 0) parts.Add("Ctrl");
        if((mods & ComboShift) != 0) parts.Add("Shift");
        if((mods & ComboAlt) != 0) parts.Add("Alt");
        if(key != 0) parts.Add(KeyLabel(key));
        return string.Join(" + ", parts);
    }

    // ---- typing: the game's chat box (or any text field of its), or one of ours / another plugin's
    private bool typingNow;
    internal bool Typing => typingNow;

    internal void FrameStart() {
        UpdateTyping();   // (typing in the chat box: only the toys' stop key)
        keysOff = !KeysAllowedNow();
        NoteCombos();
    }

    /// <summary>Every frame (UI, first): whether you're typing somewhere.</summary>
    private unsafe void UpdateTyping() {
        var typing = false;
        try {
            if(Dalamud.Bindings.ImGui.ImGui.GetIO().WantTextInput) typing = true;
            var atk = FFXIVClientStructs.FFXIV.Client.UI.RaptureAtkModule.Instance();
            if(!typing && atk != null && atk->AtkModule.IsTextInputActive()) typing = true;
        } catch(System.Exception) { }
        typingNow = typing;
    }

    // ---- hold or toggle: a toggle key is pressed once on, once off
    internal sealed class KeyMode {
        internal bool Was { get; set; }
        internal bool On { get; set; }
    }

    /// <summary>The key's on now: held (hold), or pressed on and not off again yet (toggle).</summary>
    internal bool KeyOn(KeyMode mode, int combo, bool toggle) {
        var down = combo != 0 && Capturing == 0 && Down(combo);
        if(!toggle) { mode.On = false; mode.Was = down; return down; }
        if(down && !mode.Was) mode.On = !mode.On;
        mode.Was = down;
        if(combo == 0) mode.On = false;
        return mode.On;
    }

    // ---- setting one: hold the keys - a key with the modifiers held sets it at once; only modifiers: set when let go
    internal int Capturing { get; private set; }
    internal void Capture(int which) => Capturing = which;
    private int captureMods;

    /// <summary>While a key setting is being set: the combo so far ("Alt + Shift + ..."), or the one chosen (Done).</summary>
    private int captureFor;          // (which setting's being set - a new one: the mouse has to be let go of first)
    private bool captureArmed;
    internal int CaptureMouseGuard { get; private set; }  // (a mouse button was just set: its letting go isn't a click on the setting's button again)
    private static readonly VirtualKey[] MouseKeys = { VirtualKey.LBUTTON, VirtualKey.RBUTTON, VirtualKey.MBUTTON, VirtualKey.XBUTTON1, VirtualKey.XBUTTON2 };

    /// <summary>No longer waiting for a key (its windows closed): what it had so far forgotten too, or the next one starts with it.</summary>
    internal void Cancel() {
        Capturing = 0;
        captureMods = 0; captureFor = 0; captureArmed = false;
    }

    internal void CaptureGuardTick() {
        if(CaptureMouseGuard <= 0) return;
        foreach(var button in MouseKeys) if(MouseKeyDown(button)) { CaptureMouseGuard = 3; return; }
        CaptureMouseGuard--;
    }

    internal (bool Done, bool Cancelled, int Combo) CaptureCombo() {
        if(KeyDown(VirtualKey.ESCAPE)) { captureMods = 0; captureFor = 0; return (true, true, 0); }
        var mods = ModsDown();
        // a mouse button: any of them - once the click that started this has been let go of
        if(Capturing != captureFor) { captureFor = Capturing; captureArmed = false; }
        var pressed = (VirtualKey)0;
        foreach(var button in MouseKeys) if(MouseKeyDown(button)) { pressed = button; break; }
        if(!captureArmed) { if(pressed == 0) captureArmed = true; }
        else if(pressed != 0) {
            captureMods = 0; captureFor = 0; CaptureMouseGuard = 3;
            return (true, false, (int)pressed | mods);
        }
        foreach(var key in Services.Keys.GetValidVirtualKeys()) {
            if(MouseKey(key) || key == VirtualKey.ESCAPE || ModFlag(key) != 0 || !Services.Keys[key]) continue;
            var chosen = (int)key | mods;
            captureMods = 0; captureFor = 0;
            return (true, false, chosen);
        }
        captureMods |= mods;
        if(mods == 0 && captureMods != 0) {
            var chosen = captureMods;
            captureMods = 0; captureFor = 0;
            return (true, false, chosen);
        }
        return (false, false, captureMods);
    }

    // Two commands can have the same combo. Each gets the press.
    private readonly bool[] wasDown = new bool[KeyList.All.Length];

    /// <summary>Pressed just now: once for each press. Asked every frame, by one: held since you were typing, setting a key or had the keys off, it
    /// isn't a new press.</summary>
    internal bool Pressed(KeyList.Row binding) {
        ref var was = ref wasDown[binding.Number - 1];
        var down = Held(binding.Field(config));
        var pressed = down && !was && Capturing == 0 && !typingNow && !keysOff;
        was = down || Capturing != 0;   // (the key being set is held as it's set: used up, till it's let go of)
        return pressed;
    }

    internal readonly record struct CommandPresses(bool Carry, bool Leash, bool Hug, bool Climax, bool Cum, bool CumAim, bool TailDrag);

    internal CommandPresses ReadCommands() {
        // Every one is asked, whether it may do something now or not: a key still held afterwards isn't a new press.
        var pressed = new CommandPresses(Pressed(KeyList.Carry), Pressed(KeyList.Leash), Pressed(KeyList.Hug),
            Pressed(KeyList.Climax), Pressed(KeyList.Cum), Pressed(KeyList.CumAim), Pressed(KeyList.TailDrag));
        return !config.Enabled || Objects.LocalPlayer == null ? default : pressed;
    }
}
