using System;
using System.Numerics;
using Dalamud.Game.ClientState.Keys;
using RenderCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Camera;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>Your hands on the wheel: the keys and the walking that drive your kart.</summary>
internal sealed class RaceKeys(GameParts parts, GameHub games) : Game(parts, games) {
    private float raceGas, raceSteer; private float raceGasKeys, raceSteerKeys; private bool raceSlides; private bool raceBurns; internal bool[] raceUse { get; } = new bool[2]; private readonly bool[] raceUseWas = new bool[2]; private double raceWalkedAt = -9;
    internal GameKeyboard Keyboard { get; private set; } = GameKeyboard.Current(1);

    /// <summary>(The game's asked which way you walk) It's the kart you mean. True: nothing left of it for your feet.</summary>
    internal unsafe bool RaceWalks(float* left, float* forward, float* turn, bool more) {
        if(!Games.Races.Camera.RaceSits) return false; if(!more) (raceGas, raceSteer, raceWalkedAt) = (Math.Clamp(*forward, -1, 1), Math.Clamp(*left + *turn, -1, 1), Games.Races.RaceNow); else if(*forward > .1f) raceGas = 1; (*left, *forward, *turn) = (0, 0, 0); return true;
    }
    /// <summary>Read the kart controls before the game handles the same keys.</summary>
    internal void RaceKeysTick() {
        if(Games.Races.raceMine.Length == 0) return;
        var layout = GameKeyboard.Current(config.RpGameKeyboard);
        // A held steering key can become the first item key when the layout changes.
        if(layout != Keyboard) raceUseWas[0] = true;
        Keyboard = layout;
        var ours = Games.Races.Camera.RaceSits && config.Enabled && !typingNow && CapturingKey == 0 && GameInFront(); if(!ours) { (raceGas, raceSteer, raceGasKeys, raceSteerKeys, raceSlides, raceBurns) = (0, 0, 0, 0, false, false); return; }
        bool Down(VirtualKey key) { var down = (GetAsyncKeyState((int)key) & 0x8000) != 0; if(down && GrabbySlappy.Services.Keys.IsVirtualKeyValid(key) && GrabbySlappy.Services.Keys[key]) GrabbySlappy.Services.Keys[key] = false; return down; }
        bool Held(Dalamud.Game.ClientState.GamePad.GamepadButtons b) => Pad.Raw(b) > 0; raceSlides = Down(VirtualKey.SPACE) | Held(Dalamud.Game.ClientState.GamePad.GamepadButtons.R2); raceBurns = Down(VirtualKey.SHIFT) | Down(VirtualKey.LSHIFT) | Held(Dalamud.Game.ClientState.GamePad.GamepadButtons.L2);
        for(var i = 0; i < 2; i++) { var use = i == 0 ? Down(layout.Item) | Held(Dalamud.Game.ClientState.GamePad.GamepadButtons.L1) : Down(VirtualKey.E) | Held(Dalamud.Game.ClientState.GamePad.GamepadButtons.R1); if(use && !raceUseWas[i]) raceUse[i] = true; raceUseWas[i] = use; }
        (raceGasKeys, raceSteerKeys) = (0, 0);
        // Keep normal game movement in Auto on QWERTY. Explicit overrides and AZERTY
        // must also work when the game's own movement bindings differ.
        if(!walkHook || config.RpGameKeyboard is 1 or 2 || layout.Forward == VirtualKey.Z) {
            raceGasKeys = (Down(layout.Forward) || Down(VirtualKey.UP) ? 1 : 0) - (Down(VirtualKey.S) || Down(VirtualKey.DOWN) ? 1 : 0);
            raceSteerKeys = (Down(layout.Left) || Down(VirtualKey.LEFT) ? 1 : 0) - (Down(VirtualKey.D) || Down(VirtualKey.RIGHT) ? 1 : 0);
        }
    }
    /// <summary>(Out of it) hands off the wheel.</summary>
    internal void RaceLetsGo() => (raceGas, raceSteer, raceGasKeys, raceSteerKeys, raceSlides) = (0, 0, 0, 0, false);
    private RaceInput? raceTestInput;                           // (the tests: at the wheel instead of you)
    internal RaceInput RaceDrives() { if(raceTestInput is { } t) return t; if(Games.Races.RaceNow - raceWalkedAt > .3) (raceGas, raceSteer) = (0, 0); var wobble = tipsy.Drunk > .05f ? MathF.Sin((float)RpClock * 1.9f) * .45f * tipsy.Drunk : 0; return new RaceInput { Gas = !walkHook || raceGasKeys != 0 ? raceGasKeys : raceGas, Steer = Math.Clamp((!walkHook || raceSteerKeys != 0 ? raceSteerKeys : raceSteer) + wobble, -1, 1), Slide = raceSlides, Nitro = raceBurns }; }
}
