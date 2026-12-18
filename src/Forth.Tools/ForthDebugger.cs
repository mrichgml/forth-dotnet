using Forth.Runtime;

namespace Forth.Tools;

/// <summary>Why the program paused.</summary>
public enum PauseReason
{
    Breakpoint,
    Step,
    PauseRequested,
}

/// <summary>What the debugger reports when the program pauses.</summary>
public sealed record PauseInfo(DebugLocation Location, int Depth, PauseReason Reason, StackSnapshot Stacks);

/// <summary>
/// Breakpoints and stepping for code compiled with debug hooks.
/// <para>
/// <see cref="OnStep"/> runs on the engine's thread before each token. When it decides to
/// stop it raises <see cref="Paused"/> and blocks until the UI calls <see cref="Continue"/>,
/// one of the step methods, or <see cref="Stop"/>. Every other member is safe to call
/// from any thread.
/// </para>
/// </summary>
public sealed class ForthDebugger : IForthDebugger
{
    private enum Mode { Run, StepInto, StepOver, StepOut, Pause }

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly object _lock = new();
    private readonly HashSet<(string File, int Line)> _lineBreaks = new();
    private readonly HashSet<string> _wordBreaks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ManualResetEventSlim _resume = new(false);
    private Mode _mode = Mode.Run;
    private int _stepDepth;
    private volatile bool _stop;
    private volatile bool _paused;
    private DebugLocation? _prev;
    private int _prevDepth;
    private StackSnapshot? _lastStacks;

    /// <summary>Raised on the engine's thread when the program pauses. Handlers must not block.</summary>
    public event Action<PauseInfo>? Paused;

    /// <summary>Raised on the engine's thread when a paused program carries on.</summary>
    public event Action? Resumed;

    /// <summary>True while the engine is blocked at a pause.</summary>
    public bool IsPaused => _paused;

    // ---------------- Breakpoints ----------------

    private static string Norm(string file) => Path.GetFullPath(file);

    public void SetLineBreakpoint(string file, int line, bool on)
    {
        lock (_lock)
        {
            if (on) _lineBreaks.Add((Norm(file), line));
            else _lineBreaks.Remove((Norm(file), line));
        }
    }

    public bool HasLineBreakpoint(string file, int line)
    {
        lock (_lock) return _lineBreaks.Contains((Norm(file), line));
    }

    /// <summary>Removes every line breakpoint in <paramref name="file"/> and sets <paramref name="lines"/>.</summary>
    public void SetLineBreakpoints(string file, IEnumerable<int> lines)
    {
        string f = Norm(file);
        lock (_lock)
        {
            _lineBreaks.RemoveWhere(b => PathComparer.Equals(b.File, f));
            foreach (int l in lines) _lineBreaks.Add((f, l));
        }
    }

    public void SetWordBreakpoint(string word, bool on)
    {
        lock (_lock)
        {
            if (on) _wordBreaks.Add(word);
            else _wordBreaks.Remove(word);
        }
    }

    public IReadOnlyList<string> WordBreakpoints
    {
        get { lock (_lock) return _wordBreaks.ToList(); }
    }

    // ---------------- Commands ----------------

    /// <summary>Pauses at the next token that has a debug hook.</summary>
    public void Pause()
    {
        lock (_lock) if (!_paused) _mode = Mode.Pause;
    }

    /// <summary>Runs until the next breakpoint.</summary>
    public void Continue() => Release(Mode.Run);

    /// <summary>Runs one token, going into words it calls.</summary>
    public void StepInto() => Release(Mode.StepInto);

    /// <summary>Runs one token; a call to a word runs to completion.</summary>
    public void StepOver() => Release(Mode.StepOver);

    /// <summary>Runs until the current word returns.</summary>
    public void StepOut() => Release(Mode.StepOut);

    /// <summary>Stops the program: the next hook (or the current pause) throws <see cref="ForthStopException"/>.</summary>
    public void Stop()
    {
        _stop = true;
        _resume.Set();
    }

    /// <summary>Clears a pending stop and stepping state before a new run.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _stop = false;
            _mode = Mode.Run;
            _prev = null;
            _lastStacks = null;
        }
    }

    private void Release(Mode m)
    {
        lock (_lock)
        {
            _mode = m;
        }
        _resume.Set();
    }

    // ---------------- Hook ----------------

    /// <inheritdoc/>
    public void OnStep(ForthVM vm, DebugLocation loc, int depth)
    {
        if (_stop) ThrowStop();

        PauseReason? reason = null;
        lock (_lock)
        {
            switch (_mode)
            {
                case Mode.Pause: reason = PauseReason.PauseRequested; break;
                case Mode.StepInto: reason = PauseReason.Step; break;
                case Mode.StepOver when depth <= _stepDepth: reason = PauseReason.Step; break;
                case Mode.StepOut when depth < _stepDepth: reason = PauseReason.Step; break;
            }
            if (reason == null && IsBreakpoint(loc, depth)) reason = PauseReason.Breakpoint;
            _prev = loc;
            _prevDepth = depth;
            if (reason == null) return;
            _mode = Mode.Run;
            _stepDepth = depth;
            _resume.Reset();
            _paused = true;
        }

        var stacks = StackSnapshot.Take(vm, _lastStacks);
        _lastStacks = stacks;
        try
        {
            Paused?.Invoke(new PauseInfo(loc, depth, reason.Value, stacks));
            _resume.Wait();
        }
        finally
        {
            _paused = false;
        }
        if (_stop) ThrowStop();
        Resumed?.Invoke();
    }

    private void ThrowStop()
    {
        _stop = false;
        throw new ForthStopException();
    }

    /// <summary>
    /// A word breakpoint fires on the first token of each call of the word. A line
    /// breakpoint fires when execution arrives at the line: from another line, from
    /// another call depth, or by jumping back to an earlier token on the same line (a loop).
    /// </summary>
    private bool IsBreakpoint(DebugLocation loc, int depth)
    {
        var prev = _prev;
        bool entered = prev == null || depth > _prevDepth || prev.Word != loc.Word;
        if (entered && loc.Word.Length > 0 && _wordBreaks.Contains(loc.Word)) return true;
        if (loc.File == null || loc.Line == 0 || _lineBreaks.Count == 0) return false;
        if (!_lineBreaks.Contains((Norm(loc.File), loc.Line))) return false;
        bool arrived = prev == null || depth != _prevDepth || prev.Line != loc.Line
            || !PathComparer.Equals(prev.File ?? "", loc.File) || loc.Column <= prev.Column;
        return arrived;
    }
}
