# 6. Memory

The stack is for numbers you are working on right now. For things that must last
longer, Forth has memory: a big array of bytes. Each place in it has an
**address**, which is just a number.

## Variables

`VARIABLE` creates a named cell (8 bytes here). Using the name puts its address
on the stack. `!` ("store") writes a number to an address and `@` ("fetch")
reads it.

```forth
VARIABLE score
10 score !
score @ .       \ prints 10
5 score +!      \ add 5 to it
score @ .       \ prints 15
score ?         \ prints 15
```

`?` is short for `@ .`. Open the **Memory** tab, type `score` and press Enter
to see the bytes.

## Constants and values

A `CONSTANT` never changes. A `VALUE` is read like a constant and changed with
`TO`:

```forth
60 CONSTANT seconds/minute
seconds/minute 5 * .   \ prints 300
0 VALUE lives
3 TO lives
lives .                \ prints 3
```

Use `VALUE` for settings that change now and then, `VARIABLE` when you need the
address (for example to pass it to another word).

## Arrays

`CREATE` makes a word that gives an address; `ALLOT` reserves bytes after it.
`CELLS` turns a count of cells into bytes, and `CELL+` moves to the next cell.

```forth
CREATE scores 5 CELLS ALLOT
: score# ( i -- addr )  CELLS scores + ;
77 0 score# !
88 1 score# !
1 score# @ .   \ prints 88
```

`,` ("comma") stores a number in the next free cell, which builds tables:

```forth
CREATE primes 2 , 3 , 5 , 7 , 11 ,
3 CELLS primes + @ .   \ prints 7
```

## Strings

`S" text"` leaves the address and length of some text: two numbers. `TYPE`
prints text given address and length.

```forth
: greeting ( -- addr len )  S" Good morning" ;
greeting TYPE      \ prints Good morning
greeting NIP .     \ prints 12
```

Single characters are numbers too. `CHAR` gives a character's code and `EMIT`
prints one:

```forth
CHAR A .          \ prints 65
65 EMIT           \ prints A
: line ( n -- )  0 ?DO [CHAR] - EMIT LOOP ;
10 line           \ prints ----------
```

Inside a definition use `[CHAR]` instead of `CHAR`.

## Exercises

1. Make a variable `counter` and a word `tick ( -- )` that adds 1 to it.
2. Fill the array `scores` with the numbers 0 10 20 30 40.
3. Write `sum-scores ( -- n )` that adds up the five scores.

## Answers

```forth
VARIABLE counter
: tick ( -- )  1 counter +! ;
tick tick tick counter @ .   \ prints 3
: fill-scores ( -- )  5 0 DO I 10 * I score# ! LOOP ;
: sum-scores ( -- n )  0 5 0 DO I score# @ + LOOP ;
fill-scores sum-scores .     \ prints 100
```

Next: [Finding mistakes](07-debugging.md).
