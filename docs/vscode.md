# Forth in VS Code (and other editors)

Forth for .NET includes a **language server**, `forth-lsp`, and a **VS Code
extension** that uses it. Any editor that supports the Language Server Protocol
(Neovim, Emacs, Sublime Text, Helix and others) can use `forth-lsp` too.

## What you get

- Colours for Forth, including `."` strings, comments, numbers and .NET calls.
- Hover over a word to see its stack effect and description.
- Completion of every built-in word and the words in your files.
- **Go to Definition** (F12), also into files you `INCLUDE` or `REQUIRE`.
- The Outline view lists your definitions, and colon definitions fold.
- Unknown words are underlined as warnings, so typing mistakes show up before you
  run anything.
- **Forth: Run File** (Ctrl+F5 or the ▶ button at the top right) runs the file in a
  terminal; **Forth: Start REPL**; **Forth: Open in Forth IDE**.

The language server never runs your code. It knows the built-in words and reads
the definitions in your files.

## Install

1. Install the tools. With the Windows installer or a download from the
   [latest release](https://github.com/mrichgml/forth-dotnet/releases/latest),
   `forth` and `forth-lsp` are already there; on Windows, tick "Add the forth
   command to PATH" in the installer. Otherwise, with the .NET 10 SDK:
   ```sh
   dotnet tool install -g Forth.Lsp
   dotnet tool install -g Forth.Cli
   ```
2. Install the extension: download `forth-dotnet-vscode-….vsix` from the
   [latest release](https://github.com/mrichgml/forth-dotnet/releases/latest). In VS
   Code open the Extensions view (Ctrl+Shift+X), click the **…** menu at its top,
   choose **Install from VSIX…** and pick the file.
3. Open a Forth file. Files ending in `.fth`, `.4th`, `.forth`, `.fr` and `.f`
   are recognised. VS Code normally treats `.fs` as F#; to use `.fs` for Forth in
   a folder, add this to the folder's `.vscode/settings.json` (this repository
   already has it):
   ```json
   { "files.associations": { "*.fs": "forth" } }
   ```

If VS Code cannot find `forth-lsp`, it says so and keeps the basic colours. Set
**forth.languageServer.path** to the full path of `forth-lsp` if it is not on
your PATH.

## Other editors

Run `forth-lsp` with no arguments; it talks LSP over standard input and output.
For example, in Neovim 0.11:

```lua
vim.lsp.config('forth', { cmd = { 'forth-lsp' }, filetypes = { 'forth' } })
vim.lsp.enable('forth')
```

The TextMate grammar in `editors/vscode/syntaxes/forth.tmLanguage.json` also works
in Sublime Text, TextMate and other editors that use TextMate grammars.

## For maintainers: building the extension

```sh
cd editors/vscode
npm ci
npm test                      # checks the grammar
npx vsce package              # makes forth-dotnet-1.0.0.vsix
```

The release workflow builds the `.vsix` for every release. To also publish it to
the Visual Studio Marketplace, create a publisher named `forth-dotnet` (or change
`publisher` in `package.json`) and add a personal access token as the repository
secret `VSCE_PAT`.
