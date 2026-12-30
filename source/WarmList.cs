using System;
using System.Collections.Generic;
using System.Reflection;

namespace GrabbySlappy;

/// <summary>What there is to compile ahead (Warm.cs): ours, and a library's.</summary>
internal static class WarmList {
    /// <summary>Methods worth compiling ahead, including generics made with structs.</summary>
    /// <returns>With the types a generic one is made with.</returns>
    internal static List<(MethodBase Method, RuntimeTypeHandle[]? With)> WarmMethods(Assembly of) {
        var found = new List<(MethodBase Method, RuntimeTypeHandle[]? With, int Size)>();
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach(var type in of.GetTypes()) {
            if(type.ContainsGenericParameters) continue;
            foreach(var member in type.GetMembers(all))
                if(member is MethodBase { IsAbstract: false, ContainsGenericParameters: false } method && method.GetMethodBody()?.GetILAsByteArray() is { } code) {
                    // Tiny field accessors normally inline. Record formatting and copies are often never called.
                    if(method.IsSpecialName && code.Length <= 8 && (method.Name.StartsWith("get_", StringComparison.Ordinal) || method.Name.StartsWith("set_", StringComparison.Ordinal))) continue;
                    if(method.Name is "PrintMembers" or "ToString" or "<Clone>$" or "Deconstruct" &&
                       method.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false)) continue;
                    found.Add((method, null, code.Length));
                }
        }
        static bool Struct(Type t) => t.IsValueType;
        var generic = new HashSet<Type>();
        void Made(MethodBase method, Type? type) {
            Type[] with = [.. type is { IsConstructedGenericType: true } ? type.GetGenericArguments() : [], .. method.IsGenericMethod ? method.GetGenericArguments() : []];
            if(!method.IsAbstract && !method.ContainsGenericParameters && Array.Exists(with, Struct)) found.Add((method, Array.ConvertAll(with, w => w.TypeHandle), 0));
        }
        // (the metadata's tables of what's used of other types, MemberRef, and of generic methods, MethodSpec: each to its end)
        foreach(var table in new[] { 0x0A000000, 0x2B000000 })
            for(var row = 1; ; row++) {
                MemberInfo? used;
                try { used = of.ManifestModule.ResolveMember(table + row); } catch(ArgumentOutOfRangeException) { break; } catch(Exception) { continue; }
                if(used is not MethodBase method) continue;
                Made(method, method.DeclaringType);
                if(method.DeclaringType is { IsConstructedGenericType: true, ContainsGenericParameters: false } type) generic.Add(type);
            }
        // (and what those call of their own)
        foreach(var type in generic)
            foreach(var member in type.GetMembers(all & ~BindingFlags.Public))
                if(member is MethodBase { IsGenericMethodDefinition: false } method && !method.Name.Contains('.')) Made(method, type);
        // (the biggest first: the threads end together)
        found.Sort((a, b) => b.Size.CompareTo(a.Size));
        return found.ConvertAll(f => (f.Method, f.With));
    }
}
