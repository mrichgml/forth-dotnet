namespace Forth.Engine.Interop;

/// <summary>A word given a typed .NET signature with EXPORT, for C# callers of a saved assembly.</summary>
public sealed record Export(Word Word, string MethodName, Type[] Parameters, Type? Result);
