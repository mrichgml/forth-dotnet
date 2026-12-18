using System.Text;
using Forth.Runtime.Interop;

namespace Forth.Runtime.Primitives;

/// <summary>Words for .NET objects and strings.</summary>
public static class ObjectWords
{
    [ForthWord(">STR", Effect = "( c-addr u -- str )", Doc = "Make a .NET string from Forth text.")]
    public static void ToStr(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        vm.PushObject(vm.GetString(a, u));
    }

    [ForthWord("STR>", Effect = "( str -- c-addr u )", Doc = "Copy a .NET string (or any object's ToString) into a transient buffer.")]
    public static void StrFrom(ForthVM vm)
    {
        string s = AsString(vm, vm.Pop());
        byte[] bytes = Encoding.UTF8.GetBytes(s);
        vm.Push(vm.TransientString(bytes));
        vm.Push(bytes.Length);
    }

    [ForthWord("STR>BUF", Effect = "( str c-addr u1 -- u2 )", Doc = "Copy at most u1 bytes of a .NET string to c-addr; u2 is the number copied.")]
    public static void StrToBuf(ForthVM vm)
    {
        long u1 = vm.Pop(), a = vm.Pop();
        byte[] bytes = Encoding.UTF8.GetBytes(AsString(vm, vm.Pop()));
        int n = (int)Math.Min(u1, bytes.Length);
        bytes.AsSpan(0, n).CopyTo(vm.Bytes(a, n));
        vm.Push(n);
    }

    [ForthWord("OBJ.", Effect = "( obj -- )", Doc = "Display an object (its ToString), then a space. A plain number is shown as a number.")]
    public static void ObjDot(ForthVM vm)
    {
        long x = vm.Pop();
        vm.Out.Write(AsString(vm, x));
        vm.Out.Write(' ');
    }

    [ForthWord("OBJ?", Effect = "( x -- flag )", Doc = "True if x refers to a .NET object.")]
    public static void IsObject(ForthVM vm) => vm.PushFlag(vm.Objects.TryGet(vm.Pop(), out _));

    [ForthWord("EXCEPTION@", Effect = "( -- obj )", Doc = "The .NET exception behind the last THROW code caught by CATCH, or 0.")]
    public static void ExceptionFetch(ForthVM vm) => vm.PushObject(vm.LastException);

    [ForthWord("$STR", Effect = "( obj -- str )", Doc = "Convert any object, or a number, to its string form.")]
    public static void ToStringWord(ForthVM vm) => vm.PushObject(AsString(vm, vm.Pop()));

    /// <summary>The text of a cell: a string object, another object's ToString, or a number in BASE.</summary>
    public static string AsString(ForthVM vm, long cell)
    {
        if (ObjectTable.IsHandle(cell)) return vm.Objects.Get(cell)?.ToString() ?? "";
        if (cell == 0) return "";
        return vm.FormatNumber(cell);
    }
}
