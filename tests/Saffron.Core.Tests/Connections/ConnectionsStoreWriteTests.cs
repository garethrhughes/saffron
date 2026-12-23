using System.Runtime.Versioning;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Core.Connections;
using Saffron.Core.Diagnostics;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0040, AC-9 to AC-11: when and how the user's file is written, and that nothing else ever is.</summary>
[SupportedOSPlatform("linux")]
public sealed class ConnectionsStoreWriteTests : IDisposable
{
    private const string Good = "# mine\nconnections:\n  good:\n    command: good\n";
    private static readonly ConnectionDefinition New = new("new", "x", [], new Dictionary<string, ConnectionSwitch>(), [], []);

    private readonly string _home = Directory.CreateTempSubdirectory("saffron-connections-").FullName;
    private readonly List<string> _agentFolders = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Folder => Path.Combine(_home, AppIdentity.GlobalFolderName);

    private string FilePath => Path.Combine(Folder, ConnectionsFile.FileName);

    public void Dispose() => Directory.Delete(_home, recursive: true);

    private ConnectionsStore Store(Action? beforeMove = null) => new(new YamlDotNetReader(), _home, new AgentFolders(() => _agentFolders)) { BeforeMove = beforeMove };

    private async Task<ConnectionsStore> WrittenAsync(Action? beforeMove = null)
    {
        Directory.CreateDirectory(Folder);
        await File.WriteAllTextAsync(FilePath, Good, Token);
        return Store(beforeMove);
    }

    private static async Task<ConnectionsEdit> AddAsync(ConnectionsStore store) => await store.ChangeAsync((await store.ReadAsync(Token)).Version, "new", New, Token);

    /// <summary>What is in the folder: a file half written, or left behind, would be there.</summary>
    private string[] Files() => [.. Directory.EnumerateFileSystemEntries(Folder).Select(path => Path.GetFileName(path)!)];

    [Fact]
    public async Task A_change_is_written_for_the_user_alone_and_read_back()
    {
        ConnectionsStore store = await WrittenAsync();
        File.SetUnixFileMode(FilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        string before = (await store.ReadAsync(Token)).Version;

        (await AddAsync(store)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        (await File.ReadAllTextAsync(FilePath, Token)).ShouldBe(Good + "  \"new\":\n    command: \"x\"\n");
        File.GetUnixFileMode(FilePath).ShouldBe(PrivateFiles.FileMode);
        ConnectionsRead read = await store.ReadAsync(Token);
        read.Connections.Select(each => each.Id).ShouldBe(["good", "new"]);
        read.Version.ShouldNotBe(before);
        Files().ShouldBe([ConnectionsFile.FileName]);
    }

    [Fact]
    public async Task With_no_file_and_no_folder_both_are_made_for_the_user_alone()
    {
        (await AddAsync(Store())).Outcome.ShouldBe(ConnectionChangeOutcome.Done);

        File.GetUnixFileMode(Folder).ShouldBe(PrivateFiles.DirectoryMode);
        File.GetUnixFileMode(FilePath).ShouldBe(PrivateFiles.FileMode);
        (await Store().ReadAsync(Token)).Connections.ShouldHaveSingleItem().Id.ShouldBe("new");
    }

    [Fact]
    public async Task A_folder_that_is_there_keeps_its_own_mode()
    {
        ConnectionsStore store = await WrittenAsync();
        const UnixFileMode Mode = PrivateFiles.DirectoryMode | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
        File.SetUnixFileMode(Folder, Mode);

        await AddAsync(store);

        File.GetUnixFileMode(Folder).ShouldBe(Mode);
    }

    /// <summary>What the page showed is not what is there: also when the size and the time are the same, as the content is what counts.</summary>
    [Fact]
    public async Task A_file_changed_since_it_was_shown_is_not_written()
    {
        ConnectionsStore store = await WrittenAsync();
        string shown = (await store.ReadAsync(Token)).Version;
        DateTime written = File.GetLastWriteTimeUtc(FilePath);
        string other = Good.Replace("mine", "ours", StringComparison.Ordinal);
        await File.WriteAllTextAsync(FilePath, other, Token);
        File.SetLastWriteTimeUtc(FilePath, written);

        (await store.ChangeAsync(shown, "new", New, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FileChanged);

        (await File.ReadAllTextAsync(FilePath, Token)).ShouldBe(other);
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("deleted")]
    [InlineData("a link")]
    [InlineData("a project")]
    public async Task A_change_by_another_between_the_check_and_the_write_is_found(string what)
    {
        string elsewhere = Path.Combine(_home, "elsewhere.yml");
        await File.WriteAllTextAsync(elsewhere, Good, Token);
        ConnectionsStore store = await WrittenAsync(() =>
        {
            switch (what)
            {
                case "changed":
                    File.WriteAllText(FilePath, Good + "# more\n");
                    break;
                case "deleted":
                    File.Delete(FilePath);
                    break;
                case "a link":
                    File.Delete(FilePath);
                    File.CreateSymbolicLink(FilePath, elsewhere);
                    break;
                default:
                    _agentFolders.Add(_home);
                    break;
            }
        });

        ConnectionsEdit edit = await AddAsync(store);

        edit.Outcome.ShouldBe(what is "changed" or "deleted" ? ConnectionChangeOutcome.FileChanged : ConnectionChangeOutcome.FileHasProblem);
        (await File.ReadAllTextAsync(elsewhere, Token)).ShouldBe(Good);
        Files().ShouldBe(what == "deleted" ? [] : [ConnectionsFile.FileName]);
        File.Exists(FilePath).ShouldBe(what != "deleted");
    }

    /// <summary>One that appears where there was none is not written over.</summary>
    [Fact]
    public async Task A_file_that_appears_is_not_replaced()
    {
        ConnectionsStore store = Store(() => File.WriteAllText(FilePath, Good));

        (await AddAsync(store)).Outcome.ShouldBe(ConnectionChangeOutcome.FileChanged);

        (await File.ReadAllTextAsync(FilePath, Token)).ShouldBe(Good);
        Files().ShouldBe([ConnectionsFile.FileName]);
    }

    [Theory]
    [InlineData("file")]
    [InlineData("folder")]
    [InlineData("mistake")]
    [InlineData("project")]
    public async Task A_link_a_mistake_or_a_folder_agents_can_write_is_never_written(string what)
    {
        string elsewhere = Path.Combine(_home, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        string real = Path.Combine(elsewhere, ConnectionsFile.FileName);
        string text = what == "mistake" ? Good + "  bad:\n    command: ''\n" : Good;
        await File.WriteAllTextAsync(real, text, Token);
        if (what == "folder")
        {
            Directory.CreateSymbolicLink(Folder, elsewhere);
        }
        else
        {
            Directory.CreateDirectory(Folder);
            if (what == "file")
            {
                File.CreateSymbolicLink(FilePath, real);
            }
            else
            {
                File.Move(real, FilePath);
                real = FilePath;
            }
        }

        if (what == "project")
        {
            _agentFolders.Add(Folder);
        }

        ConnectionsEdit edit = await AddAsync(Store());

        edit.Outcome.ShouldBe(ConnectionChangeOutcome.FileHasProblem);
        edit.Reason.ShouldNotBeNullOrEmpty();
        (await File.ReadAllTextAsync(real, Token)).ShouldBe(text);
        Directory.EnumerateFiles(Path.GetDirectoryName(real)!).Count().ShouldBe(1);
    }

    [Fact]
    public async Task A_folder_that_cannot_be_written_is_said_and_nothing_is_left()
    {
        ConnectionsStore store = await WrittenAsync();
        File.SetUnixFileMode(Folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            ConnectionsEdit edit = await AddAsync(store);

            (edit.Outcome, edit.Text).ShouldBe((ConnectionChangeOutcome.NotWritten, null));
            edit.Reason.ShouldNotBeNullOrEmpty();
        }
        finally
        {
            File.SetUnixFileMode(Folder, PrivateFiles.DirectoryMode);
        }

        Files().ShouldBe([ConnectionsFile.FileName]);
    }

    /// <summary>Two presses at once: the second was decided on a file that is not there any more.</summary>
    [Fact]
    public async Task Of_two_changes_of_one_version_one_is_made()
    {
        ConnectionsStore store = await WrittenAsync();
        string version = (await store.ReadAsync(Token)).Version;

        ConnectionsEdit[] edits = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(index => Task.Run(() => store.ChangeAsync(version, "new" + index, New with { Id = "new" + index }, Token), Token)));

        edits.Count(edit => edit.Outcome == ConnectionChangeOutcome.Done).ShouldBe(1);
        edits.Count(edit => edit.Outcome == ConnectionChangeOutcome.FileChanged).ShouldBe(3);
        (await store.ReadAsync(Token)).Connections.Count.ShouldBe(2);
        Files().ShouldBe([ConnectionsFile.FileName]);
    }

    /// <summary>Also when there would be nothing to write: the page showed a file that is not there any more, and is told so.</summary>
    [Fact]
    public async Task A_change_of_another_version_is_refused_before_it_is_worked_out()
    {
        ConnectionsStore store = await WrittenAsync();
        ConnectionsRead shown = await store.ReadAsync(Token);
        await File.WriteAllTextAsync(FilePath, Good + "# more\n", Token);

        (await store.ChangeAsync(shown.Version, "good", shown.Connections[0], Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FileChanged);
        (await store.ChangeAsync(shown.Version, "Not A Name", New, Token)).Outcome.ShouldBe(ConnectionChangeOutcome.FileChanged);
    }

    /// <summary>The folder was looked at, and is a link by the time the new file is made in it: not a word is written where the link leads.</summary>
    [Fact]
    public async Task A_folder_that_becomes_a_link_is_not_written_through()
    {
        string elsewhere = Directory.CreateDirectory(Path.Combine(_home, "elsewhere")).FullName;
        await WrittenAsync();
        bool found = true;
        ConnectionsStore store = new(new YamlDotNetReader(), _home, new AgentFolders(() => []))
        {
            BeforeCreate = () =>
            {
                Directory.Move(Folder, Path.Combine(_home, "moved"));
                Directory.CreateSymbolicLink(Folder, elsewhere);
            },
            BeforeMove = () => found = false,
        };

        (await AddAsync(store)).Outcome.ShouldBe(ConnectionChangeOutcome.NotWritten);

        found.ShouldBeTrue("the file was written before the link was found");
        Directory.EnumerateFileSystemEntries(elsewhere).ShouldBeEmpty();
        (await File.ReadAllTextAsync(Path.Combine(_home, "moved", ConnectionsFile.FileName), Token)).ShouldBe(Good);
    }

    [Fact]
    public async Task A_change_says_which_content_it_left()
    {
        ConnectionsStore store = await WrittenAsync();

        ConnectionsEdit edit = await AddAsync(store);

        edit.Version.ShouldBe((await store.ReadAsync(Token)).Version);
        (await store.ChangeAsync("another", "x", null, Token)).Version.ShouldBeNull();
    }

    private const string Left = ".connections-0123456789abcdef0123456789abcdef";

    /// <summary>Saffron ended between making the new file and moving it: what it left is of that name exactly, and nothing else is touched.</summary>
    [Fact]
    public async Task What_a_crash_left_beside_the_file_is_cleared()
    {
        ConnectionsStore store = await WrittenAsync();
        string elsewhere = Path.Combine(_home, "elsewhere");
        await File.WriteAllTextAsync(elsewhere, "mine", Token);
        string[] others = [Left + "0", Left[..^1], ".connections-0123456789ABCDEF0123456789ABCDEF", ".connections-", ".connections-01234567-89ab-cdef-0123-456789abcdef", "connections-0123456789abcdef0123456789abcdef", ".connections.yml"];
        foreach (string name in others.Append(Left))
        {
            await File.WriteAllTextAsync(Path.Combine(Folder, name), "half", Token);
        }

        string link = Left[..^1] + "0";
        File.CreateSymbolicLink(Path.Combine(Folder, link), elsewhere);
        string folder = Left[..^1] + "1";
        Directory.CreateDirectory(Path.Combine(Folder, folder));

        store.ClearLeft().ShouldBe(1);

        Files().Order(StringComparer.Ordinal).ShouldBe(others.Append(ConnectionsFile.FileName).Append(link).Append(folder).Order(StringComparer.Ordinal));
        (await File.ReadAllTextAsync(elsewhere, Token)).ShouldBe("mine");
    }

    [Theory]
    [InlineData("a link")]
    [InlineData("a project")]
    [InlineData("not there")]
    public async Task Nothing_is_cleared_through_a_link_or_where_agents_write(string what)
    {
        string elsewhere = Directory.CreateDirectory(Path.Combine(_home, "elsewhere")).FullName;
        string left = Path.Combine(elsewhere, Left);
        if (what == "a link")
        {
            Directory.CreateSymbolicLink(Folder, elsewhere);
        }
        else if (what == "a project")
        {
            left = Path.Combine(Directory.CreateDirectory(Folder).FullName, Left);
            _agentFolders.Add(_home);
        }

        await File.WriteAllTextAsync(left, "half", Token);

        Store().ClearLeft().ShouldBe(0);

        File.Exists(left).ShouldBeTrue();
    }

    [Fact]
    public async Task What_has_nothing_to_change_is_not_written()
    {
        ConnectionsStore store = await WrittenAsync();
        ConnectionsRead read = await store.ReadAsync(Token);
        File.SetUnixFileMode(Folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            (await store.ChangeAsync(read.Version, "good", read.Connections[0], Token)).Outcome.ShouldBe(ConnectionChangeOutcome.Done);
        }
        finally
        {
            File.SetUnixFileMode(Folder, PrivateFiles.DirectoryMode);
        }
    }

    [Fact]
    public async Task With_no_home_folder_nothing_is_written()
    {
        ConnectionsStore none = new(new YamlDotNetReader(), homeDirectory: null, new AgentFolders(() => []));

        (await AddAsync(none)).Outcome.ShouldBe(ConnectionChangeOutcome.NotWritten);
    }
}
