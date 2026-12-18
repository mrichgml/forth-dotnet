using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Forth.Ide.Tests.TestApp))]

namespace Forth.Ide.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
