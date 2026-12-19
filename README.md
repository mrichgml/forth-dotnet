# Forth for .NET

A Forth development environment for .NET: an interactive REPL, a file runner, and
an engine that compiles every Forth definition straight to .NET IL, and
`forth build`, which saves programs as .NET assemblies, native executables or
native libraries that C, Python and other languages can call. Forth code can call
any .NET library directly, the `Forth.Engine` package runs Forth inside your own
.NET app, and a cross-platform IDE gives you an editor with highlighting, a live
stack viewer and a debugger.

**Status: 1.0 release candidate.** The engine passes the Forth 2012
standard test suite for the Core, Core Extension, Double-Number, Exception,
Floating-Point, Search-Order and String word sets with zero errors.

```forth
: square ( n -- n*n ) dup * ;
7 square .            \ 49
: fact ( n -- n! ) dup 1 > if dup 1- recurse * then ;
20 fact .             \ 2432902008176640000

USING System
$" hello" .ToUpper obj.            \ HELLO
2e Math.Sqrt/1 f.                  \ 1.4142135623731
```

Forth programs can open windows too. These two examples come with every
download and run on Windows, Linux and macOS:
[a text editor](examples/notepad.fs) and [a falling-blocks game](examples/blocks.fs).

<img src="docs/images/example-notepad.png" width="420" alt="Forth Notepad"> <img src="docs/images/example-blocks.png" width="250" alt="Forth Blocks">

## Quick start

Download the installer or archive for your system from the
[latest release](https://github.com/mrichgml/forth-dotnet/releases/latest), or with
the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```sh
dotnet tool install -g Forth.Cli    # the forth command: REPL, file runner, forth build
dotnet tool install -g Forth.Ide    # the IDE: forth-ide
```

From source:

```sh
dotnet run --project src/Forth.Cli                       # REPL
dotnet run --project src/Forth.Cli -- examples/hello.fs  # run a file
dotnet run --project src/Forth.Ide                       # the IDE
```

**New to Forth?** Start with the [tutorial](docs/tutorial/README.md): ten short
lessons, from the stack to building a program.

![The IDE](docs/images/ide-overview.png)

See [docs/getting-started.md](docs/getting-started.md) for installing the
`forth` command and a first session, [docs/ide.md](docs/ide.md) for the IDE, [docs/vscode.md](docs/vscode.md) for VS Code and other editors, [docs/compiling.md](docs/compiling.md)
for building programs and native libraries, [docs/embedding.md](docs/embedding.md) for running Forth inside your own .NET app, [docs/interop.md](docs/interop.md) for using .NET
libraries, [docs/reversible.md](docs/reversible.md) for `ATTEMPT ... ORELSE ... THEN`,
which rolls the machine back when a risky path fails, and [docs/choice.md](docs/choice.md)
for search by backtracking with `<CHOICE ... [] ... CHOICE>` and the guard `-->`.
Both were inspired by Bill Stoddart's reversible virtual machine Forth, RVM-Forth.

Building programs:

```sh
forth build app.fs --exe      # app.dll: run with "dotnet app.dll"
forth build app.fs --native   # a native executable (Native AOT)
forth compare app.fs          # time MAIN interpreted, as IL and as native code
```

The IDE has the same builds on its **Build** menu. To see what compiling buys you,
run [examples/benchmark.fs](examples/benchmark.fs) with **Build → Compare speed**;
the [examples guide](examples/README.md) lists all the examples.

## How it works

| Project | Role |
| --- | --- |
| `Forth.Runtime` | The VM: 64-bit cells, data, return and float stacks, byte-addressed memory, .NET object handles and call sites, and the primitive words. The only part a compiled program needs. |
| `Forth.Engine` | Dictionary, outer interpreter, and the code generator. Each colon definition is recorded as a small IR, then emitted as IL into a `DynamicMethod` (REPL) or a saved assembly (`forth build`). |
| `Forth.Cli` | The `forth` command: REPL, file runner and `forth build`. |
| `Forth.Tools` | What the IDE needs, without any UI: the engine host thread, debugger, stack snapshots and the syntax classifier. |
| `Forth.Ide` | The IDE (Avalonia + AvaloniaEdit), Windows, Linux and macOS. |
| `Forth.Lsp` | `forth-lsp`, a Language Server Protocol server for VS Code and other editors. |
| `editors/vscode` | The VS Code extension. |
| `Forth.Tests`, `Forth.Ide.Tests` | xUnit tests, the Forth 2012 standard test suite, and headless UI tests. |

Each colon definition compiles to a static method `void Word(ForthVM vm)`. Calls
between words are direct IL `call` instructions, so the .NET JIT compiles and
inlines Forth code like any other .NET code. An optimiser keeps the top of the
data stack in IL locals and folds constants, so `DUP *` or `SWAP OVER` cost no
memory traffic (a recursive `fib` runs about five times faster than without it). Primitives are C# methods marked
with `[ForthWord("NAME")]`; the engine finds them at start-up, and their stack
effects feed `HELP`.

Some implementation choices, as the standard allows:

- Cells are 64 bits; double-cell numbers are 128 bits.
- Division (`/`, `MOD`, `*/`, `M*/`) is symmetric; `FM/MOD` gives floored division.
- Word names are case-insensitive.
- Infinitely recursive words fail with THROW code -5 instead of crashing the process.

## Running the tests

```sh
dotnet test
```

To include the Forth 2012 standard test suite, clone it and point
`FORTH2012_SUITE` at its `src` folder:

```sh
git clone https://github.com/gerryjackson/forth2012-test-suite /tmp/forth2012-test-suite
FORTH2012_SUITE=/tmp/forth2012-test-suite/src dotnet test
```

CI does this on Windows and Linux.

## Roadmap

1. Engine and REPL (done)
2. Compiler to IL: stack-effect optimisation, `forth build` to `.dll`, `.exe` and native executables (done)
3. .NET interop: `REFERENCE`, `USING`, calling .NET members, `EXPORT` to C#, floating point (done)
   - Extension: reversible execution with `ATTEMPT ... ORELSE ... THEN` (done)
4. IDE: Avalonia editor, syntax highlighting, stack viewer, debugger (done)
5. Polish and 1.0 release: stack-effect check, tutorial, installers, VS Code support (done)

## Licence

[MIT](LICENSE).
