# 4. Making decisions

## Flags

Comparison words take two numbers and leave a **flag**: `-1` for true and `0`
for false.

```forth
3 5 < .    \ prints -1
3 5 > .    \ prints 0
4 4 = .    \ prints -1
4 5 <> .   \ prints -1
```

Others: `0=` (is it zero?), `0<` (is it negative?), `0>`, `<=` style tests can
be built from these: `>` followed by `0=` means "not greater", that is `<=`.

Flags combine with `AND`, `OR` and `INVERT` (not):

```forth
: teen? ( n -- flag )  DUP 12 > SWAP 20 < AND ;
15 teen? .   \ prints -1
25 teen? .   \ prints 0
```

The `?` at the end of `teen?` is just part of the name. It is a common way to say
"this word answers a question".

## IF ... THEN

`IF` takes a flag. If it is true (anything except 0) the words up to `THEN` run;
otherwise they are skipped. `IF` only works inside a definition.

```forth
: warn-negative ( n -- )  0< IF ." negative!" THEN ;
-5 warn-negative   \ prints negative!
5 warn-negative
```

Forth's `THEN` means "and then carry on", not "then do this". Read
`IF ... THEN` as "if ... end-if".

## IF ... ELSE ... THEN

```forth
: sign ( n -- )
  DUP 0< IF DROP ." negative" ELSE
  0= IF ." zero" ELSE ." positive" THEN THEN ;
-3 sign   \ prints negative
0 sign    \ prints zero
8 sign    \ prints positive
```

Every path through an `IF` should leave the stack the same depth. The
stack-effect check helps here: if one path forgets a `DROP`, the checker cannot
make the paths agree and stays quiet, so test each path.

## CASE

When you compare one value with many, `CASE` is tidier than nested `IF`s:

```forth
: day-name ( n -- )
  CASE
    1 OF ." Monday" ENDOF
    2 OF ." Tuesday" ENDOF
    3 OF ." Wednesday" ENDOF
    ." Some other day"
  ENDCASE ;
2 day-name   \ prints Tuesday
9 day-name   \ prints Some other day
```

Each `OF` compares its number with the value; on a match it drops the value and
runs up to `ENDOF`. The code before `ENDCASE` runs when nothing matched; the
value is still on the stack there, and `ENDCASE` drops it.

## Exercises

1. Define `max3 ( a b c -- n )` that leaves the largest of three numbers.
2. Define `even? ( n -- flag )`.
3. Define `fizz ( n -- )` that prints "Fizz" if n is divisible by 3, otherwise
   prints the number.

## Answers

```forth
: max3 ( a b c -- n )  MAX MAX ;
: even? ( n -- flag )  2 MOD 0= ;
: fizz ( n -- )  DUP 3 MOD 0= IF DROP ." Fizz" ELSE . THEN ;
4 9 2 max3 .   \ prints 9
6 even? .      \ prints -1
9 fizz         \ prints Fizz
```

Next: [Loops](05-loops.md).
