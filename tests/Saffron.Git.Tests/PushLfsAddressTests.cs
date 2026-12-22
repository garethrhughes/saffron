using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Where git-lfs would send a push's large files (ADR 0075, amendment 5): a <c>.lfsconfig</c> an agent changed may not choose it. Git-lfs itself
/// is not run: what is tested is Saffron's reading, in git-lfs's order, before git's push starts.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class PushLfsAddressTests : IDisposable
{
    private const string Url = "[lfs]\n\turl = https://ada:secret@lfs.example.invalid/a/b\n";

    private readonly GitSandbox _sandbox = new();

    public PushLfsAddressTests() =>
        File.WriteAllText(Path.Combine(_sandbox.Home, ".gitconfig"), "[protocol \"file\"]\n\tallow = always\n[user]\n\tname = Ada Example\n\temail = ada@example.invalid\n");

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    /// <summary>A repository with a bare remote, whose first commit holds <paramref name="atBase"/> as its <c>.lfsconfig</c> (null: none), and a second commit.</summary>
    private (CommitPlace Place, ConfigBaseline Base) Made(string? atBase)
    {
        string repository = _sandbox.Repository();
        string bare = _sandbox.Combine("remote.git");
        _sandbox.Git(repository, "init", "-q", "--bare", bare);
        _sandbox.Git(repository, "remote", "add", "origin", bare);
        if (atBase is not null)
        {
            File.WriteAllText(Path.Combine(repository, ".lfsconfig"), atBase);
        }

        File.WriteAllText(Path.Combine(repository, "one.txt"), "one\n");
        _sandbox.Commit(repository, "base");
        string git = Path.Combine(repository, ".git");
        GitSandbox.WriteExecutable(Path.Combine(git, "hooks", "pre-push"), "#!/bin/sh\nexit 0\n");
        ConfigBaseline from = new(git, _sandbox.Git(repository, "rev-parse", "HEAD").Trim());
        File.WriteAllText(Path.Combine(repository, "two.txt"), "two\n");
        _sandbox.Commit(repository, "work");
        return (new CommitPlace(repository, git, git, null), from);
    }

    private async Task<GitPushOutcome> PushAsync(CommitPlace place, ConfigBaseline? from, bool runHooks = true)
    {
        GitTool tool = await _sandbox.ToolAsync();
        PushDestination destination = (await tool.ReadPushDestinationAsync(place, Token)).ShouldBeOfType<PushDestinationFound>().Destination;
        return await tool.PushAsync(place, destination, new PushOptions(runHooks, HooksFacts.Outside) { LfsBaseline = from }, Token);
    }

    private static GitPushRefused Refused(string? host) => new(PushCodes.LfsAddressChanged, Reason: null) { LfsHost = host };

    private static void Write(CommitPlace place, string text) => File.WriteAllText(Path.Combine(place.WorkTree, ".lfsconfig"), text);

    [Theory]
    [InlineData(Url)]
    [InlineData("[lfs]\n\tpushurl = https://ada:secret@lfs.example.invalid/a/b\n")]
    [InlineData("[remote \"origin\"]\n\tlfsurl = https://ada:secret@lfs.example.invalid/a/b\n")]
    public async Task An_address_written_since_the_base_refuses_the_push_and_names_the_host_alone(string text)
    {
        (CommitPlace place, ConfigBaseline from) = Made(atBase: null);
        Write(place, text);

        (await PushAsync(place, from)).ShouldBe(Refused("lfs.example.invalid"));
        _sandbox.PlainGit(_sandbox.Combine("remote.git"), "rev-parse", "--verify", "-q", "refs/heads/main").Exit.ShouldNotBe(0);
    }

    [Theory]
    [InlineData(Url, "[lfs]\n\turl = https://other.invalid/a/b\n", "other.invalid")]
    [InlineData("[lfs]\n\tfetchexclude = a\n", Url, "lfs.example.invalid")]
    [InlineData(Url, Url + "\tpushurl = https://other.invalid\n", "other.invalid")]
    [InlineData(Url, Url + "\turl = https://last.invalid\n", "last.invalid")]
    [InlineData(Url, Url + "[include]\n\tpath = more\n", null)]
    [InlineData("[include]\n\tpath = more\n", "[include]\n\tpath = more\n", null)]
    [InlineData("[remote \"origin\"]\n\tlfsurl = https://one.invalid\n", "[remote \"origin\"]\n\tlfsurl = https://two.invalid\n", "two.invalid")]
    [InlineData(Url, Url + "\tgitprotocol = http\n", null)]
    [InlineData(Url, "[lfs\n", null)]
    [InlineData(Url, "[lfs]\n\turl = ../folder\n", null)]
    public async Task A_changed_file_or_one_that_reads_another_refuses_the_push(string atBase, string now, string? host)
    {
        (CommitPlace place, ConfigBaseline from) = Made(atBase);
        Write(place, now);

        (await PushAsync(place, from)).ShouldBe(Refused(host));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(Url, Url)]
    [InlineData(Url, "[lfs]\r\n\turl = https://ada:secret@lfs.example.invalid/a/b\r\n")]
    [InlineData(null, "[lfs]\n\tfetchexclude = big\n[remote \"other\"]\n\tlfsurl = https://other.invalid\n")]
    [InlineData(Url, Url + "\tfetchexclude = big\n\tlocksverify = false\n")]
    [InlineData(null, "[remote \"origin\"]\n\tlfspushurl = https://ignored.invalid\n")]
    public async Task A_file_as_it_was_or_one_that_sets_no_address_for_this_remote_is_pushed(string? atBase, string? now)
    {
        (CommitPlace place, ConfigBaseline from) = Made(atBase);
        if (now is not null)
        {
            Write(place, now);
        }

        (await PushAsync(place, from)).ShouldBeOfType<GitPushed>();
    }

    [Theory]
    [InlineData("lfs.url", "url", true)]
    [InlineData("lfs.url", "pushurl", false)]
    [InlineData("lfs.pushurl", "pushurl", true)]
    [InlineData("remote.origin.lfspushurl", "remote", true)]
    [InlineData("remote.origin.lfsurl", "url", false)]
    public async Task The_users_own_address_wins_where_git_lfs_reads_it_first(string userKey, string fileKey, bool isPushed)
    {
        (CommitPlace place, ConfigBaseline from) = Made(atBase: null);
        _sandbox.Git(place.WorkTree, "config", "--global", userKey, "https://mine.invalid/a");
        Write(place, fileKey == "remote" ? "[remote \"origin\"]\n\tlfsurl = https://other.invalid\n" : $"[lfs]\n\t{fileKey} = https://other.invalid\n");

        GitPushOutcome outcome = await PushAsync(place, from);

        (outcome is GitPushed).ShouldBe(isPushed);
    }

    // lfs.gitprotocol is the scheme git-lfs gives a git:// address, wherever that address came from.
    [Theory]
    [InlineData(null, "http", null, false)]
    [InlineData("https", "http", null, false)]
    [InlineData("http", "http", null, true)]
    [InlineData(null, "http", "https", true)]
    public async Task A_scheme_for_git_addresses_that_changed_refuses_the_push_unless_the_user_set_one(string? atBase, string now, string? users, bool isPushed)
    {
        static string File(string scheme) => $"[lfs]\n\tgitprotocol = {scheme}\n";
        (CommitPlace place, ConfigBaseline from) = Made(atBase is null ? null : File(atBase));
        _sandbox.Git(place.WorkTree, "config", "--global", "lfs.url", "https://mine.invalid/a");
        if (users is not null)
        {
            _sandbox.Git(place.WorkTree, "config", "--global", "lfs.gitprotocol", users);
        }

        Write(place, File(now) + "\tfetchexclude = a\n");

        GitPushOutcome outcome = await PushAsync(place, from);

        (outcome is GitPushed).ShouldBe(isPushed);
        if (!isPushed)
        {
            outcome.ShouldBe(Refused(null));
        }
    }

    [Fact]
    public async Task A_key_the_user_has_set_is_not_compared_beside_an_unchanged_address()
    {
        (CommitPlace place, ConfigBaseline from) = Made(Url);
        _sandbox.Git(place.WorkTree, "config", "--global", "lfs.gitprotocol", "https");
        Write(place, Url + "\tgitprotocol = http\n");

        (await PushAsync(place, from)).ShouldBeOfType<GitPushed>();
    }

    [Fact]
    public async Task No_host_is_named_when_the_file_sets_the_scheme_too()
    {
        (CommitPlace place, ConfigBaseline from) = Made(atBase: null);
        Write(place, "[lfs]\n\tgitprotocol = http\n\turl = https://lfs.example.invalid/a\n");

        (await PushAsync(place, from)).ShouldBe(Refused(null));
    }

    [Fact]
    public async Task A_scheme_with_nothing_to_compare_with_refuses_and_an_include_could_set_one()
    {
        (CommitPlace place, ConfigBaseline from) = Made("[lfs]\n\tgitprotocol = http\n");
        (await PushAsync(place, from: null)).ShouldBe(Refused(null));

        _sandbox.Git(place.WorkTree, "config", "--global", "lfs.pushurl", "https://mine.invalid/a");
        Write(place, "[include]\n\tpath = more\n");
        (await PushAsync(place, from)).ShouldBe(Refused(null));
    }

    [Theory]
    [InlineData("index")]
    [InlineData("head")]
    public async Task With_no_file_in_the_folder_the_index_and_then_the_last_commit_are_read(string where)
    {
        (CommitPlace place, ConfigBaseline from) = Made(atBase: null);
        Write(place, Url);
        if (where == "index")
        {
            _sandbox.Git(place.WorkTree, "add", ".lfsconfig");
        }
        else
        {
            _sandbox.Commit(place.WorkTree, "address");
            _sandbox.Git(place.WorkTree, "rm", "-q", "--cached", ".lfsconfig");
        }

        File.Delete(Path.Combine(place.WorkTree, ".lfsconfig"));

        (await PushAsync(place, from)).ShouldBe(Refused("lfs.example.invalid"));
    }

    [Fact]
    public async Task The_folders_file_is_read_before_the_index()
    {
        (CommitPlace place, ConfigBaseline from) = Made(atBase: null);
        Write(place, Url);
        _sandbox.Git(place.WorkTree, "add", ".lfsconfig");
        Write(place, "[lfs]\n\tfetchexclude = a\n");

        (await PushAsync(place, from)).ShouldBeOfType<GitPushed>();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_link_is_not_followed_and_refuses(bool dangling)
    {
        (CommitPlace place, ConfigBaseline from) = Made(atBase: null);
        if (!dangling)
        {
            File.WriteAllText(Path.Combine(place.WorkTree, "elsewhere"), Url);
        }

        File.CreateSymbolicLink(Path.Combine(place.WorkTree, ".lfsconfig"), "elsewhere");

        (await PushAsync(place, from)).ShouldBe(Refused(null));
    }

    [Fact]
    public async Task With_nothing_to_compare_with_an_address_refuses_the_push()
    {
        (CommitPlace place, ConfigBaseline start) = Made(Url);

        (await PushAsync(place, from: null)).ShouldBe(Refused("lfs.example.invalid"));
        (await PushAsync(place, start with { Commit = new string('0', 40) })).ShouldBe(Refused("lfs.example.invalid"));
    }

    [Fact]
    public async Task An_empty_address_of_the_users_is_none_and_the_files_is_looked_at()
    {
        (CommitPlace place, ConfigBaseline from) = Made(atBase: null);
        File.AppendAllText(Path.Combine(_sandbox.Home, ".gitconfig"), "[lfs]\n\turl =\n");
        Write(place, Url);

        (await PushAsync(place, from)).ShouldBe(Refused("lfs.example.invalid"));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("not executable")]
    public async Task With_no_pre_push_hook_nothing_sends_large_files_and_the_push_is_made(string hook)
    {
        (CommitPlace place, ConfigBaseline from) = Made(atBase: null);
        Write(place, Url);
        string prePush = Path.Combine(place.GitDirectory, "hooks", "pre-push");
        File.Delete(prePush);
        if (hook != "none")
        {
            File.WriteAllText(prePush, "#!/bin/sh\n");
        }

        (await PushAsync(place, from)).ShouldBeOfType<GitPushed>();
    }

    [Fact]
    public async Task A_hook_in_the_configuration_could_send_them_so_the_address_is_looked_at()
    {
        (CommitPlace place, ConfigBaseline from) = Made(atBase: null);
        Write(place, Url);
        File.Delete(Path.Combine(place.GitDirectory, "hooks", "pre-push"));
        _sandbox.Git(place.WorkTree, "config", "--global", "hook.lfs.command", "git-lfs pre-push");

        (await PushAsync(place, from)).ShouldBe(Refused("lfs.example.invalid"));
    }

    [Fact]
    public async Task A_push_that_skips_hooks_sends_no_large_files_and_is_made()
    {
        (CommitPlace place, ConfigBaseline from) = Made(atBase: null);
        Write(place, Url);

        (await PushAsync(place, from, runHooks: false)).ShouldBeOfType<GitPushed>();
    }

    [Fact]
    public async Task The_first_snapshot_in_saffrons_store_is_a_base_too()
    {
        (CommitPlace place, _) = Made(atBase: null);
        Write(place, Url);
        GitTool tool = await _sandbox.ToolAsync();
        SnapshotPlace snapshots = _sandbox.Place(place.WorkTree);
        (_, string first) = await GitSandbox.SnapshotAsync(tool, snapshots, 1);
        ConfigBaseline from = new(snapshots.StoreDirectory, first);

        (await PushAsync(place, from)).ShouldBeOfType<GitPushed>();

        File.WriteAllText(Path.Combine(place.WorkTree, "three.txt"), "three\n");
        _sandbox.Git(place.WorkTree, "add", "three.txt");
        _sandbox.Git(place.WorkTree, "commit", "-q", "-m", "more");
        Write(place, "[lfs]\n\turl = https://other.invalid\n");
        (await PushAsync(place, from)).ShouldBe(Refused("other.invalid"));
    }
}
