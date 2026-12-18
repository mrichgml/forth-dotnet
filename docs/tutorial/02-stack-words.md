# 2. Moving things around

Arithmetic words find their numbers on top of the stack. Often the numbers you
need are there, but in the wrong order or needed twice. A handful of words
rearrange the stack.

## The basic five

| Word | Before | After | In words |
| --- | --- | --- | --- |
| `DUP` | a | a a | copy the top |
| `DROP` | a | | throw the top away |
| `SWAP` | a b | b a | swap the top two |
| `OVER` | a b | a b a | copy the second to the top |
| `ROT` | a b c | b c a | bring the third to the top |

In the "before" and "after" columns the top of the stack is on the **right**.

Try each one and watch the stack viewer:

```forth
5 DUP .S      \ prints <2> 5 5
DROP DROP
1 2 SWAP .S   \ prints <2> 2 1
DROP DROP
1 2 OVER .S   \ prints <3> 1 2 1
DROP DROP DROP
1 2 3 ROT .S  \ prints <3> 2 3 1
DROP DROP DROP
```

Changed items are highlighted in the stack viewer, so you can see exactly what
each word did.

## Stack comments

Forth programmers describe a word with a **stack comment**, written in
brackets: what it expects before the `--` and what it leaves after it.

```text
DUP   ( x -- x x )
SWAP  ( a b -- b a )
+     ( n1 n2 -- n3 )
```

`(` starts a comment that ends at `)`, so you can write stack comments in your
code and Forth ignores them. (`(` is a word too, so it needs a space after it.)
Hover over a word in the editor or the dictionary to see its stack comment.

The names are just reminders. Common ones:

| Name | Means |
| --- | --- |
| n | a signed number |
| u | an unsigned number |
| x | any cell |
| flag | true or false |
| addr | a memory address |
| c | a character |
| d | a double-cell number (two cells) |

## Squaring and other tricks

To square a number you need it twice, so `DUP` it first:

```forth
7 DUP * .   \ prints 49
```

To work out a² + b² from `a b`:

```forth
3 4 DUP * SWAP DUP * + .   \ prints 25
```

Step by step: `3 4` → `DUP` gives 3 4 4 → `*` gives 3 16 → `SWAP` gives 16 3 →
`DUP` 16 3 3 → `*` 16 9 → `+` 25.

Two more useful words:

| Word | Before | After |
| --- | --- | --- |
| `NIP` | a b | b |
| `TUCK` | a b | b a b |
| `2DUP` | a b | a b a b |
| `2DROP` | a b | |

```forth
1 2 NIP .           \ prints 2
3 4 2DUP + . + .    \ prints 7 7
```

## Exercises

1. With `a b` on the stack, leave `b a b` without using `TUCK`.
2. With `n` on the stack, work out n³.
3. With `a b` on the stack, work out (a + b) × (a − b).

## Answers

```forth
1 2 SWAP OVER .S 2DROP DROP   \ prints <3> 2 1 2
3 DUP DUP * * .               \ prints 27
5 3 2DUP + ROT ROT - * .      \ prints 16
```

Next: [Your own words](03-defining-words.md).
