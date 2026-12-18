\ Reversible execution: try a fast path, fall back to a safe one.
\ Run with:  forth examples/reversible.fs

variable balance  100 balance !

: withdraw ( n -- )
  balance @ over < if drop -1 throw then   \ not enough money: fail
  negate balance +! ;

\ The fast path changes the balance, prints something, then fails.
: risky ( -- )
  ." (fast path running) "
  30 balance +!
  1000 withdraw ;

: pay ( -- )
  ATTEMPT  risky
  ORELSE   ." fast path failed, using safe path. " 10 withdraw
  THEN ;

." Balance before: " balance @ . cr
pay cr
." Balance after:  " balance @ . ." (the +30 from the fast path was undone)" cr

\ Nested attempts: the inner success is undone when the outer attempt fails.
: nested ( -- )
  ATTEMPT
    ATTEMPT 5 withdraw ORELSE THEN     \ succeeds...
    1 throw                            \ ...but then the outer attempt fails
  ORELSE ." outer attempt rolled back; balance is " balance @ . THEN ;
nested cr

\ A compensation for something the program did itself.
:noname ." (undo: closing the order) " ; constant close-order
: order ( -- )
  ATTEMPT close-order ON-UNDO  2000 withdraw
  ORELSE ." order cancelled" THEN ;
order cr
