# Notes for coding agents

Forth for .NET is an MIT-licensed Forth 2012 system on .NET 10, written in C#: an engine and REPL, a compiler to IL and native code, .NET interop, and a desktop IDE. It runs on Windows, Linux and macOS.

## Layout

- src/Forth.Runtime, src/Forth.Engine: the Forth VM, compiler and interpreter.
- src/Forth.Tools: UI-independent services for the IDE. EngineHost runs the engine on its own thread. StackSnapshot, DictionarySnapshot and RunResult are safe copies for the UI. SourceClassifier does syntax colouring.
- src/Forth.Ide: the IDE, using Avalonia 12 and AvaloniaEdit. The UI is built in C# only; there are no XAML files. MainWindow.cs holds the layout, menus and commands. IdeTheme (Theme.cs) holds colours and fonts. IdeSettings.cs is saved as settings.json. SettingsWindow.cs is File > Settings.
- src/Forth.Cli: the forth command. src/Forth.Lsp: the language server, with a small hand-written JSON-RPC class.
- tests/Forth.Tests: engine and tools tests. tests/Forth.Ide.Tests: headless Avalonia UI tests that use [AvaloniaFact].
- docs/ide.md: the user guide for the IDE.

## Commands

- Build: dotnet build
- Test: dotnet test
- Run the IDE: dotnet run --project src/Forth.Ide
- Close the IDE before building on Windows, because a running IDE locks its files.

## Rules

- Match the surrounding style: file-scoped namespaces, nullable enabled, sealed classes, short XML summaries that say why.
- Keep the UI in C#. Do not add XAML, a UI framework, a dependency-injection container or an MVVM library.
- Never block the UI thread. Come back to it with Dispatcher.UIThread.
- Do not read the live engine from the UI while it runs. Use the snapshots that EngineHost provides.
- Tests must not use the network, real API keys, or the user's real settings or key store.
- Never write a secret to settings.json, a log, an error message or a test.
- Do not weaken, skip or delete existing tests to make a change pass.
- Update docs/ide.md when the IDE changes.
- Add new projects to Forth.slnx.
- Code must work on Windows and Linux; CI tests both.
