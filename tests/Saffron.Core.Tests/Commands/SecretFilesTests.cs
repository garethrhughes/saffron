using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Core.Git;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// Feature 0056, AC-20a: which files a run that the approving agent allowed is shown empty, and that nothing starts when they can't be listed. What the command then sees is
/// tested against the real sandbox (<c>SecretFileProbeTests</c>), and the listing against a real git (<c>SecretFilesListingTests</c>).
/// </summary>
public sealed class SecretFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-secrets-").FullName;
    private readonly FakeCommandSandbox _sandbox = new();
    private readonly FakeGitTool _git = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData(".env")]
    [InlineData(".ENV")]
    [InlineData(".env.local")]
    [InlineData(".env.example")]
    [InlineData(".envrc")]
    [InlineData("server.pem")]
    [InlineData("Server.KEY")]
    [InlineData("signing.pfx")]
    [InlineData("id_rsa")]
    [InlineData("ID_DSA")]
    [InlineData("id_ecdsa")]
    [InlineData("id_ecdsa_sk")]
    [InlineData("id_ed25519")]
    [InlineData("id_ed25519_sk_work")]
    [InlineData("id_rsa_work")]
    [InlineData("id_rsa-old")]
    [InlineData(".netrc")]
    [InlineData("client.p12")]
    [InlineData("release.jks")]
    [InlineData("debug.keystore")]
    [InlineData("putty.PPK")]
    [InlineData("prod.tfvars")]
    [InlineData("terraform.tfstate")]
    [InlineData("terraform.tfstate.backup")]
    [InlineData("id_ed25519.bak")]
    [InlineData("local.settings.json")]
    [InlineData("settings.local.json")]
    [InlineData("config.local.yml")]
    [InlineData("appsettings.Development.json")]
    [InlineData("local_settings.py")]
    [InlineData("app.db")]
    [InlineData("app.db-wal")]
    [InlineData("app.sqlite")]
    [InlineData("app.sqlite3")]
    [InlineData("app.sqlite-journal")]
    [InlineData("App.mdf")]
    [InlineData("App_log.ldf")]
    [InlineData("prod.auto.tfvars.json")]
    [InlineData("terraform.tfstate.1700000000.backup")]
    [InlineData("prod.env")]
    [InlineData(".env-prod")]
    [InlineData(".env_prod")]
    [InlineData(".git-credentials")]
    [InlineData(".pgpass")]
    [InlineData(".dev.vars")]
    [InlineData(".htpasswd")]
    [InlineData("AuthKey.p8")]
    [InlineData("vault.kdbx")]
    [InlineData("secrets.json")]
    [InlineData("secrets.yml")]
    [InlineData("Secrets.yaml")]
    [InlineData("credentials.json")]
    [InlineData("service-account.json")]
    [InlineData("gcp-service-account-prod.json")]
    [InlineData("my_service_account_key.json")]
    [InlineData("server.key.bak")]
    [InlineData("prod.env.old")]
    [InlineData("id_rsa.orig")]
    [InlineData(".netrc~")]
    [InlineData("secrets.json.bak~")]
    [InlineData("server.pem.bak")]
    [InlineData(".env_local")]
    [InlineData("app.local.env")]
    [InlineData("gradle.local.properties")]
    [InlineData(".pgpass.bak")]
    [InlineData("settings.local.toml")]
    [InlineData("compose.local.yaml")]
    [InlineData("app.local.ini")]
    [InlineData("app.local.conf")]
    [InlineData("web.local.config")]
    [InlineData("app.local.properties")]
    [InlineData("app.local.xml")]
    [InlineData("config.local.js")]
    [InlineData("config.local.cjs")]
    [InlineData("settings.local.mjs")]
    [InlineData("application.local.ts")]
    [InlineData("appsettings.local.py")]
    [InlineData("database.local.php")]
    [InlineData("secrets.local.rb")]
    [InlineData("credentials.local.ts")]
    [InlineData("wp-config.local.php")]
    [InlineData("Config.Local.TS")]
    public void A_name_that_often_holds_a_secret_is_on_the_list(string name) => SecretFiles.IsSecretName(Encoding.UTF8.GetBytes(name)).ShouldBeTrue();

    [Theory]
    [InlineData("")]
    [InlineData("env")]
    [InlineData(".environment")]
    [InlineData("pem")]
    [InlineData("keys.ts")]
    [InlineData("monkey")]
    [InlineData("valid_name")]
    [InlineData("id_card.tsx")]
    [InlineData("id_token.py")]
    [InlineData("id_rsakey")]
    [InlineData("id_rsa.pub")]
    [InlineData("id_ed25519_work.PUB")]

    // An install needs these: a known gap (coordinator's decision, feature 0056).
    [InlineData(".npmrc")]
    [InlineData(".pypirc")]
    [InlineData("local.properties")]
    [InlineData("appsettings.json")]
    [InlineData("settings.json")]
    [InlineData("package.json")]
    [InlineData("local.ts")]
    [InlineData("db.ts")]
    [InlineData("package-lock.json")]
    [InlineData("environment.ts")]
    [InlineData("credentials.ts")]
    [InlineData("secrets.ts")]
    [InlineData("user.local.ts")]
    [InlineData("storage.local.js")]
    [InlineData("my-config.local.ts")]
    [InlineData("date.local.py")]
    [InlineData("readme.local.md")]
    [InlineData("local.yml")]
    [InlineData("en.locale.json")]
    [InlineData("my-secrets.json")]
    [InlineData("credentials.yml")]
    [InlineData("service-account.ts")]
    [InlineData("service-accounts.md")]
    [InlineData(".env2")]
    [InlineData(".environment.json")]
    [InlineData("main.tf")]
    [InlineData("tfvars.json")]
    [InlineData("notes.bak")]
    [InlineData("package.json.bak")]
    [InlineData("environment.ts~")]
    [InlineData("old")]
    [InlineData("htpasswd")]
    [InlineData("a.p8x")]
    public void Another_name_isnt(string name) => SecretFiles.IsSecretName(Encoding.UTF8.GetBytes(name)).ShouldBeFalse();

    private const string Certificate = "-----BEGIN CERTIFICATE-----\nMIIB\n-----END CERTIFICATE-----\n";
    private const string PublicKey = "-----BEGIN PUBLIC KEY-----\nMIIB\n-----END PUBLIC KEY-----\n";

    [Theory]
    [InlineData(Certificate, true)]
    [InlineData(PublicKey, true)]
    [InlineData("# Issuer: CN=Some Root\n" + Certificate + "\n# Label\n" + Certificate + PublicKey, true)]
    [InlineData("-----BEGIN RSA PUBLIC KEY-----\nMIIB\n-----END RSA PUBLIC KEY-----\n", true)]
    [InlineData("-----BEGIN TRUSTED CERTIFICATE-----\nMIIB\n-----END TRUSTED CERTIFICATE-----\n", true)]
    [InlineData("", false)]
    [InlineData("just text\n", false)]
    [InlineData(Certificate + "-----BEGIN PRIVATE KEY-----\nMIIB\n-----END PRIVATE KEY-----\n", false)]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nMIIB\n-----END RSA PRIVATE KEY-----\n" + Certificate, false)]
    [InlineData(Certificate + "-----BEGIN SOMETHING ELSE-----\nMIIB\n", false)]
    [InlineData(Certificate + "-----BEGIN CERTIFICATE", false)]
    [InlineData(Certificate + "-----begin private key-----\nMIIB\n", false)]
    [InlineData(Certificate + "---- BEGIN SSH2 ENCRYPTED PRIVATE KEY ----\nMIIB\n", false)]
    public void Only_blocks_that_are_certificates_or_public_keys_make_a_pem_public(string content, bool isPublic) =>
        SecretFiles.IsPublicPem(Encoding.UTF8.GetBytes(content)).ShouldBe(isPublic);

    private string Work => Path.Combine(_root, "work");

    private RepositoryFacts Facts => new(Work, Path.Combine(Work, ".git"), Path.Combine(Work, ".git"), "sub", "main", null);

    private async Task<CommandResult> RunAsync(SecretFiles? secrets, string command = "echo ran", string? start = null)
    {
        Directory.CreateDirectory(Work);
        CommandRunner runner = new(_sandbox, NullLogger.Instance);
        SandboxPolicy policy = CommandPolicy.For(Work, [], "/home/u", Path.Combine(_root, "data"), null, null) with
        {
            SecretFiles = secrets,
            AllowedBy = secrets is null ? null : NamedHostsAllowedBy.ApprovingAgent,
            MostSentToNamedSite = secrets is null ? null : 1,
        };
        return await runner.RunAsync(policy, command, start ?? Work, TimeSpan.FromSeconds(30), live: null, Token);
    }

    [Fact]
    public async Task The_sandbox_is_given_the_path_of_every_committed_file_of_the_work_tree()
    {
        _git.CommittedPaths = new CommittedPaths(CommittedPathsState.Listed, ["sub/.env.example", "a.txt"], NotText: 0);

        await RunAsync(new SecretFiles(_git, Facts));

        _sandbox.Started.ShouldHaveSingleItem().CommittedFiles!.Order(StringComparer.Ordinal).ShouldBe([Path.Combine(Work, "a.txt"), Path.Combine(Work, "sub/.env.example")]);
    }

    /// <summary>With no commit nothing is known to be the project's own: every file of such a name is hidden.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_a_commit_or_a_repository_nothing_counts_as_committed(bool repository)
    {
        CommandResult result = await RunAsync(new SecretFiles(_git, repository ? Facts : null));

        (result.ExitCode, _sandbox.Started.ShouldHaveSingleItem().CommittedFiles?.Count).ShouldBe((0, 0));
    }

    [Theory]
    [InlineData(CommittedPathsState.Late)]
    [InlineData(CommittedPathsState.Cut)]
    [InlineData(CommittedPathsState.Failed)]
    public async Task A_list_that_isnt_whole_starts_nothing(CommittedPathsState state)
    {
        _git.CommittedPaths = CommittedPaths.None(state);

        CommandResult result = await RunAsync(new SecretFiles(_git, Facts));

        (result.SandboxFailure, result.IsError, _sandbox.Started.Count).ShouldBe((SandboxReasons.SecretFilesUnlisted, true, 0));
        result.ForModel.ShouldBe(
            "Saffron didn't run this command: it couldn't list this folder's files that may hold secrets, which a command the approving agent allows isn't shown. The same command can run without the network.");
    }

    [Fact]
    public async Task A_sandbox_that_cant_hide_files_starts_nothing()
    {
        _sandbox.HidesSecretFiles = false;

        CommandResult result = await RunAsync(new SecretFiles(_git, Facts));

        (result.SandboxFailure, _sandbox.Started.Count).ShouldBe((SandboxReasons.SecretFilesUnlisted, 0));
    }

    [Fact]
    public async Task A_run_whose_policy_doesnt_ask_lists_nothing_and_starts()
    {
        _git.CommittedPaths = CommittedPaths.None(CommittedPathsState.Failed);
        _sandbox.HidesSecretFiles = false;

        CommandResult result = await RunAsync(null);

        (result.ExitCode, _sandbox.Started.ShouldHaveSingleItem().CommittedFiles).ShouldBe((0, null));
    }

    [Theory]
    [InlineData(0, "echo ran", "ran")]
    [InlineData(1, "echo ran", "1 file that may hold secrets was empty for this command. It was read-only, and couldn't be replaced or removed in this run.\nran")]
    [InlineData(3, "echo ran", "3 files that may hold secrets were empty for this command. They were read-only, and couldn't be replaced or removed in this run.\nran")]
    [InlineData(3, "true", "3 files that may hold secrets were empty for this command. They were read-only, and couldn't be replaced or removed in this run.\n(no output)")]
    public async Task The_agent_is_told_how_many_were_hidden_before_the_output(int hidden, string command, string told)
    {
        _sandbox.SecretFilesHidden = hidden;

        CommandResult result = await RunAsync(new SecretFiles(_git, Facts), command);

        (result.SecretFilesHidden, result.ForModel).ShouldBe((hidden, told));
        result.Kept.ShouldBe(command == "true" ? "" : "ran\n");
    }

    private const string OneFile = "1 file that may hold secrets was empty for this command. It was read-only, and couldn't be replaced or removed in this run.\n";

    [Theory]
    [InlineData(0, 1, "1 other worktree of this repository in the folder was shown empty and read-only for this command.\nran")]
    [InlineData(0, 12, "12 other worktrees of this repository in the folder were shown empty and read-only for this command.\nran")]
    [InlineData(1, 2, OneFile + "2 other worktrees of this repository in the folder were shown empty and read-only for this command.\nran")]
    public async Task The_agent_is_told_how_many_other_worktrees_were_shown_empty(int files, int worktrees, string told)
    {
        (_sandbox.SecretFilesHidden, _sandbox.WorktreesHidden) = (files, worktrees);

        CommandResult result = await RunAsync(new SecretFiles(_git, Facts));

        (result.WorktreesHidden, result.ForModel, result.Kept).ShouldBe((worktrees, told, "ran\n"));
    }

    /// <summary>The worktree the command starts in is the agent's to work in: shown, and compared with its own commit, not the thread's.</summary>
    [Fact]
    public async Task The_worktree_a_command_starts_in_is_shown_and_judged_by_its_own_commit()
    {
        string started = Path.Combine(Work, "trees/one");
        string record = Path.Combine(Work, ".git/worktrees/one");
        string start = Path.Combine(started, "src");
        Directory.CreateDirectory(start);
        List<(string, string, string)> asked = [];
        _sandbox.Worktrees = (common, work, folder) =>
        {
            asked.Add((common, work, folder));
            return [new LinkedWorktree(started, record)];
        };
        _git.CommittedPathsOf = repository => new CommittedPaths(CommittedPathsState.Listed, [repository.GitDirectory == record ? "theirs.env" : "own.env"], NotText: 0);

        await RunAsync(new SecretFiles(_git, Facts), start: start);

        asked.ShouldBe([(Path.Combine(Work, ".git"), Work, start)]);
        SandboxPolicy policy = _sandbox.Started.ShouldHaveSingleItem();
        policy.WorktreesShown.ShouldBe([started]);
        policy.CommittedFiles!.Order(StringComparer.Ordinal).ShouldBe([Path.Combine(Work, "own.env"), Path.Combine(started, "theirs.env")]);
    }

    /// <summary>A worktree has none of the files kept out of the commit; the main checkout does, with a commit of its own.</summary>
    [Fact]
    public async Task The_main_checkouts_files_are_asked_of_its_own_commit()
    {
        string main = Path.Combine(_root, "main");
        Directory.CreateDirectory(main);
        RepositoryFacts worktree = Facts with { GitDirectory = Path.Combine(main, ".git", "worktrees", "t"), CommonDirectory = Path.Combine(main, ".git") };
        _git.CommittedPathsOf = repository => new CommittedPaths(CommittedPathsState.Listed, [repository.GitDirectory == worktree.CommonDirectory ? ".env.main" : ".env.own"], NotText: 0);
        SecretFiles secrets = new(_git, worktree);

        await RunAsync(secrets);

        secrets.MainWorkTree.ShouldBe(main);
        _sandbox.Started.ShouldHaveSingleItem().CommittedFiles!.Order(StringComparer.Ordinal).ShouldBe([Path.Combine(main, ".env.main"), Path.Combine(Work, ".env.own")]);
    }

    [Fact]
    public void The_main_checkout_itself_and_one_whose_git_folder_is_elsewhere_have_no_other()
    {
        new SecretFiles(_git, Facts).MainWorkTree.ShouldBeNull();
        new SecretFiles(_git, Facts with { CommonDirectory = "/srv/store/repo.git" }).MainWorkTree.ShouldBeNull();
        new SecretFiles(_git, null).MainWorkTree.ShouldBeNull();
    }

    [Theory]
    [InlineData(NamedHostsAllowedBy.ApprovingAgent, true)]
    [InlineData(NamedHostsAllowedBy.User, false)]
    public void Who_allowed_the_sites_gives_both_limits_or_neither(NamedHostsAllowedBy by, bool limited)
    {
        SecretFiles secrets = new(_git, null);

        SandboxPolicy policy = CommandPolicy.ReachingNamedHosts(CommandPolicy.For(Work, [], "/home/u", "/data", null, null), ["a.example.com"], by, secrets);

        (string.Join(",", policy.NamedHosts), policy.AllowedBy).ShouldBe(("a.example.com", by));
        (policy.MostSentToNamedSite, policy.SecretFiles).ShouldBe(limited ? (Saffron.Core.Commands.Registry.RegistryLimits.MostSentToNamedSite, secrets) : (null, null));
    }

    [Fact]
    public void Without_sites_there_is_nothing_to_limit()
    {
        SandboxPolicy policy = CommandPolicy.For(Work, [], "/home/u", "/data", null, null);

        CommandPolicy.ReachingNamedHosts(policy, [], NamedHostsAllowedBy.ApprovingAgent, new SecretFiles(_git, null)).ShouldBe(policy);
    }

    /// <summary>A policy that says it another way than <see cref="CommandPolicy.ReachingNamedHosts"/> is a mistake of Saffron's: nothing starts.</summary>
    [Theory]
    [InlineData(null, false, false, false)]
    [InlineData(NamedHostsAllowedBy.ApprovingAgent, false, false, false)]
    [InlineData(NamedHostsAllowedBy.ApprovingAgent, true, false, false)]
    [InlineData(NamedHostsAllowedBy.ApprovingAgent, false, true, false)]
    [InlineData(NamedHostsAllowedBy.ApprovingAgent, true, true, true)]
    [InlineData(NamedHostsAllowedBy.User, true, false, false)]
    [InlineData(NamedHostsAllowedBy.User, false, true, false)]
    [InlineData(NamedHostsAllowedBy.User, false, false, true)]
    public async Task Named_sites_run_only_with_who_allowed_them_and_with_both_limits_or_neither(NamedHostsAllowedBy? by, bool most, bool hides, bool runs)
    {
        Directory.CreateDirectory(Work);
        SandboxPolicy policy = CommandPolicy.For(Work, [], "/home/u", Path.Combine(_root, "data"), null, null) with
        {
            NamedHosts = ["a.example.com"],
            AllowedBy = by,
            MostSentToNamedSite = most ? 1 : null,
            SecretFiles = hides ? new SecretFiles(_git, null) : null,
        };

        CommandResult result = await new CommandRunner(_sandbox, NullLogger.Instance).RunAsync(policy, "echo ran", Work, TimeSpan.FromSeconds(30), live: null, Token);

        (result.SandboxFailure, _sandbox.Started.Count).ShouldBe(runs ? (null, 1) : (SandboxReasons.StartFailed, 0));
    }

    /// <summary>The self-test isn't the run: it lists nothing, and fails for nothing of it.</summary>
    [Fact]
    public async Task The_self_test_is_started_without_it()
    {
        SandboxPolicy policy = CommandPolicy.For(Work, [], "/home/u", Path.Combine(_root, "data"), null, null) with { SecretFiles = new SecretFiles(_git, Facts) };
        Directory.CreateDirectory(Work);

        await new CommandRunner(_sandbox, NullLogger.Instance).CheckedAsync(() => (policy, []));

        _sandbox.Started.ShouldHaveSingleItem().SecretFiles.ShouldBeNull();
    }
}
