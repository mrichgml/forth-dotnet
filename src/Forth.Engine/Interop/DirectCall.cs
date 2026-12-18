using System.Reflection;
using System.Reflection.Emit;
using Forth.Engine.Compilation;
using Forth.Runtime;
using Forth.Runtime.Interop;

namespace Forth.Engine.Interop;

/// <summary>
/// Emits a .NET call bound at compile time: each argument is popped with
/// <see cref="Marshaller.PopArg{T}"/> into a local, the method is called directly,
/// and the result is pushed with <see cref="Marshaller.PushResult{T}"/>. No reflection
/// runs when the word executes, and Native AOT can compile the call.
/// </summary>
internal static class DirectCall
{
    private static readonly MethodInfo PopArgDef = typeof(Marshaller).GetMethod(nameof(Marshaller.PopArg))!;
    private static readonly MethodInfo PushResultDef = typeof(Marshaller).GetMethod(nameof(Marshaller.PushResult))!;
    private static readonly MethodInfo MPush = typeof(ForthVM).GetMethod(nameof(ForthVM.Push))!;
    private static readonly MethodInfo MFPush = typeof(ForthVM).GetMethod(nameof(ForthVM.FPush))!;

    /// <summary>True if the call can be emitted directly (no ref-like types, a real runtime member).</summary>
    public static bool CanEmit(MethodBase m)
    {
        if (m.DeclaringType == null || m.DeclaringType.Assembly == typeof(ForthVM).Assembly) return false;
        if (m.ContainsGenericParameters || m.DeclaringType.IsByRefLike) return false;
        if (m is MethodInfo mi && mi.ReturnType != typeof(void) && !Passable(mi.ReturnType)) return false;
        foreach (var p in m.GetParameters()) if (!Passable(p.ParameterType)) return false;
        return true;
    }

    private static bool Passable(Type t) => !t.IsByRef && !t.IsPointer && !t.IsByRefLike && !t.ContainsGenericParameters;

    private static readonly MethodInfo MCheckEffect = typeof(Reversible).GetMethod(nameof(Reversible.CheckEffect))!;

    private static bool IsPropertyGetter(MethodBase m) => m.IsSpecialName && m.Name.StartsWith("get_", StringComparison.Ordinal);

    public static void Emit(ILGenerator il, DirectInteropOp op)
    {
        if (op.Field is { } f)
        {
            EmitField(il, op.Site, f);
            return;
        }

        var m = op.Target!;
        if (m is MethodInfo && !Reversible.IsPure(m.DeclaringType) && !IsPropertyGetter(m))
        {
            // A .NET call with side effects cannot be undone: refuse it inside ATTEMPT.
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldstr, op.Site.Text);
            il.Emit(OpCodes.Call, MCheckEffect);
        }
        var ps = m.GetParameters();
        var locals = new LocalBuilder[ps.Length];
        for (int i = ps.Length - 1; i >= 0; i--)
        {
            var t = ps[i].ParameterType;
            locals[i] = il.DeclareLocal(t);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, PopArgDef.MakeGenericMethod(t));
            il.Emit(OpCodes.Stloc, locals[i]);
        }
        bool instance = !m.IsStatic && m is MethodInfo;
        if (instance)
        {
            // The receiver is under the arguments.
            var dt = m.DeclaringType!;
            var recv = il.DeclareLocal(dt);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, PopArgDef.MakeGenericMethod(dt));
            il.Emit(OpCodes.Stloc, recv);
            il.Emit(dt.IsValueType ? OpCodes.Ldloca : OpCodes.Ldloc, recv);
        }
        foreach (var l in locals) il.Emit(OpCodes.Ldloc, l);

        Type result;
        if (m is ConstructorInfo ci)
        {
            il.Emit(OpCodes.Newobj, ci);
            result = ci.DeclaringType!;
        }
        else
        {
            var mi = (MethodInfo)m;
            il.Emit(instance && !mi.DeclaringType!.IsValueType ? OpCodes.Callvirt : OpCodes.Call, mi);
            result = mi.ReturnType;
        }
        if (result == typeof(void)) return;
        var r = il.DeclareLocal(result);
        il.Emit(OpCodes.Stloc, r);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc, r);
        il.Emit(OpCodes.Call, PushResultDef.MakeGenericMethod(result));
    }

    private static void EmitField(ILGenerator il, InteropSite site, FieldInfo f)
    {
        if (site.Kind == SiteKind.Set)
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldstr, site.Text);
            il.Emit(OpCodes.Call, MCheckEffect);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, PopArgDef.MakeGenericMethod(f.FieldType));
            il.Emit(OpCodes.Stsfld, f);
            return;
        }

        if (f.IsLiteral)
        {
            // const fields and enum members have no storage: emit the value itself.
            object? v = f.GetRawConstantValue();
            switch (v)
            {
                case string s:
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Ldstr, s);
                    il.Emit(OpCodes.Call, PushResultDef.MakeGenericMethod(typeof(string)));
                    return;
                case double d:
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Ldc_R8, d);
                    il.Emit(OpCodes.Call, MFPush);
                    return;
                case float fl:
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Ldc_R8, (double)fl);
                    il.Emit(OpCodes.Call, MFPush);
                    return;
                case bool b:
                    PushLong(il, b ? -1 : 0);
                    return;
                case null:
                    PushLong(il, 0);
                    return;
                case ulong ul:
                    PushLong(il, unchecked((long)ul));
                    return;
                case IConvertible c when Marshaller.IsNumeric(c.GetType()) || c is char:
                    PushLong(il, Convert.ToInt64(c));
                    return;
                default:
                    throw new ForthException(ForthError.InteropBinding, $"{site.Text}: constant of type {v.GetType().Name} is not supported");
            }
        }

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldsfld, f);
        il.Emit(OpCodes.Call, PushResultDef.MakeGenericMethod(f.FieldType));
    }

    private static void PushLong(ILGenerator il, long v)
    {
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I8, v);
        il.Emit(OpCodes.Call, MPush);
    }
}
