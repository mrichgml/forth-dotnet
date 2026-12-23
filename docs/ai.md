# AI chat support (library)

`Forth.Ai` is the UI-independent library the IDE uses for the AI chat panel.
It talks to models, stores keys and builds the context the panel sends.
Using the panel is described in [ide.md](ide.md#ai-chat).

## Providers

A provider is an `AiProvider`: id, name, kind (`Claude` or `OpenAiCompatible`),
base URL and model. The model name is always editable text. Presets:

| Preset | Kind | URL | Model |
| --- | --- | --- | --- |
| Claude | Claude | `https://api.anthropic.com` | `claude-opus-5-6` |
| OpenAI | OpenAI-compatible | `https://api.openai.com/v1` | empty, for the user to fill in |
| Ollama | OpenAI-compatible | `http://localhost:11434/v1` | empty; no key needed |
| Custom | OpenAI-compatible | empty | empty |

The URL must be `https`, except `http` for `localhost`, `127.0.0.1` and `::1`.
A key is never sent over plain HTTP to another machine.

Claude uses an API key only. The client sets `BaseUrl` itself so
`ANTHROPIC_BASE_URL` cannot redirect the key. There is no Claude.ai sign-in and
no reuse of Claude Code credentials.

Both kinds become a `Microsoft.Extensions.AI.IChatClient`.

## Conversation

`ChatSession.SendAsync` streams a reply as `ChatTextAdded`, then `ChatFinished`
(with token counts when the provider reports them), `ChatToolCalls`, or
`ChatFailed`.
Requests set `MaxOutputTokens` to 16000 and do not set temperature or `top_p`.
History is append-only and keeps the full messages the model returned. A
cancelled or failed turn is removed. A reply that hits the length limit or is
refused is reported as failed, not as complete; that finished model turn stays
in the history.

API models are offered the IDE tools in `ChatTools`. The session only declares
them. The IDE answers each call itself, after checking the arguments, so a
`run_forth` call can wait for the user. `ContinueWithToolResultsAsync` adds a
result for every call and asks the model to continue. If the provider rejects
tools, the session can turn them off and carry on as plain chat.

Coding agents use `AcpClient` instead of `ChatSession`. They already have their
own tools, so the IDE does not offer these tools to them.

## Context

`ChatContextBuilder` turns the ticked parts of a `ChatContext` into one labelled
block: file, selection with line numbers, last error, stacks, and the user's
words with stack effects. File text longer than 60,000 characters is cut to the
part around the caret.

The system prompt says the user is working in Forth for .NET (Forth 2012, 64-bit
cells), asks for stack comments and `forth` fences, and treats file context as
data. It includes short notes on .NET interop and `ATTEMPT ... ORELSE ... THEN`.

## Keys

`ISecretStore` can get, set and delete a key, and reports whether keys survive
closing the IDE. Names start with `Forth for .NET/ai/`.

- Windows: Credential Manager (`CredWriteW` and friends), generic credentials
  for the local machine.
- Linux: `secret-tool`. The key is sent on standard input, never as an argument.
- Otherwise, or if those fail: memory only, until the IDE closes.

Keys are never written to a plain file, to `settings.json`, or into an error
message.
