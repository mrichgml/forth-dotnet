#pragma warning disable CS0618 // Bitmap.Save(string): the simple overload is all the screenshots need
using Avalonia.Headless;
using Avalonia.Headless.XUnit;

namespace Forth.Ide.Tests;

/// <summary>
/// Renders the IDE for the documentation. Set FORTH_IDE_SCREENSHOTS to a folder to save
/// the images (docs/images in the repository); otherwise this only checks that rendering works.
/// </summary>
public class Screenshots
{
    [AvaloniaFact]
    public async Task Render_ide_screenshots()
    {
        string? dir = Environment.GetEnvironmentVariable("FORTH_IDE_SCREENSHOTS");
        var w = new MainWindow { Width = 1280, Height = 760 };
        w.Show();
        var tab = w.CurrentTab!;
        tab.Editor.Document.Text = IdeTests.Example;
        await w.RunCurrentAsync();
        await w.InterpretAsync("2 3 4 * HEX FF DECIMAL 1.5E0");
        var frame = w.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (dir != null)
        {
            Directory.CreateDirectory(dir);
            frame!.Save(Path.Combine(dir, "ide-overview.png"));
        }

        await w.InterpretAsync("DEPTH 0 ?DO DROP LOOP FDEPTH 0 ?DO FDROP LOOP");
        tab.ToggleBreakpoint(5);
        var run = w.RunCurrentAsync();
        await IdeTests.Until(() => w.Pause != null);
        w.Host.Debugger.StepOver();
        await IdeTests.Until(() => w.Pause is { Location.Token: "SQUARE" });
        frame = w.CaptureRenderedFrame();
        if (dir != null) frame!.Save(Path.Combine(dir, "ide-debugger.png"));
        tab.ToggleBreakpoint(5);
        w.RunOrContinue();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        w.Close();
    }

    /// <summary>
    /// The Build tab after Compare speed on examples/benchmark.fs. Takes a while (the benchmark runs
    /// four ways), so it only runs when saving screenshots.
    /// </summary>
    [AvaloniaFact]
    public async Task Render_build_screenshot()
    {
        string? dir = Environment.GetEnvironmentVariable("FORTH_IDE_SCREENSHOTS");
        if (dir == null) return;
        string? repo = AppContext.BaseDirectory;
        while (repo != null && !File.Exists(Path.Combine(repo, "Forth.slnx"))) repo = Path.GetDirectoryName(repo);
        string work = Directory.CreateTempSubdirectory("forth-shot-").FullName;
        string src = Path.Combine(work, "benchmark.fs");
        File.Copy(Path.Combine(repo!, "examples", "benchmark.fs"), src);
        var w = new MainWindow { Width = 1280, Height = 860 };
        w.Show();
        w.OpenFile(src);
        var compare = w.CompareAsync(includeNative: Environment.GetEnvironmentVariable("FORTH_NATIVE_TESTS") == "1");
        await IdeTests.Until(() => compare.IsCompleted, 600_000);
        await IdeTests.Until(() => w.BuildOutput.Text.Contains("Speed-up:"));
        await Task.Delay(200);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Directory.CreateDirectory(dir);
        w.CaptureRenderedFrame()!.Save(Path.Combine(dir, "ide-build.png"));
        w.Close();
        Directory.Delete(work, true);
    }

    [AvaloniaFact]
    public void Render_settings_screenshot()
    {
        string? dir = Environment.GetEnvironmentVariable("FORTH_IDE_SCREENSHOTS");
        var win = new SettingsWindow(new IdeSettings { BuildFolder = OperatingSystem.IsWindows() ? @"C:\Forth\builds" : "/home/me/forth/builds" });
        win.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var frame = win.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (dir != null)
        {
            Directory.CreateDirectory(dir);
            frame!.Save(Path.Combine(dir, "ide-settings.png"));
        }
        win.Close();
    }

    [AvaloniaFact]
    public void Render_chat_screenshot()
    {
        string? dir = Environment.GetEnvironmentVariable("FORTH_IDE_SCREENSHOTS");
        var previous = File.Exists(IdeSettings.FilePath) ? File.ReadAllText(IdeSettings.FilePath) : null;
        var settings = IdeSettings.Load();
        settings.AiProviders = [SavedAiProvider.From(Forth.Ai.AiProvider.Ollama with { Model = "llama3.2" })];
        settings.SelectedAiProviderId = "ollama";
        settings.Save();

        var w = new MainWindow { Width = 1280, Height = 760 };
        w.Show();
        w.CurrentTab!.Editor.Document.Text = IdeTests.Example;
        w.SetChatOpen(true);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var frame = w.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (dir != null)
        {
            Directory.CreateDirectory(dir);
            frame!.Save(Path.Combine(dir, "ide-chat.png"));
        }
        w.Close();
        if (previous == null)
        {
            if (File.Exists(IdeSettings.FilePath)) File.Delete(IdeSettings.FilePath);
        }
        else File.WriteAllText(IdeSettings.FilePath, previous);
    }
}
