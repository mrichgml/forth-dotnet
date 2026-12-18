# Forth for .NET: VS Code extension

Forth language support for Visual Studio Code, from the
[Forth for .NET](https://github.com/mrichgml/forth-dotnet) project.

- Syntax highlighting for Forth 2012, including .NET member calls such as `Math.Max/2`.
- With the `forth-lsp` language server: colours from the real dictionary, hover
  help with stack effects, completion, go to definition (also into INCLUDEd files),
  an outline of your definitions, folding, and warnings for unknown words.
- **Forth: Run File** (Ctrl+F5 or the ▶ button) runs the file with the `forth` command.
- **Forth: Start REPL** and **Forth: Open in Forth IDE**.

## Setup

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download).
2. Install the tools:
   ```sh
   dotnet tool install -g Forth.Lsp
   dotnet tool install -g Forth.Cli
   ```
3. Files ending in `.fth`, `.4th`, `.forth`, `.fr` and `.f` open as Forth. VS Code
   uses `.fs` for F#; to use `.fs` for Forth in a folder, add this to its
   `.vscode/settings.json`:
   ```json
   { "files.associations": { "*.fs": "forth" } }
   ```

## Settings

| Setting | Default | |
| --- | --- | --- |
| `forth.languageServer.path` | `forth-lsp` | The language server command; empty turns it off. |
| `forth.command` | `forth` | Used by Run File and Start REPL. |
| `forth.ideCommand` | `forth-ide` | Used by Open in Forth IDE. |

MIT licence.
