using Saffron.Contracts.Shells;
using Saffron.UI.Terminal;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>The words about the user's own shell (feature 0045): one for every reason the engine can give.</summary>
public sealed class ShellSentencesTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 26, 14, 32, 0, TimeSpan.Zero);

    private static void EachHasItsOwn<T>(Func<T, string> sentence)
        where T : struct, Enum
    {
        string[] all = [.. Enum.GetValues<T>().Select(sentence)];
        all.ShouldAllBe(text => text.EndsWith('.') || text.EndsWith('?'));
        all.ShouldBeUnique();
    }

    [Fact]
    public void Every_refusal_has_a_sentence_of_its_own()
    {
        EachHasItsOwn<ShellRefusal>(ShellSentences.Refused);
        EachHasItsOwn<ShellFolderFinding>(ShellSentences.FolderText);
        EachHasItsOwn<ShellEndKind>(kind => ShellSentences.Ended(new ShellEnd(kind, 1, At), TimeZoneInfo.Utc));
        EachHasItsOwn<RunAgainRefusal>(reason => ShellSentences.Refused(new RunAgainRefused(reason)));
        Enum.GetValues<ShellPasteRefusal>().Where(reason => ShellSentences.Refused(reason).Length == 0).ShouldBe([ShellPasteRefusal.Empty]);
    }

    [Fact]
    public void A_command_that_got_no_shell_says_why_there_was_none() =>
        ShellSentences.Refused(new RunAgainRefused(RunAgainRefusal.NoShell, "ls", ShellRefusal.TooManyInThread)).ShouldBe("A thread has at most 8 shells. Close one first.");

    [Fact]
    public void The_question_about_a_repository_is_the_briefs() =>
        ShellSentences.FolderText(ShellFolderFinding.Repository).ShouldBe(
            "An agent may have made the git repository in this folder. Your shell's prompt can run programs that its settings name, as you. Open the shell here?");

    [Theory]
    [InlineData(ShellEndKind.Exited, 1, "Ended with code 1 at 14:32.")]
    [InlineData(ShellEndKind.Signalled, 9, "Ended by signal 9 at 14:32.")]
    [InlineData(ShellEndKind.Unknown, null, "Ended at 14:32. Saffron couldn't tell how.")]
    public void An_ended_shell_says_when_and_how(ShellEndKind kind, int? code, string sentence) =>
        ShellSentences.Ended(new ShellEnd(kind, code, At), TimeZoneInfo.Utc).ShouldBe(sentence);

    [Theory]
    [InlineData(new[] { "vim" }, 0, "vim is running in it, and will be ended.")]
    [InlineData(new[] { "vim", "top" }, 0, "vim and top are running in it, and will be ended.")]
    [InlineData(new[] { "vim", "top" }, 2, "vim, top and 2 more are running in it, and will be ended.")]
    [InlineData(new string[0], 1, "1 program is running in it, and will be ended.")]
    public void Programs_are_named_before_they_are_ended(string[] names, int more, string sentence) =>
        ShellSentences.CloseText(new ShellPrograms(names, more)).ShouldBe(sentence);

    [Fact]
    public void What_can_not_be_ended_is_said_and_so_is_the_folder_that_was_kept()
    {
        ShellPrograms sudo = new(["sudo"], 0);

        ShellSentences.StillRunning(sudo).ShouldBe("sudo is running still: Saffron isn't allowed to end it. The terminal is closed.");
        ShellSentences.KeptFolder(sudo).ShouldBe("sudo is running still: Saffron isn't allowed to end it. The terminal is closed. The thread's folder is kept for now. Saffron removes it when it next starts.");
        ShellSentences.KeptFolder(ShellPrograms.None).ShouldBeEmpty();
    }

    /// <summary>What hung isn't known to run, and Saffron ends it if it comes.</summary>
    [Fact]
    public void A_shell_that_did_not_start_in_time_has_its_own_words()
    {
        ShellPrograms starting = ShellPrograms.None with { HasStarting = true };
        const string late = "A shell of this thread didn't start in time. Saffron ends it if it still does.";

        ShellSentences.StillRunning(starting).ShouldBe(late);
        ShellSentences.KeptFolder(starting).ShouldBe(late + " The thread's folder is kept for now. Saffron removes it when it next starts.");
        ShellSentences.StillRunning(new ShellPrograms(["sudo"], 0) { HasStarting = true }).ShouldBe("sudo is running still: Saffron isn't allowed to end it. The terminal is closed. " + late);
    }

    [Fact]
    public void Each_reason_to_show_a_command_first_is_said()
    {
        ShellSentences.Reasons(RunAgainReasons.None, "ls").ShouldBeEmpty();
        ShellSentences.Reasons(RunAgainReasons.SeveralLines | RunAgainReasons.HistoryExpansion, "echo hi!\nls").ShouldBe(["It has several lines.", "Your shell may replace ! with a command from its history."]);
        ShellSentences.Reasons(RunAgainReasons.HistoryExpansion, "^a^b").ShouldBe([ShellSentences.CaretHistory]);
        RunAgainReasons all = Enum.GetValues<RunAgainReasons>().Aggregate((one, other) => one | other);
        ShellSentences.Reasons(all, "ls").Count.ShouldBe(Enum.GetValues<RunAgainReasons>().Length - 1);
    }
}
