\ Forth Notepad, Windows edition: a classic Windows text editor, written in Forth with
\ Windows Forms. It runs on Windows only; examples/notepad.fs is the cross-platform
\ version (Windows, Linux and macOS) built with Avalonia.
\
\ Run it on Windows with:   forth examples/notepad-winforms.fs
\ or open this file in the IDE and press F5.
\
\ It has the familiar menus: File (New, Open, Save, Save As, Exit), Edit (Undo,
\ Cut, Copy, Paste, Delete, Select All, Time/Date), Format (Word Wrap, Font),
\ View (Status Bar) and Help (About), with the usual shortcut keys, a title that
\ shows the file name, and a "save changes?" question before work is lost.
\
\ Everything here is ordinary Forth plus the .NET interop words (docs/interop.md):
\   Type.new/n      make an object         .Prop / .Prop!   read / write a property
\   .Method/n       call a method          ' word .Event+   run a word on an event

REFERENCE System.Windows.Forms
REFERENCE System.Drawing.Common
USING System
USING System.IO
USING System.Drawing
USING System.Windows.Forms

\ ---------------------------------------------------------------------------
\ The window and its parts. Each VALUE holds a .NET object handle.

0 value form            \ the main window
0 value editor          \ the multi-line TextBox where you type
0 value menubar         \ the MenuStrip along the top
0 value status          \ the StatusStrip along the bottom
0 value position        \ the "Ln 1, Col 1" label in the status bar
0 value file-name       \ full path of the open file (a .NET string), or 0 if untitled
variable dirty          \ true when there are unsaved changes

: app-name ( -- str ) $" Forth Notepad" ;

\ ---------------------------------------------------------------------------
\ Title bar and status bar

: doc-name ( -- str )
  file-name ?dup if Path.GetFileName(String) else $" Untitled" then ;

: update-title ( -- )
  form
  dirty @ if $" *" else $" " then  doc-name  $"  - "  app-name
  String.Concat(String,String,String,String)  .Text! ;

: mark-clean ( -- ) 0 dirty ! update-title ;

\ Line and column of the caret, counted from 1, as Notepad shows them.
: caret ( -- col line )
  editor .SelectionStart                        ( index )
  editor over .GetLineFromCharIndex/1           ( index line )
  editor over .GetFirstCharIndexFromLine/1      ( index line first )
  rot swap - 1+  swap 1+ ;

: update-status ( -- )
  caret                                         ( col line )
  $" Ln " swap $str  $" , Col "  3 roll $str
  String.Concat(String,String,String,String)
  position swap .Text! ;

\ ---------------------------------------------------------------------------
\ Files

: text-filter ( dialog -- dialog )
  dup $" Text Documents (*.txt)|*.txt|All Files (*.*)|*.*" .Filter! ;

\ Show a file dialog; return the chosen path, or 0 if cancelled.
: ask-path ( dialog -- str|0 )
  dup .ShowDialog/0 DialogResult.OK = if .FileName else drop 0 then ;

: save-to ( path -- )
  dup editor .Text File.WriteAllText(String,String)
  to file-name  mark-clean ;

: save-as ( -- saved? )
  SaveFileDialog.new/0 text-filter
  dup doc-name .FileName!
  ask-path ?dup if save-to true else false then ;

: save ( -- saved? )
  file-name ?dup if save-to true else save-as then ;

\ True if the current text may be thrown away: it is saved, or the user saves
\ it now, or the user says "Don't save". False if they cancel.
: may-discard? ( -- flag )
  dirty @ 0= if true exit then
  $" Do you want to save changes to " doc-name $" ?" String.Concat(String,String,String)
  app-name  MessageBoxButtons.YesNoCancel
  MessageBox.Show(String,String,MessageBoxButtons)
  case
    DialogResult.Yes of save endof
    DialogResult.No  of true endof
    false swap
  endcase ;

: new-file ( -- )
  may-discard? 0= if exit then
  editor $" " .Text!  0 to file-name  mark-clean  update-status ;

: load-file ( path -- )
  dup File.ReadAllText/1  editor swap .Text!
  to file-name  mark-clean  update-status ;

: open-file ( -- )
  may-discard? 0= if exit then
  OpenFileDialog.new/0 text-filter ask-path ?dup if load-file then ;

\ ---------------------------------------------------------------------------
\ Menu commands. Event handlers receive ( sender args -- ).

: on-new     ( sender args -- ) 2drop new-file ;
: on-open    ( sender args -- ) 2drop open-file ;
: on-save    ( sender args -- ) 2drop save drop ;
: on-save-as ( sender args -- ) 2drop save-as drop ;
: on-exit    ( sender args -- ) 2drop form .Close/0 ;

: on-undo    ( sender args -- ) 2drop editor .Undo/0 ;
: on-cut     ( sender args -- ) 2drop editor .Cut/0 ;
: on-copy    ( sender args -- ) 2drop editor .Copy/0 ;
: on-paste   ( sender args -- ) 2drop editor .Paste/0 ;
: on-delete  ( sender args -- ) 2drop editor $" " .SelectedText! ;
: on-all     ( sender args -- ) 2drop editor .SelectAll/0 ;
: on-time    ( sender args -- )
  2drop editor
  DateTime.Now dup .ToShortTimeString/0 $"  " rot .ToShortDateString/0
  String.Concat(String,String,String) .Paste/1 ;

\ The Word Wrap item ticks itself when clicked (CheckOnClick).
: on-wrap ( sender args -- )
  drop .Checked                                 ( wrap? )
  dup editor swap .WordWrap!
  editor swap if ScrollBars.Vertical else ScrollBars.Both then .ScrollBars! ;

: on-font ( sender args -- )
  2drop
  FontDialog.new/0
  dup editor .Font .Font!
  dup .ShowDialog/0 DialogResult.OK = if editor swap .Font .Font! else drop then ;

: on-status-bar ( sender args -- )
  drop .Checked  status swap .Visible! ;

: on-about ( sender args -- )
  2drop
  $\" Forth Notepad\n\nA classic text editor written in Forth\nwith Windows Forms and Forth for .NET."
  app-name MessageBox.Show(String,String) drop ;

\ Editor and window events.
: on-text-changed ( sender args -- )
  2drop  dirty @ 0= if true dirty ! update-title then  update-status ;
: on-caret-moved ( sender args -- ) 2drop update-status ;

: on-closing ( sender args -- )
  nip  may-discard? 0=  .Cancel! ;              \ cancel closing if the user cancelled

\ ---------------------------------------------------------------------------
\ Building the menus

\ Add a top-level menu such as "&File" (the & underlines the next letter for Alt+F).
: top-menu ( str -- menu )
  ToolStripMenuItem.new/1
  dup menubar .Items swap .Add/1 drop ;

\ Add an item to a menu and run xt when it is clicked.
: item ( menu str xt -- menu item )
  >r ToolStripMenuItem.new/1                    ( menu item )
  dup r> .Click+
  2dup swap .DropDownItems swap .Add/1 drop ;

\ Give the item just added a shortcut key, then keep the menu for the next item.
: shortcut ( menu item keys -- menu ) .ShortcutKeys! ;
: ctrl ( key -- keys ) Keys.Control or ;
: no-shortcut ( menu item -- menu ) drop ;

: separator ( menu -- menu )
  dup .DropDownItems ToolStripSeparator.new/0 .Add/1 drop ;

: build-menus ( -- )
  MenuStrip.new/0 to menubar
  $" &File" top-menu
    $" &New"          ['] on-new     item  Keys.N ctrl shortcut
    $" &Open..."      ['] on-open    item  Keys.O ctrl shortcut
    $" &Save"         ['] on-save    item  Keys.S ctrl shortcut
    $" Save &As..."   ['] on-save-as item  Keys.S ctrl Keys.Shift or shortcut
    separator
    $" E&xit"         ['] on-exit    item  no-shortcut
  drop
  $" &Edit" top-menu
    $" &Undo"         ['] on-undo    item  Keys.Z ctrl shortcut
    separator
    $" Cu&t"          ['] on-cut     item  Keys.X ctrl shortcut
    $" &Copy"         ['] on-copy    item  Keys.C ctrl shortcut
    $" &Paste"        ['] on-paste   item  Keys.V ctrl shortcut
    $" De&lete"       ['] on-delete  item  dup $" Del" .ShortcutKeyDisplayString!  no-shortcut
    separator
    $" Select &All"   ['] on-all     item  Keys.A ctrl shortcut
    $" Time/&Date"    ['] on-time    item  Keys.F5 shortcut
  drop
  $" F&ormat" top-menu
    $" &Word Wrap"    ['] on-wrap    item  dup true .CheckOnClick!  no-shortcut
    $" &Font..."      ['] on-font    item  no-shortcut
  drop
  $" &View" top-menu
    $" &Status Bar"   ['] on-status-bar item
      dup true .CheckOnClick!  dup true .Checked!  no-shortcut
  drop
  $" &Help" top-menu
    $" &About Forth Notepad" ['] on-about item no-shortcut
  drop ;

\ ---------------------------------------------------------------------------
\ Building the window

: build-editor ( -- )
  TextBox.new/0 to editor
  editor true .Multiline!
  editor true .AcceptsTab!
  editor true .AcceptsReturn!
  editor false .WordWrap!
  editor false .HideSelection!
  editor ScrollBars.Both .ScrollBars!
  editor DockStyle.Fill .Dock!
  editor Int32.MaxValue .MaxLength!
  editor $" Consolas" 11e Font.new(String,Single) .Font!
  editor ['] on-text-changed .TextChanged+
  editor ['] on-caret-moved .KeyUp+
  editor ['] on-caret-moved .MouseUp+ ;

: build-status ( -- )
  StatusStrip.new/0 to status
  ToolStripStatusLabel.new/0 to position
  status .Items position .Add/1 drop ;

: build-window ( -- )
  Form.new/0 to form
  form 900 600 Size.new/2 .ClientSize!
  form FormStartPosition.CenterScreen .StartPosition!
  build-editor build-menus build-status
  \ Add the editor first: a docked Fill control must come before the bars.
  form .Controls editor .Add/1
  form .Controls menubar .Add/1
  form .Controls status .Add/1
  form menubar .MainMenuStrip!
  form ['] on-closing .FormClosing+
  0 to file-name  mark-clean  update-status ;

: notepad ( -- )
  Application.EnableVisualStyles
  build-window
  form Application.Run(Form) ;

\ Start it, unless a test loaded this file to drive it without showing a window.
[UNDEFINED] notepad-test [IF] notepad [THEN]
