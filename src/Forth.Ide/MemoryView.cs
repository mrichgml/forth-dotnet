using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Forth.Runtime;

namespace Forth.Ide;

/// <summary>A hex dump of data space. Type an address (any base prefix) or a word whose body to show.</summary>
public sealed class MemoryView : UserControl
{
    private const int Rows = 16;

    private readonly TextBox _address = new() { Width = 220, PlaceholderText = "address, $hex, or word name" };
    private readonly TextBlock _dump = new() { FontFamily = IdeTheme.Mono, Margin = new Thickness(6) };
    private readonly Func<string, long?> _resolve;
    private readonly Func<ForthVM?> _vm;
    private long _start = ForthVM.DictStart;

    public MemoryView(Func<string, long?> resolve, Func<ForthVM?> vm)
    {
        _resolve = resolve;
        _vm = vm;
        var go = new Button { Content = "Show" };
        go.Click += (_, _) => Go();
        var here = new Button { Content = "HERE" };
        here.Click += (_, _) =>
        {
            if (_vm() is { } v) _start = Math.Max(0, (v.Here - 128) & ~15);
            Refresh();
        };
        _address.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Go();
        };
        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(6),
            Children = { _address, go, here },
        };
        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(new ScrollViewer { Content = _dump, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        Content = dock;
    }

    public string DumpText => _dump.Text ?? "";

    private void Go()
    {
        string s = _address.Text?.Trim() ?? "";
        if (s.Length == 0) return;
        if (_resolve(s) is { } a) _start = a & ~15;
        Refresh();
    }

    /// <summary>Redraws from the VM's memory (call when the engine is idle or paused).</summary>
    public void Refresh()
    {
        var vm = _vm();
        if (vm == null) return;
        var mem = vm.Mem;
        var sb = new StringBuilder();
        for (int r = 0; r < Rows; r++)
        {
            long a = _start + r * 16;
            if (a < 0 || a >= mem.Length) break;
            sb.Append(a.ToString("X8", CultureInfo.InvariantCulture)).Append("  ");
            var chars = new StringBuilder();
            for (int i = 0; i < 16; i++)
            {
                long p = a + i;
                if (p < mem.Length)
                {
                    byte b = mem[p];
                    sb.Append(b.ToString("X2", CultureInfo.InvariantCulture)).Append(i == 7 ? "  " : " ");
                    chars.Append(b is >= 32 and < 127 ? (char)b : '.');
                }
            }
            sb.Append(' ').Append(chars).Append('\n');
        }
        _dump.Text = sb.ToString();
    }
}
