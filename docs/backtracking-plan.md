# Plan: full RVM-style backtracking

Status: **proposal**. [choice.md](choice.md) describes what works today.

Forth for .NET now has RVM-Forth's guard `-->` and its bounded choice
`<CHOICE ... [] ... CHOICE>`, but a choice point only lives until its definition
returns. This plan describes how to get the rest of the behaviour of Bill
Stoddart's RVM-Forth (*RVM-Forth, a Reversible Virtual Machine: User and Technical
Manuals*, July 2024), where backtracking can go back into words that have already
returned, and the search features built on top of that.

## 1. What is missing

| RVM-Forth feature | Manual | Today |
| --- | --- | --- |
| Backtracking into a word that has returned (`: pick3 small dup 3 = --> ;`) | 6.1, 23.5 | ko |
| Choice points inside loops and `IF`s (`BEGIN ... DIE CHOICE + ... REPEAT`) | 6.5 | refused at compile time |
| Choice from a collection: `CHOICE`, `RANDOM-CHOICE` | 6.3 | none |
| All solutions: `<RUN S RUN>` collected into a set or sequence; `<COLLECT S TILL t SATISFIED>` | 6.5 | none |
| More answers from the REPL: `?` | 6.6 | none |
| Irrevocable reverse execution: `CUT`, `<TRY ... TRY>`, `GIVE-UP`, `CUT>`, `HSEAL` | 6.6, 6.7 | none |
| Probabilistic choice: `PCHOICE`, `(+)`, reversible `PCHOICE_`, `(+)_`, feasibility-governed `FIS-PCHOICE`, `FIS~` | 6.8, 6.9 | none |
| Finite sets of any type, with set operations | 5, 22 | none (out of scope here; .NET collections stand in) |

## 2. The hard part: going back into a word that has returned

In RVM-Forth, entering reverse mode jumps through the *history stack*. Each choice
pushes code that will resume it, and every word that contains a choice, directly or
in a word it calls, is marked NON-DETERMINISTIC. On exit, such a word pushes code
that will restore its own return address (manual 23.5). When execution reverses
to a choice, the chain of return addresses above it has been rebuilt, so forward
execution can carry on inside the callee and return normally to its callers.

.NET does not allow this: a method's stack frame is gone once it returns, and code
cannot jump into the middle of a method. There are two ways round it.

### Option A: replay (recommended first)

Treat a search as a series of runs from a fixed starting point.

1. A **search root** takes a checkpoint (the undo log we already have). It is either
   each REPL command, or an explicit `<SEARCH ... SEARCH>` in a word.
2. A **decision list** records which alternative each choice point took, in the order
   they ran: `[0, 2, 1]`.
3. Each choice point takes the next recorded decision if there is one, otherwise
   alternative 0, and records the decision and the number of alternatives.
4. When a guard fails, the search rolls back to the root, finds the **last decision
   with an untried alternative**, increments it, drops the decisions after it, and
   runs again from the root. Choice points before that one replay their old
   decisions, so execution follows the same path up to there.
5. When no decision has an untried alternative left, the search is infeasible (ko).

Why this fits .NET: it needs no change to how words are compiled. A choice point
becomes an ordinary call that returns a number, so choices can go anywhere: in
loops, in `IF`s, in words that have returned, and in interpreted, IL and native
code alike. The `<CHOICE`-to-`;` restriction disappears.

Costs and how to contain them:

- Re-running the prefix makes deep searches slower: each backtrack costs the time
  to get back to the choice, so the total can be quadratic in the search depth.
  Mitigations: keep the current per-definition choice points (they backtrack
  without replay, and are used whenever the failing guard is in the same word),
  and take intermediate checkpoints at choice points so replay can restart from the
  nearest one whose decisions are unchanged instead of from the root (see 4.3).
- Output during replay must not be printed twice: output is suppressed until the
  run passes the point where the previous run backtracked (the "frontier").
- Effects outside Forth (input, files, .NET calls) are replayed too. Inside a
  search, refuse input (as `ATTEMPT` does) and let .NET calls through, documented
  as "run again on replay"; `ON-UNDO` covers the rest.
- Random choice must replay the same numbers: record the random results in the
  decision list too. This gives the reversible `PCHOICE_` and `(+)_` for free.

### Option B: resumable words (later, for speed)

Compile every NON-DETERMINISTIC word (one that contains a choice, or calls one)
as a **resumable method**, the way C# compiles iterators and `async` methods:

- The word takes a resume point. On a normal call it starts at the top. On resume
  it switches to the call site or choice it stopped at.
- Forth's own state is already outside the .NET frame: the data, return and float
  stacks and memory live in `ForthVM`, and `DO` loop parameters live on the return
  stack. The only frame state is the virtual-stack optimiser's IL locals, so these
  words spill before each call to another NON-DETERMINISTIC word (or are compiled
  without the optimiser).
- Each choice point pushes a history entry: the chain of resume points from the
  search root down to it, plus a checkpoint. On a failed guard the .NET stack
  unwinds to the root with an exception, the VM is rolled back to the entry's
  checkpoint, and the root calls down the chain in resume mode until the choice
  point continues with its next alternative. This rebuilds the "return stack" the
  way RVM-Forth's `nondeterministic_r` does.
- A word's NON-DETERMINISTIC flag must be known when its callers are compiled.
  Words defined later (`DEFER`, `EXECUTE`) are handled by making `EXECUTE` of a
  NON-DETERMINISTIC xt go through the resumable path.

No replay is needed, so deep searches run at compiled speed. It is a substantial
change to the IL emitter and to `forth build`, which is why it comes second, with
replay as its reference implementation and test oracle.

## 3. Words to add

Names follow RVM-Forth.

| Word | Stack | Meaning |
| --- | --- | --- |
| `CHOICE` | `( coll -- x )` | Choose an element of a collection: a range (`n1 n2 ..`) or any .NET `IEnumerable`, in order. |
| `RANDOM-CHOICE` | `( coll -- x )` | The same, in random order. |
| `..` | `( n1 n2 -- range )` | The integers n1 to n2, as a collection object. |
| `<RUN ... RUN>` | `( -- list )` | Every value the code can leave, collected into a .NET `List<long>`, with all its effects undone. `<RUN ... INT>` returns one value. |
| `<COLLECT s TILL t SATISFIED>` | `( -- list )` | Collect values from `s` until `t` (given the list) is true. |
| `?` | | REPL: backtrack for the next answer to the last command. |
| `CUT`, `<TRY ... TRY>`, `GIVE-UP`, `CUT>` | | Irrevocable reverse execution and its scope. |
| `HSEAL` | | Protect the history so far from backtracking. |
| `PCHOICE`, `(+)`, `PCHOICE_`, `(+)_`, `FIS-PCHOICE`, `FIS~` | | Probabilistic choice, as in manual 6.8 and 6.9. |

## 4. Milestones

1. **Replay engine.** Search root per REPL command; decision list; `CHOICE` and
   `RANDOM-CHOICE` over ranges and `IEnumerable`; choices anywhere (loops, `IF`s,
   returned words); output suppression during replay; ko. Existing `<CHOICE`
   behaviour stays as the fast path. *Tests:* every example in manual chapter 6,
   `pick3` from choice.md, SOLVE2 (Pythagorean triples), the dice frequencies of 6.5.
2. **Solutions and control.** `<RUN ... RUN>`, `<COLLECT ... SATISFIED>`, `?`,
   `CUT`, `<TRY ... TRY>`, `GIVE-UP`, `HSEAL`. *Tests:* "the ghost of programs past"
   (6.6) behaves as described, and `WSOLVE2` clears it.
3. **Checkpoints at choice points.** Restart replay from the nearest unchanged
   choice instead of the root, so deep searches cost close to linear time.
   *Benchmark:* SEND+MORE=MONEY (manual 9.3) and the Knight's Tour (9.6), timed
   with `forth compare`.
4. **Probabilistic choice.** `PCHOICE`, `(+)` and their reversible and
   feasibility-governed forms. *Tests:* the Monty Hall and Bertrand's Box programs
   (9.4) give the expected frequencies.
5. **Resumable words (option B).** NON-DETERMINISTIC flag; resumable IL for those
   words in the REPL, `forth build` and native builds; replay kept as the fallback
   and as the test oracle (both must give the same answers in the same order).
6. **IDE.** Show the decision list and the choice points in the debugger; a "Next
   answer" button for `?`.

## 5. Risks

- **Replay and the outside world.** Programs that read input or change .NET
  objects inside a search behave differently from RVM-Forth. Refusing input and
  documenting .NET calls is the safe start.
- **Memory.** The undo log grows with a long search. RVM-Forth collects garbage
  while running in reverse; here, the log is trimmed whenever a search root or
  `HSEAL` commits.
- **Two kinds of choice point.** Keeping today's per-definition `<CHOICE` beside the
  general mechanism must not change answers or their order. Milestone 1 runs every
  test both ways.
