# The IDE

The IDE is a desktop app for writing, running and debugging Forth. It runs on
Windows, Linux and macOS.

```sh
forth-ide                 # start it (after installing; see Getting started)
forth-ide app.fs          # and open a file
```

From a copy of the source code, `dotnet run --project src/Forth.Ide` does the same.

![The IDE](images/ide-overview.png)

## The window

| Area | What it shows |
| --- | --- |
| **Dictionary** (left) | Every word you can use, newest first. Type in the box to search. Hover for the stack effect and description; double-click a word you defined to jump to its source. |
| **Editor** (centre) | One tab per file. Colours come from the live dictionary (see below). Colon definitions can be folded with the `−` box in the margin. |
| **Console** (bottom) | Program output, and a line where you type Forth. Up and Down recall earlier lines. When a program waits for input (`KEY`, `ACCEPT`) the prompt changes to `input>` and the line goes to the program. |
| **Memory** (bottom tab) | A hex dump of data space. Type an address (`$2000`, `8192`) or the name of a `VARIABLE` or `CREATE` word and press Enter; **HERE** shows the end of the dictionary. |
| **Stacks** (right) | The data, float and return stacks, top item first. Each cell shows its value in the current `BASE`, in hex, and as a character when it is printable. .NET objects show their type and text. Items that changed in the last step have a brown background. |
| **Status bar** | READY, RUNNING, PAUSED or WAITING FOR INPUT, and the last result or error. |

## Running code

- **Type in the console** and press Enter: the line runs at once, like the `forth` REPL.
- **F5** runs the whole file in the current tab. Words it defines are added to the
  dictionary, so you can then try them in the console.
- **Ctrl+Enter** runs the selected text, or the line the caret is on.
- **Shift+F5** stops a running program, even an endless loop.
- **Run → Reset engine** starts again with an empty dictionary.

When a definition has a stack comment, such as `: square ( n -- n*n ) DUP * ;`,
the compiler checks the code against it at `;` and prints a warning in the
console if they disagree.

Errors appear in the console and the status bar with the file and line, and the editor jumps
to that line.

## Colours

| Colour | Meaning |
| --- | --- |
| light blue | a word in the dictionary |
| purple | an immediate word (`IF`, `LOOP`, `;`, `."`) |
| dark blue | a defining word (`:`, `VARIABLE`, `CONSTANT`) |
| yellow | the name being defined |
| teal | a word defined earlier in this file that has not been run yet |
| gold | a .NET member (`Math.Max/2`, `.Length`) |
| pale green | a number |
| orange | a string |
| green | a comment |
| red, underlined | not a known word or number: probably a typing mistake |

Colours update a moment after you type, and again after each run.

**F1** shows help for the word under the caret in the status bar; hovering shows
the same as a tooltip. **F12** goes to the word's definition.

## Debugging

![Paused in the debugger](images/ide-debugger.png)

1. Click in the margin left of a line number (or press **F9**) to set a
   **breakpoint**: a red dot. **Ctrl+F9** on a word's name pauses every time that
   word is called.
2. Press **F5**. When the program reaches the line it pauses: a yellow arrow marks
   the next word to run and the stack viewer shows the stacks at that moment.
3. Step through the code:
   - **F10 Step over** runs the next word. If it is one of yours, the whole word runs.
   - **F11 Step into** goes into the next word, if it is one of yours.
   - **Shift+F11 Step out** runs until the current word returns.
   - **F5 Continue** runs to the next breakpoint.
   - **Shift+F5 Stop** ends the program.

The status bar shows the word you are in, the next token and the call depth.

### How it works

The IDE turns on the engine's debug hooks (`ForthEngine.DebugHooks`). Each colon
definition is then compiled with a call to the debugger before every word, and
the outer interpreter calls it before every word it runs at the top level. The
debugger (`Forth.Tools.ForthDebugger`) decides whether to pause and, if so, blocks
the engine thread until you choose what to do. The engine runs on its own thread
with a large stack, so the window stays responsive.

Hooks make code slower, and only code compiled with hooks can be stepped. Words
built into the system, and programs saved with `forth build`, never contain them.

A stop is not an ordinary error: `CATCH` and `ATTEMPT` do not catch it, so it
always ends the program.

## Not yet included

These may come in a later version:

- Running the engine in a separate process, so a crash in .NET code cannot close the IDE.
- Breakpoints that move with the text when lines are added above them.
- A Language Server, so other editors (such as VS Code) get the same help.
