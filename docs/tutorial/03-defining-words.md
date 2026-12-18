# 3. Your own words

Writing a program in Forth means adding new words to the dictionary. Each new
word is built from words that already exist.

## Colon definitions

`:` starts a definition and `;` ends it. The first word after `:` is the new
word's name; the rest is what it does.

```forth
: square ( n -- n*n )  DUP * ;
7 square .    \ prints 49
```

`square` is now in the dictionary (look at the top of the Dictionary panel) and
works exactly like a built-in word. Words can use other words:

```forth
: cube ( n -- n*n*n )  DUP square * ;
3 cube .      \ prints 27
: sum-of-squares ( a b -- n )  square SWAP square + ;
3 4 sum-of-squares .   \ prints 25
```

Between `:` and `;` Forth is **compiling**: the words are not run, they are
turned into .NET code to run later. In this system each definition becomes a
real .NET method, so your words run at full speed.

Good Forth words are short: one idea, a line or two. If a word grows long, split
it into smaller words with good names.

## Printing text

`."` prints text up to the next `"`. `CR` starts a new line.

```forth
: hello ( -- )  ." Hello, world!" CR ;
hello   \ prints Hello, world!
```

Note the space after `."`: it is a word, so it needs one.

## The stack-effect check

When you write a stack comment straight after the name, Forth checks the code
against it at `;`. If they disagree you get a warning:

```forth
: double ( n -- n*2 )  DUP DUP + ;   \ prints Warning: double is declared
```

The full message is:

```text
Warning: double is declared ( n -- n*2 ), which changes the stack by 0, but its code changes it by +1.
```

The comment says one number in and one out, but `DUP DUP +` leaves an extra
copy. The correct version:

```forth
: double ( n -- n*2 )  DUP + ;
21 double .   \ prints 42
```

The checker only speaks when it is sure; for code it cannot follow (such as
`EXECUTE` or a .NET call) it stays quiet.

## Working in a file

Typing definitions into the console is great for experiments, but you lose them
when you close the IDE. For anything longer, use a file:

1. **File → New** (Ctrl+N) opens an empty tab.
2. Type your definitions, one or more per line.
3. **File → Save** (Ctrl+S) and give it a name ending in `.fs`.
4. Press **F5** to run the whole file.

After F5 the words are in the dictionary, so you can try them in the console.
Change the file and press F5 again to redefine them. Words you have defined in
the file but not yet run are coloured teal; words Forth does not know at all are
red and underlined, which catches most typing mistakes before you run anything.

`\` comments out the rest of a line, which is handy for notes:

```forth
\ Temperature conversion
: c>f ( c -- f )  9 * 5 / 32 + ;
100 c>f .   \ prints 212
```

## Redefining a word

Defining a word again replaces it for everything compiled afterwards. Words
compiled earlier keep using the old version:

```forth
: greeting ( -- )  ." hi" ;
: greet-twice ( -- )  greeting greeting ;
: greeting ( -- )  ." hello" ;
greet-twice   \ prints hihi
greeting      \ prints hello
```

## Exercises

1. Define `half ( n -- n/2 )`.
2. Define `average ( a b -- avg )` using `half`.
3. Define `f>c ( f -- c )`, the reverse of `c>f`.

## Answers

```forth
: half ( n -- n/2 )  2 / ;
: average ( a b -- avg )  + half ;
: f>c ( f -- c )  32 - 5 * 9 / ;
10 20 average .   \ prints 15
212 f>c .         \ prints 100
```

Next: [Making decisions](04-decisions.md).
