# Examples

Every download includes this folder. Run an example with `forth <file>`, or open it
in the IDE (`forth-ide <file>`) and press F5.

| File | What it shows |
| --- | --- |
| [hello.fs](hello.fs) | A first program: words, loops and output. |
| [interop.fs](interop.fs) | Calling .NET libraries from Forth. |
| [reversible.fs](reversible.fs) | `ATTEMPT ... ORELSE ... THEN`: try a fast path, roll back and take a safe one. |
| [choice.fs](choice.fs) | Search by backtracking with `<CHOICE ... [] ... CHOICE>` and the guard `-->` (after RVM-Forth): colouring a map. |
| [benchmark.fs](benchmark.fs) | How much faster compiled Forth is: interpreted, IL and native, side by side. |
| [notepad.fs](notepad.fs) | A text editor with windows, menus and file dialogs (Avalonia; Windows, Linux, macOS). |
| [blocks.fs](blocks.fs) | Forth Blocks, a falling-blocks game (Avalonia; Windows, Linux, macOS). |
| [notepad-winforms.fs](notepad-winforms.fs) | The text editor again, with Windows Forms (Windows only). |
| [avalonia-app.fs](avalonia-app.fs) | Start-up code that notepad.fs and blocks.fs share. |

## benchmark.fs: interpreted, IL and native

Forth for .NET can run the same program in four ways:

| Way | How the words run |
| --- | --- |
| **Interpreted** | No IL at all. Each definition is kept as a list of simple instructions, and a loop steps through them, the way a classic Forth inner interpreter does. `forth --interpret` runs files like this. |
| **IL (REPL)** | Each definition is compiled to .NET IL the moment you type `;`, and the .NET JIT turns it into machine code. This is what the `forth` command and the IDE normally do. |
| **IL (dotnet)** | `forth build --exe` saves the program as a .NET assembly, which you run with `dotnet app.dll`. |
| **Native** | `forth build --native` compiles the assembly ahead of time to a native executable with .NET Native AOT. It needs no .NET runtime to run. |

`benchmark.fs` times four classic small benchmarks: the naive recursive Fibonacci
function (calls), the sieve of Eratosthenes (memory), nested `DO` loops (loops and
arithmetic) and the Collatz sequence (integer maths). Its `MAIN` prints one line
for each, such as `fib 34   119 ms   (5702887)`: the time, then the answer.

### Compare all four at once

In the IDE, open `benchmark.fs` and choose **Build → Compare speed** (or the
**Compare speed** button). At the command line:

```sh
forth compare examples/benchmark.fs
```

Either way, `MAIN` runs interpreted and as IL in memory, then the program is built
and run as a .NET assembly and as a native executable, and the timings are lined
up in a table. On a typical Linux PC it looks like this:

```
                   Interpreted  IL (REPL)  IL (dotnet)  Native  Speed-up
------------------------------------------------------------------------
fib 34                  626 ms     119 ms       226 ms   91 ms      6.9x
sieve x2000            1068 ms     194 ms       163 ms  219 ms      6.6x
nested 50000x1000       952 ms     140 ms       111 ms  197 ms      8.6x
collatz 300000         1526 ms     249 ms       333 ms  248 ms      6.2x
whole run*             4179 ms     709 ms       902 ms  762 ms      5.9x
```

![Compare speed in the IDE](../docs/images/ide-build.png)

**Speed-up** is how many times faster the fastest compiled way was than the
interpreter. The native build needs the .NET SDK and a C linker (see
[compiling.md](../docs/compiling.md#requirements-for-native-builds)); without them
that column shows why it was skipped, and `--no-native` leaves it out on purpose.

### What the numbers mean

- **Compiling to IL is what makes the difference**: five to ten times faster than
  interpreting the same definitions.
- **The three compiled ways are close**, because all of them end up as machine code
  made by the same .NET compiler (RyuJIT). Which one wins depends on the benchmark:
  - Words compiled in the REPL are optimised fully straight away.
  - A saved assembly starts with quickly-made code and recompiles busy words in the
    background (tiered compilation), so a short run pays for warming up.
  - Native code is compiled ahead of time, without the run-time profile the JIT
    uses, so it is sometimes a little slower in a loop.
- **Where native code shines is start-up and deployment**: it starts in a few
  milliseconds, it is one file, and it runs on a PC with no .NET installed.

### One way at a time

```sh
forth --interpret examples/benchmark.fs -e main   # interpreted
forth examples/benchmark.fs -e main               # IL in memory

forth build examples/benchmark.fs --exe           # IL, saved
dotnet benchmark.dll

forth build examples/benchmark.fs --native        # native
./benchmark                                       # benchmark.exe on Windows
```

In the IDE, **Build IL** (Ctrl+Shift+B) and **Build native** (Ctrl+Alt+B) put the
program in a `build` folder beside the source file, and **Run build** (Ctrl+F5)
runs it and shows its output in the Build tab. See [the IDE guide](../docs/ide.md#building-programs).

### Timing your own code

`forth compare` works on any program with a `MAIN`. Every line it prints that looks
like `<name> <number> ms` becomes a row of the table, so copy the `ms-since` and
`.result` words from `benchmark.fs` and time whatever you like.
