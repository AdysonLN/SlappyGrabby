using Dalamud.Game.ClientState.Keys;

namespace GrabbySlappy;

/// <summary>Maps the movement and item keys of minigames to the selected keyboard layout.</summary>
internal sealed class GameKeyboard {
    private static readonly GameKeyboard qwerty = new(false), azerty = new(true);

    private GameKeyboard(bool french) {
        Forward = french ? VirtualKey.Z : VirtualKey.W;
        Left = french ? VirtualKey.Q : VirtualKey.A;
        Item = french ? VirtualKey.A : VirtualKey.Q;
    }

    internal VirtualKey Forward { get; }
    internal VirtualKey Left { get; }
    internal VirtualKey Item { get; }
    internal string GasLabel => Forward == VirtualKey.Z ? "Z" : "W";
    internal string SteerLabel => Left == VirtualKey.Q ? "Q D" : "A D";
    internal string ItemLabel => Item == VirtualKey.A ? "A" : "Q";
    internal string ItemsLabel => Item == VirtualKey.A ? "A E" : "Q E";

    // On the game thread, translate the physical US W, A and Q positions to virtual keys.
    // Check the whole swap so other layouts keep the previous default.
    internal static GameKeyboard Current(int mode) => mode is 1 or 2
        ? Select(mode, 0, 0, 0)
        : Select(mode, Keys.MapVirtualKeyW(0x11, 1), Keys.MapVirtualKeyW(0x1e, 1), Keys.MapVirtualKeyW(0x10, 1));

    internal static GameKeyboard Select(int mode, uint forward, uint left, uint item) =>
        mode == 2 || (mode != 1 && forward == 'Z' && left == 'Q' && item == 'A') ? azerty : qwerty;
}
