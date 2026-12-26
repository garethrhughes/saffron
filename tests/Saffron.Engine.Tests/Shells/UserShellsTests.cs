using System.Runtime.CompilerServices;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.Core.Shells;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Shells;

/// <summary>Feature 0045: the user's shells as tabs, their limits and how they end (AC-1, AC-2, AC-2a, AC-4, AC-5, AC-5a, AC-8, AC-21).</summary>
public sealed class UserShellsTests : IDisposable
{
    private readonly ShellWorld _world = new();

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    public void Dispose() => _world.Dispose();

    private static void MakeRepository(string folder) => Directory.CreateDirectory(Path.Combine(folder, ".git"));

    [Fact]
    public async Task A_shell_is_the_accounts_in_the_threads_folder_and_its_tab_is_there_when_it_is_opened()
    {
        ShellId shell = await _world.OpenAsync(ShellWorld.One);
        ShellStart start = _world.Host.Started.ShouldHaveSingleItem().Start;
        string folder = _world.FolderOf(ShellWorld.One);
        start.ShouldBe(new ShellStart("/bin/bash", folder, new FolderId(_world.Files.Read(folder)!.Device, _world.Files.Read(folder)!.Inode), ShellWorld.Size));
        ShellTabs tabs = await _world.TabsAsync(ShellWorld.One);
        tabs.Shells.ShouldBe([new ShellTab(shell, 1, "shown:one")]);
        tabs.EverOpened.ShouldBeTrue();
    }

    [Fact]
    public async Task Nothing_but_opening_starts_a_shell()
    {
        await _world.TabsAsync(ShellWorld.One);
        await _world.Shells.ReadRunningAsync(null, Stop);
        await _world.CloseAsync(new ShellId(1));
        _world.Shells.UseColours(new ShellColours(new int[16], 1, 2, 3));
        await _world.Shells.EndThreadAsync(ShellWorld.One);
        await _world.Shells.StopAsync();
        _world.Host.Started.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_size_is_kept_within_the_limits()
    {
        await _world.Shells.OpenAsync(new ShellOpenRequest(ShellWorld.One, new ShellSize(0, 100_000)), Stop);
        _world.Host.Started[0].Start.Size.ShouldBe(new ShellSize(ShellLimits.LeastColumns, ShellLimits.MostRows));
    }

    [Theory]
    [InlineData(null, ShellRefusal.NoShellInAccount)]
    [InlineData("", ShellRefusal.NoShellInAccount)]
    public async Task An_account_without_a_shell_gives_none(string? shell, ShellRefusal reason)
    {
        _world.Host.Account = shell is null ? null : new ShellAccount("/", shell);
        (await _world.RefusedAsync(ShellWorld.One)).ShouldBe(reason);
    }

    [Fact]
    public async Task What_the_host_refuses_is_handed_on_and_leaves_no_tab()
    {
        _world.Host.Refuses = ShellRefusal.ShellNotAllowed;
        (await _world.RefusedAsync(ShellWorld.One)).ShouldBe(ShellRefusal.ShellNotAllowed);
        ShellTabs tabs = await _world.TabsAsync(ShellWorld.One);
        tabs.Shells.ShouldBeEmpty();
        tabs.EverOpened.ShouldBeFalse();
    }

    [Fact]
    public async Task Where_there_are_no_shells_or_no_such_thread_it_says_so()
    {
        _world.Gone.Add(ShellWorld.Two);
        (await _world.RefusedAsync(ShellWorld.Two)).ShouldBe(ShellRefusal.ThreadNotFound);
        (await _world.Shells.ObserveAsync(ShellWorld.Two, Stop).AnyAsync(Stop)).ShouldBeFalse();
        _world.Host.IsSupported = false;
        _world.Shells.IsSupported.ShouldBeFalse();
        (await _world.RefusedAsync(ShellWorld.One)).ShouldBe(ShellRefusal.NotSupported);
    }

    [Fact]
    public async Task A_repository_in_the_folder_is_asked_about_and_here_opens_there()
    {
        MakeRepository(_world.FolderOf(ShellWorld.One));
        ShellFolderQuestion question = (await _world.TryOpenAsync(ShellWorld.One)).ShouldBeOfType<ShellFolderAsks>().Question;
        (question.Finding, question.Folder, question.OffersHome).ShouldBe((ShellFolderFinding.Repository, "shown:one", true));
        _world.Host.Started.ShouldBeEmpty();
        (await _world.TryOpenAsync(ShellWorld.One, new ShellFolderAnswer(question.Id, ShellFolderChoice.Here))).ShouldBeOfType<ShellOpened>();
        _world.Host.Started.ShouldHaveSingleItem().Start.Folder.ShouldBe(_world.FolderOf(ShellWorld.One));

        // Good once.
        (await _world.TryOpenAsync(ShellWorld.One, new ShellFolderAnswer(question.Id, ShellFolderChoice.Here))).ShouldBeOfType<ShellFolderAsks>();
    }

    [Fact]
    public async Task Home_opens_in_the_accounts_home_and_the_tab_says_so()
    {
        MakeRepository(_world.FolderOf(ShellWorld.One));
        string id = (await _world.TryOpenAsync(ShellWorld.One)).ShouldBeOfType<ShellFolderAsks>().Question.Id;
        await _world.TryOpenAsync(ShellWorld.One, new ShellFolderAnswer(id, ShellFolderChoice.Home));
        _world.Host.Started.ShouldHaveSingleItem().Start.Folder.ShouldBe(_world.Home);
        (await _world.TabsAsync(ShellWorld.One)).Shells.ShouldHaveSingleItem().InHomeFolder.ShouldBeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_home_that_cant_be_opened_is_told_from_the_threads_folder(bool isGone)
    {
        MakeRepository(_world.FolderOf(ShellWorld.One));
        string id = (await _world.TryOpenAsync(ShellWorld.One)).ShouldBeOfType<ShellFolderAsks>().Question.Id;
        if (isGone)
        {
            Directory.Delete(_world.Home);
        }
        else
        {
            _world.Host.Refuses = ShellRefusal.FolderGone;
        }

        (await _world.RefusedAsync(ShellWorld.One, new ShellFolderAnswer(id, ShellFolderChoice.Home))).ShouldBe(ShellRefusal.HomeGone);
    }

    [Theory]
    [InlineData("another repository")]
    [InlineData("another folder")]
    [InlineData("another question")]
    [InlineData("another thread")]
    public async Task An_answer_about_something_else_is_asked_again(string what)
    {
        string folder = _world.FolderOf(ShellWorld.One);
        MakeRepository(folder);
        MakeRepository(_world.FolderOf(ShellWorld.Two));
        string id = (await _world.TryOpenAsync(ShellWorld.One)).ShouldBeOfType<ShellFolderAsks>().Question.Id;
        switch (what)
        {
            case "another repository":
                _world.Files.Replace(Path.Combine(folder, ".git"));
                break;
            case "another folder":
                _world.Files.Replace(folder);
                break;
            case "another question":
                id = "x";
                break;
            default:
                await _world.TryOpenAsync(ShellWorld.Two);
                break;
        }

        ShellOpenResult result = await _world.TryOpenAsync(what == "another thread" ? ShellWorld.Two : ShellWorld.One, new ShellFolderAnswer(id, ShellFolderChoice.Here));
        result.ShouldBeOfType<ShellFolderAsks>().Question.Id.ShouldNotBe(id);
        _world.Host.Started.ShouldBeEmpty();
    }

    [Fact]
    public async Task Eight_tabs_are_the_most_in_a_thread_ended_ones_too_and_twenty_four_in_all()
    {
        ShellId first = await _world.OpenAsync(ShellWorld.One);
        for (int more = 1; more < ShellLimits.MostInThread; more++)
        {
            await _world.OpenAsync(ShellWorld.One);
        }

        _world.Terminals.Made[1].End(new ShellExit(ShellEndKind.Exited, 0));
        (await _world.RefusedAsync(ShellWorld.One)).ShouldBe(ShellRefusal.TooManyInThread);
        for (int more = ShellLimits.MostInThread; more < ShellLimits.MostInAll; more++)
        {
            await _world.OpenAsync(new ThreadId("t" + (more / ShellLimits.MostInThread)));
        }

        (await _world.RefusedAsync(ShellWorld.Two)).ShouldBe(ShellRefusal.TooManyInAll);
        await _world.CloseAsync(first);
        await _world.OpenAsync(ShellWorld.Two);
        _world.Host.Started.Count.ShouldBe(ShellLimits.MostInAll + 1);
    }

    [Fact]
    public async Task Shells_that_start_at_the_same_time_count_too()
    {
        using ManualResetEventSlim mayStart = new();
        using CountdownEvent starting = new(ShellLimits.MostInThread);
        _world.Host.Starting = () =>
        {
            starting.Signal();
            mayStart.Wait(Stop);
        };
        List<Task<ShellOpenResult>> opening = [.. Enumerable.Range(0, ShellLimits.MostInThread).Select(_ => _world.TryOpenAsync(ShellWorld.One))];
        await Task.Run(() => starting.Wait(Stop), Stop);
        (await _world.RefusedAsync(ShellWorld.One)).ShouldBe(ShellRefusal.TooManyInThread);
        mayStart.Set();
        await Task.WhenAll(opening);
        (await _world.TabsAsync(ShellWorld.One)).Shells.Select(tab => tab.Number).ShouldBe(Enumerable.Range(1, ShellLimits.MostInThread));
    }

    [Fact]
    public async Task A_number_isnt_given_twice()
    {
        await _world.OpenAsync(ShellWorld.One);
        ShellId second = await _world.OpenAsync(ShellWorld.One);
        await _world.CloseAsync(second);
        await _world.OpenAsync(ShellWorld.One);
        await _world.OpenAsync(ShellWorld.Two);
        (await _world.TabsAsync(ShellWorld.One)).Shells.Select(tab => tab.Number).ShouldBe([1, 3]);
        (await _world.TabsAsync(ShellWorld.Two)).Shells.ShouldHaveSingleItem().Number.ShouldBe(1);
    }

    [Fact]
    public async Task The_tab_says_when_and_how_it_ended_and_stays()
    {
        await _world.OpenAsync(ShellWorld.One);
        await using IAsyncEnumerator<ShellTabs> tabs = _world.Shells.ObserveAsync(ShellWorld.One, Stop).GetAsyncEnumerator(Stop);
        (await tabs.MoveNextAsync()).ShouldBeTrue();
        tabs.Current.Shells[0].IsRunning.ShouldBeTrue();
        DateTimeOffset ended = _world.Time.GetUtcNow();
        _world.Terminals.Made[0].End(new ShellExit(ShellEndKind.Signalled, 9));
        _world.Time.Advance(TimeSpan.FromMinutes(1));
        _world.Terminals.Made[0].Cut();
        await tabs.MoveNextAsync();
        ShellTab tab = (await _world.TabsAsync(ShellWorld.One)).Shells[0];
        tab.End.ShouldBe(new ShellEnd(ShellEndKind.Signalled, 9, ended));
        tab.ScrollbackCut.ShouldBeTrue();
        _world.Host.Started[0].HasEnded.ShouldBeFalse();
    }

    [Fact]
    public async Task A_shell_that_ended_as_it_began_says_so_in_its_tab()
    {
        _world.Terminals.Making = terminal => terminal.End(new ShellExit(ShellEndKind.Exited, 1));
        await _world.OpenAsync(ShellWorld.One);
        (await _world.TabsAsync(ShellWorld.One)).Shells[0].End!.Code.ShouldBe(1);
    }

    [Fact]
    public async Task A_terminal_that_failed_ends_its_session_and_keeps_its_tab()
    {
        await _world.OpenAsync(ShellWorld.One);
        _world.Terminals.Made[0].End(new ShellExit(ShellEndKind.TerminalFailed, null));
        await _world.Host.Started[0].Ending.WaitAsync(Stop);
        (await _world.TabsAsync(ShellWorld.One)).Shells[0].End!.Kind.ShouldBe(ShellEndKind.TerminalFailed);
    }

    [Fact]
    public async Task Closing_asks_when_a_program_runs_and_then_ends_it_before_its_terminal()
    {
        ShellId shell = await _world.OpenAsync(ShellWorld.One);
        _world.Host.Started[0].Programs = ["vim", "node", "vim", "a" + new string('b', 60), "make\u202E", "sleep"];
        ShellPrograms asked = (await _world.CloseAsync(shell)).ShouldBeOfType<ShellCloseAsks>().Programs;
        asked.Names.ShouldBe(["vim", "node", "a" + new string('b', ShellLimits.MostProgramCharacters - 1)]);
        asked.More.ShouldBe(2);
        _world.Host.Started[0].HasEnded.ShouldBeFalse();
        (await _world.TabsAsync(ShellWorld.One)).Shells.Count.ShouldBe(1);

        (await _world.CloseAsync(shell, endPrograms: true)).ShouldBeOfType<ShellClosed>().StillRunning.Any.ShouldBeFalse();
        _world.Terminals.Made[0].EndedFirst.ShouldBeTrue();
        _world.Host.Started[0].Graces.ShouldBe([UserShells.Grace]);
        ShellTabs left = await _world.TabsAsync(ShellWorld.One);
        left.Shells.ShouldBeEmpty();
        left.EverOpened.ShouldBeTrue();
        _world.Closed.ShouldBe([ShellWorld.One]);
        (await _world.CloseAsync(shell)).ShouldBeOfType<ShellClosed>();
    }

    [Fact]
    public async Task What_couldnt_be_ended_is_named_and_its_terminal_closed()
    {
        ShellId shell = await _world.OpenAsync(ShellWorld.One);
        _world.Host.Started[0].CantEnd = ["sudo", string.Empty];
        ShellPrograms left = (await _world.CloseAsync(shell)).ShouldBeOfType<ShellClosed>().StillRunning;
        left.Names.ShouldBe(["sudo"]);
        left.More.ShouldBe(1);
        _world.Terminals.Made[0].IsDisposed.ShouldBeTrue();
    }

    [Fact]
    public async Task What_runs_is_told_for_a_thread_and_for_all()
    {
        await _world.OpenAsync(ShellWorld.One);
        await _world.OpenAsync(ShellWorld.One);
        await _world.OpenAsync(ShellWorld.Two);
        _world.Host.Started[0].Programs = ["vim"];
        _world.Host.Started[2].Programs = ["top"];

        // Ended, with a job it left.
        _world.Terminals.Made[0].End(new ShellExit(ShellEndKind.Exited, 0));
        ShellsRunning one = await _world.Shells.ReadRunningAsync(ShellWorld.One, Stop);
        (one.Shells, one.Programs.Names.Single()).ShouldBe((1, "vim"));
        ShellsRunning all = await _world.Shells.ReadRunningAsync(null, Stop);
        all.Shells.ShouldBe(2);
        all.Programs.Names.ShouldBe(["vim", "top"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_threads_end_ends_its_shells_only_and_lets_none_start()
    {
        await _world.OpenAsync(ShellWorld.One);
        await _world.OpenAsync(ShellWorld.Two);
        _world.Host.Started[0].CantEnd = ["sudo"];
        (await _world.Shells.EndThreadAsync(ShellWorld.One)).Names.ShouldBe(["sudo"]);
        (_world.Host.Started[0].HasEnded, _world.Host.Started[1].HasEnded).ShouldBe((true, false));
        (await _world.RefusedAsync(ShellWorld.One)).ShouldBe(ShellRefusal.ThreadEnding);
        _world.Closed.ShouldBeEmpty();
        _world.Shells.AllowAgain(ShellWorld.One);
        await _world.OpenAsync(ShellWorld.One);
    }

    /// <summary>The window closes: every thread's shells are ended, what couldn't be is told, and none starts in the time that takes.</summary>
    [Fact]
    public async Task Closing_all_ends_every_shell_says_what_it_could_not_end_and_lets_none_start()
    {
        await _world.OpenAsync(ShellWorld.One);
        await _world.OpenAsync(ShellWorld.Two);
        _world.Host.Started[1].CantEnd = ["sudo"];
        (await _world.Shells.CloseAllAsync(Stop)).Names.ShouldBe(["sudo"]);
        _world.Host.Started.ShouldAllBe(shell => shell.HasEnded);
        (await _world.RefusedAsync(ShellWorld.One)).ShouldBe(ShellRefusal.SaffronClosing);
    }

    [Fact]
    public async Task An_end_that_fails_counts_as_something_that_still_runs()
    {
        await _world.OpenAsync(ShellWorld.One);
        _world.Host.Started[0].EndThrows = true;
        (await _world.Shells.EndThreadAsync(ShellWorld.One)).Any.ShouldBeTrue();
        (await _world.TabsAsync(ShellWorld.One)).Shells.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_shell_that_is_starting_as_its_thread_or_Saffron_ends_is_ended_too(bool isThread)
    {
        using ManualResetEventSlim mayStart = new();
        TaskCompletionSource starting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _world.Host.Starting = () =>
        {
            starting.TrySetResult();
            mayStart.Wait(Stop);
        };
        Task<ShellOpenResult> opening = _world.TryOpenAsync(ShellWorld.One);
        await starting.Task.WaitAsync(Stop);
        Task ending = isThread ? _world.Shells.EndThreadAsync(ShellWorld.One) : _world.Shells.StopAsync();
        (await _world.RefusedAsync(ShellWorld.One)).ShouldBe(isThread ? ShellRefusal.ThreadEnding : ShellRefusal.SaffronClosing);
        ending.IsCompleted.ShouldBeFalse();
        mayStart.Set();
        await Task.WhenAll(opening, ending);
        _world.Host.Started.ShouldHaveSingleItem().HasEnded.ShouldBeTrue();
    }

    /// <summary>The code review's Major 3: a folder on a network mount that is gone. Neither Saffron's window nor the thread waits for it for ever, and what comes of it at last is ended.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_start_that_hangs_holds_up_no_end_for_long(bool isThread)
    {
        using ManualResetEventSlim mayStart = new();
        TaskCompletionSource starting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _world.Host.Starting = () =>
        {
            starting.TrySetResult();
            mayStart.Wait(Stop);
        };
        Task<ShellOpenResult> opening = _world.TryOpenAsync(ShellWorld.One);
        await starting.Task.WaitAsync(Stop);
        Task<ShellPrograms> ending = End();
        _world.Time.Advance(UserShells.StartPatience - TimeSpan.FromTicks(1));
        ending.IsCompleted.ShouldBeFalse();
        _world.Time.Advance(TimeSpan.FromTicks(1));

        // Whatever comes yet would work in the thread's folder: that stays.
        ShellPrograms left = await ending.WaitAsync(Stop);
        (left.Any, left.HasStarting, left.Names.Count + left.More).ShouldBe((isThread, isThread, 0));
        (await End().WaitAsync(Stop)).Any.ShouldBe(isThread, "it isn't waited for again");
        if (isThread)
        {
            _world.Shells.Forget(ShellWorld.One);
        }

        mayStart.Set();
        await opening;
        await _world.Host.Started.ShouldHaveSingleItem().Ending.WaitAsync(Stop);

        Task<ShellPrograms> End() => isThread ? _world.Shells.EndThreadAsync(ShellWorld.One) : _world.Shells.CloseAllAsync(Stop);
    }

    /// <summary>The thread wasn't deleted after all: what was starting is a shell of it like any other.</summary>
    [Fact]
    public async Task A_start_that_was_given_up_counts_again_when_its_thread_stays()
    {
        using ManualResetEventSlim mayStart = new();
        TaskCompletionSource starting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _world.Host.Starting = () =>
        {
            starting.TrySetResult();
            mayStart.Wait(Stop);
        };
        Task<ShellOpenResult> opening = _world.TryOpenAsync(ShellWorld.One);
        await starting.Task.WaitAsync(Stop);
        Task<ShellPrograms> ending = _world.Shells.EndThreadAsync(ShellWorld.One);
        _world.Time.Advance(UserShells.StartPatience);
        await ending.WaitAsync(Stop);
        _world.Shells.AllowAgain(ShellWorld.One);
        mayStart.Set();
        await opening;

        (await _world.TabsAsync(ShellWorld.One)).Shells.ShouldHaveSingleItem();
        _world.Host.Started.ShouldHaveSingleItem().HasEnded.ShouldBeFalse();
    }

    [Fact]
    public async Task A_thread_that_is_gone_ends_its_streams()
    {
        await using IAsyncEnumerator<ShellTabs> tabs = _world.Shells.ObserveAsync(ShellWorld.One, Stop).GetAsyncEnumerator(Stop);
        await tabs.MoveNextAsync();
        _world.Gone.Add(ShellWorld.One);
        _world.Shells.Forget(ShellWorld.One);
        (await tabs.MoveNextAsync()).ShouldBeFalse();
        (await _world.RefusedAsync(ShellWorld.One)).ShouldBe(ShellRefusal.ThreadNotFound);
    }

    [Fact]
    public async Task A_removal_nobody_pressed_for_waits_for_the_shells_and_then_lets_none_start()
    {
        ShellId shell = await _world.OpenAsync(ShellWorld.One);
        _world.Shells.HoldForRemoval(ShellWorld.One).ShouldBeNull();
        await _world.CloseAsync(shell);
        using (_world.Shells.HoldForRemoval(ShellWorld.One).ShouldNotBeNull())
        {
            (await _world.RefusedAsync(ShellWorld.One)).ShouldBe(ShellRefusal.ThreadEnding);
            await _world.OpenAsync(ShellWorld.Two);
        }

        await _world.OpenAsync(ShellWorld.One);
    }

    [Fact]
    public async Task An_opening_that_was_cancelled_leaves_no_shell()
    {
        using CancellationTokenSource cancelled = new();
        _world.Host.Starting = cancelled.Cancel;
        await Should.ThrowAsync<OperationCanceledException>(_world.Shells.OpenAsync(new ShellOpenRequest(ShellWorld.One, ShellWorld.Size), cancelled.Token));
        _world.Host.Started.ShouldHaveSingleItem().HasEnded.ShouldBeTrue();
        (await _world.TabsAsync(ShellWorld.One)).Shells.ShouldBeEmpty();
    }

    /// <summary>E-1: a tab that closed doesn't take with it what is known to run on. The thread's end tries again, and says what stays.</summary>
    [Theory]
    [InlineData("a program that stays")]
    [InlineData("an end that failed")]
    [InlineData("the shell itself")]
    public async Task What_a_closed_tab_left_is_ended_again_with_the_thread(string which)
    {
        ShellId shell = await _world.OpenAsync(ShellWorld.One);
        FakeShellProcess process = _world.Host.Started[0];
        process.CantEnd = process.Programs = which == "a program that stays" ? ["sudo"] : which == "the shell itself" ? ["bash"] : [];
        process.EndThrows = which == "an end that failed";
        (await _world.CloseAsync(shell, endPrograms: true)).ShouldBeOfType<ShellClosed>().StillRunning.Any.ShouldBeTrue();

        (await _world.Shells.EndThreadAsync(ShellWorld.One)).Any.ShouldBeTrue();
        _world.Shells.AllowAgain(ShellWorld.One);
        (process.CantEnd, process.EndThrows) = ([], false);
        (await _world.Shells.EndThreadAsync(ShellWorld.One)).Any.ShouldBeFalse();
        int ends = process.Graces.Count;
        await _world.Shells.EndThreadAsync(ShellWorld.One);

        (ends, process.Graces.Count).ShouldBe((3, 3), "once nothing is left it is forgotten");
    }

    /// <summary>E-1, for the removal nobody pressed for: it only looks, and ends nothing.</summary>
    [Fact]
    public async Task A_removal_nobody_pressed_for_waits_for_what_a_closed_tab_left()
    {
        ShellId shell = await _world.OpenAsync(ShellWorld.One);
        FakeShellProcess process = _world.Host.Started[0];
        process.CantEnd = process.Programs = ["sudo"];
        process.Exit = new ShellExit(ShellEndKind.Exited, 0);
        await _world.CloseAsync(shell, endPrograms: true);

        _world.Shells.HoldForRemoval(ShellWorld.One).ShouldBeNull();
        (await _world.TryOpenAsync(ShellWorld.One)).ShouldBeOfType<ShellOpened>("a refused hold holds nothing");
        await _world.CloseAsync(new ShellId(2), endPrograms: true);
        process.Programs = [];
        process.Exit = null;
        _world.Shells.HoldForRemoval(ShellWorld.One).ShouldBeNull("the shell itself runs on");
        process.Exit = new ShellExit(ShellEndKind.Exited, 0);

        _world.Shells.HoldForRemoval(ShellWorld.One).ShouldNotBeNull().Dispose();
        process.Graces.Count.ShouldBe(1);
    }

    /// <summary>AC-8: what a closed tab left is known by its process alone; its text goes with the tab.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_terminal_of_a_closed_tab_is_let_go_whatever_was_left(bool closeThrows)
    {
        WeakReference terminal = await CloseLeavingAsync(closeThrows);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        terminal.IsAlive.ShouldBeFalse();
        (await _world.Shells.EndThreadAsync(ShellWorld.One)).Any.ShouldBeTrue("what it left is still known");
    }

    // A method of its own, so that no local of the test holds the terminal.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<WeakReference> CloseLeavingAsync(bool closeThrows)
    {
        ShellId shell = await _world.OpenAsync(ShellWorld.One);
        FakeShellProcess process = _world.Host.Started[0];
        process.CantEnd = process.Programs = ["sudo"];
        _world.Terminals.Made[0].CloseThrows = closeThrows;
        WeakReference terminal = new(_world.Terminals.Made[0]);
        await _world.CloseAsync(shell, endPrograms: true);
        _world.Terminals.Forget();
        return terminal;
    }

    /// <summary>AC-8: a thread whose folder nobody removes doesn't keep it either once its session is empty.</summary>
    [Theory]
    [InlineData("an open")]
    [InlineData("a close")]
    public async Task What_a_closed_tab_left_is_forgotten_once_it_is_over(string at)
    {
        ShellId shell = await _world.OpenAsync(ShellWorld.One);
        ShellId other = await _world.OpenAsync(ShellWorld.One);
        FakeShellProcess process = _world.Host.Started[0];
        process.CantEnd = process.Programs = ["sudo"];
        await _world.CloseAsync(shell, endPrograms: true);
        if (at == "an open")
        {
            // Nothing else is closed after it, and the start comes to nothing: only the open itself can have looked.
            await _world.CloseAsync(other);
            _world.Host.Refuses = ShellRefusal.StartFailed;
        }

        (process.Programs, process.Exit) = ([], new ShellExit(ShellEndKind.Exited, 0));
        if (at == "an open")
        {
            await _world.RefusedAsync(ShellWorld.One);
        }
        else
        {
            await _world.CloseAsync(other);
        }

        await _world.Shells.EndThreadAsync(ShellWorld.One);
        process.Graces.Count.ShouldBe(1);
    }

    /// <summary>The review's 5: an end that throws doesn't leave the terminal, its thread and its descriptors.</summary>
    [Fact]
    public async Task Its_terminal_is_closed_whatever_became_of_its_session()
    {
        ShellId shell = await _world.OpenAsync(ShellWorld.One);
        _world.Host.Started[0].EndThrows = true;

        ShellPrograms left = (await _world.CloseAsync(shell)).ShouldBeOfType<ShellClosed>().StillRunning;

        (left.Any, _world.Terminals.Made[0].IsDisposed).ShouldBe((true, true));
    }

    /// <summary>E-4: a terminal that can't be closed counts as something that still runs.</summary>
    [Fact]
    public async Task A_terminal_that_does_not_close_is_told()
    {
        ShellId shell = await _world.OpenAsync(ShellWorld.One);
        _world.Terminals.Made[0].CloseThrows = true;

        (await _world.CloseAsync(shell)).ShouldBeOfType<ShellClosed>().StillRunning.Any.ShouldBeTrue();

        (await _world.TabsAsync(ShellWorld.One)).Shells.ShouldBeEmpty();
        (await _world.Shells.EndThreadAsync(ShellWorld.One)).Any.ShouldBeFalse("its session is empty");
    }

    /// <summary>The review's 4: a removal that waited for a shell that was starting is told when none came of it, and only when no other is there.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_start_that_comes_to_nothing_is_the_last_shells_end_too(bool isAnotherOpen)
    {
        if (isAnotherOpen)
        {
            await _world.OpenAsync(ShellWorld.One);
        }

        _world.Host.Refuses = ShellRefusal.StartFailed;
        _world.Host.Starting = () => _world.Shells.HoldForRemoval(ShellWorld.One).ShouldBeNull();

        await _world.RefusedAsync(ShellWorld.One);

        _world.Closed.ShouldBe(isAnotherOpen ? [] : [ShellWorld.One]);
    }

    /// <summary>The review's 8: two changes at the same time, of which the one that knew fewer shells is done last.</summary>
    [Fact]
    public async Task The_scrollbacks_shares_are_those_of_the_shells_there_are()
    {
        ShellId first = await _world.OpenAsync(ShellWorld.One);
        ShellId second = await _world.OpenAsync(ShellWorld.One);
        _world.Shells.Resize(first, new ShellSize(ShellLimits.MostColumns, 24));
        _world.Shells.Resize(second, new ShellSize(ShellLimits.MostColumns, 24));
        FakeShellTerminal terminal = _world.Terminals.Made[0];
        Task<ShellId>? opening = null;
        terminal.Limiting = () =>
        {
            terminal.Limiting = null;

            // The one that closes has read that one shell is left, and before it says so two more open.
            opening = Task.Run(async () =>
            {
                await _world.OpenAsync(ShellWorld.Two);
                return await _world.OpenAsync(ShellWorld.Two);
            });
            opening.Wait(Stop);
        };

        await _world.CloseAsync(second);

        await opening.ShouldNotBeNull();
        terminal.ScrollbackLines.ShouldBe(UserShells.LinesFor(3, ShellLimits.MostColumns));
    }

    [Fact]
    public async Task Whether_an_agents_command_runs_there_is_on_the_tab()
    {
        string busy = _world.FolderOf(ShellWorld.One);
        await _world.OpenAsync(ShellWorld.One);
        await _world.OpenAsync(ShellWorld.Two);
        _world.IsBusy = folder => folder == busy;
        _world.Shells.LookAtFolders();
        (await _world.TabsAsync(ShellWorld.One)).Shells[0].AgentWorking.ShouldBeTrue();
        (await _world.TabsAsync(ShellWorld.Two)).Shells[0].AgentWorking.ShouldBeFalse();
        await _world.OpenAsync(ShellWorld.One);
        (await _world.TabsAsync(ShellWorld.One)).Shells[1].AgentWorking.ShouldBeTrue();
        _world.IsBusy = _ => false;
        _world.Shells.LookAtFolders();
        (await _world.TabsAsync(ShellWorld.One)).Shells.ShouldAllBe(tab => !tab.AgentWorking);
    }

    [Fact]
    public async Task All_scrollback_together_stays_within_its_limit()
    {
        ShellId first = await _world.OpenAsync(ShellWorld.One);
        _world.Terminals.Made[0].ScrollbackLines.ShouldBe(ShellLimits.ScrollbackLines);
        ShellId second = await _world.OpenAsync(ShellWorld.One);
        _world.Shells.Resize(first, new ShellSize(ShellLimits.MostColumns, 24));
        _world.Shells.Resize(second, new ShellSize(ShellLimits.MostColumns + 1, 24));
        await _world.OpenAsync(ShellWorld.One);
        _world.Terminals.Made.Select(made => made.ScrollbackLines).ShouldBe([7_394, 7_394, ShellLimits.ScrollbackLines]);
        _world.Terminals.Made.Sum(made => (long)made.ScrollbackLines * made.Columns * 24).ShouldBeLessThan(ShellLimits.ScrollbackBytes);
        await _world.CloseAsync(second);
        _world.Terminals.Made[0].ScrollbackLines.ShouldBe(ShellLimits.ScrollbackLines);
    }

    [Fact]
    public async Task The_themes_colours_reach_shells_opened_before_and_after()
    {
        await _world.OpenAsync(ShellWorld.One);
        ShellColours colours = new(new int[16], 1, 2, 3);
        _world.Shells.UseColours(colours);
        await _world.OpenAsync(ShellWorld.One);
        _world.Terminals.Made.ShouldAllBe(made => made.Colours == colours);
    }

    [Fact]
    public async Task What_the_user_does_goes_to_the_shell_it_was_done_in()
    {
        await _world.OpenAsync(ShellWorld.One);
        ShellId shell = await _world.OpenAsync(ShellWorld.One);
        ShellPoint point = new(1, 0, 0);
        IShellScreens screens = _world.Shells;
        await screens.ObserveAsync(shell, Stop).AnyAsync(Stop);
        await screens.ObserveSpokenAsync(shell, Stop).AnyAsync(Stop);
        Act(shell);
        (await screens.PasteAsync(shell, "x", Stop)).ShouldBeOfType<ShellPasted>();
        (await screens.ConfirmPasteAsync(shell, "q", Stop)).ShouldBeOfType<ShellPasted>();
        (await screens.ReadSelectionAsync(shell, 1, ShellTextFor.Clipboard, Stop))!.Text.ShouldBe("selected");
        _world.Terminals.Made[0].Told.ShouldBeEmpty();
        _world.Terminals.Made[1].Told.ShouldBe(
            ["frames", "speech", "focus", "key", "text", "mouse", "wheel", "scroll", "line", "end", "begin", "extend", "all", "clear", "paste", "confirm", "read"]);

        ShellId gone = new(99);
        Act(gone);
        screens.Resize(gone, ShellWorld.Size);
        (await screens.PasteAsync(gone, "x", Stop)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.Ended));
        (await screens.ConfirmPasteAsync(gone, "q", Stop)).ShouldBe(new ShellPasteRefused(ShellPasteRefusal.Ended));
        (await screens.ReadSelectionAsync(gone, 1, ShellTextFor.Clipboard, Stop)).ShouldBeNull();
        (await screens.ObserveAsync(gone, Stop).AnyAsync(Stop)).ShouldBeFalse();

        void Act(ShellId to)
        {
            screens.SetFocus(to, true);
            screens.SendKey(to, ShellKey.Of(ShellKeyName.Enter));
            screens.SendText(to, "x");
            screens.SendMouse(to, new ShellMouse(ShellMouseAction.Press, ShellMouseButton.Left, 0, 0, ShellModifiers.None));
            screens.SendWheel(to, 1, 0, 0, ShellModifiers.None);
            screens.ScrollBy(to, 1);
            screens.ScrollToLine(to, 1, 1);
            screens.ScrollToEnd(to);
            screens.BeginSelection(to, point, ShellSelectionUnit.Character);
            screens.ExtendSelection(to, point);
            screens.SelectAll(to);
            screens.ClearSelection(to);
        }
    }
}
