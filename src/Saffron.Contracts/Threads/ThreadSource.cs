namespace Saffron.Contracts.Threads;

public abstract record ThreadSource;

public sealed record ScratchpadSource : ThreadSource;

/// <summary>Slice 2. The engine refuses it in slice 1; the fidelity fixtures use it.</summary>
public sealed record ProjectSource(string ProjectId) : ThreadSource;
