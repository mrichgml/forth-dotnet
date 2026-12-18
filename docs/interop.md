# Using .NET from Forth

Forth code can call any public .NET type: the base class library, assemblies on
disk, and NuGet packages. There is no wrapper to write. A token that is not a
Forth word, but names a .NET type or member, is bound by reflection.

```forth
USING System
USING System.Text

StringBuilder.new/0                 ( -- sb )
dup $" Hello, " .Append/1 drop      ( sb )
dup $" Forth"   .Append/1 drop      ( sb )
.ToString/0 Console.WriteLine/1     ( -- )     \ Hello, Forth

2e Math.Sqrt/1 f.                   \ 1.4142135623731
3 9 Math.Max/2 .                    \ 9
$" hello" .ToUpper obj.             \ HELLO
```

`examples/interop.fs` has a longer, runnable tour.

## Finding types

| Word | Effect |
| --- | --- |
| `USING System.Text` | Search a namespace for short type names, like C# `using`. |
| `REFERENCE lib/MyLib.dll` | Load an assembly from a path (relative to the current file) or by name. |
| `REFERENCE-PACKAGE Newtonsoft.Json 13.0.3` | Download a NuGet package, cache it, and load its assemblies. |

Full names always work (`System.Text.StringBuilder.new/0`), and so do the C#
keywords `long`, `int`, `string`, `object`, `double`, `bool` and so on. Generic
types use angle brackets: `List<Int64>.new/0`, `Dictionary<string,Int64>.new/0`.
Framework types are found even before their assembly is loaded.

`REFERENCE-PACKAGE` looks in your NuGet cache first, then downloads into
`~/.forth/packages`. It loads the package's own assemblies but not its
dependencies; reference those too if a package needs them.

## Calling members

Arguments go on the stack in reading order, left to right, and the result
replaces them, just as in C#.

| Token | Does | Stack |
| --- | --- | --- |
| `Type.Method/n` | Call a static method with n arguments | `( args -- result )` |
| `Type.new/n` | Call a constructor | `( args -- obj )` |
| `Type.Prop` / `Type.Prop!` | Read / write a static property or field | `( -- x )` / `( x -- )` |
| `.Method/n` | Call a method on the object below the arguments | `( obj args -- result )` |
| `.Prop` / `.Prop!` | Read / write a property or field | `( obj -- x )` / `( obj x -- )` |
| `.Item/1` | Read an indexer (`list[i]`) | `( obj i -- x )` |
| `.Event+` / `.Event-` | Subscribe / unsubscribe a word | `( obj xt -- )` |
| `DelegateType.from` | Wrap a word as a delegate | `( xt -- delegate )` |
| `Type.Method(T1,T2)` | Pick an overload by parameter types | `( args -- result )` |
| `Type.Method<T>/n` | Call a generic method | `( args -- result )` |

Member names are matched without regard to case when there is no exact match.
Interop tokens are not dictionary words, so `'` and `[']` cannot take them: put
the call in a colon definition and tick that.

**Overloads.** `/n` gives the argument count. When several overloads take n
arguments, the one that best fits the values on the stack is chosen each time the
word runs, and the choice is cached. A number prefers `long`, then `int` and the
other integer types; an object prefers its own type. Write the parameter types to
choose yourself: `5 Counter.Describe(Int32)`.

**Without `/n`.** `.Length` or `Type.Now` reads a property or field. If there is
none, a method with no arguments is called, so `.ToString` and `.Clear` work. If
the method only has overloads with arguments, you need `/n`.

**Instance members with a type.** Writing an instance member after its type, such
as `String.Length` or `Exception.Message`, works on the object on the stack and is
bound when the word is compiled. It is faster and is needed in native executables
(see below).

## Values crossing the boundary

| .NET type | Forth side |
| --- | --- |
| `long`, `int`, `short`, `byte`, `char`, enums | A cell, with an overflow check when narrowing. |
| `bool` | A flag: -1 for true, 0 for false. |
| `double`, `float` | The floating-point stack. |
| `string` and every other object | A cell holding an object handle. |
| `null` | 0. |
| `void` | Nothing is pushed. |

Handles are ordinary cells, so objects can live on the stacks, in `VARIABLE`s,
`VALUE`s, `CONSTANT`s and `CREATE`d tables. Handles that nothing refers to any
more are reclaimed automatically: when the handle table fills up, it scans the
stacks and data space for handles still in use. Do not hide a handle by doing
arithmetic on it; a handle that has been reclaimed gives error -513.

String words:

| Word | Stack | |
| --- | --- | --- |
| `$" text"` | `( -- str )` | A .NET string literal. `$\" ..."` takes `\n`, `\"` and other escapes. |
| `>STR` | `( c-addr u -- str )` | Forth text to a .NET string. |
| `STR>` | `( str -- c-addr u )` | A .NET string (or any object's `ToString`) to Forth text, in a transient buffer. |
| `STR>BUF` | `( str c-addr u1 -- u2 )` | Copy at most u1 bytes into your own buffer. |
| `$STR` | `( x -- str )` | Any object or number as a string. |
| `OBJ.` | `( x -- )` | Print an object (its `ToString`) or a number. |
| `OBJ?` | `( x -- flag )` | True if x is an object handle. |

## Callbacks, events and exceptions

```forth
: add ( a b -- c ) + ;
' add Func<Int32,Int32,Int32>.from  constant adder
adder 2 3 .Invoke/2 .                       \ 5

variable clicks
: on-click ( sender args -- ) 2drop 1 clicks +! ;
button ' on-click .Click+
```

A delegate pushes its arguments, runs the word, and pops a result of the
delegate's return type. Event handlers receive `( sender args -- )`.

A .NET exception becomes THROW code -512. Inside `CATCH`, `EXCEPTION@` returns
the exception object:

```forth
: parse ( str -- n ) Int64.Parse/1 ;
$" 12x" ' parse catch .                      \ -512
drop EXCEPTION@ Exception.Message obj.       \ The input string '12x' was not in a correct format.
```

Other codes: -513 means a cell is not a live object, and -514 means a type or
member could not be bound. Binding errors in static members are reported when the
word is compiled.

## Floating point

The Forth 2012 Floating-Point word set and its extensions are built in: `F+`,
`F*`, `FSQRT`, `FSIN`, `F.`, `FE.`, `FS.`, `F@`, `F!`, `FVARIABLE`, `FCONSTANT`,
`FVALUE`, `>FLOAT` and the rest. Float literals need an exponent: `1.5e0`, `2e`,
`-3.25E-2`. (`1.5` on its own is a double-cell integer, as the standard requires.)
Floats are IEEE doubles on a separate stack of 256 entries; `CATCH` restores its
depth too. The floating-point tests in the Forth 2012 suite, including paranoia,
pass with no errors.

## Calling Forth from C#

`EXPORT` gives a word a typed public method in assemblies saved with `forth build`:

```forth
: square ( n -- n*n ) dup * ;
: hyp ( F: a b -- c ) fdup f* fswap fdup f* f+ fsqrt ;
EXPORT square ( long -- long )
EXPORT hyp ( double double -- double )
```

```csharp
long n = mylib.ForthProgram.Square(7);      // 49
double h = mylib.ForthProgram.Hyp(3, 4);    // 5
```

Exported methods share one VM (`ForthProgram.VM`), created on first use. They are
not thread-safe. Words that are not exported stay internal to the assembly.

## Compiled programs and native executables

Interop works in programs saved with `forth build`. Static members with a single
fitting overload, and members written with their type (`String.Length`), are
called directly from the generated IL, with no reflection. Other calls choose
their overload at run time.

Native executables (`--native`) are trimmed, which removes the metadata that
run-time choice needs. The build keeps every type that the program names and the
types those members return, so calls such as `.Append/1` on a `StringBuilder.new/0`
still work. A call on an object whose type the program never names (for example
`.Name` on the result of `.GetType/0`) can fail with error -514; name the type
(`Type.Name`) to fix it.

Objects created while the program is being built (top-level code) are not saved
in the executable. Create them in `MAIN` or in the words it calls.

## Windows Forms and WPF

On Windows, `REFERENCE System.Windows.Forms` (or `PresentationFramework` for WPF)
finds the Windows Desktop part of .NET, which comes with the .NET Desktop Runtime
and the SDK. Add `REFERENCE System.Drawing.Common` for fonts, colours and images.
`forth` and the IDE run Forth on a single-threaded apartment (STA) thread on
Windows, as Windows Forms needs for file dialogs and the clipboard.

`examples/notepad-winforms.fs` is a complete Notepad-style editor in about 250
lines: menus with shortcut keys, open and save dialogs, word wrap, a font picker,
a status bar showing the caret position, and a "save changes?" prompt. Run it
with `forth examples/notepad-winforms.fs`. For programs that should also run on
Linux and macOS, use Avalonia (next section).

```forth
REFERENCE System.Windows.Forms
USING System.Windows.Forms

: on-click ( sender args -- ) 2drop $" Hello from Forth" MessageBox.Show(String) drop ;
: hello-window ( -- )
  Form.new/0
  Button.new/0 dup $" Click me" .Text!  dup ['] on-click .Click+
  over .Controls swap .Add/1
  Application.Run(Form) ;
hello-window
```

## Cross-platform windows with Avalonia

[Avalonia](https://avaloniaui.net) is the cross-platform toolkit the Forth IDE is
built with, and its files come with every Forth for .NET download, next to
`forth` itself. So `REFERENCE Avalonia.Desktop` works in your programs on
Windows, Linux and macOS. (The `Forth.Cli` .NET tool on its own does not include
Avalonia; use the downloads or the installer.)

Two complete examples:

| Example | What it shows |
| --- | --- |
| `examples/notepad.fs` | A text editor: menus, shortcut keys, open and save file pickers, a "save changes?" dialog, word wrap and a status bar. |
| `examples/blocks.fs` | Forth Blocks, a falling-blocks puzzle game: a timer, keyboard input, and a board of squares redrawn as the game runs. |

![Forth Notepad](images/example-notepad.png)
![Forth Blocks](images/example-blocks.png)

Run them with `forth examples/notepad.fs` and `forth examples/blocks.fs`, or open
them in the IDE and press F5. Both start with `include avalonia-app.fs`, which
holds the start-up code: `' build-window run-app` builds the main window and runs
the program until it closes. Inside the IDE, which is already an Avalonia app,
`run-app` opens the window on the IDE's user-interface thread instead.

Things to know:

- Properties of type `double`, such as `Width`, `FontSize` and `Margin` sizes,
  take their value from the float stack: `window 800e .Width!`.
- Some Avalonia methods, such as file pickers, are asynchronous and return a
  `Task`. `avalonia-app.fs` has `when-done ( task xt -- )`, which runs a word when
  the task finishes; read the answer there with `.Result`.
- Windows and controls belong to the user-interface thread. Event handlers and
  timer ticks already run there. From the IDE's console, which runs on another
  thread, wrap code that touches a window in a word and run it with
  `Dispatcher.UIThread ' my-word Action.from .Invoke(Action)`.

## Threads

A Forth VM is single-threaded. Callbacks that .NET runs on other threads (timers,
`Task.Run`) must not use the same VM at the same time as the main program.
