namespace GrabbySlappy;

internal sealed partial class Keys {
    // Two commands can have the same combo. Each gets the press.
    private readonly bool[] wasDown = new bool[KeyList.All.Length];

    private bool Pressed(KeyList.Row binding) {
        ref var was = ref wasDown[binding.Number - 1];
        var down = Capturing == 0 && Held(binding.Field(config));
        var pressed = down && !was;
        was = down;
        return pressed;
    }

    internal readonly record struct CommandPresses(bool Carry, bool Leash, bool Hug, bool Climax, bool Cum, bool CumAim, bool TailDrag);

    internal CommandPresses ReadCommands() {
        // Keep track even while typing or with keys off. A key still held afterwards isn't a new press.
        var pressed = new CommandPresses(Pressed(KeyList.Carry), Pressed(KeyList.Leash), Pressed(KeyList.Hug),
            Pressed(KeyList.Climax), Pressed(KeyList.Cum), Pressed(KeyList.CumAim), Pressed(KeyList.TailDrag));
        return Typing || !Allowed || !config.Enabled || Objects.LocalPlayer == null ? default : pressed;
    }
}

public sealed partial class Plugin {
    private void UpdateCommandKeys() {
        var pressed = keys.ReadCommands();
        if(pressed.Climax) ClimaxCommand();
        if(pressed.Cum) CumCommand();
        if(pressed.CumAim) CumAimCommand();
        if(pressed.Carry) carrying.CarryCommand();
        if(pressed.TailDrag) TailDragCommand();
        if(pressed.Leash) LeashCommand(null);
        if(pressed.Hug) HugCommand();
    }
}
