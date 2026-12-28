using System;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

/// <summary>The little panel with the keys while a ball or a dart is aimed.</summary>
internal sealed class BallKeys(Settings config, Action save) {
    private readonly GameView dartHelp = new("darthelp"), ballHelp = new("ballhelp");

    /// <summary>True: the mouse is on it, not on what's aimed at.</summary>
    internal bool Draw(bool dart, bool shoot, string title, string? why, float scale) {
        GamePanels.Controls(ImGui.GetBackgroundDrawList(), dart ? dartHelp : ballHelp, config, save, GameRoom.Now,
            title, scale, 1, why ?? "", ("LMB", shoot ? "Shoot" : "Throw"), ("RMB", "Cancel"));
        return GamePanels.ControlsOver;
    }
}
