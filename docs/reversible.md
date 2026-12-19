# Reversible execution: ATTEMPT ... ORELSE ... THEN

Sometimes a program has a fast but risky way to do something and a slow but safe
one. `ATTEMPT` lets you try the fast way and, if it fails, carry on as if it had
never started:

```forth
: pay ( -- )
  ATTEMPT   fast-path
  ORELSE    safe-path
  THEN ;
```

If `fast-path` finishes normally, its results stand and `safe-path` is skipped.
If it throws (any `THROW`, an error such as division by zero, or a .NET
exception), everything it changed is put back and `safe-path` runs instead.

This was inspired by **RVM-Forth**, Bill Stoddart's reversible virtual machine
Forth (*RVM-Forth, a Reversible Virtual Machine: User and Technical Manuals*),
which records how to undo each change on a history stack and runs programs in
reverse to backtrack. Like RVM-Forth, Forth for .NET keeps a log of changes and
replays it backwards; unlike it, every store is logged automatically (RVM-Forth
has separate reversible words such as `!_`), and the stacks are copied whole.

`ATTEMPT` is a one-shot "try this, otherwise that". For RVM-style search with
guards and several alternatives, see [choice.md](choice.md): `<CHOICE ... [] ...
CHOICE>` and `-->`.

## What is rolled back

| What | How |
| --- | --- |
| Data, return and float stacks | Copied at `ATTEMPT` and copied back. |
| Memory (`!`, `C!`, `+!`, `MOVE`, `FILL`, `TO`, ...) | Each store records the old bytes on a trail; rollback replays it backwards. |
| `HERE` and new words | `ALLOT`, `CREATE`, `:` and `EVALUATE`d definitions inside the fast path disappear. |
| Console output | Held back until the attempt succeeds; thrown away if it fails. |

`CATCH`, by comparison, only restores the data stack depth.

```forth
variable balance  100 balance !
: withdraw ( n -- ) balance @ over < if drop -1 throw then negate balance +! ;

: risky  30 balance +!  1000 withdraw ;      \ changes balance, then fails
: pay    ATTEMPT risky ORELSE 10 withdraw THEN ;

pay  balance @ .      \ 90: the +30 from risky was undone
```

## What cannot be undone

Some effects leave the VM and cannot be taken back. Inside an attempt:

- **Input** (`KEY`, `ACCEPT`) is refused.
- **.NET calls** with side effects are refused. Reading properties, creating objects,
  and calling methods of value-like types (`Math`, `String`, `Convert`, `DateTime`,
  the number types) are allowed, because they change nothing outside their result.

A refused effect throws -515. The attempt is rolled back, but `ORELSE` does not
catch -515: it is a mistake in the program, not a failure to recover from. Move
the effect out of the attempt, or register a compensation:

```forth
: remember-file ( -- )  ... ;      \ undo for something done before the attempt
' remember-file ON-UNDO
```

`ON-UNDO ( xt -- )` registers a word to run if the enclosing attempt is rolled
back. Compensations run in reverse order, after the VM has been restored. If the
attempt succeeds they are dropped. Outside an attempt, `ON-UNDO` does nothing.
`ATTEMPTING? ( -- flag )` tells you whether you are inside one.

## Rules

- `ATTEMPT`, `ORELSE` and `THEN` must be used together inside one definition.
  Other control structures must nest inside the fast or safe path. You cannot, for
  example, `LEAVE` a loop that started outside the attempt.
- `EXIT` inside the fast path counts as success.
- Attempts nest. An inner attempt that succeeds can still be undone by an outer one
  that fails.
- Stores cost a little more while an attempt is running (each one is logged), and a
  very small amount more otherwise (a flag check, about 10% in a store-heavy loop).
- Words changed with `IMMEDIATE`, and namespaces opened with `USING`, are not rolled
  back.

`examples/reversible.fs` is a runnable example.
