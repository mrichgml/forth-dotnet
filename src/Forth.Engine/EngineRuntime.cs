using Forth.Runtime;

namespace Forth.Engine;

/// <summary>Run-time helpers that compiled code calls back into the engine for.</summary>
public static class EngineRuntime
{
    internal static ForthEngine E(ForthVM vm) =>
        vm.Host as ForthEngine ?? throw new ForthException(ForthError.UnsupportedOperation, "no Forth engine is attached");

    /// <summary>Run-time part of DOES&gt;: gives the latest CREATEd word the code in slot <paramref name="id"/>.</summary>
    public static void SetDoes(ForthVM vm, int id)
    {
        var e = E(vm);
        var w = e.Latest;
        if (w == null || w.Kind != WordKind.Create) throw new ForthException(ForthError.ArgumentTypeMismatch, "DOES> needs a CREATEd word");
        w.Does = e.GetDoesSlot(id).Code;
        w.DoesId = id;
    }

    /// <summary>COMPILE, : compiles the execution semantics of the xt on the stack.</summary>
    public static void CompileComma(ForthVM vm)
    {
        var e = E(vm);
        e.RequireCompiler().CompileWord(e.WordByXt(vm.Pop()));
    }
}
