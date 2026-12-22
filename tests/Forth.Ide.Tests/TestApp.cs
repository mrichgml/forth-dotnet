using Avalonia;
using Avalonia.Headless;
using Forth.Ai;
using Forth.Ide;

[assembly: AvaloniaTestApplication(typeof(Forth.Ide.Tests.TestApp))]

namespace Forth.Ide.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp()
    {
        // Never read or change the real user's IDE settings or key store.
        Environment.SetEnvironmentVariable("FORTH_IDE_SETTINGS", Path.Combine(Path.GetTempPath(), $"forth-ide-test-settings-{Environment.ProcessId}.json"));
        IdeServices.Secrets = new MemorySecretStore();
        IdeServices.CreateChatClient = (_, _) => throw new InvalidOperationException("IDE tests must not call a real AI provider.");
        return AppBuilder.Configure<App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
