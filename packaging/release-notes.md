## Downloads

| You have | Download |
| --- | --- |
| Windows | `forth-dotnet-…-windows-x64-setup.exe`: run it, then start **Forth for .NET IDE** from the Start menu |
| Windows (no installer) | `…-win-x64.zip`: unzip and run `forth-ide.exe` |
| Linux | `…-linux-x64.tar.gz`: unpack and run `./forth-ide` |
| macOS | `…-osx-arm64.tar.gz` (Apple silicon) or `…-osx-x64.tar.gz` (Intel): unpack and run `./forth-ide`. The app is not signed: the first time, right-click it and choose **Open**. |
| The .NET 10 SDK | `dotnet tool install -g Forth.Ide` and `dotnet tool install -g Forth.Cli` |

| VS Code | `forth-dotnet-vscode-….vsix`: in VS Code open Extensions, click **…**, choose **Install from VSIX…**. See [docs/vscode.md](https://github.com/mrichgml/forth-dotnet/blob/main/docs/vscode.md). |

The downloads include everything they need; .NET does not have to be installed.
`forth build --native` and `--native-lib` need the .NET 10 SDK.

To run Forth inside your own .NET app, add the `Forth.Engine` package (the
`.nupkg` files are attached below if it is not on nuget.org yet). See
[docs/embedding.md](https://github.com/mrichgml/forth-dotnet/blob/main/docs/embedding.md).

New to Forth? Start with the [tutorial](https://github.com/mrichgml/forth-dotnet/blob/main/docs/tutorial/README.md).
