namespace Saffron.Mcp;

internal sealed class TooDeepException() : Exception("A message is nested past the limit.");
