# Compiling Forth programs

Every colon definition is compiled to .NET IL as soon as you type `;`, so the
REPL already runs JIT-compiled code. `forth build` goes one step further and
saves a program to disk: as a .NET library, as a program you run with `dotnet`,
or as a native executable that needs no .NET runtime at all.

## A first build

```forth
\ app.fs
: square ( n -- n*n ) dup * ;
: main ." 7 squared is " 7 square . cr ;
```

```sh
forth build app.fs --exe        # app.dll, app.pdb, app.runtimeconfig.json, Forth.Runtime.dll
dotnet app.dll                  # 7 squared is 49

forth build app.fs --native     # a single native executable called app
./app                           # 7 squared is 49
```

## Options

| Option | Meaning |
| --- | --- |
| `-o <path>` | Output file. Default: the first source file's name. |
| `--exe` | Make a runnable program (`dotnet app.dll`). |
| `--native` | Make a native executable with .NET Native AOT. Implies `--exe`. |
| `--entry <word>` | Word to run at start-up. Default: `MAIN`. |
| `-r <rid>` | Target for `--native`, such as `win-x64`, `linux-x64` or `osx-arm64`. Default: this machine. |
| `--no-optimize` | Turn off the virtual-stack optimiser (useful when hunting a compiler bug). |

Without `--exe` or `--native` you get a library: a `.dll` that C# code can load.

## How a build works

1. The source files are loaded exactly as `forth app.fs` would load them. **Top-level
   code runs at build time**: `VARIABLE`, `CREATE ... ,`, `VALUE` and `IS` set
   things up now, and whatever memory looks like afterwards is saved in the
   program. Put the code that should run when the program starts in `MAIN`.
2. Each colon definition becomes an internal static method on a class named after the
   program, for example `app.ForthProgram` for `app.dll`. Calls between
   words are direct IL calls, and simple stack words are turned into locals by the
   optimiser.
3. The class also gets `Init(ForthVM)`, which restores memory and the execution
   tokens, `CreateVM()`, which returns a ready-to-use VM, and, for executables,
   `Main(string[])`.
4. A portable PDB is written beside the assembly, so a .NET debugger can step
   through the Forth source line by line.
5. For `--native`, the IL program is linked with .NET Native AOT through a small
   generated project, which runs `dotnet publish` for you.

## Using a compiled library from C#

Mark the words C# should see with `EXPORT` and a signature:

```forth
: square ( n -- n*n ) dup * ;
EXPORT square ( long -- long )
```

```csharp
Console.WriteLine(app.ForthProgram.Square(12));   // 144
```

Reference both the built `.dll` and `Forth.Runtime.dll`. See
[interop.md](interop.md#calling-forth-from-c) for the types you can use.
`CreateVM()` gives you a fresh VM if you want to drive the stacks yourself.

## What a compiled program cannot do

A compiled program contains your words and the runtime, but not the interpreter
or the compiler. So at run time it cannot:

- interpret or compile text: `EVALUATE`, `INCLUDED`, `:` and other defining words;
- run `DOES>` again, or create new words with `CREATE` (words created at build
  time work normally);
- look words up by name: `FIND`, `'` used inside a running word, `WORDS`.

Calling one of these throws exception -21 ("unsupported operation"), which `CATCH`
can handle. .NET objects created by top-level code at build time are not saved
either; create them in `MAIN`. See [interop.md](interop.md#compiled-programs-and-native-executables)
for how .NET calls work in native executables. Everything else, including `CATCH`/`THROW`, deferred words, `VALUE`s,
strings and pictured numeric output, works the same as in the REPL. The tests in
`tests/Forth.Tests/BuildTests.cs` check that a compiled program prints exactly
what the interpreter prints.

## Requirements for native builds

`--native` needs the .NET 10 SDK and the platform's native linker:

- **Windows**: Visual Studio 2022 or later with the "Desktop development with C++" workload.
- **Linux**: `clang` and `zlib1g-dev` (Debian/Ubuntu) or the equivalent.
- **macOS**: the Xcode command line tools.

Native AOT cannot cross-compile between operating systems, so build Windows
executables on Windows, and so on. A small program produces an executable of
about 2.5 MB that starts in a few milliseconds; using .NET types adds their code.

## Notes

- Tail calls: in Release builds the .NET JIT may turn a call at the very end of a
  word into a jump. A word like `: forever recurse ;` then loops forever instead of
  running out of stack. Any other infinite recursion fails with exception -5.
- Benchmarks are in `benchmarks/bench.fs`: run `forth benchmarks/bench.fs`, or
  build it with and without `--no-optimize` to compare.
