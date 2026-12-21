using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Forth.Tools;

namespace Forth.Ide;

/// <summary>A searchable list of the words in the dictionary, newest first.</summary>
public sealed class DictionaryView : UserControl
{
    private readonly TextBox _search = new() { PlaceholderText = "Search words", Margin = new Thickness(6) };
    private readonly ListBox _list = new();
    private readonly TextBlock _count = new() { Foreground = IdeTheme.Muted, Margin = new Thickness(6, 0, 6, 4) };
    private DictionarySnapshot _dict = DictionarySnapshot.Empty;

    public DictionaryView()
    {
        _list.ItemTemplate = new FuncDataTemplate<WordInfo>((w, _) =>
        {
            if (w == null) return new TextBlock();
            var name = new TextBlock
            {
                Text = w.Name,
                FontFamily = IdeTheme.Mono,
                Foreground = IdeTheme.For(w.Immediate ? TokenKind.Immediate : w.File != null ? TokenKind.LocalWord : TokenKind.Word),
            };
            var effect = new TextBlock
            {
                Text = w.Effect ?? "",
                FontFamily = IdeTheme.Mono,
                FontSize = 11,
                Foreground = IdeTheme.Muted,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var panel = new StackPanel { Children = { name } };
            if (w.Effect != null) panel.Children.Add(effect);
            ToolTip.SetTip(panel, Describe(w));
            return panel;
        });
        _list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters = { new Setter(ListBoxItem.PaddingProperty, new Thickness(10, 3)) },
        });
        // One click (or Enter) goes to the word's definition.
        _list.Tapped += (_, e) =>
        {
            if (e.Source is Visual v && v.FindAncestorOfType<ListBoxItem>(includeSelf: true) != null && _list.SelectedItem is WordInfo w)
                WordActivated?.Invoke(w);
        };
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter && _list.SelectedItem is WordInfo w)
            {
                WordActivated?.Invoke(w);
                e.Handled = true;
            }
        };
        _search.TextChanged += (_, _) => Refresh();
        var dock = new DockPanel();
        DockPanel.SetDock(_search, Dock.Top);
        DockPanel.SetDock(_count, Dock.Top);
        dock.Children.Add(_search);
        dock.Children.Add(_count);
        dock.Children.Add(_list);
        Content = dock;
    }

    /// <summary>A click (or Enter) on a word.</summary>
    public event Action<WordInfo>? WordActivated;

    public ListBox List => _list;

    /// <summary>Acts as if <paramref name="w"/> was clicked.</summary>
    public void Activate(WordInfo w) => WordActivated?.Invoke(w);

    public static string Describe(WordInfo w)
    {
        var parts = new List<string> { w.Name + (w.Effect != null ? "  " + w.Effect : "") };
        parts.Add($"{w.Kind}{(w.Immediate ? ", immediate" : "")} in {w.WordList}");
        if (w.Doc != null) parts.Add(w.Doc);
        if (w.File != null) parts.Add($"{System.IO.Path.GetFileName(w.File)}:{w.Line}");
        return string.Join("\n", parts);
    }

    public void Show(DictionarySnapshot dict)
    {
        _dict = dict;
        Refresh();
    }

    private void Refresh()
    {
        string q = _search.Text?.Trim() ?? "";
        var items = _dict.Words.Reverse()
            .Where(w => q.Length == 0 || w.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(w => w.Name.ToUpperInvariant())
            .ToList();
        _list.ItemsSource = items;
        _count.Text = $"{items.Count} words";
    }
}
