namespace Saffron.Testing;

/// <summary>
/// Feature 0023, AC-13: whether the tests run inside Saffron's own sandbox, which tells every command so in
/// <c>SAFFRON_SANDBOX</c> (ADR 0067). Read here once; a fixture that starts the real sandbox or the real git takes it as an
/// option and refuses with <see cref="Message"/>, so a test that needs the host and is not marked [HostOnly] says why it
/// failed (corrections log, 2026-12-14).
/// </summary>
public static class InSandbox
{
    /// <summary>What such a fixture throws.</summary>
    public const string Message = "This test needs [HostOnly]: it is running inside Saffron's sandbox.";

    /// <summary>True when the variable says the tests are in the sandbox.</summary>
    public static bool Now { get; } = Environment.GetEnvironmentVariable("SAFFRON_SANDBOX") == "1";

    /// <summary>Refuses a fixture that would start the real sandbox or git where it cannot work.</summary>
    public static void Refuse(bool inSandbox)
    {
        if (inSandbox)
        {
            throw new InvalidOperationException(Message);
        }
    }
}
