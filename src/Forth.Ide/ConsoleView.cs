using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;

namespace Forth.Ide;

/// <summary>
/// The console: program output above, a REPL input line below with history (Up/Down).
/// While a program waits for input (KEY, ACCEPT) the line is sent to it instead.
/// </summary>
public sealed class ConsoleView : UserControl
{
    private const int MaxChars = 2_000_000;

    private readonly TextEditor _output;
    private readonly TextBox _input;
    private readonly TextBlock _prompt;
    private readonly List<string> _history = new();
    private readonly StringBuilder _pending = new();
    private readonly DispatcherTimer _flush;
    private int _historyIndex;

    public ConsoleView()
    {
        _output = new TextEditor
        {
            Document = new TextDocument(),
            IsReadOnly = true,
            FontFamily = IdeTheme.Mono,
            FontSize = 13,
            WordWrap = true,
            Padding = new Thickness(4),
        };
        _output.Options.EnableHyperlinks = false;
        _prompt = new TextBlock
        {
            Text = "ok>",
            FontFamily = IdeTheme.Mono,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Thickness(6, 0),
            Foreground = IdeTheme.Ok,
        };
        _input = new TextBox
        {
            FontFamily = IdeTheme.Mono,
            PlaceholderText = "Type Forth here and press Enter",
            Margin = new Thickness(0, 4, 4, 4),
        };
        _input.KeyDown += OnKeyDown;

        var inputRow = new DockPanel();
        DockPanel.SetDock(_prompt, Dock.Left);
        inputRow.Children.Add(_prompt);
        inputRow.Children.Add(_input);

        var dock = new DockPanel();
        DockPanel.SetDock(inputRow, Dock.Bottom);
        dock.Children.Add(inputRow);
        dock.Children.Add(_output);
        Content = dock;

        _flush = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _flush.Tick += (_, _) => Flush();
        _flush.Start();
    }

    /// <summary>The user pressed Enter on a line.</summary>
    public event Action<string>? LineEntered;

    public TextBox Input => _input;

    public string OutputText
    {
        get
        {
            Flush();
            return _output.Document.Text;
        }
    }

    /// <summary>Shows "ok>" when idle, "input>" when the program waits, "…" while busy.</summary>
    public void SetPrompt(string prompt) => _prompt.Text = prompt;

    /// <summary>Adds text from any thread; it appears on the next timer tick.</summary>
    public void Append(string text)
    {
        lock (_pending) _pending.Append(text);
    }

    public void Clear()
    {
        lock (_pending) _pending.Clear();
        _output.Document.Text = "";
    }

    /// <summary>Moves buffered text into the view (UI thread).</summary>
    public void Flush()
    {
        string text;
        lock (_pending)
        {
            if (_pending.Length == 0) return;
            text = _pending.ToString();
            _pending.Clear();
        }
        var doc = _output.Document;
        doc.Insert(doc.TextLength, text);
        if (doc.TextLength > MaxChars) doc.Remove(0, doc.TextLength - MaxChars / 2);
        _output.ScrollToEnd();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                string line = _input.Text ?? "";
                _input.Text = "";
                if (line.Length > 0 && (_history.Count == 0 || _history[^1] != line)) _history.Add(line);
                _historyIndex = _history.Count;
                LineEntered?.Invoke(line);
                e.Handled = true;
                break;
            case Key.Up when _history.Count > 0:
                _historyIndex = Math.Max(0, _historyIndex - 1);
                _input.Text = _history[_historyIndex];
                _input.CaretIndex = _input.Text.Length;
                e.Handled = true;
                break;
            case Key.Down when _history.Count > 0:
                _historyIndex = Math.Min(_history.Count, _historyIndex + 1);
                _input.Text = _historyIndex < _history.Count ? _history[_historyIndex] : "";
                _input.CaretIndex = _input.Text.Length;
                e.Handled = true;
                break;
        }
    }
}
