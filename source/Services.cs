using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace GrabbySlappy;

// Dalamud makes one with Create<T> to fill the static properties.
internal sealed class Services {
    [PluginService] public static IDalamudPluginInterface Interface { get; private set; } = null!;
    [PluginService] public static ICommandManager Commands { get; private set; } = null!;
    [PluginService] public static IObjectTable Objects { get; private set; } = null!;
    [PluginService] public static IPluginLog RawLog { get; private set; } = null!;
    [PluginService] public static INotificationManager Notifications { get; private set; } = null!;
    [PluginService] public static IChatGui Chat { get; private set; } = null!;
    [PluginService] public static IGameGui GameGui { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static IKeyState Keys { get; private set; } = null!;
    [PluginService] public static IGamepadState Pad { get; private set; } = null!;
    [PluginService] public static IGameInteropProvider Interop { get; private set; } = null!;
    [PluginService] public static ISigScanner Scanner { get; private set; } = null!;
    [PluginService] public static IClientState Client { get; private set; } = null!;
    [PluginService] public static ICondition Conditions { get; private set; } = null!;
    [PluginService] public static IDataManager Data { get; private set; } = null!;
    [PluginService] public static ITargetManager Targets { get; private set; } = null!;
    [PluginService] public static IGameConfig GameConfig { get; private set; } = null!;
    [PluginService] public static INamePlateGui NamePlates { get; private set; } = null!;
    [PluginService] public static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] public static ITextureReadbackProvider Readback { get; private set; } = null!;
    [PluginService] public static ITextureProvider Textures { get; private set; } = null!;
    [PluginService] public static IContextMenu ContextMenu { get; private set; } = null!;
    [PluginService] public static IDtrBar DtrBar { get; private set; } = null!;
}

/// <summary>Global gated plugin logger and debug-logging flag shared across game and worker threads.</summary>
internal static class Logging {
    internal static GatedLog Log { get; } = new(() => RawLog);
    private static volatile bool loggingOn;   // (set on the game's thread, read on the others too)

    /// <summary>Logging on (Settings.DebugLog) - off, the plugin logs nothing but errors.</summary>
    internal static bool LoggingOn { get => loggingOn; set => loggingOn = value; }
}

/// <summary>Prints plugin chat messages when unmuted and dispatches slash commands to the game chat box.</summary>
internal static class ChatLines {
    private static volatile bool chatQuiet;

    /// <summary>Settings.ChatMuted - the plugin's own chat lines (what a command did, and so on) not printed.</summary>
    internal static bool ChatQuiet { get => chatQuiet; set => chatQuiet = value; }

    /// <summary>A line in chat from the plugin - unless they're turned off (General tab).</summary>
    internal static void Say(string text) { if(!ChatQuiet) Chat.Print(text); }

    /// <summary>Runs a game text command (as if typed in the chat box).</summary>
    internal static unsafe void GameCommand(string command) {
        var ui = UIModule.Instance();
        if(ui == null) return;
        var text = Utf8String.FromString(command);
        ui->ProcessChatBoxEntry(text);
        text->Dtor(true);
    }
}
