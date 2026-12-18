using System.Runtime.CompilerServices;

namespace Forth.Runtime.Interop;

/// <summary>
/// Maps cells to .NET objects. A cell that refers to an object holds a handle:
/// a 64-bit value whose top 16 bits are a fixed tag, then a 16-bit generation and a
/// 32-bit slot number. Handles are ordinary cells, so they can be kept on the
/// stacks, in variables, in VALUEs and in CREATE'd tables.
/// <para>
/// Unused handles are reclaimed automatically. When the table fills up, it scans
/// the data and return stacks and the used part of memory for values that look like
/// live handles, and frees every slot that nothing refers to. The scan is
/// conservative: a number that happens to look like a handle keeps its object alive,
/// but a live object is never freed.
/// </para>
/// </summary>
public sealed class ObjectTable
{
    /// <summary>The tag in the top 16 bits of every handle ("OB").</summary>
    public const long Tag = 0x4F42L << 48;

    private const int MinCollectAt = 1024;

    private readonly ForthVM _vm;
    private object?[] _objects = new object?[64];
    private ushort[] _generations = new ushort[64];
    private readonly Stack<int> _free = new();
    private readonly Dictionary<object, int> _slotOf = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<int> _pinned = new();
    private int _used;      // slots ever handed out (high-water mark)
    private int _live;      // slots holding an object
    private int _collectAt = MinCollectAt;

    internal ObjectTable(ForthVM vm) => _vm = vm;

    /// <summary>The number of objects currently referred to by handles.</summary>
    public int Count => _live;

    /// <summary>True if <paramref name="cell"/> has the shape of a handle.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsHandle(long cell) => (cell & unchecked((long)0xFFFF_0000_0000_0000UL)) == Tag;

    /// <summary>Returns a handle for <paramref name="o"/>; the same object always gets the same live handle. Null gives 0.</summary>
    public long Add(object? o)
    {
        if (o is null) return 0;
        if (_slotOf.TryGetValue(o, out int existing)) return MakeHandle(existing);
        if (_live >= _collectAt) Collect();

        int slot;
        if (_free.Count > 0)
        {
            slot = _free.Pop();
        }
        else
        {
            if (_used == _objects.Length)
            {
                Array.Resize(ref _objects, _objects.Length * 2);
                Array.Resize(ref _generations, _generations.Length * 2);
            }
            slot = _used++;
        }
        _objects[slot] = o;
        _slotOf[o] = slot;
        _live++;
        return MakeHandle(slot);
    }

    /// <summary>Returns the object a handle refers to. 0 gives null.</summary>
    public object? Get(long handle)
    {
        if (handle == 0) return null;
        if (TryGet(handle, out object? o)) return o;
        throw new ForthException(ForthError.NotAnObject, IsHandle(handle) ? "the object was freed" : handle.ToString());
    }

    /// <summary>Looks up a handle without throwing.</summary>
    public bool TryGet(long handle, out object? o)
    {
        o = null;
        if (!IsHandle(handle)) return false;
        int slot = (int)(handle & 0xFFFF_FFFF);
        int gen = (int)((handle >> 32) & 0xFFFF);
        if ((uint)slot >= (uint)_used || _generations[slot] != gen || _objects[slot] is not { } obj) return false;
        o = obj;
        return true;
    }

    /// <summary>Keeps an object alive even when no cell refers to it, for hosts that hold handles outside the VM.</summary>
    public void Pin(long handle)
    {
        if (TryGet(handle, out _)) _pinned.Add((int)(handle & 0xFFFF_FFFF));
    }

    public void Unpin(long handle) => _pinned.Remove((int)(handle & 0xFFFF_FFFF));

    /// <summary>Frees every slot that no stack item or memory cell refers to. Returns the number freed.</summary>
    public int Collect()
    {
        var marked = new bool[_used];
        foreach (int p in _pinned) if (p < _used) marked[p] = true;
        MarkCells(_vm.DS.AsSpan(0, Math.Min(_vm.Sp, _vm.DS.Length)), marked);
        MarkCells(_vm.RS.AsSpan(0, Math.Min(_vm.Rp, _vm.RS.Length)), marked);
        MarkMemory(_vm.Mem.AsSpan(0, (int)Math.Clamp(_vm.Here, 0, _vm.Mem.Length)), marked);

        int freed = 0;
        for (int slot = 0; slot < _used; slot++)
        {
            if (marked[slot] || _objects[slot] is not { } o) continue;
            _slotOf.Remove(o);
            _objects[slot] = null;
            _generations[slot]++;
            _free.Push(slot);
            _live--;
            freed++;
        }
        _collectAt = Math.Max(MinCollectAt, _live * 2);
        return freed;
    }

    private long MakeHandle(int slot) => Tag | ((long)_generations[slot] << 32) | (uint)slot;

    private void Mark(long cell, bool[] marked)
    {
        if (!IsHandle(cell)) return;
        int slot = (int)(cell & 0xFFFF_FFFF);
        if ((uint)slot < (uint)marked.Length && _generations[slot] == (int)((cell >> 32) & 0xFFFF)) marked[slot] = true;
    }

    private void MarkCells(ReadOnlySpan<long> cells, bool[] marked)
    {
        foreach (long c in cells) Mark(c, marked);
    }

    /// <summary>Finds handles stored at any byte offset: the tag's two bytes are the cell's last two (little-endian).</summary>
    private void MarkMemory(ReadOnlySpan<byte> mem, bool[] marked)
    {
        ReadOnlySpan<byte> tagBytes = [0x42, 0x4F];
        int offset = 0;
        while (true)
        {
            int i = mem[offset..].IndexOf(tagBytes);
            if (i < 0) return;
            int tagAt = offset + i;
            int cellAt = tagAt - 6;
            if (cellAt >= 0) Mark(System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(mem.Slice(cellAt, 8)), marked);
            offset = tagAt + 1;
        }
    }
}
