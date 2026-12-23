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
| **Dictionary** (left) | Every word you can use, newest first. Type in the box to search. Hover for the stack effect and description; click a word (or select it and press Enter) to jump to its definition. |
| **Editor** (centre) | One tab per file. Colours come from the live dictionary (see below). Colon definitions can be folded with the `−` box in the margin. |
| **Console** (bottom) | Program output, and a line where you type Forth. Up and Down recall earlier lines. When a program waits for input (`KEY`, `ACCEPT`) the prompt changes to `input>` and the line goes to the program. |
| **Memory** (bottom tab) | A hex dump of data space. Type an address (`$2000`, `8192`) or the name of a `VARIABLE` or `CREATE` word and press Enter; **HERE** shows the end of the dictionary. |
| **Stacks** (right) | The data, float and return stacks, top item first. Each cell shows its value in the current `BASE`, in hex, and as a character when it is printable. .NET objects show their type and text. Items that changed in the last step have a brown background. |
| **AI chat** (right, under the stacks) | Ask a model about the file you are editing. Hidden until you open it from **View → AI chat**, the toolbar, or Ctrl+Shift+A. |
| **Build** (bottom tab) | Output of the Build menu: `forth build` messages and errors, the output of a built program, and the Compare speed table. |
| **Status bar** | READY, RUNNING, PAUSED, WAITING FOR INPUT or BUILDING, and the last result or error. |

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

## Building programs

The **Build** menu and the toolbar buttons turn the file in the current tab into
a program that runs without the IDE. The file is saved first (you are asked for a
name if it has none), and the output goes in a `build` folder beside it, unless you
choose another folder in **File → Settings** (below). If the folder beside the file
can't be written (the installed examples in Program Files, for instance), builds go
to `Documents\Forth builds\<name>` instead. Anything that stops a build is shown in
the Build tab.

| Command | Keys | What it does |
| --- | --- | --- |
| **Build IL assembly** | Ctrl+Shift+B | Compiles the file to a .NET assembly in `build/il`. If the file defines `MAIN` you get a program (`dotnet app.dll` runs it); otherwise a library that C# code can use. |
| **Build native executable** | Ctrl+Alt+B | Compiles the file to a native executable in `build/native` with .NET Native AOT. It starts by running `MAIN`, and needs no .NET installed to run. Building takes a minute or so, and needs the .NET SDK and a C linker (see [compiling.md](compiling.md#requirements-for-native-builds)). |
| **Run last build** | Ctrl+F5 | Runs the program the last build made, and shows its output in the Build tab. |
| **Compare speed** | | Runs `MAIN` interpreted, as IL in memory, as a saved IL assembly and as a native executable, and shows the timings side by side. Try it on [examples/benchmark.fs](../examples/benchmark.fs); see [the examples guide](../examples/README.md#benchmarkfs-interpreted-il-and-native). |
| **Cancel build** | | Stops a build, a comparison or a built program that is running. |
| **Open build folder** | | Opens the folder with the last build in your file manager. |

A build is just `forth build` run in the background, so it works exactly as described
in [compiling.md](compiling.md): the file's top-level code runs at build time, and
what memory looks like afterwards is saved in the program. When a build fails the
error appears in the Build tab and the editor jumps to the line. Builds run in a
separate process, so they never disturb the engine in the IDE, and you can keep
working while one runs.

![The Build tab after Compare speed](images/ide-build.png)

## Settings

**File → Settings** (Ctrl+,) sets the folders the IDE uses. Press **OK** to save
them for next time in `settings.json`, in `%APPDATA%\Forth for .NET` on Windows
(`~/.config/Forth for .NET` on Linux). **Cancel**, or closing the window, discards
the changes.

| Setting | Default | What it does |
| --- | --- | --- |
| **Build output folder** | empty: a `build` folder beside each file | Where Build IL and Build native put programs. Each program gets its own subfolder, for example `C:\Forth\builds\benchmark\native`. |
| **Folder for Open and Save** | `Documents\Forth` | Where the Open and Save As dialogs start. |

The same window has an **AI chat** section: add, edit or remove providers, with a
name, address, model and key. **Test connection** sends one very small paid
request. Details are in [AI chat](#ai-chat) below.

![Settings](images/ide-settings.png)

## AI chat

**View → AI chat** (Ctrl+Shift+A), or the **AI chat** toolbar button, opens a
panel under the stacks. The stacks stay visible while you chat. Opening the
panel widens the right-hand column to at least 400 pixels; closing it puts the
old width back. The IDE remembers whether the panel was open.

Nothing is sent until you press **Send** or **Test connection**. Opening the
panel, changing ticks or editing settings does not talk to a provider.

### Setting up a provider

Open **File → Settings** and use **Add** in the AI chat section. You can add
more than one provider and pick which one the chat uses.

**Claude.** Choose kind **Claude**. Keys come from
[platform.claude.com](https://platform.claude.com), Anthropic's API console.
A Claude.ai or Claude Pro subscription is not used, and the IDE does not sign
in to Claude.ai or reuse Claude Code credentials. Paste the API key, leave the
address as `https://api.anthropic.com` unless you were given another, and set
the model name.

**OpenAI-compatible services.** Choose kind **OpenAI-compatible**, enter the
service's address (usually ending in `/v1`), the model name, and a key if the
service needs one. The address must be `https`, except `http` for this PC
(`localhost`, `127.0.0.1` or `::1`).

**Ollama.** Run Ollama on this PC, add a provider with kind
**OpenAI-compatible**, address `http://localhost:11434/v1`, and the name of a
model you have pulled (for example `llama3.2`). No key is needed.

**Coding agents.** Choose a preset when you add a provider. The command and
arguments are editable:

| Agent | Command | Arguments |
| --- | --- | --- |
| **Cursor** | `cursor-agent` | `acp` |
| **Grok Build** | `grok` | `agent stdio` |
| **Claude Agent** | `npx` | `-y @agentclientprotocol/claude-agent-acp` (needs Node.js 22 or later) |
| **Codex** | `npx` | `-y @agentclientprotocol/codex-acp` (needs Node.js) |
| **Gemini CLI** | `npx` | `-y @google/gemini-cli --acp` (needs Node.js) |
| **Custom agent** | your command | your arguments |

Grok Build is the new name for the Cursor agent command line. Install
`cursor-agent` or `grok`, then sign in from a terminal with that agent's own
login command (`cursor-agent login` or `grok login`). The IDE never asks for
or stores a Cursor, Grok, ChatGPT, Google or Claude account password or token.
If the agent says sign-in is needed, sign in from a terminal, then press
**Restart**.

Claude Agent is not Claude Code, and the IDE does not offer Claude.ai login.
If you saved an Anthropic API key for Claude Agent, it is passed only to that
process as `ANTHROPIC_API_KEY`.

If the command is missing, the chat panel says so and what to install. The IDE
never installs anything. The first time a command uses `npx`, the panel says
that npx downloads a program and asks before running it.

On Windows, `npx` and similar commands are `.cmd` files. The IDE looks them up
on PATH with PATHEXT and runs a `.cmd` file through `cmd.exe`.

The key box hides what you type. After a key is saved it is shown only as
**Saved**, and the IDE never displays it again. Leave the box empty to keep the
saved key. **Remove** deletes the provider and its key.

Press **OK** to save. **Cancel**, or closing the window, discards the changes.
**OK** and **Cancel** stay at the bottom of the window. If you fill in the
provider fields without pressing **Add**, **OK** still keeps that provider.

### Where keys are kept

Keys are never written to `settings.json`. Everything else about a provider
(name, kind, address, model) is saved there, with the chat tick-box choices and
whether the panel was open. An old `settings.json` without these fields still
loads.

- **Windows:** Windows Credential Manager.
- **Linux:** the desktop key store, through `secret-tool`.
- **Otherwise**, or if that store is not available: memory only. The settings
  window says so clearly: the key will be **forgotten when the IDE closes**.

### What is sent

Tick what to include with your question:

| Tick box | What goes with the question |
| --- | --- |
| **Current file** | The text in the current editor tab, including unsaved changes. Ticked at first. A long file is cut around the caret. |
| **Selection** | The selected text, with line numbers. |
| **Last error** | The last failed run, until a later run succeeds. |
| **Stacks** | The data, float and return stacks from the last snapshot, or from the pause if the debugger is paused. |
| **My words** | Words defined in a source file, not the built-in ones. |

A box is greyed out when there is nothing to send. The IDE remembers which
boxes you ticked. The first time you use each provider, one line in the chat
says where the ticked items will be sent. For Ollama on this PC it says that
nothing leaves the computer.

Enter sends; Shift+Enter starts a new line. While a reply is arriving, **Send**
becomes **Stop**. Fenced code in a reply is shown with the same Forth colours as
the editor. Each block has **Copy**, **Insert at caret** (one undo step; the
code is not run) and **Open in new tab**. After a reply, token counts are shown
when the provider reports them.

### Tools for API models

Claude and OpenAI-compatible models can ask the IDE to check their own Forth.
Coding agents already have their own tools, so the IDE does not offer these
tools to them.

| Tool | What it does |
| --- | --- |
| `find_word` | Looks up a word in the dictionary: stack effect, description and source location. |
| `read_current_file` | Returns the open tab's text, including unsaved changes, only while **Current file** is ticked. |
| `get_last_error` | Returns the last error, only while **Last error** is ticked. |
| `get_stacks` | Returns the stack snapshots, only while **Stacks** is ticked. |
| `run_forth` | Runs a piece of Forth and returns its output, errors and exit code. |

Each read is shown as a short line in the chat. Those tools only read, so they
do not ask first. If a tick box is off, the tool says so and does not return
that item.

`run_forth` never uses the IDE's live engine, so it does not change the stacks
or the dictionary. The IDE writes the code to a temporary file and runs the
`forth` command in a separate process, with the current file's folder as the
working folder so `INCLUDE` works. Standard input is closed. After 10 seconds
the whole process tree is stopped. At most 20,000 characters of output come
back, and the temporary file is deleted.

Before every run the chat shows the exact code with **Run** and **Don't run**.
There is no "always allow": Forth here can call .NET, so it can change files or
use the network. If you choose **Don't run**, the model is told the run was
refused and the chat continues.

The IDE checks the arguments and answers every tool call, including refused
and failed ones. It stops after 10 tool rounds and says so. **Stop** cancels a
waiting approval and a program that is running. If a model does not support
tools, the chat says so once and carries on as plain chat.

### Coding agents in the panel

Agents appear in the same provider picker. The panel shows the working folder,
which is the current file's folder. If the file has never been saved, the IDE
asks you to save it first. Ticked context is sent in the same way as for a
model.

The panel says that an agent can read files and run commands by its own rules,
and that the IDE only shows the questions the agent asks. Tool activity is
shown as short single lines.

When the agent asks to read a file, an open tab's unsaved text is returned.
When it asks to write a file, the panel shows the old and new text and waits
for **Accept** or **Reject**. Accepting updates the open tab as one undo step
and saves the file. Paths outside the working folder are refused, after
resolving `..` and links.

When the agent asks permission, the panel shows its options as buttons and
waits. It never answers for you. "Always allow" options are left out for now.
**Stop**, **New chat** and closing the panel all answer cancelled.

Agents can also change files directly. If an open file changes on disk and the
tab has no unsaved changes, the IDE reloads it and says so. If the tab has
unsaved changes, it asks whether to keep them or load the new version. Saving
from the IDE does not count as an outside change.

If the agent crashes, the panel shows a message and a **Restart** button.
Closing the chat or the IDE closes the agent and its child processes.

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
the same as a tooltip.

### Go to definition

Put the caret on a word and press **F12** (or right-click the word and choose
**Go to definition**, or **Ctrl+click** it) to jump to where it is defined, as in
Visual Studio. This works for colon definitions and for words made by `VARIABLE`,
`CONSTANT`, `VALUE`, `CREATE`, `DEFER` and the other defining words. The IDE looks in:

1. the file you are editing (if a word is defined twice, the definition in force
   at the caret wins);
2. the files it `INCLUDE`s or `REQUIRE`s, and the files those include, opening
   them in a new tab;
3. the dictionary: a word compiled from a file remembers the file and line, even
   if that file is not open;
4. the other open tabs.

Words built into Forth for .NET, such as `DUP` or `IF`, are written in C#, so
there is no Forth source to show: the status bar says so (press **F1** for help
on them instead). Words typed in the console have no file either.

**Ctrl+-** (or **Alt+Left**) goes back to where you were, and **Ctrl+Shift+-**
(or **Alt+Right**) goes forward again. These are also in the **Navigate** menu.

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
