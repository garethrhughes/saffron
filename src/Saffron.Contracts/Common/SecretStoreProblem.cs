namespace Saffron.Contracts.Common;

/// <summary>Why the system keychain cannot be used. <see cref="None"/> means it can.</summary>
public enum SecretStoreProblem { None, NoSessionBus, NoProvider, LibraryMissing, Locked, NotSupportedOnThisPlatform, Failed }
