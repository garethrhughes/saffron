using System.Globalization;
using Saffron.Contracts.Threads;
using Saffron.Core.Commands;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>Feature 0044: what a command's record says of its end, and how much of the command its tab is given.</summary>
public sealed class CommandRunsTests
{
    private static readonly KeptCommand Kept = new(CommandState.Stopped, ExitCode: null, "kept", BlobHash: null, Length: 4, Truncated: false, Tail: "kept");

    private static RunningCommand Running(bool began, string printed)
    {
        RunningCommand running = new() { Folder = began ? string.Empty : null };
        running.Output.Append(printed);
        return running;
    }

    // --- a call that closes (infosec, L-2)

    [Fact]
    public void What_was_kept_is_what_closes() => CommandRuns.AtClose(Kept, Running(began: true, "more"), ran: null, stopped: false).ShouldBeSameAs(Kept);

    [Theory]
    [InlineData(true, CommandState.Stopped)]
    [InlineData(false, CommandState.Unknown)]
    public void One_that_began_since_is_never_said_not_to_have_started(bool stopped, CommandState state)
    {
        KeptCommand closed = CommandRuns.AtClose(kept: null, Running(began: true, "abc"), ran: null, stopped).ShouldNotBeNull();

        (closed.State, closed.ExitCode, closed.Output, closed.Length, closed.Truncated).ShouldBe((state, null, string.Empty, 3, true));
        CommandRuns.AtClose(kept: null, Running(began: true, string.Empty), ran: null, stopped)!.Truncated.ShouldBeFalse();
    }

    [Fact]
    public void One_that_ended_since_keeps_its_exit_code()
    {
        CommandResult ran = new("abc", "abc", KeptTruncated: false, ExitCode: 3, TimedOut: false, Directory: null) { TotalCharacters = 3 };

        KeptCommand closed = CommandRuns.AtClose(kept: null, Running(began: true, "abc"), ran, stopped: true).ShouldNotBeNull();

        (closed.State, closed.ExitCode, closed.Length, closed.Truncated).ShouldBe((CommandState.Exited, 3, 3, true));
    }

    [Fact]
    public void One_that_never_began_leaves_nothing()
    {
        CommandRuns.AtClose(kept: null, Running(began: false, string.Empty), ran: null, stopped: true).ShouldBeNull();
        CommandRuns.AtClose(kept: null, running: null, ran: null, stopped: true).ShouldBeNull();
    }

    // --- where a command ran (feature 0045, AC-15a)

    [Theory]
    [InlineData("exited", "web", "web")]
    [InlineData("stopped", "", "")]
    [InlineData("exited", null, null)]
    [InlineData("not_started", "web", null)]
    [InlineData(null, "web", null)]
    public void Only_a_command_that_ran_has_a_folder_to_run_again_in(string? ended, string? folder, string? ranIn) =>
        CommandRuns.RanIn(new ToolResultPayload("c1", "failed", 0, null, false, 0) { Ended = ended, Folder = folder }).ShouldBe(ranIn);

    // --- the command as it is shown (infosec, L-6)

    [Theory]
    [InlineData("x", 65_536, 65_536, 0)]
    [InlineData("x", 65_537, 65_536, 1)]
    [InlineData("\u202e", 8_192, 65_536, 0)]
    [InlineData("\u202e", 10_000, 65_536, 1_808)]
    [InlineData("\u200b\u202ey", 10_000, 65_535, 18_435)]
    [InlineData("\U0001F600", 40_000, 65_536, 14_464)]
    public void A_long_command_is_cut_between_whole_characters_and_says_how_much_was_left(string repeated, int times, int drawn, int left)
    {
        string command = string.Concat(Enumerable.Repeat(repeated, times));

        string shown = CommandRuns.Asked(input: null, command, CommandActor.Assistant, actorName: null).Text;

        string marker = left == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"…{left:N0} more characters");
        shown.ShouldEndWith(marker);
        string body = shown[..^marker.Length];
        body.Length.ShouldBe(drawn);
        Core.Permissions.CommandRules.ForDisplay(command[..^left]).ShouldBe(body);
    }

    [Fact]
    public void A_pair_is_not_cut_in_half()
    {
        string shown = CommandRuns.Asked(input: null, "a" + string.Concat(Enumerable.Repeat("\U0001F600", 40_000)), CommandActor.Assistant, actorName: null).Text;

        shown.ShouldNotContain("\\u{");
        shown.IndexOf('…', StringComparison.Ordinal).ShouldBe(65_535);
        shown.ShouldEndWith("…14,466 more characters");
    }
}
