using System;

namespace GrabbySlappy;

// How many are connected to the sync server now (its /health page) - asked every 30 s while a window showing it is open.
internal sealed class OnlineCount(ServerLink serverLink) {
    private static readonly System.Net.Http.HttpClient health = new(SyncEndpoint.CreateHandler()) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 4096 };   // ("ok 12": more than that isn't the count)
    private DateTime onlineAskedAt = DateTime.MinValue;
    private volatile string onlineText = "...";
    private volatile bool onlineAsking;

    internal string Text => onlineText;
    internal bool AskedInLastMinute => (DateTime.UtcNow - onlineAskedAt).TotalSeconds < 60;

    internal void ResetOnlineCount() {
        onlineAskedAt = DateTime.MinValue;
        onlineText = "...";
    }

    /// <summary>(A window showing it, every frame:) asked again if it's been 30 s.</summary>
    internal void KeepOnlineCount() {
        if(!onlineAsking && (DateTime.UtcNow - onlineAskedAt).TotalSeconds > 30) AskOnline();
    }

    internal void AskOnline() {
        if(onlineAsking) return;
        onlineAskedAt = DateTime.UtcNow;
        var endpoint = serverLink.Endpoint;
        if(endpoint == null) { onlineText = "invalid server"; return; }
        var url = endpoint.Health;
        onlineAsking = true;
        Background.Run("how many are online", async stopping => {
            try {
                var text = (await health.GetStringAsync(url, stopping)).Trim();
                if(endpoint == serverLink.Endpoint) onlineText = text.StartsWith("ok ", StringComparison.Ordinal) ? $"{text[3..]} online" : "?";
            } catch(Exception) {
                if(endpoint == serverLink.Endpoint) onlineText = "server not answering";
            } finally {
                onlineAsking = false;
            }
        });
    }
}
