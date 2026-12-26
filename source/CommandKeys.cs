namespace GrabbySlappy;

// Keys that do what a command does: the carry key (/slappy carry - your target picked up, or put down), the tail key
// (/slappy tail - your target dragged along by the tail, or let go) and the leash key (/slappy leash - the leash menu).
// Once per press.
public sealed partial class Plugin {
    private bool carryKeyWas, leashKeyWas, hugKeyWas, climaxKeyWas, cumKeyWas, cumAimKeyWas, tailDragKeyWas;

    private void UpdateCommandKeys() {
        // Keep track even while typing or with keys off. A key still held afterwards isn't a new press.
        bool Pressed(int combo, ref bool was) {
            var down = CapturingKey == 0 && ComboHeld(combo, phoneAimClaim);
            var pressed = down && !was;
            was = down;
            return pressed;
        }
        var carryPressed = Pressed(config.CarryKey, ref carryKeyWas);
        var leashPressed = Pressed(config.LeashKey, ref leashKeyWas);
        var hugPressed = Pressed(config.HugKey, ref hugKeyWas);
        var climaxPressed = Pressed(config.ClimaxKey, ref climaxKeyWas);
        var cumPressed = Pressed(config.CumKey, ref cumKeyWas);
        var cumAimPressed = Pressed(config.CumAimKey, ref cumAimKeyWas);
        var tailDragPressed = Pressed(config.TailDragKey, ref tailDragKeyWas);
        if(typingNow || keysOff || !config.Enabled || Objects.LocalPlayer == null) return;
        if(climaxPressed) ClimaxCommand();
        if(cumPressed) CumCommand();
        if(cumAimPressed) CumAimCommand();
        if(carryPressed) carrying.CarryCommand();
        if(tailDragPressed) TailDragCommand();
        if(leashPressed) LeashCommand(null);
        if(hugPressed) HugCommand();
    }
}
