using Avalonia.Media;
using Forth.Tools;

namespace Forth.Ide;

/// <summary>Colours and fonts used by the IDE.</summary>
internal static class IdeTheme
{
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, Liberation Mono, monospace");

    public static readonly IBrush ChangedBackground = new SolidColorBrush(Color.Parse("#4D6B4E1A"));
    public static readonly IBrush ExecLine = new SolidColorBrush(Color.Parse("#55E2C08D"));
    public static readonly IBrush BreakpointLine = new SolidColorBrush(Color.Parse("#40E51400"));
    public static readonly IBrush BreakpointDot = new SolidColorBrush(Color.Parse("#E51400"));
    public static readonly IBrush ExecArrow = new SolidColorBrush(Color.Parse("#FFCC00"));
    public static readonly IBrush Error = new SolidColorBrush(Color.Parse("#F48771"));
    public static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#8C8C8C"));
    public static readonly IBrush Ok = new SolidColorBrush(Color.Parse("#89D185"));

    private static readonly Dictionary<TokenKind, IBrush> Brushes = new()
    {
        [TokenKind.Comment] = new SolidColorBrush(Color.Parse("#6A9955")),
        [TokenKind.String] = new SolidColorBrush(Color.Parse("#CE9178")),
        [TokenKind.Number] = new SolidColorBrush(Color.Parse("#B5CEA8")),
        [TokenKind.Word] = new SolidColorBrush(Color.Parse("#9CDCFE")),
        [TokenKind.Immediate] = new SolidColorBrush(Color.Parse("#C586C0")),
        [TokenKind.Defining] = new SolidColorBrush(Color.Parse("#569CD6")),
        [TokenKind.DefinedName] = new SolidColorBrush(Color.Parse("#DCDCAA")),
        [TokenKind.LocalWord] = new SolidColorBrush(Color.Parse("#4EC9B0")),
        [TokenKind.DotNet] = new SolidColorBrush(Color.Parse("#D7BA7D")),
        [TokenKind.Unknown] = new SolidColorBrush(Color.Parse("#F48771")),
    };

    public static IBrush For(TokenKind kind) => Brushes[kind];
}
