using System.Collections.Immutable;
using System.Reflection;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.UI.Terminal;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>What the drawer is given of the user's own shells (feature 0045): frames that say what to draw again, and a fake that goes as the engine does.</summary>
public sealed class UserShellContractTests
{
    private static readonly ThreadId Thread = new("one");
    private static readonly ShellSize Size = new(20, 4);

    private readonly FakeUserShells _shells = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task<ShellId> OpenAsync(ThreadId? thread = null) =>
        (await _shells.OpenAsync(new ShellOpenRequest(thread ?? Thread, Size), Token)).ShouldBeOfType<ShellOpened>().Shell;

    private async Task<ShellFrame> FrameAsync(ShellId shell)
    {
        await foreach (ShellFrame frame in _shells.ObserveAsync(shell, Token))
        {
            return frame;
        }

        throw new InvalidOperationException("The shell is gone.");
    }

    private async Task<ShellTabs> TabsAsync()
    {
        await foreach (ShellTabs tabs in _shells.ObserveAsync(Thread, Token))
        {
            return tabs;
        }

        throw new InvalidOperationException("The thread is gone.");
    }

    private static int[] Changed(ShellFrame? drawn, ShellFrame now) => [.. Enumerable.Range(0, now.Size.Rows).Where(row => now.IsRowChanged(drawn, row))];

    [Fact]
    public async Task Only_the_rows_that_changed_are_drawn_again()
    {
        ShellId shell = await OpenAsync();
        _shells.Show(shell, "one", "two");
        ShellFrame drawn = await FrameAsync(shell);
        _shells.Show(shell, "one", "three");
        _shells.Show(shell, "one", "four");
        ShellFrame now = await FrameAsync(shell);

        Changed(null, now).ShouldBe([0, 1, 2, 3]);
        Changed(drawn, now).ShouldBe([1]);
        Changed(now, now).ShouldBeEmpty();
    }

    [Fact]
    public void Another_size_draws_every_row()
    {
        ShellFrame drawn = FakeUserShells.FrameOf(Size, "one");
        ShellFrame wider = drawn with { Size = Size with { Columns = 30 } };

        Changed(drawn, wider).ShouldBe([0, 1, 2, 3]);
    }

    [Fact]
    public void A_selection_changes_only_the_rows_whose_selected_part_does()
    {
        ShellFrame none = FakeUserShells.FrameOf(Size, "one", "two", "three") with { TopLine = 100, FirstLine = 0, EndLine = 104 };
        ShellFrame two = none with { Selection = new ShellSelection(1, none.PointAt(1, 0), none.PointAt(2, 1)) };
        ShellFrame three = none with { Selection = new ShellSelection(2, none.PointAt(1, 0), none.PointAt(3, 2)) };

        Enumerable.Range(0, 4).Select(two.SelectedCells).ShouldBe([(1, 20), (0, 2), null, null]);
        Changed(none, two).ShouldBe([0, 1]);
        Changed(two, three).ShouldBe([1, 2]);
    }

    [Fact]
    public void A_selection_that_ends_at_a_rows_start_takes_none_of_it()
    {
        ShellFrame frame = FakeUserShells.FrameOf(Size, "one", "two");
        ShellFrame selected = frame with { Selection = new ShellSelection(1, frame.PointAt(0, 0), frame.PointAt(0, 1)) };

        Enumerable.Range(0, 2).Select(selected.SelectedCells).ShouldBe([(0, 20), null]);
    }

    [Fact]
    public void A_character_that_is_not_plain_is_a_run_of_its_own()
    {
        FakeUserShells.RowOf("aé b").Runs.Select(run => (run.Column, run.Cells, run.Text)).ShouldBe([(0, 1, "a"), (1, 1, "é"), (2, 2, " b")]);
    }

    /// <summary>A record prints its members: nothing typed, printed, pasted or named may reach a log or an exception that way.</summary>
    [Fact]
    public void Nothing_of_a_shell_is_in_a_records_own_text()
    {
        const string secret = "hunter2";
        ShellFrame frame = FakeUserShells.FrameOf(Size, secret);
        object[] all =
        [
            frame, frame.Rows[0], frame.Rows[0].Runs[0], new ShellTab(new ShellId(1), 1, secret), new ShellTabs(Thread, [new ShellTab(new ShellId(1), 1, secret)], true),
            new ShellPrograms([secret], 0), new ShellsRunning(1, new ShellPrograms([secret], 0)), new ShellCloseAsks(new ShellPrograms([secret], 0)),
            new ShellClosed(new ShellPrograms([secret], 0)), new DeletionResult(new ShellPrograms([secret], 0)),
            new ShellFolderQuestion("q", ShellFolderFinding.Repository, secret, true), new ShellFolderAsks(new ShellFolderQuestion("q", ShellFolderFinding.Repository, secret, true)),
            new RunAgainAsksFolder(new ShellFolderQuestion("q", ShellFolderFinding.Repository, secret, false)), new RunAgainAsksText("q", secret, RunAgainReasons.NotAscii, new ShellId(1)),
            new RunAgainRefused(RunAgainRefusal.NotAtPrompt, secret), ShellKey.Of(secret), new ShellPasteAsks("q", secret), new ShellSelectionText(secret), new ShellSpoken(secret, 0, secret, false),
        ];

        foreach (object one in all)
        {
            (one.ToString() ?? string.Empty).ShouldNotContain(secret, Case.Insensitive, one.GetType().Name);
        }

        // Every type that carries a text is in the list, so that a new one is looked at; the two left out hold only an id Saffron made.
        string[] looked = [.. all.Select(one => one.GetType().Name)];
        typeof(ShellFrame).Assembly.GetTypes()
            .Where(type => type.Namespace == typeof(ShellFrame).Namespace && !type.IsEnum && !type.IsInterface && !type.IsAbstract)
            .Where(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Any(property => property.PropertyType == typeof(string)))
            .Select(type => type.Name).Except(looked).Order(StringComparer.Ordinal)
            .ShouldBe([nameof(RunAgainRequest), nameof(ShellFolderAnswer)]);
    }

    [Fact]
    public async Task Shells_are_numbered_in_their_thread_and_a_number_is_never_given_twice()
    {
        ShellId first = await OpenAsync();
        await OpenAsync();
        await OpenAsync(new ThreadId("other"));
        await _shells.CloseAsync(first, endPrograms: false, Token);
        await OpenAsync();

        (await TabsAsync()).Shells.Select(tab => ShellSentences.Tab(tab.Number)).ShouldBe(["Shell 2", "Shell 3"]);
    }

    [Fact]
    public async Task A_thread_has_eight_and_Saffron_twenty_four()
    {
        for (int index = 0; index < ShellLimits.MostInThread; index++)
        {
            await OpenAsync();
        }

        (await _shells.OpenAsync(new ShellOpenRequest(Thread, Size), Token)).ShouldBe(new ShellRefused(ShellRefusal.TooManyInThread));

        for (int index = ShellLimits.MostInThread; index < ShellLimits.MostInAll; index++)
        {
            await OpenAsync(new ThreadId($"other{index / ShellLimits.MostInThread}"));
        }

        (await _shells.OpenAsync(new ShellOpenRequest(new ThreadId("last"), Size), Token)).ShouldBe(new ShellRefused(ShellRefusal.TooManyInAll));
    }

    [Fact]
    public async Task A_shell_with_a_program_in_it_is_closed_only_after_a_yes()
    {
        ShellId shell = await OpenAsync();
        _shells.SetPrograms(shell, "vim");

        (await _shells.CloseAsync(shell, endPrograms: false, Token)).ShouldBeOfType<ShellCloseAsks>().Programs.Names.ShouldBe(["vim"]);
        (await TabsAsync()).Shells.Count.ShouldBe(1);
        (await _shells.CloseAsync(shell, endPrograms: true, Token)).ShouldBe(new ShellClosed(ShellPrograms.None));

        ShellTabs after = await TabsAsync();
        (after.Shells.Count, after.EverOpened).ShouldBe((0, true));
    }

    [Fact]
    public async Task What_the_user_does_is_kept_in_order_until_the_shell_has_ended()
    {
        ShellId shell = await OpenAsync();
        _shells.SendKey(shell, ShellKey.Of("l"));
        _shells.NextPasteAsks = true;
        ShellPasteAsks asked = (await _shells.PasteAsync(shell, "s\n", Token)).ShouldBeOfType<ShellPasteAsks>();
        await _shells.ConfirmPasteAsync(shell, asked.Id, Token);
        (await _shells.ConfirmPasteAsync(shell, asked.Id, Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.ProgramChanged));
        _shells.End(shell, ShellEndKind.Exited, 7);
        _shells.SendKey(shell, ShellKey.Of(ShellKeyName.Enter));

        _shells.Acts.ShouldBe([new FakeUserShells.KeySent(shell, ShellKey.Of("l")), new FakeUserShells.TextPasted(shell, "s\n", Confirmed: true)]);
        (await _shells.PasteAsync(shell, "x", Token)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.Ended));
        (await TabsAsync()).Shells.ShouldHaveSingleItem().End!.Code.ShouldBe(7);
    }

    [Fact]
    public async Task The_text_of_a_selection_is_given_only_while_it_is_the_one_drawn()
    {
        ShellId shell = await OpenAsync();
        _shells.Show(shell, "one", "two");
        ShellFrame frame = await FrameAsync(shell);
        _shells.BeginSelection(shell, frame.PointAt(3, 1), ShellSelectionUnit.Character);
        _shells.ExtendSelection(shell, frame.PointAt(0, 0));
        _shells.SetSelectionText(shell, "one\ntwo");
        ShellSelection drawn = (await FrameAsync(shell)).Selection!;

        (drawn.Start, drawn.End).ShouldBe((frame.PointAt(0, 0), frame.PointAt(3, 1)));
        (await _shells.ReadSelectionAsync(shell, drawn.Id, ShellTextFor.Message, Token))!.LineCount.ShouldBe(2);

        _shells.ClearSelection(shell);
        (await _shells.ReadSelectionAsync(shell, drawn.Id, ShellTextFor.Message, Token)).ShouldBeNull();
    }

    [Fact]
    public async Task A_closed_shells_streams_end()
    {
        ShellId shell = await OpenAsync();
        await using IAsyncEnumerator<ShellFrame> frames = _shells.ObserveAsync(shell, Token).GetAsyncEnumerator(Token);
        (await frames.MoveNextAsync()).ShouldBeTrue();

        await _shells.CloseAsync(shell, endPrograms: true, Token);

        (await frames.MoveNextAsync()).ShouldBeFalse();
    }

    [Fact]
    public void Rows_and_runs_can_not_be_changed_once_made()
    {
        typeof(ShellRow).GetProperties().ShouldAllBe(property => property.SetMethod == null);
        typeof(ShellRow).GetProperty(nameof(ShellRow.Runs))!.PropertyType.ShouldBe(typeof(ImmutableArray<ShellRun>));
        typeof(ShellFrame).GetProperty(nameof(ShellFrame.Rows))!.PropertyType.ShouldBe(typeof(ImmutableArray<ShellRow>));
    }
}
