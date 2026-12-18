# 5. Loops

## Counted loops: DO ... LOOP

`DO` takes a limit and a start. The loop runs from the start up to (but not
including) the limit. Inside, `I` gives the current count.

```forth
: count-up ( -- )  5 0 DO I . LOOP ;
count-up   \ prints 0 1 2 3 4
```

The limit comes first, which surprises everyone at first: `10 1 DO` counts
1 to 9.

```forth
: stars ( n -- )  0 ?DO ." *" LOOP ;
5 stars   \ prints *****
0 stars
```

Use `?DO` rather than `DO` when the count might be zero: `DO` would run the loop
an enormous number of times, `?DO` skips it.

`+LOOP` steps by any amount:

```forth
: evens ( -- )  10 0 DO I . 2 +LOOP ;
evens   \ prints 0 2 4 6 8
```

Loops nest; the outer counter is `J`:

```forth
: table ( -- )  4 1 DO  4 1 DO I J * . LOOP CR  LOOP ;
table   \ prints 1 2 3
```

`LEAVE` jumps out of a loop early.

## Adding things up

A common pattern keeps a running total on the stack below the loop:

```forth
: sum-to ( n -- sum )  0 SWAP 1+ 1 ?DO I + LOOP ;
10 sum-to .   \ prints 55
```

Before the loop the stack holds 0 (the total). Each time round, `I +` adds the
count to it.

## BEGIN ... UNTIL

`BEGIN ... UNTIL` repeats until a flag is true:

```forth
: halve-down ( n -- )  BEGIN DUP . 2 / DUP 0= UNTIL DROP ;
100 halve-down   \ prints 100 50 25 12 6 3 1
```

## BEGIN ... WHILE ... REPEAT

`WHILE` tests in the middle: when its flag is false the loop ends.

```forth
: digits ( n -- count )  0 SWAP BEGIN DUP WHILE 10 / SWAP 1+ SWAP REPEAT DROP ;
12345 digits .   \ prints 5
```

`BEGIN ... AGAIN` loops forever. In the IDE, **Shift+F5** stops a program that
never ends.

## Recursion

A word can call itself with `RECURSE`:

```forth
: factorial ( n -- n! )  DUP 1 > IF DUP 1- RECURSE * THEN ;
10 factorial .   \ prints 3628800
```

## Exercises

1. Define `countdown ( n -- )` that prints n down to 1.
2. Define `power ( base exp -- n )`.
3. Define `fib ( n -- f )` for the nth Fibonacci number (fib 0 = 0, fib 1 = 1).

## Answers

```forth
: countdown ( n -- )  BEGIN DUP . 1- DUP 0= UNTIL DROP ;
: power ( base exp -- n )  1 SWAP 0 ?DO OVER * LOOP NIP ;
: fib ( n -- f )  0 1 ROT 0 ?DO TUCK + LOOP DROP ;
3 countdown     \ prints 3 2 1
2 10 power .    \ prints 1024
20 fib .        \ prints 6765
```

Next: [Memory](06-memory.md).
