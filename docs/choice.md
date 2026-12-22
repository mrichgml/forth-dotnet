# Choice and guards: `<CHOICE ... [] ... CHOICE>` and `-->`

Forth for .NET can search for a solution by trial and error. You write down the
choices a program could make and the conditions a solution must meet; when a
condition fails, execution goes back to the most recent choice, undoes everything
done since, and tries the next alternative.

```forth
: pyth ( -- )  \ find x y z in 3..10 with x*x + y*y = z*z
  <CHOICE 3 [] 4 [] 5 [] 6 [] 7 [] 8 CHOICE>                 \ x
  <CHOICE 3 [] 4 [] 5 [] 6 [] 7 [] 8 CHOICE>                 \ y
  <CHOICE 3 [] 4 [] 5 [] 6 [] 7 [] 8 [] 9 [] 10 CHOICE>      \ z
  >r 2dup dup * swap dup * + r@ dup * = -->                  \ the guard
  r> rot . swap . . ;

pyth        \ 3 4 5
```

## Credit

This design comes from **RVM-Forth**, the reversible virtual machine Forth created
by **Bill Stoddart** for research into the implementation and semantics of
reversible computation (*RVM-Forth, a Reversible Virtual Machine: User and
Technical Manuals*, revised July 2024; the theory is published in the Journal of
Logical and Algebraic Methods in Programming). The words `-->`, `<CHOICE`, `[]`,
`CHOICE>`, `REV~` and `MAGIC`, and the "ko" answer, are RVM-Forth's. RVM-Forth
also inspired [`ATTEMPT ... ORELSE ... THEN`](reversible.md), and both are built on
the same undo log.

## The words

| Word | Stack | Meaning |
| --- | --- | --- |
| `-->` | `( flag -- )` | The guard. If flag is true, carry on. If false, execution reverses to the most recent choice point and takes its next alternative. |
| `<CHOICE a [] b [] c CHOICE>` | | A choice point. Runs `a`. If a guard fails later in the same word, everything since `<CHOICE` is undone and `b` runs instead, then `c`. |
| `REV~` | `( flag -- flag' )` | A two-way choice: carry on with flag; if a guard fails later, undo and carry on with the flag inverted. `TRUE REV~ IF s ELSE t THEN` tries `s`, then `t`. |
| `MAGIC` | `( -- )` | Reverse now: the same as `FALSE -->`. Useful to see every alternative. |

When every alternative has failed, the guard's failure goes on to the caller. If
nothing catches it, the REPL answers **ko** instead of ok, as RVM-Forth does:

```forth
: t1 <CHOICE 10 [] 5 [] 8 CHOICE> . FALSE --> ;
t1          \ 10 5 8  ko
```

A failed guard is exception -516 (`Infeasible`), so `CATCH` and `ATTEMPT` see it
like any other failure.

## What is undone

Everything `ATTEMPT` undoes ([reversible.md](reversible.md#what-is-rolled-back)):
all three stacks (completely; RVM-Forth restores only the top two data stack
items), every store to memory, `HERE`, and words defined since the choice point.
`ON-UNDO` words run when a choice point is backtracked into.

Unlike `ATTEMPT`, and like RVM-Forth, a choice point does **not** hold back output
or refuse input and .NET calls. What a failed alternative printed stays printed
(that is why `t1` shows `10 5 8`), and other effects outside Forth are not undone.

## Rules and limits

This is the first part of RVM-style backtracking: choice points work inside one
definition.

- A choice point protects the rest of its definition, from `<CHOICE` to `;`. A
  guard that fails anywhere in that part, including inside words it calls, comes
  back to it.
- Once the definition returns, its choice points are gone. A guard that fails in
  the caller does **not** go back into a word that has already returned:

  ```forth
  : small <CHOICE 1 [] 2 [] 3 CHOICE> ;
  : pick3 small dup 3 = --> ;     \ ko here; in RVM-Forth it would answer 3
  ```

  Put the choice in the word that holds the guard, or see
  [the plan for full backtracking](backtracking-plan.md).
- `<CHOICE` cannot be inside `IF`, a loop, `ATTEMPT` or another `<CHOICE`
  (alternatives can contain complete loops and `IF`s, and code after `CHOICE>` can
  use any control structure). Several choice points one after another are fine;
  the latest is revised first.
- `DOES>` cannot follow a choice point in the same definition.
- Choice points always compile to IL, even with `forth --interpret`, and they work in
  programs saved with `forth build`, native ones included.

[examples/choice.fs](../examples/choice.fs) colours a map with three colours so
that no neighbours match.
