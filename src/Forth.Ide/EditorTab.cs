using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using Forth.Tools;

namespace Forth.Ide;

/// <summary>
/// One open file: an AvaloniaEdit editor with Forth colouring, folding of colon
/// definitions, a breakpoint margin and the paused-line marker.
/// </summary>
public sealed class EditorTab
{
    private static int _untitled;

    private readonly Func<DictionarySnapshot> _dictionary;
    private readonly DispatcherTimer _reclassify;
    private readonly FoldingManager _folding;
    private ClassifiedDocument _classified;

    public EditorTab(string? path, string text, Func<DictionarySnapshot> dictionary)
    {
        _dictionary = dictionary;
        Path = path;
        UntitledName = path == null ? $"untitled{++_untitled}.fs" : null;
        Editor = new TextEditor
        {
            Document = new TextDocument(text),
            ShowLineNumbers = true,
            FontFamily = IdeTheme.Mono,
            FontSize = 14,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        Editor.Options.ConvertTabsToSpaces = true;
        Editor.Options.IndentationSize = 2;
        Editor.Options.EnableHyperlinks = false;
        Editor.Options.HighlightCurrentLine = true;

        _classified = SourceClassifier.Classify(text, dictionary());
        Editor.TextArea.TextView.LineTransformers.Add(new Colorizer(this));
        Editor.TextArea.TextView.BackgroundRenderers.Add(new LineMarker(this));
        Margin = new BreakpointMargin(this);
        Editor.TextArea.LeftMargins.Insert(0, Margin);
        _folding = FoldingManager.Install(Editor.TextArea);
        UpdateFoldings();

        _reclassify = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _reclassify.Tick += (_, _) =>
        {
            _reclassify.Stop();
            Reclassify();
        };
        Editor.Document.TextChanged += (_, _) =>
        {
            if (!IsDirty)
            {
                IsDirty = true;
                DirtyChanged?.Invoke();
            }
            _reclassify.Stop();
            _reclassify.Start();
        };
    }

    public TextEditor Editor { get; }

    internal BreakpointMargin Margin { get; }

    /// <summary>The file on disk, or null for a new file.</summary>
    public string? Path { get; private set; }

    private string? UntitledName { get; }

    /// <summary>The name shown on the tab.</summary>
    public string Title => (Path != null ? System.IO.Path.GetFileName(Path) : UntitledName!) + (IsDirty ? " •" : "");

    /// <summary>The path used for breakpoints and error locations (a made-up one for new files).</summary>
    public string SourcePath => Path ?? System.IO.Path.GetFullPath(UntitledName!);

    public bool IsDirty { get; private set; }

    public event Action? DirtyChanged;

    /// <summary>Raised when the user clicks the margin to add or remove a breakpoint.</summary>
    public event Action? BreakpointsChanged;

    /// <summary>1-based lines with breakpoints.</summary>
    public SortedSet<int> Breakpoints { get; } = new();

    /// <summary>1-based line where the program is paused, or 0.</summary>
    public int ExecLine { get; private set; }

    public ClassifiedDocument Classified => _classified;

    public string Text => Editor.Document.Text;

    public void Save(string? newPath = null)
    {
        if (newPath != null) Path = System.IO.Path.GetFullPath(newPath);
        if (Path == null) throw new InvalidOperationException("no file name");
        File.WriteAllText(Path, Editor.Document.Text);
        IsDirty = false;
        DirtyChanged?.Invoke();
    }

    /// <summary>Re-colours using the latest dictionary (after a command runs).</summary>
    public void Reclassify()
    {
        _classified = SourceClassifier.Classify(Editor.Document.Text, _dictionary());
        UpdateFoldings();
        Editor.TextArea.TextView.Redraw();
    }

    private void UpdateFoldings()
    {
        var doc = Editor.Document;
        var list = new List<NewFolding>();
        foreach (var d in _classified.Definitions)
        {
            if (d.EndLine <= d.StartLine || d.EndLine >= doc.LineCount) continue;
            var start = doc.GetLineByNumber(d.StartLine + 1);
            var end = doc.GetLineByNumber(d.EndLine + 1);
            list.Add(new NewFolding(start.Offset, end.EndOffset) { Name = $": {d.Name} … ;", IsDefinition = true });
        }
        _folding.UpdateFoldings(list, -1);
    }

    public void ToggleBreakpoint(int line)
    {
        if (!Breakpoints.Remove(line)) Breakpoints.Add(line);
        Margin.InvalidateVisual();
        Editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        BreakpointsChanged?.Invoke();
    }

    /// <summary>Marks the paused line (0 to clear) and scrolls it into view.</summary>
    public void SetExecLine(int line, int column = 0)
    {
        ExecLine = line;
        if (line > 0 && line <= Editor.Document.LineCount)
        {
            Editor.ScrollTo(line, column + 1);
            Editor.TextArea.Caret.Line = line;
            Editor.TextArea.Caret.Column = column + 1;
        }
        Margin.InvalidateVisual();
        Editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
    }

    /// <summary>The token under the caret (or at a text position).</summary>
    public string? WordAt(int offset)
    {
        var doc = Editor.Document;
        if (offset < 0 || offset > doc.TextLength) return null;
        var line = doc.GetLineByOffset(offset);
        var span = _classified.SpanAt(line.LineNumber - 1, offset - line.Offset);
        if (span is { } s && s.Kind is not (TokenKind.Comment or TokenKind.String)) return s.Text;
        return null;
    }

    public string? WordAtCaret() => WordAt(Editor.CaretOffset);

    /// <summary>Replaces the whole buffer as one undo step. Does not run the text.</summary>
    public void ReplaceAll(string text)
    {
        var doc = Editor.Document;
        doc.UndoStack.StartUndoGroup();
        try { doc.Text = text; }
        finally { doc.UndoStack.EndUndoGroup(); }
    }

    /// <summary>Loads the file from disk and marks the tab clean.</summary>
    public void ReloadFromDisk()
    {
        if (Path == null) return;
        Editor.Document.Text = File.ReadAllText(Path);
        IsDirty = false;
        DirtyChanged?.Invoke();
        Reclassify();
    }

    /// <summary>Inserts <paramref name="text"/> at the caret as one undo step. Does not run it.</summary>
    public void InsertAtCaret(string text)
    {
        var doc = Editor.Document;
        doc.UndoStack.StartUndoGroup();
        try
        {
            if (Editor.SelectionLength > 0)
                doc.Replace(Editor.SelectionStart, Editor.SelectionLength, text);
            else
                doc.Insert(Editor.CaretOffset, text);
        }
        finally
        {
            doc.UndoStack.EndUndoGroup();
        }
    }

    /// <summary>Colours tokens from the latest classification; unknown words are underlined.</summary>
    private sealed class Colorizer(EditorTab tab) : DocumentColorizingTransformer
    {
        private static readonly TextDecorationCollection Underline = TextDecorations.Underline;

        protected override void ColorizeLine(DocumentLine line)
        {
            var lines = tab._classified.Lines;
            int index = line.LineNumber - 1;
            if (index >= lines.Count) return;
            foreach (var span in lines[index])
            {
                int start = line.Offset + span.Start;
                int end = Math.Min(start + span.Length, line.EndOffset);
                if (start >= end) continue;
                var brush = IdeTheme.For(span.Kind);
                bool unknown = span.Kind == TokenKind.Unknown;
                ChangeLinePart(start, end, e =>
                {
                    e.TextRunProperties.SetForegroundBrush(brush);
                    if (unknown) e.TextRunProperties.SetTextDecorations(Underline);
                });
            }
        }
    }

    /// <summary>Background for breakpoint lines and the paused line.</summary>
    private sealed class LineMarker(EditorTab tab) : IBackgroundRenderer
    {
        public KnownLayer Layer => KnownLayer.Background;

        public void Draw(TextView textView, DrawingContext dc)
        {
            foreach (var vl in textView.VisualLines)
            {
                int n = vl.FirstDocumentLine.LineNumber;
                IBrush? brush = n == tab.ExecLine ? IdeTheme.ExecLine : tab.Breakpoints.Contains(n) ? IdeTheme.BreakpointLine : null;
                if (brush == null) continue;
                double y = vl.VisualTop - textView.VerticalOffset;
                dc.FillRectangle(brush, new Rect(0, y, textView.Bounds.Width, vl.Height));
            }
        }
    }
}

/// <summary>The gutter left of the line numbers: click to toggle a breakpoint.</summary>
internal sealed class BreakpointMargin : AbstractMargin
{
    private readonly EditorTab _tab;

    public BreakpointMargin(EditorTab tab)
    {
        _tab = tab;
        Cursor = new Cursor(StandardCursorType.Hand);
        Background = Brushes.Transparent;
    }

    public IBrush Background { get; set; }

    protected override Size MeasureOverride(Size availableSize) => new(18, 0);

    protected override void OnTextViewVisualLinesChanged()
    {
        base.OnTextViewVisualLinesChanged();
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(Background, new Rect(Bounds.Size));
        var tv = TextView;
        if (tv == null || !tv.VisualLinesValid) return;
        foreach (var vl in tv.VisualLines)
        {
            int n = vl.FirstDocumentLine.LineNumber;
            double y = vl.VisualTop - tv.VerticalOffset;
            double mid = y + vl.Height / 2;
            if (_tab.Breakpoints.Contains(n))
                dc.DrawEllipse(IdeTheme.BreakpointDot, null, new Point(9, mid), 6, 6);
            if (n == _tab.ExecLine)
            {
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(new Point(3, mid - 5), true);
                    g.LineTo(new Point(15, mid));
                    g.LineTo(new Point(3, mid + 5));
                    g.EndFigure(true);
                }
                dc.DrawGeometry(IdeTheme.ExecArrow, null, geo);
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var tv = TextView;
        if (tv == null) return;
        double y = e.GetPosition(tv).Y + tv.VerticalOffset;
        var vl = tv.GetVisualLineFromVisualTop(y);
        if (vl == null) return;
        _tab.ToggleBreakpoint(vl.FirstDocumentLine.LineNumber);
        e.Handled = true;
    }
}
