using Saffron.Contracts.Threads;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0038, AC-10: the transcript's row for a check of one of Saffron's own files.</summary>
public sealed class FileCheckRowTests
{
    private static ToolCallItem Item(ToolCallStatus status, FileCheckResult check, string? tail = null) =>
        new(1, "Check", ToolKind.File, ".saffron/workflows/release.yml", status, tail) { FileCheck = check };

    [Theory]
    [InlineData(FileCheckResult.Loads, "loads", "Color.Ok")]
    [InlineData(FileCheckResult.DoesNotLoad, "doesn't load", "Color.Warn")]
    public void A_finished_check_says_what_it_found_in_place_of_done(FileCheckResult check, string word, string colour)
    {
        ToolCallRow row = new(Item(ToolCallStatus.Running, FileCheckResult.None), GroupPosition.Only);
        row.StatusText.ShouldBe("running");
        List<string> drawnAsTheStatusChanged = [];
        row.PropertyChanged += (_, changed) =>
        {
            if (changed.PropertyName == nameof(ToolCallRow.Status))
            {
                drawnAsTheStatusChanged.Add(row.StatusText);
            }
        };

        row.Update(Item(ToolCallStatus.Succeeded, check));

        (row.StatusText, row.StatusColourRole, row.HasTail).ShouldBe((word, colour, false));
        row.AccessibleName.ShouldBe($"Check .saffron/workflows/release.yml, {word}");
        drawnAsTheStatusChanged.ShouldBe([word]);
        new ToolCallRow(Item(ToolCallStatus.Succeeded, check), GroupPosition.Only).StatusText.ShouldBe(word);
    }

    [Fact]
    public void A_check_with_no_answer_is_a_failed_call_that_says_why()
    {
        ToolCallRow row = new(Item(ToolCallStatus.Failed, FileCheckResult.None, "Nothing was checked."), GroupPosition.Only);

        (row.StatusText, row.StatusColourRole, row.TailText).ShouldBe(("failed", "Color.Danger", "Nothing was checked."));
    }

    /// <summary>
    /// The check's row beside a refused command's (issue #31), given the same long reason: only the command's opens, and only its name
    /// ever says that a reason is shown; only the check's word is of a file.
    /// </summary>
    [Theory]
    [InlineData("Check", ToolKind.File, ToolCallStatus.Refused, FileCheckResult.None, "refused", "why who what to do")]
    [InlineData("Check", ToolKind.File, ToolCallStatus.Succeeded, FileCheckResult.DoesNotLoad, "doesn't load", "")]
    [InlineData("run", ToolKind.Command, ToolCallStatus.Refused, FileCheckResult.None, "refused", "who\nwhat to do")]
    public void A_checks_row_and_a_refused_commands_keep_their_own_words(
        string tool, ToolKind kind, ToolCallStatus status, FileCheckResult check, string word, string drawn)
    {
        bool opens = kind == ToolKind.Command;
        ToolCallRow row = new(new ToolCallItem(1, tool, kind, "x", status, "why\nwho\nwhat to do") { FileCheck = check }, GroupPosition.Only);
        (row.StatusText, row.TailText, row.AccessibleName, row.CanOpen).ShouldBe((word, drawn, $"{tool} x, {word}", opens));

        row.ToggleCommand.CanExecute(null).ShouldBe(opens);
        row.ToggleCommand.Execute(null);

        (row.IsOpen, row.AccessibleName).ShouldBe((opens, $"{tool} x, {word}" + (opens ? ", reason shown" : string.Empty)));
        row.OutputRows.Rows.Select(line => line.Text).ShouldBe(opens ? ["why", "who", "what to do"] : []);
    }
}
