using Saffron.Contracts.Hosting;

namespace Saffron.UI.Commits;

/// <summary>
/// The warnings over the footer of the Commit panel (DQ-215, DQ-240, DQ-258), each in the words it was built with and in the designer's shorter ones of 2026-12-27, which
/// stand once infosec has confirmed them (<see cref="SecurityWords.Warnings"/>).
/// </summary>
public static class CommitWarnings
{
    public static string HooksRun => HooksRunIn(SecurityWords.Warnings);

    public static string HooksOrAttributes => HooksOrAttributesIn(SecurityWords.Warnings);

    public static string ProjectCommands => ProjectCommandsIn(SecurityWords.Warnings);

    public static string Actions => ActionsIn(SecurityWords.Warnings);

    public static string HooksRunIn(bool framesWords) => framesWords
        ? "Your git hooks run on this commit, outside the sandbox."
        : CommitSentences.HooksRunOutsideSandbox;

    public static string HooksOrAttributesIn(bool framesWords) => framesWords
        ? "A git hook or .gitattributes changed: what it holds runs at a later commit, outside the sandbox."
        : CommitSentences.TouchesHooksOrAttributes;

    public static string ProjectCommandsIn(bool framesWords) => framesWords
        ? $"{AppIdentity.ProjectFolderName}/commands.yml changed: it says what agents can be allowed to run for a whole thread."
        : CommitSentences.TouchesProjectCommands;

    public static string ActionsIn(bool framesWords) => framesWords
        ? "GitHub Actions files changed: once pushed, they run on GitHub with the repository's secrets."
        : CommitSentences.TouchesActions;
}
