# 9. Trying risky code safely

Forth for .NET has an unusual feature: **reversible execution**. You can try a
fast or risky way of doing something, and if it fails, Forth puts everything
back as it was and runs a safe way instead.

```forth
: risky ( n -- n )  DUP 0= IF -10 THROW THEN 100 SWAP / ;
: careful ( n -- n )
  ATTEMPT risky ORELSE DROP 0 THEN ;
5 careful .   \ prints 20
0 careful .   \ prints 0
```

`ATTEMPT` takes a snapshot. If the code up to `ORELSE` finishes, the snapshot is
thrown away and the code after `ORELSE` is skipped. If it fails, the stacks and
every change it made to memory are rolled back, then the code between `ORELSE`
and `THEN` runs. Here the safe path finds the original number still on the
stack, drops it and leaves 0.

## Memory is rolled back too

This is the difference from `CATCH`, which only puts the stack depth back:

```forth
VARIABLE balance  100 balance !
: withdraw ( n -- )  NEGATE balance +!  balance @ 0< IF -1 THROW THEN ;
: safe-withdraw ( n -- )
  ATTEMPT withdraw ORELSE DROP ." refused " THEN ;
30 safe-withdraw  balance ?   \ prints 70
500 safe-withdraw balance ?   \ prints refused 70
```

The second withdrawal did subtract 500 before it failed, but the rollback undid
that store, so the balance is still 70.

Output is held back while an attempt runs and thrown away if it fails, so a
failed attempt never prints half a message. Things that cannot be undone, such
as reading the keyboard or calling a .NET method that changes something outside
Forth, are not allowed inside an attempt.

[Reversible execution](../reversible.md) explains the details, including
`ON-UNDO` for your own clean-up actions.

## Exercise

Write `parse-or-zero ( str -- n )` that turns a .NET string into a number with
`Int64.Parse/1`, or leaves 0 if the string is not a number. (Hint: `CATCH` is
the right tool here, because `Int64.Parse/1` is a .NET call; .NET calls that only
compute a result are allowed in an attempt, but `CATCH` is simpler.)

## Answer

```forth
USING System
: parse ( str -- n )  Int64.Parse/1 ;
: parse-or-zero ( str -- n )  ['] parse CATCH IF DROP 0 THEN ;
$" 123" parse-or-zero .   \ prints 123
$" abc" parse-or-zero .   \ prints 0
```

Next: [Making a program](10-programs.md).
