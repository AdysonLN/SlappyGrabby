namespace GrabbySlappy;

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
