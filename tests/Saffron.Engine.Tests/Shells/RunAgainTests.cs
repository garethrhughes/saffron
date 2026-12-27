using Saffron.Contracts.Shells;
using Saffron.Core.Shells;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Shells;

/// <summary>Feature 0045, AC-15 to AC-16: which shell a command goes to, what is asked first, and that nothing is written otherwise. The tests of the prompt itself are the terminal's.</summary>
public sealed class RunAgainTests : IDisposable
{
    private static readonly ShellPlaced NotAtPrompt = new(ShellPlaceOutcome.NotAtPrompt, 0);

    private readonly ShellWorld _world = new();

    public void Dispose() => _world.Dispose();

    private void NothingWasWritten() => _world.Terminals.Made.ShouldAllBe(made => made.Texts.Count == 0);

    private FolderId IdOf(string folder) => new(_world.Files.Read(folder)!.Device, _world.Files.Read(folder)!.Inode);

    [Fact]
    public async Task A_command_goes_to_the_shell_shown_once_it_passes()
    {
        ShellId shown = await _world.OpenAsync(ShellWorld.One);
        (await _world.RunAgainAsync(shown)).ShouldBe(new RunAgainPlaced(shown));
        ShellPlacing[] placings = [.. _world.Terminals.Made.ShouldHaveSingleItem().Placings];
        placings.ShouldBe([new ShellPlacing(null, IdOf(_world.FolderOf(ShellWorld.One)), null), new ShellPlacing("npm test", IdOf(_world.FolderOf(ShellWorld.One)), null)]);
    }

    [Fact]
    public async Task A_shell_that_doesnt_pass_gives_way_to_a_new_one_in_the_commands_folder()
    {
        string below = Directory.CreateDirectory(Path.Combine(_world.FolderOf(ShellWorld.One), "web")).FullName;
        _world.Ran = new RanCommand("npm test", "web");
        ShellId shown = await _world.OpenAsync(ShellWorld.One);
        _world.Terminals.Made[0].Placed = NotAtPrompt;
        ShellId placed = (await _world.RunAgainAsync(shown)).ShouldBeOfType<RunAgainPlaced>().Shell;
        placed.ShouldNotBe(shown);
        _world.Host.Started[1].Start.Folder.ShouldBe(below);
        _world.Terminals.Made[0].Texts.ShouldBeEmpty();
        _world.Terminals.Made[1].Placings[0].ShouldBe(new ShellPlacing(null, IdOf(below), UserShells.LongestWaitForPrompt));
        _world.Terminals.Made[1].Texts.ShouldBe(["npm test"]);
    }

    [Fact]
    public async Task A_shell_of_another_thread_or_a_closed_one_isnt_used()
    {
        ShellId other = await _world.OpenAsync(ShellWorld.Two);
        (await _world.RunAgainAsync(other)).ShouldBeOfType<RunAgainPlaced>().Shell.ShouldNotBe(other);
        _world.Terminals.Made[0].Placings.ShouldBeEmpty();
        (await _world.RunAgainAsync(new ShellId(77))).ShouldBeOfType<RunAgainPlaced>();
    }

    [Theory]
    [InlineData(ShellPlaceOutcome.NotAtPrompt, RunAgainRefusal.NotAtPrompt)]
    [InlineData(ShellPlaceOutcome.NoBracketedPaste, RunAgainRefusal.NoBracketedPaste)]
    [InlineData(ShellPlaceOutcome.ShellNotKnown, RunAgainRefusal.ShellNotKnown)]
    public async Task When_a_new_shell_doesnt_pass_either_nothing_is_written_and_the_text_can_be_copied(ShellPlaceOutcome outcome, RunAgainRefusal reason)
    {
        _world.Terminals.NewPlaced = new ShellPlaced(outcome, 0);
        RunAgainRefused refused = (await _world.RunAgainAsync()).ShouldBeOfType<RunAgainRefused>();
        refused.ShouldBe(new RunAgainRefused(reason, "npm test", Opened: (await _world.TabsAsync(ShellWorld.One)).Shells.Single().Id));
        NothingWasWritten();
    }

    [Theory]
    [InlineData("/usr/bin/zsh")]
    [InlineData("/bin/sh")]
    public async Task A_shell_Saffron_doesnt_know_is_never_opened_for_it(string shell)
    {
        _world.Host.Account = _world.Host.Account! with { Shell = shell };
        (await _world.RunAgainAsync()).ShouldBe(new RunAgainRefused(RunAgainRefusal.ShellNotKnown, "npm test"));
        _world.Host.Started.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_command_that_never_ran_has_nothing_left_or_isnt_whole_is_refused()
    {
        _world.Ran = null;
        (await _world.RunAgainAsync()).ShouldBe(new RunAgainRefused(RunAgainRefusal.DidNotRun));
        _world.Ran = new RanCommand("\u200B\u0007", string.Empty);
        (await _world.RunAgainAsync()).ShouldBe(new RunAgainRefused(RunAgainRefusal.NothingLeft));
        _world.Ran = new RanCommand(null, string.Empty);
        (await _world.RunAgainAsync()).ShouldBe(new RunAgainRefused(RunAgainRefusal.TooLong));
        _world.Ran = new RanCommand(new string('a', ShellLimits.MostPasteCharacters + 1), string.Empty);
        (await _world.RunAgainAsync()).ShouldBe(new RunAgainRefused(RunAgainRefusal.TooLong));
        _world.Host.Started.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_folder_that_is_gone_is_said_and_nothing_is_opened()
    {
        _world.Ran = new RanCommand("npm test", "gone");
        (await _world.RunAgainAsync()).ShouldBe(new RunAgainRefused(RunAgainRefusal.CommandFolderGone, "npm test"));
        _world.Host.Started.ShouldBeEmpty();
    }

    [Fact]
    public async Task Why_no_shell_started_is_handed_on()
    {
        _world.Host.Refuses = ShellRefusal.ShellMissing;
        (await _world.RunAgainAsync()).ShouldBe(new RunAgainRefused(RunAgainRefusal.NoShell, "npm test", ShellRefusal.ShellMissing));
    }

    [Fact]
    public async Task A_new_shell_on_a_repository_is_asked_about_first_without_home()
    {
        Directory.CreateDirectory(Path.Combine(_world.FolderOf(ShellWorld.One), ".git"));
        ShellFolderQuestion question = (await _world.RunAgainAsync()).ShouldBeOfType<RunAgainAsksFolder>().Question;
        question.OffersHome.ShouldBeFalse();
        question = (await _world.RunAgainAsync(folder: new ShellFolderAnswer(question.Id, ShellFolderChoice.Home))).ShouldBeOfType<RunAgainAsksFolder>().Question;
        _world.Host.Started.ShouldBeEmpty();
        (await _world.RunAgainAsync(folder: new ShellFolderAnswer(question.Id, ShellFolderChoice.Here))).ShouldBeOfType<RunAgainPlaced>();
    }

    [Fact]
    public async Task A_text_with_a_reason_is_shown_first_and_yes_is_good_once_for_that_text_in_that_shell()
    {
        _world.Ran = new RanCommand("echo caf\u00E9\u200B!", string.Empty);
        ShellId shown = await _world.OpenAsync(ShellWorld.One);
        RunAgainAsksText asks = (await _world.RunAgainAsync(shown)).ShouldBeOfType<RunAgainAsksText>();
        (asks.Shell, asks.Drawn).ShouldBe((shown, "echo caf\u00E9\\u{00E9}!"));
        asks.Reasons.ShouldBe(RunAgainReasons.Cleaned | RunAgainReasons.NotAscii | RunAgainReasons.HistoryExpansion);
        asks.Codes.Select(code => asks.Drawn.Substring(code.Start, code.Length)).ShouldBe(["\\u{00E9}"]);
        NothingWasWritten();

        // Another shell is shown by now: yes was said of the first.
        ShellId other = await _world.OpenAsync(ShellWorld.One);
        (await _world.RunAgainAsync(other, asks.Id)).ShouldBe(new RunAgainPlaced(shown));
        _world.Terminals.Made[0].Texts.ShouldBe(["echo caf\u00E9!"]);
        (await _world.RunAgainAsync(shown, asks.Id)).ShouldBeOfType<RunAgainAsksText>();
    }

    [Fact]
    public async Task Yes_to_another_text_is_no_yes()
    {
        _world.Ran = new RanCommand("a!", string.Empty);
        ShellId shown = await _world.OpenAsync(ShellWorld.One);
        string id = (await _world.RunAgainAsync(shown)).ShouldBeOfType<RunAgainAsksText>().Id;
        _world.Ran = new RanCommand("b!", string.Empty);
        (await _world.RunAgainAsync(shown, id)).ShouldBeOfType<RunAgainAsksText>();
        NothingWasWritten();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_yes_a_shell_that_no_longer_passes_or_is_closed_gets_nothing_and_none_is_opened(bool isClosed)
    {
        _world.Ran = new RanCommand("a\nb", string.Empty);
        ShellId shown = await _world.OpenAsync(ShellWorld.One);
        string id = (await _world.RunAgainAsync(shown)).ShouldBeOfType<RunAgainAsksText>().Id;
        if (isClosed)
        {
            await _world.CloseAsync(shown);
        }
        else
        {
            _world.Terminals.Made[0].Placed = NotAtPrompt;
        }

        (await _world.RunAgainAsync(shown, id)).ShouldBe(new RunAgainRefused(RunAgainRefusal.NotAtPrompt, "a\nb"));
        _world.Host.Started.Count.ShouldBe(1);
    }
}
