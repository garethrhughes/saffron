namespace Saffron.Mcp;

/// <summary>A server asked for more, or gave another result that isn't complete, instead of answering a request, which is sent once. Whether it did anything of it nobody can say.</summary>
internal sealed class AskedForMoreException() : Exception("The server asked for more instead of answering.");
