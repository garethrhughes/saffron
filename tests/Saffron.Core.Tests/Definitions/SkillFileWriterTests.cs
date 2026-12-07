using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Core.Definitions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>
/// Infosec review of slice 3e, M-1 (b) and the info findings: a skill's file is written only where its folder really is,
/// checked on the open file and again after the move; a refused add takes away the folders it made; a temporary file that
/// cannot be removed is logged by its code only.
/// </summary>
public sealed class SkillFileWriterTests : IDisposable
{
    // The writer is given the skill's folder as resolved when it was checked: the temporary folder's real path.
    private readonly string _root = Saffron.Core.Diagnostics.FolderPaths.Resolved(Directory.CreateTempSubdirectory("saffron-skill-writer-").FullName)!;
    private readonly string _skill;
    private readonly string _outside;
    private readonly ListLogger _logger = new();

    public SkillFileWriterTests()
    {
        _skill = Path.Combine(_root, "skills", "caveman");
        _outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(Path.Combine(_skill, "d"));
        Directory.CreateDirectory(_outside);
        File.WriteAllText(Path.Combine(_skill, "d", "f.md"), "In the skill.\n");
        File.WriteAllText(Path.Combine(_outside, "f.md"), "Mine.\n");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        foreach (string folder in Directory.EnumerateDirectories(_root, "*", SearchOption.AllDirectories))
        {
            if (!OperatingSystem.IsWindows() && new DirectoryInfo(folder).LinkTarget is null)
            {
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        Directory.Delete(_root, recursive: true);
    }

    /// <summary>What a running command could do in the window: the folder moved aside and a link to the user's files put in its place.</summary>
    private void SwapForALink(string folder)
    {
        Directory.Move(folder, folder + "-old");
        Directory.CreateSymbolicLink(folder, _outside);
    }

    [Fact]
    public async Task A_replace_writes_the_bytes_in_place()
    {
        await SkillFileWriter.ReplaceAsync(_skill, Path.Combine(_skill, "d", "f.md"), Encoding.UTF8.GetBytes("New.\n"), _logger, Token);

        File.ReadAllText(Path.Combine(_skill, "d", "f.md")).ShouldBe("New.\n");
    }

    [Fact]
    public async Task A_folder_swapped_for_a_link_before_the_write_is_never_written_through()
    {
        SwapForALink(Path.Combine(_skill, "d"));

        await Should.ThrowAsync<IOException>(() => SkillFileWriter.ReplaceAsync(_skill, Path.Combine(_skill, "d", "f.md"), Encoding.UTF8.GetBytes("Overwritten.\n"), _logger, Token));

        File.ReadAllText(Path.Combine(_outside, "f.md")).ShouldBe("Mine.\n");
        Directory.EnumerateFileSystemEntries(_outside).Select(Path.GetFileName).ShouldBe(["f.md"]);
    }

    [Fact]
    public async Task A_folder_swapped_for_a_link_between_the_check_and_the_move_is_never_written_through()
    {
        string folder = Path.Combine(_skill, "d");

        await Should.ThrowAsync<IOException>(() => SkillFileWriter.ReplaceAsync(_skill, Path.Combine(folder, "f.md"), Encoding.UTF8.GetBytes("Overwritten.\n"), _logger, Token, window: () => SwapForALink(folder)));

        File.ReadAllText(Path.Combine(_outside, "f.md")).ShouldBe("Mine.\n");
        Directory.EnumerateFileSystemEntries(_outside).Select(Path.GetFileName).ShouldBe(["f.md"]);
    }

    [Fact]
    public async Task A_file_that_lands_outside_the_skill_after_the_move_is_removed()
    {
        string folder = Path.Combine(_skill, "d");

        // The worst case: the temporary file itself is carried out with the swap, so the move lands outside.
        await Should.ThrowAsync<IOException>(() => SkillFileWriter.AddEmptyAsync(_skill, "d/new.md", _logger, Token, window: () =>
        {
            string temporary = Directory.EnumerateFiles(folder, ".save-*").Single();
            SwapForALink(folder);
            File.Move(Path.Combine(folder + "-old", Path.GetFileName(temporary)), Path.Combine(_outside, Path.GetFileName(temporary)));
        }));

        Directory.EnumerateFileSystemEntries(_outside).Select(Path.GetFileName).ShouldBe(["f.md"]);
    }

    [Fact]
    public async Task An_add_makes_the_folders_on_its_way_and_an_empty_file()
    {
        await SkillFileWriter.AddEmptyAsync(_skill, "new1/new2/f.md", _logger, Token);

        File.ReadAllBytes(Path.Combine(_skill, "new1", "new2", "f.md")).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_refused_add_takes_away_the_folders_it_made_and_only_those()
    {
        await Should.ThrowAsync<IOException>(() => SkillFileWriter.AddEmptyAsync(_skill, "d/new1/new2/f.md", _logger, Token, window: () => throw new IOException("refused")));

        Directory.Exists(Path.Combine(_skill, "d", "new1")).ShouldBeFalse();
        File.Exists(Path.Combine(_skill, "d", "f.md")).ShouldBeTrue();
    }

    [Fact]
    public async Task A_link_on_the_way_of_an_add_is_refused()
    {
        Directory.CreateSymbolicLink(Path.Combine(_skill, "linked"), _outside);

        await Should.ThrowAsync<IOException>(() => SkillFileWriter.AddEmptyAsync(_skill, "linked/new.md", _logger, Token));

        Directory.EnumerateFileSystemEntries(_outside).Select(Path.GetFileName).ShouldBe(["f.md"]);
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    public async Task A_temporary_file_that_cannot_be_removed_is_logged_by_its_code_only()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Folder modes are set on Unix only.");
        string folder = Path.Combine(_skill, "d");

        Exception failure = await Should.ThrowAsync<Exception>(() => SkillFileWriter.ReplaceAsync(
            _skill, Path.Combine(folder, "f.md"), Encoding.UTF8.GetBytes("New.\n"), _logger, Token, window: () => File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute)));

        failure.ShouldBeAssignableTo<UnauthorizedAccessException>();
        _logger.Lines.ShouldHaveSingleItem().ShouldNotContain(_root);
    }

    private sealed class ListLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception) + (exception is null ? string.Empty : exception.ToString()));
    }
}
