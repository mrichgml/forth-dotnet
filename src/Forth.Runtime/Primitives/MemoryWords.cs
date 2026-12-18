namespace Forth.Runtime.Primitives;

/// <summary>Data space access, allocation and system variables.</summary>
public static class MemoryWords
{
    [ForthWord("@", Effect = "( a-addr -- x )")]
    public static void Fetch(ForthVM vm) => vm.Push(vm.FetchCell(vm.Pop()));

    [ForthWord("!", Effect = "( x a-addr -- )")]
    public static void Store(ForthVM vm) { long a = vm.Pop(); vm.StoreCell(a, vm.Pop()); }

    [ForthWord("C@", Effect = "( c-addr -- char )")]
    public static void CFetch(ForthVM vm) => vm.Push(vm.FetchByte(vm.Pop()));

    [ForthWord("C!", Effect = "( char c-addr -- )")]
    public static void CStore(ForthVM vm) { long a = vm.Pop(); vm.StoreByte(a, vm.Pop()); }

    [ForthWord("+!", Effect = "( n a-addr -- )")]
    public static void PlusStore(ForthVM vm)
    {
        long a = vm.Pop(), n = vm.Pop();
        vm.StoreCell(a, unchecked(vm.FetchCell(a) + n));
    }

    [ForthWord("CELL+", Effect = "( a-addr -- a-addr+8 )")]
    public static void CellPlus(ForthVM vm) => vm.Push(vm.Pop() + ForthVM.CellSize);

    [ForthWord("CELLS", Effect = "( n -- n*8 )")]
    public static void Cells(ForthVM vm) => vm.Push(vm.Pop() * ForthVM.CellSize);

    [ForthWord("CHAR+", Effect = "( c-addr -- c-addr+1 )")]
    public static void CharPlus(ForthVM vm) => vm.Push(vm.Pop() + 1);

    [ForthWord("CHARS", Effect = "( n -- n )")]
    public static void Chars(ForthVM vm) { }

    [ForthWord("ALIGNED", Effect = "( addr -- a-addr )")]
    public static void AlignedW(ForthVM vm) => vm.Push(ForthVM.Aligned(vm.Pop()));

    [ForthWord("ALIGN", Effect = "( -- )")]
    public static void Align(ForthVM vm) => vm.Align();

    [ForthWord("HERE", Effect = "( -- addr )")]
    public static void HereW(ForthVM vm) => vm.Push(vm.Here);

    [ForthWord("ALLOT", Effect = "( n -- )")]
    public static void AllotW(ForthVM vm) => vm.Allot(vm.Pop());

    [ForthWord(",", Effect = "( x -- )")]
    public static void Comma(ForthVM vm) => vm.CommaCell(vm.Pop());

    [ForthWord("C,", Effect = "( char -- )")]
    public static void CComma(ForthVM vm) => vm.CommaByte(vm.Pop());

    [ForthWord("UNUSED", Effect = "( -- u )")]
    public static void Unused(ForthVM vm) => vm.Push(vm.StringSpace - vm.Here);

    [ForthWord("PAD", Effect = "( -- c-addr )")]
    public static void PadW(ForthVM vm) => vm.Push(ForthVM.Pad);

    [ForthWord("FILL", Effect = "( c-addr u char -- )")]
    public static void Fill(ForthVM vm)
    {
        long c = vm.Pop(), u = vm.Pop(), a = vm.Pop();
        if (u > 0) vm.Bytes(a, u).Fill((byte)c);
    }

    [ForthWord("ERASE", Effect = "( addr u -- )")]
    public static void Erase(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        if (u > 0) vm.Bytes(a, u).Clear();
    }

    [ForthWord("BLANK", Effect = "( c-addr u -- )")]
    public static void Blank(ForthVM vm)
    {
        long u = vm.Pop(), a = vm.Pop();
        if (u > 0) vm.Bytes(a, u).Fill((byte)' ');
    }

    [ForthWord("MOVE", Effect = "( addr1 addr2 u -- )")]
    public static void Move(ForthVM vm)
    {
        long u = vm.Pop(), to = vm.Pop(), from = vm.Pop();
        if (u > 0) vm.Bytes(from, u).CopyTo(vm.Bytes(to, u));
    }

    [ForthWord("CMOVE", Effect = "( c-addr1 c-addr2 u -- )", Doc = "Copy from low addresses to high, byte by byte.")]
    public static void CMove(ForthVM vm)
    {
        long u = vm.Pop(), to = vm.Pop(), from = vm.Pop();
        if (u <= 0) return;
        vm.CheckAddr(from, u);
        _ = vm.Bytes(to, u);   // checks the range and records it for ATTEMPT
        for (long i = 0; i < u; i++) vm.Mem[to + i] = vm.Mem[from + i];
    }

    [ForthWord("CMOVE>", Effect = "( c-addr1 c-addr2 u -- )", Doc = "Copy from high addresses to low, byte by byte.")]
    public static void CMoveUp(ForthVM vm)
    {
        long u = vm.Pop(), to = vm.Pop(), from = vm.Pop();
        if (u <= 0) return;
        vm.CheckAddr(from, u);
        _ = vm.Bytes(to, u);
        for (long i = u - 1; i >= 0; i--) vm.Mem[to + i] = vm.Mem[from + i];
    }

    [ForthWord("COUNT", Effect = "( c-addr1 -- c-addr2 u )")]
    public static void Count(ForthVM vm)
    {
        long a = vm.Pop();
        vm.Push(a + 1);
        vm.Push(vm.FetchByte(a));
    }

    [ForthWord("BASE", Effect = "( -- a-addr )")]
    public static void BaseW(ForthVM vm) => vm.Push(ForthVM.AddrBase);

    [ForthWord("STATE", Effect = "( -- a-addr )")]
    public static void StateW(ForthVM vm) => vm.Push(ForthVM.AddrState);

    [ForthWord(">IN", Effect = "( -- a-addr )")]
    public static void ToInW(ForthVM vm) => vm.Push(ForthVM.AddrToIn);

    [ForthWord("DECIMAL", Effect = "( -- )")]
    public static void Decimal(ForthVM vm) => vm.Base = 10;

    [ForthWord("HEX", Effect = "( -- )")]
    public static void Hex(ForthVM vm) => vm.Base = 16;

    [ForthWord("BL", Effect = "( -- char )")]
    public static void Bl(ForthVM vm) => vm.Push(32);

    [ForthWord("SOURCE", Effect = "( -- c-addr u )")]
    public static void Source(ForthVM vm)
    {
        vm.Push(vm.SourceAddr);
        vm.Push(vm.SourceLen);
    }

    [ForthWord("SOURCE-ID", Effect = "( -- 0 | -1 | fileid )")]
    public static void SourceIdW(ForthVM vm) => vm.Push(vm.SourceId);
}
