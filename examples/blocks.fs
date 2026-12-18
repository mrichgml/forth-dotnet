\ Forth Blocks: a falling-blocks puzzle game written in Forth. It runs on Windows,
\ Linux and macOS, using Avalonia (the toolkit the Forth IDE is built with).
\
\ Run it with:   forth examples/blocks.fs
\ or open this file in the IDE and press F5.
\
\ Pieces made of four squares fall into a well 10 squares wide and 20 deep. Move
\ and turn them so they fit together. A row with no gaps disappears and scores
\ points; every 10 rows the level goes up and pieces fall faster. The game ends
\ when there is no room for the next piece.
\
\   Left / Right   move           Up      turn
\   Down           drop faster    Space   drop all the way
\   P              pause          Enter   new game
\
\ The game logic (the well, moving, turning, clearing rows) is plain Forth, using
\ CREATE ... ALLOT arrays and VARIABLEs. Avalonia only draws the squares and
\ delivers the keys and the timer ticks.

include avalonia-app.fs
USING Avalonia.Controls.Shapes

\ ---------------------------------------------------------------------------
\ The well: 10 x 20 cells. 0 is empty; 1-7 is the colour of a settled piece.

10 constant cols
20 constant rows
28 constant cell-size                   \ pixels per square

create well  cols rows * cells allot
: square ( x y -- addr ) cols * + cells well + ;
: clear-well ( -- ) well cols rows * cells erase ;

\ ---------------------------------------------------------------------------
\ The seven pieces. Each has four turns; each turn is a 4 x 4 grid packed into
\ 16 bits, top row first, so $0F00 is a horizontal line in the second row.

create shapes  hex
  0F00 , 2222 , 00F0 , 4444 ,          \ 0: straight line
  44C0 , 8E00 , 6440 , 0E20 ,          \ 1: hook to the left
  4460 , 0E80 , C440 , 2E00 ,          \ 2: hook to the right
  CC00 , CC00 , CC00 , CC00 ,          \ 3: square
  06C0 , 8C40 , 6C00 , 4620 ,          \ 4: step up
  0E40 , 4C40 , 4E00 , 4640 ,          \ 5: tee
  0C60 , 4C80 , C600 , 2640 ,          \ 6: step down
decimal

: shape ( kind turn -- bits ) swap 4 * + cells shapes + @ ;
\ Is square i (0-15, row by row) of a 4 x 4 grid filled?
: filled? ( bits i -- flag ) 15 swap - 1 swap lshift and 0<> ;

\ ---------------------------------------------------------------------------
\ Game state

variable kind     variable turn         \ the falling piece and how it is turned
variable px       variable py           \ its 4 x 4 grid's top-left square in the well
variable next-kind
variable score    variable lines    variable level
variable over?    variable paused?
0 value rng                             \ a System.Random (tests set their own)

: random-kind ( -- kind ) rng 7 .Next/1 ;

\ Can square (x, y) take part of a piece? Above the top of the well is allowed.
: free? ( x y -- flag )
  over 0 cols within 0= if 2drop false exit then
  dup rows < 0= if 2drop false exit then
  dup 0< if 2drop true exit then
  square @ 0= ;

variable bits
\ Would the piece fit with its grid at (x, y)?
: fits? ( kind turn x y -- flag )
  2swap shape bits !
  16 0 do
    bits @ i filled? if
      over i 4 mod +  over i 4 / +  free? 0= if 2drop false unloop exit then
    then
  loop 2drop true ;

\ Move or turn the falling piece to (x, y, t) if it fits there.
: try ( x y t -- moved? )
  >r 2dup kind @ r@ 2swap fits? if
    py ! px ! r> turn ! true
  else
    2drop r> drop false
  then ;

: shift ( dx dy -- moved? )
  py @ + swap px @ + swap turn @ try ;

\ Turn clockwise. Next to a wall, also try one square left or right ("wall kick").
: rotate ( -- )
  turn @ 1+ 3 and >r
  px @ py @ r@ try 0= if
    px @ 1- py @ r@ try 0= if
      px @ 1+ py @ r@ try drop
    then
  then
  r> drop ;

\ ---------------------------------------------------------------------------
\ Settling pieces and clearing rows

: row-full? ( y -- flag )
  cols 0 do i over square @ 0= if drop false unloop exit then loop
  drop true ;

\ Remove row y: every row above moves down one, and an empty row appears at the top.
: remove-row ( y -- )
  begin dup 0> while
    dup 1- 0 swap square  over 0 swap square  cols cells move
    1-
  repeat drop
  0 0 square cols cells erase ;

: clear-rows ( -- n )
  0 rows 1-                             ( count y )
  begin dup 0< 0= while
    dup row-full? if dup remove-row swap 1+ swap else 1- then
  repeat drop ;

create row-points  0 , 100 , 300 , 500 , 800 ,

defer level-changed                     \ the window adjusts the timer speed

: add-rows ( n -- )
  dup cells row-points + @ level @ * score +!
  lines +!
  lines @ 10 / 1+  dup level @ <> if level ! level-changed else drop then ;

: spawn ( -- )
  next-kind @ kind !  random-kind next-kind !
  0 turn !  3 px !  -1 py !
  kind @ turn @ px @ py @ fits? 0= if true over? ! then ;

\ Copy the falling piece into the well, clear full rows, and bring the next piece.
: settle ( -- )
  kind @ turn @ shape bits !
  16 0 do
    bits @ i filled? if
      px @ i 4 mod +  py @ i 4 / +
      dup 0< if 2drop true over? ! else square kind @ 1+ swap ! then
    then
  loop
  over? @ if exit then
  clear-rows add-rows
  spawn ;

\ One tick of gravity.
: fall ( -- ) 0 1 shift 0= if settle then ;

\ Space: drop straight to the bottom, 2 points per row.
: hard-drop ( -- )
  begin 0 1 shift while 2 score +! repeat settle ;

: new-game ( -- )
  rng 0= if Random.Shared to rng then
  clear-well  0 score !  0 lines !  1 level !
  false over? !  false paused? !
  random-kind next-kind !  spawn ;

\ ---------------------------------------------------------------------------
\ Drawing. Each square of the well is an Avalonia Rectangle; we only change the
\ colour of the ones that changed since the last frame.

create colours  9 cells allot           \ brushes: 0 empty, 1-7 pieces, 8 landing guide
: colour ( n -- brush ) cells colours + @ ;
: make-colours ( -- )
  $" #2a2d3a" brush  $" #ef8354" brush  $" #4f9dde" brush  $" #f2c14e" brush
  $" #f7f7ff" brush  $" #5fbf8f" brush  $" #c06cd9" brush  $" #e05a6d" brush
  $" #3a3f52" brush
  9 0 do 8 i - cells colours + ! loop ;

create view    cols rows * cells allot   \ colour index of every square this frame
create shown   cols rows * cells allot   \ colour index each square shows now
create rects   cols rows * cells allot   \ the Rectangle for every square
create mini    16 cells allot             \ the 4 x 4 "next piece" Rectangles

\ Draw the piece's squares into VIEW with colour c, grid at (x, y).
variable paint-colour
: paint ( kind turn x y c -- )
  paint-colour !  2swap shape bits !
  16 0 do
    bits @ i filled? if
      over i 4 mod +  over i 4 / +
      dup 0< 0= if cols * + cells view +  paint-colour @ swap ! else 2drop then
    then
  loop 2drop ;

\ Where the falling piece would land.
: landing-y ( -- y )
  py @ begin kind @ turn @ px @ 3 pick 1+ fits? while 1+ repeat ;

0 value board          \ the Canvas holding the well's squares
0 value preview        \ the Canvas holding the next piece
0 value score-text     0 value lines-text     0 value level-text
0 value message        \ "Paused" / "Game over" over the well

: show-number ( n textblock -- ) swap s>d <# #s #> >str .Text! ;

: draw ( -- )
  well view cols rows * cells move
  over? @ 0= if
    kind @ turn @ px @ landing-y 8 paint
    kind @ turn @ px @ py @ kind @ 1+ paint
  then
  cols rows * 0 do
    i cells view + @  dup i cells shown + @ <> if
      dup i cells shown + !
      i cells rects + @ swap colour .Fill!
    else drop then
  loop
  next-kind @ 0 shape bits !
  16 0 do
    i cells mini + @
    bits @ i filled? if next-kind @ 1+ else 0 then colour .Fill!
  loop
  score @ score-text show-number
  lines @ lines-text show-number
  level @ level-text show-number
  message
    over? @ if $\" GAME OVER\nPress Enter" else paused? @ if $" PAUSED" else $" " then then
    .Text! ;

\ ---------------------------------------------------------------------------
\ Timer and keys

0 value timer
: speed ( -- ms ) 800 level @ 1- 70 * - 100 max ;
: set-speed ( -- ) timer speed s>f TimeSpan.FromMilliseconds(Double) .Interval! ;
' set-speed is level-changed

: playing? ( -- flag ) over? @ 0= paused? @ 0= and ;

: on-tick ( sender args -- ) 2drop playing? if fall draw then ;

: on-key ( sender args -- )
  nip dup .Key
  case
    Key.Left   of playing? if -1 0 shift drop then endof
    Key.Right  of playing? if  1 0 shift drop then endof
    Key.Up     of playing? if rotate then endof
    Key.Down   of playing? if 0 1 shift if 1 score +! else settle then then endof
    Key.Space  of playing? if hard-drop then endof
    Key.P      of over? @ 0= if paused? @ 0= paused? ! then endof
    Key.Enter  of new-game set-speed endof
    2drop exit                          \ not a game key: leave it alone
  endcase
  true .Handled!  draw ;

\ ---------------------------------------------------------------------------
\ Building the window

: label ( str -- textblock )
  TextBlock.new/0 dup rot .Text!
  dup $" #9aa0b5" brush .Foreground!  dup 13e .FontSize! ;

: big-number ( -- textblock )
  TextBlock.new/0 dup $" 0" .Text!
  dup $" #f7f7ff" brush .Foreground!  dup 26e .FontSize!
  dup FontWeight.Bold .FontWeight! ;

\ A Rectangle of the given size at (x, y) pixels on a canvas: ( canvas x y size -- rect )
: tile ( canvas x y size -- rect )
  Rectangle.new/0
  dup 2 pick 2 - s>f .Width!   dup rot 2 - s>f .Height!
  dup 3 roll s>f Canvas.SetLeft/2
  dup rot s>f Canvas.SetTop/2
  dup 3e .RadiusX!  dup 3e .RadiusY!
  dup 0 colour .Fill!
  tuck swap .Children swap .Add/1 ;

: build-board ( -- )
  Canvas.new/0 to board
  board cols cell-size * s>f .Width!  board rows cell-size * s>f .Height!
  board $" #1d1f29" brush .Background!
  cols rows * 0 do
    board  i cols mod cell-size * 1+  i cols / cell-size * 1+  cell-size  tile
    i cells rects + !
    0 i cells shown + !
  loop ;

: build-preview ( -- )
  Canvas.new/0 to preview
  preview 80e .Width!  preview 80e .Height!
  16 0 do
    preview  i 4 mod 20 *  i 4 / 20 *  20  tile
    i cells mini + !
  loop ;

: build-side ( -- panel )
  StackPanel.new/0  dup 6e .Spacing!  dup 20e 0e 0e 0e Thickness.new/4 .Margin!
  dup .Children $" SCORE" label .Add/1
  big-number to score-text   dup .Children score-text .Add/1
  dup .Children $" LINES" label .Add/1
  big-number to lines-text   dup .Children lines-text .Add/1
  dup .Children $" LEVEL" label .Add/1
  big-number to level-text   dup .Children level-text .Add/1
  dup .Children $" NEXT" label .Add/1
  build-preview  dup .Children preview .Add/1
  dup .Children
    $\" \nLeft, Right  move\nUp  turn\nDown  faster\nSpace  drop\nP  pause\nEnter  new game" label
  .Add/1 ;

: build-message ( -- )
  TextBlock.new/0 to message
  message $" #f7f7ff" brush .Foreground!
  message 28e .FontSize!  message FontWeight.Bold .FontWeight!
  message TextAlignment.Center .TextAlignment!
  message HorizontalAlignment.Center .HorizontalAlignment!
  message VerticalAlignment.Center .VerticalAlignment! ;

: build-window ( -- window )
  Window.new/0 to app-window
  app-window $" Forth Blocks" .Title!
  app-window SizeToContent.WidthAndHeight .SizeToContent!
  app-window false .CanResize!
  app-window $" #14151c" brush .Background!
  app-window WindowStartupLocation.CenterScreen .WindowStartupLocation!
  make-colours build-board build-message
  Grid.new/0  dup .Children board .Add/1  dup .Children message .Add/1   ( well-grid )
  StackPanel.new/0  dup Orientation.Horizontal .Orientation!
  dup 24e Thickness.new/1 .Margin!
  tuck .Children swap .Add/1
  dup .Children build-side .Add/1
  app-window swap .Content!
  app-window ['] on-key .KeyDown+
  DispatcherTimer.new/0 to timer
  timer ['] on-tick .Tick+
  new-game set-speed draw
  timer .Start/0
  app-window ;

\ Start it, unless a test loaded this file to drive it itself.
[UNDEFINED] blocks-test [IF] ' build-window run-app [THEN]
