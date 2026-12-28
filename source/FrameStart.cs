using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

/// <summary>What a frame of the windows begins with: the mouse, the screen, the keys.</summary>
internal sealed class FrameStart(Settings config, MouseOwner mouseOwner, LeashMouse leashMouse, Perf perf, PerfWindowView perfWindow, Keys keys, Phone phone, ClimaxHearts hearts,
    DevWindow devWindow, TuningWindow tuningWindow, SettingsWindow settingsWindow, OptionsWindow optionsWindow, IntroWindow introWindow) {
    internal void Run() {
        if(mouseOwner is { Dragging: not null, ByHand: false }) mouseOwner.Buttons(ImGui.IsMouseDown(ImGuiMouseButton.Left), ImGui.IsMouseDown(ImGuiMouseButton.Right));
        leashMouse.BeginFrame(MouseKeyDown(Dalamud.Game.ClientState.Keys.VirtualKey.LBUTTON), ImGui.IsMouseClicked(ImGuiMouseButton.Left));
        perf.PerfFrame(perfWindow.IsOpen);
        var view = Dalamud.Bindings.ImGui.ImGui.GetMainViewport();
        Unseen.Screen(view.Pos, view.Size);
        keys.FrameStart();
        devWindow.CloseForOthers();
        tuningWindow.CloseForOthers();
        // (every window with the keybinds in it closed while it waited for a key: not waiting any more - or no key of ours
        // works. The options window (/slappy settings) and the introduction show them too, without the main window up)
        // (nor with one set where there's no window: the phone bar's aim key, the climax heart's right-click popup)
        var setElsewhere = keys.Capturing == KeyList.PhoneAim.Number ? phone.IsOut && !GameGui.GameUiHidden
            : (keys.Capturing == KeyList.Climax.Number || keys.Capturing == KeyList.Cum.Number || keys.Capturing == KeyList.CumAim.Number) && hearts.BindingOpen;
        if(keys.Capturing != 0 && !setElsewhere && !settingsWindow.IsOpen && !optionsWindow.IsOpen && !introWindow.IsOpen) keys.Cancel();
        UseMoreArmExamples(config.MoreArmExamples);
    }
}
