using System;
using System.Runtime.CompilerServices;
using Dalamud.Plugin.Services;

namespace GrabbySlappy;

/// <summary>Log gate that enables interpolated log formatting only when debug logging is turned on.</summary>
internal readonly struct WhenLogging : ILogGate { public static bool On => Logging.LoggingOn; }

// Two logs. Dalamud's stays quiet unless logging is on (the dev window, or "/slappy debug" for anyone chasing a bug) - errors
// always get through. The support log (SupportLog.cs) always has what was done, warnings and errors, and the rest too with logging on.
// Write $"..." right in the call: what's put together before it is hidden in the support log (LogLine.cs).
public sealed class GatedLog {
    private readonly Func<IPluginLog> raw;
    public GatedLog(Func<IPluginLog> raw) => this.raw = raw;

    // ---------------------------------------------------------------- what didn't work

    internal void Warning(LogLine<Always> line) {
        if(Logging.LoggingOn) raw().Warning(line.Whole);
        Keep(SupportLog.Kind.Warning, line);
    }
    internal void Warning(string text, [CallerArgumentExpression(nameof(text))] string written = "") {
        if(Logging.LoggingOn) raw().Warning(text);
        Keep(SupportLog.Kind.Warning, text, written);
    }
    internal void Warning(Exception ex, LogLine<Always> line) {
        raw().Warning(ex, line.Whole);
        Keep(SupportLog.Kind.Warning, line, ex: ex);
    }
    internal void Warning(Exception ex, string text, [CallerArgumentExpression(nameof(text))] string written = "") {
        raw().Warning(ex, text);
        Keep(SupportLog.Kind.Warning, text, written, ex);
    }
    internal void Error(LogLine<Always> line) {
        raw().Error(line.Whole);
        Keep(SupportLog.Kind.Error, line);
    }
    internal void Error(string text, [CallerArgumentExpression(nameof(text))] string written = "") {
        raw().Error(text);
        Keep(SupportLog.Kind.Error, text, written);
    }
    internal void Error(Exception ex, LogLine<Always> line) {
        raw().Error(ex, line.Whole);
        Keep(SupportLog.Kind.Error, line, ex: ex);
    }
    internal void Error(Exception ex, string text, [CallerArgumentExpression(nameof(text))] string written = "") {
        raw().Error(ex, text);
        Keep(SupportLog.Kind.Error, text, written, ex);
    }

    // ---------------------------------------------------------------- what happened: always in the support log

    /// <summary>Somebody did something.</summary>
    internal void Act(string area, LogLine<Always> line) => Happened(SupportLog.Kind.Act, area, line);
    /// <summary>Something the plugin did, worth a line in every support log. Not for what comes every frame.</summary>
    internal void Event(string area, LogLine<Always> line) => Happened(SupportLog.Kind.Event, area, line);
    internal void Event(string area, string text, [CallerArgumentExpression(nameof(text))] string written = "") {
        if(Logging.LoggingOn) raw().Information($"[{area}] {text}");
        Keep(SupportLog.Kind.Event, text, written, area: area);
    }
    private void Happened(SupportLog.Kind kind, string area, LogLine<Always> line) {
        if(Logging.LoggingOn) raw().Information($"[{area}] {line.Whole}");
        Keep(kind, line, area);
    }

    // ---------------------------------------------------------------- only with logging on

    /// <summary>What's going on, nothing wrong with it - by what it's about. (A warning is for what didn't work. Not Debug: Dalamud leaves that out unless told.)</summary>
    internal void Trace(string area, LogLine<WhenLogging> line) {
        if(!line.Built) return;
        raw().Information($"[{area}] {line.Whole}");
        Keep(SupportLog.Kind.Detail, line, area);
    }
    internal void Trace(string area, string text, [CallerArgumentExpression(nameof(text))] string written = "") {
        if(!Logging.LoggingOn) return;
        raw().Information($"[{area}] {text}");
        Keep(SupportLog.Kind.Detail, text, written, area: area);
    }
    internal void Information(LogLine<WhenLogging> line) {
        if(!line.Built) return;
        raw().Information(line.Whole);
        Keep(SupportLog.Kind.Detail, line);
    }
    internal void Information(string text, [CallerArgumentExpression(nameof(text))] string written = "") {
        if(!Logging.LoggingOn) return;
        raw().Information(text);
        Keep(SupportLog.Kind.Detail, text, written);
    }
    internal void Debug(LogLine<WhenLogging> line) {
        if(!line.Built) return;
        raw().Debug(line.Whole);
        Keep(SupportLog.Kind.Detail, line);
    }
    internal void Debug(string text, [CallerArgumentExpression(nameof(text))] string written = "") {
        if(!Logging.LoggingOn) return;
        raw().Debug(text);
        Keep(SupportLog.Kind.Detail, text, written);
    }

    // ---------------------------------------------------------------- into the support log

    private static void Keep<TGate>(SupportLog.Kind kind, LogLine<TGate> line, string? area = null, Exception? ex = null) where TGate : struct, ILogGate =>
        SupportLog.Now?.Line(kind, area, line.ForSupport, line.Shape, ex);
    private static void Keep(SupportLog.Kind kind, string text, string written, Exception? ex = null, string? area = null) =>
        SupportLog.Now?.Line(kind, area, PlainLine.ForSupport(text, written), written.GetHashCode(), ex);
}
