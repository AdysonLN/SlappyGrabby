using System;
using System.Collections;
using System.Dynamic;
using System.Linq;
using System.Numerics;
using System.Reflection;

namespace GrabbySlappy.Tests;

/// <summary>One of the plugin's own, or one of its classes (Open.Kind), with everything in it by name, private or not.</summary>
internal sealed class Open(object? on, Type type) : DynamicObject {
    internal object? It => on;
    internal static dynamic Of(object on) => new Open(on, on.GetType());
    internal static dynamic Kind(string name) => new Open(null, Headless.Dll.GetType("GrabbySlappy." + name) ?? Headless.Dll.GetType("SlappyProps." + name, true)!);

    private static object? Out(object? value) => value is null or string or Vector2 or Vector3 or Quaternion or Enum || value.GetType().IsPrimitive ? value : new Open(value, value.GetType());
    private static object? In(object? value) => value is Open open ? open.It : value;
    private MemberInfo Member(string name) {
        for(var t = type; t != null; t = t.BaseType) {
            if(t.GetField(name, Headless.Any | BindingFlags.DeclaredOnly) is { } field) return field;
            if(t.GetProperty(name, Headless.Any | BindingFlags.DeclaredOnly) is { } property) return property;
        }
        throw new MissingFieldException(type.Name, name);
    }
    public override bool TryGetMember(GetMemberBinder binder, out object? result) {
        var it = Member(binder.Name);
        result = Out(it is FieldInfo field ? field.GetValue(on) : ((PropertyInfo)it).GetValue(on));
        return true;
    }
    public override bool TrySetMember(SetMemberBinder binder, object? value) {
        var it = Member(binder.Name);
        if(it is FieldInfo field) field.SetValue(on, Headless.Fit(In(value), field.FieldType));
        else ((PropertyInfo)it).SetValue(on, Headless.Fit(In(value), ((PropertyInfo)it).PropertyType));
        return true;
    }
    public override bool TryInvokeMember(InvokeMemberBinder binder, object?[]? args, out object? result) {
        args = (args ?? []).Select(In).ToArray();
        MethodInfo? method = null;
        for(var t = type; t != null && method == null; t = t.BaseType)
            method = t.GetMethods(Headless.Any | BindingFlags.DeclaredOnly).Where(m => m.Name == binder.Name && !m.IsGenericMethod && m.GetParameters().Length >= args.Length && m.GetParameters().Skip(args.Length).All(p => p.HasDefaultValue || p.IsOut)
                && m.GetParameters().Zip(args).All(p => p.Second == null || Fits(p.Second, p.First.ParameterType))).MinBy(m => m.GetParameters().Length);
        if(method == null) throw new MissingMethodException(type.Name, binder.Name);
        var takes = method.GetParameters();
        object?[] with = [.. args.Select((a, i) => Headless.Fit(a, takes[i].ParameterType)), .. takes.Skip(args.Length).Select(p => p.HasDefaultValue ? Headless.Fit(p.DefaultValue, p.ParameterType) : null)];
        try { result = Out(method.Invoke(method.IsStatic ? null : on, with)); }
        catch(TargetInvocationException ex) { throw new InvalidOperationException($"{type.Name}.{binder.Name}: {ex.InnerException}", ex.InnerException); }
        return true;
    }
    private static bool Fits(object value, Type to) => to.IsInstanceOfType(value) || to.IsEnum && value is int or string || (Nullable.GetUnderlyingType(to) ?? to) is var plain && (plain.IsInstanceOfType(value) || plain.IsPrimitive && value.GetType().IsPrimitive);
    public override bool TryGetIndex(GetIndexBinder binder, object[] indexes, out object? result) {
        var at = In(indexes[0]);
        result = Out(on switch {
            IDictionary map => map[at!], Array array => array.GetValue(Convert.ToInt32(at)), IList list => list[Convert.ToInt32(at)],
            _ => type.GetMethod("get_Item", Headless.Any)!.Invoke(on, [at]),
        });
        return true;
    }
    public override bool TryConvert(ConvertBinder binder, out object? result) { result = on; return binder.Type.IsInstanceOfType(on); }
    public override string ToString() => on?.ToString() ?? type.Name;
}
