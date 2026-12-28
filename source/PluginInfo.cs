namespace GrabbySlappy;

/// <summary>Build version string and community, support, and repository links for the plugin.</summary>
internal static class PluginInfo {
    /// <summary>This build's version (x.x.xxx).</summary>
    internal static readonly string BuildVersion = typeof(Plugin).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    internal const string DiscordInvite = "https://discord.gg/bKswgraKvh";
    internal const string KofiLink = "https://ko-fi.com/candyappleffxiv";
    internal const string KofiTip = "Slappy & Grabby is free, but development takes time and running the server costs money. Please consider supporting!";
    internal const string Repository = "https://github.com/CandyAppleUwU/SlappyGrabby";
}
