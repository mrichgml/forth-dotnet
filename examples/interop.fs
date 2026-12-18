\ A tour of .NET interop. Run with:  forth examples/interop.fs

USING System
USING System.Text
USING System.Collections.Generic
USING System.IO

\ Static methods and properties
." Max: " 3 9 Math.Max/2 . cr
." Square root of 2: " 2e Math.Sqrt/1 f. cr
." The year is " DateTime.Now .Year . cr

\ Objects and instance members
: greeting ( -- str )
  StringBuilder.new/0
  dup $" Hello" .Append/1 drop
  dup $" , .NET!" .Append/1 drop
  .ToString/0 ;
greeting dup obj. ." has " String.Length . ." characters" cr

\ Generic collections
List<Int64>.new/0 constant numbers
: add-numbers 10 0 do numbers i i * .Add/1 loop ;
add-numbers
." Count: " numbers .Count . ." , fifth: " numbers 4 .Item/1 . cr

\ Callbacks: a Forth word as a Predicate<Int64>
: even? ( n -- flag ) 1 and 0= ;
numbers ' even? Predicate<Int64>.from .RemoveAll/1 . ." odd squares removed" cr

\ .NET strings and Forth strings
s" forth" >str .ToUpper str> type cr

\ Exceptions
: parse ( str -- n ) Int64.Parse/1 ;
$" 12x" ' parse catch ." caught " . drop EXCEPTION@ Exception.Message obj. cr

\ Files
$" interop-demo.txt" $" Written from Forth" File.WriteAllText/2
$" interop-demo.txt" File.ReadAllText/1 obj. cr
$" interop-demo.txt" File.Delete/1
