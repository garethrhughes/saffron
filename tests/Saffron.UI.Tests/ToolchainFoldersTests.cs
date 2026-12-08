using Saffron.Contracts.Sandbox;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// ADR 0059's settings list, a placeholder until the designer answers (DQ-182): the toolchain folders commands may read,
/// each with its refusal when the sandbox refuses it; remove, and add by path.
/// </summary>
public sealed class ToolchainFoldersTests
{
    private static ToolchainFoldersViewModel Make(FakeToolchains settings) => new(settings, new TestDispatcher());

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
    public async Task Opening_settings_reads_the_list()
    {
        using Harness harness = new();
        FakeToolchains settings = new(new ToolchainFolderRow("/home/u/.dotnet", "~/.dotnet", null));
        SettingsViewModel page = new(harness.Providers, git: null, toolchains: new ToolchainFoldersViewModel(settings, harness.Ui));

        await page.RefreshAsync();

        page.HasToolchains.ShouldBeTrue();
        page.Toolchains!.Folders.Select(row => row.Shown).ShouldBe(["~/.dotnet"]);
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
