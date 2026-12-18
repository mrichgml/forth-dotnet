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
}
