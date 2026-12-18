using System.Globalization;
using System.Text;
using Forth.Runtime;
using Forth.Runtime.Interop;

namespace Forth.Tools;

/// <summary>One cell as the stack viewer shows it.</summary>
/// <param name="Value">The raw cell.</param>
/// <param name="Text">The value in the current BASE (or the object's type for a .NET object).</param>
/// <param name="Hex">The value in hex.</param>
/// <param name="Char">The value as a printable character, or "".</param>
/// <param name="ObjectType">The .NET type name if the cell is an object handle.</param>
/// <param name="ObjectText">The object's ToString(), shortened.</param>
/// <param name="Changed">True if the item is new or different since the previous snapshot.</param>
public sealed record StackItem(long Value, string Text, string Hex, string Char, string? ObjectType, string? ObjectText, bool Changed);

/// <summary>One float stack entry.</summary>
public sealed record FloatItem(double Value, string Text, bool Changed);

/// <summary>A copy of the VM's stacks, top item first, ready to display.</summary>
public sealed class StackSnapshot
{
    public static readonly StackSnapshot Empty = new([], [], [], 10, []);

    private readonly long[] _rawData;

    private StackSnapshot(IReadOnlyList<StackItem> data, IReadOnlyList<StackItem> ret, IReadOnlyList<FloatItem> floats, int numberBase, long[] rawData)
    {
        Data = data;
        Return = ret;
        Floats = floats;
        Base = numberBase;
        _rawData = rawData;
    }

    /// <summary>Data stack, top first.</summary>
    public IReadOnlyList<StackItem> Data { get; }

    /// <summary>Return stack, top first.</summary>
    public IReadOnlyList<StackItem> Return { get; }

    /// <summary>Float stack, top first.</summary>
    public IReadOnlyList<FloatItem> Floats { get; }

    /// <summary>BASE when the snapshot was taken.</summary>
    public int Base { get; }

    /// <summary>Copies the stacks. Call on the engine's thread (or while it is paused).</summary>
    public static StackSnapshot Take(ForthVM vm, StackSnapshot? previous = null)
    {
        int b = (int)vm.FetchCell(ForthVM.AddrBase);
        if (b < 2 || b > 36) b = 10;
        var raw = vm.DS[..Math.Min(vm.Sp, vm.DS.Length)];
        var prevData = previous?._rawData ?? [];
        var prevRet = previous?.Return;
        var prevFloats = previous?.Floats;

        var data = new List<StackItem>(raw.Length);
        for (int i = raw.Length - 1; i >= 0; i--)
        {
            bool changed = previous == null || i >= prevData.Length || prevData[i] != raw[i];
            data.Add(Describe(vm, raw[i], b, changed));
        }

        int rp = Math.Min(vm.Rp, vm.RS.Length);
        var ret = new List<StackItem>(rp);
        int prevRp = prevRet?.Count ?? 0;
        for (int i = rp - 1; i >= 0; i--)
        {
            // prevRet is top first: bottom index i is at position prevRp-1-i.
            bool changed = previous == null || i >= prevRp || prevRet![prevRp - 1 - i].Value != vm.RS[i];
            ret.Add(Describe(vm, vm.RS[i], b, changed));
        }

        int fp = Math.Min(vm.Fp, vm.FS.Length);
        var floats = new List<FloatItem>(fp);
        int prevFp = prevFloats?.Count ?? 0;
        for (int i = fp - 1; i >= 0; i--)
        {
            double v = vm.FS[i];
            bool changed = previous == null || i >= prevFp || !prevFloats![prevFp - 1 - i].Value.Equals(v);
            floats.Add(new FloatItem(v, v.ToString("R", CultureInfo.InvariantCulture), changed));
        }
        return new StackSnapshot(data, ret, floats, b, raw);
    }

    private static StackItem Describe(ForthVM vm, long v, int numberBase, bool changed)
    {
        string hex = "$" + v.ToString("X", CultureInfo.InvariantCulture);
        if (ObjectTable.IsHandle(v) && vm.Objects.TryGet(v, out object? o))
        {
            string type = o == null ? "null" : FriendlyTypeName(o.GetType());
            string text;
            try { text = o?.ToString() ?? "null"; }
            catch (Exception ex) { text = $"<{ex.GetType().Name}>"; }
            if (text.Length > 80) text = text[..77] + "...";
            return new StackItem(v, type, hex, "", type, text, changed);
        }
        string ch = v is >= 32 and < 127 ? ((char)v).ToString() : "";
        return new StackItem(v, FormatInBase(v, numberBase), hex, ch, null, null, changed);
    }

    /// <summary>A short C#-style name, such as List&lt;String&gt;.</summary>
    public static string FriendlyTypeName(Type t)
    {
        if (!t.IsGenericType) return t.Name;
        string name = t.Name;
        int tick = name.IndexOf('`');
        if (tick >= 0) name = name[..tick];
        return name + "<" + string.Join(",", t.GetGenericArguments().Select(FriendlyTypeName)) + ">";
    }

    /// <summary>Formats a signed cell in any base from 2 to 36, as <c>.</c> would.</summary>
    public static string FormatInBase(long v, int numberBase)
    {
        if (numberBase == 10) return v.ToString(CultureInfo.InvariantCulture);
        bool neg = v < 0;
        ulong u = neg ? (ulong)(-(Int128)v) : (ulong)v;
        if (u == 0) return "0";
        var sb = new StringBuilder();
        while (u > 0)
        {
            int d = (int)(u % (ulong)numberBase);
            sb.Insert(0, (char)(d < 10 ? '0' + d : 'A' + d - 10));
            u /= (ulong)numberBase;
        }
        if (neg) sb.Insert(0, '-');
        return sb.ToString();
    }
}
