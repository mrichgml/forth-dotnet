# 8. Using .NET

Forth for .NET can use any .NET library directly. That gives your Forth programs
text handling, maths, files, collections, networking and everything else .NET
offers. The full details are in [Using .NET from Forth](../interop.md); this
lesson shows the basics.

## .NET strings

`$" text"` makes a .NET string. It sits on the stack as one cell, a *handle*,
and the stack viewer shows the string itself. `OBJ.` prints it.

```forth
$" Hello" OBJ.   \ prints Hello
```

Members are called by writing them after a dot. `.Length` reads a property of
the object on top of the stack:

```forth
$" Hello" .Length .   \ prints 5
$" Hello" .ToUpper OBJ.   \ prints HELLO
```

## Calling methods

`USING` tells Forth which namespaces to search, like C#'s `using`. Then
`Type.Method/n` calls a static method with n arguments taken from the stack:

```forth
USING System
3 9 Math.Max/2 .               \ prints 9
$" 42" Int64.Parse/1 1+ .      \ prints 43
```

Arguments go on the stack in the same order you would write them in C#.

For a method on an object, the object goes first and the arguments after it:

```forth
$" Hello, world" 7 .Substring/1 OBJ.   \ prints world
$" a,b,c" $" b" .Contains/1 .          \ prints -1
```

A .NET `bool` becomes a Forth flag, so `.Contains/1` gives -1 for true.

## Building things

`Type.new/n` creates an object:

```forth
USING System.Text
StringBuilder.new/0 VALUE sb
sb $" Forth " .Append/1 DROP
sb $" on .NET" .Append/1 DROP
sb .ToString OBJ.   \ prints Forth on .NET
```

`.Append/1` returns the builder again, which we do not need, so we `DROP` it.

Collections work the same way:

```forth
USING System.Collections.Generic
List<Int64>.new/0 VALUE numbers
numbers 10 .Add/1
numbers 20 .Add/1
numbers .Count .   \ prints 2
numbers 1 .Item/1 .   \ prints 20
```

## Floating point

Numbers with a decimal point and an exponent are floating point: `1.5e0`,
`2e`, `6.02e23`. They live on a separate float stack (shown in the Stacks panel)
and have their own words: `F+ F- F* F/ F.` and so on.

```forth
1.5e0 2e F* F.     \ prints 3.
2e FSQRT F.        \ prints 1.4142135623731
2e Math.Sqrt/1 F.  \ prints 1.4142135623731
```

.NET methods that take or return `double` use the float stack automatically.

## Exercises

1. Use `Math.Abs/1` to print the absolute value of -17.
2. Make a .NET string from `$" forth"` and print its length times 2.
3. Use `DateTime.Now` and `.Year` to print the current year.

## Answers

```forth
-17 Math.Abs/1 .           \ prints 17
$" forth" .Length 2 * .    \ prints 10
DateTime.Now .Year 2000 > .   \ prints -1
```

(The last line checks the year is after 2000, so that this tutorial's tests
keep passing in future years. `DateTime.Now .Year .` prints the year itself.)

Next: [Trying risky code safely](09-reversible.md).
