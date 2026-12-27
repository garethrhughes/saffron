using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

public sealed class StatusMarkTests
{
    // docs/design/WsStates.dc.html: ring 8, bar 8 by 2, dot 8, a 7px square turned 45 degrees (its box is its
    // diagonal, 9.9), tick and cross 12 with stroke 3.
    [Theory]
    [InlineData(StatusMarkKind.Waiting, 8, 8)]
    [InlineData(StatusMarkKind.Queued, 8, 2)]
    [InlineData(StatusMarkKind.Working, 8, 8)]
    [InlineData(StatusMarkKind.Connected, 8, 8)]
    [InlineData(StatusMarkKind.NeedsYou, 10, 10)]
    [InlineData(StatusMarkKind.Done, 12, 12)]
    [InlineData(StatusMarkKind.Stopped, 12, 12)]
    [InlineData(StatusMarkKind.StoppedByUser, 8, 8)]
    [InlineData(StatusMarkKind.None, 0, 0)]
    public void Each_mark_is_drawn_in_the_box_the_states_frame_gives_it(StatusMarkKind kind, double width, double height)
    {
        StatusMark.SizeOf(kind, Metrics.Marks.Glyph).ShouldBe(new Size(width, height));
    }

    [Fact]
    public void The_marks_values_are_the_frames()
    {
        Metrics.Marks.RingStroke.ShouldBe(1.5);
        Metrics.Marks.Diamond.ShouldBe(7);
        Metrics.Marks.GlyphStroke.ShouldBe(3);
        (Metrics.Marks.Diamond * Math.Sqrt(2)).ShouldBe(Metrics.SidePanel.DiamondBox, 0.2);
    }

    [Fact]
    public void A_thread_the_user_stopped_has_a_hollow_square_in_secondary_text()
    {
        // ManyThreads.dc.html, DQ-261: 8 px, a line of 1.5 and corners of 1, nothing inside.
        StatusMark mark = new() { Kind = StatusMarkKind.StoppedByUser };
        Border square = mark.Content.ShouldBeOfType<Border>();
        mark.Resources["Color.TextSecondary"] = Colors.Navy;

        (square.WidthRequest, square.HeightRequest, square.StrokeThickness).ShouldBe((8, 8, 1.5));
        square.StrokeShape.ShouldBeOfType<Microsoft.Maui.Controls.Shapes.RoundRectangle>().CornerRadius.ShouldBe(new CornerRadius(1));
        square.Stroke.ShouldBeAssignableTo<SolidColorBrush>()!.Color.ShouldBe(Colors.Navy);
        square.BackgroundColor.ShouldBeNull();
    }

    [Fact]
    public void A_cards_status_tick_is_the_frames_eleven_pixels()
    {
        StatusMark.SizeOf(StatusMarkKind.Done, Metrics.Providers.StatusTickSize).ShouldBe(new Size(11, 11));
    }
}

public sealed class RunSentencesTests
{
    private static readonly ProviderWords Words = new("Anthropic", "Claude token", "Claude Code", "2.1.332");

    public static TheoryData<RunErrorKind, string, bool> Errors => new()
    {
        { RunErrorKind.CredentialMissing, "Add your Claude token in Settings to start a thread.", true },
        { RunErrorKind.CredentialRejected, "Anthropic didn't accept your Claude token.", true },
        { RunErrorKind.SecretStoreUnavailable, "Saffron can't reach your keychain.", true },
        { RunErrorKind.RuntimeMissing, "Claude Code isn't installed, or isn't on your PATH.", true },
        { RunErrorKind.RuntimeIncompatible, "This version of Claude Code (2.1.332) doesn't behave the way Saffron expects. See Providers in Settings.", true },
        { RunErrorKind.ModelUnavailable, "This model isn't available on your plan.", false },
        { RunErrorKind.ProviderError, "The run stopped because of a provider error. Send a message to try again.", false },
        { RunErrorKind.ProcessExited, "The run stopped unexpectedly. Send a message to continue.", false },
        { RunErrorKind.TimedOut, "The run stopped responding.", false },
        { RunErrorKind.UsageLimit, "You've reached your plan's usage limit.", false },
        { RunErrorKind.RuntimeNotTrusted, "Saffron won't run Claude Code until it has been checked. See Providers in Settings.", true },
        { RunErrorKind.FolderUnsafe, "This thread's folder holds a file Saffron won't run Claude Code next to. Delete this thread, or start a new one.", false },
        { RunErrorKind.RuntimeManaged, "Claude Code has settings on this computer that Saffron can't check, such as ones an administrator put there, so Saffron won't run it. See Providers in Settings.", true },
        { RunErrorKind.WorkspaceMissing, "This thread's folder was moved or deleted.", false },
        { RunErrorKind.SandboxCheckoutGit, "Claude Code can't run commands in your own checkout with this version. Start a New worktree thread to run commands.", false },
        { RunErrorKind.AgentCopyUnreadable, "Saffron can't read this thread's copy of its agent. Start a new thread to run the agent.", false },
        { RunErrorKind.WorkflowCopyUnreadable, "Saffron can't read this thread's copy of its workflow. Start a new thread to run the workflow.", false },
    };

    [Fact]
    public void A_card_for_a_copy_that_cannot_be_read_does_not_lead_to_providers()
    {
        RunSentences.CardLeadsToProviders(RunErrorKind.AgentCopyUnreadable).ShouldBeFalse();
        RunSentences.CardLeadsToProviders(RunErrorKind.WorkflowCopyUnreadable).ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(Errors))]
    public void Each_kind_of_broken_run_has_its_sentence(RunErrorKind kind, string sentence, bool leadsToProviders)
    {
        RunSentences.ForError(kind, null, Words, TimeZoneInfo.Utc).ShouldBe(sentence);
        RunSentences.ErrorLeadsToProviders(kind).ShouldBe(leadsToProviders);
    }

    [Fact]
    public void A_command_whose_status_was_lost_is_never_said_not_to_have_run()
    {
        // Issue #58, infosec F-D: the command ran; its row says the same.
        RunSentences.ForError(RunErrorKind.RunStatusUnknown, null, Words, TimeZoneInfo.Utc)
            .ShouldBe("Saffron couldn't read how the workflow's command ended, so it doesn't count as passed. Retry runs it again.");
    }

    [Fact]
    public void Every_kind_has_a_sentence_of_its_own()
    {
        string[] sentences = [.. Enum.GetValues<RunErrorKind>().Select(kind => RunSentences.ForError(kind, null, Words, TimeZoneInfo.Utc))];

        sentences.ShouldNotContain("The run stopped.");
    }

    [Fact]
    public void The_reset_time_is_written_in_the_users_time_zone()
    {
        TimeZoneInfo plusTwo = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(2), "test", "test");

        RunSentences.ForError(RunErrorKind.UsageLimit, new DateTimeOffset(2026, 11, 30, 12, 30, 0, TimeSpan.Zero), Words, plusTwo)
            .ShouldBe("You've reached your plan's usage limit. It resets at 14:30.");
    }

    [Theory]
    [InlineData(0, "Runs now.")]
    [InlineData(1, "Runs now. One other thread is working.")]
    [InlineData(3, "Runs now. 3 other threads are working.")]
    public void The_line_under_the_composer_counts_the_other_working_threads(int others, string line)
    {
        RunSentences.RunsLine(others).ShouldBe(line);
    }

    [Theory]
    [InlineData("DataFolderInUse")]
    [InlineData("AlreadyRunning")]
    [InlineData("DataFolderLocked")]
    public void An_outcome_that_says_another_saffron_holds_the_data_says_so(string outcomeName)
    {
        RunSentences.ForStartupNamed(outcomeName).ShouldBe("Saffron is already running on this data. Use that window, or close it and start again.");
    }

    [Fact]
    public void An_outcome_this_build_has_never_heard_of_is_the_plain_start_up_error()
    {
        RunSentences.ForStartup((EngineStartOutcome)9999).ShouldBe("Saffron couldn't open its database.");
        RunSentences.ForStartupNamed("SomethingNew").ShouldBe("Saffron couldn't open its database.");
    }

    [Fact]
    public void A_sentence_written_before_any_card_arrived_names_no_vendor()
    {
        string sentence = RunSentences.ForError(RunErrorKind.CredentialRejected, null, ProviderWords.Unknown, TimeZoneInfo.Utc);

        sentence.ShouldBe("Your provider didn't accept your token.");
        RunSentences.ForStartup(EngineStartOutcome.StorageUnavailable).ShouldBe("Saffron couldn't open its database.");
    }
}

/// <summary>
/// "No CLAUDE_, CLI flag or model alias appears in a production project other than the adapter": the UI's
/// share of that guard. Names reach the UI as data on the provider's card.
/// </summary>
public sealed class NoVendorWordsGuardTests
{
    private static readonly string[] Words = ["Claude", "Anthropic", "claude", "anthropic", "sonnet", "opus", "haiku", "Bedrock"];

    private static readonly string UiDirectory = Saffron.Testing.RepositoryRoot.Combine("src", "Saffron.UI");

    [Fact]
    public void No_source_file_in_Saffron_UI_names_the_provider_its_token_its_program_or_a_model()
    {
        string[] files = [.. Directory.EnumerateFiles(UiDirectory, "*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".xaml", StringComparison.Ordinal))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))];
        files.Length.ShouldBeGreaterThan(30, "the guard found too few files to mean anything");

        string[] violations = [.. files.SelectMany(file => WithoutBlockComments(File.ReadAllText(file)).Split('\n')
            .Select((line, index) => (line, index))
            .Where(entry => Violates(entry.line))
            .Select(entry => $"{Path.GetRelativePath(UiDirectory, file)}:{entry.index + 1}: {entry.line.Trim()}"))];

        violations.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("string name = \"Claude token\";", true)]
    [InlineData("<Label Text=\"Anthropic\" />", true)]
    [InlineData("chip = \"sonnet\";", true)]
    [InlineData("/// The Bedrock card is not built (DQ-27).", false)]
    [InlineData("<!-- the Amazon Bedrock card -->", false)]
    [InlineData("string name = card.Name;", false)]
    public void The_guard_recognises_a_vendor_word_in_code_and_ignores_comments(string line, bool violates)
    {
        Violates(line).ShouldBe(violates);
    }

    // Block comments are blanked line for line, so the line numbers reported stay right.
    private static string WithoutBlockComments(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, @"<!--.*?-->|/\*.*?\*/", match => new string('\n', match.Value.Count(character => character == '\n')), System.Text.RegularExpressions.RegexOptions.Singleline);

    // A line that is a comment may name the frames' content; code and markup may not.
    private static bool Violates(string line)
    {
        string trimmed = line.TrimStart();
        if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("<!--", StringComparison.Ordinal) || trimmed.StartsWith("docs/", StringComparison.Ordinal))
        {
            return false;
        }

        int comment = trimmed.IndexOf("//", StringComparison.Ordinal);
        string code = comment >= 0 ? trimmed[..comment] : trimmed;
        return Words.Any(word => code.Contains(word, StringComparison.Ordinal));
    }
}
