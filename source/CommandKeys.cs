namespace GrabbySlappy;

// Keys that do what a command does: the carry key (/slappy carry - your target picked up, or put down), the tail key
// (/slappy tail - your target dragged along by the tail, or let go) and the leash key (/slappy leash - the leash menu).
// Once per press.
public sealed partial class Plugin {
    private bool carryKeyWas, leashKeyWas, hugKeyWas, climaxKeyWas, cumKeyWas, cumAimKeyWas, tailDragKeyWas;

    private void UpdateCommandKeys() {
        var carry = config.CarryKey != 0 && CapturingKey == 0 && ComboDown(config.CarryKey);
        var leash = config.LeashKey != 0 && CapturingKey == 0 && ComboDown(config.LeashKey);
        var carryPressed = carry && !carryKeyWas;
        var leashPressed = leash && !leashKeyWas;
        var hug = config.HugKey != 0 && CapturingKey == 0 && ComboDown(config.HugKey);
        var hugPressed = hug && !hugKeyWas;
        hugKeyWas = hug;
        carryKeyWas = carry;
        leashKeyWas = leash;
        bool Pressed(int combo, ref bool was) { var down = combo != 0 && CapturingKey == 0 && ComboDown(combo); var pressed = down && !was; was = down; return pressed; }
        var climaxPressed = Pressed(config.ClimaxKey, ref climaxKeyWas);
        var cumPressed = Pressed(config.CumKey, ref cumKeyWas);
        var cumAimPressed = Pressed(config.CumAimKey, ref cumAimKeyWas);
        var tailDragPressed = Pressed(config.TailDragKey, ref tailDragKeyWas);
        if(!config.Enabled || Objects.LocalPlayer == null) return;
        if(climaxPressed) ClimaxCommand();
        if(cumPressed) CumCommand();
        if(cumAimPressed) CumAimCommand();
        if(carryPressed) carrying.CarryCommand();
        if(tailDragPressed) TailDragCommand();
        if(leashPressed) leashCommands.LeashCommand(null);
        if(hugPressed) HugCommand();
    }
}
