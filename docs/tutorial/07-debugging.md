# 7. Finding mistakes

## Reading errors

When something goes wrong Forth stops, prints an error with a standard number,
empties the stack and waits for you. In a file, it says which line:

```text
Error at /home/you/game.fs:12: Undefined word: scroe
  in: scroe @ .
```

The most common errors:

| Code | Message | Usually means |
| --- | --- | --- |
| -13 | Undefined word | a typing mistake, or a word used before it is defined |
| -4 | Stack underflow | a word wanted more numbers than were on the stack |
| -10 | Division by zero | |
| -9 | Invalid memory address | `@` or `!` with something that is not an address |
| -14 | Interpreting a compile-only word | `IF`, `DO` and friends used outside a definition |

The IDE marks unknown words in red before you run anything, and jumps to the
line of an error.

## Looking at the stack

The quickest debugging tool is `.S`: put it anywhere in a definition to print
the stack at that point.

```forth
: average ( a b -- avg )  + .S 2 / ;
4 8 average .   \ prints <1> 12
```

## The debugger

For anything harder, use the IDE's debugger:

1. Click in the margin left of a line number to set a **breakpoint** (a red dot),
   or put the caret on the line and press **F9**.
2. Press **F5** to run the file. When it reaches that line, it pauses. A yellow
   arrow shows the next word to run, and the Stacks panel shows the stacks at
   that moment.
3. Press **F10** to run one word at a time and watch the stack change. **F11**
   steps *into* a word you wrote; **Shift+F11** runs until the current word
   returns. **F5** carries on to the next breakpoint, **Shift+F5** stops.

You can also put the caret on a word's name and press **Ctrl+F9**: the program
then pauses every time that word is called.

![Paused in the debugger](../images/ide-debugger.png)

## Handling errors in your program

Sometimes an error is expected, and your program should deal with it rather than
stop. `THROW` raises an error with a number; `CATCH` runs a word and gives back
0 if it worked or the error number if it did not.

```forth
: safe-divide ( a b -- n )  DUP 0= IF -10 THROW THEN / ;
: try-divide ( a b -- )
  ['] safe-divide CATCH
  IF 2DROP ." cannot divide by zero" ELSE . THEN ;
10 2 try-divide   \ prints 5
10 0 try-divide   \ prints cannot divide by zero
```

`['] safe-divide` puts the word itself (its *execution token*) on the stack, and
`CATCH` runs it. When `CATCH` returns an error it puts the stack back to the
depth it had before, so here the two arguments are still there to drop.

Use your own positive numbers (or negative ones below -4095) for your own errors.

## Exercises

1. What error does `1 0 /` give? Try it.
2. Write `checked-sqrt ( n -- n )` that throws 1 if n is negative and otherwise
   leaves n unchanged, then call it through `CATCH` with -4.

## Answers

```forth
: checked-sqrt ( n -- n )  DUP 0< IF 1 THROW THEN ;
-4 ' checked-sqrt CATCH . DROP   \ prints 1
```

(`1 0 /` gives error -10, division by zero.)

Next: [Using .NET](08-dotnet.md).
