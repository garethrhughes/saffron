using Saffron.Contracts.Hosting;

namespace Saffron.UI.Shell;

/// <summary>What a start-up page says and offers (DQ-24 and "already running", frame Dialogs).</summary>
/// <param name="CopiesDetails">Offers Copy details: the error and the version, for a report.</param>
public sealed record StartupPage(string Title, string Sentence, bool CopiesDetails)
{
    private const string ReportSentence = "Your data hasn't been changed. Quit, and report the details.";

    private static readonly string[] HeldByAnotherWords = ["InUse", "Running", "Locked", "Held"];

    /// <summary>
    /// The page for an engine that did not start. "Data from a newer Saffron" names no version: the store records only
    /// its schema's version, not the app's (Download is not offered until the release page and update check exist).
    /// An outcome with no page of its own is read by its name, so a held data folder reads as already running.
    /// </summary>
    public static StartupPage For(EngineStartOutcome outcome) => outcome switch
    {
        EngineStartOutcome.MigrationFailedAndRestored => new("Saffron couldn't update its data", ReportSentence, CopiesDetails: true),
        EngineStartOutcome.DatabaseNewerThanApp => new("This data is from a newer Saffron", "Install a newer Saffron to open it.", CopiesDetails: false),
        EngineStartOutcome.AlreadyRunning => AlreadyOpen,

        // PLACEHOLDER (no frame): the store could not be opened at all.
        _ when !HeldByAnotherWords.Any(word => outcome.ToString().Contains(word, StringComparison.OrdinalIgnoreCase)) =>
            new("Saffron couldn't open its data", ReportSentence, CopiesDetails: true),
        _ => AlreadyOpen,
    };

    private static StartupPage AlreadyOpen { get; } = new("Saffron is already open", "Switch to the window that's open, or close it and try again.", CopiesDetails: false);
}
