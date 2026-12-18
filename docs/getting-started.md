# Getting started

This guide gets you from nothing to running Forth on .NET in a few minutes.

## Install

**Windows:** download `forth-dotnet-…-windows-x64-setup.exe` from the
[latest release](https://github.com/mrichgml/forth-dotnet/releases/latest) and run
it. It installs the IDE (Start menu: **Forth for .NET IDE**) and the `forth`
command, and can add `forth` to your PATH.

**Linux and macOS:** download the `.tar.gz` for your machine from the
[latest release](https://github.com/mrichgml/forth-dotnet/releases/latest), unpack
it, and run `./forth-ide` or `./forth`. On macOS the app is not signed, so the
first time right-click it and choose **Open**.

**With the .NET 10 SDK** (any system):

```sh
dotnet tool install -g Forth.Cli     # the forth command
dotnet tool install -g Forth.Ide     # the IDE, started with forth-ide
```

`forth build --native` needs the [.NET 10 SDK](https://dotnet.microsoft.com/download)
whichever way you install.

**From source:**

```sh
git clone https://github.com/mrichgml/forth-dotnet
cd forth-dotnet
dotnet run --project src/Forth.Cli      # the REPL
dotnet run --project src/Forth.Ide      # the IDE
```

New to Forth? The [tutorial](tutorial/README.md) starts from the beginning.
Prefer VS Code? See [Forth in VS Code](vscode.md).

## Your first REPL session

Run `forth` with no arguments. Type a line and press Enter; `ok` means it worked.

```forth
2 3 + .          \ prints 5
.s               \ shows the stack without changing it
: square ( n -- n*n ) dup * ;
7 square .       \ prints 49
help dup         \ shows a word's stack effect
words            \ lists every word
bye
```

A definition can span several lines; the prompt shows `compiled` until you
finish it with `;`.

## Running a file

```sh
forth examples/hello.fs          # run a file, then exit
forth -i examples/hello.fs       # run a file, then stay in the REPL
forth -e "1 2 + ."               # run a snippet
```

From the REPL, `include examples/hello.fs` loads a file.

## When something goes wrong

Errors use the standard Forth 2012 THROW codes and say where they happened:

```text
examples/broken.fs:3: error -13: Undefined word: sqaure
  7 sqaure .
```

After an error the stacks are cleared and you are back at the `ok` prompt.

## Using .NET

Any .NET type is a word away. Open a namespace with `USING`, then call members
with the argument count after a slash:

```forth
USING System
$" hello" .ToUpper obj.       \ HELLO
2e Math.Sqrt/1 f.             \ 1.4142135623731
DateTime.Now .Year .          \ the current year
```

`forth examples/notepad.fs` opens a text editor and `forth examples/blocks.fs` a falling-blocks game, both written in Forth and running on Windows, Linux and macOS. `forth examples/interop.fs` runs a longer tour, and [interop.md](interop.md)
explains everything, including NuGet packages and calling Forth from C#.

## Saving a program

`forth build app.fs --exe` saves a program you run with `dotnet app.dll`, and
`--native` makes a standalone executable. See [compiling.md](compiling.md).
