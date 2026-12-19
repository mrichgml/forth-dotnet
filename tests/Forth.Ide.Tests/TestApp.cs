using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Forth.Ide.Tests.TestApp))]

namespace Forth.Ide.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp()
    {
        // Never read or change the real user's IDE settings.
        Environment.SetEnvironmentVariable("FORTH_IDE_SETTINGS", Path.Combine(Path.GetTempPath(), $"forth-ide-test-settings-{Environment.ProcessId}.json"));
        return AppBuilder.Configure<App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
