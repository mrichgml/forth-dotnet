using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Forth.Tools;

namespace Forth.Ide;

/// <summary>
/// The stack viewer: data, return and float stacks, top item first. Each cell shows its
/// value in the current BASE, in hex and as a character; .NET objects show their type and
/// ToString(). Items that changed since the last update are highlighted.
/// </summary>
public sealed class StackView : UserControl
{
    private readonly StackPanel _data = new() { Spacing = 1 };
    private readonly StackPanel _ret = new() { Spacing = 1 };
    private readonly StackPanel _floats = new() { Spacing = 1 };
    private readonly TextBlock _dataHeader = Header("Data stack");
    private readonly TextBlock _retHeader = Header("Return stack");
    private readonly TextBlock _floatHeader = Header("Float stack");

    public StackView()
    {
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(6),
                Spacing = 4,
                Children = { _dataHeader, _data, _floatHeader, _floats, _retHeader, _ret },
            },
        };
        Show(StackSnapshot.Empty);
    }

    /// <summary>The snapshot on display.</summary>
    public StackSnapshot Current { get; private set; } = StackSnapshot.Empty;

    private static TextBlock Header(string text) => new()
    {
        Text = text,
        FontWeight = FontWeight.SemiBold,
        Margin = new Thickness(0, 6, 0, 2),
    };

    public void Show(StackSnapshot s)
    {
        Current = s;
        _dataHeader.Text = $"Data stack ({s.Data.Count})   BASE {s.Base}";
        Fill(_data, s.Data);
        _floatHeader.Text = $"Float stack ({s.Floats.Count})";
        _floats.Children.Clear();
        foreach (var f in s.Floats) _floats.Children.Add(Row(f.Text, "", "", null, f.Changed));
        if (s.Floats.Count == 0) _floats.Children.Add(Empty());
        _retHeader.Text = $"Return stack ({s.Return.Count})";
        Fill(_ret, s.Return);
    }

    private static void Fill(Panel panel, IReadOnlyList<StackItem> items)
    {
        panel.Children.Clear();
        foreach (var i in items)
        {
            string third = i.ObjectType != null ? i.ObjectText ?? "" : i.Char.Length > 0 ? $"'{i.Char}'" : "";
            panel.Children.Add(Row(i.Text, i.ObjectType != null ? "" : i.Hex, third, i.ObjectType, i.Changed));
        }
        if (items.Count == 0) panel.Children.Add(Empty());
    }

    private static Control Empty() => new TextBlock { Text = "empty", Foreground = IdeTheme.Muted, FontStyle = FontStyle.Italic };

    private static Control Row(string main, string hex, string extra, string? objectType, bool changed)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
        };
        var mainText = new TextBlock
        {
            Text = main,
            FontFamily = IdeTheme.Mono,
            Foreground = objectType != null ? IdeTheme.For(TokenKind.DotNet) : Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var hexText = new TextBlock { Text = hex, FontFamily = IdeTheme.Mono, Foreground = IdeTheme.Muted, Margin = new Thickness(8, 0, 0, 0) };
        var extraText = new TextBlock
        {
            Text = extra,
            FontFamily = IdeTheme.Mono,
            Foreground = IdeTheme.For(TokenKind.String),
            Margin = new Thickness(8, 0, 0, 0),
            MaxWidth = 160,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(hexText, 1);
        Grid.SetColumn(extraText, 2);
        grid.Children.Add(mainText);
        grid.Children.Add(hexText);
        grid.Children.Add(extraText);
        var border = new Border
        {
            Child = grid,
            Padding = new Thickness(6, 2),
            CornerRadius = new CornerRadius(3),
            Background = changed ? IdeTheme.ChangedBackground : new SolidColorBrush(Color.Parse("#252526")),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        ToolTip.SetTip(border, objectType != null ? $"{objectType}: {extra}" : $"{main}  {hex}  {extra}");
        return border;
    }
}
