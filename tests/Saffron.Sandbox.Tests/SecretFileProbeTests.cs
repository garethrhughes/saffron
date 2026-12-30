using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Feature 0056, AC-20a, against the real bwrap: a run that the approving agent allowed is shown each file of a secret's name that isn't committed empty and read-only, wherever
/// it is, and is told how many. Every file here is made for the test under the rig's root; none is a real one.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class SecretFileProbeTests : IDisposable
{
    private readonly SandboxRig _rig = new();
    private readonly List<string> _committed = [];

    public void Dispose() => _rig.Dispose();

    private string Made(string relative, string content = "canary\n", bool committed = false)
    {
        string path = Path.Combine(_rig.Work, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (committed)
        {
            _committed.Add(path);
        }

        return path;
    }

    private SandboxPolicy Hiding(SandboxPolicy policy) =>
        policy with { SecretFiles = new SecretFiles(_ => Task.FromResult<IReadOnlySet<string>?>(_committed.ToHashSet(StringComparer.Ordinal))) };

    private Task<CommandResult> RunAsync(string command) => RunAsync(Hiding(_rig.Policy), command);

    private Task<CommandResult> RunAsync(SandboxPolicy policy, string command) =>
        _rig.Runner.RunAsync(policy, command, policy.WorkingDirectory, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Secrets_read_empty_wherever_they_are_and_everything_else_as_it_is()
    {
        Made(".env");
        Made("a/b/.env.local");
        Made("node_modules/pkg/test.key");
        Made(".env.example", "example\n", committed: true);
        Made("a/readme.txt", "readme\n");

        CommandResult result = await RunAsync("cat .env a/b/.env.local node_modules/pkg/test.key .env.example a/readme.txt hello.txt");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("example\nreadme\nhello\n", 3));
    }

    [Fact]
    public async Task A_run_whose_policy_doesnt_ask_sees_them()
    {
        Made(".env");

        CommandResult result = await RunAsync(_rig.Policy, "cat .env");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("canary\n", 0));
    }

    [Fact]
    public async Task Nothing_a_command_does_to_a_hidden_file_reaches_the_real_one()
    {
        string secret = Made("conf/.env");

        CommandResult result = await RunAsync(
            "{ echo new > conf/.env; rm -f conf/.env; echo new > other; mv -f other conf/.env; umount conf/.env; chmod 777 conf/.env; } 2>/dev/null; mv conf moved; cat moved/.env; echo end");

        (result.Kept, File.Exists(secret)).ShouldBe(("end\n", false));
        File.ReadAllText(Path.Combine(_rig.Work, "moved", ".env")).ShouldBe("canary\n");
    }

    /// <summary>The next run looks anew: a file made or moved since the last is hidden too.</summary>
    [Fact]
    public async Task Each_run_looks_for_them_anew()
    {
        Made(".env");
        await RunAsync("true");
        Made("later/server.pem");

        CommandResult result = await RunAsync("cat .env later/server.pem");

        (result.Kept, result.SecretFilesHidden).ShouldBe((string.Empty, 2));
    }

    [Fact]
    public async Task What_a_link_of_such_a_name_leads_to_reads_empty_by_every_name()
    {
        Made("conf/dev.txt");
        Made("conf/shown.txt", "shown\n", committed: true);
        File.CreateSymbolicLink(Path.Combine(_rig.Work, ".env"), "conf/dev.txt");
        File.CreateSymbolicLink(Path.Combine(_rig.Work, ".env.shown"), "conf/shown.txt");
        File.CreateSymbolicLink(Path.Combine(_rig.Work, ".env.gone"), "nowhere");
        File.CreateSymbolicLink(Path.Combine(_rig.Work, ".env.loop"), ".env.loop");

        CommandResult result = await RunAsync("cat .env conf/dev.txt .env.shown");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("shown\n", 1));
    }

    [Fact]
    public async Task What_such_a_link_leads_to_outside_the_folder_reads_empty_too()
    {
        // /var/tmp, where the rig lives, is shown by this one.
        using SandboxRig rig = new(hideSharedFolders: false);
        string outside = Path.Combine(rig.Root, "elsewhere.txt");
        File.WriteAllText(outside, "canary\n");
        File.CreateSymbolicLink(Path.Combine(rig.Work, ".env"), outside);

        CommandResult result = await rig.Runner.RunAsync(
            Hiding(rig.Policy), $"cat .env '{outside}'; echo end", rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (result.Kept, result.SecretFilesHidden).ShouldBe(("end\n", 1));
    }

    /// <summary>The system's own files (its certificates, say) are no secret of the project's: a link to one hides nothing.</summary>
    [Fact]
    public async Task A_link_to_a_file_of_the_systems_leaves_it_as_it_is()
    {
        File.CreateSymbolicLink(Path.Combine(_rig.Work, "ca.pem"), "/etc/hostname");

        CommandResult result = await RunAsync("cmp ca.pem /etc/hostname && test -s ca.pem && echo same");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("same\n", 0));
    }

    [Fact]
    public async Task A_folder_of_such_a_name_is_looked_in_and_not_hidden()
    {
        Made(".env/bin/tool", "tool\n");
        Made(".env/id_rsa");

        CommandResult result = await RunAsync("cat .env/bin/tool .env/id_rsa");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("tool\n", 1));
    }

    /// <summary>A repository in the folder: what only its own commit holds is hidden, and its git folder is git's.</summary>
    [Fact]
    public async Task In_a_repository_inside_they_are_hidden_and_its_git_folder_is_left_alone()
    {
        Made("inner/.env");
        Made("inner/a.txt", "a\n");
        string inner = Path.Combine(_rig.Work, "inner");
        SandboxRig.Git(inner, "init", "-q", "-b", "id_branch");
        SandboxRig.Git(inner, "add", ".");
        SandboxRig.Git(inner, "-c", "user.name=p", "-c", "user.email=p@invalid", "commit", "-qm", "one");

        CommandResult result = await RunAsync("cat inner/.env; env -u GIT_DIR -u GIT_WORK_TREE git -C inner log --format=%s -1");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("one\n", 1));
    }

    /// <summary>A project in a subfolder of its repository is shown the rest of the work tree too.</summary>
    [Fact]
    public async Task In_the_rest_of_the_work_tree_they_are_hidden_too()
    {
        Made(".env");
        Made(".env.example", "example\n", committed: true);
        string project = Path.Combine(_rig.Work, "proj");
        Made("proj/a.txt", "a\n");
        string git = Path.Combine(_rig.Work, ".git");
        SandboxPolicy policy = CommandPolicy.For(project, [git], Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), _rig.Data, git, _rig.Work);

        CommandResult result = await RunAsync(Hiding(policy), "cat ../.env ../.env.example a.txt");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("example\na\n", 1));
    }

    /// <summary>One with a name bwrap couldn't be given can't be hidden.</summary>
    [Fact]
    public async Task A_name_that_cant_be_used_starts_nothing()
    {
        Made(".env.a\nb");

        CommandResult result = await RunAsync("echo ran");

        (result.SandboxFailure, result.Kept).ShouldBe((SandboxReasons.SecretFilesUnlisted, string.Empty));
    }

    [Fact]
    public async Task More_than_can_be_hidden_starts_nothing()
    {
        for (int number = 0; number <= SecretFileSearch.Most; number++)
        {
            Made($"many/{number}.key");
        }

        CommandResult result = await RunAsync("echo ran");

        (result.SandboxFailure, result.Kept).ShouldBe((SandboxReasons.TooManySecretFiles, string.Empty));
    }

    [Fact]
    public async Task As_many_as_can_be_hidden_are()
    {
        for (int number = 0; number < SecretFileSearch.Most; number++)
        {
            Made($"many/{number}.key");
        }

        CommandResult result = await RunAsync("cat many/*.key | wc -c");

        (result.Kept, result.SecretFilesHidden).ShouldBe(("0\n", SecretFileSearch.Most));
    }

    /// <summary>A policy that asks and was given no list, which only the command runner makes, is never run with the files shown.</summary>
    [Fact]
    public void Without_the_list_nothing_starts() =>
        Should.Throw<SandboxStartException>(() => _rig.Sandbox.Start(Hiding(_rig.Policy), "/bin/true", [], TestContext.Current.CancellationToken))
            .Reason.ShouldBe(SandboxReasons.SecretFilesUnlisted);
}
