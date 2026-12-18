using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Forth.Engine;
using Forth.Runtime;

namespace Forth.Tools;

/// <summary>How a command ended.</summary>
/// <param name="Ok">False if an error (or a stop) ended it.</param>
/// <param name="Error">The error message, such as "-13 Undefined word: FOO".</param>
/// <param name="Location">file:line of the error, if it was in a file.</param>
/// <param name="ErrorLine">The source line that was being interpreted.</param>
/// <param name="Stacks">The stacks afterwards.</param>
/// <param name="Dictionary">The dictionary afterwards.</param>
/// <param name="Elapsed">How long it ran.</param>
/// <param name="Bye">True if the program ran BYE.</param>
public sealed record RunResult(bool Ok, string? Error, string? Location, string? ErrorLine,
    StackSnapshot Stacks, DictionarySnapshot Dictionary, TimeSpan Elapsed, bool Bye = false);

/// <summary>
/// Runs a <see cref="ForthEngine"/> on its own thread so that the UI stays responsive
/// while Forth code runs, pauses in the debugger, or waits for KEY / ACCEPT.
/// <para>
/// Commands are queued and run one at a time. Output and input go through events and
/// <see cref="ProvideInput"/>, so any UI (or a test) can drive the engine.
/// </para>
/// </summary>
public sealed class EngineHost : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _thread;
    private readonly ConsoleInput _input;
    private StackSnapshot _lastStacks = StackSnapshot.Empty;
    private volatile bool _running;

    public EngineHost(bool debugHooks = true)
    {
        _input = new ConsoleInput(this);
        Debugger = new ForthDebugger();
        Engine = new ForthEngine(new EventWriter(this), _input);
        Engine.DebugHooks = debugHooks;
        Engine.VM.Debugger = Debugger;
        Dictionary = DictionarySnapshot.Take(Engine);
        // Forth code can recurse deeply; give the engine a big stack like the CLI does.
        _thread = new Thread(Loop, 256 * 1024 * 1024) { IsBackground = true, Name = "Forth engine" };
        // So programs run from the IDE can use Windows Forms and WPF (they need a single-threaded apartment).
        if (OperatingSystem.IsWindows()) _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    public ForthEngine Engine { get; }

    public ForthDebugger Debugger { get; }

    /// <summary>The dictionary after the last command.</summary>
    public DictionarySnapshot Dictionary { get; private set; }

    /// <summary>The stacks after the last command.</summary>
    public StackSnapshot Stacks => _lastStacks;

    /// <summary>True while a command runs (including while it is paused or waiting for input).</summary>
    public bool IsRunning => _running;

    /// <summary>True while the program waits for a line of input.</summary>
    public bool IsWaitingForInput => _input.Waiting;

    /// <summary>Text the program printed. Raised on the engine's thread.</summary>
    public event Action<string>? Output;

    /// <summary>The program wants input (KEY, ACCEPT). Raised on the engine's thread.</summary>
    public event Action? InputRequested;

    /// <summary>A command finished. Raised on the engine's thread.</summary>
    public event Action<RunResult>? Finished;

    /// <summary>Interprets one REPL line.</summary>
    public Task<RunResult> InterpretLineAsync(string line) => Run(e => e.InterpretLine(line));

    /// <summary>Interprets a whole source text as if it were the file <paramref name="path"/>.</summary>
    public Task<RunResult> RunTextAsync(string text, string path) => Run(e => e.EvaluateText(text, path));

    /// <summary>Includes a file from disk.</summary>
    public Task<RunResult> IncludeFileAsync(string path) => Run(e => e.IncludeFile(path));

    /// <summary>Runs <paramref name="query"/> on the engine's thread (after any queued commands).</summary>
    public Task<T> QueryAsync<T>(Func<ForthEngine, T> query)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try { tcs.SetResult(query(Engine)); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    /// <summary>Gives the program a line of input (when <see cref="IsWaitingForInput"/>).</summary>
    public void ProvideInput(string line) => _input.Provide(line);

    /// <summary>Stops the running command: at the next debug hook, at a pause, or at an input wait.</summary>
    public void Stop()
    {
        if (!_running) return;
        Debugger.Stop();
        _input.Cancel();
    }

    private Task<RunResult> Run(Action<ForthEngine> action)
    {
        var tcs = new TaskCompletionSource<RunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            var result = Execute(action);
            tcs.SetResult(result);
            Finished?.Invoke(result);
        });
        return tcs.Task;
    }

    private RunResult Execute(Action<ForthEngine> action)
    {
        Debugger.Reset();
        _input.Reset();
        _running = true;
        var sw = Stopwatch.StartNew();
        string? error = null;
        bool bye = false;
        try
        {
            action(Engine);
        }
        catch (ForthByeException)
        {
            bye = true;
        }
        catch (ForthException ex)
        {
            error = ex.Message;
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            Engine.ResetAfterError();
        }
        finally
        {
            _running = false;
            Engine.VM.Out.Flush();
        }
        sw.Stop();
        _lastStacks = StackSnapshot.Take(Engine.VM, _lastStacks);
        Dictionary = DictionarySnapshot.Take(Engine);
        return new RunResult(error == null, error, error == null ? null : Engine.ErrorLocation,
            error == null ? null : Engine.ErrorLine, _lastStacks, Dictionary, sw.Elapsed, bye);
    }

    private void Loop()
    {
        foreach (var work in _queue.GetConsumingEnumerable()) work();
    }

    public void Dispose()
    {
        Stop();
        _queue.CompleteAdding();
    }

    /// <summary>Sends everything written to <see cref="Output"/>, in small batches.</summary>
    private sealed class EventWriter(EngineHost host) : TextWriter
    {
        private readonly StringBuilder _buf = new();

        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value)
        {
            _buf.Append(value);
            if (value == '\n' || _buf.Length >= 4096) Flush();
        }

        public override void Write(string? value)
        {
            if (value == null) return;
            _buf.Append(value);
            if (value.Contains('\n') || _buf.Length >= 4096) Flush();
        }

        public override void Flush()
        {
            if (_buf.Length == 0) return;
            string s = _buf.ToString();
            _buf.Clear();
            host.Output?.Invoke(s);
        }
    }

    /// <summary>Console input that waits for <see cref="ProvideInput"/>.</summary>
    private sealed class ConsoleInput(EngineHost host) : TextReader
    {
        private readonly BlockingCollection<string> _lines = new();
        private CancellationTokenSource _cts = new();
        private string? _current;
        private int _pos;

        public volatile bool Waiting;

        public void Provide(string line) => _lines.Add(line);

        public void Cancel() => _cts.Cancel();

        public void Reset()
        {
            if (_cts.IsCancellationRequested) _cts = new CancellationTokenSource();
        }

        private string Next()
        {
            host.Engine.VM.Out.Flush();
            Waiting = true;
            host.InputRequested?.Invoke();
            try
            {
                return _lines.Take(_cts.Token);
            }
            catch (OperationCanceledException)
            {
                throw new ForthStopException();
            }
            finally
            {
                Waiting = false;
            }
        }

        public override string? ReadLine()
        {
            if (_current != null)
            {
                string rest = _current[_pos..].TrimEnd('\n');
                _current = null;
                return rest;
            }
            return Next();
        }

        public override int Read()
        {
            if (_current == null)
            {
                _current = Next() + "\n";
                _pos = 0;
            }
            char c = _current[_pos++];
            if (_pos >= _current.Length) _current = null;
            return c;
        }

        public override int Peek()
        {
            if (_current == null)
            {
                _current = Next() + "\n";
                _pos = 0;
            }
            return _current[_pos];
        }
    }
}
