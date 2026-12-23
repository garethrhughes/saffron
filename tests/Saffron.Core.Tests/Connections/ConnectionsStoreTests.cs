using Saffron.Contracts.Hosting;
using Saffron.Core.Connections;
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

    private ConnectionsStore Store => new(new YamlDotNetReader(), _home);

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
        foreach (ConnectionsStore store in new[] { Store, new ConnectionsStore(new YamlDotNetReader(), homeDirectory: null) })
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

    [Fact]
    public void Where_there_is_no_folder_nothing_is_watched() => Store.Watch(() => { }).ShouldBeNull();
}
