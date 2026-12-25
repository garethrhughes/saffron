namespace Saffron.Mcp;

/// <summary>A server asked for more instead of answering a call or a listing, which is sent once. Whether it did anything of it nobody can say.</summary>
internal sealed class AskedForMoreException() : Exception("The server asked for more instead of answering.");
