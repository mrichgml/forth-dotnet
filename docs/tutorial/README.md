# Learn Forth with Forth for .NET

A tutorial for people who have never used Forth. Each lesson takes about fifteen
minutes. You type the examples yourself, watch what happens to the stack, and
finish with a few short exercises (answers at the end of each lesson).

You need either the IDE (recommended) or the `forth` command; see
[Getting started](../getting-started.md) to install them.

1. [The stack](01-the-stack.md): numbers, arithmetic and the stack viewer
2. [Moving things around](02-stack-words.md): DUP, DROP, SWAP, OVER and stack comments
3. [Your own words](03-defining-words.md): `:` and `;`, files and the stack-effect check
4. [Making decisions](04-decisions.md): flags, IF ELSE THEN, CASE
5. [Loops](05-loops.md): DO LOOP, BEGIN UNTIL, BEGIN WHILE REPEAT
6. [Memory](06-memory.md): VARIABLE, CONSTANT, VALUE, arrays and strings
7. [Finding mistakes](07-debugging.md): errors, the debugger, CATCH and THROW
8. [Using .NET](08-dotnet.md): strings, Math, collections and floating point
9. [Trying risky code safely](09-reversible.md): ATTEMPT ORELSE THEN
10. [Making a program](10-programs.md): `forth build`

Every example in these lessons is run by the project's automated tests, so what
you see here is what you will get.

## How to read the examples

```forth
2 3 + .   \ prints 5
```

Everything after `\` is a comment. "prints 5" tells you what appears in the
console. Type the part before the `\` (you can type the comment too; Forth
ignores it).

Forth does not care about upper or lower case: `DUP`, `dup` and `Dup` are the
same word. The lessons use capitals for words that come with Forth and lower
case for words you define, which is a common style.
