\ Forth Notepad: a simple text editor written in Forth. It runs on Windows, Linux
\ and macOS, using Avalonia (the toolkit the Forth IDE is built with).
\
\ Run it with:   forth examples/notepad.fs
\ or open this file in the IDE and press F5.
\
\ Menus: File (New, Open, Save, Save As, Exit), Edit (Undo, Cut, Copy, Paste,
\ Delete, Select All, Time/Date), Format (Word Wrap) and View (Status Bar), with
\ the usual shortcut keys. The title shows the file name and a * when there are
\ unsaved changes, and you are asked before unsaved work would be lost.
\
\ examples/notepad-winforms.fs is the same program for Windows only, built with
\ Windows Forms, if you want to compare the two toolkits.
\
\ The interop words used here are explained in docs/interop.md:
\   Type.new/n      make an object         .Prop / .Prop!   read / write a property
\   .Method/n       call a method          ' word .Event+   run a word on an event
\ Properties of type double (sizes, margins) take their value from the float stack: 800e.

include avalonia-app.fs
USING System.IO
USING System.Linq
USING Avalonia.Platform.Storage
USING Avalonia.Styling

\ ---------------------------------------------------------------------------
\ The parts of the window. Each VALUE holds a .NET object handle.

0 value editor          \ the TextBox where you type
0 value menubar         \ the Menu along the top
0 value status-bar      \ the bar along the bottom
0 value position        \ the "Ln 1, Col 1" text in the status bar
0 value dialog          \ the "save changes?" window while it is open
0 value file-name       \ full path of the open file (a .NET string), or 0 if untitled
variable dirty          \ true when there are unsaved changes
0 value saved-text      \ the text as it was last saved or opened
variable pending        \ what to do once the user has saved or discarded changes (an xt)
variable closing-ok     \ true once it is safe to close the window
0 value picker-task     \ the file picker the user is answering

: app-name ( -- str ) $" Forth Notepad" ;

\ ---------------------------------------------------------------------------
\ Title bar and status bar

: doc-name ( -- str )
  file-name ?dup if Path.GetFileName(String) else $" Untitled" then ;

: update-title ( -- )
  app-window
  dirty @ if $" *" else $" " then  doc-name  $"  - "  app-name
  String.Concat(String,String,String,String)  .Title! ;

: text ( -- str ) editor .Text ?dup 0= if $" " then ;   \ never null

\ Remember the current text as saved. Avalonia reports text changes a moment after
\ they happen, so "changed" means "different from the saved text", not "an edit happened".
: mark-clean ( -- ) text to saved-text  0 dirty !  update-title ;

\ Line and column of the caret, counted from 1.
: caret ( -- col line )
  editor .Text 0= if 1 1 exit then
  editor .Text  0  editor .CaretIndex  .Substring(Int32,Int32)    ( before )
  dup .Length  over $\" \n" .LastIndexOf(String)  -            ( before col )
  swap  dup .Length  swap $\" \n" $" " .Replace(String,String) .Length  -  1+ ;

: update-status ( -- )
  caret                                         ( col line )
  $" Ln " swap $str  $" , Col "  3 roll $str
  String.Concat(String,String,String,String)
  position swap .Text! ;

\ ---------------------------------------------------------------------------
\ Saving and opening files

: save-to ( path -- )
  dup editor .Text File.WriteAllText(String,String)
  to file-name  mark-clean ;

\ Run the pending action, if any, once (after a save, or "Don't save").
: run-pending ( -- )
  pending @ ?dup if 0 pending ! execute then ;

\ File type choices for the pickers: ( list name pattern -- list )
: file-type
  >r FilePickerFileType.new/1
  dup List<String>.new/0 dup r> .Add/1 .Patterns!
  over swap .Add/1 ;
: file-types ( -- list )
  List<FilePickerFileType>.new/0
  $" Text documents" $" *.txt" file-type
  $" All files" $" *" file-type ;

\ File pickers are asynchronous: they return a Task at once, and WHEN-DONE runs a
\ word when the user has chosen (see avalonia-app.fs).
: (saved-as) ( -- )
  picker-task .Result ?dup if
    StorageProviderExtensions.TryGetLocalPath/1 save-to run-pending
  else 0 pending ! then ;

: save-as ( -- )
  FilePickerSaveOptions.new/0
  dup file-types .FileTypeChoices!
  dup $" txt" .DefaultExtension!
  dup doc-name .SuggestedFileName!
  app-window .StorageProvider swap .SaveFilePickerAsync/1
  dup to picker-task  ['] (saved-as) when-done ;

: save ( -- )
  file-name ?dup if save-to run-pending else save-as then ;

: load-file ( path -- )
  dup File.ReadAllText/1  editor swap .Text!
  to file-name  mark-clean  update-status ;

: (opened) ( -- )
  picker-task .Result Enumerable.FirstOrDefault<IStorageFile>/1 ?dup if
    StorageProviderExtensions.TryGetLocalPath/1 load-file
  then ;

: open-file ( -- )
  FilePickerOpenOptions.new/0
  dup file-types .FileTypeFilter!
  app-window .StorageProvider swap .OpenFilePickerAsync/1
  dup to picker-task  ['] (opened) when-done ;

: new-file ( -- )
  editor $" " .Text!  0 to file-name  mark-clean  update-status ;

\ ---------------------------------------------------------------------------
\ "Do you want to save changes?" Avalonia has no ready-made message box, so we
\ build a small window with three buttons.

: close-dialog ( -- ) dialog .Close/0  0 to dialog ;
: on-dlg-save    ( sender args -- ) 2drop close-dialog save ;
: on-dlg-discard ( sender args -- ) 2drop close-dialog run-pending ;
: on-dlg-cancel  ( sender args -- ) 2drop close-dialog 0 pending ! ;

\ Add a button to a panel: ( panel str xt -- panel )
: add-button
  >r Button.new/0 dup rot .Content!
  dup r> .Click+
  over .Children swap .Add/1 ;

: ask-save ( -- )
  Window.new/0 to dialog
  dialog app-name .Title!
  dialog SizeToContent.WidthAndHeight .SizeToContent!
  dialog false .CanResize!
  dialog WindowStartupLocation.CenterOwner .WindowStartupLocation!
  StackPanel.new/0  dup 24e Thickness.new/1 .Margin!  dup 20e .Spacing!
  dup .Children
    TextBlock.new/0 dup
    $" Do you want to save changes to " doc-name $" ?" String.Concat(String,String,String) .Text!
    .Add/1
  StackPanel.new/0  dup Orientation.Horizontal .Orientation!  dup 8e .Spacing!
    dup HorizontalAlignment.Right .HorizontalAlignment!
    $" Save"       ['] on-dlg-save    add-button
    $" Don't save" ['] on-dlg-discard add-button
    $" Cancel"     ['] on-dlg-cancel  add-button
  over .Children swap .Add/1
  dialog swap .Content!
  dialog app-window .ShowDialog(Window) drop ;

\ Do xt now if there are no unsaved changes; otherwise ask first, and do it after
\ the user saves or chooses "Don't save". Nothing happens if they cancel.
: unless-unsaved ( xt -- )
  dirty @ 0= if execute exit then
  pending !  ask-save ;

\ ---------------------------------------------------------------------------
\ Commands. Event handlers receive ( sender args -- ).

: on-new     ( sender args -- ) 2drop ['] new-file  unless-unsaved ;
: on-open    ( sender args -- ) 2drop ['] open-file unless-unsaved ;
: on-save    ( sender args -- ) 2drop save ;
: on-save-as ( sender args -- ) 2drop save-as ;
: on-exit    ( sender args -- ) 2drop app-window .Close/0 ;

: on-undo    ( sender args -- ) 2drop editor .Undo/0 ;
: on-cut     ( sender args -- ) 2drop editor .Cut/0 ;
: on-copy    ( sender args -- ) 2drop editor .Copy/0 ;
: on-paste   ( sender args -- ) 2drop editor .Paste/0 ;
: on-delete  ( sender args -- ) 2drop editor $" " .SelectedText! ;
: on-all     ( sender args -- ) 2drop editor .SelectAll/0 ;
: on-time    ( sender args -- )
  2drop editor
  DateTime.Now dup .ToShortTimeString/0 $"  " rot .ToShortDateString/0
  String.Concat(String,String,String) .SelectedText! ;

\ Check-box menu items tick or untick themselves before the click arrives.
: on-wrap ( sender args -- )
  drop .IsChecked
  editor swap if TextWrapping.Wrap else TextWrapping.NoWrap then .TextWrapping! ;

: on-status-bar ( sender args -- )
  drop .IsChecked  status-bar swap .IsVisible! ;

: on-text-changed ( sender args -- )
  2drop
  text saved-text String.Equals(String,String) 0= dirty !
  update-title update-status ;
: on-tick ( sender args -- ) 2drop update-status ;

: really-close ( -- ) true closing-ok ! app-window .Close/0 ;
: on-closing ( sender args -- )
  nip  closing-ok @ dirty @ 0= or if drop exit then
  true .Cancel!                                 \ not yet: ask first
  ['] really-close unless-unsaved ;

\ Shortcut keys that the text box does not handle itself.
: ctrl? ( args -- flag ) .KeyModifiers KeyModifiers.Control and 0<> ;
: shift? ( args -- flag ) .KeyModifiers KeyModifiers.Shift and 0<> ;
: on-key ( sender args -- )
  nip
  dup ctrl? if
    dup .Key case
      Key.N of 0 0 on-new  endof
      Key.O of 0 0 on-open endof
      Key.S of dup shift? if 0 0 on-save-as else 0 0 on-save then endof
      2drop exit                                \ not one of ours
    endcase
    true .Handled! exit
  then
  dup .Key Key.F5 = if 0 0 on-time  true .Handled! exit then
  drop ;

\ ---------------------------------------------------------------------------
\ Building the menus

\ Add a top-level menu such as "_File" (the _ underlines the next letter for Alt+F).
: top-menu ( str -- menu )
  MenuItem.new/0 dup rot .Header!
  dup menubar .Items swap .Add/1 drop ;

\ Add an item to a menu and run xt when it is clicked.
: item ( menu str xt -- menu item )
  >r MenuItem.new/0 dup rot .Header!
  dup r> .Click+
  2dup swap .Items swap .Add/1 drop ;

\ Show a shortcut such as "Ctrl+S" beside the item just added.
: shortcut ( menu item str -- menu ) KeyGesture.Parse/1 .InputGesture! ;
: no-shortcut ( menu item -- menu ) drop ;
: check-box ( menu item -- menu item ) dup MenuItemToggleType.CheckBox .ToggleType! ;

: separator ( menu -- menu )
  dup .Items Separator.new/0 .Add/1 drop ;

: build-menus ( -- )
  Menu.new/0 to menubar
  $" _File" top-menu
    $" _New"          ['] on-new     item  $" Ctrl+N" shortcut
    $" _Open..."      ['] on-open    item  $" Ctrl+O" shortcut
    $" _Save"         ['] on-save    item  $" Ctrl+S" shortcut
    $" Save _As..."   ['] on-save-as item  $" Ctrl+Shift+S" shortcut
    separator
    $" E_xit"         ['] on-exit    item  no-shortcut
  drop
  $" _Edit" top-menu
    $" _Undo"         ['] on-undo    item  $" Ctrl+Z" shortcut
    separator
    $" Cu_t"          ['] on-cut     item  $" Ctrl+X" shortcut
    $" _Copy"         ['] on-copy    item  $" Ctrl+C" shortcut
    $" _Paste"        ['] on-paste   item  $" Ctrl+V" shortcut
    $" De_lete"       ['] on-delete  item  $" Delete" shortcut
    separator
    $" Select _All"   ['] on-all     item  $" Ctrl+A" shortcut
    $" Time/_Date"    ['] on-time    item  $" F5" shortcut
  drop
  $" F_ormat" top-menu
    $" _Word Wrap"    ['] on-wrap    item  check-box  no-shortcut
  drop
  $" _View" top-menu
    $" _Status Bar"   ['] on-status-bar item  check-box  dup true .IsChecked!  no-shortcut
  drop ;

\ ---------------------------------------------------------------------------
\ Building the window

: build-editor ( -- )
  TextBox.new/0 to editor
  editor true .AcceptsReturn!
  editor true .AcceptsTab!
  editor TextWrapping.NoWrap .TextWrapping!
  editor $" Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace" FontFamily.Parse/1 .FontFamily!
  editor 15e .FontSize!
  editor 0e Thickness.new/1 .BorderThickness!
  editor 0e CornerRadius.new/1 .CornerRadius!
  editor ['] on-text-changed .TextChanged+ ;

\ Keep "Ln, Col" up to date: a timer checks the caret five times a second.
: start-status-timer ( -- )
  DispatcherTimer.new/0
  dup 200e TimeSpan.FromMilliseconds(Double) .Interval!
  dup ['] on-tick .Tick+
  .Start/0 ;

: build-status ( -- )
  Border.new/0 to status-bar
  status-bar $" #f0f0f0" brush .Background!
  status-bar 12e 4e Thickness.new/2 .Padding!
  TextBlock.new/0 to position
  position HorizontalAlignment.Right .HorizontalAlignment!
  status-bar position .Child! ;

: build-window ( -- window )
  Window.new/0 to app-window
  app-window 900e .Width!  app-window 600e .Height!
  app-window ThemeVariant.Light .RequestedThemeVariant!   \ light, even inside the dark IDE
  app-window WindowStartupLocation.CenterScreen .WindowStartupLocation!
  build-editor build-menus build-status
  DockPanel.new/0
    menubar Dock.Top DockPanel.SetDock/2
    status-bar Dock.Bottom DockPanel.SetDock/2
    dup .Children menubar .Add/1
    dup .Children status-bar .Add/1
    dup .Children editor .Add/1               \ the last child fills the rest
  app-window swap .Content!
  app-window ['] on-closing .Closing+
  app-window ['] on-key .KeyDown+
  0 to file-name  mark-clean  update-status  start-status-timer
  app-window ;

\ Start it, unless a test loaded this file to drive it itself.
[UNDEFINED] notepad-test [IF] ' build-window run-app [THEN]
