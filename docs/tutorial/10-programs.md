# 10. Making a program

You can give a Forth program to someone who does not have Forth installed.
`forth build` turns a source file into a .NET program, or into a native
program that needs nothing else at all.

## A complete program

A program is a file of definitions with a word called `main`, which runs when
the program starts:

```forth
\ guess.fs: a number guessing game
VARIABLE secret
VARIABLE tries
: new-secret ( -- )  TIME&DATE 2DROP 2DROP DROP 100 MOD 1+ secret ! ;
: hint ( guess -- done? )
  secret @ 2DUP < IF 2DROP ." Too low" CR FALSE EXIT THEN
  > IF ." Too high" CR FALSE EXIT THEN
  ." Got it!" CR TRUE ;
```

Add a `main` that reads guesses. `ACCEPT` reads a line of text into memory and
`>NUMBER` converts it; this version keeps it simple with a helper:

```forth
CREATE line 80 ALLOT
: read-number ( -- n )
  line 80 ACCEPT  0 0 ROT line SWAP >NUMBER 2DROP DROP ;
: main ( -- )
  new-secret 0 tries !
  ." Guess a number from 1 to 100" CR
  BEGIN  1 tries +!  read-number hint  UNTIL
  ." You took " tries @ . ." tries" CR ;
```

Run the file in the IDE (F5) and type `main` in the console to play. When the
program asks for input, the console prompt changes to `input>`.

## Building it

From a terminal in the folder with your file:

```sh
forth build guess.fs --exe      # guess.dll, run it with: dotnet guess.dll
forth build guess.fs --native   # guess.exe (Windows) or guess (Linux, macOS)
```

The native build takes a minute and makes a single file that runs on machines
without .NET. [Compiling programs](../compiling.md) lists all the options.

## Where next

- [Using .NET from Forth](../interop.md) covers NuGet packages, events and
  callbacks.
- [The IDE](../ide.md) describes every panel and shortcut.
- *Starting Forth* by Leo Brodie, free online, is the classic Forth book; almost
  everything in it works here (this system uses 64-bit numbers).
- The Forth 2012 standard at forth-standard.org documents every built-in word.

Well done for getting this far. Happy Forthing!
