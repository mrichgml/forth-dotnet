# 1. The stack

Forth keeps numbers on a **stack**: a pile where you can only add to the top or
take from the top. Almost everything in Forth works by taking numbers off the
stack and putting results back.

Start the IDE (or type `forth` in a terminal). In the IDE, click in the box at
the bottom of the **Console** next to `ok>`.

## Putting numbers on the stack

Type three numbers and press Enter:

```forth
1 2 3
```

Nothing is printed except `ok`, but look at the **Stacks** panel on the right.
The data stack now holds three numbers, with the top (the last one you typed)
first:

```text
3
2
1
```

`.S` prints the stack without changing it. In the console it shows the bottom
first, so it reads left to right in the order you typed:

```forth
.S   \ prints <3> 1 2 3
```

`.` ("dot") takes the top number off the stack and prints it:

```forth
.    \ prints 3
.    \ prints 2
.    \ prints 1
```

The stack is now empty. Try `.` once more and you get an error:

```text
Error: Stack underflow
```

That is Forth telling you it had nothing to take. Errors empty the stack, so you
can carry on.

## Arithmetic

`+` takes two numbers and puts back their sum:

```forth
2 3 + .   \ prints 5
```

Read it like this: put 2 on the stack, put 3 on the stack, add them (the stack
now holds 5), print the 5. This order (numbers first, then what to do with
them) is called **postfix** or reverse Polish notation. There are no brackets
and no precedence rules to remember.

```forth
10 4 - .    \ prints 6
6 7 * .     \ prints 42
20 4 / .    \ prints 5
17 5 MOD .  \ prints 2
```

For `-` and `/` the order matters: `10 4 -` means 10 minus 4. The second number
is the one on top.

A longer sum such as (2 + 3) × 4 becomes:

```forth
2 3 + 4 * .   \ prints 20
```

And 2 + (3 × 4):

```forth
2 3 4 * + .   \ prints 14
```

Work through the second one with the stack viewer: after `2 3 4` the stack holds
2 3 4; `*` replaces 3 and 4 with 12; `+` replaces 2 and 12 with 14.

## Words

`+`, `.` and `.S` are **words**: Forth's name for commands. A word is any
sequence of characters without spaces, so you must put spaces between them:
`2 3+` is the number 2 followed by an unknown word `3+`. The **Dictionary**
panel on the left lists every word; type in its search box to find one, and
hover over it to see what it does.

A few more:

```forth
5 NEGATE .     \ prints -5
-7 ABS .       \ prints 7
3 9 MAX .      \ prints 9
3 9 MIN .      \ prints 3
```

## Number bases

`HEX` switches to base 16 and `DECIMAL` switches back. The stack viewer shows
every number in the current base and in hex.

```forth
HEX FF DECIMAL .   \ prints 255
255 HEX . DECIMAL  \ prints FF
```

## Exercises

1. Work out 7 × 8 − 6.
2. Work out (100 − 1) ÷ 9.
3. What does `1 2 3 + + .` print? Decide before you try it.

## Answers

```forth
7 8 * 6 - .      \ prints 50
100 1 - 9 / .    \ prints 11
1 2 3 + + .      \ prints 6
```

Next: [Moving things around](02-stack-words.md).
