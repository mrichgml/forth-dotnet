\ hello.fs - a first Forth program.  Run with:  forth examples/hello.fs

: greet ( -- )  ." Hello from Forth on .NET!" cr ;

: squares ( n -- )  \ print the squares of 1..n
  1+ 1 ?do  i dup * .  loop cr ;

: fact ( n -- n! )  dup 1 > if dup 1- recurse * then ;

greet
." Squares: " 10 squares
." 20! = " 20 fact . cr
