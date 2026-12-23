using Saffron.Contracts.Hosting;
using Saffron.Core.Connections;
using Saffron.Core.Definitions;
using Saffron.Engine.Testing;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0039: where the file is read from, and that only it is.</summary>
public sealed class ConnectionsStoreTests : IDisposable
{
    private const string Good = "connections:\n  good:\n    command: good\n";

    private readonly string _home = Directory.CreateTempSubdirectory("saffron-connections-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Folder => Path.Combine(_home, AppIdentity.GlobalFolderName);

    private string FilePath => Path.Combine(Folder, ConnectionsFile.FileName);

    private readonly List<string> _agentFolders = [];

    private AgentFolders Agents => field ??= new AgentFolders(() => _agentFolders);

    private ConnectionsStore Store => new(new YamlDotNetReader(), _home, Agents);

    public void Dispose() => Directory.Delete(_home, recursive: true);

    [Fact]
    public async Task The_file_is_read_from_the_channels_folder_in_the_home_folder()
    {
        Directory.CreateDirectory(Folder);
        await File.WriteAllTextAsync(FilePath, Good, Token);

        (await Store.ReadAsync(Token)).Connections.ShouldHaveSingleItem().Id.ShouldBe("good");
    }

    [Fact]
    public async Task No_file_no_folder_and_no_home_are_no_connection_and_no_problem()
    {
        foreach (ConnectionsStore store in new[] { Store, new ConnectionsStore(new YamlDotNetReader(), homeDirectory: null, Agents) })
        {
            ConnectionsRead read = await store.ReadAsync(Token);
            (read.Connections.Count, read.Problems.Count).ShouldBe((0, 0));
        }

        Directory.CreateDirectory(Folder);
        (await Store.ReadAsync(Token)).Problems.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_linked_file_or_folder_is_a_problem_and_is_not_read()
    {
        string elsewhere = Path.Combine(_home, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        await File.WriteAllTextAsync(Path.Combine(elsewhere, ConnectionsFile.FileName), Good, Token);

        Directory.CreateSymbolicLink(Folder, elsewhere);
        ConnectionsRead linkedFolder = await Store.ReadAsync(Token);
        Directory.Delete(Folder);
        Directory.CreateDirectory(Folder);
        File.CreateSymbolicLink(FilePath, Path.Combine(elsewhere, ConnectionsFile.FileName));
        ConnectionsRead linkedFile = await Store.ReadAsync(Token);

        foreach (ConnectionsRead read in new[] { linkedFolder, linkedFile })
        {
            read.Connections.ShouldBeEmpty();
            read.Problems.ShouldHaveSingleItem().Id.ShouldBeNull();
        }
    }

    [Fact]
    public async Task A_file_that_is_too_large_or_not_utf8_is_a_problem()
    {
        Directory.CreateDirectory(Folder);
        await File.WriteAllBytesAsync(FilePath, [.. "connections: "u8, 0xFF], Token);
        (await Store.ReadAsync(Token)).Problems.ShouldHaveSingleItem();

        await File.WriteAllTextAsync(FilePath, Good + "#" + new string('x', ConnectionsFile.MaxBytes), Token);
        (await Store.ReadAsync(Token)).Problems.ShouldHaveSingleItem();
    }

    /// <summary>Each in a watch of its own, begun after the file was there, so only this change can be what it says.</summary>
    [Theory]
    [InlineData("written")]
    [InlineData("replaced")]
    [InlineData("deleted")]
    public async Task A_watch_says_when_the_file_changes(string how)
    {
        Directory.CreateDirectory(Folder);
        string other = Path.Combine(Folder, "other");
        await File.WriteAllTextAsync(FilePath, Good, Token);
        await File.WriteAllTextAsync(other, Good, Token);
        SemaphoreSlim changed = new(0);
        using IDisposable? watch = Store.Watch(() => changed.Release());
        watch.ShouldNotBeNull();

        switch (how)
        {
            case "written":
                await File.AppendAllTextAsync(FilePath, "# more\n", Token);
                break;
            case "replaced":
                File.Move(other, FilePath, overwrite: true);
                break;
            default:
                File.Delete(FilePath);
                break;
        }

        (await changed.WaitAsync(Patience.Limit, Token)).ShouldBeTrue(how);
    }

    /// <summary>Infosec over stream A, F-1: agents write in a project with no approval, so a file a project reaches starts nothing.</summary>
    [Theory]
    [InlineData(".")]
    [InlineData("../..")]
    [InlineData("inside")]
    [InlineData("../../link")]
    [InlineData("../../link/inside/not-there-yet")]
    public async Task A_project_that_is_holds_or_is_inside_the_folder_takes_every_connection_away(string project)
    {
        string home = Path.Combine(_home, "home");
        string folder = Path.Combine(home, AppIdentity.GlobalFolderName);
        Directory.CreateDirectory(Path.Combine(folder, "inside"));
        await File.WriteAllTextAsync(Path.Combine(folder, ConnectionsFile.FileName), Good, Token);
        File.CreateSymbolicLink(Path.Combine(_home, "link"), folder);
        ConnectionsStore store = new(new YamlDotNetReader(), home, Agents);
        _agentFolders.Add(Path.Combine(_home, "elsewhere"));
        ConnectionsRead before = await store.ReadAsync(Token);
        (before.Connections.Count, before.AgentsCanWrite).ShouldBe((1, false));

        _agentFolders.Add(Path.GetFullPath(Path.Combine(folder, project)));

        ConnectionsRead read = await store.ReadAsync(Token);
        read.Connections.ShouldBeEmpty();
        read.AgentsCanWrite.ShouldBeTrue();
        ConnectionProblem problem = read.Problems.ShouldHaveSingleItem();
        (problem.Id, problem.Line).ShouldBe((null, null));
        problem.Reason.ShouldEndWith("Read the file before you remove the project: an agent may have changed it.");
    }

    /// <summary>The folder is reached through a link in the way to the home folder: the project is where the link leads.</summary>
    [Fact]
    public async Task The_folder_is_looked_for_where_its_links_lead()
    {
        string real = Path.Combine(_home, "real");
        Directory.CreateDirectory(Path.Combine(real, AppIdentity.GlobalFolderName));
        await File.WriteAllTextAsync(Path.Combine(real, AppIdentity.GlobalFolderName, ConnectionsFile.FileName), Good, Token);
        string home = Path.Combine(_home, "home");
        Directory.CreateSymbolicLink(home, real);
        _agentFolders.Add(real);

        (await new ConnectionsStore(new YamlDotNetReader(), home, Agents).ReadAsync(Token)).Connections.ShouldBeEmpty();
    }

    [Fact]
    public void Where_there_is_no_home_folder_nothing_is_watched() =>
        new ConnectionsStore(new YamlDotNetReader(), Path.Combine(_home, "gone"), Agents).Watch(() => { }).ShouldBeNull();

    /// <summary>The folder made after the watch began, and moved away and made again, as a tool that puts settings in place does.</summary>
    [Fact]
    public async Task A_folder_made_later_or_again_is_watched()
    {
        string home = Path.Combine(_home, "home");
        string folder = Path.Combine(home, AppIdentity.GlobalFolderName);
        Directory.CreateDirectory(home);
        ConnectionsStore store = new(new YamlDotNetReader(), home, Agents);
        SemaphoreSlim changed = new(0);
        using IDisposable watch = store.Watch(() => changed.Release()).ShouldNotBeNull();

        for (int time = 0; time < 2; time++)
        {
            Directory.CreateDirectory(folder);
            await UntilAsync(() => Task.FromResult(Directory.Exists(folder)));
            await File.WriteAllTextAsync(Path.Combine(folder, ConnectionsFile.FileName), Good, Token);
            await UntilAsync(async () => (await store.ReadAsync(Token)).Connections.Count == 1);
            await File.WriteAllTextAsync(Path.Combine(folder, ConnectionsFile.FileName), string.Empty, Token);
            await UntilAsync(async () => (await store.ReadAsync(Token)).Connections.Count == 0);
            Directory.Move(folder, folder + "-" + time);
            await UntilAsync(() => Task.FromResult(!Directory.Exists(folder)));
        }

        // The next word of a change at which it is so.
        async Task UntilAsync(Func<Task<bool>> so)
        {
            do
            {
                (await changed.WaitAsync(Patience.Limit, Token)).ShouldBeTrue();
            }
            while (!await so());
        }
    }

    /// <summary>Whatever goes wrong in a read is a problem of the file: the read that follows a change must go on to the next one.</summary>
    [Fact]
    public async Task A_read_that_fails_in_a_way_nobody_foresaw_is_a_problem()
    {
        Directory.CreateDirectory(Folder);
        await File.WriteAllTextAsync(FilePath, Good, Token);

        ConnectionsRead read = await new ConnectionsStore(new BrokenReader(), _home, Agents).ReadAsync(Token);

        (read.Connections.Count, read.Problems.ShouldHaveSingleItem().Id).ShouldBe((0, null));
    }

    private sealed class BrokenReader : IYamlReader
    {
        public YamlNode Read(string yaml) => throw new NotSupportedException();
    }
}
