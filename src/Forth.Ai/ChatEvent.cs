using Microsoft.Extensions.AI;

namespace Forth.Ai;

/// <summary>Something that happened while a reply was streaming.</summary>
public abstract record ChatEvent;

/// <summary>More text arrived from the model.</summary>
/// <param name="Text">The new fragment, not the whole reply so far.</param>
public sealed record ChatTextAdded(string Text) : ChatEvent;

/// <summary>The reply finished normally.</summary>
/// <param name="InputTokens">Prompt tokens, when the provider reported them.</param>
/// <param name="OutputTokens">Reply tokens, when the provider reported them.</param>
public sealed record ChatFinished(long? InputTokens, long? OutputTokens) : ChatEvent;

/// <summary>The reply did not complete. The message is safe to show; it never contains a key.</summary>
/// <param name="Message">A plain-English explanation.</param>
public sealed record ChatFailed(string Message) : ChatEvent;

/// <summary>The model asked to call tools. The IDE must answer every call.</summary>
/// <param name="Calls">The calls, in the order the model made them.</param>
public sealed record ChatToolCalls(IReadOnlyList<FunctionCallContent> Calls) : ChatEvent;
