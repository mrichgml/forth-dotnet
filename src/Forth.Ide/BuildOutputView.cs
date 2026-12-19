using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;

namespace Forth.Ide;

/// <summary>The Build tab: output of builds, speed comparisons and built programs.</summary>
public sealed class BuildOutputView : UserControl
{
    private readonly TextEditor _output;
    private readonly StringBuilder _pending = new();
    private readonly object _lock = new();
    private bool _posted;

    public BuildOutputView()
    {
        _output = new TextEditor
        {
            Document = new TextDocument(),
            IsReadOnly = true,
            FontFamily = IdeTheme.Mono,
            FontSize = 13,
            WordWrap = false,
            Padding = new Thickness(4),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        _output.Options.EnableHyperlinks = false;
        Content = _output;
    }

    /// <summary>Everything shown so far (used by the tests).</summary>
    public string Text
    {
        get
        {
            lock (_lock) return _output.Document.Text + _pending;
        }
    }

    /// <summary>Adds text; safe to call from any thread.</summary>
    public void Append(string text)
    {
        lock (_lock)
        {
            _pending.Append(text);
            if (_posted) return;
            _posted = true;
        }
        Dispatcher.UIThread.Post(Flush);
    }

    public void AppendLine(string line) => Append(line + "\n");

    public void Clear()
    {
        lock (_lock)
        {
            _pending.Clear();
            _output.Document.Text = "";
        }
    }

    private void Flush()
    {
        string text;
        lock (_lock)
        {
            text = _pending.ToString();
            _pending.Clear();
            _posted = false;
            _output.Document.Insert(_output.Document.TextLength, text);
        }
        _output.ScrollToLine(_output.Document.LineCount);
    }
}
