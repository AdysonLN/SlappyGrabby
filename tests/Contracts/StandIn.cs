using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;

namespace GrabbySlappy.Tests;

/// <summary>Something that says it's a Dalamud service (or one of the game's characters): answers with what it's been told
/// to, else with nothing (an empty text, 0, another stand-in - or null, where the service says it may be null).</summary>
public class StandIn : DispatchProxy {
    public delegate object? Answer(MethodInfo method, object?[] args);

    /// <summary>What every one of them answers, by "Type.Member" (a property by its own name).</summary>
    public static readonly ConcurrentDictionary<string, Answer> Answers = new();

    private readonly ConcurrentDictionary<MethodInfo, object?> given = new();
    private IReadOnlyDictionary<string, Answer>? own;

    /// <param name="own">What this one answers, by member.</param>
    public static object Make(Type service, IReadOnlyDictionary<string, Answer>? own = null) {
        var one = Create(service, typeof(StandIn));
        ((StandIn)one).own = own;
        return one;
    }
    public static T Make<T>(IReadOnlyDictionary<string, Answer>? own = null) where T : class => (T)Make(typeof(T), own);

    /// <summary>What answering has left for the garbage collector on this thread so far: none of it the plugin's (tests/Garbage).</summary>
    [ThreadStatic] public static long Bytes;

    protected override object? Invoke(MethodInfo? method, object?[]? args) {
        var from = GC.GetAllocatedBytesForCurrentThread();
        try { return Answered(method, args); }
        finally { Bytes += GC.GetAllocatedBytesForCurrentThread() - from + (args is { Length: > 0 } ? 24 + 32 * args.Length : 24); }
    }

    private object? Answered(MethodInfo? method, object?[]? args) {
        args ??= [];
        var name = method!.Name;
        if(method.IsSpecialName && name.Length > 4 && name[3] == '_') name = name[4..];   // (get_, set_)
        if(own?.TryGetValue(name, out var answer) == true || Answers.TryGetValue(method.DeclaringType!.Name + "." + name, out answer)) return answer(method, args);
        return given.GetOrAdd(method, Nothing);
    }

    private static object? Nothing(MethodInfo method) {
        var type = method.ReturnType;
        if(type == typeof(void)) return null;
        if(type == typeof(string)) return string.Empty;
        if(type.IsValueType) return Activator.CreateInstance(type);
        if(new NullabilityInfoContext().Create(method.ReturnParameter).ReadState == NullabilityState.Nullable) return null;
        if(type.IsArray) return Array.CreateInstance(type.GetElementType()!, 0);
        return type.IsInterface ? Make(type) : null;
    }
}
