using Saffron.Contracts.Sandbox;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// ADR 0059's settings list, on the Sandbox page since feature 0047's round D: the toolchain folders commands may read,
/// each with its refusal when the sandbox refuses it; remove, and add by path.
/// </summary>
public sealed class ToolchainFoldersTests
{
    private static ToolchainFoldersViewModel Make(IToolchainSettings settings) => new(settings, new TestDispatcher());

    [Fact]
    public async Task Opening_the_page_shows_each_folder_by_its_short_path_with_any_refusal()
    {
        FakeToolchains settings = new(
            new ToolchainFolderRow("/home/u/.dotnet", "~/.dotnet", null),
            new ToolchainFolderRow("/home/u/.ssh", "~/.ssh", "Refused: it is, or leads into, ~/.ssh, which commands never see."));
        ToolchainFoldersViewModel folders = Make(settings);

        await folders.RefreshAsync();

        folders.Folders.Select(row => (row.Shown, row.Refusal, row.HasRefusal)).ShouldBe(
        [
            ("~/.dotnet", string.Empty, false),
            ("~/.ssh", "Refused: it is, or leads into, ~/.ssh, which commands never see.", true),
        ]);
        folders.IsDetected.ShouldBeTrue();
    }

    [Fact]
    public async Task Remove_takes_the_folder_off_the_list()
    {
        FakeToolchains settings = new(new ToolchainFolderRow("/home/u/.dotnet", "~/.dotnet", null), new ToolchainFolderRow("/home/u/.asdf", "~/.asdf", null));
        ToolchainFoldersViewModel folders = Make(settings);
        await folders.RefreshAsync();

        await folders.Folders[0].RemoveCommand.ExecuteAsync(null);

        settings.Removed.ShouldBe(["/home/u/.dotnet"]);
        folders.Folders.Select(row => row.Shown).ShouldBe(["~/.asdf"]);
        folders.IsDetected.ShouldBeFalse();
    }

    [Fact]
    public async Task Add_adds_the_typed_path_and_clears_the_field()
    {
        FakeToolchains settings = new();
        ToolchainFoldersViewModel folders = Make(settings);
        folders.NewPath = "~/sdk";

        await folders.AddCommand.ExecuteAsync(null);

        settings.Added.ShouldBe(["~/sdk"]);
        folders.Folders.Select(row => row.Shown).ShouldBe(["~/sdk"]);
        (folders.NewPath, folders.HasProblem).ShouldBe((string.Empty, false));
    }

    [Fact]
    public async Task A_path_that_is_not_added_says_why_and_keeps_what_was_typed()
    {
        FakeToolchains settings = new() { Problem = "Type a full path, starting with / or ~/." };
        ToolchainFoldersViewModel folders = Make(settings);
        folders.NewPath = "sdk";

        await folders.AddCommand.ExecuteAsync(null);

        (folders.NewPath, folders.Problem, folders.HasProblem).ShouldBe(("sdk", "Type a full path, starting with / or ~/.", true));
    }

    [Fact]
    public async Task An_empty_field_adds_nothing()
    {
        FakeToolchains settings = new();
        ToolchainFoldersViewModel folders = Make(settings);

        await folders.AddCommand.ExecuteAsync(null);

        settings.Added.ShouldBeEmpty();
    }

    [Fact]
    public async Task With_no_folders_the_list_says_so()
    {
        ToolchainFoldersViewModel folders = Make(new FakeToolchains());

        await folders.RefreshAsync();

        (folders.IsEmpty, folders.EmptyText).ShouldBe((true, "No folders: commands find only the system's own tools."));
    }

    [Fact]
    public async Task Opening_the_sandbox_page_reads_the_list()
    {
        using Harness harness = new();
        FakeToolchains settings = new(new ToolchainFolderRow("/home/u/.dotnet", "~/.dotnet", null));
        ToolchainFoldersViewModel folders = new(settings, harness.Ui);
        SettingsViewModel page = new(harness.Providers, sandbox: new SandboxSettingsViewModel(null, folders));

        harness.Ui.Post(() => page.Select(SettingsViewModel.SandboxSection));
        await harness.Ui.Until(() => folders.Folders.Count > 0);

        (page.IsSandbox, page.IsBuilt, page.Sandbox!.HasRegistries).ShouldBe((true, true, false));
        folders.Folders.Select(row => row.Shown).ShouldBe(["~/.dotnet"]);
    }

    [Fact]
    public void The_sentence_says_keys_inside_a_listed_folder_are_hidden()
    {
        Make(new FakeToolchains()).Sentence.ShouldBe(
            "Agent commands and workflow checks can read these folders in your home folder, but never change them. Keys and credentials Saffron knows inside a listed folder stay hidden, and a folder that holds keys, Saffron's own files or a project is refused.");
    }

    [Fact]
    public async Task A_change_that_could_not_be_saved_says_so_and_keeps_the_list_shown()
    {
        using ScriptedToolchains settings = new();
        ToolchainFoldersViewModel folders = Make(settings);
        Task refresh = folders.RefreshAsync();
        await settings.AnswerAsync(new ToolchainList([new ToolchainFolderRow("/home/u/.dotnet", "~/.dotnet", null)], Detected: true));
        await refresh.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        folders.NewPath = "~/sdk";

        Task add = folders.AddCommand.ExecuteAsync(null);
        await settings.FailAsync(new IOException("disk full"));
        await add.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        (folders.Problem, folders.NewPath).ShouldBe(("Couldn't save the list.", "~/sdk"));
        folders.Folders.Select(row => row.Shown).ShouldBe(["~/.dotnet"]);
    }

    [Fact]
    public async Task A_list_that_could_not_be_read_says_so()
    {
        using ScriptedToolchains settings = new();
        ToolchainFoldersViewModel folders = Make(settings);

        Task refresh = folders.RefreshAsync();
        await settings.FailAsync(new IOException("locked"));
        await refresh.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        folders.Problem.ShouldBe("Couldn't read the list.");
    }

    [Fact]
    public async Task Only_the_latest_requests_answer_is_shown()
    {
        using ScriptedToolchains settings = new();
        ToolchainFoldersViewModel folders = Make(settings);
        // The view model asks from the thread pool, so two requests started together may reach the fake in either order: the second
        // starts only once the first has been asked, so call 0 is the first request's and call 1 the second's (issue #33).
        Task first = folders.RefreshAsync();
        await settings.AskedAsync(1);
        Task second = folders.RefreshAsync();
        await settings.AskedAsync(2);

        // The later request answers first; the earlier one's answer, arriving after it, is stale.
        await settings.AnswerAsync(new ToolchainList([new ToolchainFolderRow("/home/u/.asdf", "~/.asdf", null)], Detected: false), index: 1);
        await second.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await settings.AnswerAsync(new ToolchainList([new ToolchainFolderRow("/home/u/.dotnet", "~/.dotnet", null)], Detected: true), index: 0);
        await first.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        folders.Folders.Select(row => row.Shown).ShouldBe(["~/.asdf"]);
        folders.IsDetected.ShouldBeFalse();
    }

    /// <summary>Each call waits until the test answers it, by the order it was asked in.</summary>
    private sealed class ScriptedToolchains : IToolchainSettings, IDisposable
    {
        private readonly List<TaskCompletionSource<ToolchainList>> _asked = [];
        private readonly Lock _gate = new();
        private readonly SemaphoreSlim _calls = new(0);

        public void Dispose() => _calls.Dispose();

        public Task<ToolchainList> ReadAsync(CancellationToken cancellationToken) => Asked();

        public Task<ToolchainList> AddAsync(string path, CancellationToken cancellationToken) => Asked();

        public Task<ToolchainList> RemoveAsync(string path, CancellationToken cancellationToken) => Asked();

        /// <summary>Answers the call at <paramref name="index"/>, or the latest, once it has been asked.</summary>
        public async Task AnswerAsync(ToolchainList list, int? index = null) => (await CallAsync(index)).SetResult(list);

        public async Task FailAsync(Exception failure, int? index = null) => (await CallAsync(index)).SetException(failure);

        /// <summary>Waits until <paramref name="count"/> calls have been asked.</summary>
        public async Task AskedAsync(int count) => await CallAsync(count - 1);

        /// <remarks>
        /// Waits without blocking a test thread, and never past <see cref="TestDispatcher.Patience"/>: a blocking wait could starve the
        /// continuation it waits for under xunit's limited concurrency (issue #33).
        /// </remarks>
        private async Task<TaskCompletionSource<ToolchainList>> CallAsync(int? index)
        {
            int wanted = index ?? -1;
            while (true)
            {
                lock (_gate)
                {
                    if (wanted < 0 ? _asked.Count > 0 && !_asked[^1].Task.IsCompleted : wanted < _asked.Count)
                    {
                        return wanted < 0 ? _asked[^1] : _asked[wanted];
                    }
                }

                // A definite signal: the view model asks off the calling thread (ADR 0056).
                if (!await _calls.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken))
                {
                    throw new TimeoutException($"No call {(wanted < 0 ? "unanswered" : wanted.ToString(System.Globalization.CultureInfo.InvariantCulture))} was asked within {TestDispatcher.Patience}.");
                }
            }
        }

        private Task<ToolchainList> Asked()
        {
            TaskCompletionSource<ToolchainList> asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                _asked.Add(asked);
            }

            _calls.Release();
            return asked.Task;
        }
    }

    private sealed class FakeToolchains(params ToolchainFolderRow[] rows) : IToolchainSettings
    {
        private readonly List<ToolchainFolderRow> _rows = [.. rows];
        private bool _changed;

        public List<string> Added { get; } = [];

        public List<string> Removed { get; } = [];

        public string? Problem { get; init; }

        public Task<ToolchainList> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(List(null));

        public Task<ToolchainList> AddAsync(string path, CancellationToken cancellationToken)
        {
            Added.Add(path);
            if (Problem is not null)
            {
                return Task.FromResult(List(Problem));
            }

            _changed = true;
            _rows.Add(new ToolchainFolderRow(path, path, null));
            return Task.FromResult(List(null));
        }

        public Task<ToolchainList> RemoveAsync(string path, CancellationToken cancellationToken)
        {
            Removed.Add(path);
            _changed = true;
            _rows.RemoveAll(row => row.Path == path);
            return Task.FromResult(List(null));
        }

        private ToolchainList List(string? problem) => new([.. _rows], Detected: !_changed, problem);
    }
}
