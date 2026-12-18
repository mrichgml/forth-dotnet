using System.Runtime.CompilerServices;

namespace Forth.Runtime.Interop;

/// <summary>
/// Converts values between Forth's stacks and .NET.
/// <list type="bullet">
/// <item>Integers, chars and enums are single cells; bool is a Forth flag (-1 or 0).</item>
/// <item><c>double</c> and <c>float</c> live on the floating-point stack.</item>
/// <item>Every other object is a handle (see <see cref="ObjectTable"/>); null is 0.</item>
/// </list>
/// </summary>
public static class Marshaller
{
    /// <summary>True for .NET types that travel on the floating-point stack.</summary>
    public static bool IsFloat(Type t) => t == typeof(double) || t == typeof(float);

    /// <summary>Pops an argument of type <typeparamref name="T"/>. Used by compiled calls.</summary>
    public static T PopArg<T>(ForthVM vm)
    {
        if (typeof(T) == typeof(long))
        {
            long v = vm.Pop();
            if (!ObjectTable.IsHandle(v)) return Unsafe.As<long, T>(ref v);
            return (T)FromCell(vm, v, typeof(T))!;
        }
        if (typeof(T) == typeof(double))
        {
            double d = vm.FPop();
            return Unsafe.As<double, T>(ref d);
        }
        if (typeof(T) == typeof(float))
        {
            float f = (float)vm.FPop();
            return Unsafe.As<float, T>(ref f);
        }
        return (T)FromCell(vm, vm.Pop(), typeof(T))!;
    }

    /// <summary>Pushes a result of type <typeparamref name="T"/>. Used by compiled calls.</summary>
    public static void PushResult<T>(ForthVM vm, T value)
    {
        if (typeof(T) == typeof(long)) vm.Push(Unsafe.As<T, long>(ref value));
        else if (typeof(T) == typeof(int)) vm.Push(Unsafe.As<T, int>(ref value));
        else if (typeof(T) == typeof(bool)) vm.Push(Unsafe.As<T, bool>(ref value) ? -1 : 0);
        else if (typeof(T) == typeof(double)) vm.FPush(Unsafe.As<T, double>(ref value));
        else if (typeof(T) == typeof(float)) vm.FPush(Unsafe.As<T, float>(ref value));
        else Push(vm, value);
    }

    /// <summary>Pops a value for a parameter of type <paramref name="t"/>, from the float stack if it is a float type.</summary>
    public static object? Pop(ForthVM vm, Type t)
    {
        if (t == typeof(double)) return vm.FPop();
        if (t == typeof(float)) return (float)vm.FPop();
        return FromCell(vm, vm.Pop(), t);
    }

    /// <summary>Pushes a .NET value according to its run-time type.</summary>
    public static void Push(ForthVM vm, object? value)
    {
        switch (value)
        {
            case null: vm.Push(0); return;
            case long l: vm.Push(l); return;
            case int i: vm.Push(i); return;
            case bool b: vm.Push(b ? -1 : 0); return;
            case double d: vm.FPush(d); return;
            case float f: vm.FPush(f); return;
            case short s: vm.Push(s); return;
            case byte by: vm.Push(by); return;
            case sbyte sb: vm.Push(sb); return;
            case ushort us: vm.Push(us); return;
            case uint ui: vm.Push(ui); return;
            case ulong ul: vm.Push(unchecked((long)ul)); return;
            case char c: vm.Push(c); return;
            case nint n: vm.Push(n); return;
            case nuint nu: vm.Push(unchecked((long)nu)); return;
            case Enum e: vm.Push(EnumToLong(e)); return;
            default: vm.Push(vm.Objects.Add(value)); return;
        }
    }

    private static long EnumToLong(Enum e) =>
        Type.GetTypeCode(Enum.GetUnderlyingType(e.GetType())) == TypeCode.UInt64
            ? unchecked((long)Convert.ToUInt64(e))
            : Convert.ToInt64(e);

    /// <summary>Converts a cell to a value of type <paramref name="t"/>.</summary>
    public static object? FromCell(ForthVM vm, long v, Type t)
    {
        if (ObjectTable.IsHandle(v) && vm.Objects.TryGet(v, out object? o))
        {
            if (t.IsInstanceOfType(o)) return o;
            var under = Nullable.GetUnderlyingType(t);
            if (under != null && under.IsInstanceOfType(o)) return o;
            if (o is IConvertible && IsNumeric(t))
            {
                try { return Convert.ChangeType(o, t); }
                catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException) { }
            }
            throw Mismatch(o.GetType(), t);
        }

        var nt = Nullable.GetUnderlyingType(t);
        if (nt != null) t = nt;
        if (t.IsEnum) return Enum.ToObject(t, v);
        try
        {
            switch (Type.GetTypeCode(t))
            {
                case TypeCode.Int64: return v;
                case TypeCode.Int32: return checked((int)v);
                case TypeCode.Int16: return checked((short)v);
                case TypeCode.SByte: return checked((sbyte)v);
                case TypeCode.Byte: return checked((byte)v);
                case TypeCode.UInt16: return checked((ushort)v);
                case TypeCode.UInt32: return checked((uint)v);
                case TypeCode.UInt64: return unchecked((ulong)v);
                case TypeCode.Char: return checked((char)v);
                case TypeCode.Boolean: return v != 0;
                case TypeCode.Decimal: return (decimal)v;
                case TypeCode.Double: return (double)v;
                case TypeCode.Single: return (float)v;
            }
        }
        catch (OverflowException)
        {
            throw new ForthException(ForthError.ResultOutOfRange, $"{v} does not fit in {t.Name}");
        }
        if (t == typeof(nint)) return (nint)v;
        if (t == typeof(nuint)) return unchecked((nuint)v);
        if (t.IsAssignableFrom(typeof(long))) return v;     // object, ValueType, IComparable, ...
        if (v == 0 && !t.IsValueType) return null;
        if (ObjectTable.IsHandle(v)) throw new ForthException(ForthError.NotAnObject, "the object was freed");
        throw Mismatch(typeof(long), t);
    }

    private static ForthException Mismatch(Type from, Type to) =>
        new(ForthError.ArgumentTypeMismatch, $"cannot pass {Names.Of(from)} as {Names.Of(to)}");

    /// <summary>True for numeric types a boxed value could be converted to.</summary>
    public static bool IsNumeric(Type t) => Type.GetTypeCode(t) is >= TypeCode.SByte and <= TypeCode.Decimal || t == typeof(nint);

    /// <summary>
    /// How well a cell fits a data-stack parameter of type <paramref name="t"/>: 0 is an exact
    /// match, higher is a worse fit, and -1 means it cannot be passed at all.
    /// </summary>
    public static int Score(ForthVM vm, long v, Type t)
    {
        if (t.IsByRef || t.IsPointer) return -1;
        if (ObjectTable.IsHandle(v) && vm.Objects.TryGet(v, out object? o))
        {
            var ot = o!.GetType();
            if (t == ot) return 0;
            if (t.IsInstanceOfType(o)) return t == typeof(object) ? 4 : 1;
            var under = Nullable.GetUnderlyingType(t);
            if (under != null && under.IsInstanceOfType(o)) return 1;
            return -1;
        }

        var nt = Nullable.GetUnderlyingType(t) ?? t;
        if (nt == typeof(long)) return 0;
        if (nt.IsEnum) return 3;
        switch (Type.GetTypeCode(nt))
        {
            case TypeCode.Int32: return v is >= int.MinValue and <= int.MaxValue ? 1 : -1;
            case TypeCode.Int16: return v is >= short.MinValue and <= short.MaxValue ? 2 : -1;
            case TypeCode.SByte: return v is >= sbyte.MinValue and <= sbyte.MaxValue ? 2 : -1;
            case TypeCode.Byte: return v is >= 0 and <= byte.MaxValue ? 2 : -1;
            case TypeCode.UInt16: return v is >= 0 and <= ushort.MaxValue ? 2 : -1;
            case TypeCode.UInt32: return v is >= 0 and <= uint.MaxValue ? 2 : -1;
            case TypeCode.UInt64: return 2;
            case TypeCode.Char: return v is >= 0 and <= char.MaxValue ? 3 : -1;
            case TypeCode.Boolean: return 3;
            case TypeCode.Decimal: return 3;
        }
        if (nt == typeof(nint) || nt == typeof(nuint)) return 2;
        if (t.IsAssignableFrom(typeof(long))) return 4;
        if (v == 0 && !t.IsValueType) return 5;
        return -1;
    }
}

/// <summary>C#-style names for types in error messages.</summary>
public static class Names
{
    public static string Of(Type t)
    {
        if (t == typeof(long)) return "long";
        if (t == typeof(int)) return "int";
        if (t == typeof(string)) return "string";
        if (t == typeof(object)) return "object";
        if (t == typeof(bool)) return "bool";
        if (t == typeof(double)) return "double";
        if (t.IsGenericType)
        {
            string n = t.Name;
            int tick = n.IndexOf('`');
            if (tick >= 0) n = n[..tick];
            return n + "<" + string.Join(",", t.GetGenericArguments().Select(Of)) + ">";
        }
        return t.Name;
    }
}
