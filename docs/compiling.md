# Compiling Forth programs

Every colon definition is compiled to .NET IL as soon as you type `;`, so the
REPL already runs JIT-compiled code. `forth build` goes one step further and
saves a program to disk: as a .NET library, as a program you run with `dotnet`,
as a native executable that needs no .NET runtime at all, or as a native library
that C, C++, Python, Rust and other languages can call.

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
| `--native-lib` | Make a native shared library (`.dll`, `.so` or `.dylib`) of the `EXPORT`ed words, with a C header. |
| `--entry <word>` | Word to run at start-up. Default: `MAIN`. |
| `-r <rid>` | Target for `--native` and `--native-lib`, such as `win-x64`, `linux-x64` or `osx-arm64`. Default: this machine. |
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

To run Forth *source* inside a .NET app at run time (rather than calling words
compiled in advance), see [embedding.md](embedding.md).

## Native libraries for C, Python and other languages

`--native-lib` turns the `EXPORT`ed words into plain C functions in a native
shared library. Programs written in any language that can call C (C, C++, Python,
Rust, Go, Delphi, ...) can use it, and the machine running them does not need
.NET installed.

```forth
\ mathlib.fs
: square ( n -- n*n ) dup * ;
: hypot ( F: x y -- r ) fdup f* fswap fdup f* f+ fsqrt ;
: greet ( str -- str ) $" Hello, " swap String.Concat/2 ;
EXPORT square ( long -- long )
EXPORT hypot ( double double -- double )
EXPORT greet ( string -- string )
```

```sh
forth build mathlib.fs --native-lib     # mathlib.so (mathlib.dll on Windows) and mathlib.h
```

The header `mathlib.h` declares one function per exported word. Function names
are the library name, an underscore, and the word name in lower case with any
character that C does not allow turned into `_` (`safe-div` becomes
`mathlib_safe_div`, `even?` becomes `mathlib_even_`):

```c
#include <stdio.h>
#include "mathlib.h"

int main(void) {
    printf("%lld\n", (long long)mathlib_square(7));   /* 49 */
    printf("%g\n", mathlib_hypot(3, 4));               /* 5 */
    char* s = mathlib_greet("World");
    printf("%s\n", s);                                 /* Hello, World */
    mathlib_free(s);
    return 0;
}
```

From Python, with the standard `ctypes` module:

```python
import ctypes
lib = ctypes.CDLL("./mathlib.so")          # "mathlib.dll" on Windows
lib.mathlib_square.restype = ctypes.c_int64
lib.mathlib_square.argtypes = [ctypes.c_int64]
print(lib.mathlib_square(12))              # 144
```

### Types

| EXPORT type | C type |
| --- | --- |
| `long`, `int`, `short`, `sbyte` | `int64_t`, `int32_t`, `int16_t`, `int8_t` |
| `ulong`, `uint`, `ushort`, `byte` | `uint64_t`, `uint32_t`, `uint16_t`, `uint8_t` |
| `double`, `float` | `double`, `float` |
| `bool` | `int32_t` (1 for true, 0 for false) |
| `string` (parameter) | `const char*`, UTF-8. Forth gets a .NET string; use `STR>` for `( c-addr u )`. |
| `string` (result) | `char*`, UTF-8. Free it with `<lib>_free`. |

Objects cannot cross into C, so the build stops if an exported word uses
any other type.

### Errors

If the Forth code fails (for example a division by zero or an exception from a
.NET call), the function returns 0 (or `NULL`) and `<lib>_last_error()` returns
the error message. After a call that worked it returns `NULL`. The message stays
valid until the next call on the same thread; do not free it.

```c
mathlib_safe_div(10, 0);
const char* err = mathlib_last_error();
if (err) printf("Forth said: %s\n", err);      /* Forth said: Division by zero */
```

### Things to know

- All exported functions share one Forth system, created on the first call, so
  variables keep their values between calls. Calls from several threads take
  turns.
- Building needs the same tools as `--native`: see
  [Requirements for native builds](#requirements-for-native-builds).
- A `.dbg` (Linux) or `.pdb` (Windows) file with debug symbols is written next
  to the library. You do not need to ship it.
- `-r` builds for another processor (`linux-arm64`, `win-arm64`), but not for
  another operating system: build Windows libraries on Windows and Linux
  libraries on Linux.
- A native library cannot be referenced from a .NET project. From C#, reference
  the IL `.dll` from a plain `forth build` instead.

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

## Interpreted, IL or native: how fast is each?

Forth for .NET normally compiles every definition to IL, but it can also run
without IL, the way a classic Forth inner interpreter does:

```sh
forth --interpret app.fs        # run app.fs with every word interpreted
```

The engine records each definition as a list of simple operations anyway (that is
what it turns into IL), so in this mode a loop steps through that list instead.
It passes the same Forth 2012 test suite. Definitions that use `ATTEMPT` or
.NET calls bound at compile time are still compiled to IL. `forth build` always
saves IL, whichever mode you load the file in. In C#, set `ForthEngine.Interpreted`.

`forth compare` runs a program's `MAIN` all four ways and lines up the timings it
prints:

```sh
forth compare examples/benchmark.fs              # interpreted, IL (REPL), IL (dotnet), native
forth compare app.fs --no-native                 # skip the native build
forth compare app.fs --entry run-tests           # time another word instead of MAIN
```

Every line the program prints that looks like `<name> <number> ms` becomes a row of
the table. [examples/README.md](../examples/README.md#benchmarkfs-interpreted-il-and-native)
shows typical results and explains them: IL is five to ten times faster than
interpreting, and the three compiled ways are close to each other. The IDE runs the
same comparison from **Build → Compare speed**.

## Requirements for native builds

`--native` and `--native-lib` need the .NET 10 SDK and the platform's native linker:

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
  build it with and without `--no-optimize` to compare. `examples/benchmark.fs`
  compares interpreted, IL and native code (see above).
