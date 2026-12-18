\ avalonia-app.fs: shared start-up code for the cross-platform window examples
\ (notepad.fs and blocks.fs). They INCLUDE this file, then call RUN-APP.
\
\ Avalonia is the cross-platform toolkit the Forth IDE is built with. Its files come
\ with every Forth for .NET download (Windows, Linux and macOS), next to forth itself.

REFERENCE Avalonia.Base
REFERENCE Avalonia.Controls
REFERENCE Avalonia.Desktop
REFERENCE Avalonia.Themes.Fluent
REFERENCE Avalonia.Fonts.Inter
USING System
USING System.Collections.Generic
USING Avalonia
USING Avalonia.Controls
USING Avalonia.Controls.ApplicationLifetimes
USING Avalonia.Input
USING Avalonia.Layout
USING Avalonia.Media
USING Avalonia.Threading
USING Avalonia.Themes.Fluent

variable window-builder         \ xt ( -- window ) that makes the program's main window
0 value app-window              \ the main window, once it exists

: (open-window) ( -- )
  window-builder @ execute  dup to app-window  .Show/0 ;

\ Build the main window with xt and show it until it is closed.
\ Run from a terminal (forth notepad.fs), this starts Avalonia and waits for the window
\ to close. Run inside the IDE, which is already an Avalonia app, it opens the window on
\ the IDE's user-interface thread and returns at once.
: run-app ( xt -- )
  window-builder !
  Application.Current if
    Dispatcher.UIThread  ['] (open-window) Action.from  .Invoke(Action)
    exit
  then
  ClassicDesktopStyleApplicationLifetime.new/0 >r
  AppBuilder.Configure<Application>/0
  AppBuilderDesktopExtensions.UsePlatformDetect/1
  AppBuilderExtension.WithInterFont/1
  r@ .SetupWithLifetime/1 drop
  Application.Current .Styles  0 FluentTheme.new/1  .Add/1
  window-builder @ execute  dup to app-window
  r@ swap .MainWindow!
  r> .Start/0 drop ;

\ ---------------------------------------------------------------------------
\ Small helpers both examples use

\ Run xt on the user-interface thread when a .NET Task finishes (for async APIs
\ such as file pickers). The task's result is then read with .Result.
: when-done ( task xt -- )
  Action.from  swap .GetAwaiter/0  swap .OnCompleted/1 ;

\ A brush from a colour name or "#rrggbb" text.
: brush ( str -- brush ) Brush.Parse/1 ;
