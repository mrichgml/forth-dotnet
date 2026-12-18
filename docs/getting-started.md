# Getting started

This guide gets you from nothing to running Forth on .NET in a few minutes.

## Install

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

Until the tool is published to NuGet, build it from source:

```sh
git clone https://github.com/mrichgml/forth-dotnet
cd forth-dotnet
dotnet build
dotnet run --project src/Forth.Cli
```

To install it as a command called `forth`:

```sh
dotnet pack src/Forth.Cli -o ./nupkg
dotnet tool install -g Forth.Cli --add-source ./nupkg
```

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

`forth examples/interop.fs` runs a longer tour, and [interop.md](interop.md)
explains everything, including NuGet packages and calling Forth from C#.

## Saving a program

`forth build app.fs --exe` saves a program you run with `dotnet app.dll`, and
`--native` makes a standalone executable. See [compiling.md](compiling.md).
