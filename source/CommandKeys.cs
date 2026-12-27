namespace GrabbySlappy;

/// <summary>Reads keybind combos, tracks fresh key presses, captures new bindings, and enforces job and HUD conditions.</summary>
internal sealed partial class Keys {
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

/// <summary>Keys that do what a command does.</summary>
internal sealed class CommandKeys(Keys keys, ClimaxHearts hearts, Carrying carrying, TailDrag tailDrag, LeashCommands leashCommands, Hugging hugging) {
    internal void Update() {
        var pressed = keys.ReadCommands();
        if(pressed.Climax) hearts.ClimaxCommand();
        if(pressed.Cum) hearts.CumCommand();
        if(pressed.CumAim) hearts.CumAimCommand();
        if(pressed.Carry) carrying.CarryCommand();
        if(pressed.TailDrag) tailDrag.Command();
        if(pressed.Leash) leashCommands.LeashCommand(null);
        if(pressed.Hug) hugging.Start();
    }
}
