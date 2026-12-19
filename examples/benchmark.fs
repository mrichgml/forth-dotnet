\ benchmark.fs - how much faster is compiled Forth?
\
\ Runs four small, classic benchmarks and prints how long each took.
\ Compare the ways Forth for .NET can run it, side by side:
\
\   forth compare examples/benchmark.fs      interpreted, IL (REPL), IL (dotnet), native
\
\ or one way at a time:
\
\   forth --interpret examples/benchmark.fs -e main     interpreted (no IL)
\   forth examples/benchmark.fs -e main                 IL compiled in memory
\   forth build examples/benchmark.fs --exe             saved IL: dotnet benchmark.dll
\   forth build examples/benchmark.fs --native          native: ./benchmark
\
\ In the IDE: open this file and choose Build > Compare speed.

\ ---- 1. Recursion: the naive Fibonacci function -------------------------
\ Makes about 18 million calls for n = 34, so it mostly measures calls.

: fib ( n -- fib )
  dup 2 < if exit then
  dup 1- recurse  swap 2 - recurse + ;

\ ---- 2. Memory: the sieve of Eratosthenes --------------------------------
\ Counts the primes below 8192, the classic BYTE magazine benchmark.

8192 constant sieve-size
create flags  sieve-size allot

: sieve ( -- #primes )
  flags sieve-size 1 fill
  0  sieve-size 2 do
    flags i + c@ if
      1+                              \ i is prime: count it
      i dup * sieve-size < if         \ and cross out its multiples
        sieve-size  i dup *  do  0 flags i + c!  j +loop
      then
    then
  loop ;

: sieves ( n -- #primes )  0 swap 0 do drop sieve loop ;

\ ---- 3. Loops and arithmetic: nested DO loops ----------------------------

: nested ( n -- x )
  0 swap 0 do
    1000 0 do  i j xor +  loop
  loop ;

\ ---- 4. Integer maths: the Collatz sequence ------------------------------
\ Total number of steps to reach 1 from every start value below n.

: collatz-steps ( n -- steps )
  0 swap
  begin dup 1 > while
    dup 1 and if 3 * 1+ else 2/ then
    swap 1+ swap
  repeat drop ;

: collatz ( n -- total )
  0 swap 1 do  i collatz-steps +  loop ;

\ ---- Timing -------------------------------------------------------------

: ms-since ( ud -- ms )  utime 2swap d- drop 1000 / ;  \ ud: UTIME at the start

: .result ( x ms c-addr u -- )
  \ prints e.g. "fib 34             123 ms   (5702887)"
  type  5 .r ."  ms   (" 0 .r ." )" cr ;

: main ( -- )
  ." Forth for .NET benchmark" cr
  utime  34 fib       >r ms-since r> swap  s" fib 34           " .result
  utime  2000 sieves  >r ms-since r> swap  s" sieve x2000      " .result
  utime  50000 nested >r ms-since r> swap  s" nested 50000x1000" .result
  utime  300000 collatz >r ms-since r> swap s" collatz 300000   " .result ;
