namespace Saffron.Mcp;

/// <summary>A request nobody asked for, or one that was written already. Nothing was written.</summary>
internal sealed class NotExpectedException() : Exception("A request is sent once.");
