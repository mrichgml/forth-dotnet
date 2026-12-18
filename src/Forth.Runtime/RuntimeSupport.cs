using Forth.Runtime.Primitives;

namespace Forth.Runtime;

/// <summary>
/// Helpers that compiled Forth code calls. Generated assemblies reference only
/// this class, <see cref="ForthVM"/> and the primitives, never the engine.
/// </summary>
public static class RuntimeSupport
{
    /// <summary>+! with the address first, for inlined code.</summary>
    public static void AddCell(ForthVM vm, long addr, long n) => vm.StoreCell(addr, unchecked(vm.FetchCell(addr) + n));

    /// <summary>The innermost loop index (I), returned rather than pushed.</summary>
    public static long IndexI(ForthVM vm) => vm.RPeek();

    /// <summary>The next outer loop index (J).</summary>
    public static long IndexJ(ForthVM vm) => vm.RPeek(2);

    /// <summary>Raised by words that need the interpreter or compiler in a compiled program.</summary>
    public static void Unsupported(string what) =>
        throw new ForthException(ForthError.UnsupportedOperation, $"{what} is not available in a compiled program");

    // ---------------- Execution-token builders for saved programs ----------------

    public static Action<ForthVM> UnsupportedWord(string name) => _ => Unsupported(name);

    public static Action<ForthVM> Constant(long x) => vm => vm.Push(x);

    public static Action<ForthVM> TwoConstant(long x1, long x2) => vm =>
    {
        vm.Push(x1);
        vm.Push(x2);
    };

    public static Action<ForthVM> Create(long body, Action<ForthVM>? does) => does == null
        ? vm => vm.Push(body)
        : vm =>
        {
            vm.Push(body);
            does(vm);
        };

    public static Action<ForthVM> Value(long body) => vm => vm.Push(vm.FetchCell(body));

    public static Action<ForthVM> FValue(long body) => vm => Primitives.FloatWords.FetchFloatAt(vm, body);

    public static Action<ForthVM> TwoValue(long body) => vm =>
    {
        vm.Push(vm.FetchCell(body + ForthVM.CellSize));
        vm.Push(vm.FetchCell(body));
    };

    public static Action<ForthVM> Deferred(long body) => vm => ControlRuntime.ExecuteDeferred(vm, body);

    /// <summary>Loads a saved data-space image: low memory up to HERE and the string space at the top.</summary>
    public static void LoadImage(ForthVM vm, string lowBase64, long here, string highBase64, long stringSpace)
    {
        byte[] low = Convert.FromBase64String(lowBase64);
        byte[] high = Convert.FromBase64String(highBase64);
        if (stringSpace + high.Length != vm.Mem.Length || low.Length > stringSpace)
            throw new ForthException(ForthError.InvalidAddress, "saved image does not fit this VM's memory size");
        low.CopyTo(vm.Mem, 0);
        high.CopyTo(vm.Mem, stringSpace);
        vm.Here = here;
        vm.StringSpace = stringSpace;
        vm.State = 0;
    }

    /// <summary>
    /// Entry point for a compiled program: builds the VM, runs <paramref name="init"/> to restore
    /// the dictionary, then runs <paramref name="main"/>. Returns the process exit code.
    /// </summary>
    public static int RunProgram(int memorySize, Action<ForthVM> init, Action<ForthVM> main)
    {
        int code = 0;
        var thread = new Thread(() => code = RunProgramCore(memorySize, init, main), 256 * 1024 * 1024);
        thread.Start();
        thread.Join();
        return code;
    }

    private static int RunProgramCore(int memorySize, Action<ForthVM> init, Action<ForthVM> main)
    {
        var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = false };
        var vm = new ForthVM(memorySize, output: output, input: Console.In);
        try
        {
            init(vm);
            main(vm);
            return 0;
        }
        catch (ForthByeException)
        {
            return 0;
        }
        catch (Exception ex)
        {
            output.Flush();
            long code = ForthException.CodeOf(ex);
            Console.Error.WriteLine();
            Console.Error.WriteLine($"error {code}: {ex.Message}");
            return code is > 0 and < 256 ? (int)code : 1;
        }
        finally
        {
            output.Flush();
        }
    }
}
