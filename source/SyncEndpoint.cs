using System;
using System.Net.Http;

namespace GrabbySlappy;

/// <summary>Validates and parses the sync relay WebSocket URL, deriving its HTTPS health endpoint and HTTP handler.</summary>
internal sealed class SyncEndpoint {
    internal const int MaxLength = 200;
    internal const string DefaultServer = "wss://sync.slappygrabby.com/ws";
    internal const string InvalidServer = "Invalid sync server. Use a wss:// address without credentials, query or fragment.";

    internal Uri Socket { get; }
    internal Uri Health { get; }

    private SyncEndpoint(Uri socket) {
        Socket = socket;
        Health = new UriBuilder(socket) { Scheme = Uri.UriSchemeHttps, Path = "/health" }.Uri;
    }
    
    internal static SyncEndpoint? Parse(string? value) {
        if(value == string.Empty) value = DefaultServer;
        if(value == null || value.Length > MaxLength || !value.StartsWith("wss://", StringComparison.OrdinalIgnoreCase)) return null;
        foreach(var c in value)
            if(char.IsWhiteSpace(c) || char.IsControl(c) || c is '\\' or '?' or '#') return null;

        var authority = value.AsSpan("wss://".Length);
        var slash = authority.IndexOf('/');
        if(slash >= 0) authority = authority[..slash];
        if(authority.IsEmpty || authority[^1] == ':' || authority.ContainsAny('@', '%')) return null;

        if(!Uri.TryCreate(value, UriKind.Absolute, out var uri) || !uri.IsWellFormedOriginalString()
            || uri.Scheme != "wss" || uri.UserInfo.Length != 0 || uri.Port is < 1 or > 65535
            || uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
            return null;
        if(uri.HostNameType == UriHostNameType.IPv4) {
            var port = authority.IndexOf(':');
            if(!(port < 0 ? authority : authority[..port]).SequenceEqual(uri.Host)) return null;
        }
        try {
            if(uri.HostNameType == UriHostNameType.Dns)
                _ = new System.Globalization.IdnMapping { UseStd3AsciiRules = true }.GetAscii(uri.Host);
            return new SyncEndpoint(uri);
        } catch(Exception ex) when(ex is ArgumentException or UriFormatException) {
            return null;
        }
    }
    
    internal static SocketsHttpHandler CreateHandler() => new() { AllowAutoRedirect = false, UseCookies = false };
}
