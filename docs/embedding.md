# Running Forth inside a .NET application

The `Forth.Engine` package is the whole Forth system as a library: the
interpreter, the compiler and the dictionary. Add it to any .NET 10 app (console,
ASP.NET, WPF, Unity-style hosts that run .NET 10) and your app can run Forth
code, read the results, and give Forth new words written in C#.

Use it for scripting, user-editable rules, a calculator, a configuration
language, or a REPL inside your own tool.

## Install

```sh
dotnet add package Forth.Engine
```

If the package is not on nuget.org yet, download `Forth.Engine.<version>.nupkg`
and `Forth.Runtime.<version>.nupkg` from the
[GitHub release](https://github.com/mrichgml/forth-dotnet/releases), put them in a
folder, and add that folder as a package source:

```sh
dotnet nuget add source C:\path\to\folder --name forth-local
dotnet add package Forth.Engine
```

## Five-minute tour

```csharp
using Forth.Engine;

var forth = ForthEngine.CreateQuiet();     // output thrown away; see Capture below

forth.Run(": square ( n -- n*n ) dup * ;");
long[] stack = forth.Run("7 square");      // [49]  (bottom of the stack first)
forth.ClearStacks();

long n = forth.Call("square", 12);         // 144: pushes 12, runs square, pops the result

string text = forth.Capture("1 2 + .");    // "3 ": everything the code printed
```

`Run` accepts any amount of Forth source, including definitions spread over
several lines, and returns the data stack afterwards. The stack is not emptied
between calls, so values carry over until you pop them or call `ClearStacks`.

## Reading and writing the stacks

| C# | Forth sees |
| --- | --- |
| `Push(long)` / `Pop()` | an integer on the data stack |
| `PushFloat(double)` / `PopFloat()` | a number on the floating-point stack |
| `PushString(string)` / `PopString()` | a `( c-addr u )` pair, as `S"` makes |
| `PushObject(object)` / `PopObject()` | an object handle, for the [interop words](interop.md) |
| `Stack`, `FloatStack`, `Depth` | a copy of the stacks, bottom first |
| `Execute(word, args...)` | pushes the arguments and runs the word, leaving its results |
| `Call(word, args...)` | the same, then pops one result |

```csharp
forth.PushString("hello");
forth.Run("2dup type");                // types hello to the engine's output, leaves ( c-addr u )
string s = forth.PopString();          // "hello"
```

## Adding words written in C#

The easiest way is to pass a lambda or method. Its parameters come off the stack
(the last parameter is on top) and its result is pushed back:

```csharp
forth.Define("ADD", (long a, long b) => a + b);              // ( a b -- x )
forth.Define("SHOUT", (string s) => s.ToUpper() + "!");      // ( s-addr s-u -- c-addr u )
forth.Define("HYPOT", (double x, double y) => Math.Sqrt(x * x + y * y));  // ( F: x y -- r )
forth.Define("LOG", (string s) => logger.LogInformation(s));

forth.Run("3 4 ADD .");                 // 7
forth.Run("s\" hi\" SHOUT type");       // HI!
```

Integers, `bool` (Forth gets -1 or 0) and objects use the data stack; `double`
and `float` use the floating-point stack; `string` is a `( c-addr u )` pair.
The word gets a stack comment worked out from the parameters, which the IDE and
the IDE shows in its dictionary view.

For full control, work on the VM directly:

```csharp
forth.Define("TRIPLE", vm => vm.Push(vm.Pop() * 3), "( n -- 3n )");
```

Words defined in C# can be used inside colon definitions like any other word.

## Errors

A Forth error throws `Forth.Runtime.ForthException`. Its `Code` is the
standard Forth error number (for example -13 for an undefined word) and its
`Message` explains it. After an error the stacks are empty and the engine is
back in interpret state, ready for the next call.

```csharp
try
{
    forth.Run("10 0 /");
}
catch (ForthException ex)
{
    Console.WriteLine($"Forth error {ex.Code}: {ex.Message}");   // Forth error -10: Division by zero
}
```

An exception thrown by a C# word becomes a Forth error too, so Forth code can
handle it with `CATCH`, and if it does not, your C# code gets a `ForthException`
whose `InnerException` is the original.

## Output and input

`ForthEngine.CreateQuiet()` throws printed output away. To keep it, pass a
`TextWriter` (and optionally a `TextReader` for `KEY` and `ACCEPT`):

```csharp
var forth = new ForthEngine(Console.Out, Console.In);
```

`Capture(code)` runs code and returns what it printed, whichever writer the
engine was created with.

## Loading files and using .NET

```csharp
forth.IncludeFile("rules.fs");          // like INCLUDED
forth.Run("REFERENCE MyCompany.Pricing.dll  USING MyCompany.Pricing");
```

Everything in [interop.md](interop.md) works in an embedded engine, so Forth code
can call back into your application's own classes.

## Things to know

- **One thread at a time.** An engine is not thread-safe. Use one engine per
  thread, or a lock around calls.
- **Each engine is separate.** Two engines share nothing, so you can sandbox
  scripts by giving each one its own engine.
- **Deep recursion** uses the .NET stack. If your Forth code recurses very deeply,
  run it on a thread with a big stack: `new Thread(work, 256 * 1024 * 1024)`.
- **Untrusted code.** Forth code can call any .NET API through the interop words,
  so only run code you trust.

## Which option should I use?

| You want to... | Use |
| --- | --- |
| Run Forth source at run time (scripts, a REPL, user rules) | `Forth.Engine`, as on this page |
| Write a library in Forth and call it from C# like normal methods | `forth build` with `EXPORT`: see [compiling.md](compiling.md#using-a-compiled-library-from-c) |
| Call Forth from C, C++, Python, Rust or another non-.NET language | `forth build --native-lib`: see [compiling.md](compiling.md#native-libraries-for-c-python-and-other-languages) |

A native executable or native library made with `--native` or `--native-lib` is
machine code, not a .NET assembly, so a .NET project cannot add a reference to
it. From .NET, reference the IL `.dll` from a plain `forth build` instead: it is
just as fast once the JIT has compiled it.
