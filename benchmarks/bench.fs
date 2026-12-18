\ bench.fs - micro-benchmarks.  Run:  forth benchmarks/bench.fs

: sum-loop ( n -- sum )  0 swap 0 do i + loop ;
: fib ( n -- fib )  dup 2 < if exit then  dup 1- recurse  swap 2 - recurse + ;
: arith ( n -- x )  1 swap 0 do dup 3 * 7 + 5 and over xor swap drop loop ;
variable counter
: mem ( n -- )  0 counter !  0 do 1 counter +! counter @ drop loop ;
: nested ( n -- )  0 do 100 0 do i j + drop loop loop ;

: time ( xt c-addr u -- )  \ run xt and print how long it took
  type  utime drop >r  execute  utime drop r> - 1000 /  . ." ms" cr ;

:noname 100000000 sum-loop drop ;  s" sum-loop 1e8   " time
:noname 32 fib drop ;              s" fib 32         " time
:noname 50000000 arith drop ;      s" arith 5e7      " time
:noname 50000000 mem ;             s" mem 5e7        " time
:noname 500000 nested ;            s" nested 5e7     " time
