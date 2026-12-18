using System.Text;
using Forth.Runtime;
using static Forth.Engine.EngineRuntime;

namespace Forth.Engine.Words;

/// <summary>The Search-Order word set.</summary>
internal static class SearchOrderWords
{
    [ForthWord("FORTH-WORDLIST", Effect = "( -- wid )")]
    public static void ForthWordList(ForthVM vm) => vm.Push(E(vm).ForthWordList.Id);

    [ForthWord("WORDLIST", Effect = "( -- wid )")]
    public static void WordList(ForthVM vm) => vm.Push(E(vm).NewWordList(null).Id);

    [ForthWord("GET-CURRENT", Effect = "( -- wid )")]
    public static void GetCurrent(ForthVM vm) => vm.Push(E(vm).Current.Id);

    [ForthWord("SET-CURRENT", Effect = "( wid -- )")]
    public static void SetCurrent(ForthVM vm)
    {
        var e = E(vm);
        e.Current = e.WordListById(vm.Pop());
    }

    [ForthWord("GET-ORDER", Effect = "( -- widn ... wid1 n )")]
    public static void GetOrder(ForthVM vm)
    {
        var order = E(vm).SearchOrder;
        for (int i = order.Count - 1; i >= 0; i--) vm.Push(order[i].Id);
        vm.Push(order.Count);
    }

    [ForthWord("SET-ORDER", Effect = "( widn ... wid1 n -- )")]
    public static void SetOrder(ForthVM vm)
    {
        var e = E(vm);
        long n = vm.Pop();
        e.SearchOrder.Clear();
        if (n == -1)
        {
            e.SearchOrder.Add(e.ForthWordList);
            return;
        }
        var ids = new long[n];
        for (int i = 0; i < n; i++) ids[i] = vm.Pop();
        foreach (var id in ids) e.SearchOrder.Add(e.WordListById(id));
    }

    [ForthWord("DEFINITIONS", Effect = "( -- )")]
    public static void Definitions(ForthVM vm)
    {
        var e = E(vm);
        if (e.SearchOrder.Count > 0) e.Current = e.SearchOrder[0];
    }

    [ForthWord("SEARCH-WORDLIST", Effect = "( c-addr u wid -- 0 | xt 1 | xt -1 )")]
    public static void SearchWordList(ForthVM vm)
    {
        var e = E(vm);
        var wl = e.WordListById(vm.Pop());
        long u = vm.Pop(), a = vm.Pop();
        var w = wl.Find(vm.GetString(a, u));
        if (w == null)
        {
            vm.Push(0);
            return;
        }
        vm.Push(w.Xt);
        vm.Push(w.Immediate ? 1 : -1);
    }

    [ForthWord("ONLY", Effect = "( -- )")]
    public static void Only(ForthVM vm)
    {
        var e = E(vm);
        e.SearchOrder.Clear();
        e.SearchOrder.Add(e.ForthWordList);
    }

    [ForthWord("ALSO", Effect = "( -- )")]
    public static void Also(ForthVM vm)
    {
        var order = E(vm).SearchOrder;
        if (order.Count == 0) throw new ForthException(ForthError.UnsupportedOperation, "search order is empty");
        order.Insert(0, order[0]);
    }

    [ForthWord("PREVIOUS", Effect = "( -- )")]
    public static void Previous(ForthVM vm)
    {
        var order = E(vm).SearchOrder;
        if (order.Count == 0) throw new ForthException(ForthError.UnsupportedOperation, "search order is empty");
        order.RemoveAt(0);
    }

    [ForthWord("FORTH", Effect = "( -- )")]
    public static void Forth(ForthVM vm)
    {
        var e = E(vm);
        if (e.SearchOrder.Count == 0) e.SearchOrder.Add(e.ForthWordList);
        else e.SearchOrder[0] = e.ForthWordList;
    }

    [ForthWord("ORDER", Effect = "( -- )")]
    public static void Order(ForthVM vm)
    {
        var e = E(vm);
        var sb = new StringBuilder();
        foreach (var wl in e.SearchOrder) sb.Append(wl.Name ?? $"#{wl.Id}").Append(' ');
        sb.Append("  current: ").Append(e.Current.Name ?? $"#{e.Current.Id}");
        vm.Out.WriteLine(sb.ToString());
    }
}
