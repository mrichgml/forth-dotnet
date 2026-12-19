using System.Reflection;
using System.Runtime.ExceptionServices;

namespace Forth.Runtime.Interop;

/// <summary>What an interop token does.</summary>
public enum SiteKind
{
    /// <summary><c>Type.Member/n</c> or <c>.Member/n</c>: call a method.</summary>
    Call,

    /// <summary><c>Type.Prop</c> or <c>.Prop</c>: read a property or field.</summary>
    Get,

    /// <summary><c>Type.Prop!</c> or <c>.Prop!</c>: write a property or field.</summary>
    Set,

    /// <summary><c>Type.new/n</c>: call a constructor.</summary>
    New,

    /// <summary><c>.Event+</c>: subscribe an execution token to an event.</summary>
    EventAdd,

    /// <summary><c>.Event-</c>: unsubscribe it again.</summary>
    EventRemove,

    /// <summary><c>DelegateType.from</c>: wrap an execution token as a delegate.</summary>
    MakeDelegate,
}

/// <summary>
/// One interop call site: a token such as <c>.Append/1</c> or <c>Math.Max/2</c>,
/// bound by reflection. Overloads are chosen from the run-time types of the
/// arguments, and the choice is cached until those types change.
/// </summary>
public sealed class InteropSite
{
    private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;
    private const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;

    private readonly Dictionary<Type, MethodBase[]> _instanceCandidates = new();
    private MethodBase[]? _staticCandidates;

    // A one-entry cache of the last overload choice, keyed by the argument types.
    private Type?[] _lastKey = [];
    private int _lastFp = -1;
    private MethodBase? _lastChoice;

    public InteropSite(SiteKind kind, Type? type, string member, int argc = -1, Type[]? signature = null, Type[]? genericArgs = null, string? text = null, bool typedInstance = false)
    {
        Kind = kind;
        Type = type;
        TypedInstance = typedInstance && type != null;
        Member = member;
        Argc = signature?.Length ?? argc;
        Signature = signature;
        GenericArgs = genericArgs;
        Text = text ?? (type == null ? "." + member : type.Name + "." + member);
    }

    public SiteKind Kind { get; }

    /// <summary>The type for static members, constructors and delegates; null for instance members.</summary>
    public Type? Type { get; }

    public bool IsStatic => Type != null && !TypedInstance;

    /// <summary>
    /// True for <c>Type.Member</c> naming an instance member: the receiver is on the
    /// stack and is known to be a <see cref="Type"/>, so the call can be bound at compile time.
    /// </summary>
    public bool TypedInstance { get; }

    /// <summary>True if <see cref="Type"/> has an instance member called <see cref="Member"/>.</summary>
    public bool HasInstanceMember() =>
        Type != null && Type.GetMember(Member, PublicInstance | BindingFlags.IgnoreCase).Length > 0
        || Type is { IsInterface: true } && Type.GetInterfaces().Any(i => i.GetMember(Member, PublicInstance | BindingFlags.IgnoreCase).Length > 0);

    public string Member { get; }

    /// <summary>The argument count from <c>/n</c> or the signature, or -1 when not given.</summary>
    public int Argc { get; }

    public Type[]? Signature { get; }

    public Type[]? GenericArgs { get; }

    /// <summary>The token as written, for error messages.</summary>
    public string Text { get; }

    /// <summary>Checks that the member exists, so a typo is reported when the word is compiled. Static sites only.</summary>
    public void Validate()
    {
        if (Type == null) return;
        if (TypedInstance)
        {
            if (!HasInstanceMember()) throw Missing(Type, "member");
            return;
        }
        switch (Kind)
        {
            case SiteKind.Call:
            case SiteKind.New:
                _ = StaticCandidates();
                break;
            case SiteKind.Get:
            case SiteKind.Set:
                if (FindPropertyOrField(Type, PublicStatic) == null)
                {
                    if (Kind == SiteKind.Get && StaticMethodFallback() is { Length: > 0 }) break;
                    throw Missing(Type, "property or field");
                }
                break;
            case SiteKind.EventAdd:
            case SiteKind.EventRemove:
                if (Type.GetEvent(Member, PublicStatic) == null) throw Missing(Type, "event");
                break;
            case SiteKind.MakeDelegate:
                if (!typeof(Delegate).IsAssignableFrom(Type)) throw new ForthException(ForthError.InteropBinding, $"{Names.Of(Type)} is not a delegate type");
                break;
        }
    }

    /// <summary>
    /// The one method or constructor this site can call, if that is known before it
    /// runs (a static member with a single fitting overload). Compiled code calls it directly.
    /// </summary>
    public MethodBase? UniqueTarget()
    {
        if (Type == null) return null;
        if (TypedInstance) return UniqueInstanceTarget();
        switch (Kind)
        {
            case SiteKind.Call:
            case SiteKind.New:
                var c = StaticCandidates();
                return c.Length == 1 ? c[0] : null;
            case SiteKind.Get:
                if (FindPropertyOrField(Type, PublicStatic) is PropertyInfo gp) return gp.GetMethod;
                if (FindPropertyOrField(Type, PublicStatic) is null && StaticMethodFallback() is { Length: 1 } m) return m[0];
                return null;
            case SiteKind.Set:
                return FindPropertyOrField(Type, PublicStatic) is PropertyInfo sp ? sp.SetMethod : null;
            default:
                return null;
        }
    }

    private MethodBase? UniqueInstanceTarget()
    {
        var t = Type!;
        switch (Kind)
        {
            case SiteKind.Call:
                try
                {
                    var c = InstanceCandidates(t);
                    return c.Length == 1 ? c[0] : null;
                }
                catch (ForthException)
                {
                    return null;
                }
            case SiteKind.Get:
                var gm = FindPropertyOrField(t, PublicInstance);
                if (gm is PropertyInfo gp) return gp.GetMethod;
                if (gm == null)
                {
                    var m0 = Methods(t, PublicInstance, 0);
                    return m0.Length == 1 ? m0[0] : null;
                }
                return null;
            case SiteKind.Set:
                return FindPropertyOrField(t, PublicInstance) is PropertyInfo sp ? sp.SetMethod : null;
            default:
                return null;
        }
    }

    /// <summary>The static field this site reads or writes, if it is one.</summary>
    public FieldInfo? StaticField() =>
        Type != null && !TypedInstance && Kind is SiteKind.Get or SiteKind.Set ? FindPropertyOrField(Type, PublicStatic) as FieldInfo : null;

    // =====================================================================
    // Running
    // =====================================================================

    public void Invoke(ForthVM vm)
    {
        switch (Kind)
        {
            case SiteKind.Call:
            case SiteKind.New:
                InvokeMethod(vm);
                break;
            case SiteKind.Get:
                InvokeGet(vm);
                break;
            case SiteKind.Set:
                InvokeSet(vm);
                break;
            case SiteKind.EventAdd:
            case SiteKind.EventRemove:
                InvokeEvent(vm);
                break;
            case SiteKind.MakeDelegate:
                long xt = vm.Pop();
                vm.PushObject(DelegateFactory.Create(vm, Type!, xt));
                break;
        }
    }

    private void InvokeMethod(ForthVM vm)
    {
        MethodBase m;
        object? receiver = null;
        if (IsStatic)
        {
            m = Choose(vm, StaticCandidates(), receiverDepth: -1);
        }
        else
        {
            (m, receiver) = ChooseInstance(vm);
        }

        if (vm.AttemptDepth > 0 && m is MethodInfo && !Reversible.IsPure(m.DeclaringType)) Reversible.CheckEffect(vm, Text);
        var ps = m.GetParameters();
        var args = new object?[ps.Length];
        for (int i = ps.Length - 1; i >= 0; i--) args[i] = Marshaller.Pop(vm, ps[i].ParameterType);
        if (!IsStatic) vm.Pop();   // the receiver, already looked up

        object? result = Call(m, receiver, args);
        if (m is ConstructorInfo) Marshaller.Push(vm, result);
        else if (m is MethodInfo mi && mi.ReturnType != typeof(void)) Marshaller.Push(vm, result);
    }

    private void InvokeGet(ForthVM vm)
    {
        if (IsStatic)
        {
            var member = FindPropertyOrField(Type!, PublicStatic);
            if (member == null)
            {
                var m = Choose(vm, StaticMethodFallback(), -1);
                if (vm.AttemptDepth > 0 && !Reversible.IsPure(m.DeclaringType)) Reversible.CheckEffect(vm, Text);
                var r = Call(m, null, []);
                if (m is MethodInfo { ReturnType: var rt } && rt != typeof(void)) Marshaller.Push(vm, r);
                return;
            }
            Marshaller.Push(vm, GetValue(member, null));
            return;
        }

        object target = Receiver(vm, 0);
        var t = target.GetType();
        var mem = FindPropertyOrField(t, PublicInstance);
        if (mem != null)
        {
            vm.Pop();
            Marshaller.Push(vm, GetValue(mem, target));
            return;
        }
        // No property: a method with no arguments, such as .ToString or .Clear.
        var methods = Methods(t, PublicInstance, 0);
        if (methods.Length == 0) throw Missing(t, "property, field or method");
        vm.Pop();
        var mm = methods[0];
        if (vm.AttemptDepth > 0 && !Reversible.IsPure(mm.DeclaringType)) Reversible.CheckEffect(vm, Text);
        var res = Call(mm, target, []);
        if (mm is MethodInfo { ReturnType: var ret } && ret != typeof(void)) Marshaller.Push(vm, res);
    }

    private void InvokeSet(ForthVM vm)
    {
        Reversible.CheckEffect(vm, Text);
        if (IsStatic)
        {
            var member = FindPropertyOrField(Type!, PublicStatic) ?? throw Missing(Type!, "property or field");
            SetValue(member, null, Marshaller.Pop(vm, MemberType(member)));
            return;
        }

        // ( obj x -- ): the receiver is under a cell value, or on top when the value is a float.
        if (vm.Sp >= 2 && TryReceiver(vm, 1, out object? r1) && FindPropertyOrField(r1!.GetType(), PublicInstance) is { } m1
            && !Marshaller.IsFloat(MemberType(m1)))
        {
            object? value = Marshaller.Pop(vm, MemberType(m1));
            vm.Pop();
            SetValue(m1, r1, value);
            return;
        }
        object target = Receiver(vm, 0);
        var m0 = FindPropertyOrField(target.GetType(), PublicInstance) ?? throw Missing(target.GetType(), "property or field");
        vm.Pop();
        SetValue(m0, target, Marshaller.Pop(vm, MemberType(m0)));
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ForthVM, Dictionary<(object?, EventInfo, long), Delegate>> Handlers = new();

    private void InvokeEvent(ForthVM vm)
    {
        Reversible.CheckEffect(vm, Text);
        long xt = vm.Pop();
        object? target = null;
        EventInfo ev;
        if (IsStatic)
        {
            ev = Type!.GetEvent(Member, PublicStatic) ?? throw Missing(Type!, "event");
        }
        else
        {
            target = vm.PopObject() ?? throw new ForthException(ForthError.NotAnObject, $"{Text} needs an object");
            ev = target.GetType().GetEvent(Member, PublicInstance) ?? throw Missing(target.GetType(), "event");
        }
        var table = Handlers.GetOrCreateValue(vm);
        var key = (target, ev, xt);
        if (Kind == SiteKind.EventAdd)
        {
            var d = DelegateFactory.Create(vm, ev.EventHandlerType!, xt);
            ev.AddEventHandler(target, d);
            table[key] = d;
        }
        else if (table.Remove(key, out var d))
        {
            ev.RemoveEventHandler(target, d);
        }
    }

    // =====================================================================
    // Choosing an overload
    // =====================================================================

    private (MethodBase, object) ChooseInstance(ForthVM vm)
    {
        // The receiver sits under the arguments that come from the data stack. When some
        // arguments are floats there are fewer of those, so try each possible depth.
        int max = Argc >= 0 ? Argc : 8;
        for (int k = Math.Min(max, vm.Sp - 1); k >= 0; k--)
        {
            if (!TryReceiver(vm, k, out object? target)) continue;
            var all = InstanceCandidates(target!.GetType());
            var fits = all.Where(m => DataArgs(m) == k).ToArray();
            if (fits.Length == 0) continue;
            var chosen = TryChoose(vm, fits, k);
            if (chosen != null) return (chosen, target);
        }
        if (vm.Sp == 0) throw new ForthException(ForthError.StackUnderflow, Text);
        object top = Receiver(vm, Math.Min(Math.Max(Argc, 0), vm.Sp - 1));
        if (InstanceCandidates(top.GetType()).Length == 0) throw Missing(top.GetType(), Argc >= 0 ? $"method with {Argc} argument(s)" : "method");
        throw NoFit(top.GetType());
    }

    private MethodBase Choose(ForthVM vm, MethodBase[] candidates, int receiverDepth)
    {
        if (candidates.Length == 1) return candidates[0];
        return TryChoose(vm, candidates, receiverDepth) ?? throw NoFit(Type);
    }

    private MethodBase? TryChoose(ForthVM vm, MethodBase[] candidates, int receiverDepth)
    {
        int maxData = 0;
        foreach (var c in candidates) maxData = Math.Max(maxData, DataArgs(c));
        maxData = Math.Min(maxData, vm.Sp);

        // Cache on the types of the cells involved.
        var key = new Type?[maxData];
        for (int i = 0; i < maxData; i++) key[i] = KeyType(vm, vm.DS[vm.Sp - 1 - i]);
        if (_lastChoice != null && _lastFp == Math.Min(vm.Fp, 8) && candidates.Contains(_lastChoice) && key.AsSpan().SequenceEqual(_lastKey))
            return _lastChoice;

        MethodBase? best = null;
        int bestScore = int.MaxValue;
        foreach (var c in candidates)
        {
            int s = ScoreCandidate(vm, c);
            if (s >= 0 && s < bestScore)
            {
                best = c;
                bestScore = s;
            }
        }
        if (best != null)
        {
            _lastKey = key;
            _lastFp = Math.Min(vm.Fp, 8);
            _lastChoice = best;
        }
        return best;
    }

    private static Type? KeyType(ForthVM vm, long cell)
    {
        if (ObjectTable.IsHandle(cell) && vm.Objects.TryGet(cell, out object? o)) return o!.GetType();
        return cell == 0 ? typeof(void) : typeof(long);
    }

    private static int ScoreCandidate(ForthVM vm, MethodBase m)
    {
        var ps = m.GetParameters();
        int dataDepth = 0, floatDepth = 0, total = 0;
        for (int i = ps.Length - 1; i >= 0; i--)
        {
            var t = ps[i].ParameterType;
            if (Marshaller.IsFloat(t))
            {
                if (floatDepth >= vm.Fp) return -1;
                floatDepth++;
                total += t == typeof(double) ? 2 : 3;
                continue;
            }
            if (dataDepth >= vm.Sp) return -1;
            int s = Marshaller.Score(vm, vm.DS[vm.Sp - 1 - dataDepth], t);
            if (s < 0) return -1;
            dataDepth++;
            total += s;
        }
        return total;
    }

    private static int DataArgs(MethodBase m)
    {
        int n = 0;
        foreach (var p in m.GetParameters()) if (!Marshaller.IsFloat(p.ParameterType)) n++;
        return n;
    }

    // =====================================================================
    // Finding members
    // =====================================================================

    private MethodBase[] StaticCandidates()
    {
        if (_staticCandidates != null) return _staticCandidates;
        MethodBase[] found;
        if (Kind == SiteKind.New)
        {
            found = Type!.GetConstructors(PublicInstance).Where(c => Fits(c.GetParameters())).ToArray<MethodBase>();
            if (found.Length == 0 && Type!.IsValueType && Argc <= 0) found = [ValueTypeDefault.For(Type!)];
            if (found.Length == 0) throw Missing(Type!, Argc >= 0 ? $"constructor with {Argc} argument(s)" : "constructor");
        }
        else
        {
            found = Methods(Type!, PublicStatic, Argc);
            if (found.Length == 0) throw Missing(Type!, Argc >= 0 ? $"static method with {Argc} argument(s)" : "static method");
            if (Argc < 0) found = PickCount(found, Type!);
        }
        return _staticCandidates = found;
    }

    private MethodBase[] StaticMethodFallback()
    {
        var m = Methods(Type!, PublicStatic, 0);
        return m;
    }

    private MethodBase[] InstanceCandidates(Type t)
    {
        if (_instanceCandidates.TryGetValue(t, out var c)) return c;
        c = Methods(t, PublicInstance, Argc);
        if (Argc < 0 && c.Length > 0) c = PickCount(c, t);
        _instanceCandidates[t] = c;
        return c;
    }

    /// <summary>Without /n, all overloads must take the same number of arguments.</summary>
    private MethodBase[] PickCount(MethodBase[] found, Type t)
    {
        var counts = found.Select(m => m.GetParameters().Length).Distinct().ToArray();
        if (counts.Length == 1) return found;
        throw new ForthException(ForthError.InteropBinding,
            $"{Names.Of(t)}.{Member} has overloads with {string.Join(", ", counts.Order())} arguments: write {Text}/n");
    }

    private MethodBase[] Methods(Type t, BindingFlags flags, int argc)
    {
        var list = new List<MethodBase>();
        foreach (var m in AllMethods(t, flags))
        {
            if (!NameMatches(m.Name)) continue;
            var mm = m;
            if (GenericArgs != null)
            {
                if (!m.IsGenericMethodDefinition || m.GetGenericArguments().Length != GenericArgs.Length) continue;
                try { mm = m.MakeGenericMethod(GenericArgs); }
                catch (ArgumentException) { continue; }
            }
            else if (m.IsGenericMethodDefinition)
            {
                continue;
            }
            var ps = mm.GetParameters();
            if (argc >= 0 && ps.Length != argc) continue;
            if (!Fits(ps)) continue;
            list.Add(mm);
        }
        // An indexed property used like a method: .Item/1 calls the getter.
        if (list.Count == 0 && argc > 0)
        {
            foreach (var p in t.GetProperties(flags))
            {
                if (NameMatches(p.Name) && p.GetIndexParameters().Length == argc && p.GetMethod is { } g) list.Add(g);
            }
        }
        // Prefer exact-case matches over case-insensitive ones.
        var exact = list.Where(m => m.Name == Member || m.Name.StartsWith("get_", StringComparison.Ordinal)).ToList();
        return (exact.Count > 0 ? exact : list).Distinct().ToArray();
    }

    private static IEnumerable<MethodInfo> AllMethods(Type t, BindingFlags flags)
    {
        if (!t.IsInterface) return t.GetMethods(flags);
        // Interfaces do not list inherited interface methods.
        return t.GetMethods(flags).Concat(t.GetInterfaces().SelectMany(i => i.GetMethods(flags)));
    }

    private bool NameMatches(string name) => string.Equals(name, Member, StringComparison.OrdinalIgnoreCase);

    private bool Fits(ParameterInfo[] ps)
    {
        if (Argc >= 0 && ps.Length != Argc) return false;
        foreach (var p in ps) if (p.ParameterType.IsByRef || p.ParameterType.IsPointer) return false;
        if (Signature != null)
        {
            for (int i = 0; i < ps.Length; i++) if (ps[i].ParameterType != Signature[i]) return false;
        }
        return true;
    }

    private MemberInfo? FindPropertyOrField(Type t, BindingFlags flags)
    {
        MemberInfo? found = null;
        foreach (var p in t.GetProperties(flags))
        {
            if (p.GetIndexParameters().Length != 0 || !NameMatches(p.Name)) continue;
            if (p.Name == Member) return p;
            found ??= p;
        }
        foreach (var f in t.GetFields(flags))
        {
            if (!NameMatches(f.Name)) continue;
            if (f.Name == Member) return f;
            found ??= f;
        }
        return found;
    }

    private static Type MemberType(MemberInfo m) => m is PropertyInfo p ? p.PropertyType : ((FieldInfo)m).FieldType;

    private static object? GetValue(MemberInfo m, object? target)
    {
        try
        {
            return m is PropertyInfo p ? p.GetValue(target) : ((FieldInfo)m).GetValue(target);
        }
        catch (TargetInvocationException tie) when (tie.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
            throw;
        }
    }

    private static void SetValue(MemberInfo m, object? target, object? value)
    {
        try
        {
            if (m is PropertyInfo p) p.SetValue(target, value);
            else ((FieldInfo)m).SetValue(target, value);
        }
        catch (TargetInvocationException tie) when (tie.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
            throw;
        }
    }

    private static object? Call(MethodBase m, object? target, object?[] args)
    {
        try
        {
            return m is ConstructorInfo ci ? ci.Invoke(args) : m.Invoke(target, args);
        }
        catch (TargetInvocationException tie) when (tie.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
            throw;
        }
    }

    private object Receiver(ForthVM vm, int depth)
    {
        if (depth >= vm.Sp) throw new ForthException(ForthError.StackUnderflow, Text);
        if (TryReceiver(vm, depth, out object? o)) return o!;
        throw new ForthException(ForthError.NotAnObject, $"{Text} needs an object, not 0");
    }

    /// <summary>The object at a stack depth. A plain number counts as a boxed long, so <c>42 .ToString</c> works.</summary>
    private static bool TryReceiver(ForthVM vm, int depth, out object? o)
    {
        o = null;
        if (depth >= vm.Sp) return false;
        long cell = vm.DS[vm.Sp - 1 - depth];
        if (ObjectTable.IsHandle(cell)) return vm.Objects.TryGet(cell, out o);
        if (cell == 0) return false;
        o = cell;
        return true;
    }

    private ForthException Missing(Type t, string what) =>
        new(ForthError.InteropBinding, $"{Names.Of(t)} has no public {what} named {Member}");

    private ForthException NoFit(Type? t) =>
        new(ForthError.InteropBinding, $"no overload of {(t == null ? "" : Names.Of(t) + ".")}{Member} fits the arguments on the stack");
}

/// <summary>Stands in for the parameterless constructor that value types do not declare.</summary>
internal sealed class ValueTypeDefault : ConstructorInfo
{
    private readonly Type _type;

    private ValueTypeDefault(Type type) => _type = type;

    public static ValueTypeDefault For(Type t) => new(t);

    public override object Invoke(BindingFlags invokeAttr, Binder? binder, object?[]? parameters, System.Globalization.CultureInfo? culture) =>
        Activator.CreateInstance(_type)!;

    public override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters, System.Globalization.CultureInfo? culture) =>
        Activator.CreateInstance(_type);

    public override ParameterInfo[] GetParameters() => [];

    public override MethodImplAttributes GetMethodImplementationFlags() => MethodImplAttributes.IL;

    public override MethodAttributes Attributes => MethodAttributes.Public;

    public override RuntimeMethodHandle MethodHandle => throw new NotSupportedException();

    public override Type? DeclaringType => _type;

    public override string Name => ".ctor";

    public override Type? ReflectedType => _type;

    public override object[] GetCustomAttributes(bool inherit) => [];

    public override object[] GetCustomAttributes(Type attributeType, bool inherit) => [];

    public override bool IsDefined(Type attributeType, bool inherit) => false;
}

/// <summary>Entry points used by compiled code.</summary>
public static class RuntimeInterop
{
    /// <summary>Runs site <paramref name="id"/> of the VM.</summary>
    public static void Invoke(ForthVM vm, int id) => vm.Sites[id].Invoke(vm);

    /// <summary>Recreates a call site in a saved program's VM (called from Init, in site order).</summary>
    public static void DefineSite(ForthVM vm, int kind, Type? type, string member, int argc, Type[]? signature, Type[]? genericArgs, string text, bool typedInstance) =>
        vm.Sites.Add(new InteropSite((SiteKind)kind, type, member, argc, signature, genericArgs, text, typedInstance));
}
