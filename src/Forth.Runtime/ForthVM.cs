using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;

namespace Forth.Runtime;

/// <summary>
/// The Forth virtual machine: data and return stacks, a byte-addressed data space,
/// the execution-token table, and console I/O. Compiled Forth code operates on an
/// instance of this class; it holds no knowledge of parsing or compiling.
/// </summary>
public sealed class ForthVM
{
    /// <summary>Bytes per cell. Cells are 64-bit.</summary>
    public const int CellSize = 8;

    // ---- Memory layout (byte addresses in <see cref="Mem"/>) ----
    public const int AddrBase = 64;
    public const int AddrState = 72;
    public const int AddrToIn = 80;
    public const int TibBase = 1024;
    public const int TibSize = 4096;
    public const int MaxInputDepth = 8;
    public const int WordBuf = TibBase + TibSize * MaxInputDepth;   // 33792
    public const int WordBufSize = 512;
    public const int PicStart = WordBuf + WordBufSize;               // 34304
    public const int PicEnd = PicStart + 512;                        // 34816
    public const int Pad = PicEnd;                                   // 34816
    public const int PadSize = 1024;
    public const int SBuf0 = Pad + PadSize;                          // 35840
    public const int SBufSize = 1024;
    public const int Scratch = SBuf0 + 2 * SBufSize;                 // 37888
    public const int DictStart = 40960;

    /// <summary>The data stack. <see cref="Sp"/> is the number of items on it.</summary>
    public long[] DS;
    public int Sp;

    /// <summary>The return stack, used for <c>&gt;R</c>, <c>R&gt;</c> and loop parameters.</summary>
    public long[] RS;
    public int Rp;

    /// <summary>Data space. Addresses are byte offsets into this array.</summary>
    public byte[] Mem;

    /// <summary>Next free byte of the dictionary data space (<c>HERE</c>).</summary>
    public long Here = DictStart;

    /// <summary>Lowest byte used by compiled string literals, which grow down from the top of memory.</summary>
    public long StringSpace;

    /// <summary>Pointer into the pictured numeric output buffer.</summary>
    public long Hld = PicEnd;

    /// <summary>Which transient <c>S"</c> buffer to use next.</summary>
    public int NextSBuf;

    /// <summary>Execution token table: xt is an index into this list (xt 0 is unused).</summary>
    public readonly List<Action<ForthVM>?> XtTable = new() { null };

    /// <summary>Input source state. The bytes of the current line live in <see cref="Mem"/>.</summary>
    public long SourceAddr;
    public long SourceLen;
    public long SourceId;

    public TextWriter Out;
    public TextReader In;

    /// <summary>The compiler/interpreter hosting this VM, if any (null in compiled programs).</summary>
    public IForthHost? Host;

    /// <summary>The floating-point stack. <see cref="Fp"/> is the number of items on it.</summary>
    public double[] FS;
    public int Fp;

    /// <summary>.NET objects referred to by handles in cells.</summary>
    public readonly Interop.ObjectTable Objects;

    /// <summary>Bound .NET call sites used by compiled code, by index.</summary>
    public readonly List<Interop.InteropSite> Sites = new();

    /// <summary>The .NET exception behind the most recent THROW code -512 (EXCEPTION@).</summary>
    public Exception? LastException;

    /// <summary>The attached debugger, or null. Only debug-compiled code calls it.</summary>
    public IForthDebugger? Debugger;

    /// <summary>How many debug-compiled words are running (0 at the top level).</summary>
    public int DebugDepth;

    /// <summary>Source locations that debug step calls refer to by index.</summary>
    public readonly List<DebugLocation> DebugLocations = new();

    public ForthVM(int memorySize = 4 * 1024 * 1024, int stackCells = 4096, TextWriter? output = null, TextReader? input = null)
    {
        if (memorySize < DictStart + 65536) throw new ArgumentOutOfRangeException(nameof(memorySize));
        Mem = new byte[memorySize];
        StringSpace = memorySize;
        DS = new long[stackCells];
        RS = new long[stackCells];
        FS = new double[256];
        Objects = new Interop.ObjectTable(this);
        Out = output ?? Console.Out;
        In = input ?? Console.In;
        Base = 10;
    }

    // ---------------- System variables ----------------

    public long Base { get => FetchCell(AddrBase); set => StoreCell(AddrBase, value); }
    public long State { get => FetchCell(AddrState); set => StoreCell(AddrState, value); }
    public long ToIn { get => FetchCell(AddrToIn); set => StoreCell(AddrToIn, value); }

    // ---------------- Data stack ----------------

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Push(long v)
    {
        if (Sp >= DS.Length) throw new ForthException(ForthError.StackOverflow);
        DS[Sp++] = v;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public long Pop()
    {
        if (Sp == 0) throw new ForthException(ForthError.StackUnderflow);
        return DS[--Sp];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public long Peek(int depthFromTop = 0)
    {
        if (depthFromTop < 0 || depthFromTop >= Sp) throw new ForthException(ForthError.StackUnderflow);
        return DS[Sp - 1 - depthFromTop];
    }

    // ---------------- Floating-point stack ----------------

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void FPush(double v)
    {
        if (Fp >= FS.Length) throw new ForthException(ForthError.FloatStackOverflow);
        FS[Fp++] = v;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double FPop()
    {
        if (Fp == 0) throw new ForthException(ForthError.FloatStackUnderflow);
        return FS[--Fp];
    }

    public double FPeek(int depthFromTop = 0)
    {
        if (depthFromTop < 0 || depthFromTop >= Fp) throw new ForthException(ForthError.FloatStackUnderflow);
        return FS[Fp - 1 - depthFromTop];
    }

    // ---------------- Objects ----------------

    /// <summary>Pushes a .NET object as a handle (null pushes 0).</summary>
    public void PushObject(object? o) => Push(Objects.Add(o));

    /// <summary>Pops a handle and returns its object (0 gives null).</summary>
    public object? PopObject() => Objects.Get(Pop());

    public void PushFlag(bool b) => Push(b ? -1L : 0L);

    /// <summary>Pops a flag and returns true when it is non-zero. Used by compiled branches.</summary>
    public bool PopFlag() => Pop() != 0;

    public void Need(int n)
    {
        if (Sp < n) throw new ForthException(ForthError.StackUnderflow);
    }

    public void PushDouble(Int128 d)
    {
        Push((long)(ulong)(UInt128)d);
        Push((long)(d >> 64));
    }

    public Int128 PopDouble()
    {
        long hi = Pop();
        long lo = Pop();
        return ((Int128)hi << 64) | (Int128)(ulong)lo;
    }

    public void PushUDouble(UInt128 d) => PushDouble((Int128)d);

    public UInt128 PopUDouble() => (UInt128)PopDouble();

    // ---------------- Return stack ----------------

    public void RPush(long v)
    {
        if (Rp >= RS.Length) throw new ForthException(ForthError.ReturnStackOverflow);
        RS[Rp++] = v;
    }

    public long RPop()
    {
        if (Rp == 0) throw new ForthException(ForthError.ReturnStackUnderflow);
        return RS[--Rp];
    }

    public long RPeek(int depthFromTop = 0)
    {
        if (depthFromTop >= Rp) throw new ForthException(ForthError.ReturnStackUnderflow);
        return RS[Rp - 1 - depthFromTop];
    }

    // ---------------- Memory ----------------

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int CheckAddr(long addr, long len)
    {
        if ((ulong)addr > (ulong)Mem.Length || (ulong)len > (ulong)(Mem.Length - addr))
            throw new ForthException(ForthError.InvalidAddress);
        return (int)addr;
    }

    public long FetchCell(long addr) => BinaryPrimitives.ReadInt64LittleEndian(Mem.AsSpan(CheckAddr(addr, CellSize), CellSize));

    public void StoreCell(long addr, long v)
    {
        int a = CheckAddr(addr, CellSize);
        if (TrailDepth != 0) Reversible.Record(this, a, CellSize);
        BinaryPrimitives.WriteInt64LittleEndian(Mem.AsSpan(a, CellSize), v);
    }

    public byte FetchByte(long addr) => Mem[CheckAddr(addr, 1)];

    public void StoreByte(long addr, long v)
    {
        int a = CheckAddr(addr, 1);
        if (TrailDepth != 0) Reversible.Record(this, a, 1);
        Mem[a] = (byte)v;
    }

    /// <summary>
    /// A span over data space, for reading or writing. Inside ATTEMPT the range is
    /// recorded first, so that a rollback can put back what was there.
    /// </summary>
    public Span<byte> Bytes(long addr, long len)
    {
        int a = CheckAddr(addr, len);
        if (TrailDepth != 0 && len > 0) Reversible.Record(this, a, (int)len);
        return Mem.AsSpan(a, (int)len);
    }

    /// <summary>
    /// The number of ATTEMPTs and choice points in progress. While it is non-zero, stores
    /// are recorded on a trail.
    /// </summary>
    public int TrailDepth;

    /// <summary>The number of ATTEMPTs in progress (not choice points): effects that cannot be undone are refused.</summary>
    public int AttemptDepth;

    public string GetString(long addr, long len) => len <= 0 ? "" : Encoding.UTF8.GetString(Bytes(addr, len));

    public static long Aligned(long addr) => (addr + CellSize - 1) & ~(long)(CellSize - 1);

    // ---------------- Data space allocation ----------------

    public void Allot(long n)
    {
        long newHere = Here + n;
        if (newHere < DictStart || newHere > StringSpace) throw new ForthException(ForthError.DictionaryOverflow);
        if (n > 0) Mem.AsSpan((int)Here, (int)n).Clear();
        Here = newHere;
    }

    public void Align() => Allot(Aligned(Here) - Here);

    public void CommaCell(long v)
    {
        long a = Here;
        Allot(CellSize);
        StoreCell(a, v);
    }

    public void CommaByte(long v)
    {
        long a = Here;
        Allot(1);
        StoreByte(a, v);
    }

    /// <summary>Stores bytes permanently in string space (top of memory) and returns their address.</summary>
    public long AllocString(ReadOnlySpan<byte> bytes)
    {
        long addr = StringSpace - bytes.Length;
        if (addr < Here) throw new ForthException(ForthError.DictionaryOverflow);
        bytes.CopyTo(Mem.AsSpan((int)addr));
        StringSpace = addr;
        return addr;
    }

    /// <summary>Copies bytes into the next transient buffer (for interpreted <c>S"</c>) and returns its address.</summary>
    public long TransientString(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > SBufSize) throw new ForthException(ForthError.ParsedStringOverflow);
        long addr = SBuf0 + NextSBuf * SBufSize;
        NextSBuf ^= 1;
        bytes.CopyTo(Mem.AsSpan((int)addr));
        return addr;
    }

    // ---------------- Execution ----------------

    public int RegisterXt(Action<ForthVM> action)
    {
        XtTable.Add(action);
        return XtTable.Count - 1;
    }

    public void ExecuteXt(long xt)
    {
        if (xt <= 0 || xt >= XtTable.Count || XtTable[(int)xt] is not { } action)
            throw new ForthException(ForthError.InvalidExecutionToken);
        action(this);
    }

    // ---------------- Output ----------------

    private readonly Decoder _emitDecoder = Encoding.UTF8.GetDecoder();
    private readonly char[] _emitChars = new char[2];

    /// <summary>Writes one byte; multi-byte UTF-8 sequences are assembled across calls.</summary>
    public void Emit(long c)
    {
        Span<byte> b = stackalloc byte[1];
        b[0] = (byte)c;
        int n = _emitDecoder.GetChars(b, _emitChars, flush: false);
        if (n > 0) Out.Write(_emitChars, 0, n);
    }

    public void Type(long addr, long len)
    {
        if (len <= 0) return;
        Out.Write(Encoding.UTF8.GetString(Bytes(addr, len)));
    }

    /// <summary>Formats a signed number in the current base, the way <c>.</c> does (without the trailing space).</summary>
    public string FormatNumber(Int128 n) =>
        n < 0 ? "-" + FormatUnsigned((UInt128)(-n)) : FormatUnsigned((UInt128)n);

    /// <summary>Formats an unsigned number in the current base.</summary>
    public string FormatUnsigned(UInt128 u)
    {
        int b = (int)Base;
        if (b < 2 || b > 36) b = 10;
        var sb = new StringBuilder();
        do
        {
            int d = (int)(u % (UInt128)b);
            sb.Insert(0, (char)(d < 10 ? '0' + d : 'A' + d - 10));
            u /= (UInt128)b;
        } while (u != 0);
        return sb.ToString();
    }

    /// <summary>Clears both stacks; used after errors at the top level.</summary>
    public void ResetStacks()
    {
        Sp = 0;
        Rp = 0;
        Fp = 0;
        DebugDepth = 0;
    }
}
