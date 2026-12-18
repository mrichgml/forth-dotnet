# Forth for .NET

A Forth development environment for .NET: an interactive REPL, a file runner, and
an engine that compiles every Forth definition straight to .NET IL. Later
milestones add saved assemblies and native executables, .NET interop, and a
cross-platform IDE with a live stack viewer.

**Status: milestone 1 (engine and REPL).** The engine passes the Forth 2012
standard test suite for the Core, Core Extension, Double-Number, Exception,
Search-Order and String word sets with zero errors.

```forth
: square ( n -- n*n ) dup * ;
7 square .            \ 49
: fact ( n -- n! ) dup 1 > if dup 1- recurse * then ;
20 fact .             \ 2432902008176640000
```

## Quick start

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```sh
dotnet run --project src/Forth.Cli                       # REPL
dotnet run --project src/Forth.Cli -- examples/hello.fs  # run a file
```

See [docs/getting-started.md](docs/getting-started.md) for installing the
`forth` command and a first session.

## How it works

| Project | Role |
| --- | --- |
| `Forth.Runtime` | The VM: 64-bit cells, data and return stacks, byte-addressed memory, and the primitive words. The only part a compiled program will need. |
| `Forth.Engine` | Dictionary, outer interpreter, and the code generator that turns each colon definition into a `DynamicMethod`. |
| `Forth.Cli` | The `forth` command: REPL and file runner. |
| `Forth.Tests` | xUnit tests, plus the Forth 2012 standard test suite. |

Each colon definition compiles to a static method `void Word(ForthVM vm)`. Calls
between words are direct IL `call` instructions, so the .NET JIT compiles and
inlines Forth code like any other .NET code. Primitives are C# methods marked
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

CI does this on Windows, macOS and Linux.

## Roadmap

1. **Engine and REPL** (this release)
2. Compiler to IL: stack-effect optimisation, `forth build` to `.dll`, `.exe` and native executables
3. .NET interop: `REFERENCE`, `USING`, calling .NET members, `EXPORT` to C#
4. IDE: Avalonia editor, syntax highlighting, stack viewer, debugger
5. Polish and 1.0 release: VS Code support, tutorial, installers

## Licence

[MIT](LICENSE).
