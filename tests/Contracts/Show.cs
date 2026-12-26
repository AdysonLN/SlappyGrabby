using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;

namespace GrabbySlappy.Tests;

/// <summary>Anything written on one line, the same each time: by its fields, moments that are now as "now".</summary>
internal static class Show {
    /// <param name="hidden">Private fields too.</param>
    public static string Value(object? value, bool hidden = false, int depth = 0) {
        switch(value) {
            case null: return "null";
            case string text: return "\"" + text.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n") + "\"";
            case bool on: return on ? "true" : "false";
            case Enum e: return $"{e:G}({Convert.ToInt64(e)})";
            case DateTime at: return at.Year < 2000 ? "never" : Math.Abs((DateTime.UtcNow - at).TotalDays) < 1 ? "now" : at.ToString("O", CultureInfo.InvariantCulture);
            case float number: return number.ToString("R", CultureInfo.InvariantCulture);
            case double number: return Math.Abs(number - DateTimeOffset.UtcNow.ToUnixTimeSeconds()) < 86400 || Math.Abs(number - DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 8640000) < 600 ? "now" : number.ToString("R", CultureInfo.InvariantCulture);
            case long number: return number != 0 && Math.Abs(number - Environment.TickCount64) < 600_000 || Math.Abs(number - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) < 86_400_000 ? "now" : number.ToString(CultureInfo.InvariantCulture);
            case nint pointer: return pointer == 0 ? "0" : "someone";
            case IFormattable plain when value.GetType().IsPrimitive: return plain.ToString(null, CultureInfo.InvariantCulture);
            case Delegate or MemberInfo: return "code";
        }
        if(depth > 7) return "...";
        if(value is IDictionary map) return "{" + string.Join(", ", map.Keys.Cast<object>().Select(k => $"{Value(k, hidden, depth + 1)}: {Value(map[k], hidden, depth + 1)}").Order(StringComparer.Ordinal)) + "}";
        if(value is IEnumerable list) {
            var each = list.Cast<object?>().Select(v => Value(v, hidden, depth + 1));
            return "[" + string.Join(", ", value.GetType().Name.StartsWith("HashSet") ? each.Order(StringComparer.Ordinal) : each) + "]";
        }
        return "(" + string.Join(", ", Fields(value.GetType(), hidden).Select(f => Name(f) + "=" + (Passing(Name(f), f.GetValue(value)) ? "another each time" : Value(f.GetValue(value), hidden, depth + 1)))) + ")";
    }

    /// <summary>The same down to each field of its own: "Wanted[0].Grip", its value.</summary>
    public static void Leaves(string at, object? value, IDictionary<string, string> into) {
        if(value is IDictionary { Count: > 0 } map) foreach(var key in map.Keys) Leaves($"{at}[{Value(key)}]", map[key], into);
        else if(value is IList { Count: > 0 } list && !list.Cast<object?>().All(Whole)) for(var i = 0; i < list.Count; i++) Leaves($"{at}[{i}]", list[i], into);
        else if(value is null or IEnumerable || Whole(value)) into[at] = Value(value);
        else foreach(var f in Fields(value.GetType(), false)) if(!Passing(Name(f), f.GetValue(value))) Leaves($"{at}.{Name(f)}", f.GetValue(value), into);
    }
    private static bool Whole(object? value) => value is string or Enum or DateTime or Delegate or MemberInfo || value?.GetType() is { } type && (type.IsPrimitive || type.Namespace == "System.Numerics");

    /// <summary>A moment by the plugin's own clock, or a name made up on the spot.</summary>
    private static bool Passing(string name, object? value) => name.EndsWith("At") && value is double at && at != Math.Round(at) && Math.Abs(at) < 1000 || name == "Id" && value is string { Length: 8 } id && id.All(char.IsAsciiHexDigitLower);

    public static IEnumerable<FieldInfo> Fields(Type type, bool hidden) {
        for(var t = type; t != null && t != typeof(object); t = t.BaseType)
            foreach(var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).OrderBy(f => f.MetadataToken))
                if(hidden || f.IsPublic || f.Name == "n" && f.FieldType == typeof(float[]) || t.GetProperty(Name(f))?.GetMethod?.IsPublic == true) yield return f;
    }

    /// <summary>A field's name - a property's its own.</summary>
    public static string Name(FieldInfo field) => field.Name.StartsWith('<') ? field.Name[1..field.Name.IndexOf('>')] : field.Name;

    /// <summary>A type as the code has it: List&lt;GrabbySlappy.SyncPair&gt;.</summary>
    public static string Type(Type type) {
        if(type.IsArray) return Type(type.GetElementType()!) + "[]";
        if(Nullable.GetUnderlyingType(type) is { } inner) return Type(inner) + "?";
        if(!type.IsGenericType) return type.FullName ?? type.Name;
        var name = new StringBuilder(type.GetGenericTypeDefinition().FullName).Append('<').AppendJoin(", ", type.GetGenericArguments().Select(Type)).Append('>').ToString();
        return System.Text.RegularExpressions.Regex.Replace(name, "`\\d+", string.Empty);
    }
}
