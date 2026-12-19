using Avalonia.Headless.XUnit;

namespace Forth.Ide.Tests;

/// <summary>The Build menu: forth build and forth compare, run as separate processes.</summary>
public class BuildMenuTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("forth-ide-build-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static async Task<T> Wait<T>(Task<T> task)
    {
        await IdeTests.Until(() => task.IsCompleted, 120_000);
        return await task;
    }

    private MainWindow OpenSource(string name, string text)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        var w = new MainWindow();
        w.Show();
        w.OpenFile(path);
        return w;
    }

    [AvaloniaFact]
    public void Forth_command_is_found_beside_the_ide()
    {
        var (file, prefix) = BuildRunner.LocateForth();
        Assert.True(File.Exists(file) || prefix.Length == 1 && File.Exists(prefix[0]), file);
    }

    [AvaloniaFact]
    public async Task Build_il_makes_a_program_that_runs()
    {
        var w = OpenSource("square.fs", ": square dup * ;\n: main .\" 7 squared is \" 7 square . cr ;\n");
        Assert.True(await Wait(w.BuildAsync(native: false)), w.BuildOutput.Text);
        Assert.Equal(Path.Combine(_dir, "build", "il", "square.dll"), w.LastBuild!.Path);
        Assert.True(w.LastBuild.Runnable);
        Assert.Contains("build succeeded", w.BuildOutput.Text);

        Assert.Equal(0, await Wait(w.RunLastBuildAsync()));
        await IdeTests.Until(() => w.BuildOutput.Text.Contains("exit code 0"));
        Assert.Contains("7 squared is 49", w.BuildOutput.Text);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Build_without_main_makes_a_library()
    {
        var w = OpenSource("lib.fs", ": square dup * ;\n");
        Assert.True(await Wait(w.BuildAsync(native: false)), w.BuildOutput.Text);
        Assert.False(w.LastBuild!.Runnable);
        Assert.Equal(-1, await w.RunLastBuildAsync());
        Assert.Contains("library", w.StatusText);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Native_build_needs_main()
    {
        var w = OpenSource("lib.fs", ": square dup * ;\n");
        Assert.False(await w.BuildAsync(native: true));
        Assert.Contains("MAIN", w.StatusText);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Build_errors_are_shown_and_the_line_is_selected()
    {
        var w = OpenSource("bad.fs", ": ok 1 ;\n\n: main nosuchword ;\n");
        Assert.False(await Wait(w.BuildAsync(native: false)));
        await IdeTests.Until(() => w.BuildOutput.Text.Contains("build failed"));
        Assert.Contains("nosuchword", w.BuildOutput.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Build failed", w.StatusText);
        Assert.Equal(3, w.CurrentTab!.Editor.TextArea.Caret.Line);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Building_saves_the_file_first()
    {
        var w = OpenSource("edit.fs", ": main .\" before\" ;\n");
        w.CurrentTab!.Editor.Document.Text = ": main .\" after\" cr ;\n";
        Assert.True(await Wait(w.BuildAsync(native: false)), w.BuildOutput.Text);
        Assert.Contains("after", File.ReadAllText(Path.Combine(_dir, "edit.fs")));
        Assert.False(w.CurrentTab.IsDirty);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Compare_speed_shows_a_table()
    {
        var w = OpenSource("tiny.fs", ": main .\" work 5 ms\" cr ;\n");
        Assert.Equal(0, await Wait(w.CompareAsync(includeNative: false)));
        await IdeTests.Until(() => w.BuildOutput.Text.Contains("Speed-up:"));
        Assert.Contains("Interpreted", w.BuildOutput.Text);
        Assert.Contains("IL (REPL)", w.BuildOutput.Text);
        Assert.Contains("IL (dotnet)", w.BuildOutput.Text);
        w.Close();
    }

    /// <summary>A real Native AOT build; slow, so only when FORTH_NATIVE_TESTS=1 (CI sets it).</summary>
    [AvaloniaFact]
    public async Task Build_native_makes_an_executable_that_runs()
    {
        if (Environment.GetEnvironmentVariable("FORTH_NATIVE_TESTS") != "1") return;
        var w = OpenSource("hello.fs", ": main .\" Hello from native code\" cr ;\n");
        Assert.True(await Wait(w.BuildAsync(native: true)), w.BuildOutput.Text);
        Assert.True(w.LastBuild!.Native);
        Assert.True(File.Exists(w.LastBuild.Path));
        Assert.Equal(0, await Wait(w.RunLastBuildAsync()));
        await IdeTests.Until(() => w.BuildOutput.Text.Contains("exit code 0"));
        Assert.Contains("Hello from native code", w.BuildOutput.Text);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Builds_go_to_the_folder_chosen_in_settings()
    {
        var w = OpenSource("square.fs", ": main 7 dup * . ;\n");
        string chosen = Path.Combine(_dir, "my builds");
        w.Settings.BuildFolder = chosen;
        Assert.True(await Wait(w.BuildAsync(native: false)), w.BuildOutput.Text);
        Assert.Equal(Path.Combine(chosen, "square", "il", "square.dll"), w.LastBuild!.Path);
        Assert.True(File.Exists(w.LastBuild.Path));
        w.Close();
    }

    [AvaloniaFact]
    public void A_read_only_folder_falls_back_to_documents()
    {
        if (OperatingSystem.IsWindows()) return; // chmod-style read-only folders are a Unix test
        string ro = Path.Combine(_dir, "readonly");
        Directory.CreateDirectory(ro);
        File.SetUnixFileMode(ro, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            string dir = MainWindow.OutputFolder(Path.Combine(ro, "prog.fs"), "il");
            if (Environment.UserName == "root") return; // root can write anywhere
            Assert.Contains("Forth builds", dir);
            Assert.EndsWith(Path.Combine("prog", "il"), dir);
        }
        finally
        {
            File.SetUnixFileMode(ro, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [AvaloniaFact]
    public void Settings_are_saved_and_loaded()
    {
        var s = new IdeSettings { BuildFolder = Path.Combine(_dir, "b"), ProjectsFolder = Path.Combine(_dir, "p") };
        s.Save();
        var loaded = IdeSettings.Load();
        Assert.Equal(s.BuildFolder, loaded.BuildFolder);
        Assert.Equal(s.ProjectsFolder, loaded.ProjectsFolder);
        Assert.Equal(s.ProjectsFolder, loaded.EffectiveProjectsFolder);
        new IdeSettings().Save();
        Assert.Equal(IdeSettings.DefaultProjectsFolder, IdeSettings.Load().EffectiveProjectsFolder);
    }

    [AvaloniaFact]
    public void Settings_window_shows_and_edits_the_folders()
    {
        var settings = new IdeSettings { BuildFolder = "C:\\builds" };
        var win = new SettingsWindow(settings);
        win.Show();
        Assert.Equal("C:\\builds", win.BuildFolderBox.Text);
        Assert.Equal("", win.ProjectsFolderBox.Text);
        win.Close();
    }

    [AvaloniaFact]
    public void First_error_location_is_read_from_build_output()
    {
        Assert.Equal("/src/app.fs:12", MainWindow.FirstErrorLocation("Compiling\n/src/app.fs:12: error -13: Undefined word: X\n"));
        Assert.Equal(@"C:\src\app.fs:3", MainWindow.FirstErrorLocation("C:\\src\\app.fs:3: error -13: Undefined word\n"));
        Assert.Null(MainWindow.FirstErrorLocation("all good\n"));
    }
}
