using System.Linq.Expressions;

namespace Forth.Runtime.Interop;

/// <summary>Wraps a Forth execution token as a .NET delegate, for callbacks and events.</summary>
public static class DelegateFactory
{
    public static Delegate Create(ForthVM vm, Type delegateType, long xt)
    {
        if (!typeof(Delegate).IsAssignableFrom(delegateType))
            throw new ForthException(ForthError.InteropBinding, $"{Names.Of(delegateType)} is not a delegate type");
        var invoke = delegateType.GetMethod("Invoke") ?? throw new ForthException(ForthError.InteropBinding, $"{Names.Of(delegateType)} has no Invoke method");
        var ps = invoke.GetParameters();
        if (ps.Any(p => p.ParameterType.IsByRef))
            throw new ForthException(ForthError.InteropBinding, $"{Names.Of(delegateType)} has ref or out parameters, which Forth callbacks cannot fill in");

        var callback = new ForthCallback(vm, xt, invoke.ReturnType);
        var parameters = ps.Select(p => Expression.Parameter(p.ParameterType, p.Name)).ToArray();
        var args = Expression.NewArrayInit(typeof(object), parameters.Select(p => (Expression)Expression.Convert(p, typeof(object))));
        Expression call = Expression.Call(Expression.Constant(callback), typeof(ForthCallback).GetMethod(nameof(ForthCallback.Run))!, args);
        Expression body = invoke.ReturnType == typeof(void)
            ? Expression.Block(typeof(void), call)
            : Expression.Convert(call, invoke.ReturnType);
        return Expression.Lambda(delegateType, body, parameters).Compile();
    }
}

/// <summary>Runs an execution token for a delegate: pushes the arguments, executes, pops the result.</summary>
public sealed class ForthCallback(ForthVM vm, long xt, Type returnType)
{
    public long Xt => xt;

    public object? Run(object?[] args)
    {
        foreach (var a in args) Marshaller.Push(vm, a);
        vm.ExecuteXt(xt);
        if (returnType == typeof(void)) return null;
        return Marshaller.Pop(vm, returnType);
    }
}
