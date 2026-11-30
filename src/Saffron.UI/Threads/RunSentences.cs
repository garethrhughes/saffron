using System.Globalization;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;

namespace Saffron.UI.Threads;

/// <summary>The names a sentence puts in. They come from the provider's card, never from this project.</summary>
/// <param name="Provider">The provider's name as its adapter writes it.</param>
/// <param name="Credential">What the provider's card calls its credential.</param>
/// <param name="Runtime">The program the provider needs on this machine.</param>
/// <param name="RuntimeVersion">That program's version, when it was found.</param>
public sealed record ProviderWords(string Provider, string Credential, string Runtime, string? RuntimeVersion)
{
    /// <summary>What a sentence says before any provider card has arrived.</summary>
    public static ProviderWords Unknown { get; } = new("Your provider", "token", "The agent runtime", null);
}

/// <summary>
/// Every sentence the UI writes about a run that broke or cannot start (feature brief 0001, sections 4.4 and
/// 5.3). The engine sends a kind; the words are here, as templates: no provider, credential or program is
/// named in this file.
/// </summary>
public static class RunSentences
{
    /// <summary>The line above a composer that cannot send, or null when nothing needs saying.</summary>
    public static string? ForBlock(SendBlock block, ProviderWords words) => block switch
    {
        SendBlock.CredentialMissing => $"Add your {words.Credential} in Settings to start a thread.",
        SendBlock.CredentialRejected => $"{words.Provider} didn't accept your {words.Credential}.",
        SendBlock.SecretStoreUnavailable => "Saffron can't reach your keychain.",
        SendBlock.SecretStoreLocked => "Your keychain is locked.",
        SendBlock.RuntimeMissing => $"{words.Runtime} isn't installed, or isn't on your PATH.",
        SendBlock.RuntimeNotTrusted => $"Saffron won't run {words.Runtime} until it has been checked. See Providers in Settings.",
        _ => null,
    };

    /// <summary>True when the way out of <paramref name="block"/> is on the Providers page.</summary>
    public static bool BlockLeadsToProviders(SendBlock block) => block is not (SendBlock.None or SendBlock.ThreadBusy);

    /// <summary>The sentence of an error row in a thread.</summary>
    public static string ForError(RunErrorKind kind, DateTimeOffset? retryAfter, ProviderWords words, TimeZoneInfo zone) => kind switch
    {
        RunErrorKind.CredentialMissing => $"Add your {words.Credential} in Settings to start a thread.",
        RunErrorKind.CredentialRejected => $"{words.Provider} didn't accept your {words.Credential}.",
        RunErrorKind.SecretStoreUnavailable => "Saffron can't reach your keychain.",
        RunErrorKind.RuntimeMissing => $"{words.Runtime} isn't installed, or isn't on your PATH.",
        RunErrorKind.RuntimeIncompatible => words.RuntimeVersion is { } version
            ? $"This version of {words.Runtime} ({version}) doesn't behave the way Saffron expects. See Providers in Settings."
            : $"This version of {words.Runtime} doesn't behave the way Saffron expects. See Providers in Settings.",
        RunErrorKind.UsageLimit => retryAfter is { } at
            ? $"You've reached your plan's usage limit. It resets at {TimeZoneInfo.ConvertTime(at, zone).ToString("HH:mm", CultureInfo.InvariantCulture)}. Send a message after that to continue."
            : "You've reached your plan's usage limit. Send a message later to continue.",
        RunErrorKind.ModelUnavailable => "This model isn't available on your plan.",
        RunErrorKind.ProviderError => "The run stopped because of a provider error. Send a message to try again.",
        RunErrorKind.TimedOut => "The run stopped responding.",
        RunErrorKind.ProcessExited => "The run stopped unexpectedly. Send a message to continue.",
        RunErrorKind.Interrupted => "The run was interrupted. Send a message to continue.",
        RunErrorKind.StorageFailed => "Saffron couldn't save this thread. Send a message to try again.",
        RunErrorKind.RuntimeNotTrusted => $"Saffron won't run {words.Runtime} until it has been checked. See Providers in Settings.",
        _ => "The run stopped.",
    };

    /// <summary>True when the error row offers a button to the Providers page.</summary>
    public static bool ErrorLeadsToProviders(RunErrorKind kind) => kind is RunErrorKind.CredentialMissing
        or RunErrorKind.CredentialRejected or RunErrorKind.SecretStoreUnavailable or RunErrorKind.RuntimeMissing or RunErrorKind.RuntimeIncompatible or RunErrorKind.RuntimeNotTrusted;

    /// <summary>The line under the new-thread composer.</summary>
    public static string RunsLine(int otherWorkingThreads) => otherWorkingThreads switch
    {
        <= 0 => "Runs now.",
        1 => "Runs now. One other thread is working.",
        _ => string.Create(CultureInfo.InvariantCulture, $"Runs now. {otherWorkingThreads} other threads are working."),
    };

    /// <summary>What the start-up error page says for an engine that did not start.</summary>
    public static string ForStartup(EngineStartOutcome outcome) => outcome switch
    {
        EngineStartOutcome.MigrationFailedAndRestored => "Saffron couldn't update its database, so it put the previous one back. No thread can start until this is fixed.",
        EngineStartOutcome.DatabaseNewerThanApp => "This database was written by a newer version of Saffron. Nothing in it was changed. Install the newer version to open it.",
        EngineStartOutcome.AlreadyRunning => "Saffron is already running with this data. Use the window that is already open, or close it first.",
        EngineStartOutcome.StorageUnavailable => CouldNotOpen,
        _ => ForStartupNamed(outcome.ToString()),
    };

    /// <summary>
    /// The sentence for an outcome this build has no case for, from its name. An outcome that says the data
    /// folder is held by another running Saffron gets its own sentence (PLACEHOLDER, no frame); anything
    /// else, known or not, is the plain "couldn't open". It is by name so that the UI needs no change when
    /// the engine adds that outcome.
    /// </summary>
    public static string ForStartupNamed(string outcomeName) => HeldByAnotherWords.Any(word => outcomeName.Contains(word, StringComparison.OrdinalIgnoreCase))
        ? "Saffron is already running on this data. Use that window, or close it and start again."
        : CouldNotOpen;

    private const string CouldNotOpen = "Saffron couldn't open its database.";

    private static readonly string[] HeldByAnotherWords = ["InUse", "Running", "Locked", "Held"];
}
