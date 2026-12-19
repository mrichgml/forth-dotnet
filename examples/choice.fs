\ choice.fs - search by trial and error with RVM-style choice and guards.
\ Run with:  forth examples/choice.fs
\
\ <CHOICE a [] b [] c CHOICE> makes a choice; the guard --> checks a condition.
\ When a guard fails, execution goes back to the latest choice, undoes everything
\ done since, and tries the next alternative. The idea and the words come from
\ Bill Stoddart's RVM-Forth (see docs/choice.md).

\ ---- Colour a map ------------------------------------------------------------
\ Five regions; give each one red, green or blue so that no neighbours match.
\
\        +-------+-------+
\        |   A   |   B   |
\        +---+---+---+---+
\        | C |   D   | E |
\        +---+-------+---+

0 constant red   1 constant green   2 constant blue

: .colour ( c -- ) case red of ." red" endof green of ." green" endof ." blue" endcase ;

variable a  variable b  variable c  variable d  variable e

: differ ( v1 v2 -- flag )  @ swap @ <> ;

: colour-map ( -- )
  <CHOICE red [] green [] blue CHOICE>  a !
  <CHOICE red [] green [] blue CHOICE>  b !   a b differ -->
  <CHOICE red [] green [] blue CHOICE>  c !   a c differ -->
  <CHOICE red [] green [] blue CHOICE>  d !   a d differ -->  b d differ -->  c d differ -->
  <CHOICE red [] green [] blue CHOICE>  e !   b e differ -->  d e differ -->
  cr ." A " a @ .colour  ."   B " b @ .colour  ."   C " c @ .colour
     ."   D " d @ .colour  ."   E " e @ .colour  cr ;

colour-map

\ ---- See every alternative ---------------------------------------------------
\ MAGIC reverses on purpose, so this prints every choice and then fails (ko).
\ CATCH turns the failure into a number we can print.

: all-three ( -- )  <CHOICE ." one " [] ." two " [] ." three " CHOICE> magic ;
: show-all ( -- )  ['] all-three catch  ." -> " . cr ;
show-all                                   \ one two three -> -516

\ ---- A two-way choice --------------------------------------------------------
\ TRUE REV~ IF s ELSE t THEN tries s first, then t if a guard fails later.

: even-or-odd ( n -- )
  true rev~ if ." trying even... " dup 2 mod 0= --> ." even" else ." odd" then  drop cr ;
7 even-or-odd                              \ trying even... odd
